using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// A real build over an unlocked Poiyomi Toon 10.0 cutout
    /// material: the production selection, capture, 10.0 alpha frontend,
    /// separation, 10.0 opaque conversion, and apply. The quad renders
    /// the same before and after (2026-12-18 Poiyomi 10.0 alpha review,
    /// docs/decisions.md "Attestation").
    /// </summary>
    public sealed class Poiyomi100AlphaSeparationEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_Poiyomi100Alpha";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void SetUp()
        {
            _filteringPin = new AnisotropicFilteringPin();
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            _filteringPin.Dispose();
            _scope.TearDown();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        /// <summary>
        /// An 8 by 8 point-sampled texture: the left half is opaque, the
        /// right half has alpha zero, so the cutout discards it.
        /// </summary>
        private static Texture2D ImportCutoutTexture(byte alpha = 255, bool streaming = false)
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] = new Color32(
                        (byte)(150 + 10 * x), (byte)(60 + 20 * y), 90,
                        (byte)(x < 4 ? alpha : 0));
                }
            }

            return TestTextureImport.WritePng(
                TempFolder + "/ten_zero_cutout.png", 8, 8, pixels,
                importer =>
                {
                    importer.mipmapEnabled = streaming;
                    importer.isReadable = false;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Point;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.mipMapBias = 0f;
                    importer.anisoLevel = 1;
                    importer.streamingMipmaps = streaming;
                });
        }

        /// <summary>
        /// A unit quad of two triangles facing the camera. Triangle 0
        /// samples only the opaque half; triangle 1 crosses into the
        /// discarded half.
        /// </summary>
        private static Mesh NewQuad()
        {
            var mesh = new Mesh { name = "amuse ten zero quad" };
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            };
            mesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back,
            };
            mesh.tangents = new[]
            {
                new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f),
                new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f),
            };
            mesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.95f),
                new Vector2(0.95f, 0.95f),
            };
            mesh.SetIndices(
                new[] { 0, 2, 1, 1, 2, 3 }, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int MaxChannelDifference(Color32[] a, Color32[] b)
        {
            Assert.That(b.Length, Is.EqualTo(a.Length));
            var max = 0;
            for (var i = 0; i < a.Length; i++)
            {
                max = Math.Max(max, Math.Abs(a[i].r - b[i].r));
                max = Math.Max(max, Math.Abs(a[i].g - b[i].g));
                max = Math.Max(max, Math.Abs(a[i].b - b[i].b));
                max = Math.Max(max, Math.Abs(a[i].a - b[i].a));
            }

            return max;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATenZeroCutoutQuadSeparatesAndRendersTheSame(bool earlyZ)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE ten zero cutout end to end");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            var harness = new PoiyomiRenderHarness(128);
            try
            {
                var material = _scope.Track(new Material(
                    Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
                Poiyomi100OpaqueConversionTests.ApplyPreset(material, 1);
                material.SetFloat("_RenderingEarlyZEnabled", earlyZ ? 1f : 0f);
                material.SetTexture("_MainTex", ImportCutoutTexture());
                material.SetColor("_Color", Color.white);
                var mesh = _scope.Track(NewQuad());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, material);

                harness.Render(new[] { material }, mesh);
                var before = harness.Render(new[] { material }, mesh);
                var background = harness.Render(
                    new[] { material }, _scope.Track(new Mesh()));

                if (earlyZ)
                {
                    // With Equal the color pass needs the depth prepass.
                    // This comparison fails if the fixture never draws EarlyZ.
                    var probe = _scope.Track(new Material(material));
                    probe.SetFloat("_ZTest", (float)CompareFunction.Equal);
                    var withDepth = harness.Render(new[] { probe }, mesh);
                    probe.SetFloat("_RenderingEarlyZEnabled", 0f);
                    var withoutDepth = harness.Render(new[] { probe }, mesh);
                    Assert.That(MaxChannelDifference(withDepth, withoutDepth), Is.GreaterThan(16));
                }

                BuildContext context;
                using (new AlphaSeparationApplyTests.ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root,
                        AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1));
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason != AlphaSeparationSlotRefusal.None)
                    {
                        Assert.That(
                            state.SlotRefusalCount(reason), Is.Zero,
                            "unexpected refusal " + reason);
                    }
                }

                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the opaque-half triangle is the one candidate");
                Assert.That(state.Separation, Is.Not.Null);
                Assert.That(state.Separation.CreatedClones, Has.Count.EqualTo(1));
                var clone = state.Separation.OpaqueBySource[material];
                Assert.That(material.GetFloat("_RenderingEarlyZEnabled"), Is.EqualTo(earlyZ ? 1f : 0f));
                Assert.That(clone.shader, Is.SameAs(material.shader));
                Assert.That(
                    Poiyomi100OpaqueConversion.TryFindNonCanonicalFact(
                        clone, out var fact),
                    Is.False,
                    "the clone carries the 10.0 recipe, first miss: " + fact);

                var built = renderer.sharedMesh;
                Assert.That(built, Is.Not.SameAs(mesh));
                Assert.That(built.subMeshCount, Is.EqualTo(2));
                Assert.That(
                    renderer.sharedMaterials,
                    Is.EqualTo(new[] { material, clone }));
                Assert.That(built.GetIndices(1).Length, Is.EqualTo(3),
                    "the moved submesh holds the one proven triangle");
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));

                harness.Render(renderer.sharedMaterials, built);
                var after = harness.Render(renderer.sharedMaterials, built);

                Assert.That(
                    MaxChannelDifference(before, background),
                    Is.GreaterThan(16),
                    "fixture precondition: the quad must be in the frame");
                Assert.That(
                    MaxChannelDifference(before, after),
                    Is.LessThanOrEqualTo(1),
                    "the separated quad must render as the source");
            }
            finally
            {
                harness.Dispose();
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 50: output alpha one need not be the earlier RGB multiplier. ---
        [TestCase(3)]
        [TestCase(1)]
        public void PremultiplicationSurvivesForceOpaqueAndCutout(int preset)
        {
            using var harness = new PoiyomiRenderHarness(128);
            var source = _scope.Track(new Material(
                Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
            Poiyomi100OpaqueConversionTests.ApplyPreset(source, preset);
            var mesh = _scope.Track(NewQuad());
            if (preset == 3)
            {
                source.SetFloat("_AlphaForceOpaque", 1f);
                source.SetColor("_Color", new Color(0.7f, 0.2f, 0.5f, 0.5f));
            }
            else
            {
                source.SetFloat("_AlphaPremultiply", 1f);
                source.SetFloat("_Cutoff", 0.25f);
                source.SetTexture("_MainTex", ImportCutoutTexture(160));
                // Only compare the surviving, above-cutoff triangle.
                mesh.SetIndices(new[] { 0, 2, 1 }, MeshTopology.Triangles, 0);
            }

            Assert.That(source.GetFloat("_AlphaPremultiply"), Is.EqualTo(1f));
            harness.Render(source, mesh);
            var before = harness.Render(source, mesh);
            var probe = _scope.Track(new Material(source));
            probe.SetFloat("_AlphaPremultiply", 0f);
            Assert.That(MaxChannelDifference(before, harness.Render(probe, mesh)),
                Is.GreaterThan(12), "the fixture must see premultiplication");
            var clone = _scope.Track(Poiyomi100OpaqueConversion.PrepareCanonicalOpaqueClone(source));
            Assert.That(MaxChannelDifference(before, harness.Render(clone, mesh)),
                Is.LessThanOrEqualTo(1));
        }

        // --- Falsifier 51: ForwardAdd loses light under a sub-unit boost. ---
        [TestCase("material", 0f, 3, false)]
        [TestCase("wide", 0f, 3, false)]
        [TestCase("indexed", 0.5f, 3, false)]
        [TestCase("curve", 0f, 3, false)]
        [TestCase("curve", 10f, 3, true)]
        [TestCase("curve", 0f, 2, true)]
        [TestCase("indexed", 1f, 3, true)]
        [TestCase("curve", 2f, 3, true)]
        [TestCase("nonmax", 0f, 3, true)]
        [TestCase("maxBlock", 0f, 3, false)]
        // --- Falsifier 57: an appended slot does not inherit the indexed block. ---
        [TestCase("splitWide", 1f, 3, true)]
        [TestCase("splitIndex", 1f, 3, false)]
        [TestCase("splitPremultiply", 1f, 1, false)]
        [TestCase("splitPremultiplyWide", 1f, 1, true)]
        // --- Falsifier 62: the indexed mode hides a normalization change. ---
        [TestCase("splitMode", 0f, 3, false)]
        [TestCase("splitModeWide", 0f, 3, true)]
        // --- Falsifier 63: a split unmasks renderer-wide animation. ---
        [TestCase("splitPremultiplyMasked", 1f, 1, false)]
        [TestCase("splitPremultiplySame", 1f, 1, true)]
        [TestCase("splitAnimatedMax", 1f, 1, false)]
        [TestCase("splitAnimatedBoost", 1f, 1, false)]
        // --- Falsifier 69: a converted split loses ordinary shader inputs. ---
        [TestCase("splitLighting", 1f, 1, false)]
        [TestCase("splitTint", 1f, 1, false)]
        [TestCase("splitTexture", 1f, 1, false)]
        [TestCase("splitTextureST", 1f, 1, false)]
        [TestCase("splitLightingCurve", 1f, 1, false)]
        [TestCase("splitLightingSame", 1f, 1, true)]
        // --- Falsifier 73: shader-space disagreement after losing the indexed store. ---
        [TestCase("splitGamma", 1f, 1, false)]
        [TestCase("splitHdr", 1f, 1, false)]
        [TestCase("splitHdrRaw", 1f, 1, true)]
        [TestCase("splitTransformX", 1f, 1, false)]
        [TestCase("splitTransformXY", 1f, 1, true)]
        [TestCase("splitTransformLate", 1f, 1, false)]
        public void ForwardAddReadsOnlyTheRelevantEffectiveBoost(
            string store, float boost, int preset, bool converts)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE ten zero light");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            UnityEditor.Animations.AnimatorController controller = null;
            try
            {
                var split = store.StartsWith("split", StringComparison.Ordinal);
                // The streaming path compares the raw alpha with the
                // cutoff. The non-streaming GPU path checks exact 255.
                if (split && preset == 1)
                {
                    var policy = new SerializedObject(
                        root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                    policy.FindProperty("_cutoutPreserveTransparencyMaxMipLevel").intValue = 0;
                    policy.ApplyModifiedPropertiesWithoutUndo();
                }
                var splitTexture = !split ? null : preset == 1
                    ? ImportCutoutTexture(160, true) : ImportCutoutTexture();
                var material = _scope.Track(new Material(
                    Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
                Poiyomi100OpaqueConversionTests.ApplyPreset(material, preset);
                Assert.That(material.GetFloat("_AddBlendOp"), Is.EqualTo(4f));
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", _scope.Track(NewQuad()), material);
                const string property = "_AlphaBoostFA";
                if (split)
                {
                    material.SetTexture("_MainTex", splitTexture);
                    material.SetColor("_Color", Color.white);
                    if (preset == 3) material.SetFloat(property, 0f);
                }
                if (store == "nonmax" || store == "maxBlock") material.SetFloat("_AddBlendOp", 0f);
                if (store == "curve" || store == "nonmax")
                {
                    var clip = _scope.Track(new AnimationClip());
                    clip.SetCurve("body", typeof(SkinnedMeshRenderer), "material." + property,
                        AnimationCurve.Constant(0f, 1f, boost));
                    controller = _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "boost", clip));
                }
                else if (store == "material")
                {
                    material.SetFloat(property, boost);
                    Assert.That(material.GetFloat(property), Is.EqualTo(boost));
                }
                else
                {
                    var block = new MaterialPropertyBlock();
                    block.SetFloat(store.StartsWith("splitPremultiply", StringComparison.Ordinal)
                        ? "_AlphaPremultiply" : property, boost);
                    if (store == "maxBlock") block.SetFloat("_AddBlendOp", 4f);
                    if (store == "splitMode" || store == "splitModeWide")
                    {
                        material.SetFloat("_Mode", 2f);
                        block.SetFloat("_Mode", 3f);
                    }
                    if (store == "splitLighting") block.SetFloat("_LightingMinLightBrightness", 0.5f);
                    if (store == "splitTint") block.SetColor("_Color", Color.red);
                    if (store == "splitTexture") block.SetTexture("_BumpMap", Texture2D.normalTexture);
                    if (store == "splitTextureST") block.SetVector("_BumpMap_ST", new Vector4(2f, 1f, 0f, 0f));
                    if (store == "splitGamma")
                    {
                        material.SetFloat("_ClothMetallic", 0.5f);
                        block.SetFloat("_ClothMetallic", 0.5f);
                    }
                    if (store == "splitHdr" || store == "splitHdrRaw")
                    {
                        var tint = new Color(0.5f, 0.5f, 0.5f, 1f);
                        material.SetColor("_EmissionColor", tint);
                        if (store == "splitHdr") block.SetColor("_EmissionColor", tint);
                        else block.SetVector("_EmissionColor", tint);
                    }
                    if (store.StartsWith("splitTransform", StringComparison.Ordinal))
                    {
                        var clip = _scope.Track(new AnimationClip());
                        foreach (var axis in store == "splitTransformX" ? "x" : "xy")
                            clip.SetCurve("body", typeof(SkinnedMeshRenderer), "material._MainTex_ST." + axis,
                                AnimationCurve.Constant(0f, 1f, 1f));
                        controller = _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "transform", clip));
                    }
                    if (store == "splitLightingCurve" || store == "splitLightingSame")
                    {
                        const string lighting = "_LightingMinLightBrightness";
                        material.SetFloat(lighting, 0f);
                        var clip = _scope.Track(new AnimationClip());
                        clip.SetCurve("body", typeof(SkinnedMeshRenderer), "material." + lighting,
                            AnimationCurve.Constant(0f, 1f, converts ? 0f : 0.5f));
                        controller = _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "lighting", clip));
                    }
                    if (store == "splitPremultiplyMasked" || store == "splitPremultiplySame" ||
                        store == "splitAnimatedMax" || store == "splitAnimatedBoost")
                    {
                        var operation = store == "splitAnimatedMax";
                        var animated = operation ? "_AddBlendOp" :
                            store == "splitAnimatedBoost" ? property : "_AlphaPremultiply";
                        material.SetFloat(animated, operation ? 0f : 1f);
                        if (operation) material.SetFloat(property, 0f);
                        var clip = _scope.Track(new AnimationClip());
                        clip.SetCurve("body", typeof(SkinnedMeshRenderer), "material." + animated,
                            AnimationCurve.Constant(0f, 1f, operation ? 4f : converts ? 1f : 0f));
                        controller = _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "masked", clip));
                    }
                    if (store == "wide" || store.EndsWith("Wide", StringComparison.Ordinal)) renderer.SetPropertyBlock(block);
                    else renderer.SetPropertyBlock(block, 0);
                }

                using var capture = new AlphaSeparationApplyTests.ProductionCaptureScope();
                using var probe = new AlphaSeparationApplyTests.ProbeScope(_ =>
                {
                    if (store != "splitTransformLate") return;
                    foreach (var committed in AlphaSeparationTestLifecycle.CommittedClips(root))
                        committed.SetCurve("body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.y", null);
                });
                var context = AvatarProcessor.ProcessAvatar(
                    root, AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                var candidates = split ? 1 : 2;
                Assert.That(state.OpaqueCandidateTriangleCount, Is.EqualTo(candidates));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(converts ? candidates : 0));
                if (!converts)
                {
                    Assert.That(renderer.sharedMaterial, Is.SameAs(material));
                    var refusal = store == "splitTransformLate"
                        ? AlphaSeparationSlotRefusal.RuntimeMaterialValueNotMapped
                        : store == "curve" || split ? AlphaSeparationSlotRefusal.ConversionStateNotAdmitted
                        : AlphaSeparationSlotRefusal.OpaqueConversionRefused;
                    Assert.That(state.SlotRefusalCount(refusal), Is.EqualTo(1));
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ForwardAddBoostControlsTheExtraLightOnlyAfterNormalization()
        {
            using var harness = new PoiyomiRenderHarness(128);
            var source = _scope.Track(new Material(
                Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
            Poiyomi100OpaqueConversionTests.ApplyPreset(source, 3);
            source.SetFloat("_LightingMode", 2f);
            source.DisableKeyword("_LIGHTINGMODE_FLAT");
            source.EnableKeyword("_LIGHTINGMODE_WRAPPED");
            source.SetColor("_Color", new Color(0.45f, 0.3f, 0.25f, 1f));
            var clone = _scope.Track(Poiyomi100OpaqueConversion.PrepareCanonicalOpaqueClone(source));
            // The harness supplies a forced pixel point light. Keep all other
            // render state fixed while changing the effective boost.
            harness.Render(source);
            var transparent = harness.Render(source);
            var opaque = harness.Render(clone);
            clone.SetFloat("_AlphaBoostFA", 1f);
            Assert.That(MaxChannelDifference(opaque, harness.Render(clone)), Is.LessThanOrEqualTo(1));
            source.SetFloat("_AlphaBoostFA", 0f);
            clone.SetFloat("_AlphaBoostFA", 0f);
            Assert.That(MaxChannelDifference(transparent, harness.Render(source)), Is.LessThanOrEqualTo(1));
            Assert.That(MaxChannelDifference(opaque, harness.Render(clone)),
                Is.GreaterThan(2), "a zero boost on the wrong clone must lose additional light");
        }

        // --- Falsifier 64: a Two Pass identity also draws on a new index. ---
        [TestCase(false, false, true)]
        [TestCase(false, true, true)]
        [TestCase(false, true, false)]
        [TestCase(true, true, true)]
        [TestCase(true, true, false)]
        // --- Falsifier 67: equal switches hide a different pre-force multiplier. ---
        [TestCase(true, true, false, "alpha")]
        [TestCase(true, true, false, "wide")]
        [TestCase(true, true, true, "same")]
        [TestCase(true, true, true, "sameDefault")]
        [TestCase(true, true, false, "late")]
        [TestCase(true, true, false, "lateCurve")]
        // --- Falsifier 68: an unconverted cutout changes to Fade at the new index. ---
        [TestCase(false, true, false, "mode")]
        [TestCase(false, true, true, "sameMode")]
        public void TenZeroTwoPassSwapKeepsItsColorOnTheAppendedIndex(
            bool lilToon, bool split, bool equivalent, string change = null)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mixed color");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            UnityEditor.Animations.AnimatorController controller = null;
            try
            {
                var main = _scope.Track(new Material(lilToon
                    ? AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(
                        Alrauna.Amuse.Editor.Semantics.LilToon.LilToonSourceAttestation.CutoutShaderGuid))
                    : Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
                var mode = change == "mode" || change == "sameMode";
                if (mode)
                {
                    var policy = new SerializedObject(root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
                    policy.FindProperty("_cutoutPreserveTransparencyMaxMipLevel").intValue = 0;
                    policy.ApplyModifiedPropertiesWithoutUndo();
                }
                if (!lilToon) Poiyomi100OpaqueConversionTests.ApplyPreset(main, mode ? 1 : 3);
                if (split) main.SetTexture("_MainTex", mode ? ImportCutoutTexture(160, true) : ImportCutoutTexture());
                var second = _scope.Track(new Material(Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(!mode)));
                if (mode)
                {
                    Poiyomi100OpaqueConversionTests.ApplyPreset(second, 1);
                    second.SetTexture("_MainTex", main.GetTexture("_MainTex"));
                    second.SetFloat("_Cutoff", 0.25f);
                    second.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    second.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    second.SetFloat("_ZTest", (float)CompareFunction.Always);
                }
                else
                {
                    second.SetFloat("_AlphaForceOpaque", 1f);
                    second.SetFloat("_AlphaForceOpaque2", 1f);
                    second.SetFloat("_AlphaPremultiply", equivalent || change != null ? 1f : 0f);
                    second.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));
                    second.SetFloat("_ZTest2", (float)CompareFunction.Never);
                }
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", _scope.Track(NewQuad()), main);
                if (split)
                {
                    var block = new MaterialPropertyBlock();
                    if (mode)
                    {
                        block.SetFloat("_Mode", equivalent ? 1f : 2f);
                        renderer.SetPropertyBlock(block);
                        block.SetFloat("_Mode", 1f);
                    }
                    else
                    {
                        if (lilToon) Assert.That(main.HasProperty("_AlphaMod"), Is.False);
                        if (change == "wide" || change == "same")
                        {
                            block.SetFloat("_AlphaMod", 0.25f);
                            renderer.SetPropertyBlock(block);
                            block.Clear();
                        }
                        if (change == "alpha" || change == "same") block.SetFloat("_AlphaMod", 0.25f);
                        if (change == "sameDefault") block.SetFloat("_AlphaMod", 0f);
                        block.SetFloat("_AlphaPremultiply", 1f);
                    }
                    renderer.SetPropertyBlock(block, 0);
                }
                var clip = _scope.Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "mixed color", "body", 0, (0f, main), (1f, second)));
                controller = _scope.Track(AlphaSeparationTestLifecycle.NewController(root, "mixed", clip));
                using var capture = new AlphaSeparationApplyTests.ProductionCaptureScope();
                using var probe = new AlphaSeparationApplyTests.ProbeScope(_ =>
                {
                    if (change == "late")
                    {
                        var wide = new MaterialPropertyBlock();
                        wide.SetFloat("_AlphaMod", 0.25f);
                        renderer.SetPropertyBlock(wide);
                    }
                    if (change == "lateCurve")
                    {
                        var target = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                            root, "body", "m_Materials.Array.data[0]");
                        target.SetCurve("body", typeof(SkinnedMeshRenderer), "material._LightingMinLightBrightness",
                            AnimationCurve.Constant(0f, 1f, 0.5f));
                    }
                });
                var context = AvatarProcessor.ProcessAvatar(root, AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                var candidates = split ? 1 : 2;
                Assert.That(state.OpaqueCandidateTriangleCount, Is.EqualTo(candidates));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(equivalent ? candidates : 0));
                if (!equivalent)
                {
                    var refusal = change == "late" || change == "lateCurve"
                        ? AlphaSeparationSlotRefusal.RuntimeMaterialValueNotMapped
                        : AlphaSeparationSlotRefusal.ConversionStateNotAdmitted;
                    Assert.That(state.SlotRefusalCount(refusal), Is.EqualTo(1));
                    Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { main }));
                    return;
                }
                var property = split ? "m_Materials.Array.data[1]" : "m_Materials.Array.data[0]";
                var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(root, "body", property);
                var curve = AnimationUtility.GetObjectReferenceCurve(committed,
                    EditorCurveBinding.PPtrCurve("body", typeof(SkinnedMeshRenderer), property));
                Assert.That(curve[0].value, Is.Not.SameAs(main));
                Assert.That(curve[1].value, Is.SameAs(second));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ProvenTenZeroTwoPassIsAnalysisOnlyAtBuild()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE analysis only");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            try
            {
                var material = _scope.Track(new Material(
                    Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(true)));
                material.SetFloat("_AlphaForceOpaque2", 1f);
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", _scope.Track(NewQuad()), material);
                using var capture = new AlphaSeparationApplyTests.ProductionCaptureScope();
                var context = AvatarProcessor.ProcessAvatar(
                    root, AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.OpaqueCandidateTriangleCount, Is.EqualTo(2));
                Assert.That(state.SlotRefusalCount(AlphaSeparationSlotRefusal.OpaqueConversionUnsupportedFamily),
                    Is.EqualTo(1));
                Assert.That(renderer.sharedMaterial, Is.SameAs(material));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
