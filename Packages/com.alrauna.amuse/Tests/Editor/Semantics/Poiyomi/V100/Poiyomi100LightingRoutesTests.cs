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
    /// The feature group Q1 (lighting modes and light data) of the
    /// reviewed atlas route of the Poiyomi 10.0 rows (ledger rows
    /// P10-AT-150 to P10-AT-174, 2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The source and table tests
    /// over every group sit in <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100LightingRoutesTests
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
            ("P10-AT-171", "lightDataSDFMap = POI2D_SAMPLER_PANGRAD(_LightDataSDFMap, _linear_repeat, poiUV(poiMesh.uv[_LightDataSDFMapUV], _LightDataSDFMap_ST), _LightDataSDFMapPan, max(poiMesh.dx, sdfLod), max(poiMesh.dy, sdfLod)).rg;"),
            ("P10-AT-171", "lightDataSDFMap = POI2D_SAMPLER_PAN(_LightDataSDFMap, _linear_repeat, poiUV(poiMesh.uv[_LightDataSDFMapUV], _LightDataSDFMap_ST), _LightDataSDFMapPan).rg;"),
            ("P10-AT-168", "return _ClothDFG.Sample(sampler_linear_clamp, float3(NoV, perceptualRoughness, 0));"),
            ("P10-AT-167", "clothmapsample = POI2D_SAMPLER_PAN(_ClothMetallicSmoothnessMap, _MainTex, poiUV(poiMesh.uv[_ClothMetallicSmoothnessMapUV], _ClothMetallicSmoothnessMap_ST), _ClothMetallicSmoothnessMapPan);"),
            ("P10-AT-164", "float4 firstShadeMap = POI2D_SAMPLER_PAN(_1st_ShadeMap, _MainTex, poiUV(poiMesh.uv[_1st_ShadeMapUV], _1st_ShadeMap_ST), _1st_ShadeMapPan);"),
            ("P10-AT-164", "float4 secondShadeMap = POI2D_SAMPLER_PAN(_2nd_ShadeMap, _MainTex, poiUV(poiMesh.uv[_2nd_ShadeMapUV], _2nd_ShadeMap_ST), _2nd_ShadeMapPan);"),
            ("P10-AT-161", "rampUVs.y = (floor(poiMesh.uv[_ToonRampUVSelector].y * _ToonRampCount) + 0.5) / _ToonRampCount;"),
            ("P10-AT-161", "poiLight.rampedLightMap = lerp(1, UNITY_SAMPLE_TEX2D_SAMPLER(_ToonRamp, _linear_clamp, rampUVs).rgb, shadowStrength);"),
            ("P10-AT-162", "float4 blurMap = POI2D_SAMPLER_PAN(_MultilayerMathBlurMap, _MainTex, poiUV(poiMesh.uv[_MultilayerMathBlurMapUV], _MultilayerMathBlurMap_ST), _MultilayerMathBlurMapPan);"),
            ("P10-AT-163", "float2 shadowBorderMaskUV = poiUV(poiMesh.uv[_ShadowBorderMaskUV], _ShadowBorderMask_ST);"),
            ("P10-AT-163", "shadowBorderMask *= POI2D_SAMPLE_TEX2D_SAMPLERGRADD(_ShadowBorderMask, sampler_trilinear_repeat, shadowBorderMaskUV, _ShadowBorderMaskPan, max(abs(ddx(shadowBorderMaskUV)), pow(_ShadowBorderMaskLOD, 4)), max(abs(ddy(shadowBorderMaskUV)), pow(_ShadowBorderMaskLOD, 4)));"),
            ("P10-AT-163", "shadowBorderMask *= POI2D_SAMPLER_PAN(_ShadowBorderMask, _linear_repeat, shadowBorderMaskUV, _ShadowBorderMaskPan);"),
            ("P10-AT-162", "shadowStrengthMask *= POI2D_SAMPLER_PAN(_ShadowStrengthMask, _MainTex, poiUV(poiMesh.uv[_ShadowStrengthMaskUV], _ShadowStrengthMask_ST), _ShadowStrengthMaskPan);"),
            ("P10-AT-162", "half4 shadowColorTex = POI2D_SAMPLER_PAN(_ShadowColorTex, _MainTex, poiUV(poiMesh.uv[_ShadowColorTexUV], _ShadowColorTex_ST), _ShadowColorTexPan);"),
            ("P10-AT-162", "half4 shadow2ndColorTex = POI2D_SAMPLER_PAN(_Shadow2ndColorTex, _MainTex, poiUV(poiMesh.uv[_Shadow2ndColorTexUV], _Shadow2ndColorTex_ST), _Shadow2ndColorTexPan);"),
            ("P10-AT-162", "half4 shadow3rdColorTex = POI2D_SAMPLER_PAN(_Shadow3rdColorTex, _MainTex, poiUV(poiMesh.uv[_Shadow3rdColorTexUV], _Shadow3rdColorTex_ST), _Shadow3rdColorTexPan);"),
            ("P10-AT-165", "subsurface = 1 - POI2D_SAMPLER_PAN(_SkinThicknessMap, _MainTex, poiUV(poiMesh.uv[_SkinThicknessMapUV], _SkinThicknessMap_ST), _SkinThicknessMapPan).r;"),
            ("P10-AT-166", "half3 sss = skinLightMap * _SkinLUT.SampleLevel(sampler_linear_clamp, sssLookupUv.xy, sssLookupUv.w).rgb;"),
            ("P10-AT-169", "float shadowSDF = POI2D_SAMPLER_PAN(_SDFShadingTexture, _MainTex, poiUV(poiMesh.uv[_SDFShadingTextureUV], _SDFShadingTexture_ST) * float2(filpU, 1), _SDFShadingTexturePan).r;"),
            ("P10-AT-170", "DetailShadows = POI2D_SAMPLER_PAN(_LightingDetailShadowMaps, _MainTex, poiUV(poiMesh.uv[_LightingDetailShadowMapsUV], _LightingDetailShadowMaps_ST), _LightingDetailShadowMapsPan);"),
            ("P10-AT-170", "ShadowMasks = POI2D_SAMPLER_PAN(_LightingShadowMasks, _MainTex, poiUV(poiMesh.uv[_LightingShadowMasksUV], _LightingShadowMasks_ST), _LightingShadowMasksPan);"),
            ("P10-AT-170", "AOMaps = POI2D_SAMPLER_PAN(_LightingAOMaps, _MainTex, poiUV(poiMesh.uv[_LightingAOMapsUV], _LightingAOMaps_ST), _LightingAOMapsPan);"),
        };

        // --- the lighting modes (P10-AT-150 to P10-AT-156) ---------------

        // The entries of the KeywordEnum of _LightingMode in value
        // order (Poiyomi Toon.shader:1127), not in pragma order.
        private static readonly string[] LightingModes =
        {
            "_LIGHTINGMODE_TEXTURERAMP",
            "_LIGHTINGMODE_MULTILAYER_MATH",
            "_LIGHTINGMODE_WRAPPED",
            "_LIGHTINGMODE_SKIN",
            "_LIGHTINGMODE_SHADEMAP",
            "_LIGHTINGMODE_FLAT",
            "_LIGHTINGMODE_REALISTIC",
            "_LIGHTINGMODE_CLOTH",
            "_LIGHTINGMODE_SDF",
        };

        /// <summary>
        /// Puts the material in one lighting mode the way the
        /// KeywordEnum of <c>_LightingMode</c> does: the mode value, its
        /// keyword on, the other keywords of the set off.
        /// </summary>
        internal static void LightingMode(Material material, string keyword)
        {
            material.SetFloat("_LightingMode", System.Array.IndexOf(LightingModes, keyword));
            foreach (var mode in LightingModes)
            {
                material.DisableKeyword(mode);
            }

            material.EnableKeyword(keyword);
        }

        public sealed class ModeCase
        {
            internal string Keyword;
            internal string[] Textures;

            public override string ToString()
            {
                return Keyword;
            }
        }

        private static IEnumerable<ModeCase> ModeCases()
        {
            yield return new ModeCase
            {
                Keyword = "_LIGHTINGMODE_MULTILAYER_MATH",
                Textures = new[]
                {
                    "_MultilayerMathBlurMap", "_ShadowBorderMask",
                    "_ShadowStrengthMask", "_ShadowColorTex",
                    "_Shadow2ndColorTex", "_Shadow3rdColorTex",
                },
            };
            yield return new ModeCase
            {
                Keyword = "_LIGHTINGMODE_SHADEMAP",
                Textures = new[] { "_1st_ShadeMap", "_2nd_ShadeMap" },
            };
            yield return new ModeCase
            {
                Keyword = "_LIGHTINGMODE_SKIN",
                Textures = new[] { "_SkinThicknessMap" },
            };
            yield return new ModeCase
            {
                Keyword = "_LIGHTINGMODE_CLOTH",
                Textures = new[] { "_ClothMetallicSmoothnessMap" },
            };
        }

        [Test]
        public void ALightingModeMovesItsTextures(
            [ValueSource(nameof(ModeCases))] ModeCase modeCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            LightingMode(material, modeCase.Keyword);
            foreach (var texture in modeCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), modeCase.Textures);
        }

        [Test]
        public void TheRealisticModeIsAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            LightingMode(material, "_LIGHTINGMODE_REALISTIC");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // P10-AT-161, P10-AT-166 and P10-AT-168: the ramp, the skin
        // lookup and the cloth lookup are read at a light coordinate,
        // never at a mesh coordinate, so they stay bound while their
        // mode is on. A fresh material assigns all three, and with their
        // modes off they are never read (AFreshTenZeroMaterialIsAdmitted).
        [TestCase("_LIGHTINGMODE_TEXTURERAMP", "_ToonRamp")]
        [TestCase("_LIGHTINGMODE_SKIN", "_SkinLUT")]
        [TestCase("_LIGHTINGMODE_CLOTH", "_ClothDFG")]
        public void ALookupTextureStaysBound(string mode, string lookup)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, mode);
            material.SetTexture(lookup, fixture.NewRouteTexture(64));

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
            var route = Table.CompanionRoutes.Single(entry => entry.Property == lookup);
            Assert.That(
                route.UseOf(material, false), Is.EqualTo(AtlasRouteUse.OtherCoordinates),
                "the lookup texture reads a light coordinate, so it stays bound");
        }

        // --- Falsifier 10: the ramp row reads a mesh coordinate ---------
        // With more than one ramp row, 10.0 picks the row from
        // poiMesh.uv[_ToonRampUVSelector].y (P10-AT-161). On UV0, or the
        // polar or distorted UV0 data, the page moves the row. Wrong
        // verdict W10 keeps the ramp bound without the row rule, as a
        // plain lookup texture, and admits these uses.
        [TestCase(2f, 0f)]
        [TestCase(2f, 6f)]
        [TestCase(2f, 7f)]
        [TestCase(2f, 10f)]
        [TestCase(2f, 0.5f)]
        [TestCase(float.NaN, 0f)]
        [TestCase(1.5f, 0f)]
        public void ARampRowFromUvZeroRefuses(float count, float selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, "_LIGHTINGMODE_TEXTURERAMP");
            material.SetFloat("_ToonRampCount", count);
            material.SetFloat("_ToonRampUVSelector", selector);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_ToonRampCount'");
        }

        // The no-op guard of Falsifier 10: one ramp row reads no mesh
        // coordinate, and a row from UV1 never touches the page.
        [TestCase(1f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(2f, 1f)]
        public void ARampRowThatThePageCannotMoveIsAdmitted(float count, float selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, "_LIGHTINGMODE_TEXTURERAMP");
            material.SetFloat("_ToonRampCount", count);
            material.SetFloat("_ToonRampUVSelector", selector);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        // --- Falsifier 11: the LOD branches read derivatives ------------
        // The shadow border mask reads its own coordinate with explicit
        // derivatives floored by a constant when its LOD is not 0
        // (P10-AT-163); the floor does not scale with the page. The
        // light data SDF map does the same with the UV0 derivatives
        // poiMesh.dx and poiMesh.dy when its LOD is above 0
        // (P10-AT-171), so even a map on UV1 changes its mip when the
        // page moves UV0. Wrong verdict W11 routes both as plain
        // standard companions and admits these uses.
        [TestCase(0.5f)]
        [TestCase(float.NaN)]
        public void ABorderMaskLodOnUvZeroRefuses(float lod)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, "_LIGHTINGMODE_MULTILAYER_MATH");
            material.SetTexture("_ShadowBorderMask", fixture.NewRouteTexture(64));
            material.SetFloat("_ShadowBorderMaskLOD", lod);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_ShadowBorderMaskLOD'");
        }

        [TestCase(0f, 0.5f)]
        [TestCase(1f, 0.5f)]
        [TestCase(0f, float.NaN)]
        public void ALightDataSdfMapLodRefuses(float selector, float lod)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.EnableKeyword("PROP_LIGHTDATASDFMAP");
            material.SetTexture("_LightDataSDFMap", fixture.NewRouteTexture(64));
            material.SetFloat("_LightDataSDFMapUV", selector);
            material.SetFloat("_LightDataSDFMapLOD", lod);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_LightDataSDFMapLOD'");
        }

        // The no-op guard of Falsifier 11: a border mask on UV1 reads
        // the derivatives of UV1, which the page never moves, and both
        // maps at LOD 0 read the plain branch.
        [Test]
        public void ABorderMaskLodOnUvOneStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, "_LIGHTINGMODE_MULTILAYER_MATH");
            material.SetTexture("_ShadowBorderMask", fixture.NewRouteTexture(64));
            material.SetFloat("_ShadowBorderMaskUV", 1f);
            material.SetFloat("_ShadowBorderMaskLOD", 0.5f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- the light data maps (P10-AT-157 to P10-AT-160, P10-AT-170) --

        [Test]
        public void ALightDataMapMovesAtSelectorZero(
            [Values(
                "_LightingAOMaps",
                "_LightingDetailShadowMaps",
                "_LightingShadowMasks",
                "_LightDataSDFMap")] string texture,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.EnableKeyword(LightDataKeywords[texture]);
            material.SetTexture(texture, fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), texture);
        }

        // The texture keyword that Thry keeps on while each map is
        // assigned ([TextureKeyword] in the Properties block).
        private static readonly Dictionary<string, string> LightDataKeywords =
            new Dictionary<string, string>
            {
                { "_LightingAOMaps", "PROP_LIGHTINGAOMAPS" },
                { "_LightingDetailShadowMaps", "PROP_LIGHTINGDETAILSHADOWMAPS" },
                { "_LightingShadowMasks", "PROP_LIGHTINGSHADOWMASKS" },
                { "_LightDataSDFMap", "PROP_LIGHTDATASDFMAP" },
            };

        // The currently inert map becomes live when Thry repairs its keyword.
        [Test]
        public void ALightDataMapWithItsKeywordOffCannotBeDropped()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_LightingAOMaps", fixture.NewRouteTexture(64));
            material.SetTextureScale("_LightingAOMaps", new Vector2(2f, 2f));
            material.SetTexture("_LightDataSDFMap", fixture.NewRouteTexture(64));
            material.SetFloat("_LightDataSDFMapLOD", 0.5f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertRefused(outcome,
                AtlasUseRefusal.RequiredValueNotHeld, "PROP_LIGHTINGAOMAPS");
            material.EnableKeyword("PROP_LIGHTINGAOMAPS");
            PoiyomiReviewedFixture.AssertRefused(fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld, "PROP_LIGHTDATASDFMAP");
        }

        // --- Falsifier 12: the SDF shading texture flips its coordinate --
        // 10.0 multiplies the SDF coordinate by (filpU, 1), where filpU
        // follows the light side (P10-AT-169). No page can follow the
        // flip, so a UV0 use refuses. Wrong verdict W12 routes the
        // texture as a standard UV0 companion and moves it.
        [TestCase(0f)]
        [TestCase(6f)]
        public void AnSdfShadingTextureOnUvZeroRefuses(float selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            LightingMode(material, "_LIGHTINGMODE_SDF");
            material.SetTexture("_SDFShadingTexture", fixture.NewRouteTexture(64));
            material.SetFloat("_SDFShadingTextureUV", selector);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_SDFShadingTextureUV'");
        }

        // The no-op guard of Falsifier 12: on UV1 the flip never touches
        // the page, so the texture stays bound.
        [Test]
        public void AnSdfShadingTextureOnUvOneStaysBound([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            LightingMode(material, "_LIGHTINGMODE_SDF");
            material.SetTexture("_SDFShadingTexture", fixture.NewRouteTexture(64));
            material.SetFloat("_SDFShadingTextureUV", 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }
    }
}
