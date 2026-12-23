using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal readonly struct PoiyomiAlphaIdentity
    {
        internal readonly PoiyomiSourceEvidence Source;
        internal bool IsTwoPass { get; }

        internal PoiyomiAlphaIdentity(in PoiyomiSourceEvidence source, bool isTwoPass)
        {
            Source = source;
            IsTwoPass = isTwoPass;
        }

        internal bool IsAttested()
        {
            // Keep measured but unadmitted rows so analysis can report the row refusal.
            return PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(Source, out _) ||
                IsTenZero() || OutsideNineThree();
        }

        internal bool IsTenZero()
        {
            return Poiyomi100MaterialSemantics.TryVerifyTenZeroAlphaIdentity(
                Source, out _);
        }

        internal bool OutsideNineThree()
        {
            return PoiyomiSourceAttestation.IsRowNotAdmittedForAlpha(Source);
        }

        internal CapturedAlphaSemantics Analyze(
            CapturedMaterialEvidence evidence,
            string shaderName,
            bool verifyIdentity)
        {
            SemanticOutput<ScalarSemanticValue> alpha;
            AlphaUnknownReason unknownReason;

            // Admitted 10.0 rows are also outside 9.3. Select them first,
            // even on transfer, which skips only the 9.3 identity check.
            if (IsTenZero())
            {
                alpha = IsTwoPass
                    ? Poiyomi100MaterialSemantics.InterpretVerifiedTwoPassAlpha(
                        evidence, out unknownReason)
                    : Poiyomi100MaterialSemantics.InterpretVerifiedAlpha(
                        evidence, out unknownReason);
            }
            else
            {
                if (OutsideNineThree())
                {
                    return new CapturedAlphaSemantics(
                        MaterialSemantics.AllUnknown(),
                        AlphaUnknownReason.RowNotAdmittedForAlpha(shaderName));
                }

                if (verifyIdentity &&
                    !PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(Source, out _))
                {
                    return new CapturedAlphaSemantics(
                        MaterialSemantics.AllUnknown(),
                        AlphaUnknownReason.UnattestedShader(shaderName));
                }

                alpha = IsTwoPass
                    ? PoiyomiMaterialSemantics.InterpretVerifiedTwoPassAlpha(
                        evidence, out unknownReason)
                    : PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                        evidence, out unknownReason);
            }

            return new CapturedAlphaSemantics(
                new MaterialSemantics(alpha), unknownReason);
        }
    }
}
