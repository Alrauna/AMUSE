using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public abstract class SurfaceFixture
    {
        private const string Folder = "Assets/AmuseTests_SurfaceMerge";
        private protected readonly TestTransientScope scope = new TestTransientScope(Folder);
        protected GameObject root;
        protected AmuseAvatarOptimizer settings;
        protected MeshRenderer renderer;
        private bool asyncCompilation;
        protected Mesh mesh;
        protected Material[] originals;
        private Func<BuildTarget> target;
        private Dictionary<string, bool?> prefs;
        private readonly HashSet<Object> owned = new HashSet<Object>();

        [SetUp]
        public void SetUp()
        {
            target = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = () => BuildTarget.StandaloneWindows64;
            asyncCompilation = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            prefs = D4rkTestFixture.SaveAndClearPrefs();
            scope.EnsureTempFolder();
            root = new GameObject("Surface");
            settings = root.AddComponent<AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Consent("\"_alphaSeparatorEnabled\":false,\"_materialMergingEnabled\":true,\"_extraMemoryMegabytes\":64," +
                "\"_allowDrawOrderChange\":true,\"_atlasingEnabled\":true,\"_protectedMipLevelCount\":2," +
                "\"_bakeNativeTextures\":true,\"_normalizationQuality\":2,\"_baseFallbackRgbSteps\":8");
            var child = new GameObject("body");
            child.transform.SetParent(root.transform, false);
            mesh = scope.Track(new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.right + Vector3.up },
                uv = new[] { new Vector2(.25f,.25f), new Vector2(.25f,.75f), new Vector2(.75f,.25f), new Vector2(.75f,.75f) },
                subMeshCount = 2
            });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 1, 3, 2 }, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = child.AddComponent<MeshRenderer>();
        }

        [TearDown]
        public void TearDown()
        {
            ShaderUtil.allowAsyncCompilation = asyncCompilation;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = target;
            D4rkTestFixture.RestorePrefs(prefs);
            Object.DestroyImmediate(root);
            foreach (var item in owned)
                if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            owned.Clear();
            scope.TearDown();
            if (AssetDatabase.IsValidFolder(Folder)) AssetDatabase.DeleteAsset(Folder);
        }

        protected void Consent(string fields) => JsonUtility.FromJsonOverwrite("{" + fields + "}", settings);

        protected Texture2D Image(string name, int width = 256, int height = 256, bool linear = false)
        {
            var pixels = new Color32[width * height];
            bool secondary = name.StartsWith("light") || name.StartsWith("mask");
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = secondary ? ((i % width / 32 + i / width / 32 + (name.EndsWith("1") ? 1 : 0)) % 2 == 0 ?
                    new Color32(40, 200, 55, 255) : new Color32(232, 73, 186, 255)) :
                    (i % width / 32 + i / width / 32) % 2 == 0 ?
                    new Color32(210, 200, 190, 183) : new Color32(180, 195, 201, 214);
            return TestTextureImport.WritePng(Folder + "/" + name + ".png", width, height, pixels, importer =>
            {
                importer.mipmapEnabled = true;
                importer.isReadable = true;
                importer.sRGBTexture = !linear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 0;
            });
        }

        protected void Pair(bool poi, bool sameSource = false)
        {
            var guid = poi ? PoiyomiSourceAttestation.TenZeroMainShaderGuid : LilToonSourceAttestation.SupportedShaderGuid;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(shader, Is.Not.Null);
            originals = new[] { scope.Track(new Material(shader)), scope.Track(new Material(shader)) };
            for (int i = 0; i < 2; i++)
            {
                var m = originals[i];
                m.SetOverrideTag("VRCFallback", "Standard");
                m.SetTexture("_MainTex", i == 1 && sameSource ? originals[0].GetTexture("_MainTex") : Image("base" + i));
                m.SetColor("_Color", i == 0 ? new Color(1,.5f,.5f,1) : new Color(.5f,1,.5f,1));
                if (poi) m.SetFloat("_AlphaForceOpaque", 1);
            }
            renderer.sharedMaterials = originals;
        }

        protected void Lighting(bool poi, int routes, bool compatible = false)
        {
            for (int i = 0; i < 2; ++i)
            {
                var m = originals[i];
                if ((routes & 1) != 0)
                {
                    if (poi)
                    {
                        m.SetFloat("_ShadingEnabled", 1);
                        m.SetFloat("_LightingMode", 1);
                        m.DisableKeyword("_LIGHTINGMODE_FLAT");
                        m.EnableKeyword("VIGNETTE_MASKED");
                        m.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
                    }
                    else m.SetFloat("_UseShadow", 1);
                    m.SetFloat("_ShadowMaskType", 0);
                    m.SetFloat("_ShadowStrength", 1);
                    m.SetTexture("_ShadowStrengthMask", Image("mask" + i, 256, i == 0 || compatible ? 256 : 128, true));
                }
                if ((routes & 2) != 0)
                {
                    m.SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
                    if (poi) m.EnableKeyword("POI_BACKLIGHT");
                    m.SetTexture("_BacklightColorTex", Image("light" + i));
                    if (i == 1 && !compatible)
                    {
                        m.SetTextureScale("_BacklightColorTex", new Vector2(2, 1));
                        m.SetTextureOffset("_BacklightColorTex", new Vector2(.25f, 0));
                    }
                }
            }
        }

        protected void SettingsGroup(bool poi, int count = 2, bool pages = false, int quality = 2)
        {
            Pair(poi, !pages);
            Lighting(poi, 1);
            Consent("\"_generateMergeShaders\":true,\"_mapShaderSettings\":true,\"_allowNativeShaderWork\":true," +
                "\"_bakeNativeTextures\":false,\"_baseFallbackRgbSteps\":0,\"_parameterMemoryMegabytes\":1," +
                "\"_normalizationQuality\":" + quality + ",\"_atlasingEnabled\":" + (pages ? "true" : "false"));
            Array.Resize(ref originals, count);
            mesh.subMeshCount = count;
            for (int i = 0; i < count; i++)
            {
                if (i >= 2)
                {
                    originals[i] = scope.Track(new Material(originals[0]));
                    if (pages) originals[i].SetTexture("_MainTex", Image("base" + i));
                    mesh.SetTriangles(new[] { 0, 1, 2 }, i);
                }
                originals[i].SetColor("_Color", Color.white);
                originals[i].SetTexture("_ShadowStrengthMask", null);
                originals[i].SetFloat("_ShadowStrength", .1f + .8f * i / (count - 1));
            }
            renderer.sharedMaterials = originals;
        }

        protected Renderer[] SeparateParts(bool skinned)
        {
            Object.DestroyImmediate(renderer.gameObject);
            mesh.subMeshCount = 1;
            mesh.SetTriangles(new[] { 0, 1, 2, 1, 3, 2 }, 0);
            if (skinned)
            {
                mesh.bindposes = new[] { Matrix4x4.identity };
                mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 4).ToArray();
            }
            var parts = new Renderer[originals.Length];
            for (int i = 0; i < parts.Length; ++i)
            {
                var child = new GameObject("part" + i);
                child.transform.SetParent(root.transform);
                var copy = scope.Track(Object.Instantiate(mesh));
                if (skinned)
                {
                    var skin = child.AddComponent<SkinnedMeshRenderer>();
                    skin.bones = new[] { root.transform };
                    skin.sharedMesh = copy;
                    parts[i] = skin;
                }
                else
                {
                    child.AddComponent<MeshFilter>().sharedMesh = copy;
                    parts[i] = child.AddComponent<MeshRenderer>();
                }
                parts[i].sharedMaterial = originals[i];
            }
            return parts;
        }

        private protected AtlasAnalysisResult MappedOffers(bool pages, bool isolate = false)
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            var policies = new ArtistPolicyCapture().Capture(root, graph);
            if (isolate) policies = new Alrauna.Amuse.Editor.Core.MaterialPolicies(default,
                originals.Select((_, i) => new Alrauna.Amuse.Editor.Core.MaterialPolicy(0, 2, isolated: i + 1)).ToList());
            var observation = new SurfaceObservation(root, graph, bindings, policies, AmuseBuildPath.NonPlayNdmfBuild);
            var plans = new List<AtlasGroupPlan>();
            var uses = new List<CapturedAtlasUse>();
            var admitted = new List<AtlasUseOutcome>();
            var offers = ParameterOffers.Append(observation, pages, settings.MaximumAtlasPageSize,
                settings.ProtectedMipLevelCount, plans, uses, admitted, out var refusals);
            observation.FinalizeOffers(plans.Count);
            return new AtlasAnalysisResult(Array.Empty<AtlasUseOutcome>(), admitted, uses, plans,
                new AtlasBudgetVerdict[plans.Count], Array.Empty<AtlasUseRefusalRecord>(), policies,
                recipes: observation.Recipes, parameters: new ParameterSelection(offers, observation.Slots, refusals: refusals));
        }

        private protected AtlasAnalysisResult Analyze()
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            return AtlasAnalysis.Analyze(root, CommittedControllerGraph.Enumerate(root, bindings), bindings,
                settings.MaximumAtlasPageSize, settings.ProtectedMipLevelCount, AtlasBudgetLimits.Production);
        }

        private protected AmusePlatformFinishState Build()
        {
            BuildContext context = null;
            var reports = ErrorReport.CaptureErrors(() =>
                context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance));
            var state = context.GetState<AmusePlatformFinishState>();
            owned.UnionWith(state.AmuseOwnedObjects);
            Assert.That(context.Successful, Is.True, string.Join("\n", reports.Select(r => r.TheError.ToMessage())));
            return state;
        }

                protected void CompareViews(Material[] reference, Mesh after, Material[] materials, bool negative, bool swapped = false,
            UnityEngine.Rendering.CommandBuffer sentinel = null)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var previous = root.scene;
            var target = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32);
            var read = scope.Track(new Texture2D(128, 128, TextureFormat.RGBA32, false));
            try
            {
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                var camera = InScene<Camera>();
                camera.enabled = false;
                camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.clear;
                camera.allowHDR = camera.allowMSAA = false;
                camera.orthographic = true;
                camera.renderingPath = RenderingPath.Forward;
                camera.targetTexture = target;
                if (sentinel != null) camera.AddCommandBuffer(UnityEngine.Rendering.CameraEvent.AfterEverything, sentinel);
                var key = InScene<Light>();
                key.type = LightType.Directional;
                key.intensity = .8f;
                var fill = InScene<Light>();
                fill.type = LightType.Point;
                fill.renderMode = LightRenderMode.ForcePixel;
                fill.transform.position = new Vector3(.25f, .25f, -1);
                fill.range = 2;
                fill.intensity = .35f;
                renderer.sharedMaterials = reference;
                var expected = Sweep();
                renderer.GetComponent<MeshFilter>().sharedMesh = after;
                renderer.sharedMaterials = materials;
                var actual = Sweep();
                if (swapped)
                {
                    Assert.That(Enumerable.Range(0, actual.Length).Max(i =>
                        AtlasEndToEndTests.LargestChannelDifference(expected[i], actual[i])), Is.GreaterThan(3));
                    return;
                }
                for (int i = 0; i < expected.Length; ++i)
                {
                    Assert.That(expected[i].Count(c => c.a > 0), Is.GreaterThan(2000));
                    if (sentinel != null)
                    {
                        Assert.That(expected[i].Count(c => c.g == 255 && c.r == 0 && c.b == 0), Is.GreaterThan(4000));
                        Assert.That(expected[i].Count(c => c.b == 255 && c.r == 0 && c.g == 0), Is.Zero);
                    }
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected[i], actual[i]),
                        Is.LessThanOrEqualTo(1), "view " + i);
                }
                if (negative)
                {
                    var table = materials[0].GetTexture(ParameterProgram.Table);
                    materials[0].SetTexture(ParameterProgram.Table, Texture2D.blackTexture);
                    var wrong = Sweep();
                    materials[0].SetTexture(ParameterProgram.Table, table);
                    Assert.That(Enumerable.Range(0, wrong.Length).Max(i =>
                        AtlasEndToEndTests.LargestChannelDifference(expected[i], wrong[i])), Is.GreaterThan(3));
                }
                T InScene<T>() where T : Component
                {
                    var go = new GameObject("View");
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                    return go.AddComponent<T>();
                }

                Color32[][] Sweep() => new[] { Frame(.5f, 0, 25, false), Frame(.55f, 20, 110, false),
                    Frame(.7f, 0, 150, false), Frame(.62f, -24, 68, true) };

                Color32[] Frame(float size, float yaw, float angle, bool point)
                {
                    key.transform.rotation = Quaternion.Euler(0, angle, 0);
                    fill.enabled = point;
                    camera.orthographicSize = size;
                    camera.transform.rotation = Quaternion.Euler(0, yaw, 0);
                    camera.transform.position = new Vector3(.5f, .5f, 0) - 3 * camera.transform.forward;
                    var current = RenderTexture.active;
                    try
                    {
                        camera.Render();
                        RenderTexture.active = target;
                        read.ReadPixels(new Rect(0, 0, 128, 128), 0, 0, false);
                        return read.GetPixels32();
                    }
                    finally { RenderTexture.active = current; }
                }
            }
            finally
            {
                renderer.sharedMaterials = originals;
                renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, previous);
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
                target.Release();
                Object.DestroyImmediate(target);
            }
        }
    }
}
