using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The row gate and the routing of the 10.0 alpha frontend: which
    /// rows it admits, which requests a 10.0 material captures under,
    /// and which rules its captured record reaches. The 9.3 gate keeps
    /// every 10.0 record off the 9.3 rules (Ruling PF7), and a 9.3
    /// material keeps its 9.3 requests and rules (2026-12-18 Poiyomi
    /// 10.0 alpha review, rows P10-AS-001 and P10-AS-041).
    /// </summary>
    public sealed class Poiyomi100MaterialSemanticsTests : PoiyomiFixtureTestBase
    {
        private Material TenZeroMaterial(bool twoPass = false)
        {
            return Track(new Material(
                Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(twoPass)));
        }

        private static CapturedPoiyomiMaterial CaptureOne(Material material)
        {
            return (CapturedPoiyomiMaterial)UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material })[0];
        }

        [Test]
        public void AllMeasuredReleasesAdmitTheTenZeroAlphaRules()
        {
            var tenZero = PoiyomiSourceAttestation.AdmittedSources()
                .Where(row => row.Generation == PoiyomiShaderGeneration.V100)
                .ToList();
            Assert.That(tenZero, Has.Count.EqualTo(6));
            Assert.That(
                tenZero.Where(row => row.AlphaSeparationAdmitted)
                    .Select(row => row.NormalizedSourceHash),
                Is.EquivalentTo(new[]
                {
                    TenZeroSource.Main29, TenZeroSource.TwoPass29,
                    TenZeroSource.Main32, TenZeroSource.TwoPass32,
                    TenZeroSource.Main33, TenZeroSource.TwoPass33,
                }));
            Assert.That(
                tenZero.All(row => !row.AdmitsNineThreeAlpha), Is.True,
                "no 10.0 row admits the 9.3 alpha rules");
        }

        // --- Falsifier 1: a frontend that routes by name only. -----------
        // The 10.0 main shader shares its name with the 9.3.64 release.
        // The proximity color writes the alpha after the forced value in
        // 10.0 alone, so the 9.3 rules prove this material and the 10.0
        // rules refuse it.
        [TestCase(false)]
        [TestCase(true)]
        public void ATenZeroMaterialReachesTheTenZeroRulesInEveryEntry(
            bool twoPass)
        {
            var material = TenZeroMaterial(twoPass);
            material.SetFloat("_AlphaForceOpaque2", 1f);
            var captured = CaptureOne(material);
            Assert.That(
                UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured),
                Is.True);
            foreach (var analysis in new[]
                     {
                         UnityMaterialSemantics.AnalyzeAlphaMaterial(captured),
                         UnityMaterialSemantics
                             .AnalyzeAlphaMaterialTransferred(captured),
                     })
            {
                Assert.That(analysis.Semantics.Alpha.IsComplete, Is.True);
                Assert.That(
                    analysis.Semantics.Alpha.GetCompleteValue()
                        .GetConstantValue(),
                    Is.EqualTo(1f));
            }

            material.SetFloat("_FXProximityColor", 1f);
            material.SetFloat("_FXProximityColorOverrideAlpha", 1f);
            captured = CaptureOne(material);
            foreach (var analysis in new[]
                     {
                         UnityMaterialSemantics.AnalyzeAlphaMaterial(captured),
                         UnityMaterialSemantics
                             .AnalyzeAlphaMaterialTransferred(captured),
                     })
            {
                Assert.That(analysis.Semantics.Alpha.IsComplete, Is.False);
                Assert.That(
                    analysis.AlphaUnknownReason?.Kind,
                    Is.EqualTo(AlphaUnknownKind.UnsupportedFeature));
                Assert.That(
                    analysis.AlphaUnknownReason.Property,
                    Is.EqualTo("_FXProximityColorOverrideAlpha"));
            }
        }

        // --- Falsifier 2: a 10.0 record on a 9.3 reader (Ruling PF7). ----
        [Test]
        public void TheNineThreeGateStillRefusesEveryTenZeroRecord()
        {
            var captured = CaptureOne(TenZeroMaterial());

            Assert.That(
                PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                    captured.Identity.Source, out _),
                Is.False);
            Assert.That(
                UnityMaterialSemantics.IsPoiyomiOutsideNineThreeRules(captured),
                Is.True,
                "the 9.3 readers keep skipping a 10.0 record");
            Assert.That(
                UnityAlphaMaterialCapture.AnalyzePoiyomi(
                        TenZeroMaterial())
                    .IsSupportedMaterial,
                Is.False);
        }

        [Test]
        public void ABundledNineThreeMaterialKeepsItsRequestsAndRules()
        {
            var material = Track(RealPoiyomiMaterial.Main());

            Assert.That(
                UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                    material, out var family, out var relevance,
                    out var capture),
                Is.True);
            Assert.That(family, Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                relevance,
                Is.SameAs(PoiyomiMaterialSemantics.AlphaEvidenceRequest));
            // The 9.3 keyword gates read the captured keywords, and an
            // uncaptured keyword list refuses them.
            Assert.That(capture.CaptureKeywords, Is.True);
            Assert.That(
                UnityMaterialSemantics.AlphaPredicateRequestFor(
                    material, family),
                Is.SameAs(UnityAlphaMaterialCapture.PoiyomiPredicate(
                    material, false)));

            var captured = CaptureOne(material);
            Assert.That(
                UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured),
                Is.False);
            Assert.That(
                PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                    captured.Identity.Source, out _),
                Is.True);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATenZeroMaterialSelectsTheTenZeroRequests(bool twoPass)
        {
            var material = TenZeroMaterial(twoPass);

            Assert.That(
                UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                    material, out var family, out var relevance,
                    out var capture),
                Is.True);
            Assert.That(
                family,
                Is.EqualTo(twoPass
                    ? CapturedAlphaMaterialFamily.PoiyomiTwoPass
                    : CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                relevance,
                Is.SameAs(twoPass
                    ? Poiyomi100MaterialSemantics.TwoPassAlphaEvidenceRequest
                    : Poiyomi100MaterialSemantics.AlphaEvidenceRequest));
            Assert.That(
                capture,
                Is.SameAs(twoPass
                    ? Poiyomi100MaterialSemantics.TwoPassAlphaEvidenceRequest
                    : Poiyomi100MaterialSemantics.CaptureRequest));
            Assert.That(capture.CaptureKeywords, Is.True);
        }

        // --- Falsifier 3: keyword gates over a capture without keywords. --
        // A capture under a request that gathered no keywords proves no
        // keyword off, so the keyword gates refuse.
        [Test]
        public void ACaptureWithoutKeywordFactsRefusesTheKeywordGates()
        {
            var material = TenZeroMaterial();
            var withKeywords = CaptureEvidence(
                material, Poiyomi100MaterialSemantics.AlphaEvidenceRequest);
            Assert.That(withKeywords.HasKeywords, Is.True);
            Assert.That(
                Poiyomi100MaterialSemantics
                    .InterpretVerifiedAlpha(withKeywords, out _).IsComplete,
                Is.True);

            var withoutKeywords = CaptureEvidence(
                material,
                WithoutKeywords(
                    Poiyomi100MaterialSemantics.AlphaEvidenceRequest));
            Assert.That(withoutKeywords.HasKeywords, Is.False);
            Assert.That(
                Poiyomi100MaterialSemantics
                    .InterpretVerifiedAlpha(withoutKeywords, out var reason)
                    .IsComplete,
                Is.False);
            Assert.That(reason.Property, Is.EqualTo("DISTORT"));
        }

        // --- Falsifier 4 (PF5): a locked 10.0 material. ------------------
        // A material that carries the lock flag on the unlocked shader is
        // no admitted locked original: a locked original reaches alpha
        // only through the swap-in, as an unlocked clone. Even with the
        // 10.0.29 rows admitting locked originals, it must refuse in both
        // gates, whatever its alpha.
        [Test]
        public void ALockedTenZeroMaterialRefusesTheTenZeroGate()
        {
            var material = TenZeroMaterial();
            material.SetFloat("_ShaderOptimizerEnabled", 1f);
            var captured = CaptureOne(material);

            Assert.That(
                Poiyomi100MaterialSemantics.TryVerifyTenZeroAlphaIdentity(
                    captured.Identity.Source, out var diagnostic),
                Is.False);
            Assert.That(
                diagnostic.Code,
                Is.EqualTo(PoiyomiSemanticDiagnosticCode.UnsupportedShader));
            Assert.That(
                UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured),
                Is.False);
            var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(captured);
            Assert.That(analysis.Semantics.Alpha.IsComplete, Is.False);
            Assert.That(
                analysis.AlphaUnknownReason?.Kind,
                Is.EqualTo(AlphaUnknownKind.UnattestedShader));
        }

        // --- Falsifier 5: only the first pass selects the cutoff field. ---
        [TestCase(false)]
        [TestCase(true)]
        public void OnlyAnExactCutoutSelectorOnEitherPassDeclaresCutoff(bool tenZero)
        {
            var material = tenZero
                ? TenZeroMaterial(twoPass: true)
                : Track(RealPoiyomiMaterial.TwoPass());
            Assert.That(material.HasProperty("_ModeTwoPass"), Is.True);
            material.SetFloat("_Mode", float.NaN);
            material.SetFloat("_ModeTwoPass", 1f);
            var secondOnly = CaptureOne(material);
            Assert.That(secondOnly.Family, Is.EqualTo(CapturedAlphaMaterialFamily.PoiyomiTwoPass));
            Assert.That(secondOnly.PredicatesDeclareCutoff, Is.True);

            material.SetFloat("_ModeTwoPass", float.PositiveInfinity);
            Assert.That(CaptureOne(material).PredicatesDeclareCutoff, Is.False);
            Assert.That(secondOnly.PredicatesDeclareCutoff, Is.True, "prior evidence is immutable");

            material.SetFloat("_Mode", 1f);
            Assert.That(CaptureOne(material).PredicatesDeclareCutoff, Is.True);
        }

        // The field lookup of a captured record scopes its textures by the
        // family request (AdmittedMaterialStates), which is the 9.3
        // request for both generations. The scoping holds only while the
        // 10.0 requests declare the same texture entries.
        [Test]
        public void TheTenZeroRequestsDeclareTheNineThreeTextureEntries()
        {
            var pairs = new[]
            {
                (PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                    Poiyomi100MaterialSemantics.AlphaEvidenceRequest),
                (PoiyomiMaterialSemantics.PlainAlphaEvidenceRequest,
                    Poiyomi100MaterialSemantics.PlainAlphaEvidenceRequest),
                (PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest,
                    Poiyomi100MaterialSemantics.TwoPassAlphaEvidenceRequest),
            };
            foreach (var (nineThree, tenZero) in pairs)
            {
                Assert.That(
                    tenZero.TextureProperties.Select(t =>
                        (t.PropertyName, t.Evidence, t.CutoffScalarProperty)),
                    Is.EqualTo(nineThree.TextureProperties.Select(t =>
                        (t.PropertyName, t.Evidence, t.CutoffScalarProperty))));
            }
        }

        private static CapturedMaterialEvidence CaptureEvidence(
            Material material, MaterialEvidenceRequest request)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material, request,
                    UnityAlphaMaterialCapture.Poiyomi100Predicate(
                        material, false)),
            })[0];
        }

        private static MaterialEvidenceRequest WithoutKeywords(
            MaterialEvidenceRequest request)
        {
            return new MaterialEvidenceRequest(
                request.ShaderName,
                request.ActiveColorSpace,
                request.PresenceProperties,
                request.ScalarProperties,
                request.ColorProperties,
                request.VectorProperties,
                request.TextureProperties,
                captureKeywords: false);
        }
    }
}
