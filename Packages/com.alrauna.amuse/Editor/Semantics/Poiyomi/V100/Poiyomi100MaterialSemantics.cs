using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The alpha frontend of the Poiyomi Toon 10.0 rows. It has the
    /// public shape of <see cref="PoiyomiMaterialSemantics"/>, so a call
    /// site chooses the frontend by the row generation. The rules live
    /// in <see cref="Poiyomi100AlphaInterpreter"/> (2026-12-18 Poiyomi
    /// 10.0 alpha review, docs/decisions.md "Attestation").
    /// </summary>
    internal static class Poiyomi100MaterialSemantics
    {
        internal static MaterialEvidenceRequest AlphaEvidenceRequest =>
            Poiyomi100AlphaInterpreter.AlphaEvidenceRequest;

        internal static MaterialEvidenceRequest PlainAlphaEvidenceRequest =>
            Poiyomi100AlphaInterpreter.PlainAlphaEvidenceRequest;

        internal static MaterialEvidenceRequest TwoPassAlphaEvidenceRequest =>
            Poiyomi100AlphaInterpreter.TwoPassAlphaEvidenceRequest;

        internal static MaterialEvidenceRequest PlainTwoPassAlphaEvidenceRequest =>
            Poiyomi100AlphaInterpreter.PlainTwoPassAlphaEvidenceRequest;

        /// <summary>
        /// The closed capture schema of the main 10.0 shader: the alpha
        /// request plus the 10.0 conversion request, so one capture serves
        /// both readers. The Two Pass schema is its alpha request alone,
        /// because no conversion admits that family.
        /// </summary>
        internal static MaterialEvidenceRequest CaptureRequest { get; } =
            MaterialEvidenceRequest.Combine(
                Poiyomi100AlphaInterpreter.AlphaEvidenceRequest,
                Poiyomi100OpaqueConversion.ConversionEvidenceRequest);

        /// <summary>
        /// Whether a shader asset carries a GUID of the 10.0 files. The
        /// 10.0 main shader shares its name with the 9.3.64 release row,
        /// so the name cannot choose the request. The GUID chooses the
        /// request only: the source hash still decides admission at
        /// capture, and a 9.3 GUID keeps the 9.3 requests unchanged.
        /// </summary>
        internal static bool UsesTenZeroRequests(string guid)
        {
            if (guid == null)
            {
                return false;
            }

            guid = guid.ToLowerInvariant();
            return string.Equals(
                    guid,
                    PoiyomiSourceAttestation.TenZeroMainShaderGuid,
                    StringComparison.Ordinal) ||
                string.Equals(
                    guid,
                    PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid,
                    StringComparison.Ordinal);
        }

        /// <summary>
        /// The identity gate of the 10.0 alpha frontend: the source
        /// matches a measured row with the required schema, the row is a
        /// 10.0 row, and its alpha review admitted it. The 9.3 gate
        /// <see cref="PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity"/>
        /// refuses every 10.0 row, so no material passes both.
        /// </summary>
        internal static bool TryVerifyTenZeroAlphaIdentity(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            if (!PoiyomiSourceAttestation.TryVerifyPoiyomiSource(
                    evidence, out var row, out diagnostic))
            {
                return false;
            }

            if (row.Generation != PoiyomiShaderGeneration.V100 ||
                !row.AlphaSeparationAdmitted)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.UnsupportedShader,
                    "shader generation: the matched row is not admitted " +
                    "for the 10.0 alpha rules");
                return false;
            }

            return true;
        }

        /// <summary>
        /// Whether the material runs the cutout preset on either family:
        /// <c>_Mode</c> for the first pass (:38792) and <c>_ModeTwoPass</c>
        /// for the second (Two Pass :84468). A missing or non-finite
        /// selector answers false, which keeps the plain-clip rules.
        /// </summary>
        internal static bool IsCutoutPreset(float? mode) => mode == 1f;

        internal static MaterialEvidenceRequest AlphaPredicateRequestFor(
            bool cutout,
            bool secondAlphaFamily)
        {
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
            out AlphaUnknownReason unknownReason) =>
            Poiyomi100AlphaInterpreter.InterpretVerifiedAlpha(
                evidence, out unknownReason);

        internal static SemanticOutput<ScalarSemanticValue> InterpretVerifiedTwoPassAlpha(
            CapturedMaterialEvidence evidence,
            out AlphaUnknownReason unknownReason) =>
            Poiyomi100AlphaInterpreter.InterpretVerifiedTwoPassAlpha(
                evidence, out unknownReason);

        internal static string FeatureLabelFor(string property) =>
            Poiyomi100AlphaInterpreter.FeatureLabelFor(property);

        internal static PoiyomiSemanticResult InterpretVerifiedMaterial(
            CapturedMaterialEvidence captured,
            ColorSpace activeColorSpace,
            bool secondAlphaFamily)
        {
            _ = activeColorSpace;
            var diagnostics = new List<PoiyomiSemanticDiagnostic>();
            var alpha = Poiyomi100AlphaInterpreter.InterpretAlpha(
                captured, secondAlphaFamily, diagnostics);
            return new PoiyomiSemanticResult(
                true, new MaterialSemantics(alpha), diagnostics);
        }
    }
}
