using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Alrauna.Amuse.Tests.Editor.DryRun
{
    /// <summary>
    /// The inspector merge view. It runs the merge analysis on the
    /// avatar in the scene, so it must show the groups and refusals a
    /// build of the same avatar shows, and it must change nothing.
    /// Spec section 6.11.
    /// </summary>
    public sealed class MergePreviewTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergePreview";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private System.Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
            _scope.TearDown();
        }

        /// <summary>
        /// --- Falsifier 1: a view that groups or refuses differently
        /// from the build. Slots 0 and 2 are live-equal and merge.
        /// Slot 1 differs in a fallback-visible color and refuses. The
        /// view must show that one group with the same slots and that
        /// one refusal with the same cause as the build. ---
        /// </summary>
        [Test]
        public void ThePreviewShowsTheSameGroupsAsABuildOfTheSameAvatar()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(
                new GameObject("AMUSE merge preview build"));
            AmusePlatformFinishState state = null;
            try
            {
                var component = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var preview = MergePreview.Compute(
                    component, PlatformAlphaSamplingPolicy.DesktopTarget);

                Assert.That(preview.Errored, Is.False);
                Assert.That(preview.BannerSentence, Is.Null,
                    "the preview must run the analysis");
                Assert.That(preview.SlotCount, Is.EqualTo(3));
                Assert.That(preview.MergedSlotCount, Is.EqualTo(2));
                Assert.That(preview.Groups, Has.Count.EqualTo(1));
                Assert.That(
                    preview.Groups[0].Uses.Select(use => use.Slot),
                    Is.EqualTo(new[] { 0, 2 }));
                Assert.That(preview.DirectSlots, Is.EqualTo(1));
                Assert.That(preview.ConditionalSlots, Is.Zero);
                var review = ErrorReport.CaptureErrors(() => AmuseReports.MergeGroupLine(root, 0, preview.Groups[0]));
                Assert.That(review.Single().TheError.ToMessage(), Does.Contain("Review draw order")
                    .And.Contain("Direct slot reduction: 1").And.Contain("Strict fallback"));
                Assert.That(preview.Refusals, Has.Count.EqualTo(1));
                Assert.That(preview.Refusals[0].Refusal,
                    Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));

                var context = AvatarProcessor.ProcessAvatar(
                    root,
                    MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeSlotCount,
                    Is.EqualTo(preview.SlotCount));
                Assert.That(state.MergedUseCount,
                    Is.EqualTo(preview.MergedSlotCount));
                Assert.That(state.MergeGroups, Has.Count.EqualTo(1));
                Assert.That(state.MergeGroups[0].Mode,
                    Is.EqualTo(preview.Groups[0].Mode));
                Assert.That(
                    state.MergeGroups[0].Uses.Select(use => use.Slot),
                    Is.EqualTo(preview.Groups[0].Uses.Select(use => use.Slot)));
                Assert.That(state.MergeGroups[0].AddedBytes,
                    Is.EqualTo(preview.Groups[0].AddedBytes));
                Assert.That(state.MergeUseRefusals, Has.Count.EqualTo(1));
                Assert.That(state.MergeUseRefusals[0].SlotIndex,
                    Is.EqualTo(preview.Refusals[0].SlotIndex));
                Assert.That(state.MergeUseRefusals[0].Refusal,
                    Is.EqualTo(preview.Refusals[0].Refusal));
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 2: a view that runs the merge write, or any
        /// step that builds a mesh, a material, a shader, a texture, a
        /// texture array or a clip, or that edits the scene avatar.
        /// The view must leave every count, every slot, the mesh and
        /// the saved scene clean. ---
        /// </summary>
        [Test]
        public void ThePreviewCreatesNoMaterialMeshOrShader()
        {
            var root = NewThreeSlotRoot(
                _scope.CreateSavedSceneRoot("AMUSE merge preview pure"));
            _scope.SaveOwnedScene();
            try
            {
                var component = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var slots = renderer.sharedMaterials;
                var dirtyCounts = DirtyCounts(component, renderer, mesh, slots);
                Assert.That(SceneManager.GetActiveScene().isDirty, Is.False,
                    "fixture precondition: the scene starts clean");
                var before = ObjectCounts();

                var preview = MergePreview.Compute(
                    component, PlatformAlphaSamplingPolicy.DesktopTarget);

                Assert.That(preview.Groups, Has.Count.EqualTo(1),
                    "fixture precondition: the preview must plan a group");
                Assert.That(ObjectCounts(), Is.EqualTo(before),
                    "the preview must create no object");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(mesh));
                Assert.That(mesh.subMeshCount, Is.EqualTo(3));
                Assert.That(
                    DirtyCounts(component, renderer, mesh, slots),
                    Is.EqualTo(dirtyCounts),
                    "the preview must mark no object dirty");
                Assert.That(SceneManager.GetActiveScene().isDirty,
                    Is.False,
                    "the preview must not mark the scene dirty");
            }
            finally
            {
                // The scope closes the owned scene without saving it,
                // which destroys the root. Destroying the root here
                // would only mark that scene dirty.
            }
        }

        // --- fixtures ------------------------------------------------------

        private static Dictionary<string, int> ObjectCounts()
        {
            return new Dictionary<string, int>
            {
                ["Mesh"] = Resources.FindObjectsOfTypeAll<Mesh>().Length,
                ["Material"] =
                    Resources.FindObjectsOfTypeAll<Material>().Length,
                ["Shader"] = Resources.FindObjectsOfTypeAll<Shader>().Length,
                ["Texture"] =
                    Resources.FindObjectsOfTypeAll<Texture>().Length,
                ["Texture2DArray"] =
                    Resources.FindObjectsOfTypeAll<Texture2DArray>().Length,
                ["AnimationClip"] =
                    Resources.FindObjectsOfTypeAll<AnimationClip>().Length,
            };
        }

        private static List<int> DirtyCounts(
            Object component, Object renderer, Object mesh, Material[] slots)
        {
            var counts = new List<int>
            {
                EditorUtility.GetDirtyCount(component),
                EditorUtility.GetDirtyCount(renderer),
                EditorUtility.GetDirtyCount(mesh),
            };
            counts.AddRange(slots.Select(EditorUtility.GetDirtyCount));
            return counts;
        }

        /// <summary>
        /// Makes <paramref name="root"/> an opted in root with merging
        /// on and one renderer of three lilToon 2.4.1 slots. Slots 0
        /// and 2 are live-equal. Slot 1 has another fallback-visible
        /// color.
        /// </summary>
        private GameObject NewThreeSlotRoot(GameObject root)
        {
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
            serialized.FindProperty("_materialMergingEnabled").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var child = new GameObject("body");
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh =
                _scope.Track(NewSplitQuadMesh());
            child.AddComponent<MeshRenderer>().sharedMaterials = new[]
            {
                NewLilToon("preview first", Color.white, 0f),
                NewLilToon("preview third", Color.red, 1f),
                NewLilToon("preview second", Color.white, 1f),
            };
            return root;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material whose second main texture
        /// is off, so its angle is dead and two materials that differ
        /// only in it are live-equal.
        /// </summary>
        private Material NewLilToon(string name, Color color, float deadAngle)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            var material = _scope.Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", deadAngle);
            return material;
        }

        /// <summary>The unit quad as one triangle per submesh.</summary>
        private static Mesh NewSplitQuadMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.right + Vector3.up,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
            };
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
            mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            mesh.SetTriangles(new[] { 0, 3, 1 }, 2);
            return mesh;
        }

        // --- Falsifier 8: replacing one swap target leaves all default materials unchanged. ---
        [Test]
        public void ArtistPolicyInvalidatesPreviewsWhenAnExistingSwapTargetsProtectedMaterial()
        {
            var root = NewThreeSlotRoot(new GameObject("Curve preview"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var protectedMaterial = NewLilToon("protected", Color.blue, 0);
                var ordinary = NewLilToon("ordinary", Color.blue, 0);
                using var serialized = new SerializedObject(settings);
                var references = serialized.FindProperty("_protectedMaterials");
                references.arraySize = 1;
                references.GetArrayElementAtIndex(0).objectReferenceValue = protectedMaterial;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var clip = _scope.Track(new AnimationClip { name = "Swap" });
                void Swap(Material target) => AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[2]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = target } });
                Swap(ordinary);
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                var buildTarget = PlatformAlphaSamplingPolicy.DesktopTarget;
                var merge = MergePreview.InputKey(settings, buildTarget);
                var atlas = AtlasPreview.InputKey(settings, buildTarget);
                Assert.That(MergePreview.Compute(settings, buildTarget).Refusals.Any(
                    r => r.Refusal == MergeUseRefusal.ArtistPolicy), Is.False);
                Swap(protectedMaterial);
                Assert.That(MergePreview.Compute(settings, buildTarget).Refusals.Any(
                    r => r.Refusal == MergeUseRefusal.ArtistPolicy), Is.True);
                Assert.That(MergePreview.InputKey(settings, buildTarget), Is.Not.EqualTo(merge));
                Assert.That(AtlasPreview.InputKey(settings, buildTarget), Is.Not.EqualTo(atlas));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(0, 0)]
        [TestCase(1, 2)]
        public void RetainedSelectionChargesStockCloneWhenColliderKeepsOriginal(int allowance, int merged)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(new GameObject("Retained stock mesh"));
            AmusePlatformFinishState state = null;
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_extraMemoryMegabytes\":" + allowance + "}", optimizer);
                var mesh = root.GetComponentInChildren<MeshFilter>().sharedMesh;
                var owner = root.AddComponent<MeshCollider>();
                owner.sharedMesh = mesh;
                var preview = MergePreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget);
                Assert.That(preview.MergedSlotCount, Is.EqualTo(merged));
                if (merged == 0)
                    Assert.That(preview.Refusals.Count(r => r.Refusal == MergeUseRefusal.ExtraMemoryBudget), Is.EqualTo(2));
                else
                    Assert.That(preview.Groups.Single().AddedBytes, Is.EqualTo(4 * 20 + 9 * 2));
                var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.MergedUseCount, Is.EqualTo(merged));
                Assert.That(owner.sharedMesh, Is.SameAs(mesh));
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(1, 1)]
        [TestCase(2, 3)]
        public void RetainedSelectionCanPreferNoBakeToAFullChainIncrease(int objective, int expected)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                JsonUtility.FromJsonOverwrite("{\"_selectionObjective\":" + objective + "}", settings.targetObject);
                settings.Update();
                settings.FindProperty("_bakeNativeTextures").boolValue = true;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_UseBacklight", 1);
                    slots[i].SetColor("_BacklightColor", Color.red);
                    var tex = _scope.Track(new Texture2D(1, 1, TextureFormat.RGBA32, false, true));
                    tex.SetPixels32(new[] { new Color32(120, (byte)i, 80, 255) });
                    tex.Apply(false);
                    slots[i].SetTexture("_BacklightColorTex", tex);
                }
            }, expected, expected);
        }

        // --- Falsifier 21: renderer-local planning misses three independent
        // pairs. Sharing their materials must not claim three fewer draws. ---
        [TestCase(0, 0, false, 0)]
        [TestCase(1, 0, false, 3)]
        [TestCase(1, 3, false, 0)]
        [TestCase(2, 3, false, 3)]
        [TestCase(2, 3, true, 0)]
        public void AvatarWideConsolidationRespectsLocalQualityAndIsolation(
            int quality, int difference, bool isolate, int expected)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(new GameObject("Consolidation"));
            AmusePlatformFinishState state = null;
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizationQuality\":" + quality +
                    ",\"_approximateLighting\":" + (difference == 0 ? "false" : "true") +
                    ",\"_lightingToleranceSteps\":2}", settings);
                var first = root.GetComponentInChildren<MeshRenderer>();
                var child = new GameObject("other");
                child.transform.SetParent(root.transform);
                child.AddComponent<MeshFilter>().sharedMesh = _scope.Track(NewSplitQuadMesh());
                var second = child.AddComponent<MeshRenderer>();
                if (isolate)
                    JsonUtility.FromJsonOverwrite("{\"_isolatedGroup\":2}",
                        child.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                var colors = new[] { Color.red, Color.green, Color.blue };
                var a = colors.Select(c => NewLilToon("a", c, 0)).ToArray();
                var b = colors.Select(c => NewLilToon("b", c, 0)).ToArray();
                foreach (var m in a) m.SetFloat("_MonochromeLighting", 0);
                foreach (var m in b) m.SetFloat("_MonochromeLighting", difference / 255f);
                first.sharedMaterials = a;
                second.sharedMaterials = b;
                var preview = MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget, out var plan);
                Assert.That(preview.DirectSlots + preview.ConditionalSlots, Is.Zero);
                Assert.That(plan?.ChangeCount ?? 0, Is.EqualTo(expected));
                Assert.That(first.sharedMaterials, Is.EqualTo(a));
                Assert.That(second.sharedMaterials, Is.EqualTo(b));
                if (expected > 0)
                    Assert.That(plan.Lines.Last(), Does.Contain("body").And.Contain("other"));

                var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.MergedUseCount, Is.Zero);
                var left = first.sharedMaterials;
                var right = second.sharedMaterials;
                Assert.That(left.Intersect(right).Count(), Is.EqualTo(expected));
                for (var i = 0; i < colors.Length; i++)
                {
                    Assert.That(left[i].GetColor("_Color"), Is.EqualTo(colors[i]));
                    Assert.That(right[i].GetColor("_Color"), Is.EqualTo(colors[i]));
                    Assert.That(a[i].GetFloat("_MonochromeLighting"), Is.Zero);
                    Assert.That(b[i].GetFloat("_MonochromeLighting"), Is.EqualTo(difference / 255f));
                    if (expected > 0)
                        Assert.That(left[i].GetFloat("_MonochromeLighting"),
                            Is.EqualTo(difference / 510f).Within(0.00001f));
                }
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false, 1, 6, 0)]
        [TestCase(true, 1, 3, 0)]
        [TestCase(true, 2, 6, 0)]
        [TestCase(false, 1, 6, 1)]
        [TestCase(true, 2, 6, 2)]
        public void RetainedSelectionSharesARealNativeOutputAcrossRenderersAtTheLimit(
            bool isolate, int allowance, int merged, int quality)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(new GameObject("Shared output"));
            AmusePlatformFinishState state = null;
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizationQuality\":" + quality + "}", settings);
                JsonUtility.FromJsonOverwrite("{\"_extraMemoryMegabytes\":" + allowance + ",\"_bakeNativeTextures\":true}", settings);
                var first = root.GetComponentInChildren<MeshRenderer>();
                var child = new GameObject("other");
                child.transform.SetParent(root.transform);
                child.AddComponent<MeshFilter>().sharedMesh = _scope.Track(NewSplitQuadMesh());
                var second = child.AddComponent<MeshRenderer>();
                if (isolate)
                {
                    JsonUtility.FromJsonOverwrite("{\"_isolatedGroup\":1}", first.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                    JsonUtility.FromJsonOverwrite("{\"_isolatedGroup\":2}", second.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                }
                var tex = _scope.Track(new Texture2D(512, 512, TextureFormat.RGBA32, false, true));
                tex.SetPixels32(Enumerable.Repeat(new Color32(90, 0, 0, 255), 512 * 512).ToArray());
                tex.Apply(false);
                foreach (var renderer in new[] { first, second })
                {
                    var slots = new Material[3];
                    for (var i = 0; i < slots.Length; i++)
                    {
                        slots[i] = NewLilToon("slot", Color.white, 0);
                        slots[i].SetFloat("_UseBacklight", 1);
                        slots[i].SetColor("_BacklightColor", i == 0 ? Color.red : i == 1 ? Color.magenta : new Color(1, 1, 0));
                        slots[i].SetTexture("_BacklightColorTex", tex);
                    }
                    renderer.sharedMaterials = slots;
                }
                var preview = MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget);
                Assert.That(preview.MergedSlotCount, Is.EqualTo(merged));
                var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.NativeAddedBytes, Is.EqualTo(allowance * 1_048_576));
                Assert.That(state.MergedUseCount, Is.EqualTo(merged));
                Assert.That(first.sharedMaterial == second.sharedMaterial, Is.EqualTo(quality > 0 && !isolate));
                var output = first.sharedMaterial.GetTexture("_BacklightColorTex");
                Assert.That(output, Is.Not.SameAs(tex));
                var other = second.sharedMaterial.GetTexture("_BacklightColorTex");
                Assert.That(other == output, Is.EqualTo(!isolate));
                Assert.That(other == tex, Is.EqualTo(merged == 3));
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 6: a child quality choice cannot grant a denied operation. ---
        [TestCase(false, false, 3)]
        [TestCase(true, false, 1)]
        [TestCase(true, true, 3)]
        public void ArtistPolicyRequiresDeliberateRelaxationAndHonorsInheritedExclusions(
            bool relax, bool prohibit, int count)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = 2;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                var optimizer = (Alrauna.Amuse.Runtime.AmuseAvatarOptimizer)settings.targetObject;
                var renderer = optimizer.GetComponentInChildren<Renderer>();
                var parent = optimizer.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
                JsonUtility.FromJsonOverwrite("{\"_quality\":1,\"_excludeApproximation\":" +
                    (prohibit ? "true" : "false") + "}", parent);
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var merge = MergePreview.InputKey(optimizer, target);
                var atlas = AtlasPreview.InputKey(optimizer, target);
                var play = PlayModeBuildStore.ComputePolicyFingerprint(optimizer, target);
                var child = renderer.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
                JsonUtility.FromJsonOverwrite("{\"_quality\":3,\"_relaxQuality\":" +
                    (relax ? "true" : "false") + "}", child);
                Assert.That(MergePreview.InputKey(optimizer, target), Is.Not.EqualTo(merge));
                Assert.That(AtlasPreview.InputKey(optimizer, target), Is.Not.EqualTo(atlas));
                Assert.That(PlayModeBuildStore.ComputePolicyFingerprint(optimizer, target), Is.Not.EqualTo(play));
                for (var i = 0; i < slots.Length; i++)
                    slots[i].SetFloat("_MonochromeLighting", 0.25f + i / 128f);
            }, count, count);
        }

        // --- Falsifier 7: a shared material that cannot be released swallows an independent pair. ---
        [Test]
        public void ArtistPolicyKeepsASharedInputWithoutLosingUnrelatedNativeSavings()
        {
            Renderer protectedRenderer = null;
            Material retained = null;
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = 2;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                for (var i = 0; i < slots.Length; i++)
                    slots[i].SetFloat("_MonochromeLighting", 0.25f + i / 128f);
                var child = new GameObject("Retained");
                child.transform.SetParent(((Component)settings.targetObject).transform);
                child.AddComponent<MeshFilter>().sharedMesh = _scope.Track(NewSplitQuadMesh());
                protectedRenderer = child.AddComponent<MeshRenderer>();
                retained = protectedRenderer.sharedMaterial = slots[2];
                JsonUtility.FromJsonOverwrite("{\"_protect\":true}",
                    child.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
            }, 2, 2, result =>
            {
                Assert.That(protectedRenderer.sharedMaterial, Is.SameAs(retained));
                Assert.That(result[1], Is.SameAs(retained));
                Assert.That(result[0].GetFloat("_MonochromeLighting"), Is.EqualTo(0.25f + 1f / 256f));
            });
        }

        [TestCase(false, 3)]
        [TestCase(true, 1)]
        public void ArtistPolicyExcludesOnlyTheSelectedShaderFamily(bool poi, int count)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_normalizeExact").boolValue = true;
                var exclude = settings.FindProperty("_excludeLilToon");
                Assert.That(exclude, Is.Not.Null);
                exclude.boolValue = true;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_ShadowMaskType", 0f);
                    slots[i].SetFloat("_ShadowFlatBorder", i * 0.25f);
                }
            }, count, count);
        }

        // --- Falsifier 2: a chain of nearby values hides excessive error at one end. ---
        [TestCase(0, 2, 3)]
        [TestCase(1, 2, 2)]
        [TestCase(2, 2, 1)]
        [TestCase(2, 0, 3)]
        [TestCase(3, 2, 3)]
        [TestCase(2, 256, 3)]
        public void EveryOriginalMustFitTheExplicitLightingLimit(int quality, int steps, int count)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = steps;
                settings.FindProperty("_normalizationQuality").intValue = quality;
                for (var i = 0; i < slots.Length; i++)
                    slots[i].SetFloat("_MonochromeLighting", 0.25f + i / 128f);
            }, count, count, materials =>
            {
                if (count == 1)
                    Assert.That(materials[0].GetFloat("_MonochromeLighting"), Is.EqualTo(0.25f + 1f / 128f));
            });
        }

        // --- Falsifier 3: dismiss a live control or require merging to normalize. ---
        [TestCase(false, true, 1, 1)]
        [TestCase(true, true, 1, 1)]
        [TestCase(true, false, 3, 1)]
        public void InactiveMaskControlsCanShareAStockMaterial(bool poi, bool merge, int count, int unique)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_materialMergingEnabled").boolValue = merge;
                settings.FindProperty("_normalizeExact").boolValue = true;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_ShadowMaskType", 0f);
                    slots[i].SetFloat("_ShadowFlatBorder", i * 0.25f);
                }
            }, count, unique);
        }

        // --- Falsifier 4: match only the first mip or silently spend over budget. ---
        [TestCase(false, false, 1, 1)]
        [TestCase(true, false, 1, 1)]
        [TestCase(false, true, 1, 2)]
        [TestCase(false, false, 0, 3)]
        public void BinaryTintUsesOneNativeTextureOnlyWhenTheFullResultFits(
            bool poi, bool changeMip, int budget, int count)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_bakeNativeTextures").boolValue = true;
                settings.FindProperty("_extraMemoryMegabytes").intValue = budget;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1f);
                    if (poi) slots[i].EnableKeyword("POI_BACKLIGHT");
                    slots[i].SetColor("_BacklightColor", Color.red);
                    var tex = _scope.Track(new Texture2D(2, 2, TextureFormat.RGBA32, true, true));
                    var c = new Color32(120, (byte)(10 + i), 80, 255);
                    tex.SetPixels32(new[] { c, c, c, c });
                    if (changeMip && i == 0) c.r = 50;
                    tex.SetPixels32(new[] { c }, 1);
                    tex.Apply(false);
                    slots[i].SetTexture("_BacklightColorTex", tex);
                }
            }, count, count, materials =>
            {
                if (count == 3) return;
                var baked = materials.Single(m => m.GetColor("_BacklightColor").Equals(Color.white));
                var output = (Texture2D)baked.GetTexture("_BacklightColorTex");
                Assert.That(output.mipmapCount, Is.EqualTo(2));
                Assert.That(baked.GetColor("_BacklightColor"), Is.EqualTo(Color.white));
                Assert.That(output.GetPixels32(1)[0], Is.EqualTo(new Color32(120, 0, 0, 255)));
            });
        }

        // --- Falsifier 5: flattening a red mask also changes the other channels. ---
        [TestCase(false)]
        [TestCase(true)]
        public void AShadowBakeLeavesGreenBlueAndAlphaIntact(bool poi)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_bakeNativeTextures").boolValue = true;
                settings.FindProperty("_extraMemoryMegabytes").intValue = 1;
                for (var i = 0; i < slots.Length; i++)
                {
                    var m = slots[i];
                    m.SetFloat("_ShadowMaskType", 0);
                    if (poi)
                    {
                        foreach (var keyword in m.shaderKeywords)
                            if (keyword.StartsWith("_LIGHTINGMODE_", System.StringComparison.Ordinal))
                                m.DisableKeyword(keyword);
                        m.SetFloat("_LightingMode", 1);
                        m.SetFloat("_ShadingEnabled", 1);
                        m.EnableKeyword("VIGNETTE_MASKED");
                        m.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
                    }
                    else m.SetFloat("_UseShadow", 1);
                    m.SetFloat("_ShadowStrength", 0);
                    var tex = _scope.Track(new Texture2D(1, 1, TextureFormat.RGBA32, false, true));
                    tex.SetPixels32(new[] { new Color32((byte)(40 + i), 87, 93, 127) });
                    tex.Apply(false);
                    m.SetTexture("_ShadowStrengthMask", tex);
                }
            }, 1, 1, materials =>
            {
                Assert.That(materials[0].GetFloat("_ShadowStrength"), Is.EqualTo(1));
                var output = (Texture2D)materials[0].GetTexture("_ShadowStrengthMask");
                Assert.That(output.GetPixels32()[0], Is.EqualTo(new Color32(0, 87, 93, 127)));
            });
        }

        // --- Falsifier 6: an animated or overridden mask switch invalidates dead settings. ---
        [Test]
        public void ABlockCanMakeTheInactiveMaskLive()
        {
            ExerciseNative(true, (settings, slots) =>
            {
                settings.FindProperty("_normalizeExact").boolValue = true;
                var block = new MaterialPropertyBlock();
                block.SetFloat("_ShadowMaskType", 1);
                ((Component)settings.targetObject).GetComponentInChildren<Renderer>().SetPropertyBlock(block);
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_ShadowMaskType", 0f);
                    slots[i].SetFloat("_ShadowFlatBorder", i * 0.25f);
                }
            }, 3, 3);
        }

        // --- Falsifier 7: spending a texture when a stock merge already suffices. ---
        [Test]
        public void SharedTintAndImageNeedNoBakedCopy()
        {
            var tex = _scope.Track(new Texture2D(2, 2, TextureFormat.RGBA32, false, true));
            tex.SetPixels(Enumerable.Repeat(Color.white, 4).ToArray());
            tex.Apply(false);
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_bakeNativeTextures").boolValue = true;
                settings.FindProperty("_extraMemoryMegabytes").intValue = 8;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_UseBacklight", 1f);
                    slots[i].SetColor("_BacklightColor", Color.red);
                    slots[i].SetTexture("_BacklightColorTex", tex);
                    slots[i].SetFloat("_UseMain2ndTex", 0f);
                    slots[i].SetFloat("_Main2ndTexAngle", i);
                }
            }, 1, 1, result =>
            {
                Assert.That(result[0].GetTexture("_BacklightColorTex"), Is.SameAs(tex));
                Assert.That(result[0].GetColor("_BacklightColor"), Is.EqualTo(Color.red));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangedRetentionOrConsentBlocksBeforeReplacingAnyMaterial(bool changeConsent)
        {
            var root = NewThreeSlotRoot(new GameObject("Native guard"));
            var owned = new HashSet<Object>();
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var originals = renderer.sharedMaterials;
                for (var i = 0; i < originals.Length; i++)
                {
                    originals[i].SetColor("_Color", Color.white);
                    originals[i].SetFloat("_Main2ndTexAngle", 0f);
                    originals[i].SetFloat("_MonochromeLighting", i / 128f);
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite(
                    "{\"_approximateLighting\":true,\"_lightingToleranceSteps\":3,\"_normalizationQuality\":2}",
                    optimizer);
                var plan = MergePass.NativeOf(optimizer, graph, bindings);
                Assert.That(plan.Lines.Single(), Does.Contain("_MonochromeLighting"));
                if (!changeConsent)
                {
                    var neighbor = new GameObject("Another renderer");
                    neighbor.transform.SetParent(root.transform);
                    neighbor.AddComponent<MeshRenderer>().sharedMaterial = originals[1];
                }
                Assert.Throws<System.InvalidOperationException>(() =>
                    plan.Apply(root, bindings, owned, () => !changeConsent));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(owned, Is.Empty);
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void Shadow(Material material, bool poi)
        {
            material.SetFloat("_ShadowMaskType", 0);
            if (!poi)
            {
                material.SetFloat("_UseShadow", 1);
                return;
            }
            foreach (var keyword in material.shaderKeywords)
                if (keyword.StartsWith("_LIGHTINGMODE_", System.StringComparison.Ordinal))
                    material.DisableKeyword(keyword);
            material.SetFloat("_LightingMode", 1);
            material.SetFloat("_ShadingEnabled", 1);
            material.EnableKeyword("VIGNETTE_MASKED");
            material.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
        }

        [TestCase(false, false, 1)]
        [TestCase(true, false, 1)]
        [TestCase(true, true, 2)]
        [TestCase(false, true, 2)]
        public void SemanticUniformShadowChecksEveryMipAndReleasesOnlyTheBinding(bool poi, bool hotMip, int count)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_normalizeExact").boolValue = true;
                settings.FindProperty("_extraMemoryMegabytes").intValue = 0;
                for (var i = 0; i < slots.Length; i++)
                {
                    var m = slots[i];
                    Shadow(m, poi);
                    m.SetFloat("_ShadowStrength", i == 0 ? 0 : 1);
                    if (i == 0) continue;
                    var map = _scope.Track(new Texture2D(4, 4, TextureFormat.RGBA32, true, true));
                    map.SetPixels(Enumerable.Repeat(Color.black, 16).ToArray());
                    map.Apply();
                    if (hotMip && i == 2)
                    {
                        map.SetPixel(0, 0, Color.red, 1);
                        map.Apply(false);
                    }
                    m.SetTexture("_ShadowStrengthMask", map);
                }
            }, count, count, result =>
            {
                Assert.That(result[0].GetTexture("_ShadowStrengthMask"), Is.Null);
                Assert.That(result[0].GetFloat("_ShadowStrength"), Is.Zero);
                if (hotMip) Assert.That(result[1].GetTexture("_ShadowStrengthMask"), Is.Not.Null);
            }, compareExact: true);
        }

        [TestCase(false, 2, 2)]
        [TestCase(true, 2, 2)]
        [TestCase(false, 4, 1)]
        [TestCase(true, 4, 1)]
        [TestCase(false, 0, 3)]
        public void SemanticLightingAndShadowSpendOneBudgetPerOriginal(bool poi, int steps, int count)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = steps;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                settings.FindProperty("_maskToleranceSteps").intValue = steps;
                for (var i = 0; i < slots.Length; i++)
                {
                    Shadow(slots[i], poi);
                    slots[i].SetFloat(poi ? "_LightingMonochromatic" : "_MonochromeLighting", i / 128f);
                    slots[i].SetFloat("_ShadowStrength", 0.5f + i / 128f);
                }
            }, count, count, result =>
            {
                if (count == 1)
                    Assert.That(result[0].GetFloat("_ShadowStrength"), Is.EqualTo(0.5f + 1f / 128f));
            });
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SemanticCenterSpendsOnlyTheRemainingErrorOnEachAxis(bool poi)
        {
            // Extrema midpoint (4,4) is 8 steps from the first use.
            // (3,3) in 1/256 units is 6 steps from each original.
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = 6;
                settings.FindProperty("_maskToleranceSteps").intValue = 6;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                for (int i = 0; i < slots.Length; i++)
                {
                    Shadow(slots[i], poi);
                    slots[i].SetFloat(poi ? "_LightingMonochromatic" : "_MonochromeLighting",
                        (i == 1 ? 8 : i == 2 ? 4 : 0) / 256f);
                    slots[i].SetFloat("_ShadowStrength", (i == 1 ? 4 : i == 2 ? 8 : 0) / 256f);
                }
            }, 1, 1, result =>
            {
                Assert.That(result[0].GetFloat("_ShadowStrength"), Is.EqualTo(3f / 256f));
                Assert.That(result[0].GetFloat(poi ? "_LightingMonochromatic" : "_MonochromeLighting"),
                    Is.EqualTo(3f / 256f));
            }, legacyPoi: poi);
        }

        [Test]
        public void SemanticHdrPermissionCannotSilentlyIncludeAnSdrInput()
        {
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_hdrIntensitySteps").intValue = 20;
                settings.FindProperty("_hdrChromaSteps").intValue = 20;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_UseBacklight", 1);
                    slots[i].SetColor("_BacklightColor", new Color(1 + i / 64f, 0.2f, 0.3f, 1));
                }
            }, 2, 2, result => Assert.That(result[0].GetColor("_BacklightColor").r, Is.EqualTo(1)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SemanticNeutralMapsCanCollapseEvenWithoutAnUnboundPeer(bool poi)
        {
            ExerciseNative(poi, (settings, slots) =>
            {
                settings.FindProperty("_normalizeExact").boolValue = true;
                foreach (var material in slots)
                {
                    Shadow(material, poi);
                    material.SetFloat("_ShadowStrength", 0.5f);
                    var map = _scope.Track(new Texture2D(1, 1, TextureFormat.RGBA32, false, true));
                    map.SetPixel(0, 0, Color.white);
                    map.Apply();
                    material.SetTexture("_ShadowStrengthMask", map);
                }
            }, 1, 1, result =>
            {
                Assert.That(result[0].GetTexture("_ShadowStrengthMask"), Is.Null);
                Assert.That(result[0].GetFloat("_ShadowStrength"), Is.EqualTo(0.5f));
            }, compareExact: true, legacyPoi: poi);
        }

        [TestCase("_MainTex", 1)]
        [TestCase("_ShadowStrengthMask", 3)]
        public void SemanticTextureCurvesBlockOnlyTheirDependentProofs(string texture, int count)
        {
            var root = NewThreeSlotRoot(new GameObject("Texture writer"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizeExact\":true}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                var clip = _scope.Track(new AnimationClip { name = "Texture" });
                var binding = EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "material." + texture);
                AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
                {
                    new ObjectReferenceKeyframe { time = 0, value = Texture2D.blackTexture }
                });
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    slots[i].SetFloat("_ShadowStrengthMaskLOD", i * 0.25f);
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.Projected.All(slot => slot.Use == null), Is.True, "stock binding gate remains closed");
                plan.Apply(root, bindings, new HashSet<Object>(), () => true);
                Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(count));
                Assert.That(AnimationUtility.GetObjectReferenceCurve(clip, binding).Single().value, Is.SameAs(Texture2D.blackTexture));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase("_Color", 1)]
        [TestCase("_ShadowMaskType", 3)]
        [TestCase("_ShadowFlatBorder", 3)]
        public void SemanticOnlyDependentOverridesBlockAnInactiveInput(string property, int count)
        {
            ExerciseNative(true, (settings, slots) =>
            {
                settings.FindProperty("_normalizeExact").boolValue = true;
                settings.FindProperty("_materialMergingEnabled").boolValue = false;
                var block = new MaterialPropertyBlock();
                if (property == "_Color") block.SetColor(property, Color.red);
                else block.SetFloat(property, 1);
                ((Component)settings.targetObject).GetComponentInChildren<Renderer>().SetPropertyBlock(block);
                for (var i = 0; i < slots.Length; i++)
                    slots[i].SetFloat("_ShadowFlatBorder", i * 0.25f);
            }, 3, count);
        }

        [TestCase("_Color.r", 1)]
        [TestCase("_ShadowMaskType", 3)]
        public void SemanticDefaultsCanShareWithoutRewritingSwapsOrUnrelatedCurves(string control, int count)
        {
            var root = NewThreeSlotRoot(new GameObject("Defaults and swaps"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizeExact\":true,\"_materialMergingEnabled\":false}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                var target = NewLilToon("unchanged swap", Color.cyan, 0);
                var clip = _scope.Track(new AnimationClip { name = "Sparse" });
                var swap = EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[0]");
                AnimationUtility.SetObjectReferenceCurve(clip, swap,
                    new[] { new ObjectReferenceKeyframe { time = 1, value = target } });
                clip.SetCurve("body", typeof(MeshRenderer), "material." + control, AnimationCurve.Linear(0, 0, 1, 1));
                _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    slots[i].SetFloat("_ShadowMaskType", 0);
                    slots[i].SetFloat("_ShadowFlatBorder", i * 0.25f);
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                plan.Apply(root, bindings, new HashSet<Object>(), () => true);
                Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(count));
                Assert.That(AnimationUtility.GetObjectReferenceCurve(clip, swap).Single().value, Is.SameAs(target));
                Assert.That(target.GetColor("_Color"), Is.EqualTo(Color.cyan));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase("roughness", 1)]
        [TestCase("normal", 1)]
        [TestCase("display", 1)]
        [TestCase("hdr", 1)]
        [TestCase("alpha", 3)]
        public void SemanticLilToonUsesTheReviewedResponseAndNeverAColorAlpha(string response, int count)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_roughnessToleranceSteps").intValue = 6;
                settings.FindProperty("_normalToleranceDegrees").intValue = 3;
                settings.FindProperty("_displayToleranceSteps").intValue = 12;
                settings.FindProperty("_hdrIntensitySteps").intValue = 20;
                settings.FindProperty("_hdrChromaSteps").intValue = 10;
                settings.FindProperty("_normalizationQuality").intValue = 2;
                var normal = _scope.Track(new Texture2D(1, 1, TextureFormat.RGBA32, false, true));
                normal.SetPixel(0, 0, new Color(0.75f, 0.5f, 1, 1));
                normal.Apply();
                for (var i = 0; i < slots.Length; i++)
                {
                    var m = slots[i];
                    if (response == "roughness")
                    {
                        m.SetFloat("_UseReflection", 1);
                        m.SetFloat("_GSAAStrength", 0);
                        m.SetFloat("_Smoothness", 0.875f + i / 16f);
                    }
                    else if (response == "normal")
                    {
                        m.SetFloat("_UseBump2ndMap", 1);
                        m.SetTexture("_Bump2ndMap", normal);
                        m.SetFloat("_Bump2ndScale", 0.5f + i / 16f);
                    }
                    else
                    {
                        m.SetFloat("_UseBacklight", 1);
                        m.SetColor("_BacklightColor", new Color((response == "hdr" ? 2 : 0.5f) + i / 64f,
                            0.5f, 0.5f, response == "alpha" ? i / 8f : 1));
                    }
                }
            }, count, count, result =>
            {
                if (response == "roughness")
                    Assert.That(result[0].GetFloat("_Smoothness"), Is.EqualTo(0.91161165f).Within(1e-6));
            });
        }

        [TestCase(LilToonSourceAttestation.SupportedShaderGuid)]
        [TestCase(Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiSourceAttestation.CanonicalShaderGuid)]
        [TestCase(Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiSourceAttestation.TenZeroMainShaderGuid)]
        public void SemanticFallbackQualificationCountsWritableSlotsButCannotChangeTheAvatar(string guid)
        {
            var root = NewThreeSlotRoot(new GameObject("Fallback qualification"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizeExact\":true}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
                var slots = Enumerable.Range(0, 3).Select(_ => _scope.Track(new Material(shader))).ToArray();
                renderer.sharedMaterials = slots;
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                for (var i = 0; i < slots.Length; i++)
                {
                    slots[i].SetOverrideTag("VRCFallback", "toonstandard");
                    slots[i].EnableKeyword("USE_RIMLIGHT");
                    slots[i].SetFloat("_ShadowFlatBorder", 0.1f * i);
                    slots[i].SetColor("_RimColor", i == 2 ? Color.blue : Color.red);
                }
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var strict = MergePass.NativeOf(settings, graph, bindings);
                var practical = MergePass.NativeOf(settings, graph, bindings, practicalStudy: true);
                Assert.That(strict.Selection.DirectSlots, Is.EqualTo(1));
                Assert.That(practical.Selection.DirectSlots, Is.EqualTo(2));
                Assert.Throws<System.InvalidOperationException>(() =>
                    practical.Apply(root, bindings, new HashSet<Object>(), () => true));
                slots[2].SetColor("_Color", Color.green);
                Assert.That(MergePass.NativeOf(settings, graph, bindings, practicalStudy: true)
                    .Selection.DirectSlots, Is.EqualTo(1), "base appearance is never secondary");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                // Falsify the tempting claim that an inactive native rim
                // makes the same-named fallback color irrelevant.
                var fallbackShader = Shader.Find("VRChat/Mobile/Toon Standard");
                Assert.That(fallbackShader, Is.Not.Null);
                var fallback = _scope.Track(new Material(fallbackShader));
                fallback.EnableKeyword("USE_RIMLIGHT");
                fallback.SetFloat("_RimIntensity", 1);
                fallback.SetFloat("_RimRange", 1);
                fallback.SetColor("_Color", Color.black);
                renderer.GetComponent<MeshFilter>().sharedMesh.RecalculateNormals();
                renderer.sharedMaterials = new[] { fallback, fallback, fallback };
                fallback.SetColor("_RimColor", slots[0].GetColor("_RimColor"));
                var red = AtlasEndToEndTests.RenderQuad(renderer);
                fallback.SetColor("_RimColor", slots[2].GetColor("_RimColor"));
                var blue = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(red.Any(pixel => pixel.a > 0 && pixel.r > pixel.b), Is.True);
                Assert.That(blue.Any(pixel => pixel.a > 0 && pixel.b > pixel.r), Is.True);
                Assert.That(red.Select(pixel => pixel.a), Is.EqualTo(blue.Select(pixel => pixel.a)));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SemanticLateSampleOrWriterChangeStopsAssignments(bool writer)
        {
            var root = NewThreeSlotRoot(new GameObject("Recheck"));
            var owned = new HashSet<Object>();
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizeExact\":true}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var originals = renderer.sharedMaterials;
                var map = _scope.Track(new Texture2D(2, 2, TextureFormat.RGBA32, true, true));
                map.SetPixels(Enumerable.Repeat(Color.black, 4).ToArray());
                map.Apply();
                for (int i = 0; i < originals.Length; i++)
                {
                    var material = originals[i];
                    Shadow(material, false);
                    material.SetColor("_Color", Color.white);
                    material.SetFloat("_Main2ndTexAngle", 0);
                    material.SetFloat("_ShadowStrength", i == 0 ? 0 : 1);
                    if (i != 0) material.SetTexture("_ShadowStrengthMask", map);
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.Selection.DirectSlots, Is.EqualTo(2));
                if (writer)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_ShadowStrength", 1);
                    renderer.SetPropertyBlock(block, 1);
                }
                else
                {
                    map.SetPixel(0, 0, Color.white, 1);
                    map.Apply(false);
                }
                Assert.Throws<System.InvalidOperationException>(() => plan.Apply(root, bindings, owned, () => true));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(owned, Is.Empty);
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SemanticReviewColorCenterIsMeasuredAfterConversionAndIndependentOfDuplicates(bool hdr)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                settings.FindProperty("_normalizationQuality").intValue = 2;
                settings.FindProperty("_normalizeExact").boolValue = true;
                settings.FindProperty(hdr ? "_hdrIntensitySteps" : "_displayToleranceSteps").intValue = hdr ? 168 : 32;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetFloat("_ShadowFlatBorder", i / 8f);
                    slots[i].SetFloat("_UseBacklight", 1);
                    float v = hdr ? (i == 2 ? 4 : 2) : (i == 2 ? 0.125f : 0);
                    slots[i].SetColor("_BacklightColor", new Color(v, v, v, 0.75f));
                }
            }, 1, 1, result =>
            {
                var tint = result[0].GetColor("_BacklightColor");
                Assert.That(tint.a, Is.EqualTo(0.75f));
                Assert.That(tint.r, hdr ? Is.InRange(2.48f, 2.55f) : Is.InRange(0.021f, 0.026f));
            });
        }

        [TestCase("nonuniform")]
        [TestCase("unsupported texture")]
        [TestCase("dynamic writer")]
        [TestCase("shader capability")]
        [TestCase("cumulative limit")]
        public void SemanticReviewRefusalNamesTheAffectedSlotAlongsideASuccess(string refusal)
        {
            var root = NewThreeSlotRoot(new GameObject("Review"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizeExact\":true,\"_maskToleranceSteps\":1,\"_normalizationQuality\":2}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    Shadow(slots[i], false);
                    slots[i].SetFloat("_ShadowStrength", i == 0 ? 0 : 1);
                    if (i == 0 || i == 2 && refusal == "cumulative limit") continue;
                    var format = i == 2 && refusal == "unsupported texture" ? TextureFormat.RGB24 : TextureFormat.RGBA32;
                    var map = _scope.Track(new Texture2D(2, 2, format, true, true));
                    map.SetPixels(Enumerable.Repeat(Color.black, 4).ToArray());
                    if (i == 2 && refusal == "nonuniform") map.SetPixel(1, 1, Color.red);
                    map.Apply();
                    slots[i].SetTexture("_ShadowStrengthMask", map);
                }
                if (refusal == "dynamic writer")
                {
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_ShadowMaskType", 1);
                    renderer.SetPropertyBlock(block, 2);
                }
                if (refusal == "shader capability") slots[2].SetFloat("_UseShadow", 0);
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.Projected[0].Use.LiveValueKey, Is.EqualTo(plan.Projected[1].Use.LiveValueKey));
                Assert.That(plan.Projected[2].Use.LiveValueKey, Is.Not.EqualTo(plan.Projected[0].Use.LiveValueKey));
                Assert.That(plan.Lines.Any(line => line.Contains("slot 2") && line.Contains(refusal) &&
                    line.Contains("Shadow")), Is.True, string.Join("; ", plan.Lines));
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void SemanticReviewRepeatedIdenticalColorsAreNotAnApproximation()
        {
            var root = NewThreeSlotRoot(new GameObject("No color difference"));
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_displayToleranceSteps\":32,\"_normalizationQuality\":2}", settings);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var originals = renderer.sharedMaterials;
                foreach (var material in originals)
                {
                    material.SetFloat("_Main2ndTexAngle", 0);
                    material.SetColor("_Color", Color.white);
                    material.SetFloat("_UseBacklight", 1);
                    material.SetColor("_BacklightColor", Color.gray);
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.Selection.Indices, Is.Empty);
                Assert.That(plan.Lines.Any(line => line.Contains("Backlight") && line.Contains("already identical")), Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static void PixelPermissions(SerializedObject settings, bool reduce, bool filter, bool compress,
            bool streaming = false)
        {
            JsonUtility.FromJsonOverwrite("{\"_bakeNativeTextures\":true,\"_allowDownscaling\":" + Flag(reduce) +
                ",\"_allowResampling\":" + Flag(filter) + ",\"_allowRecompression\":" + Flag(compress) +
                ",\"_allowStreamingLoss\":" + Flag(streaming) + "}", settings.targetObject);
            settings.Update();
            string Flag(bool value) => value ? "true" : "false";
        }

        private Texture2D PixelTint(Material material, bool poi, bool mips, int slot, int size = 8)
        {
            material.SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
            if (poi) material.EnableKeyword("POI_BACKLIGHT");
            material.SetColor("_BacklightColor", Color.red);
            var tex = _scope.Track(new Texture2D(size, size, TextureFormat.RGBA32, mips, true)
            {
                wrapModeU = TextureWrapMode.Clamp, wrapModeV = TextureWrapMode.Mirror,
                filterMode = FilterMode.Trilinear, anisoLevel = 2, mipMapBias = -0.5f
            });
            tex.SetPixels32(Enumerable.Repeat(new Color32(255, (byte)(10 + slot), 80, 255), size * size).ToArray());
            tex.Apply();
            material.SetTexture("_BacklightColorTex", tex);
            return tex;
        }

        // --- Falsifier 12: permission to bake is not permission to resize, filter or encode. ---
        [TestCase(false, true, true, false, false, 4, TextureFormat.RGBA32)]
        [TestCase(false, false, true, false, false, 8, TextureFormat.RGBA32)]
        [TestCase(false, false, false, true, false, 8, TextureFormat.RGBA32)]
        [TestCase(false, false, true, true, false, 4, TextureFormat.RGBA32)]
        [TestCase(false, true, false, false, true, 8, TextureFormat.DXT1)]
        [TestCase(true, true, true, false, true, 4, TextureFormat.DXT1)]
        public void VerifiedPixelsIndependentOperationsKeepSamplingAndCoverage(bool poi, bool mips, bool reduce,
            bool filter, bool compress, int width, TextureFormat format)
        {
            Texture2D original = null;
            ExerciseNative(poi, (settings, slots) =>
            {
                PixelPermissions(settings, reduce, filter, compress);
                for (int i = 0; i < slots.Length; i++) original = PixelTint(slots[i], poi, mips, i);
            }, 1, 1, result =>
            {
                var output = (Texture2D)result[0].GetTexture("_BacklightColorTex");
                Assert.That(output.width, Is.EqualTo(width));
                Assert.That(output.height, Is.EqualTo(width));
                Assert.That(output.format, Is.EqualTo(format));
                Assert.That(output.mipmapCount, Is.EqualTo(mips ? (width == 8 ? 4 : 3) : 1));
                Assert.That(output.filterMode, Is.EqualTo(FilterMode.Trilinear));
                Assert.That(output.wrapModeU, Is.EqualTo(TextureWrapMode.Clamp));
                Assert.That(output.wrapModeV, Is.EqualTo(TextureWrapMode.Mirror));
                Assert.That(output.anisoLevel, Is.EqualTo(2));
                Assert.That(output.mipMapBias, Is.EqualTo(-0.5f));
                Assert.That(output.isDataSRGB, Is.False);
                for (int level = 0; level < output.mipmapCount; level++)
                    Assert.That(output.GetPixels32(level).All(p => p.Equals(new Color32(255, 0, 0, 255))), Is.True);
                Assert.That(original.width, Is.EqualTo(8));
                Assert.That(original.format, Is.EqualTo(TextureFormat.RGBA32));
                Assert.That(original.GetPixels32()[0].g, Is.EqualTo(12));
            });
        }

        // --- Falsifier 13: the lower mip is not a proxy for all filtered samples. ---
        [TestCase(false, false, 0, 8)]
        [TestCase(false, false, 2, 4)]
        [TestCase(true, false, 2, 8)]
        [TestCase(false, true, 2, 8)]
        public void VerifiedPixelsCheckMaskMipsAlphaAndPriorLighting(bool alpha, bool lighting, int steps, int width)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, true, false, false);
                settings.FindProperty("_normalizationQuality").intValue = 2;
                settings.FindProperty("_maskToleranceSteps").intValue = steps;
                settings.FindProperty("_approximateLighting").boolValue = lighting;
                settings.FindProperty("_lightingToleranceSteps").intValue = 3;
                for (int i = 0; i < slots.Length; i++)
                {
                    Shadow(slots[i], false);
                    slots[i].SetFloat("_ShadowStrength", 1);
                    if (lighting) slots[i].SetFloat("_MonochromeLighting", i / 128f);
                    var tex = _scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, true));
                    tex.SetPixels32(Enumerable.Repeat(new Color32(128, 0, 0, 255), 64).ToArray());
                    tex.Apply();
                    tex.SetPixel(i, 0, new Color32(126, 0, 0, 255));
                    tex.SetPixels32(new[] { new Color32(127, 0, 0, (byte)(alpha ? 254 : 255)) }, 3);
                    tex.Apply(false);
                    slots[i].SetTexture("_ShadowStrengthMask", tex);
                }
            }, width == 4 ? 1 : 3, width == 4 ? 1 : 3, result =>
            {
                var output = (Texture2D)result[0].GetTexture("_ShadowStrengthMask");
                Assert.That(output.width, Is.EqualTo(width));
                Assert.That(output.GetPixels32(output.mipmapCount - 1)[0].a, Is.EqualTo(alpha ? 254 : 255));
            });
        }

        // --- Falsifier 14: do not accept a decoded lossy result or lose streaming by default. ---
        [TestCase(true, false, 3)]
        [TestCase(true, true, 1)]
        [TestCase(false, false, 1)]
        public void VerifiedPixelsStreamingOverrideStillRejectsLossyTail(bool streaming, bool allow, int count)
        {
            Texture2D original = null;
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, false, false, true, allow);
                for (int i = 0; i < slots.Length; i++)
                {
                    original = PixelTint(slots[i], false, true, i);
                    // BC3 has at most eight alpha codes in a block. Every
                    // encoder must lose at least one of these sixteen.
                    original.SetPixels32(Enumerable.Range(0, 16).Select(n =>
                        new Color32(255, 0, 0, (byte)(120 + n))).ToArray(), 1);
                    original.SetPixels32(new[] { new Color32(121, 0, 0, 203) }, 3);
                    original.Apply(false);
                    if (!streaming) continue;
                    using var data = new SerializedObject(original);
                    data.FindProperty("m_StreamingMipmaps").boolValue = true;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
            }, count, count, result =>
            {
                Assert.That(original.streamingMipmaps, Is.EqualTo(streaming));
                var output = (Texture2D)result[0].GetTexture("_BacklightColorTex");
                Assert.That(output.streamingMipmaps, Is.EqualTo(count != 1));
                Assert.That(output.format, Is.EqualTo(TextureFormat.RGBA32));
                Assert.That(output.GetPixels32(3)[0], Is.EqualTo(new Color32(121, 0, 0, 203)));
                Assert.That(output.GetPixels32(1).Select(p => (int)p.a), Is.EqualTo(Enumerable.Range(120, 16)));
            });
        }

        // --- Falsifier 15: verify disk import against the effective mip chain, not vice versa. ---
        [TestCase(false)]
        [TestCase(true)]
        public void VerifiedPixelsUseVerifiedPngOrEffectiveImportWithoutChangingTheAsset(bool reduced)
        {
            _scope.EnsureTempFolder();
            var path = TempFolder + "/Native.png";
            var root = NewThreeSlotRoot(new GameObject("Disk pixels"));
            var owned = new HashSet<Object>();
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                var input = PixelTint(slots[0], false, false, 0, 64);
                System.IO.File.WriteAllBytes(path, input.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.sRGBTexture = false;
                importer.mipmapEnabled = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = reduced ? 32 : 64;
                importer.isReadable = false;
                importer.SaveAndReimport();
                var disk = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(disk.isReadable, Is.False);
                Assert.That(disk.width, Is.EqualTo(reduced ? 32 : 64));
                var before = AssetDatabase.GetAssetDependencyHash(path);
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    slots[i].SetFloat("_UseBacklight", 1);
                    slots[i].SetColor("_BacklightColor", Color.red);
                    slots[i].SetTexture("_BacklightColorTex", disk);
                }
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_bakeNativeTextures\":true,\"_allowRecompression\":true}", component);
                for (int i = 1; i < slots.Length; i++)
                {
                    var peer = PixelTint(slots[i], false, false, i, disk.width);
                    peer.wrapMode = disk.wrapMode;
                    peer.filterMode = disk.filterMode;
                    peer.anisoLevel = disk.anisoLevel;
                    peer.mipMapBias = disk.mipMapBias;
                    peer.ignoreMipmapLimit = disk.ignoreMipmapLimit;
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(component, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.Lines.Any(x => x.Contains(reduced ? "effective" : "PNG") && x.Contains("3 slots")),
                    Is.True, string.Join("\n", plan.Lines));
                Assert.That(plan.AddedBytes, Is.EqualTo(disk.width * disk.height / 2));
                plan.Apply(root, bindings, owned, () => true);
                Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(1));
                Assert.That(renderer.sharedMaterial.GetTexture("_BacklightColorTex").width, Is.EqualTo(disk.width));
                Assert.That(disk.isReadable, Is.False);
                Assert.That(AssetDatabase.GetAssetDependencyHash(path), Is.EqualTo(before));
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 16: a stale discarded mip must abort the entire prepared output. ---
        [Test]
        public void VerifiedPixelsRefuseLateSourceChangesBeforeReplacingAnySlot()
        {
            var root = NewThreeSlotRoot(new GameObject("Late pixels"));
            var owned = new HashSet<Object>();
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                Texture2D source = null;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    source = PixelTint(slots[i], false, true, i);
                }
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_bakeNativeTextures\":true,\"_allowDownscaling\":true}", component);
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var plan = MergePass.NativeOf(component, CommittedControllerGraph.Enumerate(root, bindings), bindings);
                Assert.That(plan.AddedBytes, Is.EqualTo(84));
                source.SetPixel(2, 2, Color.black);
                source.Apply(false);
                Assert.Throws<System.InvalidOperationException>(() => plan.Apply(root, bindings, owned, () => true));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                Assert.That(owned, Is.Empty);
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        [TestCase(false, 3)]
        [TestCase(true, 1)]
        public void VerifiedPixelsRebuildDifferentMaskTailsOnlyWithResampling(bool resample, int count)
        {
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, false, resample, false);
                settings.FindProperty("_normalizationQuality").intValue = 2;
                settings.FindProperty("_maskToleranceSteps").intValue = 2;
                for (int i = 0; i < slots.Length; i++)
                {
                    Shadow(slots[i], false);
                    slots[i].SetFloat("_ShadowStrength", 1);
                    var tex = _scope.Track(new Texture2D(4, 4, TextureFormat.RGBA32, true, true));
                    tex.SetPixels32(Enumerable.Repeat(new Color32(128, 0, 0, 255), 16).ToArray());
                    tex.Apply();
                    tex.SetPixels32(new[] { new Color32((byte)(127 + i), 0, 0, 255) }, 2);
                    tex.Apply(false);
                    slots[i].SetTexture("_ShadowStrengthMask", tex);
                }
            }, count, count, result =>
            {
                if (!resample) return;
                var output = (Texture2D)result[0].GetTexture("_ShadowStrengthMask");
                Assert.That(output.width, Is.EqualTo(4));
                Assert.That(output.GetPixels32(2)[0].r, Is.EqualTo(128));
            });
        }

        [Test]
        public void VerifiedPixelsReuseUnchangedCompressedBlocksWithoutRecompression()
        {
            Texture2D first = null;
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, false, false, false);
                settings.FindProperty("_extraMemoryMegabytes").intValue = 0;
                for (int i = 0; i < slots.Length; i++)
                {
                    var tex = PixelTint(slots[i], false, true, 0);
                    slots[i].SetColor("_BacklightColor", Color.white);
                    EditorUtility.CompressTexture(tex, TextureFormat.DXT5, TextureCompressionQuality.Normal);
                    tex.Apply(false);
                    first ??= tex;
                }
            }, 1, 1, result =>
            {
                var output = (Texture2D)result[0].GetTexture("_BacklightColorTex");
                Assert.That(output.format, Is.EqualTo(TextureFormat.DXT5));
                Assert.That(output.GetRawTextureData(), Is.EqualTo(first.GetRawTextureData()));
            });
        }

        // --- Falsifier 17: BC1 tail levels still cost one block apiece. ---
        [TestCase(55, false)]
        [TestCase(56, true)]
        public void VerifiedPixelsChargeTheFullEncodingAndRevokeBeforeWriting(int remaining, bool fits)
        {
            var root = NewThreeSlotRoot(new GameObject("Block allowance"));
            var owned = new HashSet<Object>();
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    PixelTint(slots[i], false, true, i);
                }
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_bakeNativeTextures\":true,\"_allowRecompression\":true," +
                    "\"_materialMergingEnabled\":false,\"_extraMemoryMegabytes\":1}", component);
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                string before = MaterialSelection.Inputs(component);
                var plan = MergePass.NativeOf(component, CommittedControllerGraph.Enumerate(root, bindings), bindings,
                    spent: 1048576 - remaining);
                Assert.That(plan.AddedBytes, Is.EqualTo(fits ? 56 : 0));
                if (fits)
                {
                    JsonUtility.FromJsonOverwrite("{\"_allowRecompression\":false}", component);
                    Assert.Throws<System.InvalidOperationException>(() =>
                        plan.Apply(root, bindings, owned, () => MaterialSelection.Inputs(component) == before));
                }
                else
                {
                    Assert.That(plan.Lines.Any(x => x.Contains("56 bytes") && x.Contains("Extra Memory")), Is.True);
                    plan.Apply(root, bindings, owned, () => true);
                }
                Assert.That(owned, Is.Empty);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void VerifiedPixelsMatchNonAdjacentOutputsWithoutChangingTheOddSampler()
        {
            Texture2D odd = null;
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, false, false, true);
                for (int i = 0; i < slots.Length; i++)
                {
                    var texture = PixelTint(slots[i], false, true, i);
                    if (i != 1) continue;
                    odd = texture;
                    odd.wrapModeU = TextureWrapMode.Repeat;
                }
            }, 2, 2, result =>
            {
                var textures = result.Select(m => (Texture2D)m.GetTexture("_BacklightColorTex")).ToArray();
                Assert.That(textures, Does.Contain(odd));
                var encoded = textures.Single(t => t != odd);
                Assert.That(encoded.wrapModeU, Is.EqualTo(TextureWrapMode.Clamp));
                Assert.That(encoded.format, Is.EqualTo(TextureFormat.DXT1));
            });
        }

        // --- Falsifier 18: a common lighting midpoint can overspend one
        // original while the actual minimax choice is feasible. ---
        [Test]
        public void VerifiedPixelsSpendLessLightingOnTheMaskWithTheHotTexel()
        {
            ExerciseNative(false, (settings, slots) =>
            {
                PixelPermissions(settings, true, false, false);
                settings.FindProperty("_normalizationQuality").intValue = 2;
                settings.FindProperty("_maskToleranceSteps").intValue = 4;
                settings.FindProperty("_approximateLighting").boolValue = true;
                settings.FindProperty("_lightingToleranceSteps").intValue = 4;
                for (int i = 0; i < slots.Length; i++)
                {
                    Shadow(slots[i], false);
                    slots[i].SetFloat("_ShadowStrength", 1);
                    slots[i].SetFloat("_MonochromeLighting", i == 0 ? 0 : 3f / 255);
                    var tex = _scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, true, true));
                    tex.SetPixels32(Enumerable.Repeat(new Color32(128, 0, 0, 255), 64).ToArray());
                    tex.Apply();
                    if (i == 0) tex.SetPixel(0, 0, new Color32(125, 0, 0, 255));
                    tex.Apply(false);
                    slots[i].SetTexture("_ShadowStrengthMask", tex);
                }
            }, 1, 1, result =>
            {
                Assert.That(result[0].GetTexture("_ShadowStrengthMask").width, Is.EqualTo(4));
                Assert.That(result[0].GetFloat("_MonochromeLighting"), Is.InRange(0f, 0.000001f));
            });
        }

        // --- Falsifier 19: spending the whole search allowance on one
        // source, or retaining the charge of a rejected complete group. ---
        [TestCase(false, 1024)]
        [TestCase(false, 340)]
        [TestCase(true, 340)]
        public void VerifiedPixelsReviewCompleteAlternativesBeforeSpendingTheNextAllowance(bool overBudget, int storage)
        {
            var root = NewThreeSlotRoot(new GameObject("Bounded search"));
            var owned = new HashSet<Object>();
            try
            {
                var first = root.GetComponentInChildren<MeshRenderer>();
                var last = first;
                if (overBudget)
                {
                    var child = new GameObject("Affordable group");
                    child.transform.SetParent(root.transform);
                    child.AddComponent<MeshFilter>().sharedMesh = _scope.Track(NewSplitQuadMesh());
                    last = child.AddComponent<MeshRenderer>();
                    last.sharedMaterials = Enumerable.Range(0, 3).Select(i => NewLilToon("slot", Color.white, 0)).ToArray();
                }
                foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>())
                {
                    var slots = renderer.sharedMaterials;
                    for (int i = 0; i < slots.Length; i++)
                    {
                        slots[i].SetColor("_Color", Color.white);
                        slots[i].SetFloat("_Main2ndTexAngle", 0);
                        PixelTint(slots[i], false, true, i, renderer == first ? 8 : 4);
                        // A same-layout white peer makes reuse possible until
                        // its different pixels disprove the match.
                        if (overBudget && renderer == first && i == 2) slots[i].SetColor("_BacklightColor", Color.white);
                    }
                }
                var originals = first.sharedMaterials;
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var artist = new ArtistPolicyCapture();
                // Exactly two complete alternatives for three 85-texel chains.
                // Or one 340-byte provisional chain that exceeds the avatar budget.
                var options = new NativeTextureOptions(!overBudget, !overBudget, !overBudget, false,
                    texels: 510, bytes: storage);
                var budget = new Alrauna.Amuse.Editor.Core.SelectionBudget(overBudget ? 84 : 56);
                var plan = NativePlan.Analyze(root, graph, bindings, false, true, default, options, budget,
                    current => artist.Capture(root, current), (slots, offers, policies) =>
                        Alrauna.Amuse.Editor.Core.RetainedSelection.Choose(budget, offers, policies), null, null, false);
                Assert.That(plan.AddedBytes, Is.EqualTo(overBudget ? 84 : 56), string.Join("\n", plan.Lines));
                plan.Apply(root, bindings, owned, () => true);
                Assert.That(last.sharedMaterials.Distinct().Count(), Is.EqualTo(1));
                var output = (Texture2D)last.sharedMaterial.GetTexture("_BacklightColorTex");
                Assert.That(output.format, Is.EqualTo(overBudget ? TextureFormat.RGBA32 : TextureFormat.DXT1));
                if (overBudget) Assert.That(first.sharedMaterials, Is.EqualTo(originals));
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 20: a refused 341-texel chain cannot veto two
        // independent 85-texel inputs or grant a looser error bound. ---
        [TestCase(0, "StreamingLossNotAllowed", 0)]
        [TestCase(2, "StreamingLossNotAllowed", 0)]
        [TestCase(0, "UnverifiedMip", 0)]
        [TestCase(2, "UnverifiedMip", 0)]
        [TestCase(0, "invalid material alpha", 0)]
        [TestCase(0, "StreamingLossNotAllowed", 1)]
        [TestCase(0, "StreamingLossNotAllowed", 2)]
        public void VerifiedPixelsReviewRefusedSourceCannotReserveItsPeersWork(int rejected, string reason, int maskSteps)
        {
            var root = NewThreeSlotRoot(new GameObject("Independent sources"));
            var owned = new HashSet<Object>();
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_normalizationQuality\":2}", optimizer);
                bool mask = maskSteps != 0;
                for (int i = 0; i < slots.Length; i++)
                {
                    slots[i].SetColor("_Color", Color.white);
                    slots[i].SetFloat("_Main2ndTexAngle", 0);
                    int size = i == rejected ? 16 : 8;
                    Texture2D image;
                    if (mask)
                    {
                        Shadow(slots[i], false);
                        slots[i].SetFloat("_ShadowStrength", 1);
                        image = _scope.Track(new Texture2D(size, size, TextureFormat.RGBA32, true, true));
                        image.SetPixels32(Enumerable.Repeat(new Color32(128, 0, 0, 255), size * size).ToArray());
                        image.Apply();
                        image.SetPixel(i, 0, new Color32(126, 0, 0, 255));
                        image.Apply(false);
                        slots[i].SetTexture("_ShadowStrengthMask", image);
                    }
                    else image = PixelTint(slots[i], false, true, i, size);
                    if (i != rejected) continue;
                    if (reason == "UnverifiedMip") image.SetPixel(0, 0, Color.black, 4);
                    else if (reason == "invalid material alpha") slots[i].SetColor("_BacklightColor", new Color(1, 0, 0, float.NaN));
                    else
                    {
                        using var data = new SerializedObject(image);
                        data.FindProperty("m_StreamingMipmaps").boolValue = true;
                        data.ApplyModifiedPropertiesWithoutUndo();
                        Assert.That(image.streamingMipmaps, Is.True);
                    }
                }
                var bindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var artist = new ArtistPolicyCapture();
                var options = new NativeTextureOptions(false, mask, !mask, false, texels: reason == "UnverifiedMip" ? 511 : 510);
                var budget = new Alrauna.Amuse.Editor.Core.SelectionBudget(mask ? 84 : 56);
                var limits = new SemanticLimits(0, maskSteps, 0, 0, 0, 0, 0);
                var plan = NativePlan.Analyze(root, graph, bindings, false, true, limits, options, budget,
                    current => artist.Capture(root, current), (uses, offers, policies) =>
                        Alrauna.Amuse.Editor.Core.RetainedSelection.Choose(budget, offers, policies), null, null, false);
                var report = string.Join("\n", plan.Lines);
                Assert.That(report, Does.Contain(reason));
                Assert.That(plan.AddedBytes, Is.EqualTo(maskSteps == 1 ? 0 : budget.Extra), report);
                plan.Apply(root, bindings, owned, () => true);
                var after = renderer.sharedMaterials;
                Assert.That(after[rejected], Is.SameAs(slots[rejected]));
                if (maskSteps == 1)
                {
                    Assert.That(report, Does.Contain("CumulativeLimit"));
                    Assert.That(after, Is.EqualTo(slots));
                    Assert.That(owned, Is.Empty);
                }
                else
                {
                    Assert.That(after[1], Is.SameAs(after[2 - rejected]));
                    var output = (Texture2D)after[1].GetTexture(mask ? "_ShadowStrengthMask" : "_BacklightColorTex");
                    Assert.That(output.format, Is.EqualTo(mask ? TextureFormat.RGBA32 : TextureFormat.DXT1));
                    Assert.That(output.width, Is.EqualTo(mask ? 4 : 8));
                }
            }
            finally
            {
                foreach (var item in owned) Object.DestroyImmediate(item);
                Object.DestroyImmediate(root);
            }
        }

        private void ExerciseNative(bool poi, System.Action<SerializedObject, Material[]> configure,
            int count, int unique, System.Action<Material[]> check = null, bool compareExact = false, bool legacyPoi = false)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(new GameObject("Native input"));
            AmusePlatformFinishState state = null;
            try
            {
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var shader = poi ? AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(
                    legacyPoi ? Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiSourceAttestation.CanonicalShaderGuid :
                        Alrauna.Amuse.Editor.Semantics.Poiyomi.PoiyomiSourceAttestation.TenZeroMainShaderGuid))
                    : renderer.sharedMaterial.shader;
                Assert.That(shader, Is.Not.Null);
                var slots = Enumerable.Range(0, 3).Select(_ => _scope.Track(new Material(shader))).ToArray();
                using var settings = new SerializedObject(component);
                configure(settings, slots);
                settings.ApplyModifiedPropertiesWithoutUndo();
                renderer.sharedMaterials = slots;
                var compare = compareExact || settings.FindProperty("_bakeNativeTextures").boolValue;
                renderer.GetComponent<MeshFilter>().sharedMesh.RecalculateNormals();
                var pixels = compare ? AtlasEndToEndTests.RenderQuad(renderer) : null;
                var before = slots.Select(MergeUseCapture.StockKey).ToArray();
                Assert.That(before.Distinct().Count(), Is.EqualTo(3), "distinct source control");
                var preview = MergePreview.Compute(component, PlatformAlphaSamplingPolicy.DesktopTarget);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                Assert.That(preview.Groups.Sum(g => g.Uses.Count - 1), Is.EqualTo(3 - count), "preview");
                var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                var result = renderer.sharedMaterials;
                Assert.That(result, Has.Length.EqualTo(count));
                Assert.That(result.Distinct().Count(), Is.EqualTo(unique));
                Assert.That(result.All(m => m.shader == shader), Is.True);
                Assert.That(slots.Select(MergeUseCapture.StockKey), Is.EqualTo(before));
                if (compare)
                {
                    Assert.That(pixels.Any(p => p.a > 0), Is.True, "visible render control");
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(
                        pixels, AtlasEndToEndTests.RenderQuad(renderer)), Is.LessThanOrEqualTo(1));
                }
                check?.Invoke(result);
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        private static void DestroyGenerated(AmusePlatformFinishState state)
        {
            if (state == null)
            {
                return;
            }

            foreach (var owned in state.AmuseOwnedObjects)
            {
                if (owned != null && !EditorUtility.IsPersistent(owned))
                {
                    Object.DestroyImmediate(owned);
                }
            }
        }
    }
}
