using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.DryRun
{
    public sealed class NativeMapsTests
    {
        private readonly TestTransientScope scope = new TestTransientScope("Assets/AmuseTests_NativeMaps");
        private readonly HashSet<Object> owned = new HashSet<Object>();
        private GameObject root;
        private AmuseAvatarOptimizer settings;
        private MeshRenderer renderer;
        private Mesh mesh;
        private Material[] originals;
        private Func<BuildTarget> target;
        private Dictionary<string, bool?> prefs;
        private const string Shadow = "_ShadowStrengthMask", Matcap = "_Matcap2Mask";
        private const string Maps = "\"_generateParameterMaps\":true,\"_allowNativeShaderWork\":true," +
            "\"_normalizationQuality\":2,\"_parameterMemoryMegabytes\":1";

        [SetUp]
        public void SetUp()
        {
            target = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = () => BuildTarget.StandaloneWindows64;
            prefs = D4rkTestFixture.SaveAndClearPrefs();
            root = new GameObject("Native maps");
            settings = root.AddComponent<AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Consent("\"_alphaSeparatorEnabled\":false,\"_materialMergingEnabled\":true,\"_extraMemoryMegabytes\":1");
            var child = new GameObject("body");
            child.transform.SetParent(root.transform, false);
            mesh = scope.Track(new Mesh
            {
                vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.up, Vector3.one - Vector3.forward, Vector3.right },
                uv = new[] { new Vector2(.25f, 0), new Vector2(.25f, 1), new Vector2(.25f, 0),
                    new Vector2(.75f, 1), new Vector2(.75f, 1), new Vector2(.75f, 0) },
                subMeshCount = 2
            });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            mesh.RecalculateNormals();
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = child.AddComponent<MeshRenderer>();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = target;
            D4rkTestFixture.RestorePrefs(prefs);
            Object.DestroyImmediate(root);
            foreach (var item in owned)
                if (item != null && !EditorUtility.IsPersistent(item)) Object.DestroyImmediate(item);
            owned.Clear();
            scope.TearDown();
        }

        private void Consent(string fields) => JsonUtility.FromJsonOverwrite("{" + fields + "}", settings);

        private void Slots(Action<Material, int> setup, string guid = LilToonSourceAttestation.SupportedShaderGuid)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(shader, Is.Not.Null);
            originals = new[] { scope.Track(new Material(shader)), scope.Track(new Material(shader)) };
            for (int i = 0; i < originals.Length; i++) setup(originals[i], i);
            renderer.sharedMaterials = originals;
        }

        private void Shadows() => Slots((m, i) =>
        {
            m.SetFloat("_UseShadow", 1);
            m.SetFloat("_ShadowMaskType", 0);
            m.SetFloat("_ShadowStrength", i);
            m.SetFloat("_ShadowBorder", 1);
            m.SetColor("_ShadowColor", Color.black);
        });

        // --- Falsifier 1: a shared source is not retained elsewhere when
        // both renderers participate. Reading only the first mesh is unsafe. ---
        [TestCase(false)]
        [TestCase(true)]
        public void AvatarWideParameterMapChecksEveryMeshBeforeWriting(bool lateChange)
        {
            Consent(Maps);
            Shadows();
            var child = new GameObject("other");
            child.transform.SetParent(root.transform);
            var copy = scope.Track(Object.Instantiate(mesh));
            child.AddComponent<MeshFilter>().sharedMesh = copy;
            var other = child.AddComponent<MeshRenderer>();
            other.sharedMaterials = originals;
            var plan = Plan();
            Assert.That(plan.Selection.ParameterBytes, Is.EqualTo(4));
            if (lateChange)
            {
                copy.uv = new Vector2[6];
                Assert.Throws<InvalidOperationException>(() => Apply(plan));
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(other.sharedMaterials, Is.EqualTo(originals));
                Assert.That(owned, Is.Empty);
                return;
            }
            Apply(plan);
            Assert.That(renderer.sharedMaterials.Concat(other.sharedMaterials).Distinct().Count(), Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.GetTexture(Shadow), Is.Not.Null);
            Assert.That(originals[0].GetTexture(Shadow), Is.Null);
        }

        // --- Falsifier 2: the second mesh assigns the opposite strength
        // at each UV. Neither renderer should lose its own valid strip. ---
        [Test]
        public void AvatarWideConflictRetainsBothLocalParameterMaps()
        {
            Consent(Maps);
            Shadows();
            var child = new GameObject("other");
            child.transform.SetParent(root.transform);
            var copy = scope.Track(Object.Instantiate(mesh));
            copy.uv = mesh.uv.Select(p => new Vector2(1 - p.x, p.y)).ToArray();
            child.AddComponent<MeshFilter>().sharedMesh = copy;
            var other = child.AddComponent<MeshRenderer>();
            other.sharedMaterials = originals.Select(m => scope.Track(new Material(m))).ToArray();
            var plan = Plan();
            Assert.That(plan.Selection.ParameterBytes, Is.EqualTo(8));
            Apply(plan);
            Assert.That(renderer.sharedMaterials[1], Is.SameAs(renderer.sharedMaterial));
            Assert.That(other.sharedMaterials[1], Is.SameAs(other.sharedMaterial));
            Assert.That(other.sharedMaterial.GetTexture(Shadow),
                Is.Not.SameAs(renderer.sharedMaterial.GetTexture(Shadow)));
        }

        private void Animate(string property)
        {
            var clip = scope.Track(new AnimationClip { name = "Sparse control" });
            clip.SetCurve("body", typeof(MeshRenderer), "material." + property, AnimationCurve.Linear(0, 0, 1, 1));
            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
        }

        private NativePlan Plan(long spent = 0)
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            return MergePass.NativeOf(settings, CommittedControllerGraph.Enumerate(root, bindings), bindings, spent: spent);
        }

        private void Apply(NativePlan plan) => plan.Apply(root, VRChatPlatformAnimatorBindings.Instance, owned, () => true);

        private void Kept(string reason)
        {
            var plan = Plan();
            Assert.That(string.Join(" ", plan.Lines), Does.Contain(reason).IgnoreCase);
            Apply(plan);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        private Material RenderAndBuild(string description)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var before = AtlasEndToEndTests.RenderQuad(renderer);
            Assert.That(before.Any(p => p.a != 0), Is.True);
            // A constant replacement or the wrong channel must visibly
            // break this scene, not just pass two identical flat renders.
            if (description == "fold")
            {
                foreach (string toggle in new[] { "_UseMain2ndTex", "_UseMain3rdTex" })
                {
                    var missing = originals.Select(m => scope.Track(new Material(m))).ToArray();
                    foreach (var m in missing) m.SetFloat(toggle, 0);
                    renderer.sharedMaterials = missing;
                    var control = AtlasEndToEndTests.RenderQuad(renderer);
                    renderer.sharedMaterials = originals;
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, control), Is.GreaterThan(5), toggle);
                }
            }
            else if (description == "pack" || description == "parameter map")
            {
                var wrong = originals.Select(m => scope.Track(new Material(m))).ToArray();
                foreach (var m in wrong)
                {
                    if (description == "pack") m.SetFloat("_Matcap2MaskChannel", 0);
                    else m.SetFloat("_ShadowStrength", 0);
                }
                renderer.sharedMaterials = wrong;
                var changed = AtlasEndToEndTests.RenderQuad(renderer);
                renderer.sharedMaterials = originals;
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, changed), Is.GreaterThan(1), description);
            }
            var keys = originals.Select(MergeUseCapture.StockKey).ToArray();
            Assert.That(keys[0], Is.Not.EqualTo(keys[1]));
            var preview = MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            var lines = string.Join(" ", preview.NativeLines);
            Assert.That(lines, Does.Contain(description).IgnoreCase);
            Assert.That(preview.Groups.Sum(g => g.Uses.Count - 1), Is.EqualTo(1), lines);
            var context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance);
            owned.UnionWith(context.GetState<AmusePlatformFinishState>().AmuseOwnedObjects);
            Assert.That(context.Successful, Is.True);
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(originals.Select(MergeUseCapture.StockKey), Is.EqualTo(keys));
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(before, AtlasEndToEndTests.RenderQuad(renderer)), Is.LessThanOrEqualTo(1));
            return renderer.sharedMaterial;
        }

        [Test]
        public void InspectionShowsTheActualParameterAssetAndCostInBothReports()
        {
            Consent(Maps);
            Shadows();
            var preview = MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget);
            var detail = preview.NativeLines.Single(line => line.Contains("Generate UV0"));
            Assert.That(detail, Does.Contain("body").And.Contain("slots 0, 1").And.Contain("Strict fallback"));
            Assert.That(detail, Does.Contain("AMUSE _ShadowStrengthMask").And.Contain("4x1").And.Contain("4 bytes"));
            Assert.That(detail, Does.Contain("Review").And.Contain("_ShadowStrength").And.Contain("additional sample"));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            using var assets = new OverrideTemporaryDirectoryScope(null);
            BuildContext context = null;
            var reports = ErrorReport.CaptureErrors(() =>
                context = AvatarProcessor.ProcessAvatar(root, MergeEndToEndTests.MergeEndToEndPlatform.Instance));
            var state = context.GetState<AmusePlatformFinishState>();
            owned.UnionWith(state.AmuseOwnedObjects);
            Assert.That(state.NativeAddedBytes, Is.EqualTo(4));
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var messages = reports.Select(r => r.TheError.ToMessage()).ToArray();
            Assert.That(messages.Any(message => message.Contains(detail)), Is.True, string.Join("\n", messages));
            Assert.That(messages.Any(message => message.Contains("Direct slot reduction: 1.") &&
                message.Contains("Additional slots conditional on d4rk: 0.")), Is.True);
        }

        [Test]
        public void InspectionReportsSemanticBeforeAfterAndReviewWithoutMerging()
        {
            Consent("\"_materialMergingEnabled\":false,\"_normalizationQuality\":2,\"_maskToleranceSteps\":130");
            Shadows();
            var preview = MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget);
            var detail = preview.NativeLines.Single(line => line.Contains("Normalize _ShadowStrength"));
            Assert.That(detail, Does.Contain("Review").And.Contain("0 to 1 becomes 0.5").And.Contain("Maximum change: 0.5"));
            Assert.That(detail, Does.Contain("Strict fallback").And.Contain("body").And.Contain("slots 0, 1"));
            Assert.That(preview.Groups, Is.Empty);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            using var pictures = MaterialAppearance.Capture(settings, PlatformAlphaSamplingPolicy.DesktopTarget,
                preview.NativeSlots.First(slot => slot.Slot == 0));
            Assert.That(pictures.Refusal, Is.Null);
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(pictures.Before.GetPixels32(),
                pictures.After.GetPixels32()), Is.GreaterThan(1), "The stills must not both show the authored strength.");
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(originals[0].GetFloat("_ShadowStrength"), Is.Zero);
        }

        [Test]
        public void InspectionInvalidatesBothViewsForPixelAndScalarCurveEdits()
        {
            VisibleLayers();
            var targetPlatform = PlatformAlphaSamplingPolicy.DesktopTarget;
            var clip = scope.Track(new AnimationClip());
            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
            string MergeKey() => MergePreview.InputKey(settings, targetPlatform);
            string AtlasKey() => AtlasPreview.InputKey(settings, targetPlatform);
            var merge = MergeKey();
            var atlas = AtlasKey();
            var t = (Texture2D)originals[0].GetTexture("_Main3rdTex");
            t.SetPixel(0, 0, Color.red);
            t.Apply(false);
            Assert.That(MergeKey(), Is.Not.EqualTo(merge));
            Assert.That(AtlasKey(), Is.Not.EqualTo(atlas));
            merge = MergeKey();
            atlas = AtlasKey();
            clip.SetCurve("body", typeof(MeshRenderer), "material._Color2nd.a", AnimationCurve.Linear(0, 0, 1, 1));
            Assert.That(MergeKey(), Is.Not.EqualTo(merge));
            Assert.That(AtlasKey(), Is.Not.EqualTo(atlas));
        }

        [Test]
        public void InspectionNamesEveryRetainedDefaultEvenAlongsideASuccess()
        {
            Layers();
            var retained = scope.Track(new Material(originals[0]));
            var other = new GameObject("other");
            other.transform.SetParent(root.transform);
            other.AddComponent<MeshFilter>().sharedMesh = mesh;
            other.AddComponent<MeshRenderer>().sharedMaterials = new[] { retained, retained };
            var clip = scope.Track(new AnimationClip());
            var binding = EditorCurveBinding.PPtrCurve("other", typeof(MeshRenderer), "m_Materials.Array.data[0]");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] { new ObjectReferenceKeyframe { value = retained } });
            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
            var detail = string.Join("\n", MergePreview.Compute(settings, PlatformAlphaSamplingPolicy.DesktopTarget).NativeLines);
            Assert.That(detail, Does.Contain("Disable _UseMain2ndTex").And.Contain("other slot 1").And.Contain("animation"));
        }

        [Test]
        public void InspectionReviewLegacyShaderWorkRequiresFreshNativeConsent()
        {
            EditorJsonUtility.FromJsonOverwrite("{\"MonoBehaviour\":{\"_allowAddedShaderWork\":true}}", settings);
            Consent("\"_generateParameterMaps\":true,\"_normalizationQuality\":2,\"_parameterMemoryMegabytes\":1");
            Shadows();
            Kept("added shader work");
            var targetPlatform = PlatformAlphaSamplingPolicy.DesktopTarget;
            var before = PlayModeBuildStore.ComputePolicyFingerprint(settings, targetPlatform);
            Consent("\"_allowNativeShaderWork\":true");
            Assert.That(PlayModeBuildStore.ComputePolicyFingerprint(settings, targetPlatform), Is.Not.EqualTo(before));
            var plan = Plan();
            Assert.That(plan.Selection.ParameterBytes, Is.EqualTo(4));
            Apply(plan);
            Assert.That(renderer.sharedMaterial.GetTexture(Shadow), Is.Not.Null);
        }

        [Test]
        public void InspectionRendersRealLayerCopiesAndDisposesBothImages()
        {
            VisibleLayers();
            // Each single-slot preview must sample both layer columns.
            // A solid triangle only gains extra edge colors when rescaled.
            mesh.uv = mesh.vertices.Select(v => (Vector2)v).ToArray();
            var keys = originals.Select(MergeUseCapture.StockKey).ToArray();
            var scenes = UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount;
            var beforeDirty = root.scene.isDirty;
            var targetPlatform = PlatformAlphaSamplingPolicy.DesktopTarget;
            var planned = MergePreview.Compute(settings, targetPlatform);
            var use = planned.NativeSlots.First();
            Texture2D before, after;
            using (var preview = MaterialAppearance.Capture(settings, targetPlatform, use))
            {
                Assert.That(preview.Refusal, Is.Null);
                before = preview.Before;
                after = preview.After;
                Assert.That(after, Is.Not.SameAs(before));
                var pixels = before.GetPixels32();
                Assert.That(pixels.Distinct().Count(), Is.GreaterThan(2));
                Assert.That(pixels.Any(p => p.r > p.b), Is.True, "The red second layer must be visible.");
                Assert.That(pixels.Any(p => p.b > p.r), Is.True, "The blue third layer must be visible.");
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(pixels, after.GetPixels32()),
                    Is.LessThanOrEqualTo(1));
            }
            Assert.That(before == null && after == null, Is.True);
            Assert.That(UnityEditor.SceneManagement.EditorSceneManager.previewSceneCount, Is.EqualTo(scenes));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            Assert.That(originals.Select(MergeUseCapture.StockKey), Is.EqualTo(keys));
            Assert.That(root.scene.isDirty, Is.EqualTo(beforeDirty));
            Consent("\"_foldStaticLayers\":false");
            using var stale = MaterialAppearance.Capture(settings, targetPlatform, use);
            Assert.That(stale.Refusal, Does.Contain("Refresh"));
            Assert.That(stale.After, Is.Null);
        }

        [Test]
        public void NativeMaskUsesTheSmallestRepeatSafeUvFootprint()
        {
            Consent(Maps);
            Shadows();
            var output = RenderAndBuild("parameter map");
            var result = (Texture2D)output.GetTexture(Shadow);
            Assert.That(output.GetFloat("_ShadowStrength"), Is.EqualTo(1));
            Assert.That(result.width, Is.EqualTo(4));
            Assert.That(result.height, Is.EqualTo(1));
            Assert.That(result.mipmapCount, Is.EqualTo(1));
            Assert.That(result.GetPixelBilinear(.25f, .5f).r, Is.Zero);
            Assert.That(result.GetPixelBilinear(.75f, .5f).r, Is.EqualTo(1));
            Assert.That(originals[0].GetTexture(Shadow), Is.Null);
        }

        [Test]
        public void AThirdStrengthCannotVetoAnIndependentPair()
        {
            Consent(Maps);
            Shadows();
            var third = scope.Track(new Material(originals[1]));
            third.SetFloat("_ShadowStrength", .7f);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 3, 4, 5 }, 2);
            renderer.sharedMaterials = new[] { originals[0], originals[1], third };
            var plan = Plan();
            Apply(plan);
            Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(2), string.Join(" ", plan.Lines));
            Assert.That(renderer.sharedMaterials.Count(m => m.GetTexture(Shadow) != null), Is.EqualTo(2));
            Assert.That(third.GetTexture(Shadow), Is.Null);
        }

        [TestCase("work", "added shader work")]
        [TestCase("budget", "parameter map budget")]
        [TestCase("safe", "Safe")]
        [TestCase("missing", "UV0")]
        [TestCase("seam", "UV0")]
        [TestCase("block", "_MainTex_ST")]
        [TestCase("overlap", "UV0")]
        [TestCase("parallax", "parallax")]
        [TestCase("curve", "_MainTex_ST")]
        public void RefusesUnprovedUvOrConsent(string obstacle, string reason)
        {
            Consent(Maps);
            Shadows();
            switch (obstacle)
            {
                case "work": Consent("\"_allowNativeShaderWork\":false"); break;
                case "seam":
                    mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.zero, Vector2.right, Vector2.one, Vector2.right };
                    break;
                case "block":
                    var block = new MaterialPropertyBlock();
                    block.SetVector("_MainTex_ST", new Vector4(1, 1, .5f, 0));
                    renderer.SetPropertyBlock(block);
                    break;
                case "budget": Consent("\"_parameterMemoryMegabytes\":0"); break;
                case "safe": Consent("\"_normalizationQuality\":0"); break;
                case "missing": mesh.uv = null; break;
                case "overlap": mesh.uv = new Vector2[6]; break;
                case "parallax": foreach (var m in originals) m.SetFloat("_UseParallax", 1); break;
                case "curve": Animate("_MainTex_ST.x"); break;
            }
            Kept(reason);
        }

        [Test]
        public void NumericalShadowWinsOverNewStorageForTheSameDraw()
        {
            Consent(Maps + ",\"_maskToleranceSteps\":130");
            Shadows();
            var plan = Plan();
            Apply(plan);
            Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.GetFloat("_ShadowStrength"), Is.EqualTo(.5f));
            Assert.That(renderer.sharedMaterial.GetTexture(Shadow), Is.Null);
            Assert.That(plan.Selection.ParameterBytes, Is.Zero);
        }

        [Test]
        public void PaletteDoesNotShareOneRendererWithAnAtlasRewrite()
        {
            Consent(Maps + ",\"_atlasingEnabled\":true,\"_selectionObjective\":1");
            Shadows();
            scope.EnsureTempFolder();
            mesh.subMeshCount = 5;
            var slots = originals.ToList();
            for (int i = 2; i < 5; i++)
            {
                mesh.SetTriangles(new[] { 0, 1, 2 }, i);
                var material = scope.Track(new Material(originals[0].shader));
                var pixels = Enumerable.Repeat(new Color32(50, (byte)i, 90, 220), 64 * 64).ToArray();
                material.SetTexture("_MainTex", TestTextureImport.WritePng("Assets/AmuseTests_NativeMaps/p" + i + ".png",
                    64, 64, pixels, importer => importer.textureCompression = TextureImporterCompression.Uncompressed));
                slots.Add(material);
            }
            renderer.sharedMaterials = slots.ToArray();
            var targetPlatform = PlatformAlphaSamplingPolicy.DesktopTarget;
            var atlas = AtlasPreview.Compute(settings, targetPlatform, AtlasBudgetLimits.Provider());
            Assert.That(atlas.AtlasedSlotCount, Is.EqualTo(3));
            Assert.That(MergePreview.Compute(settings, targetPlatform).MergedSlotCount, Is.EqualTo(3));
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var context = AvatarProcessor.ProcessAvatar(root, AtlasEndToEndTests.AtlasEndToEndPlatform.Instance);
            var state = context.GetState<AmusePlatformFinishState>();
            owned.UnionWith(state.AmuseOwnedObjects);
            Assert.That(context.Successful, Is.True);
            Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(3));
            Assert.That(state.NativeAddedBytes, Is.Zero);
            Assert.That(renderer.sharedMaterials.Take(2), Is.EqualTo(originals));
        }

        [Test]
        public void ParameterSublimitIsInsideTheRemainingAvatarBudgetAndLateUvsAbort()
        {
            Consent(Maps);
            Shadows();
            Assert.That(Plan(1048576).Selection.Indices, Is.Empty);
            var plan = Plan();
            Assert.That(plan.Selection.ParameterBytes, Is.EqualTo(4));
            mesh.uv = new Vector2[6];
            Assert.Throws<InvalidOperationException>(() => Apply(plan));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        private Texture2D Image(byte r, byte g, byte a = 255)
        {
            var texture = scope.Track(new Texture2D(2, 2, TextureFormat.RGBA32, true, true));
            texture.SetPixels32(Enumerable.Repeat(new Color32(r, g, 18, a), 4).ToArray());
            texture.SetPixels32(new[] { new Color32((byte)(255-r), (byte)(255-g), 18, a) }, 1);
            texture.Apply(false);
            return texture;
        }

        private void Masks(string guid = PoiyomiSourceAttestation.TenZeroMainShaderGuid, bool reuse = false)
        {
            Consent("\"_packNativeChannels\":true");
            Slots((m, i) =>
            {
                m.SetFloat("_ShadowMaskType", 0);
                foreach (var keyword in m.shaderKeywords)
                    if (keyword.StartsWith("_LIGHTINGMODE_", StringComparison.Ordinal)) m.DisableKeyword(keyword);
                m.SetFloat("_LightingMode", 1);
                m.SetFloat("_ShadingEnabled", 1);
                m.EnableKeyword("VIGNETTE_MASKED");
                m.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
                m.SetFloat("_Matcap2Enable", 1);
                m.SetColor("_Matcap2Color", Color.red);
                m.SetFloat("_Matcap2Mixed", 1);
                m.EnableKeyword("COLOR_GRADING_HDR_3D");
                m.SetFloat("_Matcap2MaskChannel", 1);
                m.SetTexture(Shadow, Image(33, reuse ? (byte)82 : (byte)i, 101));
                m.SetTexture(Matcap, Image((byte)i, 82, 101));
            }, guid);
        }

        [TestCase(PoiyomiSourceAttestation.TenZeroMainShaderGuid)]
        [TestCase(PoiyomiSourceAttestation.CanonicalShaderGuid)]
        public void PacksOnlyTheTwoReviewedChannelsAtEveryMip(string guid)
        {
            Masks(guid);
            var output = RenderAndBuild("pack");
            var result = (Texture2D)output.GetTexture(Shadow);
            Assert.That(output.GetTexture(Matcap), Is.SameAs(result));
            Assert.That(result.GetPixels32()[0], Is.EqualTo(new Color32(33, 82, 18, 101)));
            Assert.That(result.GetPixels32(1)[0], Is.EqualTo(new Color32(222, 173, 18, 101)));
            Assert.That(((Texture2D)originals[0].GetTexture(Shadow)).GetPixels32()[0].g, Is.Zero);
        }

        [TestCase(PoiyomiSourceAttestation.TenZeroMainShaderGuid)]
        [TestCase(PoiyomiSourceAttestation.CanonicalShaderGuid)]
        public void IgnoresUnusedBlueAndReusesTheLaterMatchingMask(string guid)
        {
            Masks(guid);
            var existing = Image(33, 82, 101);
            existing.SetPixels32(Enumerable.Repeat(new Color32(33, 82, 93, 101), 4).ToArray());
            existing.SetPixels32(new[] { new Color32(222, 173, 77, 101) }, 1);
            existing.Apply(false);
            originals[1].SetTexture(Matcap, existing);
            var plan = Plan(1048576);
            Assert.That(plan.Selection.DirectSlots, Is.EqualTo(1), string.Join(" ", plan.Lines));
            Apply(plan);
            foreach (var material in renderer.sharedMaterials)
            {
                Assert.That(material.GetTexture(Shadow), Is.SameAs(existing));
                Assert.That(material.GetTexture(Matcap), Is.SameAs(existing));
            }
            Assert.That(owned.OfType<Texture2D>(), Is.Empty);
        }

        [Test]
        public void CannotLoseStreamingEvenWhenOrdinaryRecompressionIsAllowed()
        {
            Masks();
            Consent("\"_allowStreamingLoss\":true,\"_allowRecompression\":true");
            foreach (var m in originals)
            {
                using var data = new SerializedObject(m.GetTexture(Matcap));
                data.FindProperty("m_StreamingMipmaps").boolValue = true;
                data.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(((Texture2D)m.GetTexture(Matcap)).streamingMipmaps, Is.True);
            }
            Kept("streaming");
        }

        [Test]
        public void LatePackingPermissionRevocationDoesNotCommitPreparedCopies()
        {
            Masks();
            var consent = MaterialSelection.Inputs(settings);
            var plan = Plan();
            Assert.That(plan.AddedBytes, Is.EqualTo(20));
            Consent("\"_packNativeChannels\":false");
            Assert.Throws<InvalidOperationException>(() => plan.Apply(root, VRChatPlatformAnimatorBindings.Instance,
                owned, () => consent == MaterialSelection.Inputs(settings)));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        [TestCase("keywords", "unreviewed shadow")]
        [TestCase("alpha", "alpha")]
        [TestCase("selector", "channel")]
        [TestCase("smoothness", "smoothness")]
        [TestCase("sampler", "sampler")]
        [TestCase("curve", "_Matcap2MaskChannel")]
        public void RejectsUnprovedPacking(string obstacle, string reason)
        {
            Masks();
            foreach (var m in originals)
            {
                var t = (Texture2D)m.GetTexture(Matcap);
                switch (obstacle)
                {
                    case "keywords": m.EnableKeyword("_LIGHTINGMODE_FLAT"); break;
                    case "alpha": t.SetPixel(0, 0, Color.clear, 1); t.Apply(false); break;
                    case "selector": m.SetFloat("_Matcap2MaskChannel", 0); break;
                    case "smoothness": m.SetFloat("_Matcap2MaskSmoothnessChannel", 0); break;
                    case "sampler": t.wrapMode = TextureWrapMode.Clamp; break;
                }
            }
            if (obstacle == "curve") Animate("_Matcap2MaskChannel");
            Kept(reason);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ChargesRetainedInputsAndReusesExistingChannelsBeforeAllocating(bool reuse)
        {
            Masks(reuse: reuse);
            var retained = (Texture2D)originals[0].GetTexture(Shadow);
            foreach (var m in originals) m.SetTexture("_MainTex", retained);
            var plan = Plan(1048576 - (reuse ? 0 : 20));
            Assert.That(plan.AddedBytes, Is.EqualTo(reuse ? 0 : 20));
            Apply(plan);
            Assert.That(renderer.sharedMaterials.Distinct().Count(), Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.GetTexture(Matcap), Is.SameAs(renderer.sharedMaterial.GetTexture(Shadow)));
            Assert.That(owned.OfType<Texture2D>().Count(), Is.EqualTo(reuse ? 0 : 1));
            Assert.That(retained.GetPixels32()[0].g, Is.EqualTo(reuse ? 82 : 0));
        }

        [Test]
        public void LateSecondaryMipChangeRollsBackPreparedOutputs()
        {
            Masks();
            var plan = Plan();
            var t = (Texture2D)originals[1].GetTexture(Matcap);
            t.SetPixel(0, 0, Color.red, 1);
            t.Apply(false);
            Assert.Throws<InvalidOperationException>(() => Apply(plan));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        private void Layers()
        {
            Consent("\"_simplifyStaticEffects\":true");
            Slots((m, i) =>
            {
                m.SetFloat("_UseMain2ndTex", 1);
                m.SetColor("_Color2nd", i == 0 ? Color.red : Color.blue);
                m.SetTexture("_Main2ndTex", Image((byte)i, 200, 0));
            });
        }

        [Test]
        public void RemovesTransparentStaticLayerWithoutChangingBaseOrFallback()
        {
            Layers();
            var output = RenderAndBuild("_UseMain2ndTex");
            Assert.That(output.GetFloat("_UseMain2ndTex"), Is.Zero);
            Assert.That(output.GetTexture("_Main2ndTex"), Is.Null);
            Assert.That(output.GetColor("_Color"), Is.EqualTo(originals[0].GetColor("_Color")));
        }

        [Test]
        public void SimplificationCanSaveWorkWithoutMergingOrChangingAnUnrelatedWriter()
        {
            Layers();
            renderer.sharedMaterials = new[] { originals[0] };
            mesh.subMeshCount = 1;
            Consent("\"_materialMergingEnabled\":false");
            Animate("_BacklightColor.r");
            var plan = Plan();
            Apply(plan);
            Assert.That(renderer.sharedMaterial.GetFloat("_UseMain2ndTex"), Is.Zero, string.Join(" ", plan.Lines));
            Assert.That(originals[0].GetFloat("_UseMain2ndTex"), Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void ProjectsActualSimplificationAgainstAlreadyDisabledStock(bool layer, bool strict)
        {
            Consent("\"_simplifyStaticEffects\":true");
            Slots((m, i) =>
            {
                if (strict) m.SetOverrideTag("VRCFallback", "toonstandard");
                m.SetFloat(layer ? "_UseMain2ndTex" : "_UseBacklight", i);
                m.SetColor("_BacklightColor", Color.black);
                if (layer && i == 1) m.SetTexture("_Main2ndTex", Image(100, 50, 0));
            });
            Assert.That(Plan().Selection.DirectSlots, Is.EqualTo(1));
            RenderAndBuild(layer ? "_UseMain2ndTex" : "_UseBacklight");
        }

        private void VisibleLayers(bool permit = true)
        {
            if (permit) Consent("\"_foldStaticLayers\":true");
            var main = Image(81, 140);
            Slots((m, i) =>
            {
                m.SetOverrideTag("VRCFallback", "toonstandard");
                m.SetTexture("_MainTex", main);
                m.SetColor("_Color", new Color(1, 1, 1, .6f));
                var red = new Color32(230, 0, 0, 196);
                var blue = new Color32(0, 0, 210, 175);
                var clear = new Color32(0, 0, 0, 0);
                var second = Image(0, 0);
                var third = Image(0, 0);
                second.filterMode = third.filterMode = FilterMode.Point;
                second.anisoLevel = third.anisoLevel = 0;
                second.SetPixels32(new[] { red, clear, red, clear });
                third.SetPixels32(new[] { clear, blue, clear, blue });
                second.SetPixels32(new[] { clear }, 1);
                third.SetPixels32(new[] { new Color32(9, 21, 87, 111) }, 1);
                second.Apply(false);
                third.Apply(false);
                m.SetFloat("_UseMain2ndTex", 1);
                m.SetFloat("_UseMain3rdTex", 1);
                m.SetTexture("_Main2ndTex", second);
                m.SetTexture("_Main3rdTex", third);
            });
        }

        [Test]
        public void TwoVisibleLitLayersFoldIntoTheExistingSecondSlotWithFallbackIntact()
        {
            VisibleLayers();
            var output = RenderAndBuild("fold");
            Assert.That(output.GetTexture("_MainTex"), Is.SameAs(originals[0].GetTexture("_MainTex")));
            Assert.That(output.GetColor("_Color"), Is.EqualTo(originals[0].GetColor("_Color")));
            Assert.That(output.GetTag("VRCFallback", false), Is.EqualTo("toonstandard"));
            Assert.That(output.GetFloat("_UseMain3rdTex"), Is.Zero);
            Assert.That(output.GetTexture("_Main3rdTex"), Is.Null);
            var result = (Texture2D)output.GetTexture("_Main2ndTex");
            Assert.That(result.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(result.GetPixels32()[0], Is.EqualTo(new Color32(230, 0, 0, 196)));
            Assert.That(result.GetPixels32()[1], Is.EqualTo(new Color32(0, 0, 210, 175)));
            Assert.That(result.GetPixels32(1)[0], Is.EqualTo(new Color32(9, 21, 87, 111)));
            Assert.That(((Texture2D)originals[0].GetTexture("_Main2ndTex")).GetPixels32()[1].a, Is.Zero);
        }

        [TestCase("_Color2nd.a", "_Color2nd")]
        [TestCase("_UseMain3rdTex", "_UseMain3rdTex")]
        [TestCase("_Main3rdTex_ST.x", "_Main3rdTex_ST")]
        [TestCase("_Main3rdEnableLighting", "_Main3rdEnableLighting")]
        [TestCase("object", "_Main3rdTex")]
        [TestCase("block", "_Main2ndTex_ST")]
        [TestCase("missing", "UV0")]
        [TestCase("overlap", "overlap")]
        [TestCase("filter", "point")]
        [TestCase("weight", "lighting")]
        [TestCase("unapplied", "UnverifiedMip")]
        [TestCase("fallback", "fallback")]
        public void RefusesUnprovedVisibleLayerFold(string input, string reason)
        {
            VisibleLayers();
            if (input.StartsWith("_", StringComparison.Ordinal)) Animate(input);
            if (input == "missing") mesh.uv = null;
            if (input == "block")
            {
                var block = new MaterialPropertyBlock();
                block.SetVector("_Main2ndTex_ST", new Vector4(1, 1, .5f, 0));
                renderer.SetPropertyBlock(block);
            }
            if (input == "object")
            {
                var clip = scope.Track(new AnimationClip { name = "Third texture" });
                var binding = EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "material._Main3rdTex");
                AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
                {
                    new ObjectReferenceKeyframe { time = 1, value = Texture2D.whiteTexture }
                });
                scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
            }
            foreach (var m in originals)
            {
                var second = (Texture2D)m.GetTexture("_Main2ndTex");
                switch (input)
                {
                    case "overlap": second.SetPixel(0, 0, Color.red, 1); second.Apply(false); break;
                    case "filter": second.filterMode = FilterMode.Bilinear; break;
                    case "weight": m.SetFloat("_Main3rdEnableLighting", .5f); break;
                    case "unapplied": second.SetPixel(0, 0, Color.blue); break;
                    case "fallback": m.SetOverrideTag("VRCFallback", "Custom"); break;
                }
            }
            Kept(reason);
        }

        [Test]
        public void LiveLayerWriterAddedAfterPlanningAbortsEveryAssignment()
        {
            VisibleLayers();
            var plan = Plan();
            Assert.That(plan.Selection.DirectSlots, Is.EqualTo(1));
            Animate("_Color3rd.a");
            Assert.Throws<InvalidOperationException>(() => Apply(plan));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        [Test]
        public void PriorPermissionsDoNotFoldAndLateThirdLayerChangesAbort()
        {
            VisibleLayers(false);
            Consent("\"_simplifyStaticEffects\":true,\"_bakeNativeTextures\":true,\"_normalizeExact\":true");
            Apply(Plan());
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Consent("\"_foldStaticLayers\":true");
            var plan = Plan();
            Assert.That(plan.AddedBytes, Is.EqualTo(20));
            var third = (Texture2D)originals[1].GetTexture("_Main3rdTex");
            third.SetPixel(0, 0, Color.red, 1);
            third.Apply(false);
            Assert.Throws<InvalidOperationException>(() => Apply(plan));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(owned, Is.Empty);
        }

        [TestCase("curve", "_Color2nd")]
        [TestCase("dissolve", "dissolve")]
        [TestCase("mip", "alpha")]
        public void LayerRemovalRequiresAllStatesAndAllMips(string obstacle, string reason)
        {
            Layers();
            if (obstacle == "curve") Animate("_Color2nd.a");
            foreach (var m in originals)
            {
                if (obstacle == "dissolve") m.SetVector("_Main2ndDissolveParams", Vector4.one);
                if (obstacle != "mip") continue;
                var t = (Texture2D)m.GetTexture("_Main2ndTex");
                t.SetPixel(0, 0, Color.white, 1);
                t.Apply(false);
            }
            Kept(reason);
        }

        [TestCase(false, 2, 64, 1)]
        [TestCase(true, 0, 64, 1)]
        [TestCase(true, 2, 1, 1)]
        [TestCase(true, 2, 64, 0)]
        public void ApproximateRemovalNeedsIndependentPermissionAndAnAdequateLimit(bool allow, int quality, int steps, int enabled)
        {
            Consent("\"_simplifyStaticEffects\":true,\"_allowApproximateRemoval\":" + (allow ? "true" : "false") +
                ",\"_normalizationQuality\":" + quality + ",\"_displayToleranceSteps\":" + steps);
            Slots((m, i) =>
            {
                m.SetFloat("_UseBacklight", 1);
                m.SetColor("_BacklightColor", new Color(.02f + i * .005f, .01f, 0, 1));
            });
            var plan = Plan();
            Apply(plan);
            Assert.That(renderer.sharedMaterial.GetFloat("_UseBacklight"), Is.EqualTo(enabled), string.Join(" ", plan.Lines));
            if (enabled == 0) Assert.That(string.Join(" ", plan.Lines), Does.Contain("approximate").IgnoreCase);
        }
    }
}
