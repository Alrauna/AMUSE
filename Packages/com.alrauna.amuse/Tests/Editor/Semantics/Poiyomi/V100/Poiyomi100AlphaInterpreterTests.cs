using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using CoreWrapMode = Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The alpha rules of the Poiyomi Toon 10.0 rows on the installed
    /// 10.0 shaders. The families mirror the 9.3 alpha fixtures (base
    /// color, alpha mask, cutout, Two Pass, outline, decal, rim), and
    /// each Changed or New row of the 2026-12-18 Poiyomi 10.0 alpha
    /// review (docs/decisions.md "Attestation") has its own case. The
    /// falsifiers are numbered; the named wrong implementation is the
    /// 9.3 rule set run on a 10.0 material.
    /// </summary>
    public sealed class Poiyomi100AlphaInterpreterTests : PoiyomiFixtureTestBase
    {
        private static readonly string[] CoverageGates =
        {
            "_AlphaToCoverage",
            "_AlphaSharpenedA2C",
            "_AlphaDithering",
            "_EnableDissolve",
            "_EnableUDIMDiscardOptions",
            "_BSSEnabled",
            "_FXProximityColorOverrideAlpha",
            "_LightDataDebugEnabled",
        };

        private static readonly string[] ReviewRefusedKeywords =
        {
            "DISTORT",
            "POI_UDIMDISCARD",
            "POIBS_ENABLE",
        };

        // --- Fixtures ----------------------------------------------------

        internal static Shader LoadTenZeroShader(bool twoPass)
        {
            var guid = twoPass
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TenZeroMainShaderGuid;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed 10.0 shader must " +
                "resolve by its GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed 10.0 shader must load");
            return shader;
        }

        private Material TenZeroMaterial(bool twoPass = false)
        {
            return Track(new Material(LoadTenZeroShader(twoPass)));
        }

        private Material NonForced(bool twoPass = false)
        {
            var material = TenZeroMaterial(twoPass);
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            return material;
        }

        private static PoiyomiSemanticResult Interpret100(Material material)
        {
            var captured = UnityAlphaMaterialCapture.Capture(
                material, Poiyomi100MaterialSemantics.AlphaEvidenceRequest,
                UnityAlphaMaterialCapture.Poiyomi100Predicate(material, false));
            return Poiyomi100MaterialSemantics.InterpretVerifiedMaterial(
                captured, ColorSpace.Linear, secondAlphaFamily: false);
        }

        private static PoiyomiSemanticResult InterpretTwoPass100(
            Material material)
        {
            var captured = UnityAlphaMaterialCapture.Capture(
                material, Poiyomi100MaterialSemantics.TwoPassAlphaEvidenceRequest,
                UnityAlphaMaterialCapture.Poiyomi100Predicate(material, true));
            return Poiyomi100MaterialSemantics.InterpretVerifiedMaterial(
                captured, ColorSpace.Linear, secondAlphaFamily: true);
        }

        private static ScalarSemanticValue Alpha(PoiyomiSemanticResult result)
        {
            AssertOutputComplete(result, PoiyomiSemanticOutput.Alpha);
            return result.Semantics.Alpha.GetCompleteValue();
        }

        private static void AssertConstant(
            PoiyomiSemanticResult result, float expected)
        {
            var value = Alpha(result);
            Assert.That(value.Kind, Is.EqualTo(ScalarSemanticValueKind.Constant));
            Assert.That(value.GetConstantValue(), Is.EqualTo(expected));
        }

        private static void AssertRefused(
            PoiyomiSemanticResult result, string detail)
        {
            AssertUnsupportedOutput(
                result,
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                detail);
        }

        private static TextureSample Sample(Texture texture, int channel = 0)
        {
            return new TextureSample(
                new TextureSourceId(ExpectedToken(texture)),
                new UvMapping(channel, Vector2.one, Vector2.zero),
                new TextureSampling(
                    TextureFilterMode.Bilinear, CoreWrapMode.Repeat));
        }

        // --- Base color alpha (P10-AS-009, P10-AS-010) -------------------

        [Test]
        public void ADefaultTenZeroMaterialIsForcedOpaque()
        {
            AssertConstant(Interpret100(TenZeroMaterial()), 1f);
        }

        [Test]
        public void ANonForcedMaterialWithoutATextureIsItsColorAlpha()
        {
            var material = NonForced();
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));

            AssertConstant(Interpret100(material), 0.5f);
        }

        [Test]
        public void IgnoreMainTextureAlphaKeepsTheColorAlpha()
        {
            var material = NonForced();
            material.SetTexture("_MainTex", ImportTexture("ten_ignore"));
            material.SetFloat("_MainIgnoreTexAlpha", 1f);
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.25f));

            AssertConstant(Interpret100(material), 0.25f);
        }

        [Test]
        public void AMainTextureIsItsAlphaChannel()
        {
            var material = NonForced();
            var texture = ImportTexture("ten_texture");
            material.SetTexture("_MainTex", texture);
            material.SetColor("_Color", Color.white);

            Assert.That(
                Alpha(Interpret100(material)),
                Is.EqualTo(ScalarSemanticValue.Texture(
                    Sample(texture), TextureChannel.Alpha)));
        }

        // --- Cutout (P10-AS-005) -----------------------------------------

        [Test]
        public void ACutoutMaterialReadsTheBinarizedTextureAlpha()
        {
            var material = NonForced();
            var texture = ImportTexture("ten_cutout");
            material.SetTexture("_MainTex", texture);
            material.SetFloat("_Mode", 1f);
            material.SetFloat("_Cutoff", 0.5f);

            Assert.That(
                Alpha(Interpret100(material)),
                Is.EqualTo(ScalarSemanticValue.Texture(
                    Sample(texture), TextureChannel.Alpha)));
        }

        [Test]
        public void ACutoffAboveOneRefuses()
        {
            var material = TenZeroMaterial();
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefused(Interpret100(material), "_Cutoff");
        }

        // --- Coverage writers (P10-AS-002, P10-AS-007, P10-AS-008) --------

        [Test]
        public void ACoverageWriterRefusesEvenWhenForcedOpaque(
            [ValueSource(nameof(CoverageGates))] string property)
        {
            var material = TenZeroMaterial();
            material.SetFloat(property, 1f);

            AssertRefused(Interpret100(material), property);
        }

        // --- Falsifier 1: the 9.3 force-opaque shortcut on 10.0. ---------
        // The 10.0 proximity color multiplies the alpha after
        // _AlphaForceOpaque (Poiyomi Toon.shader:38761-38777). The 9.3
        // rules stop at the forced value and prove one.
        [Test]
        public void ProximityColorAlphaRefusesAForcedOpaqueMaterial()
        {
            var material = TenZeroMaterial();
            material.SetFloat("_FXProximityColor", 1f);
            AssertConstant(Interpret100(material), 1f);

            material.SetFloat("_FXProximityColorOverrideAlpha", 1f);

            AssertRefused(
                Interpret100(material), "_FXProximityColorOverrideAlpha");
        }

        // --- Falsifier 2 (Review Focus 5): a keyword trusted by its float.
        // Each block below writes the alpha under its keyword alone. A
        // material can hold the keyword with its toggle float at zero.
        [Test]
        public void AnUnreviewedKeywordAnswersUnknownWithTheKeywordNamed(
            [ValueSource(nameof(ReviewRefusedKeywords))] string keyword)
        {
            var material = TenZeroMaterial();
            AssertConstant(Interpret100(material), 1f);

            material.EnableKeyword(keyword);

            AssertRefused(Interpret100(material), keyword);
        }

        [Test]
        public void TheParallaxKeywordRefusesATextureBackedAlpha()
        {
            var material = NonForced();
            material.SetTexture("_MainTex", ImportTexture("ten_parallax"));
            AssertOutputComplete(
                Interpret100(material), PoiyomiSemanticOutput.Alpha);

            material.EnableKeyword("POI_PARALLAX");

            AssertRefused(Interpret100(material), "POI_PARALLAX");
        }

        // --- New 10.0 writers (P10-AS-022, P10-AS-024, P10-AS-025) -------

        // --- Falsifier 3: the 9.3 feature list on 10.0. ------------------
        // Rim 2 (:38409 into :33177-33186), pathing (:35841), and the second
        // flipbook (:32219-32243) write the alpha. The 9.3 rules read none
        // of their alpha floats.
        [TestCase("_Rim2ApplyAlpha", 2f)]
        [TestCase("_PathingOverrideAlpha", 1f)]
        [TestCase("_FlipbookAlphaControlsFinalAlpha1", 1f)]
        public void ATenZeroAlphaWriterRefuses(string property, float value)
        {
            var material = NonForced();
            AssertConstant(Interpret100(material), 1f);

            material.SetFloat(property, value);

            AssertRefused(Interpret100(material), property);
        }

        // --- UV settings (P10-AS-012) ------------------------------------

        // --- Falsifier 4: a texture sample read through the mesh UV. -----
        // applyUVSettings (:25918-25942) moves the channel before the main
        // texture samples it (:37473-37484).
        [TestCase("_UVSettingsTiling0", 2f)]
        [TestCase("_UVSettingsOffset0", 0.25f)]
        [TestCase("_UVSettingsPan0", 0.5f)]
        [TestCase("_UVSettingsAngle0", 30f)]
        [TestCase("_UVSettingsRotate0", 10f)]
        [TestCase("_UVSettingsShiftBackfaceUV", 1f)]
        public void AUvSettingOfTheSampledChannelRefuses(
            string property, float value)
        {
            var material = NonForced();
            material.SetTexture("_MainTex", ImportTexture("ten_uv_setting"));
            AssertOutputComplete(
                Interpret100(material), PoiyomiSemanticOutput.Alpha);

            if (property.StartsWith("_UVSettingsAngle") ||
                property.StartsWith("_UVSettingsRotate") ||
                property == "_UVSettingsShiftBackfaceUV")
            {
                material.SetFloat(property, value);
            }
            else
            {
                material.SetVector(property, new Vector4(value, value, 0f, 0f));
            }

            AssertUnsupportedOutput(
                Interpret100(material),
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                property);
        }

        [Test]
        public void AUvSettingOfAnotherChannelKeepsTheProof()
        {
            var material = NonForced();
            material.SetTexture("_MainTex", ImportTexture("ten_uv_other"));
            material.SetVector("_UVSettingsTiling1", new Vector4(3f, 3f, 0f, 0f));

            AssertOutputComplete(
                Interpret100(material), PoiyomiSemanticOutput.Alpha);
        }

        [Test]
        public void AUvSettingDoesNotTouchAConstantAlpha()
        {
            var material = NonForced();
            material.SetVector("_UVSettingsTiling0", new Vector4(2f, 2f, 0f, 0f));
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));

            AssertConstant(Interpret100(material), 0.5f);
        }

        // --- Alpha mask (P10-AS-013) -------------------------------------

        // --- Falsifier 5: the 9.3 offset sign. ---------------------------
        // 9.3 subtracts the offset when the mask is inverted; 10.0 adds it
        // and inverts after (poiSampleMask, :7495-7518). For strength 1 and
        // offset 0.25 the replaced alpha is 0 in 10.0 and 0.25 under the
        // 9.3 rule.
        [Test]
        public void AnInvertedMaskKeepsTheOffsetSign()
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat("_AlphaMaskBlendStrength", 1f);
            material.SetFloat("_AlphaMaskValue", 0.25f);
            material.SetFloat("_AlphaMaskInvert", 1f);

            AssertConstant(Interpret100(material), 0f);
        }

        [Test]
        public void AnUnassignedReplaceMaskIsItsConstant()
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat("_AlphaMaskBlendStrength", 0.5f);
            material.SetFloat("_AlphaMaskValue", 0f);

            AssertConstant(Interpret100(material), 0.5f);
        }

        [Test]
        public void TheDefaultMultiplyMaskKeepsTheChain()
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", 2f);
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));

            AssertConstant(Interpret100(material), 0.5f);
        }

        // --- Falsifier 6: the 9.3 mask reads the red channel only. -------
        [TestCase("_AlphaMaskR", 0.5f)]
        [TestCase("_AlphaMaskG", 1f)]
        [TestCase("_AlphaMaskB", 1f)]
        [TestCase("_AlphaMaskA", 1f)]
        [TestCase("_AlphaMaskChannelBlendMode", 3f)]
        [TestCase("_AlphaMaskGamma", 2f)]
        public void AMaskChannelSettingRefuses(string property, float value)
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat(property, value);

            AssertRefused(Interpret100(material), property);
        }

        [Test]
        public void AMaskRemapRefuses()
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetVector("_AlphaMaskMinMax", new Vector4(0.2f, 1f, 0f, 1f));

            AssertRefused(Interpret100(material), "_AlphaMaskMinMax");
        }

        [TestCase(3f)]
        [TestCase(4f)]
        public void AnAddOrSubtractMaskRefuses(float mode)
        {
            var material = NonForced();
            material.SetFloat("_MainAlphaMaskMode", mode);

            AssertRefused(Interpret100(material), "_MainAlphaMaskMode");
        }

        [Test]
        public void ATexturedReplaceMaskIsItsRedChannelWithoutACutoff()
        {
            var material = NonForced();
            var mask = ImportTexture("ten_mask");
            material.SetTexture("_AlphaMask", mask);
            material.SetTexture("_MainTex", ImportTexture("ten_mask_main"));
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat("_Cutoff", 0f);

            Assert.That(
                Alpha(Interpret100(material)),
                Is.EqualTo(ScalarSemanticValue.Texture(
                    Sample(mask), TextureChannel.Red)));
        }

        // --- Falsifier 7: an approximated mask under a cutoff. -----------
        // The 10.0 mask passes through pow(mask, gamma), exact only at zero
        // and one, so a cutoff that compares a mid value refuses.
        [Test]
        public void ATexturedMaskUnderACutoffRefuses()
        {
            var material = NonForced();
            material.SetTexture("_AlphaMask", ImportTexture("ten_mask_cut"));
            material.SetTexture("_MainTex", ImportTexture("ten_mask_cut_main"));
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat("_Cutoff", 0.5f);

            AssertRefused(Interpret100(material), "_AlphaMaskGamma");
        }

        // --- Falsifier 8: the 9.3 affine mask map on 10.0. ---------------
        [Test]
        public void ATexturedMaskWithAnOffsetRefuses()
        {
            var material = NonForced();
            material.SetTexture("_AlphaMask", ImportTexture("ten_mask_offset"));
            material.SetTexture("_MainTex", ImportTexture("ten_mask_offset_main"));
            material.SetFloat("_MainAlphaMaskMode", 2f);
            material.SetFloat("_AlphaMaskValue", 0.2f);
            material.SetFloat("_Cutoff", 0f);

            AssertRefused(Interpret100(material), "_AlphaMaskValue");
        }

        // --- Feature gates kept from 9.3 (P10-AS-014 to P10-AS-030) ------

        [TestCase("_AlphaMod", 0.5f)]
        [TestCase("_AlphaGlobalMask", 1f)]
        [TestCase("_MainVertexColoringEnabled", 1f)]
        [TestCase("_BackFaceEnabled", 1f)]
        [TestCase("_RimApplyAlpha", 1f)]
        [TestCase("_MatcapAlphaOverride", 1f)]
        [TestCase("_TruchetOverrideAlpha", 1f)]
        [TestCase("_EnableFlipbook", 1f)]
        public void AKeptFeatureWriterRefuses(string property, float value)
        {
            var material = NonForced();
            material.SetFloat(property, value);

            AssertRefused(Interpret100(material), property);
        }

        [Test]
        public void AnEnabledDecalWithoutAlphaOverrideKeepsTheProof()
        {
            var material = NonForced();
            material.SetFloat("_DecalEnabled1", 1f);
            material.SetFloat("_DecalOverrideAlpha1", 0f);
            AssertConstant(Interpret100(material), 1f);

            material.SetFloat("_DecalOverrideAlpha1", 1f);

            AssertRefused(Interpret100(material), "_DecalOverrideAlpha1");
        }

        // --- Keyword-only writers gated by their write parameter
        // (fix round 1, P10-AS-016, P10-AS-018, P10-AS-021, P10-AS-028).
        // Each block below compiles under its keyword alone, and a material
        // can hold the keyword with the feature toggle at zero. The write
        // runs whenever its own parameter is not zero.
        private PoiyomiSemanticResult KeywordOnToggleOff(
            string keyword, string toggle, string parameter, float value)
        {
            var material = NonForced();
            material.EnableKeyword(keyword);
            material.SetFloat(toggle, 0f);
            AssertConstant(Interpret100(material), 1f);

            material.SetFloat(parameter, value);
            return Interpret100(material);
        }

        // --- Falsifier 13: back face trusted by its toggle. --------------
        // POI_BACKFACE (:38092) compiles ApplyBackFaceColor, which writes
        // the alpha under `_BackFaceReplaceAlpha >= 0.5` (:26854).
        [Test]
        public void BackFaceReplaceAlphaRefusesWithItsToggleOff()
        {
            AssertRefused(
                KeywordOnToggleOff(
                    "POI_BACKFACE", "_BackFaceEnabled",
                    "_BackFaceReplaceAlpha", 1f),
                "_BackFaceReplaceAlpha");
        }

        // --- Falsifier 14: flipbook trusted by its toggle. ---------------
        // _SUNDISK_HIGH_QUALITY (:38284) compiles applyFlipbook, which
        // writes the alpha when _FlipbookAlphaControlsFinalAlpha is not
        // zero (:31989, :32011).
        [TestCase(1f)]
        [TestCase(2f)]
        public void FlipbookAlphaControlRefusesWithItsToggleOff(float mode)
        {
            AssertRefused(
                KeywordOnToggleOff(
                    "_SUNDISK_HIGH_QUALITY", "_EnableFlipbook",
                    "_FlipbookAlphaControlsFinalAlpha", mode),
                "_FlipbookAlphaControlsFinalAlpha");
        }

        // --- Falsifier 15: decal alpha trusted by the slot toggle. -------
        // Each slot keyword (:37247-37267) compiles its applyDecals, which
        // writes the alpha when the slot's _DecalOverrideAlpha is not zero
        // (:29869).
        [TestCase("GEOM_TYPE_BRANCH", "_DecalEnabled", "_DecalOverrideAlpha")]
        [TestCase("POI_DECAL_1", "_DecalEnabled1", "_DecalOverrideAlpha1")]
        [TestCase("POI_DECAL_2", "_DecalEnabled2", "_DecalOverrideAlpha2")]
        [TestCase("POI_DECAL_3", "_DecalEnabled3", "_DecalOverrideAlpha3")]
        public void DecalOverrideAlphaRefusesWithItsSlotOff(
            string keyword, string toggle, string parameter)
        {
            AssertRefused(
                KeywordOnToggleOff(keyword, toggle, parameter, 1f),
                parameter);
        }

        // --- Falsifier 16: depth FX trusted by its toggle. ---------------
        // GRAIN (:38068) compiles applyDepthFX, which writes the alpha
        // under `_DepthAlphaToggle >= 0.5` (:35961).
        [Test]
        public void DepthAlphaRefusesWithItsToggleOff()
        {
            AssertRefused(
                KeywordOnToggleOff(
                    "GRAIN", "_EnableTouchGlow", "_DepthAlphaToggle", 1f),
                "_DepthAlphaToggle");
        }

        // Every function in either file that writes poiFragData.alpha,
        // with the parameters or keyword that keep its write off. The
        // main, mask and outline reads and the fragment body (force
        // opaque, cutout, proximity color, second-pass power) have
        // their own cases.
        private static readonly Dictionary<string, string[]>
            ReviewedAlphaWriterGates = new()
            {
                ["applyAlphaOptions"] = new[]
                {
                    "_AlphaMod", "_AlphaGlobalMask", "_AlphaDistanceFade",
                    "_AlphaFresnel", "_AlphaAngular", "_AlphaAudioLinkEnabled",
                },
                ["applyDithering"] = new[] { "_AlphaDithering" },
                ["ApplyAlphaToCoverage"] = new[] { "_AlphaSharpenedA2C" },
                ["applyDissolve"] = new[] { "DISTORT" },
                ["applyVertexColor"] = new[] { "_MainVertexColoringEnabled" },
                ["ApplyBackFaceColor"] = new[] { "_BackFaceReplaceAlpha" },
                ["Apply"] = new[]
                {
                    "_DecalOverrideAlpha", "_DecalOverrideAlpha1",
                    "_DecalOverrideAlpha2", "_DecalOverrideAlpha3",
                },
                ["applyMatcap"] = new[]
                {
                    "_MatcapAlphaOverride", "_MatcapApplyToAlphaEnabled",
                    "_Matcap2AlphaOverride", "_Matcap2ApplyToAlphaEnabled",
                    "_Matcap3AlphaOverride", "_Matcap3ApplyToAlphaEnabled",
                    "_Matcap4AlphaOverride", "_Matcap4ApplyToAlphaEnabled",
                },
                ["ApplyAudioLinkDecal"] = new[] { "_ALDecalControlsAlpha" },
                ["applyFlipbook"] = new[] { "_FlipbookAlphaControlsFinalAlpha" },
                ["applyFlipbook1"] =
                    new[] { "_FlipbookAlphaControlsFinalAlpha1" },
                ["ApplyPoiyomiRimLighting"] =
                    new[] { "_RimApplyAlpha", "_Rim2ApplyAlpha" },
                ["applyPathing"] = new[] { "_PathingOverrideAlpha" },
                ["applyDepthFX"] = new[] { "_DepthAlphaToggle" },
                ["ApplyVoronoi"] = new[] { "_VoronoiAffectsMaterialAlpha" },
                ["applyTruchet"] = new[] { "_TruchetOverrideAlpha" },
                ["applyMainColor"] = new string[0],
                ["poiApplyAlphaMask"] = new string[0],
                ["applyOutlineColor"] = new string[0],
                ["frag"] = new string[0],
            };

        private static readonly Regex AlphaWrite =
            new(@"poiFragData\.alpha\s*[-+*/]?=(?!=)");

        private static readonly Regex FunctionHeader =
            new(@"^\t{3,4}(?:inline\s+)?([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*\(");

        private static readonly HashSet<string> StatementWords = new()
        {
            "return", "else", "if", "for", "while", "switch", "case",
        };

        // P10-AS-043 (2026-12-19 Poiyomi 10.0.32 source qualification).
        // Keep the two Base/Add pairs distinct. A set union alone would
        // not notice an omitted pass or a missing EarlyZ cutoff.
        private static SortedSet<string> AlphaWriterFunctions(bool twoPass)
        {
            var lines = TenZeroSource.ReadVerified(twoPass, out _).Split('\n');
            var passes = Enumerable.Range(0, lines.Length)
                .Where(i => lines[i].StartsWith("\t\t\tName \""))
                .ToArray();
            var names = passes.Select(i => lines[i].Split('"')[1]).ToArray();
            Assert.That(names, Is.EqualTo(twoPass
                ? new[] { "EarlyZ", "Base", "Add", "Base", "Add", "Outline", "ShadowCaster" }
                : new[] { "EarlyZ", "Base", "Add", "Outline", "ShadowCaster" }));

            var writers = new SortedSet<string>(System.StringComparer.Ordinal);
            var early = new Dictionary<string, int>();
            var firstBase = new Dictionary<string, int>();
            for (var p = 0; p < passes.Length; p++)
            {
                var end = p + 1 < passes.Length ? passes[p + 1] : lines.Length;
                var clips = new List<string>();
                var passWriters = new HashSet<string>();
                string function = null;
                var start = -1;
                for (var j = passes[p] + 1; j < end; j++)
                {
                    var line = lines[j];
                    var header = FunctionHeader.Match(line);
                    if (header.Success && !line.TrimEnd().EndsWith(";") &&
                        !StatementWords.Contains(header.Groups[1].Value))
                    {
                        function = header.Groups[2].Value;
                        start = j;
                    }

                    if (line.TrimStart().StartsWith("//"))
                    {
                        continue;
                    }
                    if (AlphaWrite.IsMatch(line) && passWriters.Add(function))
                    {
                        if (p == 0)
                        {
                            early.Add(function, start);
                        }
                        if (p == 1)
                        {
                            firstBase.Add(function, start);
                        }
                    }
                    if (line.Contains("clip("))
                    {
                        clips.Add(function + ":" + line.Trim().Split(';')[0]);
                    }
                }

                Assert.That(passWriters.Count, Is.EqualTo(names[p] switch
                {
                    "EarlyZ" => 11,
                    "Outline" => 15,
                    "ShadowCaster" => 12,
                    _ => 19,
                }), names[p]);
                Assert.That(passWriters.Contains("applyOutlineColor"), Is.EqualTo(names[p] == "Outline"));
                writers.UnionWith(passWriters);
                AssertClips(names[p], twoPass && (p == 3 || p == 4), clips);
            }
            AssertEarlyZCopies(lines, early, firstBase);
            return writers;
        }

        private const string Cutoff = "clip(poiFragData.alpha - _Cutoff)";
        private const string EnableEarlyZ = "clip(_RenderingEarlyZEnabled - 1.0)";

        private static void AssertClips(string pass, bool second, List<string> clips)
        {
            var expected = new List<string>();
            if (pass == "Outline")
            {
                expected.Add("applyOutlineColor:clip(_EnableOutlines - 0.01)");
                expected.Add("applyOutlineColor:clip(OutlineMask * lineWidth - 0.001)");
            }
            expected.Add("applyUDIMDiscard:clip(shouldDiscard)");
            expected.Add("applyUDIMDiscard:clip(shouldDiscard)");
            if (pass == "EarlyZ")
            {
                expected.Add("frag:" + EnableEarlyZ);
            }
            if (pass == "ShadowCaster")
            {
                expected.Add("frag:clip(-1)");
                expected.Add("frag:clip(-1)");
            }
            expected.Add(second ? "frag:clip(alphaToClip - _TwoPassAlphaCutoff)" : "frag:" + Cutoff);
            Assert.That(clips, Is.EqualTo(expected), pass + " clip sites in order");
        }

        private static void AssertEarlyZCopies(
            string[] lines, Dictionary<string, int> early, Dictionary<string, int> firstBase)
        {
            foreach (var writer in early)
            {
                var i = writer.Value;
                var j = firstBase[writer.Key];
                // These top-level writer bodies end at a three-tab brace.
                var end = System.Array.IndexOf(lines, "\t\t\t}", i);
                Assert.That(end, Is.GreaterThan(i), writer.Key);
                if (writer.Key != "frag")
                {
                    for (; i <= end; i++, j++)
                    {
                        Assert.That(lines[i], Is.EqualTo(lines[j]), writer.Key);
                    }
                    continue;
                }

                // After the BIRP enable clip, through the alpha cutoff,
                // each EarlyZ line must occur in order in the Base fragment.
                Assert.That(lines[i + 3].Trim(), Is.EqualTo(EnableEarlyZ + ";"));
                Assert.That(lines[i + 4].Trim(), Is.EqualTo("#endif"));
                var cutoff = System.Array.IndexOf(lines, "\t\t\t\t" + Cutoff + ";", i);
                var baseCutoff = System.Array.IndexOf(lines, "\t\t\t\t" + Cutoff + ";", j);
                Assert.That(cutoff, Is.InRange(i + 6, end));
                Assert.That(baseCutoff, Is.InRange(j + 1, System.Array.IndexOf(lines, "\t\t\t}", j)));
                for (i += 5; i <= cutoff; i++)
                {
                    while (j <= baseCutoff && lines[i] != lines[j])
                    {
                        j++;
                    }
                    Assert.That(j, Is.LessThanOrEqualTo(baseCutoff), "EarlyZ line " + (i + 1));
                    j++;
                }
            }
        }

        // A writer the review missed fails the first assertion; a writer
        // whose parameter the rules do not read fails the second.
        [Test]
        public void EveryAlphaWriterOfTheInstalledSourceIsGated()
        {
            foreach (var twoPass in new[] { false, true })
            {
                Assert.That(
                    AlphaWriterFunctions(twoPass),
                    Is.EquivalentTo(ReviewedAlphaWriterGates.Keys),
                    "the alpha writers of the installed 10.0 source " +
                    "must match the reviewed list");
            }

            foreach (var gate in ReviewedAlphaWriterGates.Values
                         .SelectMany(gates => gates))
            {
                var material = NonForced();
                AssertConstant(Interpret100(material), 1f);
                if (gate.StartsWith("_"))
                {
                    material.SetFloat(gate, 1f);
                }
                else
                {
                    material.EnableKeyword(gate);
                }

                AssertRefused(Interpret100(material), gate);
            }
        }

        // --- INV1 (P10-AS-040): keyword sets without a `_` entry. --------

        // --- Falsifier 9: a rim rule that trusts an empty style set. -----
        // With no rim style keyword, Unity renders the first keyword,
        // _RIMSTYLE_POIYOMI (:13548), whose rim writes the alpha through
        // _RimApplyAlpha. A rule that reads the empty set as "no Poiyomi
        // rim" proves the alpha.
        [Test]
        public void AnEmptyRimStyleSetKeepsTheRimAlphaRefused()
        {
            var material = NonForced();
            material.SetFloat("_EnableRimLighting", 1f);
            material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            foreach (var keyword in new[]
                     {
                         "_RIMSTYLE_POIYOMI", "_RIMSTYLE_UTS2",
                         "_RIMSTYLE_LILTOON",
                     })
            {
                material.DisableKeyword(keyword);
            }

            material.SetFloat("_RimApplyAlpha", 2f);

            AssertRefused(Interpret100(material), "_RimApplyAlpha");
        }

        // --- Falsifier 10: a stochastic rule that trusts an empty set. ---
        // PoiStochasticSample branches on _MainTexStochastic at run time
        // (:23753-23760) under the first stochastic keyword (:13350).
        [Test]
        public void AnEmptyStochasticSetKeepsTheStochasticSampleRefused()
        {
            var material = NonForced();
            material.SetTexture("_MainTex", ImportTexture("ten_stochastic"));
            foreach (var keyword in new[]
                     {
                         "_STOCHASTICMODE_DELIOT_HEITZ",
                         "_STOCHASTICMODE_HEXTILE",
                         "_STOCHASTICMODE_NONE",
                     })
            {
                material.DisableKeyword(keyword);
            }

            material.SetFloat("_MainTexStochastic", 1f);

            AssertRefused(Interpret100(material), "_MainTexStochastic");
        }

        [Test]
        public void EveryReadKeywordIsDeclaredAloneInBothFiles()
        {
            foreach (var twoPass in new[] { false, true })
            {
                var text = TenZeroSource.ReadVerified(twoPass, out _);
                foreach (var keyword in ReviewRefusedKeywords
                             .Concat(new[] { "POI_PARALLAX" }))
                {
                    var lines = Regex.Matches(
                            text,
                            @"^[ \t]*#pragma[ \t]+(shader_feature\w*|multi_compile\w*)[ \t]+([^\r\n]*)$",
                            RegexOptions.Multiline)
                        .Cast<Match>()
                        .Select(m => m.Groups[2].Value.Trim())
                        .Where(rest => Regex.IsMatch(
                            rest, @"(^|\s)" + keyword + @"(\s|$)"))
                        .ToList();
                    Assert.That(
                        lines, Is.Not.Empty,
                        keyword + " must be declared by a pragma");
                    Assert.That(
                        lines.All(rest => rest == keyword),
                        Is.True,
                        keyword + " must be declared alone, so an unset " +
                        "keyword compiles its block out");
                }
            }
        }

        // --- Two Pass (P10-AS-032 to P10-AS-034) -------------------------

        [Test]
        public void ADefaultTwoPassMaterialProvesBothPasses()
        {
            var material = TenZeroMaterial(true);
            material.SetFloat("_AlphaForceOpaque2", 1f);

            AssertConstant(InterpretTwoPass100(material), 1f);
        }

        // --- Falsifier 11 (Review Focus 4): the second pass read from the
        // first pass color. With _TwoPassOverrideFirstPassColor 2 the
        // second pass reads _TwoPassAlphaOverride (:25201-25205). The 9.3
        // rule reads _TwoPassColor and proves one.
        [Test]
        public void ATwoPassSecondPassAlphaIsInterpretedFromItsOwnSource()
        {
            var material = TenZeroMaterial(true);
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_AlphaForceOpaque2", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", Color.white);
            material.SetColor("_TwoPassColor", Color.white);
            material.SetFloat("_TwoPassOverrideFirstPassColor", 2f);
            material.SetFloat("_TwoPassAlphaOverride", 0.5f);

            AssertRefused(
                InterpretTwoPass100(material), "_TwoPassAlphaOverride");

            // The default source is the first pass color: a half
            // _TwoPassColor does not reach the second pass (:25207-25210).
            material.SetFloat("_TwoPassOverrideFirstPassColor", 0f);
            material.SetColor("_TwoPassColor", new Color(1f, 1f, 1f, 0.5f));

            AssertConstant(InterpretTwoPass100(material), 1f);

            material.SetFloat("_TwoPassOverrideFirstPassColor", 1f);

            AssertRefused(InterpretTwoPass100(material), "_TwoPassColor");
        }

        // --- Falsifier 12: a second pass clipped at alpha one. -----------
        // The second pass clips abs(invert - alpha) against its own cutoff
        // (Two Pass :84463-84466).
        [TestCase("_TwoPassAlphaCutoffInvert", 1f)]
        [TestCase("_TwoPassAlphaCutoff", 1.001f)]
        public void ASecondPassClipThatDiscardsAlphaOneRefuses(
            string property, float value)
        {
            var material = TenZeroMaterial(true);
            material.SetFloat("_AlphaForceOpaque2", 1f);
            AssertConstant(InterpretTwoPass100(material), 1f);

            material.SetFloat(property, value);

            AssertRefused(InterpretTwoPass100(material), property);
        }

        // --- Outline (P10-AS-031) ----------------------------------------

        [Test]
        public void AnOutlineWithOpaqueLineColorKeepsTheProof()
        {
            var material = NonForced();
            material.SetFloat("_EnableOutlines", 1f);
            material.SetColor("_LineColor", new Color(0.2f, 0.3f, 0.4f, 1f));

            AssertConstant(Interpret100(material), 1f);

            material.SetColor("_LineColor", new Color(0.2f, 0.3f, 0.4f, 0.5f));

            AssertRefused(Interpret100(material), "_LineColor");
        }

        [Test]
        public void AnOutlineTextureReadsItsChannelThroughTheUvSettings()
        {
            var material = NonForced();
            material.SetFloat("_EnableOutlines", 1f);
            var outline = ImportTexture("ten_outline");
            material.SetTexture("_OutlineTexture", outline);
            material.SetTexture("_MainTex", ImportTexture("ten_outline_main"));
            material.SetFloat("_MainIgnoreTexAlpha", 1f);
            material.SetFloat("_OutlineTextureUV", 1f);
            AssertOutputComplete(
                Interpret100(material), PoiyomiSemanticOutput.Alpha);

            material.SetFloat("_UVSettingsAngle1", 45f);

            AssertRefused(Interpret100(material), "_UVSettingsAngle1");
        }

        // --- The review reads the installed declarations. ----------------

        [Test]
        public void EveryRequestedPropertyIsDeclaredByBothFiles()
        {
            var request = Poiyomi100MaterialSemantics.TwoPassAlphaEvidenceRequest;
            var names = request.ScalarProperties
                .Concat(request.ColorProperties)
                .Concat(request.VectorProperties)
                .Concat(request.PresenceProperties)
                .Concat(request.TextureProperties.Select(t => t.PropertyName))
                .Distinct()
                .ToList();
            var twoPassOnly = new HashSet<string>
            {
                "_ModeTwoPass", "_AlphaForceOpaque2", "_TwoPassColor",
                "_TwoPassOverrideFirstPassColor", "_TwoPassAlphaOverride",
                "_TwoPassAlphaCutoff", "_TwoPassAlphaCutoffInvert",
                "_TwoPassAlphaPower", "_SrcBlend2", "_DstBlend2",
                "_BlendOp2", "_BlendOpAlpha2", "_SrcBlendAlpha2",
                "_DstBlendAlpha2",
            };
            foreach (var twoPass in new[] { false, true })
            {
                var shader = LoadTenZeroShader(twoPass);
                var declared = new HashSet<string>();
                for (var i = 0; i < shader.GetPropertyCount(); i++)
                {
                    declared.Add(shader.GetPropertyName(i));
                }

                foreach (var name in names)
                {
                    if (!twoPass && twoPassOnly.Contains(name))
                    {
                        continue;
                    }

                    Assert.That(
                        declared.Contains(name), Is.True,
                        name + " must be declared by " + shader.name);
                }
            }
        }
    }
}
