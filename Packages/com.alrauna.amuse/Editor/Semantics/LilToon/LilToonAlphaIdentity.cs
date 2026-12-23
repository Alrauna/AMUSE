using System;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    internal enum LilToonAlphaVariant
    {
        UnresolvedMulti,
        Opaque,
        Cutout,
        Transparent,
    }

    internal readonly struct LilToonAlphaIdentity
    {
        internal LilToonAlphaVariant Variant { get; }
        internal LilToonSourceEvidence Source { get; }

        /// <summary>
        /// Null for regular shaders. An admitted Multi record selects a
        /// regular alpha variant. A refusal keeps the variant at
        /// <see cref="LilToonAlphaVariant.UnresolvedMulti"/>.
        /// </summary>
        internal LilToonMultiResolutionRecord MultiResolution { get; }

        internal LilToonAlphaIdentity(
            LilToonAlphaVariant variant,
            LilToonSourceEvidence source,
            LilToonMultiResolutionRecord multiResolution = null)
        {
            if (variant == LilToonAlphaVariant.UnresolvedMulti)
            {
                if (multiResolution == null || multiResolution.IsResolved)
                {
                    throw new ArgumentException(
                        "A Multi family capture carries its refusal record.",
                        nameof(multiResolution));
                }
            }
            else if (variant != LilToonAlphaVariant.Opaque &&
                variant != LilToonAlphaVariant.Cutout &&
                variant != LilToonAlphaVariant.Transparent)
            {
                throw new ArgumentOutOfRangeException(nameof(variant));
            }
            else if (multiResolution != null && !multiResolution.IsResolved)
            {
                throw new ArgumentException(
                    "A Multi refusal rides only a Multi family capture.",
                    nameof(multiResolution));
            }

            Variant = variant;
            Source = source;
            MultiResolution = multiResolution;
        }

        internal bool VersionIsApproved()
        {
            return Variant == LilToonAlphaVariant.UnresolvedMulti
                ? MultiResolution.CapturedHasPackage &&
                  LilToonSourceAttestation.IsApprovedPackageVersion(
                      MultiResolution.CapturedPackageVersion)
                : Source != null &&
                  LilToonSourceAttestation.IsApprovedPackageEvidence(
                      Source.HasPackage, Source.PackageVersion);
        }

        internal bool IsApprovedIdentityFailure()
        {
            return VersionIsApproved() &&
                (Variant != LilToonAlphaVariant.UnresolvedMulti ||
                 MultiResolution.Refusal == LilToonMultiResolutionRefusal.AttestationFailed);
        }

        internal bool IsAttested()
        {
            return MultiResolution != null
                ? MultiResolution.IsResolved
                : Source != null && VerifyRegularIdentity();
        }

        private bool VerifyRegularIdentity()
        {
            switch (Variant)
            {
                case LilToonAlphaVariant.Opaque:
                    return LilToonSourceAttestation.TryVerifyLilToonIdentity(
                        Source, out _);
                case LilToonAlphaVariant.Cutout:
                    return LilToonSourceAttestation.TryVerifyLilToonCutoutIdentity(
                        Source, out _);
                case LilToonAlphaVariant.Transparent:
                    return LilToonSourceAttestation
                        .TryVerifyLilToonTransparentIdentity(Source, out _);
                default:
                    return false;
            }
        }

        internal CapturedAlphaSemantics Analyze(
            CapturedMaterialEvidence evidence,
            string shaderName,
            bool verifyIdentity)
        {
            if (MultiResolution != null && !MultiResolution.IsResolved)
            {
                return new CapturedAlphaSemantics(
                    MaterialSemantics.AllUnknown(),
                    AlphaUnknownReason.UnsupportedMultiState(
                        LilToonMultiResolution.RefusalFeatureWords(MultiResolution.Refusal)));
            }

            // The resolver already verified the Multi container, not the
            // regular shader whose alpha rules its mode selected.
            if (Source == null ||
                (MultiResolution == null && verifyIdentity && !VerifyRegularIdentity()))
            {
                return new CapturedAlphaSemantics(
                    MaterialSemantics.AllUnknown(),
                    AlphaUnknownReason.UnattestedShader(shaderName));
            }

            SemanticOutput<ScalarSemanticValue> alpha;
            AlphaUnknownReason unknownReason;
            switch (Variant)
            {
                case LilToonAlphaVariant.Opaque:
                    alpha = LilToonMaterialSemantics.InterpretVerifiedAlpha(
                        evidence, out unknownReason);
                    break;
                case LilToonAlphaVariant.Cutout:
                    alpha = LilToonCutoutMaterialSemantics
                        .InterpretVerifiedCutoutAlpha(evidence, out unknownReason);
                    break;
                case LilToonAlphaVariant.Transparent:
                    alpha = LilToonTransparentMaterialSemantics
                        .InterpretVerifiedTransparentAlpha(evidence, out unknownReason);
                    break;
                default:
                    return new CapturedAlphaSemantics(
                        MaterialSemantics.AllUnknown(),
                        AlphaUnknownReason.UnsupportedShader(shaderName));
            }

            return new CapturedAlphaSemantics(
                new MaterialSemantics(alpha), unknownReason);
        }
    }
}
