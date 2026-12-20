using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature groups Q4 (emission) and Q3 (matcaps and rim) of the
    /// reviewed atlas route of the Poiyomi 10.0 rows (ledger rows
    /// P10-AT-100 to P10-AT-146, 2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The source and table tests
    /// over every group sit in <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100MatcapRimEmissionRoutesTests
    {
        private static TenZeroSource SourceOf(bool twoPass) =>
            Poiyomi100AtlasRoutesTests.SourceOf(twoPass);

        private static AtlasRouteTable Table => Poiyomi100AtlasRoutesTests.Table;

        private static string Normalize(string line) =>
            Poiyomi100AtlasRoutesTests.Normalize(line);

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
            ("P10-AT-110", "emissionTex = POI2D_SAMPLER_PAN(_EmissionMap, _MainTex, poiUV(poiMesh.uv[_EmissionMapUV], _EmissionMap_ST), _EmissionMapPan);"),
            ("P10-AT-111", "emissionTex = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMap, _MainTex, ((.5 + centerOutValue * .5) * _EmissionMap_ST.xy) + POI_TIME.x * _EmissionCenterOutSpeed);"),
            ("P10-AT-113", "emissionStrength0 *= UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionScrollingCurve, _MainTex, poiUV(poiMesh.uv[_EmissionMapUV], _EmissionScrollingCurve_ST) + (dot(pos, _EmissiveScroll_Direction.xyz) * _EmissiveScroll_Interval) + POI_TIME.x * _EmissiveScroll_Velocity).r;"),
            ("P10-AT-112", "half emissionMask0 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMask, _MainTex, poiUV(poiMesh.uv[_EmissionMaskUV], _EmissionMask_ST) + POI_TIME.x * _EmissionMaskPan)[_EmissionMaskChannel];"),
            ("P10-AT-110", "emissionTex__1 = POI2D_SAMPLER_PAN(_EmissionMap1, _MainTex, poiUV(poiMesh.uv[_EmissionMap1UV], _EmissionMap1_ST), _EmissionMap1Pan);"),
            ("P10-AT-111", "emissionTex__1 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMap1, _MainTex, ((.5 + centerOutValue__1 * .5) * _EmissionMap1_ST.xy) + POI_TIME.x * _EmissionCenterOutSpeed1);"),
            ("P10-AT-113", "emissionStrength0__1 *= UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionScrollingCurve1, _MainTex, poiUV(poiMesh.uv[_EmissionMap1UV], _EmissionScrollingCurve1_ST) + (dot(pos__1, _EmissiveScroll_Direction1.xyz) * _EmissiveScroll_Interval1) + POI_TIME.x * _EmissiveScroll_Velocity1).r;"),
            ("P10-AT-112", "half emissionMask0__1 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMask1, _MainTex, poiUV(poiMesh.uv[_EmissionMask1UV], _EmissionMask1_ST) + POI_TIME.x * _EmissionMask1Pan)[_EmissionMask1Channel];"),
            ("P10-AT-110", "emissionTex__2 = POI2D_SAMPLER_PAN(_EmissionMap2, _MainTex, poiUV(poiMesh.uv[_EmissionMap2UV], _EmissionMap2_ST), _EmissionMap2Pan);"),
            ("P10-AT-111", "emissionTex__2 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMap2, _MainTex, ((.5 + centerOutValue__2 * .5) * _EmissionMap2_ST.xy) + POI_TIME.x * _EmissionCenterOutSpeed2);"),
            ("P10-AT-113", "emissionStrength0__2 *= UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionScrollingCurve2, _MainTex, poiUV(poiMesh.uv[_EmissionMap2UV], _EmissionScrollingCurve2_ST) + (dot(pos__2, _EmissiveScroll_Direction2.xyz) * _EmissiveScroll_Interval2) + POI_TIME.x * _EmissiveScroll_Velocity2).r;"),
            ("P10-AT-112", "half emissionMask0__2 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMask2, _MainTex, poiUV(poiMesh.uv[_EmissionMask2UV], _EmissionMask2_ST) + POI_TIME.x * _EmissionMask2Pan)[_EmissionMask2Channel];"),
            ("P10-AT-110", "emissionTex__3 = POI2D_SAMPLER_PAN(_EmissionMap3, _MainTex, poiUV(poiMesh.uv[_EmissionMap3UV], _EmissionMap3_ST), _EmissionMap3Pan);"),
            ("P10-AT-111", "emissionTex__3 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMap3, _MainTex, ((.5 + centerOutValue__3 * .5) * _EmissionMap3_ST.xy) + POI_TIME.x * _EmissionCenterOutSpeed3);"),
            ("P10-AT-113", "emissionStrength0__3 *= UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionScrollingCurve3, _MainTex, poiUV(poiMesh.uv[_EmissionMap3UV], _EmissionScrollingCurve3_ST) + (dot(pos__3, _EmissiveScroll_Direction3.xyz) * _EmissiveScroll_Interval3) + POI_TIME.x * _EmissiveScroll_Velocity3).r;"),
            ("P10-AT-112", "half emissionMask0__3 = UNITY_SAMPLE_TEX2D_SAMPLER(_EmissionMask3, _MainTex, poiUV(poiMesh.uv[_EmissionMask3UV], _EmissionMask3_ST) + POI_TIME.x * _EmissionMask3Pan)[_EmissionMask3Channel];"),
            ("P10-AT-135", "normal0 = calculateNormal(poiMesh.normals[_MatcapNormal], poiMesh, _Matcap0NormalMap, sampler_MainTex, _Matcap0NormalMap_ST, _Matcap0NormalMapPan, _Matcap0NormalMapUV, _Matcap0NormalMapScale);"),
            ("P10-AT-134", "matcapMaskSample = POI2D_SAMPLER_PAN(_MatcapMask, _MainTex, poiUV(poiMesh.uv[_MatcapMaskUV], _MatcapMask_ST), _MatcapMaskPan);"),
            ("P10-AT-136", "float2 matcapSampleUV = TRANSFORM_TEX(matcapUV, _Matcap);"),
            ("P10-AT-136", "float mipCount0 = floor(log2(max(_Matcap_TexelSize.z, _Matcap_TexelSize.w)));"),
            ("P10-AT-136", "matcap = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_Matcap, _trilinear_repeat, matcapSampleUV, matcapSmoothness) * float4(poiThemeColor(poiMods, _MatcapColor.rgb, _MatcapColorThemeIndex), _MatcapColor.a);"),
            ("P10-AT-135", "normal1 = calculateNormal(poiMesh.normals[_Matcap2Normal], poiMesh, _Matcap1NormalMap, sampler_MainTex, _Matcap1NormalMap_ST, _Matcap1NormalMapPan, _Matcap1NormalMapUV, _Matcap1NormalMapScale);"),
            ("P10-AT-134", "matcap2MaskSample = POI2D_SAMPLER_PAN(_Matcap2Mask, _MainTex, poiUV(poiMesh.uv[_Matcap2MaskUV], _Matcap2Mask_ST), _Matcap2MaskPan);"),
            ("P10-AT-136", "float2 matcapSampleUV2 = TRANSFORM_TEX(matcapUV, _Matcap2);"),
            ("P10-AT-136", "float mipCount2 = floor(log2(max(_Matcap2_TexelSize.z, _Matcap2_TexelSize.w)));"),
            ("P10-AT-136", "matcap2 = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_Matcap2, _trilinear_repeat, matcapSampleUV2, matcap2Smoothness) * float4(poiThemeColor(poiMods, _Matcap2Color.rgb, _Matcap2ColorThemeIndex), _Matcap2Color.a);"),
            ("P10-AT-135", "normal2 = calculateNormal(poiMesh.normals[_Matcap3Normal], poiMesh, _Matcap2NormalMap, sampler_MainTex, _Matcap2NormalMap_ST, _Matcap2NormalMapPan, _Matcap2NormalMapUV, _Matcap2NormalMapScale);"),
            ("P10-AT-134", "matcap3MaskSample = POI2D_SAMPLER_PAN(_Matcap3Mask, _MainTex, poiUV(poiMesh.uv[_Matcap3MaskUV], _Matcap3Mask_ST), _Matcap3MaskPan);"),
            ("P10-AT-136", "float2 matcapSampleUV3 = TRANSFORM_TEX(matcapUV, _Matcap3);"),
            ("P10-AT-136", "float mipCount3 = floor(log2(max(_Matcap3_TexelSize.z, _Matcap3_TexelSize.w)));"),
            ("P10-AT-136", "matcap3 = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_Matcap3, _trilinear_repeat, matcapSampleUV3, matcap3Smoothness) * float4(poiThemeColor(poiMods, _Matcap3Color.rgb, _Matcap3ColorThemeIndex), _Matcap3Color.a);"),
            ("P10-AT-135", "normal3 = calculateNormal(poiMesh.normals[_Matcap4Normal], poiMesh, _Matcap3NormalMap, sampler_MainTex, _Matcap3NormalMap_ST, _Matcap3NormalMapPan, _Matcap3NormalMapUV, _Matcap3NormalMapScale);"),
            ("P10-AT-134", "matcap4MaskSample = POI2D_SAMPLER_PAN(_Matcap4Mask, _MainTex, poiUV(poiMesh.uv[_Matcap4MaskUV], _Matcap4Mask_ST), _Matcap4MaskPan);"),
            ("P10-AT-136", "float2 matcapSampleUV4 = TRANSFORM_TEX(matcapUV, _Matcap4);"),
            ("P10-AT-136", "float mipCount4 = floor(log2(max(_Matcap4_TexelSize.z, _Matcap4_TexelSize.w)));"),
            ("P10-AT-136", "matcap4 = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_Matcap4, _trilinear_repeat, matcapSampleUV4, matcap4Smoothness) * float4(poiThemeColor(poiMods, _Matcap4Color.rgb, _Matcap4ColorThemeIndex), _Matcap4Color.a);"),
            ("P10-AT-143", "half4 rimMaskAndBias = POI2D_SAMPLER_PAN(_RimMask, _MainTex, poiUV(poiMesh.uv[_RimMaskUV], _RimMask_ST), _RimMaskPan);"),
            ("P10-AT-143", "half4 rimColor = POI2D_SAMPLER_PAN(_RimTex, _MainTex, poiUV(poiMesh.uv[_RimTexUV], _RimTex_ST), _RimTexPan);"),
            ("P10-AT-143", "half Set_RimLightMask_var = POI2D_SAMPLER_PAN(_Set_RimLightMask, _MainTex, poiUV(poiMesh.uv[_Set_RimLightMaskUV], _Set_RimLightMask_ST), _Set_RimLightMaskPan)[_Set_RimLightMaskChannel];"),
            ("P10-AT-143", "half4 rimColorTex = POI2D_SAMPLER_PAN(_RimColorTex, _MainTex, poiUV(poiMesh.uv[_RimColorTexUV], _RimColorTex_ST), _RimColorTexPan);"),
            ("P10-AT-143", "half4 rim2MaskAndBias = POI2D_SAMPLER_PAN(_Rim2Mask, _MainTex, poiUV(poiMesh.uv[_Rim2MaskUV], _Rim2Mask_ST), _Rim2MaskPan);"),
            ("P10-AT-143", "half4 rim2Color = POI2D_SAMPLER_PAN(_Rim2Tex, _MainTex, poiUV(poiMesh.uv[_Rim2TexUV], _Rim2Tex_ST), _Rim2TexPan);"),
            ("P10-AT-143", "half Set_Rim2LightMask_var = POI2D_SAMPLER_PAN(_Set_Rim2LightMask, _MainTex, poiUV(poiMesh.uv[_Set_Rim2LightMaskUV], _Set_Rim2LightMask_ST), _Set_Rim2LightMaskPan)[_Set_Rim2LightMaskChannel];"),
            ("P10-AT-143", "half4 rim2ColorTex = POI2D_SAMPLER_PAN(_Rim2ColorTex, _MainTex, poiUV(poiMesh.uv[_Rim2ColorTexUV], _Rim2ColorTex_ST), _Rim2ColorTexPan);"),
            ("P10-AT-144", "half mask = POI2D_SAMPLER_PAN(_DepthRimMask, _MainTex, poiUV(poiMesh.uv[_DepthRimMaskUV], _DepthRimMask_ST), _DepthRimMaskPan)[_DepthRimMaskChannel];"),
        };

        /// <summary>
        /// P10-AT-014, P10-AT-135 and P10-AT-137: two helpers read a
        /// mesh coordinate. Admitted code calls them only on the
        /// reviewed matcap lines: the custom normal map of each slot
        /// and the matcap coordinate of each slot. A new caller needs
        /// its own review, and a reviewed caller that disappears fails
        /// too.
        /// </summary>
        private static readonly (string Row, string Text)[] ReviewedHelperCalls =
        {
            ("P10-AT-135", "normal0 = calculateNormal(poiMesh.normals[_MatcapNormal], poiMesh, _Matcap0NormalMap, sampler_MainTex, _Matcap0NormalMap_ST, _Matcap0NormalMapPan, _Matcap0NormalMapUV, _Matcap0NormalMapScale);"),
            ("P10-AT-135", "normal1 = calculateNormal(poiMesh.normals[_Matcap2Normal], poiMesh, _Matcap1NormalMap, sampler_MainTex, _Matcap1NormalMap_ST, _Matcap1NormalMapPan, _Matcap1NormalMapUV, _Matcap1NormalMapScale);"),
            ("P10-AT-135", "normal2 = calculateNormal(poiMesh.normals[_Matcap3Normal], poiMesh, _Matcap2NormalMap, sampler_MainTex, _Matcap2NormalMap_ST, _Matcap2NormalMapPan, _Matcap2NormalMapUV, _Matcap2NormalMapScale);"),
            ("P10-AT-135", "normal3 = calculateNormal(poiMesh.normals[_Matcap4Normal], poiMesh, _Matcap3NormalMap, sampler_MainTex, _Matcap3NormalMap_ST, _Matcap3NormalMapPan, _Matcap3NormalMapUV, _Matcap3NormalMapScale);"),
            ("P10-AT-137", "getMatcapUV(matcapUV, matcapMaskUV, _MatcapPan.xy, _MatcapUVMode, _MatcapUVToBlend, _MatCapBlendUV1.xy, _MatcapRotation, _MatcapBorder, normal0, poiCam, poiLight, poiMesh, _MatcapNormal, _MatCapVRParallaxStrength, matcapALD);"),
            ("P10-AT-137", "getMatcapUV(matcapUV, matcapMaskUV, _Matcap2Pan.xy, _Matcap2UVMode, _Matcap2UVToBlend, _MatCap2ndBlendUV1.xy, _Matcap2Rotation, _Matcap2Border, normal1, poiCam, poiLight, poiMesh, _Matcap2Normal, _MatCap2ndVRParallaxStrength, matcapALD);"),
            ("P10-AT-137", "getMatcapUV(matcapUV, matcapMaskUV, _Matcap3Pan.xy, _Matcap3UVMode, _Matcap3UVToBlend, _MatCap3rdBlendUV1.xy, _Matcap3Rotation, _Matcap3Border, normal2, poiCam, poiLight, poiMesh, _Matcap3Normal, _MatCap3rdVRParallaxStrength, matcapALD);"),
            ("P10-AT-137", "getMatcapUV(matcapUV, matcapMaskUV, _Matcap4Pan.xy, _Matcap4UVMode, _Matcap4UVToBlend, _MatCap4thBlendUV1.xy, _Matcap4Rotation, _Matcap4Border, normal3, poiCam, poiLight, poiMesh, _Matcap4Normal, _MatCap4thVRParallaxStrength, matcapALD);"),
        };

        [Test]
        public void TheCoordinateHelpersAreCalledOnlyOnReviewedMatcapLines(
            [Values(false, true)] bool twoPass,
            [Values("calculateNormal", "getMatcapUV")] string helper)
        {
            var source = SourceOf(twoPass);
            var lines = source.Text.Split('\n');
            var allowed = new HashSet<string>(
                Table.AllowedKeywords, StringComparer.Ordinal);
            var definition = new Regex(
                @"^\s*(?:inline\s+)?[A-Za-z_][A-Za-z0-9_]*\s+" + helper + @"\s*\(");

            var callers = source.ReadsOf(helper)
                .Where(read => !definition.IsMatch(lines[read.Line - 1]))
                .Where(read => source.CompilesWithOnly(read.Condition, allowed))
                .Select(read => Normalize(lines[read.Line - 1]))
                .Distinct()
                .OrderBy(text => text, StringComparer.Ordinal)
                .ToList();
            var definitions = source.ReadsOf(helper)
                .Count(read => definition.IsMatch(lines[read.Line - 1]));
            var reviewed = ReviewedHelperCalls
                .Select(row => row.Text)
                .Where(text => text.Contains(helper + "("))
                .OrderBy(text => text, StringComparer.Ordinal)
                .ToList();

            Assert.That(definitions, Is.GreaterThan(0), "the helper exists");
            Assert.That(
                callers, Is.EqualTo(reviewed),
                "admitted code must call '" + helper + "' on exactly the" +
                " reviewed matcap lines");
        }

        // --- Q4 emission (P10-AT-100 to P10-AT-113) ----------------------

        public sealed class EmissionSlot
        {
            internal string Keyword;
            internal string Toggle;
            internal string Suffix;

            public override string ToString()
            {
                return Keyword;
            }
        }

        private static IEnumerable<EmissionSlot> EmissionSlots()
        {
            yield return new EmissionSlot
            {
                Keyword = "_EMISSION", Toggle = "_EnableEmission", Suffix = "",
            };
            yield return new EmissionSlot
            {
                Keyword = "POI_EMISSION_1", Toggle = "_EnableEmission1", Suffix = "1",
            };
            yield return new EmissionSlot
            {
                Keyword = "POI_EMISSION_2", Toggle = "_EnableEmission2", Suffix = "2",
            };
            yield return new EmissionSlot
            {
                Keyword = "POI_EMISSION_3", Toggle = "_EnableEmission3", Suffix = "3",
            };
        }

        private static Material NewEmissionMaterial(
            PoiyomiReviewedFixture fixture, EmissionSlot slot, bool twoPass)
        {
            var material = NewMainMaterial(fixture, twoPass);
            material.SetFloat(slot.Toggle, 1f);
            material.EnableKeyword(slot.Keyword);
            material.SetTexture(
                "_EmissionMap" + slot.Suffix, fixture.NewRouteTexture(64));
            material.SetTexture(
                "_EmissionMask" + slot.Suffix, fixture.NewRouteTexture(64));
            return material;
        }

        [Test]
        public void AnEmissionSlotMovesItsMapAndMask(
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, twoPass);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material),
                "_EmissionMap" + slot.Suffix,
                "_EmissionMask" + slot.Suffix);
        }

        // --- Falsifier 6: emission reads away from UV0 --------------------
        // In center out mode 10.0 reads the emission map at a view
        // coordinate (P10-AT-111), and a scrolling curve reads UV0 plus
        // a position offset (P10-AT-113). Neither read can follow a
        // page. Wrong verdict W6 routes the map and the curve as plain
        // UV0 companions, as the standard pattern suggests, and admits
        // both.
        [Test]
        public void AnEmissionMapInCenterOutModeOnUvZeroRefuses(
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot,
            [Values(1f, 0.25f, float.NaN)] float centerOut)
        {
            // H15: the shader takes the plain read only while the switch
            // passes '< 0.5', so a NaN reads the view coordinate, and a
            // rule that mirrors the branch as '>= 0.5' would admit it, a
            // real false positive. At 0.25 the shader takes the plain
            // read, so that case pins the exact-compare contract: a
            // deliberately conservative refusal, not a plausible wrong
            // implementation.
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, false);
            material.SetFloat("_EmissionCenterOutEnabled" + slot.Suffix, centerOut);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_EmissionCenterOutEnabled" + slot.Suffix + "'");
        }

        // Falsifier 36: both scrolling switches must be able to turn
        // on. Neither a selector override nor a block can add a keyword.
        [Test]
        public void ABlockActivatedScrollingCurveNeedsBothSwitchesAndTheKeyword()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = Poiyomi100AtlasRoutesTests.NewMainMaterial(fixture, false);
            material.SetFloat("_ScrollingEmission", 0f);
            material.SetFloat("_EmissionScrollingUseCurve", 0f);
            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetTexture("_EmissionScrollingCurve", fixture.NewRouteTexture(64));
            block.SetFloat("_ScrollingEmission", 1f);
            block.SetFloat("_EmissionMapUV", 0f);
            renderer.SetPropertyBlock(block);
            material.EnableKeyword("_EMISSION");
            material.SetFloat("_EnableEmission", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));

            block.SetFloat("_EmissionScrollingUseCurve", 1f);
            renderer.SetPropertyBlock(block);
            material.DisableKeyword("_EMISSION");
            material.SetFloat("_EnableEmission", 0f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));

            material.EnableKeyword("_EMISSION");
            material.SetFloat("_EnableEmission", 1f);
            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty,
                "_EmissionScrollingCurve");
        }

        [Test]
        public void AScrollingCurveOnUvZeroRefuses(
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot,
            [Values(1f, 0.25f, float.NaN)] float scrolling)
        {
            // H15: the shader reads the curve only while the switch
            // passes '>= 0.5', so at 0.25 and at NaN it never reads it.
            // These two cases pin the exact-compare contract (any value
            // other than exactly 0 counts as on): deliberately
            // conservative refusals, not plausible wrong implementations.
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, false);
            material.SetTexture(
                "_EmissionScrollingCurve" + slot.Suffix,
                fixture.NewRouteTexture(64));
            material.SetFloat("_ScrollingEmission" + slot.Suffix, scrolling);
            material.SetFloat("_EmissionScrollingUseCurve" + slot.Suffix, 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_EmissionScrollingCurve" + slot.Suffix + "'");
        }

        // The no-op guard of Falsifier 6: on UV1 the map, the mask and
        // the curve never touch the page, so they stay bound, even with
        // center out and the curve in use.
        [Test]
        public void CenterOutAndTheCurveOnUvOneStayBound(
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, false);
            material.SetFloat("_EmissionMap" + slot.Suffix + "UV", 1f);
            material.SetFloat("_EmissionMask" + slot.Suffix + "UV", 1f);
            material.SetFloat("_EmissionCenterOutEnabled" + slot.Suffix, 1f);
            material.SetTexture(
                "_EmissionScrollingCurve" + slot.Suffix,
                fixture.NewRouteTexture(64));
            material.SetFloat("_ScrollingEmission" + slot.Suffix, 1f);
            material.SetFloat("_EmissionScrollingUseCurve" + slot.Suffix, 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Q3 matcaps (P10-AT-130 to P10-AT-137) -----------------------

        public sealed class MatcapSlot
        {
            internal string Keyword;
            internal string Toggle;
            internal string CustomNormal;
            internal string CustomNormalToggle;
            internal string Matcap;
            internal string Mask;
            internal string NormalMap;
            internal string UvToBlend;
            internal string BlendVector;

            public override string ToString()
            {
                return Keyword;
            }
        }

        private static IEnumerable<MatcapSlot> MatcapSlots()
        {
            yield return new MatcapSlot
            {
                Keyword = "POI_MATCAP0", Toggle = "_MatcapEnable",
                CustomNormal = "POI_MATCAP0_CUSTOM_NORMAL",
                CustomNormalToggle = "_Matcap0CustomNormal",
                Matcap = "_Matcap", Mask = "_MatcapMask",
                NormalMap = "_Matcap0NormalMap",
                UvToBlend = "_MatcapUVToBlend", BlendVector = "_MatCapBlendUV1",
            };
            yield return new MatcapSlot
            {
                Keyword = "COLOR_GRADING_HDR_3D", Toggle = "_Matcap2Enable",
                CustomNormal = "POI_MATCAP1_CUSTOM_NORMAL",
                CustomNormalToggle = "_Matcap1CustomNormal",
                Matcap = "_Matcap2", Mask = "_Matcap2Mask",
                NormalMap = "_Matcap1NormalMap",
                UvToBlend = "_Matcap2UVToBlend", BlendVector = "_MatCap2ndBlendUV1",
            };
            yield return new MatcapSlot
            {
                Keyword = "POI_MATCAP2", Toggle = "_Matcap3Enable",
                CustomNormal = "POI_MATCAP2_CUSTOM_NORMAL",
                CustomNormalToggle = "_Matcap2CustomNormal",
                Matcap = "_Matcap3", Mask = "_Matcap3Mask",
                NormalMap = "_Matcap2NormalMap",
                UvToBlend = "_Matcap3UVToBlend", BlendVector = "_MatCap3rdBlendUV1",
            };
            yield return new MatcapSlot
            {
                Keyword = "POI_MATCAP3", Toggle = "_Matcap4Enable",
                CustomNormal = "POI_MATCAP3_CUSTOM_NORMAL",
                CustomNormalToggle = "_Matcap3CustomNormal",
                Matcap = "_Matcap4", Mask = "_Matcap4Mask",
                NormalMap = "_Matcap3NormalMap",
                UvToBlend = "_Matcap4UVToBlend", BlendVector = "_MatCap4thBlendUV1",
            };
        }

        /// <summary>
        /// A matcap slot with its custom normal on and all three
        /// textures assigned. The blend selector keeps its default 1
        /// and the blend vector its default 0.
        /// </summary>
        private static Material NewMatcapMaterial(
            PoiyomiReviewedFixture fixture, MatcapSlot slot, bool twoPass)
        {
            var material = NewMainMaterial(fixture, twoPass);
            material.SetFloat(slot.Toggle, 1f);
            material.EnableKeyword(slot.Keyword);
            material.SetFloat(slot.CustomNormalToggle, 1f);
            material.EnableKeyword(slot.CustomNormal);
            material.SetTexture(slot.Matcap, fixture.NewRouteTexture(64));
            material.SetTexture(slot.Mask, fixture.NewRouteTexture(64));
            material.SetTexture(slot.NormalMap, fixture.NewRouteTexture(64));
            return material;
        }

        [Test]
        public void AMatcapSlotMovesItsMaskAndNormalMap(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, twoPass);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), slot.Mask, slot.NormalMap);
        }

        // P10-AT-135: the shader samples the custom normal map only
        // inside the block of its slot. With the slot off, an assigned
        // normal map is never read, so its transform does not matter.
        [Test]
        public void ACustomNormalMapWithItsSlotOffIsInert(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat(slot.CustomNormalToggle, 1f);
            material.EnableKeyword(slot.CustomNormal);
            material.SetTexture(slot.NormalMap, fixture.NewRouteTexture(64));
            material.SetTextureScale(slot.NormalMap, new Vector2(2f, 2f));

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Falsifier 8: the matcap texture reads a view coordinate -----
        // 10.0 samples the matcap texture at the view based matcap
        // coordinate (P10-AT-136), blended toward the mesh coordinate
        // of its blend selector by the blend vector (P10-AT-137). Wrong
        // verdict W8 routes the matcap texture as a UV0 companion at the
        // selector of its mask, so the page would move a texture that
        // never reads UV0, and a blend toward UV0 would pass.
        [Test]
        public void TheMatcapTextureStaysBound(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, false);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(
                outcome.Use.Companions.Select(companion => companion.Property),
                Does.Not.Contain(slot.Matcap),
                "the matcap texture reads the view coordinate, so it stays" +
                " bound");
        }

        [Test]
        public void AMatcapBlendTowardUvZeroRefuses(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot,
            [Values(0f, 6f, 7f, 10f, 0.5f, float.NaN)] float selector)
        {
            // H15: selector 6 is the polar UV0 data, 7 is UV0 while
            // distortion is off, 10 is the unclassed screen coordinate,
            // and a fraction or a NaN counts as UV0 (P10-AT-009).
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, false);
            material.SetFloat(slot.UvToBlend, selector);
            material.SetVector(slot.BlendVector, new Vector4(0.5f, 0f, 0f, 0f));

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + slot.UvToBlend + "'");
        }

        // H15: a NaN on x or y makes the matcap coordinate NaN with or
        // without a page, so a rule that tests 'Abs(x) > 0' and admits a
        // NaN would not show a difference. The two NaN cases pin the
        // exact-compare contract: deliberately conservative refusals.
        // The fraction (0, 0.25) blends toward UV0 and refuses under any
        // rule.
        private static IEnumerable<Vector4> NonZeroBlends()
        {
            yield return new Vector4(float.NaN, 0f, 0f, 0f);
            yield return new Vector4(0f, float.NaN, 0f, 0f);
            yield return new Vector4(0f, 0.25f, 0f, 0f);
        }

        [Test]
        public void ANonZeroMatcapBlendTowardUvZeroRefuses(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot,
            [ValueSource(nameof(NonZeroBlends))] Vector4 blend)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, false);
            material.SetFloat(slot.UvToBlend, 0f);
            material.SetVector(slot.BlendVector, blend);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + slot.UvToBlend + "'");
        }

        // A UV mode outside 0 to 4 leaves the coordinate of the previous
        // slot in place (getMatcapUV keeps its inout coordinate, and the
        // slots share it, P10-AT-137). So a slot whose matcap is the
        // white default can still hand a blend toward UV0 to a later
        // slot. Wrong verdict W8b checks the blend only for a slot
        // whose matcap is assigned, and admits this pair.
        [Test]
        public void AMatcapBlendTowardUvZeroRefusesWithoutItsTexture()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat("_MatcapEnable", 1f);
            material.EnableKeyword("POI_MATCAP0");
            material.SetFloat("_MatcapUVToBlend", 0f);
            material.SetVector("_MatCapBlendUV1", new Vector4(0.5f, 0f, 0f, 0f));
            material.SetFloat("_Matcap2Enable", 1f);
            material.EnableKeyword("COLOR_GRADING_HDR_3D");
            material.SetFloat("_Matcap2UVMode", 5f);
            material.SetTexture("_Matcap2", fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_MatcapUVToBlend'");
        }

        // The no-op guard of Falsifier 8: a blend toward UV1 never reads
        // the page coordinate, so the matcap stays bound and the use is
        // admitted.
        [Test]
        public void AMatcapBlendTowardUvOneIsAdmitted(
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, false);
            material.SetFloat(slot.UvToBlend, 1f);
            material.SetVector(slot.BlendVector, new Vector4(0.5f, 0.5f, 0f, 0f));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), slot.Mask, slot.NormalMap);
        }

        // --- Q3 rim lighting (P10-AT-140 to P10-AT-145) ------------------

        public sealed class RimCase
        {
            internal string Name;
            internal string Keyword;
            internal string Toggle;
            internal string StyleProperty;
            internal float StyleValue;
            internal string[] StyleSet;
            internal string[] Textures;

            public override string ToString()
            {
                return Name;
            }
        }

        private static readonly string[] RimStyles =
        {
            "_RIMSTYLE_POIYOMI", "_RIMSTYLE_UTS2", "_RIMSTYLE_LILTOON",
        };

        private static readonly string[] Rim2Styles =
        {
            "_RIM2STYLE_POIYOMI", "_RIM2STYLE_UTS2", "_RIM2STYLE_LILTOON",
        };

        private static IEnumerable<RimCase> RimCases()
        {
            string[][] textures =
            {
                new[] { "_RimMask", "_RimTex" },
                new[] { "_Set_RimLightMask" },
                new[] { "_RimColorTex" },
            };
            string[][] textures2 =
            {
                new[] { "_Rim2Mask", "_Rim2Tex" },
                new[] { "_Set_Rim2LightMask" },
                new[] { "_Rim2ColorTex" },
            };
            for (var style = 0; style < 3; style++)
            {
                yield return new RimCase
                {
                    Name = RimStyles[style], Keyword = "_GLOSSYREFLECTIONS_OFF",
                    Toggle = "_EnableRimLighting", StyleProperty = "_RimStyle",
                    StyleValue = style, StyleSet = RimStyles,
                    Textures = textures[style],
                };
                yield return new RimCase
                {
                    Name = Rim2Styles[style], Keyword = "POI_RIM2",
                    Toggle = "_EnableRim2Lighting", StyleProperty = "_Rim2Style",
                    StyleValue = style, StyleSet = Rim2Styles,
                    Textures = textures2[style],
                };
            }

            yield return new RimCase
            {
                Name = "_POI_DEPTH_RIMLIGHT", Keyword = "_POI_DEPTH_RIMLIGHT",
                Toggle = "_EnableDepthRimLighting",
                Textures = new[] { "_DepthRimMask" },
            };
        }

        private static Material NewRimMaterial(
            PoiyomiReviewedFixture fixture, RimCase rimCase, bool twoPass)
        {
            var material = NewMainMaterial(fixture, twoPass);
            material.SetFloat(rimCase.Toggle, 1f);
            material.EnableKeyword(rimCase.Keyword);
            if (rimCase.StyleProperty != null)
            {
                material.SetFloat(rimCase.StyleProperty, rimCase.StyleValue);
                foreach (var style in rimCase.StyleSet)
                {
                    material.DisableKeyword(style);
                }

                material.EnableKeyword(rimCase.StyleSet[(int)rimCase.StyleValue]);
            }

            foreach (var texture in rimCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            return material;
        }

        [Test]
        public void ARimFeatureMovesItsTextures(
            [ValueSource(nameof(RimCases))] RimCase rimCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewRimMaterial(fixture, rimCase, twoPass);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), rimCase.Textures);
        }

        // P10-AT-143: a style keyword gates its textures only inside the
        // block of its rim keyword. A fresh material holds the Poiyomi
        // style with rim lighting off, so its rim textures are never
        // read, whatever their transform.
        [Test]
        public void RimTexturesWithRimLightingOffAreInert()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            Assert.That(
                material.IsKeywordEnabled("_RIMSTYLE_POIYOMI"), Is.True,
                "fixture precondition: a fresh material holds the Poiyomi" +
                " rim style");
            foreach (var texture in new[] { "_RimMask", "_RimTex", "_Rim2Mask", "_Rim2Tex" })
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
                material.SetTextureScale(texture, new Vector2(2f, 2f));
            }

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Falsifier 9: the depth rim mask transform -------------------
        // The Properties block marks the depth rim mask [TextureNoSO],
        // which only hides the tiling field. The shader still reads
        // _DepthRimMask_ST (P10-AT-144). Wrong verdict W9 trusts the
        // attribute and routes the mask without a transform, so a
        // tiled mask moves into a page.
        [Test]
        public void ATiledDepthRimMaskOnUvZeroRefuses(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var depth = RimCases().Single(
                rimCase => rimCase.Keyword == "_POI_DEPTH_RIMLIGHT");
            var material = NewRimMaterial(fixture, depth, twoPass);
            material.SetTextureScale("_DepthRimMask", new Vector2(2f, 2f));

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.NonIdentityTransform,
                "_DepthRimMask_ST");
        }
    }
}
