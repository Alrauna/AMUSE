using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Substitutes only one family's shader-opaque-conversion step for one
    /// admitted material — attestation, eligibility and clone preparation —
    /// taking the depth-test policy the avatar chose and returning either a
    /// mapped opaque <see cref="Material"/> or a conversion refusal, plus
    /// whether eligibility admitted the source through that policy. They
    /// exist so public-package fixtures whose stand-in shaders deliberately
    /// fail source attestation can still drive the feature: the internal
    /// barrier overload takes them as optional final parameters, and
    /// production passes nothing and runs the real
    /// <see cref="PoiyomiOpaqueConversion"/> and
    /// <see cref="LilToonOpaqueTarget"/> paths.
    /// <para>
    /// The policy input and the divergence and normalization outputs make
    /// the seam boundary carry the same facts the real route reads off its
    /// eligibility result, so the per-slot disclosures see one contract on
    /// both routes.
    /// </para>
    /// <para>
    /// Delegates on an existing overload, not an interface, registry,
    /// adapter hierarchy, result framework, or a test fixture framework.
    /// </para>
    /// </summary>
    internal delegate bool VerifiedPoiyomiConversion(
        Material live,
        CapturedMaterialEvidence derived,
        bool allowDepthTestChange,
        Material preparedOpaque,
        out Material opaque,
        out PoiyomiOpaqueConversionRefusal refusal,
        out bool depthTestDivergence,
        out bool premultiplyNormalization);

    /// <summary>
    /// The verified-fixture seam for the lilToon conversion families
    /// (cutout and transparent) — the exact shape of
    /// <see cref="VerifiedPoiyomiConversion"/> with the
    /// lilToon refusal vocabulary.
    /// </summary>
    internal delegate bool VerifiedLilToonConversion(
        Material live,
        CapturedMaterialEvidence derived,
        bool allowDepthTestChange,
        Material preparedOpaque,
        out Material opaque,
        out LilToonOpaqueConversionRefusal refusal,
        out bool depthTestDivergence);

    internal static class AlphaSeparationMaterialConverter
    {
        internal static AlphaSeparationSlotRefusal ConvertAdmittedMaterial(
            CapturedAlphaMaterial captured,
            Material live,
            IReadOnlyList<(CapturedFloatBinding Binding,
                           AnimatedPropertyRef Reference)> conversionBindings,
            IReadOnlyCollection<string> conversionPropertyNames,
            Material preparedOpaque,
            VerifiedPoiyomiConversion poiyomiConversion,
            VerifiedLilToonConversion lilToonConversion,
            bool allowDepthTestChange,
            IReadOnlyCollection<string> grantedShaderNames,
            out Material opaque,
            out bool depthTestDivergence,
            out bool premultiplyNormalization,
            out string refusedDetail,
            CapturedAnimationEvidence animation = null,
            Poiyomi100ColorEvidence.Use? color = null,
            string rendererPath = null,
            string rendererTypeName = null,
            bool preview = false)
        {
            opaque = null;
            depthTestDivergence = false;
            premultiplyNormalization = false;
            refusedDetail = null;
            switch (captured.Family)
            {
                case CapturedAlphaMaterialFamily.LilToon:
                    opaque = live;
                    return AlphaSeparationSlotRefusal.None;
                case CapturedAlphaMaterialFamily.LilToonCutout:
                case CapturedAlphaMaterialFamily.LilToonTransparent:
                {
                    var isTransparent = captured.Family ==
                        CapturedAlphaMaterialFamily.LilToonTransparent;
                    var admission = TryAdmitConversionEvidence(
                        captured,
                        conversionBindings,
                        conversionPropertyNames,
                        out var derived);
                    if (admission != AlphaSeparationSlotRefusal.None)
                    {
                        return admission;
                    }

                    if (captured is CapturedLilToonMaterial lilToon &&
                        lilToon.Identity.MultiResolution != null)
                    {
                        EffectiveRenderState.ReadEffectiveRenderState(
                            live, out var multiQueue,
                            out var multiRenderType);
                        if (!LilToonMultiResolution.TryReadCapturedMode(
                                captured.Evidence, out var multiMode))
                        {
                            throw new InvalidOperationException(
                                "A resolved Multi material carries no " +
                                "readable mode.");
                        }

                        var multiEligibility =
                            LilToonMultiSourceEligibility
                                .EvaluateVerifiedEligibility(
                                    derived, multiQueue, multiRenderType,
                                    multiMode, allowDepthTestChange);
                        if (!TryMapLilToonOutcome(
                                multiEligibility,
                                () => preview ? null : preparedOpaque ??
                                    LilToonOpaqueTarget
                                        .PrepareCanonicalOpaqueClone(
                                            live, derived,
                                            UnityMaterialEvidenceCapture.CaptureWithoutPredicate),
                                out opaque,
                                out var multiRefusal,
                                out depthTestDivergence))
                        {
                            refusedDetail = multiRefusal.ToString();
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }

                        return AlphaSeparationSlotRefusal.None;
                    }

                    if (lilToonConversion != null)
                    {
                        if (!lilToonConversion(
                                live,
                                derived,
                                allowDepthTestChange,
                                preparedOpaque,
                                out opaque,
                                out var seamRefusal,
                                out var seamDivergence))
                        {
                            refusedDetail = seamRefusal.ToString();
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }

                        depthTestDivergence = seamDivergence;
                    }
                    else
                    {
                        EffectiveRenderState.ReadEffectiveRenderState(
                            live, out var queue, out var renderType);

                        var sourceEvidence = isTransparent
                            ? LilToonSourceAttestation
                                .GatherTransparentSourceEvidence(
                                    live.shader, derived)
                            : LilToonSourceAttestation
                                .GatherCutoutSourceEvidence(
                                    live.shader, derived);
                        var attested = isTransparent
                            ? LilToonSourceAttestation
                                .TryVerifyLilToonTransparentIdentity(
                                    sourceEvidence,
                                    out var lilIdentityDiagnostic)
                            : LilToonSourceAttestation
                                .TryVerifyLilToonCutoutIdentity(
                                    sourceEvidence,
                                    out lilIdentityDiagnostic);
                        if (!attested &&
                            !IsGrantedShader(
                                sourceEvidence.ShaderName,
                                grantedShaderNames) &&
                            !IsApprovedSource(sourceEvidence))
                        {
                            refusedDetail =
                                "SourceIdentity." +
                                lilIdentityDiagnostic.Code;
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }

                        var eligibility = isTransparent
                            ? LilToonTransparentSourceEligibility
                                .EvaluateVerifiedEligibility(
                                    derived, queue, renderType,
                                    allowDepthTestChange)
                            : LilToonCutoutSourceEligibility
                                .EvaluateVerifiedEligibility(
                                    derived, queue, renderType,
                                    allowDepthTestChange);
                        if (!TryMapLilToonOutcome(
                                eligibility,
                                () => preview ? null : preparedOpaque ??
                                    LilToonOpaqueTarget
                                        .PrepareCanonicalOpaqueClone(
                                            live, derived,
                                            UnityMaterialEvidenceCapture.CaptureWithoutPredicate),
                                out opaque,
                                out var sourceRefusal,
                                out depthTestDivergence))
                        {
                            refusedDetail = sourceRefusal.ToString();
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }
                    }

                    return AlphaSeparationSlotRefusal.None;
                }
                case CapturedAlphaMaterialFamily.Poiyomi:
                {
                    var admission = TryAdmitConversionEvidence(
                        captured,
                        conversionBindings,
                        conversionPropertyNames,
                        out var derived);
                    if (admission != AlphaSeparationSlotRefusal.None)
                    {
                        return admission;
                    }

                    // An admitted 10.0 record converts through the 10.0
                    // conversion, before the verified-fixture seam, which
                    // stands in for 9.3 originals only (2026-12-18 Poiyomi
                    // 10.0 alpha review, docs/decisions.md "Attestation").
                    if (UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(
                            captured))
                    {
                        if (color.HasValue)
                        {
                            derived = color.Value.Effective(derived);
                            var refusal = color.Value.Check(true, animation, rendererPath, rendererTypeName);
                            if (refusal != AlphaSeparationSlotRefusal.None) return refusal;
                        }

                        return ConvertTenZeroPoiyomi(
                            live,
                            derived,
                            preparedOpaque,
                            allowDepthTestChange,
                            color?.ConvertedMode ?? 0f,
                            preview,
                            out opaque,
                            out depthTestDivergence,
                            out premultiplyNormalization,
                            out refusedDetail);
                    }

                    if (poiyomiConversion != null)
                    {
                        if (!poiyomiConversion(
                                live,
                                derived,
                                allowDepthTestChange,
                                preparedOpaque,
                                out opaque,
                                out var seamRefusal,
                                out var seamDivergence,
                                out var seamPremultiply))
                        {
                            refusedDetail = seamRefusal.ToString();
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }

                        depthTestDivergence = seamDivergence;
                        premultiplyNormalization = seamPremultiply;
                    }
                    else
                    {
                        EffectiveRenderState.ReadEffectiveRenderState(
                            live, out var queue, out var renderType);

                        var sourceEvidence =
                            PoiyomiOpaqueConversion
                                .GatherConversionSourceEvidence(
                                    live.shader, derived);
                        if (!PoiyomiSourceAttestation
                                .TryVerifyPoiyomiIdentity(
                                    sourceEvidence,
                                    out var poiIdentityDiagnostic))
                        {
                            refusedDetail =
                                "SourceIdentity." +
                                poiIdentityDiagnostic.Code;
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }

                        var eligibility =
                            PoiyomiOpaqueConversion
                                .EvaluateVerifiedEligibility(
                                    derived, queue, renderType,
                                    allowDepthTestChange);
                        if (!TryMapPoiyomiOutcome(
                                eligibility,
                                live,
                                () => preview ? null : preparedOpaque ??
                                    PoiyomiOpaqueConversion
                                        .PrepareCanonicalOpaqueClone(live),
                                out opaque,
                                out var poiyomiRefusal,
                                out depthTestDivergence,
                                out premultiplyNormalization))
                        {
                            refusedDetail = poiyomiRefusal.ToString();
                            return AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused;
                        }
                    }

                    return AlphaSeparationSlotRefusal.None;
                }
                default:
                    return AlphaSeparationSlotRefusal
                        .OpaqueConversionUnsupportedFamily;
            }
        }

        private static AlphaSeparationSlotRefusal ConvertTenZeroPoiyomi(
            Material live,
            CapturedMaterialEvidence derived,
            Material preparedOpaque,
            bool allowDepthTestChange,
            float destinationMode,
            bool preview,
            out Material opaque,
            out bool depthTestDivergence,
            out bool premultiplyNormalization,
            out string refusedDetail)
        {
            refusedDetail = null;
            EffectiveRenderState.ReadEffectiveRenderState(
                live, out var queue, out var renderType);
            var sourceEvidence =
                Poiyomi100OpaqueConversion.GatherConversionSourceEvidence(
                    live.shader, derived);
            if (!Poiyomi100OpaqueConversion.TryVerifyConversionIdentity(
                    sourceEvidence, out var identityDiagnostic))
            {
                opaque = null;
                depthTestDivergence = false;
                premultiplyNormalization = false;
                refusedDetail = "SourceIdentity." + identityDiagnostic.Code;
                return AlphaSeparationSlotRefusal.OpaqueConversionRefused;
            }

            var eligibility =
                Poiyomi100OpaqueConversion.EvaluateVerifiedEligibility(
                    derived, queue, renderType, allowDepthTestChange, destinationMode);
            if (!TryMapPoiyomiOutcome(
                    eligibility,
                    live,
                    () => preview ? null : preparedOpaque ??
                        Poiyomi100OpaqueConversion
                            .PrepareCanonicalOpaqueClone(live),
                    out opaque,
                    out var refusal,
                    out depthTestDivergence,
                    out premultiplyNormalization))
            {
                refusedDetail = refusal.ToString();
                return AlphaSeparationSlotRefusal.OpaqueConversionRefused;
            }

            return AlphaSeparationSlotRefusal.None;
        }

        internal static bool TryMapLilToonOutcome(
            LilToonOpaqueConversionEligibility eligibility,
            Func<Material> createClone,
            out Material opaque,
            out LilToonOpaqueConversionRefusal refusal,
            out bool depthTestDivergence)
        {
            if (eligibility.Outcome !=
                LilToonOpaqueConversionOutcome.Convertible)
            {
                opaque = null;
                refusal = eligibility.Refusal;
                depthTestDivergence = false;
                return false;
            }

            opaque = createClone();
            refusal = LilToonOpaqueConversionRefusal.None;
            depthTestDivergence = eligibility.DepthTestDivergence;
            return true;
        }

        internal static bool TryMapPoiyomiOutcome(
            PoiyomiOpaqueConversionEligibility eligibility,
            Material live,
            Func<Material> createClone,
            out Material opaque,
            out PoiyomiOpaqueConversionRefusal refusal,
            out bool depthTestDivergence,
            out bool premultiplyNormalization)
        {
            switch (eligibility.Outcome)
            {
                case PoiyomiOpaqueConversionOutcome.AlreadyOpaque:
                    opaque = live;
                    refusal = PoiyomiOpaqueConversionRefusal.None;
                    depthTestDivergence = false;
                    premultiplyNormalization = false;
                    return true;
                case PoiyomiOpaqueConversionOutcome.Convertible:
                    opaque = createClone();
                    refusal = PoiyomiOpaqueConversionRefusal.None;
                    depthTestDivergence = eligibility.DepthTestDivergence;
                    premultiplyNormalization =
                        eligibility.PremultiplyNormalization;
                    return true;
                default:
                    opaque = null;
                    refusal = eligibility.Refusal;
                    depthTestDivergence = false;
                    premultiplyNormalization = false;
                    return false;
            }
        }

        private static AlphaSeparationSlotRefusal TryAdmitConversionEvidence(
            CapturedAlphaMaterial captured,
            IReadOnlyList<(CapturedFloatBinding Binding,
                           AnimatedPropertyRef Reference)> conversionBindings,
            IReadOnlyCollection<string> conversionPropertyNames,
            out CapturedMaterialEvidence derived)
        {
            // Only preset writes can be overwritten. The extra ForwardAdd
            // inputs are read, never written, and have their own proof.
            var tenZero =
                UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured);
            if (!AnimatedPropertyAdmission.TryAdmitDerivedEvidence(
                    captured,
                    conversionBindings,
                    tenZero
                        ? Poiyomi100OpaqueConversion.ConversionEvidenceRequest
                        : ConversionRequestForFamily(captured.Family),
                    out derived,
                    out _,
                    UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix))
            {
                return AlphaSeparationSlotRefusal
                    .ConversionStateNotAdmitted;
            }

            foreach (var (property, canonicalValue) in tenZero
                         ? Poiyomi100OpaqueConversion.OpaqueWrites
                         : CanonicalPropertiesForFamily(captured.Family))
            {
                if (!conversionPropertyNames.Contains(property))
                {
                    continue;
                }

                if (!derived.TryGetScalar(
                        property, out var admitted) ||
                    admitted != canonicalValue)
                {
                    return AlphaSeparationSlotRefusal
                        .ConversionPropertyOverwrittenAtRuntime;
                }
            }

            return AlphaSeparationSlotRefusal.None;
        }

        internal static MaterialEvidenceRequest ConversionBindingRequestFor(CapturedAlphaMaterial material) =>
            material.Family == CapturedAlphaMaterialFamily.Poiyomi &&
            UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(material)
                ? Poiyomi100OpaqueConversion.WriteRequest
                : ConversionRequestForFamily(material.Family);

        private static MaterialEvidenceRequest ConversionRequestForFamily(
            CapturedAlphaMaterialFamily family)
        {
            switch (family)
            {
                case CapturedAlphaMaterialFamily.Poiyomi:
                    return PoiyomiOpaqueConversion.ConversionEvidenceRequest;
                case CapturedAlphaMaterialFamily.LilToonCutout:
                    return LilToonCutoutSourceEligibility.ConversionEvidenceRequest;
                case CapturedAlphaMaterialFamily.LilToonTransparent:
                    return LilToonTransparentSourceEligibility
                        .ConversionEvidenceRequest;
                default:
                    return null;
            }
        }

        private static IReadOnlyList<(string Property, float Value)>
            CanonicalPropertiesForFamily(
            CapturedAlphaMaterialFamily family)
        {
            switch (family)
            {
                case CapturedAlphaMaterialFamily.Poiyomi:
                    return PoiyomiOpaqueConversion.CanonicalOpaqueProperties;
                case CapturedAlphaMaterialFamily.LilToonCutout:
                    return LilToonOpaqueTarget.CanonicalOpaqueProperties;
                case CapturedAlphaMaterialFamily.LilToonTransparent:
                    return LilToonOpaqueTarget.CanonicalOpaqueProperties;
                default:
                    return null;
            }
        }

        /// <summary>
        /// The version-keyed conversion boundary (D3): an approved lilToon
        /// package version passes the source-identity gate the way a
        /// granted name does. Family confinement is structural — only the
        /// lilToon gathers produce the evidence this reads.
        /// </summary>
        private static bool IsApprovedSource(
            LilToonSourceEvidence sourceEvidence)
        {
            return sourceEvidence != null &&
                LilToonSourceAttestation.IsApprovedPackageEvidence(
                    sourceEvidence.HasPackage,
                    sourceEvidence.PackageVersion);
        }

        private static bool IsGrantedShader(
            string shaderName,
            IReadOnlyCollection<string> grantedShaderNames)
        {
            return !string.IsNullOrEmpty(shaderName) &&
                   grantedShaderNames != null &&
                   grantedShaderNames.Contains(shaderName);
        }
    }
}
