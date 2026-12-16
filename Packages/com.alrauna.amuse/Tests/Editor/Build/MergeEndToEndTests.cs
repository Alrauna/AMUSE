using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

[assembly: ExportsPlugin(typeof(
    Alrauna.Amuse.Tests.Editor.Build.MergeEndToEndTests
        .MergeEndToEndPlugin))]

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The end to end merge path, stage 1. Every test drives one build
    /// through <see cref="AvatarProcessor.ProcessAvatar"/> on a
    /// dedicated platform whose plugin runs the production pass
    /// sequence in the production order. Alpha separation and
    /// atlasing are off, so the merge pass is the only moving part.
    /// Every fixture material is a real installed lilToon 2.4.1
    /// material. Spec sections 6.3, 6.4, 6.8 and 6.11.
    /// </summary>
    public sealed class MergeEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeEndToEnd";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Func<BuildTarget> _originalTarget;

        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            _scope.TearDown();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
                AssetDatabase.Refresh();
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            return _scope.Track(obj);
        }

        private static HostLifecycleFacts SupportedFacts()
        {
            return new HostLifecycleFacts(
                "2022.3.22f1",
                "1.14.4",
                "3.10.4",
                "3.10.4",
                WellKnownPlatforms.VRChatAvatar30,
                AmuseBuildPath.NonPlayNdmfBuild,
                hasAssetSaver: true,
                hasAssetContainer: true,
                hasObjectRegistry: true,
                hasErrorReport: true);
        }

        // --- the dedicated platform ---------------------------------------

        internal const string EndToEndPlatformName =
            "com.alrauna.amuse.tests.merge-end-to-end";

        internal sealed class MergeEndToEndPlatform : INDMFPlatformProvider
        {
            internal static readonly MergeEndToEndPlatform Instance =
                new MergeEndToEndPlatform();

            public string QualifiedName => EndToEndPlatformName;

            public string DisplayName => "AMUSE merge end to end";
        }

        /// <summary>
        /// The production pass sequence on the dedicated platform: the
        /// structural graph check, one animator scope around the
        /// bindings capture, the barrier and apply, then the window
        /// close, the atlas pass and the merge pass.
        /// </summary>
        [RunsOnPlatforms(EndToEndPlatformName)]
        public sealed class MergeEndToEndPlugin : Plugin<MergeEndToEndPlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.merge-end-to-end-plugin";

            protected override void Configure()
            {
                var sequence = InPhase(BuildPhase.PlatformFinish);
                sequence.Run(
                    "AMUSE test structural graph check",
                    AmuseStructuralGraphCheck.Execute);
                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner =>
                    {
                        inner.Run(
                            "AMUSE test bindings capture",
                            AmuseAnimatorBindingsCapture.Execute);
                        inner.Run(
                            "AMUSE test barrier",
                            context => AmusePlatformFinishPass.Execute(
                                context,
                                SupportedFacts(),
                                consentPresenter: subjects => true));
                        inner.Run(
                            AlphaSeparationApply.PassName,
                            context => AlphaSeparationApply.Execute(
                                context));
                    });
                sequence.Run(
                    TransientUnlockWindowClose.PassName,
                    context => TransientUnlockWindowClose.Execute(
                        context));
                sequence.Run(AtlasPass.PassName, AtlasPass.Execute);
                sequence.Run("AMUSE test pre merge probe", ProbeBeforeMerge);
                sequence.Run(MergePass.PassName, MergePass.Execute);
            }

            private static void ProbeBeforeMerge(BuildContext context)
            {
                var renderer = context.AvatarRootObject
                    .GetComponentsInChildren<Renderer>(true)
                    .FirstOrDefault();
                context.GetState<MergeEndToEndProbe>().MeshBeforeMerge =
                    UnityRendererGeometryExtractor.SharedMeshOf(renderer);
            }
        }

        /// <summary>
        /// Records the mesh of the first renderer right before the
        /// merge pass, while the build still holds it.
        /// </summary>
        public sealed class MergeEndToEndProbe
        {
            internal Mesh MeshBeforeMerge;
        }

        // --- fixtures ------------------------------------------------------

        /// <summary>
        /// An opted in avatar root with merging on. Alpha separation is
        /// off unless the test asks for it. Atlasing is off by default.
        /// </summary>
        private GameObject NewMergeOnlyRoot(
            string name, bool alphaSeparationOn = false)
        {
            var root = new GameObject(name);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            if (alphaSeparationOn)
            {
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            }

            var serialized = new SerializedObject(component);
            var alphaSwitch =
                serialized.FindProperty("_alphaSeparatorEnabled");
            Assert.That(alphaSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
            alphaSwitch.boolValue = alphaSeparationOn;
            var mergeSwitch =
                serialized.FindProperty("_materialMergingEnabled");
            Assert.That(mergeSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._materialMergingEnabled field pin");
            mergeSwitch.boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        /// <summary>
        /// A real installed Poiyomi material in the convertible Fade
        /// render state whose alpha proof reads the split texture, so
        /// alpha separation splits its submesh and clones the mesh.
        /// </summary>
        private Material NewPoiyomiSplitMaterial(Texture2D mainTexture)
        {
            var path = AssetDatabase.GUIDToAssetPath(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed Poiyomi shader must" +
                " load by its pinned GUID");
            var material = Track(new Material(shader));
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", new Color(1f, 1f, 1f, 1f));
            material.SetTexture("_MainTex", mainTexture);
            material.SetTextureScale("_MainTex", Vector2.one);
            material.SetTextureOffset("_MainTex", Vector2.zero);
            return material;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material with the second main
        /// texture off. Its angle is dead while that switch is off, so
        /// two materials that differ only in it are live-equal. The rim
        /// color would not do, because the VRChat fallback reads it.
        /// </summary>
        private Material NewLilToon(string name, Color color, float deadAngle)
        {
            var path = AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.SupportedShaderGuid);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            var material = Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", deadAngle);
            return material;
        }

        /// <summary>
        /// The unit quad as one triangle per submesh, so each submesh
        /// covers one half of the render.
        /// </summary>
        private static Mesh NewSplitQuadMesh(int submeshCount = 2)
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
            mesh.subMeshCount = submeshCount;
            mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
            mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            for (var extra = 2; extra < submeshCount; extra++)
            {
                mesh.SetTriangles(new[] { 0, 3, 1 }, extra);
            }

            return mesh;
        }

        private static MeshRenderer NewMeshRenderer(
            GameObject root,
            string name,
            Mesh mesh,
            params Material[] materials)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            return renderer;
        }

        private static BuildContext Build(GameObject root)
        {
            return AvatarProcessor.ProcessAvatar(
                root, MergeEndToEndPlatform.Instance);
        }

        private static List<ErrorContext> EntriesWithKey(
            IEnumerable<ErrorContext> reports, string titleKey)
        {
            return reports
                .Where(entry => entry.TheError is SimpleError simple &&
                    simple.TitleKey == titleKey)
                .ToList();
        }

        /// <summary>
        /// Destroys every live object the build state says AMUSE owns.
        /// </summary>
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

        // --- the tests -----------------------------------------------------

        /// <summary>
        /// Catches a write that keeps both slots, one that drops the
        /// triangles of the second slot, one that writes a copied or
        /// changed material, and one that edits the source mesh.
        /// </summary>
        [Test]
        public void TwoLiveEqualLilToonSlotsOnOneRendererBecomeOneSlotAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge pair");
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewLilToon(
                    "merge first", new Color(0.8f, 0.3f, 0.2f, 1f), 0f);
                var second = NewLilToon(
                    "merge second", new Color(0.8f, 0.3f, 0.2f, 1f), 1f);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, first, second);

                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var secondColor = second.GetColor("_Color");

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty,
                    "an admitted pair refuses no use");
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(first),
                    "the canonical material is the source material of the" +
                    " first use");
                Assert.That(state.MergedUseCount, Is.EqualTo(2));
                Assert.That(state.MergeSlotCount, Is.EqualTo(2));
                Assert.That(state.MergeGroups, Has.Count.EqualTo(1));

                var builtMesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(builtMesh, Is.Not.SameAs(sourceMesh));
                Assert.That(builtMesh.subMeshCount, Is.EqualTo(1));
                Assert.That(state.AmuseOwnedObjects, Does.Contain(builtMesh));

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the merged slot must render as the two slots did");

                Assert.That(sourceMesh.subMeshCount, Is.EqualTo(2));
                Assert.That(sourceMesh.GetIndices(0), Is.EqualTo(new[] { 0, 2, 1 }));
                Assert.That(sourceMesh.GetIndices(1), Is.EqualTo(new[] { 2, 3, 1 }));
                Assert.That(first.GetFloat("_Main2ndTexAngle"), Is.EqualTo(0f));
                Assert.That(second.GetFloat("_Main2ndTexAngle"), Is.EqualTo(1f));
                Assert.That(second.GetColor("_Color"), Is.EqualTo(secondColor));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Catches a write that leaves the swap curve of slot 2 on its
        /// old index, where it would swap nothing, and one that edits
        /// the source clip.
        /// </summary>
        [Test]
        public void ASwapCurveOnAThirdSlotIsRemappedToItsNewIndex()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge swap");
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var first = NewLilToon("swap first", Color.white, 0f);
                var second = NewLilToon("swap second", Color.white, 1f);
                var third = NewLilToon("swap third", Color.red, 1f);
                var target = NewLilToon("swap target", Color.black, 1f);
                var renderer = AlphaSeparationTestLifecycle.AddRenderer(
                    root,
                    "body",
                    Track(NewSplitQuadMesh(3)),
                    first,
                    second,
                    third);
                var swapClip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE merge swap", "body", 2, (0f, target)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE merge swap graph", swapClip);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    renderer.sharedMaterials,
                    Is.EqualTo(new[] { first, third }));

                var committed = AlphaSeparationTestLifecycle
                    .CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[1]");
                Assert.That(committed, Is.Not.Null,
                    "the swap curve must move to slot 1");
                var curve = AnimationUtility.GetObjectReferenceCurve(
                    committed,
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[1]"));
                Assert.That(curve.Length, Is.EqualTo(1));
                Assert.That(curve[0].value, Is.SameAs(target));
                Assert.That(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[2]"),
                    Is.Null,
                    "no curve may stay on the old index");
                Assert.That(
                    AnimationUtility.GetObjectReferenceCurveBindings(swapClip)
                        .Single().propertyName,
                    Is.EqualTo("m_Materials.Array.data[2]"),
                    "the source clip must stay unchanged");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(
                    root, controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller);
                }
            }
        }

        /// <summary>
        /// Catches a write that builds one clone per renderer, which
        /// duplicates the shared mesh.
        /// </summary>
        [Test]
        public void TwoRenderersThatShareAMeshAndMergeItAlikeShareOneClone()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared");
            AmusePlatformFinishState state = null;
            try
            {
                var sourceMesh = Track(NewSplitQuadMesh());
                var left = NewMeshRenderer(
                    root,
                    "left",
                    sourceMesh,
                    NewLilToon("left a", Color.white, 0f),
                    NewLilToon("left b", Color.white, 1f));
                var right = NewMeshRenderer(
                    root,
                    "right",
                    sourceMesh,
                    NewLilToon("right a", Color.gray, 0f),
                    NewLilToon("right b", Color.gray, 1f));

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var leftMesh = left.GetComponent<MeshFilter>().sharedMesh;
                var rightMesh = right.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(leftMesh, Is.Not.SameAs(sourceMesh));
                Assert.That(rightMesh, Is.SameAs(leftMesh),
                    "both renderers must share the one clone");
                Assert.That(left.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(right.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(state.MergedUseCount, Is.EqualTo(4));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 1: a write that clones a shared mesh while another renderer of that mesh, whose uses all refused at capture, keeps the source mesh. ---
        [Test]
        public void AMeshSharedWithARendererThatMergesNothingStaysUnchanged()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared refused");
            AmusePlatformFinishState state = null;
            try
            {
                var sourceMesh = Track(NewSplitQuadMesh());
                var merging = NewMeshRenderer(
                    root,
                    "merging",
                    sourceMesh,
                    NewLilToon("merging a", Color.white, 0f),
                    NewLilToon("merging b", Color.white, 1f));
                NewMeshRenderer(root, "empty", sourceMesh, null, null);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    merging.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(sourceMesh));
                Assert.That(merging.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(state.MergedUseCount, Is.EqualTo(0));
                Assert.That(
                    state.MergeUseRefusals
                        .Where(record => record.Renderer == merging)
                        .Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.SharedMeshAssignmentDiffers,
                        MergeUseRefusal.SharedMeshAssignmentDiffers,
                    }));
                Assert.That(
                    state.MergeUseRefusals.Count(
                        record => record.Refusal ==
                            MergeUseRefusal.MissingMaterial),
                    Is.EqualTo(2),
                    "the capture refusals of the other renderer are" +
                    " recorded too");
                Assert.That(
                    EntriesWithKey(reports, "amuse.merge.UseRefused"),
                    Has.Count.EqualTo(4),
                    "the report lists every refused use");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Catches a report that leaves out the group line or the
        /// summary, or that leaves a placeholder unfilled.
        /// </summary>
        [Test]
        public void AMergedPairReportsOneGroupLineAndOneSummary()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge report");
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewLilToon("report first", Color.white, 0f);
                var second = NewLilToon("report second", Color.white, 1f);
                var third = NewLilToon("report third", Color.red, 1f);
                NewMeshRenderer(
                    root, "body", Track(NewSplitQuadMesh(3)),
                    first, third, second);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var summary = EntriesWithKey(reports, "amuse.merge.Summary");
                Assert.That(summary, Has.Count.EqualTo(1));
                var summaryText = summary[0].TheError.ToMessage();
                Assert.That(summaryText, Does.Contain(
                    "AMUSE merged 2 out of 3 material slots."));
                Assert.That(summaryText, Does.Contain(
                    "AMUSE built 1 merge group"));

                var groups = EntriesWithKey(reports, "amuse.merge.Group");
                Assert.That(groups, Has.Count.EqualTo(1));
                var groupText = groups[0].TheError.ToMessage();
                Assert.That(groupText, Does.Contain("Slot 0 of renderer 'body'"));
                Assert.That(groupText, Does.Contain("Slot 2 of renderer 'body'"));
                Assert.That(groupText, Does.Not.Contain("{"));
                Assert.That(summaryText, Does.Not.Contain("{"));

                var refused = EntriesWithKey(reports, "amuse.merge.UseRefused");
                Assert.That(refused, Is.Empty,
                    "slot 1 has no partner, so it is not a refusal");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 2: a merge that leaves the mesh clone alpha
        /// separation made alive after it replaced it, or that destroys
        /// a source mesh asset. Alpha separation splits submesh 0 and
        /// clones the mesh. The merge then joins the two live-equal
        /// lilToon slots on a second clone. The intermediate clone is
        /// AMUSE-owned and no renderer or curve names it, so it is
        /// destroyed. ---
        /// </summary>
        [Test]
        public void AMeshThatAlphaSeparationAlreadyReplacedIsDestroyedAfterTheMerge()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot(
                "AMUSE merge after split", alphaSeparationOn: true);
            AmusePlatformFinishState state = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                var texture = Track(
                    AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                        "merge_end_to_end_split"));
                var sourceMesh = Track(
                    AlphaSeparationSplitTests.CreateSplitSourceMesh());
                sourceMesh.subMeshCount = 3;
                sourceMesh.SetIndices(
                    new[] { 0, 1, 2 }, MeshTopology.Triangles, 2,
                    calculateBounds: false, baseVertex: 0);
                var first = NewLilToon("split first", Color.white, 0f);
                var second = NewLilToon("split second", Color.white, 1f);
                var renderer = AlphaSeparationTestLifecycle.AddRenderer(
                    root,
                    "body",
                    sourceMesh,
                    NewPoiyomiSplitMaterial(texture),
                    first,
                    second);

                var sourceBefore = MeshDigest(sourceMesh);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                var probe = context.GetState<MergeEndToEndProbe>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var intermediate = probe.MeshBeforeMerge;
                Assert.That(
                    ReferenceEquals(intermediate, sourceMesh), Is.False,
                    "fixture precondition: alpha separation must clone the" +
                    " mesh before the merge");
                Assert.That(
                    state.AmuseOwnedObjects.Contains(intermediate), Is.True,
                    "fixture precondition: AMUSE owns the alpha clone");
                Assert.That(state.MergedUseCount, Is.EqualTo(2),
                    "fixture precondition: the lilToon pair must merge");
                Assert.That(
                    renderer.sharedMaterials,
                    Has.Length.EqualTo(3),
                    "three slots remain: the split slot, the merged pair" +
                    " and the opaque clone slot");
                Assert.That(
                    ReferenceEquals(renderer.sharedMesh, intermediate),
                    Is.False);
                Assert.That(
                    state.AmuseOwnedObjects.Contains(renderer.sharedMesh),
                    Is.True);
                Assert.That(intermediate == null, Is.True,
                    "the replaced alpha clone must be destroyed");
                Assert.That(sourceMesh != null, Is.True,
                    "the source mesh is never destroyed");
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore),
                    "the source mesh keeps its submeshes, index buffers" +
                    " and vertices");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                AlphaSeparationSplitTests.DeleteSplitFolder();
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The submesh count, the vertex count, the vertex positions
        /// and every submesh's topology, base vertex and indices, as
        /// text. Two equal digests mean the mesh did not change.
        /// </summary>
        private static string MeshDigest(Mesh mesh)
        {
            var parts = new List<string>
            {
                "submeshes=" + mesh.subMeshCount,
                "vertices=" + mesh.vertexCount,
                string.Join(",", mesh.vertices.Select(
                    vertex => vertex.ToString("R"))),
            };
            for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                parts.Add(
                    mesh.GetTopology(submesh) + "@" +
                    mesh.GetSubMesh(submesh).baseVertex + ":" +
                    string.Join(",", mesh.GetIndices(submesh, false)));
            }

            return string.Join("|", parts);
        }

        /// <summary>
        /// --- Falsifier 4: a merge write that requires triangles of
        /// every submesh of the mesh. A lines submesh that the capture
        /// refused would then throw and block the build. The two
        /// live-equal triangle slots merge, and the lines submesh keeps
        /// its topology and its indices. ---
        /// </summary>
        [Test]
        public void TwoLiveEqualSlotsMergeBesideALinesSubmeshThatStaysUnchanged()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge beside lines");
            AmusePlatformFinishState state = null;
            try
            {
                var sourceMesh = Track(NewSplitQuadMesh());
                sourceMesh.subMeshCount = 3;
                sourceMesh.SetIndices(
                    new[] { 0, 1, 3, 2 }, MeshTopology.LineStrip, 2);
                var first = NewLilToon("lines first", Color.white, 0f);
                var second = NewLilToon("lines second", Color.white, 1f);
                var third = NewLilToon("lines third", Color.red, 1f);
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, first, second, third);
                var sourceBefore = MeshDigest(sourceMesh);

                // NDMF recalculates the UV distribution metrics of every
                // avatar mesh when the build finishes. Unity logs this
                // error once for a mesh with a lines submesh. The error
                // comes from the host, not from AMUSE.
                LogAssert.Expect(
                    LogType.Error,
                    "Failed getting triangles. Submesh topology is lines" +
                    " or points.");
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "the build must complete");
                Assert.That(state.MergedUseCount, Is.EqualTo(2));
                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(new[] { first, third }));
                Assert.That(
                    state.MergeUseRefusals.Single(
                        record => record.SlotIndex == 2).Refusal,
                    Is.EqualTo(MergeUseRefusal.NonTriangleTopology));
                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(built, Is.Not.SameAs(sourceMesh));
                Assert.That(built.subMeshCount, Is.EqualTo(2));
                Assert.That(
                    built.GetTopology(1), Is.EqualTo(MeshTopology.LineStrip));
                Assert.That(built.GetIndices(1), Is.EqualTo(new[] { 0, 1, 3, 2 }));
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore),
                    "the source mesh must stay unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 3: a merge that joins a slot with its own
        /// property block. The block stays on its material index, so it
        /// would land on another submesh after the merge. ---
        /// </summary>
        [Test]
        public void ASlotWithItsOwnPropertyBlockDoesNotMergeAndItsLineNamesTheRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge slot block");
            AmusePlatformFinishState state = null;
            try
            {
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root,
                    "body",
                    sourceMesh,
                    NewLilToon("block first", Color.white, 0f),
                    NewLilToon("block second", Color.white, 1f));
                var block = new MaterialPropertyBlock();
                block.SetColor("_Color", Color.red);
                renderer.SetPropertyBlock(block, 1);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(
                    renderer.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(sourceMesh));
                Assert.That(state.MergedUseCount, Is.EqualTo(0));
                var lines = EntriesWithKey(reports, "amuse.merge.UseRefused");
                Assert.That(lines, Has.Count.EqualTo(1));
                var message = lines[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "material slot 1 of renderer 'body'"));
                Assert.That(message, Does.Contain(
                    AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty) +
                        ":short")));
                Assert.That(message, Does.Contain("Slot 1"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
