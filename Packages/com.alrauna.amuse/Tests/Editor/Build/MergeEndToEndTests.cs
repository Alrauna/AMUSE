using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Presets;
using Alrauna.Amuse.Editor.Semantics;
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
    /// The end to end merge path, stages 1 and 2. Every test drives
    /// one build through <see cref="AvatarProcessor.ProcessAvatar"/> on
    /// a dedicated platform whose plugin runs the production pass
    /// sequence in the production order. Alpha separation and
    /// atlasing are off, so the merge pass is the only moving part.
    /// Every fixture material is a real installed lilToon 2.4.1
    /// material. Spec sections 6.3 to 6.5, 6.8 and 6.11.
    /// </summary>
    public sealed class MergeEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeEndToEnd";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        /// <summary>
        /// Pins the Windows target, and clears the global d4rk
        /// EditorPrefs. With "optimize with default settings when no
        /// component" on, every avatar here would capture d4rk with
        /// settings AMUSE cannot read, and stage 2 would refuse.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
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
        /// Extra Memory is 0 MB, the Safe value, unless the test needs a
        /// merge that adds bytes.
        /// </summary>
        private GameObject NewMergeOnlyRoot(
            string name,
            bool alphaSeparationOn = false,
            int extraMemoryMegabytes = 0)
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
            var extraMemory = serialized.FindProperty("_extraMemoryMegabytes");
            Assert.That(extraMemory, Is.Not.Null,
                "AmuseAvatarOptimizer._extraMemoryMegabytes field pin");
            extraMemory.intValue = extraMemoryMegabytes;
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
        private Material NewLilToon(
            string name, Color color, float deadAngle, string shaderGuid = null)
        {
            var path = AssetDatabase.GUIDToAssetPath(
                shaderGuid ?? LilToonSourceAttestation.SupportedShaderGuid);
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
        /// A lilToon material whose VRChat fallback is hidden, so no
        /// value is fallback-visible and its color may differ inside a
        /// generated group.
        /// </summary>
        private Material NewHiddenFallbackLilToon(
            string name, Color color, string shaderGuid = null)
        {
            var material = NewLilToon(name, color, 0f, shaderGuid);
            material.SetOverrideTag("VRCFallback", "Hidden");
            return material;
        }

        /// <summary>
        /// Every serialized fact of a source material: the shader, the
        /// keywords, the queue, the tags and every saved property.
        /// </summary>
        private static string MaterialDigest(Material material)
        {
            return material.shader.name + "|" + material.renderQueue + "|" +
                   EditorJsonUtility.ToJson(material);
        }

        /// <summary>The vertex buffer bytes of every stream of the mesh.</summary>
        private static long VertexBufferBytes(Mesh mesh)
        {
            long stride = 0;
            for (var stream = 0; stream < mesh.vertexBufferCount; stream++)
            {
                stride += mesh.GetVertexBufferStride(stream);
            }

            return stride * mesh.vertexCount;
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
                Assert.That(refused, Has.Count.EqualTo(1),
                    "slot 1 could join a generated group but differs in a" +
                    " fallback-visible color");
                Assert.That(
                    refused[0].TheError.ToMessage(),
                    Does.Contain(AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(
                            MergeUseRefusal.FallbackValueDiffers) + ":short")));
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
            var uv0 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            var parts = new List<string>
            {
                "submeshes=" + mesh.subMeshCount,
                "vertices=" + mesh.vertexCount,
                "indexFormat=" + mesh.indexFormat,
                "uv0Dimension=" + (mesh.HasVertexAttribute(
                    UnityEngine.Rendering.VertexAttribute.TexCoord0)
                    ? mesh.GetVertexAttributeDimension(
                        UnityEngine.Rendering.VertexAttribute.TexCoord0)
                    : 0),
                string.Join(",", mesh.vertices.Select(
                    vertex => vertex.ToString("R"))),
                string.Join(",", uv0.Select(uv => uv.ToString("R"))),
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

        // --- stage 2 ---------------------------------------------------------

        /// <summary>
        /// Catches a write that keeps both slots, one that draws both
        /// halves with the first color, one that loses the hidden
        /// fallback tag, one that counts other bytes than it adds, and
        /// one that edits a source mesh or material. The two submeshes
        /// share the diagonal's vertices, so a shared vertex that keeps
        /// one ID would color the other half's edge wrong.
        /// </summary>
        [Test]
        public void TwoLilToonSlotsWithDifferentColorsOnOneRendererBecomeOneSlotAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge colors", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, red, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var sourceBefore = MeshDigest(sourceMesh);
                var redBefore = MaterialDigest(red);
                var blueBefore = MaterialDigest(blue);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var merged = renderer.sharedMaterials[0];
                Assert.That(merged, Is.Not.SameAs(red));
                Assert.That(merged, Is.Not.SameAs(blue));
                StringAssert.StartsWith(
                    MergeShaderSource.ShaderNamePrefix, merged.shader.name);
                Assert.That(
                    merged.GetTag("VRCFallback", false, string.Empty),
                    Is.EqualTo("Hidden"),
                    "the generated material keeps the override tags");
                Assert.That(state.AmuseOwnedObjects, Does.Contain(merged));
                Assert.That(
                    state.AmuseOwnedObjects,
                    Does.Contain(merged.GetTexture(
                        LilToonMergeShaderGenerator.TableProperty)));
                var group = state.MergeGroups.Single();
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(state.MergedUseCount, Is.EqualTo(2));

                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(built.subMeshCount, Is.EqualTo(1));
                Assert.That(built.vertexCount, Is.EqualTo(6),
                    "the two diagonal vertices split");
                var table = (Texture2D)merged.GetTexture(
                    LilToonMergeShaderGenerator.TableProperty);
                Assert.That(table.isReadable, Is.False);
                Assert.That(
                    state.MergeAddedBytes,
                    Is.EqualTo(VertexBufferBytes(built) - VertexBufferBytes(sourceMesh) +
                               table.width * table.height * 16L),
                    "the counted bytes are the bytes the clone and the table added");
                Assert.That(group.AddedBytes, Is.EqualTo(state.MergeAddedBytes));

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders its own color as before");

                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore));
                Assert.That(
                    sourceMesh.GetVertexAttributeDimension(
                        UnityEngine.Rendering.VertexAttribute.TexCoord0),
                    Is.EqualTo(2));
                Assert.That(MaterialDigest(red), Is.EqualTo(redBefore));
                Assert.That(MaterialDigest(blue), Is.EqualTo(blueBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The unit quad facing the camera with normals and tangents,
        /// one triangle per submesh, so lighting reads real normals.
        /// </summary>
        private static Mesh NewLitSplitQuadMesh()
        {
            var mesh = NewSplitQuadMesh();
            mesh.normals = Enumerable.Repeat(Vector3.back, 4).ToArray();
            mesh.tangents = Enumerable.Repeat(
                new Vector4(1f, 0f, 0f, 1f), 4).ToArray();
            return mesh;
        }

        /// <summary>
        /// Catches a generated shader whose lit forward path or lighting
        /// statics differ from lilToon's: <c>_AsUnlit</c> is 0, and a
        /// directional light shades both halves.
        /// </summary>
        [Test]
        public void TwoLitSlotsWithDifferentColorsRenderAsBeforeUnderADirectionalLight()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge lit", extraMemoryMegabytes: 1);
            var lightObject = new GameObject("AMUSE merge light");
            var ambientMode = RenderSettings.ambientMode;
            var ambientLight = RenderSettings.ambientLight;
            var ambientProbe = RenderSettings.ambientProbe;
            var disabledLights = new List<Light>();
            AmusePlatformFinishState state = null;
            try
            {
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Directional;
                light.color = new Color(1f, 0.9f, 0.8f, 1f);
                light.intensity = 1.2f;

                // A dim flat ambient keeps lilToon's light limit from
                // clamping the lit and the unlit render to one value.
                var dim = new UnityEngine.Rendering.SphericalHarmonicsL2();
                dim.AddAmbientLight(new Color(0.05f, 0.05f, 0.05f, 1f));
                RenderSettings.ambientMode =
                    UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.05f, 0.05f, 0.05f, 1f);
                RenderSettings.ambientProbe = dim;

                // The scene's own lights would saturate the render, so
                // the fixture light is the only one.
                foreach (var other in UnityEngine.Object.FindObjectsByType<Light>(
                    FindObjectsSortMode.None))
                {
                    if (other != light && other.enabled)
                    {
                        other.enabled = false;
                        disabledLights.Add(other);
                    }
                }

                lightObject.transform.rotation = Quaternion.Euler(30f, -30f, 0f);
                var red = NewHiddenFallbackLilToon(
                    "merge lit red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge lit blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                red.SetFloat("_AsUnlit", 0f);
                blue.SetFloat("_AsUnlit", 0f);
                var sourceMesh = Track(NewLitSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, red, blue);

                light.enabled = false;
                var withoutLight = AtlasEndToEndTests.RenderQuad(renderer);
                light.enabled = true;
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, withoutLight),
                    Is.GreaterThan(20),
                    "fixture precondition: the light changes the render");
                var redBefore = MaterialDigest(red);
                var blueBefore = MaterialDigest(blue);
                var sourceBefore = MeshDigest(sourceMesh);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.MergeGroups.Single().Stage,
                    Is.EqualTo(MergeStage.Generated));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(MaterialDigest(red), Is.EqualTo(redBefore));
                Assert.That(MaterialDigest(blue), Is.EqualTo(blueBefore));
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(lightObject);
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambientLight;
                RenderSettings.ambientProbe = ambientProbe;
                foreach (var other in disabledLights)
                {
                    if (other != null)
                    {
                        other.enabled = true;
                    }
                }
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 5: table values stored where Unity does not
        /// serialize them. The generated material and its table render
        /// the same after NDMF saved them and they are loaded again
        /// from disk. ---
        /// </summary>
        [Test]
        public void TheGeneratedMaterialRendersTheSameAfterTheBuildIsSavedAndReloaded()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                TempFolder + "/Saved");
            var root = NewMergeOnlyRoot("AMUSE merge saved", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge saved red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge saved blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, red, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var sourceBefore = MeshDigest(sourceMesh);
                var redBefore = MaterialDigest(red);
                var blueBefore = MaterialDigest(blue);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var merged = renderer.sharedMaterials.Single();
                var table = merged.GetTexture(
                    LilToonMergeShaderGenerator.TableProperty);
                Assert.That(EditorUtility.IsPersistent(merged), Is.True,
                    "fixture precondition: NDMF saved the material");
                Assert.That(EditorUtility.IsPersistent(table), Is.True,
                    "fixture precondition: NDMF saved the table");

                // The positive control: a value Unity does not serialize.
                merged.SetVectorArray(
                    "_AmuseUnserializedProbe", new[] { Vector4.one });
                Resources.UnloadAsset(merged);
                Resources.UnloadAsset(table);
                var reloaded = renderer.sharedMaterials.Single();
                Assert.That(
                    reloaded.GetVectorArray("_AmuseUnserializedProbe"),
                    Is.Null,
                    "fixture precondition: the material came back from disk");

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore));
                Assert.That(MaterialDigest(red), Is.EqualTo(redBefore));
                Assert.That(MaterialDigest(blue), Is.EqualTo(blueBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The unit quad as two triangles in one submesh.
        /// </summary>
        private static Mesh NewQuadMesh()
        {
            var mesh = NewSplitQuadMesh();
            mesh.subMeshCount = 1;
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            return mesh;
        }

        /// <summary>
        /// Catches a write that changes a source material in place, so
        /// another renderer that keeps it would render the merged look.
        /// </summary>
        [Test]
        public void ASourceMaterialAlsoUsedByAnUnmergedRendererStaysUnchangedThere()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared material", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge shared red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge shared blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var mergingMesh = Track(NewSplitQuadMesh());
                var keepingMesh = Track(NewQuadMesh());
                var merging = NewMeshRenderer(
                    root, "merging", mergingMesh, red, blue);
                var keeping = NewMeshRenderer(
                    root, "keeping", keepingMesh, red);
                merging.enabled = false;
                var keepingBefore = AtlasEndToEndTests.RenderQuad(keeping);
                merging.enabled = true;
                var redBefore = MaterialDigest(red);
                var blueBefore = MaterialDigest(blue);
                var mergingMeshBefore = MeshDigest(mergingMesh);
                var keepingMeshBefore = MeshDigest(keepingMesh);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(merging.sharedMaterials.Length, Is.EqualTo(1),
                    "fixture precondition: the pair merges");
                Assert.That(keeping.sharedMaterials.Single(), Is.SameAs(red));
                Assert.That(MaterialDigest(red), Is.EqualTo(redBefore));
                Assert.That(MaterialDigest(blue), Is.EqualTo(blueBefore));
                Assert.That(MeshDigest(mergingMesh), Is.EqualTo(mergingMeshBefore));
                Assert.That(MeshDigest(keepingMesh), Is.EqualTo(keepingMeshBefore));
                Assert.That(
                    keeping.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(keepingMesh));
                merging.enabled = false;
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        keepingBefore, AtlasEndToEndTests.RenderQuad(keeping)),
                    Is.LessThanOrEqualTo(1));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Catches a write that overwrites data the mesh already holds
        /// in UV0.zw, and a planner that drops the canonical merge of
        /// the live-equal slots when stage 2 refuses.
        /// </summary>
        [Test]
        public void AMeshWithFourComponentUv0RefusesStageTwoButStillCollapsesLiveEqualSlots()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge wide uv");
            AmusePlatformFinishState state = null;
            try
            {
                var sourceMesh = Track(NewSplitQuadMesh(3));
                var wide = new List<Vector4>
                {
                    new Vector4(0f, 0f, 0.25f, 0.75f),
                    new Vector4(1f, 0f, 0.25f, 0.75f),
                    new Vector4(0f, 1f, 0.25f, 0.75f),
                    new Vector4(1f, 1f, 0.25f, 0.75f),
                };
                sourceMesh.SetUVs(0, wide);
                var redA = NewHiddenFallbackLilToon(
                    "wide red a", new Color(0.9f, 0.1f, 0.1f, 1f));
                var redB = NewHiddenFallbackLilToon(
                    "wide red b", new Color(0.9f, 0.1f, 0.1f, 1f));
                redB.SetFloat("_Main2ndTexAngle", 1f);
                var blue = NewHiddenFallbackLilToon(
                    "wide blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, redA, redB, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var sourceBefore = MeshDigest(sourceMesh);
                var materialsBefore = new[] { redA, redB, blue }
                    .Select(MaterialDigest).ToArray();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(new[] { redA, blue }));
                Assert.That(
                    state.MergeGroups.Single().Stage,
                    Is.EqualTo(MergeStage.Canonical));
                Assert.That(
                    state.MergeUseRefusals.Single().Refusal,
                    Is.EqualTo(MergeUseRefusal.IdChannelInUse));
                Assert.That(state.MergeUseRefusals.Single().SlotIndex, Is.EqualTo(2));
                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                var builtUv = new List<Vector4>();
                built.GetUVs(0, builtUv);
                Assert.That(builtUv, Is.EqualTo(wide),
                    "UV0.zw keeps the mesh's own data");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore));
                Assert.That(
                    new[] { redA, redB, blue }.Select(MaterialDigest),
                    Is.EqualTo(materialsBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A lilToon material converted from Standard, so it keeps a
        /// saved <c>_Glossiness</c> that lilToon does not declare and
        /// the VRChat fallback reads.
        /// </summary>
        private Material NewConvertedLilToon(
            string name, float glossiness, float shadowStrength)
        {
            var material = Track(new Material(Shader.Find("Standard"))
            {
                name = name,
            });
            material.SetFloat("_Glossiness", glossiness);
            material.shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
            material.SetFloat("_ShadowStrength", shadowStrength);
            return material;
        }

        /// <summary>
        /// --- Falsifier 6: a generated group that copies a fallback
        /// value the table does not hold from its ID 0 use. The two
        /// materials keep different stale <c>_Glossiness</c> values,
        /// which the VRChat fallback reads, and differ in
        /// <c>_ShadowStrength</c>, which the table could hold. ---
        /// </summary>
        [Test]
        public void AStaleFallbackValueOutsideTheTableKeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge stale fallback");
            AmusePlatformFinishState state = null;
            try
            {
                var low = NewConvertedLilToon("stale low", 0.2f, 0.3f);
                var high = NewConvertedLilToon("stale high", 0.9f, 0.8f);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(
                    root, "body", sourceMesh, low, high);
                var sourceBefore = MeshDigest(sourceMesh);
                var lowBefore = MaterialDigest(low);
                var highBefore = MaterialDigest(high);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(new[] { low, high }));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.FallbackValueDiffers,
                        MergeUseRefusal.FallbackValueDiffers,
                    }));
                Assert.That(
                    state.MergeUseRefusals[0].Detail, Does.Contain("_Glossiness"));
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(sourceBefore));
                Assert.That(MaterialDigest(low), Is.EqualTo(lowBefore));
                Assert.That(MaterialDigest(high), Is.EqualTo(highBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- texture routes and Extra Memory (spec 6.6, 6.10) -------------

        /// <summary>
        /// Every fact of a source texture: its contents, its serialized
        /// state and the settings of its importer.
        /// </summary>
        private static string TextureDigest(Texture2D texture)
        {
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
            return texture.imageContentsHash + "|" +
                   EditorJsonUtility.ToJson(texture) + "|" +
                   (importer == null ? "no importer" : EditorJsonUtility.ToJson(importer));
        }

        /// <summary>
        /// One imported, mipmapped, uncompressed source of
        /// <paramref name="size"/> texels: a checker of 16 texel blocks,
        /// or one color when both colors are equal. Bilinear filtering
        /// keeps the render comparison stable. The default
        /// <paramref name="anisoLevel"/> of 0 also keeps anisotropic
        /// filtering off under Forced On. A level of 1 or more lets
        /// Forced On raise it.
        /// </summary>
        private static Texture2D ImportTexture(
            string name, Color32 even, Color32 odd, int size = 64, int anisoLevel = 0)
        {
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    pixels[y * size + x] = ((x / 16 + y / 16) % 2 == 0) ? even : odd;
                }
            }

            return TestTextureImport.WritePng(
                TempFolder + "/" + name + ".png",
                size,
                size,
                pixels,
                importer =>
                {
                    importer.mipmapEnabled = true;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.anisoLevel = anisoLevel;
                });
        }

        /// <summary>
        /// A fresh lilToon 2.4.1 material, whose VRChat fallback reads
        /// the main texture, with a pattern on the main texture.
        /// </summary>
        private Material NewPatternLilToon(string name, Texture2D mainTexture)
        {
            var material = NewLilToon(name, Color.white, 0f);
            material.SetTexture("_MainTex", mainTexture);
            return material;
        }

        /// <summary>
        /// A lilToon material with a dark base and the matcap on, so the
        /// matcap texture decides the color of the slot.
        /// </summary>
        private Material NewMatcapLilToon(string name, Texture2D matcap)
        {
            var material = NewLilToon(name, new Color(0.2f, 0.2f, 0.2f, 1f), 0f);
            material.SetFloat("_UseMatCap", 1f);
            material.SetTexture("_MatCapTex", matcap);
            return material;
        }

        /// <summary>
        /// --- Falsifier 7: an atlas route that rewrites UV0 for one
        /// page while the merged material keeps a source texture, or
        /// that maps a use onto another use's region. Two lilToon slots
        /// whose different main textures the atlas capture admits share
        /// one page on one merged material, with the fallback reading
        /// the main texture, and each half renders as before. The
        /// Atlasing switch stays off. ---
        /// </summary>
        [Test]
        public void DifferentMainTexturesOnTheAtlasRouteShareOnePageAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge atlas", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge atlas red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "merge atlas green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                var red = NewPatternLilToon("merge atlas red", redTexture);
                var green = NewPatternLilToon("merge atlas green", greenTexture);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var merged = renderer.sharedMaterials[0];
                var page = merged.GetTexture("_MainTex");
                Assert.That(page, Is.Not.SameAs(redTexture));
                Assert.That(page, Is.Not.SameAs(greenTexture));
                Assert.That(state.AmuseOwnedObjects, Does.Contain(page));
                var group = state.MergeGroups.Single();
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(group.TextureRoutes,
                    Does.Contain(("_MainTex", MergeTextureRoute.AtlasPage)));
                Assert.That(group.AddedBytes, Is.GreaterThan(0));
                Assert.That(state.MergeAddedBytes, Is.EqualTo(group.AddedBytes));

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders its own main texture as before");
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redTexture), TextureDigest(greenTexture),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 8: an array route that orders its layers by
        /// another rule than the ID, or that keeps one source texture
        /// for every ID. Two lilToon slots whose matcaps differ, with
        /// one shape, become array layers on one merged material, and
        /// each half renders its own matcap as before. ---
        /// </summary>
        [Test]
        public void DifferentMatcapTexturesOfEqualShapeBecomeArrayLayersAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge matcap", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var redMatcap = ImportTexture(
                    "merge matcap red", new Color32(150, 10, 10, 200), new Color32(150, 10, 10, 200), 32);
                var greenMatcap = ImportTexture(
                    "merge matcap green", new Color32(10, 130, 20, 200), new Color32(10, 130, 20, 200), 32);
                var red = NewMatcapLilToon("merge matcap red", redMatcap);
                var green = NewMatcapLilToon("merge matcap green", greenMatcap);
                var sourceMesh = Track(NewLitSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                renderer.sharedMaterials = new[] { red, red };
                var allRed = AtlasEndToEndTests.RenderQuad(renderer);
                renderer.sharedMaterials = new[] { red, green };
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(before, allRed),
                    Is.GreaterThan(20),
                    "fixture precondition: the matcap decides the color of a half");
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redMatcap), TextureDigest(greenMatcap),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var merged = renderer.sharedMaterials[0];
                var array = merged.GetTexture("_MatCapTex") as Texture2DArray;
                Assert.That(array, Is.Not.Null);
                Assert.That(array.depth, Is.EqualTo(2));
                Assert.That(state.AmuseOwnedObjects, Does.Contain(array));
                var group = state.MergeGroups.Single();
                Assert.That(group.TextureRoutes,
                    Is.EqualTo(new[] { ("_MatCapTex", MergeTextureRoute.ArrayLayer) }));

                // --- Falsifier 13 (I9.2, R12): a budget that subtracts
                // the sources it thinks the merge frees. Both matcaps are
                // used by these two slots only, and the array still
                // counts in full, because nothing proves that no other
                // object references them. ---
                var arrayBytes = 2 * AtlasBudget.TextureBytes(
                    redMatcap.width, redMatcap.height,
                    redMatcap.graphicsFormat, redMatcap.mipmapCount);
                Assert.That(group.AddedBytes, Is.GreaterThanOrEqualTo(arrayBytes));
                Assert.That(state.MergeAddedBytes, Is.EqualTo(group.AddedBytes));

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders its own matcap as before");
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redMatcap), TextureDigest(greenMatcap),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Catches an array route that stretches one matcap to the size
        /// of the other. Matcaps of different sizes keep their slots and
        /// refuse with TextureNotMergeable.
        /// </summary>
        [Test]
        public void MatcapTexturesOfDifferentSizesRefuseWithTextureNotMergeable()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge matcap sizes", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var small = ImportTexture(
                    "merge matcap small", new Color32(150, 10, 10, 200), new Color32(150, 10, 10, 200), 32);
                var large = ImportTexture(
                    "merge matcap large", new Color32(10, 130, 20, 200), new Color32(10, 130, 20, 200), 64);
                var red = NewMatcapLilToon("merge matcap small", small);
                var green = NewMatcapLilToon("merge matcap large", large);
                var sourceMesh = Track(NewLitSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(small), TextureDigest(large),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, green }));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.TextureNotMergeable,
                        MergeUseRefusal.TextureNotMergeable,
                    }));
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("'_MatCapTex'"));
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(small), TextureDigest(large),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 1: a fallback-visible texture routed to an array. _MainTex outside the atlas route refuses, never an array. ---
        /// <summary>
        /// Both main textures carry a tiling of 2, which the atlas
        /// capture refuses, so the textures stay outside the atlas
        /// route. lilToon could sample <c>_MainTex</c> from an array,
        /// but the VRChat fallback could not.
        /// </summary>
        [Test]
        public void AFallbackVisibleTextureNeverBecomesAnArrayLayer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge fallback texture", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge fallback red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "merge fallback green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                var red = NewPatternLilToon("merge fallback red", redTexture);
                var green = NewPatternLilToon("merge fallback green", greenTexture);
                red.SetTextureScale("_MainTex", new Vector2(2f, 2f));
                green.SetTextureScale("_MainTex", new Vector2(2f, 2f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, green }));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.AmuseOwnedObjects.OfType<Texture2DArray>(), Is.Empty,
                    "no array was built");
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.TextureNotMergeable,
                        MergeUseRefusal.TextureNotMergeable,
                    }));
                Assert.That(state.MergeUseRefusals[0].Detail,
                    Does.Contain("'_MainTex'").And.Contain("atlas"));
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redTexture), TextureDigest(greenTexture),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The orthographic size of the far view. The unit quad then
        /// spans 8 of the 128 rendered pixels, so a 64 texel texture
        /// puts 8 texels under each pixel, and the view samples mip 3.
        /// </summary>
        private const float FarViewSize = 8f;

        /// <summary>
        /// The horizontal scale of the stretched far view. The quad
        /// then spans 64 by 8 pixels: one texel per pixel across and 8
        /// down. Without anisotropic filtering the GPU picks mip 3 by
        /// the long axis. With it, the GPU takes several samples along
        /// that axis from a finer level.
        /// </summary>
        private const float StretchedViewScale = 8f;

        /// <summary>
        /// Renders <paramref name="renderer"/> in the far view, its
        /// object stretched by <paramref name="stretch"/> along x for
        /// the duration of the render.
        /// </summary>
        private static Color32[] RenderFar(Renderer renderer, float stretch = 1f)
        {
            var transform = renderer.transform;
            var saved = transform.localScale;
            transform.localScale = new Vector3(stretch, 1f, 1f);
            try
            {
                return AtlasEndToEndTests.RenderQuad(renderer, FarViewSize);
            }
            finally
            {
                transform.localScale = saved;
            }
        }

        /// <summary>
        /// The mip level the far view samples on <paramref name="mesh"/>,
        /// stretched by <paramref name="stretch"/>. An unlit 64 texel
        /// texture holds one color per level, with bilinear filtering,
        /// which samples one level, and an anisotropic level of 1, as
        /// the fixture textures of Falsifier 27 have. Every drawn pixel
        /// must name one level.
        /// </summary>
        private static int FarViewMipLevel(Mesh mesh, float stretch = 1f)
        {
            var levels = new[]
            {
                new Color32(255, 0, 0, 255), new Color32(0, 255, 0, 255),
                new Color32(0, 0, 255, 255), new Color32(255, 255, 0, 255),
                new Color32(255, 0, 255, 255), new Color32(0, 255, 255, 255),
                new Color32(255, 255, 255, 255),
            };
            var texture = new Texture2D(64, 64, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Bilinear,
                anisoLevel = 1,
            };
            Assert.That(texture.mipmapCount, Is.EqualTo(levels.Length));
            var material = new Material(Shader.Find("Unlit/Texture")) { mainTexture = texture };
            var probe = new GameObject("AMUSE far view probe");
            try
            {
                for (var level = 0; level < levels.Length; level++)
                {
                    var size = 64 >> level;
                    texture.SetPixels32(
                        Enumerable.Repeat(levels[level], size * size).ToArray(), level);
                }

                texture.Apply(false);
                probe.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = probe.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { material, material };
                var drawn = RenderFar(renderer, stretch)
                    .Where(pixel => pixel.a > 0)
                    .Select(pixel => Array.FindIndex(levels, color =>
                        Math.Abs(color.r - pixel.r) <= 1 &&
                        Math.Abs(color.g - pixel.g) <= 1 &&
                        Math.Abs(color.b - pixel.b) <= 1))
                    .Distinct()
                    .ToList();
                Assert.That(drawn, Has.Count.EqualTo(1),
                    "every drawn pixel of the far view samples one level");
                return drawn[0];
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        /// <summary>
        /// --- Falsifier 27 (O3): today's order, which moves different
        /// main textures that the VRChat fallback cannot see onto an
        /// atlas page. At the default Protected Mip Levels of 1 only
        /// mip 0 of a page is an exact copy. The far view samples mip 3
        /// (8 texels per rendered pixel), and the probe confirms that
        /// level on the same mesh, view and filtering before the build.
        /// Arrays are exact at every level, so the near, the far and
        /// the stretched far view render as before with anisotropic
        /// filtering off and with Forced On, the project setting. The
        /// sources have an anisotropic level of 1, so Forced On raises
        /// it. The stretched probe proves that the sampler really
        /// differs: mip 3 with filtering off, a finer level with Forced
        /// On. The animator clip only gives the source clip check a
        /// clip. ---
        /// </summary>
        [TestCase(AnisotropicFiltering.Disable)]
        [TestCase(AnisotropicFiltering.ForceEnable)]
        public void HiddenFallbackMainTexturesBecomeArrayLayersAndRenderAsBeforeInAFarView(
            AnisotropicFiltering filtering)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            using var filteringPin = new AnisotropicFilteringPin(filtering);
            var root = NewMergeOnlyRoot("AMUSE merge far view", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                // Alpha below 255 keeps the import four-channel. An
                // opaque three-channel source cannot become an array
                // layer, so it would take the atlas route.
                var redTexture = ImportTexture(
                    "merge far red", new Color32(220, 40, 40, 250), new Color32(40, 40, 220, 250),
                    anisoLevel: 1);
                var greenTexture = ImportTexture(
                    "merge far green", new Color32(40, 200, 60, 250), new Color32(220, 200, 40, 250),
                    anisoLevel: 1);
                Assert.That(
                    redTexture.graphicsFormat,
                    Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB),
                    "fixture precondition: the sources import as four-channel textures");
                var red = NewHiddenFallbackLilToon("merge far red", Color.white);
                var green = NewHiddenFallbackLilToon("merge far green", Color.white);
                red.SetTexture("_MainTex", redTexture);
                green.SetTexture("_MainTex", greenTexture);
                var sourceMesh = Track(NewSplitQuadMesh());
                Assert.That(FarViewMipLevel(sourceMesh), Is.EqualTo(3),
                    "fixture precondition: the far view samples mip 3");
                var stretchedLevel = FarViewMipLevel(sourceMesh, StretchedViewScale);
                if (filtering == AnisotropicFiltering.ForceEnable)
                {
                    Assert.That(stretchedLevel, Is.LessThan(3),
                        "fixture precondition: Forced On filters the stretched view anisotropically");
                }
                else
                {
                    Assert.That(stretchedLevel, Is.EqualTo(3),
                        "fixture precondition: without anisotropic filtering the long axis picks mip 3");
                }

                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var clip = Track(new AnimationClip { name = "merge far toggle" });
                clip.SetCurve("body", typeof(GameObject), "m_IsActive", AnimationCurve.Constant(0f, 1f, 1f));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE merge far view graph", clip);
                var near = AtlasEndToEndTests.RenderQuad(renderer);
                var far = RenderFar(renderer);
                var stretched = RenderFar(renderer, StretchedViewScale);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture), ClipDigest(clip),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        near, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the near view renders as before");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        far, RenderFar(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the far view renders as before at mip 3");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        stretched, RenderFar(renderer, StretchedViewScale)),
                    Is.LessThanOrEqualTo(1),
                    "the stretched far view renders as before");
                var array = renderer.sharedMaterials[0].GetTexture("_MainTex") as Texture2DArray;
                Assert.That(array, Is.Not.Null);
                Assert.That(array.depth, Is.EqualTo(2));
                Assert.That(array.mipmapCount, Is.EqualTo(redTexture.mipmapCount));
                Assert.That(array.anisoLevel, Is.EqualTo(1),
                    "the array keeps the level that Forced On raises");
                var group = state.MergeGroups.Single();
                Assert.That(group.TextureRoutes,
                    Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.ArrayLayer) }));

                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redTexture), TextureDigest(greenTexture), ClipDigest(clip),
                    },
                    Is.EqualTo(digests),
                    "every source mesh, material, texture and clip stays unchanged");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 28 (O3): an array route that drops the tiling
        /// and offset of a texture whose layers differ, so every ID
        /// reads ID 0's tiling. Under a hidden fallback the atlas route
        /// refused differing tiling, and arrays now take such textures
        /// first. Two different main textures, one tiled twice and
        /// shifted, become array layers with a per-ID tiling, and each
        /// half renders as before. ---
        /// </summary>
        [Test]
        public void ArrayMainTexturesWithDifferentTilingRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge array tiling", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge array tiling red", new Color32(220, 40, 40, 250), new Color32(40, 40, 220, 250));
                var greenTexture = ImportTexture(
                    "merge array tiling green", new Color32(40, 200, 60, 250), new Color32(220, 200, 40, 250));
                var red = NewHiddenFallbackLilToon("merge array tiling red", Color.white);
                var green = NewHiddenFallbackLilToon("merge array tiling green", Color.white);
                red.SetTexture("_MainTex", redTexture);
                green.SetTexture("_MainTex", greenTexture);
                green.SetTextureScale("_MainTex", new Vector2(2f, 1f));
                green.SetTextureOffset("_MainTex", new Vector2(0.25f, 0f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var untiled = Track(new Material(green));
                untiled.SetTextureScale("_MainTex", Vector2.one);
                untiled.SetTextureOffset("_MainTex", Vector2.zero);
                renderer.sharedMaterials = new[] { red, untiled };
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.GreaterThan(20),
                    "fixture precondition: the tiling decides the pattern of a half");
                renderer.sharedMaterials = new[] { red, green };
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders its own texture with its own tiling as before");
                Assert.That(
                    renderer.sharedMaterials[0].GetTexture("_MainTex"), Is.InstanceOf<Texture2DArray>());
                Assert.That(state.MergeGroups.Single().TextureRoutes,
                    Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.ArrayLayer) }));
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redTexture), TextureDigest(greenTexture),
                    },
                    Is.EqualTo(digests),
                    "every source mesh, material and texture stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 9: tiling held where the shader cannot read it
        /// per ID (H7). Two slots share one main texture with different
        /// tiling. Each ID reads its own tiling from the table, and each
        /// half renders as before. ---
        /// </summary>
        [Test]
        public void EqualTexturesWithDifferentTilingRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge tiling", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var texture = ImportTexture(
                    "merge tiling", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var once = NewHiddenFallbackLilToon("merge tiling once", Color.white);
                var twice = NewHiddenFallbackLilToon("merge tiling twice", Color.white);
                once.SetTexture("_MainTex", texture);
                twice.SetTexture("_MainTex", texture);
                twice.SetTextureScale("_MainTex", new Vector2(2f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, once, twice);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(once), MaterialDigest(twice),
                    TextureDigest(texture),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(renderer.sharedMaterials[0].GetTexture("_MainTex"), Is.SameAs(texture));
                Assert.That(state.MergeGroups.Single().TextureRoutes, Is.Empty);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders with its own tiling as before");
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(once), MaterialDigest(twice),
                        TextureDigest(texture),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 10: a budget the pass never applies (P6). At
        /// 0 MB, a pair that needs a generated group keeps
        /// both slots, each refuses with ExtraMemoryBudget, and the
        /// detail states the value and the limit in MB and in bytes. ---
        /// </summary>
        [Test]
        public void AGeneratedPairOverExtraMemoryKeepsItsSlotsAndStatesTheLimit()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge over budget");
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge budget red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge budget blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, blue);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, blue }));
                Assert.That(
                    renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.MergeAddedBytes, Is.EqualTo(0));
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.ExtraMemoryBudget,
                        MergeUseRefusal.ExtraMemoryBudget,
                    }));
                Assert.That(state.MergeUseRefusals[0].Detail,
                    Does.Contain(" bytes). Extra Memory allows 0.0 MB (0 bytes)."));
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue) },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 26: a budget that drops a generated group and
        /// lets nothing fall back to stage 1. Under the shipped Safe
        /// preset, Extra Memory is 0 MB. The renderer holds [A, A, B, B],
        /// where A and B differ in a table color. The generated group of
        /// all four slots does not fit, so the canonical groups {A, A}
        /// and {B, B} form: two slots that render as before, with every
        /// source mesh and material unchanged. ---
        /// </summary>
        [Test]
        public void UnderSafeADroppedGeneratedGroupStillMergesItsEqualSlots()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge safe fallback");
            AmusePlatformFinishState state = null;
            try
            {
                Assert.That(
                    PresetFileStore.TryLoadAll(out var presets, out var failedFile, out var failure),
                    Is.True,
                    "fixture precondition: the shipped presets must load: " + failedFile + " " + failure);
                var safe = presets.Single(preset => preset.Name == "Safe");
                var optimizer = new SerializedObject(
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                PresetApplier.Apply(safe, optimizer);
                optimizer.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>().ExtraMemoryMegabytes,
                    Is.EqualTo(0),
                    "fixture precondition: Safe admits no Extra Memory");

                var a = NewHiddenFallbackLilToon("safe fallback a", PairRed);
                var b = NewHiddenFallbackLilToon("safe fallback b", PairBlue);
                var sourceMesh = Track(NewSplitQuadMesh(4));
                var renderer = NewMeshRenderer(root, "body", sourceMesh, a, a, b, b);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                var digests = new[] { MeshDigest(sourceMesh), MaterialDigest(a), MaterialDigest(b) };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal + ": " + record.Detail),
                    Is.Empty);
                Assert.That(
                    state.MergeGroups.Select(group => group.Mode + " " + group.Stage + " " + group.AddedBytes),
                    Is.EqualTo(new[] { "WithinRenderer Canonical 0", "WithinRenderer Canonical 0" }));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { a, b }));
                Assert.That(state.MergeAddedBytes, Is.EqualTo(0));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the two merged slots render as the four slots did");
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(a), MaterialDigest(b) },
                    Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 11: a byte count that misses what a split copies
        /// besides the vertex streams (H8). On a skinned mesh with blend
        /// shapes, the bytes the merge states are at least the bytes the
        /// clone really grew by: the widened UV0, the split vertices,
        /// their bone weights and their blend shape deltas. ---
        /// </summary>
        [Test]
        public void TheStatedBytesCoverTheRealGrowthOfASkinnedCloneWithBlendShapes()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge skinned bytes", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge skinned red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon(
                    "merge skinned blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                sourceMesh.boneWeights = Enumerable.Repeat(
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f }, 4).ToArray();
                sourceMesh.bindposes = new[] { Matrix4x4.identity };
                var delta = Enumerable.Repeat(new Vector3(0.01f, 0.02f, 0.03f), 4).ToArray();
                sourceMesh.AddBlendShapeFrame("first", 100f, delta, delta, delta);
                sourceMesh.AddBlendShapeFrame("second", 100f, delta, delta, delta);
                var child = new GameObject("body");
                child.transform.SetParent(root.transform, false);
                var renderer = child.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = sourceMesh;
                renderer.bones = new[] { child.transform };
                renderer.rootBone = child.transform;
                renderer.sharedMaterials = new[] { red, blue };
                var sourceBytes = UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(sourceMesh);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1),
                    "fixture precondition: the pair merges");
                var clone = renderer.sharedMesh;
                Assert.That(clone.vertexCount, Is.EqualTo(6),
                    "fixture precondition: the two diagonal vertices split");
                Assert.That(clone.blendShapeCount, Is.EqualTo(2));
                var growth =
                    UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(clone) - sourceBytes;
                Assert.That(
                    growth,
                    Is.GreaterThan(VertexBufferBytes(clone) - VertexBufferBytes(sourceMesh)),
                    "fixture precondition: the copies carry more than the vertex streams");
                Assert.That(state.MergeAddedBytes, Is.GreaterThanOrEqualTo(growth));
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue) },
                    Is.EqualTo(digests));
                Assert.That(sourceMesh.blendShapeCount, Is.EqualTo(2));
                Assert.That(sourceMesh.boneWeights.Length, Is.EqualTo(4));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 14 (C9.1): an emission map the atlas leaves off
        /// the page rides along. The atlas capture admits both slots
        /// while their emission maps read UV1, so only the main textures
        /// go on the page. The emission maps differ, and the VRChat
        /// fallback reads them, so they may not become an array. A merge
        /// would show the first slot's emission on both halves. Both
        /// slots refuse with TextureNotMergeable. ---
        /// </summary>
        [Test]
        public void ADifferentEmissionMapReadThroughAnotherUvKeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge emission uv", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge emission red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "merge emission green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                var redGlow = ImportTexture(
                    "merge emission red glow", new Color32(90, 0, 0, 255), new Color32(0, 0, 90, 255));
                var greenGlow = ImportTexture(
                    "merge emission green glow", new Color32(0, 90, 0, 255), new Color32(90, 90, 0, 255));
                var red = NewPatternLilToon("merge emission red", redTexture);
                var green = NewPatternLilToon("merge emission green", greenTexture);
                foreach (var (material, glow) in new[] { (red, redGlow), (green, greenGlow) })
                {
                    material.SetFloat("_UseEmission", 1f);
                    material.SetTexture("_EmissionMap", glow);
                    material.SetFloat("_EmissionMap_UVMode", 1f);
                }

                var sourceMesh = Track(NewSplitQuadMesh());
                // The emission maps read UV1, so the mesh holds a real UV1
                // channel. Without it Unity reads UV0, and the atlas capture
                // refuses both slots.
                sourceMesh.SetUVs(1, new List<Vector2>(sourceMesh.uv));
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture),
                    TextureDigest(redGlow), TextureDigest(greenGlow),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, green }));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.TextureNotMergeable,
                        MergeUseRefusal.TextureNotMergeable,
                    }));
                Assert.That(state.MergeUseRefusals[0].Detail,
                    Does.Contain("'_EmissionMap'").And.Contain("does not place it on a page"),
                    "the atlas capture admitted both slots, and the emission maps stay off the page");
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                        TextureDigest(redTexture), TextureDigest(greenTexture),
                        TextureDigest(redGlow), TextureDigest(greenGlow),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 35: an emission map on a missing UV1. Unity feeds
        /// UV0 to a missing mesh channel. Two slots with different main
        /// textures share one emission map on UV mode 1, on a mesh without
        /// UV1. A merge would put the main textures on a page and rewrite
        /// UV0, so the bound emission map would follow the page
        /// coordinates. The atlas capture refuses both slots, so the merge
        /// refuses them with TextureNotMergeable, and the render stays
        /// within 1. ---
        /// </summary>
        [Test]
        public void AnEmissionMapOnAMissingUv1KeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge missing uv1", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge missing uv1 red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "merge missing uv1 green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                var glow = ImportTexture(
                    "merge missing uv1 glow", new Color32(120, 0, 0, 255), new Color32(0, 0, 120, 255));
                var red = NewPatternLilToon("merge missing uv1 red", redTexture);
                var green = NewPatternLilToon("merge missing uv1 green", greenTexture);
                foreach (var material in new[] { red, green })
                {
                    material.SetFloat("_UseEmission", 1f);
                    material.SetTexture("_EmissionMap", glow);
                    material.SetFloat("_EmissionMap_UVMode", 1f);
                }

                var sourceMesh = Track(NewSplitQuadMesh());
                Assert.That(
                    sourceMesh.HasVertexAttribute(
                        UnityEngine.Rendering.VertexAttribute.TexCoord1),
                    Is.False,
                    "fixture precondition: the mesh has no UV1");
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var before = AtlasEndToEndTests.RenderQuad(renderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the built renderer must render as its source did");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, green }));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.TextureNotMergeable,
                        MergeUseRefusal.TextureNotMergeable,
                    }));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 12: a write that leaves an empty or half-built
        /// layer, or keeps the merge, when the source read path cannot
        /// read a source. The pages and arrays are built before any
        /// change, so both slots keep their materials and the mesh,
        /// each refuses with SourceAcquisitionFailed, and no texture the
        /// group built survives in the state. Checked for the array
        /// route and for the atlas route. ---
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AnUnreadableSourceWithdrawsTheGroupBeforeAnyChange(bool atlasRoute)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge unreadable", extraMemoryMegabytes: 4);
            var originalAcquire = AtlasPass.AcquireSource;
            AmusePlatformFinishState state = null;
            try
            {
                var firstTexture = atlasRoute
                    ? ImportTexture("merge unreadable red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255))
                    : ImportTexture("merge unreadable red", new Color32(150, 10, 10, 200), new Color32(150, 10, 10, 200), 32);
                var secondTexture = atlasRoute
                    ? ImportTexture("merge unreadable green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255))
                    : ImportTexture("merge unreadable green", new Color32(10, 130, 20, 200), new Color32(10, 130, 20, 200), 32);
                var first = atlasRoute
                    ? NewPatternLilToon("merge unreadable red", firstTexture)
                    : NewMatcapLilToon("merge unreadable red", firstTexture);
                var second = atlasRoute
                    ? NewPatternLilToon("merge unreadable green", secondTexture)
                    : NewMatcapLilToon("merge unreadable green", secondTexture);
                var sourceMesh = Track(NewLitSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, first, second);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(first), MaterialDigest(second),
                    TextureDigest(firstTexture), TextureDigest(secondTexture),
                };
                AtlasPass.AcquireSource =
                    (Texture2D source, int count, out AtlasSourceImage image) =>
                    {
                        if (source == secondTexture)
                        {
                            image = null;
                            return false;
                        }

                        return originalAcquire(source, count, out image);
                    };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { first, second }));
                Assert.That(
                    renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.MergedUseCount, Is.EqualTo(0));
                Assert.That(state.MergeAddedBytes, Is.EqualTo(0));
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.SourceAcquisitionFailed,
                        MergeUseRefusal.SourceAcquisitionFailed,
                    }));
                Assert.That(state.MergeUseRefusals[0].Detail,
                    Does.Contain("'" + secondTexture.name + "'"));
                Assert.That(
                    state.AmuseOwnedObjects.Where(owned => owned is Texture),
                    Is.Empty,
                    "no page and no array of the withdrawn group survives");
                Assert.That(
                    new[]
                    {
                        MeshDigest(sourceMesh), MaterialDigest(first), MaterialDigest(second),
                        TextureDigest(firstTexture), TextureDigest(secondTexture),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                AtlasPass.AcquireSource = originalAcquire;
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- animated material properties (spec 6.7) -----------------------

        private const string AnimatedParameter = "On";

        private static readonly Color SharedColor = new Color(0.8f, 0.25f, 0.2f, 1f);
        private static readonly Color AnimatedColor = new Color(0.25f, 0.3f, 0.85f, 1f);

        /// <summary>
        /// Catches a planner that refuses an animated color in a
        /// generated group although every slot shows one value, one
        /// that turns it into per-ID uniforms with duplicated curves,
        /// and a write that changes the shared value. The slots share
        /// the animated color and differ in the tiling of one texture.
        /// </summary>
        [Test]
        public void AnAnimatedColorThatOnlySharedDefaultsUseStaysOneUniform()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixture = NewAnimatedColorFixture("shared", writeDefaults: true);
            var root = fixture.NewRoot(this);
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = root.GetComponentInChildren<MeshRenderer>();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(state.MergeGroups.Single().Stage, Is.EqualTo(MergeStage.Generated));
                var merged = renderer.sharedMaterials.Single();
                StringAssert.StartsWith(
                    MergeShaderSource.ShaderNamePrefix, merged.shader.name);
                Assert.That(merged.shader.FindPropertyIndex("_Color"), Is.GreaterThanOrEqualTo(0));
                Assert.That(
                    merged.shader.FindPropertyIndex(
                        LilToonMergeShaderGenerator.PerIdName("_Color", 0)),
                    Is.EqualTo(-1),
                    "a color every slot shows alike gets no per-ID uniform");
                Assert.That(
                    merged.GetVector("_Color"), Is.EqualTo(fixture.First.GetVector("_Color")),
                    "the merged material keeps the shared value");

                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).ToList();
                Assert.That(committed, Has.No.Member(fixture.ColorClip),
                    "fixture precondition: the build animates a copy of the source clip");
                var bindings = committed
                    .SelectMany(clip => AnimationUtility.GetCurveBindings(clip))
                    .Select(binding => binding.propertyName)
                    .ToList();
                Assert.That(bindings, Does.Contain("material._Color.r"));
                Assert.That(
                    bindings.Where(name => name.Contains("_AmuseId")), Is.Empty,
                    "a shared uniform needs no duplicated curve");
                fixture.AssertSourcesUnchanged();
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, fixture.Controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 15: a merge that keeps the animated color right
        /// in one view only. The merged slot must render as the two
        /// slots did with the animator off (the authored values a
        /// viewer who blocks the avatar's animations sees), and with it
        /// running: before the first write, while the color state runs
        /// and after it exits, with write defaults on and off, the
        /// states Unity was measured in. A table entry would ignore the
        /// animated value, and a wrong shared value would show before
        /// the first write. ---
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void TheAnimatedColorRendersAsBeforeInEveryPinnedState(bool writeDefaults)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixture = NewAnimatedColorFixture(
                writeDefaults ? "write defaults" : "no write defaults", writeDefaults);
            Color32[][] before;
            var reference = new GameObject("AMUSE merge animated reference");
            try
            {
                before = RenderViews(fixture.AddBody(reference));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(reference);
            }

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(before[1], before[2]),
                Is.GreaterThan(20),
                "fixture precondition: the animated color renders far from the shared one");

            var root = fixture.NewRoot(this);
            AmusePlatformFinishState state = null;
            try
            {
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(state.MergeGroups.Single().Stage, Is.EqualTo(MergeStage.Generated));
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                Assert.That(renderer.sharedMaterials, Has.Length.EqualTo(1));

                var after = RenderViews(renderer);

                var views = new[]
                {
                    "the authored view with the animator off",
                    "the running view before the first write",
                    "the running view while the color state runs",
                    "the running view after the color state exits",
                };
                for (var view = 0; view < views.Length; view++)
                {
                    Assert.That(
                        AtlasEndToEndTests.LargestChannelDifference(before[view], after[view]),
                        Is.LessThanOrEqualTo(1),
                        views[view] + " renders as before");
                }

                fixture.AssertSourcesUnchanged();
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, fixture.Controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// One body of two hidden-fallback lilToon slots with the same
        /// color and the same checker texture in different tilings, so
        /// the slots form a generated group, and an animator whose on
        /// state sets that color on every channel.
        /// </summary>
        private sealed class AnimatedColorFixture
        {
            internal Mesh Mesh;
            internal Material First;
            internal Material Second;
            internal Texture2D Texture;
            internal AnimatorController Controller;
            internal AnimationClip ColorClip;
            private string[] _digests;

            /// <summary>Adds the body and the animator to an avatar root.</summary>
            internal Renderer AddBody(GameObject root)
            {
                var renderer = NewMeshRenderer(root, "body", Mesh, First, Second);
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.runtimeAnimatorController = Controller;
                return renderer;
            }

            internal GameObject NewRoot(MergeEndToEndTests tests)
            {
                var root = tests.NewMergeOnlyRoot(
                    "AMUSE merge animated color", extraMemoryMegabytes: 1);
                AddBody(root);
                _digests = Digests();
                return root;
            }

            internal void AssertSourcesUnchanged()
            {
                Assert.That(Digests(), Is.EqualTo(_digests),
                    "every source mesh, material, texture and clip stays unchanged");
            }

            private string[] Digests()
            {
                return new[]
                {
                    MeshDigest(Mesh), MaterialDigest(First), MaterialDigest(Second),
                    TextureDigest(Texture), ClipDigest(ColorClip),
                };
            }
        }

        private AnimatedColorFixture NewAnimatedColorFixture(string name, bool writeDefaults)
        {
            var texture = ImportTexture(
                "merge animated " + name,
                new Color32(230, 230, 230, 255),
                new Color32(90, 90, 90, 255));
            var first = NewHiddenFallbackLilToon("merge animated once", SharedColor);
            var second = NewHiddenFallbackLilToon("merge animated twice", SharedColor);
            first.SetTexture("_MainTex", texture);
            second.SetTexture("_MainTex", texture);
            second.SetTextureScale("_MainTex", new Vector2(2f, 1f));

            var controller = Track(new AnimatorController { name = "AMUSE merge animated color" });
            controller.AddParameter(AnimatedParameter, AnimatorControllerParameterType.Bool);
            controller.AddLayer("Base");
            var machine = controller.layers[0].stateMachine;
            Track(machine);
            var off = machine.AddState("Off");
            off.motion = Track(new AnimationClip { name = "off" });
            off.writeDefaultValues = writeDefaults;
            var colorClip = Track(new AnimationClip { name = "color" });
            var channels = new[] { "r", "g", "b", "a" };
            for (var channel = 0; channel < channels.Length; channel++)
            {
                colorClip.SetCurve(
                    "body", typeof(MeshRenderer), "material._Color." + channels[channel],
                    AnimationCurve.Constant(0f, 1f, AnimatedColor[channel]));
            }

            var on = machine.AddState("On");
            on.motion = colorClip;
            on.writeDefaultValues = writeDefaults;
            machine.defaultState = off;
            AddInstantTransition(off, on, AnimatorConditionMode.If);
            AddInstantTransition(on, off, AnimatorConditionMode.IfNot);

            return new AnimatedColorFixture
            {
                Mesh = Track(NewSplitQuadMesh()),
                First = first,
                Second = second,
                Texture = texture,
                Controller = controller,
                ColorClip = colorClip,
            };
        }

        private static void AddInstantTransition(
            AnimatorState from, AnimatorState to, AnimatorConditionMode mode)
        {
            var transition = from.AddTransition(to);
            transition.AddCondition(mode, 0f, AnimatedParameter);
            transition.hasExitTime = false;
            transition.duration = 0f;
        }

        /// <summary>
        /// The renders of the renderer in four views: the authored view
        /// with the animator off, then, with the animator running,
        /// before any write, while the on state runs and after it
        /// exits. Each step asserts the state the animator reached.
        /// <para>
        /// The NDMF build of the test platform leaves a property block
        /// on an animated renderer in edit mode, holding the animator's
        /// slot 0 default. It does so with merging off too, so the merge
        /// write does not set it. Unity never saves a property block, so
        /// a loaded avatar starts without one, and the views start from
        /// no block, as the uploaded avatar does.
        /// </para>
        /// </summary>
        private static Color32[][] RenderViews(Renderer renderer)
        {
            var animator = renderer.GetComponentInParent<Animator>();
            foreach (var animated in animator.GetComponentsInChildren<Renderer>())
            {
                animated.SetPropertyBlock(null);
            }

            animator.enabled = false;
            var authored = AtlasEndToEndTests.RenderQuad(renderer);
            animator.enabled = true;

            animator.Rebind();
            animator.Update(0f);
            Assert.That(animator.isInitialized, Is.True,
                "the animator must bind in edit mode");
            AssertAnimatorState(animator, "Off");
            var rest = AtlasEndToEndTests.RenderQuad(renderer);

            EnterAnimatorState(animator, true);
            AssertAnimatorState(animator, "On");
            var running = AtlasEndToEndTests.RenderQuad(renderer);

            EnterAnimatorState(animator, false);
            AssertAnimatorState(animator, "Off");
            var exited = AtlasEndToEndTests.RenderQuad(renderer);
            return new[] { authored, rest, running, exited };
        }

        /// <summary>
        /// Sets the parameter and evaluates twice: the first update
        /// takes the transition and the second one evaluates the new
        /// state alone.
        /// </summary>
        private static void EnterAnimatorState(Animator animator, bool on)
        {
            animator.SetBool(AnimatedParameter, on);
            animator.Update(1f / 60f);
            animator.Update(1f / 60f);
        }

        private static void AssertAnimatorState(Animator animator, string state)
        {
            Assert.That(
                animator.GetCurrentAnimatorStateInfo(0).IsName(state), Is.True,
                "the animator must have evaluated into " + state);
            Assert.That(animator.IsInTransition(0), Is.False);
        }

        /// <summary>Every float curve of the clip with its keys, as text.</summary>
        private static string ClipDigest(AnimationClip clip)
        {
            return string.Join(
                ";",
                AnimationUtility.GetCurveBindings(clip).Select(binding =>
                    binding.path + "/" + binding.type.Name + "/" + binding.propertyName + "=" +
                    string.Join(",", AnimationUtility.GetEditorCurve(clip, binding).keys
                        .Select(key => key.time.ToString("R") + ":" + key.value.ToString("R")))));
        }

        // --- shared materials for d4rk (spec 6.2, 6.4) ----------------------

        /// <summary>
        /// A skinned renderer of <paramref name="mesh"/> with one bone,
        /// its own transform, under <paramref name="root"/>. The mesh
        /// must carry the weights of <see cref="Skinned"/>.
        /// </summary>
        private static SkinnedMeshRenderer NewSkinned(
            GameObject root, string name, Mesh mesh, params Material[] materials)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.bones = new[] { child.transform };
            renderer.rootBone = child.transform;
            renderer.sharedMaterials = materials;
            return renderer;
        }

        /// <summary>The mesh with every vertex on one bone at bind pose identity.</summary>
        private static Mesh Skinned(Mesh mesh)
        {
            mesh.boneWeights = Enumerable.Repeat(
                new BoneWeight { boneIndex0 = 0, weight0 = 1f }, mesh.vertexCount).ToArray();
            mesh.bindposes = new[] { Matrix4x4.identity };
            return mesh;
        }

        /// <summary>
        /// The mesh squeezed into the left or the right half of the unit
        /// square, so two renderers side by side never overlap in a
        /// render.
        /// </summary>
        private static Mesh InHalf(Mesh mesh, bool right)
        {
            mesh.vertices = mesh.vertices
                .Select(vertex => new Vector3(
                    (right ? 0.5f : 0f) + vertex.x * 0.5f, vertex.y, vertex.z))
                .ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// A skinned renderer of one quad with one bone, its own
        /// transform, under <paramref name="root"/>.
        /// </summary>
        private SkinnedMeshRenderer NewSkinnedQuad(
            GameObject root, string name, Material material)
        {
            return NewSkinned(root, name, Track(Skinned(NewQuadMesh())), material);
        }

        /// <summary>
        /// --- Falsifier 16: a shared group outside the Standard
        /// presence, or one the record does not mark as dependent on
        /// d4rk. Two skinned renderers d4rk merges hold live-equal
        /// lilToon materials. Under the Standard presence both draw one
        /// material, the group counts as dependent on d4rk, and no
        /// limit applies. With a second d4rk component, d4rk's
        /// behavior is unknown, so nothing is shared and the limit
        /// names the cause. ---
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void LiveEqualSlotsOfTwoRenderersD4rkMergesShareOneMaterialOnlyUnderTheStandardPresence(
            bool secondComponent)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared canonical");
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                if (secondComponent)
                {
                    var second = new GameObject("Second");
                    second.transform.SetParent(root.transform, false);
                    D4rkTestFixture.AddStandard(second);
                }

                var firstMaterial = NewLilToon(
                    "shared first", new Color(0.8f, 0.3f, 0.2f, 1f), 0f);
                var secondMaterial = NewLilToon(
                    "shared second", new Color(0.8f, 0.3f, 0.2f, 1f), 1f);
                var a = NewSkinnedQuad(root, "A", firstMaterial);
                var b = NewSkinnedQuad(root, "B", secondMaterial);
                var meshA = a.sharedMesh;
                var meshB = b.sharedMesh;
                var digests = new[]
                {
                    MeshDigest(meshA), MeshDigest(meshB),
                    MaterialDigest(firstMaterial), MaterialDigest(secondMaterial),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.D4rkSharingLimit,
                    Is.EqualTo(secondComponent
                        ? D4rkSharingLimit.MultipleComponents
                        : D4rkSharingLimit.None));
                if (secondComponent)
                {
                    Assert.That(state.MergeGroups, Is.Empty);
                    Assert.That(state.D4rkDependentUseCount, Is.EqualTo(0));
                    Assert.That(b.sharedMaterial, Is.SameAs(secondMaterial));
                }
                else
                {
                    var group = state.MergeGroups.Single();
                    Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                    Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
                    Assert.That(group.D4rkDependent, Is.True);
                    Assert.That(state.D4rkDependentUseCount, Is.EqualTo(2));
                    Assert.That(a.sharedMaterial, Is.SameAs(firstMaterial));
                    Assert.That(b.sharedMaterial, Is.SameAs(firstMaterial),
                        "both renderers draw the material of the first use");
                }

                Assert.That(
                    new[]
                    {
                        MeshDigest(meshA), MeshDigest(meshB),
                        MaterialDigest(firstMaterial), MaterialDigest(secondMaterial),
                    },
                    Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static readonly Color PairRed = new Color(0.9f, 0.1f, 0.1f, 1f);
        private static readonly Color PairBlue = new Color(0.1f, 0.2f, 0.9f, 1f);

        /// <summary>
        /// Two skinned quads side by side that d4rk merges, each with one
        /// hidden-fallback lilToon slot: red on the left, blue on the
        /// right. They differ only in a table color.
        /// </summary>
        private sealed class SharedPair
        {
            internal SkinnedMeshRenderer A;
            internal SkinnedMeshRenderer B;
            internal Material Red;
            internal Material Blue;
            internal Mesh MeshA;
            internal Mesh MeshB;
            private string[] _digests;

            internal void RecordSources()
            {
                _digests = Digests();
            }

            internal void AssertSourcesUnchanged()
            {
                Assert.That(Digests(), Is.EqualTo(_digests),
                    "every source mesh and material stays unchanged");
            }

            private string[] Digests()
            {
                return new[]
                {
                    MeshDigest(MeshA), MeshDigest(MeshB), MaterialDigest(Red), MaterialDigest(Blue),
                };
            }
        }

        /// <summary>
        /// Adds the d4rk component of the Standard presence and the pair
        /// to <paramref name="root"/>, and records the source digests.
        /// </summary>
        private SharedPair AddSharedPair(GameObject root, string name, string shaderGuid = null)
        {
            D4rkTestFixture.AddStandard(root);
            var pair = new SharedPair
            {
                Red = NewHiddenFallbackLilToon(name + " red", PairRed, shaderGuid),
                Blue = NewHiddenFallbackLilToon(name + " blue", PairBlue, shaderGuid),
                MeshA = Track(Skinned(InHalf(NewQuadMesh(), right: false))),
                MeshB = Track(Skinned(InHalf(NewQuadMesh(), right: true))),
            };
            pair.A = NewSkinned(root, "A", pair.MeshA, pair.Red);
            pair.B = NewSkinned(root, "B", pair.MeshB, pair.Blue);
            pair.RecordSources();
            return pair;
        }

        private static List<Vector4> Uv0Of(Mesh mesh)
        {
            var uv0 = new List<Vector4>();
            mesh.GetUVs(0, uv0);
            return uv0;
        }

        private static int Uv0DimensionOf(Mesh mesh)
        {
            return mesh.GetVertexAttributeDimension(
                UnityEngine.Rendering.VertexAttribute.TexCoord0);
        }

        /// <summary>
        /// Renders <paramref name="visible"/> with every other renderer
        /// of its avatar off, then restores them.
        /// </summary>
        private static Color32[] RenderAlone(Renderer visible)
        {
            var all = visible.transform.root.GetComponentsInChildren<Renderer>();
            var enabled = all.Select(renderer => renderer.enabled).ToArray();
            try
            {
                foreach (var renderer in all)
                {
                    renderer.enabled = renderer == visible;
                }

                return AtlasEndToEndTests.RenderQuad(visible);
            }
            finally
            {
                for (var index = 0; index < all.Length; index++)
                {
                    all[index].enabled = enabled[index];
                }
            }
        }

        /// <summary>
        /// --- Falsifier 17: a shared group that gives each renderer its
        /// own material, whose IDs restart on each renderer, or that the
        /// record does not mark as dependent on d4rk. Two skinned
        /// renderers that d4rk merges hold slots that differ in a table
        /// color. Both must draw one generated material, and the clone of
        /// each must carry its own ID, unique across both, so d4rk's
        /// merged mesh still tells them apart. ---
        /// </summary>
        [Test]
        public void TwoRenderersThatD4rkWillMergeGetOneSharedGeneratedMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared generated", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var pair = AddSharedPair(root, "shared generated");

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.None));
                Assert.That(state.MergeUseRefusals.Select(record => record.Refusal + ": " + record.Detail), Is.Empty);
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(group.D4rkDependent, Is.True);
                Assert.That(state.D4rkDependentUseCount, Is.EqualTo(2));
                Assert.That(state.MergedUseCount, Is.EqualTo(2));

                var merged = pair.A.sharedMaterial;
                Assert.That(pair.B.sharedMaterial, Is.SameAs(merged),
                    "both renderers draw one material, so d4rk merges their slots");
                Assert.That(merged, Is.Not.SameAs(pair.Red).And.Not.SameAs(pair.Blue));
                StringAssert.StartsWith(MergeShaderSource.ShaderNamePrefix, merged.shader.name);
                Assert.That(state.AmuseOwnedObjects, Does.Contain(merged));

                Assert.That(pair.A.sharedMesh, Is.Not.SameAs(pair.MeshA));
                Assert.That(pair.B.sharedMesh, Is.Not.SameAs(pair.MeshB));
                Assert.That(
                    Uv0Of(pair.A.sharedMesh).Select(uv => new Vector2(uv.z, uv.w)),
                    Is.All.EqualTo(new Vector2(0f, 0f)),
                    "renderer A holds ID 0");
                Assert.That(
                    Uv0Of(pair.B.sharedMesh).Select(uv => new Vector2(uv.z, uv.w)),
                    Is.All.EqualTo(new Vector2(1f, 0f)),
                    "renderer B holds ID 1, unique across both renderers");
                pair.AssertSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 18: a shared material that draws one renderer
        /// right only after d4rk merges them. Until d4rk runs, and when
        /// it does not, each renderer draws the shared material alone,
        /// so each must render as before on its own. A table filled per
        /// renderer, or an ID that indexes the other renderer's row,
        /// shows the other color. ---
        /// </summary>
        [Test]
        public void EachRendererStillRendersAsBeforeWithoutD4rk()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared render", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var pair = AddSharedPair(root, "shared render");
                var beforeA = RenderAlone(pair.A);
                var beforeB = RenderAlone(pair.B);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, beforeB),
                    Is.GreaterThan(20),
                    "fixture precondition: the renderers render far apart");

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(pair.B.sharedMaterial, Is.SameAs(pair.A.sharedMaterial),
                    "fixture precondition: the renderers share one material");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, RenderAlone(pair.A)),
                    Is.LessThanOrEqualTo(1),
                    "renderer A alone renders as before");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeB, RenderAlone(pair.B)),
                    Is.LessThanOrEqualTo(1),
                    "renderer B alone renders as before");
                pair.AssertSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 19: a shared material for transparent slots of
        /// two renderers d4rk merges. d4rk draws its merged mesh in one
        /// fixed order, while Unity sorts the two renderers by distance
        /// every frame, so the blend order would change. Each slot keeps
        /// its material and its mesh, and each use names the refusal. ---
        /// </summary>
        [Test]
        public void BlendedSlotsNeverShareAcrossRenderers()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared blended", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var pair = AddSharedPair(
                    root, "shared blended", LilToonSourceAttestation.TransparentShaderGuid);
                var beforeA = RenderAlone(pair.A);
                var beforeB = RenderAlone(pair.B);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.None),
                    "fixture precondition: shared mode runs");
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.D4rkDependentUseCount, Is.EqualTo(0));
                Assert.That(
                    state.MergeUseRefusals.Select(record => (record.Renderer, record.Refusal)),
                    Is.EquivalentTo(new (Renderer, MergeUseRefusal)[]
                    {
                        (pair.A, MergeUseRefusal.BlendedAcrossRenderers),
                        (pair.B, MergeUseRefusal.BlendedAcrossRenderers),
                    }));
                Assert.That(pair.A.sharedMaterial, Is.SameAs(pair.Red));
                Assert.That(pair.B.sharedMaterial, Is.SameAs(pair.Blue));
                Assert.That(pair.A.sharedMesh, Is.SameAs(pair.MeshA));
                Assert.That(pair.B.sharedMesh, Is.SameAs(pair.MeshB));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, RenderAlone(pair.A)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeB, RenderAlone(pair.B)),
                    Is.LessThanOrEqualTo(1));
                pair.AssertSourcesUnchanged();
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 20: a merge that writes the material ID while
        /// d4rk merges meshes with NaNimation, which writes UV0.zw
        /// itself. Stage 2 turns off for the avatar, the limit says
        /// why, and each slot that would have formed a generated group
        /// names d4rk and NaNimation in its line. The auto value 2
        /// counts as on, because d4rk resolves it by polygon count. ---
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        public void D4rkWithNaNimationAutoDisablesStageTwoAndNamesTheReason(int naNimation)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge nanimation", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root, settings =>
                    settings.FindProperty("settings.MergeSkinnedMeshesWithNaNimation")
                        .intValue = naNimation);
                var red = NewHiddenFallbackLilToon("nanimation red", PairRed);
                var blue = NewHiddenFallbackLilToon("nanimation blue", PairBlue);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, blue);
                var digests = new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue) };

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(() => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.UsesIdChannel));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => (record.SlotIndex, record.Refusal)),
                    Is.EquivalentTo(new[]
                    {
                        (0, MergeUseRefusal.IdChannelDisabledByD4rk),
                        (1, MergeUseRefusal.IdChannelDisabledByD4rk),
                    }));
                var lines = EntriesWithKey(reports, "amuse.merge.UseRefused");
                Assert.That(lines, Has.Count.EqualTo(2));
                foreach (var line in lines)
                {
                    var message = line.TheError.ToMessage();
                    Assert.That(message, Does.Contain(AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(MergeUseRefusal.IdChannelDisabledByD4rk) +
                        ":short")));
                    Assert.That(message, Does.Contain("NaNimation"));
                }

                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, blue }));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(blue) },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 21 (R17): a merge that widens UV0 on one
        /// renderer d4rk might merge and leaves another at two
        /// components. d4rk merges only renderers whose UV0 uses zw
        /// alike, so that merge would stop. Renderer A gets a generated
        /// group with IDs. Renderer B draws a material AMUSE does not
        /// merge, so its clone gets the padding (0, 1), which no
        /// material reads as a change, and keeps its UV0.xy. ---
        /// </summary>
        [Test]
        public void ARendererD4rkMightMergeGetsPaddingWhenAnotherGetsMaterialIds()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge padding", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                var red = NewHiddenFallbackLilToon("padding red", PairRed);
                var blue = NewHiddenFallbackLilToon("padding blue", PairBlue);
                var unlit = Track(new Material(Shader.Find("Unlit/Color")) { name = "padding unlit" });
                unlit.SetColor("_Color", new Color(0.2f, 0.8f, 0.3f, 1f));
                var meshA = Track(Skinned(InHalf(NewSplitQuadMesh(), right: false)));
                var meshB = Track(Skinned(InHalf(NewQuadMesh(), right: true)));
                var a = NewSkinned(root, "A", meshA, red, blue);
                var b = NewSkinned(root, "B", meshB, unlit);
                var beforeA = RenderAlone(a);
                var beforeB = RenderAlone(b);
                var sourceUvB = Uv0Of(meshB);
                var digests = new[]
                {
                    MeshDigest(meshA), MeshDigest(meshB),
                    MaterialDigest(red), MaterialDigest(blue), MaterialDigest(unlit),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.None));
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(a.sharedMaterials, Has.Length.EqualTo(1));
                Assert.That(b.sharedMaterials, Is.EqualTo(new[] { unlit }));

                Assert.That(Uv0DimensionOf(a.sharedMesh), Is.EqualTo(4),
                    "fixture precondition: renderer A carries IDs");
                Assert.That(b.sharedMesh, Is.Not.SameAs(meshB));
                Assert.That(state.AmuseOwnedObjects, Does.Contain(b.sharedMesh));
                Assert.That(Uv0DimensionOf(b.sharedMesh), Is.EqualTo(Uv0DimensionOf(a.sharedMesh)),
                    "d4rk finds UV0.zw used alike on both renderers");
                var builtUvB = Uv0Of(b.sharedMesh);
                Assert.That(
                    builtUvB.Select(uv => new Vector2(uv.x, uv.y)),
                    Is.EqualTo(sourceUvB.Select(uv => new Vector2(uv.x, uv.y))),
                    "UV0.xy of renderer B is unchanged");
                Assert.That(
                    builtUvB.Select(uv => new Vector2(uv.z, uv.w)),
                    Is.All.EqualTo(new Vector2(0f, 1f)),
                    "renderer B gets the padding (0, 1)");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, RenderAlone(a)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeB, RenderAlone(b)),
                    Is.LessThanOrEqualTo(1),
                    "the padding changes nothing renderer B draws");
                Assert.That(
                    new[]
                    {
                        MeshDigest(meshA), MeshDigest(meshB),
                        MaterialDigest(red), MaterialDigest(blue), MaterialDigest(unlit),
                    },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static readonly Color PairGreen = new Color(0.2f, 0.75f, 0.3f, 1f);

        /// <summary>
        /// Two skinned quads side by side that d4rk merges, each with one
        /// hidden-fallback lilToon slot of its own color, and an animator
        /// whose on state sets one color on both with identical curves.
        /// </summary>
        private sealed class AnimatedPair
        {
            internal Mesh MeshA;
            internal Mesh MeshB;
            internal Material A;
            internal Material B;
            internal AnimatorController Controller;
            internal AnimationClip OffClip;
            internal AnimationClip ColorClip;
            private string[] _digests;

            /// <summary>Adds both renderers and the animator to a root.</summary>
            internal SkinnedMeshRenderer[] AddBodies(GameObject root)
            {
                var renderers = new[]
                {
                    NewSkinned(root, "A", MeshA, A), NewSkinned(root, "B", MeshB, B),
                };
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.runtimeAnimatorController = Controller;
                return renderers;
            }

            internal void RecordSources()
            {
                _digests = Digests();
            }

            internal void AssertSourcesUnchanged()
            {
                Assert.That(Digests(), Is.EqualTo(_digests),
                    "every source mesh, material and clip stays unchanged");
            }

            private string[] Digests()
            {
                return new[]
                {
                    MeshDigest(MeshA), MeshDigest(MeshB), MaterialDigest(A), MaterialDigest(B),
                    ClipDigest(OffClip), ClipDigest(ColorClip),
                };
            }
        }

        private AnimatedPair NewAnimatedPair()
        {
            var controller = Track(new AnimatorController { name = "AMUSE merge animated pair" });
            controller.AddParameter(AnimatedParameter, AnimatorControllerParameterType.Bool);
            controller.AddLayer("Base");
            var machine = controller.layers[0].stateMachine;
            Track(machine);
            var offClip = Track(new AnimationClip { name = "pair off" });
            var off = machine.AddState("Off");
            off.motion = offClip;
            var colorClip = Track(new AnimationClip { name = "pair color" });
            var channels = new[] { "r", "g", "b", "a" };
            foreach (var path in new[] { "A", "B" })
            {
                for (var channel = 0; channel < channels.Length; channel++)
                {
                    colorClip.SetCurve(
                        path, typeof(SkinnedMeshRenderer), "material._Color." + channels[channel],
                        AnimationCurve.Constant(0f, 1f, AnimatedColor[channel]));
                }
            }

            var on = machine.AddState("On");
            on.motion = colorClip;
            machine.defaultState = off;
            AddInstantTransition(off, on, AnimatorConditionMode.If);
            AddInstantTransition(on, off, AnimatorConditionMode.IfNot);

            return new AnimatedPair
            {
                MeshA = Track(Skinned(InHalf(NewQuadMesh(), right: false))),
                MeshB = Track(Skinned(InHalf(NewQuadMesh(), right: true))),
                A = NewHiddenFallbackLilToon("animated pair a", SharedColor),
                B = NewHiddenFallbackLilToon("animated pair b", PairGreen),
                Controller = controller,
                OffClip = offClip,
                ColorClip = colorClip,
            };
        }

        /// <summary>
        /// --- Falsifier 22 (R11, R11b): one shared uniform, or a table
        /// entry, for an animated color whose defaults differ across two
        /// renderers d4rk merges, or per-ID uniforms whose curves reach
        /// only one renderer. Each ID keeps its own uniform with its own
        /// default, and every renderer path animates every per-ID
        /// uniform with the same curves, so both renderers render as
        /// before with the animator off (the authored view), and with it
        /// running, before the first write, while the color state runs
        /// and after it exits. Every source clip stays unchanged. ---
        /// </summary>
        [Test]
        public void AnAnimatedColorWithDifferentDefaultsBecomesPerIdUniformsWithDuplicatedCurves()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixture = NewAnimatedPair();
            Color32[][] before;
            var reference = new GameObject("AMUSE merge animated pair reference");
            try
            {
                before = RenderViews(fixture.AddBodies(reference)[0]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(reference);
            }

            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(before[1], before[2]),
                Is.GreaterThan(20),
                "fixture precondition: the animated color renders far from the defaults");

            var root = NewMergeOnlyRoot("AMUSE merge animated pair", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                var renderers = fixture.AddBodies(root);
                fixture.RecordSources();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals.Select(record => record.Refusal + ": " + record.Detail), Is.Empty);
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                var merged = renderers[0].sharedMaterial;
                Assert.That(renderers[1].sharedMaterial, Is.SameAs(merged));
                for (var id = 0; id < 2; id++)
                {
                    var perId = LilToonMergeShaderGenerator.PerIdName("_Color", id);
                    Assert.That(merged.shader.FindPropertyIndex(perId), Is.GreaterThanOrEqualTo(0),
                        "ID " + id + " gets its own uniform");
                    var own = (id == 0 ? fixture.A : fixture.B).GetVector("_Color");
                    var held = merged.GetVector(perId);
                    Assert.That(
                        new[] { held.x, held.y, held.z, held.w },
                        Is.EqualTo(new[] { own.x, own.y, own.z, own.w }).Within(1e-6f),
                        "the uniform of ID " + id + " holds the default of its renderer: " +
                        held.ToString("R") + " against " + own.ToString("R"));
                }

                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).ToList();
                Assert.That(committed, Has.No.Member(fixture.ColorClip),
                    "fixture precondition: the build animates a copy of the source clip");
                var bindings = committed
                    .SelectMany(clip => AnimationUtility.GetCurveBindings(clip))
                    .Select(binding => binding.path + "/" + binding.propertyName)
                    .ToList();
                foreach (var path in new[] { "A", "B" })
                {
                    for (var id = 0; id < 2; id++)
                    {
                        Assert.That(
                            bindings,
                            Does.Contain(path + "/material." +
                                LilToonMergeShaderGenerator.PerIdName("_Color", id) + ".r"),
                            "renderer " + path + " animates the uniform of ID " + id +
                            ", so d4rk finds the same curves on both");
                    }
                }

                var after = RenderViews(renderers[0]);
                var views = new[]
                {
                    "the authored view with the animator off",
                    "the running view before the first write",
                    "the running view while the color state runs",
                    "the running view after the color state exits",
                };
                for (var view = 0; view < views.Length; view++)
                {
                    Assert.That(
                        AtlasEndToEndTests.LargestChannelDifference(before[view], after[view]),
                        Is.LessThanOrEqualTo(1),
                        views[view] + " renders as before");
                }

                fixture.AssertSourcesUnchanged();
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, fixture.Controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 23 (C12.1): a shared group with several slots
        /// per renderer whose parts lose their own IDs, or that leaves a
        /// slot of a part behind. A = [red, green] and B = [blue,
        /// white], one class: one generated material on both, IDs 0 and
        /// 1 on A and 2 and 3 on B, and each renderer renders alone as
        /// before. ---
        /// </summary>
        [Test]
        public void ASharedGroupWithSeveralSlotsPerRendererRendersEachRendererAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared slots", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                var materials = new[]
                {
                    NewHiddenFallbackLilToon("shared slots red", PairRed),
                    NewHiddenFallbackLilToon("shared slots green", PairGreen),
                    NewHiddenFallbackLilToon("shared slots blue", PairBlue),
                    NewHiddenFallbackLilToon("shared slots white", new Color(0.9f, 0.9f, 0.85f, 1f)),
                };
                var meshA = Track(Skinned(InHalf(NewSplitQuadMesh(), right: false)));
                var meshB = Track(Skinned(InHalf(NewSplitQuadMesh(), right: true)));
                var a = NewSkinned(root, "A", meshA, materials[0], materials[1]);
                var b = NewSkinned(root, "B", meshB, materials[2], materials[3]);
                var beforeA = RenderAlone(a);
                var beforeB = RenderAlone(b);
                var digests = new[] { MeshDigest(meshA), MeshDigest(meshB) }
                    .Concat(materials.Select(MaterialDigest)).ToArray();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals.Select(record => record.Refusal + ": " + record.Detail),
                    Is.Empty);
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(state.MergedUseCount, Is.EqualTo(4));
                Assert.That(a.sharedMaterials, Has.Length.EqualTo(1));
                Assert.That(b.sharedMaterials, Is.EqualTo(a.sharedMaterials));
                Assert.That(
                    Uv0Of(a.sharedMesh).Select(uv => uv.z).Distinct().OrderBy(id => id),
                    Is.EqualTo(new[] { 0f, 1f }));
                Assert.That(
                    Uv0Of(b.sharedMesh).Select(uv => uv.z).Distinct().OrderBy(id => id),
                    Is.EqualTo(new[] { 2f, 3f }));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, RenderAlone(a)),
                    Is.LessThanOrEqualTo(1),
                    "renderer A alone renders as before");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeB, RenderAlone(b)),
                    Is.LessThanOrEqualTo(1),
                    "renderer B alone renders as before");
                Assert.That(
                    new[] { MeshDigest(meshA), MeshDigest(meshB) }
                        .Concat(materials.Select(MaterialDigest)).ToArray(),
                    Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 24 (C12.1): a budget that keeps a shared group
        /// whose draw order relies on a group it refuses. A = [P, Q] and
        /// B = [P', Q']: P and P' differ in a table color, so they need
        /// a generated material and its bytes. Q and Q' are live-equal
        /// in another render state, so their canonical group adds no
        /// bytes. Allow Draw Order Change is off, so Q' keeps its order
        /// after d4rk only while P' moves ahead with P. With 1 MB both
        /// groups form. With 0 MB the budget refuses the P group. P and
        /// P' plan again as equal-material uses only and find no
        /// partner, so they keep the budget refusal. Without P' moving
        /// ahead, Q' would draw ahead of P', so the Q group does not
        /// form either, and the slots of both renderers stay as they
        /// were. Q is then alone in its render state on A. ---
        /// </summary>
        [TestCase(1)]
        [TestCase(0)]
        public void ASharedGroupWhoseOrderReliesOnARefusedGroupRefusesWithIt(int extraMemoryMegabytes)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot(
                "AMUSE merge shared dependency", extraMemoryMegabytes: extraMemoryMegabytes);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                var optimizer = new SerializedObject(
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var allowDrawOrderChange = optimizer.FindProperty("_allowDrawOrderChange");
                Assert.That(allowDrawOrderChange, Is.Not.Null,
                    "AmuseAvatarOptimizer._allowDrawOrderChange field pin");
                allowDrawOrderChange.boolValue = false;
                optimizer.ApplyModifiedPropertiesWithoutUndo();
                var red = NewHiddenFallbackLilToon("dependency red", PairRed);
                var blue = NewHiddenFallbackLilToon("dependency blue", PairBlue);
                var q = NewLilToon("dependency q", PairGreen, 0f);
                var qPrime = NewLilToon("dependency q prime", PairGreen, 1f);
                q.SetFloat("_Cull", 0f);
                qPrime.SetFloat("_Cull", 0f);
                var meshA = Track(Skinned(InHalf(NewSplitQuadMesh(), right: false)));
                var meshB = Track(Skinned(InHalf(NewSplitQuadMesh(), right: true)));
                var a = NewSkinned(root, "A", meshA, red, q);
                var b = NewSkinned(root, "B", meshB, blue, qPrime);
                var digests = new[]
                {
                    MeshDigest(meshA), MeshDigest(meshB), MaterialDigest(red),
                    MaterialDigest(blue), MaterialDigest(q), MaterialDigest(qPrime),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                if (extraMemoryMegabytes > 0)
                {
                    Assert.That(
                        state.MergeGroups.Select(group => (group.Mode, group.Stage)),
                        Is.EquivalentTo(new[]
                        {
                            (MergeGroupMode.SharedForD4rk, MergeStage.Generated),
                            (MergeGroupMode.SharedForD4rk, MergeStage.Canonical),
                        }),
                        "fixture precondition: with the budget both groups form");
                }
                else
                {
                    Assert.That(
                        state.MergeGroups.Select(group => group.Mode + " " + group.Stage + " " + group.AddedBytes)
                            .Concat(state.MergeUseRefusals.Select(record =>
                                record.Renderer.name + record.SlotIndex + " " + record.Refusal)),
                        Is.EquivalentTo(new[]
                        {
                            "A0 ExtraMemoryBudget", "B0 ExtraMemoryBudget",
                            "A1 RenderStateDiffers", "B1 DrawOrderNotContiguous",
                        }));
                    Assert.That(
                        state.MergeUseRefusals.First(record => record.Renderer == b && record.SlotIndex == 1).Detail,
                        Does.Contain("renderer 'A'").And.Contain("slot 1 of that renderer")
                            .And.Contain("Submesh 0 of this renderer"));
                    Assert.That(a.sharedMaterials, Is.EqualTo(new[] { red, q }));
                    Assert.That(b.sharedMaterials, Is.EqualTo(new[] { blue, qPrime }),
                        "Q' keeps its own material and its place after P' on B");
                    Assert.That(a.sharedMesh, Is.SameAs(meshA));
                    Assert.That(b.sharedMesh, Is.SameAs(meshB));
                }

                Assert.That(
                    new[]
                    {
                        MeshDigest(meshA), MeshDigest(meshB), MaterialDigest(red),
                        MaterialDigest(blue), MaterialDigest(q), MaterialDigest(qPrime),
                    },
                    Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- draw order across renderers (spec 6.4) -------------------------

        /// <summary>
        /// Confirms the spec's draw-order reading: Unity sorts separate
        /// opaque renderers every frame, so the winner of an equal-depth
        /// tie between two renderers already depends on the camera
        /// position before any merge. Two coplanar, overlapping opaque
        /// quads with different lilToon colors are seen from the left
        /// and from the right. A camera-independent winner would mean a
        /// d4rk merge, which draws the slots in a fixed order, could
        /// change what a viewer sees.
        /// </summary>
        [Test]
        public void OpaqueRenderersSortPerFrameSoAMergeAddsNoNewTieOrder()
        {
            var root = new GameObject("AMUSE merge draw order");
            try
            {
                var left = NewMeshRenderer(
                    root, "left", Track(NewQuadMesh()),
                    NewLilToon("draw order left", new Color(0.9f, 0.1f, 0.1f, 1f), 0f));
                var right = NewMeshRenderer(
                    root, "right", Track(NewQuadMesh()),
                    NewLilToon("draw order right", new Color(0.1f, 0.1f, 0.9f, 1f), 0f));
                left.transform.position = new Vector3(-0.25f, 0f, 0f);
                right.transform.position = new Vector3(0.25f, 0f, 0f);

                var fromLeft = OverlapPixel(new Vector3(-3f, 0.5f, -4f));
                var fromRight = OverlapPixel(new Vector3(3.5f, 0.5f, -4f));

                // Front to back: the nearer quad draws first, and the
                // farther one passes the equal depth test after it.
                Assert.That(
                    fromLeft.b > fromLeft.r, Is.True,
                    "seen from the left, the right quad draws last and wins the" +
                    " equal-depth overlap (" + fromLeft + ")");
                Assert.That(
                    fromRight.r > fromRight.b, Is.True,
                    "seen from the right, the left quad draws last and wins the" +
                    " equal-depth overlap (" + fromRight + ")");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The color of the screen center seen by a perspective camera
        /// at <paramref name="position"/> that looks at the overlap of
        /// the two quads at (0.5, 0.5, 0).
        /// </summary>
        private static Color32 OverlapPixel(Vector3 position)
        {
            var cameraObject = new GameObject("AMUSE merge draw order camera");
            RenderTexture target = null;
            Texture2D read = null;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = position;
                camera.transform.LookAt(new Vector3(0.5f, 0.5f, 0f));
                camera.fieldOfView = 10f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 20f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                camera.allowMSAA = false;
                target = new RenderTexture(16, 16, 24, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Point,
                };
                camera.targetTexture = target;
                camera.Render();
                var previous = RenderTexture.active;
                RenderTexture.active = target;
                try
                {
                    read = new Texture2D(16, 16, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(0f, 0f, 16f, 16f), 0, 0);
                    read.Apply(false, false);
                    return read.GetPixel(8, 8);
                }
                finally
                {
                    RenderTexture.active = previous;
                }
            }
            finally
            {
                if (read != null)
                {
                    UnityEngine.Object.DestroyImmediate(read);
                }

                if (target != null)
                {
                    cameraObject.GetComponent<Camera>().targetTexture = null;
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }

                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        // --- swap groups (spec 6.9, tuple route) ----------------------------

        /// <summary>
        /// --- Falsifier 25: a tuple route that keeps the swap curves on
        /// the old slots, which swap nothing once the slots merge; one
        /// that gives each clip its own tuple material, so equal tuples
        /// draw two materials; one that maps a key back to the defaults
        /// to a tuple of its own; one that fills a tuple's table with
        /// the defaults' values; and one that edits a source clip,
        /// material or mesh. Each tuple renders the two halves with the
        /// colors of its two materials, and every sample of every clip
        /// renders as before. ---
        /// </summary>
        [Test]
        public void TheMergedSlotRendersLikeTheOriginalsInEveryTuple()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge swap tuples", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var red = NewHiddenFallbackLilToon("tuple red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon("tuple blue", new Color(0.1f, 0.2f, 0.9f, 1f));
                var darkRed = NewHiddenFallbackLilToon("tuple dark red", new Color(0.4f, 0.05f, 0.05f, 1f));
                var darkBlue = NewHiddenFallbackLilToon("tuple dark blue", new Color(0.05f, 0.1f, 0.4f, 1f));
                var green = NewHiddenFallbackLilToon("tuple green", new Color(0.2f, 0.75f, 0.3f, 1f));
                var yellow = NewHiddenFallbackLilToon("tuple yellow", new Color(0.9f, 0.8f, 0.1f, 1f));
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, blue);
                var dark = Track(NewTupleClip("tuple dark", (0f, darkRed, darkBlue), (1f, red, blue)));
                var light = Track(NewTupleClip("tuple light", (0f, green, yellow)));
                var lightAgain = Track(NewTupleClip("tuple light again", (0f, green, yellow)));
                var sources = new[] { dark, light, lightAgain };
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE merge swap tuple graph", sources);
                var samples = new[] { (Clip: 0, Time: 0f), (Clip: 0, Time: 1f), (Clip: 1, Time: 0f), (Clip: 2, Time: 0f) };

                var defaultsBefore = AtlasEndToEndTests.RenderQuad(renderer);
                var before = new List<Color32[]>();
                foreach (var (clip, time) in samples)
                {
                    sources[clip].SampleAnimation(root, time);
                    if (clip == 0 && time == 0f)
                    {
                        Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { darkRed, darkBlue }),
                            "fixture precondition: sampling a clip must swap the slots");
                    }

                    before.Add(AtlasEndToEndTests.RenderQuad(renderer));
                    renderer.sharedMaterials = new[] { red, blue };
                }

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(defaultsBefore, before[0]),
                    Is.GreaterThan(20),
                    "fixture precondition: a tuple renders far from the defaults");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(before[0], before[2]),
                    Is.GreaterThan(20),
                    "fixture precondition: the two swap tuples render far apart");
                var materials = new[] { red, blue, darkRed, darkBlue, green, yellow };
                var materialsBefore = materials.Select(MaterialDigest).ToArray();
                var meshBefore = MeshDigest(sourceMesh);
                var clipsBefore = sources.Select(SwapClipDigest).ToArray();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(state.MergeGroups.Single().Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var tupleZero = renderer.sharedMaterials[0];
                StringAssert.StartsWith(MergeShaderSource.ShaderNamePrefix, tupleZero.shader.name);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        defaultsBefore, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the defaults render as before");

                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).ToList();
                Assert.That(committed, Has.Count.EqualTo(3));
                foreach (var clip in committed)
                {
                    Assert.That(sources, Has.No.Member(clip), "the build animates copies");
                    Assert.That(
                        AnimationUtility.GetObjectReferenceCurveBindings(clip)
                            .Select(binding => binding.path + "/" + binding.propertyName),
                        Is.EqualTo(new[] { "body/m_Materials.Array.data[0]" }),
                        "one curve swaps the merged slot, and none stays on an old slot");
                }

                var shown = new List<Material>();
                for (var sample = 0; sample < samples.Length; sample++)
                {
                    committed[samples[sample].Clip].SampleAnimation(root, samples[sample].Time);
                    Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                    shown.Add(renderer.sharedMaterials[0]);
                    Assert.That(
                        AtlasEndToEndTests.LargestChannelDifference(
                            before[sample], AtlasEndToEndTests.RenderQuad(renderer)),
                        Is.LessThanOrEqualTo(1),
                        "sample " + sample + " renders as before");
                    renderer.sharedMaterials = new[] { tupleZero };
                }

                Assert.That(shown[1], Is.SameAs(tupleZero), "a key back to the defaults selects tuple 0");
                Assert.That(shown[3], Is.SameAs(shown[2]), "equal tuples share one material");
                var tuples = new[] { tupleZero, shown[0], shown[2] };
                Assert.That(tuples.Distinct().Count(), Is.EqualTo(3));
                foreach (var tuple in tuples)
                {
                    Assert.That(tuple.shader, Is.SameAs(tupleZero.shader), "every tuple draws on one shader");
                    Assert.That(state.AmuseOwnedObjects, Does.Contain(tuple));
                    Assert.That(
                        state.AmuseOwnedObjects,
                        Does.Contain(tuple.GetTexture(LilToonMergeShaderGenerator.TableProperty)));
                }

                Assert.That(
                    tuples.Select(tuple => tuple.GetTexture(LilToonMergeShaderGenerator.TableProperty)).Distinct().Count(),
                    Is.EqualTo(3),
                    "each tuple material has its own table");
                Assert.That(
                    state.AmuseOwnedObjects.OfType<Material>(),
                    Is.EquivalentTo(tuples),
                    "three tuples make three materials, and equal tuples of two clips make one");
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(meshBefore));
                Assert.That(materials.Select(MaterialDigest), Is.EqualTo(materialsBefore));
                Assert.That(sources.Select(SwapClipDigest), Is.EqualTo(clipsBefore));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller);
                }
            }
        }

        /// <summary>
        /// Catches: a canonical tuple route that still makes a material
        /// of its own, or one that edits a source clip, material or
        /// mesh. Each tuple's slots are live-equal, so the merged slot
        /// draws one source material of the tuple, no AMUSE-owned
        /// material exists, and every sample of the clip renders as
        /// before.
        /// </summary>
        [Test]
        public void ACanonicalSwapGroupDrawsOneSourceMaterialPerTupleAndChangesNoSource()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge canonical swap", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var redTexture = ImportTexture(
                    "canonical red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "canonical green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                // Twins share one texture, so each tuple stays live-equal.
                var red = NewPatternLilToon("canonical red", redTexture);
                var redTwin = NewPatternLilToon("canonical red twin", redTexture);
                var green = NewPatternLilToon("canonical green", greenTexture);
                var greenTwin = NewPatternLilToon("canonical green twin", greenTexture);
                var textures = new[] { redTexture, greenTexture };
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, redTwin);
                var swap = Track(NewTupleClip("canonical swap", (0f, green, greenTwin), (1f, red, redTwin)));
                var sources = new[] { swap };
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE merge canonical swap graph", sources);
                var times = new[] { 0f, 1f };

                var defaultsBefore = AtlasEndToEndTests.RenderQuad(renderer);
                var before = new List<Color32[]>();
                foreach (var time in times)
                {
                    swap.SampleAnimation(root, time);
                    before.Add(AtlasEndToEndTests.RenderQuad(renderer));
                    renderer.sharedMaterials = new[] { red, redTwin };
                }

                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(defaultsBefore, before[0]),
                    Is.GreaterThan(20),
                    "fixture precondition: the swap tuple renders far from the defaults");
                var materials = new[] { red, redTwin, green, greenTwin };
                var materialsBefore = materials.Select(MaterialDigest).ToArray();
                var meshBefore = MeshDigest(sourceMesh);
                var clipsBefore = sources.Select(SwapClipDigest).ToArray();
                var texturesBefore = textures.Select(TextureDigest).ToArray();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(state.MergeGroups.Single().Stage, Is.EqualTo(MergeStage.Canonical));
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var defaults = renderer.sharedMaterials[0];
                Assert.That(new[] { red, redTwin }, Has.Member(defaults));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        defaultsBefore, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the defaults render as before");

                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                Assert.That(sources, Has.No.Member(committed), "the build animates a copy");
                Assert.That(
                    AnimationUtility.GetObjectReferenceCurveBindings(committed)
                        .Select(binding => binding.path + "/" + binding.propertyName),
                    Is.EqualTo(new[] { "body/m_Materials.Array.data[0]" }),
                    "one curve swaps the merged slot, and none stays on an old slot");

                var shown = new List<Material>();
                for (var sample = 0; sample < times.Length; sample++)
                {
                    committed.SampleAnimation(root, times[sample]);
                    Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                    shown.Add(renderer.sharedMaterials[0]);
                    Assert.That(
                        AtlasEndToEndTests.LargestChannelDifference(
                            before[sample], AtlasEndToEndTests.RenderQuad(renderer)),
                        Is.LessThanOrEqualTo(1),
                        "sample " + sample + " renders as before");
                    renderer.sharedMaterials = new[] { defaults };
                }

                Assert.That(new[] { green, greenTwin }, Has.Member(shown[0]),
                    "the swap tuple draws one of its own source materials");
                Assert.That(shown[1], Is.SameAs(defaults), "a key back to the defaults selects tuple 0");
                Assert.That(state.AmuseOwnedObjects.OfType<Material>(), Is.Empty,
                    "a canonical group makes no material");
                Assert.That(MeshDigest(sourceMesh), Is.EqualTo(meshBefore));
                Assert.That(materials.Select(MaterialDigest), Is.EqualTo(materialsBefore));
                Assert.That(sources.Select(SwapClipDigest), Is.EqualTo(clipsBefore));
                Assert.That(textures.Select(TextureDigest), Is.EqualTo(texturesBefore));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller);
                }
            }
        }

        /// <summary>
        /// A clip that swaps slots 0 and 1 of the mesh renderer on
        /// "body" together, one key per pair.
        /// </summary>
        private static AnimationClip NewTupleClip(
            string name, params (float Time, Material First, Material Second)[] keys)
        {
            var clip = new AnimationClip { name = name };
            for (var slot = 0; slot < 2; slot++)
            {
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[" + slot + "]"),
                    keys.Select(key => new ObjectReferenceKeyframe
                    {
                        time = key.Time,
                        value = slot == 0 ? key.First : key.Second,
                    }).ToArray());
            }

            return clip;
        }

        /// <summary>Every material slot curve of the clip with its keys, as text.</summary>
        private static string SwapClipDigest(AnimationClip clip)
        {
            return string.Join(
                ";",
                AnimationUtility.GetObjectReferenceCurveBindings(clip).Select(binding =>
                    binding.path + "/" + binding.type.Name + "/" + binding.propertyName + "=" +
                    string.Join(",", AnimationUtility.GetObjectReferenceCurve(clip, binding)
                        .Select(key => key.time.ToString("R") + ":" + key.value.GetInstanceID()))));
        }

        // --- final review fixes ---------------------------------------------

        /// <summary>
        /// --- Falsifier 29 (R27): a generated shader whose name drops
        /// the words of the source shader name. An untagged material
        /// falls back by those words, so the cutout slot would fall
        /// back opaque. A tagged source keeps its tag value. ---
        /// </summary>
        [TestCase(null)]
        [TestCase("ToonCutout")]
        public void AGeneratedCutoutGroupKeepsTheFallbackOfItsSource(string tag)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot(
                "AMUSE merge fallback name", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var soft = NewShadowLilToon("fallback soft", 0.3f, tag);
                var hard = NewShadowLilToon("fallback hard", 0.9f, tag);
                var renderer = NewMeshRenderer(
                    root, "body", Track(NewSplitQuadMesh()), soft, hard);
                var softBefore = MaterialDigest(soft);
                var hardBefore = MaterialDigest(hard);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(
                    state.MergeGroups.Single().Stage,
                    Is.EqualTo(MergeStage.Generated),
                    "fixture precondition: the group has a generated shader");
                var merged = renderer.sharedMaterials.Single();
                Assert.That(
                    merged.GetTag("VRCFallback", false, string.Empty),
                    Is.EqualTo(tag ?? string.Empty),
                    "the generated material keeps the tag of its source");
                Assert.That(merged.shader.name, Does.Contain("Cutout"));
                Assert.That(merged.shader.name, Does.Contain("Toon"));
                Assert.That(
                    FallbackWordsIn(merged.shader.name),
                    Is.EqualTo(FallbackWordsIn(soft.shader.name)));
                Assert.That(MaterialDigest(soft), Is.EqualTo(softBefore));
                Assert.That(MaterialDigest(hard), Is.EqualTo(hardBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A lilToon cutout material with shadows on. The shadow
        /// strength is a live value that VRChat's fallback does not
        /// read, so two such materials form a generated group even
        /// without a fallback tag.
        /// </summary>
        private Material NewShadowLilToon(
            string name, float shadowStrength, string fallbackTag)
        {
            var material = NewLilToon(
                name,
                new Color(0.7f, 0.6f, 0.5f, 1f),
                0f,
                LilToonSourceAttestation.CutoutShaderGuid);
            material.SetFloat("_UseShadow", 1f);
            material.SetFloat("_ShadowStrength", shadowStrength);
            if (fallbackTag != null)
            {
                material.SetOverrideTag("VRCFallback", fallbackTag);
            }

            return material;
        }

        private static string[] FallbackWordsIn(string shaderName)
        {
            return MergeShaderSource.FallbackNameWords
                .Where(word => shaderName.IndexOf(
                    word, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToArray();
        }

        /// <summary>
        /// Two quads that face the camera, one per submesh. Submesh 0
        /// covers the left 70 percent far from the camera. Submesh 1
        /// covers the right 70 percent near it. So in the middle,
        /// submesh 1 draws over submesh 0.
        /// </summary>
        private static Mesh NewOverlapMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(0f, 0f, 1f),
                    new Vector3(0.7f, 0f, 1f),
                    new Vector3(0f, 1f, 1f),
                    new Vector3(0.7f, 1f, 1f),
                    new Vector3(0.3f, 0f, 0f),
                    new Vector3(1f, 0f, 0f),
                    new Vector3(0.3f, 1f, 0f),
                    new Vector3(1f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
                normals = Enumerable.Repeat(Vector3.back, 8).ToArray(),
                tangents = Enumerable.Repeat(
                    new Vector4(1f, 0f, 0f, 1f), 8).ToArray(),
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            mesh.SetTriangles(new[] { 4, 6, 5, 6, 7, 5 }, 1);
            return mesh;
        }

        /// <summary>
        /// Two half transparent hidden fallback materials of one row
        /// with clearly different colors. The default queue 3000 keeps
        /// the submeshes of one renderer in submesh order. In lilToon's
        /// default queue of 2460 Unity can draw them out of that order,
        /// so the order before a merge is unknown (Falsifier 34).
        /// </summary>
        private (Material Red, Material Blue) NewBlendedPair(
            string shaderGuid, int queue = 3000)
        {
            var red = NewHiddenFallbackLilToon(
                "blended red", new Color(0.9f, 0.1f, 0.1f, 0.5f), shaderGuid);
            var blue = NewHiddenFallbackLilToon(
                "blended blue", new Color(0.1f, 0.2f, 0.9f, 0.5f), shaderGuid);
            red.renderQueue = queue;
            blue.renderQueue = queue;
            return (red, blue);
        }

        /// <summary>
        /// --- Falsifier 30 (R28): a merge of blended slots of the two
        /// pass transparent row into one submesh. Unity draws every
        /// pass of one submesh before the next submesh. A merge turns
        /// A.pre, A.main, B.pre, B.main into A.pre, B.pre, A.main,
        /// B.main, which changes the overlap. ---
        /// </summary>
        [Test]
        public void BlendedSlotsOfTheTwoPassRowStayApartAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge two pass", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var (red, blue) = NewBlendedPair(
                    LilToonSourceAttestation.TwoPassTransparentShaderGuid);
                var sourceMesh = Track(NewOverlapMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the overlap must render as before");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, blue }));
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.DrawOrderNotContiguous,
                        MergeUseRefusal.DrawOrderNotContiguous,
                    }));
                Assert.That(
                    state.MergeUseRefusals[0].Detail,
                    Does.Contain("more than one color pass"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 31 (R28): a merge of blended slots of the
        /// transparent row under a pixel point light. Each submesh
        /// draws its forward add pass right after its base pass. A
        /// merge draws both base passes first. ---
        /// </summary>
        [Test]
        public void BlendedSlotsWithAForwardAddPassStayApartUnderAPointLight()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge forward add", extraMemoryMegabytes: 1);
            var lightObject = new GameObject("AMUSE merge point light");
            var ambientMode = RenderSettings.ambientMode;
            var ambientLight = RenderSettings.ambientLight;
            var ambientProbe = RenderSettings.ambientProbe;
            var disabledLights = new List<Light>();
            AmusePlatformFinishState state = null;
            try
            {
                var light = lightObject.AddComponent<Light>();
                light.type = LightType.Point;
                light.renderMode = LightRenderMode.ForcePixel;
                light.range = 10f;
                light.intensity = 2f;
                light.color = new Color(0.9f, 1f, 0.8f, 1f);
                lightObject.transform.position = new Vector3(0.5f, 0.5f, -1f);

                var dim = new UnityEngine.Rendering.SphericalHarmonicsL2();
                dim.AddAmbientLight(new Color(0.05f, 0.05f, 0.05f, 1f));
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.05f, 0.05f, 0.05f, 1f);
                RenderSettings.ambientProbe = dim;
                foreach (var other in UnityEngine.Object.FindObjectsByType<Light>(
                    FindObjectsSortMode.None))
                {
                    if (other != light && other.enabled)
                    {
                        other.enabled = false;
                        disabledLights.Add(other);
                    }
                }

                var (red, blue) = NewBlendedPair(
                    LilToonSourceAttestation.TransparentShaderGuid);
                red.SetFloat("_AsUnlit", 0f);
                blue.SetFloat("_AsUnlit", 0f);
                var renderer = NewMeshRenderer(
                    root, "body", Track(NewOverlapMesh()), red, blue);

                light.enabled = false;
                var withoutLight = AtlasEndToEndTests.RenderQuad(renderer);
                light.enabled = true;
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(before, withoutLight),
                    Is.GreaterThan(20),
                    "fixture precondition: the point light changes the render");

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the overlap must render as before");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, blue }));
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.DrawOrderNotContiguous,
                        MergeUseRefusal.DrawOrderNotContiguous,
                    }));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(lightObject);
                RenderSettings.ambientMode = ambientMode;
                RenderSettings.ambientLight = ambientLight;
                RenderSettings.ambientProbe = ambientProbe;
                foreach (var other in disabledLights)
                {
                    if (other != null)
                    {
                        other.enabled = true;
                    }
                }

                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The positive control of Falsifiers 30, 31 and 34. The one
        /// pass transparent row draws one color pass on every light
        /// path, and queue 3000 keeps submesh order, so its overlapping
        /// slots still merge and render as before.
        /// </summary>
        [Test]
        public void BlendedSlotsOfTheOnePassRowMergeAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge one pass", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var (red, blue) = NewBlendedPair(
                    LilToonSourceAttestation.OnePassTransparentShaderGuid);
                var renderer = NewMeshRenderer(
                    root, "body", Track(NewOverlapMesh()), red, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(
                    state.MergeGroups.Single().Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 34 (R28b): a merge of blended slots in
        /// lilToon's default transparent queue 2460. In queue 2500 and
        /// below Unity can draw the submeshes of one renderer out of
        /// submesh order, so a merge changes the overlap even on the one
        /// pass row. Measured on Unity 6000.0.67f1. ---
        /// </summary>
        [Test]
        public void BlendedSlotsInTheDefaultTransparentQueueStayApartAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge sorted queue", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var (red, blue) = NewBlendedPair(
                    LilToonSourceAttestation.OnePassTransparentShaderGuid, 2460);
                var renderer = NewMeshRenderer(
                    root, "body", Track(NewOverlapMesh()), red, blue);
                var before = AtlasEndToEndTests.RenderQuad(renderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "the overlap must render as before");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { red, blue }));
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.DrawOrderNotContiguous,
                        MergeUseRefusal.DrawOrderNotContiguous,
                    }));
                Assert.That(
                    state.MergeUseRefusals[0].Detail, Does.Contain("queue 2500"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 32 (I1): an analysis that gathers lilToon
        /// source evidence for an in-memory shader that borrows a row
        /// name. The package lookup of its empty asset path throws, so
        /// a merge-only build would stop. The merge analysis reads the
        /// atlas evidence only when some use is admitted, so an
        /// admitted pair sits on another renderer. ---
        /// </summary>
        [Test]
        public void AnInMemoryShaderWithALilToonRowNameRefusesWithAtlasingOff()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge borrowed name");
            AmusePlatformFinishState state = null;
            try
            {
                var borrowed = Track(ShaderUtil.CreateShaderAsset(
                    "Shader \"" + LilToonSourceAttestation.CutoutShaderName +
                    "\" { Properties { _lilToonVersion (\"v\", Float) = 45 }" +
                    " SubShader { Pass { } } }"));
                var first = Track(new Material(borrowed));
                var second = Track(new Material(borrowed));
                var renderer = NewMeshRenderer(
                    root, "borrowed", Track(NewSplitQuadMesh()), first, second);
                var admitted = NewMeshRenderer(
                    root,
                    "body",
                    Track(NewSplitQuadMesh()),
                    NewLilToon("borrowed pair a", Color.white, 0f),
                    NewLilToon("borrowed pair b", Color.white, 1f));

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "the build must complete without a throw");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { first, second }));
                Assert.That(admitted.sharedMaterials.Length, Is.EqualTo(1),
                    "the admitted pair still merges");
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal),
                    Is.EqualTo(new[]
                    {
                        MergeUseRefusal.UnattestedShader,
                        MergeUseRefusal.UnattestedShader,
                    }));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 33 (I2): a merge on a renderer whose path
        /// another renderer shares. The slot curve remap works by path,
        /// and Unity binds a curve on that path to the first matching
        /// transform, so the remapped curve could reach the renderer
        /// that AMUSE did not write. ---
        /// </summary>
        [Test]
        public void RenderersThatShareAPathKeepTheirSlotsAndTheirSwapCurves()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared path");
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var first = NewLilToon("path first", Color.white, 0f);
                var second = NewLilToon("path second", Color.white, 1f);
                var third = NewLilToon("path third", Color.red, 1f);
                var target = NewLilToon("path target", Color.black, 1f);
                var lone = NewLilToon("path lone", Color.blue, 0f);
                var mergeable = AlphaSeparationTestLifecycle.AddRenderer(
                    root, "body", Track(NewSplitQuadMesh(3)), first, second, third);
                var twin = AlphaSeparationTestLifecycle.AddRenderer(
                    root, "body", Track(NewSplitQuadMesh(3)), lone, lone, lone);
                var mergeableMesh = UnityRendererGeometryExtractor.SharedMeshOf(mergeable);
                var twinMesh = UnityRendererGeometryExtractor.SharedMeshOf(twin);
                var swapClip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE merge shared path", "body", 2, (0f, target)));
                var clipBefore = SwapClipDigest(swapClip);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE merge shared path graph", swapClip);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    mergeable.sharedMaterials, Is.EqualTo(new[] { first, second, third }));
                Assert.That(twin.sharedMaterials, Is.EqualTo(new[] { lone, lone, lone }));
                Assert.That(
                    UnityRendererGeometryExtractor.SharedMeshOf(mergeable),
                    Is.SameAs(mergeableMesh));
                Assert.That(
                    UnityRendererGeometryExtractor.SharedMeshOf(twin), Is.SameAs(twinMesh));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(
                    state.MergeUseRefusals.Select(record => record.Refusal).Distinct(),
                    Is.EqualTo(new[] { MergeUseRefusal.RendererPathShared }));
                Assert.That(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[2]"),
                    Is.Not.Null,
                    "the swap curve must stay on slot 2");
                Assert.That(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[1]"),
                    Is.Null,
                    "no curve may move to slot 1");
                Assert.That(SwapClipDigest(swapClip), Is.EqualTo(clipBefore),
                    "the source clip must stay unchanged");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller);
                }
            }
        }
    }
}
