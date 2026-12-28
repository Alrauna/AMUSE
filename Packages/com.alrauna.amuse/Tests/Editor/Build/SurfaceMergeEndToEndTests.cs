using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.DryRun;
using nadena.dev.ndmf.animator;
using UnityEditor;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class SurfaceMergeEndToEndTests : SurfaceFixture
    {
        [TestCase(false)]
        [TestCase(true)]
        public void GeneratedPreviewIsReadOnlyAndShowsOneDirectSaving(bool poi)
        {
            Pair(poi);
            Lighting(poi, 3);
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            var before = Resources.FindObjectsOfTypeAll<Shader>().Where(s => s.name.StartsWith("Hidden/AMUSE/Merged/"))
                .Select(s => s.GetInstanceID()).ToArray();
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.Groups.Single().DirectSlotReduction, Is.EqualTo(1));
            Assert.That(preview.Groups.Single().ConditionalSlotReduction, Is.Zero);
            Assert.That(preview.Groups.Single().ShaderRowName, Does.StartWith("Hidden/AMUSE/"));
            using var stills = MaterialAppearance.Capture(settings, BuildTarget.StandaloneWindows64,
                (renderer, 1, originals[1]));
            Assert.That(stills.Refusal, Is.Null);
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(stills.Before.GetPixels32(), stills.After.GetPixels32()),
                Is.LessThanOrEqualTo(5));
            Assert.That(Resources.FindObjectsOfTypeAll<Shader>().Where(s => s.name.StartsWith("Hidden/AMUSE/Merged/"))
                .Select(s => s.GetInstanceID()), Is.EquivalentTo(before));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        }

        [Test]
        public void AShaderRewritingOptimizerCannotReceiveTheGeneratedRoute()
        {
            Pair(false);
            Lighting(false, 2);
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            Assert.That(Analyze().AddedBytes, Is.Positive);
            D4rkTestFixture.AddStandard(root, s => s.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 1);
            Assert.That(Analyze().AddedBytes, Is.Zero);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void WithoutEitherPermissionTheBuildKeepsBothOriginalSlots(bool poi, bool generate)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(poi);
            Lighting(poi, 2);
            Consent(generate ? "\"_generateMergeShaders\":true" : "\"_allowNativeShaderWork\":true");
            var state = Build();
            Assert.That(state.GeneratedPages, Is.Null);
            Assert.That(state.AmuseOwnedObjects.OfType<Shader>(), Is.Empty);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        }

        // --- Falsifier 5: trusting a generated shader's name, or accepting changed inputs. ---
        [Test]
        public void OnlyRegisteredUnchangedPageSlotsCanEnterTheMergeWriter()
        {
            Pair(false);
            Lighting(false, 2);
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var state = new AmusePlatformFinishState { AnimatorBindings = bindings };
            var pending = new System.Collections.Generic.List<Object>();
            try
            {
                var prepared = AtlasPass.Prepare(root, state, settings, pending, AtlasSourceImage.ReadResident,
                    out var graph, context: new BuildContext(root, null));
                var output = prepared.Single();
                Assert.That(state.GeneratedPages, Is.Not.Null);
                renderer.GetComponent<MeshFilter>().sharedMesh = output.NewMesh;
                renderer.sharedMaterials = output.NewSlots;
                var owned = output.NewSlots[0];
                Assert.That(MergeUseCapture.Capture(root, graph, bindings).All(s => s.Use == null), Is.True);
                Assert.That(MergeUseCapture.Capture(root, graph, bindings, generatedPages: state.GeneratedPages)
                    .All(s => s.Use != null), Is.True);
                renderer.sharedMaterials = new[] { owned, scope.Track(new Material(owned)) };
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                renderer.sharedMaterials = new[] { owned };
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                renderer.sharedMaterials = output.NewSlots;
                var uv = output.NewMesh.uv;
                var changed = (Vector2[])uv.Clone();
                changed[1] = Vector2.one;
                output.NewMesh.uv = changed;
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                output.NewMesh.uv = uv;
                state.GeneratedPages.Validate();
                Consent("\"_generateMergeShaders\":false");
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                Consent("\"_generateMergeShaders\":true");
                state.GeneratedPages.Validate();
                var branch = renderer.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
                JsonUtility.FromJsonOverwrite("{\"_quality\":1}", branch);
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                Object.DestroyImmediate(branch);
                state.GeneratedPages.Validate();
                var block = new MaterialPropertyBlock();
                block.SetFloat("_UseBacklight", 0);
                renderer.SetPropertyBlock(block);
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
                renderer.SetPropertyBlock(null);
                state.GeneratedPages.Validate();
                var image = (Texture2D)owned.GetTexture("_AmuseBacklightB");
                image.SetPixel(2, 2, Color.cyan);
                image.Apply(false);
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
            }
            finally
            {
                renderer.sharedMaterials = originals;
                renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
                foreach (var item in pending) if (item != null) Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void PostCaptureTintChangesNeverPublishThePartiallyPreparedMesh()
        {
            Pair(false);
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new System.Collections.Generic.List<Object>();
            bool changed = false;
            try
            {
                Assert.Throws<System.InvalidOperationException>(() =>
                    AtlasPass.Prepare(root, state, settings, pending, Acquire, out _));
                Assert.That(changed, Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(state.GeneratedPages, Is.Null);
            }
            finally { foreach (var item in pending) if (item != null) Object.DestroyImmediate(item); }

            bool Acquire(Texture2D texture, int levels, out AtlasSourceImage image)
            {
                changed = true;
                originals[0].SetColor("_Color", Color.gray);
                return AtlasSourceImage.ReadResident(texture, levels, out image);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TintAndNormalAndMaskShareOneLayoutIncludingTheStandardFallback(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(poi);
            Lighting(poi, 1, true);
            for (int i = 0; i < 2; i++)
            {
                originals[i].SetTexture("_BumpMap", Image("normal" + i, linear: true));
                if (!poi) originals[i].SetFloat("_UseBumpMap", 1);
            }
            var expected = Fallback();
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1), string.Join("\n",
                state.AtlasUseRefusals.Select(r => r.Cause + " " + r.Detail)));
            Assert.That(state.AtlasPageSets.Single().Pages.Count, Is.EqualTo(3));
            Assert.That(state.AtlasPageSets.Single().SurfaceSummary, Does.Contain("Worst sampled difference"));
            var result = renderer.sharedMaterial;
            Assert.That(result.shader, Is.SameAs(originals[0].shader));
            Assert.That(result.GetTexture("_BumpMap").width, Is.EqualTo(result.GetTexture("_MainTex").width));
            Assert.That(result.GetTexture("_ShadowStrengthMask").height, Is.EqualTo(result.GetTexture("_MainTex").height));
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected, Fallback()), Is.LessThanOrEqualTo(4));

            Color32[] Fallback()
            {
                var current = renderer.sharedMaterials;
                try
                {
                    renderer.sharedMaterials = current.Select(m =>
                    {
                        var fallback = scope.Track(new Material(Shader.Find("Standard")));
                        fallback.SetTexture("_MainTex", m.GetTexture("_MainTex"));
                        fallback.SetColor("_Color", m.GetColor("_Color"));
                        fallback.EnableKeyword("_NORMALMAP");
                        fallback.SetTexture("_BumpMap", m.GetTexture("_BumpMap"));
                        return fallback;
                    }).ToArray();
                    return AtlasEndToEndTests.RenderQuad(renderer);
                }
                finally { renderer.sharedMaterials = current; }
            }
        }

        // --- Falsifier 4: a uniform secondary texture hides a swapped region. ---
        [TestCase(false)]
        [TestCase(true)]
        public void BothSampleSitesRemainVisibleAtTheSeamUnderChangingLights(bool poi)
        {
            Pair(poi);
            Lighting(poi, 3);
            foreach (var m in originals)
            {
                m.SetColor("_Color", Color.gray);
                m.SetColor("_ShadowColor", new Color(.12f, .15f, .3f, 1));
                m.SetFloat("_ShadowBorder", .9f);
                m.SetFloat("_BacklightDirectivity", .3f);
                m.SetFloat("_BacklightBorder", .05f);
                m.SetFloat("_BacklightBlur", .25f);
                m.SetFloat("_BacklightReceiveShadow", 0);
                m.SetColor("_BacklightColor", new Color(.4f, .5f, .55f, 1));
            }
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true,\"_baseFallbackRgbSteps\":0");
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new System.Collections.Generic.List<Object>();
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            var previous = root.scene;
            var target = new RenderTexture(128, 128, 24, RenderTextureFormat.ARGB32);
            var read = scope.Track(new Texture2D(128, 128, TextureFormat.RGBA32, false));
            try
            {
                var output = AtlasPass.Prepare(root, state, settings, pending, AtlasSourceImage.ReadResident, out _).Single();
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
                var key = InScene<Light>();
                key.type = LightType.Directional;
                key.intensity = .8f;
                var fill = InScene<Light>();
                fill.type = LightType.Point;
                fill.renderMode = LightRenderMode.ForcePixel;
                fill.transform.position = new Vector3(.25f, .25f, -1);
                fill.range = 2;
                fill.intensity = .35f;
                var expected = Sweep();
                renderer.GetComponent<MeshFilter>().sharedMesh = output.NewMesh;
                renderer.sharedMaterials = output.NewSlots;
                var actual = Sweep();
                for (int i = 0; i < expected.Length; ++i)
                {
                    Assert.That(expected[i].Count(c => c.a > 0), Is.GreaterThan(2000));
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected[i], actual[i]),
                        Is.LessThanOrEqualTo(1), "view " + i);
                }
                foreach (var name in new[] { "_AmuseShadowB", "_AmuseBacklightB" })
                {
                    var image = renderer.sharedMaterial.GetTexture(name);
                    renderer.sharedMaterial.SetTexture(name, Texture2D.blackTexture);
                    var wrong = Sweep();
                    Assert.That(Enumerable.Range(0, wrong.Length).Max(i =>
                        AtlasEndToEndTests.LargestChannelDifference(expected[i], wrong[i])), Is.GreaterThan(3), name);
                    renderer.sharedMaterial.SetTexture(name, image);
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
                foreach (var item in pending) if (item != null) Object.DestroyImmediate(item);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IndependentRenderersCanShareASurfaceBeforeAnyPredictedSaving(bool generated)
        {
            Pair(false);
            if (generated)
            {
                Lighting(false, 2);
                Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            }
            SeparateParts(true);
            Assert.That(Analyze().AddedBytes, Is.Positive);
            var independent = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(independent.DirectSlots, Is.Zero);
            Assert.That(independent.ConditionalSlots, Is.Zero);
            D4rkTestFixture.AddStandard(root);
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.Groups.Count, Is.EqualTo(1));
            Assert.That(preview.Groups.Single().DirectSlotReduction, Is.Zero);
            Assert.That(preview.Groups.Single().ConditionalSlotReduction, Is.EqualTo(1));
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var state = Build();
            Assert.That(state.MergeGroups.Single().DirectSlotReduction, Is.Zero);
            Assert.That(state.MergeGroups.Single().ConditionalSlotReduction, Is.EqualTo(1));
            Assert.That(root.GetComponentsInChildren<Renderer>().Length, Is.EqualTo(2));
        }

        // --- Falsifier 3: the page only renders correctly after a downstream optimizer runs. ---
        [TestCase(false)]
        [TestCase(true)]
        public void GeneratedAppearanceUsesTheCorrectRegionBeforeAnyMerge(bool poi)
        {
            Pair(poi);
            Lighting(poi, 3);
            originals[1].SetColor("_Color", originals[0].GetColor("_Color"));
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true,\"_baseFallbackRgbSteps\":0");
            var selected = Analyze();
            Assert.That(selected.AddedBytes, Is.Positive, string.Join("\n", selected.Refusals.Select(r => r.Cause + " " + r.Detail)));
            var before = AtlasEndToEndTests.RenderQuad(renderer);
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new System.Collections.Generic.List<Object>();
            try
            {
                var outputs = AtlasPass.Prepare(root, state, settings, pending, AtlasSourceImage.ReadResident, out _);
                Assert.That(outputs, Is.Not.Null, string.Join("\n", state.AtlasUseRefusals.Select(r => r.Cause + " " + r.Detail)));
                var output = outputs.Single();
                Assert.That(output.NewSlots[1], Is.SameAs(output.NewSlots[0]));
                Assert.That(output.NewSlots[0].shader, Is.Not.SameAs(originals[0].shader));
                Assert.That(EditorUtility.IsPersistent(output.NewSlots[0].shader), Is.False);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(output.NewMesh.subMeshCount, Is.EqualTo(2));
                renderer.GetComponent<MeshFilter>().sharedMesh = output.NewMesh;
                renderer.sharedMaterials = output.NewSlots;
                var after = AtlasEndToEndTests.RenderQuad(renderer);
                var difference = AtlasEndToEndTests.LargestChannelDifference(before, after);
                Assert.That(difference, Is.LessThanOrEqualTo(1),
                    $"Before: {before[1000]}, {before[15000]} After: {after[1000]}, {after[15000]}. " +
                    string.Join(" ", ShaderUtil.GetShaderMessages(output.NewSlots[0].shader).Select(m => m.message)));
            }
            finally
            {
                renderer.sharedMaterials = originals;
                renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
                foreach (var item in pending) if (item != null) Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void ThreeTintsOnASkinnedMeshKeepWeightsAndShapeDeltas()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(false);
            var third = scope.Track(new Material(originals[0]));
            third.SetTexture("_MainTex", Image("third"));
            third.SetColor("_Color", new Color(.5f, .5f, 1));
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 3, 2 }, 2);
            mesh.bindposes = new[] { Matrix4x4.identity };
            mesh.boneWeights = Enumerable.Repeat(new BoneWeight { weight0 = 1 }, 4).ToArray();
            mesh.AddBlendShapeFrame("test", 100, mesh.vertices, null, null);
            var child = renderer.gameObject;
            Object.DestroyImmediate(renderer);
            Object.DestroyImmediate(child.GetComponent<MeshFilter>());
            var skin = child.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = mesh;
            skin.sharedMaterials = new[] { originals[0], originals[1], third };
            skin.bones = new[] { child.transform };
            skin.SetBlendShapeWeight(0, 30);
            Build();
            Assert.That(skin.sharedMaterials.Length, Is.EqualTo(1));
            var result = skin.sharedMesh;
            Assert.That(result.GetIndexCount(0), Is.EqualTo(9));
            Assert.That(result.bindposes, Is.EqualTo(mesh.bindposes));
            Assert.That(result.boneWeights.All(w => w.weight0 == 1 && w.boneIndex0 == 0), Is.True);
            Assert.That(skin.GetBlendShapeWeight(0), Is.EqualTo(30));
            var deltas = new Vector3[result.vertexCount];
            result.GetBlendShapeFrameVertices(0, 0, deltas, null, null);
            Assert.That(deltas, Is.EqualTo(result.vertices));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnsupportedBaseConsumersNeverReceiveATintBake(bool poi)
        {
            Pair(poi);
            Assert.That(Analyze().AddedBytes, Is.Positive);
            foreach (var m in originals) m.SetOverrideTag("VRCFallback", "Custom");
            Assert.That(Analyze().AddedBytes, Is.Zero);
            foreach (var m in originals)
            {
                m.SetOverrideTag("VRCFallback", "Standard");
                if (poi) m.SetFloat("_ColorThemeIndex", 1);
                else m.SetVector("_MainTexHSVG", new Vector4(.1f, 1, 1, 1));
            }
            Assert.That(Analyze().AddedBytes, Is.Zero);
        }

        // --- Falsifier 2: a generated route loses the second binding or takes over a stock-compatible pair. ---
        [TestCase(false, 1, false)]
        [TestCase(false, 2, false)]
        [TestCase(false, 3, true)]
        [TestCase(true, 1, false)]
        [TestCase(true, 2, false)]
        [TestCase(true, 3, true)]
        [TestCase(false, 3, false, true)]
        [TestCase(true, 3, false, true)]
        public void TwoRegionsKeepTheirOwnTextureInputs(bool poi, int routes, bool tint, bool compatible = false)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(poi);
            Lighting(poi, routes, compatible);
            if (!tint)
            {
                originals[1].SetColor("_Color", originals[0].GetColor("_Color"));
                Consent("\"_baseFallbackRgbSteps\":0");
            }
            Consent("\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":false");
            if (!compatible) Assert.That(Analyze().AddedBytes, Is.Zero);
            Consent("\"_generateMergeShaders\":false,\"_allowNativeShaderWork\":true");
            if (!compatible) Assert.That(Analyze().AddedBytes, Is.Zero);
            Consent("\"_generateMergeShaders\":true");
            var before = AtlasEndToEndTests.RenderQuad(renderer);
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1), string.Join("\n",
                state.AtlasUseRefusals.Select(r => r.Cause + " " + r.Detail)));
            var output = renderer.sharedMaterial;
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh.subMeshCount, Is.EqualTo(1));
            Assert.That(output.shader == originals[0].shader, Is.EqualTo(compatible));
            if (!compatible)
            {
                if ((routes & 1) != 0) Check("_ShadowStrengthMask", "_AmuseShadowB");
                if ((routes & 2) != 0) Check("_BacklightColorTex", "_AmuseBacklightB");
            }
            Assert.That(output.GetTag("VRCFallback", false), Is.EqualTo("Standard"));
            var after = AtlasEndToEndTests.RenderQuad(renderer);
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, after), Is.LessThanOrEqualTo(tint ? 4 : 1));

            void Check(string a, string b)
            {
                Assert.That(output.GetTexture(a), Is.SameAs(originals[0].GetTexture(a)));
                Assert.That(output.GetTexture(b), Is.SameAs(originals[1].GetTexture(a)));
                Assert.That(output.GetTextureScale(b), Is.EqualTo(originals[1].GetTextureScale(a)));
                Assert.That(output.GetTextureOffset(b), Is.EqualTo(originals[1].GetTextureOffset(a)));
            }
        }

        // --- Falsifier 1: choosing a shared page without applying each tint independently. ---
        [TestCase(false)]
        [TestCase(true)]
        public void StockTintMergesAndKeepsTheTwoRegionsDistinct(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(poi);
            var key = scope.Track(new GameObject("Directional")).AddComponent<Light>();
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.Euler(20, 25, 0);
            var first = originals[0].GetColor("_Color");
            var second = originals[1].GetColor("_Color");
            var before = AtlasEndToEndTests.RenderQuad(renderer);
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1), string.Join("\n",
                state.AtlasUseRefusals.Select(r => r.Cause + " " + r.Detail)));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh.subMeshCount, Is.EqualTo(1));
            var result = renderer.sharedMaterial;
            Assert.That(result.shader, Is.SameAs(originals[0].shader));
            Assert.That(result.GetColor("_Color"), Is.EqualTo(Color.white));
            Assert.That(result.GetTag("VRCFallback", false), Is.EqualTo("Standard"));
            Assert.That(originals[0].GetColor("_Color"), Is.EqualTo(first));
            Assert.That(originals[1].GetColor("_Color"), Is.EqualTo(second));
            Assert.That(mesh.subMeshCount, Is.EqualTo(2));
            Assert.That(state.AmuseOwnedObjects.OfType<Shader>(), Is.Empty);
            var after = AtlasEndToEndTests.RenderQuad(renderer);
            Assert.That(before.Any(p => p.r > p.g + 20), Is.True, $"Red side: {before[1000]}, green side: {before[15000]}");
            Assert.That(before.Any(p => p.g > p.r + 20), Is.True, $"Red side: {before[1000]}, green side: {before[15000]}");
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, after), Is.LessThanOrEqualTo(4));
        }
    }
}
