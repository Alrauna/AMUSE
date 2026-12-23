using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// Tests for the pinned Poiyomi opaque-conversion core.
    /// <para>
    /// The expected canonical tuple and conversion schema are stated literally
    /// here, transcribed from the design's verified vendor reading, and never
    /// derived from the production constants. A test that read its expectation
    /// from <c>PoiyomiOpaqueConversion</c> would let a wrong production tuple
    /// test itself.
    /// </para>
    /// </summary>
    // Kept stand-in reason: the non-finite and beyond-range rows build
    // inputs no vendor produces. The non-binary flag row and the two
    // cutoff-above-one gate rows refuse on those same inputs. The schema,
    // request, evidence, and digest pins read no material state. The two
    // foreign shader rows need a schema the bundle does not ship. The
    // render state row predates this batch and runs on the installed
    // shader. The two source evidence rows and the two fixture guard rows
    // read the stand-in fixture shader on purpose. Every other row runs on
    // the installed bundled main shader.
    public sealed class PoiyomiOpaqueConversionTests : PoiyomiFixtureTestBase
    {
        /// <summary>
        /// The 23 properties conversion reads: the canonical recipe
        /// properties.
        /// <c>_AddBlendOp</c> and <c>_AddBlendOpAlpha</c> are deliberately
        /// absent - the recipe never writes them, so the unchanged blend
        /// operation cancels once the factors are proven equivalent at alpha 1.
        /// </summary>
        private static readonly string[] ExpectedConversionSchema =
        {
            "_Mode", "_AlphaForceOpaque", "_BlendOp", "_BlendOpAlpha", "_Cutoff",
            "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha",
            "_AddSrcBlend", "_AddDstBlend", "_AddSrcBlendAlpha", "_AddDstBlendAlpha",
            "_AlphaToCoverage", "_ZWrite", "_ZTest", "_AlphaPremultiply",
            "_OutlineSrcBlend", "_OutlineDstBlend", "_OutlineSrcBlendAlpha",
            "_OutlineDstBlendAlpha", "_OutlineBlendOp", "_OutlineBlendOpAlpha",
        };

        /// <summary>
        /// The complete canonical Opaque tuple, transcribed from the pinned
        /// Poiyomi 9.3.64 `_Mode` preset 0 `on_value_actions` metadata: 22
        /// property actions plus the `_Mode` value the preset itself selects.
        /// The render queue (2000) and the `RenderType` tag ("Opaque") are the
        /// preset's other two actions and are asserted separately, because they
        /// are not material properties.
        /// </summary>
        private static readonly (string Property, float Value)[] ExpectedCanonicalTuple =
        {
            ("_Mode", 0f),
            ("_AlphaForceOpaque", 1f),
            ("_BlendOp", 0f),
            ("_BlendOpAlpha", 4f),
            ("_Cutoff", 0f),
            ("_SrcBlend", 1f),
            ("_DstBlend", 0f),
            ("_SrcBlendAlpha", 1f),
            ("_DstBlendAlpha", 1f),
            ("_AddSrcBlend", 1f),
            ("_AddDstBlend", 1f),
            ("_AddSrcBlendAlpha", 0f),
            ("_AddDstBlendAlpha", 1f),
            ("_AlphaToCoverage", 0f),
            ("_ZWrite", 1f),
            ("_ZTest", 4f),
            ("_AlphaPremultiply", 0f),
            ("_OutlineSrcBlend", 1f),
            ("_OutlineDstBlend", 0f),
            ("_OutlineSrcBlendAlpha", 1f),
            ("_OutlineDstBlendAlpha", 0f),
            ("_OutlineBlendOp", 0f),
            ("_OutlineBlendOpAlpha", 4f),
        };

        [Test]
        public void CanonicalOpaqueProperties_MatchTheIndependentlyStatedTuple()
        {
            var actual = PoiyomiOpaqueConversion.CanonicalOpaqueProperties;

            Assert.That(actual.Count, Is.EqualTo(23));
            CollectionAssert.AreEquivalent(
                ExpectedCanonicalTuple, actual.ToArray());
        }

        [Test]
        public void CanonicalNonPropertyFacts_AreQueueTwoThousandAndOpaqueTag()
        {
            Assert.That(
                PoiyomiOpaqueConversion.CanonicalOpaqueRenderQueue,
                Is.EqualTo(2000));
            Assert.That(
                PoiyomiOpaqueConversion.RenderTypeTagName,
                Is.EqualTo("RenderType"));
            Assert.That(
                PoiyomiOpaqueConversion.CanonicalOpaqueRenderType,
                Is.EqualTo("Opaque"));
        }

        [Test]
        public void ConversionRequiredSchema_MatchesTheIndependentlyStatedSchema()
        {
            var actual = PoiyomiOpaqueConversion.ConversionRequiredSchemaProperties;

            Assert.That(actual.Count, Is.EqualTo(23));
            CollectionAssert.AreEquivalent(ExpectedConversionSchema, actual);
        }

        [Test]
        public void ConversionEvidenceRequest_RequestsTheSchemaPlusLockedFlag()
        {
            var request = PoiyomiOpaqueConversion.ConversionEvidenceRequest;

            Assert.That(request.ShaderName, Is.True);
            Assert.That(request.ActiveColorSpace, Is.False);
            Assert.That(request.PresenceProperties.Count, Is.EqualTo(23));
            Assert.That(request.ScalarProperties.Count, Is.EqualTo(24));
            Assert.That(
                request.ScalarProperties,
                Has.Member("_ShaderOptimizerEnabled"));
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.VectorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
        }

        /// <summary>
        /// The ForwardAdd blend operation and its alpha counterpart are never
        /// written by the canonical recipe, so they cancel from the comparison
        /// and are not conversion dependencies. Pinning their absence means
        /// reintroducing a gate on either one fails a test.
        /// </summary>
        [Test]
        public void ConversionEvidenceRequest_ExcludesTheUnwrittenAddBlendOps()
        {
            var request = PoiyomiOpaqueConversion.ConversionEvidenceRequest;

            Assert.That(request.ScalarProperties, Has.No.Member("_AddBlendOp"));
            Assert.That(request.ScalarProperties, Has.No.Member("_AddBlendOpAlpha"));
            Assert.That(request.PresenceProperties, Has.No.Member("_AddBlendOp"));
            Assert.That(request.PresenceProperties, Has.No.Member("_AddBlendOpAlpha"));
            Assert.That(
                PoiyomiOpaqueConversion.CanonicalOpaqueProperties.Select(p => p.Property),
                Has.No.Member("_AddBlendOp"));
            Assert.That(
                PoiyomiOpaqueConversion.CanonicalOpaqueProperties.Select(p => p.Property),
                Has.No.Member("_AddBlendOpAlpha"));
        }

        [Test]
        public void ConversionEvidenceRequest_CarriesNoOutlineSymbol()
        {
            var request = PoiyomiOpaqueConversion.ConversionEvidenceRequest;

            Assert.That(
                request.ScalarProperties,
                Has.No.Member("_EnableOutlines"));
            Assert.That(
                request.ScalarProperties,
                Has.No.Member("_OutlineTextureUV"));
            Assert.That(
                request.ScalarProperties,
                Has.No.Member("_OutlineAlphaDistanceFade"));
            Assert.That(
                request.ScalarProperties,
                Has.No.Member("_OutlineALColorEnabled"));
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
        }

        // --- Relevance isolation ---------------------------------------------

        private static CapturedFloatBinding Bound(string property)
        {
            return new CapturedFloatBinding(
                "Body",
                typeof(SkinnedMeshRenderer).FullName,
                property,
                true,
                new[] { 1f });
        }

        private static ProofRelevantBindingResolution ResolveUnder(
            string binding, MaterialEvidenceRequest relevance)
        {
            return UnityAnimationEvidenceCapture.ResolveProofRelevant(
                Bound(binding), "Body", relevance, out _);
        }

        /// <summary>
        /// The load-bearing separation. A curve on conversion-only render state
        /// must stay irrelevant to ordinary alpha analysis, which does not
        /// depend on it, while being relevant to conversion. Folding conversion
        /// state into the alpha request would make unrelated analysis refuse on
        /// state it never reads - a coverage regression, not a safety
        /// improvement.
        /// <para>
        /// This is the one place these tests reference both requests, and it
        /// does so to prove non-widening rather than to attest anything.
        /// </para>
        /// </summary>
        [TestCase("material._ZWrite")]
        public void ConversionOnlyState_IsIrrelevantToAlphaButRelevantToConversion(
            string binding)
        {
            Assert.That(
                ResolveUnder(binding, PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
            Assert.That(
                ResolveUnder(binding, PoiyomiOpaqueConversion.ConversionEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
        }

        /// <summary>
        /// Outline enable state is an alpha-request concern after the outline
        /// cutover. An animated outline enable is relevant to alpha proof.
        /// It is irrelevant to conversion evidence.
        /// </summary>
        [Test]
        public void EnableOutlines_IsRelevantToAlphaEvidenceRequest()
        {
            Assert.That(
                ResolveUnder("material._EnableOutlines", PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                ResolveUnder("material._EnableOutlines", PoiyomiOpaqueConversion.ConversionEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        /// <summary>
        /// Conversion depends on <c>_AddBlendOp</c> in neither direction, so a
        /// curve on it is irrelevant to both.
        /// </summary>
        [TestCase("material._AddBlendOp")]
        [TestCase("material._AddBlendOpAlpha")]
        public void UnwrittenAddBlendOps_AreIrrelevantToBothRequests(string binding)
        {
            Assert.That(
                ResolveUnder(binding, PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
            Assert.That(
                ResolveUnder(binding, PoiyomiOpaqueConversion.ConversionEvidenceRequest),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        // --- Clone preparation and validation --------------------------------

        [Test]
        public void PreparedClone_CarriesEveryCanonicalFact()
        {
            var source = RealConvertibleFade();

            var clone = Track(PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(source));

            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                Assert.That(
                    clone.GetFloat(property),
                    Is.EqualTo(value),
                    $"Prepared clone must carry canonical '{property}'.");
            }

            Assert.That(clone.renderQueue, Is.EqualTo(2000));
            Assert.That(clone.GetTag("RenderType", false), Is.EqualTo("Opaque"));
        }

        /// <summary>
        /// Per-field falsifiability. Perturbing any single canonical fact on an
        /// already-prepared clone must be detected AND named. Driven by the
        /// independently stated tuple, so a production recipe that dropped a
        /// field could not pass.
        /// </summary>
        [Test]
        public void TryFindNonCanonicalFact_DetectsAndNamesEveryPerturbedProperty()
        {
            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                var clone = Track(
                    PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(RealConvertibleFade()));
                clone.SetFloat(property, value + 1f);

                var found = PoiyomiOpaqueConversion.TryFindNonCanonicalFact(
                    clone, out var fact);

                Assert.That(found, Is.True, $"Perturbed '{property}' went undetected.");
                Assert.That(fact, Is.EqualTo(property));
            }
        }

        [Test]
        public void TryFindNonCanonicalFact_DetectsAndNamesAPerturbedRenderQueue()
        {
            var clone = Track(
                PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(RealConvertibleFade()));
            clone.renderQueue = 3000;

            var found = PoiyomiOpaqueConversion.TryFindNonCanonicalFact(
                clone, out var fact);

            Assert.That(found, Is.True);
            Assert.That(fact, Is.EqualTo("renderQueue"));
        }

        [Test]
        public void TryFindNonCanonicalFact_DetectsAndNamesAPerturbedRenderTypeTag()
        {
            var clone = Track(
                PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(RealConvertibleFade()));
            clone.SetOverrideTag("RenderType", "Transparent");

            var found = PoiyomiOpaqueConversion.TryFindNonCanonicalFact(
                clone, out var fact);

            Assert.That(found, Is.True);
            Assert.That(fact, Is.EqualTo("RenderType"));
        }

        [Test]
        public void Preparation_LeavesTheSourceMaterialUntouched()
        {
            var source = RealConvertibleFade();
            var before = PropertySnapshot.SnapshotFloats(source);
            var queueBefore = source.renderQueue;
            var tagBefore = source.GetTag("RenderType", false);

            Track(PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(source));

            PropertySnapshot.AssertUnchanged(source, before, queueBefore, tagBefore);
        }

        [Test]
        public void RefusedEvaluation_LeavesTheSourceMaterialUntouched()
        {
            var source = RealConvertibleFade();
            source.SetFloat("_AlphaToCoverage", 1f);
            var before = PropertySnapshot.SnapshotFloats(source);
            var queueBefore = source.renderQueue;
            var tagBefore = source.GetTag("RenderType", false);

            AssertRefusal(
                EvaluateFor(source),
                PoiyomiOpaqueConversionRefusal.AlphaToCoverageEnabled);

            PropertySnapshot.AssertUnchanged(source, before, queueBefore, tagBefore);
        }

        [Test]
        public void PreparedClone_IsADistinctMaterialSharingTheSourceShader()
        {
            var source = RealConvertibleFade();

            var clone = Track(PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(source));

            Assert.That(ReferenceEquals(clone, source), Is.False);
            Assert.That(clone.shader, Is.SameAs(source.shader));
        }

        // --- Falsifier: a material copy re-derives drawer keywords ---
        /// <summary>
        /// The source renders with its own keyword set. A keyword set that
        /// disagrees with its drawer properties is legal material state.
        /// The Unity material copy re-derives drawer keywords from the
        /// property values, so a clone that keeps the copy's set renders a
        /// different variant than the source.
        /// </summary>
        [Test]
        public void PreparedClone_KeepsASourceKeywordSetThatDisagreesWithItsDrawers()
        {
            var source = RealConvertibleFade();
            source.DisableKeyword("_LIGHTINGMODE_FLAT");
            source.EnableKeyword("_SUNDISK_HIGH_QUALITY");
            var sourceKeywords = new HashSet<string>(
                source.shaderKeywords, StringComparer.Ordinal);

            // No-op guard: a plain copy must change this source's set, or
            // the fixture no longer exercises the drawer re-derivation.
            var plainCopy = Track(new Material(source));
            Assert.That(
                sourceKeywords.SetEquals(plainCopy.shaderKeywords),
                Is.False,
                "A plain material copy kept the disagreeing keyword set.");

            var clone = Track(PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(source));

            Assert.That(
                new HashSet<string>(clone.shaderKeywords, StringComparer.Ordinal),
                Is.EquivalentTo(sourceKeywords));
        }

        /// <summary>
        /// The clone is transient. Persistence belongs to assignment, which is
        /// the consumer's job: NDMF serializes assets reachable from the avatar
        /// root at build end, while its cleanup destroys only unreferenced
        /// components and game objects, so a material saved eagerly and then
        /// abandoned is welded into the generated-asset container forever.
        /// </summary>
        [Test]
        public void PreparedClone_IsNotPersisted()
        {
            var clone = Track(
                PoiyomiOpaqueConversion.PrepareCanonicalOpaqueClone(RealConvertibleFade()));

            Assert.That(AssetDatabase.Contains(clone), Is.False);
            Assert.That(AssetDatabase.GetAssetPath(clone), Is.Empty);
        }

        // --- Transformation gates -------------------------------------------

        /// <summary>Tracks one material on the installed bundled main shader.</summary>
        private Material NewRealMaterial()
        {
            return Track(RealPoiyomiMaterial.Main());
        }

        /// <summary>
        /// The stand-in Fade tuple. The non-finite and beyond-range rows
        /// build inputs no vendor produces, so those rows keep this builder.
        /// </summary>
        private Material ConvertibleFade()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_Mode", 2f);
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_Cutoff", 0.002f);
            material.SetFloat("_SrcBlend", 5f);
            material.SetFloat("_DstBlend", 10f);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_AddSrcBlend", 5f);
            material.SetFloat("_EnableOutlines", 0f);
            material.renderQueue = 3000;
            material.SetOverrideTag("RenderType", "Transparent");
            return material;
        }

        /// <summary>
        /// A Fade-derived tuple on the installed bundled main shader:
        /// eligible, and deliberately NOT canonical (queue 3000,
        /// SrcAlpha/OneMinusSrcAlpha blend, depth write off, non-zero
        /// cutoff). Every moved gate row starts here so the row exercises
        /// its gate rather than the AlreadyOpaque classification.
        /// </summary>
        private Material RealConvertibleFade()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_Mode", 2f);
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_Cutoff", 0.002f);
            material.SetFloat("_SrcBlend", 5f);
            material.SetFloat("_DstBlend", 10f);
            material.SetFloat("_ZWrite", 0f);
            material.SetFloat("_AddSrcBlend", 5f);
            material.SetFloat("_EnableOutlines", 0f);
            material.renderQueue = 3000;
            material.SetOverrideTag("RenderType", "Transparent");
            return material;
        }

        private static void AssertRefusal(
            PoiyomiOpaqueConversionEligibility result,
            PoiyomiOpaqueConversionRefusal expected)
        {
            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.Refused));
            Assert.That(result.Refusal, Is.EqualTo(expected));
        }

        private static void AssertConvertible(
            PoiyomiOpaqueConversionEligibility result)
        {
            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.Convertible),
                "refusal was " + result.Refusal);
        }

        [Test]
        public void ConvertibleFadeBaseline_IsConvertible()
        {
            AssertConvertible(EvaluateFor(RealConvertibleFade()));
        }

        /// <summary>
        /// Every one of the 23 conversion-read properties must refuse when it is
        /// not finite, not just the few a hand-picked list happens to name. The
        /// cases are driven from the independently stated
        /// <see cref="ExpectedConversionSchema"/> rather than from the
        /// production request, so a property dropped from the production schema
        /// cannot also drop its own finiteness coverage.
        /// <para>
        /// Non-finite values are supplied through the captured-evidence
        /// primitive because the evaluator is pure over evidence: an input it
        /// must handle need not be reachable by writing a live material.
        /// </para>
        /// </summary>
        [Test]
        public void NonFiniteConversionProperty_RefusesForEverySchemaProperty()
        {
            var nonFinite = new[]
            {
                float.NaN, float.PositiveInfinity, float.NegativeInfinity,
            };

            Assert.That(ExpectedConversionSchema.Length, Is.EqualTo(23));

            foreach (var property in ExpectedConversionSchema)
            {
                var material = ConvertibleFade();
                foreach (var value in nonFinite)
                {
                    var result = EvaluateWith(material, property, value);

                    Assert.That(
                        result.Outcome,
                        Is.EqualTo(PoiyomiOpaqueConversionOutcome.Refused),
                        $"Non-finite '{property}' ({value}) must refuse.");
                    Assert.That(
                        result.Refusal,
                        Is.EqualTo(PoiyomiOpaqueConversionRefusal
                            .ConversionPropertyNotFinite),
                        $"Non-finite '{property}' ({value}) named the wrong refusal.");
                }
            }
        }

        [Test]
        public void DisabledOutlines_AreConvertible()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_EnableOutlines", 0f);

            AssertConvertible(EvaluateFor(material));
        }

        /// <summary>
        /// The vendor premultiply feature scales the color by
        /// saturate(alpha) in three passes and never writes the alpha
        /// value. The proof moves only triangles whose alpha is exactly 1,
        /// so the factor is exactly 1 on the whole proven domain and the
        /// canonical clone reproduces the source color exactly there. A
        /// premultiply material that is otherwise eligible is therefore
        /// convertible, and the admission sets no depth divergence, so the
        /// depth sentence stays depth-only. A wrong implementation that
        /// keeps the committed gate refuses by name.
        /// </summary>
        [Test]
        public void Premultiply_ConversionConvertible_WhenOtherwiseEligible()
        {
            // No-op guard: the same material without the feature converts
            // and carries no depth divergence. The refusal below can only
            // come from the premultiply gate.
            AssertConvertible(EvaluateFor(RealConvertibleFade()));

            var material = RealConvertibleFade();
            material.SetFloat("_AlphaPremultiply", 1f);

            var eligibility = EvaluateFor(material);
            AssertConvertible(eligibility);
            Assert.That(
                eligibility.DepthTestDivergence, Is.False,
                "the premultiply admission must not set the depth " +
                "divergence flag");
        }

        /// <summary>
        /// The normalization flag is part of the convertible verdict: a
        /// caller that prepares the material must learn that the clone
        /// writes <c>_AlphaPremultiply</c> 0 over the source's 1. The
        /// depth divergence stays unset, so the disclosure is
        /// premultiply-only.
        /// </summary>
        [Test]
        public void PremultiplyNormalization_IsReportedOnTheConvertibleRow()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AlphaPremultiply", 1f);

            var eligibility = EvaluateFor(material);

            AssertConvertible(eligibility);
            Assert.That(
                eligibility.PremultiplyNormalization, Is.True,
                "the premultiply admission must report the normalization");
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        /// <summary>
        /// The flag is false on every refusal: a refused material moves
        /// nowhere, so there is nothing to normalize and nothing to
        /// disclose. The premultiply read runs before the refusing gate,
        /// so the verdict must clear the computed flag rather than leak
        /// it.
        /// </summary>
        [Test]
        public void PremultiplyNormalization_IsClearOnTheRefusedRow()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AlphaPremultiply", 1f);
            material.SetFloat("_AlphaToCoverage", 1f);

            var eligibility = EvaluateFor(material);

            AssertRefusal(
                eligibility,
                PoiyomiOpaqueConversionRefusal.AlphaToCoverageEnabled);
            Assert.That(eligibility.PremultiplyNormalization, Is.False);
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        /// <summary>
        /// The flag is false on AlreadyOpaque too: the no-op outcome never
        /// moves the material, so the recipe's own canonical
        /// <c>_AlphaPremultiply</c> 0 stays in place and no normalization
        /// is reported.
        /// </summary>
        [Test]
        public void PremultiplyNormalization_IsClearOnTheAlreadyOpaqueRow()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);

            var eligibility = EvaluateFor(material);

            Assert.That(
                eligibility.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
            Assert.That(eligibility.PremultiplyNormalization, Is.False);
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        // --- Falsifier 2: additive blend coverage ---------------------------
        //
        // The conversion blend gates still cover the additive factors. The
        // existing ForwardAdd blend tests in this class own that coverage and
        // pass unchanged in both runs of this task.

        [Test]
        public void AlphaToCoverage_Refuses()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AlphaToCoverage", 1f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.AlphaToCoverageEnabled);
        }

        [TestCase(0f)]
        [TestCase(2f)]
        [TestCase(3f)]
        [TestCase(5f)]
        [TestCase(6f)]
        [TestCase(7f)]
        [TestCase(8f)]
        public void NonLEqualDepthComparison_Refuses(float zTest)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_ZTest", zTest);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void LEqualDepthComparison_IsConvertible()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_ZTest", 4f);

            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void DepthTestLessWithPolicyConvertsAndFlagsDivergence()
        {
            var eligibility = EvaluateWithPolicy(
                RealConvertibleFade(), "_ZTest", 2f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.True);
        }

        [Test]
        public void DepthTestLessWithoutPolicyStillRefuses()
        {
            AssertRefusal(
                EvaluateWithPolicy(RealConvertibleFade(), "_ZTest", 2f, false),
                PoiyomiOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestGreaterWithPolicyStillRefuses()
        {
            AssertRefusal(
                EvaluateWithPolicy(RealConvertibleFade(), "_ZTest", 5f, true),
                PoiyomiOpaqueConversionRefusal.UnsupportedDepthComparison);
        }

        [Test]
        public void DepthTestLEqualWithPolicyCarriesNoDivergence()
        {
            var eligibility = EvaluateWithPolicy(
                RealConvertibleFade(), "_ZTest", 4f, true);
            AssertConvertible(eligibility);
            Assert.That(eligibility.DepthTestDivergence, Is.False);
        }

        [TestCase(0f, 1f, 0f)]
        [TestCase(0f, 1f, 10f)]
        [TestCase(0f, 5f, 0f)]
        [TestCase(0f, 5f, 10f)]
        public void OpaqueEquivalentBaseBlend_IsConvertible(
            float blendOp, float srcBlend, float dstBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_BlendOp", blendOp);
            material.SetFloat("_SrcBlend", srcBlend);
            material.SetFloat("_DstBlend", dstBlend);

            AssertConvertible(EvaluateFor(material));
        }

        [TestCase(1f, 1f, 0f, TestName = "BlendOpSubtract")]
        [TestCase(4f, 1f, 0f, TestName = "BlendOpMax")]
        [TestCase(0f, 1f, 1f, TestName = "Additive")]
        [TestCase(0f, 4f, 1f, TestName = "SoftAdditive")]
        [TestCase(0f, 2f, 0f, TestName = "Multiplicative")]
        [TestCase(0f, 2f, 3f, TestName = "TwoXMultiplicative")]
        [TestCase(0f, 7f, 0f, TestName = "DstAlphaSource")]
        public void NonOpaqueEquivalentBaseBlend_Refuses(
            float blendOp, float srcBlend, float dstBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_BlendOp", blendOp);
            material.SetFloat("_SrcBlend", srcBlend);
            material.SetFloat("_DstBlend", dstBlend);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        [TestCase(1f)]
        [TestCase(5f)]
        public void AcceptedForwardAddSourceFactor_IsConvertible(float addSrcBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AddSrcBlend", addSrcBlend);

            AssertConvertible(EvaluateFor(material));
        }

        [TestCase(0f)]
        [TestCase(2f)]
        [TestCase(4f)]
        [TestCase(10f)]
        public void OtherForwardAddSourceFactor_Refuses(float addSrcBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AddSrcBlend", addSrcBlend);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation);
        }

        [TestCase(0f)]
        [TestCase(7f)]
        [TestCase(10f)]
        public void NonOneForwardAddDestinationFactor_Refuses(float addDstBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_AddDstBlend", addDstBlend);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation);
        }

        [Test]
        public void AdditiveOutlineRgbPair_RefusesWithNamedRefusal()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_OutlineSrcBlend", 1f);
            material.SetFloat("_OutlineDstBlend", 1f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedOutlineBlendEquation);
        }

        [Test]
        public void AdditiveOutlineAlphaPair_RefusesWithNamedRefusal()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_OutlineSrcBlendAlpha", 0f);
            material.SetFloat("_OutlineDstBlendAlpha", 1f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedOutlineBlendEquation);
        }

        [Test]
        public void OpaqueEquivalentOutlineRgbPairs_StayConvertible(
            [Values(1f, 5f)] float srcBlend,
            [Values(0f, 10f)] float dstBlend)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_OutlineBlendOp", 0f);
            material.SetFloat("_OutlineSrcBlend", srcBlend);
            material.SetFloat("_OutlineDstBlend", dstBlend);

            AssertConvertible(EvaluateFor(material));
        }

        [Test]
        public void OpaqueEquivalentOutlineAlphaPairs_StayConvertible(
            [Values(0f, 1f, 10f)] float dstBlendAlpha,
            [Values(0f, 4f)] float blendOpAlpha)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_OutlineSrcBlendAlpha", 1f);
            material.SetFloat("_OutlineDstBlendAlpha", dstBlendAlpha);
            material.SetFloat("_OutlineBlendOpAlpha", blendOpAlpha);

            AssertConvertible(EvaluateFor(material));
        }

        /// <summary>
        /// The recipe never writes <c>_AddBlendOp</c>, so the blend operation is
        /// identical on both sides of the conversion and cancels once the
        /// factors are proven equivalent at alpha 1. Every value must therefore
        /// leave the outcome untouched - including the vendor's own serialized
        /// default of 4 (Max). Reintroducing a gate on it fails this test.
        /// </summary>
        [TestCase(0f)]
        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(3f)]
        [TestCase(4f)]
        public void AddBlendOp_DoesNotAffectEligibility(float addBlendOp)
        {
            var material = RealConvertibleFade();

            // Fixture precondition: this shader declares _AddBlendOp so the
            // variation below is real, and the schema deliberately omits it.
            Assert.That(material.HasProperty("_AddBlendOp"), Is.True);
            Assert.That(ExpectedConversionSchema, Has.No.Member("_AddBlendOp"));

            material.SetFloat("_AddBlendOp", addBlendOp);

            AssertConvertible(EvaluateFor(material));
        }

        [TestCase(0f)]
        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(-0.5f)]
        public void ClipThresholdThatKeepsAlphaOne_IsConvertible(float cutoff)
        {
            var material = RealConvertibleFade();
            material.SetFloat("_Cutoff", cutoff);

            AssertConvertible(EvaluateFor(material));
        }

        /// <summary>
        /// 1.001 is the vendor's own declared maximum for <c>_Cutoff</c>. The
        /// shader clips with <c>clip(alpha - _Cutoff)</c>, which discards when
        /// the difference is negative, so a threshold above 1 discards alpha
        /// exactly 1. A declared range constrains the inspector widget, not what
        /// renders.
        /// </summary>
        [Test]
        public void ClipThresholdAtTheVendorDeclaredMaximum_Refuses()
        {
            var material = ConvertibleFade();
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        [Test]
        public void ClipThresholdBeyondTheDeclaredRange_Refuses()
        {
            AssertRefusal(
                EvaluateWith(ConvertibleFade(), "_Cutoff", 2f),
                PoiyomiOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        /// <summary>
        /// The clip gate inside the already-opaque classification must
        /// fire on both of its routes. Plain path: opacity comes from
        /// <c>_Mode</c> 0 alone with the force-opaque flag off, and a
        /// cutoff above 1 must still block the fast path and land on the
        /// named clip refusal instead of <c>AlreadyOpaque</c>.
        /// </summary>
        [Test]
        public void CutoffAboveOne_PlainOpaquePath_RefusesOnTheClipGate()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        /// <summary>
        /// Forced-opaque path: opacity comes from
        /// <c>_AlphaForceOpaque</c> 1 under a non-zero <c>_Mode</c>, the
        /// route the authored forced-alpha row classifies as
        /// <c>AlreadyOpaque</c>. The same cutoff above 1 must block that
        /// route too and refuse by name.
        /// </summary>
        [Test]
        public void CutoffAboveOne_ForcedOpaquePath_RefusesOnTheClipGate()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_Mode", 1f);
            material.SetFloat("_Cutoff", 1.001f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.ClipThresholdDiscardsOpaqueAlpha);
        }

        // --- Effective state beats _Mode -------------------------------------

        /// <summary>
        /// One vendor preset state on the installed bundled main shader.
        /// </summary>
        private Material Preset(
            float mode, int queue, string renderType, float forceOpaque,
            float cutoff, float srcBlend, float dstBlend, float zWrite,
            float premultiply, float addSrcBlend)
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_Mode", mode);
            material.SetFloat("_AlphaForceOpaque", forceOpaque);
            material.SetFloat("_Cutoff", cutoff);
            material.SetFloat("_SrcBlend", srcBlend);
            material.SetFloat("_DstBlend", dstBlend);
            material.SetFloat("_ZWrite", zWrite);
            material.SetFloat("_AlphaPremultiply", premultiply);
            material.SetFloat("_AddSrcBlend", addSrcBlend);
            material.SetFloat("_AddDstBlend", 1f);
            material.SetFloat("_AlphaToCoverage", 0f);
            material.SetFloat("_ZTest", 4f);
            material.SetFloat("_EnableOutlines", 0f);
            material.renderQueue = queue;
            material.SetOverrideTag("RenderType", renderType);
            return material;
        }

        [Test]
        public void PresetOpaque_IsAlreadyOpaque()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        [Test]
        public void PresetCutout_IsConvertible()
        {
            AssertConvertible(EvaluateFor(Preset(
                1f, 2450, "TransparentCutout", 0f, 0.5f, 1f, 0f, 1f, 0f, 1f)));
        }

        [Test]
        public void PresetTransClipping_IsConvertible()
        {
            AssertConvertible(EvaluateFor(Preset(
                9f, 2460, "TransparentCutout", 0f, 0.01f, 5f, 10f, 1f, 0f, 5f)));
        }

        [Test]
        public void PresetFade_IsConvertible()
        {
            AssertConvertible(EvaluateFor(Preset(
                2f, 3000, "Transparent", 0f, 0.002f, 5f, 10f, 0f, 0f, 5f)));
        }

        [Test]
        public void PresetTransparent_IsConvertible()
        {
            AssertConvertible(EvaluateFor(Preset(
                3f, 3000, "Transparent", 0f, 0f, 1f, 10f, 0f, 1f, 1f)));
        }

        [Test]
        public void PresetAdditive_RefusesOnBlendEquation()
        {
            AssertRefusal(
                EvaluateFor(Preset(
                    4f, 3000, "Transparent", 0f, 0f, 1f, 1f, 0f, 0f, 1f)),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        [Test]
        public void PresetSoftAdditive_RefusesOnBlendEquation()
        {
            AssertRefusal(
                EvaluateFor(Preset(
                    5f, 3000, "Transparent", 0f, 0f, 4f, 1f, 0f, 0f, 4f)),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        [Test]
        public void PresetMultiplicative_RefusesOnBlendEquation()
        {
            AssertRefusal(
                EvaluateFor(Preset(
                    6f, 3000, "Transparent", 0f, 0f, 2f, 0f, 0f, 0f, 2f)),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        [Test]
        public void PresetTwoXMultiplicative_RefusesOnBlendEquation()
        {
            AssertRefusal(
                EvaluateFor(Preset(
                    7f, 3000, "Transparent", 0f, 0f, 2f, 3f, 0f, 0f, 2f)),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        /// <summary>
        /// <c>_Mode</c> is a preset hint, not authoritative effective state.
        /// Real authored materials diverge from their declared preset, so
        /// eligibility must never consult it.
        /// </summary>
        [Test]
        public void ModeOpaqueWithAdditiveBlend_StillRefuses()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_Mode", 0f);
            material.SetFloat("_SrcBlend", 1f);
            material.SetFloat("_DstBlend", 1f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedBlendEquation);
        }

        [Test]
        public void ModeAdditiveWithOpaqueEquivalentState_IsConvertible()
        {
            var material = RealConvertibleFade();
            material.SetFloat("_Mode", 4f);
            material.SetFloat("_SrcBlend", 1f);
            material.SetFloat("_DstBlend", 0f);
            material.SetFloat("_ZTest", 4f);
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_AlphaPremultiply", 0f);

            AssertConvertible(EvaluateFor(material));
        }

        // --- Evaluation order: AlreadyOpaque precedes every gate -------------

        private static PoiyomiOpaqueConversionEligibility EvaluateFor(Material material)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                CaptureConversion(material), queue, renderType);
        }

        /// <summary>
        /// Substitutes one captured scalar before evaluating. The evaluator is
        /// pure over captured evidence, so inputs it must handle need not be
        /// reachable by writing a live material - this is how out-of-range and
        /// non-finite values are supplied, using the existing evidence
        /// primitive rather than a new seam.
        /// </summary>
        private static PoiyomiOpaqueConversionEligibility EvaluateWith(
            Material material, string property, float value)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                CaptureConversion(material).WithScalar(property, value),
                queue,
                renderType);
        }

        private static PoiyomiOpaqueConversionEligibility EvaluateWithPolicy(
            Material material,
            string property,
            float value,
            bool allowDepthTestChange)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            return PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                CaptureConversion(material).WithScalar(property, value),
                queue,
                renderType,
                allowDepthTestChange);
        }

        [Test]
        public void AlreadyOpaque_WhenEveryCanonicalFactMatches()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        /// <summary>
        /// A canonical material whose cutoff is not finite must refuse by
        /// name. NaN fails the cutoff comparison inside the no-op
        /// classification, so the finiteness sweep must run first.
        /// </summary>
        [Test]
        public void CanonicalMaterialWithNonFiniteCutoff_RefusesAsNotFinite()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", 0f);

            AssertRefusal(
                EvaluateWith(material, "_Cutoff", float.NaN),
                PoiyomiOpaqueConversionRefusal.ConversionPropertyNotFinite);
        }

        /// <summary>
        /// A canonical material already has <c>_Mode == 0</c>.
        /// Conversion returns <c>AlreadyOpaque</c> without writing changes.
        /// Conversion no longer reads <c>_EnableOutlines</c> after the outline cutover.
        /// Enabling outlines does not change the <c>AlreadyOpaque</c> outcome.
        /// </summary>
        [Test]
        public void AlreadyOpaque_EvenWithOutlinesEnabled()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 1f);

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        [Test]
        public void AlreadyOpaque_EvenWithNonFiniteEnableOutlines()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", float.NaN);

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        /// <summary>
        /// An authored opaque Poiyomi material has shader default values for inactive properties.
        /// Inactive properties include cutoff and alpha blend factors.
        /// The material is functionally opaque.
        /// It must evaluate to AlreadyOpaque.
        /// </summary>
        [Test]
        public void AuthoredOpaqueMaterialWithShaderDefaults_EvaluatesToAlreadyOpaque()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_Mode", 0f);
            material.SetFloat("_Cutoff", 0.5f);
            material.SetFloat("_BlendOpAlpha", 0f);
            material.SetFloat("_DstBlendAlpha", 10f);
            material.SetFloat("_OutlineDstBlendAlpha", 10f);
            material.SetFloat("_OutlineBlendOpAlpha", 0f);
            material.renderQueue = 2000;
            material.SetOverrideTag("RenderType", "Opaque");

            var result = EvaluateFor(material);

            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        /// <summary>
        /// A material with forced opaque alpha and standard base RGB replacement is functionally opaque.
        /// It must evaluate to AlreadyOpaque even when the rendering mode is Cutout.
        /// </summary>
        [Test]
        public void AuthoredOpaqueMaterialWithForcedAlpha_EvaluatesToAlreadyOpaque()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_Mode", 1f);
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_Cutoff", 0.5f);
            material.SetFloat("_BlendOp", 0f);
            material.SetFloat("_SrcBlend", 1f);
            material.SetFloat("_DstBlend", 0f);
            material.SetFloat("_ZWrite", 1f);
            material.SetFloat("_ZTest", 4f);
            material.SetFloat("_AddSrcBlend", 1f);
            material.SetFloat("_AddDstBlend", 1f);
            material.SetFloat("_AlphaToCoverage", 0f);
            material.SetFloat("_AlphaPremultiply", 0f);
            material.renderQueue = 2000;
            material.SetOverrideTag("RenderType", "Opaque");

            var result = EvaluateFor(material);

            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        /// <summary>
        /// No refusal member names a non-binary <c>_AlphaForceOpaque</c>
        /// value. The value's only power is failing the already-opaque
        /// fast path's first family (non-zero mode with a force-opaque
        /// flag other than exactly 1), which drops the material into the
        /// ordinary gates. The contrast below holds everything but the
        /// flag fixed: with the flag exactly 1 the fast path classifies
        /// <c>AlreadyOpaque</c> and the outline blend pair is never read;
        /// with the flag 0.5 the fast path is denied and the first gate
        /// with an opinion refuses by name. A classification that accepted
        /// the non-binary value as forced-opaque would report
        /// <c>AlreadyOpaque</c> and fail the refusal assertion.
        /// </summary>
        [Test]
        public void NonBinaryForceOpaque_FallsThroughToTheOrdinaryGates()
        {
            var sibling = MakeCanonical(NewFixtureMaterial());
            sibling.SetFloat("_EnableOutlines", 0f);
            sibling.SetFloat("_Mode", 1f);
            sibling.SetFloat("_OutlineDstBlendAlpha", 2f);

            Assert.That(
                EvaluateFor(sibling).Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                "the binary forced-alpha sibling must fast-path");

            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_Mode", 1f);
            material.SetFloat("_AlphaForceOpaque", 0.5f);
            material.SetFloat("_OutlineDstBlendAlpha", 2f);

            AssertRefusal(
                EvaluateFor(material),
                PoiyomiOpaqueConversionRefusal.UnsupportedOutlineBlendEquation);
        }

        private static readonly (string Property, float PerturbedValue)[] EssentialOpaquePropertyPerturbations =
        {
            ("_SrcBlend", 5f),
            ("_DstBlend", 10f),
            ("_BlendOp", 1f),
            ("_ZWrite", 0f),
            ("_ZTest", 8f),
            ("_AddSrcBlend", 0f),
            ("_AddDstBlend", 0f),
            ("_AlphaToCoverage", 1f),
            ("_AlphaPremultiply", 1f),
        };

        /// <summary>
        /// Perturbing any essential opaque property must prevent AlreadyOpaque.
        /// Essential properties control RGB blend replacement, depth write, depth test, and alpha features.
        /// Perturbing the render queue or the RenderType tag must also prevent AlreadyOpaque.
        /// </summary>
        [Test]
        public void PerturbingEssentialOpaqueProperty_PreventsAlreadyOpaque()
        {
            foreach (var (property, perturbedValue) in EssentialOpaquePropertyPerturbations)
            {
                var material = MakeCanonical(NewRealMaterial());
                material.SetFloat("_EnableOutlines", 0f);
                material.SetFloat(property, perturbedValue);

                var result = EvaluateFor(material);

                Assert.That(
                    result.Outcome,
                    Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                    $"Perturbed essential property '{property}' unexpectedly retained AlreadyOpaque.");
            }

            {
                var material = MakeCanonical(NewRealMaterial());
                material.SetFloat("_EnableOutlines", 0f);
                material.SetFloat("_Mode", 1f);
                material.SetFloat("_AlphaForceOpaque", 0f);

                var result = EvaluateFor(material);

                Assert.That(
                    result.Outcome,
                    Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                    "Cutout mode without forced opaque unexpectedly retained AlreadyOpaque.");
            }

            {
                var material = MakeCanonical(NewRealMaterial());
                material.SetFloat("_EnableOutlines", 0f);
                material.renderQueue = 3000;

                Assert.That(
                    EvaluateFor(material).Outcome,
                    Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                    "Perturbed render queue unexpectedly retained AlreadyOpaque.");
            }

            {
                var material = MakeCanonical(NewRealMaterial());
                material.SetFloat("_EnableOutlines", 0f);
                material.SetOverrideTag("RenderType", "Transparent");

                Assert.That(
                    EvaluateFor(material).Outcome,
                    Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                    "Perturbed RenderType tag unexpectedly retained AlreadyOpaque.");
            }
        }

        private static readonly (string Property, float PerturbedValue)[] InactiveOpaquePropertyPerturbations =
        {
            ("_Cutoff", 0.5f),
            ("_BlendOpAlpha", 0f),
            ("_DstBlendAlpha", 10f),
            ("_OutlineDstBlendAlpha", 10f),
            ("_OutlineBlendOpAlpha", 0f),
        };

        /// <summary>
        /// Inactive properties do not affect opaque RGB rendering.
        /// Perturbing any inactive property must retain the AlreadyOpaque outcome.
        /// </summary>
        [Test]
        public void PerturbingInactiveProperty_RetainsAlreadyOpaque()
        {
            foreach (var (property, perturbedValue) in InactiveOpaquePropertyPerturbations)
            {
                var material = MakeCanonical(NewRealMaterial());
                material.SetFloat("_EnableOutlines", 0f);
                material.SetFloat(property, perturbedValue);

                var result = EvaluateFor(material);

                Assert.That(
                    result.Outcome,
                    Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque),
                    $"Perturbed inactive property '{property}' unexpectedly prevented AlreadyOpaque.");
            }
        }

        [Test]
        public void PerturbingTheEffectiveRenderQueue_PreventsAlreadyOpaque()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.renderQueue = 3000;

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        [Test]
        public void PerturbingTheRenderTypeTag_PreventsAlreadyOpaque()
        {
            var material = MakeCanonical(NewRealMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetOverrideTag("RenderType", "Transparent");

            Assert.That(
                EvaluateFor(material).Outcome,
                Is.Not.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        /// <summary>
        /// The contrast. <c>_Cutoff</c> is itself a canonical recipe property
        /// whose canonical value is 0, so a material with <c>_Cutoff &gt; 1</c>
        /// cannot have all 25 facts matching: the comparison fails, evaluation
        /// proceeds through the transformation gates, and the answer is the clip
        /// refusal - never <c>AlreadyOpaque</c>.
        /// </summary>
        [Test]
        public void CanonicalExceptCutoffAboveOne_RefusesRatherThanReportingAlreadyOpaque()
        {
            var material = MakeCanonical(NewFixtureMaterial());
            material.SetFloat("_EnableOutlines", 0f);
            material.SetFloat("_Cutoff", 1.001f);

            var result = EvaluateFor(material);

            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.Refused));
            Assert.That(
                result.Refusal,
                Is.EqualTo(PoiyomiOpaqueConversionRefusal
                    .ClipThresholdDiscardsOpaqueAlpha));
        }

        [Test]
        public void ConversionPropertyAbsent_IsCheckedBeforeTheCanonicalComparison()
        {
            var shader = Shader.Find("Unlit/Color");
            var material = Track(new Material(shader));

            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            var result = PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                CaptureConversion(material), queue, renderType);

            Assert.That(
                result.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.Refused));
            Assert.That(
                result.Refusal,
                Is.EqualTo(PoiyomiOpaqueConversionRefusal.ConversionPropertyAbsent));
        }

        // --- Effective render state and the canonical-fact comparison --------

        /// <summary>
        /// Applies the independently stated canonical tuple plus the two
        /// non-property facts. Built from the literal test data, never from the
        /// production constants.
        /// </summary>
        private static Material MakeCanonical(Material material)
        {
            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                material.SetFloat(property, value);
            }

            material.renderQueue = 2000;
            material.SetOverrideTag("RenderType", "Opaque");
            return material;
        }

        [Test]
        public void TryFindNonCanonicalFact_CanonicalMaterialHasNoDisagreement()
        {
            var material = MakeCanonical(NewRealMaterial());

            var found = PoiyomiOpaqueConversion.TryFindNonCanonicalFact(
                material, out var fact);

            Assert.That(found, Is.False, "Unexpected disagreement: " + fact);
        }

        /// <summary>
        /// Replaces ReadEffectiveRenderState_ReportsTheDeclaredQueue
        /// _WithoutAnOverride (stage 4, V12). The same declared-default
        /// read over a fresh material on the GUID-loaded bundled 9.3
        /// shader, so the vendor's own declared queue and RenderType
        /// answer, not the stand-in transcription. The bundled SubShader
        /// declares the Geometry queue and the Opaque tag, which is the
        /// declared-default half of the fresh-material AlreadyOpaque
        /// classification.
        /// </summary>
        [Test]
        public void
            ReadEffectiveRenderState_ReportsTheDeclaredQueueWithoutAnOverrideWithRealPoiyomi()
        {
            var path = AssetDatabase.GUIDToAssetPath(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed bundled Poiyomi Toon " +
                "shader asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed bundled Poiyomi Toon " +
                "shader asset must load");
            var material = Track(new Material(shader));

            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);

            Assert.That(queue, Is.Not.EqualTo(-1));
            Assert.That(queue, Is.EqualTo(2000));
            Assert.That(renderType, Is.EqualTo("Opaque"));
        }

        // --- Recipe re-attestation guard --------------------------------------

        /// <summary>
        /// The canonical Opaque tuple in <see cref="PoiyomiOpaqueConversion"/>
        /// was derived by reading the <c>_Mode</c> preset 0
        /// <c>on_value_actions</c> metadata inside the admitted 9.3.64 vendor
        /// shader. The admitted source rows in
        /// <see cref="PoiyomiSourceAttestation"/> pin that source identity.
        /// The repository ships no vendor source and no parser, so nothing
        /// else can notice that an admitted source changed underneath the
        /// recipe.
        /// <para>
        /// <strong>A row set change needs the K5 admission measurement
        /// first. Re-derive the canonical Opaque tuple from the newly
        /// measured vendor source before the row set changes.</strong>
        /// Updating these literals to make the test pass, without re-reading
        /// the new preset actions, silently converts a drift signal into a
        /// stale recipe.
        /// </para>
        /// <para>
        /// Stated literally rather than read from production, so the pin tests
        /// the pin.
        /// </para>
        /// </summary>
        [Test]
        public void PinnedVendorSourceIdentity_IsUnchangedSinceTheRecipeWasDerived()
        {
            Assert.That(
                PoiyomiMaterialSemantics.CanonicalShaderGuid,
                Is.EqualTo("9444ce77bf4418748b1e8591b9d97f85"),
                "Re-derive the canonical Opaque tuple before changing this pin. " +
                "A new row needs the K5 admission measurement first.");

            // The recipe serves the rows the 9.3 alpha rules admit. A 10.0
            // row never reaches it (2026-12-17 Poiyomi 10.0 row
            // measurement, docs/decisions.md "Attestation").
            var digests = PoiyomiSourceAttestation.AdmittedSources()
                .Where(row => row.AdmitsNineThreeAlpha)
                .Select(row => row.NormalizedSourceHash)
                .ToList();
            Assert.That(
                digests,
                Is.EquivalentTo(new[]
                {
                    "31f2ff15615c5e2ac9b05fea08b6310731394d1b5a928b16048e7bde8f8b1755",
                    "b1d9ecd3072d21db97001dd23f88d089996b809e4039891a05f64d2ffcd4df67",
                    "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4",
                    "4fd1d8c1e35bd4e81a21c1dd6545ceb022542b67aa9996cb8341da7f3b64b65f",
                }),
                "Re-derive the canonical Opaque tuple before changing this pin. " +
                "A new row needs the K5 admission measurement first.");
            Assert.That(
                digests,
                Has.Count.EqualTo(4),
                "Re-derive the canonical Opaque tuple before changing this pin. " +
                "A new row needs the K5 admission measurement first.");
        }

        // --- Conversion source evidence -------------------------------------

        /// <summary>
        /// Captures one material with the conversion request ALONE. These tests
        /// must never use or combine
        /// <c>PoiyomiMaterialSemantics.AlphaEvidenceRequest</c> to make
        /// conversion attestation succeed: closure is exactly what they exist to
        /// prove. (The relevance-isolation tests below reference both requests,
        /// solely to prove non-widening.)
        /// </summary>
        private static CapturedMaterialEvidence CaptureConversion(Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material, PoiyomiOpaqueConversion.ConversionEvidenceRequest),
            })[0];
        }

        [Test]
        public void ConversionSourceEvidence_FixtureSatisfiesTheConversionSchema()
        {
            var material = NewFixtureMaterial();

            var evidence = PoiyomiOpaqueConversion.GatherConversionSourceEvidence(
                material.shader, CaptureConversion(material));

            Assert.That(evidence.HasRequiredSchema, Is.True);
        }

        [Test]
        public void ConversionSourceEvidence_ReadsLockedStateFromItsOwnRequest()
        {
            var material = NewFixtureMaterial();
            material.SetFloat("_ShaderOptimizerEnabled", 1f);

            var evidence = PoiyomiOpaqueConversion.GatherConversionSourceEvidence(
                material.shader, CaptureConversion(material));

            Assert.That(evidence.IsLocked, Is.True);
        }

        [Test]
        public void ConversionSourceEvidence_ShaderWithoutSchemaHasNoRequiredSchema()
        {
            var shader = Shader.Find("Unlit/Color");
            Assert.That(shader, Is.Not.Null, "Built-in Unlit/Color must exist.");
            var material = Track(new Material(shader));

            var evidence = PoiyomiOpaqueConversion.GatherConversionSourceEvidence(
                material.shader, CaptureConversion(material));

            Assert.That(evidence.HasRequiredSchema, Is.False);
        }

        /// <summary>
        /// The gathered evidence feeds the existing verifier unchanged. The
        /// public fixture is not the pinned vendor shader, so an identity
        /// failure is the expected and correct outcome. Which diagnostic the
        /// verifier emits, and in what order, is covered by the existing
        /// identity-verification tests and deliberately not duplicated here -
        /// the fixture fails on shader name and hash before reaching the locked
        /// or schema branches, so asserting that ordering here would encode an
        /// unreachable expectation.
        /// </summary>
        [Test]
        public void ConversionSourceEvidence_FeedsTheExistingVerifierUnchanged()
        {
            var material = NewFixtureMaterial();

            var evidence = PoiyomiOpaqueConversion.GatherConversionSourceEvidence(
                material.shader, CaptureConversion(material));

            var verified = PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                evidence, out var diagnostic);

            Assert.That(verified, Is.False);
            Assert.That(diagnostic, Is.Not.Null);
        }

        /// <summary>
        /// Guards the fixture itself through production: the shader behind
        /// every behavioral row must survive the real capture and eligibility
        /// route without a missing conversion-read property.
        /// </summary>
        [Test]
        public void FixtureMaterial_ConvertsThroughProductionWithoutAMissingPropertyRefusal()
        {
            var material = NewFixtureMaterial();

            // Drive the same verified conversion route the behavioral rows
            // use, on a pristine fixture material with no perturbations.
            var outcome = EvaluateFor(material);

            // A fixture shader that lost a conversion-read declaration
            // refuses right here with ConversionPropertyAbsent. The refusal
            // is kind-only: to identify the property, loop the schema in
            // the failure message if wanted.
            Assert.That(
                outcome.Refusal,
                Is.Not.EqualTo(PoiyomiOpaqueConversionRefusal
                    .ConversionPropertyAbsent),
                "the fixture shader must declare every conversion-read " +
                "property, or the behavioral rows cannot trust their " +
                "preconditions");
        }
    }
}
