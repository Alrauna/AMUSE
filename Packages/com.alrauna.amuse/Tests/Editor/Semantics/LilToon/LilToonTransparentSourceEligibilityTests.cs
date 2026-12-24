using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using Alrauna.Amuse.Tests.Editor.Shared;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    /// <summary>
    /// The transparent source-eligibility gates (design §9). Gates 1-11 are
    /// the merged cutout rules unchanged; gates 12-15 are family-specific and
    /// each row below names the incorrect implementation it falsifies.
    /// <para>
    /// Eligible stand-ins are materials of the transparent stand-in shader,
    /// whose fresh defaults are the positive baseline: queue 2460,
    /// RenderType TransparentCutout, _Cutoff 0.5, _AlphaBoostFA 10,
    /// _SubpassCutoff 0.5, _DistanceFade.z 0, _DstBlend 10.
    /// </para>
    /// </summary>
    // Kept stand-in reason: evidence-level absence and schema-lacking
    // sources are inputs no vendor produces. The moved rows run on the
    // installed shader.
    public sealed class LilToonTransparentSourceEligibilityTests
        : LilToonFixtureTestBase
    {
        /// <summary>
        /// The 22 scalars this module reads off the source: the 18 recipe
        /// names plus _lilToonVersion, _Cutoff, _AlphaBoostFA, and
        /// _SubpassCutoff. Stated literally. A test that read production
        /// would let an incorrect schema test itself.
        /// </summary>
        private static readonly string[] ExpectedEligibilityScalars =
        {
            "_SrcBlend", "_DstBlend", "_AlphaToMask", "_ZWrite", "_ZTest",
            "_OffsetFactor", "_OffsetUnits", "_ColorMask",
            "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp", "_BlendOpAlpha",
            "_SrcBlendFA", "_DstBlendFA", "_SrcBlendAlphaFA",
            "_DstBlendAlphaFA", "_BlendOpFA", "_BlendOpAlphaFA",
            "_lilToonVersion", "_Cutoff", "_AlphaBoostFA", "_SubpassCutoff",
        };

        private static CapturedMaterialEvidence Capture(Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material,
                    LilToonTransparentSourceEligibility
                        .ConversionEvidenceRequest),
            })[0];
        }

        private static LilToonOpaqueConversionEligibility EvaluateFor(
            Material material)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return LilToonTransparentSourceEligibility
                .EvaluateVerifiedEligibility(
                    Capture(material), queue, renderType);
        }

        private static LilToonOpaqueConversionEligibility EvaluateWithPolicy(
            Material material,
            string property,
            float value,
            bool allowDepthTestChange)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return LilToonTransparentSourceEligibility
                .EvaluateVerifiedEligibility(
                    Capture(material).WithScalar(property, value),
                    queue,
                    renderType,
                    allowDepthTestChange);
        }

        private static void AssertRefusal(
            LilToonOpaqueConversionEligibility result,
            LilToonOpaqueConversionRefusal expected)
        {
            Assert.That(
                result.Outcome,
                Is.EqualTo(LilToonOpaqueConversionOutcome.Refused));
            Assert.That(result.Refusal, Is.EqualTo(expected));
        }

        private static void AssertConvertible(
            LilToonOpaqueConversionEligibility result)
        {
            Assert.That(
                result.Outcome,
                Is.EqualTo(LilToonOpaqueConversionOutcome.Convertible),
                "refusal was " + result.Refusal);
        }

        [Test]
        public void SourceEvidenceRequest_IsExactlyTheFiveSourceProperties()
        {
            var request =
                LilToonTransparentSourceEligibility.SourceEvidenceRequest;

            CollectionAssert.AreEquivalent(
                new[] { "_lilToonVersion", "_Cutoff", "_AlphaBoostFA", "_SubpassCutoff" },
                request.ScalarProperties);
            CollectionAssert.AreEquivalent(
                new[] { "_Cutoff", "_AlphaBoostFA", "_SubpassCutoff" },
                request.PresenceProperties);
            CollectionAssert.AreEqual(
                new[] { "_DistanceFade" }, request.VectorProperties);
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
        }

        [Test]
        public void ConversionEvidenceRequest_IncludesShaderFormatVersionProperty()
        {
            var request = LilToonTransparentSourceEligibility.ConversionEvidenceRequest;
            Assert.That(
                request.ScalarProperties.Contains(LilToonSourceAttestation.ShaderFormatVersionProperty),
                Is.True,
                "Conversion request must retain _lilToonVersion for source attestation.");
        }

        [Test]
        public void EligibilitySchema_IsTheRecipePlusTheFourSourceScalars()
        {
            CollectionAssert.AreEquivalent(
                ExpectedEligibilityScalars,
                LilToonTransparentSourceEligibility
                    .EligibilitySchemaProperties);
        }

        [Test]
        public void SupportedQueueAndRenderType_AreTheTransparentDefaults()
        {
            Assert.That(
                LilToonTransparentSourceEligibility
                    .SupportedTransparentRenderQueue,
                Is.EqualTo(2460));
            Assert.That(
                LilToonTransparentSourceEligibility
                    .SupportedTransparentRenderType,
                Is.EqualTo("TransparentCutout"));
        }

        [Test]
        public void MaxProvableCutoff_IsOne_NotTheCutoutTwiceMargin()
        {
            // Copy detector: 0.9999 here would silently refuse every
            // material authored at exactly 1.
            Assert.That(
                LilToonTransparentSourceEligibility.MaxProvableCutoff,
                Is.EqualTo(1f));
        }

        /// <summary>
        /// Replaces FreshTransparentStandIn_IsConvertible (stage 3, V11).
        /// The same fresh-defaults admission over a material on the
        /// GUID-loaded installed transparent shader, so the gates answer
        /// on the vendor defaults themselves.
        /// </summary>
        [Test]
        public void FreshTransparentStandIn_IsConvertibleWithRealLilToon()
        {
            var material = Track(new Material(
                LoadInstalledTransparentShader()));
            AssertConvertible(EvaluateFor(material));
        }

        // --- gates 3-11: the merged cutout rules, unchanged (row 17) ------

        [Test]
        public void CustomRenderQueue_RefusesUnsupportedRenderQueue()
        {
            var material = RealTransparentSource();
            material.renderQueue = 2475;

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedRenderQueue);
        }

        [Test]
        public void TransparentBucketQueueOffsets_AreConvertible()
        {
            // 3005 and 3010 are the authored dress values that motivated
            // the bucket admission.
            foreach (var queue in new[] { 3000, 3005, 3010, 3099 })
            {
                var material = RealTransparentSource();
                material.renderQueue = queue;
                var result = EvaluateFor(material);
                Assert.That(
                    result.Outcome,
                    Is.EqualTo(LilToonOpaqueConversionOutcome.Convertible),
                    "queue " + queue + " refusal was " + result.Refusal);
            }
        }

        [Test]
        public void QueuesOutsideTheTransparentBucket_StillRefuse()
        {
            // --- Guard: plausible later widening past the bucket edge
            // must keep refusing. ---
            foreach (var queue in new[] { 2461, 2999, 3100, 3999 })
            {
                var material = RealTransparentSource();
                material.renderQueue = queue;
                AssertRefusal(
                    EvaluateFor(material),
                    LilToonOpaqueConversionRefusal.UnsupportedRenderQueue);
            }
        }

        [Test]
        public void CustomRenderType_RefusesUnsupportedRenderType()
        {
            var material = RealTransparentSource();
            material.SetOverrideTag("RenderType", "Transparent");

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedRenderType);
        }

        [TestCase("_ZTest", 8f,
            LilToonOpaqueConversionRefusal.UnsupportedDepthComparison)]
        [TestCase("_ZWrite", 0f,
            LilToonOpaqueConversionRefusal.UnsupportedDepthWrite)]
        [TestCase("_ColorMask", 7f,
            LilToonOpaqueConversionRefusal.UnsupportedColorMask)]
        [TestCase("_OffsetFactor", -1f,
            LilToonOpaqueConversionRefusal.UnsupportedDepthOffset)]
        [TestCase("_OffsetUnits", -1f,
            LilToonOpaqueConversionRefusal.UnsupportedDepthOffset)]
        [TestCase("_BlendOp", 2f,
            LilToonOpaqueConversionRefusal.UnsupportedBlendEquation)]
        [TestCase("_DstBlend", 5f,
            LilToonOpaqueConversionRefusal.UnsupportedBlendEquation)]
        [TestCase("_BlendOpAlpha", 2f,
            LilToonOpaqueConversionRefusal.UnsupportedAlphaBlendEquation)]
        [TestCase("_BlendOpFA", 0f,
            LilToonOpaqueConversionRefusal
                .UnsupportedForwardAddBlendEquation)]
        [TestCase("_DstBlendFA", 0f,
            LilToonOpaqueConversionRefusal
                .UnsupportedForwardAddBlendEquation)]
        public void AuthoredRenderState_RefusesWithTheExactlyNamedRefusal(
            string property,
            float value,
            object expected)
        {
            var material = RealTransparentSource();
            material.SetFloat(property, value);

            // Falsifies: silently normalizing authored render state the
            // alpha proof does not preserve. _BlendOpFA = Add in particular
            // would double-composite ForwardAdd against the base pass.
            AssertRefusal(
                EvaluateFor(material),
                (LilToonOpaqueConversionRefusal)expected);
        }

        [Test]
        public void DepthTestLessWithPolicyConvertsAndFlagsDivergence()
        {
            var eligibility = EvaluateWithPolicy(
                RealTransparentSource(), "_ZTest", 2f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.True);
        }

        [Test]
        public void DepthTestLessWithoutPolicyStillRefuses()
        {
            var eligibility = EvaluateWithPolicy(
                RealTransparentSource(), "_ZTest", 2f, false);
            AssertRefusal(
                eligibility,
                LilToonOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestGreaterWithPolicyStillRefuses()
        {
            var eligibility = EvaluateWithPolicy(
                RealTransparentSource(), "_ZTest", 5f, true);
            AssertRefusal(
                eligibility,
                LilToonOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestLEqualWithPolicyCarriesNoDivergence()
        {
            var eligibility = EvaluateWithPolicy(
                RealTransparentSource(), "_ZTest", 4f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        [Test]
        public void TransparentDstBlendDefault_IsAdmittedByGateNine()
        {
            var material = RealTransparentSource();

            // OneMinusSrcAlpha evaluates to 0 at alpha 1, so the canonical
            // transparent default is already admitted; the recipe's 10 -> 0
            // write is an identity there (T1 §7).
            Assert.That(material.GetFloat("_DstBlend"), Is.EqualTo(10f));
            AssertConvertible(EvaluateFor(material));
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void NonFiniteScalar_RefusesConversionPropertyNotFinite(
            float value)
        {
            var material = RealTransparentSource();
            material.SetFloat("_ZTest", value);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        [Test]
        public void MaterialMissingTheRecipe_RefusesConversionPropertyAbsent()
        {
            // The plain semantic stand-in declares no render state at all.
            AssertRefusal(
                EvaluateFor(NewFixtureMaterial()),
                LilToonOpaqueConversionRefusal.ConversionPropertyAbsent);
        }

        // --- gate 12: the transparent cutoff bound (row 4) ----------------

        [TestCase(0.5f)]
        [TestCase(0.9999f)]
        [TestCase(1.0f)]
        public void CutoffAtOrBelowOne_IsConvertible(float cutoff)
        {
            var material = RealTransparentSource();
            material.SetFloat("_Cutoff", cutoff);

            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void CutoffAboveOne_RefusesClipThresholdDiscardsOpaqueAlpha()
        {
            var material = RealTransparentSource();
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal
                    .ClipThresholdDiscardsOpaqueAlpha);
        }

        // --- gate 13: ForwardAdd premultiply (row 11) ---------------------

        [TestCase(1f)]
        [TestCase(10f)]
        public void AlphaBoostFaAtOrAboveOne_IsConvertible(float boost)
        {
            var material = RealTransparentSource();
            material.SetFloat("_AlphaBoostFA", boost);

            AssertConvertible(EvaluateFor(material));
        }

        [TestCase(0.5f)]
        [TestCase(0f)]
        public void AlphaBoostFaBelowOne_RefusesTheNamedForwardAddRefusal(
            float boost)
        {
            var material = RealTransparentSource();
            material.SetFloat("_AlphaBoostFA", boost);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal
                    .UnsupportedForwardAddAlphaBoost);
        }

        // --- gate 14: distance fade (row 8) -------------------------------

        [Test]
        public void DistanceFadeEnabled_RefusesUnsupportedDistanceFade()
        {
            var material = RealTransparentSource();
            material.SetVector(
                "_DistanceFade", new Vector4(0.1f, 0.01f, 0.5f, 0f));

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedDistanceFade);
        }

        [Test]
        public void DistanceFadeNonFinite_RefusesConversionPropertyNotFinite()
        {
            var material = RealTransparentSource();
            material.SetVector(
                "_DistanceFade",
                new Vector4(0.1f, 0.01f, 0f, float.NaN));

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        // --- gate 15: the subpass shadow clip (row 5) ---------------------

        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(1.0f)]
        public void SubpassCutoffAtOrBelowOne_IsConvertible(float value)
        {
            var material = RealTransparentSource();
            material.SetFloat("_SubpassCutoff", value);

            // 0.5 is the shipped default: a bound tighter than the measured
            // slice-15 result loses the whole default population.
            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void SubpassCutoffJustAboveOne_RefusesUnsupportedSubpassCutoff()
        {
            var material = RealTransparentSource();
            var subpassCutoff = FloatUlp.NextFloatAbove(1f);

            // Degradation guard: the row depends on the step being exactly
            // one ulp, so a future runtime change must not silently turn
            // this falsifier into a no-op.
            Assert.That(subpassCutoff, Is.GreaterThan(1f));

            material.SetFloat("_SubpassCutoff", subpassCutoff);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedSubpassCutoff);
        }

        [Test]
        public void NonFiniteSubpassCutoff_RefusesBeforeTheNamedGate()
        {
            var material = RealTransparentSource();
            material.SetFloat("_SubpassCutoff", float.NaN);

            // Gate order is load-bearing: a NaN must not dress itself up as
            // a plausible named refusal.
            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        // --- deliberately ungated ------------------------------------------

        [TestCase("_AlphaToMask", 1f)]
        [TestCase("_SrcBlendAlphaFA", 1f)]
        [TestCase("_DstBlendAlphaFA", 0f)]
        [TestCase("_UseDither", 1f)]
        public void DeliberatelyUngatedProperty_StaysConvertible(
            string property,
            float value)
        {
            var material = RealTransparentSource();
            material.SetFloat(property, value);

            // Each is proven inert at a = 1 (T1 §4.4, §5.6, §6). A gate here
            // would be a free false negative.
            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void CutoutEligibility_IsUnchangedByTheTransparentFamily()
        {
            var cutout = Track(RealLilToonMaterial.Cutout());
            cutout.SetFloat("_Cutoff", 1f);

            EffectiveRenderState.ReadEffectiveRenderState(
                cutout, out var queue, out var renderType);
            var evidence = UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    cutout,
                    LilToonCutoutSourceEligibility
                        .ConversionEvidenceRequest),
            })[0];

            // Falsifies: a parameterized gate list leaking the transparent
            // <= 1 bound into cutout, whose bound stays 0.9999.
            AssertRefusal(
                LilToonCutoutSourceEligibility.EvaluateVerifiedEligibility(
                    evidence, queue, renderType),
                LilToonOpaqueConversionRefusal
                    .ClipThresholdDiscardsOpaqueAlpha);
        }

        /// <summary>
        /// The conversion-eligible source on the installed transparent
        /// shader, loaded by the production GUID pin. The fresh vendor
        /// defaults are the positive baseline. The fixture scope destroys
        /// the material.
        /// </summary>
        private Material RealTransparentSource()
        {
            return Track(RealLilToonMaterial.Transparent());
        }

        /// <summary>
        /// Loads the installed lilToon transparent shader by its
        /// production GUID pin. The GUID load is the only reliable
        /// resolve, because a name lookup can answer with a stand-in or
        /// a foreign shader that shares the vendor name.
        /// </summary>
        private static Shader LoadInstalledTransparentShader()
        {
            var path = UnityEditor.AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.TransparentShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed lilToon transparent " +
                "shader must resolve by its pinned GUID");
            var shader = UnityEditor.AssetDatabase
                .LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon transparent " +
                "shader must load");
            return shader;
        }
    }
}
