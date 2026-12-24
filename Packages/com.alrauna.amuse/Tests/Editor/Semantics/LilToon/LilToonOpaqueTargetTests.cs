using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    /// <summary>
    /// Tests for the pinned lilToon opaque target: the canonical Opaque
    /// recipe, the transient validated clone, and the read-back validation.
    /// <para>
    /// The expected canonical tuple is stated literally here, transcribed
    /// from B1 §9 / spec §9.1, and never derived from the production
    /// constants. A test that read its expectation from
    /// <c>LilToonOpaqueTarget</c> would let a wrong production tuple test
    /// itself.
    /// </para>
    /// <para>
    /// The scrambled-and-cloned sources below are fixture stand-in
    /// materials; the tuple-carrying opaque stand-in shader
    /// <c>LilToonOpaqueConversionTest</c> supplies the attested-target
    /// stand-in for the swap tests.
    /// </para>
    /// </summary>
    // Kept stand-in reason: an independent outcome oracle. The rows pin
    // the canonical conversion tuple and refuse any render-state, tag, or
    // keyword inheritance from the source.
    public sealed class LilToonOpaqueTargetTests : LilToonFixtureTestBase
    {
        /// <summary>
        /// The complete canonical Opaque tuple, transcribed from B1 §9 / spec
        /// §9.1: eighteen scalar writes measured from the installed lilToon
        /// 2.3.4 package. The render queue (2000) and the <c>RenderType</c>
        /// tag ("Opaque") are the recipe's other two actions and are asserted
        /// separately, because they are not material properties. No
        /// <c>_Cutoff</c> write: it is eligibility-read, never written.
        /// </summary>
        private static readonly (string Property, float Value)[] ExpectedCanonicalTuple =
        {
            ("_SrcBlend", 1f),
            ("_DstBlend", 0f),
            ("_AlphaToMask", 0f),
            ("_ZWrite", 1f),
            ("_ZTest", 4f),
            ("_OffsetFactor", 0f),
            ("_OffsetUnits", 0f),
            ("_ColorMask", 15f),
            ("_SrcBlendAlpha", 1f),
            ("_DstBlendAlpha", 10f),
            ("_BlendOp", 0f),
            ("_BlendOpAlpha", 0f),
            ("_SrcBlendFA", 1f),
            ("_DstBlendFA", 1f),
            ("_SrcBlendAlphaFA", 0f),
            ("_DstBlendAlphaFA", 1f),
            ("_BlendOpFA", 4f),
            ("_BlendOpAlphaFA", 4f),
        };

        private const string ConversionTempFolder = "Assets/AmuseTests_LilToonConversion";

        // A test-only guid for imported stand-in targets. No verify joins
        // the tests that import them, so the pinned guid never gets a
        // duplicate asset.
        private const string TestOnlyStandInGuid =
            "7f3c9a1e5d2b4f68a0c4e19b3d7568f2";

        /// <summary>
        /// The Thry optimizer lock-button attribute, stated literally. The
        /// scan's subject is the vendor attribute itself; deriving it from
        /// any production constant would let production test itself, and
        /// no production constant for it exists or belongs.
        /// </summary>
        private const string ThryLockButtonAttribute =
            "ThryShaderOptimizerLockButton";

        // --- Tuple and request shape ----------------------------------------

        [Test]
        public void CanonicalOpaqueProperties_MatchTheIndependentlyStatedTuple()
        {
            var actual = LilToonOpaqueTarget.CanonicalOpaqueProperties;

            Assert.That(actual.Count, Is.EqualTo(18));
            CollectionAssert.AreEquivalent(
                ExpectedCanonicalTuple, actual.ToArray());
        }

        [Test]
        public void CanonicalNonPropertyFacts_AreQueueTwoThousandAndOpaqueTag()
        {
            Assert.That(
                LilToonOpaqueTarget.CanonicalOpaqueRenderQueue,
                Is.EqualTo(2000));
            Assert.That(
                LilToonOpaqueTarget.RenderTypeTagName,
                Is.EqualTo("RenderType"));
            Assert.That(
                LilToonOpaqueTarget.CanonicalOpaqueRenderType,
                Is.EqualTo("Opaque"));
        }

        /// <summary>
        /// The target's request is the recipe and nothing else. Falsifies a
        /// split that moved the code but kept the "tuple + 1" schema, which
        /// would leave _Cutoff — a source-eligibility fact — inside the
        /// target's evidence contract.
        /// </summary>
        [Test]
        public void RecipeEvidenceRequest_IsExactlyTheEighteenRecipeProperties()
        {
            var request = LilToonOpaqueTarget.RecipeEvidenceRequest;

            Assert.That(request.ShaderName, Is.True);
            Assert.That(request.ActiveColorSpace, Is.False);
            CollectionAssert.AreEquivalent(
                ExpectedRecipeSchema, request.PresenceProperties);
            CollectionAssert.AreEquivalent(
                ExpectedRecipeSchema, request.ScalarProperties);
            Assert.That(request.ColorProperties, Is.Empty);
            Assert.That(request.VectorProperties, Is.Empty);
            Assert.That(request.TextureProperties, Is.Empty);
            CollectionAssert.DoesNotContain(
                request.ScalarProperties,
                "_Cutoff",
                "_Cutoff is source-eligibility evidence, not target evidence");
        }

        private static readonly string[] ExpectedRecipeSchema =
        {
            "_SrcBlend", "_DstBlend", "_AlphaToMask", "_ZWrite", "_ZTest",
            "_OffsetFactor", "_OffsetUnits", "_ColorMask",
            "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp", "_BlendOpAlpha",
            "_SrcBlendFA", "_DstBlendFA", "_SrcBlendAlphaFA",
            "_DstBlendAlphaFA", "_BlendOpFA", "_BlendOpAlphaFA",
        };

        // --- Clone preparation and validation --------------------------------

        /// <summary>
        /// Writes a distinct junk value (101..118, in recipe order) into every
        /// recipe property and non-canonical queue/tag, so a clone that
        /// inherited or half-rewrote the source cannot pass read-back.
        /// </summary>
        private static void Scramble(Material material)
        {
            Assert.That(
                ExpectedCanonicalTuple.Length, Is.EqualTo(18),
                "Junk values 101..118 depend on the 18-entry recipe.");
            for (var index = 0; index < ExpectedCanonicalTuple.Length; index++)
            {
                material.SetFloat(
                    ExpectedCanonicalTuple[index].Property, 101f + index);
            }

            material.renderQueue = 3000;
            material.SetOverrideTag("RenderType", "Transparent");
            material.name = "scrambled source";
        }

        [Test]
        public void PreparedClone_RewritesEveryScrambledFactToCanonical()
        {
            var source = ConversionEligibleStandIn();
            Scramble(source);
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                Assert.That(
                    clone.GetFloat(property),
                    Is.EqualTo(value),
                    $"Prepared clone must carry canonical '{property}'.");
            }

            Assert.That(clone.renderQueue, Is.EqualTo(2000));
            Assert.That(clone.GetTag("RenderType", false), Is.EqualTo("Opaque"));
            Assert.That(clone.shader, Is.SameAs(target));
            Assert.That(
                clone.name, Is.Empty,
                "The clone is left unnamed; naming is the consumer's job.");
        }

        /// <summary>
        /// Replaces PreparedClone_IsNotPersisted (stage 3, V11). The same
        /// transient-clone proof over the installed lilToon assets: the
        /// source is a material on the GUID-loaded cutout shader and the
        /// target is the GUID-loaded main shader the production wrapper
        /// attests. The clone is transient, so preparation must not save
        /// anything.
        /// </summary>
        [Test]
        public void PreparedClone_IsNotPersistedWithRealLilToon()
        {
            var source = Track(new Material(LoadInstalledLilToonShader(
                LilToonSourceAttestation.CutoutShaderGuid,
                "lilToon cutout shader")));
            var target = LoadInstalledLilToonShader(
                LilToonSourceAttestation.SupportedShaderGuid,
                "lilToon main shader");

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(AssetDatabase.Contains(clone), Is.False);
            Assert.That(AssetDatabase.GetAssetPath(clone), Is.Empty);
        }

        /// <summary>
        /// Replaces PreparedClone_SwapsTheShaderToTheAttestedTarget
        /// (stage 3, V11). The same swap-and-read-back contract over the
        /// installed lilToon assets: the source is a material on the
        /// GUID-loaded cutout shader, the target is the GUID-loaded main
        /// shader the production wrapper attests, and the clone must
        /// carry the canonical recipe on that target while the source
        /// keeps every observed fact.
        /// </summary>
        [Test]
        public void PreparedClone_SwapsTheShaderToTheAttestedTargetWithRealLilToon()
        {
            var source = Track(new Material(LoadInstalledLilToonShader(
                LilToonSourceAttestation.CutoutShaderGuid,
                "lilToon cutout shader")));
            var before = PropertySnapshot.SnapshotFloats(source);
            var queueBefore = source.renderQueue;
            var tagBefore = source.GetTag("RenderType", false);
            var target = LoadInstalledLilToonShader(
                LilToonSourceAttestation.SupportedShaderGuid,
                "lilToon main shader");
            Assert.That(
                target, Is.Not.SameAs(source.shader),
                "The swap test needs two distinct shaders.");
            var materialsBefore = LoadedMaterialCount();

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(
                LoadedMaterialCount(),
                Is.EqualTo(materialsBefore + 1),
                "The success path must leave exactly one material, the " +
                "transient clone, and leak nothing else.");
            Assert.That(clone.shader, Is.SameAs(target));
            Assert.That(clone.shader, Is.Not.SameAs(source.shader));
            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                Assert.That(
                    clone.GetFloat(property),
                    Is.EqualTo(value),
                    $"Prepared clone must carry canonical '{property}'.");
            }

            Assert.That(clone.renderQueue, Is.EqualTo(2000));
            Assert.That(clone.GetTag("RenderType", false), Is.EqualTo("Opaque"));
            Assert.That(clone.name, Is.Empty);
            PropertySnapshot.AssertUnchanged(source, before, queueBefore, tagBefore);
        }

        // --- Mode keyword normalization on regular conversions ---------------

        /// <summary>
        /// Regular cutout-to-opaque conversions swap to a different target shader.
        /// The clone inherits keywords from the source material.
        /// Preparation must disable mode-specific cutout and overlay keywords.
        /// </summary>
        [Test]
        public void
            PrepareCanonicalOpaqueClone_RegularCutoutConversion_DisablesAllModeKeywords()
        {
            var source = NewCutoutFixtureMaterial();
            source.EnableKeyword("UNITY_UI_ALPHACLIP");
            source.EnableKeyword("UNITY_UI_CLIP_RECT");
            source.EnableKeyword("ETC1_EXTERNAL_ALPHA");
            source.EnableKeyword("_COLOROVERLAY_ON");
            var target = Shader.Find(OpaqueConversionShaderName);
            Assert.That(
                target, Is.Not.Null,
                $"Fixture shader '{OpaqueConversionShaderName}' must import.");

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(clone.IsKeywordEnabled("UNITY_UI_ALPHACLIP"), Is.False);
            Assert.That(clone.IsKeywordEnabled("UNITY_UI_CLIP_RECT"), Is.False);
            Assert.That(clone.IsKeywordEnabled("ETC1_EXTERNAL_ALPHA"), Is.False);
            Assert.That(clone.IsKeywordEnabled("_COLOROVERLAY_ON"), Is.False);
            Assert.That(
                clone.shaderKeywords,
                Does.Not.Contain("UNITY_UI_ALPHACLIP"));
            Assert.That(
                clone.shaderKeywords,
                Does.Not.Contain("UNITY_UI_CLIP_RECT"));
            Assert.That(
                clone.shaderKeywords,
                Does.Not.Contain("ETC1_EXTERNAL_ALPHA"));
            Assert.That(
                clone.shaderKeywords,
                Does.Not.Contain("_COLOROVERLAY_ON"));
        }

        /// <summary>
        /// Regular cutout-to-opaque conversions must not strip feature keywords.
        /// Keywords like normal map and emission must remain enabled on the clone.
        /// </summary>
        [Test]
        public void PrepareCanonicalOpaqueClone_PreservesFeatureKeywords()
        {
            var source = NewCutoutFixtureMaterial();
            source.EnableKeyword("_NORMALMAP");
            source.EnableKeyword("_EMISSION");
            var target = Shader.Find(OpaqueConversionShaderName);
            Assert.That(
                target, Is.Not.Null,
                $"Fixture shader '{OpaqueConversionShaderName}' must import.");

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(clone.shaderKeywords, Does.Contain("_NORMALMAP"));
            Assert.That(clone.shaderKeywords, Does.Contain("_EMISSION"));
        }

        // --- Source preservation ---------------------------------------------

        [Test]
        public void Preparation_LeavesTheScrambledSourceUntouched()
        {
            var source = ConversionEligibleStandIn();
            Scramble(source);
            var before = PropertySnapshot.SnapshotFloats(source);
            var queueBefore = source.renderQueue;
            var tagBefore = source.GetTag("RenderType", false);
            var shaderBefore = source.shader;

            Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, source.shader, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            PropertySnapshot.AssertUnchanged(source, before, queueBefore, tagBefore);
            for (var index = 0; index < ExpectedCanonicalTuple.Length; index++)
            {
                Assert.That(
                    source.GetFloat(ExpectedCanonicalTuple[index].Property),
                    Is.EqualTo(101f + index),
                    $"Source property " +
                    $"'{ExpectedCanonicalTuple[index].Property}' was mutated.");
            }

            Assert.That(source.shader, Is.SameAs(shaderBefore));
        }

        // --- Multi container clone recipe ------------------------------------

        // For a Multi source the conversion's target is the source asset
        // itself: the clone stays on its container, takes the canonical
        // eighteen-property recipe, and must land at the explicit canonical
        // render facts - RenderType Opaque and queue 2000 on BOTH containers,
        // never the outline container's declared 2900 - plus the exact
        // mode-0 keyword set written through the keyword API (spec
        // "Conversion recipe" 1-3). The fixtures drive the production recipe
        // with the two container stand-ins and label each assertion's
        // expected phase-A state honestly.

        private const string MultiBaseContainerShaderName =
            "Hidden/Alrauna/AmuseTests/LilToonMultiContainerTest";
        private const string MultiOutlineContainerShaderName =
            "Hidden/Alrauna/AmuseTests/LilToonMultiOutlineContainerTest";

        /// <summary>
        /// Creates a Multi container stand-in material with the mode and
        /// both gate scalars set explicitly, so no fixture depends on
        /// stand-in shader defaults - the same discipline the Multi
        /// resolution and gate fixtures use.
        /// </summary>
        private Material NewMultiContainerMaterial(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            Assert.That(
                shader, Is.Not.Null,
                $"Fixture shader '{shaderName}' must import.");
            var material = Track(new Material(shader));
            material.SetFloat("_TransparentMode", 0f);
            material.SetFloat("_UseClippingCanceller", 0f);
            material.SetFloat("_AsOverlay", 0f);
            return material;
        }

        /// <summary>
        /// Writes the same junk values as <see cref="Scramble"/> into the
        /// eighteen recipe floats but leaves the render queue and the
        /// RenderType tag at the container's own declared form, so an
        /// outline-container fixture observes exactly the
        /// container-inheritance alternative - Transparent at 2900 - when
        /// the recipe fails to write the canonical facts.
        /// </summary>
        private static void ScrambleRecipeFloats(Material material)
        {
            Assert.That(
                ExpectedCanonicalTuple.Length, Is.EqualTo(18),
                "Junk values 101..118 depend on the 18-entry recipe.");
            for (var index = 0; index < ExpectedCanonicalTuple.Length; index++)
            {
                material.SetFloat(
                    ExpectedCanonicalTuple[index].Property, 101f + index);
            }
        }

        /// <summary>
        /// The base container's clone lands at the explicit canonical
        /// render facts even when the source material carries a non-opaque
        /// vendor form. The recipe runs against the source asset itself,
        /// so the clone also stays on its container.
        /// <para>
        /// Phase-A expectation: green on these assertions - the recipe's
        /// queue and tag writes are already unconditional on every path.
        /// The fixture stays as the falsifier that pins the explicit-write
        /// contract against a recipe that inherits the source's render
        /// state.
        /// </para>
        /// </summary>
        // --- Falsifier: a recipe that inherits the source's render state instead of writing the canonical facts lands the clone at the vendor form and fails this fixture. ---
        [Test]
        public void
            ModeZeroBaseContainerCloneLandsAtRenderTypeOpaqueAndQueueTwoThousand()
        {
            var source = NewMultiContainerMaterial(
                MultiBaseContainerShaderName);
            Scramble(source);
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                Assert.That(
                    clone.GetFloat(property),
                    Is.EqualTo(value),
                    $"Prepared clone must carry canonical '{property}'.");
            }

            Assert.That(clone.renderQueue, Is.EqualTo(2000));
            Assert.That(
                clone.GetTag("RenderType", false), Is.EqualTo("Opaque"));
            Assert.That(
                clone.shader, Is.SameAs(target),
                "the Multi clone stays on its own container");
            Assert.That(clone.name, Is.Empty);
        }

        /// <summary>
        /// The outline container declares RenderType Transparent at queue
        /// 2900. The recipe writes the explicit canonical facts on both
        /// containers - the binding decision against the vendor form whose
        /// empty override resolves per container - so the clone reads
        /// Opaque/2000 at the material level, never the container's
        /// declared 2900.
        /// <para>
        /// Phase-A expectation: green on these assertions, for the same
        /// reason as the base container fixture. The fixture stays as the
        /// falsifier for the rejected alternative: any recipe that leaves
        /// the clone at container defaults produces Transparent/2900 here.
        /// </para>
        /// </summary>
        // --- Falsifier: a recipe that inherits container tags lands the outline clone at Transparent/2900 and fails this fixture. ---
        [Test]
        public void
            ModeZeroOutlineContainerCloneLandsAtOpaqueAndQueueTwoThousandInsteadOfTheContainerDefault()
        {
            var source = NewMultiContainerMaterial(
                MultiOutlineContainerShaderName);
            Assert.That(
                source.renderQueue, Is.EqualTo(2900),
                "the outline container stand-in must declare queue 2900; " +
                "the fixture only means something against that form");
            Assert.That(
                source.GetTag("RenderType", true),
                Is.EqualTo("Transparent"),
                "the outline container stand-in must declare RenderType " +
                "Transparent; the fixture only means something against " +
                "that form");
            ScrambleRecipeFloats(source);
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            foreach (var (property, value) in ExpectedCanonicalTuple)
            {
                Assert.That(
                    clone.GetFloat(property),
                    Is.EqualTo(value),
                    $"Prepared clone must carry canonical '{property}'.");
            }

            Assert.That(
                clone.renderQueue, Is.EqualTo(2000),
                "the clone must carry the explicit canonical queue, not " +
                "the outline container's declared 2900");
            Assert.That(
                clone.GetTag("RenderType", false),
                Is.EqualTo("Opaque"),
                "the clone must carry the override tag written at the " +
                "material level; the container's declared tag is not " +
                "canonical");
            Assert.That(
                clone.shader, Is.SameAs(target),
                "the Multi clone stays on its own container");
        }

        /// <summary>
        /// The clone's keyword set is exactly the mode-0 derivation set.
        /// This source presents one enabled alpha feature keyword,
        /// <c>_COLOROVERLAY_ON</c>; at mode 0 the derivation produces no
        /// keyword for it (the alpha mask keyword needs a mode other than
        /// zero), and the source presents no dissolve, distance fade, or
        /// outline-tone facts, so the mode-0 set is empty. The clone must
        /// carry exactly that empty set.
        /// <para>
        /// Phase-A expectation: red - the recipe did not write the keyword
        /// set at phase A, and the material copy carries the source's enabled
        /// keyword onto the clone.
        /// </para>
        /// </summary>
        // --- Falsifier: a recipe that copies the source keywords keeps _COLOROVERLAY_ON on the clone and fails this fixture. ---
        [Test]
        public void
            ModeZeroCloneCarriesExactlyTheModeZeroKeywordSetDroppingTheSourceOverlayKeyword()
        {
            var source = NewMultiContainerMaterial(
                MultiBaseContainerShaderName);
            source.shaderKeywords = new[] { "_COLOROVERLAY_ON" };
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(
                clone.shaderKeywords, Is.Empty,
                "the mode-0 derivation set for this source is empty; a " +
                "recipe that copies the source keywords keeps " +
                "'_COLOROVERLAY_ON' on the clone");
        }

        /// <summary>
        /// The clone renders mode 0 by keyword evidence: the clone's
        /// captured keyword set feeds the Multi mode-consistency gate at
        /// mode 0 and admits, and the clone's captured
        /// <c>_TransparentMode</c> reads zero. Property reads alone prove
        /// nothing; the gate is the same verdict the routing ran on the
        /// source, now run on the recipe's output.
        /// <para>
        /// Phase-A expectation: red - the recipe did not write the keyword
        /// set at phase A, so the clone still carried the source's
        /// <c>_COLOROVERLAY_ON</c>, which the gate refuses at mode 0 as a
        /// keyword and mode mismatch.
        /// </para>
        /// </summary>
        // --- Falsifier: a recipe that forgets the keyword write leaves the gate refusing the clone and fails this fixture. ---
        [Test]
        public void
            ModeZeroCloneProvesItsRenderModeThroughTheGateOnTheCapturedKeywordEvidence()
        {
            var source = NewMultiContainerMaterial(
                MultiBaseContainerShaderName);
            source.shaderKeywords = new[] { "_COLOROVERLAY_ON" };
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            var cloneEvidence = UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    clone, MultiCloneEvidenceRequest()),
            })[0];

            Assert.That(
                LilToonMultiModeGate.Evaluate(cloneEvidence, 0, out _),
                Is.True,
                "the clone's captured keyword set must be exactly the " +
                "mode-0 derivation set the gate admits");
            Assert.That(
                cloneEvidence.TryGetScalar("_TransparentMode", out var mode),
                Is.True,
                "the clone capture must carry '_TransparentMode'");
            Assert.That(
                mode, Is.EqualTo(0f),
                "the clone's captured mode must read zero");
        }

        /// <summary>
        /// The Multi opaque clone must write _TransparentMode to zero.
        /// The source material starts with a non-zero mode value.
        /// The prepared clone must clear the mode to zero.
        /// It must pass canonical fact validation.
        /// </summary>
        [TestCase(1f)]
        [TestCase(2f)]
        public void
            PrepareCanonicalOpaqueClone_MultiContainer_SetsTransparentModeZero(
                float initialTransparentMode)
        {
            var source = NewMultiContainerMaterial(
                MultiBaseContainerShaderName);
            source.SetFloat("_TransparentMode", initialTransparentMode);
            var target = source.shader;

            var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

            Assert.That(
                clone.GetFloat("_TransparentMode"),
                Is.EqualTo(0f),
                "The opaque clone must write _TransparentMode to zero.");
            Assert.That(
                LilToonOpaqueTarget.TryFindNonCanonicalFact(clone, out var fact),
                Is.False,
                $"The opaque clone must have no non-canonical facts, but found: {fact}");
        }

        /// <summary>
        /// A non-zero _TransparentMode value is not canonical.
        /// The method must identify _TransparentMode as the non-canonical fact.
        /// </summary>
        [TestCase(1f)]
        [TestCase(2f)]
        public void
            TryFindNonCanonicalFact_MultiContainerWithNonZeroMode_IdentifiesTransparentMode(
                float nonZeroMode)
        {
            var material = NewMultiContainerMaterial(
                MultiBaseContainerShaderName);
            material.SetFloat("_TransparentMode", nonZeroMode);

            var found = LilToonOpaqueTarget.TryFindNonCanonicalFact(
                material, out var factName);

            Assert.That(found, Is.True);
            Assert.That(factName, Is.EqualTo("_TransparentMode"));
        }

        /// <summary>
        /// The closed request the clone capture runs under: the three Multi
        /// scalars the mode read and the gate rules consume, plus the
        /// keyword set. The request names exactly the facts the fixture
        /// asserts, so the gate's missing-fact policy decides everything
        /// the request does not carry.
        /// </summary>
        private static MaterialEvidenceRequest MultiCloneEvidenceRequest()
        {
            return new MaterialEvidenceRequest(
                shaderName: false,
                activeColorSpace: false,
                presenceProperties: Array.Empty<string>(),
                scalarProperties: new[]
                {
                    "_TransparentMode",
                    "_UseClippingCanceller",
                    "_AsOverlay",
                },
                colorProperties: Array.Empty<string>(),
                vectorProperties: Array.Empty<string>(),
                textureProperties:
                    Array.Empty<TexturePropertyEvidenceRequest>(),
                captureKeywords: true);
        }

        /// <summary>
        /// Loads an installed lilToon shader by its production GUID pin.
        /// The GUID load is the only reliable resolve, because a name
        /// lookup can answer with a stand-in or a foreign shader that
        /// shares the vendor name.
        /// </summary>
        private static Shader LoadInstalledLilToonShader(
            string assetGuid,
            string shaderLabel)
        {
            var path = AssetDatabase.GUIDToAssetPath(assetGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed " + shaderLabel +
                " asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed " + shaderLabel +
                " asset must load");
            return shader;
        }

        // --- Validation failure policy ---------------------------------------

        private static int LoadedMaterialCount()
        {
            return Resources.FindObjectsOfTypeAll<Material>().Length;
        }

        /// <summary>
        /// Writes, imports, and returns a temp stand-in shader without
        /// authoring a .meta (Unity generates it on import). The caller owns
        /// the folder cleanup.
        /// </summary>
        private static Shader ImportTempShader(string fileName, string shaderText)
        {
            if (!AssetDatabase.IsValidFolder(ConversionTempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_LilToonConversion");
            }

            // Resolves by asset path, never by shader name: several stand-ins
            // carry the vendor's own name, and a name lookup could answer
            // with the installed vendor asset instead of this temp file.
            return TestShaderWriter.WriteTestShader(
                ConversionTempFolder + "/" + fileName, shaderText);
        }

        private static void DeleteConversionTempFolder()
        {
            if (AssetDatabase.IsValidFolder(ConversionTempFolder))
            {
                AssetDatabase.DeleteAsset(ConversionTempFolder);
            }
        }

        /// <summary>
        /// A target that is missing one recipe property makes that write a
        /// silent no-op, so read-back disagrees and preparation must fail
        /// loudly: an <see cref="InvalidOperationException"/>, with the failed
        /// clone destroyed first so nothing leaks.
        /// </summary>
        [Test]
        public void CloneWithTargetMissingARecipeProperty_ThrowsAndDestroysTheClone()
        {
            var missingBlendOpFa =
                "Shader \"Hidden/Alrauna/AmuseTests/LilToonConversionMissingBlendOpFA\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _Cutoff (\"Cutoff\", Range(0,1)) = 0.5\n" +
                "        _SrcBlend (\"SrcBlend\", Float) = 1\n" +
                "        _DstBlend (\"DstBlend\", Float) = 0\n" +
                "        _AlphaToMask (\"AlphaToMask\", Float) = 0\n" +
                "        _ZWrite (\"ZWrite\", Float) = 1\n" +
                "        _ZTest (\"ZTest\", Float) = 4\n" +
                "        _OffsetFactor (\"OffsetFactor\", Float) = 0\n" +
                "        _OffsetUnits (\"OffsetUnits\", Float) = 0\n" +
                "        _ColorMask (\"ColorMask\", Float) = 15\n" +
                "        _SrcBlendAlpha (\"SrcBlendAlpha\", Float) = 1\n" +
                "        _DstBlendAlpha (\"DstBlendAlpha\", Float) = 10\n" +
                "        _BlendOp (\"BlendOp\", Float) = 0\n" +
                "        _BlendOpAlpha (\"BlendOpAlpha\", Float) = 0\n" +
                "        _SrcBlendFA (\"SrcBlendFA\", Float) = 1\n" +
                "        _DstBlendFA (\"DstBlendFA\", Float) = 1\n" +
                "        _SrcBlendAlphaFA (\"SrcBlendAlphaFA\", Float) = 0\n" +
                "        _DstBlendAlphaFA (\"DstBlendAlphaFA\", Float) = 1\n" +
                "        // _BlendOpFA deliberately absent.\n" +
                "    }\n" +
                "\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\" = \"Opaque\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n";

            try
            {
                var target = ImportTempShader(
                    "LilToonConversionMissingBlendOpFA.shader",
                    missingBlendOpFa);
                var source = Track(new Material(target));
                var materialsBefore = LoadedMaterialCount();

                Assert.Throws<InvalidOperationException>(
                    () => LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

                Assert.That(
                    LoadedMaterialCount(),
                    Is.EqualTo(materialsBefore),
                    "The failed clone must be destroyed before the throw.");
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        /// <summary>
        /// Characterization of the named non-canonical read-back failure
        /// (Finding 42). A target that declares <c>_TransparentMode</c>
        /// while the source carries a non-zero value makes the clone read
        /// back non-canonical on the regular conversion path: the recipe
        /// writes that scalar only on the Multi path, so the copied value
        /// survives to the read-back. Preparation must throw the
        /// <see cref="InvalidOperationException"/> with the failed clone
        /// destroyed, so the material count stays flat. This pin passes
        /// before the try and finally change as well: the named site
        /// already destroyed the clone explicitly.
        /// </summary>
        [Test]
        public void PrepareCanonicalOpaqueClone_ReadBackFailure_DestroysTheClone()
        {
            var declaringTransparentModeTarget =
                "Shader \"Hidden/Alrauna/AmuseTests/LilToonConversionDeclaresTransparentMode\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _Cutoff (\"Cutoff\", Range(0,1)) = 0.5\n" +
                "        _SrcBlend (\"SrcBlend\", Float) = 1\n" +
                "        _DstBlend (\"DstBlend\", Float) = 0\n" +
                "        _AlphaToMask (\"AlphaToMask\", Float) = 0\n" +
                "        _ZWrite (\"ZWrite\", Float) = 1\n" +
                "        _ZTest (\"ZTest\", Float) = 4\n" +
                "        _OffsetFactor (\"OffsetFactor\", Float) = 0\n" +
                "        _OffsetUnits (\"OffsetUnits\", Float) = 0\n" +
                "        _ColorMask (\"ColorMask\", Float) = 15\n" +
                "        _SrcBlendAlpha (\"SrcBlendAlpha\", Float) = 1\n" +
                "        _DstBlendAlpha (\"DstBlendAlpha\", Float) = 10\n" +
                "        _BlendOp (\"BlendOp\", Float) = 0\n" +
                "        _BlendOpAlpha (\"BlendOpAlpha\", Float) = 0\n" +
                "        _SrcBlendFA (\"SrcBlendFA\", Float) = 1\n" +
                "        _DstBlendFA (\"DstBlendFA\", Float) = 1\n" +
                "        _SrcBlendAlphaFA (\"SrcBlendAlphaFA\", Float) = 0\n" +
                "        _DstBlendAlphaFA (\"DstBlendAlphaFA\", Float) = 1\n" +
                "        _BlendOpFA (\"BlendOpFA\", Float) = 4\n" +
                "        _BlendOpAlphaFA (\"BlendOpAlphaFA\", Float) = 4\n" +
                "        _TransparentMode (\"TransparentMode\", Float) = 0\n" +
                "    }\n" +
                "\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\" = \"Opaque\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
            var modeOneSource =
                "Shader \"Hidden/Alrauna/AmuseTests/LilToonConversionModeOneSource\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        _TransparentMode (\"TransparentMode\", Float) = 1\n" +
                "    }\n" +
                "\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\" = \"TransparentCutout\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n";

            try
            {
                var target = ImportTempShader(
                    "LilToonConversionDeclaresTransparentMode.shader",
                    declaringTransparentModeTarget);
                var sourceShader = ImportTempShader(
                    "LilToonConversionModeOneSource.shader",
                    modeOneSource);
                var source = Track(new Material(sourceShader));
                // Stated explicitly so the pin does not depend on a stand-in
                // default: the value must survive the material copy, and a
                // copy carries only values the source's own shader declares.
                source.SetFloat("_TransparentMode", 1f);
                var materialsBefore = LoadedMaterialCount();

                var thrown = Assert.Throws<InvalidOperationException>(
                    () => LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        source, target, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

                Assert.That(
                    thrown.Message,
                    Does.Contain("did not read back canonical"));
                Assert.That(
                    thrown.Message,
                    Does.Contain("_TransparentMode"),
                    "The read-back site must be the named failure that threw.");
                Assert.That(
                    LoadedMaterialCount(),
                    Is.EqualTo(materialsBefore),
                    "The failed clone must be destroyed before the throw.");
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        [Test]
        public void OpaqueTargetGather_UsesTargetNameNotCutoutSourceName()
        {
            var source = Track(ConversionEligibleStandIn());
            var captured = UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    source,
                    LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
            })[0];
            try
            {
                var target = ImportTempShader(
                    "lilToon.shader",
                    ValidStandInLilToonSource(TestOnlyStandInGuid));
                Assert.That(target, Is.Not.Null);

                Assert.That(
                    LilToonSourceAttestation.TryGatherSourceEvidenceForShaderName(
                        target, captured, out var targetEvidence, out _),
                    Is.True);

                Assert.That(targetEvidence.ShaderName, Is.EqualTo(target.name));
                Assert.That(
                    targetEvidence.ShaderName,
                    Is.Not.EqualTo(captured.ShaderName));
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        /// <summary>
        /// The production wrapper refuses any shader named <c>lilToon</c>
        /// whose asset GUID is not the attested pin: the recipe is measured
        /// against the pinned 2.3.4 asset, so a wrong target is an
        /// environment regression, not a conversion input. The temp stand-in
        /// carries the right name and the wrong GUID, forcing the GUID
        /// mismatch arm; the throw must happen before any clone exists.
        /// </summary>
        [Test]
        public void ProductionWrapper_WrongGuidShader_ThrowsBeforeAnyClone()
        {
            var wrongGuidLilToon =
                "Shader \"lilToon\"\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n";

            try
            {
                ImportTempShader("lilToon.shader", wrongGuidLilToon);
                var source = Track(ConversionEligibleStandIn());
                var captured = UnityMaterialEvidenceCapture.Capture(new[]
                {
                    new MaterialEvidenceCaptureInput(
                        source,
                        LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
                })[0];
                var materialsBefore = LoadedMaterialCount();

                Assert.Throws<InvalidOperationException>(
                    () => LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        source, captured, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

                Assert.That(
                    LoadedMaterialCount(),
                    Is.EqualTo(materialsBefore),
                    "The wrapper must refuse before any clone exists.");
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        [Test]
        public void GatherSourceEvidenceForShaderName_UsesTargetShaderName_NotSourceEvidenceShaderName()
        {
            var source = Track(ConversionEligibleStandIn());
            var captured = UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    source,
                    LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
            })[0];
            // The matched path needs a pinned target name. The stand-in
            // carries the pinned opaque name, so the profile lookup
            // matches and the gather runs. No verify joins this test, so
            // the stand-in carries a test-only guid and never duplicates
            // the pinned asset identity.
            try
            {
                var target = ImportTempShader(
                    "lilToon.shader",
                    ValidStandInLilToonSource(TestOnlyStandInGuid));
                Assert.That(target, Is.Not.Null);

                var matched = LilToonSourceAttestation
                    .TryGatherSourceEvidenceForShaderName(
                        target, captured, out var targetEvidence, out _);
                Assert.That(matched, Is.True);

                Assert.That(targetEvidence.ShaderName, Is.EqualTo(target.name));
                Assert.That(targetEvidence.ShaderName, Is.Not.EqualTo(captured.ShaderName));
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        [Test]
        public void ProductionWrapper_NullTarget_ThrowsArgumentNullException()
        {
            var source = ConversionEligibleStandIn();

            Assert.Throws<ArgumentNullException>(
                () => LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                    source, (Shader)null, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));
        }

        [Test]
        public void PrepareCanonicalOpaqueClone_WithTargetAttestationSeam_Succeeds()
        {
            var originalVerifier = LilToonOpaqueTarget.VerifyTargetIdentity;
            LilToonSourceEvidence observedEvidence = null;

            try
            {
                LilToonOpaqueTarget.VerifyTargetIdentity = (LilToonSourceEvidence ev, out LilToonSemanticDiagnostic diag) =>
                {
                    observedEvidence = ev;
                    diag = null;
                    return true;
                };

                var targetShader = ImportTempShader(
                    "lilToon.shader",
                    ValidStandInLilToonSource(LilToonSourceAttestation.SupportedShaderGuid));

                var source = Track(ConversionEligibleStandIn());
                var captured = UnityMaterialEvidenceCapture.Capture(new[]
                {
                    new MaterialEvidenceCaptureInput(
                        source,
                        LilToonTransparentSourceEligibility.ConversionEvidenceRequest),
                })[0];

                var clone = Track(LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                    source, captured, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

                Assert.That(clone, Is.Not.Null);
                Assert.That(clone.shader, Is.SameAs(targetShader));
                Assert.That(observedEvidence, Is.Not.Null);
                Assert.That(observedEvidence.ShaderName, Is.EqualTo(targetShader.name));
                Assert.That(observedEvidence.ShaderName, Is.Not.EqualTo(captured.ShaderName));
            }
            finally
            {
                LilToonOpaqueTarget.VerifyTargetIdentity = originalVerifier;
                DeleteConversionTempFolder();
            }
        }

        [Test]
        public void PrepareCanonicalOpaqueClone_DefaultVerifier_AcceptsTheGenuineTargetAndRejectsStandIns()
        {
            var vendorTarget = Shader.Find(
                LilToonSourceAttestation.SupportedShaderName);
            if (vendorTarget != null)
            {
                // jp.lilxyzw.liltoon is installed: the genuine opaque
                // target resolves by name, and the default verifier must
                // accept it against the pinned identity. No stand-in is
                // imported here: the pinned GUID is the vendor asset's own
                // GUID, and a second asset carrying it corrupts asset
                // resolution.
                var source = Track(ConversionEligibleStandIn());
                var captured = UnityMaterialEvidenceCapture.Capture(new[]
                {
                    new MaterialEvidenceCaptureInput(
                        source,
                        LilToonTransparentSourceEligibility
                            .ConversionEvidenceRequest),
                })[0];

                var clone = Track(
                    LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        source, captured, UnityMaterialEvidenceCapture.CaptureWithoutPredicate));

                Assert.That(clone, Is.Not.Null);
                Assert.That(clone.shader, Is.SameAs(vendorTarget));
                return;
            }

            // Vendor absent: a stand-in carries the pinned GUID and name,
            // so the verifier must pass the identity checks that depend on
            // the material and refuse on the pass the profile names, which
            // nothing in this project then resolves.
            ImportTempShader(
                "lilToon.shader",
                ValidStandInLilToonSource(LilToonSourceAttestation.SupportedShaderGuid));
            try
            {
                var source = Track(ConversionEligibleStandIn());
                var captured = UnityMaterialEvidenceCapture.Capture(new[]
                {
                    new MaterialEvidenceCaptureInput(
                        source,
                        LilToonTransparentSourceEligibility
                            .ConversionEvidenceRequest),
                })[0];

                var ex = Assert.Throws<InvalidOperationException>(() =>
                {
                    LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        source, captured, UnityMaterialEvidenceCapture.CaptureWithoutPredicate);
                });

                Assert.That(
                    ex.Message,
                    Does.Not.Contain("shader asset GUID"),
                    "Target shader with matching GUID must not fail source attestation on GUID.");
                Assert.That(
                    ex.Message,
                    Does.Contain(LilToonSourceAttestation.PassShaderName),
                    "Target shader with matching GUID must fail on missing pass shader.");
            }
            finally
            {
                DeleteConversionTempFolder();
            }
        }

        /// <summary>
        /// Verification task V1 of the transient-unlock design, spec
        /// section 16: the attested canonical opaque target shader declares
        /// no Thry lock-button attribute. The attribute is what makes the
        /// upload-time lock process a material on machines with Thry
        /// installed, so a declaration on the pinned target would expose
        /// AMUSE's canonical materials to that lock. That is a recorded
        /// consent exposure, never an inherited silence: every surface
        /// checked here fails with a message naming the exposure, so a
        /// future shader bump surfaces it instead of passing silently.
        /// The target resolves through the production attestation seam,
        /// and the scan runs against the attested identity, never a typed
        /// shader name. First-run green is characterization: the observed
        /// scan found zero occurrences on any surface.
        /// </summary>
        [Test]
        public void
            AttestedCanonicalOpaqueTarget_CarriesNoThryShaderOptimizerLockButtonAttribute()
        {
            // Resolve the target name through the production routing, the
            // decision the conversion itself makes for an attested cutout
            // source. The precondition assert is a tripwire, not a proof:
            // if the routing ever moves the target to another asset, this
            // test must fail here instead of scanning the wrong shader.
            var targetName = LilToonSourceAttestation
                .ResolveCanonicalTargetShaderName(
                    LilToonSourceAttestation.CutoutShaderName);
            Assert.That(
                targetName,
                Is.EqualTo(LilToonSourceAttestation.SupportedShaderName),
                "the canonical opaque routing moved off the pinned " +
                "target; re-derive this scan against the new target " +
                "before trusting a green result");

            var target = Shader.Find(targetName);
            if (target == null)
            {
                Assert.Ignore(
                    "the jp.lilxyzw.liltoon package 2.4.1 is not installed"
                    + " in this project; the pinned opaque target cannot"
                    + " resolve. Install it to run this verification.");
            }

            // The attestation reads the shader-format stamp off captured
            // material evidence, exactly as the production wrapper feeds
            // it, so the capture uses the production conversion request.
            var captured = UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    Track(new Material(target)),
                    LilToonCutoutSourceEligibility
                        .ConversionEvidenceRequest),
            })[0];

            Assert.That(
                LilToonSourceAttestation.TryGatherSourceEvidenceForShaderName(
                    target, captured, out var evidence, out _),
                Is.True);
            Assert.That(
                LilToonSourceAttestation.TryVerifyIdentityForShaderName(
                    evidence, out var diagnostic),
                Is.True,
                "the pinned opaque target failed source attestation: "
                + (diagnostic != null ? diagnostic.Detail : "no detail")
                + ". Re-derive the pins before trusting any scan.");

            // Surface 1: the declared property attributes Unity compiles
            // for the target, the surface the upload-time lock's property
            // predicate reads.
            var offendingProperties = new List<string>();
            var count = target.GetPropertyCount();
            for (var index = 0; index < count; index++)
            {
                foreach (var attribute in target.GetPropertyAttributes(index))
                {
                    if (string.Equals(
                            attribute,
                            ThryLockButtonAttribute,
                            StringComparison.Ordinal))
                    {
                        offendingProperties.Add(
                            target.GetPropertyName(index));
                    }
                }
            }

            Assert.That(
                offendingProperties, Is.Empty,
                "the attested canonical opaque target shader declares '" +
                ThryLockButtonAttribute + "' on " +
                offendingProperties.Count + " declared property or "
                + "properties: the upload-time lock processes AMUSE's "
                + "canonical materials on machines with Thry installed. "
                + "Record the exposure and obtain consent; never "
                + "inherit it silently.");

            // Surface 2: the attested source text of both pinned assets,
            // so a declaration the property API does not surface still
            // fails by name.
            Assert.That(
                evidence.ShaderCanonicalization.CanonicalSource,
                Does.Not.Contain(ThryLockButtonAttribute),
                "the attested canonical opaque target shader's own "
                + "source declares '" + ThryLockButtonAttribute + "'. "
                + "The upload-time lock processes AMUSE's canonical "
                + "materials on machines with Thry installed. Record "
                + "the exposure and obtain consent; never inherit it "
                + "silently.");
            Assert.That(
                evidence.PassCanonicalization.CanonicalSource,
                Does.Not.Contain(ThryLockButtonAttribute),
                "the attested opaque pass asset's source declares '"
                + ThryLockButtonAttribute + "'. The upload-time lock "
                + "processes AMUSE's canonical materials on machines "
                + "with Thry installed. Record the exposure and obtain "
                + "consent; never inherit it silently.");
        }

        private static string ValidStandInLilToonSource(string guid)
        {
            if (!AssetDatabase.IsValidFolder(ConversionTempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_LilToonConversion");
            }

            File.WriteAllText(
                ConversionTempFolder + "/lilToon.shader.meta",
                "fileFormatVersion: 2\n" +
                "guid: " + guid + "\n" +
                "ShaderImporter:\n" +
                "  externalObjects: {}\n" +
                "  defaultTextures: []\n" +
                "  nonModifiableTextures: []\n" +
                "  userData: \n" +
                "  assetBundleName: \n" +
                "  assetBundleVariant: \n");

            return
                "Shader \"lilToon\"\n" +
                "{\n" +
                "    Properties\n" +
                "    {\n" +
                "        [HideInInspector] _lilToonVersion (\"Version\", Int) = 45\n" +
                "        _Cutoff (\"Cutoff\", Range(0,1)) = 0.5\n" +
                "        _SrcBlend (\"SrcBlend\", Float) = 1\n" +
                "        _DstBlend (\"DstBlend\", Float) = 0\n" +
                "        _AlphaToMask (\"AlphaToMask\", Float) = 0\n" +
                "        _ZWrite (\"ZWrite\", Float) = 1\n" +
                "        _ZTest (\"ZTest\", Float) = 4\n" +
                "        _OffsetFactor (\"OffsetFactor\", Float) = 0\n" +
                "        _OffsetUnits (\"OffsetUnits\", Float) = 0\n" +
                "        _ColorMask (\"ColorMask\", Float) = 15\n" +
                "        _SrcBlendAlpha (\"SrcBlendAlpha\", Float) = 1\n" +
                "        _DstBlendAlpha (\"DstBlendAlpha\", Float) = 10\n" +
                "        _BlendOp (\"BlendOp\", Float) = 0\n" +
                "        _BlendOpAlpha (\"BlendOpAlpha\", Float) = 0\n" +
                "        _SrcBlendFA (\"SrcBlendFA\", Float) = 1\n" +
                "        _DstBlendFA (\"DstBlendFA\", Float) = 1\n" +
                "        _SrcBlendAlphaFA (\"SrcBlendAlphaFA\", Float) = 0\n" +
                "        _DstBlendAlphaFA (\"DstBlendAlphaFA\", Float) = 1\n" +
                "        _BlendOpFA (\"BlendOpFA\", Float) = 4\n" +
                "        _BlendOpAlphaFA (\"BlendOpAlphaFA\", Float) = 4\n" +
                "    }\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Tags { \"RenderType\" = \"Opaque\" }\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
        }

        /// <summary>
        /// The conversion-eligible stand-in is the schema-complete cutout
        /// source. Its defaults are canonical except
        /// <c>_AlphaToMask = 1</c>, which conversion writes but deliberately
        /// does not gate (spec §9.3).
        /// </summary>
        private Material ConversionEligibleStandIn()
        {
            return NewCutoutFixtureMaterial();
        }
    }
}
