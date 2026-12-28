using System;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.TestTools;
using System.Collections.Generic;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class MergeShaderStoreTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeShaderStore";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        [SetUp]
        public void SetUp()
        {
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        [Test]
        public void APersistedContainerImportsTheTextsUnderItsFolder()
        {
            var context = NewContext(persisted: true);
            var source = Generated();

            var shader = MergeShaderStore.Persist(context, source);

            var parent = Path.GetDirectoryName(
                    AssetDatabase.GetAssetPath(context.AssetContainer))
                .Replace('\\', '/') + "/AMUSE";
            var path = AssetDatabase.GetAssetPath(shader);
            var folder = Path.GetDirectoryName(path).Replace('\\', '/');
            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
            Assert.That(path, Does.EndWith(".shader"));
            Assert.That(Path.GetDirectoryName(folder).Replace('\\', '/'), Is.EqualTo(parent));
            foreach (var include in source.Includes)
            {
                Assert.That(
                    File.ReadAllText(folder + "/" + include.Key),
                    Is.EqualTo(include.Value),
                    include.Key);
            }
        }

        [Test]
        public void ALongProjectPathAndAvatarNameFitTheWindowsUploadPathLimit()
        {
            // Persist under a short test name. Substitute only the project,
            // upload root and avatar so the checkout length does not matter.
            var source = Generated();
            var shader = MergeShaderStore.Persist(NewContext(true, "A"), source);
            var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(shader))
                .Replace('\\', '/');
            const string testRoot = TempFolder + "/A";
            Assert.That(folder, Does.StartWith(testRoot + "/"));
            var uploadFolder = new string('p', 60) +
                "/Packages/nadena.dev.ndmf/__Generated/" + new string('a', 32) +
                folder.Substring(testRoot.Length);
            var longest = source.Includes.Keys.OrderByDescending(name => name.Length).First();
            Assert.That((uploadFolder + "/" + longest).Length, Is.LessThan(260), longest);
        }

        [Test]
        public void AnOccupiedShaderFolderIsNeverReused()
        {
            var source = Generated();
            var first = MergeShaderStore.Persist(NewContext(true, "A"), source);
            var firstFolder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(first));
            var context = NewContext(true, "B");
            var occupied = Path.GetDirectoryName(AssetDatabase.GetAssetPath(context.AssetContainer))
                .Replace('\\', '/') + "/AMUSE/" + Path.GetFileName(firstFolder);
            Directory.CreateDirectory(occupied);
            var include = occupied + "/" + source.Includes.Keys.First();
            const string previous = "// Another shader's include";
            File.WriteAllText(include, previous);

            var shader = MergeShaderStore.Persist(context, source);
            var differentLayout = Generated(true);
            Assert.That(differentLayout.Digest, Is.Not.EqualTo(source.Digest),
                "fixture precondition: the second shader has a different source");
            var other = MergeShaderStore.Persist(context, differentLayout);

            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
            Assert.That(other.name, Is.EqualTo(differentLayout.ShaderName));
            Assert.That(AssetDatabase.GetAssetPath(other),
                Is.Not.EqualTo(AssetDatabase.GetAssetPath(shader)));
            Assert.That(File.ReadAllText(include), Is.EqualTo(previous));
        }

        [Test]
        public void AContainerWithoutAnAssetPathGivesAnInMemoryShaderThatCompiles()
        {
            var context = NewContext(persisted: false);
            Assert.That(
                AssetDatabase.GetAssetPath(context.AssetContainer),
                Is.Empty,
                "fixture precondition: the context has no saved container");

            var shader = _scope.Track(
                MergeShaderStore.Persist(context, Generated()));

            Assert.That(EditorUtility.IsPersistent(shader), Is.False);
            var material = _scope.Track(new Material(shader));
            for (var pass = 0; pass < shader.passCount; pass++)
            {
                ShaderUtil.CompilePass(material, pass, true);
            }

            Assert.That(ErrorsOf(shader), Is.Empty);
        }

        [Test]
        public void TheSameDigestInOneBuildReturnsTheSameShader()
        {
            var context = NewContext(persisted: true);

            var first = MergeShaderStore.Persist(context, Generated());
            var second = MergeShaderStore.Persist(context, Generated());

            Assert.That(second, Is.SameAs(first));
        }

        [Test]
        public void ASecondBuildInTheSameSessionDoesNotReferenceTheFirstBuildsShader()
        {
            var source = Generated();
            var first = MergeShaderStore.Persist(
                NewContext(persisted: true, "AMUSE merge store first"),
                source);
            var firstPath = AssetDatabase.GetAssetPath(first);
            var secondContext = NewContext(
                persisted: true, "AMUSE merge store second");
            Assert.That(
                first != null && firstPath.Length > 0, Is.True,
                "fixture precondition: the first build's shader survives" +
                " the second build's start");

            var second = MergeShaderStore.Persist(secondContext, source);

            var secondPath = AssetDatabase.GetAssetPath(second);
            Assert.That(second.name, Is.EqualTo(source.ShaderName));
            Assert.That(
                secondPath,
                Does.StartWith(Path.GetDirectoryName(
                        AssetDatabase.GetAssetPath(
                            secondContext.AssetContainer))
                    .Replace('\\', '/') + "/"));
            Assert.That(secondPath, Is.Not.EqualTo(firstPath));
            Assert.That(first != null, Is.True, "the first shader is still alive");
            Assert.That(ReferenceEquals(second, first), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AShaderWithCompileErrorsThrows(bool persisted)
        {
            var context = NewContext(persisted);
            var broken = new MergeShaderSource(
                MergeShaderSource.TemplateNameLine + "\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            HLSLPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"amuse_probe.hlsl\"\n" +
                "            float4 vert(float4 p : POSITION) : SV_POSITION { return amuseUndeclared; }\n" +
                "            float4 frag() : SV_Target { return AmuseProbe(); }\n" +
                "            ENDHLSL\n" +
                "        }\n" +
                "    }\n" +
                "}\n",
                new Dictionary<string, string>
                {
                    ["amuse_probe.hlsl"] =
                        "float4 AmuseProbe() { return 1; }\n",
                },
                LilToonSourceAttestation.SupportedShaderName);
            var previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.Throws<InvalidOperationException>(() =>
                    MergeShaderStore.Persist(context, broken));
            }
            finally
            {
                LogAssert.ignoreFailingMessages = previousIgnore;
            }
        }

        [Test]
        public void AnImportInsideAnAssetEditingScopeStillReturnsTheShader()
        {
            var context = NewContext(persisted: true);
            var source = Generated();
            Shader shader;
            AssetDatabase.StartAssetEditing();
            try
            {
                shader = MergeShaderStore.Persist(context, source);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Assert.That(shader != null, Is.True);
            Assert.That(EditorUtility.IsPersistent(shader), Is.True);
            Assert.That(shader.name, Is.EqualTo(source.ShaderName));
        }

        private BuildContext NewContext(
            bool persisted,
            string rootName = "AMUSE merge store")
        {
            var root = _scope.Track(new GameObject(rootName));
            return new BuildContext(root, persisted ? TempFolder : null);
        }
        private MergeShaderSource Generated(bool both = false, bool poi = false, ParameterLayout layout = null, bool mixed = false)
        {
            var guid = poi ? PoiyomiSourceAttestation.TenZeroMainShaderGuid : LilToonSourceAttestation.SupportedShaderGuid;
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            var m = _scope.Track(new Material(shader));
            if (poi)
            {
                m.SetFloat("_AlphaForceOpaque", 1);
                m.SetFloat("_LightingMode", 1);
                m.SetFloat("_BacklightEnabled", 1);
                m.DisableKeyword("_LIGHTINGMODE_FLAT");
                m.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
                m.EnableKeyword("VIGNETTE_MASKED");
                m.EnableKeyword("POI_BACKLIGHT");
            }
            else
            {
                m.SetFloat("_UseShadow", 1);
                m.SetFloat("_UseBacklight", 1);
                m.SetFloat("_ShadowMaskType", 0);
            }
            if (mixed)
            {
                m.SetFloat("_EnableOutlines", 1);
                var program = new SurfaceProgramLayout(layout, layout.Address, 2, "P", new[] { 0, 1 }, null,
                    new[] { 0, 1 }, new Vector4[2], new[] { false, true });
                Assert.That(SurfaceShader.TryGenerate(m, SurfaceRecipe.Routes, program, out var hull, out var error), Is.True, error);
                return hull;
            }
            Assert.That(SurfaceShader.TryGenerate(m, both ? SurfaceRecipe.Routes : SurfaceChanges.ShadowInput,
                out var source, out var detail, layout), Is.True, detail);
            return source;
        }

        private static ParameterLayout SettingsLayout(bool region, float low = 0)
        {
            ParameterValue[] Row(float x) => new[] { new ParameterValue(new ParameterField("_ShadowStrength"),
                new Vector4(x, 0, 0, 0)) };
            Assert.That(ParameterPacking.TryPack(new[] { Row(low), Row(1) }, 2, false, out var layout, out _), Is.True);
            return layout.WithAddress(region ? ParameterAddress.AtlasRegion : ParameterAddress.Uv0Z,
                new[] { 0, 1 }, region ? new[] { 0, 1 } : Array.Empty<int>());
        }

        [TestCase(false), TestCase(true)]
        public void ProgramReuseDependsOnShapeAndAddressNotSettingsValues(bool poi)
        {
            var context = NewContext(true);
            var a = MergeShaderStore.Persist(context, Generated(true, poi, SettingsLayout(true)));
            var b = MergeShaderStore.Persist(context, Generated(true, poi, SettingsLayout(true, .4f)));
            var c = MergeShaderStore.Persist(context, Generated(true, poi, SettingsLayout(false)));
            Assert.That(a, Is.SameAs(b));
            Assert.That(a, Is.Not.SameAs(c));
            Assert.That(c.FindPropertyIndex(ParameterProgram.Rect + 0), Is.Negative);
        }

        [Test]
        public void TamperingWithAPersistedIncludeInvalidatesTheCachedShader()
        {
            var source = Generated();
            var context = NewContext(true);
            var shader = MergeShaderStore.Persist(context, source);
            var folder = Path.GetDirectoryName(AssetDatabase.GetAssetPath(shader));
            var include = Path.Combine(folder, source.Includes.Keys.First());
            File.AppendAllText(include, "\n// changed after verification\n");
            Assert.Throws<InvalidOperationException>(() => MergeShaderStore.Persist(context, source));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReloadedMaterialRetainsBothBindingsAndCompilesWithoutOptimizerMarkers(bool poi)
        {
            var source = Generated(true, poi);
            var context = NewContext(true);
            var shader = MergeShaderStore.Persist(context, source);
            Assert.That(shader.FindPropertyIndex("_ShaderOptimizerEnabled"), Is.Negative);
            Assert.That(shader.FindPropertyIndex("shader_is_using_thry_editor"), Is.Negative);
            if (poi)
            {
                var optimizer = AppDomain.CurrentDomain.GetAssemblies().Select(a =>
                    a.GetType("Thry.ThryEditor.ShaderOptimizer")).First(t => t != null);
                var detect = optimizer.GetMethod("IsShaderUsingThryOptimizer", new[] { typeof(Shader) });
                Assert.That(detect.Invoke(null, new object[] { shader }), Is.False);
            }
            var material = new Material(shader);
            var texture = new Texture2D(4, 4);
            AssetDatabase.CreateAsset(texture, TempFolder + "/test.asset");
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long localId), Is.True);
            material.SetTexture("_AmuseShadowB", texture);
            material.SetTexture("_AmuseBacklightB", texture);
            material.SetTextureScale("_AmuseBacklightB", new Vector2(2, 1));
            const string path = TempFolder + "/test.mat";
            AssetDatabase.CreateAsset(material, path);
            AssetDatabase.SaveAssets();
            Resources.UnloadAsset(material);
            var loaded = AssetDatabase.LoadAssetAtPath<Material>(path);
            Assert.That(loaded.shader, Is.SameAs(shader));
            foreach (var property in new[] { "_AmuseShadowB", "_AmuseBacklightB" })
            {
                Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(loaded.GetTexture(property),
                    out string actualGuid, out long actualId), Is.True);
                Assert.That((actualGuid, actualId), Is.EqualTo((guid, localId)));
            }
            Assert.That(loaded.GetTextureScale("_AmuseBacklightB"), Is.EqualTo(new Vector2(2,1)));
            Assert.That(ErrorsOf(shader), Is.Empty);
        }

        // Each case builds both shader families. Compiling all four programs in one synchronous
        // bundle can exceed the EditMode command timeout on the software renderer.
        [TestCase(false), TestCase(true)]
        public void BothDerivativesSurviveWindowsBundleStripping(bool mapped)
        {
            var context = NewContext(true);
            var paths = mapped ? new[] { TempFolder + "/rows.mat", TempFolder + "/regions.mat" } :
                new[] { TempFolder + "/opaque.mat", TempFolder + "/toon.mat" };
            var sources = mapped
                ? new[] { Generated(true, false, SettingsLayout(false)), Generated(true, true, SettingsLayout(true), mixed: true) }
                : new[] { Generated(true), Generated(true, true) };
            for (int i = 0; i < paths.Length; ++i)
            {
                var shader = MergeShaderStore.Persist(context, sources[i]);
                var material = new Material(shader);
                material.SetVector("_AmuseInverseB", new Vector4(2, 3, 4, 5));
                if (mapped)
                {
                    var pixels = NativePixels.FromParameters(SettingsLayout(i == 1));
                    Assert.That(pixels.TryCreateParameters(out var table), Is.True);
                    AssetDatabase.CreateAsset(table, TempFolder + "/settings" + i + ".asset");
                    material.SetTexture(ParameterProgram.Table, table);
                    material.SetVector(ParameterProgram.Max + 0, Vector4.one);
                    if (i == 1) material.SetFloat(ParameterProgram.Row + 1, 1);
                    if (i == 1) material.SetFloat("_AmuseOutline1", 1);
                }
                AssetDatabase.CreateAsset(material, paths[i]);
            }
            string clipPath = TempFolder + "/tuple.anim";
            string meshPath = TempFolder + "/joined.asset";
            var clip = new AnimationClip();
            var swap = EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, swap, new[] { 0, 1, 0 }.Select((index, frame) =>
                new ObjectReferenceKeyframe { time = frame * .5f, value = AssetDatabase.LoadAssetAtPath<Material>(paths[index]) }).ToArray());
            AssetDatabase.CreateAsset(clip, clipPath);
            var triangle = new Mesh { vertices = new[] { Vector3.zero, Vector3.up, Vector3.right },
                uv = new[] { Vector2.zero, Vector2.up, Vector2.right }, triangles = new[] { 0, 1, 2 } };
            var addressed = AtlasMeshBuilder.Build(triangle, new[] { new AtlasSubmeshRemap(0, 1) });
            UnityEngine.Object.DestroyImmediate(triangle);
            AssetDatabase.CreateAsset(addressed, meshPath);
            string folder = "Library/AmuseTests_" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder);
            AssetBundle bundle = null;
            try
            {
                var build = new AssetBundleBuild { assetBundleName = "surface", assetNames = paths.Concat(new[] { clipPath, meshPath }).ToArray() };
                var manifest = BuildPipeline.BuildAssetBundles(folder, new[] { build },
                    BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
                Assert.That(manifest, Is.Not.Null);
                bundle = AssetBundle.LoadFromFile(folder + "/surface");
                Assert.That(bundle, Is.Not.Null);
                var reloaded = bundle.LoadAsset<AnimationClip>(clipPath);
                Assert.That(reloaded, Is.Not.Null);
                var root = _scope.Track(new GameObject("Playback"));
                var body = new GameObject("body");
                body.transform.SetParent(root.transform, false);
                var renderer = body.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = bundle.LoadAsset<Material>(paths[1]);
                var animator = root.AddComponent<Animator>();
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                // A player bundle strips the editor curves. Exercise the actual runtime PPtr bindings.
                var playable = UnityEngine.Playables.AnimationPlayableUtilities.PlayClip(animator, reloaded, out var graph);
                try
                {
                    for (int sample = 0; sample <= 4; ++sample)
                    {
                        UnityEngine.Playables.PlayableExtensions.SetTime(playable, sample * .25d);
                        graph.Evaluate(0);
                        int expected = sample == 2 || sample == 3 ? 1 : 0;
                        Assert.That(renderer.sharedMaterial, Is.SameAs(bundle.LoadAsset<Material>(paths[expected])));
                    }
                }
                finally { graph.Destroy(); }
                renderer.sharedMaterial = null;
                var uv = new List<Vector3>();
                bundle.LoadAsset<Mesh>(meshPath).GetUVs(0, uv);
                Assert.That(uv.Select(v => v.z), Is.EqualTo(new[] { 2f, 2f, 2f }));
                for (int i = 0; i < paths.Length; ++i)
                {
                    var loaded = bundle.LoadAsset<Material>(paths[i]);
                    Assert.That(loaded.shader.name, Is.EqualTo(sources[i].ShaderName));
                    Assert.That(loaded.shader.isSupported, Is.True);
                    Assert.That(loaded.passCount, Is.Positive);
                    Assert.That(loaded.GetVector("_AmuseInverseB"), Is.EqualTo(new Vector4(2, 3, 4, 5)));
                    if (mapped)
                    {
                        var table = (Texture2D)loaded.GetTexture(ParameterProgram.Table);
                        Assert.That(NativePixels.FromParameters(SettingsLayout(i == 1)).MatchesParameters(table), Is.True);
                        Assert.That(loaded.GetVector(ParameterProgram.Max + 0), Is.EqualTo(Vector4.one));
                        if (i == 1) Assert.That(loaded.GetFloat(ParameterProgram.Row + 1), Is.EqualTo(1));
                        if (i == 1) Assert.That(loaded.GetFloat("_AmuseOutline1"), Is.EqualTo(1));
                    }
                }
            }
            finally
            {
                if (bundle != null) bundle.Unload(true);
                Directory.Delete(folder, true);
            }
        }

        private static string[] ErrorsOf(Shader shader)
        {
            return ShaderUtil.GetShaderMessages(shader)
                .Where(message =>
                    message.severity == ShaderCompilerMessageSeverity.Error)
                .Select(message => message.message)
                .ToArray();
        }
    }
}
