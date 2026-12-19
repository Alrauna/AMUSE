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
    /// The feature group Q6 (UV and surface effects) of the reviewed
    /// atlas route of the Poiyomi 10.0 rows (ledger rows P10-AT-260 to
    /// P10-AT-299, 2026-12-18 Poiyomi 10.0 atlas review, docs/decisions.md
    /// "Attestation"). The source and table tests over every group sit in
    /// <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100UvEffectsRoutesTests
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
            ("P10-AT-270", "half distortionMask = POI2D_SAMPLER_PAN(_DistortionMask, _MainTex, poiMesh.uv[_DistortionMaskUV], _DistortionMaskPan)[_DistortionMaskChannel];"),
            ("P10-AT-270", "float4 flowVector = POI2D_SAMPLER_PAN(_DistortionFlowTexture, _MainTex, poiUV(poiMesh.uv[_DistortionFlowTextureUV], _DistortionFlowTexture_ST), _DistortionFlowTexturePan) * 2 - 1;"),
            ("P10-AT-270", "float4 flowVector1 = POI2D_SAMPLER_PAN(_DistortionFlowTexture1, _MainTex, poiUV(poiMesh.uv[_DistortionFlowTexture1UV], _DistortionFlowTexture1_ST), _DistortionFlowTexture1Pan) * 2 - 1;"),
            ("P10-AT-271", "return poiMesh.uv[_DistortionUvToDistort] + flowOffset * distortionMask;"),
            ("P10-AT-271", "poiMesh.uv[7] = distortedUV(poiMesh);"),
            ("P10-AT-273", "return POI2D_SAMPLE_TEX2D_SAMPLERGRAD(_HeightMap, _MainTex, uv, dxScaled, dyScaled).r;"),
            ("P10-AT-273", "return POI2D_SAMPLE_TEX2D_SAMPLERGRAD(_HeightMap, _MainTex, uv, dx, dy).r;"),
            ("P10-AT-272", "if (parallaxStrength <= 0.0) return poiMesh.uv[_ParallaxUV];"),
            ("P10-AT-274", "float2 maskUV = poiUV(poiMesh.uv[_HeightmaskUV], _Heightmask_ST) + _HeightmaskPan * POI_TIME.x;"),
            ("P10-AT-274", "half maskSample = POI2D_SAMPLER_PAN(_Heightmask, _linear_repeat, maskUV, float2(0, 0))[_HeightmaskChannel];"),
            ("P10-AT-272", "if (heightMask <= 0.0) return poiMesh.uv[_ParallaxUV];"),
            ("P10-AT-272", "float2 baseUV = poiMesh.uv[_ParallaxUV];"),
            ("P10-AT-273", "float2 heightmapUV = poiUV(poiMesh.uv[_HeightMapUV], _HeightMap_ST);"),
            ("P10-AT-273", "float2 sampleUV = heightmapUV + (uvOffset * _HeightMap_ST.xy) + _HeightMapPan * POI_TIME.x;"),
            ("P10-AT-273", "_HeightMap,"),
            ("P10-AT-272", "if (_ParallaxUV == 0) poiMesh.uv[0] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 1) poiMesh.uv[1] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 2) poiMesh.uv[2] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 3) poiMesh.uv[3] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 4) poiMesh.uv[4] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 5) poiMesh.uv[5] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 6) poiMesh.uv[6] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 7) poiMesh.uv[7] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 8) poiMesh.uv[8] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 9) poiMesh.uv[9] = parallaxUV;"),
            ("P10-AT-272", "else if (_ParallaxUV == 10) poiMesh.uv[10] = parallaxUV;"),
            ("P10-AT-275", "udim += (v.uv0.xy * (_UDIMDiscardUV == 0));"),
            ("P10-AT-275", "udim += (v.uv1.xy * (_UDIMDiscardUV == 1));"),
            ("P10-AT-275", "udim += (v.uv2.xy * (_UDIMDiscardUV == 2));"),
            ("P10-AT-275", "udim += (v.uv3.xy * (_UDIMDiscardUV == 3));"),
            ("P10-AT-275", "float2 udim = floor(vertexUV(i, _UDIMDiscardUV));"),
            ("P10-AT-276", "float2 faceUdim = floor(vertexUV(i, _UDIMFaceDiscardUV));"),
            ("P10-AT-279", "float2 detailUV = uv * _DissolveDetailNoise_ST.xy + _DissolveDetailNoise_ST.zw + POI_TIME.x * _DissolveDetailNoisePan;"),
            ("P10-AT-279", "detailNoise = _DissolveDetailNoise.SampleLevel(sampler_linear_repeat, detailUV, 0).r;"),
            ("P10-AT-280", "dissolveAmount += getUVTileDissolveAlpha(poiMesh.uv[(int)_UVTileDissolveUV]);"),
            ("P10-AT-277", "dissolveMask = POI2D_SAMPLER_PAN(_DissolveMask, _MainTex, poiUV(poiMesh.uv[_DissolveMaskUV], _DissolveMask_ST), _DissolveMaskPan).r;"),
            ("P10-AT-277", "float4 dissolveToTexture = POI2D_SAMPLER_PAN(_DissolveToTexture, _MainTex, poiUV(poiMesh.uv[_DissolveToTextureUV], _DissolveToTexture_ST), _DissolveToTexturePan) * float4(poiThemeColor(poiMods, _DissolveTextureColor.rgb, _DissolveTextureColorThemeIndex), _DissolveTextureColor.a);"),
            ("P10-AT-278", "dissolveNoise = POI2D_SAMPLER_PAN(_DissolveNoiseTexture, _MainTex, poiUV(poiMesh.uv[_DissolveNoiseTextureUV], _DissolveNoiseTexture_ST), _DissolveNoiseTexturePan).r;"),
            ("P10-AT-279", "detailNoise = getDissolveDetailNoise(poiMesh.worldPos, poiMesh.uv[_DissolveDetailNoiseUV]);"),
            ("P10-AT-281", "case 2: gradient = getPointToPointGradient(poiMesh.localPos.rgb, poiMesh.worldPos, poiMesh.vertexColor.rgb, poiMesh.uv[(int)_DissolveP2PUV]); break;"),
            ("P10-AT-280", "float2 udim = v.uv0.xy * (_UVTileDissolveUV == 0)"),
            ("P10-AT-280", "+ v.uv1.xy * (_UVTileDissolveUV == 1)"),
            ("P10-AT-280", "+ v.uv2.xy * (_UVTileDissolveUV == 2)"),
            ("P10-AT-280", "+ v.uv3.xy * (_UVTileDissolveUV == 3);"),
            ("P10-AT-278", "float2 vertUV = v.uv0.xy * (_DissolveNoiseTextureUV == 0) + v.uv1.xy * (_DissolveNoiseTextureUV == 1) + v.uv2.xy * (_DissolveNoiseTextureUV == 2) + v.uv3.xy * (_DissolveNoiseTextureUV == 3);"),
            ("P10-AT-281", "float2 vertP2PUV = v.uv0.xy * (_DissolveP2PUV == 0) + v.uv1.xy * (_DissolveP2PUV == 1) + v.uv2.xy * (_DissolveP2PUV == 2) + v.uv3.xy * (_DissolveP2PUV == 3);"),
            ("P10-AT-280", "float2 vertUVTileUV = v.uv0.xy * (_UVTileDissolveUV == 0) + v.uv1.xy * (_UVTileDissolveUV == 1) + v.uv2.xy * (_UVTileDissolveUV == 2) + v.uv3.xy * (_UVTileDissolveUV == 3);"),
            ("P10-AT-279", "float2 vertDetailUV = v.uv0.xy * (_DissolveDetailNoiseUV == 0) + v.uv1.xy * (_DissolveDetailNoiseUV == 1) + v.uv2.xy * (_DissolveDetailNoiseUV == 2) + v.uv3.xy * (_DissolveDetailNoiseUV == 3);"),
            ("P10-AT-278", "noiseTextureSample = _DissolveNoiseTexture.SampleLevel(sampler_linear_repeat, TRANSFORM_TEX(vertUV, _DissolveNoiseTexture) + _DissolveNoiseTexturePan * POI_TIME.x, 0).r;"),
            ("P10-AT-282", "pathSourceOrMask = POI2D_SAMPLER_PAN(_PathingMap, _point_repeat, poiUV(poiMesh.uv[_PathingMapUV], _PathingMap_ST), _PathingMapPan);"),
            ("P10-AT-282", "pathSourceOrMask = POI2D_SAMPLER_PAN(_PathingMap, _linear_repeat, poiUV(poiMesh.uv[_PathingMapUV], _PathingMap_ST), _PathingMapPan);"),
            ("P10-AT-283", "float2 uv = poiMesh.uv[_PathingUVSelect];"),
            ("P10-AT-284", "half4 pathColorMap = POI2D_SAMPLER_PAN(_PathingColorMap, _MainTex, poiUV(poiMesh.uv[_PathingColorMapUV], _PathingColorMap_ST), _PathingColorMapPan);"),
            ("P10-AT-285", "float2 uv = poiMesh.uv[_TruchetUV] * _TruchetDensity + _TruchetPanOffset.xy * POI_TIME.x + _TruchetPanOffset.zw;"),
            ("P10-AT-286", "half maskTex = UNITY_SAMPLE_TEX2D_SAMPLER(_TruchetMask, _MainTex, poiUV(poiMesh.uv[_TruchetMaskUV], _TruchetMask_ST) + POI_TIME.x * _TruchetMaskPan)[_TruchetMaskChannel];"),
            ("P10-AT-287", "float4 TruchetTex = POI2D_SAMPLER_PANGRAD(_TruchetTex, _MainTex, poiUV(pathUV, _TruchetTex_ST) + uvOffset, _TruchetTexPan.xy, dx, dy);"),
            ("P10-AT-288", "float2 voronoiUV = poiMesh.uv[_VoronoiUV];"),
            ("P10-AT-289", "half mask = POI2D_SAMPLER_PAN(_VoronoiMask, _MainTex, poiUV(poiMesh.uv[_VoronoiMaskUV], _VoronoiMask_ST), _VoronoiMaskPan)[_VoronoiMaskChannel];"),
            ("P10-AT-289", "float edgeNoise = POI2D_SAMPLER_PAN(_VoronoiNoise, _MainTex, poiUV(poiMesh.uv[_VoronoiNoiseUV], _VoronoiNoise_ST), _VoronoiNoisePan)[_VoronoiNoiseChannel];"),
            ("P10-AT-293", "if (max(_VideoGameboyRamp_TexelSize.z, _VideoGameboyRamp_TexelSize.w) > 16)"),
            ("P10-AT-293", "color.rgb = _VideoGameboyRamp.SampleLevel(sampler_linear_clamp, brightness.xx, 0).rgb;"),
            ("P10-AT-290", "float2 rawUV = poiMesh.uv[_MainTexUV];"),
            ("P10-AT-290", "snappedUV = poiSnapUVToForeignGrid(rawUV, poiMesh.uv[gridUV], _VideoResolution, cellFootprint);"),
            ("P10-AT-290", "float2 uvs = poiUV(snappedUV, _MainTex_ST) + POI_TIME.x * _MainTexPan;"),
            ("P10-AT-290", "float2 videoPixel = abs(_MainTex_ST.xy) * cellFootprint;"),
            ("P10-AT-290", "float2 continuousUV = poiUV(rawUV, _MainTex_ST) + POI_TIME.x * _MainTexPan;"),
            ("P10-AT-290", "mainTexture = _MainTex.SampleGrad(sampler_MainTex, uvs, dx, dy);"),
            ("P10-AT-292", "half3 pixels = POI2D_SAMPLER(_VideoPixelTexture, _MainTex, poiUV(poiMesh.uv[_VideoPixelTextureUV], _VideoPixelTexture_ST) * _VideoResolution);"),
            ("P10-AT-291", "float2 uvs = poiMesh.uv[_MainTexUV];"),
            ("P10-AT-291", "uvs = poiUV(uvs, _MainTex_ST) + POI_TIME.x * _MainTexPan;"),
            ("P10-AT-294", "half screenMask = POI2D_SAMPLER_PAN(_VideoMaskTexture, _MainTex, poiUV(poiMesh.uv[_VideoMaskTextureUV], _VideoMaskTexture_ST), _VideoMaskTexturePan)[_VideoMaskTextureChannel];"),
            ("P10-AT-292", "pixels = POI2D_SAMPLER(_VideoPixelTexture, _MainTex, poiUV(poiMesh.uv[_VideoPixelTextureUV], _VideoPixelTexture_ST) * se.resolution);"),
            ("P10-AT-291", "float2 screenUV = poiUV(poiMesh.uv[_MainTexUV], _MainTex_ST) + POI_TIME.x * _MainTexPan;"),
            ("P10-AT-296", "float2 sampleUV = uv * _TextGlyphs_ST.xy + _TextGlyphs_ST.zw;"),
            ("P10-AT-296", "float2 sampleDx = uvDx * _TextGlyphs_ST.xy;"),
            ("P10-AT-296", "float2 sampleDy = uvDy * _TextGlyphs_ST.xy;"),
            ("P10-AT-296", "float3 samp = tex2Dgrad(_TextGlyphs, sampleUV, sampleDx, sampleDy).rgb;"),
            ("P10-AT-296", "float2 atlasInset = max(_TextGlyphs_TexelSize.xy * 0.5, float2(.001, .001));"),
            ("P10-AT-296", "float2 msdfUnit = _TextPixelRange / _TextGlyphs_TexelSize.zw;"),
            ("P10-AT-295", "ApplyFPSText(poiFragData, globalTextEmission, poiMesh.uv[_TextFPSUV], poiMods);"),
            ("P10-AT-295", "ApplyPositionText(poiFragData, globalTextEmission, poiMesh.uv[_TextPositionUV], poiMods);"),
            ("P10-AT-295", "ApplyTimeText(poiFragData, globalTextEmission, poiMesh.uv[_TextTimeUV], poiMods);"),
            ("P10-AT-295", "ApplyUTCTimeText(poiFragData, globalTextEmission, poiMesh.uv[_TextUTCTimeUV], poiMods);"),
            ("P10-AT-295", "ApplyNumericText(poiFragData, globalTextEmission, poiMesh.uv[_TextNumericUV], poiMods);"),
            ("P10-AT-297", "half depthMask = POI2D_SAMPLER_PAN(_DepthMask, _MainTex, poiUV(poiMesh.uv[_DepthMaskUV], _DepthMask_ST), _DepthMaskPan)[_DepthMaskChannel];"),
            ("P10-AT-298", "depthTextureUV = poiMesh.uv[_DepthTextureUV];"),
            ("P10-AT-298", "half3 depthColor = POI2D_SAMPLER_PAN(_DepthTexture, _MainTex, poiUV(depthTextureUV, _DepthTexture_ST), _DepthTexturePan).rgb * poiThemeColor(poiMods, _DepthColor.rgb, _DepthColorThemeIndex);"),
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

        internal static void Distortion(Material material) =>
            Toggle(material, "_EnableDistortion", "USER_LUT");

        /// <summary>
        /// Parallax on UV1, so the parallax never writes UV0.
        /// </summary>
        internal static void Parallax(Material material)
        {
            Toggle(material, "_PoiParallax", "POI_PARALLAX");
            material.SetFloat("_ParallaxUV", 1f);
        }

        internal static void UdimDiscard(Material material) =>
            Toggle(material, "_EnableUDIMDiscardOptions", "POI_UDIMDISCARD");

        internal static void Dissolve(Material material) =>
            Toggle(material, "_EnableDissolve", "DISTORT");

        internal static void Pathing(Material material) =>
            Toggle(material, "_EnablePathing", "POI_PATHING");

        /// <summary>
        /// Truchet on UV1, so the pattern never reads UV0.
        /// </summary>
        internal static void Truchet(Material material)
        {
            Toggle(material, "_EnableTruchet", "POI_TRUCHET");
            material.SetFloat("_TruchetUV", 1f);
        }

        internal static void Voronoi(Material material) =>
            Toggle(material, "_VoronoiEnabled", "POI_VORONOI");

        internal static void VideoEffects(Material material) =>
            Toggle(material, "_VideoEffectsEnable", "POI_VIDEO_EFFECTS");

        internal static void Text(Material material) =>
            Toggle(material, "_TextEnabled", "EFFECT_BUMP");

        internal static void DepthFx(Material material) =>
            Toggle(material, "_EnableTouchGlow", "GRAIN");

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

        /// <summary>
        /// Each feature with the textures that it reads at their own
        /// selector, transform and pan, so they move at selector 0.
        /// </summary>
        private static IEnumerable<FeatureCase> FeatureCases()
        {
            yield return new FeatureCase
            {
                Name = "parallax",
                Setup = Parallax,
                Textures = new[] { "_Heightmask" },
            };
            yield return new FeatureCase
            {
                Name = "dissolve",
                Setup = material =>
                {
                    Dissolve(material);
                    material.SetFloat("_DissolveDetailNoiseEnabled", 1f);
                    material.SetFloat("_DissolveDetailNoiseMode", 0f);
                },
                Textures = new[]
                {
                    "_DissolveMask", "_DissolveToTexture",
                    "_DissolveNoiseTexture", "_DissolveDetailNoise",
                },
            };
            yield return new FeatureCase
            {
                Name = "pathing",
                Setup = Pathing,
                Textures = new[] { "_PathingMap", "_PathingColorMap" },
            };
            yield return new FeatureCase
            {
                Name = "truchet",
                Setup = Truchet,
                Textures = new[] { "_TruchetMask" },
            };
            yield return new FeatureCase
            {
                Name = "voronoi",
                Setup = Voronoi,
                Textures = new[] { "_VoronoiMask", "_VoronoiNoise" },
            };
            yield return new FeatureCase
            {
                Name = "video effects",
                Setup = VideoEffects,
                Textures = new[] { "_VideoMaskTexture" },
            };
            yield return new FeatureCase
            {
                Name = "depth fx",
                Setup = DepthFx,
                Textures = new[] { "_DepthMask", "_DepthTexture" },
            };
        }

        // --- Falsifier 34: the textures read at UV0 move -----------------
        // Each texture is read at its own selector, transform and pan
        // (P10-AT-274, P10-AT-277 to P10-AT-279, P10-AT-282, P10-AT-284,
        // P10-AT-286, P10-AT-289, P10-AT-294, P10-AT-297, P10-AT-298).
        // Wrong verdict W34 keeps the dissolve noise texture bound, because
        // its vertex read uses another sampler, and the depth texture
        // bound, because its selector 8 names a depth gradient. A bound
        // texture then reads its old source at the moved UV0. Here each
        // must move into a page.
        [Test]
        public void AUvEffectMovesItsTextures(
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

        // The guard of Falsifier 34: on UV1 each texture stays bound and
        // keyed, and the depth texture stays bound on its depth gradient.
        [Test]
        public void AUvEffectTextureOnUvOneStaysBound(
            [ValueSource(nameof(FeatureCases))] FeatureCase featureCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            foreach (var texture in featureCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            featureCase.Setup(material);
            foreach (var texture in featureCase.Textures)
            {
                material.SetFloat(texture + "UV", 1f);
            }

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        [Test]
        public void ADepthTextureOnTheDepthGradientStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_DepthTexture", fixture.NewRouteTexture(64));
            DepthFx(material);
            material.SetFloat("_DepthTextureUV", 8f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // A tiled texture on UV0 refuses, also where the shader writes
        // the transform out (the dissolve detail noise, :11852, and the
        // height mask, :26375).
        [TestCase("_DissolveDetailNoise")]
        [TestCase("_Heightmask")]
        [TestCase("_TruchetMask")]
        public void ATiledTextureOnUvZeroRefuses(string texture)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture(texture, fixture.NewRouteTexture(64));
            material.SetTextureScale(texture, new Vector2(2f, 2f));
            FeatureCases().Single(entry => entry.Textures.Contains(texture)).Setup(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.NonIdentityTransform,
                texture + "_ST");
        }

        // --- the bound textures -------------------------------------------

        public sealed class BoundCase
        {
            internal string Name;
            internal Action<Material> Setup;
            internal string Texture;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<BoundCase> BoundCases()
        {
            foreach (var texture in new[]
                     {
                         "_DistortionMask", "_DistortionFlowTexture", "_DistortionFlowTexture1",
                     })
            {
                yield return new BoundCase
                {
                    Name = "distortion " + texture,
                    Setup = Distortion,
                    Texture = texture,
                };
            }

            yield return new BoundCase
            {
                Name = "height map on UV1",
                Setup = material =>
                {
                    Parallax(material);
                    material.SetFloat("_HeightMapUV", 1f);
                },
                Texture = "_HeightMap",
            };
            yield return new BoundCase
            {
                Name = "truchet texture",
                Setup = Truchet,
                Texture = "_TruchetTex",
            };
            yield return new BoundCase
            {
                Name = "video pixel texture on UV1",
                Setup = material =>
                {
                    VideoEffects(material);
                    material.SetFloat("_VideoPixelTextureUV", 1f);
                },
                Texture = "_VideoPixelTexture",
            };
            yield return new BoundCase
            {
                Name = "gameboy ramp",
                Setup = VideoEffects,
                Texture = "_VideoGameboyRamp",
            };
            yield return new BoundCase
            {
                Name = "text glyphs",
                Setup = Text,
                Texture = "_TextGlyphs",
            };
        }

        // The distortion textures feed only the coordinate slot 7
        // (P10-AT-270), the truchet texture reads the pattern coordinate
        // (P10-AT-287), the gameboy ramp reads a brightness (P10-AT-293)
        // and the glyphs read the text cell coordinate (P10-AT-296). Each
        // stays bound and keyed while its keyword is on, at its default
        // selector too.
        [Test]
        public void AUvEffectTextureThatNoPageServesStaysBound(
            [ValueSource(nameof(BoundCases))] BoundCase boundCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture(boundCase.Texture, fixture.NewRouteTexture(64));
            boundCase.Setup(material);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
            var route = Table.CompanionRoutes.Single(entry => entry.Property == boundCase.Texture);
            Assert.That(
                route.UseOf(material, false), Is.EqualTo(AtlasRouteUse.OtherCoordinates),
                boundCase.Texture + " stays bound");
        }

        // With its keyword off, a bound texture is never read.
        [Test]
        public void ABoundTextureWithItsKeywordOffIsInert(
            [ValueSource(nameof(BoundCases))] BoundCase boundCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture(boundCase.Texture, fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            var route = Table.CompanionRoutes.Single(entry => entry.Property == boundCase.Texture);
            Assert.That(route.UseOf(material, false), Is.EqualTo(AtlasRouteUse.Inert));
        }

        // --- Falsifier 25: the distorted coordinate slot 7 ----------------
        // The distortion writes slot 7 from the coordinate it names, UV0
        // at its default (:26253, :37498), and reads no other slot. Its
        // verdict (P10-AT-271) rests on the rule that every route and
        // table rule refuses selector 7 (P10-AT-009). Wrong rule W25
        // counts selector 7 as another coordinate, as for the computed
        // slots 4, 5, 8 and 9, and keeps a texture on slot 7 bound, where
        // it reads the distorted UV0 that the page moved.
        [TestCase("_BumpMap")]
        [TestCase("_DissolveToTexture")]
        public void ATextureOnTheDistortedSlotRefuses(string texture)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Distortion(material);
            if (texture == "_DissolveToTexture")
            {
                Dissolve(material);
            }

            material.SetTexture(texture, fixture.NewRouteTexture(64));
            material.SetFloat(texture + "UV", 7f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + texture + "UV'");
        }

        // Falsifier 36: W36 trusts the material's off switch even
        // when a block supplies the texture and the mode can change.
        // Slot 7 then carries UV0 into the alpha test (:25172-25183).
        [Test]
        public void ABlockActivatedAlphaMaskOnTheDistortedSlotRefuses(
            [Values(false, true)] bool twoPass,
            [Values(false, true)] bool rendererWide,
            [Values(false, true)] bool animatedMode)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            Distortion(material);
            material.SetFloat("_DistortionUvToDistort", 0f);
            material.SetFloat("_DistortionStrength", 0f);
            material.SetFloat("_DistortionStrength1", 0f);
            material.SetFloat("_AlphaMaskUV", 7f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetFloat("_Cutoff", 0.5f);
            Assert.That(material.GetTexture("_AlphaMask"), Is.Null);

            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetTexture("_AlphaMask", fixture.NewRouteTexture(64));
            if (animatedMode)
            {
                fixture.AnimateScalar(fixture.Root, "_MainAlphaMaskMode");
            }
            else
            {
                block.SetFloat("_MainAlphaMaskMode", 1f);
            }

            if (rendererWide)
            {
                renderer.SetPropertyBlock(block);
            }
            else
            {
                renderer.SetPropertyBlock(block, 0);
            }

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty,
                "_AlphaMask");
        }

        // The guard of Falsifier 25: the distortion leaves UV0 and the
        // moved bump map alone, with the fresh flow textures bound.
        [Test]
        public void TheDistortionLeavesUvZeroAlone([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            Distortion(material);
            material.SetFloat("_DistortionUvToDistort", 0f);

            PoiyomiReviewedFixture.AssertCompanion(fixture.CaptureSingle(material), "_BumpMap");
        }

        // --- Falsifier 26: the parallax writes the coordinate it names ----
        // The parallax writes its result into poiMesh.uv[_ParallaxUV]
        // (:26586-26596) before the main texture sample (:37540, :37545).
        // Wrong verdict W26 has no parallax rule, so the default UV0 target
        // moves the main texture read under the page.
        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(7f)]
        [TestCase(float.NaN)]
        public void AParallaxOnUvZeroRefuses(float target)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Parallax(material);
            material.SetFloat("_ParallaxUV", target);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_ParallaxUV'");
        }

        // The march samples the height map at its UV0 coordinate plus
        // offsets of the parallax coordinate (:26387, :26440). A page
        // scales the first but not the offsets. Wrong verdict W26b routes
        // the height map as a standard companion and moves it.
        [Test]
        public void AHeightMapOnUvZeroRefuses([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_HeightMap", fixture.NewRouteTexture(64));
            Parallax(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_HeightMapUV'");
        }

        // The guard of Falsifier 26: a parallax on UV1 with its height
        // map on UV1 moves only the height mask.
        [Test]
        public void AParallaxOnUvOneMovesOnlyTheHeightMask([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_HeightMap", fixture.NewRouteTexture(64));
            material.SetTexture("_Heightmask", fixture.NewRouteTexture(64));
            Parallax(material);
            material.SetFloat("_HeightMapUV", 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertCompanion(outcome, "_Heightmask");
            Assert.That(outcome.Use.Companions, Has.Count.EqualTo(1));
        }

        // --- Falsifier 27: the UV tile discard reads the tile of UV0 -------
        // The discard reads the whole-number tile of the selected
        // coordinate (:12392-12395, :26269, :26285) and discards the tiles
        // whose row flag is set (:11332-11349). A page moves UV0 to other
        // tiles. Wrong verdict W27 has no discard rule.
        [TestCase("_UDIMDiscardRow0_0", 1f)]
        [TestCase("_UDIMDiscardRow3_3", 1f)]
        [TestCase("_UDIMDiscardRow1_2", float.NaN)]
        public void AUvTileDiscardOnUvZeroRefuses(string flag, float value)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            UdimDiscard(material);
            material.SetFloat(flag, value);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + flag + "'");
        }

        [Test]
        public void AFaceDiscardOnUvZeroRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            UdimDiscard(material);
            material.SetFloat("_UDIMDiscardUV", 1f);
            material.SetFloat("_UDIMDiscardRow0_0", 1f);
            material.SetFloat("_EnableUDIMFaceDiscardOptions", 1f);
            material.SetFloat("_UDIMFaceDiscardRow2_1", 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_UDIMFaceDiscardRow2_1'");
        }

        // The guards of Falsifier 27: with no flag set nothing is
        // discarded, a set grid on UV1 never reads UV0, and the face grid
        // is unread while its options are off.
        [Test]
        public void UvTileDiscardsThatNeverReadUvZeroAreAdmitted(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var noFlag = NewMainMaterial(fixture, twoPass);
            UdimDiscard(noFlag);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(noFlag));

            var onUvOne = NewMainMaterial(fixture, twoPass);
            UdimDiscard(onUvOne);
            onUvOne.SetFloat("_UDIMDiscardUV", 1f);
            onUvOne.SetFloat("_UDIMDiscardRow0_0", 1f);
            onUvOne.SetFloat("_UDIMFaceDiscardRow0_0", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(onUvOne));
        }

        // --- Falsifier 28: the dissolve reads UV0 as data ------------------
        // The UV tile dissolve reads the tile of the selected coordinate
        // (:12066, :12799-12802, :12837), and the point to point gradient
        // in its UV space reads the coordinate as a position (:12155,
        // :11990, :12836). Wrong verdict W28 has no dissolve rule.
        [TestCase("_UVTileDissolveEnabled", 1f, "'_UVTileDissolveUV'")]
        [TestCase("_UVTileDissolveEnabled", 0.5f, "'_UVTileDissolveUV'")]
        [TestCase("_UVTileDissolveEnabled", float.NaN, "'_UVTileDissolveUV'")]
        [TestCase("_DissolveP2PWorldLocal", 3f, "'_DissolveP2PUV'")]
        [TestCase("_DissolveP2PWorldLocal", 3.5f, "'_DissolveP2PUV'")]
        [TestCase("_DissolveP2PWorldLocal", float.NaN, "'_DissolveP2PUV'")]
        public void ADissolveThatReadsUvZeroRefuses(string property, float value, string named)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Dissolve(material);
            material.SetFloat("_DissolveType", 2f);
            material.SetFloat(property, value);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                named);
        }

        // The guard of Falsifier 28: the tile dissolve off, a point to
        // point gradient in local, world or vertex color space, and both
        // reads on UV1 leave UV0 unread.
        [Test]
        public void DissolvesThatNeverReadUvZeroAreAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            foreach (var space in new[] { 0f, 1f, 2f })
            {
                var material = NewMainMaterial(fixture, twoPass);
                Dissolve(material);
                material.SetFloat("_DissolveType", 2f);
                material.SetFloat("_DissolveP2PWorldLocal", space);
                PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            }

            var onUvOne = NewMainMaterial(fixture, twoPass);
            Dissolve(onUvOne);
            onUvOne.SetFloat("_DissolveType", 2f);
            onUvOne.SetFloat("_UVTileDissolveEnabled", 1f);
            onUvOne.SetFloat("_UVTileDissolveUV", 1f);
            onUvOne.SetFloat("_DissolveP2PWorldLocal", 3f);
            onUvOne.SetFloat("_DissolveP2PUV", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(onUvOne));
        }

        // --- Falsifier 29: the pathing UV gradient reads UV0 as data -------
        // Every path source other than exactly 0 reads the selected
        // coordinate as the path (:35523-35532). Wrong verdict W29 ports
        // the 9.3 rule, which checks only source 1, and admits source 2
        // and NaN on UV0.
        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(float.NaN)]
        public void APathingUvGradientOnUvZeroRefuses(float source)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Pathing(material);
            material.SetFloat("_PathSource", source);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_PathingUVSelect'");
        }

        // The guard of Falsifier 29: the texture source, and the UV
        // gradient on UV1, leave UV0 unread.
        [Test]
        public void PathingThatNeverReadsUvZeroIsAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var textureSource = NewMainMaterial(fixture, twoPass);
            Pathing(textureSource);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(textureSource));

            var onUvOne = NewMainMaterial(fixture, twoPass);
            Pathing(onUvOne);
            onUvOne.SetFloat("_PathSource", 1f);
            onUvOne.SetFloat("_PathingUVSelect", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(onUvOne));
        }

        // The pathing map route records the point repeat sampler facts, so
        // a moved map needs point sampling on (P10-AT-282). This pins a
        // deliberately conservative refusal, not a false positive: the
        // linear read would see the same page.
        [TestCase(0f)]
        [TestCase(0.5f)]
        public void APathingMapOnUvZeroWithoutPointSamplingRefuses(float sampling)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_PathingMap", fixture.NewRouteTexture(64));
            Pathing(material);
            material.SetFloat("_PathPointSampling", sampling);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_PathPointSampling'");
        }

        // --- Falsifier 30: the truchet pattern reads UV0 as data -----------
        // The pattern builds its cells from the selected coordinate
        // (:37119) and samples the truchet texture at the cell coordinate
        // (:37202). Wrong verdict W30 has no truchet rule.
        [TestCase(0f)]
        [TestCase(7f)]
        [TestCase(float.NaN)]
        public void ATruchetPatternOnUvZeroRefuses(float selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Truchet(material);
            material.SetFloat("_TruchetUV", selector);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_TruchetUV'");
        }

        // --- Falsifier 31: the voronoi UV space reads UV0 as data ----------
        // The UV space reads the selected coordinate as the position
        // (:36982-36985). The space is an int uniform (:19597), so 2.5
        // truncates to the UV space. Wrong verdict W31 ports the 9.3 rule,
        // which checks only the space 2, and admits 2.5 and NaN.
        [TestCase(2f)]
        [TestCase(2.5f)]
        [TestCase(float.NaN)]
        public void AVoronoiUvSpaceOnUvZeroRefuses(float space)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Voronoi(material);
            material.SetFloat("_VoronoiSpace", space);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_VoronoiUV'");
        }

        // The guard of Falsifier 31: the local and world spaces, and the
        // UV space on UV1, leave UV0 unread.
        [Test]
        public void VoronoiSpacesThatNeverReadUvZeroAreAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            foreach (var space in new[] { 0f, 1f })
            {
                var material = NewMainMaterial(fixture, false);
                Voronoi(material);
                material.SetFloat("_VoronoiSpace", space);
                PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            }

            var onUvOne = NewMainMaterial(fixture, false);
            Voronoi(onUvOne);
            onUvOne.SetFloat("_VoronoiSpace", 2f);
            onUvOne.SetFloat("_VoronoiUV", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(onUvOne));
        }

        // --- Falsifier 32: the video effects read UV0 ----------------------
        // The pixelate mode samples the member texture at the snapped UV0
        // (:25072-25109), the CRT screen reads UV0 as pixel data
        // (:24996-24999), and the pixel texture scales its coordinate by
        // the video resolution (:25115). Wrong verdict W32 has no video
        // rule and routes the pixel texture as a standard companion.
        public sealed class VideoCase
        {
            internal string Name;
            internal Action<PoiyomiReviewedFixture, Material> Setup;
            internal string Named;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<VideoCase> VideoCases()
        {
            foreach (var pixelate in new[] { 1f, float.NaN })
            {
                yield return new VideoCase
                {
                    Name = "pixelate " + pixelate,
                    Setup = (fixture, material) =>
                        material.SetFloat("_VideoPixelateToResolution", pixelate),
                    Named = "'_VideoPixelateToResolution'",
                };
            }

            foreach (var type in new[] { 2f, 2.5f })
            {
                yield return new VideoCase
                {
                    Name = "screen type " + type,
                    Setup = (fixture, material) => material.SetFloat("_VideoType", type),
                    Named = "'_VideoType'",
                };
            }

            yield return new VideoCase
            {
                Name = "pixel texture on UV0",
                Setup = (fixture, material) =>
                    material.SetTexture("_VideoPixelTexture", fixture.NewRouteTexture(64)),
                Named = "'_VideoPixelTextureUV'",
            };
        }

        [Test]
        public void AVideoEffectThatReadsUvZeroRefuses(
            [ValueSource(nameof(VideoCases))] VideoCase videoCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            VideoEffects(material);
            videoCase.Setup(fixture, material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                videoCase.Named);
        }

        // The guard of Falsifier 32: the other screen types with the
        // pixelate off leave UV0 unread.
        [Test]
        public void VideoScreensThatNeverReadUvZeroAreAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            foreach (var type in new[] { 0f, 1f, 3f, 4f, 5f })
            {
                var material = NewMainMaterial(fixture, twoPass);
                VideoEffects(material);
                material.SetFloat("_VideoType", type);
                PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            }
        }

        // Falsifier 35 (P10-AT-292, P10-AT-294): W35 checks only
        // assigned textures. A block can supply the only texture at
        // :25115 or :25150, bypassing both refusal and page creation.
        [Test]
        public void ABlockOnlyVideoTextureOnUvZeroRefuses(
            [Values("_VideoMaskTexture", "_VideoPixelTexture")] string property,
            [Values(false, true)] bool rendererWide,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            VideoEffects(material);
            material.SetFloat("_VideoType", 3f);
            material.SetFloat("_VideoSaturation", -1f);
            material.SetFloat(property + "UV", 0f);
            Assert.That(material.GetTexture(property), Is.Null);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));

            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetTexture(property, fixture.NewRouteTexture(64));
            if (rendererWide)
            {
                renderer.SetPropertyBlock(block);
            }
            else
            {
                renderer.SetPropertyBlock(block, 0);
            }

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty,
                property);
        }

        [Test]
        public void AnInertBlockOnlyVideoMaskDoesNotRefuse()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            var block = new MaterialPropertyBlock();
            block.SetTexture("_VideoMaskTexture", fixture.NewRouteTexture(64));
            fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>().SetPropertyBlock(block);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        [Test]
        public void AVideoMaskTransformInABlockRefusesOnlyWithAnAssignedMask()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            VideoEffects(material);
            var block = new MaterialPropertyBlock();
            block.SetVector("_VideoMaskTexture_ST", Vector4.one);
            block.SetTexture("_UnrelatedTexture", fixture.NewRouteTexture(64));
            fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>().SetPropertyBlock(block);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));

            material.SetTexture("_VideoMaskTexture", fixture.NewRouteTexture(64));
            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty,
                "_VideoMaskTexture_ST");
        }

        // --- Falsifier 33: the text layers read UV0 as data ----------------
        // Each enabled text layer reads its selected coordinate as the text
        // position (:36358-36377). 10.0 adds the clock layer. Wrong verdict
        // W33 ports the 9.3 rule over four selectors and misses the clock.
        [TestCase("_TextFPSEnabled", "_TextFPSUV")]
        [TestCase("_TextPositionEnabled", "_TextPositionUV")]
        [TestCase("_TextTimeEnabled", "_TextTimeUV")]
        [TestCase("_TextUTCTimeEnabled", "_TextUTCTimeUV")]
        [TestCase("_TextNumericEnabled", "_TextNumericUV")]
        public void AnEnabledTextLayerOnUvZeroRefuses(string enabled, string selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Text(material);
            material.SetFloat(enabled, 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + selector + "'");
        }

        // The guard of Falsifier 33: a layer that is off is unread, and a
        // layer on UV1 never reads UV0.
        [Test]
        public void TextLayersThatNeverReadUvZeroAreAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var off = NewMainMaterial(fixture, twoPass);
            Text(off);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(off));

            var onUvOne = NewMainMaterial(fixture, twoPass);
            Text(onUvOne);
            onUvOne.SetFloat("_TextUTCTimeEnabled", 1f);
            onUvOne.SetFloat("_TextUTCTimeUV", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(onUvOne));
        }
    }
}
