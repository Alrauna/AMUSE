using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q2 (specular, PBR and reflections) of the
    /// reviewed atlas route of the Poiyomi 10.0 rows (ledger rows
    /// P10-AT-200 to P10-AT-227, 2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The source and table tests
    /// over every group sit in <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100SpecularRoutesTests
    {
        private static AtlasRouteTable Table => Poiyomi100AtlasRoutesTests.Table;

        private static Material NewMainMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass) =>
            Poiyomi100AtlasRoutesTests.NewMainMaterial(fixture, twoPass);

        /// <summary>
        /// The reviewed lines of the group. Each names its ledger row.
        /// Both installed 10.0 files hold the same lines. The line test of
        /// <see cref="Poiyomi100AtlasRoutesTests"/> reads them.
        /// </summary>
        internal static readonly (string Row, string Text)[] ReviewedLines =
        {
            ("P10-AT-217", "float4 specMap = POI2D_SAMPLER_PAN(_AnisoColorMap, _MainTex, poiUV(poiMesh.uv[_AnisoColorMapUV], _AnisoColorMap_ST), _AnisoColorMapPan);"),
            ("P10-AT-222", "float4 cubeMap = POI_SAMPLE_TEXCUBE_LOD(_CubeMap, sampler_linear_clamp, CubeMapUV, mipLevel);"),
            ("P10-AT-223", "half CubeMapMask = POI2D_SAMPLER_PAN(_CubeMapMask, _MainTex, poiUV(poiMesh.uv[_CubeMapMaskUV], _CubeMapMask_ST), _CubeMapMaskPan)[_CubeMapMaskChannel];"),
            ("P10-AT-224", "SSS = POI2D_SAMPLER_PAN(_SSSThicknessMap, _MainTex, poiUV(poiMesh.uv[_SSSThicknessMapUV], _SSSThicknessMap_ST), _SSSThicknessMapPan);"),
            ("P10-AT-210", "PBRMaps = POI2D_SAMPLER_PAN_STOCHASTIC(_MochieMetallicMaps, _MainTex, poiUV(poiMesh.uv[_MochieMetallicMapsUV], _MochieMetallicMaps_ST), _MochieMetallicMapsPan, _MochieMetallicMapsStochastic);"),
            ("P10-AT-210", "half4 PBRSplitMask = POI2D_SAMPLER_PAN_STOCHASTIC(_MochieMetallicMaps, _MainTex, poiUV(poiMesh.uv[_MochieMetallicMasksUV], _PBRMaskScaleTiling), _MochieMetallicMasksPan.xy, _PBRSplitMaskStochastic);"),
            ("P10-AT-211", "float4 anisotropyMap = POI2D_SAMPLER_PAN(_AnisotropyMap, _MainTex, poiUV(poiMesh.uv[_AnisotropyMapUV], _AnisotropyMap_ST), _AnisotropyMapPan);"),
            ("P10-AT-212", "rgbMaskPBR = POI2D_SAMPLER_PAN(_RGBMask, _MainTex, poiUV(poiMesh.uv[_RGBMaskUV], _RGBMask_ST), _RGBMaskPan);"),
            ("P10-AT-213", "smoothnessMaps = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBASmoothnessMaps, _MainTex, poiUV(poiMesh.uv[_RGBASmoothnessMapsUV], _RGBASmoothnessMaps_ST), _RGBASmoothnessMapsPan.xy, _RGBASmoothnessMapsStochastic);"),
            ("P10-AT-213", "smoothnessMaps.r = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBASmoothnessMaps, _MainTex, poiUV(poiMesh.uv[_RGBARedPBRUV], PoiUVMerge(_RGBARedPBRMaskScaleTiling, _RGBARedScaleOffset)), _RGBARedPBRMasksPan.xy, _RGBARedPBRSplitMaskStochastic).r;"),
            ("P10-AT-213", "smoothnessMaps.g = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBASmoothnessMaps, _MainTex, poiUV(poiMesh.uv[_RGBAGreenPBRUV], PoiUVMerge(_RGBAGreenPBRMaskScaleTiling, _RGBAGreenScaleOffset)), _RGBAGreenPBRMasksPan.xy, _RGBAGreenPBRSplitMaskStochastic).g;"),
            ("P10-AT-213", "smoothnessMaps.b = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBASmoothnessMaps, _MainTex, poiUV(poiMesh.uv[_RGBABluePBRUV], PoiUVMerge(_RGBABluePBRMaskScaleTiling, _RGBABlueScaleOffset)), _RGBABluePBRMasksPan.xy, _RGBABluePBRSplitMaskStochastic).b;"),
            ("P10-AT-213", "smoothnessMaps.a = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBASmoothnessMaps, _MainTex, poiUV(poiMesh.uv[_RGBAAlphaPBRUV], PoiUVMerge(_RGBAAlphaPBRMaskScaleTiling, _RGBAAlphaScaleOffset)), _RGBAAlphaPBRMasksPan.xy, _RGBAAlphaPBRSplitMaskStochastic).a;"),
            ("P10-AT-213", "metallicMaps = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBAMetallicMaps, _MainTex, poiUV(poiMesh.uv[_RGBAMetallicMapsUV], _RGBAMetallicMaps_ST), _RGBAMetallicMapsPan.xy, _RGBAMetallicMapsStochastic);"),
            ("P10-AT-213", "metallicMaps.r = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBAMetallicMaps, _MainTex, poiUV(poiMesh.uv[_RGBARedPBRUV], PoiUVMerge(_RGBARedPBRMaskScaleTiling, _RGBARedScaleOffset)), _RGBARedPBRMasksPan.xy, _RGBARedPBRSplitMaskStochastic).r;"),
            ("P10-AT-213", "metallicMaps.g = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBAMetallicMaps, _MainTex, poiUV(poiMesh.uv[_RGBAGreenPBRUV], PoiUVMerge(_RGBAGreenPBRMaskScaleTiling, _RGBAGreenScaleOffset)), _RGBAGreenPBRMasksPan.xy, _RGBAGreenPBRSplitMaskStochastic).g;"),
            ("P10-AT-213", "metallicMaps.b = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBAMetallicMaps, _MainTex, poiUV(poiMesh.uv[_RGBABluePBRUV], PoiUVMerge(_RGBABluePBRMaskScaleTiling, _RGBABlueScaleOffset)), _RGBABluePBRMasksPan.xy, _RGBABluePBRSplitMaskStochastic).b;"),
            ("P10-AT-213", "metallicMaps.a = POI2D_SAMPLER_PAN_STOCHASTIC(_RGBAMetallicMaps, _MainTex, poiUV(poiMesh.uv[_RGBAAlphaPBRUV], PoiUVMerge(_RGBAAlphaPBRMaskScaleTiling, _RGBAAlphaScaleOffset)), _RGBAAlphaPBRMasksPan.xy, _RGBAAlphaPBRSplitMaskStochastic).a;"),
            ("P10-AT-214", "float3 reflCol = GetReflections(poiCam, poiLight, poiMesh, percepRough, _MochieForceFallback, _MochieLitFallback, _MochieReflCube, _MochieReflCube_HDR, pbrReflectionDir);"),
            ("P10-AT-215", "PBRMaps = POI2D_SAMPLER_PAN_STOCHASTIC(_ClearCoatMaps, _MainTex, poiUV(poiMesh.uv[_ClearCoatMapsUV], _ClearCoatMaps_ST), _ClearCoatMapsPan, _ClearCoatMapsStochastic);"),
            ("P10-AT-216", "float3 reflCol = GetReflections(poiCam, poiLight, poiMesh, percepRough, _ClearCoatForceFallback, _ClearCoatLitFallback, _ClearCoatFallback, _ClearCoatFallback_HDR, clearcoatReflectionDir);"),
            ("P10-AT-221", "enviroMask = POI2D_SAMPLER_PAN(_RimEnviroMask, _MainTex, poiMesh.uv[_RimEnviroMaskUV], _RimEnviroMaskPan)[_RimEnviroChannel];"),
            ("P10-AT-218", "half3 specularMap = POI2D_SAMPLER_PAN(_HighColor_Tex, _MainTex, poiUV(poiMesh.uv[_HighColor_TexUV], _HighColor_Tex_ST), _HighColor_TexPan);"),
            ("P10-AT-218", "specularMask = POI2D_SAMPLER_PAN(_Set_HighColorMask, _MainTex, poiUV(poiMesh.uv[_Set_HighColorMaskUV], _Set_HighColorMask_ST), _Set_HighColorMaskPan)[_Set_HighColorMaskChannel];"),
            ("P10-AT-219", "smoothness *= POI2D_SAMPLER_PAN(_SmoothnessTex, _linear_repeat, poiUV(poiMesh.uv[_SmoothnessTexUV], _SmoothnessTex_ST), _SmoothnessTexPan).r;"),
            ("P10-AT-219", "metallic *= POI2D_SAMPLER_PAN(_MetallicGlossMap, _linear_repeat, poiUV(poiMesh.uv[_MetallicGlossMapUV], _MetallicGlossMap_ST), _MetallicGlossMapPan).r;"),
            ("P10-AT-219", "reflectionColor *= POI2D_SAMPLER_PAN(_ReflectionColorTex, _linear_repeat, poiUV(poiMesh.uv[_ReflectionColorTexUV], _ReflectionColorTex_ST), _ReflectionColorTexPan);"),
            ("P10-AT-220", "envReflectionColor = lilCustomReflection(_ReflectionCubeTex, _ReflectionCubeTex_HDR, poiCam.eyeViewDir, N, perceptualRoughness);"),
            ("P10-AT-225", "backlightColor *= POI2D_SAMPLER_PAN(_BacklightColorTex, _MainTex, poiUV(poiMesh.uv[_BacklightColorTexUV], _BacklightColorTex_ST), _BacklightColorTexPan);"),
            ("P10-AT-226", "poiMesh.uv[1],"),
        };

        // --- the feature switches -----------------------------------------

        /// <summary>
        /// Turns one feature on the way its ThryToggle does: the toggle
        /// float at 1 and the keyword on.
        /// </summary>
        private static void Toggle(Material material, string property, string keyword)
        {
            material.SetFloat(property, 1f);
            material.EnableKeyword(keyword);
        }

        internal static void MochiePbr(Material material) =>
            Toggle(material, "_MochieBRDF", "MOCHIE_PBR");

        /// <summary>
        /// Stylized specular in its lilToon mode, the way the KeywordEnum
        /// of <c>_StylizedReflectionMode</c> sets it.
        /// </summary>
        internal static void StylizedLilToon(Material material)
        {
            Toggle(material, "_StylizedSpecular", "POI_STYLIZED_StylizedSpecular");
            material.SetFloat("_StylizedReflectionMode", 1f);
            material.DisableKeyword("_STYLIZEDREFLECTIONMODE_UNITYCHAN");
            material.EnableKeyword("_STYLIZEDREFLECTIONMODE_LILTOON");
        }

        internal static void PbrRgbMaps(Material material)
        {
            MochiePbr(material);
            Toggle(material, "_RGBMaskEnabled", "VIGNETTE");
            if (material.GetTexture("_RGBASmoothnessMaps") != null)
                material.EnableKeyword("PROP_RGBASMOOTHNESSMAPS");
            if (material.GetTexture("_RGBAMetallicMaps") != null)
                material.EnableKeyword("PROP_RGBAMETALLICMAPS");
        }

        public sealed class FeatureCase
        {
            internal string Name;
            internal Action<Material> Setup;
            internal string[] Textures;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<FeatureCase> FeatureCases()
        {
            yield return new FeatureCase
            {
                Name = "mochie pbr",
                Setup = MochiePbr,
                Textures = new[] { "_MochieMetallicMaps" },
            };
            yield return new FeatureCase
            {
                Name = "ggx anisotropy",
                Setup = material =>
                {
                    MochiePbr(material);
                    Toggle(material, "_GGXAnisotropics", "GGX_ANISOTROPICS");
                },
                Textures = new[] { "_AnisotropyMap" },
            };
            yield return new FeatureCase
            {
                Name = "pbr rgb maps",
                Setup = PbrRgbMaps,
                Textures = new[] { "_RGBASmoothnessMaps", "_RGBAMetallicMaps" },
            };
            yield return new FeatureCase
            {
                Name = "clear coat",
                Setup = material => Toggle(material, "_ClearCoatBRDF", "POI_CLEARCOAT"),
                Textures = new[] { "_ClearCoatMaps" },
            };
            yield return new FeatureCase
            {
                Name = "anisotropics",
                Setup = material => Toggle(material, "_EnableAniso", "POI_ANISOTROPICS"),
                Textures = new[] { "_AnisoColorMap" },
            };
            yield return new FeatureCase
            {
                Name = "stylized unity-chan",
                Setup = material => Toggle(
                    material, "_StylizedSpecular", "POI_STYLIZED_StylizedSpecular"),
                Textures = new[] { "_HighColor_Tex", "_Set_HighColorMask" },
            };
            yield return new FeatureCase
            {
                Name = "stylized liltoon",
                Setup = StylizedLilToon,
                Textures = new[] { "_SmoothnessTex", "_MetallicGlossMap", "_ReflectionColorTex" },
            };
            yield return new FeatureCase
            {
                Name = "environment rim",
                Setup = material => Toggle(
                    material, "_EnableEnvironmentalRim", "POI_ENVIRORIM"),
                Textures = new[] { "_RimEnviroMask" },
            };
            yield return new FeatureCase
            {
                Name = "cubemap",
                Setup = material => Toggle(material, "_CubeMapEnabled", "_CUBEMAP"),
                Textures = new[] { "_CubeMapMask" },
            };
            yield return new FeatureCase
            {
                Name = "subsurface",
                Setup = material => Toggle(
                    material, "_SubsurfaceScattering", "POI_SUBSURFACESCATTERING"),
                Textures = new[] { "_SSSThicknessMap" },
            };
            yield return new FeatureCase
            {
                Name = "backlight",
                Setup = material => Toggle(material, "_BacklightEnabled", "POI_BACKLIGHT"),
                Textures = new[] { "_BacklightColorTex" },
            };
        }

        // --- the moved textures (P10-AT-210 to P10-AT-225) ---------------

        [Test]
        public void ASpecularFeatureMovesItsTextures(
            [ValueSource(nameof(FeatureCases))] FeatureCase featureCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            foreach (var texture in featureCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            featureCase.Setup(material);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), featureCase.Textures);
        }

        // Every moved texture of the group reads its own selector, so on
        // UV1 it stays bound and keyed.
        [Test]
        public void ASpecularTextureOnUvOneStaysBound(
            [ValueSource(nameof(FeatureCases))] FeatureCase featureCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            foreach (var texture in featureCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
                material.SetFloat(texture + "UV", 1f);
            }

            featureCase.Setup(material);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // A texture read only inside the block of another keyword is
        // never read while that keyword is off, whatever its transform.
        [TestCase("_AnisotropyMap", "_GGXAnisotropics", "GGX_ANISOTROPICS")]
        [TestCase("_RGBAMetallicMaps", "_RGBMaskEnabled", "VIGNETTE")]
        [TestCase("_HighColor_Tex", null, null)]
        public void ATextureWithItsOuterKeywordOffIsInert(
            string texture, string toggle, string keyword)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture(texture, fixture.NewRouteTexture(64));
            material.SetTextureScale(texture, new Vector2(2f, 2f));
            if (keyword != null)
            {
                Toggle(material, toggle, keyword);
            }

            if (texture == "_RGBAMetallicMaps")
            {
                material.EnableKeyword("PROP_RGBAMETALLICMAPS");
            }

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- the bound cubes (P10-AT-214, P10-AT-216, P10-AT-220, P10-AT-222)
        // Each cube is sampled at a direction, never at a mesh coordinate,
        // so it stays bound and keyed while its feature is on.

        public sealed class CubeCase
        {
            internal string Name;
            internal Action<Material> Setup;
            internal string Cube;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<CubeCase> CubeCases()
        {
            yield return new CubeCase
            {
                Name = "mochie fallback", Setup = MochiePbr, Cube = "_MochieReflCube",
            };
            yield return new CubeCase
            {
                Name = "clear coat fallback",
                Setup = material => Toggle(material, "_ClearCoatBRDF", "POI_CLEARCOAT"),
                Cube = "_ClearCoatFallback",
            };
            yield return new CubeCase
            {
                Name = "liltoon cube", Setup = StylizedLilToon, Cube = "_ReflectionCubeTex",
            };
            yield return new CubeCase
            {
                Name = "cubemap",
                Setup = material => Toggle(material, "_CubeMapEnabled", "_CUBEMAP"),
                Cube = "_CubeMap",
            };
        }

        [Test]
        public void ACubeTextureStaysBound(
            [ValueSource(nameof(CubeCases))] CubeCase cubeCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var cube = new Cubemap(16, TextureFormat.RGBA32, false);
            try
            {
                var material = NewMainMaterial(fixture, false);
                material.SetTexture(cubeCase.Cube, cube);
                cubeCase.Setup(material);

                var outcome = fixture.CaptureSingle(material);

                PoiyomiReviewedFixture.AssertAdmitted(outcome);
                Assert.That(outcome.Use.Companions, Is.Empty);
                var route = Table.CompanionRoutes.Single(entry => entry.Property == cubeCase.Cube);
                Assert.That(
                    route.UseOf(material, false),
                    Is.EqualTo(AtlasRouteUse.OtherCoordinates),
                    "the cube reads a direction, so it stays bound");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cube);
            }
        }

        // P10-AT-226. Check every Base copy in the attested source selected by
        // the qualification gate. A fixed UV1 argument is not necessarily a read.
        [Test]
        public void LtcgiAvatarModeMakesTheUvOneArgumentUnobservable(
            [Values(false, true)] bool twoPass)
        {
            var lines = Poiyomi100AtlasRoutesTests.SourceOf(twoPass).Text.Split('\n')
                .Select(Poiyomi100AtlasRoutesTests.Normalize)
                .Where(line => line.Length != 0).ToArray();
            var copies = twoPass ? 2 : 1;
            var calls = Enumerable.Range(0, lines.Length)
                .Where(i => lines[i] == "LTCGI_Contribution(").ToArray();
            Assert.That(calls, Has.Length.EqualTo(copies));
            Assert.That(lines.Count(line => line == "poiMesh.uv[1],"), Is.EqualTo(copies));
            Assert.That(lines.Count(line => line.StartsWith("void LTCGI_Contribution(",
                StringComparison.Ordinal)), Is.EqualTo(5 * copies));
            Assert.That(lines.Count(line => line == "half4 LTCGI_SampleShadowmap(float2 lmuv)"),
                Is.EqualTo(2 * copies));
            Assert.That(lines.Any(line => line.StartsWith("#undef LTCGI_AVATAR_MODE",
                StringComparison.Ordinal) || line.StartsWith("#undef LTCGI_ALWAYS_LTC_DIFFUSE",
                StringComparison.Ordinal)), Is.False);

            foreach (var call in calls)
            {
                // The seven-argument overload, not the compatibility wrappers.
                Assert.That(lines.Skip(call + 1).Take(8), Is.EqualTo(new[]
                {
                    "acc,", "poiMesh.worldPos,", "poiMesh.normals[1],", "poiCam.eyeViewDir,",
                    "1.0f - LTCGIsmoothness,", "poiMesh.uv[1],", "ltcgiDiffuseNormal", ");",
                }));
                var avatar = Array.LastIndexOf(lines, "#define LTCGI_AVATAR_MODE", call);
                var gate = Array.LastIndexOf(lines, "#ifdef POI_LTCGI", avatar);
                var pass = Array.LastIndexOf(lines, "#define POI_PASS_BASE", call);
                Assert.That(pass, Is.GreaterThanOrEqualTo(0));
                Assert.That(gate, Is.GreaterThan(pass), "each Base copy must define avatar mode");
                Assert.That(lines.Skip(gate).Take(avatar - gate),
                    Does.Contain("#define LTCGI_V2_CUSTOM_INPUT accumulator_struct"));
                var api = Array.IndexOf(lines, "#define LTCGI_API_V2", avatar);
                Assert.That(api, Is.InRange(avatar + 1, call - 1));
                Assert.That(lines[api - 1], Is.EqualTo("#if defined(LTCGI_V2_CUSTOM_INPUT) || " +
                    "defined(LTCGI_V2_DIFFUSE_CALLBACK) || defined(LTCGI_V2_SPECULAR_CALLBACK)"));
                // No extra condition may hide avatar mode from an LTCGI variant.
                Assert.That(lines.Skip(gate).Take(avatar - gate)
                    .Where(line => line.StartsWith("#if", StringComparison.Ordinal) ||
                        line.StartsWith("#el", StringComparison.Ordinal) || line == "#endif"),
                    Is.EqualTo(new[]
                    { "#ifdef POI_LTCGI", "#ifdef POI_AUDIOLINK", "#endif" }));
                Assert.That(lines.Skip(avatar + 1).Take(5), Is.EqualTo(new[]
                {
                    "#ifdef LTCGI_AVATAR_MODE", "#undef LTCGI_STATIC_UNIFORMS",
                    "#undef LTCGI_BICUBIC_LIGHTMAP", "#define LTCGI_ALWAYS_LTC_DIFFUSE", "#endif",
                }));

                // Both the real and surface-analysis versions return a constant.
                const string sample = "half4 LTCGI_SampleShadowmap(float2 lmuv)";
                var normal = Array.IndexOf(lines, sample, avatar);
                var analysis = Array.IndexOf(lines, sample, normal + 1);
                Assert.That(lines.Skip(normal + 1).Take(4), Is.EqualTo(new[]
                    { "{", "#ifdef LTCGI_ALWAYS_LTC_DIFFUSE", "return 1;", "#else" }));
                Assert.That(lines.Skip(analysis + 1).Take(3), Is.EqualTo(new[]
                    { "{", "return 1;", "}" }));

                // No other expression or onward call in the implementation
                // may observe lmuv. Check the parameter position as well.
                var entry = Array.IndexOf(lines, "void LTCGI_Contribution(", analysis);
                var next = Array.FindIndex(lines, entry + 1, line =>
                    line.StartsWith("void LTCGI_Contribution(", StringComparison.Ordinal));
                Assert.That(entry, Is.LessThan(call));
                Assert.That(lines.Skip(entry + 1).Take(3), Is.EqualTo(new[]
                    { "#ifdef LTCGI_API_V2", "inout LTCGI_V2_CUSTOM_INPUT data,", "#endif" }));
                Assert.That(lines.Skip(entry).Take(next - entry)
                    .Where(line => line.Contains("lmuv")), Is.EqualTo(new[]
                    {
                        "float3 worldPos, float3 worldNorm, float3 viewDir, float roughness, float2 lmuv",
                        "float3 lms = LTCGI_SampleShadowmap(lmuv);",
                    }));
            }
        }

        // The supplied UV1 is immaterial even with the animation toggle on.
        [Test]
        public void TheLtcgiKeywordIsAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            Toggle(material, "_LTCGIEnabled", "POI_LTCGI");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Falsifier 17: the Mochie split mask read ---------------------
        // With split mask sampling on, 10.0 reads the metallic maps a
        // second time at _MochieMetallicMasksUV through _PBRMaskScaleTiling,
        // _MochieMetallicMasksPan and _PBRSplitMaskStochastic (P10-AT-210).
        // One texture cannot both move and stay bound, so the two reads
        // must agree. Wrong verdict W17 routes the maps as a plain standard
        // companion and admits each of these uses.

        public sealed class SplitCase
        {
            internal string Name;
            internal Action<Material> Change;
            internal string Named;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<SplitCase> MochieSplitCases()
        {
            yield return new SplitCase
            {
                Name = "split read on uv1",
                Change = material => material.SetFloat("_MochieMetallicMasksUV", 1f),
                Named = "'_MochieMetallicMasksUV'",
            };
            yield return new SplitCase
            {
                Name = "split read on uv1, split nan",
                Change = material =>
                {
                    material.SetFloat("_PBRSplitMaskSample", float.NaN);
                    material.SetFloat("_MochieMetallicMasksUV", 1f);
                },
                Named = "'_MochieMetallicMasksUV'",
            };
            yield return new SplitCase
            {
                Name = "maps bound on uv1, split read on uv0",
                Change = material => material.SetFloat("_MochieMetallicMapsUV", 1f),
                Named = "'_MochieMetallicMapsUV'",
            };
            yield return new SplitCase
            {
                Name = "split tiling",
                Change = material => material.SetVector(
                    "_PBRMaskScaleTiling", new Vector4(2f, 2f, 0f, 0f)),
                Named = "'_PBRMaskScaleTiling'",
            };
            yield return new SplitCase
            {
                Name = "split pan",
                Change = material => material.SetVector(
                    "_MochieMetallicMasksPan", new Vector4(0.1f, 0f, 0f, 0f)),
                Named = "'_MochieMetallicMasksPan'",
            };
            yield return new SplitCase
            {
                Name = "split stochastic",
                Change = material => material.SetFloat("_PBRSplitMaskStochastic", 1f),
                Named = "'_PBRSplitMaskStochastic'",
            };
        }

        [Test]
        public void AMochieSplitReadThatThePageCannotFollowRefuses(
            [ValueSource(nameof(MochieSplitCases))] SplitCase splitCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_MochieMetallicMaps", fixture.NewRouteTexture(64));
            MochiePbr(material);
            material.SetFloat("_PBRSplitMaskSample", 1f);
            splitCase.Change(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                splitCase.Named);
        }

        // The no-op guards of Falsifier 17: both reads on UV1 keep the
        // maps bound, and with split sampling off the split values are
        // never read, so the maps move.
        [Test]
        public void AMochieSplitReadOnUvOneStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_MochieMetallicMaps", fixture.NewRouteTexture(64));
            MochiePbr(material);
            material.SetFloat("_PBRSplitMaskSample", 1f);
            material.SetFloat("_MochieMetallicMapsUV", 1f);
            material.SetFloat("_MochieMetallicMasksUV", 1f);
            material.SetVector("_PBRMaskScaleTiling", new Vector4(2f, 2f, 0f, 0f));

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        [Test]
        public void SplitValuesWithSplitSamplingOffLeaveTheMapsMoving()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_MochieMetallicMaps", fixture.NewRouteTexture(64));
            MochiePbr(material);
            material.SetFloat("_MochieMetallicMasksUV", 1f);
            material.SetVector("_PBRMaskScaleTiling", new Vector4(2f, 2f, 0f, 0f));
            material.SetFloat("_PBRSplitMaskStochastic", 1f);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_MochieMetallicMaps");
        }

        // --- Falsifier 18: the PBR RGB channel split reads ---------------
        // With a channel's split sampling, PBR switch and channel switch
        // on, 10.0 reads the PBR RGB maps again at _RGBA<C>PBRUV through
        // PoiUVMerge(_RGBA<C>PBRMaskScaleTiling, _RGBA<C>ScaleOffset),
        // _RGBA<C>PBRMasksPan and _RGBA<C>PBRSplitMaskStochastic
        // (P10-AT-213). Wrong verdict W18 routes the maps as plain
        // standard companions and admits each of these uses.

        private static void RedSplit(Material material, float gate = 1f)
        {
            material.SetFloat("_RGBARedPBRSplitMaskSample", gate);
            material.SetFloat("_RGBAPBRRedEnabled", 1f);
            material.SetFloat("_RGBARedEnable", 1f);
        }

        private static IEnumerable<SplitCase> RgbSplitCases()
        {
            yield return new SplitCase
            {
                Name = "red split on uv1",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetFloat("_RGBARedPBRUV", 1f);
                },
                Named = "'_RGBARedPBRUV'",
            };
            yield return new SplitCase
            {
                Name = "red split on uv1, gate nan",
                Change = material =>
                {
                    RedSplit(material, float.NaN);
                    material.SetFloat("_RGBARedPBRUV", 1f);
                },
                Named = "'_RGBARedPBRUV'",
            };
            yield return new SplitCase
            {
                Name = "maps bound on uv1, red split on uv0",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetFloat("_RGBASmoothnessMapsUV", 1f);
                },
                Named = "'_RGBASmoothnessMapsUV'",
            };
            yield return new SplitCase
            {
                Name = "red split tiling",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetVector(
                        "_RGBARedPBRMaskScaleTiling", new Vector4(2f, 2f, 0f, 0f));
                },
                Named = "'_RGBARedPBRMaskScaleTiling'",
            };
            yield return new SplitCase
            {
                Name = "red channel transform",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetVector(
                        "_RGBARedScaleOffset", new Vector4(1f, 1f, 0.25f, 0f));
                },
                Named = "'_RGBARedScaleOffset'",
            };
            yield return new SplitCase
            {
                Name = "red split pan",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetVector("_RGBARedPBRMasksPan", new Vector4(0f, 0.1f, 0f, 0f));
                },
                Named = "'_RGBARedPBRMasksPan'",
            };
            yield return new SplitCase
            {
                Name = "red split stochastic",
                Change = material =>
                {
                    RedSplit(material);
                    material.SetFloat("_RGBARedPBRSplitMaskStochastic", 1f);
                },
                Named = "'_RGBARedPBRSplitMaskStochastic'",
            };
        }

        [Test]
        public void ARgbSplitReadThatThePageCannotFollowRefuses(
            [ValueSource(nameof(RgbSplitCases))] SplitCase splitCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_RGBASmoothnessMaps", fixture.NewRouteTexture(64));
            PbrRgbMaps(material);
            splitCase.Change(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                splitCase.Named);
        }

        // The no-op guard of Falsifier 18: with the red channel switch
        // off, the red split read never runs, so its values do not count.
        [Test]
        public void ARgbSplitWithItsChannelOffLeavesTheMapsMoving()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_RGBAMetallicMaps", fixture.NewRouteTexture(64));
            PbrRgbMaps(material);
            RedSplit(material);
            material.SetFloat("_RGBARedEnable", 0f);
            material.SetFloat("_RGBARedPBRUV", 1f);
            material.SetVector("_RGBARedPBRMaskScaleTiling", new Vector4(2f, 2f, 0f, 0f));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_RGBAMetallicMaps");
        }

        // --- Falsifier 19: the environment rim mask -----------------------
        // 10.0 reads the mask at poiMesh.uv[_RimEnviroMaskUV] plus its pan,
        // with no tiling and offset (P10-AT-221). Wrong verdict W19 keeps
        // the 9.3 shape of a raw UV0 read with no selector and no pan
        // rule, so it moves a mask on UV1 and admits a panned mask.
        [Test]
        public void AnEnviroRimMaskOnUvOneStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_RimEnviroMask", fixture.NewRouteTexture(64));
            material.SetFloat("_RimEnviroMaskUV", 1f);
            Toggle(material, "_EnableEnvironmentalRim", "POI_ENVIRORIM");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        [Test]
        public void APannedEnviroRimMaskOnUvZeroRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_RimEnviroMask", fixture.NewRouteTexture(64));
            material.SetVector("_RimEnviroMaskPan", new Vector4(0.1f, 0f, 0f, 0f));
            Toggle(material, "_EnableEnvironmentalRim", "POI_ENVIRORIM");

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.NonIdentityTransform,
                "_RimEnviroMaskPan");
        }

        // The guard of Falsifier 19: the shader never reads the tiling
        // and offset of the mask, so a tiled mask still moves.
        [Test]
        public void ATiledEnviroRimMaskStillMoves()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_RimEnviroMask", fixture.NewRouteTexture(64));
            material.SetTextureScale("_RimEnviroMask", new Vector2(2f, 2f));
            Toggle(material, "_EnableEnvironmentalRim", "POI_ENVIRORIM");

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_RimEnviroMask");
        }
    }
}
