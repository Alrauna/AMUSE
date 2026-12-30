using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class NativeQualificationTests
    {
        private readonly HashSet<Object> owned = new HashSet<Object>();
        private Scene scene;
        private GameObject root;
        private Camera camera;
        private Light key;
        private Texture2D pixels;
        private MeshRenderer renderer;
        private System.Func<BuildTarget> previousTarget;

        private T Own<T>(T item) where T : Object
        {
            owned.Add(item);
            return item;
        }

        [SetUp]
        public void SetUp()
        {
            previousTarget = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = () => BuildTarget.StandaloneWindows64;
            scene = EditorSceneManager.NewPreviewScene();
            root = new GameObject("Qualification");
            SceneManager.MoveGameObjectToScene(root, scene);
            var settings = root.AddComponent<AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            JsonUtility.FromJsonOverwrite("{\"_alphaSeparatorEnabled\":false,\"_materialMergingEnabled\":true," +
                "\"_extraMemoryMegabytes\":1,\"_foldStaticLayers\":true,\"_packNativeChannels\":true}", settings);
            var child = new GameObject("Surface");
            child.transform.SetParent(root.transform, false);
            var mesh = Own(new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, new Vector3(1, 1, 0) },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.one },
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
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = previousTarget;
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var item in owned)
                if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            owned.Clear();
        }

        // Each mip is authored independently. Rebuilding it from level zero destroys the pattern.
        private Texture2D Pattern(bool layers, bool first, byte unused)
        {
            var texture = Own(new Texture2D(64, 64, TextureFormat.RGBA32, true, true)
            {
                filterMode = layers ? FilterMode.Point : FilterMode.Trilinear,
                anisoLevel = 0
            });
            for (int mip = 0; mip < texture.mipmapCount; mip++)
            {
                int side = texture.width >> mip;
                var pixels = new Color32[side * side];
                for (int i = 0; i < pixels.Length; i++)
                {
                    bool stripe = ((i % side * 4 / side + i / side * 2 / side + mip) & 1) == 0;
                    if (layers)
                    {
                        if (stripe == first) pixels[i] = first
                            ? new Color32(225, 24, 5, 216) : new Color32(4, 45, 238, 192);
                    }
                    else pixels[i] = first ? new Color32(stripe ? (byte)33 : (byte)222, unused, 18, 101)
                        : new Color32(unused, stripe ? (byte)82 : (byte)173, 18, 101);
                }
                texture.SetPixels32(pixels, mip);
            }
            texture.Apply(false);
            return texture;
        }

        private Material Slot(Shader shader, bool layers, byte slot)
        {
            var m = Own(new Material(shader));
            if (layers)
            {
                m.SetOverrideTag("VRCFallback", "toonstandard");
                m.SetFloat("_UseMain2ndTex", 1);
                m.SetFloat("_UseMain3rdTex", 1);
                m.SetTexture("_Main2ndTex", Pattern(true, true, slot));
                m.SetTexture("_Main3rdTex", Pattern(true, false, slot));
            }
            else
            {
                m.SetFloat("_ShadowMaskType", 0);
                foreach (var keyword in m.shaderKeywords)
                    if (keyword.StartsWith("_LIGHTINGMODE_", System.StringComparison.Ordinal)) m.DisableKeyword(keyword);
                m.SetFloat("_LightingMode", 1);
                m.SetFloat("_ShadingEnabled", 1);
                m.EnableKeyword("VIGNETTE_MASKED");
                m.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
                m.SetFloat("_Matcap2Enable", 1);
                m.SetColor("_Matcap2Color", Color.red);
                // Leave headroom for the additive red Matcap on both Editor versions.
                m.SetColor("_Color", Color.gray);
                m.SetFloat("_Matcap2Mixed", 1);
                m.EnableKeyword("COLOR_GRADING_HDR_3D");
                m.SetFloat("_Matcap2MaskChannel", 1);
                m.SetTexture("_ShadowStrengthMask", Pattern(false, true, slot));
                m.SetTexture("_Matcap2Mask", Pattern(false, false, slot));
            }
            return m;
        }

        private void SetUpView()
        {
            var lightObject = new GameObject("Key");
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            key = lightObject.AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.Euler(30, 20, 0);
            var view = new GameObject("View");
            SceneManager.MoveGameObjectToScene(view, scene);
            camera = view.AddComponent<Camera>();
            camera.enabled = false;
            camera.scene = scene;
            camera.fieldOfView = 2 * Mathf.Atan(.5f) * Mathf.Rad2Deg;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.allowMSAA = camera.allowHDR = false;
            camera.renderingPath = RenderingPath.Forward;
            camera.targetTexture = Own(new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32));
            pixels = Own(new Texture2D(128, 128, TextureFormat.RGBA32, false));
        }

        private Color32[] Frame(float distance, float yaw = 0, bool cool = false, bool mirror = false)
        {
            key.color = cool ? new Color(.5f, .8f, 1f) : new Color(1f, .8f, .5f);
            camera.transform.rotation = Quaternion.Euler(0, yaw, 0);
            camera.transform.position = new Vector3(.5f, .5f, 0) - distance * camera.transform.forward;
            camera.cameraType = mirror ? CameraType.Reflection : CameraType.Game;
            camera.ResetWorldToCameraMatrix();
            if (mirror)
                camera.worldToCameraMatrix *= Matrix4x4.TRS(Vector3.right, Quaternion.identity, new Vector3(-1, 1, 1));
            bool inverted = GL.invertCulling;
            var previous = RenderTexture.active;
            try
            {
                GL.invertCulling = inverted ^ mirror;
                camera.Render();
                RenderTexture.active = camera.targetTexture;
                pixels.ReadPixels(new Rect(0, 0, 128, 128), 0, 0, false);
                return pixels.GetPixels32();
            }
            finally
            {
                RenderTexture.active = previous;
                GL.invertCulling = inverted;
            }
        }

        private Color32[][] Sweep() => new[]
        {
            Frame(1.3f), Frame(1.3f, cool: true), Frame(1.7f, -35), Frame(1.7f, 35, true),
            Frame(1.7f, 35, true, true), Frame(2.6f), Frame(3.2f), Frame(6.4f)
        };

        [Test]
        public void NativeCopyKeepsTheSourceEnabledKeywordSet()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(PoiyomiSourceAttestation.CanonicalShaderGuid));
            var sources = new[] { Slot(shader, false, 0), Slot(shader, false, 1) };
            foreach (var source in sources)
            {
                source.SetFloat("_EnableUDIMDiscardOptions", 1f);
                source.DisableKeyword("POI_UDIMDISCARD");
            }
            var expected = sources[0].shaderKeywords;
            renderer.sharedMaterials = sources;
            var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
            owned.UnionWith(context.GetState<AmusePlatformFinishState>().AmuseOwnedObjects);
            Assert.That(context.Successful, Is.True);
            var result = renderer.sharedMaterials.Single();
            Assert.That(owned, Does.Contain(result));
            Assert.That(result.GetTexture("_ShadowStrengthMask"), Is.SameAs(result.GetTexture("_Matcap2Mask")));
            Assert.That(result.shaderKeywords, Is.EquivalentTo(expected));
            Assert.That(result.IsKeywordEnabled("POI_UDIMDISCARD"), Is.False);
            foreach (var source in sources) Assert.That(source.shaderKeywords, Is.EquivalentTo(expected));
        }
        // --- Falsifier 1: matching empty renders or identical level zero hide a damaged mip chain. ---
        [TestCase(LilToonSourceAttestation.SupportedShaderGuid)]
        [TestCase(PoiyomiSourceAttestation.CanonicalShaderGuid)]
        [TestCase(PoiyomiSourceAttestation.TenZeroMainShaderGuid)]
        public void StockOutputPreservesBothControlsAndAlphaThroughMinification(string guid)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(shader, Is.Not.Null);
            bool layers = guid == LilToonSourceAttestation.SupportedShaderGuid;
            var sources = new[] { Slot(shader, layers, 0), Slot(shader, layers, 1) };
            var keys = sources.Select(MergeUseCapture.StockKey).ToArray();
            var primary = layers ? "_Main2ndTex" : "_ShadowStrengthMask";
            var secondary = layers ? "_Main3rdTex" : "_Matcap2Mask";
            // Stock keys cover texture identity, not writes to unused channels or the mip tail.
            var inputs = sources.SelectMany(m => new[]
            {
                (Texture2D)m.GetTexture(primary), (Texture2D)m.GetTexture(secondary)
            }).ToArray();
            var chains = inputs.Select(t => t.GetRawTextureData()).ToArray();
            renderer.sharedMaterials = sources;
            SetUpView();
            var before = Sweep();
            foreach (var frame in before)
                Assert.That(frame.Count(p => p.a != 0), Is.GreaterThan(64), "the isolated surface must be visible");
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(before[0], before[1]), Is.GreaterThan(5),
                "both lights must reach the surface");
            var wrong = sources.Select(m => Own(new Material(m))).ToArray();
            foreach (var m in wrong)
                m.SetFloat(layers ? "_UseMain3rdTex" : "_Matcap2MaskChannel", 0);
            renderer.sharedMaterials = wrong;
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(before[0], Frame(1.3f)), Is.GreaterThan(1),
                "losing the second input must visibly change this surface");
            renderer.sharedMaterials = sources;
            var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
            owned.UnionWith(context.GetState<AmusePlatformFinishState>().AmuseOwnedObjects);
            Assert.That(context.Successful, Is.True);
            Assert.That(renderer.sharedMaterials, Has.Length.EqualTo(1));
            Assert.That(renderer.sharedMaterial.shader, Is.SameAs(shader));
            Assert.That(sources.Select(MergeUseCapture.StockKey), Is.EqualTo(keys));
            for (int i = 0; i < inputs.Length; i++)
                Assert.That(inputs[i].GetRawTextureData(), Is.EqualTo(chains[i]), "source chain " + i);
            var output = (Texture2D)renderer.sharedMaterial.GetTexture(primary);
            Assert.That(output, Is.Not.Null);
            Assert.That(renderer.sharedMaterial.GetTexture(secondary), Is.SameAs(layers ? null : output));
            Assert.That(output.format, Is.EqualTo(TextureFormat.RGBA32));
            Assert.That(output.mipmapCount, Is.EqualTo(7));
            var actual = output.GetRawTextureData();
            var expected = new byte[chains[0].Length];
            for (int slot = 0; slot < sources.Length; slot++)
            {
                chains[2 * slot].CopyTo(expected, 0);
                var other = chains[2 * slot + 1];
                for (int i = 0; i < expected.Length; i += 4)
                {
                    if (!layers) expected[i + 1] = other[i + 1];
                    else if (expected[i + 3] == 0) System.Array.Copy(other, i, expected, i, 4);
                }
                Assert.That(actual, Is.EqualTo(expected), "output RGBA chain for slot " + slot);
            }
            var frames = Sweep();
            for (int i = 0; i < before.Length; i++)
            {
                var after = frames[i];
                Assert.That(after.Select(p => p.a), Is.EqualTo(before[i].Select(p => p.a)), "alpha view " + i);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(before[i], after),
                    Is.LessThanOrEqualTo(1), "RGBA view " + i);
            }
        }
    }
}
