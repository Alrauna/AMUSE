using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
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
using UnityEngine.Rendering;


[assembly: ExportsPlugin(typeof(
    Alrauna.Amuse.Tests.Editor.Build.AtlasEndToEndTests
        .AtlasEndToEndPlugin))]

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The end to end atlas path. Every test drives one build through
    /// <see cref="AvatarProcessor.ProcessAvatar"/> on a dedicated
    /// platform whose plugin runs the production pass sequence in the
    /// production order: the structural graph check, the bindings
    /// capture, the barrier, alpha separation apply, the unlock window
    /// close, then the atlas pass. The barrier runs the production
    /// entry, so every fixture material is a real installed Poiyomi
    /// material. Each test runs inside an override of the NDMF
    /// temporary directory and cleans its generated assets through the
    /// asset database.
    /// </summary>
    public sealed partial class AtlasEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_AtlasEndToEnd";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Func<BuildTarget> _originalTarget;

        private Func<AtlasBudgetLimits> _originalBudget;

        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            _originalBudget = AtlasBudgetLimits.Provider;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            AtlasPass.PageCheck = AtlasPageCheck.Verify;
            AtlasPass.AcquireSource =
                AtlasPass.AcquireThroughStreamingEvidence;
            AtlasEndToEndPlugin.PreAtlasHook = null;
            AtlasBudgetLimits.Provider = _originalBudget;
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
            "com.alrauna.amuse.tests.atlas-end-to-end";

        internal sealed class AtlasEndToEndPlatform : INDMFPlatformProvider
        {
            internal static readonly AtlasEndToEndPlatform Instance =
                new AtlasEndToEndPlatform();

            public string QualifiedName => EndToEndPlatformName;

            public string DisplayName => "AMUSE atlas end to end";
        }

        /// <summary>
        /// Records facts between passes that the test can only observe
        /// while the build still holds them.
        /// </summary>
        public sealed class AtlasEndToEndProbe
        {
            internal Mesh MeshCloneBeforeAtlas;

            internal Material OpaqueCloneBeforeAtlas;

            internal IObjectRegistry Registry;

            internal Mesh AtlasMeshAfter;

            internal UnityEngine.Object AtlasMeshReferenceObject;

            internal UnityEngine.Object CurveReferencedObject;
        }


        /// <summary>
        /// The production pass sequence on the dedicated platform: the
        /// structural graph check, one animator scope around the
        /// bindings capture, the production barrier, and apply, then
        /// the extension free window close, atlas pass, and merge
        /// pass, each in the production order. A probe before the
        /// atlas pass records the alpha separation outputs the atlas
        /// path replaces. A probe after it records the live object
        /// registry. The merge pass runs last because it reports the
        /// footprint.
        /// </summary>
        [RunsOnPlatforms(EndToEndPlatformName)]
        public sealed class AtlasEndToEndPlugin : Plugin<AtlasEndToEndPlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.atlas-end-to-end-plugin";

            /// <summary>
            /// A hook the pre atlas probe runs after it recorded the
            /// alpha separation outputs. A test uses it to change the
            /// committed graph between the window close and the atlas
            /// pass. It stays null outside that test.
            /// </summary>
            internal static Action<GameObject,
                AmusePlatformFinishState, AtlasEndToEndProbe>
                PreAtlasHook;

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
                sequence.Run("AMUSE test pre atlas probe", ProbeBeforeAtlas);
                sequence.Run(AtlasPass.PassName, AtlasPass.Execute);
                sequence.Run("AMUSE test post atlas probe", ProbeAfterAtlas);
                sequence.Run(MergePass.PassName, MergePass.Execute);
            }

            private static void ProbeBeforeAtlas(BuildContext context)
            {
                var probe = context.GetState<AtlasEndToEndProbe>();
                var state = context.GetState<AmusePlatformFinishState>();
                if (state.Separation == null)
                {
                    return;
                }

                probe.MeshCloneBeforeAtlas =
                    state.Separation.Renderers.Count > 0
                        ? state.Separation.Renderers[0].MeshClone
                        : null;
                probe.OpaqueCloneBeforeAtlas =
                    state.Separation.CreatedClones.FirstOrDefault(
                        clone => clone != null);
                PreAtlasHook?.Invoke(
                    context.AvatarRootObject, state, probe);
            }


            private static void ProbeAfterAtlas(BuildContext context)
            {
                var probe = context.GetState<AtlasEndToEndProbe>();
                probe.Registry = ObjectRegistry.ActiveRegistry;

                var renderer = context.AvatarRootObject
                    .GetComponentsInChildren<Renderer>(true)
                    .FirstOrDefault();
                if (renderer is SkinnedMeshRenderer skinned)
                {
                    probe.AtlasMeshAfter = skinned.sharedMesh;
                }
                else if (renderer != null)
                {
                    var filter = renderer.GetComponent<MeshFilter>();
                    probe.AtlasMeshAfter =
                        filter != null ? filter.sharedMesh : null;
                }

                if (probe.Registry != null && probe.AtlasMeshAfter != null)
                {
                    probe.AtlasMeshReferenceObject = probe.Registry
                        .GetReference(probe.AtlasMeshAfter, false)?.Object;
                }
            }

            /// <summary>
            /// The injected page check failure is the one expected
            /// exception of this suite. The base handler logs it,
            /// which the test runner treats as an unexpected error
            /// log, so the injected failure is skipped and every
            /// other exception keeps the base behavior.
            /// </summary>
            protected override void OnUnhandledException(
                Exception exception)
            {
                if (exception != null &&
                    exception.Message.Contains(
                        "AMUSE atlas test injected page check"))
                {
                    return;
                }

                base.OnUnhandledException(exception);
            }
        }

        // --- fixtures ------------------------------------------------------

        private static Shader LoadInstalledPoiyomiShader()
        {
            var path = AssetDatabase.GUIDToAssetPath(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must load");
            return shader;
        }

        /// <summary>
        /// One mipmapped RGBA32 source, 64 by 64 unless the caller asks
        /// for another size, with a checker pattern of 16 texel blocks.
        /// Bilinear filtering and no anisotropy keep the render
        /// comparison stable.
        /// </summary>
        private Texture2D ImportPatternTexture(
            string name,
            Color32 even,
            Color32 odd,
            FilterMode filter = FilterMode.Bilinear,
            int size = 64)
        {
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    pixels[y * size + x] =
                        ((x / 16 + y / 16) % 2 == 0) ? even : odd;
                }
            }

            // Not tracked: an imported asset leaves through the folder
            // deletion, never through DestroyImmediate.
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
                    importer.filterMode = filter;
                    importer.anisoLevel = 0;
                });
        }

        private Material NewAdmittedMaterial(
            string name,
            Color32 even,
            Color32 odd,
            FilterMode filter = FilterMode.Bilinear)
        {
            var material = Track(new Material(LoadInstalledPoiyomiShader()));
            material.SetTexture(
                "_MainTex",
                ImportPatternTexture(name, even, odd, filter));
            return material;
        }

        private static Mesh NewQuadMesh()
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
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            return mesh;
        }

        /// <summary>
        /// An opted in avatar root with alpha separation off and
        /// atlasing on, so the only moving part is the atlas path.
        /// </summary>
        private GameObject NewAtlasOnlyRoot()
        {
            var root = new GameObject("AMUSE atlas end to end");
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(component);
            var alphaSwitch =
                serialized.FindProperty("_alphaSeparatorEnabled");
            Assert.That(alphaSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
            alphaSwitch.boolValue = false;
            serialized.ApplyModifiedProperties();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.EnableAtlasing(root);
            return root;
        }

        /// <summary>
        /// The avatar root with both features on, so alpha separation
        /// runs before the atlas pass exactly as production orders it.
        /// </summary>
        private GameObject NewBothFeaturesRoot(string name)
        {
            var root = new GameObject(name);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            FixtureProofScope.EnableAtlasing(root);
            return root;
        }

        /// <summary>
        /// A real installed Poiyomi material in the convertible Fade
        /// render state whose alpha proof reads the texture.
        /// </summary>
        private Material NewRealPoiyomiTextureAlphaMaterial(
            Texture2D mainTexture)
        {
            var material = Track(new Material(LoadInstalledPoiyomiShader()));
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
        /// A real installed Poiyomi material whose tint alpha is zero,
        /// so the whole slot stays transparent and alpha separation
        /// keeps it original. It carries no member texture, so the
        /// atlas capture refuses its use.
        /// </summary>
        private Material NewRealPoiyomiRetainedMaterial()
        {
            var material = Track(new Material(LoadInstalledPoiyomiShader()));
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            material.SetFloat("_AlphaForceOpaque", 0f);
            var tint = material.GetColor("_Color");
            tint.a = 0f;
            material.SetColor("_Color", tint);
            material.SetTexture("_MainTex", null);
            return material;
        }

        private BuildContext Build(GameObject root)
        {
            return AvatarProcessor.ProcessAvatar(
                root, AtlasEndToEndPlatform.Instance);
        }

        // --- the render helper ---------------------------------------------

        /// <summary>
        /// Renders one quad through an orthographic camera into a 128
        /// by 128 target. The quad spans the unit square, so the camera
        /// sits at its center. At the default
        /// <paramref name="orthographicSize"/> of 0.5 the quad fills
        /// the target. A larger size draws it smaller, as a far view.
        /// </summary>
        internal static Color32[] RenderQuad(Renderer renderer, float orthographicSize = 0.5f)
        {
            var cameraObject = new GameObject(
                "AMUSE atlas render camera");
            RenderTexture target = null;
            Texture2D read = null;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = orthographicSize;
                camera.transform.position = new Vector3(0.5f, 0.5f, -5f);
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 10f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0f, 0f, 0f, 0f);
                camera.allowMSAA = false;
                target = new RenderTexture(
                    128, 128, 24, RenderTextureFormat.ARGB32)
                {
                    filterMode = FilterMode.Point,
                };
                camera.targetTexture = target;
                camera.Render();

                var previous = RenderTexture.active;
                RenderTexture.active = target;
                try
                {
                    read = new Texture2D(
                        128, 128, TextureFormat.RGBA32, false);
                    read.ReadPixels(new Rect(0f, 0f, 128f, 128f), 0, 0);
                    read.Apply(false, false);
                    return read.GetPixels32();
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
                    cameraObject.GetComponent<Camera>()
                        .targetTexture = null;
                    target.Release();
                    UnityEngine.Object.DestroyImmediate(target);
                }

                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        /// <summary>
        /// The largest per channel difference of two renders, in units
        /// of one of 255.
        /// </summary>
        internal static int LargestChannelDifference(
            Color32[] before,
            Color32[] after)
        {
            var largest = 0;
            for (var index = 0; index < before.Length; index++)
            {
                largest = Math.Max(largest,
                    Math.Abs(before[index].r - after[index].r));
                largest = Math.Max(largest,
                    Math.Abs(before[index].g - after[index].g));
                largest = Math.Max(largest,
                    Math.Abs(before[index].b - after[index].b));
                largest = Math.Max(largest,
                    Math.Abs(before[index].a - after[index].a));
            }

            return largest;
        }

        private static void RenderOnly(MeshRenderer visible)
        {
            foreach (var renderer in visible.transform.parent
                .GetComponentsInChildren<MeshRenderer>())
            {
                renderer.enabled = renderer == visible;
            }
        }

        private static void RenderAll(MeshRenderer visible)
        {
            foreach (var renderer in visible.transform.parent
                .GetComponentsInChildren<MeshRenderer>())
            {
                renderer.enabled = true;
            }
        }

        private static Color32[] RenderEachQuad(
            params MeshRenderer[] renderers)
        {
            var results = new List<Color32[]>();
            foreach (var renderer in renderers)
            {
                RenderOnly(renderer);
                results.Add(RenderQuad(renderer));
            }

            RenderAll(renderers[0]);
            return results.SelectMany(colors => colors).ToArray();
        }

        // --- the tests -----------------------------------------------------

        /// <summary>
        /// Two compatible quads share one page and one page material,
        /// and each renders as before within one of 255 per channel.
        /// </summary>
        [Test]
        public void TwoCompatibleMaterialsShareOnePageWithCorrectRendering()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var firstMaterial = NewAdmittedMaterial(
                    "shared first",
                    new Color32(220, 40, 40, 255),
                    new Color32(40, 40, 220, 255));
                var secondMaterial = NewAdmittedMaterial(
                    "shared second",
                    new Color32(40, 200, 60, 255),
                    new Color32(220, 200, 40, 255));
                var firstTexture =
                    (Texture2D)firstMaterial.GetTexture("_MainTex");
                var secondTexture =
                    (Texture2D)secondMaterial.GetTexture("_MainTex");
                var firstMesh = Track(NewQuadMesh());
                var secondMesh = Track(NewQuadMesh());
                var firstChild = new GameObject("first");
                firstChild.transform.SetParent(root.transform, false);
                var firstRenderer =
                    firstChild.AddComponent<MeshRenderer>();
                firstChild.AddComponent<MeshFilter>().sharedMesh =
                    firstMesh;
                firstRenderer.sharedMaterial = firstMaterial;
                var secondChild = new GameObject("second");
                secondChild.transform.SetParent(root.transform, false);
                var secondRenderer =
                    secondChild.AddComponent<MeshRenderer>();
                secondChild.AddComponent<MeshFilter>().sharedMesh =
                    secondMesh;
                secondRenderer.sharedMaterial = secondMaterial;

                var before = RenderEachQuad(firstRenderer, secondRenderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "two compatible uses of one format must share one" +
                    " page");
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2),
                    "both uses must move onto the page");
                Assert.That(state.AtlasUseRefusals, Is.Empty,
                    "an admitted fixture refuses no use");

                var pageMaterial = firstRenderer.sharedMaterial;
                Assert.That(secondRenderer.sharedMaterial,
                    Is.SameAs(pageMaterial),
                    "both slots must carry the one shared page material");
                Assert.That(pageMaterial, Is.Not.SameAs(firstMaterial));
                Assert.That(pageMaterial, Is.Not.SameAs(secondMaterial));

                var page = (Texture2D)pageMaterial.GetTexture("_MainTex");
                Assert.That(page, Is.Not.Null,
                    "the page material must carry the page texture");
                Assert.That(page.isReadable, Is.False,
                    "the shipped page must not stay readable");
                Assert.That(pageMaterial.name,
                    Is.EqualTo("AMUSE atlas material 0-0"),
                    "the page material must carry its deterministic" +
                    " plan name");
                Assert.That(page.name,
                    Is.EqualTo("AMUSE atlas page 0-0"),
                    "the page texture must carry its deterministic" +
                    " plan name");

                Assert.That(firstMaterial.GetTexture("_MainTex"),
                    Is.SameAs(firstTexture),
                    "the first source must stay unchanged");
                Assert.That(secondMaterial.GetTexture("_MainTex"),
                    Is.SameAs(secondTexture),
                    "the second source must stay unchanged");
                Assert.That(firstRenderer.sharedMaterials,
                    Has.Length.EqualTo(1),
                    "the slot count must stay unchanged");
                Assert.That(secondRenderer.sharedMaterials,
                    Has.Length.EqualTo(1),
                    "the slot count must stay unchanged");

                var firstOutput = UnityRendererGeometryExtractor.SharedMeshOf(firstRenderer);
                var secondOutput = UnityRendererGeometryExtractor.SharedMeshOf(secondRenderer);
                Assert.That(firstOutput, Is.Not.SameAs(firstMesh),
                    "the pass must write a new mesh");
                Assert.That(firstOutput, Is.Not.SameAs(secondOutput),
                    "each renderer must get its own output mesh");
                var route = firstOutput.GetVertexAttributes()
                    .Single(attribute =>
                        attribute.attribute == VertexAttribute.TexCoord0);
                Assert.That(route.format,
                    Is.EqualTo(VertexAttributeFormat.Float32),
                    "the remapped route channel must be Float32");

                var after = RenderEachQuad(firstRenderer, secondRenderer);
                Assert.That(
                    LargestChannelDifference(before, after),
                    Is.LessThanOrEqualTo(1),
                    "the atlas page must render as the source did");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A fresh material on the GUID-loaded installed lilToon shader
        /// with a pattern source on the member texture.
        /// </summary>
        private Material NewAdmittedLilToonMaterial(
            string name,
            Color32 even,
            Color32 odd,
            int size = 64)
        {
            var path = AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.SupportedShaderGuid);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            var material = Track(new Material(shader));
            material.SetTexture(
                "_MainTex",
                ImportPatternTexture(
                    name, even, odd, FilterMode.Bilinear, size));
            return material;
        }

        /// <summary>
        /// The lilToon row takes the same path as the Poiyomi row. Two
        /// compatible lilToon quads share one page and one page
        /// material on the lilToon shader, and each renders as before
        /// within one of 255 per channel.
        /// </summary>
        [Test]
        public void TwoLilToonMaterialsShareOnePageWithCorrectRendering()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var firstMaterial = NewAdmittedLilToonMaterial(
                    "liltoon first",
                    new Color32(220, 40, 40, 255),
                    new Color32(40, 40, 220, 255));
                var secondMaterial = NewAdmittedLilToonMaterial(
                    "liltoon second",
                    new Color32(40, 200, 60, 255),
                    new Color32(220, 200, 40, 255));
                var firstTexture =
                    (Texture2D)firstMaterial.GetTexture("_MainTex");
                var secondTexture =
                    (Texture2D)secondMaterial.GetTexture("_MainTex");
                var firstRenderer = NewQuadRenderer(
                    root, "liltoon first", Track(NewQuadMesh()),
                    firstMaterial);
                var secondRenderer = NewQuadRenderer(
                    root, "liltoon second", Track(NewQuadMesh()),
                    secondMaterial);

                var before = RenderEachQuad(firstRenderer, secondRenderer);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasUseRefusals, Is.Empty,
                    "an admitted lilToon fixture refuses no use");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "two compatible lilToon uses must share one page");
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2),
                    "both uses must move onto the page");

                var pageMaterial = firstRenderer.sharedMaterial;
                Assert.That(secondRenderer.sharedMaterial,
                    Is.SameAs(pageMaterial),
                    "both slots must carry the one shared page material");
                Assert.That(pageMaterial.shader,
                    Is.SameAs(firstMaterial.shader),
                    "the page material must stay on the lilToon shader");
                Assert.That(pageMaterial.GetTexture("_MainTex"),
                    Is.Not.SameAs(firstTexture),
                    "the page material must carry the page texture");
                Assert.That(firstMaterial.GetTexture("_MainTex"),
                    Is.SameAs(firstTexture),
                    "the first source must stay unchanged");
                Assert.That(secondMaterial.GetTexture("_MainTex"),
                    Is.SameAs(secondTexture),
                    "the second source must stay unchanged");

                var route = UnityRendererGeometryExtractor.SharedMeshOf(firstRenderer).GetVertexAttributes()
                    .Single(attribute =>
                        attribute.attribute == VertexAttribute.TexCoord0);
                Assert.That(route.format,
                    Is.EqualTo(VertexAttributeFormat.Float32),
                    "the remapped route channel must be Float32");

                var after = RenderEachQuad(firstRenderer, secondRenderer);
                Assert.That(
                    LargestChannelDifference(before, after),
                    Is.LessThanOrEqualTo(1),
                    "the lilToon atlas page must render as the source did");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 14: a lilToon UV tile discard on a missing UV1.
        /// Unity feeds UV0 to a missing mesh channel. Two lilToon quads
        /// that would share a page discard the vertices of tile 0_0 on
        /// UV1, and their meshes have no UV1. The atlas rewrites UV0 into
        /// the page, so every vertex would land in tile 0_0 and vanish.
        /// Both uses must refuse with CoordinateChannelMissing and render
        /// as before. ---
        /// </summary>
        [Test]
        public void LilToonUdimDiscardOnAMissingUv1KeepsTheSourceRender()
        {
            RunLilToonUdimDiscardCase(false);
        }

        /// <summary>
        /// The no-op guard of falsifier 14. The same quads with a real
        /// UV1 share one page, and each renders as before.
        /// </summary>
        [Test]
        public void LilToonUdimDiscardOnARealUv1SharesOnePage()
        {
            RunLilToonUdimDiscardCase(true);
        }

        private void RunLilToonUdimDiscardCase(bool meshHasUv1)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var materials = new[]
                {
                    NewAdmittedLilToonMaterial(
                        "liltoon udim first",
                        new Color32(220, 40, 40, 255),
                        new Color32(40, 40, 220, 255)),
                    NewAdmittedLilToonMaterial(
                        "liltoon udim second",
                        new Color32(40, 200, 60, 255),
                        new Color32(220, 200, 40, 255)),
                };
                foreach (var material in materials)
                {
                    material.SetFloat("_UDIMDiscardCompile", 1f);
                    material.SetFloat("_UDIMDiscardMode", 0f);
                    material.SetFloat("_UDIMDiscardUV", 1f);
                    material.SetFloat("_UDIMDiscardRow0_0", 1f);
                }

                var renderers = new MeshRenderer[materials.Length];
                for (var index = 0; index < materials.Length; index++)
                {
                    var mesh = Track(NewQuadMesh());
                    if (meshHasUv1)
                    {
                        mesh.SetUVs(1, new List<Vector2>(mesh.uv));
                    }

                    Assert.That(
                        mesh.HasVertexAttribute(VertexAttribute.TexCoord1),
                        Is.EqualTo(meshHasUv1),
                        "fixture precondition: the UV1 channel");
                    renderers[index] = NewQuadRenderer(
                        root, "liltoon udim " + index, mesh, materials[index]);
                }

                var before = RenderEachQuad(renderers);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    LargestChannelDifference(before, RenderEachQuad(renderers)),
                    Is.LessThanOrEqualTo(1),
                    "each slot must render as its source did");
                if (meshHasUv1)
                {
                    Assert.That(state.AtlasUseRefusals, Is.Empty);
                    Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2),
                        "both uses must move onto the page");
                    return;
                }

                Assert.That(
                    state.AtlasUseRefusals.Select(record => record.Cause),
                    Is.EqualTo(new[]
                    {
                        AtlasUseRefusal.CoordinateChannelMissing,
                        AtlasUseRefusal.CoordinateChannelMissing,
                    }));
                Assert.That(
                    state.AtlasUseRefusals[0].Detail,
                    Does.Contain("'_UDIMDiscardUV'").And.Contain("UV1"));
                Assert.That(renderers[0].sharedMaterial, Is.SameAs(materials[0]));
                Assert.That(renderers[1].sharedMaterial, Is.SameAs(materials[1]));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier: a companion page that keeps the source
        /// layout, or a page material that keeps the source emission
        /// map. Two lilToon quads with identical settings and their own
        /// half-size emission maps share one main page and one emission
        /// page, and each renders as before within one of 255 per
        /// channel. ---
        /// </summary>
        [Test]
        public void TwoLilToonMaterialsShareMainAndEmissionPages()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                // 128 and 64 texel sources keep the border share of
                // the pages inside the group budget factor.
                var firstMaterial = NewAdmittedLilToonMaterial(
                    "emission first",
                    new Color32(120, 40, 40, 255),
                    new Color32(40, 40, 120, 255),
                    128);
                var secondMaterial = NewAdmittedLilToonMaterial(
                    "emission second",
                    new Color32(40, 100, 60, 255),
                    new Color32(100, 90, 40, 255),
                    128);
                var firstEmission = ImportPatternTexture(
                    "emission map first",
                    new Color32(90, 0, 0, 255),
                    new Color32(0, 0, 0, 255),
                    size: 64);
                var secondEmission = ImportPatternTexture(
                    "emission map second",
                    new Color32(0, 0, 90, 255),
                    new Color32(0, 60, 0, 255),
                    size: 64);
                foreach (var (material, emission) in new[]
                {
                    (firstMaterial, firstEmission),
                    (secondMaterial, secondEmission),
                })
                {
                    material.SetFloat("_UseEmission", 1f);
                    material.SetColor("_EmissionColor", Color.white);
                    material.SetTexture("_EmissionMap", emission);
                }

                var firstRenderer = NewQuadRenderer(
                    root, "emission first", Track(NewQuadMesh()),
                    firstMaterial);
                var secondRenderer = NewQuadRenderer(
                    root, "emission second", Track(NewQuadMesh()),
                    secondMaterial);

                var before = RenderEachQuad(firstRenderer, secondRenderer);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.AtlasUseRefusals.Select(
                        record => record.Cause + ": " + record.Detail),
                    Is.Empty,
                    "both emission uses must admit");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1));
                var pageMaterial = firstRenderer.sharedMaterial;
                Assert.That(secondRenderer.sharedMaterial,
                    Is.SameAs(pageMaterial),
                    "both slots must carry the one shared page material");
                var emissionPage =
                    (Texture2D)pageMaterial.GetTexture("_EmissionMap");
                Assert.That(emissionPage, Is.Not.Null);
                Assert.That(emissionPage, Is.Not.SameAs(firstEmission));
                Assert.That(emissionPage.name,
                    Is.EqualTo("AMUSE atlas page 0-0 _EmissionMap"));
                var mainPage = (Texture2D)pageMaterial.GetTexture("_MainTex");
                Assert.That(emissionPage.width,
                    Is.EqualTo(mainPage.width >> 1));
                Assert.That(emissionPage.height,
                    Is.EqualTo(mainPage.height >> 1));
                Assert.That(firstMaterial.GetTexture("_EmissionMap"),
                    Is.SameAs(firstEmission),
                    "the source emission map must stay unchanged");

                var pageSets = EntriesWithKey(reports, "amuse.atlas.PageSet");
                Assert.That(pageSets, Has.Count.EqualTo(1));
                Assert.That(pageSets[0].TheError.ToMessage(),
                    Does.Contain("Page 0 for '_EmissionMap': "));

                var after = RenderEachQuad(firstRenderer, secondRenderer);
                Assert.That(
                    LargestChannelDifference(before, after),
                    Is.LessThanOrEqualTo(1),
                    "the main and emission pages must render as the" +
                    " sources did");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A manual bake wraps the whole build in an asset editing
        /// batch. The batch must not change the atlas outcome: both
        /// admitted uses still move onto the first page, both slots
        /// carry the page material, and the streaming scratch folder
        /// is gone. The manual bake root keeps its generated output,
        /// so the test removes it through the asset database.
        /// </summary>
        [Test]
        public void ManualBakeAtlasesLikeAnUnbatchedBuild()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            GameObject baked = null;
            try
            {
                var firstMaterial = NewAdmittedMaterial(
                    "manual bake first",
                    new Color32(220, 40, 40, 255),
                    new Color32(40, 40, 220, 255));
                var secondMaterial = NewAdmittedMaterial(
                    "manual bake second",
                    new Color32(40, 200, 60, 255),
                    new Color32(220, 200, 40, 255));
                var firstMesh = Track(NewQuadMesh());
                var secondMesh = Track(NewQuadMesh());
                var firstChild = new GameObject("first");
                firstChild.transform.SetParent(root.transform, false);
                var firstRenderer =
                    firstChild.AddComponent<MeshRenderer>();
                firstChild.AddComponent<MeshFilter>().sharedMesh =
                    firstMesh;
                firstRenderer.sharedMaterial = firstMaterial;
                var secondChild = new GameObject("second");
                secondChild.transform.SetParent(root.transform, false);
                var secondRenderer =
                    secondChild.AddComponent<MeshRenderer>();
                secondChild.AddComponent<MeshFilter>().sharedMesh =
                    secondMesh;
                secondRenderer.sharedMaterial = secondMaterial;

                baked = AvatarProcessor.ManualProcessAvatar(
                    root, AtlasEndToEndPlatform.Instance);

                Assert.That(
                    baked, Is.Not.Null,
                    "the manual bake must return the processed clone");
                var renderers = baked
                    .GetComponentsInChildren<MeshRenderer>();
                Assert.That(
                    renderers.Length, Is.EqualTo(2),
                    "the baked clone must keep both slots");
                var pageMaterial = renderers[0].sharedMaterial;
                Assert.That(
                    renderers[1].sharedMaterial,
                    Is.SameAs(pageMaterial),
                    "both slots must carry the one shared page material");
                Assert.That(
                    pageMaterial.name,
                    Is.EqualTo("AMUSE atlas material 0-0"),
                    "the first page must hold both uses, so the bake " +
                    "made one page");
                Assert.That(
                    pageMaterial, Is.Not.SameAs(firstMaterial));
                var page = (Texture2D)pageMaterial.GetTexture("_MainTex");
                Assert.That(
                    page, Is.Not.Null,
                    "the page material must carry the page texture");
                Assert.That(
                    page.name, Is.EqualTo("AMUSE atlas page 0-0"));

                Assert.That(
                    AssetDatabase.IsValidFolder(
                        "Assets/Amuse.StreamingReadback"),
                    Is.False,
                    "a manual bake must not leave the streaming " +
                    "scratch folder");
            }
            finally
            {
                if (baked != null)
                {
                    UnityEngine.Object.DestroyImmediate(baked);
                }
                if (AssetDatabase.IsValidFolder(
                        "Assets/Amuse.StreamingReadback"))
                {
                    AssetDatabase.DeleteAsset(
                        "Assets/Amuse.StreamingReadback");
                }
                if (AssetDatabase.IsValidFolder(
                        "Assets/ZZZ_GeneratedAssets"))
                {
                    AssetDatabase.DeleteAsset(
                        "Assets/ZZZ_GeneratedAssets");
                }
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PlacementIsTheSameOnTwoBuilds()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var firstRoot = NewAtlasOnlyRoot();
            var secondRoot = NewAtlasOnlyRoot();
            AmusePlatformFinishState firstState = null;
            AmusePlatformFinishState secondState = null;
            try
            {
                NewSharedSourceFixture(firstRoot, "stable first");
                NewSharedSourceFixture(secondRoot, "stable second");

                var firstContext = Build(firstRoot);
                firstState =
                    firstContext.GetState<AmusePlatformFinishState>();
                var secondContext = Build(secondRoot);
                secondState =
                    secondContext.GetState<AmusePlatformFinishState>();

                Assert.That(firstContext.Successful, Is.True,
                    "fixture precondition: the first build must complete");
                Assert.That(secondContext.Successful, Is.True,
                    "fixture precondition: the second build must" +
                    " complete");
                Assert.That(firstState.AtlasPageCount, Is.EqualTo(1));
                Assert.That(secondState.AtlasPageCount, Is.EqualTo(1));
                Assert.That(
                    PlacementDigest(firstRoot),
                    Is.EqualTo(PlacementDigest(secondRoot)),
                    "two identical avatars must place onto the same" +
                    " page shape and the same route values");
            }
            finally
            {
                DestroyGenerated(firstState);
                DestroyGenerated(secondState);
                UnityEngine.Object.DestroyImmediate(firstRoot);
                UnityEngine.Object.DestroyImmediate(secondRoot);
            }
        }

        [Test]
        public void ASecondBuildCreatesFreshOutputs()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var firstRoot = NewAtlasOnlyRoot();
            var secondRoot = NewAtlasOnlyRoot();
            AmusePlatformFinishState firstState = null;
            AmusePlatformFinishState secondState = null;
            try
            {
                var firstFixture = NewSharedSourceFixture(
                    firstRoot, "fresh first");
                var secondFixture = NewSharedSourceFixture(
                    secondRoot, "fresh second");

                var firstContext = Build(firstRoot);
                firstState =
                    firstContext.GetState<AmusePlatformFinishState>();
                var secondContext = Build(secondRoot);
                secondState =
                    secondContext.GetState<AmusePlatformFinishState>();

                Assert.That(firstContext.Successful, Is.True,
                    "fixture precondition: the first build must complete");
                Assert.That(secondContext.Successful, Is.True,
                    "fixture precondition: the second build must" +
                    " complete");

                var firstPage = (Texture2D)firstFixture.Renderer
                    .sharedMaterial.GetTexture("_MainTex");
                var secondPage = (Texture2D)secondFixture.Renderer
                    .sharedMaterial.GetTexture("_MainTex");
                Assert.That(secondPage, Is.Not.SameAs(firstPage),
                    "the second build must create a fresh page texture");
                Assert.That(secondFixture.Renderer.sharedMaterial,
                    Is.Not.SameAs(firstFixture.Renderer.sharedMaterial),
                    "the second build must create a fresh page material");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(secondFixture.Renderer),
                    Is.Not.SameAs(UnityRendererGeometryExtractor.SharedMeshOf(firstFixture.Renderer)),
                    "the second build must create a fresh output mesh");
                Assert.That(secondState.AtlasPageCount, Is.EqualTo(1),
                    "the second build must atlas again");
            }
            finally
            {
                DestroyGenerated(firstState);
                DestroyGenerated(secondState);
                UnityEngine.Object.DestroyImmediate(firstRoot);
                UnityEngine.Object.DestroyImmediate(secondRoot);
            }
        }

        [Test]
        public void TwoRenderersOnOneSourceMeshGetTwoOutputMeshes()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "shared source",
                    new Color32(200, 60, 120, 255),
                    new Color32(60, 120, 200, 255));
                var mesh = Track(NewQuadMesh());
                var first = NewQuadRenderer(root, "first", mesh, material);
                var second = NewQuadRenderer(root, "second", mesh, material);
                AddPartnerQuad(root, "shared source partner");
                var before = new[] { first, second }
                    .Select(UnityRendererGeometryExtractor.SharedMeshOf).ToArray();

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "two uses of one material must share one page");
                var firstOutput = UnityRendererGeometryExtractor.SharedMeshOf(first);
                var secondOutput = UnityRendererGeometryExtractor.SharedMeshOf(second);
                Assert.That(firstOutput, Is.Not.SameAs(secondOutput),
                    "each renderer must get its own output mesh");
                Assert.That(firstOutput, Is.Not.SameAs(mesh),
                    "the source mesh must stay untouched");
                Assert.That(mesh.vertexCount, Is.EqualTo(before[0].vertexCount));
                Assert.That(mesh.uv.Length, Is.EqualTo(before[0].uv.Length));
                for (var index = 0; index < mesh.uv.Length; index++)
                {
                    Assert.That(mesh.uv[index],
                        Is.EqualTo(before[0].uv[index]),
                        "the source mesh route must stay unchanged at" +
                        " vertex " + index);
                }
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The split fixture: one real transparent Poiyomi slot over a
        /// split alpha texture, one retained transparent slot beside
        /// it. Alpha separation splits the first submesh, so the
        /// renderer carries the transparent original on slot zero and
        /// the opaque clone on the appended slot one. The split texture
        /// is 8 by 8 texels with anisotropy, so its page border of 16
        /// texels makes the page far larger than 5/4 of the source.
        /// These tests check grouping and cleanup, not the budget, so
        /// the fixture widens only the group factor. The tear down
        /// restores the provider.
        /// </summary>
        private (SkinnedMeshRenderer renderer, Mesh sourceMesh,
            Material transparent, Texture2D texture)
            NewSplitFixture(GameObject root)
        {
            AtlasBudgetLimits.Provider = () => new AtlasBudgetLimits(
                1000,
                1,
                AtlasBudgetLimits.Production.AvatarRetainedBytes,
                AtlasBudgetLimits.Production.PeakTemporaryBytes);
            AlphaSeparationSplitTests.EnsureSplitFolder();
            var texture = Track(
                AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                    "atlas_end_to_end_split"));
            var transparent =
                NewRealPoiyomiTextureAlphaMaterial(texture);
            var retained = NewRealPoiyomiRetainedMaterial();
            var mesh = Track(
                AlphaSeparationSplitTests.CreateSplitSourceMesh());
            var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                root, "body", mesh, transparent, retained);

            // A group with one source set builds no page. A second
            // split renderer with its own texture of the same shape
            // gives each of the two groups a second source.
            var partnerTexture = Track(
                AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                    "atlas_end_to_end_split_partner"));
            AlphaSeparationTestLifecycle.AddRendererPadded(
                root,
                "partner",
                Track(AlphaSeparationSplitTests.CreateSplitSourceMesh()),
                NewRealPoiyomiTextureAlphaMaterial(partnerTexture),
                NewRealPoiyomiRetainedMaterial());
            return (renderer, mesh, transparent, texture);
        }

        [Test]
        public void TransparentSlotAndItsOpaqueCloneLandInDifferentGroups()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewBothFeaturesRoot(
                "AMUSE atlas split groups");
            AmusePlatformFinishState state = null;
            try
            {
                var (renderer, sourceMesh, transparent, texture) =
                    NewSplitFixture(root);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials,
                    Has.Length.EqualTo(3),
                    "fixture precondition: alpha separation must split" +
                    " one submesh and append one slot");

                Assert.That(state.AtlasPageCount, Is.EqualTo(2),
                    "the transparent original and its opaque clone must" +
                    " land in two groups, one page each");
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(4),
                    "the four admitted uses must move onto their pages");
                Assert.That(renderer.sharedMaterials[0],
                    Is.Not.SameAs(transparent),
                    "the transparent slot must carry its page material");
                Assert.That(renderer.sharedMaterials[1],
                    Is.Not.SameAs(renderer.sharedMaterials[0]),
                    "the two groups must not share one page material");
                Assert.That(renderer.sharedMaterials[1]
                    .GetTexture("_MainTex"),
                    Is.Not.SameAs(texture),
                    "the opaque clone slot must carry a page texture");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                AlphaSeparationSplitTests.DeleteSplitFolder();
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RefusedAtlasUseKeepsItsAlphaSeparationOutput()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewBothFeaturesRoot(
                "AMUSE atlas refused use");
            AmusePlatformFinishState state = null;
            try
            {
                var texture = ImportPatternTexture(
                    "refused source",
                    new Color32(180, 180, 40, 255),
                    new Color32(40, 180, 180, 255));
                var material = Track(
                    new Material(LoadInstalledPoiyomiShader()));
                material.SetFloat("_AlphaForceOpaque", 1f);
                PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
                material.SetTexture("_MainTex", texture);
                // A non allowed keyword row cannot pass a real alpha
                // build: the controlling property of the drawer
                // governed keyword also makes the alpha proof refuse
                // the slot, so no clone is written at all (observed:
                // the separation state stays null). A non identity
                // member transform refuses the atlas use instead,
                // through a clone alpha separation did write.
                material.SetTextureScale("_MainTex", new Vector2(2f, 2f));
                var mesh = Track(
                    AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRenderer(
                    root, "body", mesh, material);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var clone = state.Separation.CreatedClones
                    .Single(created => created != null);
                Assert.That(renderer.sharedMaterials[0],
                    Is.SameAs(clone),
                    "a refused atlas use must keep the opaque clone that" +
                    " alpha separation wrote");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "a refused use must build no page");
                Assert.That(state.AtlasUseRefusals.Count,
                    Is.EqualTo(1),
                    "exactly the one refused use must be recorded");
                Assert.That(state.AtlasUseRefusals[0].Renderer,
                    Is.SameAs(renderer));
                Assert.That(state.AtlasUseRefusals[0].Slot,
                    Is.EqualTo(0));
                Assert.That(state.AtlasUseRefusals[0].Cause,
                    Is.EqualTo(AtlasUseRefusal.NonIdentityTransform),
                    "the non identity member transform must refuse" +
                    " the use");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(renderer), Is.SameAs(mesh),
                    "a refused use must keep its mesh");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 13 (I1): a row gate that gathers lilToon source
        /// evidence for an in-memory shader that borrows a row name.
        /// Its empty asset path makes the package lookup throw, so the
        /// build would stop instead of refusing the use. ---
        /// </summary>
        [Test]
        public void AnInMemoryShaderWithALilToonRowNameRefusesAsUnattested()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var borrowed = Track(ShaderUtil.CreateShaderAsset(
                    "Shader \"" + LilToonSourceAttestation.CutoutShaderName +
                    "\" { Properties { _lilToonVersion (\"v\", Float) = 45 }" +
                    " SubShader { Pass { } } }"));
                var material = Track(new Material(borrowed));
                var renderer = AlphaSeparationTestLifecycle.AddRenderer(
                    root,
                    "body",
                    Track(AlphaSeparationTestLifecycle.SingleTriangleMesh()),
                    material);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "the build must complete without a throw");
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(material));
                Assert.That(
                    state.AtlasUseRefusals.Select(record => record.Cause),
                    Is.EqualTo(new[] { AtlasUseRefusal.UnattestedShader }));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void InjectedInvariantFailureReachesTheBuild()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "injected failure",
                    new Color32(90, 90, 200, 255),
                    new Color32(200, 90, 90, 255));
                var renderer = NewQuadRenderer(
                    root, "body", Track(NewQuadMesh()), material);
                AddPartnerQuad(root, "injected failure partner");

                Texture2D failedPage = null;
                AtlasPass.PageCheck =
                    (page, plan, sources, protectedCount, ledger) =>
                    {
                        failedPage = page;
                        throw new InvalidOperationException(
                            "AMUSE atlas test injected page check" +
                            " failure.");
                    };

                var context = null as BuildContext;
                var reports = new List<ErrorContext>();
                UnityEngine.TestTools.LogAssert.Expect(
                    LogType.Exception,
                    new System.Text.RegularExpressions.Regex(
                        "AMUSE atlas test injected page check failure"));
                reports.AddRange(ErrorReport.CaptureErrors(
                    () => context = Build(root)));
                Assert.That(context, Is.Not.Null,
                    "fixture precondition: the build must finish");
                Assert.That(reports, Is.Not.Empty,
                    "the injected failure must produce an error entry");
                // The custom platform also raises the vendor
                // platform warnings, so only the presence of an
                // error entry is pinned here.
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(failedPage == null, Is.True,
                    "the failed page build must destroy the page" +
                    " texture it already made");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "the failed group must leave no page behind");
                Assert.That(renderer.sharedMaterial,
                    Is.SameAs(material),
                    "a failed page build must leave the renderer" +
                    " unchanged");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(renderer).uv.Length,
                    Is.EqualTo(4),
                    "a failed page build must leave the source mesh in" +
                    " place");
            }
            finally
            {
                AtlasPass.PageCheck = AtlasPageCheck.Verify;
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AWholeGroupPlacementRefusalStillBuilds()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            var component =
                root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(component);
            var pageSize =
                serialized.FindProperty("_maximumAtlasPageSize");
            Assert.That(pageSize, Is.Not.Null,
                "AmuseAvatarOptimizer._maximumAtlasPageSize field pin");
            pageSize.intValue = 16;
            serialized.ApplyModifiedProperties();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "too large",
                    new Color32(60, 200, 200, 255),
                    new Color32(200, 60, 200, 255));
                var mesh = Track(NewQuadMesh());
                var renderer = NewQuadRenderer(
                    root, "body", mesh, material);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "a group that only refuses placement must not" +
                    " fail the build");
                Assert.That(renderer.sharedMaterial,
                    Is.SameAs(material),
                    "a refused placement must keep the slot material");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(renderer), Is.SameAs(mesh),
                    "a refused placement must keep the mesh");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "a refused placement must build no page");
                Assert.That(state.AtlasUseRefusals.Count,
                    Is.EqualTo(1),
                    "exactly the one refused use must be recorded");
                Assert.That(state.AtlasUseRefusals[0].Renderer,
                    Is.SameAs(renderer));
                Assert.That(state.AtlasUseRefusals[0].Slot,
                    Is.EqualTo(0));
                Assert.That(state.AtlasUseRefusals[0].Cause,
                    Is.EqualTo(AtlasUseRefusal.PlacementTooLarge),
                    "a source larger than the maximum page size must" +
                    " refuse its placement");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PageMaterialKeepsTheSourceEnabledKeywordSet()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "keyword sync",
                    new Color32(200, 120, 60, 255),
                    new Color32(60, 120, 200, 255));
                var partner = NewAdmittedMaterial(
                    "keyword sync partner",
                    new Color32(60, 200, 120, 255),
                    new Color32(120, 60, 200, 255));

                // The controlling property and the keyword disagree.
                // The capture sees the keyword off, so the use
                // admits. The copy constructor would re-enable it on
                // the page material without the explicit restore. Both
                // texture imports run first, because an import can
                // re-sync the keyword of a material.
                foreach (var keywordMaterial in new[] { material, partner })
                {
                    keywordMaterial.SetFloat("_EnableUDIMDiscardOptions", 1f);
                    keywordMaterial.DisableKeyword("POI_UDIMDISCARD");
                }

                var renderer = NewQuadRenderer(
                    root, "body", Track(NewQuadMesh()), material);
                NewQuadRenderer(
                    root, "partner", Track(NewQuadMesh()), partner);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.AtlasUseRefusals.Select(
                        record => record.Cause + ": " + record.Detail),
                    Is.Empty,
                    "the keyword off material and its partner must admit");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "the keyword off material must admit");
                var pageMaterial = renderer.sharedMaterial;
                Assert.That(
                    new HashSet<string>(pageMaterial.shaderKeywords),
                    Is.EqualTo(
                        new HashSet<string>(material.shaderKeywords)),
                    "the page material must keep the source enabled" +
                    " keyword set");
                var pageKeywords =
                    new HashSet<string>(pageMaterial.shaderKeywords);
                Assert.That(pageKeywords.Contains("POI_UDIMDISCARD"),
                    Is.False,
                    "the page material must not re-enable the" +
                    " drawer governed keyword");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RegistryResolvesTheSourceMeshAfterCleanup()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewBothFeaturesRoot(
                "AMUSE atlas registry");
            AmusePlatformFinishState state = null;
            try
            {
                var (renderer, sourceMesh, transparent, texture) =
                    NewSplitFixture(root);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                var probe = context.GetState<AtlasEndToEndProbe>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var atlasMesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                Assert.That(atlasMesh,
                    Is.Not.SameAs(probe.MeshCloneBeforeAtlas),
                    "fixture precondition: the atlas pass must replace" +
                    " the owned mesh clone");
                Assert.That(probe.MeshCloneBeforeAtlas == null,
                    Is.True,
                    "the replaced owned mesh must be destroyed");
                Assert.That(probe.Registry, Is.Not.Null,
                    "fixture precondition: the build must hold the" +
                    " object registry");

                // Alpha separation registered source mesh to clone,
                // so the atlas registration resolves the atlas mesh
                // back to the authored source mesh. The owned clone
                // in between is destroyed, and the chain still
                // resolves.
                Assert.That(
                    ReferenceEquals(
                        probe.AtlasMeshReferenceObject, sourceMesh),
                    Is.True,
                    "the registry must resolve the atlas mesh back to" +
                    " the source mesh after the cleanup destroyed it." +
                    " Resolved: " +
                    (probe.AtlasMeshReferenceObject == null
                        ? "<null>"
                        : probe.AtlasMeshReferenceObject.name));
                var liveReference = probe.Registry.GetReference(
                    atlasMesh, false);
                Assert.That(liveReference, Is.Not.Null,
                    "the atlas mesh must carry a registry entry");
                Assert.That(
                    ReferenceEquals(liveReference.Object, sourceMesh),
                    Is.True,
                    "the registry must resolve the atlas mesh back to" +
                    " the source mesh after the cleanup destroyed it." +
                    " Resolved: " +
                    (liveReference == null || liveReference.Object == null
                        ? "<null>"
                        : liveReference.Object.name));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                AlphaSeparationSplitTests.DeleteSplitFolder();
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AlphaCloneThatThePageReplacesIsDestroyed()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewBothFeaturesRoot(
                "AMUSE atlas owned cleanup");
            AmusePlatformFinishState state = null;
            try
            {
                var (renderer, sourceMesh, transparent, texture) =
                    NewSplitFixture(root);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                var probe = context.GetState<AtlasEndToEndProbe>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(probe.OpaqueCloneBeforeAtlas == null,
                    Is.True,
                    "the opaque material the page replaced must be" +
                    " destroyed");
                Assert.That(probe.MeshCloneBeforeAtlas == null,
                    Is.True,
                    "the mesh clone the page replaced must be" +
                    " destroyed");
                Assert.That(transparent != null, Is.True,
                    "the user owned transparent original must stay" +
                    " alive");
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
        /// An owned object a committed object reference curve names
        /// survives the atlas build. The curve rides a clip of the
        /// committed controller graph on a second renderer. Alpha
        /// apply pairs every clone it writes into a curve with a live
        /// slot on the same renderer, so a production written curve
        /// cannot leave a clone renderer unreferenced. The pre atlas
        /// hook therefore writes the keyframe the way apply writes
        /// mapped curves, and the atlas pass must honor it.
        /// </summary>
        [Test]
        public void CurveReferencedOwnedCloneSurvivesTheAtlasBuild()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewBothFeaturesRoot(
                "AMUSE atlas curve keep");
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var (renderer, sourceMesh, transparent, texture) =
                    NewSplitFixture(root);
                var retained = NewRealPoiyomiRetainedMaterial();
                AlphaSeparationTestLifecycle.AddRenderer(
                    root,
                    "curved",
                    Track(AlphaSeparationTestLifecycle
                        .SingleTriangleMesh()),
                    retained);
                var swapClip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE atlas curve keep", "curved", 0,
                    (0f, retained));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE atlas curve keep graph", swapClip);

                AtlasEndToEndPlugin.PreAtlasHook =
                    (avatarRoot, hookState, probe) =>
                    {
                        var clip = AlphaSeparationTestLifecycle
                            .CommittedClipWithObjectBinding(
                                avatarRoot,
                                "curved",
                                "m_Materials.Array.data[0]");
                        if (clip == null || probe.OpaqueCloneBeforeAtlas ==
                            null)
                        {
                            throw new InvalidOperationException(
                                "fixture precondition: the committed" +
                                " swap clip and the opaque clone must" +
                                " exist before the atlas pass.");
                        }

                        probe.CurveReferencedObject =
                            probe.OpaqueCloneBeforeAtlas;
                        AnimationUtility.SetObjectReferenceCurve(
                            clip,
                            EditorCurveBinding.PPtrCurve(
                                "curved",
                                typeof(SkinnedMeshRenderer),
                                "m_Materials.Array.data[0]"),
                            new[]
                            {
                                new ObjectReferenceKeyframe
                                {
                                    time = 0f,
                                    value = probe.OpaqueCloneBeforeAtlas,
                                },
                            });
                    };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                var probe = context.GetState<AtlasEndToEndProbe>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var clone = probe.OpaqueCloneBeforeAtlas;
                Assert.That(clone, Is.Not.Null,
                    "fixture precondition: alpha separation must" +
                    " create the opaque clone");
                Assert.That(renderer.sharedMaterials[2],
                    Is.Not.SameAs(clone),
                    "fixture precondition: the atlas pass must replace" +
                    " the clone slot with its page material");
                Assert.That(clone != null, Is.True,
                    "the owned clone a committed curve names must" +
                    " survive the build");
                var committedClip = AlphaSeparationTestLifecycle
                    .CommittedClipWithObjectBinding(
                        root,
                        "curved",
                        "m_Materials.Array.data[0]");
                var curve = AnimationUtility.GetObjectReferenceCurve(
                    committedClip,
                    EditorCurveBinding.PPtrCurve(
                        "curved",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"));
                Assert.That(curve.Length, Is.EqualTo(1));
                Assert.That(curve[0].value, Is.SameAs(clone),
                    "the committed curve must still name the clone");
            }
            finally
            {
                AtlasEndToEndPlugin.PreAtlasHook = null;
                AlphaSeparationTestLifecycle.DestroyCommittedClone(
                    root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                AlphaSeparationSplitTests.DeleteSplitFolder();
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase("key")]
        [TestCase("preview")]
        [TestCase("appearance")]
        public void PreviewLeavesAuthoredDescriptorUntouched(string route)
        {
            var root = NewAtlasOnlyRoot();
            try
            {
                var body = AddPartnerQuad(root, "body");
                AddPartnerQuad(root, "partner");
                var descriptor = root.AddComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                descriptor.customizeAnimationLayers = false;
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var serialized = EditorJsonUtility.ToJson(descriptor);
                var dirty = EditorUtility.GetDirtyCount(descriptor);
                if (route == "key") AtlasPreview.InputKey(optimizer, BuildTarget.Android);
                else if (route == "preview")
                    Assert.That(AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider()).AtlasedSlotCount, Is.EqualTo(2));
                else
                {
                    using var comparison = MaterialAppearance.Capture(optimizer, target, (body, 0, body.sharedMaterial));
                    Assert.That(comparison.Refusal, Is.Null);
                    Assert.That(comparison.After, Is.Not.Null);
                }
                Assert.That(EditorJsonUtility.ToJson(descriptor), Is.EqualTo(serialized));
                Assert.That(EditorUtility.GetDirtyCount(descriptor), Is.EqualTo(dirty));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void MovingControllerToExistingChildInvalidatesPreviewAndProtectsNestedSwap()
        {
            var root = NewAtlasOnlyRoot();
            try
            {
                var group = new GameObject("Group");
                group.transform.SetParent(root.transform, false);
                var nested = group.AddComponent<Animator>();
                AddPartnerQuad(group, "Body");
                var partner = AddPartnerQuad(root, "Partner");
                var clip = Track(new AnimationClip());
                AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { value = partner.sharedMaterial } });
                var controller = Track(AlphaSeparationTestLifecycle.NewController(root, "Swap", clip));
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                int Slots() => AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider()).AtlasedSlotCount;
                Assert.That(Slots(), Is.EqualTo(2));
                var key = AtlasPreview.InputKey(optimizer, target);
                var mergeKey = MergePreview.InputKey(optimizer, target);
                Assert.That(AtlasPreview.InputKey(optimizer, target), Is.EqualTo(key));

                root.GetComponent<Animator>().runtimeAnimatorController = null;
                nested.runtimeAnimatorController = controller;
                Assert.That(MergePreview.InputKey(optimizer, target), Is.Not.EqualTo(mergeKey));
                Assert.That(AtlasPreview.InputKey(optimizer, target), Is.Not.EqualTo(key));
                Assert.That(Slots(), Is.Zero);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void NestedAnimatorSwapKeepsItsOriginalAtlasCoordinates()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var group = new GameObject("Group");
                group.transform.SetParent(root.transform, false);
                var body = AddPartnerQuad(group, "Body");
                var material = body.sharedMaterial;
                var mesh = body.GetComponent<MeshFilter>().sharedMesh;
                var partner = AddPartnerQuad(root, "partner");
                AddPartnerQuad(root, "Body");
                var clip = Track(new AnimationClip());
                AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("Body", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { value = partner.sharedMaterial } });
                Track(AlphaSeparationTestLifecycle.NewController(group, "Nested", clip));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(body.sharedMaterial, Is.SameAs(material));
                Assert.That(body.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(state.AtlasUseRefusals.Single().Renderer, Is.SameAs(body));
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FailedWinnerReleasesBudgetForHealthyAtlasGroup(bool badMip)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var first = AddPartnerQuad(root, "first");
                AddPartnerQuad(root, "first partner");
                var second = AddPartnerQuad(root, "second", FilterMode.Point);
                AddPartnerQuad(root, "second partner", FilterMode.Point);
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var all = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider());
                Assert.That(all.PageSets.Count, Is.EqualTo(2));
                var limit = all.PageSets.Max(s => s.PageBytes);
                AtlasBudgetLimits.Provider = () => new AtlasBudgetLimits(5, 4, limit, long.MaxValue);
                var winner = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider()).PageSets.Single();
                var lost = winner.Members.Any(m => m.Renderer == first) ? first : second;
                var kept = lost == first ? second : first;
                var failed = lost.sharedMaterial;
                var original = kept.sharedMaterial;
                var acquire = AtlasPass.AcquireSource;
                if (badMip)
                {
                    var check = AtlasPass.PageCheck;
                    bool initial = true;
                    AtlasPass.PageCheck = (page, plan, sources, levels, ledger) =>
                    {
                        check(page, plan, sources, levels, ledger);
                        if (initial) page.filterMode = FilterMode.Trilinear;
                        initial = false;
                    };
                }
                else AtlasPass.AcquireSource = (Texture2D texture, int levels, out AtlasSourceImage image) =>
                {
                    if (texture != failed.GetTexture("_MainTex")) return acquire(texture, levels, out image);
                    image = null;
                    return false;
                };
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(kept.sharedMaterial, Is.Not.SameAs(original));
                Assert.That(lost.sharedMaterial, Is.SameAs(failed));
                Assert.That(state.AtlasPageSets.Single().PageBytes, Is.LessThanOrEqualTo(limit));
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2));
                Assert.That(state.AtlasUseRefusals, Has.Count.EqualTo(2));
                Assert.That(state.AtlasUseRefusals.Select(r => r.Cause),
                    Is.All.EqualTo(badMip ? AtlasUseRefusal.Layout : AtlasUseRefusal.SourceAcquisitionFailed));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void AcquisitionFailureWithdrawsTheGroup()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var importableMaterial = NewAdmittedMaterial(
                    "acquisition fine",
                    new Color32(30, 160, 200, 255),
                    new Color32(200, 160, 30, 255));
                var fineRenderer = NewQuadRenderer(
                    root,
                    "fine",
                    Track(NewQuadMesh()),
                    importableMaterial);
                AddPartnerQuad(root, "acquisition fine partner");

                // The point filter puts the second source in its own
                // group, so one withdrawal cannot take the healthy
                // use with it.
                var withdrawingMaterial = NewAdmittedMaterial(
                    "acquisition fails",
                    new Color32(200, 60, 120, 255),
                    new Color32(60, 200, 120, 255),
                    FilterMode.Point);
                var withdrawingTexture =
                    (Texture2D)withdrawingMaterial.GetTexture("_MainTex");
                var withdrawSourceMesh = Track(NewQuadMesh());
                var withdrawingRenderer = NewQuadRenderer(
                    root,
                    "withdraws",
                    withdrawSourceMesh,
                    withdrawingMaterial);
                AddPartnerQuad(
                    root, "acquisition fails partner", FilterMode.Point);

                // Capture admits both sources. Only a runtime failure
                // after an admitted capture withdraws a group, and no
                // real fixture reaches it inside one build, so the
                // acquisition seam fails exactly the second source.
                var originalAcquisition = AtlasPass.AcquireSource;
                AtlasPass.AcquireSource =
                    (Texture2D source,
                        int protectedCount,
                        out AtlasSourceImage image) =>
                    {
                        if (source.GetInstanceID() ==
                            withdrawingTexture.GetInstanceID())
                        {
                            image = null;
                            return false;
                        }

                        return originalAcquisition(
                            source, protectedCount, out image);
                    };

                BuildContext context;
                try
                {
                    context = Build(root);
                }
                finally
                {
                    AtlasPass.AcquireSource = originalAcquisition;
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasUseRefusals.Count,
                    Is.EqualTo(2),
                    "exactly the two uses of the withdrawn group must be" +
                    " recorded");
                Assert.That(state.AtlasUseRefusals[0].Renderer,
                    Is.SameAs(withdrawingRenderer),
                    "the unacquirable source must withdraw its group");
                Assert.That(state.AtlasUseRefusals[0].Slot,
                    Is.EqualTo(0));
                Assert.That(state.AtlasUseRefusals[0].Cause,
                    Is.EqualTo(AtlasUseRefusal.SourceAcquisitionFailed),
                    "the withdrawal must name the acquisition failure");
                Assert.That(withdrawingRenderer.sharedMaterial,
                    Is.SameAs(withdrawingMaterial),
                    "a withdrawn group must leave its renderer" +
                    " unchanged");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(withdrawingRenderer),
                    Is.SameAs(withdrawSourceMesh),
                    "a withdrawn group must change nothing on its" +
                    " renderer");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "the healthy group must still build its page");
                Assert.That(fineRenderer.sharedMaterial,
                    Is.Not.SameAs(importableMaterial),
                    "the healthy group must still move onto its page");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- report lines ---------------------------------------------------

        private static List<ErrorContext> EntriesWithKey(
            IEnumerable<ErrorContext> reports, string titleKey)
        {
            return reports
                .Where(entry => entry.TheError is SimpleError simple &&
                    simple.TitleKey == titleKey)
                .ToList();
        }

        private static List<ErrorContext> EntriesWithPrefix(
            IEnumerable<ErrorContext> reports, string prefix)
        {
            return reports
                .Where(entry => entry.TheError is SimpleError simple &&
                    simple.TitleKey.StartsWith(prefix, StringComparison.Ordinal))
                .ToList();
        }

        /// <summary>
        /// The atlas entries of a build without the one summary line,
        /// so a count reads only the use lines and the page set lines.
        /// </summary>
        private static List<ErrorContext> AtlasEntriesWithoutSummary(
            IEnumerable<ErrorContext> reports)
        {
            return EntriesWithPrefix(reports, "amuse.atlas.")
                .Where(entry => ((SimpleError)entry.TheError).TitleKey !=
                    "amuse.atlas.Summary")
                .ToList();
        }

        private static long TextureBytesOf(Texture2D texture)
        {
            return UnityTextureFormats.Instance.TextureBytes(
                texture.width,
                texture.height,
                texture.graphicsFormat,
                texture.mipmapCount);
        }

        /// <summary>
        /// --- Falsifier 3: a report that prints nothing for a page set,
        /// or that counts the bytes of the sources as the change. The
        /// line must state the page bytes as the change, the source
        /// bytes as retained, the merge-ready result, and the draw call
        /// fact. The byte oracle reads the live textures, not the
        /// plan. ---
        /// </summary>
        [Test]
        public void TwoMaterialsReportOnePageSetLine()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var firstMaterial = NewAdmittedMaterial(
                    "report first",
                    new Color32(220, 40, 40, 255),
                    new Color32(40, 40, 220, 255));
                var secondMaterial = NewAdmittedMaterial(
                    "report second",
                    new Color32(40, 200, 60, 255),
                    new Color32(220, 200, 40, 255));
                var sourceBytes =
                    TextureBytesOf(
                        (Texture2D)firstMaterial.GetTexture("_MainTex")) +
                    TextureBytesOf(
                        (Texture2D)secondMaterial.GetTexture("_MainTex"));
                var firstRenderer = NewQuadRenderer(
                    root, "first", Track(NewQuadMesh()), firstMaterial);
                NewQuadRenderer(
                    root, "second", Track(NewQuadMesh()), secondMaterial);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "fixture precondition: one page");
                var pageBytes = TextureBytesOf((Texture2D)firstRenderer
                    .sharedMaterial.GetTexture("_MainTex"));

                var lines = EntriesWithKey(reports, "amuse.atlas.PageSet");
                Assert.That(lines, Has.Count.EqualTo(1),
                    "one page set must report exactly one line");
                Assert.That(
                    AtlasEntriesWithoutSummary(reports),
                    Has.Count.EqualTo(1),
                    "an admitted fixture reports no use refusal");
                var message = lines[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "moves 2 material slots onto 1 page."));
                Assert.That(message, Does.Contain("merge-ready"));
                Assert.That(message, Does.Contain("The pages add "));
                Assert.That(message, Does.Contain(
                    "(" + pageBytes + " bytes) of texture memory"));
                Assert.That(message, Does.Contain(
                    "2 source textures with "));
                Assert.That(message, Does.Contain(
                    "(" + sourceBytes + " bytes)."));
                Assert.That(message, Does.Contain(
                    "does not reduce draw calls"));
                Assert.That(message, Does.Contain("Page 0: "));
                Assert.That(message, Does.Contain("Rectangles").And.Contain("protected mip"));
                Assert.That(message, Does.Not.Contain("exact lower mips"));
                Assert.That(message, Does.Contain(
                    "Slot 0 of renderer 'first'"));
                Assert.That(message, Does.Contain(
                    "Slot 0 of renderer 'second'"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 10: a footprint line that is missing, that
        /// captures its first numbers after the atlas write, or that
        /// counts the sources as removed. The byte change must equal
        /// the page bytes minus the source bytes, from live textures. ---
        /// </summary>
        [Test]
        public void AtlasedPairReportsTheFootprintChange()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var firstMaterial = NewAdmittedMaterial(
                    "footprint first",
                    new Color32(220, 40, 40, 255),
                    new Color32(40, 40, 220, 255));
                var secondMaterial = NewAdmittedMaterial(
                    "footprint second",
                    new Color32(40, 200, 60, 255),
                    new Color32(220, 200, 40, 255));
                var sourceBytes =
                    TextureBytesOf(
                        (Texture2D)firstMaterial.GetTexture("_MainTex")) +
                    TextureBytesOf(
                        (Texture2D)secondMaterial.GetTexture("_MainTex"));
                var firstRenderer = NewQuadRenderer(
                    root, "first", Track(NewQuadMesh()), firstMaterial);
                NewQuadRenderer(
                    root, "second", Track(NewQuadMesh()), secondMaterial);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1),
                    "fixture precondition: one page");
                var pageBytes = TextureBytesOf((Texture2D)firstRenderer
                    .sharedMaterial.GetTexture("_MainTex"));
                var before = state.FootprintBefore;
                Assert.That(before, Is.Not.Null,
                    "the barrier must capture the footprint");
                var after = AvatarFootprint.Capture(root);

                var lines = EntriesWithKey(
                    reports, "amuse.footprint.Summary");
                Assert.That(lines, Has.Count.EqualTo(1),
                    "one changed avatar must report exactly one line");
                var message = lines[0].TheError.ToMessage();
                var details = ((SimpleError)lines[0].TheError).FormatDetails();
                Assert.That(details, Does.Not.Contain("{"));
                Assert.That(details, Does.Contain("Estimated mesh data: " + AmuseReports.ByteSizePhrase(before.MeshBytes) +
                    " before and " + AmuseReports.ByteSizePhrase(after.MeshBytes) + " after"));
            Assert.That(details, Does.Contain("Distinct assigned materials: " + before.DistinctMaterialCount +
                " before and " + after.DistinctMaterialCount + " after"));
                Assert.That(details, Does.Contain("Predicted temporary atlas peak: " + AmuseReports.ByteSizePhrase(state.AtlasTemporaryPeak)));
                Assert.That(details, Does.Contain("Charged against Extra Memory: " + AmuseReports.ByteSizePhrase(state.AtlasAddedBytes)));
                Assert.That(message, Does.Contain(
                    "2 material slots before AMUSE and 2 after"));
                Assert.That(message, Does.Contain(
                    "(" + before.TextureBytes + " bytes)"));
                Assert.That(message, Does.Contain(
                    "(" + after.TextureBytes + " bytes)"));
                Assert.That(
                    after.TextureBytes - before.TextureBytes,
                    Is.EqualTo(pageBytes - sourceBytes),
                    "the byte change must be the page minus the sources");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 12: a footprint line that only the atlas path
        /// prints. Alpha separation alone splits one slot and atlasing
        /// is off, so the merge pass, the last AMUSE pass, must still
        /// print exactly one footprint line. ---
        /// </summary>
        [Test]
        public void TheFootprintLineStillPrintsOnceWhenOnlyAlphaSeparationChangedTheAvatar()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE footprint alpha only");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            try
            {
                var (renderer, _, _, _) = NewSplitFixture(root);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials,
                    Has.Length.EqualTo(3),
                    "fixture precondition: alpha separation must split" +
                    " one submesh and append one slot");
                Assert.That(state.ReachedAtlasAnalysis, Is.False,
                    "fixture precondition: atlasing must not run");
                Assert.That(
                    EntriesWithKey(reports, "amuse.footprint.Summary"),
                    Has.Count.EqualTo(1),
                    "an avatar that only alpha separation changed must" +
                    " report exactly one footprint line");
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
        /// --- Falsifier 11: a footprint line that reports on every
        /// build. One slot builds no page, so AMUSE changes nothing and
        /// the build must report no footprint line. ---
        /// </summary>
        [Test]
        public void UnchangedAvatarReportsNoFootprint()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "footprint unchanged",
                    new Color32(200, 80, 40, 255),
                    new Color32(40, 80, 200, 255));
                NewQuadRenderer(root, "only", Track(NewQuadMesh()), material);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.FootprintBefore, Is.Not.Null,
                    "fixture precondition: the shared gates must pass");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "fixture precondition: one slot builds no page");
                Assert.That(
                    EntriesWithKey(reports, "amuse.footprint.Summary"),
                    Is.Empty,
                    "an unchanged avatar must report no footprint line");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 4: a report that keeps use refusals in state
        /// only, or that prints a line without the slot and the
        /// renderer. ---
        /// </summary>
        [Test]
        public void RefusedUseReportsOneLineWithItsSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "report refused",
                    new Color32(180, 180, 40, 255),
                    new Color32(40, 180, 180, 255));
                material.name = "report refused";
                material.SetTextureScale("_MainTex", new Vector2(2f, 2f));
                NewQuadRenderer(
                    root, "body", Track(NewQuadMesh()), material);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var lines = EntriesWithKey(
                    reports, "amuse.atlas.NonIdentityTransform");
                Assert.That(lines, Has.Count.EqualTo(1),
                    "one refused use must report exactly one line");
                Assert.That(
                    AtlasEntriesWithoutSummary(reports),
                    Has.Count.EqualTo(1),
                    "a fixture with no admitted use reports no page set");
                var message = lines[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "material slot 0 of renderer 'body'"));
                Assert.That(message, Does.Contain(
                    "(material 'report refused')"),
                    "the title must name the material");
                Assert.That(message, Does.Contain(
                    "The property '_MainTex_ST' is (2, 2, 0, 0)."),
                    "the line must name the exact bad value");
                Assert.That(message,
                    Does.Not.Contain("{"),
                    "every placeholder of the line must be filled");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 5: a report that lists a page set for every
        /// planned group. A withdrawn group built no kept page, so it
        /// reports only its use lines. ---
        /// </summary>
        [Test]
        public void WithdrawnGroupReportsNoPageSetLine()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            var originalAcquisition = AtlasPass.AcquireSource;
            try
            {
                NewQuadRenderer(
                    root,
                    "fine",
                    Track(NewQuadMesh()),
                    NewAdmittedMaterial(
                        "report fine",
                        new Color32(30, 160, 200, 255),
                        new Color32(200, 160, 30, 255)));
                AddPartnerQuad(root, "report fine partner");
                var withdrawingMaterial = NewAdmittedMaterial(
                    "report withdraws",
                    new Color32(200, 60, 120, 255),
                    new Color32(60, 200, 120, 255),
                    FilterMode.Point);
                var withdrawingTexture =
                    (Texture2D)withdrawingMaterial.GetTexture("_MainTex");
                NewQuadRenderer(
                    root,
                    "withdraws",
                    Track(NewQuadMesh()),
                    withdrawingMaterial);
                AddPartnerQuad(
                    root, "report withdraws partner", FilterMode.Point);
                AtlasPass.AcquireSource =
                    (Texture2D source,
                        int protectedCount,
                        out AtlasSourceImage image) =>
                    {
                        if (source.GetInstanceID() ==
                            withdrawingTexture.GetInstanceID())
                        {
                            image = null;
                            return false;
                        }

                        return originalAcquisition(
                            source, protectedCount, out image);
                    };

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    EntriesWithKey(reports, "amuse.atlas.PageSet"),
                    Has.Count.EqualTo(1),
                    "only the healthy group reports a page set");
                var withdrawn = EntriesWithKey(
                    reports, "amuse.atlas.SourceAcquisitionFailed");
                Assert.That(withdrawn, Has.Count.EqualTo(2),
                    "each use of the withdrawn group reports one line");
                Assert.That(withdrawn[0].TheError.ToMessage(),
                    Does.Contain("renderer 'withdraws'"));
            }
            finally
            {
                AtlasPass.AcquireSource = originalAcquisition;
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 6: a budget line that names the number but not
        /// its value and limit (design section 10). The group factor
        /// 1 / 1000 refuses any page. Its limit is the floor of the
        /// source bytes divided by 1000. ---
        /// </summary>
        [Test]
        public void BudgetRefusalLineStatesTheValueAndTheLimit()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "report budget",
                    new Color32(90, 200, 90, 255),
                    new Color32(200, 90, 200, 255));
                var partner = AddPartnerQuad(root, "report budget partner");
                var limit = (TextureBytesOf(
                    (Texture2D)material.GetTexture("_MainTex")) +
                    TextureBytesOf((Texture2D)partner.sharedMaterial
                        .GetTexture("_MainTex"))) / 1000;
                NewQuadRenderer(
                    root, "body", Track(NewQuadMesh()), material);
                AtlasBudgetLimits.Provider = () => new AtlasBudgetLimits(
                    1, 1000, long.MaxValue, long.MaxValue);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasUseRefusals, Has.Count.EqualTo(2));
                var value = state.AtlasUseRefusals[0].ValueBytes;
                Assert.That(state.AtlasUseRefusals[0].LimitBytes,
                    Is.EqualTo(limit));
                Assert.That(value, Is.GreaterThan(limit));
                var lines = EntriesWithKey(
                    reports, "amuse.atlas.GroupBudget");
                Assert.That(lines, Has.Count.EqualTo(2));
                var message = lines[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "(" + value + " bytes). The limit is "));
                Assert.That(message, Does.Contain(
                    "(" + limit + " bytes)."));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Two admitted quads and one quad with tiling. A shared
        /// three-quad fixture for the summary and the preview tests.
        /// </summary>
        private GameObject NewTwoAdmittedOneTiledRoot()
        {
            var root = NewAtlasOnlyRoot();
            NewQuadRenderer(
                root,
                "first",
                Track(NewQuadMesh()),
                NewAdmittedMaterial(
                    "summary first",
                    new Color32(210, 50, 50, 255),
                    new Color32(50, 50, 210, 255)));
            NewQuadRenderer(
                root,
                "second",
                Track(NewQuadMesh()),
                NewAdmittedMaterial(
                    "summary second",
                    new Color32(50, 210, 50, 255),
                    new Color32(210, 210, 50, 255)));
            var tiled = NewAdmittedMaterial(
                "summary tiled",
                new Color32(120, 120, 220, 255),
                new Color32(220, 120, 120, 255));
            tiled.SetTextureScale("_MainTex", new Vector2(2f, 2f));
            NewQuadRenderer(root, "tiled", Track(NewQuadMesh()), tiled);
            return root;
        }

        [TestCase(false, 2, 0)]
        [TestCase(true, 0, 0)]
        [TestCase(true, 2, 30720)]
        [TestCase(true, 0, 52424)]
        public void RetainedSelectionSharesOneAllowanceAcrossAtlasNativeAndStock(bool merge, int expectedAtlasUses, int stockVertices)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewTwoAdmittedOneTiledRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                using var settings = new SerializedObject(optimizer);
                settings.FindProperty("_bakeNativeTextures").boolValue = true;
                settings.FindProperty("_materialMergingEnabled").boolValue = merge;
                settings.FindProperty("_selectionObjective").intValue = 1;
                settings.FindProperty("_extraMemoryMegabytes").intValue = 1;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
                Assert.That(shader, Is.Not.Null);
                var slots = new[] { Track(new Material(shader)), Track(new Material(shader)) };
                for (var i = 0; i < slots.Length; i++)
                {
                    var tex = Track(new Texture2D(512, 512, TextureFormat.RGBA32, false, true));
                    tex.SetPixels32(Enumerable.Repeat(new Color32(87, (byte)i, 100, 255), 512 * 512).ToArray());
                    tex.Apply(false);
                    slots[i].SetFloat("_UseBacklight", 1);
                    slots[i].SetColor("_BacklightColor", Color.red);
                    slots[i].SetTexture("_BacklightColorTex", tex);
                }
                var mesh = Track(NewQuadMesh());
                mesh.subMeshCount = 2;
                mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
                mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
                var renderer = NewQuadRenderer(root, "native", mesh, slots[0]);
                renderer.sharedMaterials = slots;
                if (stockVertices != 0)
                {
                    var stockMesh = Track(NewQuadMesh());
                    var vertices = stockMesh.vertices;
                    var uv = stockMesh.uv;
                    Array.Resize(ref vertices, stockVertices);
                    Array.Resize(ref uv, stockVertices);
                    stockMesh.vertices = vertices;
                    stockMesh.uv = uv;
                    stockMesh.subMeshCount = 4;
                    for (var i = 0; i < 4; i++) stockMesh.SetTriangles(new[] { 0, 2, 1 }, i);
                    var m = Track(new Material(shader));
                    var stock = NewQuadRenderer(root, "stock", stockMesh, m);
                    stock.sharedMaterials = Enumerable.Repeat(m, 4).ToArray();
                    stock.gameObject.AddComponent<MeshCollider>().sharedMesh = stockMesh;
                }
                var expectedMerged = stockVertices != 0 ? 4 : merge ? 2 : 0;
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var atlas = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider());
                Assert.That(atlas.AtlasedSlotCount, Is.EqualTo(expectedAtlasUses));
                Assert.That(MergePreview.Compute(optimizer, target).MergedSlotCount, Is.EqualTo(expectedMerged));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(expectedAtlasUses));
                Assert.That(state.MergedUseCount, Is.EqualTo(expectedMerged));
                Assert.That(state.NativeAddedBytes, Is.EqualTo(expectedMerged == 2 ? 1_048_576 : 0));
                Assert.That(state.NativeAddedBytes + state.AtlasAddedBytes + state.MergeAddedBytes, Is.LessThanOrEqualTo(1_048_576));
                if (expectedMerged != 2) Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RetainedSelectionRejectsAnAffordablePageWhenItsMeshDoesNotFit()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewTwoAdmittedOneTiledRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_extraMemoryMegabytes\":1}", optimizer);
                var mesh = root.transform.Find("first").GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var uv = mesh.uv;
                Array.Resize(ref vertices, 20000);
                Array.Resize(ref uv, vertices.Length);
                mesh.vertices = vertices;
                mesh.uv = uv;
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(2));
                mesh.AddBlendShapeFrame("retained", 100, vertices, null, null);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasPageCount, Is.Zero);
                Assert.That(state.AtlasUseRefusals.Count(r => r.Cause == AtlasUseRefusal.AvatarBudget), Is.EqualTo(2));
                Assert.That(mesh.blendShapeCount, Is.EqualTo(1));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 7: a summary that counts only the atlased
        /// slots, or that drops the slots that did not atlas. The line
        /// must count the atlased slots out of every captured slot and
        /// name each cause with its count. ---
        /// </summary>
        [Test]
        public void AtlasSummaryCountsAtlasedAndRefusedSlots()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewTwoAdmittedOneTiledRoot();
            AmusePlatformFinishState state = null;
            try
            {
                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                var summaries = EntriesWithKey(reports, "amuse.atlas.Summary");
                Assert.That(summaries, Has.Count.EqualTo(1),
                    "one avatar must report exactly one summary line");
                var message = summaries[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "AMUSE atlased 2 out of 3 material slots."));
                Assert.That(message, Does.Contain(
                    "- 1: a route texture has tiling, offset, or panning"));
                Assert.That(message, Does.Not.Contain("{"),
                    "every placeholder of the summary must be filled");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 9: a pass that builds a page for a group with
        /// one source set. Two quads share one material and one
        /// texture. A page would only copy the texture, so the build
        /// must keep both slots and name the cause for each. ---
        /// </summary>
        [Test]
        public void SingleSourceGroupBuildsNoPageAndReportsEachSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var material = NewAdmittedMaterial(
                    "single source",
                    new Color32(200, 80, 40, 255),
                    new Color32(40, 80, 200, 255));
                var firstMesh = Track(NewQuadMesh());
                var secondMesh = Track(NewQuadMesh());
                var firstRenderer = NewQuadRenderer(
                    root, "first", firstMesh, material);
                var secondRenderer = NewQuadRenderer(
                    root, "second", secondMesh, material);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "a group with one source set must build no page");
                Assert.That(
                    state.AtlasUseRefusals.Select(record => record.Cause),
                    Is.EqualTo(new[]
                    {
                        AtlasUseRefusal.SingleSourceGroup,
                        AtlasUseRefusal.SingleSourceGroup,
                    }),
                    "each slot of the group must name the cause");
                Assert.That(firstRenderer.sharedMaterial, Is.SameAs(material));
                Assert.That(secondRenderer.sharedMaterial, Is.SameAs(material));
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(firstRenderer), Is.SameAs(firstMesh));
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(secondRenderer), Is.SameAs(secondMesh));
                Assert.That(
                    EntriesWithKey(reports, "amuse.atlas.PageSet"),
                    Is.Empty,
                    "a skipped group reports no page set");
                var summaries = EntriesWithKey(reports, "amuse.atlas.Summary");
                Assert.That(summaries, Has.Count.EqualTo(1));
                Assert.That(summaries[0].TheError.ToMessage(), Does.Contain(
                    "- 2: no other texture shares a page with it"));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 9: a different renderer now occupies the same policy ordinal. ---
        [Test]
        public void ArtistPolicyRejectsRendererExchangeBeforeAnyAtlasWrite()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var kept = new GameObject("kept");
                var free = new GameObject("free");
                kept.transform.SetParent(root.transform);
                free.transform.SetParent(root.transform);
                JsonUtility.FromJsonOverwrite("{\"_protect\":true}",
                    kept.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                var protectedPart = AddPartnerQuad(kept, "protected source");
                var prepared = AddPartnerQuad(free, "prepared source");
                var partner = AddPartnerQuad(root, "partner");
                var original = prepared.sharedMaterial;
                var originalMesh = prepared.GetComponent<MeshFilter>().sharedMesh;
                var other = partner.sharedMaterial;
                var exchanged = false;
                AtlasPass.PageCheck = (page, plan, sources, protectedCount, ledger) =>
                {
                    AtlasPageCheck.Verify(page, plan, sources, protectedCount, ledger);
                    protectedPart.transform.SetParent(free.transform);
                    prepared.transform.SetParent(kept.transform);
                    exchanged = true;
                };
                // Both Plugin.OnUnhandledException and ErrorReport log this invariant failure.
                var failure = new System.Text.RegularExpressions.Regex("atlas renderer or slot order changed");
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, failure);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, failure);
                BuildContext context = null;
                ErrorReport.CaptureErrors(() => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(exchanged, Is.True, "the fixture must prepare a page");
                Assert.That(prepared.sharedMaterial, Is.SameAs(original));
                Assert.That(prepared.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(originalMesh));
                Assert.That(partner.sharedMaterial, Is.SameAs(other));
            }
            finally
            {
                AtlasPass.PageCheck = AtlasPageCheck.Verify;
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 1: a page must not redirect shared vertices of a protected slot. ---
        [Test]
        public void ArtistPolicyLeavesTheProtectedTextureIndicesAndUvsOnTheOriginalVertices()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var a = NewAdmittedMaterial("A", Color.red, Color.blue);
                var b = NewAdmittedMaterial("B", Color.green, Color.blue);
                var c = NewAdmittedMaterial("C", Color.yellow, Color.white);
                var mesh = Track(NewQuadMesh());
                mesh.subMeshCount = 3;
                mesh.SetTriangles(mesh.GetTriangles(0), 1);
                mesh.SetTriangles(mesh.GetTriangles(0), 2);
                var renderer = NewQuadRenderer(root, "part", mesh, a);
                renderer.sharedMaterials = new[] { a, b, c };
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                AtlasPreviewResult Preview() => AtlasPreview.Compute(component,
                    PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(Preview().AtlasedSlotCount, Is.EqualTo(3));
                using var settings = new SerializedObject(component);
                var textures = settings.FindProperty("_protectedTextures");
                Assert.That(textures, Is.Not.Null);
                textures.arraySize = 1;
                textures.GetArrayElementAtIndex(0).objectReferenceValue = c.GetTexture("_MainTex");
                settings.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(Preview().AtlasedSlotCount, Is.EqualTo(2));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials[2], Is.SameAs(c));
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(renderer.sharedMaterials[1]));
                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(built.GetTriangles(2), Is.EqualTo(mesh.GetTriangles(2)));
                Assert.That(built.uv.Take(4), Is.EqualTo(mesh.uv));
                Assert.That(built.GetTriangles(0), Is.Not.EqualTo(mesh.GetTriangles(0)));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(0, 0, 0)]
        [TestCase(1, 0, 2)]
        [TestCase(1, 2, 0)]
        public void RetainedSelectionChargesAtlasWithoutRequiringMerge(int allowance, int objective, int expected)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewTwoAdmittedOneTiledRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var component = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var before = AtlasPreview.InputKey(component, target);
                JsonUtility.FromJsonOverwrite("{\"_extraMemoryMegabytes\":" + allowance +
                    ",\"_selectionObjective\":" + objective + "}", component);
                var preview = AtlasPreview.Compute(component, target, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(expected));
                Assert.That(AtlasPreview.InputKey(component, target), Is.Not.EqualTo(before));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(expected));
                if (allowance == 0)
                    Assert.That(state.AtlasUseRefusals.Count(r => r.Cause == AtlasUseRefusal.AvatarBudget), Is.EqualTo(2));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 8: an inspector view that groups or refuses
        /// differently from the build. The view runs on the scene
        /// avatar before the build. Its page set and its refusal must
        /// match what the build of the same avatar reports. ---
        /// </summary>
        [Test]
        public void ScenePreviewMatchesTheBuildGrouping()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewTwoAdmittedOneTiledRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var component = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var preview = AtlasPreview.Compute(
                    component,
                    PlatformAlphaSamplingPolicy.DesktopTarget,
                    AtlasBudgetLimits.Provider());

                Assert.That(preview.Errored, Is.False);
                Assert.That(preview.BannerSentence, Is.Null,
                    "the preview must run the analysis");
                Assert.That(preview.PageSets, Has.Count.EqualTo(1));
                Assert.That(
                    preview.PageSets[0].Members
                        .Select(member => member.Renderer.gameObject.name),
                    Is.EqualTo(new[] { "first", "second" }));
                Assert.That(preview.Refusals, Has.Count.EqualTo(1));
                Assert.That(preview.Refusals[0].Cause,
                    Is.EqualTo(AtlasUseRefusal.NonIdentityTransform));

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    EntriesWithKey(reports, "amuse.atlas.PageSet"),
                    Has.Count.EqualTo(1),
                    "the build must keep the one page set of the preview");
                Assert.That(state.AtlasUseRefusals, Has.Count.EqualTo(1));
                Assert.That(
                    state.AtlasUseRefusals[0].Renderer.gameObject.name,
                    Is.EqualTo(preview.Refusals[0].Renderer.gameObject.name));
                Assert.That(state.AtlasUseRefusals[0].Cause,
                    Is.EqualTo(preview.Refusals[0].Cause));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Characterization, not a falsifier. Both switches off must
        /// leave every renderer and every report unchanged.
        /// </summary>
        [Test]
        public void BothSwitchesOffStillChangesNothing()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE atlas both off");
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_alphaSeparatorEnabled")
                .boolValue = false;
            serialized.FindProperty("_atlasingEnabled").boolValue = false;
            serialized.ApplyModifiedProperties();
            var material = NewAdmittedMaterial(
                "both off",
                new Color32(120, 30, 200, 255),
                new Color32(30, 200, 120, 255));
            var mesh = Track(NewQuadMesh());
            var renderer = NewQuadRenderer(root, "body", mesh, material);
            AmusePlatformFinishState state = null;
            try
            {
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterial,
                    Is.SameAs(material),
                    "both switches off must keep the material");
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(renderer), Is.SameAs(mesh),
                    "both switches off must keep the mesh");
                Assert.That(state.AtlasPageCount, Is.EqualTo(0),
                    "both switches off must build no page");
                Assert.That(state.AtlasUseRefusals, Is.Empty,
                    "both switches off must record no use refusal");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- shared fixture helpers ---------------------------------------

        private sealed class QuadFixture
        {
            internal MeshRenderer Renderer;
        }

        /// <summary>
        /// One renderer with its own admitted material and quad mesh.
        /// </summary>
        private QuadFixture NewSharedSourceFixture(
            GameObject root, string name)
        {
            var material = NewAdmittedMaterial(
                name,
                new Color32(140, 200, 40, 255),
                new Color32(40, 200, 140, 255));
            var renderer = NewQuadRenderer(
                root, name, Track(NewQuadMesh()), material);
            AddPartnerQuad(root, name + " partner");
            return new QuadFixture { Renderer = renderer };
        }

        /// <summary>
        /// One more quad with its own admitted material and its own
        /// pattern texture. The material settings equal those of
        /// <see cref="NewAdmittedMaterial"/>, so the quad joins the
        /// group of the other default quads with the same filter. A
        /// group needs a second source set, or it builds no page.
        /// </summary>
        private MeshRenderer AddPartnerQuad(
            GameObject root,
            string name,
            FilterMode filter = FilterMode.Bilinear)
        {
            return NewQuadRenderer(
                root,
                name,
                Track(NewQuadMesh()),
                NewAdmittedMaterial(
                    name,
                    new Color32(90, 30, 150, 255),
                    new Color32(150, 210, 30, 255),
                    filter));
        }

        private static MeshRenderer NewQuadRenderer(
            GameObject root,
            string name,
            Mesh mesh,
            Material material)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<MeshRenderer>();
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer.sharedMaterial = material;
            return renderer;
        }

        /// <summary>
        /// A digest of the placement: the page shape and every route
        /// channel value of every renderer, in capture order.
        /// </summary>
        private static string PlacementDigest(GameObject root)
        {
            var parts = new List<string>();
            foreach (var renderer in root
                .GetComponentsInChildren<Renderer>(true))
            {
                var texture = (Texture2D)renderer.sharedMaterials[0]
                    .GetTexture("_MainTex");
                parts.Add(texture != null
                    ? texture.width + "x" + texture.height
                    : "none");
                parts.AddRange(UnityRendererGeometryExtractor.SharedMeshOf(renderer).uv
                    .Select(uv => uv.x.ToString("R") + "|" +
                        uv.y.ToString("R")));
            }

            return string.Join(";;", parts);
        }

        /// <summary>
        /// Destroys every live object the build state says AMUSE owns.
        /// The tear down folder deletion then removes any persisted
        /// remains through the asset database.
        /// </summary>
        private static void DestroyGenerated(
            AmusePlatformFinishState state)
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
