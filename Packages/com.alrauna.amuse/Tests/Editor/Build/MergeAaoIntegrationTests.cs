using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// AAO Trace and Optimize as the mesh merger, against the real
    /// installed Avatar Optimizer at its default settings. AAO merges
    /// renderers in Optimizing, before AMUSE runs, and the
    /// within-renderer mode of AMUSE then merges the slots of AAO's
    /// merged mesh. A renderer with a material swap stays separate,
    /// because AAO never merges a renderer with an object-reference
    /// animation, and its swapped slots merge on their own renderer
    /// through the tuple route. Spec sections 6.2, 6.9 and 8.2.
    /// <para>
    /// The tests are not gated: AAO is installed in the dev project.
    /// <see cref="OptimizerMergeObservation"/> snapshots the avatar
    /// after AAO and after AMUSE, so each test shows that AAO merged
    /// the meshes first and that the merge of the slots is AMUSE's.
    /// </para>
    /// <para>
    /// AMUSE needs NDMF's asset saver, so the builds save into the
    /// test folder, which the teardown deletes.
    /// </para>
    /// </summary>
    public sealed class MergeAaoIntegrationTests : MergedConsumptionFixture
    {
        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);
        private static readonly Color DarkRed = new Color(0.4f, 0.05f, 0.05f, 1f);
        private static readonly Color Green = new Color(0.2f, 0.75f, 0.3f, 1f);

        private Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        protected override string TempFolder => "Assets/AmuseTests_MergeAao";

        /// <summary>
        /// Pins Windows and removes global d4rk overrides for reproducible results.
        /// </summary>
        [SetUp]
        public void PinTargetAndClearD4rk()
        {
            _originalTarget = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_MergeAao");
            }
        }

        [TearDown]
        public void RestoreTargetAndD4rk()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = _originalTarget;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
        }

        /// <summary>
        /// Catches a within-renderer mode that misses AAO's merged mesh,
        /// and one that merges it into a wrong render. AAO merges the
        /// two renderers into one renderer with two slots, and AMUSE
        /// then merges the two slots into one stock slot.
        /// </summary>
        [Test]
        public void TwoMeshesThatAaoMergesEndAsOneSlotAfterAmuse()
        {
            using var assets = new OverrideTemporaryDirectoryScope(TempFolder);
            var fixture = NewEquivalentPair("AMUSE AAO pair");
            AmusePlatformFinishState state = null;
            try
            {
                var context = BuildObserved(fixture.Root);
                state = context.GetState<AmusePlatformFinishState>();

                AssertAaoMergedOnePairBeforeAmuse(2);
                var renderers = fixture.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                Assert.That(renderers, Has.Length.EqualTo(1), "AAO keeps one renderer");
                Assert.That(renderers[0].sharedMaterials, Has.Length.EqualTo(1),
                    "AMUSE merges the two slots of AAO's mesh. Refusals: " + RefusalsOf(state));
                Assert.That(renderers[0].sharedMaterial.shader, Is.SameAs(fixture.Materials[0].shader));
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
                Assert.That(group.AddedBytes, Is.Zero);
                Assert.That(group.Uses, Has.Count.EqualTo(2));
                fixture.AssertRendersAsBeforeAndSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(fixture.Root);
            }
        }

        /// <summary>
        /// Catches a tuple route that depends on a merger, and one that
        /// leaves the swap curves on the old slots. AAO merges the two
        /// plain renderers and keeps the swapped renderer separate with
        /// its two slots. AMUSE merges the two slots of each renderer,
        /// the swapped one through the tuple route, and every sample of
        /// the swap clip renders as before.
        /// </summary>
        [Test]
        public void ASwappedRendererThatAaoKeepsSeparateStillMergesItsOwnTupleGroup()
        {
            using var assets = new OverrideTemporaryDirectoryScope(TempFolder);
            RequireAao(out var traceAndOptimizeType);
            var root = NewAvatar("AMUSE AAO swap", traceAndOptimizeType);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon("swap red", Red);
                var redCopy = NewHiddenFallbackLilToon("swap red copy", Red, 0.5f);
                var darkRed = NewHiddenFallbackLilToon("swap dark red", DarkRed);
                var darkRedCopy = NewHiddenFallbackLilToon("swap dark red copy", DarkRed, 0.5f);
                var green = NewHiddenFallbackLilToon("plain green", Green);
                var greenCopy = NewHiddenFallbackLilToon("plain green copy", Green, 0.5f);
                var hips = NewHips(root);
                var swapped = AddSkinnedQuad(root, hips, "S", new Rect(0f, 0f, 0.5f, 1f), 2, red, redCopy);
                var plainLow = AddSkinnedQuad(root, hips, "P", new Rect(0.5f, 0f, 0.5f, 0.5f), 1, green);
                var plainHigh = AddSkinnedQuad(root, hips, "Q", new Rect(0.5f, 0.5f, 0.5f, 0.5f), 1, greenCopy);
                AnimationClip clip = null;
                AttachAnimationFixture(root, "swap", probe =>
                {
                    clip = probe;
                    AddTupleCurves(probe, (0f, darkRed, darkRedCopy), (1f, red, redCopy));
                });
                var times = new[] { 0f, 1f };

                var defaultsBefore = AtlasEndToEndTests.RenderQuad(swapped);
                var before = new List<Color32[]>();
                foreach (var time in times)
                {
                    clip.SampleAnimation(root, time);
                    before.Add(AtlasEndToEndTests.RenderQuad(swapped));
                    swapped.sharedMaterials = new[] { red, redCopy };
                }

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(defaultsBefore, before[0]),
                    Is.GreaterThan(20),
                    "fixture precondition: the swap tuple renders far from the defaults");
                var materials = new[] { red, redCopy, darkRed, darkRedCopy, green, greenCopy };
                var meshes = new[] { swapped.sharedMesh, plainLow.sharedMesh, plainHigh.sharedMesh };
                var digests = Digests(meshes, materials, clip);

                var context = BuildObserved(root);
                state = context.GetState<AmusePlatformFinishState>();

                var afterAao = OptimizerMergeObservation.AfterOptimizer;
                Assert.That(afterAao, Is.Not.Null, "the observation after AAO must run");
                Assert.That(afterAao.Renderers, Has.Count.EqualTo(2),
                    "AAO merges the plain pair and keeps the swapped renderer: " +
                    DescribeSnapshot(afterAao));
                Assert.That(
                    afterAao.Renderers.Single(renderer => renderer.RendererName == "S").SlotShaderNames,
                    Has.Count.EqualTo(2),
                    "the swapped renderer reaches AMUSE with its two slots");
                Assert.That(
                    afterAao.Renderers.Single(renderer => renderer.RendererName != "S").TriangleKeys,
                    Has.Count.EqualTo(4),
                    "AAO merges the two plain renderers into one: " + DescribeSnapshot(afterAao));

                Assert.That(state.MergeUseRefusals, Is.Empty, RefusalsOf(state));
                Assert.That(swapped.sharedMaterials, Has.Length.EqualTo(1),
                    "AMUSE merges the two slots of the swapped renderer");
                var tupleZero = swapped.sharedMaterials[0];
                Assert.That(tupleZero.shader, Is.SameAs(red.shader));
                Assert.That(state.MergeGroups.Single(group => group.Uses.Any(use => use.Renderer == swapped))
                    .AddedBytes, Is.Zero);
                Assert.That(
                    RenderersOf(root).Where(renderer => renderer != swapped)
                        .Select(renderer => renderer.sharedMaterials.Length),
                    Is.EqualTo(new[] { 1 }),
                    "AMUSE also merges the two slots of AAO's merged plain mesh");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        defaultsBefore, AtlasEndToEndTests.RenderQuad(swapped)),
                    Is.LessThanOrEqualTo(1),
                    "the defaults render as before");

                // The root Animator and the descriptor's Base layer each
                // carry a committed copy of the clip, so every copy must
                // swap the merged slot alone and render as before.
                var committedClips = CommittedClipsWithSwaps(root);
                Assert.That(committedClips, Is.Not.Empty, "the build keeps the swap");
                foreach (var committed in committedClips)
                {
                    Assert.That(committed, Is.Not.SameAs(clip), "the build animates a copy");
                    Assert.That(
                        AnimationUtility.GetObjectReferenceCurveBindings(committed)
                            .Select(binding => binding.path + "/" + binding.propertyName),
                        Is.EqualTo(new[] { "S/m_Materials.Array.data[0]" }),
                        "one curve swaps the merged slot, and none stays on an old slot");
                    for (var sample = 0; sample < times.Length; sample++)
                    {
                        committed.SampleAnimation(root, times[sample]);
                        Assert.That(swapped.sharedMaterials, Has.Length.EqualTo(1));
                        Assert.That(swapped.sharedMaterial.shader, Is.SameAs(red.shader));
                        Assert.That(
                            AtlasEndToEndTests.LargestChannelDifference(
                                before[sample], AtlasEndToEndTests.RenderQuad(swapped)),
                            Is.LessThanOrEqualTo(1),
                            "sample " + sample + " renders as before");
                        swapped.sharedMaterials = new[] { tupleZero };
                    }
                }

                Assert.That(Digests(meshes, materials, clip), Is.EqualTo(digests),
                    "every source mesh, material and clip stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The component-information contract of AMUSE with AAO: the
        /// AMUSE component must still be on the avatar root after AAO's
        /// passes, because the AMUSE passes read its settings at
        /// platform finish. The merge of the two slots shows that AMUSE
        /// really read them, so the survival carries the result.
        /// </summary>
        [Test]
        public void TheAmuseComponentSurvivesAaoUntilPlatformFinish()
        {
            using var assets = new OverrideTemporaryDirectoryScope(TempFolder);
            var fixture = NewEquivalentPair("AMUSE AAO survival");
            AmusePlatformFinishState state = null;
            try
            {
                var context = BuildObserved(fixture.Root);
                state = context.GetState<AmusePlatformFinishState>();

                AssertAaoMergedOnePairBeforeAmuse(2);
                Assert.That(OptimizerMergeObservation.AfterOptimizer.RootHasAmuseComponent, Is.True,
                    "the AMUSE component must survive AAO's passes until the AMUSE passes read it");
                var afterAmuse = OptimizerMergeObservation.AfterAmuse;
                Assert.That(afterAmuse, Is.Not.Null, "the observation after AMUSE must run");
                Assert.That(afterAmuse.RootHasAmuseComponent, Is.True,
                    "the AMUSE component must still be on the root after the AMUSE passes ran");
                Assert.That(afterAmuse.Renderers.Single().SlotShaderNames, Has.Count.EqualTo(1),
                    "the AMUSE passes read the component and merged the two slots. Refusals: " +
                    RefusalsOf(state));
                fixture.AssertRendersAsBeforeAndSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(fixture.Root);
            }
        }

        [Test]
        public void BranchPolicySurvivesTraceAndOptimizeAndPreventsTheStockMerge()
        {
            using var assets = new OverrideTemporaryDirectoryScope(TempFolder);
            var fixture = NewEquivalentPair("AMUSE AAO policy");
            AmusePlatformFinishState state = null;
            try
            {
                var policy = fixture.Root.AddComponent<AmuseMaterialPolicy>();
                JsonUtility.FromJsonOverwrite("{\"_excludeMerging\":true}", policy);
                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(() => context = BuildObserved(fixture.Root));
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(reports.Select(r => r.TheError.ToMessage()), Has.None.Contains(nameof(AmuseMaterialPolicy)));
                AssertAaoMergedOnePairBeforeAmuse(2);
                Assert.That(policy != null, Is.True);
                Assert.That(OptimizerMergeObservation.AfterAmuse.Renderers.Single().SlotShaderNames, Has.Count.EqualTo(2));
                Assert.That(state.MergeUseRefusals.Count(r => r.Refusal == MergeUseRefusal.ArtistPolicy), Is.EqualTo(2));
                fixture.AssertRendersAsBeforeAndSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(fixture.Root);
            }
        }

        [Test]
        public void ChildPolicyKeepsBothSwappedSlotsThroughTraceAndOptimize()
        {
            using var assets = new OverrideTemporaryDirectoryScope(TempFolder);
            RequireAao(out var traceAndOptimizeType);
            var root = NewAvatar("AMUSE AAO child policy", traceAndOptimizeType);
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewHiddenFallbackLilToon("first", Red);
                var second = NewHiddenFallbackLilToon("second", Red, .5f);
                var part = AddSkinnedQuad(root, NewHips(root), "S", new Rect(0, 0, 1, 1), 2, first, second);
                var policy = part.gameObject.AddComponent<AmuseMaterialPolicy>();
                JsonUtility.FromJsonOverwrite("{\"_excludeMerging\":true}", policy);
                var swap = NewHiddenFallbackLilToon("swap", DarkRed);
                var copy = NewHiddenFallbackLilToon("copy", DarkRed, .5f);
                AttachAnimationFixture(root, "child", clip => AddTupleCurves(clip, (0, swap, copy), (1, first, second)));
                var context = BuildObserved(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(policy != null && policy.transform == part.transform, Is.True);
                Assert.That(part.sharedMaterials, Has.Length.EqualTo(2));
                Assert.That(state.MergeUseRefusals.Count(r => r.Refusal == MergeUseRefusal.ArtistPolicy), Is.EqualTo(2));
                Assert.That(CommittedClipsWithSwaps(root).SelectMany(AnimationUtility.GetObjectReferenceCurveBindings)
                    .Select(binding => binding.propertyName), Does.Contain("m_Materials.Array.data[1]"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        // --- fixtures -------------------------------------------------------

        /// <summary>An avatar with two renderers that AAO merges, and its sources.</summary>
        private sealed class EquivalentPair
        {
            internal GameObject Root;
            internal Mesh[] Meshes;
            internal Material[] Materials;
            internal AnimationClip Clip;
            internal Color32[] Before;
            internal string[] DigestsBefore;

            internal void AssertRendersAsBeforeAndSourcesUnchanged()
            {
                var renderer = Root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single();
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        Before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the merged slot renders as the two renderers did");
                Assert.That(Digests(Meshes, Materials, Clip), Is.EqualTo(DigestsBefore),
                    "every source mesh, material and clip stays unchanged");
            }
        }

        /// <summary>
        /// Distinct stock materials with equal live settings. Both share the root bone,
        /// the bounds and the probe settings, so AAO's automatic merge
        /// puts them in one category.
        /// </summary>
        private EquivalentPair NewEquivalentPair(string name)
        {
            RequireAao(out var traceAndOptimizeType);
            var root = NewAvatar(name, traceAndOptimizeType);
            try
            {
                var red = NewHiddenFallbackLilToon(name + " red", Red);
                var redCopy = NewHiddenFallbackLilToon(name + " red copy", Red, 0.5f);
                var hips = NewHips(root);
                var a = AddSkinnedQuad(root, hips, "A", new Rect(0f, 0f, 0.5f, 1f), 1, red);
                var b = AddSkinnedQuad(root, hips, "B", new Rect(0.5f, 0f, 0.5f, 1f), 1, redCopy);
                AnimationClip clip = null;
                AttachAnimationFixture(root, "pair", probe => clip = probe);
                var fixture = new EquivalentPair
                {
                    Root = root,
                    Meshes = new[] { a.sharedMesh, b.sharedMesh },
                    Materials = new[] { red, redCopy },
                    Clip = clip,
                    Before = AtlasEndToEndTests.RenderQuad(a),
                };
                fixture.DigestsBefore = Digests(fixture.Meshes, fixture.Materials, clip);
                return fixture;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
        }

        private static void RequireAao(out Type traceAndOptimizeType)
        {
            if (string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid)))
            {
                Assert.Ignore("Vendor package absent: jp.lilxyzw.liltoon.");
            }

            traceAndOptimizeType = Type.GetType(TraceAndOptimizeTypeName);
            if (traceAndOptimizeType == null)
            {
                Assert.Ignore("Vendor package absent: com.anatawa12.avatar-optimizer.");
            }
        }

        /// <summary>
        /// An avatar with the VRChat descriptor, AMUSE with merging on,
        /// alpha separation off and 1 MB of Extra Memory, and AAO Trace
        /// and Optimize with its default settings.
        /// </summary>
        private static GameObject NewAvatar(string name, Type traceAndOptimizeType)
        {
            var root = new GameObject(name);
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var amuse = root.AddComponent<AmuseAvatarOptimizer>();
                var serialized = new SerializedObject(amuse);
                serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
                serialized.FindProperty("_materialMergingEnabled").boolValue = true;
                serialized.FindProperty("_extraMemoryMegabytes").intValue = 1;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                root.AddComponent(traceAndOptimizeType);
                return root;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                throw;
            }
        }

        private Material NewHiddenFallbackLilToon(string name, Color color, float unusedAngle = 0f)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(LilToonSourceAttestation.SupportedShaderGuid));
            var material = Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", unusedAngle);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        private static Transform NewHips(GameObject root)
        {
            var hips = new GameObject("Hips").transform;
            hips.SetParent(root.transform, false);
            return hips;
        }

        /// <summary>
        /// A skinned quad over <paramref name="area"/> of the unit
        /// square, on the shared root bone. With two submeshes, each
        /// holds one triangle of the quad. Every renderer gets the same
        /// local bounds and no probes, the keys of AAO's merge category.
        /// </summary>
        private SkinnedMeshRenderer AddSkinnedQuad(
            GameObject root, Transform hips, string name, Rect area, int submeshCount,
            params Material[] materials)
        {
            var mesh = Track(new Mesh
            {
                name = name,
                vertices = new[]
                {
                    new Vector3(area.xMin, area.yMin, 0f),
                    new Vector3(area.xMax, area.yMin, 0f),
                    new Vector3(area.xMin, area.yMax, 0f),
                    new Vector3(area.xMax, area.yMax, 0f),
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
            });
            if (submeshCount == 2)
            {
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
                mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            }
            else
            {
                mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            }

            mesh.RecalculateNormals();
            mesh.boneWeights = Enumerable.Repeat(
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }, 4).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { hips };
            renderer.rootBone = hips;
            renderer.localBounds = new Bounds(new Vector3(0.5f, 0.5f, 0f), new Vector3(1f, 1f, 0.1f));
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.sharedMaterials = materials;
            return renderer;
        }

        /// <summary>
        /// Adds curves that swap slots 0 and 1 of the skinned renderer
        /// on "S" together, one key per pair.
        /// </summary>
        private static void AddTupleCurves(
            AnimationClip clip, params (float Time, Material First, Material Second)[] keys)
        {
            for (var slot = 0; slot < 2; slot++)
            {
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "S", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[" + slot + "]"),
                    keys.Select(key => new ObjectReferenceKeyframe
                    {
                        time = key.Time,
                        value = slot == 0 ? key.First : key.Second,
                    }).ToArray());
            }
        }

        private static BuildContext BuildObserved(GameObject root)
        {
            OptimizerMergeObservation.Reset();
            OptimizerMergeObservation.Enabled = true;
            var context = AvatarProcessor.ProcessAvatar(root, AmbientPlatform.DefaultPlatform);
            OptimizerMergeObservation.Enabled = false;
            Assert.That(context.Successful, Is.True, "fixture precondition: the build must complete");
            return context;
        }

        /// <summary>
        /// AAO merged the two source renderers into one renderer that
        /// reaches AMUSE with <paramref name="slots"/> slots.
        /// </summary>
        private static void AssertAaoMergedOnePairBeforeAmuse(int slots)
        {
            var afterAao = OptimizerMergeObservation.AfterOptimizer;
            Assert.That(afterAao, Is.Not.Null, "the observation after AAO must run");
            Assert.That(afterAao.Renderers, Has.Count.EqualTo(1),
                "AAO merges the two renderers before AMUSE runs: " + DescribeSnapshot(afterAao));
            Assert.That(afterAao.Renderers[0].TriangleKeys, Has.Count.EqualTo(4),
                "AAO's mesh carries the triangles of both renderers");
            Assert.That(afterAao.Renderers[0].SlotShaderNames, Has.Count.EqualTo(slots),
                "AAO keeps one slot per material: " + DescribeSnapshot(afterAao));
        }

        private static IEnumerable<SkinnedMeshRenderer> RenderersOf(GameObject root)
        {
            return root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        }

        /// <summary>
        /// Every committed clip with an object-reference curve, from the
        /// descriptor layers and the root Animator, without duplicates.
        /// </summary>
        private static List<AnimationClip> CommittedClipsWithSwaps(GameObject root)
        {
            var controllers = new List<RuntimeAnimatorController>();
            var animator = root.GetComponent<Animator>();
            if (animator != null)
            {
                controllers.Add(animator.runtimeAnimatorController);
            }
#if AMUSE_VRCSDK3_AVATARS
            var descriptor = root.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            controllers.AddRange(descriptor.baseAnimationLayers.Select(layer => layer.animatorController));
#endif
            return controllers.OfType<AnimatorController>()
                .SelectMany(controller => controller.layers)
                .SelectMany(layer => layer.stateMachine.states)
                .Select(child => child.state.motion)
                .OfType<AnimationClip>()
                .Where(clip => AnimationUtility.GetObjectReferenceCurveBindings(clip).Length > 0)
                .Distinct()
                .ToList();
        }

        /// <summary>Every serialized fact of each source, as text.</summary>
        private static string[] Digests(Mesh[] meshes, Material[] materials, AnimationClip clip)
        {
            return meshes.Select(mesh => EditorJsonUtility.ToJson(mesh))
                .Concat(materials.Select(material =>
                    material.shader.name + "|" + material.renderQueue + "|" +
                    EditorJsonUtility.ToJson(material)))
                .Append(ClipDigest(clip))
                .ToArray();
        }

        /// <summary>Every float and object-reference curve of the clip with its keys.</summary>
        private static string ClipDigest(AnimationClip clip)
        {
            var floats = AnimationUtility.GetCurveBindings(clip).Select(binding =>
                binding.path + "/" + binding.type.Name + "/" + binding.propertyName + "=" +
                string.Join(",", AnimationUtility.GetEditorCurve(clip, binding).keys
                    .Select(key => key.time.ToString("R") + ":" + key.value.ToString("R"))));
            var references = AnimationUtility.GetObjectReferenceCurveBindings(clip).Select(binding =>
                binding.path + "/" + binding.type.Name + "/" + binding.propertyName + "=" +
                string.Join(",", AnimationUtility.GetObjectReferenceCurve(clip, binding)
                    .Select(key => key.time.ToString("R") + ":" + key.value.GetInstanceID())));
            return string.Join(";", floats.Concat(references));
        }

        private static string RefusalsOf(AmusePlatformFinishState state)
        {
            return state == null
                ? "no state"
                : string.Join("; ", state.MergeUseRefusals.Select(
                    record => record.Refusal + " " + record.Detail));
        }

        /// <summary>Destroys every live object the build state says AMUSE owns.</summary>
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
                    UnityEngine.Object.DestroyImmediate(owned);
                }
            }
        }
    }
}
