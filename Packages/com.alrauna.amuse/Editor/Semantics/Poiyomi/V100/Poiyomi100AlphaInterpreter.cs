using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;
using UnityEngine.Rendering;
using static Alrauna.Amuse.Editor.Semantics.EvidenceGates;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The alpha rules of the Poiyomi Toon 10.0.29 rows, main and Two
    /// Pass. Each rule is anchored in the installed 10.0.29 source by a
    /// row of the 2026-12-18 Poiyomi 10.0 alpha review (docs/decisions.md
    /// "Attestation", rows P10-AS-001 to P10-AS-042). No 9.3 rule
    /// applies by inheritance: a rule the review marks Same is restated
    /// here against the 10.0 text, and every alpha input the review did
    /// not read answers Unknown.
    /// <para>
    /// The frontend reads four keywords, each declared alone by a
    /// <c>shader_feature</c> line, so an unset keyword compiles its block
    /// out. It reads no keyword of a keyword set without a <c>_</c> entry
    /// (P10-AS-040).
    /// </para>
    /// </summary>
    internal static class Poiyomi100AlphaInterpreter
    {
        private const string AlphaForceOpaque2Property = "_AlphaForceOpaque2";
        private const string IgnoreMainTexAlphaProperty = "_MainIgnoreTexAlpha";
        private const string MainAlphaMaskModeProperty = "_MainAlphaMaskMode";
        private const string AlphaMaskBlendStrengthProperty =
            "_AlphaMaskBlendStrength";
        private const string AlphaMaskValueProperty = "_AlphaMaskValue";
        private const string AlphaMaskInvertProperty = "_AlphaMaskInvert";
        private const string AlphaMaskUvProperty = "_AlphaMaskUV";
        private const string AlphaMaskPanProperty = "_AlphaMaskPan";
        private const string AlphaMaskProperty = "_AlphaMask";
        private const string AlphaMaskMinMaxProperty = "_AlphaMaskMinMax";
        private const string AlphaMaskGammaProperty = "_AlphaMaskGamma";
        private const string AlphaMaskChannelBlendModeProperty =
            "_AlphaMaskChannelBlendMode";
        private const string SrcBlend2Property = "_SrcBlend2";
        private const string DstBlend2Property = "_DstBlend2";
        private const string BlendOp2Property = "_BlendOp2";
        private const string BlendOpAlpha2Property = "_BlendOpAlpha2";
        private const string SrcBlendAlpha2Property = "_SrcBlendAlpha2";
        private const string DstBlendAlpha2Property = "_DstBlendAlpha2";
        private const string OutlineAlphaDistanceFadeProperty =
            "_OutlineAlphaDistanceFade";
        private const string OutlineAudioLinkColorProperty =
            "_OutlineALColorEnabled";
        private const string TwoPassColorProperty = "_TwoPassColor";
        private const string TwoPassOverrideFirstPassColorProperty =
            "_TwoPassOverrideFirstPassColor";
        private const string TwoPassAlphaOverrideProperty =
            "_TwoPassAlphaOverride";
        private const string TwoPassAlphaCutoffProperty =
            "_TwoPassAlphaCutoff";
        private const string TwoPassAlphaCutoffInvertProperty =
            "_TwoPassAlphaCutoffInvert";
        private const string TwoPassAlphaPowerProperty = "_TwoPassAlphaPower";
        private const string UvSettingsShiftBackfaceProperty =
            "_UVSettingsShiftBackfaceUV";
        private const string AlphaMaskExpressionDetail =
            AlphaMaskBlendStrengthProperty + " + " + AlphaMaskValueProperty;

        // _MainTex sampling modes other than the single tap: pixel mode
        // (Poiyomi Toon.shader:37547) and the stochastic branch, which
        // PoiStochasticSample takes on the float at run time (:23753-23760),
        // whatever keyword of the stochastic set is enabled (P10-AS-011).
        internal static readonly string[] MainSamplingModeGates =
        {
            "_MainPixelMode",
            "_MainTexStochastic",
        };

        // Writers that act after _AlphaForceOpaque (:38741) or replace the
        // whole fragment, so a forced-opaque material still needs them
        // proven off (P10-AS-002, P10-AS-007, P10-AS-008).
        private static readonly string[] AlphaCoverageGates =
        {
            Poiyomi100Properties.AlphaToCoverage,
            "_AlphaSharpenedA2C",
            "_AlphaDithering",
            "_EnableDissolve",
            "_EnableUDIMDiscardOptions",
            "_BSSEnabled",
            "_FXProximityColorOverrideAlpha",
            "_LightDataDebugEnabled",
        };

        // The keyword-only blocks among those writers. Each keyword is
        // declared alone, so an unset keyword compiles its block out
        // (dissolve :13480, UDIM discard :13387, BeatSaber :13626). An
        // enabled keyword refuses whatever its toggle float says
        // (P10-AS-002).
        private static readonly string[] AlphaCoverageKeywords =
        {
            "DISTORT",
            "POI_UDIMDISCARD",
            "POIBS_ENABLE",
        };

        private static readonly string[] AlphaFeatureGates =
        {
            "_AlphaMod",
            "_AlphaDistanceFade",
            "_AlphaFresnel",
            "_AlphaAngular",
            "_AlphaAudioLinkEnabled",
            "_EnableAudioLink",
            "_AlphaGlobalMask",
            "_BackFaceEnabled",
            "_RGBMaskEnabled",
            "_ALDecalControlsAlpha",
            "_EnableFlipbook",
            "_FlipbookAlphaControlsFinalAlpha1",
            "_RimApplyAlpha",
            "_Rim2ApplyAlpha",
            "_EnableDepthRimLighting",
            "_EnableEnvironmentalRim",
            "_VideoEffectsEnable",
            "_EnableTouchGlow",
            "_MainVertexColoringEnabled",
            "_PathingOverrideAlpha",
            "_MatcapAlphaOverride",
            "_MatcapApplyToAlphaEnabled",
            "_Matcap2AlphaOverride",
            "_Matcap2ApplyToAlphaEnabled",
            "_Matcap3AlphaOverride",
            "_Matcap3ApplyToAlphaEnabled",
            "_Matcap4AlphaOverride",
            "_Matcap4ApplyToAlphaEnabled",
            "_TruchetOverrideAlpha",
            "_VoronoiAffectsMaterialAlpha",
        };

        // Parallax moves the UVs every texture-backed alpha read samples
        // (:37535-37543). The block exists only under its keyword.
        private static readonly string[] TextureBackedAlphaGates =
        {
            "_PoiParallax",
        };

        private static readonly string[] TextureBackedAlphaKeywords =
        {
            "POI_PARALLAX",
        };

        private static readonly string[] AlphaDecalSlotEnables =
        {
            "_DecalEnabled",
            "_DecalEnabled1",
            "_DecalEnabled2",
            "_DecalEnabled3",
        };

        private static readonly string[]
            AlphaDecalSlotOverrideAlphaProperties =
        {
            "_DecalOverrideAlpha",
            "_DecalOverrideAlpha1",
            "_DecalOverrideAlpha2",
            "_DecalOverrideAlpha3",
        };

        // The channel weights, the channel blend, the remap, and the gamma
        // of poiSampleMask (:7495-7518) at the values for which the mask is
        // saturate(red * strength + offset), then the inversion
        // (P10-AS-013).
        private static readonly (string Property, float Value)[]
            AlphaMaskChannelDefaults =
        {
            ("_AlphaMaskR", 1f),
            ("_AlphaMaskG", 0f),
            ("_AlphaMaskB", 0f),
            ("_AlphaMaskA", 0f),
            (AlphaMaskChannelBlendModeProperty, 2f),
            (AlphaMaskGammaProperty, 1f),
        };

        private static readonly string[] UvSettingsScalars =
            UvSettingsNames("_UVSettingsAngle", "_UVSettingsRotate");

        private static readonly string[] UvSettingsVectors =
            UvSettingsNames(
                "_UVSettingsTiling", "_UVSettingsOffset", "_UVSettingsPan");

        private static readonly Dictionary<string, string> FeatureLabels =
            new(StringComparer.Ordinal)
            {
                ["_Cutoff"] = "Cutoff",
                ["_SrcBlend"] = "Source blend mode",
                ["_SrcBlend2"] = "Second pass source blend mode",
                ["_MainIgnoreTexAlpha"] = "Ignore main texture alpha",
                ["_MainTex"] = "Main texture",
                ["_Color"] = "Base color",
                ["_TwoPassColor"] = "Second pass base color",
                ["_TwoPassAlphaOverride"] = "Second pass alpha",
                ["_TwoPassOverrideFirstPassColor"] = "Second pass color source",
                ["_TwoPassAlphaCutoff"] = "Second pass cutoff",
                ["_TwoPassAlphaCutoffInvert"] = "Second pass cutoff",
                ["_TwoPassAlphaPower"] = "Second pass alpha power",
                ["_PoiParallax"] = "Parallax",
                ["POI_PARALLAX"] = "Parallax",
                ["_AlphaForceOpaque"] = "Force opaque",
                ["_AlphaForceOpaque2"] = "Second pass force opaque",
                ["_AlphaMaskValue"] = "Alpha mask",
                ["_AlphaMaskBlendStrength"] = "Alpha mask",
                ["_AlphaMaskInvert"] = "Alpha mask",
                ["_AlphaMaskR"] = "Alpha mask",
                ["_AlphaMaskG"] = "Alpha mask",
                ["_AlphaMaskB"] = "Alpha mask",
                ["_AlphaMaskA"] = "Alpha mask",
                ["_AlphaMaskChannelBlendMode"] = "Alpha mask",
                ["_AlphaMaskMinMax"] = "Alpha mask",
                ["_AlphaMaskGamma"] = "Alpha mask",
                ["_Mode"] = "Rendering mode preset",
                ["_ModeTwoPass"] = "Second pass rendering mode preset",
                ["_FXProximityColorOverrideAlpha"] = "Proximity color",
                ["_LightDataDebugEnabled"] = "Light data debug",
                ["_Rim2ApplyAlpha"] = "Rim lighting 2",
                ["_PathingOverrideAlpha"] = "Pathing",
                ["_FlipbookAlphaControlsFinalAlpha1"] = "Flipbook 1",
                ["DISTORT"] = "Dissolve",
                ["POI_UDIMDISCARD"] = "UDIM discard",
                ["POIBS_ENABLE"] = "BeatSaber",
                [UvSettingsShiftBackfaceProperty] = "UV settings",
                [Poiyomi100Properties.EnableOutlines] = "Outline",
                [Poiyomi100Properties.OutlineOverrideAlpha] = "Outline",
                [Poiyomi100Properties.LineColor] = "Outline",
                [Poiyomi100Properties.OutlineTexture] = "Outline",
                [Poiyomi100Properties.OutlineTexturePan] = "Outline",
                [Poiyomi100Properties.OutlineTextureUv] = "Outline",
                ["_OutlineAlphaDistanceFade"] = "Outline",
                ["_OutlineALColorEnabled"] = "Outline",
            };

        // The alpha request initializers below read this schema. Every
        // name is declared by both 10.0.29 files (P10-AS-001).
        internal static readonly string[] AlphaRequiredSchemaProperties =
        {
            "shader_master_label",
            Poiyomi100Properties.ShaderOptimizerEnabled,
            Poiyomi100Properties.MainTex,
            Poiyomi100Properties.Color,
        };

        internal static MaterialEvidenceRequest AlphaEvidenceRequest { get; } =
            CreateAlphaEvidenceRequest(declareCutoutCutoff: true);

        internal static MaterialEvidenceRequest PlainAlphaEvidenceRequest { get; } =
            CreateAlphaEvidenceRequest(declareCutoutCutoff: false);

        internal static MaterialEvidenceRequest TwoPassAlphaEvidenceRequest { get; } =
            CreateTwoPassAlphaEvidenceRequest(AlphaEvidenceRequest);

        internal static MaterialEvidenceRequest
            PlainTwoPassAlphaEvidenceRequest { get; } =
            CreateTwoPassAlphaEvidenceRequest(PlainAlphaEvidenceRequest);

        internal static MaterialEvidenceRequest CreateTwoPassAlphaEvidenceRequest(
            MaterialEvidenceRequest baseRequest)
        {
            return MaterialEvidenceRequest.Combine(
                baseRequest,
                new MaterialEvidenceRequest(
                    shaderName: false,
                    activeColorSpace: false,
                    presenceProperties: Array.Empty<string>(),
                    scalarProperties: new[]
                    {
                        Poiyomi100Properties.TwoPassMode,
                        AlphaForceOpaque2Property,
                        TwoPassOverrideFirstPassColorProperty,
                        TwoPassAlphaOverrideProperty,
                        TwoPassAlphaCutoffProperty,
                        TwoPassAlphaCutoffInvertProperty,
                        TwoPassAlphaPowerProperty,
                    },
                    colorProperties: new[]
                    {
                        TwoPassColorProperty,
                    },
                    vectorProperties: Array.Empty<string>(),
                    textureProperties:
                        Array.Empty<TexturePropertyEvidenceRequest>()));
        }

        internal static MaterialEvidenceRequest CreateAlphaEvidenceRequest(
            bool declareCutoutCutoff)
        {
            var scalars = new HashSet<string>(StringComparer.Ordinal)
            {
                Poiyomi100Properties.ShaderOptimizerEnabled,
                Poiyomi100Properties.MainTexUv,
                Poiyomi100Properties.AlphaForceOpaque,
                IgnoreMainTexAlphaProperty,
                MainAlphaMaskModeProperty,
                AlphaMaskBlendStrengthProperty,
                AlphaMaskValueProperty,
                AlphaMaskInvertProperty,
                AlphaMaskUvProperty,
                Poiyomi100Properties.Mode,
                Poiyomi100Properties.Cutoff,
                Poiyomi100Properties.SrcBlend,
                Poiyomi100Properties.DstBlend,
                Poiyomi100Properties.BlendOp,
                Poiyomi100Properties.BlendOpAlpha,
                Poiyomi100Properties.SrcBlendAlpha,
                Poiyomi100Properties.DstBlendAlpha,
                SrcBlend2Property,
                DstBlend2Property,
                BlendOp2Property,
                BlendOpAlpha2Property,
                SrcBlendAlpha2Property,
                DstBlendAlpha2Property,
                Poiyomi100Properties.EnableOutlines,
                Poiyomi100Properties.OutlineOverrideAlpha,
                OutlineAlphaDistanceFadeProperty,
                OutlineAudioLinkColorProperty,
                Poiyomi100Properties.OutlineTextureUv,
                UvSettingsShiftBackfaceProperty,
            };
            scalars.UnionWith(MainSamplingModeGates);
            scalars.UnionWith(AlphaCoverageGates);
            scalars.UnionWith(AlphaFeatureGates);
            scalars.UnionWith(TextureBackedAlphaGates);
            scalars.UnionWith(AlphaDecalSlotEnables);
            scalars.UnionWith(AlphaDecalSlotOverrideAlphaProperties);
            scalars.UnionWith(UvSettingsScalars);
            foreach (var (property, _) in AlphaMaskChannelDefaults)
            {
                scalars.Add(property);
            }

            var vectors = new List<string>
            {
                Poiyomi100Properties.MainTexPan,
                AlphaMaskPanProperty,
                AlphaMaskMinMaxProperty,
                Poiyomi100Properties.OutlineTexturePan,
            };
            vectors.AddRange(UvSettingsVectors);

            return new MaterialEvidenceRequest(
                shaderName: true,
                activeColorSpace: false,
                presenceProperties: AlphaRequiredSchemaProperties,
                scalarProperties: scalars,
                colorProperties: new[]
                {
                    Poiyomi100Properties.Color,
                    Poiyomi100Properties.LineColor,
                },
                vectorProperties: vectors,
                textureProperties: new[]
                {
                    new TexturePropertyEvidenceRequest(
                        Poiyomi100Properties.MainTex,
                        TextureEvidenceKinds.ScaleOffset |
                        TextureEvidenceKinds.SourceIdentity |
                        TextureEvidenceKinds.Sampling |
                        TextureEvidenceKinds.AlphaChannel,
                        declareCutoutCutoff ? Poiyomi100Properties.Cutoff : null),
                    new TexturePropertyEvidenceRequest(
                        AlphaMaskProperty,
                        TextureEvidenceKinds.ScaleOffset |
                        TextureEvidenceKinds.SourceIdentity |
                        TextureEvidenceKinds.RedChannel),
                    new TexturePropertyEvidenceRequest(
                        Poiyomi100Properties.OutlineTexture,
                        TextureEvidenceKinds.ScaleOffset |
                        TextureEvidenceKinds.SourceIdentity |
                        TextureEvidenceKinds.SampledAlphaIsOne |
                        TextureEvidenceKinds.AlphaChannel),
                },
                captureKeywords: true);
        }

        /// <summary>
        /// Whether the material runs the cutout preset on either family:
        /// <c>_Mode</c> for the first pass (:38792) and <c>_ModeTwoPass</c>
        /// for the second (Two Pass :84468). A missing or non-finite
        /// selector answers false, which keeps the plain-clip rules.
        /// </summary>
        internal static bool DeclaresCutoutPreset(Material material)
        {
            return ReadsCutoutPreset(material, Poiyomi100Properties.Mode) ||
                ReadsCutoutPreset(material, Poiyomi100Properties.TwoPassMode);
        }

        private static bool ReadsCutoutPreset(
            Material material,
            string modeProperty)
        {
            if (material == null || !material.HasProperty(modeProperty))
            {
                return false;
            }

            var mode = material.GetFloat(modeProperty);
            return IsFinite(mode) && mode == 1f;
        }

        internal static MaterialEvidenceRequest AlphaPredicateRequestFor(
            Material material,
            bool secondAlphaFamily)
        {
            var cutout = DeclaresCutoutPreset(material);
            if (secondAlphaFamily)
            {
                return cutout
                    ? TwoPassAlphaEvidenceRequest
                    : PlainTwoPassAlphaEvidenceRequest;
            }

            return cutout
                ? AlphaEvidenceRequest
                : PlainAlphaEvidenceRequest;
        }

        internal static SemanticOutput<ScalarSemanticValue> InterpretVerifiedAlpha(
            CapturedMaterialEvidence evidence,
            out AlphaUnknownReason unknownReason)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            var diagnostics = new List<PoiyomiSemanticDiagnostic>();
            var alpha = InterpretAlpha(evidence, false, diagnostics);
            unknownReason = AlphaUnknownReasonFor(diagnostics);
            return alpha;
        }

        internal static SemanticOutput<ScalarSemanticValue> InterpretVerifiedTwoPassAlpha(
            CapturedMaterialEvidence evidence,
            out AlphaUnknownReason unknownReason)
        {
            if (evidence == null)
            {
                throw new ArgumentNullException(nameof(evidence));
            }

            var diagnostics = new List<PoiyomiSemanticDiagnostic>();
            var alpha = InterpretAlpha(evidence, true, diagnostics);
            unknownReason = AlphaUnknownReasonFor(diagnostics);
            return alpha;
        }

        internal static AlphaUnknownReason AlphaUnknownReasonFor(
            IReadOnlyList<PoiyomiSemanticDiagnostic> diagnostics)
        {
            if (diagnostics == null)
            {
                return null;
            }

            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic.Output != PoiyomiSemanticOutput.Alpha)
                {
                    continue;
                }

                return AlphaUnknownReason.UnsupportedFeature(
                    FeatureLabelFor(diagnostic.Detail), diagnostic.Detail);
            }

            return null;
        }

        internal static string FeatureLabelFor(string property)
        {
            if (property == null)
            {
                return null;
            }

            if (FeatureLabels.TryGetValue(property, out var label))
            {
                return label;
            }

            return property.StartsWith("_UVSettings", StringComparison.Ordinal)
                ? "UV settings"
                : null;
        }

        internal static SemanticOutput<ScalarSemanticValue> InterpretAlpha(
            CapturedMaterialEvidence evidence,
            bool interpretSecondAlphaFamily,
            List<PoiyomiSemanticDiagnostic> diagnostics)
        {
            var coverageGate =
                FirstFailedZeroGate(evidence, AlphaCoverageGates) ??
                FirstEnabledKeyword(evidence, AlphaCoverageKeywords);
            if (coverageGate != null)
            {
                return Unknown(diagnostics, coverageGate);
            }

            if (!IsProvenOpaqueBlend(
                    evidence,
                    Poiyomi100Properties.SrcBlend,
                    Poiyomi100Properties.DstBlend,
                    Poiyomi100Properties.BlendOp,
                    Poiyomi100Properties.BlendOpAlpha,
                    Poiyomi100Properties.SrcBlendAlpha,
                    Poiyomi100Properties.DstBlendAlpha))
            {
                return Unknown(diagnostics, Poiyomi100Properties.SrcBlend);
            }

            if (evidence.TryGetScalar(SrcBlend2Property, out _) &&
                !IsProvenOpaqueBlend(
                    evidence,
                    SrcBlend2Property,
                    DstBlend2Property,
                    BlendOp2Property,
                    BlendOpAlpha2Property,
                    SrcBlendAlpha2Property,
                    DstBlendAlpha2Property))
            {
                return Unknown(diagnostics, SrcBlend2Property);
            }

            if (evidence.TryGetScalar(Poiyomi100Properties.Cutoff, out var cutoff) &&
                (!IsFinite(cutoff) || cutoff > 1f))
            {
                return Unknown(diagnostics, Poiyomi100Properties.Cutoff);
            }

            var first = InterpretSingleFamilyAlpha(
                evidence, secondFamily: false, diagnostics);
            if (!interpretSecondAlphaFamily)
            {
                return first;
            }

            if (!IsCompletedExactlyOne(first))
            {
                if (first.IsComplete)
                {
                    PoiyomiMaterialSemantics.AddDiagnostic(
                        diagnostics,
                        PoiyomiSemanticOutput.Alpha,
                        PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                        Poiyomi100Properties.Color);
                }

                return SemanticOutput<ScalarSemanticValue>.Unknown();
            }

            var second = InterpretSingleFamilyAlpha(
                evidence, secondFamily: true, diagnostics);
            if (!IsCompletedExactlyOne(second))
            {
                if (second.IsComplete)
                {
                    PoiyomiMaterialSemantics.AddDiagnostic(
                        diagnostics,
                        PoiyomiSemanticOutput.Alpha,
                        PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                        SecondFamilyBaseAlphaProperty(evidence));
                }

                return SemanticOutput<ScalarSemanticValue>.Unknown();
            }

            // The second pass raises its alpha to _TwoPassAlphaPower and
            // clips abs(invert - alpha) against its own cutoff (Two Pass
            // :84463-84466). An alpha of exactly one survives only with a
            // finite power, the inversion off, and a cutoff of at most one
            // (P10-AS-033).
            var secondClip = SecondPassClipGate(evidence);
            if (secondClip != null)
            {
                return Unknown(diagnostics, secondClip);
            }

            return SemanticOutput<ScalarSemanticValue>.Complete(
                ScalarSemanticValue.Constant(1f));
        }

        private static string SecondPassClipGate(
            CapturedMaterialEvidence evidence)
        {
            if (!evidence.TryGetScalar(TwoPassAlphaPowerProperty, out var power) ||
                !IsFinite(power))
            {
                return TwoPassAlphaPowerProperty;
            }

            if (!evidence.TryGetScalar(
                    TwoPassAlphaCutoffInvertProperty, out var invert) ||
                !IsFinite(invert) ||
                invert != 0f)
            {
                return TwoPassAlphaCutoffInvertProperty;
            }

            if (!evidence.TryGetScalar(
                    TwoPassAlphaCutoffProperty, out var secondCutoff) ||
                !IsFinite(secondCutoff) ||
                secondCutoff > 1f)
            {
                return TwoPassAlphaCutoffProperty;
            }

            return null;
        }

        /// <summary>
        /// The property the second pass takes its base alpha from
        /// (Poiyomi Toon.shader:25195-25211): 1 reads _TwoPassColor, 2
        /// reads _TwoPassAlphaOverride, and every other value reads _Color
        /// (P10-AS-032).
        /// </summary>
        private static string SecondFamilyBaseAlphaProperty(
            CapturedMaterialEvidence evidence)
        {
            if (!evidence.TryGetScalar(
                    TwoPassOverrideFirstPassColorProperty, out var mode) ||
                !IsFinite(mode))
            {
                return TwoPassOverrideFirstPassColorProperty;
            }

            if (mode == 1f)
            {
                return TwoPassColorProperty;
            }

            return mode == 2f
                ? TwoPassAlphaOverrideProperty
                : Poiyomi100Properties.Color;
        }

        private static bool TryReadBaseAlpha(
            CapturedMaterialEvidence evidence,
            bool secondFamily,
            out float alpha,
            out string failedProperty)
        {
            alpha = 0f;
            var source = secondFamily
                ? SecondFamilyBaseAlphaProperty(evidence)
                : Poiyomi100Properties.Color;
            failedProperty = source;
            if (source == TwoPassOverrideFirstPassColorProperty)
            {
                return false;
            }

            if (source == TwoPassAlphaOverrideProperty)
            {
                return evidence.TryGetScalar(source, out alpha) &&
                    IsFinite(alpha);
            }

            if (!evidence.TryGetColor(source, out var color) ||
                !IsFinite(color.a))
            {
                return false;
            }

            alpha = color.a;
            return true;
        }

        private static SemanticOutput<ScalarSemanticValue>
            InterpretSingleFamilyAlpha(
            CapturedMaterialEvidence evidence,
            bool secondFamily,
            List<PoiyomiSemanticDiagnostic> diagnostics)
        {
            var forceOpaqueProperty = secondFamily
                ? AlphaForceOpaque2Property
                : Poiyomi100Properties.AlphaForceOpaque;
            var modeProperty = secondFamily
                ? Poiyomi100Properties.TwoPassMode
                : Poiyomi100Properties.Mode;

            if (!TryReadBinary(
                    evidence, forceOpaqueProperty, out var forceOpaque))
            {
                return Unknown(diagnostics, forceOpaqueProperty);
            }

            // Every writer after the forced value refused above, so the
            // forced value is the output (P10-AS-006).
            if (forceOpaque)
            {
                return SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Constant(1f));
            }

            var isCutout =
                evidence.TryGetScalar(modeProperty, out var mode) &&
                IsFinite(mode) &&
                mode == 1f;

            if (isCutout &&
                !evidence.TryGetScalar(Poiyomi100Properties.Cutoff, out _))
            {
                return Unknown(diagnostics, Poiyomi100Properties.Cutoff);
            }

            var featureGate = FirstFailedZeroGate(evidence, AlphaFeatureGates);
            if (featureGate != null)
            {
                return Unknown(diagnostics, featureGate);
            }

            var nonInertDecalSlot = FirstNonInertDecalSlot(evidence);
            if (nonInertDecalSlot != null)
            {
                return Unknown(diagnostics, nonInertDecalSlot);
            }

            if (!TryInterpretAlphaMask(
                    evidence,
                    diagnostics,
                    out var maskReplacement,
                    out var maskMultiplier))
            {
                return SemanticOutput<ScalarSemanticValue>.Unknown();
            }

            ScalarSemanticValue baseAlpha;
            if (maskReplacement != null)
            {
                baseAlpha = maskReplacement;
            }
            else
            {
                if (!TryReadBinary(
                        evidence, IgnoreMainTexAlphaProperty, out var ignoreAlpha))
                {
                    return Unknown(diagnostics, IgnoreMainTexAlphaProperty);
                }

                if (!TryReadBaseAlpha(
                        evidence, secondFamily, out var colorAlpha,
                        out var baseAlphaProperty))
                {
                    return Unknown(diagnostics, baseAlphaProperty);
                }

                if (!evidence.TryGetTexture(
                        Poiyomi100Properties.MainTex, out var mainTexture))
                {
                    return Unknown(diagnostics, Poiyomi100Properties.MainTex);
                }

                ScalarSemanticValue baseChain;
                if (ignoreAlpha || !mainTexture.IsAssigned)
                {
                    baseChain = ScalarSemanticValue.Constant(colorAlpha);
                }
                else
                {
                    if (!isCutout &&
                        mainTexture.Texture.CaptureThreshold < 1f)
                    {
                        return Unknown(diagnostics, Poiyomi100Properties.Cutoff);
                    }

                    var samplingGate = FirstTextureBackedGate(evidence);
                    if (samplingGate != null)
                    {
                        return Unknown(diagnostics, samplingGate);
                    }

                    if (!TryInterpretMainSample(
                            evidence, diagnostics, out var sample))
                    {
                        return SemanticOutput<ScalarSemanticValue>.Unknown();
                    }

                    baseChain = colorAlpha == 1f
                        ? ScalarSemanticValue.Texture(sample, TextureChannel.Alpha)
                        : ScalarSemanticValue.TextureTimesConstant(
                            sample, TextureChannel.Alpha, colorAlpha);
                }

                if (maskMultiplier != null)
                {
                    var multiplied = ScalarProductFold.Fold(
                        baseChain,
                        maskMultiplier,
                        MainAlphaMaskModeProperty,
                        property => PoiyomiMaterialSemantics.AddDiagnostic(
                            diagnostics,
                            PoiyomiSemanticOutput.Alpha,
                            PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                            property));
                    if (multiplied == null)
                    {
                        return SemanticOutput<ScalarSemanticValue>.Unknown();
                    }

                    baseAlpha = multiplied;
                }
                else
                {
                    baseAlpha = baseChain;
                }
            }

            return InterpretOutlineAlpha(evidence, baseAlpha, diagnostics);
        }

        /// <summary>
        /// The outline pass (applyOutlineColor, Poiyomi Toon.shader:
        /// 68272-68393) multiplies, or with _OutlineOverrideAlpha
        /// replaces, the chain alpha by the outline texture alpha times
        /// the line color alpha, then by the distance fade. The output
        /// folds the outline factor into the material alpha
        /// (P10-AS-031).
        /// </summary>
        private static SemanticOutput<ScalarSemanticValue> InterpretOutlineAlpha(
            CapturedMaterialEvidence evidence,
            ScalarSemanticValue baseAlpha,
            List<PoiyomiSemanticDiagnostic> diagnostics)
        {
            if (!evidence.TryGetScalar(
                    Poiyomi100Properties.EnableOutlines, out var enableOutlines) ||
                !IsFinite(enableOutlines))
            {
                return Unknown(diagnostics, Poiyomi100Properties.EnableOutlines);
            }

            if (enableOutlines <= 0f)
            {
                return SemanticOutput<ScalarSemanticValue>.Complete(baseAlpha);
            }

            if (!evidence.TryGetScalar(
                    Poiyomi100Properties.OutlineOverrideAlpha, out var overrideAlpha) ||
                !IsFinite(overrideAlpha))
            {
                return Unknown(diagnostics, Poiyomi100Properties.OutlineOverrideAlpha);
            }

            if (!evidence.TryGetColor(
                    Poiyomi100Properties.LineColor, out var lineColor) ||
                !IsFinite(lineColor.a) ||
                lineColor.a != 1f)
            {
                return Unknown(diagnostics, Poiyomi100Properties.LineColor);
            }

            if (!evidence.TryGetScalar(
                    OutlineAlphaDistanceFadeProperty, out var fade) ||
                !IsFinite(fade) ||
                fade != 0f)
            {
                return Unknown(diagnostics, OutlineAlphaDistanceFadeProperty);
            }

            if (!evidence.TryGetScalar(
                    OutlineAudioLinkColorProperty, out var alColor) ||
                !IsFinite(alColor) ||
                alColor != 0f)
            {
                return Unknown(diagnostics, OutlineAudioLinkColorProperty);
            }

            if (!evidence.TryGetTexture(
                    Poiyomi100Properties.OutlineTexture, out var outlineTexture))
            {
                return Unknown(diagnostics, Poiyomi100Properties.OutlineTexture);
            }

            ScalarSemanticValue outlineFactor;
            if (!outlineTexture.IsAssigned ||
                (outlineTexture.Texture != null &&
                 outlineTexture.Texture.SampledAlphaIsProvenOne))
            {
                outlineFactor = ScalarSemanticValue.Constant(1f);
            }
            else
            {
                if (!TryReadUvChannel(
                        evidence, Poiyomi100Properties.OutlineTextureUv,
                        out var channel))
                {
                    return Unknown(diagnostics, Poiyomi100Properties.OutlineTextureUv);
                }

                if (!evidence.TryGetVector(
                        Poiyomi100Properties.OutlineTexturePan, out var pan) ||
                    !IsFinite(pan) ||
                    pan.x != 0f || pan.y != 0f)
                {
                    return Unknown(diagnostics, Poiyomi100Properties.OutlineTexturePan);
                }

                var uvSetting = FirstNonIdentityUvSetting(evidence, channel);
                if (uvSetting != null)
                {
                    return Unknown(diagnostics, uvSetting);
                }

                if (!outlineTexture.HasScaleOffset ||
                    !IsFinite(outlineTexture.Scale) ||
                    !IsFinite(outlineTexture.Offset))
                {
                    return Unknown(diagnostics, Poiyomi100Properties.OutlineTexture);
                }

                if (outlineTexture.Texture == null ||
                    !outlineTexture.Texture.HasSourceIdentity ||
                    !outlineTexture.Texture.HasAlphaChannel ||
                    outlineTexture.Texture.AlphaCaptureRefusal !=
                        TextureCaptureRefusalReason.None)
                {
                    return Unknown(diagnostics, Poiyomi100Properties.OutlineTexture);
                }

                if (!evidence.TryGetTexture(
                        Poiyomi100Properties.MainTex, out var main) ||
                    main.Texture == null ||
                    !main.Texture.HasSampling)
                {
                    return Unknown(diagnostics, Poiyomi100Properties.MainTex);
                }

                var sample = new TextureSample(
                    outlineTexture.Texture.SourceIdentity,
                    new UvMapping(
                        channel, outlineTexture.Scale, outlineTexture.Offset),
                    main.Texture.Sampling);
                outlineFactor = ScalarSemanticValue.Texture(
                    sample, TextureChannel.Alpha);
            }

            var folded = ScalarProductFold.Fold(
                baseAlpha,
                outlineFactor,
                Poiyomi100Properties.EnableOutlines,
                property => PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                    property));
            if (folded == null)
            {
                return SemanticOutput<ScalarSemanticValue>.Unknown();
            }

            return SemanticOutput<ScalarSemanticValue>.Complete(folded);
        }

        /// <summary>
        /// The main texture sample (Poiyomi Toon.shader:37545-37553): the
        /// UV channel through its UV settings (:37473-37484), the _MainTex
        /// scale and offset, no pan, the single-tap mode, and an imported
        /// texture with a stable identity and sampler (P10-AS-011,
        /// P10-AS-012).
        /// </summary>
        private static bool TryInterpretMainSample(
            CapturedMaterialEvidence evidence,
            List<PoiyomiSemanticDiagnostic> diagnostics,
            out TextureSample sample)
        {
            sample = default;
            if (!TryReadUvChannel(
                    evidence, Poiyomi100Properties.MainTexUv, out var channel) ||
                !evidence.TryGetVector(Poiyomi100Properties.MainTexPan, out var pan) ||
                !IsFinite(pan) ||
                pan.x != 0f || pan.y != 0f || pan.z != 0f || pan.w != 0f ||
                !evidence.TryGetTexture(
                    Poiyomi100Properties.MainTex, out var assignment) ||
                !assignment.HasScaleOffset ||
                !IsFinite(assignment.Scale) ||
                !IsFinite(assignment.Offset))
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                    Poiyomi100Properties.MainTexUv);
                return false;
            }

            var uvSetting = FirstNonIdentityUvSetting(evidence, channel);
            if (uvSetting != null)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                    uvSetting);
                return false;
            }

            var failedGate = FirstFailedZeroGate(evidence, MainSamplingModeGates);
            if (failedGate != null)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                    failedGate);
                return false;
            }

            if (!assignment.IsAssigned ||
                assignment.Texture == null ||
                !assignment.Texture.HasSourceIdentity)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnstableTextureIdentity,
                    Poiyomi100Properties.MainTex);
                return false;
            }

            if (!assignment.Texture.HasSampling)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedSampling,
                    Poiyomi100Properties.MainTex);
                return false;
            }

            sample = new TextureSample(
                assignment.Texture.SourceIdentity,
                new UvMapping(channel, assignment.Scale, assignment.Offset),
                assignment.Texture.Sampling);
            return true;
        }

        /// <summary>
        /// The first UV setting that moves UV channel
        /// <paramref name="channel"/> away from the mesh UV, or null.
        /// applyUVSettings (Poiyomi Toon.shader:25918-25942) is the
        /// identity at tiling one, offset zero, no angle, no rotation,
        /// and no pan, and the back face shift (:37478-37484) adds one to
        /// every channel when it is on (P10-AS-012).
        /// </summary>
        internal static string FirstNonIdentityUvSetting(
            CapturedMaterialEvidence evidence,
            int channel)
        {
            var suffix = channel.ToString(
                System.Globalization.CultureInfo.InvariantCulture);
            var tiling = "_UVSettingsTiling" + suffix;
            if (!evidence.TryGetVector(tiling, out var tilingValue) ||
                tilingValue.x != 1f || tilingValue.y != 1f)
            {
                return tiling;
            }

            foreach (var name in new[]
                     {
                         "_UVSettingsOffset" + suffix,
                         "_UVSettingsPan" + suffix,
                     })
            {
                if (!evidence.TryGetVector(name, out var value) ||
                    value.x != 0f || value.y != 0f)
                {
                    return name;
                }
            }

            return FirstFailedZeroGate(
                evidence,
                "_UVSettingsAngle" + suffix,
                "_UVSettingsRotate" + suffix,
                UvSettingsShiftBackfaceProperty);
        }

        private static bool TryReadUvChannel(
            CapturedMaterialEvidence evidence,
            string property,
            out int channel)
        {
            channel = 0;
            if (!evidence.TryGetScalar(property, out var rawChannel) ||
                !IsFinite(rawChannel))
            {
                return false;
            }

            channel = Mathf.RoundToInt(rawChannel);
            return channel >= 0 && channel <= 3 && channel == rawChannel;
        }

        private static string FirstTextureBackedGate(
            CapturedMaterialEvidence evidence)
        {
            return FirstFailedZeroGate(evidence, TextureBackedAlphaGates) ??
                FirstEnabledKeyword(evidence, TextureBackedAlphaKeywords);
        }

        /// <summary>
        /// The first keyword of <paramref name="keywords"/> the material
        /// enables, or the first keyword when the capture holds no
        /// keyword facts: an unread keyword set proves nothing off.
        /// </summary>
        private static string FirstEnabledKeyword(
            CapturedMaterialEvidence evidence,
            string[] keywords)
        {
            if (!evidence.HasKeywords)
            {
                return keywords[0];
            }

            foreach (var keyword in keywords)
            {
                foreach (var enabled in evidence.Keywords)
                {
                    if (string.Equals(enabled, keyword, StringComparison.Ordinal))
                    {
                        return keyword;
                    }
                }
            }

            return null;
        }

        private static string FirstNonInertDecalSlot(
            CapturedMaterialEvidence evidence)
        {
            for (var slot = 0; slot < AlphaDecalSlotEnables.Length; slot++)
            {
                var enable = AlphaDecalSlotEnables[slot];
                if (!evidence.TryGetScalar(enable, out var enabled) ||
                    !IsFinite(enabled))
                {
                    return enable;
                }

                if (enabled == 0f)
                {
                    continue;
                }

                // An enabled slot writes the chain alpha only inside
                // `if (m_DecalOverrideAlpha && !faceMaskedOut)`
                // (Poiyomi Toon.shader:29869-29894), so a zero mode
                // writes none (P10-AS-018).
                var overrideAlpha = AlphaDecalSlotOverrideAlphaProperties[slot];
                if (!evidence.TryGetScalar(overrideAlpha, out var mode) ||
                    !IsFinite(mode) ||
                    mode != 0f)
                {
                    return overrideAlpha;
                }
            }

            return null;
        }

        private static bool IsCompletedExactlyOne(
            SemanticOutput<ScalarSemanticValue> output)
        {
            return output.IsComplete &&
                output.GetCompleteValue().Kind ==
                ScalarSemanticValueKind.Constant &&
                output.GetCompleteValue().GetConstantValue() == 1f;
        }

        private static bool IsProvenOpaqueBlend(
            CapturedMaterialEvidence evidence,
            string srcProperty,
            string dstProperty,
            string blendOpProperty,
            string blendOpAlphaProperty,
            string srcBlendAlphaProperty,
            string dstBlendAlphaProperty)
        {
            if (!evidence.TryGetScalar(srcProperty, out var src) ||
                !IsFinite(src) ||
                !evidence.TryGetScalar(dstProperty, out var dst) ||
                !IsFinite(dst) ||
                !evidence.TryGetScalar(blendOpProperty, out var blendOp) ||
                !IsFinite(blendOp) ||
                !evidence.TryGetScalar(
                    blendOpAlphaProperty, out var blendOpAlpha) ||
                !IsFinite(blendOpAlpha) ||
                !evidence.TryGetScalar(
                    srcBlendAlphaProperty, out var srcBlendAlpha) ||
                !IsFinite(srcBlendAlpha) ||
                !evidence.TryGetScalar(
                    dstBlendAlphaProperty, out var dstBlendAlpha) ||
                !IsFinite(dstBlendAlpha))
            {
                return false;
            }

            var rgbOpaque = blendOp == (float)BlendOp.Add &&
                ((src == (float)BlendMode.One && dst == (float)BlendMode.Zero) ||
                    (src == (float)BlendMode.SrcAlpha &&
                        dst == (float)BlendMode.OneMinusSrcAlpha) ||
                    (src == (float)BlendMode.One &&
                        dst == (float)BlendMode.OneMinusSrcAlpha));
            var alphaForcedToOne = srcBlendAlpha == (float)BlendMode.One &&
                (dstBlendAlpha == (float)BlendMode.Zero ||
                    dstBlendAlpha == (float)BlendMode.One ||
                    dstBlendAlpha == (float)BlendMode.OneMinusSrcAlpha) &&
                (blendOpAlpha == (float)BlendOp.Add ||
                    blendOpAlpha == (float)BlendOp.Max);
            return rgbOpaque && alphaForcedToOne;
        }

        /// <summary>
        /// poiApplyAlphaMask (Poiyomi Toon.shader:25170-25187) over
        /// poiSampleMask (:7495-7518). With the channel weights, the
        /// channel blend, the remap, and the gamma at their reviewed
        /// values the mask is saturate(red * strength + offset), inverted
        /// by the lerp. Unlike 9.3 the offset keeps its sign when the mask
        /// is inverted. The gamma runs pow(mask, 1), which is exact only at
        /// zero and one, so a texture-backed mask is admitted only as the
        /// plain red channel and only when no cutoff compares it
        /// (P10-AS-013).
        /// </summary>
        private static bool TryInterpretAlphaMask(
            CapturedMaterialEvidence evidence,
            List<PoiyomiSemanticDiagnostic> diagnostics,
            out ScalarSemanticValue replacement,
            out ScalarSemanticValue multiplier)
        {
            replacement = null;
            multiplier = null;

            if (!evidence.TryGetScalar(MainAlphaMaskModeProperty, out var mode) ||
                !IsFinite(mode))
            {
                return Refuse(diagnostics, MainAlphaMaskModeProperty);
            }

            if (mode == 0f)
            {
                return true;
            }

            if (mode != 1f && mode != 2f)
            {
                return Refuse(diagnostics, MainAlphaMaskModeProperty);
            }

            var replace = mode == 1f;

            foreach (var (property, expected) in AlphaMaskChannelDefaults)
            {
                if (!evidence.TryGetScalar(property, out var value) ||
                    !IsFinite(value) ||
                    value != expected)
                {
                    return Refuse(diagnostics, property);
                }
            }

            if (!evidence.TryGetVector(AlphaMaskMinMaxProperty, out var remap) ||
                remap.x != 0f || remap.y != 1f)
            {
                return Refuse(diagnostics, AlphaMaskMinMaxProperty);
            }

            if (!evidence.TryGetScalar(
                    AlphaMaskBlendStrengthProperty, out var blendStrength) ||
                !IsFinite(blendStrength))
            {
                return Refuse(diagnostics, AlphaMaskBlendStrengthProperty);
            }

            if (!evidence.TryGetScalar(AlphaMaskValueProperty, out var offset) ||
                !IsFinite(offset))
            {
                return Refuse(diagnostics, AlphaMaskValueProperty);
            }

            if (!TryReadBinary(evidence, AlphaMaskInvertProperty, out var invert))
            {
                return Refuse(diagnostics, AlphaMaskInvertProperty);
            }

            if (!evidence.TryGetTexture(AlphaMaskProperty, out var mask))
            {
                return Refuse(diagnostics, AlphaMaskProperty);
            }

            if (!mask.IsAssigned)
            {
                // The unassigned slot samples white, so red is one and
                // every remap step keeps it one.
                var sum = blendStrength + offset;
                var raw = Mathf.Clamp01(sum);
                var alpha = invert ? 1f - raw : raw;
                if (!IsFinite(sum) || !IsFinite(alpha))
                {
                    return Refuse(diagnostics, AlphaMaskExpressionDetail);
                }

                if (replace)
                {
                    replacement = ScalarSemanticValue.Constant(alpha);
                    return true;
                }

                if (alpha == 1f)
                {
                    return true;
                }

                return Refuse(
                    diagnostics,
                    blendStrength != 1f
                        ? AlphaMaskBlendStrengthProperty
                        : offset != 0f
                            ? AlphaMaskValueProperty
                            : AlphaMaskInvertProperty);
            }

            if (!TryReadUvChannel(evidence, AlphaMaskUvProperty, out var channel))
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                    AlphaMaskUvProperty);
                return false;
            }

            if (!evidence.TryGetVector(AlphaMaskPanProperty, out var pan) ||
                !IsFinite(pan) ||
                pan.x != 0f || pan.y != 0f || pan.z != 0f || pan.w != 0f)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                    AlphaMaskPanProperty);
                return false;
            }

            var uvSetting = FirstNonIdentityUvSetting(evidence, channel);
            if (uvSetting != null)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedUv,
                    uvSetting);
                return false;
            }

            if (!mask.HasScaleOffset ||
                !IsFinite(mask.Scale) ||
                !IsFinite(mask.Offset))
            {
                return Refuse(diagnostics, AlphaMaskProperty);
            }

            if (mask.Texture == null || !mask.Texture.HasSourceIdentity)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnstableTextureIdentity,
                    AlphaMaskProperty);
                return false;
            }

            if (blendStrength == 1f && offset >= 1f)
            {
                // saturate(red + offset) is one for every red, and the
                // inversion turns it into zero.
                if (invert)
                {
                    return Refuse(diagnostics, AlphaMaskInvertProperty);
                }

                if (replace)
                {
                    replacement = ScalarSemanticValue.Constant(1f);
                }

                return true;
            }

            if (blendStrength != 1f || offset != 0f)
            {
                return Refuse(
                    diagnostics,
                    blendStrength != 1f
                        ? AlphaMaskBlendStrengthProperty
                        : AlphaMaskValueProperty);
            }

            if (!evidence.TryGetScalar(
                    Poiyomi100Properties.Cutoff, out var cutoff) ||
                cutoff != 0f)
            {
                return Refuse(diagnostics, AlphaMaskGammaProperty);
            }

            if (!replace && invert)
            {
                return Refuse(diagnostics, MainAlphaMaskModeProperty);
            }

            if (!evidence.TryGetTexture(
                    Poiyomi100Properties.MainTex, out var main) ||
                main.Texture == null ||
                !main.Texture.HasSampling)
            {
                PoiyomiMaterialSemantics.AddDiagnostic(
                    diagnostics,
                    PoiyomiSemanticOutput.Alpha,
                    PoiyomiSemanticDiagnosticCode.UnsupportedSampling,
                    Poiyomi100Properties.MainTex);
                return false;
            }

            var samplingGate = FirstTextureBackedGate(evidence);
            if (samplingGate != null)
            {
                return Refuse(diagnostics, samplingGate);
            }

            if (mask.Texture.RedCaptureRefusal != TextureCaptureRefusalReason.None)
            {
                return Refuse(diagnostics, AlphaMaskProperty);
            }

            // The mask samples through the main sampler (:25176).
            var red = ScalarSemanticValue.Texture(
                new TextureSample(
                    mask.Texture.SourceIdentity,
                    new UvMapping(channel, mask.Scale, mask.Offset),
                    main.Texture.Sampling),
                TextureChannel.Red);
            if (replace)
            {
                replacement = invert
                    ? ScalarSemanticValue.SaturatingDifference(
                        ScalarSemanticValue.Constant(1f), red)
                    : red;
            }
            else
            {
                multiplier = red;
            }

            return true;
        }

        private static string[] UvSettingsNames(params string[] prefixes)
        {
            var names = new string[prefixes.Length * 4];
            for (var p = 0; p < prefixes.Length; p++)
            {
                for (var channel = 0; channel < 4; channel++)
                {
                    names[p * 4 + channel] = prefixes[p] + channel.ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                }
            }

            return names;
        }

        private static SemanticOutput<ScalarSemanticValue> Unknown(
            List<PoiyomiSemanticDiagnostic> diagnostics,
            string detail)
        {
            return PoiyomiMaterialSemantics.RecordUnknown<ScalarSemanticValue>(
                diagnostics,
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                detail);
        }

        private static bool Refuse(
            List<PoiyomiSemanticDiagnostic> diagnostics,
            string detail)
        {
            PoiyomiMaterialSemantics.AddDiagnostic(
                diagnostics,
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                detail);
            return false;
        }
    }
}
