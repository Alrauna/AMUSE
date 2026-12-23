using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using Alrauna.Amuse.Tests.Editor.Shared;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics
{
    /// <summary>
    /// Frontend selection, and an explicit record of its public-project limit.
    /// <para>
    /// Some rows build name-mimic stand-in sources that no attestation
    /// verifies, because the exact-control proof needs an unattested source.
    /// The capture, classification, and routing rows run on the installed
    /// vendor shaders loaded by the production GUID pins, as the stage 3
    /// and stage 4 moves recorded them on 2026-11-10.
    /// </para>
    /// </summary>
    public sealed class UnityMaterialSemanticsTests
    {
        private const string TempFolder = "Assets/AmuseTests_MaterialDispatch";

        private Material _material;
        private readonly List<Material> _batchMaterials = new List<Material>();

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_MaterialDispatch");
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (_material != null)
            {
                UnityEngine.Object.DestroyImmediate(_material);
            }

            _material = null;

            foreach (var material in _batchMaterials)
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }

            _batchMaterials.Clear();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        private static void AssertAllUnknown(MaterialSemantics semantics)
        {
            Assert.That(semantics, Is.Not.Null);
            Assert.That(semantics.Alpha.IsComplete, Is.False);
        }

        [Test]
        public void AllUnknownIsUnknownInEveryOutput()
        {
            AssertAllUnknown(MaterialSemantics.AllUnknown());
        }

        // --- Falsifier 2: alpha identity verification that ignores generation. ---
        // The installed Poiyomi 10.0.29 file matches its measured row, and
        // its material declares every 9.3 alpha schema property. A verify
        // that checks the row bytes and ignores the generation would run
        // the 9.3 alpha interpreter on it and prove opaque alpha from
        // _AlphaForceOpaque. The 10.0 proximity color multiplies the alpha
        // after the forced value, which the 9.3 rules never read, so every
        // entry, including the transferred one that skips the identity
        // verify, must answer from the 10.0 rules (2026-12-18 Poiyomi 10.0
        // alpha review).
        [TestCase("e9f30272e2d12c945851329f504df73d", false)]
        [TestCase("997f84ffc30f9ca439a796739ced421c", true)]
        public void ATenZeroMaterialNeverReachesTheNineThreeAlphaRules(
            string tenZeroGuid,
            bool isTwoPass)
        {
            var expectedFamily = isTwoPass
                ? CapturedAlphaMaterialFamily.PoiyomiTwoPass
                : CapturedAlphaMaterialFamily.Poiyomi;
            var material = NewRealPoiyomiMaterial(tenZeroGuid);
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_AlphaForceOpaque2", 1f);
            material.SetFloat("_FXProximityColor", 1f);
            material.SetFloat("_FXProximityColorOverrideAlpha", 1f);

            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material });
            Assert.That(captured[0].Family, Is.EqualTo(expectedFamily));

            var plain = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                captured[0]);
            var transferred = UnityMaterialSemantics
                .AnalyzeAlphaMaterialTransferred(captured[0]);
            foreach (var analysis in new[] { plain, transferred })
            {
                AssertAllUnknown(analysis.Semantics);
                Assert.That(
                    analysis.AlphaUnknownReason?.Kind,
                    Is.EqualTo(AlphaUnknownKind.UnsupportedFeature));
                Assert.That(
                    analysis.AlphaUnknownReason.Property,
                    Is.EqualTo("_FXProximityColorOverrideAlpha"));
            }

            Assert.That(
                PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                    ((CapturedPoiyomiMaterial)captured[0]).Identity.Source, out _),
                Is.False,
                "the 9.3 alpha identity gate must refuse a 10.0 row, so " +
                "the 9.3 conversion and the base analysis refuse too");
            Assert.That(
                UnityAlphaMaterialCapture.AnalyzePoiyomi(material)
                    .IsSupportedMaterial,
                Is.False);

            // The closed capture admits the attested source, so the slot
            // reaches the 10.0 analysis.
            Assert.That(
                UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                    new[] { material },
                    new[] { expectedFamily },
                    expectedFamily == CapturedAlphaMaterialFamily.Poiyomi
                        ? Poiyomi100MaterialSemantics.CaptureRequest
                        : Poiyomi100MaterialSemantics
                            .TwoPassAlphaEvidenceRequest,
                    AlphaPolicyBounds.Inert,
                    out var outcome,
                    RegisteredSourceIdentity.Resolve),
                Is.True);
            Assert.That(outcome.UnattestedOrdinals, Is.Empty);
            Assert.That(
                UnityMaterialSemantics.AnalyzeAlphaMaterial(
                        outcome.Captured[0])
                    .AlphaUnknownReason?.Property,
                Is.EqualTo("_FXProximityColorOverrideAlpha"));
        }

        [Test]
        public void CaptureAlphaMaterialsKeepsFamilyRequestsIsolated()
        {
            var poiyomi = NewRealPoiyomiMaterial(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            poiyomi.SetFloat("_AlphaForceOpaque", 1f);
            var lilToon = TrackRealLilToon(RealLilToonMaterial.Opaque());

            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { poiyomi, lilToon });

            Assert.That(captured.Count, Is.EqualTo(2));
            Assert.That(
                captured[0].Family, Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                captured[1].Family, Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));
            Assert.Throws<ArgumentException>(
                () => captured[0].Evidence.TryGetScalar("_Invisible", out _));
            Assert.Throws<ArgumentException>(
                () => captured[1].Evidence.TryGetScalar(
                    "_AlphaForceOpaque", out _));

            var poiyomiAlpha = PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                captured[0].Evidence, out _);
            var lilToonAlpha = LilToonMaterialSemantics.InterpretVerifiedAlpha(
                captured[1].Evidence, out _);
            Assert.That(poiyomiAlpha.IsComplete, Is.True);
            Assert.That(
                poiyomiAlpha.GetCompleteValue().GetConstantValue(), Is.EqualTo(1f));
            Assert.That(lilToonAlpha.IsComplete, Is.True);
            Assert.That(
                lilToonAlpha.GetCompleteValue().GetConstantValue(),
                Is.EqualTo(1f));
        }

        /// <summary>
        /// Request selection identifies the family and hands back that family's
        /// existing alpha request. It deliberately does not attest the source:
        /// this material carries the supported shader name over a stand-in
        /// source no attestation can verify, and selection still succeeds.
        /// <see cref="ClosedCaptureRevalidatesSourceAttestation"/> is the pass
        /// that refuses it.
        /// </summary>
        // Kept stand-in on 2026-11-10: selection must succeed on a source no
        // attestation verifies. The name-mimic stand-in is the exact-control.
        [Test]
        public void SelectionIdentifiesPoiyomiWithoutAttestingSource()
        {
            var material = NewMaterial(
                "selected-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out var family, out var request, out _);

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                request,
                Is.SameAs(PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                "selection must hand back the family's existing request");
        }

        // Kept stand-in on 2026-11-10: selection must succeed on a source no
        // attestation verifies. The name-mimic stand-in is the exact-control.
        [Test]
        public void SelectionIdentifiesLilToonWithoutAttestingSource()
        {
            var material = NewMaterial(
                "selected-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out var family, out var request, out _);

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));
            Assert.That(
                request,
                Is.SameAs(LilToonMaterialSemantics.AlphaEvidenceRequest),
                "selection must hand back the family's existing request");
        }

        [Test]
        public void TwoPassUnlockedName_RoutesToPoiyomiFamily()
        {
            // The Two Pass identity is attested but was unrouted: the
            // committed selection answered unsupported for the unlocked
            // clone's name. The routed member carries its own request, and
            // the capture schema is that request alone, because conversion
            // never admits this family so there is no conversion request to
            // union.
            var material = NewRealPoiyomiMaterial(
                PoiyomiSourceAttestation.TwoPassCanonicalShaderGuid);

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out var family, out var request, out var captureSchema);

            Assert.That(selected, Is.True,
                "the Two Pass name must select, not classify unsupported");
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.PoiyomiTwoPass));
            Assert.That(
                request,
                Is.SameAs(
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest),
                "selection must hand back the Two Pass family's own request");
            Assert.That(
                captureSchema,
                Is.SameAs(
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest),
                "conversion never admits this family, so the capture " +
                "schema is the alpha request alone");

            // The Two Pass request is the plain request plus exactly the two
            // second-family scalars: the second tint and the second
            // force-opaque flag.
            Assert.That(
                PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest
                    .ScalarProperties,
                Has.Member("_AlphaForceOpaque2"));
            Assert.That(
                PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest
                    .ColorProperties,
                Has.Member("_TwoPassColor"));
            foreach (var scalar in PoiyomiMaterialSemantics
                         .AlphaEvidenceRequest.ScalarProperties)
            {
                Assert.That(
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest
                        .ScalarProperties,
                    Has.Member(scalar),
                    "the Two Pass request must keep every plain scalar: " +
                    scalar);
            }

            foreach (var color in PoiyomiMaterialSemantics
                         .AlphaEvidenceRequest.ColorProperties)
            {
                Assert.That(
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest
                        .ColorProperties,
                    Has.Member(color),
                    "the Two Pass request must keep every plain color: " +
                    color);
            }
        }

        /// <summary>
        /// --- Falsifier 2: plain capture unchanged ---
        /// A plain Toon material captures without the second-family scalars,
        /// byte for byte the committed request shape. A shared request that
        /// demanded second-family scalars from every Poiyomi material would
        /// fail the unrequested-name throws and the request membership pins.
        /// </summary>
        [Test]
        public void PlainToon_StillCapturesWithoutSecondFamilyScalars()
        {
            var material = NewRealPoiyomiMaterial(
                PoiyomiSourceAttestation.CanonicalShaderGuid);

            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material });

            Assert.That(captured.Count, Is.EqualTo(1));
            Assert.That(
                captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));

            // The plain request never names the second-family scalars, so a
            // plain capture never gathers them and any read is the
            // unrequested-name defect, exactly like a foreign property name.
            Assert.Throws<ArgumentException>(() =>
                captured[0].Evidence.TryGetScalar("_AlphaForceOpaque2", out _));
            Assert.Throws<ArgumentException>(() =>
                captured[0].Evidence.TryGetColor("_TwoPassColor", out _));

            // And the committed request vocabulary itself stays free of the
            // second family.
            Assert.That(
                PoiyomiMaterialSemantics.AlphaEvidenceRequest
                    .ScalarProperties,
                Has.No.Member("_AlphaForceOpaque2"));
            Assert.That(
                PoiyomiMaterialSemantics.AlphaEvidenceRequest
                    .ColorProperties,
                Has.No.Member("_TwoPassColor"));

            // The family map still hands back the committed static, so the
            // capture shape cannot drift for the plain Toon name.
            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out _, out var alphaRelevance, out _);
            Assert.That(selected, Is.True);
            Assert.That(
                alphaRelevance,
                Is.SameAs(PoiyomiMaterialSemantics.AlphaEvidenceRequest));
        }

        /// <summary>
        /// The one-pass and two-pass transparent shaders and their outline
        /// wrappers are admitted identities of the transparent family (S9):
        /// selection identifies them and hands back the transparent family's
        /// existing request without attesting the stand-in source, exactly
        /// like every other thin UsePass wrapper. Falsifies refusing the
        /// variants for their names after S9 pinned them.
        /// </summary>
        // Kept stand-in on 2026-11-10: the wrapper names are exact-control
        // name-mimics over an unattested source. The proof is selection on
        // exact admitted names, and selection must not attest.
        [Test]
        public void SelectionIdentifiesOnePassAndTwoPassTransparentNames()
        {
            foreach (var shaderName in new[]
                     {
                         "Hidden/lilToonOnePassTransparent",
                         "Hidden/lilToonTwoPassTransparent",
                         "Hidden/lilToonOnePassTransparentOutline",
                         "Hidden/lilToonTwoPassTransparentOutline",
                     })
            {
                var material = NewMaterial(
                    "selected-" + shaderName.Replace('/', '-') + ".shader",
                    shaderName,
                    LilToonProperties());

                var selected = UnityMaterialSemantics
                    .TrySelectAlphaMaterialRequests(
                        material, out var family, out var request, out _);

                Assert.That(selected, Is.True, shaderName);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonTransparent),
                    shaderName);
                Assert.That(
                    request,
                    Is.SameAs(
                        LilToonTransparentMaterialSemantics
                            .AlphaEvidenceRequest),
                    shaderName);
            }
        }

        /// <summary>
        /// Selection answers two separate questions for one material: what
        /// ordinary alpha proof may consider, and what the single closed
        /// capture must gather. Poiyomi is the family where they differ,
        /// because conversion reads render state alpha does not depend on.
        /// </summary>
        // Kept stand-in on 2026-11-10: the assertions pin static request
        // objects and reference identity. The stand-in keeps the selection
        // subject unattested and material-independent.
        [Test]
        public void PoiyomiCaptureSchemaCarriesConversionEvidenceAlphaRelevanceDoesNot()
        {
            var material = NewMaterial(
                "schema-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material,
                out _,
                out var alphaRelevance,
                out var captureSchema);

            Assert.That(selected, Is.True);
            Assert.That(
                alphaRelevance,
                Is.SameAs(PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                "alpha relevance must remain the family's existing request");

            // _EnableOutlines moved to the alpha request; only _ZWrite stays
            // conversion-only.
            foreach (var conversionOnly in new[] { "_ZWrite" })
            {
                CollectionAssert.Contains(
                    captureSchema.ScalarProperties,
                    conversionOnly,
                    "the capture schema must gather conversion evidence: " +
                    conversionOnly);
                CollectionAssert.Contains(
                    captureSchema.PresenceProperties,
                    conversionOnly,
                    "the capture schema must gather conversion presence: " +
                    conversionOnly);
                CollectionAssert.DoesNotContain(
                    alphaRelevance.ScalarProperties,
                    conversionOnly,
                    "conversion-only render state widened alpha relevance: " +
                    conversionOnly);
                CollectionAssert.DoesNotContain(
                    alphaRelevance.PresenceProperties,
                    conversionOnly,
                    "conversion-only render state widened alpha relevance: " +
                    conversionOnly);
            }

            CollectionAssert.IsSubsetOf(
                alphaRelevance.ScalarProperties,
                captureSchema.ScalarProperties,
                "the capture schema must still gather everything alpha needs");
            Assert.That(
                PoiyomiOpaqueConversion.ConversionEvidenceRequest
                    .TextureProperties,
                Is.Empty,
                "conversion evidence must acquire no texture");
            CollectionAssert.AreEqual(
                alphaRelevance.TextureProperties
                    .Select(value => value.PropertyName).ToArray(),
                captureSchema.TextureProperties
                    .Select(value => value.PropertyName).ToArray(),
                "conversion capture introduced a new texture acquisition");
        }

        /// <summary>
        /// lilToon has no opaque-conversion request, so its two questions have
        /// the same answer and neither may acquire conversion render state.
        /// </summary>
        // Kept stand-in on 2026-11-10: the assertions pin static request
        // objects and reference identity. The stand-in keeps the selection
        // subject unattested and material-independent.
        [Test]
        public void LilToonCaptureSchemaIsExactlyItsAlphaRelevance()
        {
            var material = NewMaterial(
                "schema-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material,
                out _,
                out var alphaRelevance,
                out var captureSchema);

            Assert.That(selected, Is.True);
            Assert.That(
                alphaRelevance,
                Is.SameAs(LilToonMaterialSemantics.AlphaEvidenceRequest));
            Assert.That(
                captureSchema,
                Is.SameAs(LilToonMaterialSemantics.AlphaEvidenceRequest),
                "lilToon has no conversion request, so its capture schema is " +
                "its alpha request");

            foreach (var conversionOnly in new[] { "_ZWrite", "_EnableOutlines" })
            {
                CollectionAssert.DoesNotContain(
                    captureSchema.ScalarProperties,
                    conversionOnly,
                    "conversion render state entered lilToon's schema: " +
                    conversionOnly);
                CollectionAssert.DoesNotContain(
                    captureSchema.PresenceProperties,
                    conversionOnly,
                    "conversion render state entered lilToon's schema: " +
                    conversionOnly);
            }
        }

        /// <summary>
        /// Selection identifies the cutout family from the exact shader name
        /// and hands back the cutout alpha request itself. As for every
        /// family, selection does not attest the source: this material
        /// carries the cutout shader name over a stand-in source no
        /// attestation can verify, and selection still succeeds.
        /// </summary>
        // Kept stand-in on 2026-11-10: selection must succeed on a source no
        // attestation verifies. The name-mimic stand-in is the exact-control.
        [Test]
        public void SelectionIdentifiesLilToonCutoutWithoutAttestingSource()
        {
            var material = NewMaterial(
                "selected-cutout.shader",
                LilToonSourceAttestation.CutoutShaderName,
                CutoutProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out var family, out var request, out _);

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.LilToonCutout));
            Assert.That(
                request,
                Is.SameAs(LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
                "selection must hand back the cutout family's existing " +
                "request");
        }

        /// <summary>
        /// The cutout frontend answers selection's two questions the way
        /// Poiyomi does: its capture schema is its alpha request combined
        /// with the lilToon conversion request, so one capture serves both
        /// the cutout alpha proof and the conversion. The combination must
        /// widen in exactly one direction: conversion render state enters
        /// the schema, and neither Poiyomi's conversion-only state nor any
        /// new texture acquisition does.
        /// </summary>
        // Kept stand-in on 2026-11-10: the assertions pin static request
        // objects and reference identity. The stand-in keeps the selection
        // subject unattested and material-independent.
        [Test]
        public void CutoutCaptureSchemaCarriesConversionEvidenceAlphaRelevanceDoesNot()
        {
            var material = NewMaterial(
                "schema-cutout.shader",
                LilToonSourceAttestation.CutoutShaderName,
                CutoutProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material,
                out _,
                out var alphaRelevance,
                out var captureSchema);

            Assert.That(selected, Is.True);
            Assert.That(
                alphaRelevance,
                Is.SameAs(LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
                "alpha relevance must remain the cutout request itself");

            // Representative conversion render state. _ZWrite is
            // conversion-only outright; _Cutoff is already a cutout theorem
            // scalar, so only its presence dimension shows the widening.
            foreach (var conversionOnly in new[] { "_ZWrite", "_Cutoff" })
            {
                CollectionAssert.Contains(
                    captureSchema.ScalarProperties,
                    conversionOnly,
                    "the capture schema must gather conversion evidence: " +
                    conversionOnly);
                CollectionAssert.Contains(
                    captureSchema.PresenceProperties,
                    conversionOnly,
                    "the capture schema must gather conversion presence: " +
                    conversionOnly);
            }

            CollectionAssert.DoesNotContain(
                alphaRelevance.ScalarProperties,
                "_ZWrite",
                "conversion-only render state widened alpha relevance: " +
                "_ZWrite");
            CollectionAssert.DoesNotContain(
                alphaRelevance.PresenceProperties,
                "_ZWrite",
                "conversion-only render state widened alpha relevance: " +
                "_ZWrite");

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "_SrcBlend", "_DstBlend", "_AlphaToMask", "_ZWrite",
                    "_ZTest", "_OffsetFactor", "_OffsetUnits", "_ColorMask",
                    "_SrcBlendAlpha", "_DstBlendAlpha", "_BlendOp",
                    "_BlendOpAlpha", "_SrcBlendFA", "_DstBlendFA",
                    "_SrcBlendAlphaFA", "_DstBlendAlphaFA", "_BlendOpFA",
                    "_BlendOpAlphaFA", "_Cutoff", "_DistanceFade",
                },
                captureSchema.PresenceProperties,
                "the cutout capture schema's presence dimension must stay " +
                "exactly the recipe plus the cutout source's own _Cutoff " +
                "and distance-fade presence");
            CollectionAssert.IsSubsetOf(
                alphaRelevance.ScalarProperties,
                captureSchema.ScalarProperties,
                "the capture schema must still gather everything alpha " +
                "needs");

            foreach (var poiyomiOnly in new[] { "_EnableOutlines" })
            {
                CollectionAssert.DoesNotContain(
                    captureSchema.ScalarProperties,
                    poiyomiOnly,
                    "Poiyomi's conversion state entered the cutout schema: " +
                    poiyomiOnly);
                CollectionAssert.DoesNotContain(
                    captureSchema.PresenceProperties,
                    poiyomiOnly,
                    "Poiyomi's conversion state entered the cutout schema: " +
                    poiyomiOnly);
            }

            CollectionAssert.AreEqual(
                alphaRelevance.TextureProperties
                    .Select(value => value.PropertyName).ToArray(),
                captureSchema.TextureProperties
                    .Select(value => value.PropertyName).ToArray(),
                "conversion capture introduced a new texture acquisition");
        }

        /// <summary>
        /// The transparent frontend answers selection's two questions the way
        /// the cutout frontend does: its capture schema is its alpha request
        /// combined with the lilToon conversion request, so one capture
        /// serves both the transparent alpha proof and the conversion — and
        /// the combination widens in exactly one direction, without the
        /// compiled-out dither toggle.
        /// </summary>
        // Kept stand-in on 2026-11-10: the assertions pin static request
        // objects and reference identity. The stand-in keeps the selection
        // subject unattested and material-independent.
        [Test]
        public void TransparentCaptureSchemaCarriesConversionEvidence()
        {
            var material = NewMaterial(
                "schema-transparent.shader",
                LilToonSourceAttestation.TransparentShaderName,
                TransparentProperties());

            var selected =
                UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                    material,
                    out var family,
                    out var alphaRelevance,
                    out var captureSchema);

            Assert.That(selected, Is.True);
            Assert.That(
                family,
                Is.EqualTo(
                    CapturedAlphaMaterialFamily.LilToonTransparent));
            Assert.That(
                alphaRelevance,
                Is.SameAs(
                    LilToonTransparentMaterialSemantics
                        .AlphaEvidenceRequest),
                "alpha relevance must remain the transparent request itself");

            foreach (var conversionOnly in
                     new[] { "_ZWrite", "_Cutoff", "_SubpassCutoff" })
            {
                CollectionAssert.Contains(
                    captureSchema.ScalarProperties, conversionOnly);
            }

            // The transparent capture must not widen the cutout or opaque
            // requests, and must not gather the compiled-out dither toggle.
            CollectionAssert.DoesNotContain(
                captureSchema.ScalarProperties, "_UseDither");
            CollectionAssert.DoesNotContain(
                captureSchema.ScalarProperties, "_EnableOutlines");
        }

        /// <summary>
        /// The anti-mutation guard for the fourth family: adding the
        /// transparent requests must leave every existing request object
        /// exactly as it was.
        /// </summary>
        [Test]
        public void ExistingRequests_AreNotMutatedByTheTransparentFamily()
        {
            // Falsifies: a shared or widened request object.
            CollectionAssert.DoesNotContain(
                LilToonCutoutMaterialSemantics.AlphaEvidenceRequest
                    .ScalarProperties,
                "_SubpassCutoff");
            CollectionAssert.Contains(
                LilToonCutoutMaterialSemantics.AlphaEvidenceRequest
                    .ScalarProperties,
                "_UseDither");
            CollectionAssert.DoesNotContain(
                LilToonCutoutSourceEligibility.SourceEvidenceRequest
                    .ScalarProperties,
                "_AlphaBoostFA");
        }

        /// <summary>
        /// Only the exact cutout name is the cutout frontend. Near-miss
        /// vendor shader names stay unsupported and yield no request and no
        /// capture schema. The transparent normal name is no longer in this
        /// list: it is its own supported family, selected by
        /// TransparentCaptureSchemaCarriesConversionEvidence, and its own
        /// near misses are covered by
        /// NearMissTransparentName_IsNeverSelectedOrAdmitted. The three
        /// outline wrapper names are no longer here either: S8 pinned them
        /// as admitted identities of their families, and S9 did the same
        /// for the one-pass and two-pass transparent variants and their
        /// outline wrappers. The two supported Multi containers are no
        /// longer here either: they classify to their own family member
        /// before resolution, selected by
        /// MultiContainersClassifyToTheMultiFamilyWithKeywordCapture. The
        /// three specialized Multi containers stay in this list - they
        /// refuse at the hub exactly as their regular counterparts do, and
        /// gain their named refusals at the resolver. The exactness of every
        /// admitted name is guarded by the off-by-one near misses below.
        /// </summary>
        // Kept stand-in on 2026-11-10: the near-miss and legacy names are
        // refusal shapes no installed shader asset carries.
        [Test]
        public void SelectionRefusesNearCutoutLilToonShaderNames()
        {
            var shaderNames = new[]
            {
                "Hidden/lilToonCutoutOutlineX",
                "Hidden/lilToonOnePassTransparentX",
                "Hidden/lilToonTwoPassTransparentX",
                "Hidden/lilToonTransparentOutlineX",
                "Hidden/lilToonOnePassTransparentOutlineX",
                "Hidden/lilToonTwoPassTransparentOutlineX",
                "Hidden/lilToonOutlineCutout",
                "Hidden/lilToonOutlineTransparent",
                "Hidden/lilToonOutlineX",
                "_lil/[Optional] lilToonOutlineOnly",
                "_lil/[Optional] lilToonOutlineOnlyCutout",
                "_lil/[Optional] lilToonOutlineOnlyTransparent",
                "Hidden/lilToonLite",
                "Hidden/lilToonLiteCutout",
                "_lil/[Optional] lilToonLiteOverlay",
                "_lil/[Optional] lilToonLiteOverlayOnePass",
                "Hidden/lilToonTessellation",
                "Hidden/lilToonTessellationCutout",
                "Hidden/lilToonRefraction",
                "Hidden/lilToonRefractionBlur",
                "Hidden/lilToonFur",
                "Hidden/lilToonFurCutout",
                "Hidden/lilToonFurTwoPass",
                "_lil/[Optional] lilToonFurOnlyTransparent",
                "_lil/[Optional] lilToonFurOnlyCutout",
                "_lil/[Optional] lilToonFurOnlyTwoPass",
                "Hidden/lilToonGem",
                "_lil/[Optional] lilToonFakeShadow",
                "_lil/[Optional] lilToonOverlay",
                "_lil/[Optional] lilToonOverlayOnePass",
                "Hidden/lilToonMultiRefraction",
                "Hidden/lilToonMultiFur",
                "Hidden/lilToonMultiGem",
                "Custom/GeneratedLilToonContainer",
            };
            var materials = NewMaterials(
                "refused-", shaderNames, CutoutProperties());

            for (var i = 0; i < shaderNames.Length; i++)
            {
                var shaderName = shaderNames[i];
                var material = materials[i];
                var selected =
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out var family,
                        out var request,
                        out var captureSchema);

                Assert.That(selected, Is.False, shaderName);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported),
                    shaderName);
                Assert.That(request, Is.Null, shaderName);
                Assert.That(captureSchema, Is.Null, shaderName);
            }
        }

        /// <summary>
        /// The two supported Multi containers classify to their own family
        /// member, with a combined Multi evidence request that asks for the
        /// keyword set: the mode-consistency gate cannot run without it, and
        /// the request carries the three Multi scalars the mode read and the
        /// gate rules consume. The closed-capture selection hands the same
        /// combined request back as the capture schema - a null there would
        /// turn the shared selection loop's sentinel path against every
        /// supported container before the one resolution point runs. The
        /// member exists only between classification and resolution - the
        /// resolver maps it onto the regular families afterwards, so no
        /// downstream switch ever sees it.
        /// Compile-fail red on the family member until Task 7 phase B.
        /// </summary>
        // --- Falsifier: a classifier that leaves the supported containers in the unsupported path, a Multi request that skips the keyword capture, or a closed-capture selection that nulls the Multi capture request, fails this fixture. ---
        [Test]
        public void MultiContainersClassifyToTheMultiFamilyWithKeywordCapture()
        {
            foreach (var shaderName in new[]
                     {
                         "_lil/lilToonMulti",
                         "Hidden/lilToonMultiOutline",
                     })
            {
                var material = NewMaterial(
                    "admitted-" + shaderName.Replace('/', '-') + ".shader",
                    shaderName,
                    MultiProperties());

                var selected =
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out var family,
                        out var alphaRelevance,
                        out var captureSchema);

                Assert.That(selected, Is.True, shaderName);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti),
                    shaderName);
                Assert.That(alphaRelevance, Is.Not.Null, shaderName);
                Assert.That(
                    alphaRelevance.CaptureKeywords, Is.True, shaderName);
                Assert.That(captureSchema, Is.Not.Null, shaderName);
                Assert.That(
                    captureSchema.CaptureKeywords, Is.True, shaderName);
                foreach (var multiScalar in new[]
                         {
                             "_TransparentMode",
                             "_UseClippingCanceller",
                             "_AsOverlay",
                         })
                {
                    CollectionAssert.Contains(
                        alphaRelevance.ScalarProperties,
                        multiScalar,
                        shaderName + " must capture " + multiScalar);
                }
            }
        }

        /// <summary>
        /// Finding 2 falsifier, part A: the family request switch answers
        /// null for the Multi family. The null reaches DeclaresCutoffFor,
        /// which then keeps the union declaration by fallback instead of by
        /// name.
        /// </summary>
        // --- Falsifier: a family switch that leaves the Multi member on the null default arm fails this fixture. ---
        [Test]
        public void AlphaRequestForTheMultiFamilyIsTheCombinedMultiRequest()
        {
            Assert.That(
                UnityMaterialSemantics.AlphaRequestForFamily(
                    CapturedAlphaMaterialFamily.LilToonMulti),
                Is.SameAs(LilToonMultiResolution.MultiEvidenceRequest));

            var material = NewMaterial(
                "multi-predicate-request.shader",
                "_lil/lilToonMulti",
                MultiProperties());
            Assert.That(
                UnityMaterialSemantics.AlphaPredicateRequestFor(
                    material,
                    CapturedAlphaMaterialFamily.LilToonMulti),
                Is.SameAs(LilToonMultiResolution.MultiEvidenceRequest));
        }

        /// <summary>
        /// A resolver-refused Multi material answers all-Unknown alpha and
        /// carries the shared Multi cause kind, whose feature field names
        /// the refusal value in words for the slot-refusal report. With the
        /// production AdmittedMultiVersions rows materialized (2.3.4
        /// measured 2026-10-01, 2.4.0 measured 2026-10-19), a captured
        /// Multi material refuses because its captured identity matches no
        /// admitted row, so this fixture exercises the real refusal
        /// transport end to end.
        /// </summary>
        // --- Falsifier: a transport that reports the generic unsupported-shader cause, or a bare Unknown with no named Multi refusal, fails this fixture. ---
        [Test]
        public void ResolverRefusedMultiMaterialCarriesUnsupportedMultiStateReason()
        {
            var material = NewMaterial(
                "refused-multi-transport.shader",
                "_lil/lilToonMulti",
                MultiProperties());

            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material });
            Assert.That(
                captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti));

            var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                captured[0]);
            AssertAllUnknown(analysis.Semantics);
            Assert.That(analysis.AlphaUnknownReason, Is.Not.Null);
            Assert.That(
                analysis.AlphaUnknownReason.Kind,
                Is.EqualTo(AlphaUnknownKind.UnsupportedMultiState));
            Assert.That(
                analysis.AlphaUnknownReason.Feature,
                Is.Not.Empty,
                "the reason must name the refusal value in words");
        }

        /// <summary>
        /// The D8 consent subject for a refused Multi material must name
        /// the actual refusal. The generic "not a verified version"
        /// wording is true for an attestation failure and false for every
        /// other Multi gate: a material refusing on mode, keywords, or the
        /// clipping canceller is verified at the source and stopped by its
        /// state. The subject carries the refusal feature words so the
        /// dialog names the real gate.
        /// </summary>
        // --- Falsifier: a pre-scan that reports every refused Multi material as an unverified version hides the gate that refused it. ---
        [Test]
        public void ConsentSubjectForRefusedMultiMaterialNamesTheRefusal()
        {
            var material = NewMaterial(
                "refused-multi-consent-subject.shader",
                "_lil/lilToonMulti",
                MultiProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsent(
                new[] { material });

            Assert.That(consent.Subjects.Count, Is.EqualTo(1));
            Assert.That(
                consent.Subjects[0],
                Does.Contain("the shader source does not verify"),
                "the subject must name the refusing gate in words");
        }

        // --- D3 approved-range consent core ---------------------------------
        //
        // The production capture derives the package version from the
        // installed package, so the version-shaped subject cases drive the
        // internal core directly with captured materials shaped exactly the
        // way the capture shapes them. The fabricated evidence carries no
        // digests, so every identity refuses the way a byte-changed install
        // refuses, whatever the captured version claims.

        private static CapturedMaterialEvidence EmptyCapturedEvidence()
        {
            return new CapturedMaterialEvidence(
                false, null, false, ColorSpace.Uninitialized,
                Array.Empty<CapturedMaterialEvidence.PresenceEntry>(),
                Array.Empty<CapturedMaterialEvidence.ScalarEntry>(),
                Array.Empty<CapturedMaterialEvidence.ColorEntry>(),
                Array.Empty<CapturedMaterialEvidence.VectorEntry>(),
                Array.Empty<CapturedMaterialEvidence.TextureEntry>(),
                Array.Empty<CapturedTextureEvidence>());
        }

        private static LilToonSourceEvidence FabricatedEvidence(
            bool hasPackage,
            string packageVersion)
        {
            return new LilToonSourceEvidence(
                LilToonSourceAttestation.SupportedShaderName,
                "df12117ecd77c31469c224178886498e",
                true,
                45f,
                hasPackage,
                hasPackage ? LilToonSourceAttestation.PackageName : null,
                packageVersion,
                null,
                null,
                null,
                null,
                false,
                0,
                new string[0],
                null,
                null);
        }

        private static CapturedAlphaMaterial RegularCaptured(
            Material material,
            bool hasPackage,
            string packageVersion)
        {
            return new CapturedLilToonMaterial(
                CapturedAlphaMaterialFamily.LilToon,
                EmptyCapturedEvidence(),
                FabricatedEvidence(hasPackage, packageVersion),
                names: new CapturedMaterialNames(shaderName: material.shader.name));
        }

        private static CapturedAlphaMaterial MultiCaptured(
            Material material,
            LilToonMultiResolutionRefusal refusal,
            bool capturedHasPackage,
            string capturedPackageVersion)
        {
            return new CapturedLilToonMaterial(
                CapturedAlphaMaterialFamily.LilToonMulti,
                EmptyCapturedEvidence(),
                null,
                names: new CapturedMaterialNames(shaderName: material.shader.name),
                multiResolution: LilToonMultiResolutionRecord.Refused(
                    refusal, capturedHasPackage, capturedPackageVersion));
        }

        // Kept stand-in on 2026-11-10: the consent rows pin refusal shapes
        // and ApprovedRangeVendorScope package state over hand-built captured
        // records. No installed material state produces them.
        [Test]
        public void ApprovedVersionProducesNoSubjectOnTheConsentCore()
        {
            // A lilToon-family captured material whose captured package
            // version is approved and whose identity refuses: the ask is
            // the only thing approval removes, so no subject and no
            // granted name, but the version arm reports the approval.
            var material = NewMaterial(
                "core-approved-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[] { RegularCaptured(material, true, "2.4.1") });

            Assert.That(consent.Subjects, Is.Empty);
            Assert.That(consent.GrantedShaderNames, Is.Empty);
            Assert.That(consent.AnyApprovedVersions, Is.True);
        }

        [Test]
        public void ApprovedByteChangedMultiProducesNoSubject()
        {
            // A refused Multi record whose captured package version is
            // approved: the identity failure is the byte-changed install's
            // failure, so the ask is suppressed the same way the regular
            // families suppress it.
            var material = NewMaterial(
                "core-approved-multi.shader",
                "_lil/lilToonMulti",
                MultiProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[]
                {
                    MultiCaptured(
                        material,
                        LilToonMultiResolutionRefusal.AttestationFailed,
                        true,
                        "2.4.1"),
                });

            Assert.That(consent.Subjects, Is.Empty);
            Assert.That(consent.AnyApprovedVersions, Is.True);
        }

        [Test]
        public void InRangeMultiStateRefusalStillProducesItsSubject()
        {
            // An in-range Multi refused on a state word, not on identity:
            // the material is verified at the source and stopped by its
            // state, so approval must not swallow the subject.
            var material = NewMaterial(
                "core-multi-state-refusal.shader",
                "_lil/lilToonMulti",
                MultiProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[]
                {
                    MultiCaptured(
                        material,
                        LilToonMultiResolutionRefusal.ClippingCancellerEnabled,
                        true,
                        "2.4.0"),
                });

            Assert.That(consent.Subjects.Count, Is.EqualTo(1));
            Assert.That(
                consent.Subjects[0],
                Does.Contain(LilToonMultiResolution.RefusalFeatureWords(
                    LilToonMultiResolutionRefusal.ClippingCancellerEnabled)));
            Assert.That(consent.AnyApprovedVersions, Is.False);
        }

        [Test]
        public void ApprovedIdentityFailureAloneEarnsTheCauseFlag()
        {
            // An approved Multi record refused on state carries no cause
            // flag. The false "did not verify" sentence must never reach
            // the preview for a verified source (spec B4).
            var material = NewMaterial(
                "helper-approved-multi-state.shader",
                "_lil/lilToonMulti",
                MultiProperties());

            Assert.That(
                UnityMaterialSemantics.IsApprovedIdentityFailure(
                    MultiCaptured(
                        material,
                        LilToonMultiResolutionRefusal.ClippingCancellerEnabled,
                        true,
                        "2.4.0")),
                Is.False);
            Assert.That(
                UnityMaterialSemantics.IsApprovedIdentityFailure(
                    MultiCaptured(
                        material,
                        LilToonMultiResolutionRefusal.AttestationFailed,
                        true,
                        "2.4.0")),
                Is.True);
        }

        [Test]
        public void LooseInstallStillProducesASubject()
        {
            // HasPackage false never approves: a loose install keeps the
            // base-commit subject.
            var material = NewMaterial(
                "core-loose-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[] { RegularCaptured(material, false, null) });

            Assert.That(consent.Subjects.Count, Is.EqualTo(1));
            Assert.That(consent.GrantedShaderNames.Count, Is.EqualTo(1));
            Assert.That(consent.AnyApprovedVersions, Is.False);
        }

        [Test]
        public void OutOfRangeVersionStillProducesASubject()
        {
            // 2.5.0 sits at the approved bound, so it is unapproved and
            // keeps the subject with its versioned witness.
            var material = NewMaterial(
                "core-out-of-range-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[] { RegularCaptured(material, true, "2.5.0") });

            Assert.That(consent.Subjects.Count, Is.EqualTo(1));
            Assert.That(consent.AnyApprovedVersions, Is.False);
        }

        [Test]
        public void ApprovedAndUnapprovedSameNamedMaterialsProduceOnlyTheOutOfRangeSubject()
        {
            // Approval is version-keyed and never populates the granted
            // names, so a same-named 2.5.0 asset cannot ride an approved
            // 2.4.1 version: exactly one subject, and the build still asks.
            var approved = NewMaterial(
                "core-same-name-approved.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());
            var unapproved = NewMaterial(
                "core-same-name-unapproved.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            Assert.That(
                approved.shader.name, Is.EqualTo(unapproved.shader.name),
                "fixture precondition: one shader name, two versions");

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { approved, unapproved },
                new[]
                {
                    RegularCaptured(approved, true, "2.4.1"),
                    RegularCaptured(unapproved, true, "2.5.0"),
                });

            Assert.That(consent.Subjects.Count, Is.EqualTo(1));
            Assert.That(
                consent.Subjects[0],
                Does.Contain(unapproved.shader.name));
            Assert.That(consent.GrantedShaderNames.Count, Is.EqualTo(1));
            Assert.That(consent.AnyApprovedVersions, Is.True,
                "the approved member still reports the version arm");
        }

        [Test]
        public void ApprovedOnlyBuildGrantsNoShaderNames()
        {
            var material = NewMaterial(
                "core-approved-only.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsentCore(
                new[] { material },
                new[] { RegularCaptured(material, true, "2.4.1") });

            Assert.That(consent.GrantedShaderNames, Is.Empty);
            Assert.That(consent.AnyApprovedVersions, Is.True);
        }

        // Kept stand-in on 2026-11-10: the legacy 9.0 name is a refusal
        // shape no installed shader asset carries.
        [Test]
        public void Legacy90ShaderName_SelectsUnsupportedFamily()
        {
            const string legacy90Name = ".poiyomi/Old Versions/9.0/Poiyomi Toon";
            var material = NewMaterial(
                "legacy90-poiyomi.shader",
                legacy90Name,
                PoiyomiProperties());

            var selected = UnityMaterialSemantics
                .TrySelectAlphaMaterialRequests(
                    material,
                    out var family,
                    out var alphaRelevance,
                    out var captureSchema);

            Assert.That(selected, Is.False);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(alphaRelevance, Is.Null);
            Assert.That(captureSchema, Is.Null);
        }

        [Test]
        public void BundledShaderName_SelectsPoiyomiFamily()
        {
            // The bundled 9.3 main name routes like the 9.3.64 name.
            var material = NewRealPoiyomiMaterial(
                PoiyomiSourceAttestation.CanonicalShaderGuid);

            var selected = UnityMaterialSemantics
                .TrySelectAlphaMaterialRequests(
                    material,
                    out var family,
                    out var request,
                    out _);

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                request,
                Is.SameAs(PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                "selection must hand back the family's existing request");
        }

        [Test]
        public void BundledTwoPassShaderName_SelectsPoiyomiTwoPassFamily()
        {
            var material = NewRealPoiyomiMaterial(
                PoiyomiSourceAttestation.TwoPassCanonicalShaderGuid);

            var selected = UnityMaterialSemantics
                .TrySelectAlphaMaterialRequests(
                    material,
                    out var family,
                    out var request,
                    out _);

            Assert.That(selected, Is.True);
            Assert.That(
                family,
                Is.EqualTo(CapturedAlphaMaterialFamily.PoiyomiTwoPass));
            Assert.That(
                request,
                Is.SameAs(
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest),
                "selection must hand back the Two Pass family's own request");
        }

        // Characterization: a bundled name no row admits stays unsupported.
        // Kept stand-in on 2026-11-10: the World name is a refusal shape no
        // installed shader asset carries.
        [Test]
        public void BundledWorldShaderName_SelectsUnsupportedFamily()
        {
            const string worldName =
                ".poiyomi/Old Versions/9.3/Poiyomi Toon World";
            var material = NewMaterial(
                "bundled-world.shader",
                worldName,
                PoiyomiProperties());

            var selected = UnityMaterialSemantics
                .TrySelectAlphaMaterialRequests(
                    material,
                    out var family,
                    out var alphaRelevance,
                    out var captureSchema);

            Assert.That(selected, Is.False);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(alphaRelevance, Is.Null);
            Assert.That(captureSchema, Is.Null);
        }

        // Kept stand-in on 2026-11-10: the legacy 9.0 name is a refusal
        // shape no installed shader asset carries.
        [Test]
        public void Legacy90Material_ProducesZeroTransferConsentSubjects()
        {
            const string legacy90Name = ".poiyomi/Old Versions/9.0/Poiyomi Toon";
            var material = NewMaterial(
                "legacy90-consent.shader",
                legacy90Name,
                PoiyomiProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsent(
                new[] { material });

            Assert.That(consent.Subjects.Count, Is.EqualTo(0));
            Assert.That(consent.GrantedShaderNames.Count, Is.EqualTo(0));
        }

        // Kept stand-in on 2026-11-10: the unverified-source consent shape
        // needs a source no attestation verifies. The stand-in is the
        // exact-control.
        [Test]
        public void UnverifiedPoiyomi_ProducesZeroTransferConsentSubjects()
        {
            var material = NewMaterial(
                "unverified-poiyomi-consent.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var consent = UnityMaterialSemantics.CollectTransferConsent(
                new[] { material });

            Assert.That(consent.Subjects.Count, Is.EqualTo(0));
            Assert.That(consent.GrantedShaderNames.Count, Is.EqualTo(0));
        }

        /// <summary>
        /// Fresh invariance row beside
        /// <see cref="LilToonCaptureSchemaIsExactlyItsAlphaRelevance"/>:
        /// adding the cutout family to the selection map must not disturb
        /// the opaque lilToon answers — both questions still return the
        /// existing reference-equal request objects.
        /// </summary>
        // Kept stand-in on 2026-11-10: the assertions pin static request
        // objects and reference identity. The stand-in keeps the selection
        // subject unattested and material-independent.
        [Test]
        public void OpaqueLilToonSelectionStaysReferenceStableBesideCutout()
        {
            var material = NewMaterial(
                "stable-opaque-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material,
                out var family,
                out var alphaRelevance,
                out var captureSchema);

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));
            Assert.That(
                alphaRelevance,
                Is.SameAs(LilToonMaterialSemantics.AlphaEvidenceRequest));
            Assert.That(
                captureSchema,
                Is.SameAs(LilToonMaterialSemantics.AlphaEvidenceRequest));
        }

        /// <summary>
        /// Routing (R4): once captured as cutout-family evidence, the alpha
        /// verdict is the cutout interpreter's verdict on the same evidence —
        /// never the opaque lilToon or Poiyomi verdict. The two arms run on
        /// real installed cutout materials loaded by the production GUID
        /// pin. The dither coverage arm must keep its proof unknown, so a
        /// routed verdict that collapses the coverage path to any constant
        /// fails. The gate-off arm carries no assigned main texture, so the
        /// declared-default theorem answers uniform opaque, and a routed
        /// verdict that answers all-Unknown there fails. Both arms also pin
        /// equality with the direct interpreter verdict on the same
        /// evidence.
        /// </summary>
        [Test]
        public void RoutedCutoutAlphaIsTheCutoutInterpreterVerdict()
        {
            var gateActive = TrackRealLilToon(RealLilToonMaterial.Cutout());
            gateActive.SetFloat("_UseDither", 1f);
            var gateOff = TrackRealLilToon(RealLilToonMaterial.Cutout());

            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { gateActive, gateOff });
            Assert.That(
                captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToonCutout));
            Assert.That(
                captured[1].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToonCutout));

            var routedActive = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                captured[0]);
            var cutoutActive = LilToonCutoutMaterialSemantics
                .InterpretVerifiedCutoutAlpha(
                    captured[0].Evidence, out _);
            Assert.That(
                routedActive.Semantics.Alpha.IsComplete,
                Is.False,
                "the active dither coverage gate must keep the routed " +
                "cutout alpha unknown, never a constant");
            Assert.That(
                routedActive.Semantics.Alpha,
                Is.EqualTo(cutoutActive),
                "the routed alpha must be the cutout interpreter's " +
                "verdict on the same evidence");

            var routedOff = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                captured[1]);
            var cutoutOff = LilToonCutoutMaterialSemantics
                .InterpretVerifiedCutoutAlpha(
                    captured[1].Evidence, out _);
            var offAlpha = routedOff.Semantics.Alpha;
            Assert.That(
                offAlpha.IsComplete &&
                    offAlpha.GetCompleteValue().Kind ==
                    ScalarSemanticValueKind.Constant &&
                    offAlpha.GetCompleteValue().GetConstantValue() == 1f,
                Is.True,
                "the gate-off declared-default material must prove " +
                "uniform opaque through the cutout interpreter");
            Assert.That(
                routedOff.Semantics.Alpha,
                Is.EqualTo(cutoutOff),
                "the routed alpha must be the cutout interpreter's " +
                "verdict on the same evidence");
        }

        /// <summary>
        /// Batch capture classifies the cutout name identically to
        /// selection — same family, and a combined capture schema whose
        /// every scalar the selection handback also names. The last
        /// assertion fails while the name map is duplicated between the two
        /// consumers, which is why the map is one function.
        /// </summary>
        [Test]
        public void CaptureAlphaMaterialsClassifiesCutoutLikeSelection()
        {
            var material = TrackRealLilToon(RealLilToonMaterial.Cutout());

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                material, out var family, out var alphaRelevance, out _);
            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material });

            Assert.That(selected, Is.True);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.LilToonCutout));
            Assert.That(
                captured[0].Family,
                Is.EqualTo(family),
                "batch capture must classify the cutout name identically " +
                "to selection");
            foreach (var name in alphaRelevance.ScalarProperties)
            {
                Assert.DoesNotThrow(
                    () => captured[0].Evidence.TryGetScalar(name, out _),
                    name + " must be captured under the alpha relevance");
            }

            Assert.Throws<ArgumentException>(
                () => captured[0].Evidence.TryGetScalar(
                    "_EnableOutlines", out _),
                "batch capture must not widen toward Poiyomi's request");
        }

        [Test]
        public void SelectionRejectsAnUnsupportedShaderFamily()
        {
            _material = new Material(Shader.Find("Unlit/Color"));

            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                _material,
                out var family,
                out var request,
                out var captureSchema);

            Assert.That(selected, Is.False);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(request, Is.Null);
            Assert.That(
                captureSchema,
                Is.Null,
                "an unsupported family must yield no capture schema either");
        }

        [Test]
        public void SelectionRejectsANullMaterial()
        {
            var selected = UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                null,
                out var family,
                out var request,
                out var captureSchema);

            Assert.That(selected, Is.False);
            Assert.That(
                family, Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(request, Is.Null);
            Assert.That(
                captureSchema,
                Is.Null,
                "an unsupported family must yield no capture schema either");
        }

        /// <summary>
        /// A mixed closed batch reports survivors and failing ordinals in one
        /// call. The public project installs no vendor shader, so no member
        /// can pass source attestation; the survivor here is the granted
        /// transferred member, whose capture is the real recorded evidence and
        /// never the unsupported sentinel.
        /// </summary>
        // Kept stand-in on 2026-11-10: the batch rows build failing members
        // no vendor produces, the closed-capture rows pin the revalidation
        // refusal of an unattested source, and the stale-evidence transferred
        // rows need captured records no real source supplies.
        [Test]
        public void MixedBatchReportsSurvivorsAndFailingOrdinals()
        {
            var healthy = NewMaterial(
                "mixed-healthy.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());
            var poison = NewMaterial(
                "mixed-poison.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var ok = UnityMaterialSemantics
                .TryCaptureClosedAlphaMaterialsTransferred(
                    new[] { healthy, poison },
                    new[]
                    {
                        CapturedAlphaMaterialFamily.LilToon,
                        CapturedAlphaMaterialFamily.Poiyomi,
                    },
                    MaterialEvidenceRequest.Combine(
                        LilToonMaterialSemantics.AlphaEvidenceRequest,
                        PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                    AlphaPolicyBounds.Inert,
                    new[] { LilToonSourceAttestation.SupportedShaderName },
                    out var outcome,
                    RegisteredSourceIdentity.Resolve);

            Assert.That(ok, Is.True);
            Assert.That(outcome.UnattestedOrdinals, Is.EqualTo(new[] { 1 }));
            Assert.That(outcome.Captured.Count, Is.EqualTo(1));
            Assert.That(
                outcome.Captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));
            Assert.That(
                outcome.Captured[0].ShaderName,
                Is.EqualTo(LilToonSourceAttestation.SupportedShaderName),
                "the survivor must be the first member's own capture, not " +
                "the unsupported sentinel");
        }

        [Test]
        public void AllFailedBatchReportsEveryOrdinalAndNoSurvivors()
        {
            var first = NewMaterial(
                "all-failed-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());
            var second = NewMaterial(
                "all-failed-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var ok = UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                new[] { first, second },
                new[]
                {
                    CapturedAlphaMaterialFamily.LilToon,
                    CapturedAlphaMaterialFamily.Poiyomi,
                },
                MaterialEvidenceRequest.Combine(
                    LilToonMaterialSemantics.AlphaEvidenceRequest,
                    PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                AlphaPolicyBounds.Inert,
                out var outcome,
                RegisteredSourceIdentity.Resolve);

            Assert.That(ok, Is.True);
            Assert.That(
                outcome.UnattestedOrdinals, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(outcome.Captured, Is.Empty);
        }

        [Test]
        public void TransferredBatchGrantsTheNamedMemberAndReportsTheRest()
        {
            var granted = NewMaterial(
                "transfer-granted.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());
            var ungranted = NewMaterial(
                "transfer-ungranted.shader",
                LilToonSourceAttestation.CutoutShaderName,
                CutoutProperties());

            var ok = UnityMaterialSemantics
                .TryCaptureClosedAlphaMaterialsTransferred(
                    new[] { granted, ungranted },
                    new[]
                    {
                        CapturedAlphaMaterialFamily.LilToon,
                        CapturedAlphaMaterialFamily.LilToonCutout,
                    },
                    MaterialEvidenceRequest.Combine(
                        LilToonMaterialSemantics.AlphaEvidenceRequest,
                        LilToonCutoutMaterialSemantics.AlphaEvidenceRequest),
                    AlphaPolicyBounds.Inert,
                    new[] { LilToonSourceAttestation.SupportedShaderName },
                    out var outcome,
                    RegisteredSourceIdentity.Resolve);

            Assert.That(ok, Is.True);
            Assert.That(outcome.UnattestedOrdinals, Is.EqualTo(new[] { 1 }));
            Assert.That(outcome.Captured.Count, Is.EqualTo(1));
            Assert.That(
                outcome.Captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));
        }

        [Test]
        public void ClosedCaptureRevalidatesLilToonSourceAttestation()
        {
            var material = NewMaterial(
                "unattested-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var success = UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                new[] { material },
                new[] { CapturedAlphaMaterialFamily.LilToon },
                LilToonMaterialSemantics.AlphaEvidenceRequest,
                AlphaPolicyBounds.Inert,
                out var outcome,
                RegisteredSourceIdentity.Resolve);

            Assert.That(success, Is.True);
            Assert.That(outcome.Captured, Is.Empty);
            Assert.That(
                outcome.UnattestedOrdinals, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void ClosedCaptureRevalidatesSourceAttestation()
        {
            var material = NewMaterial(
                "unattested-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());

            var success = UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                new[] { material },
                new[] { CapturedAlphaMaterialFamily.Poiyomi },
                PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                AlphaPolicyBounds.Inert,
                out var outcome,
                RegisteredSourceIdentity.Resolve);

            Assert.That(success, Is.True);
            Assert.That(outcome.Captured, Is.Empty);
            Assert.That(
                outcome.UnattestedOrdinals, Is.EqualTo(new[] { 0 }));
        }

        /// <summary>
        /// Finding 33 falsifier: the identity-verify gate is one rule for
        /// all five families. The transferred entry skips the verify for
        /// every family through the shared parameter, and the plain entry
        /// runs it for every family. This fixture pins the rule for both
        /// Poiyomi arms, which kept an unconditional verify before this
        /// fix. The stand-in source never attests, so the captured
        /// Poiyomi evidence is deliberately stale.
        /// </summary>
        // --- Falsifier: a Poiyomi arm that ignores the verifyIdentity parameter refuses the transferred call and fails this fixture. ---
        [Test]
        public void TransferredAnalysis_PoiyomiFamily_HonorsVerifyIdentityParameter()
        {
            var material = NewMaterial(
                "transferred-honor-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());
            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { material });

            Assert.That(
                captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));

            var honored = UnityMaterialSemantics
                .AnalyzeAlphaMaterialTransferred(captured[0]);
            var guarded = UnityMaterialSemantics
                .AnalyzeAlphaMaterial(captured[0]);

            Assert.That(
                guarded.AlphaUnknownReason.Kind,
                Is.EqualTo(AlphaUnknownKind.UnattestedShader),
                "the plain entry must re-verify the stale evidence");
            Assert.That(
                honored.AlphaUnknownReason,
                Is.Null,
                "the transferred entry must skip the identity verify " +
                "for the Poiyomi family, exactly like the lilToon arms");
            Assert.That(honored.Semantics.Alpha.IsComplete, Is.True);
        }

        /// <summary>
        /// Finding 23 falsifier: the verifyIdentity knob keeps one meaning
        /// in every family arm — false means skip verification, never
        /// "never attested". The transferred entry drives both shader
        /// families through the shared parameter, so an unattested
        /// Poiyomi-family material and an unattested lilToon-family
        /// material must both skip the identity verify instead of
        /// answering UnattestedShader. The stand-in sources never attest,
        /// so both captured evidences are deliberately stale.
        /// </summary>
        [Test]
        public void TransferredAnalysisSkipsVerificationForBothFamiliesWhenAsked()
        {
            var poiyomi = NewMaterial(
                "transferred-skip-poiyomi.shader",
                PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                PoiyomiProperties());
            var lilToon = NewMaterial(
                "transferred-skip-liltoon.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());

            var poiCaptured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { poiyomi });
            var lilCaptured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { lilToon });

            Assert.That(
                poiCaptured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                lilCaptured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.LilToon));

            var poiTransferred = UnityMaterialSemantics
                .AnalyzeAlphaMaterialTransferred(poiCaptured[0]);
            var lilTransferred = UnityMaterialSemantics
                .AnalyzeAlphaMaterialTransferred(lilCaptured[0]);

            Assert.That(
                poiTransferred.AlphaUnknownReason,
                Is.Null,
                "false means skip verification, not never attested");
            Assert.That(poiTransferred.Semantics.Alpha.IsComplete, Is.True);
            Assert.That(
                lilTransferred.AlphaUnknownReason,
                Is.Null,
                "the lilToon arm must skip the verify through the " +
                "same parameter");
            Assert.That(lilTransferred.Semantics.Alpha.IsComplete, Is.True);
        }

        [Test]
        public void AnalyzeAlphaMaterialUnsupportedFamilyIsAllUnknown()
        {
            _material = new Material(Shader.Find("Unlit/Color"));
            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(
                new[] { _material });

            Assert.That(captured.Count, Is.EqualTo(1));
            Assert.That(
                captured[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            AssertAllUnknown(
                UnityMaterialSemantics.AnalyzeAlphaMaterial(captured[0])
                    .Semantics);
        }

        // Kept stand-in on 2026-11-10: the broken-alpha fixture material is
        // a schema-lacking source. The clone-identity rows pin
        // registered-source behavior no installed material state produces.
        [Test]
        public void RegisteredCloneMaterial_ReportsTheSourceAssetPath()
        {
            var source = NewFixtureMaterialAssetWithBrokenAlpha();
            var clone = new Material(source.shader)
            {
                name = source.name + " build copy",
            };
            // The clone stays in memory, so its own project path is
            // empty. Only the registry can name the authoring asset.
            var registryGuard = new ObjectRegistryGuard();
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, clone);

                var captured = RunExistingCaptureEntry(
                    clone,
                    RegisteredSourceIdentity.Resolve);

                Assert.That(
                    captured.MaterialPath,
                    Is.EqualTo(AssetDatabase.GetAssetPath(source)));
            }
            finally
            {
                registryGuard.Dispose();
                UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        [Test]
        public void UnregisteredCloneMaterial_KeepsItsOwnIdentity()
        {
            var source = NewFixtureMaterialAssetWithBrokenAlpha();
            var clone = new Material(source.shader)
            {
                name = source.name + " build copy",
            };
            var registryGuard = new ObjectRegistryGuard();
            try
            {
                // Falsifier: an implementation that resolves through
                // the creating static lookup, or copies identity from
                // names, reports the source's path for a clone nothing
                // registered.
                var captured = RunExistingCaptureEntry(
                    clone,
                    RegisteredSourceIdentity.Resolve);

                Assert.That(captured.MaterialPath, Is.Null.Or.Empty);
                Assert.That(captured.MaterialName, Is.EqualTo(clone.name));
            }
            finally
            {
                registryGuard.Dispose();
                UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        [Test]
        public void RegisteredCloneMaterial_UnattestedSentinelNamesTheSource()
        {
            var source = NewFixtureMaterialAssetWithBrokenAlpha();
            var clone = new Material(source.shader)
            {
                name = source.name + " build copy",
            };
            // The locked-identity route constructs its sentinel from the
            // live build copy; the registry is the only witness that names
            // the authoring asset.
            var registryGuard = new ObjectRegistryGuard();
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, clone);

                var captured = UnityMaterialSemantics.UnattestedMaterial(
                    RendererAnalysisRefusal.None,
                    clone,
                    RegisteredSourceIdentity.Resolve);

                Assert.That(
                    captured.MaterialPath,
                    Is.EqualTo(AssetDatabase.GetAssetPath(source)));
                Assert.That(
                    captured.MaterialName, Is.EqualTo(source.name));
            }
            finally
            {
                registryGuard.Dispose();
                UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        /// <summary>
        /// The registered-source fixture: the same unattested lilToon
        /// stand-in the closed-capture tests build, persisted with
        /// AssetDatabase.CreateAsset so its project path exists. The
        /// material leaves the batch list first, because the shared
        /// teardown's DestroyImmediate refuses persistent assets, and the
        /// shared teardown's folder delete removes the asset.
        /// </summary>
        private Material NewFixtureMaterialAssetWithBrokenAlpha()
        {
            var material = NewMaterial(
                "registered-source-fixture.shader",
                LilToonSourceAttestation.SupportedShaderName,
                LilToonProperties());
            AssetDatabase.CreateAsset(
                material, TempFolder + "/registered-source-fixture.asset");
            _batchMaterials.Remove(material);
            return material;
        }

        /// <summary>
        /// Runs the file's closed capture entry with the registered-source
        /// lookup on the existing call. The transferred entry carries the
        /// lookup for production builds, where the granted transfer capture
        /// is what runs over registered build copies; the granted set names
        /// exactly the fixture's own shader, so the capture returns the
        /// record without touching source attestation.
        /// </summary>
        private CapturedAlphaMaterial RunExistingCaptureEntry(
            Material material,
            RegisteredSourceLookup resolveRegisteredSource)
        {
            var success = UnityMaterialSemantics
                .TryCaptureClosedAlphaMaterialsTransferred(
                    new[] { material },
                    new[] { CapturedAlphaMaterialFamily.LilToon },
                    LilToonMaterialSemantics.AlphaEvidenceRequest,
                    AlphaPolicyBounds.Inert,
                    new[] { LilToonSourceAttestation.SupportedShaderName },
                    out var outcome,
                    resolveRegisteredSource);

            Assert.That(success, Is.True, "the granted fixture must capture");
            return outcome.Captured[0];
        }

        private Material NewMaterial(
            string fileName,
            string shaderName,
            string properties)
        {
            var path = TempFolder + "/" + fileName;
            var shader = TestShaderWriter.WriteStandInShader(
                path, shaderName, properties);
            var material = new Material(shader);
            _batchMaterials.Add(material);
            return material;
        }

        // Imports all stand-ins in one batch. See
        // TestShaderWriter.WriteStandInShaders for the reason.
        private Material[] NewMaterials(
            string filePrefix,
            IReadOnlyList<string> shaderNames,
            string properties)
        {
            var standIns =
                new (string Path, string ShaderName, string Properties)[
                    shaderNames.Count];
            for (var i = 0; i < shaderNames.Count; i++)
            {
                standIns[i] = (
                    TempFolder + "/" + filePrefix
                    + shaderNames[i].Replace('/', '-') + ".shader",
                    shaderNames[i],
                    properties);
            }

            var shaders = TestShaderWriter.WriteStandInShaders(standIns);
            var materials = new Material[shaders.Length];
            for (var i = 0; i < shaders.Length; i++)
            {
                materials[i] = new Material(shaders[i]);
                _batchMaterials.Add(materials[i]);
            }

            return materials;
        }

        /// <summary>
        /// Mints one material on the installed bundled Poiyomi shader at
        /// run time. The shader loads by its production GUID pin, because
        /// a name lookup can answer with a stand-in or a foreign shader
        /// that shares the vendor name. The material joins the batch
        /// teardown list.
        /// </summary>
        private Material NewRealPoiyomiMaterial(string assetGuid)
        {
            var path = AssetDatabase.GUIDToAssetPath(assetGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed bundled Poiyomi " +
                "shader asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed bundled Poiyomi " +
                "shader asset must load");
            var material = new Material(shader);
            _batchMaterials.Add(material);
            return material;
        }

        /// <summary>
        /// Mints one material on the installed lilToon shader at run time
        /// through the shared GUID-pin helper and joins it to the batch
        /// teardown list.
        /// </summary>
        private Material TrackRealLilToon(Material material)
        {
            _batchMaterials.Add(material);
            return material;
        }

        private static string LilToonProperties()
        {
            return @"
        [HideInInspector] _lilToonVersion (""Version"", Int) = 45
        _Invisible (""Invisible"", Int) = 0
        _UDIMDiscardCompile (""UDIM"", Int) = 0
        _IDMask1 (""IDMask1"", Int) = 0
        _IDMask2 (""IDMask2"", Int) = 0
        _IDMask3 (""IDMask3"", Int) = 0
        _IDMask4 (""IDMask4"", Int) = 0
        _IDMask5 (""IDMask5"", Int) = 0
        _IDMask6 (""IDMask6"", Int) = 0
        _IDMask7 (""IDMask7"", Int) = 0
        _IDMask8 (""IDMask8"", Int) = 0
        _IDMaskControlsDissolve (""IDMaskControlsDissolve"", Int) = 0";
        }

        /// <summary>
        /// The Multi stand-in property block: the three Multi scalars the
        /// mode read and the gate rules consume, at the all-off corpus
        /// state, plus the eleven opaque coverage facts. The fixture that
        /// refuses at the resolver never reads past the attestation, so the
        /// block stays minimal on purpose.
        /// </summary>
        private static string MultiProperties()
        {
            return @"
        _TransparentMode (""TransparentMode"", Float) = 0
        _UseClippingCanceller (""ClippingCanceller"", Float) = 0
        _AsOverlay (""AsOverlay"", Float) = 0
        _Invisible (""Invisible"", Int) = 0
        _UDIMDiscardCompile (""UDIMDiscardCompile"", Int) = 0
        _IDMask1 (""IDMask1"", Int) = 0
        _IDMask2 (""IDMask2"", Int) = 0
        _IDMask3 (""IDMask3"", Int) = 0
        _IDMask4 (""IDMask4"", Int) = 0
        _IDMask5 (""IDMask5"", Int) = 0
        _IDMask6 (""IDMask6"", Int) = 0
        _IDMask7 (""IDMask7"", Int) = 0
        _IDMask8 (""IDMask8"", Int) = 0
        _IDMaskControlsDissolve (""IDMaskControlsDissolve"", Int) = 0";
        }

        /// <summary>
        /// The cutout stand-in property block: every property the cutout
        /// alpha request and the lilToon conversion request name, at
        /// gate-off defaults.
        /// </summary>
        private static string CutoutProperties()
        {
            return @"
        [HideInInspector] _lilToonVersion (""Version"", Int) = 45
        _Invisible (""Invisible"", Int) = 0
        _UDIMDiscardCompile (""UDIMDiscardCompile"", Int) = 0
        _UDIMDiscardMode (""UDIMDiscardMode"", Int) = 0
        _ShiftBackfaceUV (""ShiftBackfaceUV"", Int) = 0
        _UseParallax (""UseParallax"", Int) = 0
        _UseMain2ndTex (""UseMain2ndTex"", Int) = 0
        _UseMain3rdTex (""UseMain3rdTex"", Int) = 0
        _AlphaMaskMode (""AlphaMaskMode"", Int) = 0
        _UseDither (""UseDither"", Int) = 0
        _IDMask1 (""IDMask1"", Int) = 0
        _IDMask2 (""IDMask2"", Int) = 0
        _IDMask3 (""IDMask3"", Int) = 0
        _IDMask4 (""IDMask4"", Int) = 0
        _IDMask5 (""IDMask5"", Int) = 0
        _IDMask6 (""IDMask6"", Int) = 0
        _IDMask7 (""IDMask7"", Int) = 0
        _IDMask8 (""IDMask8"", Int) = 0
        _IDMaskControlsDissolve (""IDMaskControlsDissolve"", Int) = 0
        _Cutoff (""Cutoff"", Range(0,1)) = 0.5
        _Color (""Color"", Color) = (1,1,1,1)
        _MainTex (""Texture"", 2D) = ""white"" {}
        _DissolveParams (""DissolveParams"", Vector) = (0,0,0.5,0.1)
        _MainTex_ScrollRotate (""ScrollRotate"", Vector) = (0,0,0,0)
        _SrcBlend (""SrcBlend"", Float) = 1
        _DstBlend (""DstBlend"", Float) = 0
        _AlphaToMask (""AlphaToMask"", Float) = 0
        _ZWrite (""ZWrite"", Float) = 1
        _ZTest (""ZTest"", Float) = 4
        _OffsetFactor (""OffsetFactor"", Float) = 0
        _OffsetUnits (""OffsetUnits"", Float) = 0
        _ColorMask (""ColorMask"", Float) = 15
        _SrcBlendAlpha (""SrcBlendAlpha"", Float) = 1
        _DstBlendAlpha (""DstBlendAlpha"", Float) = 10
        _BlendOp (""BlendOp"", Float) = 0
        _BlendOpAlpha (""BlendOpAlpha"", Float) = 0
        _SrcBlendFA (""SrcBlendFA"", Float) = 1
        _DstBlendFA (""DstBlendFA"", Float) = 1
        _SrcBlendAlphaFA (""SrcBlendAlphaFA"", Float) = 0
        _DstBlendAlphaFA (""DstBlendAlphaFA"", Float) = 1
        _BlendOpFA (""BlendOpFA"", Float) = 4
        _BlendOpAlphaFA (""BlendOpAlphaFA"", Float) = 4";
        }
        /// <summary>
        /// The transparent stand-in property block: every property the
        /// transparent alpha request and the lilToon conversion request
        /// name, at the vendor defaults the fixture shader declares —
        /// including the compiled-out dither toggle the request
        /// deliberately does not gather.
        /// </summary>
        private static string TransparentProperties()
        {
            return @"
        [HideInInspector] _lilToonVersion (""Version"", Int) = 45
        _Invisible (""Invisible"", Int) = 0
        _UDIMDiscardCompile (""UDIMDiscardCompile"", Int) = 0
        _UDIMDiscardMode (""UDIMDiscardMode"", Int) = 0
        _ShiftBackfaceUV (""ShiftBackfaceUV"", Int) = 0
        _UseParallax (""UseParallax"", Int) = 0
        _UseMain2ndTex (""UseMain2ndTex"", Int) = 0
        _UseMain3rdTex (""UseMain3rdTex"", Int) = 0
        _AlphaMaskMode (""AlphaMaskMode"", Int) = 0
        _UseDither (""UseDither"", Int) = 0
        _IDMask1 (""IDMask1"", Int) = 0
        _IDMask2 (""IDMask2"", Int) = 0
        _IDMask3 (""IDMask3"", Int) = 0
        _IDMask4 (""IDMask4"", Int) = 0
        _IDMask5 (""IDMask5"", Int) = 0
        _IDMask6 (""IDMask6"", Int) = 0
        _IDMask7 (""IDMask7"", Int) = 0
        _IDMask8 (""IDMask8"", Int) = 0
        _IDMaskControlsDissolve (""IDMaskControlsDissolve"", Int) = 0
        _Cutoff (""Cutoff"", Range(0,1)) = 0.5
        _Color (""Color"", Color) = (1,1,1,1)
        _MainTex (""Texture"", 2D) = ""white"" {}
        _DissolveParams (""DissolveParams"", Vector) = (0,0,0.5,0.1)
        _MainTex_ScrollRotate (""ScrollRotate"", Vector) = (0,0,0,0)
        _AlphaBoostFA (""AlphaBoostFA"", Float) = 10
        _SubpassCutoff (""SubpassCutoff"", Range(0,1)) = 0.5
        _DistanceFade (""DistanceFade"", Vector) = (0.1,0.01,0,0)
        _SrcBlend (""SrcBlend"", Float) = 1
        _DstBlend (""DstBlend"", Float) = 10
        _AlphaToMask (""AlphaToMask"", Float) = 0
        _ZWrite (""ZWrite"", Float) = 1
        _ZTest (""ZTest"", Float) = 4
        _OffsetFactor (""OffsetFactor"", Float) = 0
        _OffsetUnits (""OffsetUnits"", Float) = 0
        _ColorMask (""ColorMask"", Float) = 15
        _SrcBlendAlpha (""SrcBlendAlpha"", Float) = 1
        _DstBlendAlpha (""DstBlendAlpha"", Float) = 10
        _BlendOp (""BlendOp"", Float) = 0
        _BlendOpAlpha (""BlendOpAlpha"", Float) = 0
        _SrcBlendFA (""SrcBlendFA"", Float) = 1
        _DstBlendFA (""DstBlendFA"", Float) = 1
        _SrcBlendAlphaFA (""SrcBlendAlphaFA"", Float) = 0
        _DstBlendAlphaFA (""DstBlendAlphaFA"", Float) = 1
        _BlendOpFA (""BlendOpFA"", Float) = 4
        _BlendOpAlphaFA (""BlendOpAlphaFA"", Float) = 4";
        }

        private static string PoiyomiProperties()
        {
            return @"
        shader_master_label (""Master"", Float) = 0
        _ShaderOptimizerEnabled (""Locked"", Float) = 0
        _MainTex (""Main"", 2D) = ""white"" {}
        _Color (""Color"", Color) = (1,1,1,1)
        _BumpMap (""Bump"", 2D) = ""bump"" {}
        _EmissionMap (""Emission"", 2D) = ""white"" {}
        _EnableEmission (""Emission 0"", Float) = 0
        _EnableEmission1 (""Emission 1"", Float) = 0
        _EnableEmission2 (""Emission 2"", Float) = 0
        _EnableEmission3 (""Emission 3"", Float) = 0
        _BlendOp (""Blend Op"", Int) = 0
        _SrcBlend (""Src Blend"", Float) = 1
        _DstBlend (""Dst Blend"", Float) = 0
        _BlendOpAlpha (""Alpha Blend Op"", Int) = 4
        _SrcBlendAlpha (""Alpha Src"", Float) = 1
        _DstBlendAlpha (""Alpha Dst"", Float) = 10
        _SrcBlend2 (""Src Blend 2"", Float) = 1
        _DstBlend2 (""Dst Blend 2"", Float) = 0
        _BlendOp2 (""Blend Op 2"", Int) = 0
        _BlendOpAlpha2 (""Alpha Blend Op 2"", Int) = 4
        _SrcBlendAlpha2 (""Alpha Src 2"", Float) = 1
        _DstBlendAlpha2 (""Alpha Dst 2"", Float) = 10
        _AlphaForceOpaque (""Force Opaque"", Float) = 1
        _MainIgnoreTexAlpha (""Ignore Alpha"", Float) = 0
        _AlphaToCoverage (""Coverage"", Float) = 0
        _AlphaSharpenedA2C (""Sharpened"", Float) = 0
        _AlphaDithering (""Dither"", Float) = 0
        _EnableDissolve (""Dissolve"", Float) = 0
        _EnableUDIMDiscardOptions (""UDIM"", Float) = 0
        _AlphaMod (""Alpha Mod"", Float) = 0
        _MainAlphaMaskMode (""Mask Mode"", Float) = 0
        _AlphaDistanceFade (""Distance"", Float) = 0
        _AlphaFresnel (""Fresnel"", Float) = 0
        _AlphaAngular (""Angular"", Float) = 0
        _AlphaAudioLinkEnabled (""Audio Alpha"", Float) = 0
        _EnableAudioLink (""Audio"", Float) = 0
        _AlphaGlobalMask (""Global Mask"", Float) = 0
        _AlphaPremultiply (""Premultiply"", Float) = 0
        _BSSEnabled (""Beat Saber"", Float) = 0
        _BackFaceEnabled (""Backface"", Float) = 0
        _RGBMaskEnabled (""RGB Mask"", Float) = 0
        _DecalEnabled (""Decal 0"", Float) = 0
        _DecalEnabled1 (""Decal 1"", Float) = 0
        _DecalEnabled2 (""Decal 2"", Float) = 0
        _DecalEnabled3 (""Decal 3"", Float) = 0
        _EnableFlipbook (""Flipbook"", Float) = 0
        _EnableRimLighting (""Rim"", Float) = 0
        _EnableRim2Lighting (""Rim 2"", Float) = 0
        _EnableDepthRimLighting (""Depth Rim"", Float) = 0
        _EnableEnvironmentalRim (""Env Rim"", Float) = 0
        _VideoEffectsEnable (""Video"", Float) = 0
        _EnableTouchGlow (""Touch"", Float) = 0
        _MatcapAlphaOverride (""MatcapAlphaOverride"", Float) = 0
        _MatcapApplyToAlphaEnabled (""MatcapApplyToAlphaEnabled"", Float) = 0
        _Matcap2AlphaOverride (""Matcap2AlphaOverride"", Float) = 0
        _Matcap2ApplyToAlphaEnabled (""Matcap2ApplyToAlphaEnabled"", Float) = 0
        _Matcap3AlphaOverride (""Matcap3AlphaOverride"", Float) = 0
        _Matcap3ApplyToAlphaEnabled (""Matcap3ApplyToAlphaEnabled"", Float) = 0
        _Matcap4AlphaOverride (""Matcap4AlphaOverride"", Float) = 0
        _Matcap4ApplyToAlphaEnabled (""Matcap4ApplyToAlphaEnabled"", Float) = 0
        _TruchetOverrideAlpha (""TruchetOverrideAlpha"", Float) = 0
        _VoronoiAffectsMaterialAlpha (""VoronoiAffectsMaterialAlpha"", Float) = 0
        _MainVertexColoringEnabled (""Vertex"", Float) = 0
        _MainTexUV (""UV"", Float) = 0
        _MainTexPan (""Pan"", Vector) = (0,0,0,0)
        _MainPixelMode (""Pixel"", Float) = 0
        _MainTexStochastic (""Stochastic"", Float) = 0";
        }

        /// <summary>
        /// The Two Pass stand-in property block: the plain block plus the
        /// second family's tint and force-opaque flag, so the routed Two
        /// Pass request finds both scalars on the material.
        /// </summary>
        private static string PoiyomiTwoPassProperties()
        {
            return PoiyomiProperties() + @"
        _AlphaForceOpaque2 (""Force Opaque Two Pass"", Float) = 1
        _TwoPassColor (""Two Pass Color"", Color) = (1,1,1,1)";
        }
    }
}
