using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The multipass rule (scope decision V2): a triangle moves only if every
    /// pass that draws it is proven opaque on that triangle. The Two Pass
    /// shader's second Base pass reuses the first pass's alpha chain under the
    /// 2-family preset, so the rule lands as a blend-pair gate over both
    /// passes: with alpha proven 1 on the whole domain, the replace, standard
    /// alpha, and premultiply pairs render the source unchanged, while the
    /// additive and multiplicative pairs add to or scale what is behind and
    /// are never visually opaque. The pass blend rows pin that gate through
    /// the real capture-and-interpret path on the installed bundled Two Pass
    /// shader. The two identity pin rows stay exact-control: they compare
    /// hand-measured digest and constants against the attestation data.
    /// </summary>
    public sealed class PoiyomiMultipassRuleTests : PoiyomiFixtureTestBase
    {
        /// <summary>
        /// A fresh material on the installed bundled Two Pass shader
        /// loaded by its pinned GUID. The shader declares the second pass
        /// blend pair, so the gate rows exercise the real second-pass
        /// gate. The caller owns destruction through Track.
        /// </summary>
        private Material RealTwoPassMaterial()
        {
            return Track(RealPoiyomiMaterial.TwoPass());
        }

        private SemanticOutput<ScalarSemanticValue> Interpret(
            Material material)
        {
            var inputs = new[]
            {
                new MaterialEvidenceCaptureInput(
                    material,
                    PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                    UnityAlphaMaterialCapture.PoiyomiPredicate(
                        material, false)),
            };
            var evidence = UnityMaterialEvidenceCapture.Capture(inputs);
            return PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                evidence[0], out _);
        }

        /// <summary>
        /// The primary pass's own blend pair is part of the opacity claim.
        /// An additive pair with alpha proven 1 still adds the source to
        /// what is behind, so the claim must refuse instead of completing.
        /// Falsifies claiming opacity from the alpha value alone.
        /// </summary>
        [Test]
        public void AdditivePrimaryBlendRefusesCompleteAlpha()
        {
            var material = RealTwoPassMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_SrcBlend", 1f);
            material.SetFloat("_DstBlend", 1f);

            Assert.That(
                Interpret(material).IsComplete,
                Is.False,
                "an additive primary blend is never visually opaque");
        }

        /// <summary>
        /// The second pass's blend pair gates exactly like the primary one:
        /// every pass that draws the triangle must be proven. Falsifies a
        /// first-pass-only proof on a material carrying the Two Pass preset
        /// family.
        /// </summary>
        [Test]
        public void AdditiveSecondPassRefusesCompleteAlpha()
        {
            var material = RealTwoPassMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_SrcBlend2", 1f);
            material.SetFloat("_DstBlend2", 1f);

            Assert.That(
                Interpret(material).IsComplete,
                Is.False,
                "an additive second pass is never visually opaque");
        }

        /// <summary>
        /// The second family's own alpha pair governs its pass. A divergent
        /// pair must refuse the claim even when the first family's pair is
        /// canonical. Falsifies a proof that rests on the wrong family's
        /// properties.
        /// </summary>
        [Test]
        public void DivergentSecondFamilyAlphaPair_RefusesCompleteAlpha()
        {
            var material = RealTwoPassMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_SrcBlend2", 5f);
            material.SetFloat("_DstBlend2", 10f);
            material.SetFloat("_SrcBlendAlpha2", 0f);
            material.SetFloat("_DstBlendAlpha2", 10f);

            var alpha = Interpret(material);

            Assert.That(alpha.IsComplete, Is.False);
        }

        /// <summary>
        /// The standard alpha pair is provable at alpha 1 on both passes:
        /// SrcAlpha 1 contributes the source and OneMinusSrcAlpha 0 drops
        /// what is behind. The gates must not over-refuse preset-driven
        /// materials.
        /// </summary>
        [Test]
        public void StandardAlphaPairsOnBothPassesStayComplete()
        {
            var material = RealTwoPassMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_SrcBlend", 5f);
            material.SetFloat("_DstBlend", 10f);
            material.SetFloat("_SrcBlend2", 5f);
            material.SetFloat("_DstBlend2", 10f);
            material.SetFloat("_SrcBlendAlpha2", 1f);
            material.SetFloat("_DstBlendAlpha2", 10f);

            var alpha = Interpret(material);
            Assert.That(alpha.IsComplete, Is.True);
            Assert.That(
                alpha.GetCompleteValue().GetConstantValue(), Is.EqualTo(1f));
        }

        /// <summary>
        /// The Two Pass shader is an admitted identity in its own right:
        /// its name, GUID, and measured normalized source hash match one
        /// admitted row, exactly like the plain Toon shader. Falsifies
        /// refusing the variant on its name after S10 pinned it.
        /// </summary>
        [Test]
        public void TwoPassIdentityVerifiesAgainstItsOwnPins()
        {
            // The digest comes from the 9.3.64 Two Pass row.
            var twoPassDigest = PoiyomiSourceAttestation
                .AdmittedSources()[1].NormalizedSourceHash;

            var evidence = new PoiyomiSourceEvidence(
                ".poiyomi/Poiyomi Toon Two Pass",
                false,
                true,
                "eda2412ac7ab2db45a47a521f6d7d8a6",
                twoPassDigest,
                true);

            Assert.That(
                PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                    evidence, out var diagnostic),
                Is.True);
            Assert.That(diagnostic, Is.Null);
        }

        /// <summary>
        /// The pins themselves are measured data: the Two Pass name and
        /// GUID constants must equal the official v9.3.64 values so a
        /// silent repin is impossible. The row-set pin test owns every
        /// digest.
        /// </summary>
        [Test]
        public void TwoPassPins_AreTheMeasuredValues()
        {
            Assert.That(
                PoiyomiMaterialSemantics.PoiyomiTwoPassShaderName,
                Is.EqualTo(".poiyomi/Poiyomi Toon Two Pass"));
            Assert.That(
                PoiyomiMaterialSemantics.TwoPassCanonicalShaderGuid,
                Is.EqualTo("eda2412ac7ab2db45a47a521f6d7d8a6"));
        }
    }
}
