using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Presets;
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
    /// Drives the production pass order on a dedicated platform. Merging
    /// must use stock materials; only an explicitly enabled atlas pass can
    /// consolidate textures before the merge.
    /// </summary>
    public sealed class MergeEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeEndToEnd";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        /// <summary>
        /// Pins Windows and clears global d4rk overrides for deterministic capture.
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
                sequence.Run(MergePass.PassName, AmusePlatformFinishPlugin.ExecuteFinalPass);
            }

            private static void ProbeBeforeMerge(BuildContext context)
            {
                var renderer = context.AvatarRootObject
                    .GetComponentsInChildren<Renderer>(true)
                    .FirstOrDefault();
                context.GetState<MergeEndToEndProbe>().MeshBeforeMerge =
                    UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                context.GetState<MergeEndToEndProbe>().Before = context.AvatarRootObject
                    .GetComponentsInChildren<MeshRenderer>(true).SelectMany(r => r.sharedMaterials).ToArray();
            }
        }

        /// <summary>
        /// Records the mesh of the first renderer right before the
        /// merge pass, while the build still holds it.
        /// </summary>
        public sealed class MergeEndToEndProbe
        {
            internal Mesh MeshBeforeMerge;
            internal Material[] Before;
        }

        [Test]
        public void ARefusedStandardSiblingLeavesBothExactPairsAvailable()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("Mixed", extraMemoryMegabytes: 8);
            AmusePlatformFinishState state = null;
            try
            {
                JsonUtility.FromJsonOverwrite("{\"_allowDrawOrderChange\":true,\"_normalizationQuality\":1}",
                    root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                var standard = Track(new Material(Shader.Find("Standard")));
                var invalid = Track(new Material(standard));
                invalid.SetFloat("_ZWrite", 0);
                var pair = NewMeshRenderer(root, "Standard", Track(NewSplitQuadMesh(3)),
                    standard, Track(new Material(standard)), invalid);
                var toon = NewHiddenFallbackLilToon("toon", Color.white);
                var sibling = NewMeshRenderer(root, "Toon", Track(NewSplitQuadMesh()), toon, toon);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(pair.sharedMaterials, Is.EqualTo(new[] { standard, invalid }));
                Assert.That(sibling.sharedMaterials, Is.EqualTo(new[] { toon }));
                Assert.That(state.MergeGroups.Sum(g => g.DirectSlotReduction), Is.EqualTo(2));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase("gloss"), TestCase("texture"), TestCase("scale"), TestCase("offset"), TestCase("queue")]
        [TestCase("keyword"), TestCase("pass"), TestCase("tag"), TestCase("fallback"), TestCase("mode")]
        [TestCase("safe"), TestCase("local"), TestCase("protected"), TestCase("order"), TestCase("off"), TestCase("block")]
        public void StandardOnlyMergesWithEveryPermissionAndAnExactStrictKey(string change)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("Exact", extraMemoryMegabytes: 8);
            AmusePlatformFinishState state = null;
            try
            {
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_allowDrawOrderChange\":true,\"_normalizationQuality\":2}", settings);
                var first = Track(new Material(Shader.Find("Standard")));
                var second = Track(new Material(first));
                var mesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "Part", mesh, first, second);
                switch (change)
                {
                    case "gloss": second.SetFloat("_Glossiness", .25f); break;
                    case "texture": second.mainTexture = Texture2D.blackTexture; break;
                    case "scale": second.mainTextureScale = Vector2.one * 2; break;
                    case "offset": second.mainTextureOffset = Vector2.right; break;
                    case "queue": second.renderQueue = 2001; break;
                    case "keyword": second.EnableKeyword("_EMISSION"); break;
                    case "pass": second.SetShaderPassEnabled("ShadowCaster", false); break;
                    case "tag": second.SetOverrideTag("RenderType", "Cutout"); break;
                    case "fallback": second.SetOverrideTag("VRCFallback", "Standard"); break;
                    case "mode": second.SetFloat("_Mode", 2); break;
                    case "safe": JsonUtility.FromJsonOverwrite("{\"_normalizationQuality\":0}", settings); break;
                    case "local": case "protected":
                        JsonUtility.FromJsonOverwrite(change == "local" ? "{\"_quality\":1}" : "{\"_protect\":true}",
                            renderer.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>());
                        break;
                    case "order": JsonUtility.FromJsonOverwrite("{\"_allowDrawOrderChange\":false}", settings); break;
                    case "off": JsonUtility.FromJsonOverwrite("{\"_materialMergingEnabled\":false}", settings); break;
                    case "block":
                        var block = new MaterialPropertyBlock();
                        block.SetFloat("_Glossiness", .1f);
                        renderer.SetPropertyBlock(block, 1);
                        break;
                }
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { first, second }));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void StandardSharingRespectsIsolationAndRejectsLateEditsBeforeWriting()
        {
            var root = Track(NewMergeOnlyRoot("Static", extraMemoryMegabytes: 8));
            var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            JsonUtility.FromJsonOverwrite("{\"_allowDrawOrderChange\":true,\"_normalizationQuality\":1}", settings);
            var m = Track(new Material(Shader.Find("Standard")));
            var copy = Track(new Material(m));
            var mesh = Track(NewSplitQuadMesh());
            mesh.subMeshCount = 1;
            var a = NewMeshRenderer(root, "A", mesh, m);
            var b = NewMeshRenderer(root, "B", mesh, copy);
            var rule = b.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
            JsonUtility.FromJsonOverwrite("{\"_isolatedGroup\":1}", rule);
            var bindings = GenericPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            Assert.That(MergePass.NativeOf(settings, graph, bindings).ChangeCount, Is.Zero);
            JsonUtility.FromJsonOverwrite("{\"_isolatedGroup\":0}", rule);
            var plan = MergePass.NativeOf(settings, graph, bindings);
            Assert.That(plan.ChangeCount, Is.EqualTo(1));
            copy.SetFloat("_Glossiness", .2f);
            Assert.Throws<InvalidOperationException>(() => plan.Apply(root, bindings, new HashSet<UnityEngine.Object>(), () => true));
            Assert.That(a.sharedMaterial, Is.SameAs(m));
            Assert.That(b.sharedMaterial, Is.SameAs(copy));
        }

        // --- fixtures ------------------------------------------------------

        /// <summary>
        /// An opted in avatar root with merging on. Alpha separation is
        /// off unless the test asks for it. Atlasing is off by default.
        /// Extra Memory defaults to zero. A budget alone grants no extra permissions.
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
            serialized.FindProperty("_atlasingEnabled").boolValue = false;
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

        private void LightStockQuad()
        {
            // A new 2022 test scene can have no ambient light.
            var key = Track(new GameObject("Stock quad key")).AddComponent<Light>();
            key.type = LightType.Directional;
        }

        private Material NewStockPoiyomi(string guid, Texture2D main)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(shader, Is.Not.Null);
            var material = Track(new Material(shader));
            material.SetTexture("_MainTex", main);
            return material;
        }

        // --- Falsifier 1A: a shared page material still leaves two draws or changes shaders. ---
        [TestCase(PoiyomiSourceAttestation.CanonicalShaderGuid, false)]
        [TestCase(PoiyomiSourceAttestation.TenZeroMainShaderGuid, false)]
        [TestCase(PoiyomiSourceAttestation.TenZeroMainShaderGuid, true)]
        public void IdenticalPoiyomiSlotsUseOneStockMaterialAndKeepBothTriangles(string guid, bool atlas)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            // Atlas pages and private mesh copies count against Extra Memory; stock-only joins remain free.
            LightStockQuad();
            var root = NewMergeOnlyRoot("AMUSE stock merge", extraMemoryMegabytes: atlas ? 1 : 0);
            AmusePlatformFinishState state = null;
            try
            {
                if (atlas) FixtureProofScope.EnableAtlasing(root);
                var red = ImportTexture("red", Color.red, Color.red);
                var other = atlas ? ImportTexture("blue", Color.blue, Color.blue) : red;
                var first = NewStockPoiyomi(guid, red);
                var second = NewStockPoiyomi(guid, other);
                var mesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", mesh, first, second);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(before.Any(pixel => pixel.r > 20), Is.True, "the fixture must draw");
                if (atlas) Assert.That(before.Any(pixel => pixel.b > pixel.r + 20), Is.True);
                var sources = new[] { MaterialDigest(first), MaterialDigest(second), MeshDigest(mesh),
                    TextureDigest(red), TextureDigest(other) };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(atlas ? 2 : 0),
                    string.Join("; ", state.AtlasUseRefusals.Select(r => r.Cause + ": " + r.Detail)));
                Assert.That(renderer.sharedMaterials, Has.Length.EqualTo(1));
                Assert.That(renderer.sharedMaterial.shader, Is.SameAs(first.shader));
                Assert.That(state.AmuseOwnedObjects.OfType<Shader>(), Is.Empty);
                Assert.That(state.AmuseOwnedObjects.OfType<Texture2DArray>(), Is.Empty);
                if (atlas)
                {
                    var page = renderer.sharedMaterial.GetTexture("_MainTex");
                    Assert.That(page, Is.TypeOf<Texture2D>());
                    Assert.That(page, Is.Not.SameAs(red).And.Not.SameAs(other));
                    Assert.That(state.AmuseOwnedObjects, Does.Contain(page));
                }
                else
                {
                    Assert.That(renderer.sharedMaterial, Is.SameAs(first));
                    Assert.That(state.AmuseOwnedObjects.OfType<Texture>(), Is.Empty);
                }
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(built.subMeshCount, Is.EqualTo(1));
                Assert.That(built.GetIndexCount(0), Is.EqualTo(6));
                Assert.That(Uv0DimensionOf(built), Is.EqualTo(2));
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(
                    before, AtlasEndToEndTests.RenderQuad(renderer)), Is.LessThanOrEqualTo(1));
                Assert.That(new[] { MaterialDigest(first), MaterialDigest(second), MeshDigest(mesh),
                    TextureDigest(red), TextureDigest(other) }, Is.EqualTo(sources));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false, false, 0), TestCase(false, true, 0), TestCase(true, false, 0), TestCase(true, true, 0)]
        [TestCase(false, false, 1), TestCase(false, true, 1), TestCase(true, false, 1), TestCase(true, true, 1)]
        [TestCase(false, false, 2), TestCase(false, true, 2), TestCase(true, false, 2), TestCase(true, true, 2)]
        public void StandardDefaultsReachTheWindowsMergeCheckpointAndKeepTheirPixels(bool separate, bool repeated, int quality)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("Standard", extraMemoryMegabytes: 8);
            AmusePlatformFinishState state = null;
            try
            {
                Assert.That(EditorUserBuildSettings.activeBuildTarget, Is.EqualTo(BuildTarget.StandaloneWindows64));
                var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_allowDrawOrderChange\":true,\"_normalizationQuality\":" + Math.Max(quality, 1) +
                    ",\"_materialMergingEnabled\":" + (quality == 0 ? "false" : "true") + "}", settings);
                var first = Track(new Material(Shader.Find("Standard")));
                first.EnableKeyword("_EMISSION");
                first.SetColor("_EmissionColor", new Color(.6f, .15f, .1f));
                var second = repeated ? first : Track(new Material(first));
                var mesh = Track(NewSplitQuadMesh());
                mesh.RecalculateNormals();
                if (separate) mesh.subMeshCount = 1;
                var renderer = NewMeshRenderer(root, "left", mesh, separate ? new[] { first } : new[] { first, second });
                if (separate)
                {
                    var other = Track(UnityEngine.Object.Instantiate(mesh));
                    other.SetTriangles(new[] { 2, 3, 1 }, 0);
                    NewMeshRenderer(root, "right", other, second);
                }
                var digests = new[] { MaterialDigest(first), MaterialDigest(second), MeshDigest(mesh) };
                var pixels = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(pixels.Count(p => p.r > 20), Is.GreaterThan(15000));
                var preview = quality == 0 ? null : Alrauna.Amuse.Editor.DryRun.MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(context.GetState<MergeEndToEndProbe>().Before, Is.EqualTo(new[] { first, second }));
                var assigned = root.GetComponentsInChildren<MeshRenderer>().SelectMany(r => r.sharedMaterials).ToArray();
                int direct = quality != 0 && !separate ? 1 : 0;
                Assert.That(assigned.Length, Is.EqualTo(2 - direct));
                Assert.That(assigned.Distinct().Count(), Is.EqualTo(quality == 0 && !repeated ? 2 : 1));
                if (quality == 0) Assert.That(assigned, Is.EqualTo(new[] { first, second }));
                else
                {
                    Assert.That(preview.DirectSlots, Is.EqualTo(direct));
                    Assert.That(preview.NativeSlots.Count, Is.EqualTo(separate && !repeated ? 2 : 0));
                    Assert.That(assigned, Is.All.SameAs(first));
                }
                Assert.That(state.AmuseOwnedObjects.OfType<Material>(), Is.Empty);
                Assert.That(state.AmuseOwnedObjects.OfType<Texture>(), Is.Empty);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(pixels, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(new[] { MaterialDigest(first), MaterialDigest(second), MeshDigest(mesh) }, Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UnequalPoiyomiSlotsNeverGenerateButTheirEqualNeighborsStillMerge()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE stock subset", extraMemoryMegabytes: 500);
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewStockPoiyomi(PoiyomiSourceAttestation.TenZeroMainShaderGuid, null);
                var other = Track(new Material(first));
                other.SetColor("_Color", Color.green);
                var renderer = NewMeshRenderer(root, "body", Track(NewSplitQuadMesh(3)), first, first, other);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { first, other }));
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                Assert.That(state.AmuseOwnedObjects.OfType<Material>(), Is.Empty);
                Assert.That(state.MergeUseRefusals.Single().Refusal, Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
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

        [TestCase("queue")]
        [TestCase("switch")]
        [TestCase("swap times")]
        [TestCase("swap target")]
        [TestCase("replace clip")]
        [TestCase("add mesh owner")]
        [TestCase("retain mesh outside renderer")]
        [TestCase("selection settings")]
        public void ChangedMergeEvidenceStopsAllWrites(string change)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE stale merge");
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewHiddenFallbackLilToon("first", Color.red);
                var second = NewHiddenFallbackLilToon("second", Color.red);
                second.SetFloat("_Main2ndTexAngle", 1f);
                var between = NewHiddenFallbackLilToon("between", Color.blue);
                first.renderQueue = second.renderQueue = 2000;
                between.renderQueue = 2001;
                var mesh = Track(NewSplitQuadMesh(3));
                var slots = new[] { first, between, second };
                var renderer = NewMeshRenderer(root, "ordered", mesh, slots);

                var target = NewHiddenFallbackLilToon("target", Color.green);
                var twin = NewHiddenFallbackLilToon("twin", Color.green);
                var swapMesh = Track(NewSplitQuadMesh());
                var swapped = NewMeshRenderer(root, "body", swapMesh, first, first);
                var clip = Track(NewTupleClip("tuple", (0f, target, twin)));
                var controller = Track(AlphaSeparationTestLifecycle.NewController(root, "stale graph", clip));
                var context = new BuildContext(root, null);
                state = context.GetState<AmusePlatformFinishState>();
                var bindings = state.AnimatorBindings = GenericPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var analysis = MergeAnalysis.Analyze(root, graph, bindings,
                    MergePass.SettingsOf(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>()),
                    MergePass.CaptureD4rk(root, bindings, AmuseBuildPath.NonPlayNdmfBuild));
                Assert.That(analysis.Plan.Groups.Count, Is.EqualTo(2), "both groups must start out provable");
                Assert.That(analysis.Plan.Groups.Count(group => group.Tuples != null), Is.EqualTo(1));

                switch (change)
                {
                    case "queue":
                        between.renderQueue = 2000;
                        break;
                    case "switch":
                        AnimationUtility.SetEditorCurve(clip,
                            EditorCurveBinding.FloatCurve("ordered", typeof(MeshRenderer), "material._UseMain2ndTex"),
                            AnimationCurve.Constant(0, 1, 1));
                        break;
                    case "swap times":
                        foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                        {
                            var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                            keys[0].time = 1f;
                            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);
                        }
                        break;
                    case "swap target":
                        twin.SetColor("_Color", Color.blue);
                        break;
                    case "replace clip":
                        controller.layers[0].stateMachine.states[0].state.motion =
                            Track(NewTupleClip(clip.name, (0f, target, twin)));
                        break;
                    case "add mesh owner":
                        NewMeshRenderer(root, "new owner", mesh, between);
                        break;
                    case "retain mesh outside renderer":
                        root.AddComponent<MeshCollider>().sharedMesh = mesh;
                        break;
                    case "selection settings":
                        JsonUtility.FromJsonOverwrite("{\"_rankAware\":true}",
                            root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                        break;
                }

                var before = SwapClipDigest(clip);
                Assert.Throws<InvalidOperationException>(() => MergeWrite.Apply(state, analysis, context));
                Assert.That(SwapClipDigest(clip), Is.EqualTo(before));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(swapped.sharedMaterials, Is.EqualTo(new[] { first, first }));
                Assert.That(swapped.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(swapMesh));
                Assert.That(state.AmuseOwnedObjects, Is.Empty);
                Assert.That(state.MergeGroups, Is.Empty);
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
                Assert.That(refused, Has.Count.EqualTo(1), "slot 1 differs in its live color");
                Assert.That(
                    refused[0].TheError.ToMessage(),
                    Does.Contain(AmuseReportStrings.Get(
                        AmuseReportStrings.MergeUseKey(
                            MergeUseRefusal.MaterialValuesDiffer) + ":short")));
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

        private static void AssertDistinctSlots(
            AmusePlatformFinishState state, Renderer renderer, Material first, Material second)
        {
            Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { first, second }));
            Assert.That(state.MergeGroups, Is.Empty);
            Assert.That(state.MergeUseRefusals.Select(record => record.Refusal), Is.EqualTo(new[]
            {
                MergeUseRefusal.MaterialValuesDiffer, MergeUseRefusal.MaterialValuesDiffer,
            }));
            Assert.That(state.AtlasPageCount, Is.Zero);
            Assert.That(state.MergeAddedBytes, Is.Zero);
            Assert.That(state.AmuseOwnedObjects.OfType<Shader>(), Is.Empty);
            Assert.That(state.AmuseOwnedObjects.OfType<Texture>(), Is.Empty);
            Assert.That(state.AmuseOwnedObjects.OfType<Material>(), Is.Empty);
        }

        [Test]
        public void DifferentLiveColorsKeepBothSlotsEvenWithHiddenFallback()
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
                AssertDistinctSlots(state, renderer, red, blue);
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));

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
        /// A stock atlas merge must preserve lit output under a real directional light.
        /// </summary>
        [Test]
        public void TwoLitSlotsWithDifferentTexturesRenderAsBeforeUnderADirectionalLight()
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
                FixtureProofScope.EnableAtlasing(root);
                var red = NewPatternLilToon("merge lit red", ImportTexture("lit red", Color.red, Color.red));
                var blue = NewPatternLilToon("merge lit blue", ImportTexture("lit blue", Color.blue, Color.blue));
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
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2));
                Assert.That(renderer.sharedMaterials.Single().shader, Is.SameAs(red.shader));
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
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

        [Test]
        public void TheStockAtlasMaterialRendersTheSameAfterTheBuildIsSavedAndReloaded()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                TempFolder + "/Saved");
            var root = NewMergeOnlyRoot("AMUSE merge saved", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                FixtureProofScope.EnableAtlasing(root);
                var red = NewPatternLilToon("merge saved red", ImportTexture("disk red", Color.red, Color.red));
                var blue = NewPatternLilToon("merge saved blue", ImportTexture("disk blue", Color.blue, Color.blue));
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
                var page = merged.GetTexture("_MainTex");
                Assert.That(state.AmuseOwnedObjects, Does.Contain(page));
                Assert.That(EditorUtility.IsPersistent(merged), Is.True,
                    "fixture precondition: NDMF saved the material");
                Assert.That(EditorUtility.IsPersistent(page), Is.True,
                    "fixture precondition: NDMF saved the page");

                // The positive control: a value Unity does not serialize.
                merged.SetVectorArray(
                    "_AmuseUnserializedProbe", new[] { Vector4.one });
                Resources.UnloadAsset(merged);
                Resources.UnloadAsset(page);
                var reloaded = renderer.sharedMaterials.Single();
                Assert.That(reloaded.shader, Is.SameAs(red.shader));
                Assert.That(reloaded.GetTexture("_MainTex"), Is.TypeOf<Texture2D>());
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
                var copy = Track(new Material(red) { name = "merge shared copy" });
                copy.SetFloat("_Main2ndTexAngle", 1f);
                var mergingMesh = Track(NewSplitQuadMesh());
                var keepingMesh = Track(NewQuadMesh());
                var merging = NewMeshRenderer(
                    root, "merging", mergingMesh, red, copy);
                var keeping = NewMeshRenderer(
                    root, "keeping", keepingMesh, red);
                merging.enabled = false;
                var keepingBefore = AtlasEndToEndTests.RenderQuad(keeping);
                merging.enabled = true;
                var redBefore = MaterialDigest(red);
                var copyBefore = MaterialDigest(copy);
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
                Assert.That(MaterialDigest(copy), Is.EqualTo(copyBefore));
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
        /// UV0.zw belongs to the mesh even when a proper subset of slots collapses.
        /// </summary>
        [Test]
        public void AMeshWithFourComponentUv0CollapsesOnlyLiveEqualSlots()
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
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                Assert.That(
                    state.MergeUseRefusals.Single().Refusal,
                    Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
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
        /// Stale Standard properties still matter to the VRChat fallback, even when
        /// the active lilToon shader and its live shadow values match.
        /// </summary>
        [Test]
        public void AStaleFallbackValueKeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge stale fallback");
            AmusePlatformFinishState state = null;
            try
            {
                var low = NewConvertedLilToon("stale low", 0.2f, 0.3f);
                var high = NewConvertedLilToon("stale high", 0.9f, 0.3f);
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
                AssertDistinctSlots(state, renderer, low, high);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_Glossiness"));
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

        // --- texture identity and explicit atlasing --------------------------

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

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        public void MergeAlonePreservesDistinctMainTexturesWithoutCreatingAssets(bool poiyomi, bool hiddenFallback)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            if (poiyomi) LightStockQuad();
            var root = NewMergeOnlyRoot("AMUSE merge only", extraMemoryMegabytes: 500);
            AmusePlatformFinishState state = null;
            try
            {
                Material Create(string name, Texture2D texture)
                {
                    var material = poiyomi
                        ? NewStockPoiyomi(PoiyomiSourceAttestation.TenZeroMainShaderGuid, texture)
                        : NewPatternLilToon(name, texture);
                    if (hiddenFallback) material.SetOverrideTag("VRCFallback", "Hidden");
                    return material;
                }

                var red = ImportTexture("red", Color.red, Color.red);
                var blue = ImportTexture("blue", Color.blue, Color.blue);
                var first = Create("red", red);
                var second = Create("blue", blue);
                var mesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", mesh, first, second);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(before.Any(p => p.r > p.b + 20), Is.True);
                Assert.That(before.Any(p => p.b > p.r + 20), Is.True);
                var sources = new[] { MeshDigest(mesh), MaterialDigest(first), MaterialDigest(second),
                    TextureDigest(red), TextureDigest(blue) };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.Zero);
                AssertDistinctSlots(state, renderer, first, second);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_MainTex"));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(
                    before, AtlasEndToEndTests.RenderQuad(renderer)), Is.LessThanOrEqualTo(1));
                Assert.That(new[] { MeshDigest(mesh), MaterialDigest(first), MaterialDigest(second),
                    TextureDigest(red), TextureDigest(blue) }, Is.EqualTo(sources));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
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
        /// AtlasPass owns the page; the merge consumes two equivalent stock
        /// materials without adding a second page or changing vertex channels.
        /// </summary>
        [Test]
        public void DifferentMainTexturesWithAtlasingEnabledShareOnePageAndRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge atlas", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                FixtureProofScope.EnableAtlasing(root);
                var redTexture = ImportTexture(
                    "merge atlas red", new Color32(220, 40, 40, 255), new Color32(40, 40, 220, 255));
                var greenTexture = ImportTexture(
                    "merge atlas green", new Color32(40, 200, 60, 255), new Color32(220, 200, 40, 255));
                var red = NewPatternLilToon("merge atlas red", redTexture);
                var green = NewPatternLilToon("merge atlas green", greenTexture);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, green);
                var before = AtlasEndToEndTests.RenderQuad(renderer);
                Assert.That(before.Any(p => p.r > p.g + 20), Is.True);
                Assert.That(before.Any(p => p.g > p.r + 20), Is.True);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(green),
                    TextureDigest(redTexture), TextureDigest(greenTexture),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.AtlasPageCount, Is.EqualTo(1));
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var merged = renderer.sharedMaterials[0];
                var page = merged.GetTexture("_MainTex");
                Assert.That(page, Is.Not.SameAs(redTexture));
                Assert.That(page, Is.Not.SameAs(greenTexture));
                Assert.That(state.AmuseOwnedObjects, Does.Contain(page));
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2));
                Assert.That(page, Is.TypeOf<Texture2D>());
                Assert.That(state.AmuseOwnedObjects.OfType<Texture>(), Is.EquivalentTo(new[] { page }));
                Assert.That(state.AmuseOwnedObjects.OfType<Shader>(), Is.Empty);
                Assert.That(merged.shader, Is.SameAs(red.shader));
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                Assert.That(state.MergeAddedBytes, Is.Zero);
                var built = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(built.subMeshCount, Is.EqualTo(1));
                Assert.That(built.GetIndexCount(0), Is.EqualTo(6));
                Assert.That(Uv0DimensionOf(built), Is.EqualTo(2));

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

        [Test]
        public void DifferentMatcapTexturesOfEqualShapeStaySeparateAndRenderAsBefore()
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
                AssertDistinctSlots(state, renderer, red, green);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_MatCapTex"));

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

        [Test]
        public void MatcapTexturesOfDifferentSizesKeepTheirOwnSlots()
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
                AssertDistinctSlots(state, renderer, red, green);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_MatCapTex"));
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

        [Test]
        public void TiledFallbackVisibleTexturesStaySeparate()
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
                AssertDistinctSlots(state, renderer, red, green);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_MainTex"));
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
        /// the fixture textures of the far view have. Every drawn pixel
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
        /// Verify the authored mip chain at near, far and stretched distances,
        /// including the sampler changes caused by forced anisotropic filtering.
        /// </summary>
        [TestCase(AnisotropicFiltering.Disable)]
        [TestCase(AnisotropicFiltering.ForceEnable)]
        public void HiddenFallbackMainTexturesStaySeparateAndRenderAsBeforeInAFarView(
            AnisotropicFiltering filtering)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            using var filteringPin = new AnisotropicFilteringPin(filtering);
            var root = NewMergeOnlyRoot("AMUSE merge far view", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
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
                AssertDistinctSlots(state, renderer, red, green);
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
                Assert.That(renderer.sharedMaterials[0].GetTexture("_MainTex"), Is.SameAs(redTexture));
                Assert.That(renderer.sharedMaterials[1].GetTexture("_MainTex"), Is.SameAs(greenTexture));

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

        [Test]
        public void DistinctMainTexturesWithDifferentTilingRenderAsBefore()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge distinct tiling", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                var redTexture = ImportTexture(
                    "merge distinct tiling red", new Color32(220, 40, 40, 250), new Color32(40, 40, 220, 250));
                var greenTexture = ImportTexture(
                    "merge distinct tiling green", new Color32(40, 200, 60, 250), new Color32(220, 200, 40, 250));
                var red = NewHiddenFallbackLilToon("merge distinct tiling red", Color.white);
                var green = NewHiddenFallbackLilToon("merge distinct tiling green", Color.white);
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
                AssertDistinctSlots(state, renderer, red, green);
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(
                        before, AtlasEndToEndTests.RenderQuad(renderer)),
                    Is.LessThanOrEqualTo(1),
                    "each half renders its own texture with its own tiling as before");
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
                AssertDistinctSlots(state, renderer, once, twice);
                Assert.That(renderer.sharedMaterials[0].GetTexture("_MainTex"), Is.SameAs(texture));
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

        [Test]
        public void SafeMergesEqualSlotsWithinEachColor()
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
                Assert.That(state.MergeGroups.Select(group => group.Mode), Is.EqualTo(new[]
                {
                    MergeGroupMode.WithinRenderer, MergeGroupMode.WithinRenderer,
                }));
                Assert.That(state.MergeGroups.Select(group => group.AddedBytes), Is.All.EqualTo(0L));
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

        [Test]
        public void StockMergeKeepsSkinningAndBlendShapesWithoutSplittingVertices()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge skinned bytes", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var red = NewHiddenFallbackLilToon(
                    "merge skinned red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var copy = Track(new Material(red) { name = "merge skinned copy" });
                copy.SetFloat("_Main2ndTexAngle", 1f);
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
                renderer.sharedMaterials = new[] { red, copy };
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(copy),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1),
                    "fixture precondition: the pair merges");
                var clone = renderer.sharedMesh;
                Assert.That(clone.vertexCount, Is.EqualTo(4));
                Assert.That(VertexBufferBytes(clone), Is.EqualTo(VertexBufferBytes(sourceMesh)));
                Assert.That(clone.boneWeights, Is.EqualTo(sourceMesh.boneWeights));
                Assert.That(clone.bindposes, Is.EqualTo(sourceMesh.bindposes));
                Assert.That(clone.blendShapeCount, Is.EqualTo(2));
                var deltas = new Vector3[clone.vertexCount];
                for (var shape = 0; shape < clone.blendShapeCount; shape++)
                {
                    clone.GetBlendShapeFrameVertices(shape, 0, deltas, null, null);
                    Assert.That(deltas, Is.EqualTo(delta));
                }
                Assert.That(state.MergeAddedBytes, Is.Zero);
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(copy) },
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
        /// A UV1 emission map stays bound, so the main textures belong to
        /// different single-source groups even with atlasing enabled.
        /// </summary>
        [Test]
        public void ADifferentEmissionMapReadThroughAnotherUvKeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge emission uv", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                FixtureProofScope.EnableAtlasing(root);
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
                var before = AtlasEndToEndTests.RenderQuad(renderer);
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
                Assert.That(state.AtlasUseRefusals.Select(r => r.Cause), Is.EqualTo(new[]
                {
                    AtlasUseRefusal.SingleSourceGroup, AtlasUseRefusal.SingleSourceGroup,
                }));
                var materials = renderer.sharedMaterials;
                Assert.That(materials, Is.EqualTo(new[] { red, green }));
                Assert.That(materials[0].GetTexture("_MainTex"), Is.SameAs(redTexture));
                Assert.That(materials[1].GetTexture("_MainTex"), Is.SameAs(greenTexture));
                Assert.That(materials[0].GetTexture("_EmissionMap"), Is.SameAs(redGlow));
                Assert.That(materials[1].GetTexture("_EmissionMap"), Is.SameAs(greenGlow));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.MergeUseRefusals.Select(record => record.Refusal), Is.EqualTo(new[]
                {
                    MergeUseRefusal.MaterialValuesDiffer, MergeUseRefusal.MaterialValuesDiffer,
                }));
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_EmissionMap"));
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(
                    before, AtlasEndToEndTests.RenderQuad(renderer)), Is.LessThanOrEqualTo(1));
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
        /// UV1. Atlasing must refuse rather than redirecting the emission map,
        /// and merging must not provide a second route to a page.
        /// </summary>
        [Test]
        public void AnEmissionMapOnAMissingUv1KeepsTheSlotsApart()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge missing uv1", extraMemoryMegabytes: 4);
            AmusePlatformFinishState state = null;
            try
            {
                FixtureProofScope.EnableAtlasing(root);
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
                Assert.That(state.AtlasAdmittedUseCount, Is.Zero);
                Assert.That(state.AtlasUseRefusals, Has.Count.EqualTo(2));
                AssertDistinctSlots(state, renderer, red, green);
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnreadableSourcesNeverTriggerAPartialWrite(bool atlasEnabled)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge unreadable", extraMemoryMegabytes: 4);
            var originalAcquire = AtlasPass.AcquireSource;
            AmusePlatformFinishState state = null;
            try
            {
                if (atlasEnabled) FixtureProofScope.EnableAtlasing(root);
                var firstTexture = ImportTexture("merge unreadable red", Color.red, Color.red);
                var secondTexture = ImportTexture("merge unreadable green", Color.green, Color.green);
                var first = NewPatternLilToon("merge unreadable red", firstTexture);
                var second = NewPatternLilToon("merge unreadable green", secondTexture);
                var sourceMesh = Track(NewLitSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, first, second);
                var digests = new[]
                {
                    MeshDigest(sourceMesh), MaterialDigest(first), MaterialDigest(second),
                    TextureDigest(firstTexture), TextureDigest(secondTexture),
                };
                var attemptedRead = false;
                AtlasPass.AcquireSource =
                    (Texture2D source, int count, out AtlasSourceImage image) =>
                    {
                        attemptedRead = true;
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
                Assert.That(attemptedRead, Is.EqualTo(atlasEnabled), "only the atlas pass may acquire these sources");
                if (atlasEnabled)
                {
                    Assert.That(state.AtlasUseRefusals.Select(record => record.Cause), Is.EqualTo(new[]
                    {
                        AtlasUseRefusal.SourceAcquisitionFailed, AtlasUseRefusal.SourceAcquisitionFailed,
                    }));
                }
                AssertDistinctSlots(state, renderer, first, second);
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
                Assert.That(state.MergedUseCount, Is.Zero);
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
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                var merged = renderer.sharedMaterials.Single();
                Assert.That(merged, Is.SameAs(fixture.First));
                Assert.That(merged.shader.FindPropertyIndex("_Color"), Is.GreaterThanOrEqualTo(0));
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
                Assert.That(bindings, Is.EquivalentTo(new[]
                {
                    "material._Color.r", "material._Color.g", "material._Color.b", "material._Color.a",
                }));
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
        /// and after it exits, with write defaults on and off.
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
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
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
        /// Two live-equal materials and an animator whose on state sets all tint channels.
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
            var first = NewHiddenFallbackLilToon("merge animated first", SharedColor);
            var second = NewHiddenFallbackLilToon("merge animated second", SharedColor);
            first.SetTexture("_MainTex", texture);
            second.SetTexture("_MainTex", texture);
            second.SetFloat("_Main2ndTexAngle", 1f);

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
                    Assert.That(group.AddedBytes, Is.Zero);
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
        /// right. They differ only in a live color.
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
        /// Even under Standard d4rk settings live color differences must survive.
        /// Check each renderer before any downstream merge can hide a bad write.
        /// </summary>
        [Test]
        public void UnequalColorsRemainSeparateBeforeD4rkRuns()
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
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.None));
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.D4rkDependentUseCount, Is.Zero);
                Assert.That(pair.A.sharedMaterial, Is.SameAs(pair.Red));
                Assert.That(pair.B.sharedMaterial, Is.SameAs(pair.Blue));
                Assert.That(pair.A.sharedMesh, Is.SameAs(pair.MeshA));
                Assert.That(pair.B.sharedMesh, Is.SameAs(pair.MeshB));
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
                pair.Blue.SetColor("_Color", PairRed);
                pair.RecordSources();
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

        [TestCase(1)]
        [TestCase(2)]
        public void D4rkNaNimationLeavesWithinRendererStockMergeAvailable(int naNimation)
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
                var copy = NewHiddenFallbackLilToon("nanimation copy", PairRed);
                var sourceMesh = Track(NewSplitQuadMesh());
                var renderer = NewMeshRenderer(root, "body", sourceMesh, red, copy);
                var digests = new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(copy) };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.UsesIdChannel));
                Assert.That(state.MergeGroups.Single().Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
                Assert.That(renderer.sharedMaterials.Single(), Is.SameAs(red));
                Assert.That(Uv0DimensionOf(renderer.GetComponent<MeshFilter>().sharedMesh), Is.EqualTo(2));
                Assert.That(
                    new[] { MeshDigest(sourceMesh), MaterialDigest(red), MaterialDigest(copy) },
                    Is.EqualTo(digests));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AMergePreservesBothRenderersUvLayoutsForD4rk()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge layout", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                D4rkTestFixture.AddStandard(root);
                var red = NewHiddenFallbackLilToon("layout red", PairRed);
                var copy = NewHiddenFallbackLilToon("layout copy", PairRed);
                var unlit = Track(new Material(Shader.Find("Unlit/Color")) { name = "layout unlit" });
                unlit.SetColor("_Color", new Color(0.2f, 0.8f, 0.3f, 1f));
                var meshA = Track(Skinned(InHalf(NewSplitQuadMesh(), right: false)));
                var meshB = Track(Skinned(InHalf(NewQuadMesh(), right: true)));
                var a = NewSkinned(root, "A", meshA, red, copy);
                var b = NewSkinned(root, "B", meshB, unlit);
                var beforeA = RenderAlone(a);
                var beforeB = RenderAlone(b);
                var sourceUvB = Uv0Of(meshB);
                var digests = new[]
                {
                    MeshDigest(meshA), MeshDigest(meshB),
                    MaterialDigest(red), MaterialDigest(copy), MaterialDigest(unlit),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.D4rkSharingLimit, Is.EqualTo(D4rkSharingLimit.None));
                var group = state.MergeGroups.Single();
                Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
                Assert.That(group.AddedBytes, Is.Zero);
                Assert.That(a.sharedMaterials, Has.Length.EqualTo(1));
                Assert.That(b.sharedMaterials, Is.EqualTo(new[] { unlit }));

                Assert.That(Uv0DimensionOf(a.sharedMesh), Is.EqualTo(2));
                Assert.That(b.sharedMesh, Is.SameAs(meshB));
                Assert.That(Uv0DimensionOf(b.sharedMesh), Is.EqualTo(2));
                Assert.That(Uv0Of(b.sharedMesh), Is.EqualTo(sourceUvB));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeA, RenderAlone(a)),
                    Is.LessThanOrEqualTo(1));
                Assert.That(
                    AtlasEndToEndTests.LargestChannelDifference(beforeB, RenderAlone(b)),
                    Is.LessThanOrEqualTo(1),
                    "renderer B remains visually unchanged");
                Assert.That(
                    new[]
                    {
                        MeshDigest(meshA), MeshDigest(meshB),
                        MaterialDigest(red), MaterialDigest(copy), MaterialDigest(unlit),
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
        /// Identical animation curves do not erase different defaults in the
        /// animator-off view or before the first write.
        /// </summary>
        [Test]
        public void AnAnimatedColorWithDifferentDefaultsKeepsBothMaterialsAndOriginalBindings()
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
                Assert.That(state.MergeGroups, Is.Empty);
                Assert.That(state.D4rkDependentUseCount, Is.Zero);
                Assert.That(renderers[0].sharedMaterial, Is.SameAs(fixture.A));
                Assert.That(renderers[1].sharedMaterial, Is.SameAs(fixture.B));

                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).ToList();
                Assert.That(committed, Has.No.Member(fixture.ColorClip),
                    "fixture precondition: the build animates a copy of the source clip");
                var bindings = committed
                    .SelectMany(clip => AnimationUtility.GetCurveBindings(clip))
                    .Select(binding => binding.path + "/" + binding.propertyName)
                    .ToList();
                Assert.That(bindings, Is.EquivalentTo(new[]
                {
                    "A/material._Color.r", "A/material._Color.g", "A/material._Color.b", "A/material._Color.a",
                    "B/material._Color.r", "B/material._Color.g", "B/material._Color.b", "B/material._Color.a",
                }));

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
        /// The same stock group can reduce each renderer's slots before d4rk
        /// runs. Until then each half must render independently.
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
                    NewLilToon("shared slots A0", PairRed, 0f),
                    NewLilToon("shared slots A1", PairRed, 0.1f),
                    NewLilToon("shared slots B0", PairRed, 0.2f),
                    NewLilToon("shared slots B1", PairRed, 0.3f),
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
                Assert.That(group.AddedBytes, Is.Zero);
                Assert.That(state.MergedUseCount, Is.EqualTo(4));
                Assert.That(a.sharedMaterials, Has.Length.EqualTo(1));
                Assert.That(b.sharedMaterials, Is.EqualTo(a.sharedMaterials));
                Assert.That(a.sharedMaterial, Is.SameAs(materials[0]));
                Assert.That(Uv0DimensionOf(a.sharedMesh), Is.EqualTo(2));
                Assert.That(Uv0DimensionOf(b.sharedMesh), Is.EqualTo(2));
                Assert.That(a.sharedMesh.GetIndexCount(0), Is.EqualTo(6));
                Assert.That(b.sharedMesh.GetIndexCount(0), Is.EqualTo(6));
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
        /// A = [P, Q], B = [P', Q']. Q' may move with Q only if P' moves with P.
        /// Changing P' to an incompatible tint must preserve the order of both pairs.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ASharedGroupWhoseOrderReliesOnARefusedGroupRefusesWithIt(bool compatibleFirstPair)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge shared dependency", extraMemoryMegabytes: 1);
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
                var other = NewHiddenFallbackLilToon("dependency other", compatibleFirstPair ? PairRed : PairBlue);
                var q = NewLilToon("dependency q", PairGreen, 0f);
                var qPrime = NewLilToon("dependency q prime", PairGreen, 1f);
                q.SetFloat("_Cull", 0f);
                qPrime.SetFloat("_Cull", 0f);
                var meshA = Track(Skinned(InHalf(NewSplitQuadMesh(), right: false)));
                var meshB = Track(Skinned(InHalf(NewSplitQuadMesh(), right: true)));
                var a = NewSkinned(root, "A", meshA, red, q);
                var b = NewSkinned(root, "B", meshB, other, qPrime);
                var digests = new[]
                {
                    MeshDigest(meshA), MeshDigest(meshB), MaterialDigest(red),
                    MaterialDigest(other), MaterialDigest(q), MaterialDigest(qPrime),
                };

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                if (compatibleFirstPair)
                {
                    Assert.That(state.MergeGroups.Select(group => group.Mode), Is.EquivalentTo(new[]
                    {
                        MergeGroupMode.SharedForD4rk, MergeGroupMode.SharedForD4rk,
                    }));
                    Assert.That(a.sharedMaterials, Is.EqualTo(new[] { red, q }));
                    Assert.That(b.sharedMaterials, Is.EqualTo(a.sharedMaterials));
                }
                else
                {
                    Assert.That(state.MergeGroups, Is.Empty);
                    Assert.That(state.MergeUseRefusals.Single(record => record.Renderer == b && record.SlotIndex == 1)
                        .Refusal, Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
                    Assert.That(
                        state.MergeUseRefusals.First(record => record.Renderer == b && record.SlotIndex == 1).Detail,
                        Does.Contain("renderer 'A'").And.Contain("slot 1 of that renderer")
                            .And.Contain("Submesh 0 of this renderer"));
                    Assert.That(a.sharedMaterials, Is.EqualTo(new[] { red, q }));
                    Assert.That(b.sharedMaterials, Is.EqualTo(new[] { other, qPrime }),
                        "Q' keeps its own material and its place after P' on B");
                    Assert.That(a.sharedMesh, Is.SameAs(meshA));
                    Assert.That(b.sharedMesh, Is.SameAs(meshB));
                }

                Assert.That(
                    new[]
                    {
                        MeshDigest(meshA), MeshDigest(meshB), MaterialDigest(red),
                        MaterialDigest(other), MaterialDigest(q), MaterialDigest(qPrime),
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
                // Identical projected triangles give an exact depth tie on
                // both hardware and software rasterizers. Extend the bounds
                // outward so Unity's coarse front-to-back sort distinguishes
                // the two centers from either camera position.
                var size = new Vector3(3f, 1f, 0f);
                left.localBounds = new Bounds(new Vector3(-0.5f, 0.5f, 0f), size);
                right.localBounds = new Bounds(new Vector3(1.5f, 0.5f, 0f), size);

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

        [TestCase(false)]
        [TestCase(true)]
        public void IncompatibleSwapTuplesKeepBothSlotsAndRenderAsAuthored(bool equalDefaults)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot("AMUSE merge swap tuples", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var red = NewHiddenFallbackLilToon("tuple red", new Color(0.9f, 0.1f, 0.1f, 1f));
                var blue = NewHiddenFallbackLilToon("tuple second", equalDefaults ? PairRed : PairBlue);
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
                AssertDistinctSlots(state, renderer, red, blue);
                Assert.That(state.MergeUseRefusals[0].Detail, Does.Contain("_Color"));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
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
                        Is.EquivalentTo(new[] { "body/m_Materials.Array.data[0]", "body/m_Materials.Array.data[1]" }),
                        "both original slot curves must survive");
                }

                var expected = new[]
                {
                    new[] { darkRed, darkBlue }, new[] { red, blue },
                    new[] { green, yellow }, new[] { green, yellow },
                };
                for (var sample = 0; sample < samples.Length; sample++)
                {
                    committed[samples[sample].Clip].SampleAnimation(root, samples[sample].Time);
                    Assert.That(renderer.sharedMaterials, Is.EqualTo(expected[sample]));
                    Assert.That(
                        AtlasEndToEndTests.LargestChannelDifference(
                            before[sample], AtlasEndToEndTests.RenderQuad(renderer)),
                        Is.LessThanOrEqualTo(1),
                        "sample " + sample + " renders as before");
                    renderer.sharedMaterials = new[] { red, blue };
                }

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
        public void ACanonicalSwapGroupDrawsOneSourceMaterialPerTupleAndChangesNoSource(
            [Values(false, true)] bool poiyomi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            if (poiyomi) LightStockQuad();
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
                Material Twin(string name, Texture2D texture) => poiyomi
                    ? NewStockPoiyomi(PoiyomiSourceAttestation.TenZeroMainShaderGuid, texture)
                    : NewPatternLilToon(name, texture);
                var red = Twin("canonical red", redTexture);
                var redTwin = Twin("canonical red twin", redTexture);
                var green = Twin("canonical green", greenTexture);
                var greenTwin = Twin("canonical green twin", greenTexture);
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
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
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

        [TestCase(null)]
        [TestCase("ToonCutout")]
        public void AStockCutoutGroupKeepsTheFallbackOfItsSource(string tag)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeOnlyRoot(
                "AMUSE merge fallback name", extraMemoryMegabytes: 1);
            AmusePlatformFinishState state = null;
            try
            {
                var first = NewShadowLilToon("fallback first", 0f, tag);
                var second = NewShadowLilToon("fallback second", 1f, tag);
                var renderer = NewMeshRenderer(
                    root, "body", Track(NewSplitQuadMesh()), first, second);
                var firstBefore = MaterialDigest(first);
                var secondBefore = MaterialDigest(second);

                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeUseRefusals, Is.Empty);
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
                var merged = renderer.sharedMaterials.Single();
                Assert.That(
                    merged.GetTag("VRCFallback", false, string.Empty),
                    Is.EqualTo(tag ?? string.Empty),
                    "the stock material keeps the tag of its source");
                Assert.That(merged, Is.SameAs(first));
                Assert.That(merged.shader, Is.SameAs(first.shader));
                Assert.That(MaterialDigest(first), Is.EqualTo(firstBefore));
                Assert.That(MaterialDigest(second), Is.EqualTo(secondBefore));
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private Material NewShadowLilToon(
            string name, float deadAngle, string fallbackTag)
        {
            var material = NewLilToon(
                name,
                new Color(0.7f, 0.6f, 0.5f, 1f),
                deadAngle,
                LilToonSourceAttestation.CutoutShaderGuid);
            material.SetFloat("_UseShadow", 1f);
            material.SetFloat("_ShadowStrength", 0.3f);
            if (fallbackTag != null)
            {
                material.SetOverrideTag("VRCFallback", fallbackTag);
            }

            return material;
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
                    // Two solid checker cells make a reversed draw order visible while
                    // the materials themselves are live-equal.
                    new Vector2(0.125f, 0.125f), new Vector2(0.125f, 0.125f),
                    new Vector2(0.125f, 0.125f), new Vector2(0.125f, 0.125f),
                    new Vector2(0.375f, 0.125f), new Vector2(0.375f, 0.125f),
                    new Vector2(0.375f, 0.125f), new Vector2(0.375f, 0.125f),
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
        /// sampling different cells. The default queue 3000 keeps
        /// the submeshes of one renderer in submesh order. In lilToon's
        /// default queue of 2460 Unity can draw them out of that order,
        /// so the order before a merge is unknown (Falsifier 34).
        /// </summary>
        private (Material Red, Material Blue) NewBlendedPair(
            string shaderGuid, int queue = 3000)
        {
            var checker = ImportTexture("overlap", PairRed, PairBlue);
            var tint = new Color(1f, 1f, 1f, 0.5f);
            var red = NewHiddenFallbackLilToon("blended red", tint, shaderGuid);
            var blue = NewHiddenFallbackLilToon("blended blue", tint, shaderGuid);
            red.SetTexture("_MainTex", checker);
            blue.SetTexture("_MainTex", checker);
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
                Assert.That(state.MergeGroups.Single().AddedBytes, Is.Zero);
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
