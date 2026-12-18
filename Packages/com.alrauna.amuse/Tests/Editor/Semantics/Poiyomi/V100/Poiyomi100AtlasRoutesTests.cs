using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The reviewed atlas route of the Poiyomi 10.0.29 rows. The
    /// source tests check the route data against the installed
    /// 10.0.29 files. The capture tests run the real capture on
    /// materials of the installed 10.0.29 shaders. The row IDs name
    /// the ledger rows of the 2026-12-18 Poiyomi 10.0 atlas review
    /// (docs/decisions.md "Attestation").
    /// </summary>
    public sealed class Poiyomi100AtlasRoutesTests
    {
        private const string TenZero29MainHash =
            "86241bb5aa720be7b281c0f9a701fbb735a753c5e50278445bf65566e1413448";
        private const string TenZero29TwoPassHash =
            "c134c73a4cc2f6df9d81c3187f19dd126d712d628f074f31e22d381fe83e2f25";

        private static TenZeroSource[] sources;

        private static TenZeroSource SourceOf(bool twoPass)
        {
            sources ??= new[]
            {
                TenZeroSource.Load(
                    PoiyomiSourceAttestation.TenZeroMainShaderGuid,
                    TenZero29MainHash),
                TenZeroSource.Load(
                    PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid,
                    TenZero29TwoPassHash),
            };
            return sources[twoPass ? 1 : 0];
        }

        private static AtlasRouteTable Table =>
            AtlasRouteTable.Poiyomi100ReviewedMainColor;

        // --- the row gate ------------------------------------------------

        /// <summary>
        /// The 10.0.29 rows take the 10.0 table. The 10.0.32 rows were
        /// not reviewed (H4), so they keep no table and refuse with
        /// NoRouteTable. No 10.0 row takes a 9.3 table.
        /// </summary>
        [Test]
        public void OnlyTheTenZeroTwentyNineRowsTakeTheTenZeroTable()
        {
            var tenZero = PoiyomiSourceAttestation.AdmittedSources()
                .Where(row => row.Generation == PoiyomiShaderGeneration.V100)
                .ToList();
            Assert.That(tenZero, Has.Count.EqualTo(4));
            foreach (var row in tenZero)
            {
                var reviewed =
                    row.NormalizedSourceHash == TenZero29MainHash ||
                    row.NormalizedSourceHash == TenZero29TwoPassHash;
                Assert.That(
                    row.AtlasRouteReviewed, Is.EqualTo(reviewed),
                    "only the 10.0.29 rows carry the atlas flag: " +
                    row.NormalizedSourceHash);
                Assert.That(
                    AtlasUseCapture.PoiyomiTableOf(row),
                    reviewed ? Is.SameAs(Table) : Is.Null,
                    "the row " + row.NormalizedSourceHash +
                    " must map to its own generation's table");
            }
        }

        // --- P10-AT-080: the placeholder free keyword sets ---------------

        private static readonly Regex PragmaLine = new Regex(
            @"^[ \t]*#pragma[ \t]+(\w+)([^\n]*)$", RegexOptions.Multiline);

        /// <summary>
        /// Every <c>shader_feature</c> set of the file with two or more
        /// keywords and no <c>_</c> placeholder, in order of first
        /// declaration. Every <c>multi_compile</c> set of both 10.0.29
        /// files has a <c>_</c> placeholder, which the second assertion
        /// of the test pins.
        /// </summary>
        private static List<string[]> PlaceholderFreeSetsOf(
            string text, List<string> multiCompileWithoutPlaceholder)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var sets = new List<string[]>();
            foreach (Match match in PragmaLine.Matches(text))
            {
                var directive = match.Groups[1].Value;
                var arguments = match.Groups[2].Value;
                var comment = arguments.IndexOf("//", StringComparison.Ordinal);
                if (comment >= 0)
                {
                    arguments = arguments.Substring(0, comment);
                }

                var keywords = arguments.Split(
                    new[] { ' ', '\t', '\r' },
                    StringSplitOptions.RemoveEmptyEntries);
                if (keywords.Length < 2 ||
                    keywords.Any(keyword => keyword.Trim('_').Length == 0))
                {
                    continue;
                }

                if (directive.StartsWith("multi_compile", StringComparison.Ordinal))
                {
                    multiCompileWithoutPlaceholder.Add(match.Value.Trim());
                    continue;
                }

                if (directive.StartsWith("shader_feature", StringComparison.Ordinal) &&
                    seen.Add(string.Join(" ", keywords)))
                {
                    sets.Add(keywords);
                }
            }

            return sets;
        }

        [Test]
        public void PlaceholderFreeKeywordSetsMatchTheInstalledSource(
            [Values(false, true)] bool twoPass)
        {
            var multiCompile = new List<string>();
            var derived = PlaceholderFreeSetsOf(
                SourceOf(twoPass).Text, multiCompile);

            Assert.That(
                Table.PlaceholderFreeKeywordSets
                    .Select(set => string.Join(" ", set)),
                Is.EqualTo(derived.Select(set => string.Join(" ", set))),
                "the table must list every placeholder free set of the" +
                " 10.0.29 file in declaration order");
            Assert.That(
                multiCompile, Is.Empty,
                "every multi_compile set must keep its '_' placeholder");
        }

        // --- P10-AT-081 (H8, KD5): the removable guards ------------------
        // A6.1 checks only removed ifdef blocks. The empty-set check of
        // the locked reproduction can fire for a 10.0 set only when the
        // first keyword of the set guards code with a simple '#ifdef'
        // line, the form the lock aligner records as an ifdef block.

        private static readonly Regex SimpleIfdef = new Regex(
            @"^[ \t]*#ifdef[ \t]+([A-Za-z_][A-Za-z0-9_]*)[ \t]*\r?$",
            RegexOptions.Multiline);

        [Test]
        public void EachSetsFirstKeywordGuardsCodeWithASimpleIfdef(
            [Values(false, true)] bool twoPass)
        {
            var guarded = new HashSet<string>(
                SimpleIfdef.Matches(SourceOf(twoPass).Text)
                    .Cast<Match>()
                    .Select(match => match.Groups[1].Value),
                StringComparer.Ordinal);

            foreach (var set in Table.PlaceholderFreeKeywordSets)
            {
                Assert.That(
                    guarded, Does.Contain(set[0]),
                    "the first keyword of the set must guard a removable" +
                    " '#ifdef' block, so A6.1 can see its removal");
            }
        }

        // --- P10-AT-040 to P10-AT-075: the allowed keywords -------------

        /// <summary>
        /// Every allowed keyword is a shader_feature keyword of both
        /// 10.0.29 files, classified by the live-value review, and not
        /// refused there.
        /// </summary>
        [Test]
        public void EveryAllowedKeywordIsAClassifiedTenZeroKeyword(
            [Values(false, true)] bool twoPass)
        {
            var source = SourceOf(twoPass);
            foreach (var keyword in Table.AllowedKeywords)
            {
                Assert.That(
                    source.ShaderFeatureKeywords, Does.Contain(keyword));
                Assert.That(
                    Poiyomi100LiveValues.ClassifiedKeywords,
                    Does.Contain(keyword));
                Assert.That(
                    Poiyomi100LiveValues.RefusedKeywords,
                    Does.Not.Contain(keyword));
            }

            Assert.That(
                Table.AllowedKeywords,
                Is.Unique,
                "the allowed list holds each keyword once");
        }

        /// <summary>
        /// Every line that the admitted variants can compile and that
        /// names a texture of the Properties block or reads a mesh
        /// coordinate. A line compiles in an admitted variant when its
        /// condition holds with every shader_feature keyword outside
        /// the allowed list undefined and with <c>OPTIMIZER_ENABLED</c>
        /// undefined, as for an unlocked material. Every other macro
        /// stays free, which over-approximates what compiles.
        /// </summary>
        private static Dictionary<string, List<int>> AdmittedCoordinateLines(
            TenZeroSource source, ISet<string> allowed)
        {
            var lines = source.Text.Split('\n');
            var textures = TextureProperties(source.Text);
            var tokens = new List<string>
            {
                "uv", "uv0", "uv1", "uv2", "uv3", "vertexUV", "dx", "dy",
            };
            foreach (var texture in textures)
            {
                tokens.Add(texture);
                tokens.Add(texture + "_ST");
                tokens.Add(texture + "_TexelSize");
                tokens.Add("sampler" + texture);
            }

            var textureSet = new HashSet<string>(textures, StringComparer.Ordinal);
            var memo = new Dictionary<ConditionNode[], bool>();
            var found = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var token in tokens)
            {
                foreach (var read in source.ReadsOf(token))
                {
                    var text = Normalize(lines[read.Line - 1]);
                    var coordinateToken = !textureSet.Contains(token) &&
                        !token.EndsWith("_ST", StringComparison.Ordinal) &&
                        !token.EndsWith("_TexelSize", StringComparison.Ordinal) &&
                        !token.StartsWith("sampler", StringComparison.Ordinal);
                    if (coordinateToken && !Coordinate.IsMatch(text))
                    {
                        continue;
                    }

                    if (!memo.TryGetValue(read.Condition, out var compiles))
                    {
                        compiles = source.CompilesWithOnly(read.Condition, allowed);
                        memo[read.Condition] = compiles;
                    }

                    if (!compiles)
                    {
                        continue;
                    }

                    if (!found.TryGetValue(text, out var at))
                    {
                        at = new List<int>();
                        found[text] = at;
                    }

                    if (!at.Contains(read.Line))
                    {
                        at.Add(read.Line);
                    }
                }
            }

            return found;
        }

        private static readonly Regex Coordinate = new Regex(
            @"uv\[|\.uv[0-3]\b|\bvertexUV\s*\(|poiMesh\.d[xy]\b");

        private static readonly Regex TextureEntry = new Regex(
            @"^[ \t]*(?:\[[^\]\n]*\][ \t]*)*([A-Za-z_][A-Za-z0-9_]*)[ \t]*\([ \t]*"".*""[ \t]*,[ \t]*(?:2D|3D|Cube|2DArray|CubeArray|Any)[ \t]*\)[ \t]*=",
            RegexOptions.Multiline);

        /// <summary>
        /// The texture typed entries of the Properties block, which
        /// ends at the SubShader line.
        /// </summary>
        private static List<string> TextureProperties(string text)
        {
            var end = Regex.Match(text, @"^\s*SubShader\b", RegexOptions.Multiline);
            Assert.That(end.Success, Is.True, "the file has a SubShader");
            return TextureEntry.Matches(text.Substring(0, end.Index))
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .Distinct()
                .ToList();
        }

        private static string Normalize(string line)
        {
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line.Substring(0, comment);
            }

            return Regex.Replace(line, @"\s+", " ").Trim();
        }

        /// <summary>
        /// The reviewed lines. Each names its ledger row. The two
        /// 10.0.29 files hold the same lines.
        /// </summary>
        private static readonly (string Row, string Text)[] ReviewedLines =
        {
            ("P10-AT-031", "#define POI_SAFE_MAINTEX_RGB0 half4(UNITY_SAMPLE_TEX2D_LOD(_MainTex, float2(0, 0), 0).rgb * .0001h, 0.0h)"),
            ("P10-AT-014", "half3 normal = PoiUnpackNormalScale(normalTexture.Sample(mainSampler, POI_PAN_UV(poiUV(poiMesh.uv[normalUV], normal_ST), normalPan)), normalIntensity);"),
            ("P10-AT-013", "float4 uv[2] : TEXCOORD0;"),
            ("P10-AT-013", "float2 uv[11];"),
            ("P10-AT-013", "float2 vertexUV(in VertexOut o, int index)"),
            ("P10-AT-013", "return o.uv[0].xy * w0 + o.uv[0].zw * w1 + o.uv[1].xy * w2 + o.uv[1].zw * w3;"),
            ("P10-AT-013", "float2 vertexUV(in appdata v, int index)"),
            ("P10-AT-013", "return v.uv0.xy * w0 + v.uv1.xy * w1 + v.uv2.xy * w2 + v.uv3.xy * w3;"),
            ("P10-AT-024", "half uzumoreMask = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_UzumoreMask, _linear_repeat, uv, 0)[_UzumoreMaskChannel];"),
            ("P10-AT-013", "o.uv[0] = float4(v.uv0.xy, v.uv1.xy);"),
            ("P10-AT-013", "o.uv[1] = float4(v.uv2.xy, v.uv3.xy);"),
            ("P10-AT-006", "blockerUV += (v.uv0.xy * (_RenderingAOBlockerUVChannel == 0));"),
            ("P10-AT-006", "blockerUV += (v.uv1.xy * (_RenderingAOBlockerUVChannel == 1));"),
            ("P10-AT-006", "blockerUV += (v.uv2.xy * (_RenderingAOBlockerUVChannel == 2));"),
            ("P10-AT-006", "blockerUV += (v.uv3.xy * (_RenderingAOBlockerUVChannel == 3));"),
            ("P10-AT-024", "maskUV = poiUV(vertexUV(v, _UzumoreMaskUV), _UzumoreMask_ST);"),
            ("P10-AT-013", "OUTPUT_LIGHTMAP_UV(v.uv1.xy, unity_LightmapST, o.lightmapUV.xy);"),
            ("P10-AT-013", "o.lightmapUV.zw = v.uv2.xy * unity_DynamicLightmapST.xy + unity_DynamicLightmapST.zw;"),
            ("P10-AT-022", "half4 outlineMaskTex = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_OutlineMask, _linear_repeat, poiUV(vertexUV(v, _OutlineMaskUV), _OutlineMask_ST) + POI_TIME.x * _OutlineMaskPan, 0);"),
            ("P10-AT-013", "POI_TRANSFER_SHADOW(o, o.uv[0].xy);"),
            ("P10-AT-005", "poiFragData.alpha *= 1 + max(0, CalcMipLevel(poiMesh.uv[0] * _MainTex_TexelSize.zw)) * _AlphaMipScale;"),
            ("P10-AT-021", "alphaMaskTex = POI2D_SAMPLER_PAN(_AlphaMask, _MainTex, poiUV(poiMesh.uv[_AlphaMaskUV], _AlphaMask_ST), _AlphaMaskPan.xy);"),
            ("P10-AT-020", "poiMesh.tangentSpaceNormal = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_BumpMap, _MainTex, poiUV(poiMesh.uv[_BumpMapUV].xy, _BumpMap_ST), _BumpMapPan, _BumpMapStochastic), _BumpScale);"),
            ("P10-AT-009", "float2 delta = poiMesh.uv[_PolarUV] - _PolarCenter;"),
            ("P10-AT-014", "matcapUV = lerp(matcapUV, poiMesh.uv[matcapUVToBlend], matCapBlendUV);"),
            ("P10-AT-009", "poiMesh.uv[0] = i.uv[0].xy;"),
            ("P10-AT-009", "poiMesh.uv[1] = i.uv[0].zw;"),
            ("P10-AT-009", "poiMesh.uv[2] = i.uv[1].xy;"),
            ("P10-AT-009", "poiMesh.uv[3] = i.uv[1].zw;"),
            ("P10-AT-009", "poiMesh.uv[4] = poiMesh.uv[0];"),
            ("P10-AT-009", "poiMesh.uv[5] = poiMesh.uv[0];"),
            ("P10-AT-009", "poiMesh.uv[6] = poiMesh.uv[0];"),
            ("P10-AT-009", "poiMesh.uv[7] = poiMesh.uv[0];"),
            ("P10-AT-009", "poiMesh.uv[8] = poiMesh.uv[0];"),
            ("P10-AT-012", "poiMesh.dx = ddx(poiMesh.uv[0]);"),
            ("P10-AT-012", "poiMesh.dy = ddy(poiMesh.uv[0]);"),
            ("P10-AT-007", "poiMesh.uv[0] = applyUVSettings(poiMesh.uv[0], _UVSettingsTiling0, _UVSettingsOffset0, _UVSettingsAngle0, _UVSettingsPan0, _UVSettingsRotate0);"),
            ("P10-AT-011", "poiMesh.uv[1] = applyUVSettings(poiMesh.uv[1], _UVSettingsTiling1, _UVSettingsOffset1, _UVSettingsAngle1, _UVSettingsPan1, _UVSettingsRotate1);"),
            ("P10-AT-011", "poiMesh.uv[2] = applyUVSettings(poiMesh.uv[2], _UVSettingsTiling2, _UVSettingsOffset2, _UVSettingsAngle2, _UVSettingsPan2, _UVSettingsRotate2);"),
            ("P10-AT-011", "poiMesh.uv[3] = applyUVSettings(poiMesh.uv[3], _UVSettingsTiling3, _UVSettingsOffset3, _UVSettingsAngle3, _UVSettingsPan3, _UVSettingsRotate3);"),
            ("P10-AT-008", "poiMesh.uv[0].x += 1.0;"),
            ("P10-AT-011", "poiMesh.uv[1].x += 1.0;"),
            ("P10-AT-011", "poiMesh.uv[2].x += 1.0;"),
            ("P10-AT-011", "poiMesh.uv[3].x += 1.0;"),
            ("P10-AT-010", "poiMesh.uv[4] = calculatePanosphereUV(poiMesh, _PanoUseBothEyes, _StereoEnabled);"),
            ("P10-AT-010", "poiMesh.uv[5] = calculateWorldUV(poiMesh);"),
            ("P10-AT-010", "poiMesh.uv[8] = calculatelocalUV(poiMesh);"),
            ("P10-AT-010", "poiMesh.uv[9] = calculateViewNormalUV(poiMesh, poiCam);"),
            ("P10-AT-010", "poiMesh.uv[10] = calculateScreenSpaceUV(i.pos);"),
            ("P10-AT-009", "poiMesh.uv[6] = calculatePolarCoordinate(poiMesh);"),
            ("P10-AT-001", "float2 mainUV = poiUV(poiMesh.uv[_MainTexUV].xy, _MainTex_ST);"),
            ("P10-AT-003", "mainUV = sharpSample(_MainTex_TexelSize, mainUV);"),
            ("P10-AT-001", "float4 mainTexture = POI2D_SAMPLER_PAN_STOCHASTIC(_MainTex, _MainTex, mainUV, _MainTexPan, _MainTexStochastic);"),
            ("P10-AT-022", "half OutlineMask = UNITY_SAMPLE_TEX2D_SAMPLER(_OutlineMask, _linear_repeat, TRANSFORM_TEX(poiMesh.uv[_OutlineMaskUV], _OutlineMask) + POI_TIME.x * _OutlineMaskPan)[_OutlineMaskChannel];"),
            ("P10-AT-023", "float4 col = POI2D_SAMPLER_PAN(_OutlineTexture, _MainTex, poiUV(poiMesh.uv[_OutlineTextureUV], _OutlineTexture_ST), _OutlineTexturePan);"),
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
        /// The admitted variants read a mesh coordinate or name a
        /// texture only on the reviewed lines. A new admitted keyword,
        /// or a source with another sample, changes the set and fails
        /// here until the review covers it. No found line may name a
        /// neutral texture, because the table keeps a neutral bound
        /// without any route check (P10-AT-030).
        /// </summary>
        [Test]
        public void AdmittedVariantsReadCoordinatesAndTexturesOnlyOnReviewedLines(
            [Values(false, true)] bool twoPass)
        {
            var allowed = new HashSet<string>(
                Table.AllowedKeywords, StringComparer.Ordinal);
            var found = AdmittedCoordinateLines(SourceOf(twoPass), allowed);
            var reviewed = new HashSet<string>(
                ReviewedLines.Select(row => row.Text), StringComparer.Ordinal);

            var unreviewed = found.Keys
                .Where(text => !reviewed.Contains(text))
                .OrderBy(text => text, StringComparer.Ordinal)
                .Select(text => found[text][0] + ": " + text)
                .ToList();
            var gone = reviewed
                .Where(text => !found.ContainsKey(text))
                .OrderBy(text => text, StringComparer.Ordinal)
                .ToList();
            Assert.That(
                unreviewed, Is.Empty,
                "admitted code reads a coordinate or a texture on lines" +
                " the review did not cover:\n" + string.Join("\n", unreviewed));
            Assert.That(
                gone, Is.Empty,
                "reviewed lines no admitted variant compiles any more:\n" +
                string.Join("\n", gone));

            var neutralReads = new List<string>();
            foreach (var neutral in Table.NeutralProperties)
            {
                var name = new Regex(
                    @"\b(?:sampler)?" + neutral + @"(?:_ST|_TexelSize)?\b");
                neutralReads.AddRange(found.Keys
                    .Where(text => name.IsMatch(text))
                    .Select(text => neutral + " at " + found[text][0] + ": " + text));
            }

            Assert.That(
                neutralReads, Is.Empty,
                "an admitted line names a neutral texture, so the table" +
                " would keep a read texture without a route:\n" +
                string.Join("\n", neutralReads));
        }

        // The no-op guard of the line test: one queued keyword adds
        // unreviewed reads, so the reader is not blind.
        [Test]
        public void AQueuedKeywordAddsUnreviewedLines()
        {
            var allowed = new HashSet<string>(
                Table.AllowedKeywords, StringComparer.Ordinal)
            {
                "POI_BACKFACE",
            };
            var found = AdmittedCoordinateLines(SourceOf(false), allowed);
            var reviewed = new HashSet<string>(
                ReviewedLines.Select(row => row.Text), StringComparer.Ordinal);

            Assert.That(
                found.Keys.Where(text => !reviewed.Contains(text)),
                Has.Some.Contains("_BackFaceTexture"),
                "the back face keyword samples its texture at a mesh" +
                " coordinate");
        }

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

        // --- capture: the fresh material and the table rule --------------

        private static Material NewMainMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass)
        {
            var material = fixture.NewTenZeroMaterial(twoPass);
            material.SetTexture("_MainTex", fixture.NewRouteTexture(64));
            return material;
        }

        /// <summary>
        /// A fresh 10.0.29 material with a main texture is admitted.
        /// Its six default keywords are allowed, its seven default
        /// textures are neutral, and every table value holds.
        /// </summary>
        [Test]
        public void AFreshTenZeroMaterialIsAdmitted(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        [TestCase("_MainTexUV", 1f)]
        [TestCase("_MainPixelMode", 1f)]
        [TestCase("_MainTexStochastic", 1f)]
        [TestCase("_RenderingAOBlockerEnabled", 1f)]
        [TestCase("_MainTexUV", float.NaN)]
        public void AMainValueOtherThanZeroRefuses(string property, float value)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat(property, value);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + property + "'");
        }

        [Test]
        public void SharpenedAlphaToCoverageRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat("_AlphaToCoverage", 1f);
            material.SetFloat("_AlphaSharpenedA2C", 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_AlphaSharpenedA2C'");
        }

        // --- Falsifier 2: the 10.0 UV settings of UV0 --------------------
        // 10.0 transforms UV0 before every sample (P10-AT-007,
        // P10-AT-008). The 9.3 rules never read these values, so a
        // capture that applies them admits a page whose coordinates
        // the shader tiles, turns, pans or shifts.
        private static IEnumerable<TestCaseData> UvSettingsCases()
        {
            yield return new TestCaseData(
                "_UVSettingsTiling0", (Action<Material>)(material =>
                    material.SetVector("_UVSettingsTiling0", new Vector4(2f, 1f, 0f, 0f))))
                .SetName("UvSettingsRefuse(Tiling0)");
            yield return new TestCaseData(
                "_UVSettingsOffset0", (Action<Material>)(material =>
                    material.SetVector("_UVSettingsOffset0", new Vector4(0f, 0.25f, 0f, 0f))))
                .SetName("UvSettingsRefuse(Offset0)");
            yield return new TestCaseData(
                "_UVSettingsPan0", (Action<Material>)(material =>
                    material.SetVector("_UVSettingsPan0", new Vector4(0.1f, 0f, 0f, 0f))))
                .SetName("UvSettingsRefuse(Pan0)");
            yield return new TestCaseData(
                "_UVSettingsAngle0", (Action<Material>)(material =>
                    material.SetFloat("_UVSettingsAngle0", 30f)))
                .SetName("UvSettingsRefuse(Angle0)");
            yield return new TestCaseData(
                "_UVSettingsRotate0", (Action<Material>)(material =>
                    material.SetFloat("_UVSettingsRotate0", 10f)))
                .SetName("UvSettingsRefuse(Rotate0)");
            yield return new TestCaseData(
                "_UVSettingsShiftBackfaceUV", (Action<Material>)(material =>
                    material.SetFloat("_UVSettingsShiftBackfaceUV", 1f)))
                .SetName("UvSettingsRefuse(ShiftBackfaceUV)");
        }

        [TestCaseSource(nameof(UvSettingsCases))]
        public void UvSettingsOfUvZeroRefuse(
            string property, Action<Material> change)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            change(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + property + "'");
        }

        // The no-op guard of Falsifier 2: the UV1 settings never touch
        // the page, so they leave the use admitted.
        [Test]
        public void UvSettingsOfUvOneAreAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetVector("_UVSettingsTiling1", new Vector4(2f, 3f, 0f, 0f));
            material.SetFloat("_UVSettingsAngle1", 30f);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        // --- capture: the companions -------------------------------------

        [Test]
        public void TheBumpMapMovesAtSelectorZero(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_BumpMap");
        }

        [Test]
        public void TheBumpMapStaysBoundOnUvOne()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            material.SetFloat("_BumpMapUV", 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // Selector 6 reads the polar coordinate of UV0, 7 is UV0 itself
        // while distortion is off, and 10 is the screen coordinate that
        // the review did not class (P10-AT-009).
        [TestCase(6f)]
        [TestCase(7f)]
        [TestCase(10f)]
        [TestCase(0.5f)]
        public void ABumpMapSelectorOutsideTheCoordinateRuleRefuses(float selector)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            material.SetFloat("_BumpMapUV", selector);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_BumpMapUV'");
        }

        [Test]
        public void AStochasticBumpMapOnUvZeroRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            material.SetFloat("_BumpMapStochastic", 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_BumpMapStochastic'");
        }

        [Test]
        public void TheAlphaMaskMovesOnlyWhileItsModeReadsIt(
            [Values(0f, 2f)] float mode)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_AlphaMask", fixture.NewRouteTexture(64));
            material.SetFloat("_MainAlphaMaskMode", mode);

            var outcome = fixture.CaptureSingle(material);

            if (mode == 0f)
            {
                PoiyomiReviewedFixture.AssertAdmitted(outcome);
                Assert.That(outcome.Use.Companions, Is.Empty);
            }
            else
            {
                PoiyomiReviewedFixture.AssertCompanion(outcome, "_AlphaMask");
            }
        }

        [Test]
        public void TheOutlineTexturesMoveAtSelectorZero(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_OutlineMask", fixture.NewRouteTexture(64));
            material.SetTexture("_OutlineTexture", fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material),
                "_OutlineMask",
                "_OutlineTexture");
        }

        // --- Falsifier 1: the 9.3 companion list applied to 10.0 ---------
        // A companion that 10.0 reads at another coordinate, or under
        // another gate, must refuse. The 9.3 route moves
        // _SmoothnessTex as raw UV0 under the lilToon stylized mode,
        // while 10.0 reads it at its own selector, here UV1
        // (P10-AT-025). The 9.3 route gates _UzumoreMask on a keyword
        // that 10.0 no longer declares, so it calls the mask inert,
        // while 10.0 samples it at UV0 whenever the effect toggle is on
        // (P10-AT-024).
        [Test]
        public void ASmoothnessTextureThatTenZeroReadsOnUvOneRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_SmoothnessTex", fixture.NewRouteTexture(64));
            material.SetFloat("_SmoothnessTexUV", 1f);
            material.SetFloat("_StylizedSpecular", 1f);
            material.EnableKeyword("POI_STYLIZED_StylizedSpecular");
            material.SetFloat("_StylizedReflectionMode", 1f);
            material.DisableKeyword("_STYLIZEDREFLECTIONMODE_UNITYCHAN");
            material.EnableKeyword("_STYLIZEDREFLECTIONMODE_LILTOON");

            var nineThree = AtlasRouteTable.PoiyomiReviewedMainColor
                .CompanionRoutes.Single(route => route.Property == "_SmoothnessTex");
            Assert.That(
                nineThree.UseOf(material, false), Is.EqualTo(AtlasRouteUse.Uv0),
                "fixture precondition: the 9.3 route would move the texture");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.KeywordNotAllowed,
                "POI_STYLIZED_StylizedSpecular");
        }

        [Test]
        public void AnUzumoreMaskThatTenZeroSamplesWithoutAKeywordRefuses(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_UzumoreMask", fixture.NewRouteTexture(64));
            material.SetFloat("_UzumoreCategoryToggle", 1f);
            material.SetFloat("_UzumoreEnabled", 1f);
            material.SetFloat("_UzumoreMaskUV", 0f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.UnlistedTexture,
                "_UzumoreMask");
        }

        // --- Falsifier 3: an empty placeholder free set on a 10.0 material
        // No keyword of the set is on, so Unity draws its first keyword
        // (INV1). A 10.0 table without its own set list reads the set
        // as off and admits the use.
        // The sets are literal, so the fixture does not read the list it
        // tests.
        public sealed class SetCase
        {
            internal string Mode;
            internal float EmptyValue;
            internal string[] Set;

            public override string ToString()
            {
                return Mode;
            }
        }

        private static IEnumerable<SetCase> SetCases()
        {
            yield return new SetCase
            {
                Mode = "_StochasticMode",
                EmptyValue = 3f,
                Set = new[]
                {
                    "_STOCHASTICMODE_DELIOT_HEITZ",
                    "_STOCHASTICMODE_HEXTILE",
                    "_STOCHASTICMODE_NONE",
                },
            };
            yield return new SetCase
            {
                Mode = "_LightingMode",
                EmptyValue = 9f,
                Set = new[]
                {
                    "_LIGHTINGMODE_TEXTURERAMP",
                    "_LIGHTINGMODE_MULTILAYER_MATH",
                    "_LIGHTINGMODE_SHADEMAP",
                    "_LIGHTINGMODE_REALISTIC",
                    "_LIGHTINGMODE_WRAPPED",
                    "_LIGHTINGMODE_SKIN",
                    "_LIGHTINGMODE_FLAT",
                    "_LIGHTINGMODE_CLOTH",
                    "_LIGHTINGMODE_SDF",
                },
            };
            yield return new SetCase
            {
                Mode = "_RimStyle",
                EmptyValue = 3f,
                Set = new[]
                {
                    "_RIMSTYLE_POIYOMI", "_RIMSTYLE_UTS2", "_RIMSTYLE_LILTOON",
                },
            };
            yield return new SetCase
            {
                Mode = "_Rim2Style",
                EmptyValue = 3f,
                Set = new[]
                {
                    "_RIM2STYLE_POIYOMI", "_RIM2STYLE_UTS2", "_RIM2STYLE_LILTOON",
                },
            };
            yield return new SetCase
            {
                Mode = "_StylizedReflectionMode",
                EmptyValue = 2f,
                Set = new[]
                {
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                    "_STYLIZEDREFLECTIONMODE_LILTOON",
                },
            };
        }

        [Test]
        public void AnEmptySetOfATenZeroMaterialRefuses(
            [ValueSource(nameof(SetCases))] SetCase setCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            foreach (var keyword in setCase.Set)
            {
                material.DisableKeyword(keyword);
            }

            material.SetFloat(setCase.Mode, setCase.EmptyValue);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.KeywordSetUnset,
                "'" + setCase.Set[0] + "'");
        }

        // The no-op guard of Falsifier 3: a fresh material holds one
        // allowed keyword of each set and is admitted (see
        // AFreshTenZeroMaterialIsAdmitted). Here every set holds its
        // other allowed keyword where one exists.
        [Test]
        public void AnotherAllowedKeywordOfEachSetIsAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat("_StochasticMode", 2f);
            material.DisableKeyword("_STOCHASTICMODE_DELIOT_HEITZ");
            material.EnableKeyword("_STOCHASTICMODE_NONE");
            material.SetFloat("_LightingMode", 2f);
            material.DisableKeyword("_LIGHTINGMODE_FLAT");
            material.EnableKeyword("_LIGHTINGMODE_WRAPPED");
            material.SetFloat("_RimStyle", 1f);
            material.DisableKeyword("_RIMSTYLE_POIYOMI");
            material.EnableKeyword("_RIMSTYLE_UTS2");
            material.SetFloat("_Rim2Style", 2f);
            material.DisableKeyword("_RIM2STYLE_POIYOMI");
            material.EnableKeyword("_RIM2STYLE_LILTOON");
            material.SetFloat("_StylizedReflectionMode", 1f);
            material.DisableKeyword("_STYLIZEDREFLECTIONMODE_UNITYCHAN");
            material.EnableKeyword("_STYLIZEDREFLECTIONMODE_LILTOON");

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        // --- Falsifier 4 (Review Focus 5): a keyword the review did not
        // admit. Every shader_feature keyword of the installed file that
        // is off the allow list must refuse with KeywordNotAllowed and
        // be named, so the list follows the source and shrinks as the
        // queued groups are admitted. Each case drives the keyword the
        // way the Properties block does, because Unity re-syncs a Thry
        // toggle or a KeywordEnum keyword from its float: a ThryToggle
        // sets its float to 1, and a KeywordEnum sets its mode and turns
        // off the other keywords of its set.

        private static readonly Regex ThryToggleAttribute = new Regex(
            @"\[ThryToggle\(\s*(\w+)\s*(?:,[^)\]]*)?\)\]");

        private static readonly Regex KeywordEnumAttribute = new Regex(
            @"\[KeywordEnum\(([^)\]]*)\)\]");

        private static readonly Regex PropertyEntry = new Regex(
            @"^[ \t]*((?:\[[^\]\n]*\][ \t]*)*)([A-Za-z_][A-Za-z0-9_]*)[ \t]*\(");

        private static readonly Regex AttributeOnlyLine = new Regex(
            @"^[ \t]*(?:\[[^\]\n]*\][ \t]*)+\r?$");

        private sealed class KeywordDriver
        {
            internal string Property;
            internal float Value;
            internal string[] Set;
        }

        /// <summary>
        /// The property that drives each keyword in the Properties
        /// block. An attribute may stand on its own line above the
        /// property. A KeywordEnum keyword is the property name, an
        /// underscore and the entry, in upper case with spaces as
        /// underscores, and its value is the entry index.
        /// </summary>
        private static Dictionary<string, KeywordDriver> KeywordDriversOf(string text)
        {
            var end = Regex.Match(text, @"^\s*SubShader\b", RegexOptions.Multiline);
            Assert.That(end.Success, Is.True, "the file has a SubShader");
            var drivers = new Dictionary<string, KeywordDriver>(StringComparer.Ordinal);
            var pending = string.Empty;
            foreach (var line in text.Substring(0, end.Index).Split('\n'))
            {
                if (AttributeOnlyLine.IsMatch(line))
                {
                    pending += line;
                    continue;
                }

                var entry = PropertyEntry.Match(line);
                var attributes = pending + (entry.Success ? entry.Groups[1].Value : string.Empty);
                pending = string.Empty;
                if (!entry.Success)
                {
                    continue;
                }

                var property = entry.Groups[2].Value;
                foreach (Match toggle in ThryToggleAttribute.Matches(attributes))
                {
                    drivers[toggle.Groups[1].Value] = new KeywordDriver
                    {
                        Property = property, Value = 1f, Set = new string[0],
                    };
                }

                var keywordEnum = KeywordEnumAttribute.Match(attributes);
                if (!keywordEnum.Success)
                {
                    continue;
                }

                var set = keywordEnum.Groups[1].Value
                    .Split(',')
                    .Select(name => (property + "_" + name.Trim())
                        .ToUpperInvariant()
                        .Replace(' ', '_'))
                    .ToArray();
                for (var index = 0; index < set.Length; index++)
                {
                    drivers[set[index]] = new KeywordDriver
                    {
                        Property = property, Value = index, Set = set,
                    };
                }
            }

            return drivers;
        }

        [Test]
        public void EveryKeywordOffTheAllowListRefusesWithKeywordNotAllowed(
            [Values(false, true)] bool twoPass)
        {
            var source = SourceOf(twoPass);
            var drivers = KeywordDriversOf(source.Text);
            var offList = source.ShaderFeatureKeywords
                .Where(keyword => !Table.AllowedKeywords.Contains(keyword))
                .OrderBy(keyword => keyword, StringComparer.Ordinal)
                .ToList();
            Assert.That(
                offList, Is.SupersetOf(Poiyomi100LiveValues.RefusedKeywords),
                "fixture precondition: the refused keywords are off the list");
            Assert.That(
                drivers.Keys.Intersect(offList).Count(), Is.GreaterThan(0),
                "fixture precondition: the Properties block drives some" +
                " keyword off the list");

            var notRefused = new List<string>();
            foreach (var keyword in offList)
            {
                using var fixture = new PoiyomiReviewedFixture();
                var material = NewMainMaterial(fixture, twoPass);
                if (drivers.TryGetValue(keyword, out var driver))
                {
                    material.SetFloat(driver.Property, driver.Value);
                    foreach (var member in driver.Set)
                    {
                        material.DisableKeyword(member);
                    }
                }

                material.EnableKeyword(keyword);

                var outcome = fixture.CaptureSingle(material);
                var named = new Regex(
                    @"(?<![A-Za-z0-9_])" + keyword + @"(?![A-Za-z0-9_])");
                if (outcome.Refusal != AtlasUseRefusal.KeywordNotAllowed ||
                    !named.IsMatch(outcome.Detail ?? string.Empty))
                {
                    notRefused.Add(
                        keyword + ": " + outcome.Refusal + ", " + outcome.Detail);
                }
            }

            Assert.That(
                notRefused, Is.Empty,
                "every keyword off the allow list must refuse by name");
        }

        // The no-op guard of Falsifier 4: admitted keywords that add
        // code without a coordinate read pass with their toggles on.
        [Test]
        public void AdmittedFeatureKeywordsAreAdmitted(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetFloat("_EnableMirrorOptions", 1f);
            material.EnableKeyword("POI_MIRROR");
            material.SetFloat("_PostProcess", 1f);
            material.EnableKeyword("POSTPROCESS");
            material.SetFloat("_BlackLightMaskingEnabled", 1f);
            material.EnableKeyword("POI_BLACKLIGHTMASKING");
            material.SetFloat("_BSSBloomfog", 1f);
            material.EnableKeyword("POIBS_BLOOMFOG");

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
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
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, false);
            material.SetFloat("_EmissionCenterOutEnabled" + slot.Suffix, 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_EmissionCenterOutEnabled" + slot.Suffix + "'");
        }

        [Test]
        public void AScrollingCurveOnUvZeroRefuses(
            [ValueSource(nameof(EmissionSlots))] EmissionSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEmissionMaterial(fixture, slot, false);
            material.SetTexture(
                "_EmissionScrollingCurve" + slot.Suffix,
                fixture.NewRouteTexture(64));
            material.SetFloat("_ScrollingEmission" + slot.Suffix, 1f);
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

        // --- Q8 hextile sampling (P10-AT-120, P10-AT-121) ---------------

        private static void HextileMode(Material material)
        {
            material.SetFloat("_StochasticMode", 1f);
            material.DisableKeyword("_STOCHASTICMODE_DELIOT_HEITZ");
            material.EnableKeyword("_STOCHASTICMODE_HEXTILE");
        }

        [Test]
        public void HextileModeMovesTheBumpMap(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            HextileMode(material);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_BumpMap");
        }

        // --- Falsifier 7: a stochastic flag in hextile mode ---------------
        // Hextile mode samples three rotated, offset cells when a
        // texture's stochastic flag is on (P10-AT-121), as Deliot-Heitz
        // does. Wrong verdict W7 reads the flags only in Deliot-Heitz
        // mode, so a hextile texture on UV0 with its flag on moves into
        // a page.
        [TestCase("_MainTexStochastic")]
        [TestCase("_BumpMapStochastic")]
        public void AStochasticTextureOnUvZeroInHextileModeRefuses(string flag)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            HextileMode(material);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            material.SetFloat(flag, 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + flag + "'");
        }

        // The no-op guard of Falsifier 7: a stochastic bump map on UV1
        // never touches the page, so it stays bound.
        [Test]
        public void AStochasticBumpMapOnUvOneInHextileModeStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            HextileMode(material);
            material.SetTexture("_BumpMap", fixture.NewRouteTexture(64));
            material.SetFloat("_BumpMapUV", 1f);
            material.SetFloat("_BumpMapStochastic", 1f);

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
            [ValueSource(nameof(MatcapSlots))] MatcapSlot slot)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMatcapMaterial(fixture, slot, false);
            material.SetFloat(slot.UvToBlend, 0f);
            material.SetVector(slot.BlendVector, new Vector4(0.5f, 0f, 0f, 0f));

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

        // --- Falsifier 5 (PF5): a locked 10.0 material --------------------
        // A locked material refuses before any route applies, whatever
        // its original row admits.
        [Test]
        public void ALockedTenZeroMaterialRefuses()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var locked = fixture.NewLockedTenZeroStandIn();

            var outcome = fixture.CaptureSingle(locked);

            Assert.That(outcome.Refusal, Is.EqualTo(AtlasUseRefusal.LockedShader));
            Assert.That(outcome.Use, Is.Null);
        }

        // --- H5: the live-value model on the 10.0 route ------------------

        /// <summary>
        /// An assigned texture of a refused feature with its keyword
        /// off is a dead value of the 10.0 model. The use is admitted
        /// and the key equals the key of the material without the
        /// texture. The control pair differs in a live value and must
        /// split the key. This also proves that the 10.0 table carries
        /// the 10.0 model (PF1): without a model the decal texture
        /// refuses as unlisted.
        /// </summary>
        [Test]
        public void RefusedFeatureTextureWithItsKeywordOffLeavesTheKey(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var main = fixture.NewRouteTexture(64);
            var decal = fixture.NewRouteTexture(64);
            var withDecal = fixture.NewTenZeroMaterial(twoPass);
            withDecal.SetTexture("_MainTex", main);
            foreach (var keyword in Poiyomi100LiveValues.RefusedKeywords)
            {
                Assert.That(
                    withDecal.IsKeywordEnabled(keyword), Is.False,
                    "fixture precondition: '" + keyword + "' is off");
            }

            withDecal.SetTexture("_DecalTexture", decal);
            withDecal.SetTextureScale("_DecalTexture", new Vector2(2f, 3f));
            withDecal.SetTextureOffset("_DecalTexture", new Vector2(0.25f, 0.5f));
            var outcomeWith = fixture.CaptureSingle(withDecal);
            PoiyomiReviewedFixture.AssertAdmitted(outcomeWith);

            var withoutDecal = fixture.NewTenZeroMaterial(twoPass);
            withoutDecal.SetTexture("_MainTex", main);
            withoutDecal.SetTextureScale("_DecalTexture", new Vector2(2f, 3f));
            withoutDecal.SetTextureOffset("_DecalTexture", new Vector2(0.25f, 0.5f));
            var outcomeWithout = fixture.CaptureSingle(withoutDecal);
            PoiyomiReviewedFixture.AssertAdmitted(outcomeWithout);

            Assert.That(
                outcomeWith.Use.MaterialKey,
                Is.EqualTo(outcomeWithout.Use.MaterialKey),
                "the dead decal texture and its transform leave the key");

            var control = fixture.NewTenZeroMaterial(twoPass);
            control.SetTexture("_MainTex", main);
            control.SetTexture("_DecalTexture", decal);
            control.SetTextureScale("_DecalTexture", new Vector2(2f, 3f));
            control.SetTextureOffset("_DecalTexture", new Vector2(0.25f, 0.5f));
            control.SetFloat("_BumpScale", 5f);
            var outcomeControl = fixture.CaptureSingle(control);
            PoiyomiReviewedFixture.AssertAdmitted(outcomeControl);
            Assert.That(
                outcomeControl.Use.MaterialKey,
                Is.Not.EqualTo(outcomeWith.Use.MaterialKey),
                "a live value change must split the key");
        }

        [Test]
        public void RefusedKeywordOnStillRefuses(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = fixture.NewTenZeroMaterial(twoPass);
            material.SetTexture("_DecalTexture", fixture.NewRouteTexture(64));
            material.EnableKeyword("GEOM_TYPE_BRANCH");

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.KeywordNotAllowed,
                "GEOM_TYPE_BRANCH");
        }
    }
}
