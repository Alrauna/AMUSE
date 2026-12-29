using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The reviewed atlas route of the Poiyomi 10.0 rows. The
    /// source tests check the route data against the installed
    /// 10.0 files. The capture tests run the real capture on
    /// materials of the installed 10.0 shaders. The row IDs name
    /// the ledger rows of the 2026-12-18 Poiyomi 10.0 atlas review
    /// (docs/decisions.md "Attestation"). This fixture holds the main
    /// route, the table and the source tests over every group; each
    /// feature group has its own fixture, as in 9.3:
    /// <see cref="Poiyomi100MatcapRimEmissionRoutesTests"/>,
    /// <see cref="Poiyomi100LightingRoutesTests"/>,
    /// <see cref="Poiyomi100ColorEffectsRoutesTests"/>,
    /// <see cref="Poiyomi100SpecularRoutesTests"/>,
    /// <see cref="Poiyomi100VertexAudioRoutesTests"/> and
    /// <see cref="Poiyomi100UvEffectsRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100AtlasRoutesTests
    {
        internal static TenZeroSource SourceOf(bool twoPass)
        {
            return Poiyomi100LiveValuesTests.Sources()[twoPass ? 1 : 0];
        }

        internal static AtlasRouteTable Table =>
            Poiyomi100AtlasTables.ReviewedMainColor;

        // --- the row gate ------------------------------------------------

        /// <summary>
        /// All six measured rows use the 10.0 table, never a 9.3 table.
        /// </summary>
        [Test]
        public void AllMeasuredReleasesTakeTheTenZeroTable()
        {
            var tenZero = PoiyomiSourceAttestation.AdmittedSources()
                .Where(row => row.Generation == PoiyomiShaderGeneration.V100)
                .ToList();
            Assert.That(tenZero, Has.Count.EqualTo(6));
            Assert.That(tenZero.Select(row => row.NormalizedSourceHash), Is.EquivalentTo(new[]
            {
                TenZeroSource.Main29, TenZeroSource.TwoPass29,
                TenZeroSource.Main32, TenZeroSource.TwoPass32,
                TenZeroSource.Main33, TenZeroSource.TwoPass33,
            }));
            foreach (var row in tenZero)
            {
                Assert.That(row.AtlasRouteReviewed, Is.True, row.NormalizedSourceHash);
                Assert.That(
                    PoiyomiAtlasTables.ForRow(row), Is.SameAs(Table),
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
        /// declaration. Every <c>multi_compile</c> set of both 10.0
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
                " 10.0 file in declaration order");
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
        /// 10.0 files, classified by the live-value review, and not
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

        internal static string Normalize(string line)
        {
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0)
            {
                line = line.Substring(0, comment);
            }

            return Regex.Replace(line, @"\s+", " ").Trim();
        }

        /// <summary>
        /// The reviewed lines of the main route. Each names its ledger
        /// row. The two 10.0 files hold the same lines.
        /// </summary>
        private static readonly (string Row, string Text)[] MainReviewedLines =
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
        };

        /// <summary>
        /// The reviewed lines of the main route and of every feature
        /// group.
        /// </summary>
        private static IEnumerable<(string Row, string Text)> ReviewedLines =>
            MainReviewedLines
                .Concat(Poiyomi100MatcapRimEmissionRoutesTests.ReviewedLines)
                .Concat(Poiyomi100LightingRoutesTests.ReviewedLines)
                .Concat(Poiyomi100ColorEffectsRoutesTests.ReviewedLines)
                .Concat(Poiyomi100SpecularRoutesTests.ReviewedLines)
                .Concat(Poiyomi100VertexAudioRoutesTests.ReviewedLines)
                .Concat(Poiyomi100UvEffectsRoutesTests.ReviewedLines);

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

        // The no-op guard of the line test: one refused keyword adds
        // unreviewed reads, so the reader is not blind. Since Task 5f no
        // keyword is queued, so the guard uses the refused decal keyword.
        [Test]
        public void ARefusedKeywordAddsUnreviewedLines()
        {
            var allowed = new HashSet<string>(
                Table.AllowedKeywords, StringComparer.Ordinal)
            {
                "GEOM_TYPE_BRANCH",
            };
            var found = AdmittedCoordinateLines(SourceOf(false), allowed);
            var reviewed = new HashSet<string>(
                ReviewedLines.Select(row => row.Text), StringComparer.Ordinal);

            Assert.That(
                Poiyomi100LiveValues.RefusedKeywords,
                Does.Contain("GEOM_TYPE_BRANCH"),
                "fixture precondition: the decal keyword is refused");
            Assert.That(
                found.Keys.Where(text => !reviewed.Contains(text)),
                Has.Some.Contains("_DecalTexture"),
                "the decal keyword samples its texture");
        }

        // --- capture: the fresh material and the table rule --------------

        internal static Material NewMainMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass)
        {
            var material = fixture.NewTenZeroMaterial(twoPass);
            material.SetTexture("_MainTex", fixture.NewRouteTexture(64));
            return material;
        }

        /// <summary>
        /// A fresh 10.0 material with a main texture is admitted.
        /// Its six default keywords are allowed, its seven default
        /// textures are neutral or unread while their keywords are off,
        /// and every table value holds.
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
        // another gate, must not move. The 9.3 route moves
        // _SmoothnessTex as raw UV0 under the lilToon stylized mode,
        // while 10.0 reads it at its own selector, here UV1
        // (P10-AT-025, P10-AT-219), so it stays bound. The 9.3 route
        // gates _UzumoreMask on a keyword that 10.0 no longer declares,
        // so it calls the mask inert, while 10.0 samples it at UV0
        // whenever the effect toggle is on (P10-AT-024).
        [Test]
        public void ASmoothnessTextureThatTenZeroReadsOnUvOneStaysBound()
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

            var nineThree = PoiyomiAtlasTables.ReviewedMainColor
                .CompanionRoutes.Single(route => route.Property == "_SmoothnessTex");
            Assert.That(
                nineThree.UseOf(material, false), Is.EqualTo(AtlasRouteUse.Uv0),
                "fixture precondition: the 9.3 route would move the texture");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(
                outcome.Use.Companions, Is.Empty,
                "10.0 reads the texture at UV1, so it stays bound");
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

        // --- Falsifier 52: a null unlisted material texture hides a live block read. ---
        [Test]
        public void ABlockOnlyUzumoreMaskCannotMove([Values(false, true)] bool indexed)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            var mask = fixture.NewRouteTexture(64);
            material.SetFloat("_UzumoreCategoryToggle", 1f);
            material.SetFloat("_UzumoreEnabled", 1f);
            material.SetFloat("_UzumoreMaskUV", 0f);
            Assert.That(material.GetTexture("_UzumoreMask"), Is.Null);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetTexture("_DecalTexture", mask);
            if (indexed) renderer.SetPropertyBlock(block, 0);
            else renderer.SetPropertyBlock(block);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            block.SetTexture("_UzumoreMask", mask);
            if (indexed) renderer.SetPropertyBlock(block, 0);
            else renderer.SetPropertyBlock(block);
            PoiyomiReviewedFixture.AssertRefused(fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty, "_UzumoreMask");
        }

        // --- Falsifier 53: the upload keyword differs from the captured keyword. ---
        [TestCase("_BackFaceEnabled", "POI_BACKFACE", 1)]
        [TestCase("_LightingAOMaps", "PROP_LIGHTINGAOMAPS", -1)]
        [TestCase("_LightingMode", "_LIGHTINGMODE_WRAPPED", 2)]
        [TestCase("_DecalEnabled", "GEOM_TYPE_BRANCH", 1)]
        public void KeywordRepairCannotActivateAnUnprovedRoute(string property, string keyword, int value)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            var texture = fixture.NewRouteTexture(64);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            if (value < 0) material.SetTexture(property, texture);
            else material.SetFloat(property, value);
            material.DisableKeyword(keyword);
            Assert.That(material.IsKeywordEnabled(keyword), Is.False);
            Assert.That(material.HasProperty(property), Is.True);
            var mismatch = fixture.CaptureSingle(material);
            Assert.That(mismatch.Refusal, Is.EqualTo(AtlasUseRefusal.RequiredValueNotHeld));
            Assert.That(mismatch.Detail, Does.Contain(keyword));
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

        // --- Falsifier 56: a controller outside the hand-picked examples is missed. ---
        [Test]
        public void EveryUploadControllerMustAgreeWithItsShaderFeature([Values(false, true)] bool twoPass)
        {
            var source = SourceOf(twoPass);
            var drivers = KeywordDriversOf(source.Text);
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            var texture = fixture.NewRouteTexture(64);
            var reads = new AtlasMeshChannelReads();
            Assert.That(Table.UnheldRequiredValue(material, reads), Is.Null);
            foreach (var keyword in source.ShaderFeatureKeywords)
            {
                if (drivers.TryGetValue(keyword, out var driver))
                {
                    var original = material.GetFloat(driver.Property);
                    material.SetFloat(driver.Property, driver.Value);
                    // Start with a consistent enum selection, then flip just one bit.
                    foreach (var member in driver.Set) material.DisableKeyword(member);
                    material.DisableKeyword(keyword);
                    Assert.That(Table.UnheldRequiredValue(material, reads) ?? "", Does.Contain(keyword), keyword);
                    if (driver.Set.Length != 0) material.EnableKeyword(driver.Set[(int)original]);
                    else if (original == 1f) material.EnableKeyword(keyword);
                    material.SetFloat(driver.Property, original);
                }
                else
                {
                    var shader = material.shader;
                    var index = Enumerable.Range(0, shader.GetPropertyCount()).Single(i =>
                        shader.GetPropertyAttributes(i).Contains("TextureKeyword") &&
                        "PROP_" + shader.GetPropertyName(i).TrimStart('_').ToUpperInvariant() == keyword);
                    var property = shader.GetPropertyName(index);
                    material.SetTexture(property, texture);
                    material.DisableKeyword(keyword);
                    Assert.That(Table.UnheldRequiredValue(material, reads) ?? "", Does.Contain(keyword), keyword);
                    material.SetTexture(property, null);
                }
                Assert.That(Table.UnheldRequiredValue(material, reads), Is.Null, keyword);
            }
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
