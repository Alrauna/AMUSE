using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    /// <summary>
    /// Tests for the cutout source-eligibility module: its bound, its
    /// evidence request, and the gates that authorize the canonical clone.
    /// <para>
    /// The expected eligibility schema is stated literally here and never
    /// derived from the production constants. A test that read its
    /// expectation from the production schema would let a wrong split test
    /// itself.
    /// </para>
    /// <para>
    /// The eligibility gate rows run on the installed cutout shader through
    /// <c>ConversionEligibleRealSource</c>, loaded by the production GUID
    /// pin. The kept stand-ins are the two rows whose point is a missing
    /// schema or a missing evidence vector: the schema-lacking cutout
    /// stand-in plays itself in the <c>ConversionPropertyAbsent</c> row,
    /// and the schema-complete opaque stand-in lacks
    /// <c>_DistanceFade</c>, so its capture carries the vector-absent
    /// state.
    /// </para>
    /// </summary>
    // Kept stand-in reason: evidence-level absence and schema-lacking
    // sources are inputs no vendor produces. The gate rows run on the
    // installed shader.
    public sealed class LilToonCutoutSourceEligibilityTests : LilToonFixtureTestBase
    {
        /// <summary>
        /// The 20 properties conversion reads: the 18 canonical recipe
        /// properties plus the eligibility scalars _lilToonVersion and
        /// _Cutoff. The recipe never writes them.
        /// </summary>
        private static readonly string[] ExpectedConversionSchema =
        {
            "_SrcBlend", "_DstBlend", "_AlphaToMask", "_ZWrite", "_ZTest",
            "_OffsetFactor", "_OffsetUnits", "_ColorMask",
            "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp", "_BlendOpAlpha",
            "_SrcBlendFA", "_DstBlendFA", "_SrcBlendAlphaFA", "_DstBlendAlphaFA",
            "_BlendOpFA", "_BlendOpAlphaFA",
            "_lilToonVersion", "_Cutoff",
        };

        private static readonly string[] ExpectedConversionPresenceSchema =
        {
            "_SrcBlend", "_DstBlend", "_AlphaToMask", "_ZWrite", "_ZTest",
            "_OffsetFactor", "_OffsetUnits", "_ColorMask",
            "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp", "_BlendOpAlpha",
            "_SrcBlendFA", "_DstBlendFA", "_SrcBlendAlphaFA", "_DstBlendAlphaFA",
            "_BlendOpFA", "_BlendOpAlphaFA",
            "_Cutoff", "_DistanceFade",
        };

        // --- Request shape -----------------------------------------------------

        [Test]
        public void MaxProvableCutoff_IsTheControllerFixedTwiceMargin()
        {
            Assert.That(
                LilToonCutoutSourceEligibility.MaxProvableCutoff,
                Is.EqualTo(0.9999f));
        }

        [Test]
        public void EligibilitySchema_MatchesTheIndependentlyStatedSchema()
        {
            var actual =
                LilToonCutoutSourceEligibility.EligibilitySchemaProperties;

            Assert.That(actual.Count, Is.EqualTo(20));
            CollectionAssert.AreEquivalent(ExpectedConversionSchema, actual);
        }

        [Test]
        public void ConversionEvidenceRequest_RequestsExactlyTheConversionSchema()
        {
            var request =
                LilToonCutoutSourceEligibility.ConversionEvidenceRequest;

            Assert.That(request.ShaderName, Is.True);
            Assert.That(request.ActiveColorSpace, Is.False);
            Assert.That(request.PresenceProperties.Count, Is.EqualTo(20));
            Assert.That(request.ScalarProperties.Count, Is.EqualTo(20));
            Assert.That(request.ScalarProperties, Has.Member("_Cutoff"));
            Assert.That(request.ScalarProperties, Has.Member("_lilToonVersion"));
            // lilToon's conversion path has no locked-flag scalar: the
            // request must not grow a Poiyomi-style
            // _ShaderOptimizerEnabled-equivalent without a design change.
            Assert.That(request.ScalarProperties, Has.No.Member("_ShaderOptimizerEnabled"));
            CollectionAssert.AreEquivalent(
                ExpectedConversionPresenceSchema, request.PresenceProperties.ToArray());
            CollectionAssert.AreEquivalent(
                ExpectedConversionSchema, request.ScalarProperties.ToArray());
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.VectorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
        }

        [Test]
        public void ConversionEvidenceRequest_IncludesShaderFormatVersionProperty()
        {
            var request = LilToonCutoutSourceEligibility.ConversionEvidenceRequest;
            Assert.That(
                request.ScalarProperties.Contains(LilToonSourceAttestation.ShaderFormatVersionProperty),
                Is.True,
                "Conversion request must retain _lilToonVersion for source attestation.");
        }

        /// <summary>
        /// The cutout source owns exactly two scalars plus the distance-fade
        /// presence fact. Falsifies a split that left properties on the
        /// target, and a split that widened the source request with recipe
        /// render state it reads but does not own.
        /// </summary>
        [Test]
        public void SourceEvidenceRequest_IsExactlyVersionAndCutoff()
        {
            var request = LilToonCutoutSourceEligibility.SourceEvidenceRequest;

            CollectionAssert.AreEquivalent(
                new[] { "_Cutoff", "_DistanceFade" },
                request.PresenceProperties);
            CollectionAssert.AreEquivalent(
                new[] { "_lilToonVersion", "_Cutoff" }, request.ScalarProperties);
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.VectorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
        }

        /// <summary>
        /// The combined object that both the capture schema and the conversion
        /// boundary read has the 20 properties. The split must not change what
        /// is captured, only who owns each half.
        /// </summary>
        [Test]
        public void ConversionEvidenceRequest_IsTheRecipePlusVersionAndCutoff()
        {
            var request =
                LilToonCutoutSourceEligibility.ConversionEvidenceRequest;

            Assert.That(request.ShaderName, Is.True);
            Assert.That(request.PresenceProperties.Count, Is.EqualTo(20));
            Assert.That(request.ScalarProperties.Count, Is.EqualTo(20));
            CollectionAssert.AreEquivalent(
                ExpectedConversionSchema, request.ScalarProperties);
            CollectionAssert.AreEquivalent(
                ExpectedConversionPresenceSchema, request.PresenceProperties);
        }

        // --- Eligibility matrix -----------------------------------------------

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

        /// <summary>
        /// Captures with the production conversion schema: the family alpha
        /// request combined with this conversion request, exactly as the
        /// verified seam composes it. The _DistanceFade vector is declared
        /// by the alpha request, so the evidence the gates read carries it.
        /// </summary>
        private static CapturedMaterialEvidence CaptureConversion(Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material,
                    MaterialEvidenceRequest.Combine(
                        LilToonCutoutMaterialSemantics.AlphaEvidenceRequest,
                        LilToonCutoutSourceEligibility
                            .ConversionEvidenceRequest)),
            })[0];
        }

        private static LilToonOpaqueConversionEligibility EvaluateFor(Material material)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return LilToonCutoutSourceEligibility.EvaluateVerifiedEligibility(
                CaptureConversion(material), queue, renderType);
        }

        /// <summary>
        /// Substitutes one captured scalar before evaluating. The evaluator is
        /// pure over captured evidence, so inputs it must handle need not be
        /// reachable by writing a live material - this is how non-finite
        /// values are supplied, using the existing evidence primitive rather
        /// than a new seam.
        /// </summary>
        private static LilToonOpaqueConversionEligibility EvaluateWith(
            Material material, string property, float value,
            bool allowDepthTestChange = false)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return LilToonCutoutSourceEligibility.EvaluateVerifiedEligibility(
                CaptureConversion(material).WithScalar(property, value),
                queue,
                renderType,
                allowDepthTestChange);
        }

        /// <summary>
        /// Evaluates evidence whose vector record has no _DistanceFade value.
        /// The schema-complete cutout stand-in always declares the property,
        /// so absence is built from the opaque stand-in: it declares the
        /// whole scalar schema but no _DistanceFade, so the combined capture
        /// records the vector as requested but absent - exactly the state
        /// the gate's absence branch consumes. The queue and RenderType
        /// overrides put the stand-in inside the cutout family's admitted
        /// render state, so the refusal names the vector, not the render
        /// state.
        /// </summary>
        private LilToonOpaqueConversionEligibility
            EvaluateForEvidenceWithoutVector()
        {
            var material = NewOpaqueConversionMaterial();
            material.renderQueue =
                LilToonCutoutSourceEligibility.SupportedCutoutRenderQueue;
            material.SetOverrideTag(
                LilToonOpaqueTarget.RenderTypeTagName,
                LilToonCutoutSourceEligibility.SupportedCutoutRenderType);
            return EvaluateFor(material);
        }

        /// <summary>
        /// The conversion-eligible source on the installed cutout shader,
        /// loaded by the production GUID pin. The fresh vendor defaults are
        /// the positive baseline. The fixture scope destroys the material.
        /// </summary>
        private Material ConversionEligibleRealSource()
        {
            return Track(RealLilToonMaterial.Cutout());
        }

        /// <summary>
        /// Replaces CanonicalDefaultStandIn_IsConvertible (stage 3, V11,
        /// fix round 1). The same fresh-defaults admission over a
        /// material on the GUID-loaded installed cutout shader, so the
        /// gates answer on the vendor defaults themselves.
        /// </summary>
        [Test]
        public void CanonicalDefaultStandIn_IsConvertibleWithRealLilToon()
        {
            var material = Track(new Material(
                LoadInstalledCutoutShader()));
            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void CustomRenderQueue_RefusesBeforeCanonicalization()
        {
            var material = ConversionEligibleRealSource();
            material.renderQueue = 3000;

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedRenderQueue);
        }

        [Test]
        public void CustomRenderType_RefusesBeforeCanonicalization()
        {
            var material = ConversionEligibleRealSource();
            material.SetOverrideTag("RenderType", "Transparent");

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedRenderType);
        }

        /// <summary>
        /// <c>0.9999</c> is exactly the conversion-stage bound (gate 12, B2
        /// gap 4); Poiyomi's <c>&lt;= 1</c> rule must not be reused.
        /// </summary>
        [Test]
        public void ClipThresholdAtMaxProvableCutoff_IsConvertible()
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat(
                "_Cutoff", LilToonCutoutSourceEligibility.MaxProvableCutoff);

            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void ClipThresholdAtOne_Refuses()
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat("_Cutoff", 1f);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        /// <summary>
        /// 1.001 mirrors the vendor-declared maximum scenario: a declared
        /// range constrains the inspector widget, not what renders, and any
        /// threshold above the bound discards alpha exactly 1.
        /// </summary>
        [Test]
        public void ClipThresholdBeyondTheBound_Refuses()
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        /// <summary>
        /// Gate order is load-bearing: finiteness (gate 2) precedes the clip
        /// gate (gate 12), so a non-finite cutoff is caught by the finiteness
        /// gate and named <c>ConversionPropertyNotFinite</c>, not
        /// <c>ClipThresholdDiscardsOpaqueAlpha</c>. (NaN would also fail the
        /// gate-12 comparison, but it must never reach it.)
        /// </summary>
        [Test]
        public void NonFiniteClipThreshold_RefusesAsNotFinite()
        {
            var material = ConversionEligibleRealSource();

            AssertRefusal(
                EvaluateWith(material, "_Cutoff", float.NaN),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        // --- Falsifier: a cutout conversion that admits a finite nonzero
        // --- distance fade strength, or that refuses absence or a non-finite
        // --- component with any member but the conversion vocabulary's own,
        // --- fails one of these fixtures. ---
        [Test]
        public void DistanceFadeStrengthOn_RefusesUnsupportedDistanceFade()
        {
            var material = NewCutoutFixtureMaterial();
            material.SetVector(
                "_DistanceFade", new Vector4(0.1f, 0.01f, 0.5f, 0f));

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.UnsupportedDistanceFade);
        }

        [Test]
        public void DistanceFadeNonFinite_RefusesConversionPropertyNotFinite()
        {
            var material = ConversionEligibleRealSource();
            material.SetVector(
                "_DistanceFade", new Vector4(0.1f, 0.01f, 0f, float.NaN));

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        [Test]
        public void DistanceFadeAbsent_RefusesConversionPropertyAbsent()
        {
            var material = NewCutoutFixtureMaterial();
            material.SetVector("_DistanceFade", new Vector4(
                float.NaN, float.NaN, float.NaN, float.NaN));
            // A shader without the property cannot be expressed on a compiled
            // stand-in, so absence is exercised at the evidence level: build
            // the evidence without the vector, exactly as the transparent
            // class does for its absence test.
            AssertRefusal(
                EvaluateForEvidenceWithoutVector(),
                LilToonOpaqueConversionRefusal.ConversionPropertyAbsent);
        }

        // --- Per-gate refusal matrix -----------------------------------------

        /// <summary>
        /// Gates 3-9 with their named refusal members, driven one perturbation
        /// at a time from the canonical-default stand-in so each row
        /// exercises exactly its own gate. These are the Step 3 GREEN
        /// targets: against the Step 1 refuse-all scaffold every row fails
        /// with <c>ConversionPropertyNotFinite</c> instead of its named
        /// refusal.
        /// </summary>
        [TestCase("_ZTest", 3f, LilToonOpaqueConversionRefusal.UnsupportedDepthComparison)]
        [TestCase("_ZWrite", 0f, LilToonOpaqueConversionRefusal.UnsupportedDepthWrite)]
        [TestCase("_ColorMask", 14f, LilToonOpaqueConversionRefusal.UnsupportedColorMask)]
        [TestCase("_OffsetFactor", 1f, LilToonOpaqueConversionRefusal.UnsupportedDepthOffset)]
        [TestCase("_OffsetUnits", 1f, LilToonOpaqueConversionRefusal.UnsupportedDepthOffset)]
        [TestCase("_BlendOp", 1f, LilToonOpaqueConversionRefusal.UnsupportedBlendEquation)]
        [TestCase("_SrcBlend", 2f, LilToonOpaqueConversionRefusal.UnsupportedBlendEquation)]
        [TestCase("_DstBlend", 5f, LilToonOpaqueConversionRefusal.UnsupportedBlendEquation)]
        [TestCase("_BlendOpAlpha", 1f, LilToonOpaqueConversionRefusal.UnsupportedAlphaBlendEquation)]
        [TestCase("_SrcBlendAlpha", 2f, LilToonOpaqueConversionRefusal.UnsupportedAlphaBlendEquation)]
        [TestCase("_DstBlendAlpha", 1f, LilToonOpaqueConversionRefusal.UnsupportedAlphaBlendEquation)]
        [TestCase("_SrcBlendFA", 2f, LilToonOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation)]
        [TestCase("_DstBlendFA", 0f, LilToonOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation)]
        [TestCase("_BlendOpFA", 0f, LilToonOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation)]
        [TestCase("_BlendOpAlphaFA", 0f, LilToonOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation)]
        public void NonCanonicalRenderState_RefusesWithTheNamedGate(
            string property, float value, object expected)
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat(property, value);

            AssertRefusal(
                EvaluateFor(material),
                (LilToonOpaqueConversionRefusal)expected);
        }

        [Test]
        public void DepthTestLessWithPolicyConvertsAndFlagsDivergence()
        {
            var eligibility = EvaluateWith(
                ConversionEligibleRealSource(), "_ZTest", 2f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.True);
        }

        [Test]
        public void DepthTestLessWithoutPolicyStillRefuses()
        {
            AssertRefusal(
                EvaluateWith(
                    ConversionEligibleRealSource(), "_ZTest", 2f, false),
                LilToonOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestGreaterWithPolicyStillRefuses()
        {
            AssertRefusal(
                EvaluateWith(
                    ConversionEligibleRealSource(), "_ZTest", 5f, true),
                LilToonOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestLEqualWithPolicyCarriesNoDivergence()
        {
            var eligibility = EvaluateWith(
                ConversionEligibleRealSource(), "_ZTest", 4f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        /// <summary>
        /// The accepted classes inside gates 7-9 (spec §9.3): <c>_SrcBlend</c>
        /// 5 (SrcAlpha) is a unit source factor at alpha 1 and
        /// <c>_DstBlend</c> 10 (OneMinusSrcAlpha) a zero destination factor,
        /// so those states are blend-equivalent to the canonical tuple the
        /// clone writes; likewise <c>_DstBlendAlpha</c> 0.
        /// </summary>
        [TestCase("_SrcBlend", 5f)]
        [TestCase("_DstBlend", 10f)]
        [TestCase("_DstBlendAlpha", 0f)]
        public void OpaqueEquivalentBlendState_IsConvertible(
            string property, float value)
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat(property, value);

            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void NonFiniteConversionProperty_RefusesAsNotFinite()
        {
            var material = ConversionEligibleRealSource();

            AssertRefusal(
                EvaluateWith(material, "_ZWrite", float.NaN),
                LilToonOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        /// <summary>
        /// The legacy semantic stand-in declares none of the 18 recipe
        /// properties, so the schema check refuses before any gate runs.
        /// </summary>
        [Test]
        public void MaterialWithoutTheConversionSchema_RefusesAsAbsent()
        {
            var material = NewFixtureMaterial();

            AssertRefusal(
                EvaluateFor(material),
                LilToonOpaqueConversionRefusal.ConversionPropertyAbsent);
        }

        /// <summary>
        /// Written but deliberately ungated (spec §9.3): <c>_AlphaToMask</c>
        /// admits under any state because full coverage holds at a ≡ 1
        /// [B2 §3.4], so the fresh cutout default 1 is the common case; and
        /// the attested cutout FORWARD_ADD declares its alpha blend pair as
        /// the literal <c>Zero One</c> [B2 §3.1], making
        /// <c>_SrcBlendAlphaFA</c>/<c>_DstBlendAlphaFA</c> unused by the
        /// compiled pass, so their values cannot affect the outcome.
        /// Reintroducing a gate on any of the three fails these rows.
        /// </summary>
        [TestCase("_AlphaToMask", 1f)]
        [TestCase("_SrcBlendAlphaFA", 1f)]
        [TestCase("_DstBlendAlphaFA", 0f)]
        public void UngatedProperties_DoNotAffectEligibility(
            string property, float value)
        {
            var material = ConversionEligibleRealSource();
            material.SetFloat(property, value);

            AssertConvertible(EvaluateFor(material));
        }

        /// <summary>
        /// Loads the installed lilToon cutout shader by its production
        /// GUID pin. The GUID load is the only reliable resolve, because
        /// a name lookup can answer with a stand-in or a foreign shader
        /// that shares the vendor name.
        /// </summary>
        private static Shader LoadInstalledCutoutShader()
        {
            var path = UnityEditor.AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.CutoutShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed lilToon cutout " +
                "shader must resolve by its pinned GUID");
            var shader = UnityEditor.AssetDatabase
                .LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon cutout " +
                "shader must load");
            return shader;
        }

    }
}
