using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>Stock grouping of the effective materials read by the build and preview.</summary>
    public sealed class MergeAnalysisTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeAnalysis";

        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);

        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.9f, 1f);

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Dictionary<string, bool?> _savedD4rkPrefs;

        [SetUp]
        public void SetUp()
        {
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void TearDown()
        {
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
            _scope.TearDown();
        }

        private sealed class ProjectionProbe : MonoBehaviour, ISerializationCallbackReceiver
        {
            public Mesh retained;
            [System.NonSerialized] public int Observations;
            public void OnBeforeSerialize() => Observations++;
            public void OnAfterDeserialize() { }
        }

        [Test]
        public void StockProjectionsObserveUnchangedHoldersOncePerSearch()
        {
            var root = NewRoot("Selection", 0, true);
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_searchEffort\":1,\"_rankAware\":true}", optimizer);
                var m = NewMaterial("same", Red);
                NewMeshRenderer(root, "part", 4, m, m, m, m);
                var probe = root.AddComponent<ProjectionProbe>();
                probe.retained = root.GetComponentInChildren<MeshFilter>().sharedMesh;
                var bindings = GenericPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var artist = new ArtistPolicyCapture();
                var slots = MergeUseCapture.Capture(root, graph, bindings);
                var policies = artist.Capture(root, graph);
                var budget = MaterialSelection.Budget(optimizer, graph, 0);
                var offers = Enumerable.Range(0, 4).Select(i => new Alrauna.Amuse.Editor.Core.SelectionCandidate(
                    new[] { i }, System.Array.Empty<Alrauna.Amuse.Editor.Core.ResourceCost>(), workSaved: 1,
                    stockKeys: new[] { "projected" })).ToArray();
                probe.Observations = 0;
                var selection = MaterialSelection.Choose(optimizer, graph, bindings, artist, budget, slots, offers, policies);
                Assert.That(selection.DirectSlots, Is.Zero, "a holder prevents reclaiming the mesh");
                Assert.That(probe.Observations, Is.EqualTo(1));
                probe.retained = null;
                selection = MaterialSelection.Choose(optimizer, graph, bindings, artist, budget, slots, offers, policies);
                Assert.That(selection.DirectSlots, Is.EqualTo(3), "a fresh search sees the released mesh");
            }
            finally { Object.DestroyImmediate(root); }
        }
        [TestCase(0)]
        [TestCase(1)]
        public void EqualSubgroupsMergeRegardlessOfTheMemoryAllowance(int extraMemoryMegabytes)
        {
            var root = NewRoot("AMUSE analysis subgroups", extraMemoryMegabytes, allowDrawOrderChange: false);
            try
            {
                var a = NewMaterial("analysis a", Red);
                var b = NewMaterial("analysis b", Blue);
                NewMeshRenderer(root, "body", 4, a, a, b, b);

                var analysis = Analyze(root);

                Assert.That(analysis.Refusals.Select(Describe), Is.Empty,
                    "a slot that merges in a kept group refuses nothing");
                Assert.That(
                    analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                    Is.EqualTo(new[]
                    {
                        "WithinRenderer body0 body1",
                        "WithinRenderer body2 body3",
                    }));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ASlotWithoutAnEqualPartnerNamesTheDifferingProperty()
        {
            var root = NewRoot("AMUSE analysis no partner", 0, allowDrawOrderChange: false);
            try
            {
                NewMeshRenderer(
                    root, "body", 2, NewMaterial("analysis a", Red), NewMaterial("analysis b", Blue));

                var analysis = Analyze(root);

                Assert.That(analysis.Plan.Groups, Is.Empty);
                Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                {
                    "body0 MaterialValuesDiffer",
                    "body1 MaterialValuesDiffer",
                }));
                Assert.That(analysis.Refusals[0].Detail, Does.Contain("'_Color'").And.Contain("slot 1"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EqualSubgroupsRespectDrawOrder(bool allowDrawOrderChange)
        {
            var root = NewRoot("AMUSE analysis order", 0, allowDrawOrderChange);
            try
            {
                var a = NewMaterial("analysis a", Red);
                NewMeshRenderer(root, "body", 3, a, NewMaterial("analysis b", Blue), a);

                var analysis = Analyze(root);

                if (allowDrawOrderChange)
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "WithinRenderer body0 body2" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "body1 MaterialValuesDiffer",
                    }));
                }
                else
                {
                    Assert.That(analysis.Plan.Groups, Is.Empty);
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "body0 DrawOrderNotContiguous",
                        "body1 MaterialValuesDiffer",
                        "body2 DrawOrderNotContiguous",
                    }));
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DistinctMainTexturesRemainSeparateWithAtlasingOffEvenWithExtraMemory()
        {
            var root = NewRoot("AMUSE analysis textures", 1, allowDrawOrderChange: false);
            try
            {
                var a = NewMaterial("analysis a", Red);
                var b = NewMaterial("analysis b", Red);
                var first = _scope.Track(new Texture2D(32, 32));
                var second = _scope.Track(new Texture2D(32, 32));
                a.SetTexture("_MainTex", first);
                b.SetTexture("_MainTex", second);
                NewMeshRenderer(root, "body", 2, a, b);

                var analysis = Analyze(root);

                Assert.That(analysis.Plan.Groups, Is.Empty);
                Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                {
                    "body0 MaterialValuesDiffer",
                    "body1 MaterialValuesDiffer",
                }));
                Assert.That(analysis.Refusals[0].Detail, Does.Contain("'_MainTex'"));
                Assert.That(a.GetTexture("_MainTex"), Is.SameAs(first));
                Assert.That(b.GetTexture("_MainTex"), Is.SameAs(second));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EqualSlotsShareOnlyWhereD4rkKeepsTheDrawOrder(bool otherFirstOnB)
        {
            var root = NewRoot("AMUSE analysis shared", 1, allowDrawOrderChange: false);
            try
            {
                D4rkTestFixture.AddStandard(root);
                var x = NewMaterial("analysis x", Red, 0f);
                var x2 = NewMaterial("analysis x2", Red, 1f);
                var xPrime = NewMaterial("analysis x prime", Red, 2f);
                var y = NewMaterial("analysis y", Blue);
                NewSkinned(root, "A", x, x2);
                if (otherFirstOnB)
                {
                    NewSkinned(root, "B", y, xPrime);
                }
                else
                {
                    NewSkinned(root, "B", xPrime, y);
                }

                var analysis = Analyze(root);
                var result = MergeGroupRecord.RecordsOf(analysis, analysis.Plan.Groups).Single();
                Assert.That(result.DirectSlotReduction, Is.EqualTo(1));
                Assert.That(result.ConditionalSlotReduction, Is.EqualTo(otherFirstOnB ? 0 : 1));

                if (otherFirstOnB)
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "WithinRenderer A0 A1" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "B0 MaterialValuesDiffer",
                        "B1 DrawOrderNotContiguous",
                    }));
                }
                else
                {
                    Assert.That(
                        analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                        Is.EqualTo(new[] { "SharedForD4rk A0 A1 B0" }));
                    Assert.That(analysis.Refusals.Select(Describe), Is.EqualTo(new[]
                    {
                        "B1 MaterialValuesDiffer",
                    }));
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 1: a protected state is not necessarily a default. ---
        [TestCase(false)]
        [TestCase(true)]
        public void ArtistPolicyPinsASwapOnlySourceAndItsIndexButKeepsLaterGroups(bool byTexture)
        {
            using var registry = new ObjectRegistryGuard();
            var root = NewRoot("Swap protection", 0, true);
            try
            {
                var a = NewMaterial("first", Red);
                var b = NewMaterial("last", Blue);
                var source = NewMaterial("source", Color.green);
                var texture = _scope.Track(new Texture2D(4, 4));
                var effective = _scope.Track(new Material(source));
                var replacement = _scope.Track(new Texture2D(2, 2));
                source.SetTexture("_MainTex", texture);
                effective.SetTexture("_MainTex", replacement);
                ObjectRegistry.RegisterReplacedObject(source, effective);
                ObjectRegistry.RegisterReplacedObject(texture, replacement);
                NewMeshRenderer(root, "part", 6, a, a, b, b, b, b);
                var clip = _scope.Track(new AnimationClip { name = "Swap" });
                foreach (var slot in new[] { 2, 3 })
                    AnimationUtility.SetObjectReferenceCurve(clip,
                        EditorCurveBinding.PPtrCurve("part", typeof(MeshRenderer),
                            "m_Materials.Array.data[" + slot + "]"),
                        new[] { new ObjectReferenceKeyframe { time = 0, value = effective } });
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                var bindings = new MarkerBindings();
                var before = Analyze(root, bindings);
                Assert.That(before.Plan.Groups, Has.Count.EqualTo(3));
                Assert.That(before.Plan.Groups.Any(g => g.Tuples != null), Is.True);
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var references = settings.FindProperty(byTexture ? "_protectedTextures" : "_protectedMaterials");
                Assert.That(references, Is.Not.Null);
                references.arraySize = 1;
                references.GetArrayElementAtIndex(0).objectReferenceValue = byTexture ? (Object)texture : source;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var after = Analyze(root, bindings);
                Assert.That(after.Plan.Groups.Select(g => Describe(after, g)),
                    Is.EqualTo(new[] { "WithinRenderer part4 part5" }));
                var context = new BuildContext(root, null);
                var state = context.GetState<AmusePlatformFinishState>();
                Assert.Throws<System.InvalidOperationException>(() => MergeWrite.Apply(state, before, context));
                Assert.That(root.GetComponentInChildren<Renderer>().sharedMaterials, Has.Length.EqualTo(6));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 2: protecting one use must not poison a shared source. ---
        [Test]
        public void ArtistPolicyRecursesThroughInactiveParentsWithoutProtectingSharedMaterialsGlobally()
        {
            var root = NewRoot("Recursive", 0, true);
            try
            {
                var branch = new GameObject("Branch");
                branch.transform.SetParent(root.transform);
                branch.SetActive(false);
                var a = NewMaterial("shared", Red);
                NewMeshRenderer(branch, "inside", 2, a, a);
                NewMeshRenderer(root, "outside", 2, a, a);
                Assert.That(Analyze(root).Plan.Groups, Has.Count.EqualTo(2));
                JsonUtility.FromJsonOverwrite("{\"_protect\":true}",
                    branch.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                var result = Analyze(root);
                Assert.That(result.Plan.Groups.Select(g => Describe(result, g)),
                    Is.EqualTo(new[] { "WithinRenderer outside0 outside1" }));
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var protectedRenderers = settings.FindProperty("_protectedRenderers");
                protectedRenderers.arraySize = 1;
                protectedRenderers.GetArrayElementAtIndex(0).objectReferenceValue = root.GetComponentInChildren<Renderer>();
                settings.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Analyze(root).Plan.Groups, Is.Empty);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 3: d4rk and ordinary groups must respect the same hard partition. ---
        [TestCase(false)]
        [TestCase(true)]
        public void ArtistPolicyKeepsIsolatedGroupsSeparateEvenWithAMatchingPreference(bool shared)
        {
            var root = NewRoot("Grouping", 0, true);
            try
            {
                var a = NewMaterial("one", Red);
                var b = NewMaterial("two", Red);
                if (shared)
                {
                    D4rkTestFixture.AddStandard(root);
                    NewSkinned(root, "A", a, a);
                    NewSkinned(root, "B", b, b);
                }
                else NewMeshRenderer(root, "part", 4, a, a, b, b);
                Assert.That(Analyze(root).Plan.Groups.Single().UseIndices, Has.Count.EqualTo(4));
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var groups = settings.FindProperty("_materialGroups");
                Assert.That(groups, Is.Not.Null);
                groups.arraySize = 2;
                for (var i = 0; i < 2; i++)
                {
                    var group = groups.GetArrayElementAtIndex(i);
                    group.FindPropertyRelative("_preferredGroup").intValue = 1;
                    var materials = group.FindPropertyRelative("_materials");
                    materials.arraySize = 1;
                    materials.GetArrayElementAtIndex(0).objectReferenceValue = i == 0 ? a : b;
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Analyze(root).Plan.Groups.Single().UseIndices, Has.Count.EqualTo(4));
                groups.GetArrayElementAtIndex(1).FindPropertyRelative("_isolatedGroup").intValue = 3;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var result = Analyze(root);
                Assert.That(result.Plan.Groups, Has.Count.EqualTo(2));
                foreach (var group in result.Plan.Groups)
                    Assert.That(group.UseIndices.Select(i => result.AdmittedOutcomes[i].Material).Distinct().Count(),
                        Is.EqualTo(1));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase("settings.ApplyOnUpload")]
        [TestCase("settings.MergeSkinnedMeshes")]
        public void InspectionReviewInvalidatesConditionalSlotsWhenD4rkSettingsChange(string property)
        {
            var root = NewRoot("Conditional savings", 1, false);
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var component = D4rkTestFixture.AddStandard(root);
                NewSkinned(root, "A", NewMaterial("a", Red), NewMaterial("b", Red));
                NewSkinned(root, "B", NewMaterial("c", Red), NewMaterial("d", Blue));
                var before = MergePreview.Compute(optimizer, target);
                Assert.That(before.ConditionalSlots, Is.EqualTo(1));
                var key = MergePreview.InputKey(optimizer, target);
                using var settings = new SerializedObject(component);
                settings.FindProperty(property).boolValue = false;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var after = MergePreview.Compute(optimizer, target);
                Assert.That(after.ConditionalSlots, Is.Zero);
                Assert.That(after.DirectSlots, Is.EqualTo(before.DirectSlots));
                Assert.That(MergePreview.InputKey(optimizer, target), Is.Not.EqualTo(key));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void InspectionReviewFollowsUneditedClipsToSwapOnlyMaterialsAndTextures()
        {
            var root = NewRoot("Swap-only inputs", 1, true);
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                NewMeshRenderer(root, "part", 2, NewMaterial("a", Red), NewMaterial("b", Red));
                var images = _scope.Track(new Texture2D(2, 2));
                var swaps = new[] { NewMaterial("first swap", Blue), NewMaterial("second swap", Blue) };
                var clip = _scope.Track(new AnimationClip { name = "Matching swaps" });
                for (int i = 0; i < 2; i++)
                {
                    swaps[i].SetTexture("_MainTex", images);
                    AnimationUtility.SetObjectReferenceCurve(clip,
                        EditorCurveBinding.PPtrCurve("part", typeof(MeshRenderer), "m_Materials.Array.data[" + i + "]"),
                        new[] { new ObjectReferenceKeyframe { time = 0, value = swaps[i] } });
                }
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                Assert.That(MergePreview.Compute(optimizer, target).DirectSlots, Is.EqualTo(1));
                var key = MergePreview.InputKey(optimizer, target);
                swaps[1].SetColor("_Color", Red);
                Assert.That(MergePreview.Compute(optimizer, target).DirectSlots, Is.Zero);
                Assert.That(MergePreview.InputKey(optimizer, target), Is.Not.EqualTo(key));
                var atlasKey = AtlasPreview.InputKey(optimizer, target);
                images.SetPixel(0, 0, Color.green);
                images.Apply();
                Assert.That(AtlasPreview.InputKey(optimizer, target), Is.Not.EqualTo(atlasKey));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 5: the swap agrees but the default states belong to different partitions. ---
        [Test]
        public void ArtistPolicyRejectsTupleIsolationConflictsEvenIfBothSwapToTheSameTarget()
        {
            var root = NewRoot("Tuple groups", 0, true);
            try
            {
                var a = NewMaterial("first", Red);
                var b = NewMaterial("second", Red);
                var target = NewMaterial("swap", Blue);
                NewMeshRenderer(root, "part", 2, a, b);
                var clip = _scope.Track(new AnimationClip { name = "Swap" });
                foreach (var slot in new[] { 0, 1 })
                    AnimationUtility.SetObjectReferenceCurve(clip,
                        EditorCurveBinding.PPtrCurve("part", typeof(MeshRenderer),
                            "m_Materials.Array.data[" + slot + "]"),
                        new[] { new ObjectReferenceKeyframe { time = 0, value = target } });
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                var bindings = new MarkerBindings();
                Assert.That(Analyze(root, bindings).Plan.Groups.Single().Tuples, Is.Not.Null);
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var groups = settings.FindProperty("_materialGroups");
                groups.arraySize = 1;
                var group = groups.GetArrayElementAtIndex(0);
                group.FindPropertyRelative("_isolatedGroup").intValue = 1;
                var materials = group.FindPropertyRelative("_materials");
                materials.arraySize = 2;
                materials.GetArrayElementAtIndex(0).objectReferenceValue = a;
                materials.GetArrayElementAtIndex(1).objectReferenceValue = target;
                settings.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Analyze(root, bindings).Plan.Groups, Is.Empty);

                // Both defaults now agree with their respective targets, but
                // isolation alone prevents the otherwise legal swap tuple.
                var other = NewMaterial("other swap", Blue);
                AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("part", typeof(MeshRenderer), "m_Materials.Array.data[1]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = other } });
                groups.arraySize = 2;
                var second = groups.GetArrayElementAtIndex(1);
                second.FindPropertyRelative("_isolatedGroup").intValue = 2;
                var pair = second.FindPropertyRelative("_materials");
                pair.arraySize = 2;
                pair.GetArrayElementAtIndex(0).objectReferenceValue = b;
                pair.GetArrayElementAtIndex(1).objectReferenceValue = other;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var isolated = Analyze(root, bindings);
                Assert.That(isolated.Plan.Groups, Is.Empty);
                Assert.That(isolated.Refusals.Select(r => r.Refusal),
                    Is.EqualTo(new[] { MergeUseRefusal.ArtistPolicy, MergeUseRefusal.ArtistPolicy }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 7: a registered replacement outside the branch loses its restrictions. ---
        [Test]
        public void IsolatedGroupSurvivesDestructionOfTheRegisteredMaterial()
        {
            using var registry = new ObjectRegistryGuard();
            var root = NewRoot("Material replacement", 0, true);
            try
            {
                var source = NewMaterial("source", Red);
                var effective = _scope.Track(new Material(source));
                var ordinary = NewMaterial("ordinary", Red);
                NewMeshRenderer(root, "part", 4, effective, effective, ordinary, ordinary);
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var groups = settings.FindProperty("_materialGroups");
                groups.arraySize = 1;
                var group = groups.GetArrayElementAtIndex(0);
                group.FindPropertyRelative("_isolatedGroup").intValue = 3;
                var materials = group.FindPropertyRelative("_materials");
                materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).objectReferenceValue = source;
                settings.ApplyModifiedPropertiesWithoutUndo();
                ObjectRegistry.RegisterReplacedObject(source, effective);
                Assert.That(Analyze(root).Plan.Groups, Has.Count.EqualTo(2));
                Object.DestroyImmediate(source);
                var analysis = Analyze(root);
                Assert.That(analysis.Plan.Groups.Select(g => Describe(analysis, g)),
                    Is.EqualTo(new[] { "WithinRenderer part0 part1", "WithinRenderer part2 part3" }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RootMergeNeverRenumbersANestedAnimatorCurve(bool sharedClip)
        {
            var root = NewRoot("Controller roots", 0, true);
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewMaterial("first", Red);
                var other = NewMaterial("other", Blue);
                var group = new GameObject("Group");
                group.transform.SetParent(root.transform, false);
                NewMeshRenderer(root, "Body", 3, first, first, other);
                NewMeshRenderer(group, "Body", 3, first, first, other);
                var clip = _scope.Track(new AnimationClip { name = "Nested swap" });
                var binding = EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[2]");
                AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] { new ObjectReferenceKeyframe { value = first } });
                _scope.Track(AlphaSeparationTestLifecycle.NewController(group, "Nested", clip));
                if (sharedClip) _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Shared", clip));
                var context = new BuildContext(root, null);
                state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings = GenericPlatformAnimatorBindings.Instance;
                MergeWrite.Apply(state, Analyze(root, state.AnimatorBindings), context);
                Assert.That(AnimationUtility.GetObjectReferenceCurveBindings(clip).Single().propertyName, Is.EqualTo(binding.propertyName));
                Assert.That(AnimationUtility.GetObjectReferenceCurve(clip, binding).Single().value, Is.SameAs(first));
                Assert.That(root.transform.Find("Body").GetComponent<MeshRenderer>().sharedMaterials, Has.Length.EqualTo(sharedClip ? 3 : 2));
                Assert.That(group.transform.Find("Body").GetComponent<MeshRenderer>().sharedMaterials, Has.Length.EqualTo(3));
            }
            finally
            {
                if (state != null)
                    foreach (var item in state.AmuseOwnedObjects)
                        if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ArtistPolicyFollowsARegisteredRendererReplacementInsideTheBuildAvatar(bool knownPath)
        {
            var root = NewRoot("Replacement", 0, true);
            using var registry = new ObjectRegistryScope(new ObjectRegistry(knownPath ? root.transform : null));
            try
            {
                var material = NewMaterial("shared", Red);
                NewMeshRenderer(root, "original", 2, material, material);
                NewMeshRenderer(root, "replacement", 2, material, material);
                NewMeshRenderer(root, "ordinary", 2, material, material);
                var original = root.transform.Find("original").GetComponent<MeshRenderer>();
                var replacement = root.transform.Find("replacement").GetComponent<MeshRenderer>();
                JsonUtility.FromJsonOverwrite("{\"_excludeMerging\":true}",
                    original.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                Assert.That(Analyze(root).Plan.Groups, Has.Count.EqualTo(2));
                ObjectRegistry.RegisterReplacedObject(original, replacement);
                var analysis = Analyze(root);
                Assert.That(analysis.Plan.Groups.Select(g => Describe(analysis, g)),
                    Is.EqualTo(new[] { "WithinRenderer ordinary0 ordinary1" }));
                Object.DestroyImmediate(original);
                var afterCleanup = Analyze(root);
                Assert.That(afterCleanup.Plan.Groups.Select(g => Describe(afterCleanup, g)),
                    Is.EqualTo(new[] { "WithinRenderer ordinary0 ordinary1" }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 9: an unescaped slash and a hierarchy separator have the same registry path. ---
        [TestCase("slash collision", true)]
        [TestCase("duplicate", true)]
        [TestCase("unique slash", false)]
        [TestCase("duplicate prefix", false)]
        public void ArtistPolicyMatchesCompleteSourcePathsAfterRendererCleanup(string shape, bool ambiguous)
        {
            var root = NewRoot("Provenance", 0, true);
            using var registry = new ObjectRegistryScope(new ObjectRegistry(root.transform));
            try
            {
                var source = new GameObject(shape == "duplicate" ? "B" : "A/B");
                source.transform.SetParent(root.transform);
                var original = source.AddComponent<MeshRenderer>();
                if (shape == "slash collision" || shape == "duplicate prefix")
                {
                    var parent = new GameObject("A");
                    parent.transform.SetParent(root.transform);
                    if (shape == "duplicate prefix")
                    {
                        source.name = "B";
                        source.transform.SetParent(parent.transform);
                        new GameObject("A").transform.SetParent(root.transform);
                    }
                    else new GameObject("B").transform.SetParent(parent.transform);
                }
                else if (shape == "duplicate")
                    new GameObject("B").transform.SetParent(root.transform);

                var protectedBranch = ambiguous ? source : new GameObject("unrelated");
                if (!ambiguous) protectedBranch.transform.SetParent(root.transform);
                protectedBranch.SetActive(false);
                JsonUtility.FromJsonOverwrite("{\"_protect\":true}",
                    protectedBranch.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                var material = NewMaterial("shared", Red);
                NewMeshRenderer(root, "replacement", 2, material, material);
                NewMeshRenderer(root, "ordinary", 2, material, material);
                var replacement = root.transform.Find("replacement").GetComponent<MeshRenderer>();
                var reference = ObjectRegistry.RegisterReplacedObject(original, replacement);
                Assert.That(reference.Path, Is.EqualTo(shape == "duplicate" ? "B" : "A/B"));
                Object.DestroyImmediate(original);
                var analysis = Analyze(root);
                Assert.That(analysis.Plan.Groups.Select(g => Describe(analysis, g)), Is.EqualTo(ambiguous
                    ? new[] { "WithinRenderer ordinary0 ordinary1" }
                    : new[] { "WithinRenderer replacement0 replacement1", "WithinRenderer ordinary0 ordinary1" }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 8: a recommendation must never override a hard barrier. ---
        [Test]
        public void ArtistPolicyPrefersALegalRepresentativeAndExplainsAnIsolatedPair()
        {
            using var registry = new ObjectRegistryGuard();
            var root = NewRoot("Preference", 0, true);
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewMaterial("first", Red);
                var preferred = NewMaterial("preferred", Red);
                NewMeshRenderer(root, "part", 2, first, preferred);
                using var settings = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var groups = settings.FindProperty("_materialGroups");
                groups.arraySize = 1;
                var group = groups.GetArrayElementAtIndex(0);
                group.FindPropertyRelative("_preferredGroup").intValue = 4;
                var materials = group.FindPropertyRelative("_materials");
                materials.arraySize = 1;
                materials.GetArrayElementAtIndex(0).objectReferenceValue = preferred;
                group.FindPropertyRelative("_isolatedGroup").intValue = 1;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var isolated = Analyze(root);
                Assert.That(isolated.Plan.Groups, Is.Empty);
                Assert.That(isolated.Refusals.Select(r => r.Refusal),
                    Is.EqualTo(new[] { MergeUseRefusal.ArtistPolicy, MergeUseRefusal.ArtistPolicy }));
                group.FindPropertyRelative("_isolatedGroup").intValue = 0;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var context = new BuildContext(root, null);
                state = context.GetState<AmusePlatformFinishState>();
                MergeWrite.Apply(state, Analyze(root), context);
                Assert.That(root.GetComponentInChildren<Renderer>().sharedMaterials, Is.EqualTo(new[] { preferred }));
            }
            finally
            {
                if (state != null)
                    foreach (var owned in state.AmuseOwnedObjects)
                        if (owned != null && !EditorUtility.IsPersistent(owned)) Object.DestroyImmediate(owned);
                Object.DestroyImmediate(root);
            }
        }

#if AMUSE_VRCSDK3_AVATARS
        // --- Falsifier 4: a misleading name is not a facial binding. ---
        [Test]
        public void ArtistPolicyProtectsBoundVisemesNotAnUnboundRendererNamedFace()
        {
            var root = NewRoot("Structural", 0, true);
            try
            {
                var a = NewMaterial("shared", Red);
                NewSkinned(root, "part", a, a);
                NewSkinned(root, "Face", a, a);
                var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                descriptor.VisemeSkinnedMesh = root.transform.Find("part").GetComponent<SkinnedMeshRenderer>();
                Assert.That(Analyze(root).Plan.Groups, Has.Count.EqualTo(2));
                JsonUtility.FromJsonOverwrite("{\"_protectFacialBindings\":true}",
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var result = Analyze(root);
                Assert.That(result.Plan.Groups.Select(g => Describe(result, g)),
                    Is.EqualTo(new[] { "WithinRenderer Face0 Face1" }));
            }
            finally { Object.DestroyImmediate(root); }
        }

        // --- Falsifier 6: the eye bone is in a body rig but only weights the first mesh part. ---
        [Test]
        public void ArtistPolicyProtectsOnlySlotsWeightedToTheBoundEyeBone()
        {
            var root = NewRoot("Eye binding", 0, true);
            try
            {
                var a = NewMaterial("shared", Red);
                NewSkinned(root, "mixed", a, a, a);
                var renderer = root.GetComponentInChildren<SkinnedMeshRenderer>();
                var mesh = renderer.sharedMesh;
                mesh.SetTriangles(new[] { 1, 2, 3 }, 2);
                var eye = new GameObject("Joint").transform;
                eye.SetParent(root.transform);
                renderer.bones = new[] { renderer.transform, eye };
                mesh.bindposes = new[] { Matrix4x4.identity, Matrix4x4.identity };
                var weights = mesh.boneWeights;
                weights[0].boneIndex0 = 1;
                mesh.boneWeights = weights;
                using var descriptor = new SerializedObject(
                    root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>());
                descriptor.FindProperty("customEyeLookSettings.leftEye").objectReferenceValue = eye;
                descriptor.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Analyze(root).Plan.Groups.Single().UseIndices.Count, Is.EqualTo(3));
                JsonUtility.FromJsonOverwrite("{\"_protectFacialBindings\":true}",
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var result = Analyze(root);
                Assert.That(result.Plan.Groups.Select(g => Describe(result, g)),
                    Is.EqualTo(new[] { "WithinRenderer mixed1 mixed2" }));
            }
            finally { Object.DestroyImmediate(root); }
        }
#endif

        [Test]
        public void RetainedSelectionDetectsMeshInsideACyclicManagedReference()
        {
            var root = NewRoot("managed reference", 0, false);
            try
            {
                var m = NewMaterial("same", Red);
                NewMeshRenderer(root, "body", 2, m, m);
                Assert.That(Analyze(root).Plan.Groups.Count, Is.EqualTo(1));
                root.AddComponent<RetainedMeshHolder>().Keep(root.GetComponentInChildren<MeshFilter>().sharedMesh);
                var analysis = Analyze(root);
                Assert.That(analysis.Plan.Groups, Is.Empty);
                Assert.That(analysis.Refusals.Count(r => r.Refusal == MergeUseRefusal.ExtraMemoryBudget), Is.EqualTo(2));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(0)]
        [TestCase(1)]
        public void RetainedSelectionCommitsMatchingSharedLayoutsTogether(int effort)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewRoot("shared assignments", 1, true);
            AmusePlatformFinishState state = null;
            try
            {
                JsonUtility.FromJsonOverwrite("{\"_selectionObjective\":1,\"_searchEffort\":" + effort + "}",
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var m = NewMaterial("same", Red);
                MeshFilter Add(string name, int slots, bool retain)
                {
                    NewMeshRenderer(root, name, slots, Enumerable.Repeat(m, slots).ToArray());
                    var filter = root.transform.Find(name).GetComponent<MeshFilter>();
                    if (retain)
                    {
                        var mesh = filter.sharedMesh;
                        var vertices = mesh.vertices;
                        var uv = mesh.uv;
                        System.Array.Resize(ref vertices, 30720);
                        System.Array.Resize(ref uv, vertices.Length);
                        mesh.vertices = vertices;
                        mesh.uv = uv;
                        filter.gameObject.AddComponent<MeshCollider>().sharedMesh = mesh;
                    }
                    return filter;
                }
                var x = Add("X", 2, true);
                var a = Add("A", 2, false);
                var c = Add("C", 4, true);
                var b = Add("B", 2, false);
                b.sharedMesh = a.sharedMesh;
                var original = a.sharedMesh;
                var context = new BuildContext(root, null);
                state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings = GenericPlatformAnimatorBindings.Instance;
                var analysis = Analyze(root, state.AnimatorBindings);
                Assert.That(analysis.Plan.Groups.Select(group => Describe(analysis, group)), Is.EqualTo(new[] {
                    "WithinRenderer A0 A1", "WithinRenderer C0 C1 C2 C3", "WithinRenderer B0 B1" }));
                MergeWrite.Apply(state, analysis, context);
                Assert.That(a.sharedMesh, Is.SameAs(b.sharedMesh));
                Assert.That(a.sharedMesh, Is.Not.SameAs(original));
                Assert.That(original.subMeshCount, Is.EqualTo(2));
                Assert.That(x.sharedMesh.subMeshCount, Is.EqualTo(2));
                Assert.That(c.sharedMesh.subMeshCount, Is.EqualTo(1));
                Assert.That(state.MergeAddedBytes, Is.EqualTo(614400 + 24));
            }
            finally
            {
                if (state != null)
                    foreach (var owned in state.AmuseOwnedObjects)
                        if (owned != null && !EditorUtility.IsPersistent(owned)) Object.DestroyImmediate(owned);
                Object.DestroyImmediate(root);
            }
        }

        // --- fixtures ------------------------------------------------------

        private GameObject NewRoot(string name, int extraMemoryMegabytes, bool allowDrawOrderChange)
        {
            var root = new GameObject(name);
            var component = root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
            serialized.FindProperty("_materialMergingEnabled").boolValue = true;
            serialized.FindProperty("_atlasingEnabled").boolValue = false;
            serialized.FindProperty("_extraMemoryMegabytes").intValue = extraMemoryMegabytes;
            serialized.FindProperty("_allowDrawOrderChange").boolValue = allowDrawOrderChange;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material with a hidden VRChat
        /// fallback. Its second main texture is off, so its angle is
        /// dead, and two materials that differ only in it are
        /// live-equal but not equal in content.
        /// </summary>
        private Material NewMaterial(string name, Color color, float deadAngle = 0f)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(LilToonSourceAttestation.SupportedShaderGuid));
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must load by its pinned GUID");
            var material = _scope.Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", deadAngle);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        /// <summary>One triangle of the unit quad per submesh.</summary>
        private Mesh NewMesh(int submeshCount)
        {
            var mesh = _scope.Track(new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up, Vector3.right + Vector3.up,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f),
                },
            });
            mesh.subMeshCount = submeshCount;
            for (var submesh = 0; submesh < submeshCount; submesh++)
            {
                mesh.SetTriangles(submesh % 2 == 0 ? new[] { 0, 2, 1 } : new[] { 2, 3, 1 }, submesh);
            }

            return mesh;
        }

        private void NewMeshRenderer(
            GameObject root, string name, int submeshCount, params Material[] materials)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = NewMesh(submeshCount);
            child.AddComponent<MeshRenderer>().sharedMaterials = materials;
        }

        /// <summary>A skinned renderer with one bone at bind pose identity.</summary>
        private void NewSkinned(GameObject root, string name, params Material[] materials)
        {
            var mesh = NewMesh(materials.Length);
            mesh.boneWeights = Enumerable.Repeat(
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { child.transform };
            renderer.rootBone = child.transform;
            renderer.sharedMaterials = materials;
        }

        private sealed class MarkerBindings : IPlatformAnimatorBindings
        {
            internal AnimationClip Marker;

            public bool IsSpecialMotion(Motion motion) => motion == Marker;

            public IEnumerable<(object, RuntimeAnimatorController, bool)> GetInnateControllers(GameObject root)
            {
                yield return (root, root.GetComponent<Animator>().runtimeAnimatorController, false);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SpecialMotionProtectsItsSlotButDoesNotBlockLaterGroups(bool tuple)
        {
            var root = NewRoot("AMUSE special motion", 0, allowDrawOrderChange: false);
            AmusePlatformFinishState state = null;
            try
            {
                var a = NewMaterial("first", Red);
                var b = NewMaterial("later", Blue);
                var target = NewMaterial("target", Color.green);
                NewMeshRenderer(root, "body", 5, a, a, target, b, b);
                var clip = _scope.Track(new AnimationClip { name = "Source marker" });
                foreach (var slot in tuple ? new[] { 0, 1 } : new[] { 2 })
                {
                    AnimationUtility.SetObjectReferenceCurve(clip,
                        EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[" + slot + "]"),
                        new[] { new ObjectReferenceKeyframe { time = 0, value = target } });
                }

                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Marker graph", clip));
                var bindings = new MarkerBindings();
                var normal = Analyze(root, bindings);
                Assert.That(normal.Plan.Groups.Select(group => Describe(normal, group)), Is.EqualTo(new[]
                {
                    "WithinRenderer body0 body1", "WithinRenderer body3 body4",
                }));

                var context = new BuildContext(root, null);
                state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings = bindings;
                var source = EditorJsonUtility.ToJson(clip);
                bindings.Marker = clip;
                Assert.Throws<System.InvalidOperationException>(() => MergeWrite.Apply(state, normal, context));
                Assert.That(EditorJsonUtility.ToJson(clip), Is.EqualTo(source));
                Assert.That(state.AmuseOwnedObjects, Is.Empty);

                var analysis = Analyze(root, bindings);
                Assert.That(analysis.Plan.Groups.Select(group => Describe(analysis, group)),
                    Is.EqualTo(new[] { "WithinRenderer body3 body4" }));
                Assert.That(analysis.Refusals.Where(r => r.SlotIndex < 2).Select(Describe), Is.EqualTo(new[]
                {
                    "body0 UnrecognizedRendererBinding", "body1 UnrecognizedRendererBinding",
                }));
                Assert.That(analysis.Refusals.Single(r => r.SlotIndex == 0).Detail, Does.Contain(clip.name));

                MergeWrite.Apply(state, analysis, context);
                Assert.That(root.GetComponentInChildren<MeshRenderer>().sharedMaterials,
                    Is.EqualTo(new[] { a, a, target, b }));
                Assert.That(EditorJsonUtility.ToJson(clip), Is.EqualTo(source));
            }
            finally
            {
                if (state != null)
                {
                    foreach (var owned in state.AmuseOwnedObjects)
                        if (owned != null && !EditorUtility.IsPersistent(owned)) Object.DestroyImmediate(owned);
                }
                Object.DestroyImmediate(root);
            }
        }

        private static MergeAnalysisResult Analyze(GameObject root, IPlatformAnimatorBindings bindings = null)
        {
            bindings ??= VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            Assert.That(graph, Is.Not.Null, "fixture precondition: the animation graph must enumerate");
            var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            return MergeAnalysis.Analyze(
                root,
                graph,
                bindings,
                MergePass.SettingsOf(optimizer),
                MergePass.CaptureD4rk(root, bindings, AmuseBuildPath.NonPlayNdmfBuild));
        }

        private static string Describe(MergeAnalysisResult analysis, MergeGroupPlan group)
        {
            return group.Mode + " " + string.Join(
                " ",
                group.UseIndices.Select(index =>
                    analysis.Uses[index].RendererPath + analysis.Uses[index].SlotIndex));
        }

        private static string Describe(MergeUseRefusalRecord record)
        {
            return record.Renderer.name + record.SlotIndex + " " + record.Refusal;
        }
    }
}
