using Alrauna.Amuse.Tests.Editor.Shared;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using TextureWrapMode = Alrauna.Amuse.Editor.Semantics.TextureWrapMode;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The barrier's alpha-separation preparation: conversion-relevance
    /// resolution, per-slot conversion admission, the single shader-family
    /// branch, the opaque mappings and both clone kinds.
    /// <para>
    /// Preparation mutates nothing but AMUSE-owned transient objects; the
    /// build avatar is written only by the later apply pass. Every falsifier
    /// asserts its closure and alpha-analysis preconditions so it cannot pass
    /// through an earlier refusal.
    /// </para>
    /// </summary>
    // Kept stand-in reason: exact falsifier control. The Multi schema rows
    // inject keyword and container states no vendor write produces, the
    // approved-range rows swap the pinned install, the name-mimic rows
    // carry a near-miss identity, and the mixed Poiyomi rows keep stage
    // 4's sibling fixtures. The moved rows run on the installed shaders.
    public sealed class AlphaSeparationPreparationTests
    {
        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void PinPerTextureAnisotropicFiltering()
        {
            _filteringPin = new AnisotropicFilteringPin();
        }

        [TearDown]
        public void RestoreAnisotropicFiltering()
        {
            _filteringPin.Dispose();
        }

        /// <summary>
        /// The avatar-level preparation decision carries its refusal as a
        /// closed enum member, not a free string: the single gate that may
        /// refuse the mutation names its refusal, and <c>None</c> is never
        /// a refusal.
        /// </summary>
        [Test]
        public void ThePreparationDecisionCarriesANamedRefusalNotAFreeString()
        {
            var decision = AmusePreparationDecision.Refused(
                PreparationRefusal.StaleSamplingPolicy);
            Assert.That(
                decision.Refusal,
                Is.EqualTo(PreparationRefusal.StaleSamplingPolicy));
            Assert.That(
                AmusePreparationDecision.Refused(PreparationRefusal.None)
                    .IsPrepared,
                Is.True);
        }

        /// <summary>
        /// Replaces CandidateRendererProducesARetainedRecord (stage 4,
        /// V12). The same retained-record assertions over a material on
        /// the GUID-loaded bundled 9.3 shader, driven through the
        /// production barrier with no seams.
        /// </summary>
        [Test]
        public void CandidateRendererProducesARetainedRecordWithRealPoiyomi()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE prepared candidate real");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = NewRealPoiyomiOpaqueMaterial();
                var renderer = AddSingleTriangleRenderer(root, material, out mesh);

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must produce one opaque " +
                    "candidate triangle, or there is no candidate slot to retain");

                Assert.That(amuse.Separation, Is.Not.Null);
                Assert.That(amuse.Separation.Renderers, Has.Count.EqualTo(1));

                var prepared = amuse.Separation.Renderers[0];
                Assert.That(prepared.Target.Renderer, Is.SameAs(renderer));
                Assert.That(prepared.Target.ExpectedMesh, Is.SameAs(mesh));
                Assert.That(
                    prepared.Target.ExpectedMaterialSlotCount, Is.EqualTo(1));
                Assert.That(prepared.RendererPath, Is.Empty);
                Assert.That(prepared.Plan.OpaqueTriangleCount, Is.EqualTo(1));

                Assert.That(prepared.CandidateSlots, Has.Count.EqualTo(1));
                var slot = prepared.CandidateSlots[0];
                Assert.That(
                    slot.Plan.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.WhollyOpaqueCandidate));
                Assert.That(slot.Plan.SourceMaterialBindingIndex, Is.Zero);
                Assert.That(slot.Plan.OpaqueTriangleOrdinals,
                    Is.EqualTo(new[] { 0 }));
                Assert.That(slot.Plan.TransparentTriangleOrdinals, Is.Empty);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>
        /// Replaces PreparationDoesNotMutateTheBuildAvatar (stage 4,
        /// V12). The same non-mutation contract over a material on the
        /// GUID-loaded bundled 9.3 shader, driven through the production
        /// barrier with no seams.
        /// </summary>
        [Test]
        public void PreparationDoesNotMutateTheBuildAvatarWithRealPoiyomi()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE prepared without mutation real");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = NewRealPoiyomiOpaqueMaterial();
                var renderer = AddSingleTriangleRenderer(root, material, out mesh);
                var originalMaterials = renderer.sharedMaterials;

                amuse = RunProductionBarrier(root);

                Assert.That(amuse.Separation, Is.Not.Null,
                    "fixture precondition: nothing was prepared, so the " +
                    "non-mutation would hold vacuously");
                Assert.That(
                    amuse.Separation.CreatedClones, Is.Not.Empty,
                    "fixture precondition: the material must convert, or " +
                    "the transient boundary proves nothing");

                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(originalMaterials),
                    "the barrier must not mutate the build avatar");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
                Assert.That(mesh.subMeshCount, Is.EqualTo(1));
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.Zero);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>
        /// Replaces RendererWithoutAnOpaqueCandidateRetainsNothing
        /// (stage 4, V12). The same no-candidate outcome over a
        /// transparent material on the GUID-loaded bundled 9.3 shader,
        /// driven through the production barrier with no seams.
        /// </summary>
        [Test]
        public void RendererWithoutAnOpaqueCandidateRetainsNothingWithRealPoiyomi()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE no candidate real");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;

            try
            {
                material = NewRealPoiyomiTransparentMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);

                var amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzed, not " +
                    "refused, or the absent record would prove nothing");
                Assert.That(
                    amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must reach analysis");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.Zero,
                    "fixture precondition: the material must prove no triangle " +
                    "opaque");

                Assert.That(
                    amuse.Separation, Is.Null,
                    "a renderer with no opaque candidate has nothing to prepare");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(null);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Falsifier 12: AlreadyOpaque maps without a clone ----------------

        [Test]
        public void AlreadyOpaqueMapsToItselfWithoutAClone()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE already opaque");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = CanonicalOpaqueMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);

                var amuseState = RunBarrier(root);
                amuse = amuseState;

                Assert.That(amuseState.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuseState.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the canonical material must still " +
                    "prove its triangle opaque");
                Assert.That(amuseState.Separation, Is.Not.Null);

                var slot = amuseState.Separation.Renderers[0]
                    .CandidateSlots.Single();
                Assert.That(
                    amuseState.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.Zero,
                    "the canonical material must classify AlreadyOpaque, not " +
                    "refuse");

                Assert.That(amuseState.Separation.CreatedClones, Is.Empty,
                    "an AlreadyOpaque source maps to itself and never " +
                    "enters CreatedClones");
                Assert.That(
                    amuseState.Separation.OpaqueBySource[material],
                    Is.SameAs(material),
                    "AlreadyOpaque must map the source material to itself " +
                    "by reference");
                Assert.That(
                    slot.OpaqueOfAdmitted[material], Is.SameAs(material),
                    "the slot's mapping must carry the identity");
                Assert.That(amuseState.Separation.Renderers[0].MeshClone,
                    Is.Null);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Falsifier 3: no split anywhere, no mesh clone -------------------

        [Test]
        public void NoSplitAnywhereCreatesNoMeshClone()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE no split no clone");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);

                amuse = RunBarrier(root);

                Assert.That(amuse.Separation, Is.Not.Null,
                    "fixture precondition: a candidate renderer must be " +
                    "retained, or the null clone proves nothing");
                foreach (var prepared in amuse.Separation.Renderers)
                {
                    Assert.That(prepared.MeshClone, Is.Null,
                        "a renderer whose plan requires no split must never " +
                        "clone its mesh");
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Falsifier 11: conversion-only animation -------------------------

        [Test]
        public void
            ConversionOnlyAnimationAwayFromDefaultRefusesAndToDefaultPrepares()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);

            // Baseline: unanimated, the slot converts.
            var baselineRoot = new GameObject("AMUSE zwrite unanimated");
            FixtureAvatarIdentity.AttachVrcDescriptor(baselineRoot);
            baselineRoot.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(baselineRoot);
            Material baselineMaterial = null;
            Mesh baselineMesh = null;
            AmusePlatformFinishState baseline = null;
            try
            {
                baselineMaterial = VerifiedOpaqueZWriteDefaultMaterial();
                AddSingleTriangleRenderer(
                    baselineRoot, baselineMaterial, out baselineMesh);
                baseline = RunBarrier(baselineRoot);
                Assert.That(baseline.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the unanimated build must " +
                    "produce exactly one opaque candidate triangle");
                Assert.That(baseline.Separation, Is.Not.Null);
                Assert.That(
                    baseline.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.Zero);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(baseline);
                if (baselineMesh != null)
                    UnityEngine.Object.DestroyImmediate(baselineMesh);
                UnityEngine.Object.DestroyImmediate(baselineRoot);
                if (baselineMaterial != null)
                    UnityEngine.Object.DestroyImmediate(baselineMaterial);
            }

            // (a) Animated away from the serialized default: conversion
            // admission refuses, but the alpha analysis is bit-for-bit
            // unaffected.
            var refusedRoot = new GameObject("AMUSE zwrite animated to 0");
            FixtureAvatarIdentity.AttachVrcDescriptor(refusedRoot);
            refusedRoot.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(refusedRoot);
            Material refusedMaterial = null;
            Mesh refusedMesh = null;
            AnimationClip refusedClip = null;
            AnimatorController refusedController = null;
            AmusePlatformFinishState refused = null;
            try
            {
                refusedMaterial = VerifiedOpaqueZWriteDefaultMaterial();
                Assert.That(
                    refusedMaterial.GetFloat("_ZWrite"), Is.EqualTo(1f),
                    "fixture precondition: the material's serialized " +
                    "_ZWrite default must be 1");
                AddSingleTriangleRenderer(
                    refusedRoot, refusedMaterial, out refusedMesh);
                refusedClip = NewFloatClip(
                    "AMUSE zwrite to zero", string.Empty,
                    "material._ZWrite", 0f);
                refusedController = AlphaSeparationTestLifecycle.NewController(
                    refusedRoot, "AMUSE zwrite to zero graph", refusedClip);

                refused = RunBarrier(refusedRoot);

                Assert.That(refused.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(refused.OpaqueCandidateTriangleCount,
                    Is.EqualTo(baseline.OpaqueCandidateTriangleCount),
                    "conversion-only animation must not change the alpha " +
                    "proof's candidate accounting");
                Assert.That(refused.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                Assert.That(
                    refused.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.EqualTo(1),
                    "animating a conversion-read property away from the " +
                    "material's serialized default must refuse admission");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(refused);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(refusedRoot, refusedController);
                if (refusedMesh != null)
                    UnityEngine.Object.DestroyImmediate(refusedMesh);
                UnityEngine.Object.DestroyImmediate(refusedRoot);
                if (refusedMaterial != null)
                    UnityEngine.Object.DestroyImmediate(refusedMaterial);
                if (refusedClip != null) UnityEngine.Object.DestroyImmediate(refusedClip);
                if (refusedController != null)
                    DestroyControllerGraph(refusedController);
            }

            // (b) Animated to the serialized default: the slot prepares.
            var preparedRoot = new GameObject("AMUSE zwrite animated to 1");
            FixtureAvatarIdentity.AttachVrcDescriptor(preparedRoot);
            preparedRoot.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(preparedRoot);
            Material preparedMaterial = null;
            Mesh preparedMesh = null;
            AnimationClip preparedClip = null;
            AnimatorController preparedController = null;
            AmusePlatformFinishState prepared = null;
            try
            {
                preparedMaterial = VerifiedOpaqueZWriteDefaultMaterial();
                AddSingleTriangleRenderer(
                    preparedRoot, preparedMaterial, out preparedMesh);
                preparedClip = NewFloatClip(
                    "AMUSE zwrite to one", string.Empty,
                    "material._ZWrite", 1f);
                preparedController = AlphaSeparationTestLifecycle.NewController(
                    preparedRoot, "AMUSE zwrite to one graph", preparedClip);

                prepared = RunBarrier(preparedRoot);

                Assert.That(prepared.OpaqueCandidateTriangleCount,
                    Is.EqualTo(baseline.OpaqueCandidateTriangleCount),
                    "conversion-only animation must not change the alpha " +
                    "proof's candidate accounting");
                Assert.That(prepared.Separation, Is.Not.Null,
                    "the animated value equals the serialized default, so " +
                    "the slot must prepare");
                Assert.That(prepared.Separation.CreatedClones,
                    Has.Count.EqualTo(1));
                Assert.That(
                    prepared.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.Zero);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(prepared);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(preparedRoot, preparedController);
                if (preparedMesh != null)
                    UnityEngine.Object.DestroyImmediate(preparedMesh);
                UnityEngine.Object.DestroyImmediate(preparedRoot);
                if (preparedMaterial != null)
                    UnityEngine.Object.DestroyImmediate(preparedMaterial);
                if (preparedClip != null)
                    UnityEngine.Object.DestroyImmediate(preparedClip);
                if (preparedController != null)
                    DestroyControllerGraph(preparedController);
            }
        }

        // --- Coverage Task 3: renderer-scoped conversion invalidation --------
        //
        // The conversion scope re-resolves the captured bindings a second
        // time, against the union of the conversion-capable families' own
        // requests. Three renderer-wide facts refuse every candidate slot
        // of the renderer there, through RefuseEveryCandidateSlot: a
        // binding the union cannot recognize, conversion-relevant state
        // under an additive layer, and conversion-relevant state under an
        // unnormalized Direct blend tree. Each test below drives one arm
        // and asserts the renderer-wide refusal count directly, plus a
        // zero on the per-slot admission bucket, so the refusal cannot
        // pass through per-slot conversion admission instead.

        /// <summary>
        /// A conversion-relevant scalar animated through the indexed
        /// material prefix stays outside the alpha request, so the
        /// renderer reaches preparation with its alpha proof untouched.
        /// The conversion union cannot map the indexed binding, so every
        /// candidate slot is refused once and nothing is retained.
        /// </summary>
        [Test]
        public void UnrecognizedConversionBinding_RefusesEveryCandidateSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE unrecognized conversion binding");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            try
            {
                material = VerifiedOpaqueZWriteDefaultMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);
                clip = NewFloatClip(
                    "AMUSE zwrite indexed prefix", string.Empty,
                    "material[0]._ZWrite", 0f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE unrecognized binding graph", clip);

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the indexed material prefix must stay outside the " +
                    "alpha request, so the analysis cannot refuse the " +
                    "renderer");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the single slot must hold " +
                    "exactly one opaque candidate triangle");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionBindingUnrecognized),
                    Is.EqualTo(1),
                    "a renderer-wide unrecognized conversion binding must " +
                    "refuse every candidate slot exactly once");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.Zero,
                    "the renderer-wide refusal must fire before per-slot " +
                    "conversion admission runs");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null)
                    UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                    UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null)
                    DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Conversion-relevant animated state under an additive layer
        /// invalidates every candidate slot of the renderer. The additive
        /// flag alone stays outside the alpha request, so the renderer
        /// reaches preparation and the conversion scope refuses it there.
        /// </summary>
        [Test]
        public void ConversionStateUnderAdditiveLayer_RefusesEveryCandidateSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE additive conversion state");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            try
            {
                material = VerifiedOpaqueZWriteDefaultMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);
                clip = NewFloatClip(
                    "AMUSE zwrite under additive layer", string.Empty,
                    "material._ZWrite", 0f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE additive conversion graph", clip);
                var layers = controller.layers;
                layers[0].blendingMode =
                    AnimatorLayerBlendingMode.Additive;
                controller.layers = layers;

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the conversion-only binding must stay outside the " +
                    "alpha request, so the analysis cannot refuse the " +
                    "renderer for the additive layer");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the single slot must hold " +
                    "exactly one opaque candidate triangle");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionStateUnderAdditiveLayer),
                    Is.EqualTo(1),
                    "conversion-relevant state under an additive layer " +
                    "must refuse every candidate slot exactly once");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.Zero,
                    "the renderer-wide refusal must fire before per-slot " +
                    "conversion admission runs");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null)
                    UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                    UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null)
                    DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Conversion-relevant animated state on an Override layer stays
        /// provable when a separate transform-only additive layer exists.
        /// Provenance is per clip. The additive pose clip must not refuse
        /// the renderer. The Override conversion state still refuses
        /// admission on its own merits.
        /// </summary>
        [Test]
        public void
            ConversionStateOnOverrideLayerBesideAdditivePoseLayer_NarrowsRefusal()
        {
            // --- Falsifier 3: an implementation that narrows the slot twin by renderer-scope facts alone, or that keeps reading the deleted graph-wide boolean through a leftover alias, either over-refuses this fixture or fails to compile. This test must fail it. ---
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE override conversion beside additive pose");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimationClip poseClip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            try
            {
                material = VerifiedOpaqueZWriteDefaultMaterial();
                var renderer =
                    AddSingleTriangleRenderer(root, material, out mesh);
                clip = NewFloatClip(
                    "AMUSE zwrite on override layer", string.Empty,
                    "material._ZWrite", 0f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE override conversion graph", clip);
                poseClip = new AnimationClip { name = "AMUSE additive pose" };
                AnimationUtility.SetEditorCurve(
                    poseClip,
                    EditorCurveBinding.FloatCurve(
                        string.Empty,
                        typeof(Transform),
                        "m_LocalPosition.x"),
                    AnimationCurve.Constant(0f, 1f, 0f));
                controller.AddLayer("L1");
                var layers = controller.layers;
                layers[1].blendingMode =
                    AnimatorLayerBlendingMode.Additive;
                controller.layers = layers;
                controller.layers[1].stateMachine.AddState("S0").motion =
                    poseClip;

                // No-op guard: the fixture really carries an additive
                // sourced clip. The narrowing assertions below prove the
                // per-clip provenance narrowing, and this guard catches
                // the loss of the additive pose layer.
                var rendererPath = AnimationUtility.CalculateTransformPath(
                    renderer.transform, root.transform);
                var bindings = GenericPlatformAnimatorBindings.Instance;
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                Assert.That(graph.Refusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "fixture precondition: the committed graph capture " +
                    "must succeed");
                var evidence = UnityAnimationEvidenceCapture.Capture(
                    rendererPath,
                    renderer.sharedMaterials,
                    graph,
                    bindings,
                    AlphaPolicyBounds.Inert,
                    out _);
                Assert.That(
                    evidence.Clips.Count(clipEvidence =>
                        clipEvidence.IsFromAdditiveLayer),
                    Is.EqualTo(1),
                    "no-op guard: the additive layer's clip lost its " +
                    "provenance, so the narrowing assertions below " +
                    "prove nothing");
                Assert.That(
                    evidence.Clips.Single(clipEvidence =>
                        clipEvidence.IsFromAdditiveLayer).FloatBindings,
                    Has.None.Property("PropertyName")
                        .StartsWith("material."),
                    "fixture precondition: the additive clip must stay " +
                    "free of conversion material bindings");
                Assert.That(
                    evidence.Clips.Single(clipEvidence =>
                        !clipEvidence.IsFromAdditiveLayer).FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._ZWrite"),
                    "fixture precondition: the Override clip did not " +
                    "carry the conversion binding");

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the conversion-only binding must stay outside the " +
                    "alpha request");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the single slot must hold " +
                    "exactly one opaque candidate triangle");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionStateUnderAdditiveLayer),
                    Is.Zero,
                    "a transform-only additive layer must not refuse " +
                    "the Override conversion state");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.EqualTo(1),
                    "the Override conversion state must still refuse " +
                    "admission on its own merits");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null)
                    UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                    UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (poseClip != null)
                    UnityEngine.Object.DestroyImmediate(poseClip);
                if (controller != null)
                    DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Conversion-relevant animated state under an unnormalized Direct
        /// blend tree invalidates every candidate slot of the renderer.
        /// The unnormalized tree alone stays outside the alpha request, so
        /// the renderer reaches preparation and the conversion scope
        /// refuses it there.
        /// </summary>
        [Test]
        public void
            ConversionStateUnderUnnormalizedDirectBlendTree_RefusesEveryCandidateSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE direct blend tree conversion state");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            BlendTree tree = null;
            AmusePlatformFinishState amuse = null;
            try
            {
                material = VerifiedOpaqueZWriteDefaultMaterial();
                AddSingleTriangleRenderer(root, material, out mesh);
                clip = NewFloatClip(
                    "AMUSE zwrite under direct tree", string.Empty,
                    "material._ZWrite", 0f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE direct conversion graph", clip);
                controller.AddParameter(
                    "Blend", AnimatorControllerParameterType.Float);
                tree = new BlendTree
                {
                    name = "AMUSE unnormalized Direct",
                    blendType = BlendTreeType.Direct,
                };
                tree.AddChild(clip);
                var serialized = new SerializedObject(tree);
                serialized.Update();
                var normalized = serialized.FindProperty(
                    "m_NormalizedBlendValues");
                Assert.That(normalized, Is.Not.Null,
                    "fixture precondition: Unity did not expose Direct " +
                    "normalization");
                normalized.boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                controller.layers[0].stateMachine.states[0].state.motion =
                    tree;

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the conversion-only binding must stay outside the " +
                    "alpha request, so the analysis cannot refuse the " +
                    "renderer for the unnormalized tree");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the single slot must hold " +
                    "exactly one opaque candidate triangle");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionStateUnderUnnormalizedDirectBlendTree),
                    Is.EqualTo(1),
                    "conversion-relevant state under an unnormalized " +
                    "Direct blend tree must refuse every candidate slot " +
                    "exactly once");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.ConversionStateNotAdmitted),
                    Is.Zero,
                    "the renderer-wide refusal must fire before per-slot " +
                    "conversion admission runs");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null)
                    UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                    UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (tree != null) UnityEngine.Object.DestroyImmediate(tree);
                if (controller != null)
                    DestroyControllerGraph(controller);
            }
        }

        // --- Falsifier 9: mixed Poiyomi + lilToon slot -----------------------

        [Test]
        public void MixedPoiyomiAndLilToonSlotMapsCompletely()
        {
            // Spec §10: a same-slot mixed admitted set of supported
            // families maps completely — each admitted value through its
            // own family. The pre-slice contract refused this slot
            // (OpaqueConversionUnsupportedFamily); the reviewed conversion
            // design supersedes that refusal. Falsifies: a per-family
            // routing that still refuses mixed sets, or one family's
            // mapping corrupting the other's.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mixed family slot");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material lilToon = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;

            try
            {
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                lilToon = LilToonFixtureTestBase.CreateVerifiedMaterial();
                AddSingleTriangleRenderer(root, poiyomi, out mesh);

                clip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE mixed swap", string.Empty, 0, (0f, lilToon));
                var controllerLocal = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE mixed graph", clip);
                controller = controllerLocal;

                var amuse = RunBarrier(
                    root,
                    selectRequest: SelectMixedFamilyRequest,
                    resolveSemantics: ResolveMixedFamilySemantics);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: the mixed slot must resolve and " +
                    "produce an opaque candidate");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "a fully supported mixed admitted set must map: " +
                        reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null,
                    "the mixed slot must prepare now that both families " +
                    "convert");
                Assert.That(amuse.Separation.Renderers, Has.Count.EqualTo(1));
                var candidates = amuse.Separation.Renderers[0].CandidateSlots;
                Assert.That(candidates, Has.Count.EqualTo(1));
                var mapping = candidates[0].OpaqueOfAdmitted;
                Assert.That(mapping, Has.Count.EqualTo(2),
                    "both admitted values must map");
                Assert.That(
                    mapping.ContainsKey(lilToon) && mapping[lilToon] == lilToon,
                    Is.True,
                    "the attested opaque lilToon admitted value must map " +
                    "to itself with no clone");
                Assert.That(mapping.ContainsKey(poiyomi), Is.True,
                    "the Poiyomi admitted value must map through its own " +
                    "conversion");
                Assert.That(mapping[poiyomi], Is.Not.SameAs(poiyomi),
                    "the Poiyomi value converts to a generated clone");
                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(1),
                    "only the Poiyomi conversion creates a clone");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null) UnityEngine.Object.DestroyImmediate(poiyomi);
                if (lilToon != null) UnityEngine.Object.DestroyImmediate(lilToon);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }
        [Test]
        public void SwappedMaterialWithUnconvertedSiblingMapsToIdentityAndPrepares()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE swap with unconverted sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material unsupported = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;

            try
            {
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                unsupported = new Material(Shader.Find("Unlit/Color"));
                AddSingleTriangleRenderer(root, poiyomi, out mesh);

                clip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE unconverted swap", string.Empty, 0, (0f, unsupported));
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE unconverted graph", clip);

                var amuse = RunBarrier(
                    root,
                    selectRequest: (Material mat,
                                    out CapturedAlphaMaterialFamily fam,
                                    out MaterialEvidenceRequest alphaReq,
                                    out MaterialEvidenceRequest schemaReq) =>
                    {
                        if (mat != null && mat == unsupported)
                        {
                            fam = CapturedAlphaMaterialFamily.Unsupported;
                            alphaReq = LilToonMaterialSemantics.AlphaEvidenceRequest;
                            schemaReq = LilToonMaterialSemantics.AlphaEvidenceRequest;
                            return true;
                        }

                        return VerifiedPoiyomiTestSeams.SelectVerifiedFixtureRequest(
                            mat, out fam, out alphaReq, out schemaReq);
                    },
                    resolveSemantics: (CapturedAlphaMaterial captured) =>
                    {
                        if (captured.Family == CapturedAlphaMaterialFamily.Unsupported)
                        {
                            return new CapturedAlphaSemantics(
                                new MaterialSemantics(
                                    SemanticOutput<ScalarSemanticValue>.Complete(
                                        ScalarSemanticValue.Constant(1f))),
                                null);
                        }

                        return VerifiedPoiyomiTestSeams.VerifiedAlphaOnly(captured);
                    });

                Assert.That(amuse.AvatarRefusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1));
                Assert.That(amuse.Separation, Is.Not.Null,
                    "the swap slot must prepare with identity fallback for unconverted sibling");
                Assert.That(amuse.Separation.Renderers, Has.Count.EqualTo(1));
                var candidates = amuse.Separation.Renderers[0].CandidateSlots;
                Assert.That(candidates, Has.Count.EqualTo(1));
                var mapping = candidates[0].OpaqueOfAdmitted;
                Assert.That(mapping, Has.Count.EqualTo(2));
                Assert.That(mapping[poiyomi], Is.Not.SameAs(poiyomi),
                    "the Poiyomi material converts to a canonical opaque clone");
                Assert.That(mapping[unsupported], Is.SameAs(unsupported),
                    "the unconverted sibling material maps to itself on the appended slot");
                Assert.That(amuse.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "only the convertible Poiyomi material creates a clone");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null) UnityEngine.Object.DestroyImmediate(poiyomi);
                if (unsupported != null) UnityEngine.Object.DestroyImmediate(unsupported);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        /// <summary>
        /// A swap slot that keeps converting still names the material that
        /// refused: one slotSeparation entry reports the refused sibling
        /// while the converting material's candidate survives untouched.
        /// The slot is not refused, so no census record is written.
        /// <para>
        /// Falsifies: an emitter that stays silent for a partially
        /// converted slot, and an entry that names the converting
        /// sibling instead of the refused material.
        /// </para>
        /// </summary>
        [Test]
        public void PartialConversionRefusalNamesTheRefusingMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE partial conversion refusal");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material unsupported = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                unsupported = new Material(Shader.Find("Unlit/Color"));
                unsupported.name = "AMUSE partial refusing material";
                AddSingleTriangleRenderer(root, poiyomi, out mesh);

                clip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE partial refusal swap", string.Empty, 0,
                    (0f, unsupported));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE partial refusal graph", clip);

                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunBarrier(
                        root,
                        selectRequest: (Material mat,
                                        out CapturedAlphaMaterialFamily fam,
                                        out MaterialEvidenceRequest alphaReq,
                                        out MaterialEvidenceRequest schemaReq) =>
                        {
                            if (mat != null && mat == unsupported)
                            {
                                fam = CapturedAlphaMaterialFamily.Unsupported;
                                alphaReq = LilToonMaterialSemantics
                                    .AlphaEvidenceRequest;
                                schemaReq = LilToonMaterialSemantics
                                    .AlphaEvidenceRequest;
                                return true;
                            }

                            return VerifiedPoiyomiTestSeams
                                .SelectVerifiedFixtureRequest(
                                    mat, out fam, out alphaReq,
                                    out schemaReq);
                        },
                        resolveSemantics: (CapturedAlphaMaterial captured) =>
                        {
                            if (captured.Family ==
                                CapturedAlphaMaterialFamily.Unsupported)
                            {
                                return new CapturedAlphaSemantics(
                                    new MaterialSemantics(
                                        SemanticOutput<ScalarSemanticValue>
                                            .Complete(
                                                ScalarSemanticValue
                                                    .Constant(1f))),
                                    null);
                            }

                            return VerifiedPoiyomiTestSeams
                                .VerifiedAlphaOnly(captured);
                        }));

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the converting material must " +
                    "prove the slot's one opaque candidate triangle");
                Assert.That(amuse.Separation, Is.Not.Null,
                    "the slot must still prepare around the refused " +
                    "sibling");
                Assert.That(
                    amuse.Separation.Renderers[0].CandidateSlots,
                    Has.Count.EqualTo(1));
                var mapping = amuse.Separation.Renderers[0]
                    .CandidateSlots[0].OpaqueOfAdmitted;
                Assert.That(mapping, Has.Count.EqualTo(2),
                    "both admitted values must map");
                Assert.That(mapping[poiyomi], Is.Not.SameAs(poiyomi),
                    "the converting material's candidate must survive the " +
                    "sibling's refusal");
                Assert.That(mapping[unsupported], Is.SameAs(unsupported),
                    "the refused sibling falls back to identity on the " +
                    "appended submesh");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .OpaqueConversionUnsupportedFamily),
                    Is.Zero,
                    "the slot kept converting, so no census record may be " +
                    "written for the refused sibling");

                var slotSeparation = new List<(SimpleError Error,
                    string Message)>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey.StartsWith("amuse.slotSeparation."))
                    {
                        slotSeparation.Add(
                            (simple, entry.TheError.ToMessage()));
                    }
                }

                Assert.That(slotSeparation, Has.Count.EqualTo(1),
                    "the kept slot reports exactly one entry for the " +
                    "refused sibling");
                Assert.That(
                    slotSeparation[0].Error.TitleKey,
                    Is.EqualTo("amuse.slotSeparation." +
                        AlphaSeparationSlotRefusal
                            .OpaqueConversionUnsupportedFamily));
                Assert.That(
                    slotSeparation[0].Error.References,
                    Has.Some.Matches<ObjectReference>(reference =>
                        reference.Object == unsupported),
                    "the entry must name the refusing material, never " +
                    "the converting sibling");
                Assert.That(
                    slotSeparation[0].Error.References,
                    Has.None.Matches<ObjectReference>(reference =>
                        reference.Object == poiyomi),
                    "the converting sibling must stay out of the refusal " +
                    "entry");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null) UnityEngine.Object.DestroyImmediate(poiyomi);
                if (unsupported != null) UnityEngine.Object.DestroyImmediate(unsupported);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            }
        }

        // --- Falsifier 4: the all-fail case double-reporting per material ---

        /// <summary>
        /// A swap slot whose every admitted material refuses conversion
        /// keeps its single slot-level entry, built from the last collected
        /// record: the entry names the last refusing material and never the
        /// earlier one, and the per-material partial branch stays silent in
        /// the all-fail case.
        /// <para>
        /// Falsifies: an all-fail entry built from the first record, and a
        /// partial branch that leaks its per-material entries into the
        /// all-fail path. The refusal, separation and census asserts are
        /// the no-op guard: a fixture that stops exercising the all-fail
        /// branch fails here instead of passing silently.
        /// </para>
        /// </summary>
        [Test]
        public void
            AllFailSlotReportsOneEntryNamingTheLastRefusingMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            var root = new GameObject("AMUSE all-fail swap");
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            Material firstRefused = null;
            Material lastRefused = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                fixtures.BaseSetUp();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                var opaqueTexture = fixtures.ImportFullyOpaqueMipmap(
                    "all_fail_last_record");
                firstRefused = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    "lilToon transparent shader"));
                firstRefused.name = "AMUSE all-fail first refusing";
                firstRefused.SetTexture("_MainTex", opaqueTexture);
                firstRefused.SetFloat("_ZTest", 8f);
                lastRefused = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    "lilToon transparent shader"));
                lastRefused.name = "AMUSE all-fail last refusing";
                lastRefused.SetTexture("_MainTex", opaqueTexture);
                lastRefused.SetFloat("_ZTest", 8f);
                AddSingleTriangleRenderer(root, firstRefused, out mesh);
                FillInBoundsUvs(mesh);

                clip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE all-fail swap", string.Empty, 0,
                    (0f, lastRefused));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE all-fail graph", clip);

                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunProductionBarrier(root));

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the serialized refusing " +
                    "material must prove the slot's one opaque candidate " +
                    "triangle, or the run never reached conversion");
                Assert.That(amuse.Separation, Is.Null,
                    "every admitted material refused conversion, so the " +
                    "all-fail branch must have refused the slot");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.EqualTo(1),
                    "the all-fail branch records exactly one slot-level " +
                    "census refusal");

                var slotSeparation = new List<(SimpleError Error,
                    string Message)>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey.StartsWith("amuse.slotSeparation."))
                    {
                        slotSeparation.Add(
                            (simple, entry.TheError.ToMessage()));
                    }
                }

                Assert.That(slotSeparation, Has.Count.EqualTo(1),
                    "the all-fail slot reports exactly one entry, so the " +
                    "per-material partial branch must stay silent here");
                Assert.That(slotSeparation[0].Error.TitleKey,
                    Is.EqualTo("amuse.slotSeparation." +
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused));
                Assert.That(slotSeparation[0].Message,
                    Does.Contain(lastRefused.name),
                    "the all-fail entry must name the last refusing " +
                    "material, pinning the last-record semantics");
                Assert.That(slotSeparation[0].Message,
                    Does.Not.Contain(firstRefused.name),
                    "the all-fail entry must never name the earlier " +
                    "refusing material");
                Assert.That(slotSeparation[0].Message,
                    Does.Contain("OpaqueConversionRefused: " +
                        LilToonOpaqueConversionRefusal
                            .UnsupportedDepthComparison),
                    "the all-fail entry must carry the last record's " +
                    "inner per-gate refusal");
            }
            finally
            {
                fixtures.BaseTearDown();
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (firstRefused != null)
                {
                    UnityEngine.Object.DestroyImmediate(firstRefused);
                }

                if (lastRefused != null)
                {
                    UnityEngine.Object.DestroyImmediate(lastRefused);
                }

                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
            }
        }


        // --- Falsifier 10: Poiyomi slot survives beside an opaque lilToon ---

        [Test]
        public void
            PoiyomiSlotPreparesBesideAnOpaqueLilToonSlotOnTheSameRenderer()
        {
            // Spec §10: the attested opaque lilToon frontend maps to itself,
            // so its slot prepares as a wholly-opaque candidate with an
            // identity mapping and no clone — the same outcome an attested
            // opaque Poiyomi slot already produces. The pre-slice contract
            // refused this slot; the reviewed conversion design supersedes
            // that refusal. Falsifies: sibling-slot corruption, refusal of
            // the map-to-self slot, or a clone created for it.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE lilToon sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material lilToon = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                lilToon = LilToonFixtureTestBase.CreateVerifiedMaterial();
                var renderer = AddTwoTriangleRenderer(
                    root, poiyomi, lilToon, out mesh);

                amuse = RunBarrier(
                    root,
                    selectRequest: SelectMixedFamilyRequest,
                    resolveSemantics: ResolveMixedFamilySemantics);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze — the " +
                    "lilToon material passes family selection and closure");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(2),
                    "fixture precondition: both slots must prove their " +
                    "triangle opaque");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "both slots are supported families and must map: " +
                        reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null);
                Assert.That(amuse.Separation.Renderers, Has.Count.EqualTo(1));
                var candidates = amuse.Separation.Renderers[0].CandidateSlots;
                Assert.That(candidates, Has.Count.EqualTo(2),
                    "both slots must survive on the same renderer");
                var poiyomiSlot = candidates.Single(
                    candidate =>
                        candidate.Plan.SourceMaterialBindingIndex == 0);
                var lilToonSlot = candidates.Single(
                    candidate =>
                        candidate.Plan.SourceMaterialBindingIndex == 1);
                Assert.That(poiyomiSlot.OpaqueOfAdmitted, Is.Not.Empty,
                    "the Poiyomi slot's mapping must be prepared");
                Assert.That(poiyomiSlot.OpaqueOfAdmitted[poiyomi],
                    Is.Not.SameAs(poiyomi),
                    "the Poiyomi slot converts to a generated clone");
                var lilToonMapping = lilToonSlot.OpaqueOfAdmitted;
                Assert.That(
                    lilToonMapping.ContainsKey(lilToon) &&
                    lilToonMapping[lilToon] == lilToon,
                    Is.True,
                    "the opaque lilToon slot must map its material to " +
                    "itself with no clone");
                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(1),
                    "only the Poiyomi conversion creates a clone");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null) UnityEngine.Object.DestroyImmediate(poiyomi);
                if (lilToon != null) UnityEngine.Object.DestroyImmediate(lilToon);
            }
        }


        // --- Named texture-capture refusal surfacing -------------------------

        /// <summary>
        /// A texture the capture route must refuse is recorded as a NAMED
        /// refusal on its own slot's slot record, and unknown information
        /// invalidates only the conclusions that depend on it: the refused
        /// slot's submesh stays Unchanged with its polygons on the original
        /// material, the sibling slot on the same renderer still captures,
        /// proves and converts, the renderer is not refused, and no
        /// transformation refusal bucket moves.
        /// <para>
        /// Falsifies: a capture that drops the naming while still refusing
        /// the chain, a refusal record that poisons the sibling slot's
        /// evidence or the renderer's accounting, and any change to a proven
        /// outcome driven by the refusal instead of by the missing chain.
        /// </para>
        /// </summary>
        [Test]
        public void
            RefusedCaptureSurfacesOnItsSlotAndTheSiblingSlotStaysConvertible()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refused capture sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material refusedMaterial = null;
            Material convertedMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                refusedMaterial = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportRefusedFormatMipmap("refused_slot"),
                    Vector2.one, Vector2.zero);
                convertedMaterial = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportFullyOpaqueMipmap("convertible_slot"),
                    Vector2.one, Vector2.zero);
                AddTwoTriangleRenderer(
                    root, refusedMaterial, convertedMaterial, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                };

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the refused capture may refuse only its own slot's " +
                    "proof, never the renderer");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "only the sibling slot may prove its triangle opaque");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "the capture refusal must not move any " +
                        "transformation refusal bucket: " + reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null);
                Assert.That(amuse.Separation.Renderers, Has.Count.EqualTo(1));
                var prepared = amuse.Separation.Renderers[0];
                Assert.That(prepared.CandidateSlots, Has.Count.EqualTo(1),
                    "only the sibling slot may become a candidate");
                Assert.That(
                    prepared.CandidateSlots[0].Plan
                        .SourceMaterialBindingIndex,
                    Is.EqualTo(1));
                Assert.That(
                    prepared.CandidateSlots[0].OpaqueOfAdmitted[
                        convertedMaterial],
                    Is.Not.SameAs(convertedMaterial),
                    "the sibling slot must still convert to a generated " +
                    "clone");
                var refusedSubmesh = prepared.Plan.Submeshes.Single(
                    submesh => submesh.SourceMaterialBindingIndex == 0);
                Assert.That(
                    refusedSubmesh.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.Unchanged),
                    "the refused slot's submesh must keep its polygons on " +
                    "the original material");

                // The named refusal surfaces on the refused slot's own slot
                // record, through the production slot-record construction
                // the barrier itself uses, and on no sibling record.
                var slotRecords = RuntimeStateResolution.MaterialSlotsFor(
                    prepared.Evidence, prepared.RendererPath,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser);
                Assert.That(
                    slotRecords[0].CaptureRefusals, Has.Count.EqualTo(1));
                var refusal = slotRecords[0].CaptureRefusals[0];
                Assert.That(refusal.PropertyName, Is.EqualTo("_MainTex"));
                Assert.That(
                    refusal.Channel, Is.EqualTo(TextureChannel.Alpha));
                Assert.That(
                    refusal.Reason,
                    Is.EqualTo(TextureCaptureRefusalReason
                        .UnsupportedFormat));
                Assert.That(
                    refusal.HasSourceIdentity, Is.True,
                    "the imported asset resolves its identity before the " +
                    "format gate refuses");
                Assert.That(
                    slotRecords[1].CaptureRefusals, Is.Empty,
                    "the convertible sibling slot must carry no refusal");

                // Exactly one admitted material's main texture carries a
                // captured chain: the route refused exactly one texture and
                // captured the other in the same renderer capture.
                var capturedChains = 0;
                foreach (var admitted in prepared.Evidence.AdmittedMaterials)
                {
                    if (admitted.Family !=
                            CapturedAlphaMaterialFamily.Poiyomi ||
                        !admitted.Evidence.TryGetTexture(
                            "_MainTex", out var assignment) ||
                        !assignment.IsAssigned ||
                        !assignment.Texture.HasAlphaChannel)
                    {
                        continue;
                    }

                    capturedChains++;
                }

                Assert.That(
                    capturedChains, Is.EqualTo(1),
                    "exactly the sibling's texture may have a captured " +
                    "chain");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (refusedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(refusedMaterial);
                }

                if (convertedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(convertedMaterial);
                }

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// One refused slot is one console entry. The entry folds the
        /// slot's texture capture facts, and no standalone texture entry
        /// repeats them. The sibling slot's conversion is untouched.
        /// <para>
        /// Falsifies: a fold that keeps the standalone texture entry, a
        /// fold that drops the capture facts from the slot entry, and a
        /// suppression that loses the renderer name or the material.
        /// </para>
        /// </summary>
        [Test]
        public void RefusedCaptureSlotReportsOneFoldedEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refused capture fold fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material refusedMaterial = null;
            Material convertedMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            Texture2D refusedTexture = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                refusedTexture = new Texture2D(
                    8, 8, TextureFormat.RGBA32, false);
                refusedMaterial = TextureBackedNonIdentityStMaterial(
                    refusedTexture, Vector2.one, Vector2.zero);
                convertedMaterial = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportFullyOpaqueMipmap("fold_convertible_slot"),
                    Vector2.one, Vector2.zero);
                AddTwoTriangleRenderer(
                    root, refusedMaterial, convertedMaterial, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                };

                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunBarrier(root));

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");

                var slotEntries = new List<string>();
                var textureEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple)
                    {
                        if (simple.TitleKey == "amuse.slotAnalysis.Refusal")
                        {
                            slotEntries.Add(entry.TheError.ToMessage());
                        }

                        if (simple.TitleKey.StartsWith("amuse.texture."))
                        {
                            textureEntries++;
                        }
                    }
                }

                Assert.That(slotEntries, Has.Count.EqualTo(1),
                    "the refused slot reports exactly one entry");
                Assert.That(slotEntries[0], Does.Contain("_MainTex"),
                    "the folded entry names the refused texture property");
                Assert.That(slotEntries[0], Does.Contain("Alpha"),
                    "the folded entry names the refused channel");
                Assert.That(slotEntries[0], Does.Contain("UnavailableCapture"),
                    "the folded entry names the capture reason");
                Assert.That(slotEntries[0], Does.Contain("no source identity"),
                    "the class-one texture is an in-memory replacement, so " +
                    "the folded entry must carry the identity fact");
                Assert.That(textureEntries, Is.Zero,
                    "a refused slot's texture facts ride the slot entry, " +
                    "so no standalone texture entry repeats them");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (refusedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(refusedMaterial);
                }

                if (convertedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(convertedMaterial);
                }

                if (refusedTexture != null)
                {
                    UnityEngine.Object.DestroyImmediate(refusedTexture);
                }

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Characterization for the resolved-slot diagnostic branch. An
        /// imported texture whose format the capture route refuses leaves
        /// the slot RESOLVED with Unknown triangle outcomes, so the slot
        /// loop prints no slot entry and the standalone texture entry is
        /// the only report. This holds before and after the fold, and it
        /// keeps the resolved-slot gate covered end to end.
        /// </summary>
        [Test]
        public void RefusedFormatCaptureKeepsTheStandaloneDiagnosticEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refused format diagnostic fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material refusedMaterial = null;
            Material convertedMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                refusedMaterial = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportRefusedFormatMipmap("diagnostic_refused_slot"),
                    Vector2.one, Vector2.zero);
                convertedMaterial = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportFullyOpaqueMipmap("diagnostic_convertible_slot"),
                    Vector2.one, Vector2.zero);
                AddTwoTriangleRenderer(
                    root, refusedMaterial, convertedMaterial, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                };

                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunBarrier(root));

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");

                var slotEntries = 0;
                var textureEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple)
                    {
                        if (simple.TitleKey == "amuse.slotAnalysis.Refusal")
                        {
                            slotEntries++;
                        }

                        if (simple.TitleKey.StartsWith("amuse.texture."))
                        {
                            textureEntries++;
                        }
                    }
                }

                Assert.That(slotEntries, Is.Zero,
                    "the unsupported-format refusal resolves its slot with " +
                    "unknown outcomes, so no slot entry exists");
                Assert.That(textureEntries, Is.EqualTo(1),
                    "the resolved slot keeps the standalone texture entry " +
                    "as its only report");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (refusedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(refusedMaterial);
                }

                if (convertedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(convertedMaterial);
                }

                fixtures.BaseTearDown();
            }
        }

        // --- Defect A regression: avatar-wide deduplication ------------------

        [Test]
        public void SharedSourceMaterialReusesOneAvatarWideCloneWithRealPoiyomi()
        {
            // Replaces SharedSourceMaterialReusesOneAvatarWideClone
            // (stage 4, V12). The same one-clone dedup over a material on
            // the GUID-loaded bundled 9.3 shader, driven through the
            // production barrier with no seams.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE shared source dedup real");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = NewRealPoiyomiOpaqueMaterial();
                AddTwoTriangleRenderer(root, material, material, out mesh);

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "fixture precondition: both slots must produce opaque " +
                    "candidates, or the deduplication proves nothing");
                Assert.That(amuse.Separation, Is.Not.Null);
                var candidates = amuse.Separation.Renderers[0].CandidateSlots;
                Assert.That(candidates, Has.Count.EqualTo(2),
                    "fixture precondition: both slots must be prepared, or " +
                    "the shared mapping proves nothing");

                Assert.That(
                    amuse.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "two slots proven against one source material must " +
                    "share one avatar-wide clone");
                var clone = amuse.Separation.CreatedClones[0];
                Assert.That(
                    amuse.Separation.OpaqueBySource[material],
                    Is.SameAs(clone),
                    "the avatar-wide mapping must hold the shared clone");
                Assert.That(
                    candidates[0].OpaqueOfAdmitted[material],
                    Is.SameAs(clone),
                    "the first slot's mapping must reference the shared " +
                    "clone, not a per-slot duplicate");
                Assert.That(
                    candidates[1].OpaqueOfAdmitted[material],
                    Is.SameAs(clone),
                    "the second slot's mapping must reference the shared " +
                    "clone; a locally converted duplicate the avatar map " +
                    "never registered would leak");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Task 5: the Two Pass family conversion boundary ---------------

        [Test]
        public void TwoPass_ConversionRefusesByName()
        {
            // The plain conversion recipe was derived from the plain
            // shader's own preset metadata, so running it on a Two Pass
            // material would rest on a premise nobody derived. The family
            // keeps refusing through the existing unsupported-family name,
            // and the verified-fixture conversion seam must never be
            // invoked, which is the no-op guard against a plain-recipe run
            // on a Two Pass material.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE two pass conversion refused");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            var conversionInvocations = 0;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = PoiyomiFixtureTestBase.CreateTwoPassVerifiedMaterial();
                material.SetFloat("_AlphaForceOpaque", 1f);
                material.SetFloat("_AlphaForceOpaque2", 1f);
                AddSingleTriangleRenderer(root, material, out mesh);

                VerifiedPoiyomiConversion conversion =
                    (Material live, CapturedMaterialEvidence derived,
                     bool allowDepthTestChange,
                     Material preparedOpaque,
                     out Material opaque,
                     out PoiyomiOpaqueConversionRefusal refusal,
                     out bool depthTestDivergence,
                     out bool premultiplyNormalization) =>
                    {
                        conversionInvocations++;
                        return VerifiedPoiyomiTestSeams.VerifiedConversion(
                            live, derived, allowDepthTestChange,
                            preparedOpaque, out opaque, out refusal,
                            out depthTestDivergence,
                            out premultiplyNormalization);
                    };

                amuse = RunBarrier(root, poiyomiConversion: conversion);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the slot must be an opaque " +
                    "candidate, or the conversion refusal proves nothing");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .OpaqueConversionUnsupportedFamily),
                    Is.EqualTo(1),
                    "the Two Pass family must refuse conversion through " +
                    "the existing unsupported-family name");
                Assert.That(
                    conversionInvocations, Is.Zero,
                    "the plain recipe must never run on a Two Pass " +
                    "material");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .OpaqueConversionUnsupportedFamily)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "no other reason may be recorded: " + reason);
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // --- Defect B regression: overwrite refusal precedes conversion -----

        [Test]
        public void OverwriteRuleRefusalNeverInvokesConversion()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE overwrite before conversion");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            Material rejectedClone = null;
            var conversionInvocations = 0;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                Assert.That(
                    material.GetFloat("_Cutoff"), Is.EqualTo(0.5f),
                    "fixture precondition: the material's serialized " +
                    "_Cutoff default must be 0.5, so animating it to 0.5 " +
                    "admits while violating the canonical 0");
                AddSingleTriangleRenderer(root, material, out mesh);

                // A canonical recipe property animated to its own serialized
                // default: admission succeeds, but the admitted value differs
                // from the canonical value the recipe would write.
                clip = NewFloatClip(
                    "AMUSE cutoff to default", string.Empty,
                    "material._Cutoff", 0.5f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE cutoff graph", clip);

                VerifiedPoiyomiConversion conversion =
                    (Material live, CapturedMaterialEvidence derived,
                     bool allowDepthTestChange,
                     Material preparedOpaque,
                     out Material opaque,
                     out PoiyomiOpaqueConversionRefusal refusal,
                     out bool depthTestDivergence,
                     out bool premultiplyNormalization) =>
                    {
                        conversionInvocations++;
                        rejectedClone = new Material(live.shader);
                        opaque = rejectedClone;
                        refusal = PoiyomiOpaqueConversionRefusal.None;
                        depthTestDivergence = false;
                        premultiplyNormalization = false;
                        return true;
                    };

                amuse = RunBarrier(root, poiyomiConversion: conversion);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the slot must be a candidate, " +
                    "or the overwrite refusal proves nothing");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionPropertyOverwrittenAtRuntime),
                    Is.EqualTo(1),
                    "animating a canonical property to a non-canonical " +
                    "value must refuse the slot");
                Assert.That(
                    conversionInvocations, Is.Zero,
                    "the overwrite rule must be validated before the " +
                    "conversion step runs, so no material is created for a " +
                    "slot already known to violate it");
                Assert.That(amuse.Separation, Is.Null,
                    "the only candidate slot was refused, so nothing is " +
                    "retained");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .ConversionPropertyOverwrittenAtRuntime)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "no other reason may be recorded: " + reason);
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
                if (rejectedClone != null)
                {
                    UnityEngine.Object.DestroyImmediate(rejectedClone);
                }
            }
        }

        // --- Cross-renderer contextual validation regression ----------------

        [Test]
        public void SharedSourceStillValidatesConversionPerRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE shared source per renderer");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh meshA = null;
            Mesh meshB = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                // One source material shared by two renderers at distinct
                // animation paths. Renderer A animates nothing; renderer B
                // animates a canonical recipe property to its own serialized
                // default, which admits but violates the canonical value.
                material = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                Assert.That(
                    material.GetFloat("_Cutoff"), Is.EqualTo(0.5f),
                    "fixture precondition: the source's serialized _Cutoff " +
                    "default must be 0.5, so renderer B's binding admits " +
                    "while violating the canonical 0");
                AddNamedChildRenderer(root, "bodyA", material, out meshA);
                AddNamedChildRenderer(root, "bodyB", material, out meshB);

                clip = NewFloatClip(
                    "AMUSE cutoff on body B", "bodyB",
                    "material._Cutoff", 0.5f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE shared source graph", clip);

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: both renderers must be " +
                    "analyzable");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(2),
                    "fixture precondition: closure and alpha analysis must " +
                    "succeed for both renderers, or the contextual refusal " +
                    "proves nothing");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "fixture precondition: both renderers must produce " +
                    "opaque candidates");

                // Renderer A prepares and registers one avatar-wide clone.
                // Renderer B must still run its own conversion decision —
                // family, admission, and the runtime-overwrite rule — and is
                // refused; reusing renderer A's artifact without that
                // validation would silently prepare a renderer whose recipe
                // is provably overwritten at runtime.
                Assert.That(
                    amuse.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "the shared source material must map to exactly one " +
                    "generated clone");
                Assert.That(amuse.Separation.Renderers,
                    Has.Count.EqualTo(1),
                    "only renderer A may be retained; renderer B's " +
                    "conversion validation must run even though renderer A " +
                    "already prepared the same source material");
                Assert.That(
                    amuse.Separation.Renderers[0].RendererPath,
                    Is.EqualTo("bodyA"),
                    "the retained renderer must be the one without the " +
                    "conflicting conversion animation");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionPropertyOverwrittenAtRuntime),
                    Is.EqualTo(1),
                    "renderer B must be refused by its own overwrite " +
                    "validation, not bypassed by the avatar-wide artifact");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .ConversionPropertyOverwrittenAtRuntime)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "no other reason may be recorded: " + reason);
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (meshA != null) UnityEngine.Object.DestroyImmediate(meshA);
                if (meshB != null) UnityEngine.Object.DestroyImmediate(meshB);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        // --- Task 7: premultiply conversion admission -----------------------

        /// <summary>
        /// --- Falsifier 1: unproven region ---
        /// A premultiply material with any unproven triangle never
        /// completes a premultiply conversion claim for that region. The
        /// split texture proves one triangle at alpha exactly 1 and leaves
        /// the sub-one half unproven, so the premultiply material must
        /// prepare as a mixed split. The unproven triangle stays on the
        /// original material, and only the proven share maps onto the
        /// canonical clone. A wrong implementation with an unscoped
        /// admission converts the whole material, and the committed gate
        /// refuses the slot outright.
        /// </summary>
        [Test]
        public void PremultiplyConversion_WithUnprovenTriangle_StaysRefused()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AlphaSeparationSplitTests.EnsureSplitFolder();
            var root = new GameObject("AMUSE premultiply unproven region");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                    AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                        "premultiply_unproven"));
                material.SetFloat("_AlphaPremultiply", 1f);

                // Two triangles on one submesh: the first wholly inside
                // the texture's opaque half, the second wholly inside the
                // translucent half, so the plan is a mixed split.
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        new Vector3(0f, 0f, 0f),
                        new Vector3(1f, 0f, 0f),
                        new Vector3(0f, 1f, 0f),
                        new Vector3(2f, 0f, 0f),
                        new Vector3(3f, 0f, 0f),
                        new Vector3(2f, 1f, 0f),
                    },
                    uv = new[]
                    {
                        new Vector2(0.1f, 0.1f),
                        new Vector2(0.4f, 0.1f),
                        new Vector2(0.1f, 0.4f),
                        new Vector2(0.6f, 0.6f),
                        new Vector2(0.9f, 0.6f),
                        new Vector2(0.6f, 0.9f),
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: only the alpha exactly one half " +
                    "may prove, or the fixture carries no unproven region");

                // The slot prepares, so the admission is scoped by the
                // split plan instead of refusing or moving the whole
                // material.
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "a premultiply slot with an unproven region must " +
                        "prepare as a split with no refusal of any kind: " +
                        reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null,
                    "the premultiply slot with an unproven region must " +
                    "prepare instead of refusing");
                var slot = amuse.Separation.Renderers[0]
                    .CandidateSlots.Single();
                Assert.That(
                    slot.Plan.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.Split));
                Assert.That(
                    slot.Plan.OpaqueTriangleOrdinals,
                    Is.EqualTo(new[] { 0 }),
                    "only the proven triangle may enter the claim");
                Assert.That(
                    slot.Plan.TransparentTriangleOrdinals,
                    Is.EqualTo(new[] { 1 }),
                    "the unproven triangle stays refused from the claim " +
                    "and keeps the original material");

                // The claim covers only the proven share. The clone
                // normalizes the premultiply premise, and the source keeps
                // its own feature untouched.
                var clone = slot.OpaqueOfAdmitted[material];
                Assert.That(clone, Is.Not.SameAs(material),
                    "the proven share must map onto a canonical clone");
                Assert.That(
                    clone.GetFloat("_AlphaPremultiply"), Is.Zero,
                    "the clone must carry the canonical premultiply value");
                Assert.That(
                    material.GetFloat("_AlphaPremultiply"), Is.EqualTo(1f),
                    "the source material must keep its own premultiply " +
                    "state");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 2: disclosure count ---
        /// The disclosure fires once per prepared slot, and never on a
        /// slot without a premultiply conversion. A premultiply material
        /// over an exactly one alpha domain converts and reports its
        /// normalization sentence exactly once, with no depth sentence.
        /// The same material without the feature converts and reports no
        /// premultiply sentence. A wrong implementation stays silent,
        /// reports per triangle, or reuses the depth sentence.
        /// </summary>
        [Test]
        public void PremultiplyDisclosure_FiresOncePerPreparedSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);

            // (a) Premultiply on: the prepared slot reports exactly one
            // premultiply normalization entry and no depth entry.
            var rootA = new GameObject("AMUSE premultiply disclosure on");
            FixtureAvatarIdentity.AttachVrcDescriptor(rootA);
            rootA.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(rootA);
            Material materialA = null;
            Mesh meshA = null;
            AmusePlatformFinishState amuseA = null;

            try
            {
                materialA = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
                materialA.SetFloat("_AlphaForceOpaque", 0f);
                materialA.SetFloat("_MainAlphaMaskMode", 0f);
                materialA.SetColor("_Color", new Color(1f, 1f, 1f, 1f));
                materialA.SetFloat("_AlphaPremultiply", 1f);
                PoiyomiFixtureTestBase.ApplyConvertibleRenderState(materialA);
                meshA = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                meshA.SetTriangles(new[] { 0, 1, 2 }, 0);
                var rendererA = rootA.AddComponent<SkinnedMeshRenderer>();
                rendererA.sharedMesh = meshA;
                rendererA.sharedMaterials = new[] { materialA };

                var reportsA = ErrorReport.CaptureErrors(
                    () => amuseA = RunBarrier(rootA));

                Assert.That(amuseA.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuseA.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuseA.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the exactly one alpha domain " +
                    "must prove the triangle");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuseA.SlotRefusalCount(reason), Is.Zero,
                        "the premultiply slot must convert with no refusal " +
                        "of any kind: " + reason);
                }

                Assert.That(amuseA.Separation, Is.Not.Null,
                    "the premultiply slot must prepare, or its disclosure " +
                    "would prove nothing");

                // Foreign NDMF plugins may add their own report lines to
                // the same capture, so the count is asserted on the
                // sentence itself, never on the whole capture.
                Assert.That(
                    reportsA.Select(r => r.TheError.ToMessage()),
                    Has.Exactly(1).Contains(
                        "The opaque material reproduces those colors " +
                        "exactly."),
                    "the flagged slot must report its premultiply " +
                    "normalization exactly once");
                Assert.That(
                    reportsA.Select(r => r.TheError.ToMessage()),
                    Has.None.Contains(
                        "Some moved triangles now use the normal depth " +
                        "rule"),
                    "the premultiply disclosure must not reuse the depth " +
                    "sentence");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuseA);
                if (meshA != null) UnityEngine.Object.DestroyImmediate(meshA);
                UnityEngine.Object.DestroyImmediate(rootA);
                if (materialA != null)
                {
                    UnityEngine.Object.DestroyImmediate(materialA);
                }
            }

            // (b) The same material without the feature: the slot still
            // converts, and no premultiply sentence appears.
            var rootB = new GameObject("AMUSE premultiply disclosure off");
            FixtureAvatarIdentity.AttachVrcDescriptor(rootB);
            rootB.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(rootB);
            Material materialB = null;
            Mesh meshB = null;
            AmusePlatformFinishState amuseB = null;

            try
            {
                materialB = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
                materialB.SetFloat("_AlphaForceOpaque", 0f);
                materialB.SetFloat("_MainAlphaMaskMode", 0f);
                materialB.SetColor("_Color", new Color(1f, 1f, 1f, 1f));
                materialB.SetFloat("_AlphaPremultiply", 0f);
                PoiyomiFixtureTestBase.ApplyConvertibleRenderState(materialB);
                meshB = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                meshB.SetTriangles(new[] { 0, 1, 2 }, 0);
                var rendererB = rootB.AddComponent<SkinnedMeshRenderer>();
                rendererB.sharedMesh = meshB;
                rendererB.sharedMaterials = new[] { materialB };

                var reportsB = ErrorReport.CaptureErrors(
                    () => amuseB = RunBarrier(rootB));

                Assert.That(amuseB.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuseB.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(amuseB.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the unflagged material must " +
                    "still prove its triangle");
                Assert.That(amuseB.Separation, Is.Not.Null,
                    "fixture precondition: the unflagged slot must still " +
                    "convert, or the absent disclosure would prove nothing");
                Assert.That(
                    reportsB.Select(r => r.TheError.ToMessage()),
                    Has.None.Contains(
                        "The opaque material reproduces those colors " +
                        "exactly."),
                    "a slot without a premultiply conversion must never " +
                    "report the premultiply normalization");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuseB);
                if (meshB != null) UnityEngine.Object.DestroyImmediate(meshB);
                UnityEngine.Object.DestroyImmediate(rootB);
                if (materialB != null)
                {
                    UnityEngine.Object.DestroyImmediate(materialB);
                }
            }
        }

        // --- Task 8: forced opaque report events -----------------------------

        /// <summary>
        /// --- Falsifier 4: per-slot dedup ---
        /// Two folded submeshes of one shared material produce two forced
        /// events, each with its own unproven count. The capture binds one
        /// submesh per material slot, so the shared material rides two
        /// slots and each folded submesh reports through its own slot. A
        /// wrong implementation that deduplicates the events emits one
        /// entry or two equal counts, and the differing counts fail it.
        /// </summary>
        [Test]
        public void ForcedOpaqueReport_FiresOncePerFoldedSubmeshWithItsOwnCount()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE forced fold counts");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "forced_fold_counts"));
                    mesh = MixedShareTwoSubmeshMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material, material };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "fixture precondition: both shares must fold and " +
                        "prepare");
                    Assert.That(
                        amuse.Separation.Renderers[0].Plan.Submeshes.All(
                            entry => entry.Disposition ==
                                     SubmeshSeparationDisposition
                                         .WhollyOpaqueCandidate),
                        Is.True,
                        "fixture precondition: both shares fold at " +
                        "preserve 60");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the folded slots must prepare with no " +
                            "refusal of any kind: " + reason);
                    }

                    // Foreign NDMF plugins may add their own report lines
                    // to the same capture, so every count is asserted on
                    // the forced sentences themselves.
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(2).Contains(
                            "The moved triangles have no opacity proof."),
                        "each folded submesh must report its own forced " +
                        "event");
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "1 unproven triangle of material slot 0"),
                        "the two percent share must report its own count");
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "25 unproven triangles of material slot 1"),
                        "the fifty percent share must report its own " +
                        "count");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// A folded slot whose conversion used the premultiply premise
        /// reports the folded premultiply entries, which name the preserve
        /// setting and never claim exact colors. The fold moved an
        /// unproven triangle onto the opaque material, so the exact-color
        /// sentence would be false. A wrong implementation reports the
        /// proven-slot sentence or stays silent.
        /// </summary>
        [Test]
        public void
            ForcedOpaqueReport_FoldedPremultiplySlotSelectsTheFoldedEntries()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE forced fold premultiply");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "forced_fold_premultiply"));
                    material.SetFloat("_AlphaPremultiply", 1f);
                    mesh = TwoTriangleSplitMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "fixture precondition: the premultiply slot must " +
                        "prepare under the fold");
                    Assert.That(
                        amuse.Separation.Renderers[0].Plan.Submeshes
                            .Single().Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "fixture precondition: the preserve value must " +
                        "fold the split");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the folded premultiply slot must prepare " +
                            "with no refusal of any kind: " + reason);
                    }

                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "the moved colors may differ from the " +
                            "original colors."),
                        "the folded premultiply slot must report the " +
                        "folded entries");
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "1 unproven triangle of material slot 0"),
                        "the fold must still report its own forced event");
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.None.Contains(
                            "The opaque material reproduces those colors " +
                            "exactly."),
                        "a folded slot must never claim exact colors");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 7: fold-time emission ---
        /// A folded slot refused by a marker clip produces the marker
        /// refusal and zero forced events. The same fixture without the
        /// marker stub produces exactly one event per folded submesh. An
        /// emitter that reports the forced event before the refusal path
        /// would leak one event into the refused fixture and fail its
        /// first half.
        /// </summary>
        [Test]
        public void ForcedOpaqueReport_MarkerClipRefusalSuppressesTheForcedEvents()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);

            // (a) The marker stub arms the swap clip as a special motion,
            // so the folded slot refuses and no forced event may appear.
            var rootA = new GameObject("AMUSE forced fold marker");
            FixtureAvatarIdentity.AttachVrcDescriptor(rootA);
            rootA.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(rootA);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(rootA);
            SetPreserveCoverage(rootA, 60);
            Material splitA = null;
            Material swapA = null;
            Mesh meshA = null;
            AnimationClip markedClipA = null;
            AnimatorController controllerA = null;
            AmusePlatformFinishState amuseA = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = AlphaSeparationSplitTests
                        .ImportSplitAlphaTexture("forced_fold_marker");
                    splitA = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        texture);
                    swapA = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                    meshA = TwoTriangleSplitMesh();
                    var rendererA = rootA.AddComponent<SkinnedMeshRenderer>();
                    rendererA.sharedMesh = meshA;
                    rendererA.sharedMaterials = new[] { splitA };

                    markedClipA = AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE marked folded swap", string.Empty, 0,
                        (0f, swapA));
                    controllerA = AlphaSeparationTestLifecycle.NewController(
                        rootA, "AMUSE forced marker graph", markedClipA);

                    var reportsA = ErrorReport.CaptureErrors(
                        () => amuseA = RunBarrier(
                            rootA,
                            animatorBindings: new MarkerStubBindings(
                                "AMUSE marked folded swap")));

                    Assert.That(amuseA.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuseA.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .MarkerClipCarriesSlotBinding),
                        Is.EqualTo(1),
                        "the folded slot whose binding the special motion " +
                        "carries must be refused");
                    Assert.That(amuseA.Separation, Is.Null,
                        "the refused slot leaves no candidate, so the " +
                        "renderer prepares nothing");
                    Assert.That(
                        reportsA.Select(r => r.TheError.ToMessage()),
                        Has.None.Contains(
                            "The moved triangles have no opacity proof."),
                        "a refused folded slot must produce zero forced " +
                        "events");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuseA);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(rootA, controllerA);
                if (markedClipA != null)
                {
                    UnityEngine.Object.DestroyImmediate(markedClipA);
                }
                if (meshA != null) UnityEngine.Object.DestroyImmediate(meshA);
                UnityEngine.Object.DestroyImmediate(rootA);
                if (splitA != null)
                {
                    UnityEngine.Object.DestroyImmediate(splitA);
                }
                if (swapA != null)
                {
                    UnityEngine.Object.DestroyImmediate(swapA);
                }
            }

            // (b) The same fixture without the marker stub: the folded
            // slot prepares and reports exactly one forced event for its
            // one folded submesh.
            var rootB = new GameObject("AMUSE forced fold unmarked");
            FixtureAvatarIdentity.AttachVrcDescriptor(rootB);
            rootB.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(rootB);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(rootB);
            SetPreserveCoverage(rootB, 60);
            Material splitB = null;
            Material swapB = null;
            Mesh meshB = null;
            AnimationClip markedClipB = null;
            AnimatorController controllerB = null;
            AmusePlatformFinishState amuseB = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = AlphaSeparationSplitTests
                        .ImportSplitAlphaTexture("forced_fold_marker");
                    splitB = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        texture);
                    swapB = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                    meshB = TwoTriangleSplitMesh();
                    var rendererB = rootB.AddComponent<SkinnedMeshRenderer>();
                    rendererB.sharedMesh = meshB;
                    rendererB.sharedMaterials = new[] { splitB };

                    markedClipB = AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE marked folded swap", string.Empty, 0,
                        (0f, swapB));
                    controllerB = AlphaSeparationTestLifecycle.NewController(
                        rootB, "AMUSE forced marker graph", markedClipB);

                    var reportsB = ErrorReport.CaptureErrors(
                        () => amuseB = RunBarrier(rootB));

                    Assert.That(amuseB.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuseB.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuseB.SlotRefusalCount(reason), Is.Zero,
                            "the unmarked folded slot must prepare with " +
                            "no refusal of any kind: " + reason);
                    }

                    Assert.That(amuseB.Separation, Is.Not.Null,
                        "fixture precondition: the unmarked folded slot " +
                        "must prepare, or the absent event proves nothing");
                    Assert.That(
                        reportsB.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "1 unproven triangle of material slot 0"),
                        "the unmarked folded submesh must report exactly " +
                        "one forced event");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuseB);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(rootB, controllerB);
                if (markedClipB != null)
                {
                    UnityEngine.Object.DestroyImmediate(markedClipB);
                }
                if (meshB != null) UnityEngine.Object.DestroyImmediate(meshB);
                UnityEngine.Object.DestroyImmediate(rootB);
                if (splitB != null)
                {
                    UnityEngine.Object.DestroyImmediate(splitB);
                }
                if (swapB != null)
                {
                    UnityEngine.Object.DestroyImmediate(swapB);
                }
            }
        }

        /// <summary>
        /// Replaces CutoutFixtureSlotPreparesAndCarriesTheOpaqueMapping
        /// (stage 3, V11). End-to-end cutout conversion: a material on
        /// the GUID-loaded installed cutout shader at fresh vendor
        /// defaults — its main texture a fully-opaque mipmap chain —
        /// driven through the barrier with the production delegates and
        /// no seams. The cutout family must convert the way Poiyomi
        /// does: the slot prepares and the prepared record carries the
        /// source-to-opaque mapping, instead of being refused as an
        /// unsupported family.
        /// </summary>
        [Test]
        public void
            CutoutFixtureSlotPreparesAndCarriesTheOpaqueMappingWithRealLilToon()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE cutout conversion candidate real");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.SetTexture(
                    "_MainTex",
                    fixtures.ImportFullyOpaqueMipmap(
                        "cutout_conversion_real"));
                var renderer =
                    AddSingleTriangleRenderer(root, material, out mesh);
                // The cutout proof is texture-backed, so the candidate
                // triangle needs a UV0 domain. Any in-bounds domain works
                // over a fully-opaque chain.
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be analyzable");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: the cutout slot over a " +
                    "fully-opaque mip chain must prove one opaque " +
                    "candidate triangle, or there is no conversion " +
                    "candidate at all");

                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .OpaqueConversionUnsupportedFamily),
                    Is.Zero,
                    "the cutout family must convert, not refuse as an " +
                    "unsupported family");
                Assert.That(
                    amuse.Separation,
                    Is.Not.Null,
                    "the cutout slot must prepare");
                Assert.That(
                    amuse.Separation.Renderers, Has.Count.EqualTo(1));
                Assert.That(
                    amuse.Separation.Renderers[0].Target.Renderer,
                    Is.SameAs(renderer));
                Assert.That(
                    amuse.Separation.TryGetOpaque(material, out var opaque),
                    Is.True,
                    "the prepared record must carry the cutout " +
                    "source-to-opaque mapping");
                Assert.That(opaque, Is.Not.Null);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
            }
        }

        // --- Falsifier: conversion relevance keyed on the family alone. ---
        /// <summary>
        /// A measured Poiyomi 10.0 material shares the renderer with a
        /// convertible lilToon cutout slot. The closed capture keeps the
        /// 10.0 material with the Poiyomi family, so its slot can report
        /// its own row reason. It never converts, so the 9.3 Poiyomi
        /// conversion request must not join the renderer's conversion
        /// relevance. An additive-layer curve on a Poiyomi-only
        /// conversion property is then irrelevant to the lilToon slot,
        /// which still converts (2026-12-17 Poiyomi 10.0 row
        /// measurement).
        /// </summary>
        [Test]
        public void ATenZeroPoiyomiSlotKeepsTheNineThreeConversionRequestOffItsSiblings()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE ten zero sibling conversion relevance");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material cutout = null;
            Material tenZero = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                cutout = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                cutout.SetTexture(
                    "_MainTex",
                    fixtures.ImportFullyOpaqueMipmap(
                        "ten_zero_sibling_cutout"));
                var tenZeroPath = AssetDatabase.GUIDToAssetPath(
                    PoiyomiSourceAttestation.TenZeroMainShaderGuid);
                Assert.That(
                    tenZeroPath, Is.Not.Empty,
                    "fixture precondition: the installed Poiyomi 10.0 " +
                    "shader must resolve by its GUID");
                tenZero = new Material(
                    AssetDatabase.LoadAssetAtPath<Shader>(tenZeroPath));
                AddTwoTriangleRenderer(root, cutout, tenZero, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                Assert.That(
                    cutout.HasProperty("_AddSrcBlend"), Is.False,
                    "fixture precondition: the curve must name a " +
                    "Poiyomi-only conversion property");
                clip = NewFloatClip(
                    "AMUSE ten zero add blend under additive layer",
                    string.Empty,
                    "material._AddSrcBlend",
                    1f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE ten zero sibling graph", clip);
                var layers = controller.layers;
                layers[0].blendingMode =
                    AnimatorLayerBlendingMode.Additive;
                controller.layers = layers;

                amuse = RunProductionBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "fixture precondition: the curve stays outside the " +
                    "alpha request");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: only the lilToon cutout slot " +
                    "proves an opaque candidate; the 10.0 slot is " +
                    "all-Unknown");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .ConversionStateUnderAdditiveLayer),
                    Is.Zero,
                    "a Poiyomi-only curve must not refuse the lilToon " +
                    "sibling through the 9.3 Poiyomi conversion request");
                Assert.That(
                    amuse.Separation, Is.Not.Null,
                    "the lilToon cutout slot must prepare");
                Assert.That(
                    amuse.Separation.TryGetOpaque(cutout, out var opaque),
                    Is.True,
                    "the prepared record must carry the cutout " +
                    "source-to-opaque mapping");
                Assert.That(opaque, Is.Not.Null);
                Assert.That(
                    amuse.Separation.TryGetOpaque(tenZero, out _),
                    Is.False,
                    "the 10.0 material never converts");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(
                    root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (cutout != null)
                {
                    UnityEngine.Object.DestroyImmediate(cutout);
                }

                if (tenZero != null)
                {
                    UnityEngine.Object.DestroyImmediate(tenZero);
                }

                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null)
                    DestroyControllerGraph(controller);
                fixtures.BaseTearDown();
            }
        }

        // --- Final review, Important: the Multi boundary is reachable and
        // --- fail-closed until the rows land -------------------------------

        // Why these fixtures drive the boundary below the avatar pass: the
        // pass's D8 consent pre-scan (CollectTransferConsent) runs the
        // production capture over every assigned material of a supported
        // family, and a supported-container material against the empty row
        // table is by definition unattested, so the pre-scan adds a consent
        // subject and ShouldProceed refuses batch mode before any renderer
        // is analyzed. That gate is production-correct and batch-impassable;
        // the boundary facts the wave pins live one layer below it, in the
        // production selection, the production closed capture, and the
        // production analyze - all real, no resolver injection. The closed
        // capture entry is all-or-nothing on attestation, so the shipping
        // boundary's closed refusal for a Multi material is the batch
        // refusal itself; the per-material transport (the family kept, the
        // refusal named) rides the production analysis capture, which Task 7
        // wired to carry the refused record.

        /// <summary>
        /// A supported-container Multi material at a mode-1 state reaches
        /// the one resolution point on the shipping boundary and refuses
        /// closed until the Task 2 rows land. The selection must serve the
        /// Multi capture request - the wave's Critical 1 falsifier: at the
        /// pre-wave head the schema was null and the shared selection loop
        /// sentinel-ed the material as UnattestedMaterial before any
        /// capture, so the first assertion fails against that behavior.
        /// The closed capture then refuses the batch (all-or-nothing
        /// attestation against the empty row table), and the production
        /// analysis capture carries the refused record: the family stays
        /// Multi, the record names AttestationFailed, and the analyze
        /// transport answers all-Unknown with that refusal value in words.
        /// Coverage map for the admit path this fixture deliberately does
        /// not exercise: the resolution admits through the Task 7 profile
        /// seam (ModeZeroMultiAndRegularTwinResolveToTheSameProvenOpaqueAnswer
        /// and the mode-1/mode-2 parity twins in LilToonMultiResolutionTests),
        /// the identity-recipe clone through the Task 8 recipe fixtures in
        /// LilToonOpaqueTargetTests, and the eligibility decision surface
        /// through the LilToonMultiSourceEligibilityTests matrix.
        /// </summary>
        // --- Falsifier: a selection that nulls the Multi capture request and sentinels the material before resolution fails this fixture at its first assertion. ---
        // Kept stand-in reason (stage 3 part D, 2026-11-10): exact falsifier
        // control. The row needs a synthesized Multi container with an exact
        // keyword set and an unattested row-table state. No installed vendor
        // material produces that state.
        [Test]
        public void ModeOneMultiMaterialReachesResolutionAndRefusesClosedUntilRowsLand()
        {
            var fixtures = new LilToonCutoutConversionFixtures();
            Material material = null;

            try
            {
                fixtures.BaseSetUp();
                material = LilToonFixtureTestBase.CreateCutoutSchemaStandIn(
                    LilToonCutoutConversionFixtures.FixtureTempFolder,
                    "_lil/lilToonMulti",
                    1f,
                    new[] { "UNITY_UI_ALPHACLIP" });

                var selected =
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out var family,
                        out _,
                        out var captureSchema);
                Assert.That(selected, Is.True);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti));
                Assert.That(captureSchema, Is.Not.Null,
                    "at the pre-wave head this schema was null and the " +
                    "shipping selection sentinel-ed the material before " +
                    "the resolution point");

                var batchAdmitted =
                    UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                        new[] { material },
                        new[] { family },
                        captureSchema,
                        AlphaPolicyBounds.Inert,
                        out var captured,
                        RegisteredSourceIdentity.Resolve);
                Assert.That(batchAdmitted, Is.True,
                    "the empty row table must keep the Multi member " +
                    "unattested, closing its own slots through the " +
                    "failing ordinal");
                Assert.That(captured.Captured, Is.Empty);
                Assert.That(
                    captured.UnattestedOrdinals, Is.EqualTo(new[] { 0 }));

                var analyzedMaterial =
                    UnityMaterialSemantics.CaptureAlphaMaterials(
                        new[] { material })[0];
                Assert.That(
                    analyzedMaterial.Family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti),
                    "a refused material keeps the Multi family at the " +
                    "one resolution point");
                Assert.That(
                    analyzedMaterial.MultiResolution, Is.Not.Null);
                Assert.That(
                    analyzedMaterial.MultiResolution.IsResolved, Is.False);
                Assert.That(
                    analyzedMaterial.MultiResolution.Refusal,
                    Is.EqualTo(LilToonMultiResolutionRefusal
                        .AttestationFailed),
                    "the closed refusal value must be the empty row " +
                    "table's AttestationFailed");

                var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                    analyzedMaterial);
                Assert.That(
                    analysis.Semantics.Alpha.IsComplete, Is.False,
                    "the refused transport answers all-Unknown alpha");
                Assert.That(analysis.AlphaUnknownReason, Is.Not.Null);
                Assert.That(
                    analysis.AlphaUnknownReason.Kind,
                    Is.EqualTo(AlphaUnknownKind.UnsupportedMultiState));
                Assert.That(
                    analysis.AlphaUnknownReason.Feature,
                    Is.EqualTo(LilToonMultiResolution.RefusalFeatureWords(
                        LilToonMultiResolutionRefusal.AttestationFailed)),
                    "the transport must name the refusal value in words");
            }
            finally
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The mode-0 state - the observed corpus form, the empty derived
        /// keyword set - refuses closed exactly as the mode-1 one: the row
        /// table's emptiness is mode-independent. Reachability, closed
        /// batch refusal, and transport assertions as in the mode-1
        /// fixture; the falsifier and the coverage map are stated there.
        /// </summary>
        // --- Falsifier: a selection that nulls the Multi capture request and sentinels the material before resolution fails this fixture at its first assertion. ---
        // Kept stand-in reason (stage 3 part D, 2026-11-10): exact falsifier
        // control. The row needs a synthesized Multi container with the empty
        // keyword set and an unattested row-table state. No installed vendor
        // material produces that state.
        [Test]
        public void ModeZeroMultiMaterialReachesResolutionAndRefusesClosedUntilRowsLand()
        {
            var fixtures = new LilToonCutoutConversionFixtures();
            Material material = null;

            try
            {
                fixtures.BaseSetUp();
                material = LilToonFixtureTestBase.CreateCutoutSchemaStandIn(
                    LilToonCutoutConversionFixtures.FixtureTempFolder,
                    "_lil/lilToonMulti",
                    0f,
                    Array.Empty<string>());
                material.renderQueue = 2000;
                material.SetOverrideTag("RenderType", "Opaque");

                var selected =
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out var family,
                        out _,
                        out var captureSchema);
                Assert.That(selected, Is.True);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti));
                Assert.That(captureSchema, Is.Not.Null);

                var batchAdmitted =
                    UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                        new[] { material },
                        new[] { family },
                        captureSchema,
                        AlphaPolicyBounds.Inert,
                        out var captured,
                        RegisteredSourceIdentity.Resolve);
                Assert.That(batchAdmitted, Is.True);
                Assert.That(captured.Captured, Is.Empty);
                Assert.That(
                    captured.UnattestedOrdinals, Is.EqualTo(new[] { 0 }));

                var analyzedMaterial =
                    UnityMaterialSemantics.CaptureAlphaMaterials(
                        new[] { material })[0];
                Assert.That(
                    analyzedMaterial.Family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti));
                Assert.That(
                    analyzedMaterial.MultiResolution, Is.Not.Null);
                Assert.That(
                    analyzedMaterial.MultiResolution.IsResolved, Is.False);
                Assert.That(
                    analyzedMaterial.MultiResolution.Refusal,
                    Is.EqualTo(LilToonMultiResolutionRefusal
                        .AttestationFailed));

                var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                    analyzedMaterial);
                Assert.That(
                    analysis.Semantics.Alpha.IsComplete, Is.False);
                Assert.That(
                    analysis.AlphaUnknownReason.Kind,
                    Is.EqualTo(AlphaUnknownKind.UnsupportedMultiState));
                Assert.That(
                    analysis.AlphaUnknownReason.Feature,
                    Is.EqualTo(LilToonMultiResolution.RefusalFeatureWords(
                        LilToonMultiResolutionRefusal.AttestationFailed)));
            }
            finally
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
            }
        }

        // --- D3 approved-range routing ---------------------------------------
        //
        // The production capture derives the package version from the
        // installed package, so these fixtures install an embedded stand-in
        // vendor package whose declared version is an approved, non-row
        // lilToon version and whose stand-in digests mismatch every pin: a
        // byte-changed in-range install. Everything below runs the real
        // selection, capture, consent pre-scan, transferred admission, and
        // conversion boundary. Only the vendor package is a fixture.

        /// <summary>
        /// Drives the real bindings-capture and barrier passes through the
        /// production entry with no capture, selection, or analysis seam at
        /// all. The consent presenter arrives as the caller's spy.
        /// </summary>
        private static AmusePlatformFinishState RunProductionBarrier(
            GameObject root,
            VersionConsentPresenter consentPresenter)
        {
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, PreparationTestPlatform.Instance);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;
            AmuseStructuralGraphCheck.Execute(context);
            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                consentPresenter);
            return context.GetState<AmusePlatformFinishState>();
        }

        /// <summary>
        /// Drives the real barrier with one capture seam (the approved-range
        /// Multi case) and the caller's consent presenter spy. Selection
        /// delegates to the production map.
        /// </summary>
        private static AmusePlatformFinishState RunProductionBarrier(
            GameObject root,
            ClosedAlphaMaterialCapturer capturer,
            VersionConsentPresenter consentPresenter)
        {
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, PreparationTestPlatform.Instance);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;
            AmuseStructuralGraphCheck.Execute(context);
            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                (Material material,
                    out CapturedAlphaMaterialFamily family,
                    out MaterialEvidenceRequest alphaRelevance,
                    out MaterialEvidenceRequest captureSchema) =>
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out family,
                        out alphaRelevance,
                        out captureSchema),
                capturer,
                // The seam overload's guard demands a resolver. This run
                // grants the shader name through its subject, so the
                // production selection rides the transferred resolver
                // anyway. Naming it keeps the seam overload's guard fed
                // without changing the production answer.
                UnityMaterialSemantics.AnalyzeAlphaMaterialTransferred,
                consentPresenter: consentPresenter);
            return context.GetState<AmusePlatformFinishState>();
        }

        /// <summary>
        /// The D3 approved-range build case: a byte-changed in-range cutout
        /// install through every real path, with no seam between the avatar
        /// and the converter. The strict attestation refuses the stand-in
        /// digests, so at the base commit the pre-scan produces a subject,
        /// the presenter is called, and nothing separates. With the
        /// approval routing, the ask is suppressed, the version-keyed
        /// capture arm admits the member, and the real conversion boundary
        /// passes it without any SourceIdentity refusal.
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): a source the
        // pinned environment cannot supply. The row needs an approved
        // in-range lilToon version whose bytes no vendor ships. Only the
        // embedded vendor package installs it.
        [UnityTest]
        public IEnumerator ByteChangedInRangeInstallSeparatesSilentlyThroughTheRealPipeline()
        {
            var vendor = new VerifiedLilToonTestSeams
                .ApprovedRangeVendorScope();
            var installed = false;
            try
            {
                vendor.InstallCutoutShader();
                installed = true;
                vendor.RequestRegistration();
                var registrationGuard = 0;
                while (!vendor.IsRegistered() &&
                    registrationGuard++ < 600)
                {
                    yield return null;
                }

                Assert.That(
                    vendor.IsRegistered(), Is.True,
                    "the embedded vendor package must register");

                var fixtures = new LilToonCutoutConversionFixtures();
                GameObject root = null;
                Material material = null;
                Mesh mesh = null;
                AmusePlatformFinishState amuse = null;
                var asked = new List<IReadOnlyList<string>>();
                try
                {
                    fixtures.BaseSetUp();
                    root = new GameObject("AMUSE approved range candidate");
                    FixtureAvatarIdentity.AttachVrcDescriptor(root);
                    root.AddComponent<Alrauna.Amuse.Runtime
                        .AmuseAvatarOptimizer>();
                    FixtureProofScope.PinAllSizes(root);
                    material = new Material(vendor.CutoutShader);
                    material.SetTexture(
                        "_MainTex",
                        fixtures.ImportFullyOpaqueMipmap(
                            "approved_range_cutout"));
                    AddSingleTriangleRenderer(
                        root, material, out mesh);
                    // The cutout proof is texture-backed, so the candidate
                    // triangle needs a UV0 domain over the opaque chain.
                    mesh.uv = new[]
                    {
                        new Vector2(0.25f, 0.25f),
                        new Vector2(0.75f, 0.25f),
                        new Vector2(0.25f, 0.75f),
                    };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunProductionBarrier(
                            root,
                            subjects =>
                            {
                                asked.Add(subjects);
                                return false;
                            }));
                    Assert.That(reports, Is.Not.Null,
                        "the capture overload answered");

                    Assert.That(
                        asked, Is.Empty,
                        "an approved version never asks, so the " +
                        "presenter is never called");
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "the approved install analyzes like any other " +
                        "admitted member");
                    Assert.That(
                        amuse.Separation, Is.Not.Null,
                        "the byte-changed in-range install separates");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            material, out var opaque),
                        Is.True,
                        "the prepared record carries the source-to-opaque " +
                        "mapping");
                    Assert.That(opaque, Is.Not.Null);
                    Assert.That(opaque.shader.name,
                        Is.EqualTo(LilToonSourceAttestation
                            .SupportedShaderName),
                        "the real conversion path targets the vendor's " +
                        "own opaque shader");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.Zero,
                        "the conversion boundary passes on the approved " +
                        "version, so no SourceIdentity refusal exists");
                }
                finally
                {
                    // The real pipeline's generated clones can be persisted
                    // by the build's asset saver, so this cleanup destroys
                    // with asset destruction allowed.
                    if (amuse?.Separation != null)
                    {
                        foreach (var clone in amuse.Separation.CreatedClones)
                        {
                            if (clone != null)
                            {
                                UnityEngine.Object.DestroyImmediate(
                                    clone, true);
                            }
                        }

                        foreach (var prepared in amuse.Separation.Renderers)
                        {
                            if (prepared.MeshClone != null)
                            {
                                UnityEngine.Object.DestroyImmediate(
                                    prepared.MeshClone, true);
                            }
                        }
                    }

                    AlphaSeparationTestLifecycle.DestroyCommittedClone(
                        root, null);
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh, true);
                    }

                    if (root != null)
                    {
                        UnityEngine.Object.DestroyImmediate(root, true);
                    }

                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material, true);
                    }

                    fixtures.BaseTearDown();
                }
            }
            finally
            {
                if (installed)
                {
                    vendor.TearDown();
                }
            }
        }

        /// <summary>
        /// The 2.5.0 boundary's negative witness: the same byte-changed
        /// stand-in installed at the bound rides no approval arm. The
        /// consent ask survives, so the presenter is called exactly once.
        /// With the ask declined, nothing separates.
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): a source the
        // pinned environment cannot supply. The row needs an out-of-range
        // lilToon version at the approval boundary. Only the embedded
        // vendor package installs it.
        [UnityTest]
        public IEnumerator OutOfRangeInstallStillAsksThroughTheRealPipeline()
        {
            var vendor = new VerifiedLilToonTestSeams
                .ApprovedRangeVendorScope("2.5.0");
            var installed = false;
            try
            {
                vendor.InstallCutoutShader();
                installed = true;
                vendor.RequestRegistration();
                var registrationGuard = 0;
                while (!vendor.IsRegistered() &&
                    registrationGuard++ < 600)
                {
                    yield return null;
                }

                Assert.That(
                    vendor.IsRegistered(), Is.True,
                    "the embedded vendor package must register");

                var fixtures = new LilToonCutoutConversionFixtures();
                GameObject root = null;
                Material material = null;
                Mesh mesh = null;
                AmusePlatformFinishState amuse = null;
                var asked = new List<IReadOnlyList<string>>();
                try
                {
                    fixtures.BaseSetUp();
                    root = new GameObject("AMUSE approved range boundary");
                    FixtureAvatarIdentity.AttachVrcDescriptor(root);
                    root.AddComponent<Alrauna.Amuse.Runtime
                        .AmuseAvatarOptimizer>();
                    FixtureProofScope.PinAllSizes(root);
                    material = new Material(vendor.CutoutShader);
                    material.SetTexture(
                        "_MainTex",
                        fixtures.ImportFullyOpaqueMipmap(
                            "boundary_cutout"));
                    AddSingleTriangleRenderer(
                        root, material, out mesh);
                    // The cutout proof is texture-backed, so the candidate
                    // triangle needs a UV0 domain over the opaque chain.
                    mesh.uv = new[]
                    {
                        new Vector2(0.25f, 0.25f),
                        new Vector2(0.75f, 0.25f),
                        new Vector2(0.25f, 0.75f),
                    };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunProductionBarrier(
                            root,
                            subjects =>
                            {
                                asked.Add(subjects);
                                return false;
                            }));
                    Assert.That(reports, Is.Not.Null,
                        "the capture overload answered");

                    Assert.That(
                        asked, Has.Count.EqualTo(1),
                        "the bound stays on the consent path, so the " +
                        "presenter asks exactly once");
                    Assert.That(
                        amuse.Separation, Is.Null,
                        "the out-of-range install separates nothing " +
                        "without consent");
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                    AlphaSeparationTestLifecycle.DestroyCommittedClone(
                        root, null);
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh, true);
                    }

                    if (root != null)
                    {
                        UnityEngine.Object.DestroyImmediate(root, true);
                    }

                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material, true);
                    }

                    fixtures.BaseTearDown();
                }
            }
            finally
            {
                if (installed)
                {
                    vendor.TearDown();
                }
            }
        }

        /// <summary>
        /// The capture seam for the approved-range Multi case: real evidence
        /// capture, then the Task 6 profile-injection verify with one
        /// perturbed digest, so the container refuses exactly the way a
        /// byte-changed in-range Multi refuses. The stored record carries
        /// the captured package facts the production resolution point
        /// stores for a real in-range install, whose container GUID the
        /// stand-in cannot present. The member rides the admitted set,
        /// because an approved version admits it through the version-keyed
        /// capture arm.
        /// </summary>
        private bool CaptureApprovedRangeRefusedMulti(
            IReadOnlyList<Material> materials,
            IReadOnlyList<CapturedAlphaMaterialFamily> families,
            MaterialEvidenceRequest request,
            AlphaPolicyBounds bounds,
            int cutoutRawMipCap,
            int exactRawMipCap,
            List<CapturedAlphaMaterial> refusedMembers,
            out ClosedAlphaCaptureOutcome captured)
        {
            var inputs = new MaterialEvidenceCaptureInput[materials.Count];
            for (var index = 0; index < materials.Count; index++)
            {
                inputs[index] = new MaterialEvidenceCaptureInput(
                    materials[index],
                    request,
                    UnityMaterialSemantics.AlphaPredicateRequestFor(
                        materials[index], families[index]));
            }

            var evidence = UnityMaterialEvidenceCapture.Capture(
                inputs, bounds, cutoutRawMipCap, exactRawMipCap);
            var result = new CapturedAlphaMaterial[materials.Count];
            for (var index = 0; index < result.Length; index++)
            {
                var containerName =
                    LilToonMultiResolutionTests.BaseContainerName;
                var sourceEvidence = new LilToonSourceEvidence(
                    containerName,
                    LilToonMultiResolutionTests.TestContainerGuid,
                    true,
                    LilToonSourceAttestation.ShaderFormatVersion,
                    true,
                    LilToonSourceAttestation.PackageName,
                    LilToonSourceAttestation.PackageVersion,
                    null,
                    new string('0', 64),
                    null,
                    LilToonSourceAttestation.IncludeTreeDigest,
                    false,
                    0,
                    Array.Empty<string>(),
                    null,
                    null);
                var resolved = LilToonMultiResolution.Resolve(
                    evidence[index],
                    sourceEvidence,
                    LilToonMultiResolutionTests.MatchingProfile(
                        containerName),
                    request.CaptureKeywords,
                    out _,
                    out _,
                    out var refusal);
                Assert.That(resolved, Is.False,
                    "fixture precondition: the perturbed digest refuses");
                Assert.That(
                    refusal,
                    Is.EqualTo(LilToonMultiResolutionRefusal
                        .AttestationFailed),
                    "fixture precondition: the refusal is the identity " +
                    "failure, not a state refusal");
                result[index] = new CapturedAlphaMaterial(
                    CapturedAlphaMaterialFamily.LilToonMulti,
                    evidence[index],
                    default(PoiyomiSourceEvidence),
                    null,
                    shaderName: materials[index] != null &&
                        materials[index].shader != null
                            ? materials[index].shader.name
                            : null,
                    multiResolution: LilToonMultiResolutionRecord.Refused(
                        refusal,
                        capturedHasPackage: true,
                        capturedPackageVersion:
                            VerifiedLilToonTestSeams
                                .ApprovedRangeVendorVersion));
            }

            captured = new ClosedAlphaCaptureOutcome(
                result, Array.Empty<int>());
            refusedMembers.AddRange(result);
            return true;
        }

        /// <summary>
        /// The D3 Multi limit, in the build: an admitted byte-changed
        /// in-range Multi member keeps its slot-scope UnsupportedMultiState
        /// rows and never separates, in the build like anywhere else. The
        /// production pre-scan cannot see a captured version for a stand-in
        /// Multi container (its asset GUID matches no vendor row), so this
        /// run still asks and the fixture accepts. The ask-removal half of
        /// the Multi case is the consent core's pin. What this run pins:
        /// the approved version's capture admission carries the refused
        /// member into the analysis, and the transport answers the Multi
        /// state refusal with nothing prepared.
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): exact falsifier
        // control. The row needs a synthesized Multi container with an exact
        // keyword set plus an injected version-keyed capture arm. No
        // installed vendor material produces that state.
        [Test]
        public void ByteChangedInRangeMultiKeepsItsRowsAndNeverSeparates()
        {
            var fixtures = new LilToonCutoutConversionFixtures();
            GameObject root = null;
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var asked = new List<IReadOnlyList<string>>();
            var refusedMembers = new List<CapturedAlphaMaterial>();
            try
            {
                fixtures.BaseSetUp();
                material = LilToonFixtureTestBase.CreateCutoutSchemaStandIn(
                    LilToonCutoutConversionFixtures.FixtureTempFolder,
                    "_lil/lilToonMulti",
                    0f,
                    Array.Empty<string>());
                material.renderQueue = 2000;
                material.SetOverrideTag("RenderType", "Opaque");
                root = new GameObject("AMUSE approved multi candidate");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                AddSingleTriangleRenderer(root, material, out mesh);

                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunProductionBarrier(
                        root,
                        (System.Collections.Generic.IReadOnlyList<Material>
                                materials,
                            System.Collections.Generic.IReadOnlyList<
                                CapturedAlphaMaterialFamily> families,
                            MaterialEvidenceRequest request,
                            AlphaPolicyBounds bounds,
                            int cutoutRawMipCap,
                            int exactRawMipCap,
                            out ClosedAlphaCaptureOutcome captured) =>
                            CaptureApprovedRangeRefusedMulti(
                                materials, families, request, bounds,
                                cutoutRawMipCap, exactRawMipCap,
                                refusedMembers,
                                out captured),
                        subjects =>
                        {
                            asked.Add(subjects);
                            return true;
                        }));

                Assert.That(asked.Count, Is.EqualTo(1),
                    "the stand-in Multi container's production gather " +
                    "carries no captured version, so the ask survives " +
                    "here; the core pins its suppression");
                Assert.That(
                    amuse.Separation, Is.Null,
                    "an in-range Multi refused on its bytes keeps " +
                    "slot-scope rows and does not separate");
                Assert.That(
                    refusedMembers, Has.Count.EqualTo(1),
                    "the version-keyed capture arm admitted the refused " +
                    "member");
                var analysis = UnityMaterialSemantics
                    .AnalyzeAlphaMaterialTransferred(refusedMembers[0]);
                Assert.That(
                    analysis.AlphaUnknownReason, Is.Not.Null);
                Assert.That(
                    analysis.AlphaUnknownReason.Kind,
                    Is.EqualTo(AlphaUnknownKind.UnsupportedMultiState),
                    "the admitted refused member keeps its Multi state " +
                    "rows");
                Assert.That(
                    analysis.AlphaUnknownReason.Feature,
                    Is.EqualTo(LilToonMultiResolution.RefusalFeatureWords(
                        LilToonMultiResolutionRefusal.AttestationFailed)));
                Assert.That(reports, Is.Not.Null,
                    "the capture overload answered");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(
                    root, null);
                if (mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(mesh, true);
                }

                if (root != null)
                {
                    UnityEngine.Object.DestroyImmediate(root, true);
                }

                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material, true);
                }

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A mode-2 Multi material with a finite non-zero distance fade
        /// strength resolves to the transparent family and interprets
        /// through it. The transport must answer retention, not an
        /// unsupported feature. The captured keyword set is exactly the
        /// pinned derivation's output for a non-zero strength at mode 2 -
        /// <c>_FADING_ON</c> beside the mode keyword - so the mode gate
        /// admits, and the delegated transparent interpreter's own
        /// distance-fade row answers.
        /// </summary>
        /// <remarks>
        /// Resolution runs through the profile injection seam the Task 6
        /// verify fixtures established. The verdict order, the stored
        /// record, and the delegated interpreter are the production ones.
        /// Only the vendor digest row is injected, because no stand-in
        /// shader can pass the real row verify.
        /// </remarks>
        // --- Falsifier: a Multi transport that answers the retained state as an unsupported feature, or that names any property but _DistanceFade, fails this fixture. ---
        // Kept stand-in reason (stage 3 part D, 2026-11-10): exact falsifier
        // control. The row needs a synthesized Multi container with the
        // exact derived keyword set and an injected digest row. No installed
        // vendor material produces that state.
        [Test]
        public void ModeTwoMultiMaterialWithDistanceFadeStrengthRetainsThroughDelegation()
        {
            var fixtures = new LilToonCutoutConversionFixtures();
            Material material = null;

            try
            {
                fixtures.BaseSetUp();
                material = LilToonFixtureTestBase.CreateCutoutSchemaStandIn(
                    LilToonCutoutConversionFixtures.FixtureTempFolder,
                    "_lil/lilToonMulti",
                    2f,
                    new[] { "UNITY_UI_CLIP_RECT", "_FADING_ON" });
                material.SetVector(
                    "_DistanceFade", new Vector4(0.1f, 0.01f, 0.5f, 1f));

                var selected =
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        material,
                        out var family,
                        out _,
                        out var captureSchema);
                Assert.That(selected, Is.True);
                Assert.That(
                    family,
                    Is.EqualTo(CapturedAlphaMaterialFamily.LilToonMulti));
                Assert.That(captureSchema, Is.Not.Null);

                VerifiedLilToonTestSeams.CaptureVerifiedFixtureMaterials(
                    new[] { material },
                    new[] { family },
                    captureSchema,
                    AlphaPolicyBounds.Inert,
                    int.MaxValue,
                    int.MaxValue,
                    out var captured);
                Assert.That(captured.Captured.Count, Is.EqualTo(1));
                Assert.That(
                    captured.Captured[0].MultiResolution, Is.Not.Null);
                Assert.That(
                    captured.Captured[0].MultiResolution.IsResolved, Is.True,
                    "the derivation-consistent mode-2 state must resolve " +
                    "at the gate");

                var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(
                    captured.Captured[0]);
                Assert.That(
                    analysis.Semantics.Alpha.IsComplete, Is.False,
                    "the retained state answers all-Unknown alpha");
                Assert.That(
                    analysis.AlphaUnknownReason.Kind,
                    Is.EqualTo(AlphaUnknownKind.FeatureRetention));
                Assert.That(
                    analysis.AlphaUnknownReason.Property,
                    Is.EqualTo("_DistanceFade"));
            }
            finally
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
            }
        }


        // --- Task 4: affine _MainTex_ST support (design 2026-08-31) --------

        /// <summary>
        /// Falsifier arm (a) (plan Task 4 item 1): a triangle whose raw
        /// (identity) UV samples a transparent texel is proven opaque once
        /// the material's real non-identity <c>_MainTex</c> ST is applied.
        /// Three proofs, each covering a distinct claim:
        /// <list type="bullet">
        /// <item><description><b>Classifier control.</b> The geometric
        /// transform contrast proven directly against
        /// <see cref="TriangleAlphaClassifier"/> (the classifier the
        /// resolver itself calls), isolated from capture/admission/planner
        /// plumbing.
        /// </description></item>
        /// <item><description><b>Content-decided barrier proof.</b> The
        /// same contrast driven through the real <c>RunBarrier</c> pipeline
        /// — capture, admission, the planner, the resolver, the classifier
        /// — against a real imported, single-level (non-mipmapped) RGBA32
        /// texture whose alpha genuinely varies with UV position. This is
        /// the claim the classifier control alone cannot make: an
        /// implementation that resolved the barrier path with an identity
        /// mapping instead of the captured ST — with capture and the
        /// classifier both individually correct — would still fail here,
        /// because the sampled content differs between the raw and the
        /// transformed domain. Confirmed by mutating
        /// <c>PoiyomiMaterialSemantics.TryGetSupportedUvMapping</c>'s
        /// <c>UvMapping</c> construction to identity and observing this arm
        /// fail. See the implementation report for the exact mutation.
        /// </description></item>
        /// <item><description><b>All-mip conjunction, migration proof.</b>
        /// A real imported texture cannot carry the identity-vs-transform
        /// content contrast <em>and</em> a genuine multi-level mip chain at
        /// once: Unity's generated mip chain box-filters any
        /// partial-opacity region down to the coarsest (1x1) level, whose
        /// single texel then covers the whole UV domain and would refute
        /// <c>ProvenOpaque</c> everywhere regardless of the sampled
        /// position — one non-opaque level refutes the proof for every
        /// triangle, not just the ones near it. This arm therefore uses
        /// uniformly opaque real mip-chain content, where sampled position
        /// is deliberately irrelevant to the content proof, to isolate the
        /// all-mip conjunction and prove the slot prepares and migrates
        /// through the Poiyomi conversion end to end.
        /// </description></item>
        /// </list>
        /// </summary>
        [Test]
        public void PoiyomiNonIdentityStSlotProvesOpaqueAndMigrates()
        {
            var scale = new Vector2(2f, 2f);
            var offset = new Vector2(0.5f, 0.25f);
            var mapping = new UvMapping(0, scale, offset);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.3f, 0.3f),
                new Vector2(0.4f, 0.3f),
                new Vector2(0.3f, 0.4f));
            var field = new AlphaTextureData(
                4,
                4,
                new byte[]
                {
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 255,
                });
            var sampling = new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, field, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent),
                "fixture precondition: the raw (identity) UV domain must " +
                "sample the transparent interior, or the transform " +
                "contrast proves nothing");
            Assert.That(
                AffineUvTransform.TryTransform(
                    AffineUvTransform.Decode(mapping), triangle, out var transformed, out var envelope),
                Is.True);
            Assert.That(
                TriangleAlphaClassifier.Classify(
                    transformed, field, sampling, envelope, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                "the same triangle's ST-transformed domain must sample " +
                "the opaque corner");

            // --- Content-decided barrier proof: real single-level import --
            {
                using var assets = new OverrideTemporaryDirectoryScope(null);
                var root = new GameObject(
                    "AMUSE poiyomi nonidentity st content decided");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
                Material material = null;
                Mesh mesh = null;
                AmusePlatformFinishState amuse = null;
                var fixtures = new PoiyomiTextureBackedFixtures();

                try
                {
                    fixtures.BaseSetUp();
                    // Columns 0, 1 and 7 transparent, the rest opaque —
                    // the same 8x8 column mask
                    // PoiyomiAlphaTests.NonForcedMainTexNonIdentityStPreservesMappingAndClassifies
                    // uses. Raw UV in [0.05,0.1]x[0.15,0.2] sits in column 0
                    // (transparent). Scale (2,2)/offset (0.5,0.25) moves it
                    // to [0.6,0.7]x[0.55,0.65], columns 4-5 (opaque).
                    var alpha = new byte[8 * 8];
                    for (var index = 0; index < alpha.Length; index++)
                    {
                        alpha[index] = 255;
                    }
                    for (var y = 0; y < 8; y++)
                    {
                        alpha[y * 8] = 0;
                        alpha[y * 8 + 1] = 0;
                        alpha[y * 8 + 7] = 0;
                    }
                    material = TextureBackedNonIdentityStMaterial(
                        fixtures.ImportSingleLevelAlphaField(
                            "poiyomi_nonidentity_st_content", 8, 8, alpha),
                        scale,
                        offset);
                    var renderer =
                        AddSingleTriangleRenderer(root, material, out mesh);
                    mesh.uv = new[]
                    {
                        new Vector2(0.05f, 0.15f),
                        new Vector2(0.1f, 0.15f),
                        new Vector2(0.05f, 0.2f),
                    };

                    amuse = RunBarrier(root);

                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                        "the raw UV samples the transparent column mask; " +
                        "only the captured ST transform can move the " +
                        "sampled domain into the opaque columns and prove " +
                        "the candidate through the full capture/admission" +
                        "/planner/resolver/classifier path");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.Zero);
                    Assert.That(
                        amuse.Separation, Is.Not.Null,
                        "the slot must prepare and migrate");
                    Assert.That(
                        amuse.Separation.Renderers, Has.Count.EqualTo(1));
                    Assert.That(
                        amuse.Separation.Renderers[0].Target.Renderer,
                        Is.SameAs(renderer));
                    var slot =
                        amuse.Separation.Renderers[0].CandidateSlots.Single();
                    Assert.That(
                        slot.Plan.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition
                            .WhollyOpaqueCandidate));
                    Assert.That(
                        slot.OpaqueOfAdmitted[material],
                        Is.Not.SameAs(material),
                        "the Poiyomi value converts to a generated clone");
                    Assert.That(
                        amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                    UnityEngine.Object.DestroyImmediate(root);
                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material);
                    }

                    fixtures.BaseTearDown();
                }
            }

            // --- All-mip conjunction and migration: fully-opaque mip chain -
            {
                using var assets = new OverrideTemporaryDirectoryScope(null);
                var root = new GameObject(
                    "AMUSE poiyomi nonidentity st migrates");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                Material material = null;
                Mesh mesh = null;
                AmusePlatformFinishState amuse = null;
                var fixtures = new PoiyomiTextureBackedFixtures();

                try
                {
                    fixtures.BaseSetUp();
                    material = TextureBackedNonIdentityStMaterial(
                        fixtures.ImportFullyOpaqueMipmap(
                            "poiyomi_nonidentity_st"),
                        scale,
                        offset);
                    var renderer =
                        AddSingleTriangleRenderer(root, material, out mesh);
                    mesh.uv = new[]
                    {
                        new Vector2(0.3f, 0.3f),
                        new Vector2(0.4f, 0.3f),
                        new Vector2(0.3f, 0.4f),
                    };

                    amuse = RunBarrier(root);

                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                        "the non-identity-ST slot over a fully-opaque mip " +
                        "chain must prove one opaque candidate triangle");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.Zero);
                    Assert.That(
                        amuse.Separation, Is.Not.Null,
                        "the slot must prepare and migrate");
                    Assert.That(
                        amuse.Separation.Renderers, Has.Count.EqualTo(1));
                    Assert.That(
                        amuse.Separation.Renderers[0].Target.Renderer,
                        Is.SameAs(renderer));
                    var slot =
                        amuse.Separation.Renderers[0].CandidateSlots.Single();
                    Assert.That(
                        slot.Plan.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition
                            .WhollyOpaqueCandidate));
                    Assert.That(
                        slot.OpaqueOfAdmitted[material],
                        Is.Not.SameAs(material),
                        "the Poiyomi value converts to a generated clone");
                    Assert.That(
                        amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                    UnityEngine.Object.DestroyImmediate(root);
                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material);
                    }

                    fixtures.BaseTearDown();
                }
            }
        }

        /// <summary>
        /// Falsifier arm (b): a <c>_MainTex_ST</c> component animated to
        /// exactly its material's serialized default remains an admitted
        /// singleton, so the slot prepares — mirroring the existing
        /// conversion-only positive control
        /// (<see cref="ConversionOnlyAnimationAwayFromDefaultRefusesAndToDefaultPrepares"/>)
        /// for the alpha-relevant ST binding itself.
        /// </summary>
        [Test]
        public void PoiyomiStAnimatedAtSerializedDefaultPrepares()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE poiyomi st animated default");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                material = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportFullyOpaqueMipmap(
                        "poiyomi_st_animated_default"),
                    new Vector2(2f, 2f),
                    new Vector2(0.5f, 0.25f));
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.3f, 0.3f),
                    new Vector2(0.4f, 0.3f),
                    new Vector2(0.3f, 0.4f),
                };
                clip = NewFloatClip(
                    "AMUSE poiyomi st default", string.Empty,
                    "material._MainTex_ST.x", 2f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE poiyomi st default graph", clip);

                amuse = RunBarrier(root);

                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton),
                    Is.Zero,
                    "animation at the serialized default must remain a " +
                    "singleton");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1));
                Assert.That(
                    amuse.Separation, Is.Not.Null,
                    "the animated value equals the serialized default, " +
                    "so the slot must prepare");
                Assert.That(
                    amuse.Separation.CreatedClones, Has.Count.EqualTo(1));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Falsifier arm (c): a <c>_MainTex_ST</c> component animated away
        /// from its material's serialized default refuses
        /// (<c>AnimatedMaterialPropertyNotSingleton</c>) and prepares
        /// nothing.
        /// </summary>
        [Test]
        public void PoiyomiNonSingletonStAnimationRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE poiyomi st non singleton");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                material = TextureBackedNonIdentityStMaterial(
                    fixtures.ImportFullyOpaqueMipmap(
                        "poiyomi_st_non_singleton"),
                    new Vector2(2f, 2f),
                    new Vector2(0.5f, 0.25f));
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.3f, 0.3f),
                    new Vector2(0.4f, 0.3f),
                    new Vector2(0.3f, 0.4f),
                };
                clip = NewFloatClip(
                    "AMUSE poiyomi st non singleton", string.Empty,
                    "material._MainTex_ST.x", 3f);
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE poiyomi st non singleton graph", clip);

                amuse = RunBarrier(root);

                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton),
                    Is.EqualTo(1),
                    "a _MainTex_ST component animated away from its " +
                    "serialized default must refuse at alpha admission");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
                Assert.That(
                    amuse.Separation, Is.Null,
                    "no non-singleton ST input may prepare");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Falsifier arm (d): a structural audit mirroring
        /// <c>AnalysisLeavesEverySourceObjectUnchanged</c>
        /// (<c>RendererAlphaAnalysisIntegrationTests</c>) at the preparation
        /// layer — the source material, its imported texture asset, and the
        /// source mesh are bit-for-bit unchanged after a non-identity-ST
        /// slot prepares and migrates.
        /// </summary>
        [Test]
        public void PoiyomiNonIdentityStPreparationLeavesSourceAssetsUnchanged()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE poiyomi st source preserved");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "poiyomi_st_source_preserved");
                var texturePath = AssetDatabase.GetAssetPath(texture);
                material = TextureBackedNonIdentityStMaterial(
                    texture, new Vector2(2f, 2f), new Vector2(0.5f, 0.25f));
                var renderer =
                    AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.3f, 0.3f),
                    new Vector2(0.4f, 0.3f),
                    new Vector2(0.3f, 0.4f),
                };

                var beforeAssetHash =
                    AssetDatabase.GetAssetDependencyHash(texturePath);
                var beforeReadable = texture.isReadable;
                var beforePixels = texture.GetPixels32(0);
                var beforeVertices = mesh.vertices;
                var beforeUv = mesh.uv;
                var beforeIndices = mesh.GetIndices(0);
                var beforeMaterials = renderer.sharedMaterials;
                var beforeMainTex = material.GetTexture("_MainTex");
                var beforeScale = material.GetTextureScale("_MainTex");
                var beforeOffset = material.GetTextureOffset("_MainTex");

                amuse = RunBarrier(root);

                Assert.That(
                    amuse.Separation, Is.Not.Null,
                    "fixture precondition: the slot must prepare, or the " +
                    "non-mutation proves nothing");
                Assert.That(
                    amuse.Separation.CreatedClones, Is.Not.Empty,
                    "fixture precondition: the material must convert, or " +
                    "the transient boundary proves nothing");

                Assert.That(
                    AssetDatabase.GetAssetDependencyHash(texturePath),
                    Is.EqualTo(beforeAssetHash),
                    "preparation must not re-import or rewrite the " +
                    "texture asset");
                Assert.That(texture.isReadable, Is.EqualTo(beforeReadable));
                Assert.That(
                    texture.GetPixels32(0), Is.EqualTo(beforePixels));
                Assert.That(mesh.vertices, Is.EqualTo(beforeVertices));
                Assert.That(mesh.uv, Is.EqualTo(beforeUv));
                Assert.That(mesh.GetIndices(0), Is.EqualTo(beforeIndices));
                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(beforeMaterials));
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
                Assert.That(
                    material.GetTexture("_MainTex"), Is.SameAs(beforeMainTex));
                Assert.That(
                    material.GetTextureScale("_MainTex"),
                    Is.EqualTo(beforeScale));
                Assert.That(
                    material.GetTextureOffset("_MainTex"),
                    Is.EqualTo(beforeOffset));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Boundary scenario (plan Task 4 item 1, second half): the same
        /// non-identity <c>_MainTex</c> ST shape on a lilToon cutout slot
        /// prepares zero opaque candidates — the C4 frontend gate refuses
        /// the alpha claim itself rather than letting the widened
        /// resolver's affine coverage reach it. Falsifies deleting the
        /// lilToon cutout non-identity-ST gate (F15): with it gone, this
        /// material's alpha would become complete and the slot would
        /// classify and migrate exactly like the Poiyomi scenario above.
        /// </summary>
        [Test]
        public void LilToonCutoutNonIdentityStSlotPreparesNoOpaqueCandidates()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_nonidentity_st_boundary");

                using var arm = CutoutArmFixture.Create(
                    texture,
                    "AMUSE cutout nonidentity st boundary",
                    boundaryMaterial =>
                    {
                        boundaryMaterial.SetTextureScale(
                            "_MainTex", new Vector2(2f, 2f));
                        boundaryMaterial.SetTextureOffset(
                            "_MainTex", new Vector2(0.5f, 0.25f));
                    },
                    null,
                    null);
                var amuse = arm.Run();

                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "a non-identity _MainTex ST must refuse at the " +
                    "lilToon cutout frontend's own C4 gate, not reach the " +
                    "resolver");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
                Assert.That(
                    amuse.Separation, Is.Null,
                    "zero opaque candidates leaves nothing to prepare");
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }


        // --- Task 5 integration coverage: the cutout family end to end -----

        /// <summary>
        /// Cutoff slot outcomes through the full barrier path (spec §8.3).
        /// <para>
        /// Falsifies: an eligibility boundary read as a strict less-than
        /// (which would refuse the at-bound positive control), a cutoff gate
        /// read from the live material instead of the captured evidence, and
        /// a classification that treats an unresolvable admitted material as
        /// transparent instead of refusing the renderer with
        /// <c>AdmittedMaterialSemanticsUnknown</c>.
        /// </para>
        /// </summary>
        [Test]
        public void CutoutCutoffSlotOutcomesThroughTheFullPath()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture =
                    fixtures.ImportFullyOpaqueMipmap("cutoff_outcomes");

                // (a) A cutoff exactly at the twice-margin bound prepares.
                using (var arm = CutoutArmFixture.Create(
                           texture,
                           "AMUSE cutoff at bound",
                           material => material.SetFloat(
                               "_Cutoff",
                               LilToonCutoutSourceEligibility.MaxProvableCutoff),
                           null,
                           null))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero);
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: a cutoff exactly at the " +
                        "twice-margin bound must still prove the triangle " +
                        "opaque, or the boundary has no positive control");
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the at-bound slot must prepare: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.Material, out var opaque),
                        Is.True,
                        "the at-bound slot must convert and carry the " +
                        "opaque mapping");
                    Assert.That(opaque, Is.Not.Null);
                }

                // (b) Above the bound and non-finite refuse at alpha
                // resolution: no provable triangle, nothing retained.
                foreach (var cutoff in new[] { 1f, 1.001f, float.NaN })
                {
                    using (var arm = CutoutArmFixture.Create(
                               texture,
                               "AMUSE cutoff refused",
                               material => material.SetFloat(
                                   "_Cutoff", cutoff),
                               null,
                               null))
                    {
                        var amuse = arm.Run();

                        Assert.That(amuse.AvatarRefusal,
                            Is.EqualTo(AvatarAnimationRefusal.None));
                        Assert.That(
                            amuse.RendererRefusalCount(
                                RendererAnalysisRefusal
                                    .AdmittedMaterialSemanticsUnknown),
                            Is.EqualTo(1),
                            "a cutoff of " + cutoff + " leaves the cutout " +
                            "alpha equation unresolved, which must refuse " +
                            "the renderer at alpha resolution");
                        Assert.That(amuse.SemanticallyRefusedRendererCount,
                            Is.EqualTo(1),
                            "exactly the refusing renderer may be counted");
                        Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                            "a refused renderer is never analyzed");
                        Assert.That(amuse.OpaqueCandidateTriangleCount,
                            Is.Zero,
                            "no triangle may be proven over an unresolved " +
                            "alpha equation");
                        Assert.That(amuse.Separation, Is.Null,
                            "nothing may be retained for the refusing " +
                            "variant, so nothing can ever be applied from " +
                            "it");
                    }
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }
        [Test]
        public void CutoutOptionalCoveragePathsRefuseEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_optional_paths");
                // All-white RGBA doubles as an all-255 red mask channel.
                var mask = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_optional_paths_mask");
                // The mapped-mask threshold pairs resolve at alpha
                // resolution since the mapped emission: over this all-white
                // mask the term saturate(r * 1 + 0.5) is exactly one at
                // every texel of every level, so both writer modes prove the
                // arm's triangle exactly as opaque as the gate-off arm and
                // each arm separates like the cutoff-at-bound control.
                foreach (var threshold in new (string Label,
                    Action<Material> Configure)[]
                {
                    ("_AlphaMaskMode=1 threshold",
                        material =>
                        {
                            material.SetFloat("_AlphaMaskMode", 1f);
                            material.SetFloat("_AlphaMaskValue", 0.5f);
                            material.SetTexture("_AlphaMask", mask);
                        }),
                    ("_AlphaMaskMode=2 threshold",
                        material =>
                        {
                            material.SetFloat("_AlphaMaskMode", 2f);
                            material.SetFloat("_AlphaMaskValue", 0.5f);
                            material.SetTexture("_AlphaMask", mask);
                        }),
                })
                {
                    using var arm = CutoutArmFixture.Create(
                        texture,
                        "AMUSE cutout optional " + threshold.Label,
                        threshold.Configure,
                        null,
                        null);
                    var amuse = arm.Run();

                    Assert.That(
                        amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None),
                        threshold.Label);
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        threshold.Label +
                        ": the mapped threshold term over an all-white " +
                        "mask is exactly one everywhere, so alpha " +
                        "resolution admits the arm");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        threshold.Label +
                        ": the saturating term leaves the triangle an " +
                        "opaque candidate");
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            threshold.Label + ": the slot must prepare: " +
                            reason);
                    }

                    Assert.That(
                        amuse.Separation,
                        Is.Not.Null,
                        threshold.Label);
                    Assert.That(
                        amuse.Separation.TryGetOpaque(arm.Material, out _),
                        Is.True,
                        threshold.Label +
                        ": the arm must convert and carry the opaque " +
                        "mapping");
                }

                var cases = new (string Label, Action<Material> Configure)[]
                {
                    ("_UseDither",
                        material => material.SetFloat("_UseDither", 1f)),
                    ("_AlphaMaskMode=3",
                        material => material.SetFloat("_AlphaMaskMode", 3f)),
                    ("_AlphaMaskMode=4",
                        material => material.SetFloat("_AlphaMaskMode", 4f)),
                    ("_DissolveParams.x",
                        material => material.SetVector(
                            "_DissolveParams",
                            new Vector4(1f, 0f, 0f, 0f))),
                    ("_UseParallax",
                        material => material.SetFloat("_UseParallax", 1f)),
                    ("_ShiftBackfaceUV",
                        material => material.SetFloat(
                            "_ShiftBackfaceUV", 1f)),
                    ("_UDIMDiscardCompile",
                        material => material.SetFloat(
                            "_UDIMDiscardCompile", 1f)),
                    ("_UDIMDiscardMode",
                        material => material.SetFloat(
                            "_UDIMDiscardMode", 1f)),
                    ("_IDMask1",
                        material => material.SetFloat("_IDMask1", 1f)),
                    ("_IDMaskControlsDissolve",
                        material => material.SetFloat(
                            "_IDMaskControlsDissolve", 1f)),
                };

                foreach (var optionalPath in cases)
                {
                    using var arm = CutoutArmFixture.Create(
                        texture,
                        "AMUSE cutout optional " + optionalPath.Label,
                        optionalPath.Configure,
                        null,
                        null);
                    var amuse = arm.Run();

                    Assert.That(
                        amuse.RendererRefusalCount(
                            RendererAnalysisRefusal
                                .AdmittedMaterialSemanticsUnknown),
                        Is.EqualTo(1),
                        optionalPath.Label +
                        ": an active optional coverage path must refuse " +
                        "at alpha resolution");
                    Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero,
                        optionalPath.Label);
                    Assert.That(amuse.Separation, Is.Null,
                        optionalPath.Label);
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        [Test]
        public void UnsupportedCutoutTextureEvidenceRefusesEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            var renderTexture = new RenderTexture(4, 4, 0);
            try
            {
                fixtures.BaseSetUp();
                var cases = new (string Label, Texture Texture)[]
                {
                    ("mirror-wrap",
                        fixtures.ImportMirrorWrapMipmap("cutout_mirror")),
                    ("mismatched-wrap",
                        fixtures.ImportMismatchedWrapMipmap(
                            "cutout_mismatched_wrap")),
                    ("unsupported-format",
                        fixtures.ImportUnsupportedFormatTexture(
                            "cutout_unsupported_format")),
                    ("non-Texture2D", renderTexture),
                };

                foreach (var unsupported in cases)
                {
                    using var arm = CutoutArmFixture.Create(
                        unsupported.Texture,
                        "AMUSE cutout texture " + unsupported.Label,
                        null,
                        null,
                        null);
                    var amuse = arm.Run();

                    var unknownRefusals = amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown);
                    Assert.That(unknownRefusals,
                        Is.EqualTo(0).Or.EqualTo(1),
                        unsupported.Label +
                        ": unsupported evidence may refuse resolution or " +
                        "analyze to no candidate, but never prove opaque");
                    if (unknownRefusals == 0)
                    {
                        Assert.That(amuse.AnalyzedRendererCount,
                            Is.EqualTo(1), unsupported.Label);
                    }
                    Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero,
                        unsupported.Label);
                    Assert.That(amuse.Separation, Is.Null,
                        unsupported.Label);
                }
            }
            finally
            {
                fixtures.BaseTearDown();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        /// <summary>
        /// --- Falsifier: a slot refusal that names only the slot index, the
        /// cause enum, and the renderer name cannot be acted on. The report
        /// must name the refused material by its project path and the exact
        /// shader feature that stopped the proof. A plausible wrong
        /// implementation keeps the old argument list and fails this test.
        /// </summary>
        [Test]
        public void DissolveRefusalReportNamesMaterialPathAndFeature()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            const string reportFolder = "Assets/AmuseTests_AlphaSlotReports";
            if (!AssetDatabase.IsValidFolder(reportFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_AlphaSlotReports");
            }

            var fixtures = new LilToonCutoutConversionFixtures();
            var arm = default(CutoutArmFixture);
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "dissolve_report_main");
                var materialPath = reportFolder + "/DissolveReportMaterial.mat";

                arm = CutoutArmFixture.Create(
                    texture,
                    "AMUSE dissolve report",
                    material =>
                    {
                        material.SetVector(
                            "_DissolveParams",
                            new Vector4(1f, 0f, 0f, 0f));
                        AssetDatabase.CreateAsset(material, materialPath);
                        Assert.That(
                            AssetDatabase.GetAssetPath(material),
                            Is.EqualTo(materialPath),
                            "fixture precondition: the refused material " +
                            "must live at a project asset path");
                    },
                    null,
                    null);

                AmusePlatformFinishState amuse = null;
                var reports = ErrorReport.CaptureErrors(
                    () => amuse = arm.Run());

                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "fixture precondition: an active dissolve path must " +
                    "refuse at alpha resolution");

                var refusalLines = reports
                    .Select(report => report.TheError.ToMessage())
                    .Where(message =>
                        message.Contains(
                            "AdmittedMaterialSemanticsUnknown"))
                    .ToList();
                Assert.That(
                    refusalLines,
                    Is.Not.Empty,
                    "fixture precondition: the refusing slot must emit " +
                    "its own refusal line; captured reports:\n" +
                    string.Join(
                        "\n---\n",
                        reports.Select(report =>
                            report.TheError.ToMessage())));
                Assert.That(
                    refusalLines,
                    Has.Some.Contains(materialPath),
                    "the refusal line must name the refused material by " +
                    "its project path");
                Assert.That(
                    refusalLines,
                    Has.Some.Contains("_DissolveParams"),
                    "the refusal line must name the exact shader " +
                    "property that stopped the proof");
                Assert.That(
                    refusalLines,
                    Has.Some.Contains("Dissolve"),
                    "the refusal line must name the shader feature in " +
                    "plain words");
            }
            finally
            {
                // The refused material is a project asset while the arm is
                // alive. The asset dies first, so the arm's dispose never
                // calls DestroyImmediate on an asset.
                if (AssetDatabase.IsValidFolder(reportFolder))
                {
                    AssetDatabase.DeleteAsset(reportFolder);
                }
                arm?.Dispose();
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// --- Falsifier: an unattested shader has no modeled feature, so
        /// the only useful refusal line names the material by its project
        /// path and the shader that no frontend attests. A plausible wrong
        /// implementation reports only the cause enum and fails this test.
        /// </summary>
        [Test]
        public void UnsupportedShaderRefusalReportNamesMaterialPathAndShader()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            const string reportFolder = "Assets/AmuseTests_AlphaSlotReports";
            // The installed lilToon package's asset postprocessor migrates
            // every created material asset; for this fixture's near-miss
            // shader name its property walk throws inside Unity and Unity
            // logs the exception. That is vendor-package noise around
            // CreateAsset, not AMUSE behavior, so the test expects it only
            // when lilToon is installed and filters it from the
            // pipeline-log guard below.
            var lilToonPostprocessorInstalled =
                AssetDatabase.IsValidFolder("Packages/jp.lilxyzw.liltoon");
            if (lilToonPostprocessorInstalled)
            {
                LogAssert.Expect(
                    LogType.Exception,
                    new Regex("propertyIndex"));
            }
            var loggedExceptions = new List<string>();
            void OnLog(string condition, string stackTrace, LogType type)
            {
                if (type == LogType.Exception)
                {
                    loggedExceptions.Add(condition + "\n" + stackTrace);
                }
            }
            Application.logMessageReceivedThreaded += OnLog;
            if (!AssetDatabase.IsValidFolder(reportFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_AlphaSlotReports");
            }

            try
            {
                var shader = ImportUnsupportedFamilyShader();
                var material = new Material(shader)
                {
                    name = "AMUSE unsupported report",
                };
                var materialPath = reportFolder +
                                   "/UnsupportedReportMaterial.mat";
                AssetDatabase.CreateAsset(material, materialPath);
                Assert.That(
                    AssetDatabase.GetAssetPath(material),
                    Is.EqualTo(materialPath),
                    "fixture precondition: the refused material must " +
                    "live at a project asset path");

                var root = new GameObject("AMUSE unsupported report root");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                AddSingleTriangleRenderer(root, material, out var mesh);
                try
                {
                    AmusePlatformFinishState amuse = null;
                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));

                    Assert.That(
                        amuse.RendererRefusalCount(
                            RendererAnalysisRefusal
                                .AdmittedMaterialSemanticsUnknown),
                        Is.EqualTo(1),
                        "fixture precondition: an unattested shader must " +
                        "refuse as unknown semantics");

                    var refusalLines = reports
                        .Select(report => report.TheError.ToMessage())
                        .Where(message =>
                            message.Contains(
                                "AdmittedMaterialSemanticsUnknown"))
                        .ToList();
                    Assert.That(
                        refusalLines,
                        Is.Not.Empty,
                        "fixture precondition: the refusing slot must " +
                        "emit its own refusal line; captured reports:\n" +
                        string.Join(
                            "\n---\n",
                            reports.Select(report =>
                                report.TheError.ToMessage())));
                    Assert.That(
                        refusalLines,
                        Has.Some.Contains(materialPath),
                        "the refusal line must name the refused material " +
                        "by its project path");
                    Assert.That(
                        refusalLines,
                        Has.Some.Contains(UnsupportedFamilyShaderName),
                        "the refusal line must name the shader that no " +
                        "frontend attests");
                }
                finally
                {
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
            finally
            {
                Application.logMessageReceivedThreaded -= OnLog;
                if (AssetDatabase.IsValidFolder(reportFolder))
                {
                    AssetDatabase.DeleteAsset(reportFolder);
                }
                if (AssetDatabase.IsValidFolder(UnsupportedFamilyTempFolder))
                {
                    AssetDatabase.DeleteAsset(UnsupportedFamilyTempFolder);
                }
            }
            loggedExceptions.RemoveAll(entry =>
                entry.Contains("lilStartup.MigrateMaterial"));
            Assert.That(
                loggedExceptions,
                Is.Empty,
                "the test pipeline must not log exceptions for an " +
                "unsupported shader:\n" +
                string.Join("\n---\n", loggedExceptions));
        }

        /// <summary>
        /// A streaming texture captures through a readable importer clone of
        /// the same source, so its all-opaque chain proves its triangle end
        /// to end. This is the positive control for the streaming capture
        /// route; the GPU blit route itself stays refused for streaming
        /// textures, whose editor read is measured untrustworthy.
        /// </summary>
        /// <summary>
        /// --- Falsifier: an enabled second main texture layer with a fully
        /// opaque layer texture composes by multiply and the renderer still
        /// prepares. The pre-change implementation refused the material on
        /// the bare toggle, so this fails any implementation that restores
        /// the all-or-nothing layer gate.
        /// </summary>
        [Test]
        public void EnabledSecondLayer_MaterialPreparesAndSplits()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE second layer candidate");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.SetTexture(
                    "_MainTex",
                    fixtures.ImportFullyOpaqueMipmap("layer_main"));
                material.SetTexture(
                    "_Main2ndTex",
                    fixtures.ImportFullyOpaqueMipmap("layer_second"));
                material.SetFloat("_UseMain2ndTex", 1f);
                material.SetFloat("_Main2ndTexAlphaMode", 2f);
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the enabled layer must not refuse the material");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the opaque main times the opaque layer proves the " +
                    "triangle");
                Assert.That(
                    amuse.Separation,
                    Is.Not.Null,
                    "the layered slot must prepare a conversion");
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                fixtures.BaseTearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier: a layer at mesh UV mode one, two, or three samples
        /// the named channel, not UV0. The layer texture is transparent at
        /// the UV0 coordinate and opaque at the named channel coordinate.
        /// Only an implementation that reads the named channel proves the
        /// triangle.
        /// </summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void SecondLayerAtMeshUvMode_ProvesThroughNamedChannel(
            int uvMode)
        {
            const string path = "Assets/AmuseTests_LayerUvMode.png";
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE layer UV mode proof candidate");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            var reported = new List<string>();
            void CaptureUvMode(
                string condition, string stackTrace, LogType type)
            {
                if (condition.Contains("[NDMF] Error Reported: "))
                {
                    reported.Add(condition);
                }
            }

            try
            {
                fixtures.BaseSetUp();
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.SetTexture(
                    "_MainTex",
                    fixtures.ImportFullyOpaqueMipmap("uv_mode_proof_main"));

                // The layer texture: transparent texel (0,0), opaque
                // elsewhere. The UV0 coordinate lands on the transparent
                // texel. The named channel coordinate lands on an opaque one.
                var size = 4;
                var pixels = new UnityEngine.Color32[size * size];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new UnityEngine.Color32(255, 255, 255, 255);
                }

                pixels[0] = new UnityEngine.Color32(255, 255, 255, 0);
                var layerTexture = TestTextureImport.WritePng(
                    path, size, size, pixels,
                    importer => importer.mipmapEnabled = false);
                material.SetTexture("_Main2ndTex", layerTexture);

                material.SetFloat("_UseMain2ndTex", 1f);
                material.SetFloat("_Main2ndTexAlphaMode", 2f);
                material.SetFloat("_Main2ndTex_UVMode", uvMode);
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                // Fully inside texel (1,1) of the 4-wide layer texture, and
                // inside the region where bilinear filtering reaches only
                // that texel: every sampled value is exactly 255.
                var selectedCoordinates = new List<Vector2>
                {
                    new Vector2(0.4f, 0.4f),
                    new Vector2(0.48f, 0.4f),
                    new Vector2(0.4f, 0.48f),
                };
                mesh.SetUVs(uvMode, selectedCoordinates);
                var selectedAttribute = uvMode == 1
                    ? UnityEngine.Rendering.VertexAttribute.TexCoord1
                    : uvMode == 2
                        ? UnityEngine.Rendering.VertexAttribute.TexCoord2
                        : UnityEngine.Rendering.VertexAttribute.TexCoord3;
                Assert.That(
                    mesh.HasVertexAttribute(selectedAttribute),
                    Is.True,
                    "fixture precondition: the named UV channel must be " +
                    "allocated on the mesh");

                Application.logMessageReceived += CaptureUvMode;
                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the named layer UV mode must admit in stage B; " +
                    "reported: " + string.Join(" | ", reported));
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the layer proof must read the named channel: UV0 names " +
                    "the transparent texel and would refuse; reported: " +
                    string.Join(" | ", reported));
            }
            finally
            {
                Application.logMessageReceived -= CaptureUvMode;
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                if (UnityEditor.AssetDatabase.LoadAssetAtPath<
                        UnityEngine.Object>(path) != null)
                {
                    UnityEditor.AssetDatabase.DeleteAsset(path);
                }

                fixtures.BaseTearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier: the no-alpha-channel report must fire exactly when
        /// a texture without an alpha channel rides an admitted transparent
        /// material, and the classification must still prove those triangles
        /// from the format theorem. An implementation that refuses the
        /// material, or that stays silent, fails one of the two assertions.
        /// </summary>
        [Test]
        public void NoAlphaSourceTexture_ReportsTheMistakeAndStillSplits()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE no alpha report candidate");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            var reported = new List<string>();
            void Capture(string condition, string stackTrace, LogType type)
            {
                if (condition.Contains("[NDMF] Error Reported: "))
                {
                    reported.Add(condition);
                }
            }

            try
            {
                fixtures.BaseSetUp();
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.SetTexture(
                    "_MainTex",
                    fixtures.ImportNoAlphaSourceTexture("report_main"));
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                Application.logMessageReceived += Capture;

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the theorem proves the alpha; the report refuses " +
                    "nothing");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the no-alpha theorem must prove the triangle");
                Assert.That(
                    reported,
                    Has.Some.Contains("_MainTex"),
                    "the report must name the texture property");
                Assert.That(
                    reported,
                    Has.Some.Contains("no alpha channel"),
                    "the report must name the missing alpha channel");
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                fixtures.BaseTearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void StreamingMipmapProvesThroughTheReadableClone()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE streaming clone candidate");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.SetTexture(
                    "_MainTex",
                    fixtures.ImportStreamingMipmap("cutout_streaming"));
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };

                amuse = RunProductionBarrier(root);

                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the streaming texture must capture through the clone");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the all-opaque streaming chain must prove its triangle");
                Assert.That(
                    amuse.Separation,
                    Is.Not.Null,
                    "the streaming slot must prepare a conversion");
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                fixtures.BaseTearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A characterized generated sub-asset texture with streaming mipmaps
        /// has no disk asset importer. The barrier captures directly from
        /// the resident object and proves opaque end to end.
        /// </summary>
        [Test]
        public void GeneratedSubAssetTexture_IsAdmittedAndProvenOpaqueEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var containerPath = "Assets/AmuseTests_E2EContainer.asset";
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, containerPath);

            var generatedTex = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            generatedTex.name = "AAO_E2E_Texture (AAO UV Packed)";
            var serializedTexture = new SerializedObject(generatedTex);
            var streamingProperty = serializedTexture.FindProperty("m_StreamingMipmaps");
            if (streamingProperty != null)
            {
                streamingProperty.boolValue = true;
                serializedTexture.ApplyModifiedPropertiesWithoutUndo();
            }

            for (var m = 0; m < generatedTex.mipmapCount; m++)
            {
                var dim = Mathf.Max(1, 8 >> m);
                var px = new Color32[dim * dim];
                for (var i = 0; i < px.Length; i++)
                {
                    px[i] = new Color32(255, 255, 255, 255);
                }

                generatedTex.SetPixels32(px, m);
            }

            generatedTex.Apply(false, false);
            AssetDatabase.AddObjectToAsset(generatedTex, containerPath);
            AssetDatabase.SaveAssets();

            var root = new GameObject("AMUSE generated texture e2e");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState state = null;

            try
            {
                Assert.That(
                    generatedTex.streamingMipmaps,
                    Is.True,
                    "fixture precondition: texture must have streaming mipmaps enabled");
                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                material.mainTexture = generatedTex;
                material.SetFloat("_Cutoff", 0.5f);

                var renderer = AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.2f, 0.1f),
                    new Vector2(0.1f, 0.2f)
                };

                state = RunProductionBarrier(root);
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(state.OpaqueCandidateTriangleCount, Is.EqualTo(1));
                Assert.That(state.Separation, Is.Not.Null);
                Assert.That(state.Separation.Renderers, Has.Count.EqualTo(1));
                Assert.That(state.Separation.Renderers[0].Target.Renderer, Is.SameAs(renderer));
                Assert.That(state.Separation.Renderers[0].CandidateSlots, Has.Count.EqualTo(1));
                Assert.That(state.Separation.TryGetOpaque(material, out var opaque), Is.True);
                Assert.That(opaque, Is.Not.Null);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null) UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(root);
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(containerPath) != null)
                {
                    AssetDatabase.DeleteAsset(containerPath);
                }
            }
        }

        /// <summary>
        /// The component's "Preserve Transparency Maximum Mipmap" policy
        /// scopes the opacity proof end to end. A chain that stays opaque
        /// through mip 3 and fades only in its 1x1 tail proves its triangle
        /// under the default cap. The same texture under "All Mips" does
        /// not, because the faded tail is consulted again. A fade inside
        /// the cap still stops the proof under the default cap.
        /// <para>
        /// Falsifies a cap that the build accepts but ignores, and a cap
        /// that converts triangles whose fade sits inside the consulted
        /// levels.
        /// </para>
        /// </summary>
        [Test]
        public void PreserveTransparencyMipPolicyScopesTheProofEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();

                // 32x32 base, mips 0..5: every level opaque except the 1x1
                // tail at mip 5, which is fully transparent.
                var tailHole = fixtures.ImportExplicitMipmapTexture(
                    "cutout_mip_tail_hole",
                    32,
                    mip => mip == 5 ? (byte)0 : (byte)255);

                // The same base with the fade pulled inside the cap: mip 2
                // and every coarser level fully transparent.
                var earlyHole = fixtures.ImportExplicitMipmapTexture(
                    "cutout_mip_early_hole",
                    32,
                    mip => mip >= 2 ? (byte)0 : (byte)255);

                var moved = RunPolicyArm(
                    PolicyArmKind.Mip, "tail default cap", null,
                    mainTex: tailHole);
                Assert.That(
                    moved.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the capped arm must resolve");
                Assert.That(
                    moved.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "a fade above the mip cap must not stop the proof");
                Assert.That(
                    moved.Separation, Is.Not.Null,
                    "the capped proof must prepare a conversion");

                var strict = RunPolicyArm(
                    PolicyArmKind.Mip, "tail all levels",
                    WriteMipPolicy(-1, null), mainTex: tailHole);
                Assert.That(
                    strict.OpaqueCandidateTriangleCount, Is.Zero,
                    "the all-mips policy must consult the faded tail");
                Assert.That(
                    strict.Separation, Is.Null,
                    "the faded tail must stop the conversion");

                var inside = RunPolicyArm(
                    PolicyArmKind.Mip, "early fade default cap", null,
                    mainTex: earlyHole);
                Assert.That(
                    inside.OpaqueCandidateTriangleCount, Is.Zero,
                    "a fade inside the mip cap must still stop the proof");
                Assert.That(
                    inside.Separation, Is.Null,
                    "the policy limits scope; it never waives the " +
                    "consulted levels");
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The component's "Preserve Transparency Minimum Texture Size"
        /// policy scopes the opacity proof end to end. A 32x32 chain
        /// that stays opaque through mip 1 and fades from its 8x8 level
        /// proves its triangle under a minimum size of 9, because the
        /// fade leaves the consulted levels. The same chain under a
        /// minimum size of 8 consults the faded level and stops. A
        /// minimum size above the base width consults nothing and
        /// converts nothing. All Sizes restores the full chain, so the
        /// fade stops the proof again.
        /// <para>
        /// Falsifies a minimum size that the build accepts but ignores,
        /// and a minimum size that waives the consulted faded levels.
        /// </para>
        /// </summary>
        [Test]
        public void PreserveTransparencySizePolicyScopesTheProofEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();

                // 32x32 base: every level opaque except mip 2 and
                // coarser, which are fully transparent.
                var earlyHole = fixtures.ImportExplicitMipmapTexture(
                    "size_policy_early_hole",
                    32,
                    mip => mip >= 2 ? (byte)0 : (byte)255);

                // A minimum size of 9 consults the 32x32 and 16x16
                // levels only. The fade at mip 2 leaves the proof
                // scope, so the triangle moves.
                var capped = RunPolicyArm(
                    PolicyArmKind.Mip, "size cap 9",
                    WriteMipPolicy(null, 9), mainTex: earlyHole);
                Assert.That(
                    capped.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the capped arm must resolve");
                Assert.That(
                    capped.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "a fade inside the size-ignored levels must not " +
                    "stop the proof");
                Assert.That(
                    capped.Separation, Is.Not.Null,
                    "the size-capped proof must prepare a conversion");

                // A minimum size of 8 also consults the faded 8x8
                // level, so the proof must stop.
                var consulted = RunPolicyArm(
                    PolicyArmKind.Mip, "size cap 8",
                    WriteMipPolicy(null, 8), mainTex: earlyHole);
                Assert.That(
                    consulted.OpaqueCandidateTriangleCount, Is.Zero,
                    "a fade inside the consulted levels must stop " +
                    "the proof");
                Assert.That(
                    consulted.Separation, Is.Null,
                    "the size policy limits scope. It never waives " +
                    "the consulted levels");

                // The 32x32 texture is below a 33 minimum on every
                // level. Nothing is consulted and nothing converts.
                var below = RunPolicyArm(
                    PolicyArmKind.Mip, "size below minimum",
                    WriteMipPolicy(null, 33), mainTex: earlyHole);
                Assert.That(
                    below.OpaqueCandidateTriangleCount, Is.Zero,
                    "a texture below the minimum size must not " +
                    "convert");
                Assert.That(
                    below.Separation, Is.Null,
                    "a texture below the minimum size must prepare " +
                    "nothing");

                // All Sizes restores the full chain: the fade is
                // consulted and the proof stops.
                var allSizes = RunPolicyArm(
                    PolicyArmKind.Mip, "size all sizes",
                    WriteMipPolicy(null, FixtureProofScope.AllSizes),
                    mainTex: earlyHole);
                Assert.That(
                    allSizes.OpaqueCandidateTriangleCount, Is.Zero,
                    "All Sizes must consult the faded level");
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The component's alpha noise-gate policy scopes the opacity proof
        /// end to end. A fully-opaque 4x4 chain whose one stray texel sits
        /// below the gate erases that stray, and a polygon whose stray is
        /// sparse under the density bound proves opaque and splits. The
        /// same chain with the gate off keeps the stray a witness, so
        /// the polygon is unproven and the slot stays on its original
        /// material. The texture is authored at runtime and stored as an
        /// asset, so it carries a project identity and capture routes
        /// through the direct GPU path, which applies the policy in its
        /// predicate shader.
        /// <para>
        /// Falsifies a gate that the build accepts but ignores, and a gate
        /// that converts polygons whose strays are not sparse.
        /// </para>
        /// </summary>
        [Test]
        public void TransparencyNoiseGatePolicyDrivesTheProofEndToEnd()
        {
            // The clamp erases the stray, and a density bound of 50
            // treats a sparse erased texel as opaque evidence, so the
            // triangle proves and the barrier prepares the split. The
            // arm stores desktop acceptance in its own fixture body: the
            // stray-texel proof resolves against the narrow authored
            // footprint, and only the accepted policy projects it.
            var converting = RunPolicyArm(
                PolicyArmKind.Alpha, "gate on",
                WriteAlphaGate(100, 2, 50),
                acceptDesktopDifferences: true);
            Assert.That(
                converting.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the gated arm must resolve");
            Assert.That(
                converting.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                "a stray below the gate must not stop the proof");
            Assert.That(
                converting.Separation, Is.Not.Null,
                "the gated proof must prepare a conversion");

            // The gate off keeps the stray a witness: nothing proves,
            // nothing is prepared, and the slot keeps its material.
            var refusing = RunPolicyArm(
                PolicyArmKind.Alpha, "gate off",
                WriteAlphaGate(100, 0, 50));
            Assert.That(
                refusing.SemanticallyRefusedRendererCount, Is.Zero,
                "a witnessing stray is an analysis outcome, not a " +
                "refusal");
            Assert.That(
                refusing.OpaqueCandidateTriangleCount, Is.Zero,
                "the stray must witness without the gate");
            Assert.That(
                refusing.Separation, Is.Null,
                "the unproven slot must stay on its original material");
        }

        /// <summary>
        /// A shader cutoff source stays policy-inert end to end. The
        /// cutout runtime clips by the shader cutoff, so a texel below
        /// the cutoff is discarded there and must never read opaque
        /// through widened evidence: over the stray chain, the inert
        /// defaults and the active policy both prove nothing and prepare
        /// nothing. The active arm is the regression for the direct GPU
        /// route's cutoff gate.
        /// </summary>
        [Test]
        public void ShaderCutoffSourcesStayPolicyInertEndToEnd()
        {
            var inert = RunPolicyArm(
                PolicyArmKind.Cutout, "cutout inert",
                WriteAlphaGate(100, 0, 2));
            Assert.That(
                inert.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the inert cutout arm must resolve");
            Assert.That(
                inert.OpaqueCandidateTriangleCount, Is.Zero,
                "the stray texel must witness under the exact-255 " +
                "contract");
            Assert.That(
                inert.Separation, Is.Null,
                "the unproven cutout slot must stay on its material");

            var active = RunPolicyArm(
                PolicyArmKind.Cutout, "cutout policy",
                WriteAlphaGate(99, 2, 50));
            Assert.That(
                active.SemanticallyRefusedRendererCount, Is.Zero,
                "policy inertness is not a refusal");
            Assert.That(
                active.OpaqueCandidateTriangleCount, Is.Zero,
                "the policy must not erase a texel the shader cutoff " +
                "discards");
            Assert.That(
                active.Separation, Is.Null,
                "the cutout slot must stay policy-inert at any slider " +
                "values");
        }

        /// <summary>
        /// The opaque bound widens the fade proof exactly at the mapped
        /// byte: texels at 254 stay witnesses under the default 100,
        /// whose opaque bound is 255, and prove opaque under 99, whose
        /// bound is 253. Falsifies a bound that never reaches the capture
        /// route and one that widens past its mapped byte.
        /// </summary>
        [Test]
        public void AlphaOpaqueBoundScalesTheProofEndToEnd()
        {
            var widened = RunPolicyArm(
                PolicyArmKind.Alpha, "bound 99",
                WriteAlphaGate(99, 0, 2), uniformAlpha: 254);
            Assert.That(
                widened.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the widened arm must resolve");
            Assert.That(
                widened.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                "texels at 254 meet the mapped opaque bound 253");
            Assert.That(
                widened.Separation, Is.Not.Null,
                "the widened proof must prepare a conversion");

            var exact = RunPolicyArm(
                PolicyArmKind.Alpha, "bound 100",
                WriteAlphaGate(100, 0, 2), uniformAlpha: 254);
            Assert.That(
                exact.SemanticallyRefusedRendererCount, Is.Zero,
                "a witnessing texel is an analysis outcome, not a " +
                "refusal");
            Assert.That(
                exact.OpaqueCandidateTriangleCount, Is.Zero,
                "texels at 254 stay below the exact-255 bound");
            Assert.That(
                exact.Separation, Is.Null,
                "the unproven slot must stay on its original material");
        }

        /// <summary>
        /// Which route the parameterized policy arm drives: the arm's
        /// material route, its fixture texture naming, and its fixture
        /// scope.
        /// </summary>
        private enum PolicyArmKind
        {
            Cutout,
            Mip,
            Alpha,
        }

        /// <summary>
        /// One parameterized single-triangle policy arm over one optimizer
        /// component. The kind picks the arm's material route and the
        /// fixture texture it imports when the caller gives no main
        /// texture, the serialized hook writes the arm's optimizer field
        /// assignments before the shared apply, and the barrier runs
        /// through the production entry with no injected seam. The
        /// material rides the installed lilToon shader loaded by the
        /// production GUID pin. Arms with the fixture scope also run under
        /// the temporary-directory override and tear the fixtures down
        /// with the arm. The fixtures stay for texture staging only.
        /// <para>
        /// The serialized writes must land before the acceptance helper
        /// runs. This SerializedObject caches the component as it was
        /// before that helper stores its acceptance, so applying it
        /// afterwards replays the stale cache and restores the stored
        /// acceptance to false. The alpha arm grants that acceptance
        /// through <c>acceptDesktopDifferences</c>.
        /// </para>
        /// </summary>
        private static AmusePlatformFinishState RunPolicyArm(
            PolicyArmKind kind,
            string armName,
            Action<SerializedObject> writeFields,
            Texture2D mainTex = null,
            byte? uniformAlpha = null,
            bool acceptDesktopDifferences = false)
        {
            string rootName;
            Func<LilToonCutoutConversionFixtures, Material> createMaterial;
            switch (kind)
            {
                case PolicyArmKind.Cutout:
                    rootName = "AMUSE cutout policy " + armName;
                    createMaterial = fixtures =>
                    {
                        var texture = fixtures.ImportStrayTexelTexture(
                            "cutout_policy_stray_" + armName);
                        var material = new Material(LoadInstalledLilToonShader(
                            LilToonSourceAttestation.CutoutShaderGuid,
                            "lilToon cutout shader"));
                        material.SetTexture("_MainTex", texture);
                        return material;
                    };
                    break;
                case PolicyArmKind.Mip:
                    rootName = "AMUSE mip policy " + armName;
                    createMaterial = _ =>
                    {
                        var material = new Material(LoadInstalledLilToonShader(
                            LilToonSourceAttestation.CutoutShaderGuid,
                            "lilToon cutout shader"));
                        material.SetTexture("_MainTex", mainTex);
                        return material;
                    };
                    break;
                default:
                    rootName = "AMUSE alpha policy " + armName;
                    createMaterial = fixtures =>
                    {
                        var texture = uniformAlpha.HasValue
                            ? fixtures.ImportUniformAlphaTexture(
                                "alpha_policy_uniform_" + armName,
                                uniformAlpha.Value)
                            : fixtures.ImportStrayTexelTexture(
                                "alpha_policy_stray_" + armName);
                        var material = new Material(LoadInstalledLilToonShader(
                            LilToonSourceAttestation.TransparentShaderGuid,
                            "lilToon transparent shader"));
                        material.SetTexture("_MainTex", texture);
                        return material;
                    };
                    break;
            }

            using var assets = kind == PolicyArmKind.Mip
                ? null
                : new OverrideTemporaryDirectoryScope(null);
            var fixtures = kind == PolicyArmKind.Mip
                ? null
                : new LilToonCutoutConversionFixtures();
            fixtures?.BaseSetUp();
            var root = new GameObject(rootName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            writeFields?.Invoke(serialized);
            // These numeric writes must land before the acceptance helper
            // runs. This SerializedObject caches the component as it was
            // before that helper stores its acceptance, so applying it
            // afterwards replays the stale cache and restores the stored
            // acceptance to false.
            serialized.ApplyModifiedProperties();
            if (kind == PolicyArmKind.Alpha && acceptDesktopDifferences)
            {
                // The arm's local footprint proof resolves only
                // under the accepted non-anisotropic policy; the
                // caller states that per arm, and no default
                // grants it.
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            }

            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            try
            {
                material = createMaterial(fixtures);
                AddSingleTriangleRenderer(root, material, out mesh);
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };

                amuse = RunProductionBarrier(root);
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                UnityEngine.Object.DestroyImmediate(root);
                fixtures?.BaseTearDown();
            }

            return amuse;
        }

        /// <summary>
        /// Serialized writes for the arm's three alpha noise-gate policy
        /// fields.
        /// </summary>
        private static Action<SerializedObject> WriteAlphaGate(
            int opaquePercent,
            int polygonClampPercent,
            int polygonCoveragePercent)
        {
            return serialized =>
            {
                serialized.FindProperty("_minimumOpaqueAlphaPercent")
                    .intValue = opaquePercent;
                serialized.FindProperty("_polygonAlphaUpperClampPercent")
                    .intValue = polygonClampPercent;
                serialized.FindProperty(
                        "_polygonMinimumOpaqueCoveragePercent")
                    .intValue = polygonCoveragePercent;
            };
        }

        /// <summary>
        /// Serialized writes for the arm's preserve-transparency mip cap
        /// and minimum size. A null leaves that field unwritten. The
        /// arm's material is cutout-recorded, so its proof reads the
        /// cutout arm's own policy fields since the arm-scoped field
        /// selection. The Task 5 follow-up the review adjudicated writes
        /// those fields here.
        /// </summary>
        private static Action<SerializedObject> WriteMipPolicy(
            int? maxMipLevel,
            int? minTextureSize)
        {
            return serialized =>
            {
                if (maxMipLevel.HasValue)
                {
                    serialized.FindProperty(
                            "_cutoutPreserveTransparencyMaxMipLevel")
                        .intValue = maxMipLevel.Value;
                }

                if (minTextureSize.HasValue)
                {
                    serialized.FindProperty(
                            "_cutoutPreserveTransparencyMinTextureSize")
                        .intValue = minTextureSize.Value;
                }
            };
        }


        /// <summary>
        /// Non-singleton animation of every cutout alpha-request scalar,
        /// every addressable alpha vector/color/scale-offset component, and
        /// every conversion recipe scalar refuses at its own relevance layer
        /// (coverage 11).
        /// <para>
        /// Falsifies live-value admission and any relevance set that omits
        /// one requested scalar or addressable component.
        /// </para>
        /// </summary>
        [Test]
        public void
            CutoutNonSingletonAnimationRefusesAtItsRelevanceLayer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_animation");
                using var probe = CutoutArmFixture.Create(
                    texture, "AMUSE cutout defaults probe", null, null, null);

                foreach (var animated in
                         CutoutAnimatedPropertyCases(probe.Material))
                {
                    using var arm = CutoutArmFixture.Create(
                        texture,
                        "AMUSE cutout non-singleton " + animated.Label,
                        null,
                        animated.Binding,
                        animated.Refused);
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None),
                        animated.Label);
                    if (animated.AlphaRelevant)
                    {
                        Assert.That(
                            amuse.RendererRefusalCount(
                                RendererAnalysisRefusal
                                    .AnimatedMaterialPropertyNotSingleton),
                            Is.EqualTo(1),
                            animated.Label + ": every cutout-alpha input " +
                            "must refuse at alpha admission when its curve " +
                            "disagrees with the serialized value");
                    }
                    else
                    {
                        Assert.That(amuse.SemanticallyRefusedRendererCount,
                            Is.Zero, animated.Label);
                        Assert.That(
                            amuse.SlotRefusalCount(
                                AlphaSeparationSlotRefusal
                                    .ConversionStateNotAdmitted),
                            Is.EqualTo(1),
                            animated.Label + ": every conversion recipe " +
                            "input must refuse at conversion admission when " +
                            "its curve disagrees with the serialized value");
                    }

                    Assert.That(amuse.Separation, Is.Null,
                        animated.Label +
                        ": no non-singleton proof input may prepare");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Positive controls for every alpha-proof input: each binding
        /// animated exactly at its material's serialized value remains a
        /// singleton, so the slot prepares.
        /// <para>
        /// Falsifies an admission that cannot represent the
        /// singleton-at-serialized-value case — one that refuses every
        /// animated property outright, or one that substitutes the wrong
        /// component and breaks the alpha proof.
        /// </para>
        /// </summary>
        [Test]
        public void CutoutAnimationAtTheSerializedValuePrepares()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_animation_serialized");
                using var probe = CutoutArmFixture.Create(
                    texture, "AMUSE cutout singleton defaults", null, null,
                    null);

                foreach (var animated in
                         CutoutAnimatedPropertyCases(probe.Material))
                {
                    if (!animated.AlphaRelevant || animated.Label.Contains("_ST."))
                    {
                        continue;
                    }

                    using var arm = CutoutArmFixture.Create(
                        texture,
                        "AMUSE cutout singleton " + animated.Label,
                        null,
                        animated.Binding,
                        animated.Serialized);
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None),
                        animated.Label);
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero, animated.Label);
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(amuse.SlotRefusalCount(reason), Is.Zero,
                            animated.Label +
                            ": animation at the serialized value must " +
                            "remain an admitted singleton: " + reason);
                    }

                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1), animated.Label);
                    Assert.That(amuse.Separation, Is.Not.Null,
                        animated.Label);
                    Assert.That(amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(1), animated.Label);
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// When Unity animates a single component of an _ST vector curve,
        /// Unity's animation runtime writes a degenerate vector (x, 0, 0, 0)
        /// into the renderer's MaterialPropertyBlock, zeroing the other three
        /// components. A rendered gradient probe proves the GPU actually
        /// samples with that degenerate vector (v coordinate collapses to 0).
        /// AMUSE proves the shown values through the materialized clone and
        /// fails closed over the degenerate UV envelope with
        /// AdmittedMaterialSemanticsUnknown. This test pins that exact
        /// engine-limited fail-closed behavior.
        /// </summary>
        [Test]
        public void CutoutAnimationOfDegenerateStComponentVectorRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap("cutout_st_degenerate");
                using var arm = CutoutArmFixture.Create(
                    texture,
                    "AMUSE cutout degenerate ST",
                    null,
                    "material._MainTex_ST.x",
                    1f);
                var amuse = arm.Run();

                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(1));
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "animating a single ST component writes a degenerate vector (x, 0, 0, 0) " +
                    "that collapses UV space and must refuse fail-closed");
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        // --- Task 6: the transparent family end to end -----------------------

        /// <summary>
        /// Replaces TransparentFixtureSlotPreparesAndCarriesTheOpaqueClone
        /// Contract (stage 3, V11). Row 18 — the prepared-clone contract
        /// for a transparent source, through the real capture and
        /// preparation path. The source is a material on the GUID-loaded
        /// installed transparent shader and the barrier runs the
        /// production delegates with no seams, so the clone target is
        /// the installed main shader the production wrapper attests.
        /// <para>
        /// (a) A transparent slot over a fully-opaque mip chain converts
        /// to one clone carrying the attested target shader, all 18
        /// canonical recipe values read back, queue 2000,
        /// <c>RenderType=Opaque</c>, no non-canonical fact, while the
        /// source material keeps every observed fact.
        /// </para>
        /// <para>
        /// (b) A target shader missing one recipe property throws
        /// <see cref="InvalidOperationException"/> — a compatibility
        /// failure, never a refusal — before any clone exists, and no
        /// material leaks.
        /// </para>
        /// </summary>
        [Test]
        public void
            TransparentFixtureSlotPreparesAndCarriesTheOpaqueCloneContractWithRealLilToon()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();

                // (a) The end-to-end prepared-clone contract.
                var root = new GameObject(
                    "AMUSE transparent clone contract real");
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                Material material = null;
                Mesh mesh = null;
                AmusePlatformFinishState amuse = null;
                try
                {
                    material = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader"));
                    material.SetTexture(
                        "_MainTex",
                        fixtures.ImportFullyOpaqueMipmap(
                            "transparent_clone_contract_real"));
                    var renderer = AddSingleTriangleRenderer(
                        root, material, out mesh);
                    mesh.uv = new[]
                    {
                        new Vector2(0.25f, 0.25f),
                        new Vector2(0.75f, 0.25f),
                        new Vector2(0.25f, 0.75f),
                    };

                    var sourceDigest =
                        TransparentSourceDigest(material);

                    amuse = RunProductionBarrier(root);

                    Assert.That(
                        amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: the transparent slot over " +
                        "a fully-opaque mip chain must prove one opaque " +
                        "candidate triangle");
                    foreach (
                        AlphaSeparationSlotRefusal reason in Enum
                            .GetValues(typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the transparent slot must convert: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(
                        amuse.Separation.CreatedClones, Has.Count.EqualTo(1),
                        "exactly one canonical opaque clone must be " +
                        "created for the transparent source");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            material, out var opaque),
                        Is.True,
                        "the prepared record must carry the transparent " +
                        "source-to-opaque mapping");
                    Assert.That(
                        opaque, Is.SameAs(amuse.Separation.CreatedClones[0]),
                        "the mapped opaque result must be the one created " +
                        "clone");
                    AssertPreparedCloneCarriesTheInstalledOpaqueTarget(
                        opaque);
                    Assert.That(
                        TransparentSourceDigest(material),
                        Is.EqualTo(sourceDigest),
                        "the transparent source material must be " +
                        "unchanged by its own conversion");
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                    if (mesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(mesh);
                    }

                    UnityEngine.Object.DestroyImmediate(root);
                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material);
                    }
                }

                // (b) A target shader missing one recipe property throws
                // before any clone exists.
                var cloneContractFolder =
                    TransparentCloneContractTempFolder;
                if (!AssetDatabase.IsValidFolder(cloneContractFolder))
                {
                    AssetDatabase.CreateFolder(
                        "Assets", "AmuseTests_AlphaCloneContract");
                }

                try
                {
                    var missingTarget = ImportShaderWithoutRecipeProperty();
                    var source =
                        LilToonFixtureTestBase
                            .CreateTransparentConversionMaterial();
                    try
                    {
                        var materialsBefore = LoadedMaterialCount();

                        Assert.Throws<InvalidOperationException>(
                            () => LilToonOpaqueTarget
                                .PrepareCanonicalOpaqueClone(
                                    source, missingTarget),
                            "a target that cannot declare the recipe is a " +
                            "compatibility failure, which must throw rather " +
                            "than refuse or half-convert");

                        Assert.That(
                            LoadedMaterialCount(),
                            Is.EqualTo(materialsBefore),
                            "the property check runs before any clone " +
                            "exists, so no material may leak");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(source);
                    }
                }
                finally
                {
                    AssetDatabase.DeleteAsset(cloneContractFolder);
                    Assert.That(
                        AssetDatabase.IsValidFolder(cloneContractFolder),
                        Is.False,
                        "the test-owned clone-contract directory must be " +
                        "deleted even when an assertion fails");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Row 15 — the animation closure over the transparent slot. For
        /// each proof-relevant binding the plan names — the color alpha,
        /// the theorem scalar, both transparent-only scalars, the distance
        /// fade, the dissolve parameters, the alpha mask gate, the scroll
        /// rotation, the main scale-offset, and one clause-2 recipe gate —
        /// a curve disagreeing with the serialized value refuses, and the
        /// refusal is asserted at its own named member: the alpha-request
        /// inputs at
        /// <see cref="RendererAnalysisRefusal.AnimatedMaterialPropertyNotSingleton"/>,
        /// the recipe input at
        /// <see cref="AlphaSeparationSlotRefusal.ConversionStateNotAdmitted"/>.
        /// <para>
        /// Falsifies live-value admission and any transparent request that
        /// omits a proof-relevant property: an omitted property makes its
        /// binding unrecognized or invisible, which fails the member
        /// assertion — the case is asserted to be recognized
        /// (<c>ConversionBindingUnrecognized</c> stays zero) and refused at
        /// its own layer, never merely "not converted".
        /// </para>
        /// </summary>
        [Test]
        public void TransparentNonSingletonAnimationRefusesAtItsRelevanceLayer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_animation");
                using var probe = TransparentArmFixture.Create(
                    texture, "AMUSE transparent defaults probe",
                    null, null, null);

                foreach (var animated in
                         TransparentAnimatedPropertyCases(probe.Material))
                {
                    using var arm = TransparentArmFixture.Create(
                        texture,
                        "AMUSE transparent non-singleton " + animated.Label,
                        null,
                        animated.Binding,
                        animated.Refused);
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None),
                        animated.Label);
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .ConversionBindingUnrecognized),
                        Is.Zero,
                        animated.Label + ": the binding must be recognized " +
                        "by the transparent requests; unrecognized would be " +
                        "the signature of an omitted proof-relevant " +
                        "property");
                    if (animated.AlphaRelevant)
                    {
                        Assert.That(
                            amuse.RendererRefusalCount(
                                RendererAnalysisRefusal
                                    .AnimatedMaterialPropertyNotSingleton),
                            Is.EqualTo(1),
                            animated.Label + ": every transparent alpha " +
                            "input must refuse at alpha admission when its " +
                            "curve disagrees with the serialized value");
                        Assert.That(
                            amuse.SemanticallyRefusedRendererCount,
                            Is.EqualTo(1), animated.Label);
                        Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                            animated.Label);
                    }
                    else
                    {
                        Assert.That(amuse.SemanticallyRefusedRendererCount,
                            Is.Zero, animated.Label);
                        Assert.That(
                            amuse.SlotRefusalCount(
                                AlphaSeparationSlotRefusal
                                    .ConversionStateNotAdmitted),
                            Is.EqualTo(1),
                            animated.Label + ": every conversion recipe " +
                            "input must refuse at conversion admission when " +
                            "its curve disagrees with the serialized value");
                        Assert.That(amuse.AnalyzedRendererCount,
                            Is.EqualTo(1), animated.Label);
                        Assert.That(amuse.OpaqueCandidateTriangleCount,
                            Is.EqualTo(1), animated.Label);
                    }

                    Assert.That(amuse.Separation, Is.Null,
                        animated.Label +
                        ": no non-singleton proof input may prepare");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The transparent slot's animated property cases: exactly the row
        /// 15 list, with the vector inputs at component granularity like
        /// the cutout suite. <c>_UseDither</c> is deliberately absent from
        /// this table — it is not a transparent proof input, and its inert
        /// binding has its own test.
        /// </summary>
        private static IReadOnlyList<(
            string Label,
            string Binding,
            float Serialized,
            float Refused,
            bool AlphaRelevant)> TransparentAnimatedPropertyCases(
                Material material)
        {
            var cases = new List<(
                string Label,
                string Binding,
                float Serialized,
                float Refused,
                bool AlphaRelevant)>();

            foreach (var scalar in new[]
                     {
                         "_Cutoff",
                         "_AlphaBoostFA",
                         "_SubpassCutoff",
                         "_AlphaMaskMode",
                         "_AlphaMaskScale",
                         "_AlphaMaskValue",
                     })
            {
                var serialized = material.GetFloat(scalar);
                cases.Add((
                    scalar,
                    "material." + scalar,
                    serialized,
                    serialized + 1f,
                    true));
            }

            var colorAlpha = material.GetColor("_Color").a;
            cases.Add((
                "_Color.a",
                "material._Color.a",
                colorAlpha,
                colorAlpha + 1f,
                true));

            AddVectorCases(
                cases,
                "_DistanceFade",
                material.GetVector("_DistanceFade"));
            AddVectorCases(
                cases,
                "_DissolveParams",
                material.GetVector("_DissolveParams"));
            AddVectorCases(
                cases,
                "_MainTex_ScrollRotate",
                material.GetVector("_MainTex_ScrollRotate"));

            var scale = material.GetTextureScale("_MainTex");
            var offset = material.GetTextureOffset("_MainTex");
            AddComponentCase(cases, "_MainTex_ST", "x", scale.x);
            AddComponentCase(cases, "_MainTex_ST", "y", scale.y);
            AddComponentCase(cases, "_MainTex_ST", "z", offset.x);
            AddComponentCase(cases, "_MainTex_ST", "w", offset.y);
            var maskScale = material.GetTextureScale("_AlphaMask");
            var maskOffset = material.GetTextureOffset("_AlphaMask");
            AddComponentCase(cases, "_AlphaMask_ST", "x", maskScale.x);
            AddComponentCase(cases, "_AlphaMask_ST", "y", maskScale.y);
            AddComponentCase(cases, "_AlphaMask_ST", "z", maskOffset.x);
            AddComponentCase(cases, "_AlphaMask_ST", "w", maskOffset.y);

            // One representative clause-2 gate: a canonical recipe scalar
            // that conversion writes and the runtime could overwrite.
            var zWrite = material.GetFloat("_ZWrite");
            cases.Add((
                "_ZWrite",
                "material._ZWrite",
                zWrite,
                zWrite + 1f,
                false));

            return cases;
        }

        /// <summary>
        /// The settled animated-<c>_UseDither</c> contract (design §8, Task
        /// 3 Step 8). <c>LIL_RENDER 2</c> compiles the runtime dither path
        /// out entirely, so an animated <c>material._UseDither</c> binding
        /// on a transparent-only renderer is provably inert: it resolves
        /// <see cref="ProofRelevantBindingResolution.Irrelevant"/> against
        /// the family's own relevance requests, and the real capture and
        /// preparation path converts the renderer into a result observably
        /// equivalent to the same renderer without the binding.
        /// <para>
        /// The two scenarios are two independent preparation runs, so the
        /// equivalence table asserts observable facts — triangle outcome,
        /// the absence of every refusal member, clone count, the attested
        /// target shader, queue and <c>RenderType</c>, all 18 canonical
        /// values, and source preservation — never object identity across
        /// runs. <c>Is.SameAs</c> appears only within one run, between the
        /// mapping's clone and the run's own created clone.
        /// </para>
        /// <para>
        /// The same test drives a cutout source with the same disagreeing
        /// binding and asserts it still resolves through the cutout
        /// <c>_UseDither</c> request and still hits the cutout gate, so the
        /// transparent omission did not remove cutout relevance. A
        /// transparent-only resolution other than <c>Irrelevant</c> is
        /// stop condition 6, not an assertion to adjust.
        /// </para>
        /// </summary>
        [Test]
        public void AnimatedUseDither_IsIgnoredAsProvablyInert()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_use_dither");

                // The settled resolution, asserted directly against the
                // family's own relevance objects: a dither binding on the
                // analyzed renderer is irrelevant under both the alpha
                // request and the conversion request.
                var ditherBinding = new CapturedFloatBinding(
                    "body",
                    typeof(SkinnedMeshRenderer).FullName,
                    "material._UseDither",
                    true,
                    new[] { 1f });
                Assert.That(
                    UnityAnimationEvidenceCapture.ResolveProofRelevant(
                        ditherBinding,
                        "body",
                        LilToonTransparentMaterialSemantics
                            .AlphaEvidenceRequest,
                        out _),
                    Is.EqualTo(ProofRelevantBindingResolution.Irrelevant),
                    "the transparent alpha request must not recognize the " +
                    "dither binding: recognizing it would refuse an inert " +
                    "binding");
                Assert.That(
                    UnityAnimationEvidenceCapture.ResolveProofRelevant(
                        ditherBinding,
                        "body",
                        LilToonTransparentSourceEligibility
                            .ConversionEvidenceRequest,
                        out _),
                    Is.EqualTo(ProofRelevantBindingResolution.Irrelevant),
                    "the transparent conversion request must not recognize " +
                    "the dither binding: carrying _UseDither quietly would " +
                    "make the binding conversion-relevant");

                // The bound scenario: the real relevance pass and the real
                // preparation entry over a transparent-only renderer whose
                // one clip animates material._UseDither away from its
                // serialized default.
                var bound = TransparentDitherScenario.Run(
                    fixtures, texture, withBinding: true);
                var unbound = default(TransparentDitherScenario);
                try
                {
                    unbound = TransparentDitherScenario.Run(
                        fixtures, texture, withBinding: false);

                    Assert.That(bound.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "the bound scenario's triangle must prove opaque");
                    Assert.That(unbound.OpaqueCandidateTriangleCount,
                        Is.EqualTo(bound.OpaqueCandidateTriangleCount),
                        "the unbound scenario must prove the same triangle " +
                        "outcome");

                    Assert.That(bound.HasAnyRefusal, Is.False,
                        "the bound scenario must complete with no refusal " +
                        "member of any kind, including the unrecognized-" +
                        "binding refusal");
                    Assert.That(unbound.HasAnyRefusal,
                        Is.EqualTo(bound.HasAnyRefusal));

                    Assert.That(bound.CloneCount, Is.EqualTo(1),
                        "exactly one canonical opaque clone must exist in " +
                        "the bound scenario");
                    Assert.That(unbound.CloneCount,
                        Is.EqualTo(bound.CloneCount));

                    var installedTarget = LoadInstalledLilToonShader(
                        LilToonSourceAttestation.SupportedShaderGuid,
                        "lilToon main shader");
                    Assert.That(bound.CloneShaderName,
                        Is.EqualTo(installedTarget.name),
                        "the bound scenario's clone must carry the " +
                        "attested installed opaque target");
                    Assert.That(unbound.CloneShaderName,
                        Is.EqualTo(bound.CloneShaderName));

                    Assert.That(bound.CloneQueue,
                        Is.EqualTo(LilToonOpaqueTarget
                            .CanonicalOpaqueRenderQueue));
                    Assert.That(bound.CloneRenderType,
                        Is.EqualTo(LilToonOpaqueTarget
                            .CanonicalOpaqueRenderType));
                    Assert.That(unbound.CloneQueue,
                        Is.EqualTo(bound.CloneQueue));
                    Assert.That(unbound.CloneRenderType,
                        Is.EqualTo(bound.CloneRenderType));

                    Assert.That(bound.CloneRecipe,
                        Is.EqualTo(unbound.CloneRecipe),
                        "all 18 canonical values must be equal across the " +
                        "two scenarios, read back property by property");
                    Assert.That(
                        LilToonOpaqueTarget.TryFindNonCanonicalFact(
                            bound.Clone, out _),
                        Is.False,
                        "the bound scenario's clone must read back wholly " +
                        "canonical");

                    Assert.That(bound.SourceDigest,
                        Is.EqualTo(bound.SourceDigestBefore),
                        "the bound scenario's source material, mesh and " +
                        "clip must be unchanged");
                    Assert.That(unbound.SourceDigest,
                        Is.EqualTo(unbound.SourceDigestBefore),
                        "the unbound scenario's source material and mesh " +
                        "must be unchanged");
                    Assert.That(
                        bound.SourceDigest, Is.EqualTo(unbound.SourceDigest),
                        "both scenarios must start from the same source " +
                        "facts");
                }
                finally
                {
                    unbound.Dispose();
                }

                bound.Dispose();

                // The cutout control: the same disagreeing binding still
                // resolves through the cutout _UseDither request and still
                // hits the cutout gate at alpha admission.
                using (var arm = CutoutArmFixture.Create(
                           texture,
                           "AMUSE cutout animated dither gate",
                           null,
                           "material._UseDither",
                           1f))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.RendererRefusalCount(
                            RendererAnalysisRefusal
                                .AnimatedMaterialPropertyNotSingleton),
                        Is.EqualTo(1),
                        "the cutout family must still treat an animated " +
                        "_UseDither as a proof input and refuse the " +
                        "disagreeing curve at its own gate");
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.EqualTo(1));
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.Zero);
                    Assert.That(amuse.Separation, Is.Null);
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// One transparent-only dither scenario: a single-triangle renderer
        /// over the fully-opaque chain, optionally carrying one clip that
        /// animates <c>material._UseDither</c> to 1 against the serialized
        /// default 0. The source sits on the installed transparent shader
        /// loaded by the production GUID pin, and the run is the
        /// production entry with no seams.
        /// </summary>
        private sealed class TransparentDitherScenario : IDisposable
        {
            private GameObject root;
            private Mesh mesh;
            private AnimationClip clip;
            private AnimatorController controller;
            private AmusePlatformFinishState amuse;

            internal Material Source { get; private set; }
            internal string SourceDigestBefore { get; private set; }
            internal string SourceDigest { get; private set; }
            internal int OpaqueCandidateTriangleCount { get; private set; }
            internal bool HasAnyRefusal { get; private set; }
            internal int CloneCount { get; private set; }
            internal Material Clone { get; private set; }
            internal string CloneShaderName { get; private set; }
            internal int CloneQueue { get; private set; }
            internal string CloneRenderType { get; private set; }
            internal float[] CloneRecipe { get; private set; }

            internal static TransparentDitherScenario Run(
                LilToonTransparentConversionFixtures fixtures,
                Texture texture,
                bool withBinding)
            {
                var scenario = new TransparentDitherScenario
                {
                    root = new GameObject(
                        "AMUSE transparent dither " +
                        (withBinding ? "bound" : "unbound")),
                    Source = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader")),
                };
                scenario.Source.SetTexture("_MainTex", texture);
                scenario.root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(scenario.root);
                FixtureAvatarIdentity.AttachVrcDescriptor(scenario.root);

                scenario.mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                scenario.mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                FillInBoundsUvs(scenario.mesh);

                var renderer =
                    scenario.root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = scenario.mesh;
                renderer.sharedMaterials = new[] { scenario.Source };

                if (withBinding)
                {
                    scenario.clip = NewFloatClip(
                        scenario.root.name + " clip", string.Empty,
                        "material._UseDither", 1f);
                    scenario.controller = AlphaSeparationTestLifecycle.NewController(
                        scenario.root, scenario.root.name + " graph",
                        scenario.clip);
                }

                scenario.SourceDigestBefore =
                    TransparentSourceDigest(scenario.Source);

                scenario.amuse = RunProductionBarrier(scenario.root);

                scenario.SourceDigest =
                    TransparentSourceDigest(scenario.Source);
                scenario.OpaqueCandidateTriangleCount =
                    scenario.amuse.OpaqueCandidateTriangleCount;
                scenario.HasAnyRefusal =
                    scenario.amuse.AvatarRefusal !=
                        AvatarAnimationRefusal.None ||
                    scenario.amuse.SemanticallyRefusedRendererCount != 0 ||
                    scenario.amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .UnrecognizedAnimatedMaterialBinding) != 0 ||
                    Enum.GetValues(typeof(AlphaSeparationSlotRefusal))
                        .Cast<AlphaSeparationSlotRefusal>()
                        .Where(reason =>
                            reason != AlphaSeparationSlotRefusal.None)
                        .Any(reason =>
                            scenario.amuse.SlotRefusalCount(reason) != 0);

                if (scenario.amuse.Separation != null)
                {
                    scenario.CloneCount =
                        scenario.amuse.Separation.CreatedClones.Count;
                    if (scenario.amuse.Separation.TryGetOpaque(
                            scenario.Source, out var clone))
                    {
                        scenario.Clone = clone;
                        scenario.CloneShaderName = clone.shader.name;
                        scenario.CloneQueue = clone.renderQueue;
                        scenario.CloneRenderType =
                            clone.GetTag(
                                LilToonOpaqueTarget.RenderTypeTagName,
                                false);
                        scenario.CloneRecipe = LilToonOpaqueTarget
                            .CanonicalOpaqueProperties
                            .Select(recipe => clone.GetFloat(recipe.Property))
                            .ToArray();
                    }
                }

                return scenario;
            }

            public void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (root != null)
                {
                    AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                }

                if (controller != null)
                {
                    DestroyControllerGraph(controller);
                }

                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (Source != null)
                {
                    UnityEngine.Object.DestroyImmediate(Source);
                }

                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Row 20 — locality. A renderer whose transparent slot refuses at
        /// conversion (an eligibility violation the alpha proof does not
        /// touch) or at alpha resolution (an interpretation refusal)
        /// keeps both admitted siblings — the Poiyomi slot and the
        /// lilToon-cutout slot — fully converted, and the refusal never
        /// spreads renderer-wide.
        /// <para>
        /// Falsifies family uncertainty spreading renderer-wide: a barrier
        /// that refuses or drops the whole renderer because one slot's
        /// transparent family could not convert.
        /// </para>
        /// </summary>
        [Test]
        public void RefusedTransparentSlotLeavesItsAdmittedSiblingsConverted()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var opaqueTexture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_locality");

                // (a) Conversion-stage refusal: the transparent slot's
                // triangle is proven, but eligibility refuses the depth
                // comparison, so only that slot is dropped.
                using (var arm = LocalityArmFixture.Create(
                           fixtures, opaqueTexture,
                           transparent => transparent.SetFloat("_ZTest", 8f)))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        "a conversion-stage slot refusal must never " +
                        "refuse the renderer");
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(3),
                        "fixture precondition: all three slots must " +
                        "prove their triangles before conversion");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.EqualTo(1),
                        "the transparent slot's eligibility violation " +
                        "must refuse exactly its own slot");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the two admitted siblings must still prepare");
                    Assert.That(
                        amuse.Separation.Renderers[0].CandidateSlots,
                        Has.Count.EqualTo(2),
                        "exactly the two admitted sibling slots must " +
                        "survive preparation");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.PoiyomiMaterial, out _),
                        Is.True, "the Poiyomi sibling must convert");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.CutoutMaterial, out _),
                        Is.True, "the lilToon-cutout sibling must convert");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.TransparentMaterial, out _),
                        Is.False,
                        "the refused transparent slot must map nothing");
                    Assert.That(amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(2),
                        "exactly the two admitted siblings may clone");
                }

                // (b) Alpha-resolution refusal: the transparent slot's
                // interpretation is Unknown, which unproves only its own
                // triangles while the siblings resolve, classify, convert
                // and prepare.
                using (var arm = LocalityArmFixture.Create(
                           fixtures, opaqueTexture,
                           transparent => transparent.SetFloat(
                               "_SubpassCutoff", 2f)))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        "a slot-local interpretation refusal must never " +
                        "refuse the renderer while a sibling slot " +
                        "resolves");
                    Assert.That(amuse.AnalyzedRendererCount,
                        Is.EqualTo(1),
                        "the renderer must still be analyzed over its " +
                        "resolving slots");
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(2),
                        "exactly the two sibling triangles may prove " +
                        "opaque; the Unknown transparent triangle must " +
                        "not become ProvenOpaque");
                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(
                        amuse.Separation.Renderers[0].CandidateSlots,
                        Has.Count.EqualTo(2));
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.PoiyomiMaterial, out _),
                        Is.True);
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.CutoutMaterial, out _),
                        Is.True);
                    Assert.That(
                        amuse.Separation.TryGetOpaque(
                            arm.TransparentMaterial, out _),
                        Is.False,
                        "the all-Unknown transparent outcome must not " +
                        "prepare");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A conversion-refused slot names the material that refused.
        /// The locality arm's transparent slot refuses conversion through
        /// its depth comparison, exactly one entry reports that refusal,
        /// and the entry names the refused material.
        /// <para>
        /// Falsifies: an emitter that passes no offending material, and a
        /// template that never consumes it.
        /// </para>
        /// </summary>
        [Test]
        public void ConversionRefusedSlotNamesItsMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var opaqueTexture = fixtures.ImportFullyOpaqueMipmap(
                    "conversion_refusal_names_material");

                using (var arm = LocalityArmFixture.Create(
                           fixtures, opaqueTexture,
                           transparent => transparent.SetFloat("_ZTest", 8f)))
                {
                    AmusePlatformFinishState amuse = null;
                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = arm.Run());

                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.EqualTo(1),
                        "fixture precondition: the transparent slot's " +
                        "depth comparison must refuse exactly its own " +
                        "slot");

                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            arm.TransparentMaterial.name),
                        "the refused slot's entry must name the material " +
                        "that refused");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A conversion-refused slot names the inner per-gate refusal, so
        /// the seven conversion arms stop collapsing into one bare enum.
        /// The locality arm's transparent slot refuses through its depth
        /// comparison, and the entry must carry that gate's token after the
        /// cause.
        /// <para>
        /// Falsifies: an emitter that discards the family boundary's inner
        /// refusal token.
        /// </para>
        /// </summary>
        [Test]
        public void ConversionRefusedSlotNamesItsPerGateDetail()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var opaqueTexture = fixtures.ImportFullyOpaqueMipmap(
                    "conversion_refusal_names_gate");

                using (var arm = LocalityArmFixture.Create(
                           fixtures, opaqueTexture,
                           transparent => transparent.SetFloat("_ZTest", 8f)))
                {
                    AmusePlatformFinishState amuse = null;
                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = arm.Run());

                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.EqualTo(1),
                        "fixture precondition: the transparent slot's " +
                        "depth comparison must refuse exactly its own " +
                        "slot");

                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "OpaqueConversionRefused: " +
                            LilToonOpaqueConversionRefusal
                                .UnsupportedDepthComparison),
                        "the refused slot's entry must name the inner " +
                        "per-gate refusal, not the bare cause");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Shared base of the barrier arms: the arm root, its mesh, its
        /// captured finish state, the one barrier run every arm uses, and
        /// the create skeleton the arm fixtures build on. Subclasses add
        /// only their own materials, policy writes, mesh shape, and
        /// cleanup. Every arm material sits on the installed shader,
        /// so the one run is the production entry with no seams.
        /// </summary>
        private abstract class ArmFixture : IDisposable
        {
            protected GameObject root;
            protected Mesh mesh;
            protected AmusePlatformFinishState amuse;

            /// <summary>
            /// Creates the arm root over its optimizer component.
            /// </summary>
            protected Alrauna.Amuse.Runtime.AmuseAvatarOptimizer
                CreateArmRoot(string rootName)
            {
                root = new GameObject(rootName);
                return root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            }

            /// <summary>
            /// Builds the in-bounds single-triangle mesh the one-slot arms
            /// share; the optional hook runs after the UV fill.
            /// </summary>
            protected void BuildSingleTriangleMesh(
                Action<Mesh> configureMesh = null)
            {
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                FillInBoundsUvs(mesh);
                configureMesh?.Invoke(mesh);
            }

            /// <summary>
            /// Attaches the arm's skinned renderer over the given
            /// materials and returns it.
            /// </summary>
            protected SkinnedMeshRenderer AttachRenderer(
                params Material[] materials)
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = materials;
                return renderer;
            }

            internal AmusePlatformFinishState Run()
            {
                amuse = RunProductionBarrier(root);
                return amuse;
            }

            public abstract void Dispose();
        }

        /// <summary>
        /// One three-slot locality arm: a Poiyomi slot, a lilToon-cutout
        /// slot and a configurable transparent slot over one mesh, run
        /// through the production entry with no seams. All three slots sit
        /// on installed shaders loaded by the production GUID pins.
        /// </summary>
        private sealed class LocalityArmFixture : ArmFixture
        {
            private readonly LilToonTransparentConversionFixtures fixtures;

            internal Material PoiyomiMaterial { get; private set; }
            internal Material CutoutMaterial { get; private set; }
            internal Material TransparentMaterial { get; private set; }

            private LocalityArmFixture(
                LilToonTransparentConversionFixtures owner)
            {
                fixtures = owner;
            }

            internal static LocalityArmFixture Create(
                LilToonTransparentConversionFixtures fixtures,
                Texture opaqueTexture,
                Action<Material> configureTransparent)
            {
                var arm = new LocalityArmFixture(fixtures);
                arm.CreateArmRoot("AMUSE transparent locality");
                arm.PoiyomiMaterial = NewRealPoiyomiOpaqueMaterial();
                arm.CutoutMaterial = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                arm.TransparentMaterial = new Material(
                    LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader"));
                FixtureProofScope.PinAllSizes(arm.root);
                arm.CutoutMaterial.SetTexture("_MainTex", opaqueTexture);
                arm.TransparentMaterial.SetTexture(
                    "_MainTex", opaqueTexture);
                configureTransparent(arm.TransparentMaterial);

                arm.mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                        new Vector3(2f, 0f, 0f),
                        new Vector3(3f, 0f, 0f),
                        new Vector3(2f, 1f, 0f),
                        new Vector3(4f, 0f, 0f),
                        new Vector3(5f, 0f, 0f),
                        new Vector3(4f, 1f, 0f),
                    },
                    subMeshCount = 3,
                };
                arm.mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                arm.mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                arm.mesh.SetTriangles(new[] { 6, 7, 8 }, 2);
                FillInBoundsUvs(arm.mesh);

                arm.AttachRenderer(
                    arm.PoiyomiMaterial,
                    arm.CutoutMaterial,
                    arm.TransparentMaterial);

                return arm;
            }

            public override void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (PoiyomiMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(PoiyomiMaterial);
                }

                if (CutoutMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(CutoutMaterial);
                }

                if (TransparentMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(TransparentMaterial);
                }

                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Row 20 — an all-<c>Unknown</c> transparent outcome never becomes
        /// <c>ProvenOpaque</c>, for each named cause: an unsupported texture
        /// format, streamed mips, a texture whose alpha chain cannot be
        /// produced (missing readback), a degenerate triangle, a NaN UV,
        /// and a support-region overflow. Nothing is proven, so nothing is
        /// retained and nothing could ever be applied from these slots.
        /// </summary>
        [Test]
        public void TransparentAllUnknownOutcomesNeverBecomeProvenOpaque()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            var renderTexture = new RenderTexture(4, 4, 0);
            try
            {
                fixtures.BaseSetUp();

                var regionOverflowTexture =
                    fixtures.ImportMostlyOpaqueMipmapWithOneLesserTexel(
                        "transparent_region_overflow");
                var standardTexture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_unknown_causes");

                var cases = new (string Label, Texture Texture,
                    Action<Mesh> ConfigureMesh)[]
                {
                    ("unsupported-format",
                        fixtures.ImportUnsupportedFormatTexture(
                            "transparent_unsupported_format"),
                        null),
                    ("missing-readback", renderTexture, null),
                    ("degenerate-triangle", standardTexture,
                        mesh =>
                        {
                            mesh.vertices = new[]
                            {
                                Vector3.zero,
                                Vector3.right,
                                new Vector3(2f, 0f, 0f),
                            };
                        }),
                    ("nan-uv", standardTexture,
                        mesh =>
                        {
                            var uv = mesh.uv;
                            uv[0] = new Vector2(float.NaN, 0f);
                            mesh.uv = uv;
                        }),
                    ("region-overflow", regionOverflowTexture,
                        mesh =>
                        {
                            mesh.uv = new[]
                            {
                                new Vector2(0f, 0f),
                                new Vector2(31.9375f, 0f),
                                new Vector2(0f, 31.9375f),
                            };
                        }),
                };

                foreach (var unknownCase in cases)
                {
                    var root = new GameObject(
                        "AMUSE transparent unknown " + unknownCase.Label);
                    FixtureAvatarIdentity.AttachVrcDescriptor(root);
                    root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                    FixtureProofScope.PinAllSizes(root);
                    Material material = null;
                    Mesh mesh = null;
                    AmusePlatformFinishState amuse = null;
                    try
                    {
                        material = new Material(LoadInstalledLilToonShader(
                            LilToonSourceAttestation.TransparentShaderGuid,
                            "lilToon transparent shader"));
                        material.SetTexture("_MainTex", unknownCase.Texture);
                        var renderer = AddSingleTriangleRenderer(
                            root, material, out mesh);
                        FillInBoundsUvs(mesh);
                        unknownCase.ConfigureMesh?.Invoke(mesh);

                        amuse = RunProductionBarrier(root);

                        Assert.That(
                            amuse.OpaqueCandidateTriangleCount, Is.Zero,
                            unknownCase.Label +
                            ": an all-Unknown transparent outcome must " +
                            "never become ProvenOpaque");
                        // Where the evidence-level refusals land (the
                        // capture's format/sampler gates or the slot's
                        // resolution) can vary across Unity versions, so
                        // the assertion mirrors the cutout twin: the
                        // uncertainty may refuse resolution or analyze to
                        // no candidate, but never prove opaque.
                        var unknownRefusals = amuse.RendererRefusalCount(
                            RendererAnalysisRefusal
                                .AdmittedMaterialSemanticsUnknown);
                        Assert.That(
                            unknownRefusals,
                            Is.EqualTo(0).Or.EqualTo(1),
                            unknownCase.Label +
                            ": unsupported evidence may refuse resolution " +
                            "or analyze to no candidate, but never prove " +
                            "opaque");
                        if (unknownRefusals == 0)
                        {
                            Assert.That(amuse.AnalyzedRendererCount,
                                Is.EqualTo(1), unknownCase.Label);
                        }
                        Assert.That(amuse.Separation, Is.Null,
                            unknownCase.Label +
                            ": nothing may be retained for an unproven " +
                            "slot, so nothing can ever be applied from it");
                    }
                    finally
                    {
                        AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                        if (mesh != null)
                        {
                            UnityEngine.Object.DestroyImmediate(mesh);
                        }

                        UnityEngine.Object.DestroyImmediate(root);
                        if (material != null)
                        {
                            UnityEngine.Object.DestroyImmediate(material);
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(renderTexture);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The installed transparent material whose <c>_DistanceFade</c>
        /// strength is finite and non-zero resolves to the named retention
        /// refusal, not the generic unknown-semantics destination. The
        /// slot refusal carries the frontend's FeatureRetention reason,
        /// and the refused slot donates nothing: the material keeps its
        /// original assignment, no clone is created, and no triangle
        /// moves.
        /// </summary>
        /// <remarks>
        /// Slot level runs the production selection, the production closed
        /// capture, and the production resolver over the captured
        /// evidence, mirroring the mode-2 retention falsifier's verified
        /// capture; the same fixture then drives the preparation pass end
        /// to end with no seams. Nothing is injected.
        /// </remarks>
        // --- Falsifier: a slot resolution that lands the retained state in the generic unknown bucket, drops the frontend reason, or converts any part of the retained material, fails this fixture. ---
        [Test]
        public void
            TransparentDistanceFadeStrengthRefusesTheSlotAsRetainedByFeature()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_distance_fade_retained");
                using var arm = TransparentArmFixture.Create(
                    texture,
                    "AMUSE transparent distance fade retained",
                    material => material.SetVector(
                        "_DistanceFade",
                        new Vector4(0.1f, 0.01f, 0.5f, 1f)),
                    null,
                    null);

                // Slot level: the production selection and closed capture
                // over the installed transparent material, then the
                // production resolver on the captured evidence, exactly as
                // the renderer path consumes it.
                Assert.That(
                    UnityMaterialSemantics.TrySelectAlphaMaterialRequests(
                        arm.Material,
                        out var family,
                        out var alphaRelevance,
                        out var captureRequest),
                    Is.True,
                    "fixture precondition: the installed transparent " +
                    "material must select at the production selection");
                Assert.That(
                    family,
                    Is.EqualTo(
                        CapturedAlphaMaterialFamily.LilToonTransparent));
                Assert.That(
                    UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                        new[] { arm.Material },
                        new[] { family },
                        captureRequest,
                        AlphaPolicyBounds.Inert,
                        out var captured,
                        RegisteredSourceIdentity.Resolve,
                        int.MaxValue,
                        int.MaxValue),
                    Is.True,
                    "fixture precondition: the installed transparent " +
                    "material must pass the production source " +
                    "attestation");
                Assert.That(captured.Captured.Count, Is.EqualTo(1));

                var result = AdmittedMaterialStates.ResolveSlot(
                    new CapturedMaterialSlotEvidence(0, new[] { 0 }),
                    captured.Captured,
                    System.Array.Empty<
                        (CapturedFloatBinding, AnimatedPropertyRef)>(),
                    alphaRelevance,
                    new AlphaFieldSet(
                        new Dictionary<AlphaFieldKey, AlphaMipChain>()),
                    AlphaSamplingPolicy.ConservativeDesktop,
                    0,
                    UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix,
                    UnityMaterialSemantics.AnalyzeAlphaMaterial);

                Assert.That(result.IsResolved, Is.False);
                Assert.That(
                    result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal
                        .AdmittedMaterialRetainedByFeature),
                    "a finite non-zero _DistanceFade.z must refuse as " +
                    "retention, not as unknown semantics");
                Assert.That(result.UnknownReason, Is.Not.Null);
                Assert.That(
                    result.UnknownReason.Kind,
                    Is.EqualTo(AlphaUnknownKind.FeatureRetention));
                Assert.That(
                    result.UnknownReason.Property,
                    Is.EqualTo("_DistanceFade"));
                Assert.That(
                    result.Resolutions,
                    Is.Empty,
                    "a refused slot proves no triangle, so nothing can " +
                    "move");
                Assert.That(
                    result.Offender,
                    Is.SameAs(captured.Captured[0]),
                    "the refusal must name the retained material");

                // Preparation end to end: the retained slot donates
                // nothing.
                var amuse = arm.Run();

                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialRetainedByFeature),
                    Is.EqualTo(1),
                    "the retained state must land in its own refusal " +
                    "bucket");
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.Zero,
                    "retention must not stack on the generic unknown " +
                    "bucket");
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
                Assert.That(
                    amuse.Separation,
                    Is.Null,
                    "retention keeps the material whole: no clone is " +
                    "created and no triangle moves");
                var live = arm.Renderer.sharedMaterials;
                Assert.That(live, Has.Length.EqualTo(1));
                Assert.That(
                    live[0],
                    Is.SameAs(arm.Material),
                    "the refused slot must keep its original material " +
                    "assignment");
                Assert.That(
                    live[0].GetVector("_DistanceFade"),
                    Is.EqualTo(new Vector4(0.1f, 0.01f, 0.5f, 1f)));
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The depth-test policy on a transparent source whose depth
        /// comparison is Less: a wholly opaque slot converts under the
        /// policy and its success report carries the fixed divergence
        /// sentence, a mixed split also converts under the policy and
        /// carries the same disclosure exactly once, the policy off keeps
        /// today's conversion refusal, an unflagged conversion reports
        /// nothing, and a divergent value in a multi-material swap
        /// converts and moves its proven triangles under the same
        /// disclosure.
        /// </summary>
        [Test]
        public void
            DepthTestDivergencePolicyConvertsWholeAndMixedSplits()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonTransparentConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var opaqueTexture = fixtures.ImportFullyOpaqueMipmap(
                    "transparent_depth_policy_whole");

                // (a) Policy on, wholly opaque plan: every moved triangle
                // lands on one material, so the divergent source converts.
                using (var arm = DepthTestPolicyArmFixture.Create(
                           opaqueTexture,
                           "AMUSE depth policy whole",
                           transparent => transparent.SetFloat("_ZTest", 2f),
                           null,
                           allowDepthTestChange: true,
                           acceptDesktopDifferences: true))
                {
                    AmusePlatformFinishState amuse = null;
                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = arm.Run());

                    Assert.That(
                        amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                        "fixture precondition: the whole slot's triangle " +
                        "must prove opaque");
                    Assert.That(
                        amuse.Separation, Is.Not.Null,
                        "the wholly opaque slot must prepare");
                    Assert.That(
                        amuse.Separation.TryGetOpaque(arm.Material, out _),
                        Is.True,
                        "the divergent but wholly opaque slot must " +
                        "convert under the policy");
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "a wholly opaque plan must convert with no " +
                            "refusal of any kind: " + reason);
                    }
                    // Foreign NDMF plugins may add their own report lines
                    // to the same capture, so the count is asserted on the
                    // sentence itself, never on the whole capture.
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "Some moved triangles now use the normal " +
                            "depth rule because their source material " +
                            "set a special one."),
                        "the flagged wholly opaque slot must report its " +
                        "converted divergence exactly once");
                }

                // (b) Policy on, mixed plan: the proven-opaque triangle
                // moves onto an appended submesh while the unproven
                // triangle stays on the source material. The policy
                // admitted the depth divergence, so the slot converts
                // and the prepared separation discloses it exactly once.
                AlphaSeparationSplitTests.EnsureSplitFolder();
                using (var arm = DepthTestPolicyArmFixture.Create(
                           AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                               "transparent_depth_policy_split"),
                           "AMUSE depth policy mixed",
                           transparent => transparent.SetFloat("_ZTest", 2f),
                           mesh =>
                           {
                               // Two triangles on one submesh: the first
                               // wholly inside the texture's opaque half,
                               // the second wholly inside the translucent
                               // half, so the plan is a mixed split.
                               mesh.vertices = new[]
                               {
                                   new Vector3(0f, 0f, 0f),
                                   new Vector3(1f, 0f, 0f),
                                   new Vector3(0f, 1f, 0f),
                                   new Vector3(2f, 0f, 0f),
                                   new Vector3(3f, 0f, 0f),
                                   new Vector3(2f, 1f, 0f),
                               };
                               mesh.uv = new[]
                               {
                                   new Vector2(0.1f, 0.1f),
                                   new Vector2(0.4f, 0.1f),
                                   new Vector2(0.1f, 0.4f),
                                   new Vector2(0.6f, 0.6f),
                                   new Vector2(0.9f, 0.6f),
                                   new Vector2(0.6f, 0.9f),
                               };
                               mesh.SetTriangles(
                                   new[] { 0, 1, 2, 3, 4, 5 }, 0);
                           },
                           allowDepthTestChange: true,
                           acceptDesktopDifferences: true))
                {
                    AmusePlatformFinishState mixedState = null;
                    var mixedReports = ErrorReport.CaptureErrors(
                        () => mixedState = arm.Run());

                    Assert.That(
                        mixedState.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        mixedState.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        mixedState.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: only the opaque-half " +
                        "triangle may prove, or the plan is not a split");
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            mixedState.SlotRefusalCount(reason), Is.Zero,
                            "a mixed split under the policy must convert " +
                            "with no refusal of any kind: " + reason);
                    }
                    Assert.That(
                        mixedState.Separation, Is.Not.Null,
                        "the mixed split slot must prepare under the " +
                        "policy");
                    Assert.That(
                        mixedState.Separation.TryGetOpaque(
                            arm.Material, out _),
                        Is.True,
                        "the divergent mixed split slot must convert " +
                        "under the policy");
                    Assert.That(
                        mixedReports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "Some moved triangles now use the normal " +
                            "depth rule because their source material " +
                            "set a special one."),
                        "the flagged mixed split slot must report its " +
                        "converted divergence exactly once");
                }

                // (c) Policy off: eligibility refuses the Less depth
                // comparison and the slot keeps today's conversion
                // refusal.
                using (var arm = DepthTestPolicyArmFixture.Create(
                           opaqueTexture,
                           "AMUSE depth policy off",
                           transparent => transparent.SetFloat("_ZTest", 2f),
                           null,
                           allowDepthTestChange: false,
                           acceptDesktopDifferences: true))
                {
                    var amuse = arm.Run();

                    Assert.That(
                        amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                        "fixture precondition: the slot's triangle must " +
                        "prove opaque before conversion runs");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.EqualTo(1),
                        "the unsupported depth comparison must refuse the " +
                        "slot through today's conversion refusal");
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None ||
                            reason == AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "with the policy off no other refusal may " +
                            "fire: " + reason);
                    }
                    Assert.That(
                        amuse.Separation, Is.Null,
                        "the only candidate slot was refused, so nothing " +
                        "is retained");
                }

                // (d) An unflagged conversion reports nothing: a source
                // whose depth test already equals the opaque target
                // keeps the slot's previous report silence.
                using (var arm = DepthTestPolicyArmFixture.Create(
                           opaqueTexture,
                           "AMUSE depth policy unflagged",
                           transparent => transparent.SetFloat("_ZTest", 4f),
                           null,
                           allowDepthTestChange: true,
                           acceptDesktopDifferences: true))
                {
                    AmusePlatformFinishState unflagged = null;
                    var reports = ErrorReport.CaptureErrors(
                        () => unflagged = arm.Run());

                    Assert.That(
                        unflagged.Separation, Is.Not.Null,
                        "fixture precondition: the unflagged slot must " +
                        "prepare");
                    Assert.That(
                        unflagged.Separation.TryGetOpaque(
                            arm.Material, out _),
                        Is.True,
                        "fixture precondition: the unflagged slot must " +
                        "convert");
                    Assert.That(
                        reports.Select(r => r.TheError.ToMessage()),
                        Has.None.Contains(
                            "Some moved triangles now use the normal " +
                            "depth rule because their source material " +
                            "set a special one."),
                        "an unflagged converted slot must not carry the " +
                        "divergence sentence");
                }

                // (e) A divergent value in a multi-material swap now
                // converts on a mixed split: its proven triangles move
                // onto the prepared opaque clone, and the slot's success
                // report carries the divergence sentence exactly once.
                // The convertible sibling converts under the normal rule.
                AlphaSeparationSplitTests.EnsureSplitFolder();
                var swapTexture = AlphaSeparationSplitTests
                    .ImportSplitAlphaTexture(
                        "transparent_depth_policy_swap");
                GameObject swapRoot = null;
                Material divergent = null;
                Material convertible = null;
                Mesh swapMesh = null;
                AnimationClip swapClip = null;
                AnimatorController swapController = null;
                try
                {
                    divergent = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader"));
                    divergent.SetTexture("_MainTex", swapTexture);
                    divergent.SetFloat("_ZTest", 2f);
                    convertible = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader"));
                    convertible.SetTexture("_MainTex", swapTexture);
                    convertible.SetFloat("_ZTest", 4f);

                    swapRoot = new GameObject(
                        "AMUSE depth policy swap fallback");
                    swapRoot.AddComponent<
                        Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                    FixtureProofScope.PinAllSizes(swapRoot);
                    FixtureProofScope.AcceptDesktopAnisotropyDifferences(swapRoot);
                    swapMesh = new Mesh
                    {
                        vertices = new[]
                        {
                            new Vector3(0f, 0f, 0f),
                            new Vector3(1f, 0f, 0f),
                            new Vector3(0f, 1f, 0f),
                            new Vector3(2f, 0f, 0f),
                            new Vector3(3f, 0f, 0f),
                            new Vector3(2f, 1f, 0f),
                        },
                    };
                    swapMesh.uv = new[]
                    {
                        new Vector2(0.1f, 0.1f),
                        new Vector2(0.4f, 0.1f),
                        new Vector2(0.1f, 0.4f),
                        new Vector2(0.6f, 0.6f),
                        new Vector2(0.9f, 0.6f),
                        new Vector2(0.6f, 0.9f),
                    };
                    swapMesh.SetTriangles(
                        new[] { 0, 1, 2, 3, 4, 5 }, 0);
                    var swapRenderer =
                        swapRoot.AddComponent<SkinnedMeshRenderer>();
                    swapRenderer.sharedMesh = swapMesh;
                    swapRenderer.sharedMaterials = new[] { convertible };

                    swapClip = AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE depth policy swap clip",
                        string.Empty, 0, (0f, divergent));
                    swapController = AlphaSeparationTestLifecycle.NewController(
                        swapRoot, "AMUSE depth policy swap graph",
                        swapClip);

                    AmusePlatformFinishState swapState = null;
                    var swapReports = ErrorReport.CaptureErrors(
                        () => swapState = RunProductionBarrier(swapRoot));

                    Assert.That(
                        swapState.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        swapState.Separation, Is.Not.Null,
                        "fixture precondition: the swap slot must " +
                        "prepare through the identity fallback");
                    var swapMapping = swapState.Separation.Renderers[0]
                        .CandidateSlots[0].OpaqueOfAdmitted;
                    Assert.That(swapMapping, Has.Count.EqualTo(2),
                        "fixture precondition: both swap values must " +
                        "map");
                    Assert.That(
                        swapMapping[divergent], Is.Not.SameAs(divergent),
                        "the divergent value converts under the policy, " +
                        "so its proven triangles move onto the prepared " +
                        "opaque clone");
                    Assert.That(
                        swapState.Separation.TryGetOpaque(
                            convertible, out _),
                        Is.True,
                        "fixture precondition: the convertible sibling " +
                        "converts under the normal rule");
                    Assert.That(
                        swapReports.Select(r => r.TheError.ToMessage()),
                        Has.Exactly(1).Contains(
                            "Some moved triangles now use the normal " +
                            "depth rule because their source material " +
                            "set a special one."),
                        "the slot whose divergent value moved must " +
                        "carry the divergence sentence exactly once");
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyCommittedClone(swapRoot, swapController);
                    if (swapMesh != null)
                    {
                        UnityEngine.Object.DestroyImmediate(swapMesh);
                    }

                    if (swapRoot != null)
                    {
                        UnityEngine.Object.DestroyImmediate(swapRoot);
                    }

                    if (divergent != null)
                    {
                        UnityEngine.Object.DestroyImmediate(divergent);
                    }

                    if (convertible != null)
                    {
                        UnityEngine.Object.DestroyImmediate(convertible);
                    }

                    if (swapClip != null)
                    {
                        UnityEngine.Object.DestroyImmediate(swapClip);
                    }
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// --- Falsifier: a transparent source whose alpha mask imports
        /// compressed (DXT1) under an sRGB import must still prove the
        /// triangles whose mask domain is exactly one at every consulted
        /// level. The Census Lab characterization of 2026-09-18 showed a
        /// real garment of this shape proving zero of 524288 triangles
        /// while 228408 held exactly-one domains. An implementation whose
        /// capture or resolution loses DXT1 sRGB exactness proves nothing
        /// and fails here.
        /// </summary>
        [Test]
        public void Dxt1SrgbMask_WhiteRegionTriangleProvesOpaque()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            const string path = "Assets/AmuseTests_Dxt1SrgbMask.png";
            var fixtures = new LilToonTransparentConversionFixtures();
            Material material = null;
            Mesh mesh = null;
            try
            {
                fixtures.BaseSetUp();
                var mainTexture = fixtures.ImportFullyOpaqueMipmap(
                    "dxt1_mask_main");

                var pixels = new Color32[128 * 128];
                for (var y = 0; y < 128; y++)
                {
                    for (var x = 0; x < 128; x++)
                    {
                        pixels[y * 128 + x] = x < 64
                            ? new Color32(255, 255, 255, 255)
                            : new Color32(0, 0, 0, 255);
                    }
                }

                var mask = TestTextureImport.WritePng(
                    path, 128, 128, pixels, importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.sRGBTexture = true;
                        importer.textureCompression =
                            TextureImporterCompression.Compressed;
                        importer.isReadable = false;
                        importer.filterMode = FilterMode.Bilinear;
                        importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                        importer.streamingMipmaps = false;
                    });
                Assert.That(
                    mask.format,
                    Is.EqualTo(TextureFormat.DXT1),
                    "fixture precondition: the mask must import compressed");

                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    "lilToon transparent shader"));
                material.SetTexture("_MainTex", mainTexture);
                material.SetTexture("_AlphaMask", mask);
                material.SetFloat("_AlphaMaskMode", 1f);
                material.SetFloat("_Cutoff", 0.001f);

                var root = new GameObject(
                    "AMUSE dxt1 srgb mask candidate");
                root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                // The domain clears every non-opaque texel support at every
                // consulted level. The coarsest consulted level is 8 by 8
                // under the default mip cap of 4. There the white half
                // covers texels 0 to 3 and their bilinear supports span
                // 0.5 to 3.5 texels. A domain edge within half a texel of
                // the repeat seam or of the black half blends a non-opaque
                // texel, and the triangle stays unproven by design.
                mesh.uv = new[]
                {
                    new Vector2(0.3f, 0.3f),
                    new Vector2(0.4f, 0.3f),
                    new Vector2(0.3f, 0.4f),
                };
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                AmusePlatformFinishState amuse = null;
                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunProductionBarrier(root));

                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "the materials must resolve: reported " +
                    string.Join(
                        " | ",
                        reports.Select(r => r.TheError.ToMessage())));
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "the white-region triangle's mask domain is exactly " +
                    "one at every consulted level and must prove: " +
                    "reported " +
                    string.Join(
                        " | ",
                        reports.Select(r => r.TheError.ToMessage())));
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path)
                    != null)
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        [Test]
        public void Dxt1SrgbMask_SeamBlendTriangleStaysUnproven()
        {
            // --- Falsifier: a classifier that drops the bilinear repeat
            // support margin proves this triangle. The exact rule refuses
            // it: at the coarsest consulted level the domain edge sits
            // within half a texel of the repeat seam and provably blends
            // the wrapped black column. Characterization: this assertion
            // passed on first observation, so it pins the existing exact
            // behavior rather than a regression fix.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            const string path = "Assets/AmuseTests_Dxt1SrgbMaskSeam.png";
            var fixtures = new LilToonTransparentConversionFixtures();
            Material material = null;
            Mesh mesh = null;
            try
            {
                fixtures.BaseSetUp();
                var mainTexture = fixtures.ImportFullyOpaqueMipmap(
                    "dxt1_mask_seam_main");

                var pixels = new Color32[128 * 128];
                for (var y = 0; y < 128; y++)
                {
                    for (var x = 0; x < 128; x++)
                    {
                        pixels[y * 128 + x] = x < 64
                            ? new Color32(255, 255, 255, 255)
                            : new Color32(0, 0, 0, 255);
                    }
                }

                var mask = TestTextureImport.WritePng(
                    path, 128, 128, pixels, importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.sRGBTexture = true;
                        importer.textureCompression =
                            TextureImporterCompression.Compressed;
                        importer.isReadable = false;
                        importer.filterMode = FilterMode.Bilinear;
                        importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                        importer.streamingMipmaps = false;
                    });
                Assert.That(
                    mask.format,
                    Is.EqualTo(TextureFormat.DXT1),
                    "fixture precondition: the mask must import compressed");

                material = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.TransparentShaderGuid,
                    "lilToon transparent shader"));
                material.SetTexture("_MainTex", mainTexture);
                material.SetTexture("_AlphaMask", mask);
                material.SetFloat("_AlphaMaskMode", 1f);
                material.SetFloat("_Cutoff", 0.001f);

                var root = new GameObject(
                    "AMUSE dxt1 srgb mask seam candidate");
                root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                // The domain edge at 0.05 sits 0.4 texels from the repeat
                // seam on the 8 by 8 coarsest consulted level. The wrapped
                // black column's bilinear support reaches 0.5 texels, so
                // the edge blend is provably sub-one at that level.
                mesh.uv = new[]
                {
                    new Vector2(0.05f, 0.05f),
                    new Vector2(0.2f, 0.05f),
                    new Vector2(0.05f, 0.2f),
                };
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                AmusePlatformFinishState amuse = null;
                var reports = ErrorReport.CaptureErrors(
                    () => amuse = RunProductionBarrier(root));

                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "the materials must resolve: reported " +
                    string.Join(
                        " | ",
                        reports.Select(r => r.TheError.ToMessage())));
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(0),
                    "the domain edge provably blends the wrapped black " +
                    "column at the coarsest consulted level, so the " +
                    "triangle must stay on its original material: " +
                    "reported " +
                    string.Join(
                        " | ",
                        reports.Select(r => r.TheError.ToMessage())));
            }
            finally
            {
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                fixtures.BaseTearDown();
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path)
                    != null)
                {
                    AssetDatabase.DeleteAsset(path);
                }
            }
        }

        // --- Task 6 transparent helpers ---------------------------------------

        private const string TransparentCloneContractTempFolder =
            "Assets/AmuseTests_AlphaCloneContract";

        private const string TransparentCloneContractMissingShaderName =
            "Hidden/Alrauna/AmuseTests/TransparentCloneContractMissingBlendOpFA";

        /// <summary>
        /// Writes and imports the clone-contract target stand-in: the
        /// canonical opaque recipe's properties minus
        /// <c>_BlendOpFA</c>, so the shader-level property check fires
        /// before any clone exists.
        /// </summary>
        private static Shader ImportShaderWithoutRecipeProperty()
        {
            if (!AssetDatabase.IsValidFolder(
                    TransparentCloneContractTempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_AlphaCloneContract");
            }

            var path = TransparentCloneContractTempFolder +
                       "/TransparentCloneContractMissingBlendOpFA.shader";
            var shader = TestShaderWriter.WriteTestShader(
                path,
                "Shader \"" +
                TransparentCloneContractMissingShaderName + "\"\n" +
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
                "            float4 vert(float4 vertex : POSITION) : " +
                "SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target\n" +
                "            { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n");
            return shader;
        }

        /// <summary>
        /// Reads back the whole prepared-clone contract on a generated
        /// transparent-source clone over the installed assets: the
        /// GUID-loaded main shader the production wrapper attests as the
        /// target, the eighteen canonical recipe scalars, queue 2000,
        /// <c>RenderType=Opaque</c>, and no non-canonical fact anywhere.
        /// </summary>
        private static void
            AssertPreparedCloneCarriesTheInstalledOpaqueTarget(
                Material clone)
        {
            foreach (var (property, value) in
                         LilToonOpaqueTarget.CanonicalOpaqueProperties)
            {
                Assert.That(
                    clone.GetFloat(property), Is.EqualTo(value),
                    "canonical recipe '" + property + "'");
            }

            Assert.That(
                clone.renderQueue,
                Is.EqualTo(
                    LilToonOpaqueTarget.CanonicalOpaqueRenderQueue),
                "the clone must carry the canonical opaque queue");
            Assert.That(
                clone.GetTag(
                    LilToonOpaqueTarget.RenderTypeTagName, false),
                Is.EqualTo(
                    LilToonOpaqueTarget.CanonicalOpaqueRenderType),
                "the clone must carry the canonical opaque RenderType");
            Assert.That(
                LilToonOpaqueTarget.TryFindNonCanonicalFact(clone, out _),
                Is.False,
                "every canonical fact must read back on the clone");
            Assert.That(
                clone.shader,
                Is.SameAs(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.SupportedShaderGuid,
                    "lilToon main shader")),
                "the clone must carry the installed main shader the " +
                "production wrapper attests as the target");
        }

        /// <summary>
        /// The observed facts of a transparent source material — the state
        /// a plausible conversion could falsify: identity, shader, queue,
        /// RenderType, tint, the theorem and boost scalars, the distance
        /// fade, and the assigned main texture.
        /// </summary>
        private static string TransparentSourceDigest(Material material)
        {
            var culture = CultureInfo.InvariantCulture;
            var parts = new List<string>
            {
                material.name,
                material.shader.name,
                material.renderQueue.ToString(culture),
                material.GetTag("RenderType", false),
                material.mainTexture == null
                    ? "<none>"
                    : material.mainTexture.GetInstanceID().ToString(culture),
                string.Join(
                    ",",
                    material.GetColor("_Color").r.ToString("R", culture),
                    material.GetColor("_Color").g.ToString("R", culture),
                    material.GetColor("_Color").b.ToString("R", culture),
                    material.GetColor("_Color").a.ToString("R", culture)),
                material.GetFloat("_Cutoff").ToString("R", culture),
                material.GetFloat("_AlphaBoostFA").ToString("R", culture),
                material.GetFloat("_SubpassCutoff").ToString("R", culture),
                material.GetVector("_DistanceFade").x.ToString("R", culture),
                material.GetVector("_DistanceFade").y.ToString("R", culture),
                material.GetVector("_DistanceFade").z.ToString("R", culture),
                material.GetVector("_DistanceFade").w.ToString("R", culture),
            };
            return string.Join("|", parts);
        }

        /// <summary>
        /// One transparent conversion arm: a transient single-triangle
        /// renderer fixture over a caller-owned texture plus the barrier
        /// run over it, mirroring <see cref="CutoutArmFixture"/>. The arm
        /// material sits on the installed transparent shader loaded by the
        /// production GUID pin, and the run is the production entry with
        /// no seams.
        /// </summary>
        private sealed class TransparentArmFixture : ArmFixture
        {
            private AnimationClip clip;
            private AnimatorController controller;

            private TransparentArmFixture() { }

            internal Material Material { get; private set; }

            internal SkinnedMeshRenderer Renderer { get; private set; }

            internal static TransparentArmFixture Create(
                Texture mainTex,
                string rootName,
                Action<Material> configure,
                string animatedBinding,
                float? animatedValue)
            {
                var fixture = new TransparentArmFixture
                {
                    Material = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader")),
                };
                fixture.CreateArmRoot(rootName);
                FixtureProofScope.PinAllSizes(fixture.root);
                fixture.Material.SetTexture("_MainTex", mainTex);
                configure?.Invoke(fixture.Material);
                fixture.BuildSingleTriangleMesh();
                fixture.Renderer = fixture.AttachRenderer(fixture.Material);

                if (animatedBinding != null)
                {
                    fixture.clip = NewFloatClip(
                        rootName + " clip", string.Empty,
                        animatedBinding, animatedValue ?? 0f);
                    fixture.controller = AlphaSeparationTestLifecycle.NewController(
                        fixture.root, rootName + " graph", fixture.clip);
                }

                return fixture;
            }

            public override void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (root != null)
                {
                    AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                }

                if (controller != null)
                {
                    DestroyControllerGraph(controller);
                }

                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (Material != null)
                {
                    UnityEngine.Object.DestroyImmediate(Material);
                }

                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Texture importer for the transparent conversion fixtures. The
        /// importers are family-agnostic — schema, format and sampler
        /// vocabulary only — so this reuses the cutout fixture class under
        /// the transparent name and adds the two transparent-only fixtures:
        /// the region-overflow chain and the unsupported-format asset.
        /// </summary>
        private sealed class LilToonTransparentConversionFixtures
            : LilToonCutoutConversionFixtures
        {
            internal Texture2D ImportMostlyOpaqueMipmapWithOneLesserTexel(
                string name)
            {
                const int size = 8;
                var pixels = new Color32[size * size];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                // One texel below full opacity: the chain is neither fully
                // opaque nor fully non-opaque, so classification reaches
                // the support-region budget instead of short-circuiting.
                pixels[0] = new Color32(255, 255, 255, 254);
                return ImportMipmapTexture(
                    name,
                    size,
                    size,
                    pixels,
                    FilterMode.Point,
                    UnityEngine.TextureWrapMode.Repeat);
            }

            // The transparent conversion tests exercise the sampled
            // chain and the refusal paths. Their fully-opaque staging
            // keeps a real alpha channel and must not take the
            // importer-theorem shortcut the cutout fixtures use.
            internal new Texture2D ImportFullyOpaqueMipmap(string name)
            {
                return ImportMipmapTexture(
                    name, 4, 4, FullyOpaquePixels());
            }

        }

        /// <summary>
        /// One transparent conversion arm for the depth-test policy: a
        /// caller-owned texture and mesh shape over one transparent slot,
        /// the policy set through the component's serialized field. The
        /// arm material sits on the installed transparent shader loaded
        /// by the production GUID pin, and the run is the production
        /// entry with no seams.
        /// </summary>
        private sealed class DepthTestPolicyArmFixture : ArmFixture
        {
            internal Material Material { get; private set; }

            internal static DepthTestPolicyArmFixture Create(
                Texture mainTex,
                string rootName,
                Action<Material> configure,
                Action<Mesh> configureMesh,
                bool allowDepthTestChange,
                bool acceptDesktopDifferences = false)
            {
                var fixture = new DepthTestPolicyArmFixture
                {
                    Material = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.TransparentShaderGuid,
                        "lilToon transparent shader")),
                };
                var component = fixture.CreateArmRoot(rootName);
                if (!allowDepthTestChange)
                {
                    var serialized = new SerializedObject(component);
                    serialized.FindProperty("_allowDepthTestChange")
                        .boolValue = false;
                    serialized.ApplyModifiedProperties();
                }

                if (acceptDesktopDifferences)
                {
                    // The arm's local footprint proof resolves only under
                    // the accepted non-anisotropic policy; the caller
                    // states that per arm, and no default grants it.
                    FixtureProofScope.AcceptDesktopAnisotropyDifferences(
                        fixture.root);
                }

                FixtureProofScope.PinAllSizes(fixture.root);
                FixtureAvatarIdentity.AttachVrcDescriptor(fixture.root);
                fixture.Material.SetTexture("_MainTex", mainTex);
                configure?.Invoke(fixture.Material);
                fixture.BuildSingleTriangleMesh(configureMesh);
                fixture.AttachRenderer(fixture.Material);

                return fixture;
            }

            public override void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (Material != null)
                {
                    UnityEngine.Object.DestroyImmediate(Material);
                }

                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }


        private static int LoadedMaterialCount()
        {
            return Resources.FindObjectsOfTypeAll<Material>().Length;
        }
        private static readonly string[] ExpectedLilToonCutoutAlphaScalars =
        {
            "_lilToonVersion",
            "_Invisible",
            "_UDIMDiscardCompile",
            "_UDIMDiscardMode",
            "_ShiftBackfaceUV",
            "_UseParallax",
            "_UseMain2ndTex",
            "_UseMain3rdTex",
            "_AlphaMaskMode",
            "_AlphaMaskScale",
            "_AlphaMaskValue",
            "_UseDither",
            "_IDMask1",
            "_IDMask2",
            "_IDMask3",
            "_IDMask4",
            "_IDMask5",
            "_IDMask6",
            "_IDMask7",
            "_IDMask8",
            "_IDMaskControlsDissolve",
            "_Cutoff",
        };

        private static readonly string[] ExpectedLilToonCanonicalOpaqueScalars =
        {
            "_SrcBlend",
            "_DstBlend",
            "_AlphaToMask",
            "_ZWrite",
            "_ZTest",
            "_OffsetFactor",
            "_OffsetUnits",
            "_ColorMask",
            "_SrcBlendAlpha",
            "_DstBlendAlpha",
            "_BlendOp",
            "_BlendOpAlpha",
            "_SrcBlendFA",
            "_DstBlendFA",
            "_SrcBlendAlphaFA",
            "_DstBlendAlphaFA",
            "_BlendOpFA",
            "_BlendOpAlphaFA",
        };

        private static IReadOnlyList<(
            string Label,
            string Binding,
            float Serialized,
            float Refused,
            bool AlphaRelevant)> CutoutAnimatedPropertyCases(
                Material material)
        {
            var cases = new List<(
                string Label,
                string Binding,
                float Serialized,
                float Refused,
                bool AlphaRelevant)>();

            foreach (var property in ExpectedLilToonCutoutAlphaScalars)
            {
                var serialized = material.GetFloat(property);
                cases.Add((
                    property,
                    "material." + property,
                    serialized,
                    serialized + 1f,
                    true));
            }

            var colorAlpha = material.GetColor("_Color").a;
            cases.Add((
                "_Color.a",
                "material._Color.a",
                colorAlpha,
                colorAlpha + 1f,
                true));

            AddVectorCases(
                cases,
                "_DissolveParams",
                material.GetVector("_DissolveParams"));
            AddVectorCases(
                cases,
                "_MainTex_ScrollRotate",
                material.GetVector("_MainTex_ScrollRotate"));

            var scale = material.GetTextureScale("_MainTex");
            var offset = material.GetTextureOffset("_MainTex");
            AddComponentCase(cases, "_MainTex_ST", "x", scale.x);
            AddComponentCase(cases, "_MainTex_ST", "y", scale.y);
            AddComponentCase(cases, "_MainTex_ST", "z", offset.x);
            AddComponentCase(cases, "_MainTex_ST", "w", offset.y);
            var cutoutMaskScale = material.GetTextureScale("_AlphaMask");
            var cutoutMaskOffset = material.GetTextureOffset("_AlphaMask");
            AddComponentCase(
                cases, "_AlphaMask_ST", "x", cutoutMaskScale.x);
            AddComponentCase(
                cases, "_AlphaMask_ST", "y", cutoutMaskScale.y);
            AddComponentCase(
                cases, "_AlphaMask_ST", "z", cutoutMaskOffset.x);
            AddComponentCase(
                cases, "_AlphaMask_ST", "w", cutoutMaskOffset.y);

            foreach (var property in ExpectedLilToonCanonicalOpaqueScalars)
            {
                var serialized = material.GetFloat(property);
                cases.Add((
                    property,
                    "material." + property,
                    serialized,
                    serialized + 1f,
                    false));
            }

            return cases;
        }

        private static void AddVectorCases(
            ICollection<(
                string Label,
                string Binding,
                float Serialized,
                float Refused,
                bool AlphaRelevant)> cases,
            string property,
            Vector4 value)
        {
            var suffixes = new[] { "x", "y", "z", "w" };
            for (var component = 0; component < suffixes.Length; component++)
            {
                AddComponentCase(
                    cases, property, suffixes[component], value[component]);
            }
        }

        private static void AddComponentCase(
            ICollection<(
                string Label,
                string Binding,
                float Serialized,
                float Refused,
                bool AlphaRelevant)> cases,
            string property,
            string suffix,
            float serialized)
        {
            cases.Add((
                property + "." + suffix,
                "material." + property + "." + suffix,
                serialized,
                serialized + 1f,
                true));
        }


        /// <summary>
        /// The cutout conversion-only recipe animation (controlling
        /// falsifier 3): the runtime-overwrite rule fires against the
        /// cutout family's own canonical recipe before the conversion step
        /// runs, and an animation agreeing with the canonical value admits.
        /// <para>
        /// Falsifies: a cutout routing that skips the overwrite rule (a
        /// clone would be prepared for a recipe provably overwritten at
        /// runtime), an ordering that runs the conversion before the rule
        /// (the refusing arm then carries the conversion refusal instead
        /// of the named overwrite refusal), and an admission that reads
        /// the live _ZWrite instead of the captured serialized value
        /// (which would misjudge every arm).
        /// </para>
        /// </summary>
        [Test]
        public void
            CutoutConversionRecipeAnimationRefusesWhenOverwrittenAndPreparesAtCanonical()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var texture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_zwrite");

                // (a) Serialized away from canonical and animated at that
                // serialized value: admission succeeds, but the recipe
                // AMUSE would write is provably overwritten at runtime.
                // The production route carries the ordering proof through
                // the named refusal member: the overwrite rule fires
                // before the conversion step, so the slot refusal names
                // the overwrite rule and never the conversion refusal a
                // conversion-first ordering would produce.
                using (var arm = CutoutArmFixture.Create(
                           texture,
                           "AMUSE cutout zwrite overwritten",
                           material => material.SetFloat("_ZWrite", 0f),
                           "material._ZWrite",
                           0f))
                {
                    Assert.That(arm.Material.GetFloat("_ZWrite"),
                        Is.EqualTo(0f),
                        "fixture precondition: the serialized _ZWrite " +
                        "default must be 0, so animating it to 0 admits " +
                        "while violating the canonical 1");

                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero);
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: the slot must be a " +
                        "candidate, or the overwrite refusal proves " +
                        "nothing");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .ConversionPropertyOverwrittenAtRuntime),
                        Is.EqualTo(1),
                        "a recipe property animated at a non-canonical " +
                        "serialized value must refuse the slot");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueConversionRefused),
                        Is.Zero,
                        "the overwrite rule must be validated before the " +
                        "conversion step runs, so no conversion refusal " +
                        "may fire for a slot known to violate the recipe " +
                        "before that step");
                    Assert.That(amuse.Separation, Is.Null,
                        "the only candidate slot was refused, so nothing " +
                        "is retained");
                }

                // (b) Animated exactly at the canonical value: the slot
                // prepares and converts.
                using (var arm = CutoutArmFixture.Create(
                           texture,
                           "AMUSE cutout zwrite at canonical",
                           null,
                           "material._ZWrite",
                           1f))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero);
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1));
                    foreach (AlphaSeparationSlotRefusal reason in Enum
                                 .GetValues(
                                     typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "animation at the canonical value must " +
                            "prepare: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(1));
                }

                // (c) Serialized at the canonical value and animated away
                // from it: the singleton admission itself refuses — the
                // animated set and the serialized default disagree — which
                // is the non-singleton arm, not the overwrite rule.
                using (var arm = CutoutArmFixture.Create(
                           texture,
                           "AMUSE cutout zwrite non-singleton",
                           null,
                           "material._ZWrite",
                           0f))
                {
                    var amuse = arm.Run();

                    Assert.That(amuse.Separation, Is.Null);
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .ConversionStateNotAdmitted),
                        Is.EqualTo(1),
                        "an animated value disagreeing with the " +
                        "serialized default refuses at conversion " +
                        "admission, before any overwrite question");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .ConversionPropertyOverwrittenAtRuntime),
                        Is.Zero,
                        "the overwrite rule speaks only about admitted " +
                        "singletons");
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Replaces CutoutSharedSourceReusesOneAvatarWideClone (stage 3,
        /// V11). The same avatar-wide deduplication over one installed
        /// cutout source across two renderers, in both renderer orders,
        /// through the production barrier with no seams: exactly one
        /// clone exists and every prepared slot maps to it by reference.
        /// <para>
        /// Falsifies a per-renderer (or per-slot) conversion cache that
        /// prepares one clone per renderer, and an ordering-dependent
        /// registration that forks the avatar-wide mapping when the
        /// hierarchy order flips.
        /// </para>
        /// </summary>
        [Test]
        public void CutoutSharedSourceReusesOneAvatarWideCloneWithRealLilToon()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();

            // Each variant is a complete build over its own avatar, so the
            // renderer order the barrier sees is the child creation order.
            void RunVariant(string rootName, string firstChild,
                            string secondChild)
            {
                var root = new GameObject(rootName);
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                Material material = null;
                Mesh meshFirst = null;
                Mesh meshSecond = null;
                AmusePlatformFinishState amuse = null;
                try
                {
                    material = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.CutoutShaderGuid,
                        "lilToon cutout shader"));
                    material.SetTexture(
                        "_MainTex",
                        fixtures.ImportFullyOpaqueMipmap(
                            "cutout_dedup_real_" + firstChild));
                    AddNamedChildRenderer(
                        root, firstChild, material, out meshFirst);
                    AddNamedChildRenderer(
                        root, secondChild, material, out meshSecond);
                    FillInBoundsUvs(meshFirst);
                    FillInBoundsUvs(meshSecond);

                    amuse = RunProductionBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(amuse.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        "fixture precondition: both renderers must be " +
                        "analyzable");
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(2),
                        "fixture precondition: both slots must prove " +
                        "their triangle opaque, or the deduplication " +
                        "proves nothing");
                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(amuse.Separation.Renderers,
                        Has.Count.EqualTo(2),
                        "fixture precondition: both renderers must be " +
                        "retained, or the shared mapping proves nothing");

                    Assert.That(amuse.Separation.CreatedClones,
                        Has.Count.EqualTo(1),
                        "two renderers proven against one cutout source " +
                        "material must share one avatar-wide clone");
                    var clone = amuse.Separation.CreatedClones[0];
                    Assert.That(
                        amuse.Separation.OpaqueBySource[material],
                        Is.SameAs(clone),
                        "the avatar-wide mapping must hold the shared " +
                        "clone");
                    foreach (var prepared in amuse.Separation.Renderers)
                    {
                        Assert.That(
                            prepared.CandidateSlots.Single()
                                .OpaqueOfAdmitted[material],
                            Is.SameAs(clone),
                            "every renderer's slot mapping must reference " +
                            "the shared clone, never a local duplicate");
                    }
                }
                finally
                {
                    AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                    if (meshFirst != null)
                    {
                        UnityEngine.Object.DestroyImmediate(meshFirst);
                    }
                    if (meshSecond != null)
                    {
                        UnityEngine.Object.DestroyImmediate(meshSecond);
                    }
                    UnityEngine.Object.DestroyImmediate(root);
                    if (material != null)
                    {
                        UnityEngine.Object.DestroyImmediate(material);
                    }
                }
            }

            try
            {
                fixtures.BaseSetUp();
                RunVariant(
                    "AMUSE cutout dedup real forward", "first", "second");
                RunVariant(
                    "AMUSE cutout dedup real reversed", "second", "first");
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A refused sibling renderer — a schema-complete cutout whose
        /// effective depth-write state is unsupported — must not corrupt the
        /// convertible renderer's preparation: its refusal is slot-scoped,
        /// its source never enters the avatar-wide mapping, and the
        /// convertible renderer still prepares and converts.
        /// <para>
        /// Falsifies: a dedup that registers an entry for the refused
        /// source, a refusal that poisons the whole avatar, and a cutout with
        /// unsupported effective render state that silently converts anyway.
        /// </para>
        /// </summary>
        [Test]
        public void
            CutoutRefusedSiblingLeavesTheConvertibleRendererUncorrupted()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            var root = new GameObject("AMUSE cutout refused sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material convertible = null;
            Material bareCutout = null;
            Mesh convertibleMesh = null;
            Mesh bareMesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                fixtures.BaseSetUp();
                var texture =
                    fixtures.ImportFullyOpaqueMipmap("cutout_refusal");

                convertible = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                convertible.SetTexture("_MainTex", texture);
                AddNamedChildRenderer(
                    root, "convertible", convertible, out convertibleMesh);
                FillInBoundsUvs(convertibleMesh);

                bareCutout = new Material(LoadInstalledLilToonShader(
                    LilToonSourceAttestation.CutoutShaderGuid,
                    "lilToon cutout shader"));
                bareCutout.SetTexture("_MainTex", texture);
                bareCutout.SetFloat("_ZWrite", 0f);
                AddNamedChildRenderer(
                    root, "bare", bareCutout, out bareMesh);
                FillInBoundsUvs(bareMesh);

                amuse = RunProductionBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "fixture precondition: both renderers must analyze — " +
                    "the unsupported depth-write state is refused by " +
                    "conversion, not by alpha analysis");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "fixture precondition: both slots must produce " +
                    "opaque candidates, so the refusal is " +
                    "conversion-owned");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.EqualTo(1),
                    "exactly the unsupported cutout slot may refuse");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .OpaqueConversionRefused)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "no other reason may be recorded: " + reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null,
                    "the convertible renderer must still prepare");
                Assert.That(amuse.Separation.Renderers,
                    Has.Count.EqualTo(1));
                Assert.That(
                    amuse.Separation.Renderers[0].RendererPath,
                    Is.EqualTo("convertible"),
                    "only the convertible renderer may be retained");
                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(1));
                Assert.That(
                    amuse.Separation.TryGetOpaque(
                        convertible, out var opaque),
                    Is.True,
                    "the convertible source must carry its mapping");
                Assert.That(opaque, Is.Not.Null);
                Assert.That(
                    amuse.Separation.TryGetOpaque(bareCutout, out _),
                    Is.False,
                    "a refused slot's source must never enter the " +
                    "avatar-wide mapping");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (convertibleMesh != null)
                    UnityEngine.Object.DestroyImmediate(convertibleMesh);
                if (bareMesh != null)
                    UnityEngine.Object.DestroyImmediate(bareMesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (convertible != null)
                    UnityEngine.Object.DestroyImmediate(convertible);
                if (bareCutout != null)
                    UnityEngine.Object.DestroyImmediate(bareCutout);

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Sibling slots of two conversion families convert independently:
        /// the Poiyomi slot and the cutout slot each prepare, each map
        /// through their own conversion, and the clone registration order
        /// names them deterministically.
        /// <para>
        /// Falsifies: a single-family conversion branch that refuses or
        /// drops the sibling slot, clones that collide across families (one
        /// clone reused for both sources), and clone-order corruption in
        /// the " (AMUSE Opaque n)" numbering.
        /// </para>
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): stage 4 scope
        // coupling. The Poiyomi sibling runs on the verified Poiyomi seam.
        // A real Poiyomi material and the verified fixture seams cannot
        // mix, so this row moves with the stage 4 Poiyomi cutover, not
        // with stage 3.
        [Test]
        public void
            CutoutSlotPreparesBesideAPoiyomiSlotWithIndependentClones()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE cutout poiyomi siblings");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material cutout = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                cutout = LilToonFixtureTestBase.CreateCutoutConversionMaterial();
                cutout.SetTexture(
                    "_MainTex", fixtures.ImportFullyOpaqueMipmap(
                        "cutout_sibling"));
                AddTwoTriangleRenderer(root, poiyomi, cutout, out mesh);
                FillInBoundsUvs(mesh);

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "fixture precondition: both slots must prove their " +
                    "triangle opaque");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "both supported slots must map: " + reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null);
                var candidates =
                    amuse.Separation.Renderers[0].CandidateSlots;
                Assert.That(candidates, Has.Count.EqualTo(2),
                    "both sibling slots must survive on the renderer");
                var poiyomiSlot = candidates.Single(
                    candidate =>
                        candidate.Plan.SourceMaterialBindingIndex == 0);
                var cutoutSlot = candidates.Single(
                    candidate =>
                        candidate.Plan.SourceMaterialBindingIndex == 1);

                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(2),
                    "each family converts its own source into its own " +
                    "clone");
                var poiyomiClone = amuse.Separation.CreatedClones[0];
                var cutoutClone = amuse.Separation.CreatedClones[1];
                Assert.That(poiyomiClone, Is.Not.SameAs(cutoutClone));
                Assert.That(
                    poiyomiSlot.OpaqueOfAdmitted[poiyomi],
                    Is.SameAs(poiyomiClone),
                    "the Poiyomi slot maps through its own conversion");
                Assert.That(
                    cutoutSlot.OpaqueOfAdmitted[cutout],
                    Is.SameAs(cutoutClone),
                    "the cutout slot maps through its own conversion");
                Assert.That(poiyomiClone.name,
                    Is.EqualTo(poiyomi.name + " (AMUSE Opaque 0)"),
                    "clone naming follows the barrier's slot order");
                Assert.That(cutoutClone.name,
                    Is.EqualTo(cutout.name + " (AMUSE Opaque 1)"));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null)
                    UnityEngine.Object.DestroyImmediate(poiyomi);
                if (cutout != null)
                    UnityEngine.Object.DestroyImmediate(cutout);

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A mixed supported admitted set — a material-swap clip
        /// alternating the Poiyomi stand-in with the convertible cutout —
        /// maps completely, each admitted value through its own family's
        /// conversion (spec §10).
        /// <para>
        /// Falsifies a mapping that resolves one family's admitted value
        /// through the other family's conversion, or one that refuses the
        /// mixed set now that both families convert.
        /// </para>
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): stage 4 scope
        // coupling. The Poiyomi value runs on the verified Poiyomi seam.
        // A real Poiyomi material and the verified fixture seams cannot
        // mix, so this row moves with the stage 4 Poiyomi cutover, not
        // with stage 3.
        [Test]
        public void
            MixedPoiyomiAndCutoutAdmittedSetMapsThroughEachOwnConversion()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mixed poiyomi cutout slot");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material poiyomi = null;
            Material cutout = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                poiyomi = PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial();
                cutout = LilToonFixtureTestBase.CreateCutoutConversionMaterial();
                cutout.SetTexture(
                    "_MainTex", fixtures.ImportFullyOpaqueMipmap(
                        "cutout_mixed"));
                AddSingleTriangleRenderer(root, cutout, out mesh);
                FillInBoundsUvs(mesh);

                clip = AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE mixed poiyomi cutout swap", string.Empty, 0,
                    (0f, poiyomi), (1f, cutout));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE mixed poiyomi cutout graph", clip);

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the mixed slot must resolve " +
                    "and produce an opaque candidate");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "a fully supported mixed admitted set must map: " +
                        reason);
                }

                Assert.That(amuse.Separation, Is.Not.Null);
                var mapping = amuse.Separation.Renderers[0]
                    .CandidateSlots.Single().OpaqueOfAdmitted;
                Assert.That(mapping, Has.Count.EqualTo(2),
                    "both admitted values must map");
                Assert.That(mapping.ContainsKey(poiyomi), Is.True);
                Assert.That(mapping.ContainsKey(cutout), Is.True);
                Assert.That(mapping[poiyomi], Is.Not.SameAs(poiyomi),
                    "the Poiyomi value converts through its own family");
                Assert.That(mapping[cutout], Is.Not.SameAs(cutout),
                    "the cutout value converts through its own family");
                Assert.That(mapping[poiyomi], Is.Not.SameAs(mapping[cutout]),
                    "the two conversions must not share one clone");
                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(2));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (poiyomi != null)
                    UnityEngine.Object.DestroyImmediate(poiyomi);
                if (cutout != null)
                    UnityEngine.Object.DestroyImmediate(cutout);
                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (controller != null)
                    DestroyControllerGraph(controller);

                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// A non-allowlisted lilToon identity (a stand-in cutout-outline
        /// shader) is unselectable at family selection. Under per-slot
        /// closure it poisons exactly its own slot, which stays unproven,
        /// while the same renderer's supported slot still proves and
        /// prepares, and a later sibling renderer holding only supported
        /// materials prepares with its mapping uncorrupted. This supersedes
        /// the renderer-wide closure scope; the mapping-isolation and
        /// loop-continuation invariants of the original design remain.
        /// <para>
        /// Falsifies: a family selection that attests any lilToon-named
        /// shader, a closure that lets the unsupported identity enter the
        /// avatar-wide mapping, and a renderer loop that stops at the
        /// partially refused renderer so the later supported sibling never
        /// prepares.
        /// </para>
        /// </summary>
        // Kept stand-in reason (stage 3 part D, 2026-11-10): an input no
        // vendor produces. The row needs a shader that mimics the vendor
        // name and fails attestation. No vendor ships such a shader.
        [Test]
        public void
            UnsupportedLilToonFamilyRefusesOnlyItsOwnSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unsupported family closure");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material cutout = null;
            Material outline = null;
            Mesh blockedMesh = null;
            Mesh supportedMesh = null;
            AmusePlatformFinishState amuse = null;
            var fixtures = new LilToonCutoutConversionFixtures();

            try
            {
                fixtures.BaseSetUp();
                var texture =
                    fixtures.ImportFullyOpaqueMipmap("cutout_closure");
                var shader = ImportUnsupportedFamilyShader();
                outline = new Material(shader);

                cutout = LilToonFixtureTestBase.CreateCutoutConversionMaterial();
                cutout.SetTexture("_MainTex", texture);

                // The refused renderer comes first: the renderer loop must
                // continue past it. It holds one supported slot and one
                // unsupported slot, so closure spans the whole admitted set.
                var blockedChild = new GameObject("blocked");
                blockedChild.transform.SetParent(root.transform, false);
                blockedMesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                        new Vector3(2f, 0f, 0f),
                        new Vector3(3f, 0f, 0f),
                        new Vector3(2f, 1f, 0f),
                    },
                    subMeshCount = 2,
                };
                blockedMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                blockedMesh.SetTriangles(new[] { 3, 4, 5 }, 1);
                FillInBoundsUvs(blockedMesh);
                var blockedRenderer =
                    blockedChild.AddComponent<SkinnedMeshRenderer>();
                blockedRenderer.sharedMesh = blockedMesh;
                blockedRenderer.sharedMaterials =
                    new[] { cutout, outline };

                // Fixture precondition: family selection itself cannot
                // attest the unsupported identity.
                Assert.That(
                    VerifiedLilToonTestSeams.SelectVerifiedFixtureRequest(
                        outline,
                        out _,
                        out _,
                        out _),
                    Is.False,
                    "fixture precondition: the outline identity must be " +
                    "unselectable at family selection");

                var supported = AddNamedChildRenderer(
                    root, "supported", cutout, out supportedMesh);
                FillInBoundsUvs(supportedMesh);

                amuse = RunBarrier(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.EqualTo(0),
                    "an unselectable slot material must not fail the " +
                    "renderer's whole material dependency closure");
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "the partially poisoned renderer must not refuse");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(2),
                    "the partially poisoned renderer and the supported " +
                    "sibling must both analyze");
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "the supported slot beside the unselectable one must " +
                    "prove its triangle too");
                Assert.That(amuse.Separation, Is.Not.Null);
                Assert.That(amuse.Separation.Renderers,
                    Has.Count.EqualTo(2),
                    "both renderers keep a convertible slot and must " +
                    "prepare");
                Assert.That(
                    amuse.Separation.Renderers.Select(
                            entry => entry.Target.Renderer),
                    Does.Contain(supported),
                    "the supported sibling must be retained");
                Assert.That(amuse.Separation.CreatedClones,
                    Has.Count.EqualTo(1));
                Assert.That(
                    amuse.Separation.TryGetOpaque(cutout, out var opaque),
                    Is.True,
                    "the supported sibling's mapping must be prepared and " +
                    "uncorrupted by the refused renderer");
                Assert.That(opaque, Is.Not.Null);
                Assert.That(
                    amuse.Separation.TryGetOpaque(outline, out _),
                    Is.False,
                    "the unsupported identity must never enter the " +
                    "avatar-wide mapping");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        amuse.SlotRefusalCount(reason), Is.Zero,
                        "the unselectable slot stays unproven without a " +
                        "slot refusal: " + reason);
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (blockedMesh != null)
                    UnityEngine.Object.DestroyImmediate(blockedMesh);
                if (supportedMesh != null)
                    UnityEngine.Object.DestroyImmediate(supportedMesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (cutout != null)
                    UnityEngine.Object.DestroyImmediate(cutout);
                if (outline != null)
                    UnityEngine.Object.DestroyImmediate(outline);
                AssetDatabase.DeleteAsset(UnsupportedFamilyTempFolder);

                fixtures.BaseTearDown();
            }
        }

        // --- Mixed-family fixture seams --------------------------------------

        /// <summary>
        /// Family selection for the mixed-family fixtures: the lilToon fixture
        /// shader selects the lilToon family and its own alpha request;
        /// everything else falls back to the verified Poiyomi seam, which is
        /// what production's stand-in fixtures encode. A lilToon fixture
        /// material renamed away from the fixture shader would fail visibly
        /// here as a Poiyomi schema mismatch, never silently.
        /// </summary>
        private static bool SelectMixedFamilyRequest(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            if (material != null && material.shader != null &&
                string.Equals(
                    material.shader.name,
                    LilToonFixtureTestBase.FixtureShaderName,
                    StringComparison.Ordinal))
            {
                family = CapturedAlphaMaterialFamily.LilToon;
                alphaRelevance = LilToonMaterialSemantics.AlphaEvidenceRequest;
                captureSchema = LilToonMaterialSemantics.AlphaEvidenceRequest;
                return true;
            }

            return VerifiedPoiyomiTestSeams.SelectVerifiedFixtureRequest(
                material, out family, out alphaRelevance, out captureSchema);
        }

        private static CapturedAlphaSemantics ResolveMixedFamilySemantics(
            CapturedAlphaMaterial captured)
        {
            switch (captured.Family)
            {
                case CapturedAlphaMaterialFamily.LilToon:
                    return new CapturedAlphaSemantics(
                        new MaterialSemantics(
                            LilToonMaterialSemantics.InterpretVerifiedAlpha(
                                captured.Evidence, out _)),
                        null);
                default:
                    return VerifiedPoiyomiTestSeams.VerifiedAlphaOnly(captured);
            }
        }

        /// <summary>
        /// Imports the fully-opaque mipmap texture the cutout conversion
        /// fixture assigns to <c>_MainTex</c>. The base's SetUp/TearDown are
        /// driven manually: NUnit never instantiates this helper.
        /// </summary>
        private class LilToonCutoutConversionFixtures
            : LilToonFixtureTestBase
        {
            /// <summary>
            /// The shared stand-in folder, exposed for outer fixture
            /// methods that mint assets through the fixture base's static
            /// helpers; the base's own setup and teardown manage it.
            /// </summary>
            internal const string FixtureTempFolder = TempFolder;

            internal Texture2D ImportFullyOpaqueMipmap(string name)
            {
                // Stages without a source alpha channel and imports with
                // alphaSource None, so the importer theorem proves sampled
                // alpha exactly one without reading texels. This is the
                // evidence the cutout conversion admission demands.
                return ImportMipmapTexture(
                    name, 4, 4, FullyOpaquePixels(), sourceHasAlpha: false);
            }

            /// <summary>
            /// The base's mipmap import plus one knob: the source alpha
            /// shape. The default true stages the identical RGBA32 source
            /// the base stages. False stages an RGB24 source and sets
            /// alphaSource None, the theorem-admitting form. Declaring it
            /// here routes this class and its subclasses through this
            /// overload; the default keeps their staging identical to the
            /// base's.
            /// </summary>
            protected Texture2D ImportMipmapTexture(
                string name,
                int width,
                int height,
                Color32[] baseLevelBottomToTop,
                FilterMode filterMode = FilterMode.Bilinear,
                UnityEngine.TextureWrapMode wrapMode =
                    UnityEngine.TextureWrapMode.Repeat,
                Action<TextureImporter> configure = null,
                bool sourceHasAlpha = true)
            {
                return TestTextureImport.WritePng(
                    TempFolder + "/" + name + ".png",
                    width,
                    height,
                    baseLevelBottomToTop,
                    importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.filterMode = filterMode;
                        importer.wrapMode = wrapMode;
                        importer.streamingMipmaps = false;
                        // Uncompressed keeps the imported GPU format inside
                        // the alpha-evidence format allowlist; platform
                        // compression would collapse the source and the
                        // capture would refuse it.
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                        // The importer theorem needs both facts: the source
                        // file carries no alpha chunk, and the alpha source
                        // is none.
                        if (!sourceHasAlpha)
                        {
                            importer.alphaSource =
                                TextureImporterAlphaSource.None;
                        }
                        configure?.Invoke(importer);
                    },
                    alpha: sourceHasAlpha);
            }

            /// <summary>
            /// An import whose source file has no alpha channel and whose
            /// alpha source is none: the runtime samples alpha exactly one
            /// at every texel, which the importer theorem proves without a
            /// texel.
            /// </summary>
            internal Texture2D ImportNoAlphaSourceTexture(string name)
            {
                return ImportTexture(
                    name,
                    importer =>
                    {
                        importer.alphaSource =
                            TextureImporterAlphaSource.None;
                        importer.mipmapEnabled = false;
                    },
                    sourceHasAlpha: false);
            }

            /// <summary>
            /// A mip-mapped RGBA32 texture asset whose every level is white
            /// with the alpha the caller picks per level, so a fade can sit
            /// at an exact mip index. The importer cannot author this: a
            /// generated chain derives every level from mip 0. The chain is
            /// written directly through SetPixels32 and stored by
            /// CreateAsset, so the GPU per-level capture route reads exactly
            /// the authored levels.
            /// </summary>
            internal Texture2D ImportExplicitMipmapTexture(
                string name,
                int size,
                Func<int, byte> alphaByMip)
            {
                var mipCount = 1;
                for (var halved = size; halved > 1; halved >>= 1)
                {
                    mipCount++;
                }

                var texture = new Texture2D(
                    size, size, TextureFormat.RGBA32, mipCount, false);
                for (var mip = 0; mip < mipCount; mip++)
                {
                    var width = Math.Max(1, size >> mip);
                    var alpha = alphaByMip(mip);
                    var pixels = new Color32[width * width];
                    for (var index = 0; index < pixels.Length; index++)
                    {
                        pixels[index] = new Color32(255, 255, 255, alpha);
                    }

                    texture.SetPixels32(pixels, mip);
                }

                texture.Apply(false, false);
                var path = TempFolder + "/" + name + ".asset";
                AssetDatabase.CreateAsset(texture, path);
                var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(
                    loaded, Is.Not.Null,
                    $"Explicit mipmap texture '{path}' must load.");
                Assert.That(
                    loaded.mipmapCount, Is.EqualTo(mipCount),
                    "fixture precondition: every authored level must " +
                    "survive the asset round trip");
                return loaded;
            }

            internal Texture2D ImportMirrorWrapMipmap(string name)
            {
                return ImportMipmapTexture(
                    name,
                    4,
                    4,
                    FullyOpaquePixels(),
                    configure: importer =>
                    {
                        importer.wrapMode =
                            UnityEngine.TextureWrapMode.Mirror;
                    });
            }

            internal Texture2D ImportMismatchedWrapMipmap(string name)
            {
                return ImportMipmapTexture(
                    name,
                    4,
                    4,
                    FullyOpaquePixels(),
                    configure: importer =>
                    {
                        importer.wrapModeU =
                            UnityEngine.TextureWrapMode.Repeat;
                        importer.wrapModeV =
                            UnityEngine.TextureWrapMode.Clamp;
                    });
            }

            internal Texture2D ImportUnsupportedFormatTexture(string name)
            {
                // Directly allocatable in a format outside the alpha
                // evidence's closed allowlist, producing no console error:
                // the producer refuses it at the format gate, before any
                // GPU work.
                var texture = new Texture2D(
                    8, 8, TextureFormat.ARGB4444, false);
                var path = TempFolder + "/" + name + ".asset";
                AssetDatabase.CreateAsset(texture, path);
                var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(
                    loaded, Is.Not.Null,
                    $"Imported texture '{path}' must load.");
                Assert.That(
                    loaded.format, Is.EqualTo(TextureFormat.ARGB4444),
                    "fixture precondition: the format must be outside " +
                    "the alpha evidence allowlist");
                return loaded;
            }

            internal Texture2D ImportStreamingMipmap(string name)
            {
                const int size = 64;
                var pixels = new Color32[size * size];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                var texture = ImportMipmapTexture(
                    name,
                    size,
                    size,
                    pixels,
                    configure: importer =>
                        importer.streamingMipmaps = true,
                    sourceHasAlpha: false);
                Assert.That(texture.streamingMipmaps, Is.True,
                    "fixture precondition: the imported texture must " +
                    "retain streaming residency");
                return texture;
            }

            /// <summary>
            /// A 4x4 mip chain whose every texel of every level carries
            /// the given alpha, authored directly through SetPixels32 and
            /// stored by CreateAsset exactly like the stray-texel
            /// fixture, so the authored levels survive and the asset
            /// carries a project identity.
            /// </summary>
            internal Texture2D ImportUniformAlphaTexture(
                string name, byte alpha)
            {
                var texture = new Texture2D(
                    4, 4, TextureFormat.RGBA32, 3, false);
                for (var mip = 0; mip < 3; mip++)
                {
                    var width = Math.Max(1, 4 >> mip);
                    var level = new Color32[width * width];
                    for (var index = 0; index < level.Length; index++)
                    {
                        level[index] = new Color32(255, 255, 255, alpha);
                    }

                    texture.SetPixels32(level, mip);
                }

                texture.Apply(false, false);
                var path = TempFolder + "/" + name + ".asset";
                AssetDatabase.CreateAsset(texture, path);
                var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(
                    loaded, Is.Not.Null,
                    $"Uniform alpha texture '{path}' must load.");
                return loaded;
            }

            // Protected so the transparent conversion fixtures' hiding
            // override of ImportFullyOpaqueMipmap can reuse the staging
            // pixels.
            protected static Color32[] FullyOpaquePixels()
            {
                var pixels = new Color32[4 * 4];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                return pixels;
            }

            /// <summary>
            /// A 4x4 mip chain authored per texel: every texel is alpha 255
            /// except one stray texel at alpha 3, texel (0, 0) of mip 0,
            /// and every coarser level is uniform 255. The levels are
            /// written directly through SetPixels32 and stored by
            /// CreateAsset, exactly like the explicit mipmap fixture: the
            /// stored asset carries a project identity, so the capture's
            /// source-identity gate admits it, and the GPU per-level route
            /// reads exactly the authored levels.
            /// </summary>
            internal Texture2D ImportStrayTexelTexture(string name)
            {
                var texture = new Texture2D(
                    4, 4, TextureFormat.RGBA32, 3, false);
                var pixels = new Color32[4 * 4];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                // Texel (0, 0) sits inside the arm triangle's bilinear
                // footprint, so the proof must consult it.
                pixels[0] = new Color32(255, 255, 255, 3);
                texture.SetPixels32(pixels, 0);
                for (var mip = 1; mip < 3; mip++)
                {
                    var width = Math.Max(1, 4 >> mip);
                    var level = new Color32[width * width];
                    for (var index = 0; index < level.Length; index++)
                    {
                        level[index] = new Color32(255, 255, 255, 255);
                    }

                    texture.SetPixels32(level, mip);
                }

                texture.Apply(false, false);
                var path = TempFolder + "/" + name + ".asset";
                AssetDatabase.CreateAsset(texture, path);
                var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(
                    loaded, Is.Not.Null,
                    $"Stray texel texture '{path}' must load.");
                return loaded;
            }
        }

        /// <summary>
        /// Imports a fully-opaque mipmap texture for the Poiyomi non-identity
        /// ST scenario, mirroring
        /// <see cref="LilToonCutoutConversionFixtures.ImportFullyOpaqueMipmap"/>
        /// in shape (mipmap-enabled, uncompressed RGBA32, a separate temp
        /// folder via <see cref="PoiyomiFixtureTestBase"/>) but not exactly:
        /// <see cref="ImportMipmapTexture"/> additionally sets
        /// <c>isReadable = true</c>, which the lilToon helper does not, so
        /// <c>PoiyomiNonIdentityStPreparationLeavesSourceAssetsUnchanged</c>
        /// can read the imported texture's pixels back directly via
        /// <c>GetPixels32</c> for its structural audit. This changes no
        /// production branch: <c>UnityAlphaFieldEvidence</c> captures alpha
        /// evidence exclusively via <c>Graphics.Blit</c> +
        /// <c>AsyncGPUReadback</c> (`:268,275`) and never reads
        /// <c>isReadable</c>. The base's SetUp/TearDown are driven manually:
        /// NUnit never instantiates this helper.
        /// </summary>
        private sealed class PoiyomiTextureBackedFixtures
            : PoiyomiFixtureTestBase
        {
            internal Texture2D ImportFullyOpaqueMipmap(string name)
            {
                return ImportMipmapTexture(name, 4, 4, FullyOpaquePixels());
            }

            /// <summary>
            /// Imports a real, single-level (<c>mipmapEnabled = false</c>),
            /// uncompressed RGBA32 texture whose alpha content is supplied
            /// verbatim (bottom-to-top, matching
            /// <see cref="AlphaTextureData"/>'s convention) — unlike
            /// <see cref="ImportFullyOpaqueMipmap"/>, this can carry a
            /// position-dependent alpha contrast end to end, because with no
            /// generated mip chain there is no coarser level for a
            /// partial-opacity region to box-filter into. Point/Clamp
            /// sampling, matching the classifier control's sampling settings
            /// so both proofs describe the same sampled domain.
            /// </summary>
            internal Texture2D ImportSingleLevelAlphaField(
                string name, int width, int height, byte[] alphaBottomToTop)
            {
                if (alphaBottomToTop.Length != width * height)
                {
                    throw new ArgumentException(
                        "Alpha grid length must equal width times height.",
                        nameof(alphaBottomToTop));
                }

                var path = TempFolder + "/" + name + ".png";
                var pixels = new Color32[alphaBottomToTop.Length];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(
                        255, 255, 255, alphaBottomToTop[index]);
                }
                return TestTextureImport.WritePng(
                    path, width, height, pixels, importer =>
                    {
                        importer.mipmapEnabled = false;
                        importer.filterMode = FilterMode.Point;
                        importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                    });
            }

            /// <summary>
            /// Writes an explicit RGBA32 pixel grid as mip 0 and imports it
            /// as a mipmap-enabled asset; the lower levels are the
            /// importer's own downsample of the supplied base level. Mirrors
            /// <see cref="LilToonFixtureTestBase.ImportMipmapTexture"/>.
            /// </summary>
            private Texture2D ImportMipmapTexture(
                string name,
                int width,
                int height,
                Color32[] baseLevelBottomToTop)
            {
                var path = TempFolder + "/" + name + ".png";
                return TestTextureImport.WritePng(
                    path, width, height, baseLevelBottomToTop, importer =>
                    {
                        importer.mipmapEnabled = true;
                        // Readable so the source-preservation audit
                        // (PoiyomiNonIdentityStPreparationLeavesSourceAssetsUnchanged)
                        // can read pixels back directly via GetPixels32; production's
                        // own host provider does not require this.
                        importer.isReadable = true;
                        importer.filterMode = FilterMode.Bilinear;
                        importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                        importer.streamingMipmaps = false;
                        // Uncompressed keeps the imported GPU format RGBA32: the
                        // alpha-evidence format allowlist admits RGBA32 exactly,
                        // while platform compression would collapse an all-opaque
                        // source to DXT1, which has no alpha channel to prove and
                        // refuses.
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                    });
            }

            /// <summary>
            /// Imports a real, mipmap-enabled asset texture whose storage
            /// format is outside the capture route's closed allowlist, so the
            /// capture refuses it while every other fixture texture captures.
            /// The Standalone platform override reaches RGBAHalf exactly as
            /// the alpha-field suite's format-refusal fixtures do.
            /// </summary>
            internal Texture2D ImportRefusedFormatMipmap(string name)
            {
                var path = TempFolder + "/" + name + ".png";
                return TestTextureImport.WritePng(
                    path, 4, 4, FullyOpaquePixels(), importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                        var settings = importer.GetPlatformTextureSettings(
                            "Standalone");
                        settings.overridden = true;
                        settings.format = TextureImporterFormat.RGBAHalf;
                        importer.SetPlatformTextureSettings(settings);
                    });
            }

            private static Color32[] FullyOpaquePixels()
            {
                var pixels = new Color32[4 * 4];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                return pixels;
            }
        }
        /// <summary>
        /// One cutout conversion arm: a transient single-triangle renderer
        /// fixture over a caller-owned texture plus the barrier run over it,
        /// with everything the arm created destroyed on disposal. The arm
        /// material sits on the installed cutout shader loaded by the
        /// production GUID pin, and the run is the production entry with
        /// no seams. An arm that animates a material binding carries one
        /// constant float clip. An arm that varies the serialized state
        /// configures the material before the build.
        /// </summary>
        private sealed class CutoutArmFixture : IDisposable
        {
            private GameObject root;
            private Mesh mesh;
            private AnimationClip clip;
            private AnimatorController controller;
            private AmusePlatformFinishState amuse;

            private CutoutArmFixture() { }

            internal Material Material { get; private set; }

            internal static CutoutArmFixture Create(
                Texture mainTex,
                string rootName,
                Action<Material> configure,
                string animatedBinding,
                float? animatedValue)
            {
                var fixture = new CutoutArmFixture
                {
                    root = new GameObject(rootName),
                    Material = new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.CutoutShaderGuid,
                        "lilToon cutout shader")),
                };
                fixture.root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(fixture.root);
                fixture.Material.SetTexture("_MainTex", mainTex);
                configure?.Invoke(fixture.Material);

                fixture.mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                fixture.mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                FillInBoundsUvs(fixture.mesh);

                var renderer = fixture.root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = fixture.mesh;
                renderer.sharedMaterials = new[] { fixture.Material };

                if (animatedBinding != null)
                {
                    fixture.clip = NewFloatClip(
                        rootName + " clip", string.Empty,
                        animatedBinding, animatedValue ?? 0f);
                    fixture.controller = AlphaSeparationTestLifecycle.NewController(
                        fixture.root, rootName + " graph", fixture.clip);
                }

                return fixture;
            }

            internal AmusePlatformFinishState Run()
            {
                amuse = RunProductionBarrier(root);
                return amuse;
            }

            public void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (root != null)
                {
                    AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                }

                if (controller != null)
                {
                    DestroyControllerGraph(controller);
                }

                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (Material != null)
                {
                    UnityEngine.Object.DestroyImmediate(Material);
                }

                if (clip != null) UnityEngine.Object.DestroyImmediate(clip);
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Gives every vertex one in-bounds UV0 domain, so a texture-backed
        /// cutout proof has the domain it needs. Any in-bounds domain works
        /// over a fully-opaque chain.
        /// </summary>
        private static void FillInBoundsUvs(Mesh mesh)
        {
            var uvs = new Vector2[mesh.vertexCount];
            for (var index = 0; index < uvs.Length; index++)
            {
                uvs[index] = new Vector2(0.25f, 0.25f);
            }

            mesh.uv = uvs;
        }

        // --- Unsupported-family fixture ---------------------------------------

        /// <summary>
        /// A stand-in shader carrying a near-miss lilToon identity: one
        /// character off the S8-admitted cutout-outline name, so it must
        /// stay Unsupported while proving selection matches exactly. Written
        /// and imported under one test-owned folder; the caller deletes the
        /// folder in its finally.
        /// </summary>
        private const string UnsupportedFamilyTempFolder =
            "Assets/AmuseTests_AlphaUnsupportedFamily";

        private const string UnsupportedFamilyShaderName =
            "Hidden/lilToonCutoutOutlineFake";

        /// <summary>
        /// Writes, imports, and returns the unsupported-family temp shader
        /// without authoring a .meta (Unity generates it on import).
        /// </summary>
        private static Shader ImportUnsupportedFamilyShader()
        {
            if (!AssetDatabase.IsValidFolder(UnsupportedFamilyTempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_AlphaUnsupportedFamily");
            }

            var path = UnsupportedFamilyTempFolder +
                       "/LilToonCutoutOutline.shader";
            var shader = TestShaderWriter.WriteTestShader(
                path,
                "Shader \"" + UnsupportedFamilyShaderName + "\"\n" +
                "{\n" +
                "    SubShader\n" +
                "    {\n" +
                "        Pass\n" +
                "        {\n" +
                "            CGPROGRAM\n" +
                "            #pragma vertex vert\n" +
                "            #pragma fragment frag\n" +
                "            #include \"UnityCG.cginc\"\n" +
                "            float4 vert(float4 vertex : POSITION) : " +
                "SV_POSITION\n" +
                "            { return UnityObjectToClipPos(vertex); }\n" +
                "            fixed4 frag() : SV_Target\n" +
                "            { return fixed4(1, 1, 1, 1); }\n" +
                "            ENDCG\n" +
                "        }\n" +
                "    }\n" +
                "}\n");
            return shader;
        }

        // --- Preserve gate: slot fold in preparation -------------------------

        /// <summary>
        /// Stores the preserve coverage percent on this root's own optimizer
        /// through its serialized field, exactly as the apply-side coverage
        /// suite writes <c>_minimumOpaqueCoveragePercent</c>.
        /// </summary>
        private static void SetPreserveCoverage(
            GameObject root,
            int percent)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_minimumOpaqueCoverageToPreservePercent")
                .intValue = percent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Stores the convert coverage percent on this root's own optimizer
        /// through its serialized field, exactly as the apply-side coverage
        /// suite writes it. The fixtures that keep a surviving split pin
        /// the preserve gate alone, so they park the convert gate at the
        /// inert 0 instead of the component's stored default 25.
        /// </summary>
        private static void SetConvertCoverage(
            GameObject root,
            int percent)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = percent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Stores the cutout arm's convert coverage percent on this root's
        /// own optimizer through its serialized field. Only a slot whose
        /// captured material records a cutoff declaration reads it.
        /// </summary>
        private static void SetCutoutConvertCoverage(
            GameObject root,
            int percent)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_cutoutMinimumOpaqueCoveragePercent")
                .intValue = percent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Stores the cutout arm's preserve coverage percent on this
        /// root's own optimizer through its serialized field. Only a slot
        /// whose captured material records a cutoff declaration reads it.
        /// </summary>
        private static void SetCutoutPreserveCoverage(
            GameObject root,
            int percent)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty(
                    "_cutoutMinimumOpaqueCoverageToPreservePercent")
                .intValue = percent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// Stores one separator sub-switch on this root's own optimizer
        /// through its serialized field, exactly as the editor writes the
        /// toggle.
        /// </summary>
        private static void SetSeparatorSwitch(
            GameObject root,
            string fieldName,
            bool value)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty(fieldName).boolValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// An 8x8 mip-free RGBA32 asset with Point/Clamp sampling: the
        /// left half carries full alpha and the right half carries zero,
        /// so the cutout arms binarize a clean split and the exact arms
        /// keep the right half unproven.
        /// </summary>
        private static Texture2D ImportHalfHoleTexture(string name)
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] = new Color32(
                        64, 32, 16, (byte)(x < 4 ? 255 : 0));
                }
            }

            return TestTextureImport.WritePng(
                AlphaSeparationSplitTests.SplitTempFolder + "/" + name +
                ".png",
                8,
                8,
                pixels,
                importer =>
                {
                    importer.mipmapEnabled = false;
                    importer.isReadable = false;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Point;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.mipMapBias = 0f;
                    importer.anisoLevel = 1;
                    importer.streamingMipmaps = false;
                });
        }

        /// <summary>
        /// One triangle's geometry and UV support on the half-hole
        /// recipe. A left column samples the opaque half, a right column
        /// the zero half. The column offsets every triangle along x, so
        /// the geometry stays finite and distinct.
        /// </summary>
        private static void FillHalfTriangle(
            Vector3[] vertices,
            Vector2[] uv,
            int triangle,
            bool left)
        {
            var first = triangle * 3;
            var x = triangle * 3f;
            vertices[first] = new Vector3(x, 0f, 0f);
            vertices[first + 1] = new Vector3(x + 1f, 0f, 0f);
            vertices[first + 2] = new Vector3(x, 1f, 0f);
            uv[first] = left
                ? new Vector2(0.1f, 0.1f)
                : new Vector2(0.6f, 0.6f);
            uv[first + 1] = left
                ? new Vector2(0.4f, 0.1f)
                : new Vector2(0.9f, 0.6f);
            uv[first + 2] = left
                ? new Vector2(0.1f, 0.4f)
                : new Vector2(0.6f, 0.9f);
        }

        /// <summary>
        /// One submesh per entry: each submesh carries one left-half
        /// triangle plus that many right-half triangles, so the submesh's
        /// unproven share is its count over count plus one.
        /// </summary>
        private static Mesh HalfHoleSlotsMesh(params int[] unprovenPerSubmesh)
        {
            var triangleCount = 0;
            foreach (var unproven in unprovenPerSubmesh)
            {
                triangleCount += unproven + 1;
            }

            var vertices = new Vector3[triangleCount * 3];
            var uv = new Vector2[triangleCount * 3];
            var triangle = 0;
            for (var submesh = 0;
                 submesh < unprovenPerSubmesh.Length;
                 submesh++)
            {
                FillHalfTriangle(vertices, uv, triangle, true);
                triangle++;
                for (var unproven = 0;
                     unproven < unprovenPerSubmesh[submesh];
                     unproven++)
                {
                    FillHalfTriangle(vertices, uv, triangle, false);
                    triangle++;
                }
            }

            var mesh = new Mesh { subMeshCount = unprovenPerSubmesh.Length };
            mesh.vertices = vertices;
            mesh.uv = uv;
            triangle = 0;
            for (var submesh = 0;
                 submesh < unprovenPerSubmesh.Length;
                 submesh++)
            {
                var first = triangle;
                triangle += unprovenPerSubmesh[submesh] + 1;
                var submeshIndices = new int[(triangle - first) * 3];
                for (var corner = 0;
                     corner < submeshIndices.Length;
                     corner++)
                {
                    submeshIndices[corner] = first * 3 + corner;
                }

                mesh.SetTriangles(submeshIndices, submesh);
            }

            return mesh;
        }

        /// <summary>
        /// One split submesh over the shared split texture: triangle
        /// ordinal 0 sits wholly inside the opaque half, and ordinal 1 sits
        /// wholly inside the translucent half, so the plan is a one-and-one
        /// split with a 50 percent unproven share.
        /// </summary>
        private static Mesh TwoTriangleSplitMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.4f, 0.1f),
                    new Vector2(0.1f, 0.4f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                },
            };
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            return mesh;
        }

        /// <summary>
        /// One submesh of one hundred triangles: ordinal 0 is proven
        /// opaque, ordinals 1 to 4 are proven transparent, and ordinals 5
        /// to 99 are collinear degenerate triangles whose proof answers
        /// Unknown. The unproven bucket share is 99 percent.
        /// </summary>
        private static Mesh OneOpaqueAndNinetyNineUnprovenMesh()
        {
            var vertices = new Vector3[18];
            var uvs = new Vector2[18];
            vertices[0] = Vector3.zero;
            vertices[1] = Vector3.right;
            vertices[2] = Vector3.up;
            uvs[0] = new Vector2(0.1f, 0.1f);
            uvs[1] = new Vector2(0.4f, 0.1f);
            uvs[2] = new Vector2(0.1f, 0.4f);
            for (var triangle = 1; triangle <= 4; triangle++)
            {
                var baseVertex = triangle * 3;
                vertices[baseVertex] =
                    new Vector3(triangle * 3f, 0f, 0f);
                vertices[baseVertex + 1] =
                    new Vector3(triangle * 3f + 1f, 0f, 0f);
                vertices[baseVertex + 2] =
                    new Vector3(triangle * 3f, 1f, 0f);
                uvs[baseVertex] = new Vector2(0.6f, 0.6f);
                uvs[baseVertex + 1] = new Vector2(0.9f, 0.6f);
                uvs[baseVertex + 2] = new Vector2(0.6f, 0.9f);
            }

            // The degenerate vertex triple: collinear, so every triangle
            // that references it is degenerate and answers Unknown.
            vertices[15] = new Vector3(100f, 0f, 0f);
            vertices[16] = new Vector3(101f, 0f, 0f);
            vertices[17] = new Vector3(102f, 0f, 0f);

            var indices = new int[300];
            for (var triangle = 0; triangle < 5; triangle++)
            {
                indices[triangle * 3] = triangle * 3;
                indices[triangle * 3 + 1] = triangle * 3 + 1;
                indices[triangle * 3 + 2] = triangle * 3 + 2;
            }

            for (var triangle = 5; triangle < 100; triangle++)
            {
                indices[triangle * 3] = 15;
                indices[triangle * 3 + 1] = 16;
                indices[triangle * 3 + 2] = 17;
            }

            var mesh = new Mesh { vertices = vertices, uv = uvs };
            mesh.SetTriangles(indices, 0);
            return mesh;
        }

        /// <summary>
        /// Two submeshes on one renderer: submesh 0 is the one-and-one
        /// split, and submesh 1 is uniformly transparent over the shared
        /// transparent stand-in, so its entry stays Unchanged.
        /// </summary>
        private static Mesh SplitPlusTransparentTwoSubmeshMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                    new Vector3(4f, 0f, 0f),
                    new Vector3(5f, 0f, 0f),
                    new Vector3(4f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.4f, 0.1f),
                    new Vector2(0.1f, 0.4f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            mesh.SetTriangles(new[] { 6, 7, 8 }, 1);
            return mesh;
        }

        /// <summary>
        /// Two submeshes for one shared split material. Submesh 0 holds 49
        /// proven-opaque triangles and 1 proven-transparent triangle, a 2
        /// percent unproven share. Submesh 1 holds 25 and 25, a 50 percent
        /// unproven share.
        /// </summary>
        private static Mesh MixedShareTwoSubmeshMesh()
        {
            var vertices = new Vector3[300];
            var uvs = new Vector2[300];
            for (var triangle = 0; triangle < 50; triangle++)
            {
                var baseVertex = triangle * 3;
                vertices[baseVertex] = new Vector3(triangle, 0f, 0f);
                vertices[baseVertex + 1] =
                    new Vector3(triangle + 1f, 0f, 0f);
                vertices[baseVertex + 2] =
                    new Vector3(triangle, 1f, 0f);
                var opaque = triangle < 49;
                uvs[baseVertex] = opaque
                    ? new Vector2(0.1f, 0.1f)
                    : new Vector2(0.6f, 0.6f);
                uvs[baseVertex + 1] = opaque
                    ? new Vector2(0.4f, 0.1f)
                    : new Vector2(0.9f, 0.6f);
                uvs[baseVertex + 2] = opaque
                    ? new Vector2(0.1f, 0.4f)
                    : new Vector2(0.6f, 0.9f);
            }

            for (var triangle = 0; triangle < 50; triangle++)
            {
                var baseVertex = 150 + triangle * 3;
                vertices[baseVertex] =
                    new Vector3(100f + triangle, 0f, 0f);
                vertices[baseVertex + 1] =
                    new Vector3(101f + triangle, 0f, 0f);
                vertices[baseVertex + 2] =
                    new Vector3(100f + triangle, 1f, 0f);
                var opaque = triangle < 25;
                uvs[baseVertex] = opaque
                    ? new Vector2(0.1f, 0.1f)
                    : new Vector2(0.6f, 0.6f);
                uvs[baseVertex + 1] = opaque
                    ? new Vector2(0.4f, 0.1f)
                    : new Vector2(0.9f, 0.6f);
                uvs[baseVertex + 2] = opaque
                    ? new Vector2(0.1f, 0.4f)
                    : new Vector2(0.6f, 0.9f);
            }

            var mesh = new Mesh
            {
                vertices = vertices,
                uv = uvs,
                subMeshCount = 2,
            };
            var slotA = new int[150];
            var slotB = new int[150];
            for (var triangle = 0; triangle < 50; triangle++)
            {
                slotA[triangle * 3] = triangle * 3;
                slotA[triangle * 3 + 1] = triangle * 3 + 1;
                slotA[triangle * 3 + 2] = triangle * 3 + 2;
                slotB[triangle * 3] = 150 + triangle * 3;
                slotB[triangle * 3 + 1] = 150 + triangle * 3 + 1;
                slotB[triangle * 3 + 2] = 150 + triangle * 3 + 2;
            }

            mesh.SetTriangles(slotA, 0);
            mesh.SetTriangles(slotB, 1);
            return mesh;
        }

        /// <summary>
        /// Two submeshes on one renderer. Submesh 0 is the one-and-one
        /// split that folds at preserve 60. Submesh 1 is a one-and-ninety-
        /// nine split whose 99 percent unproven share survives.
        /// </summary>
        private static Mesh SplitAndSurvivingSplitTwoSubmeshMesh()
        {
            var vertices = new Vector3[24];
            var uvs = new Vector2[24];
            vertices[0] = Vector3.zero;
            vertices[1] = Vector3.right;
            vertices[2] = Vector3.up;
            uvs[0] = new Vector2(0.1f, 0.1f);
            uvs[1] = new Vector2(0.4f, 0.1f);
            uvs[2] = new Vector2(0.1f, 0.4f);
            vertices[3] = new Vector3(2f, 0f, 0f);
            vertices[4] = new Vector3(3f, 0f, 0f);
            vertices[5] = new Vector3(2f, 1f, 0f);
            uvs[3] = new Vector2(0.6f, 0.6f);
            uvs[4] = new Vector2(0.9f, 0.6f);
            uvs[5] = new Vector2(0.6f, 0.9f);
            vertices[6] = new Vector3(10f, 0f, 0f);
            vertices[7] = new Vector3(11f, 0f, 0f);
            vertices[8] = new Vector3(10f, 1f, 0f);
            uvs[6] = new Vector2(0.1f, 0.1f);
            uvs[7] = new Vector2(0.4f, 0.1f);
            uvs[8] = new Vector2(0.1f, 0.4f);
            for (var triangle = 1; triangle <= 4; triangle++)
            {
                var baseVertex = 6 + triangle * 3;
                vertices[baseVertex] =
                    new Vector3(10f + triangle * 3f, 0f, 0f);
                vertices[baseVertex + 1] =
                    new Vector3(11f + triangle * 3f, 0f, 0f);
                vertices[baseVertex + 2] =
                    new Vector3(10f + triangle * 3f, 1f, 0f);
                uvs[baseVertex] = new Vector2(0.6f, 0.6f);
                uvs[baseVertex + 1] = new Vector2(0.9f, 0.6f);
                uvs[baseVertex + 2] = new Vector2(0.6f, 0.9f);
            }

            vertices[21] = new Vector3(100f, 0f, 0f);
            vertices[22] = new Vector3(101f, 0f, 0f);
            vertices[23] = new Vector3(102f, 0f, 0f);

            var mesh = new Mesh
            {
                vertices = vertices,
                uv = uvs,
                subMeshCount = 2,
            };
            var surviving = new int[300];
            surviving[0] = 6;
            surviving[1] = 7;
            surviving[2] = 8;
            for (var triangle = 1; triangle <= 4; triangle++)
            {
                surviving[triangle * 3] = 6 + triangle * 3;
                surviving[triangle * 3 + 1] = 6 + triangle * 3 + 1;
                surviving[triangle * 3 + 2] = 6 + triangle * 3 + 2;
            }

            for (var triangle = 5; triangle < 100; triangle++)
            {
                surviving[triangle * 3] = 21;
                surviving[triangle * 3 + 1] = 22;
                surviving[triangle * 3 + 2] = 23;
            }

            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            mesh.SetTriangles(surviving, 1);
            return mesh;
        }

        /// <summary>
        /// A one-and-one split holds a 50 percent unproven share. At
        /// preserve 60 the share sits strictly below the value, so the
        /// slot folds. The entry becomes an ordinary wholly-opaque
        /// candidate. Both triangle ordinals move onto the opaque list,
        /// and the transparent list empties. Task 8 adds the forced
        /// report event, so this fixture asserts dispositions only.
        /// </summary>
        [Test]
        public void PreserveFold_BelowThreshold_FoldsTheSlotAsWhollyOpaque()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE preserve fold below threshold");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "preserve_fold_below"));
                    mesh = TwoTriangleSplitMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: only the proven triangle " +
                        "is the candidate before the fold");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the folded slot must prepare with no " +
                            "refusal of any kind: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the qualifying slot must prepare instead of " +
                        "refusing");
                    Assert.That(
                        amuse.Separation.Renderers, Has.Count.EqualTo(1));
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(1));
                    Assert.That(
                        plan.Submeshes[0].Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the stored preserve value must fold the " +
                        "below-threshold split");
                    Assert.That(
                        plan.Submeshes[0].OpaqueTriangleOrdinals,
                        Is.EqualTo(new[] { 0, 1 }),
                        "the fold moves every triangle onto the opaque " +
                        "list");
                    Assert.That(
                        plan.Submeshes[0].TransparentTriangleOrdinals,
                        Is.Empty,
                        "the fold empties the transparent list");
                    Assert.That(
                        amuse.Separation.Renderers[0]
                            .CandidateSlots.Single().Plan.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the candidate slot record carries the folded " +
                        "entry");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 3: at-or-below boundary ---
        /// The same one-and-one split at preserve 50 holds a share exactly
        /// at the threshold. Only a strictly smaller share qualifies, so
        /// the entry stays a split. A gate that folds at or below the
        /// boundary flips this fixture to a folded entry and fails.
        /// </summary>
        [Test]
        public void PreserveFold_AtThreshold_StaysSplit()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE preserve fold at threshold");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 50);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "preserve_fold_at_threshold"));
                    mesh = TwoTriangleSplitMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the at-threshold slot must prepare as a split");
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(1));
                    Assert.That(
                        plan.Submeshes[0].Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition.Split),
                        "a share exactly at the threshold must not fold");
                    Assert.That(
                        plan.Submeshes[0].OpaqueTriangleOrdinals,
                        Is.EqualTo(new[] { 0 }));
                    Assert.That(
                        plan.Submeshes[0].TransparentTriangleOrdinals,
                        Is.EqualTo(new[] { 1 }));
                    Assert.That(plan.RequiresAnySplit, Is.True,
                        "the surviving split keeps the plan requiring " +
                        "splits");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// A preserve value of 0 qualifies nothing. The plan entries and
        /// the plan aggregates equal the planner output for the same
        /// input. This is the invariant 1 pin. It is not a falsifier.
        /// </summary>
        [Test]
        public void PreserveFold_Zero_NeverFoldsAndMatchesThePlannerOutput()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE preserve fold zero");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 0);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "preserve_fold_zero"));
                    mesh = TwoTriangleSplitMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the split slot must prepare at preserve 0");
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(1));
                    Assert.That(
                        plan.Submeshes[0].Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "preserve 0 never folds");
                    Assert.That(
                        plan.Submeshes[0].OpaqueTriangleOrdinals,
                        Is.EqualTo(new[] { 0 }));
                    Assert.That(
                        plan.Submeshes[0].TransparentTriangleOrdinals,
                        Is.EqualTo(new[] { 1 }));
                    Assert.That(plan.OpaqueTriangleCount, Is.EqualTo(1),
                        "the aggregates equal the planner output");
                    Assert.That(
                        plan.TransparentTriangleCount, Is.EqualTo(1),
                        "the aggregates equal the planner output");
                    Assert.That(plan.HasAnyOpaqueCandidates, Is.True);
                    Assert.That(plan.RequiresAnySplit, Is.True);
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 5: unchanged rides along ---
        /// A uniformly transparent slot stays Unchanged beside a
        /// qualifying sibling slot while a preserve value is active. The
        /// gate never flattens the Unchanged entry, and its triangle
        /// stays on the original material. The capture binds one submesh
        /// per material slot, so the shared-slot block rule has no
        /// end-to-end shape yet. The gate still groups by binding index,
        /// and the Unchanged entry's own group never qualifies.
        /// </summary>
        [Test]
        public void
            PreserveFold_UnchangedSibling_StaysUnchangedBesideTheFoldedSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE preserve fold unchanged sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            Material splitMaterial = null;
            Material transparentMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    splitMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                                "preserve_fold_unchanged"));
                    transparentMaterial = PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial();
                    mesh = SplitPlusTransparentTwoSubmeshMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[]
                    {
                        splitMaterial, transparentMaterial,
                    };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the unchanged sibling must refuse nothing: " +
                            reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(2));
                    var splitEntry = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 0);
                    var unchangedEntry = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 1);
                    Assert.That(
                        splitEntry.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the qualifying sibling slot folds");
                    Assert.That(
                        unchangedEntry.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition.Unchanged),
                        "the unchanged sibling never flattens while a " +
                        "preserve value is active");
                    Assert.That(
                        unchangedEntry.TransparentTriangleOrdinals,
                        Is.EqualTo(new[] { 0 }),
                        "the unchanged sibling keeps its triangle on the " +
                        "original material");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (splitMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(splitMaterial);
                }

                if (transparentMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(transparentMaterial);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 1: strict numerator ---
        /// One submesh holds 1 proven-opaque triangle, 4 proven-
        /// transparent triangles, and 95 unknown triangles. The bucket
        /// share is 99 percent, so preserve 5 does not qualify. A gate
        /// that counts only the proven-transparent numerator reads 4
        /// percent, folds the submesh, and fails the does-not-qualify
        /// assertion. The fixture's bucket share is the assertion target.
        /// </summary>
        [Test]
        public void PreserveFold_UnknownHeavySubmesh_DoesNotQualify()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE preserve fold unknown heavy");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 5);
            SetConvertCoverage(root, 0);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "preserve_fold_unknown_heavy"));
                    mesh = OneOpaqueAndNinetyNineUnprovenMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: only the proven triangle " +
                        "is the candidate");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the unknown-heavy split must prepare with " +
                            "no refusal of any kind: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the unknown-heavy split must prepare");
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(1));
                    Assert.That(
                        plan.Submeshes[0].Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the 99 percent bucket share must not fold at " +
                        "preserve 5");
                    Assert.That(
                        plan.Submeshes[0].OpaqueTriangleOrdinals,
                        Is.EqualTo(new[] { 0 }));
                    Assert.That(
                        plan.Submeshes[0].TransparentTriangleOrdinals,
                        Has.Count.EqualTo(99),
                        "the whole unproven bucket, unknown triangles " +
                        "included, holds the share");
                    Assert.That(plan.RequiresAnySplit, Is.True);
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// --- Falsifier 2: per-submesh fold ---
        /// One split material binds two slots. Slot A holds a 2 percent
        /// unproven share. Slot B holds a 50 percent share. At preserve 5
        /// only slot A qualifies, so only slot A folds. Slot B stays a
        /// split and keeps all 25 of its conserved transparent ordinals.
        /// The capture binds one submesh per material slot, so the slots
        /// are separate plan groups here. The gate groups by binding
        /// index, and this fixture pins the per-group decision: the
        /// non-qualifying group folds nothing while its sibling group
        /// folds.
        /// </summary>
        [Test]
        public void PreserveFold_MixedSlot_FoldsOnlyTheQualifyingSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE preserve fold mixed slot");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 5);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    material = AlphaSeparationSplitTests.SplitAlphaMaterial(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "preserve_fold_mixed"));
                    mesh = MixedShareTwoSubmeshMesh();
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material, material };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null,
                        "the mixed shares must prepare, not refuse");
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(2));
                    var slotA = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 0);
                    var slotB = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 1);
                    Assert.That(
                        slotA.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the 2 percent share qualifies at preserve 5 " +
                        "and folds");
                    Assert.That(
                        slotA.OpaqueTriangleOrdinals, Has.Count.EqualTo(50),
                        "the fold moves every slot A triangle onto the " +
                        "opaque list");
                    Assert.That(
                        slotA.TransparentTriangleOrdinals, Is.Empty);
                    Assert.That(
                        slotB.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the 50 percent share does not qualify, so slot " +
                        "B keeps its conserved transparency");
                    Assert.That(
                        slotB.OpaqueTriangleOrdinals,
                        Has.Count.EqualTo(25));
                    Assert.That(
                        slotB.TransparentTriangleOrdinals,
                        Has.Count.EqualTo(25));
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }
        }

        /// <summary>
        /// A mixed renderer whose cutout slots and transparent slot carry
        /// different coverage pairs: the cutout preserve value folds the
        /// cutout slot, the cutout coverage minimum refuses the other
        /// cutout slot, and the inert transparent pair leaves the
        /// transparent slot a surviving split. Every outcome matches the
        /// slot's own pair, so a selection that hands one pair to the
        /// whole renderer fails.
        /// </summary>
        [Test]
        public void EachSlotSelectsItsOwnCoveragePair()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE each slot own coverage pair");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetConvertCoverage(root, 0);
            SetPreserveCoverage(root, 0);
            SetCutoutConvertCoverage(root, 40);
            SetCutoutPreserveCoverage(root, 60);
            Material cutoutMaterial = null;
            Material transparentMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = ImportHalfHoleTexture("each_slot_pair");
                    cutoutMaterial =
                        LilToonFixtureTestBase.CreateCutoutConversionMaterial();
                    cutoutMaterial.SetTexture("_MainTex", texture);
                    cutoutMaterial.SetTextureScale(
                        "_MainTex", Vector2.one);
                    cutoutMaterial.SetTextureOffset(
                        "_MainTex", Vector2.zero);
                    transparentMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    mesh = HalfHoleSlotsMesh(1, 2, 1);
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[]
                    {
                        cutoutMaterial, cutoutMaterial, transparentMaterial,
                    };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    Assert.That(
                        amuse.SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum),
                        Is.EqualTo(1),
                        "only the below-minimum cutout slot refuses, and " +
                        "only under the cutout pair's own coverage");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None ||
                            reason == AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the mixed renderer must refuse nothing " +
                            "else: " + reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(3));
                    var foldSlot = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 0);
                    var refusedSlot = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 1);
                    var transparentSlot = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 2);
                    Assert.That(
                        foldSlot.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the cutout slot folds under the cutout pair's " +
                        "own preserve value");
                    Assert.That(
                        foldSlot.OpaqueTriangleOrdinals, Has.Count.EqualTo(2));
                    Assert.That(foldSlot.TransparentTriangleOrdinals, Is.Empty);
                    Assert.That(
                        refusedSlot.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the second cutout slot's unproven share stays " +
                        "above the preserve value, so the cutout " +
                        "coverage minimum refuses it");
                    Assert.That(
                        refusedSlot.OpaqueTriangleOrdinals,
                        Has.Count.EqualTo(1));
                    Assert.That(
                        refusedSlot.TransparentTriangleOrdinals,
                        Has.Count.EqualTo(2));
                    Assert.That(
                        transparentSlot.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the transparent slot splits under its own " +
                        "inert pair");
                    Assert.That(
                        transparentSlot.OpaqueTriangleOrdinals,
                        Has.Count.EqualTo(1));
                    Assert.That(
                        transparentSlot.TransparentTriangleOrdinals,
                        Has.Count.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (cutoutMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(cutoutMaterial);
                }

                if (transparentMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(transparentMaterial);
                }
            }
        }

        // --- Falsifier 8: A coverage selection keyed on the stored family enum routes a Poiyomi cutout preset and a plain Poiyomi sibling to the same pair. The Poiyomi sibling fixture asserts different pairs and fails it. ---
        /// <summary>
        /// Two Poiyomi slots on one renderer share one stored family and
        /// differ only in the recorded membership: the cutout preset
        /// declares the cutoff, the plain preset does not. The cutout
        /// pair's preserve value folds the preset slot while the inert
        /// transparent pair keeps the plain slot a split, so only the
        /// recorded membership can select the pairs.
        /// </summary>
        [Test]
        public void PoiyomiSiblingSlotsSelectDifferentPairs()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE poiyomi sibling pairs");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetConvertCoverage(root, 0);
            SetPreserveCoverage(root, 0);
            SetCutoutConvertCoverage(root, 0);
            SetCutoutPreserveCoverage(root, 60);
            Material presetMaterial = null;
            Material plainMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = ImportHalfHoleTexture("poi_siblings");
                    presetMaterial =
                        PoiyomiFixtureTestBase.CreateVerifiedMaterial();
                    PoiyomiFixtureTestBase.ApplyConvertibleRenderState(
                        presetMaterial);
                    presetMaterial.SetFloat("_AlphaForceOpaque", 0f);
                    presetMaterial.SetFloat("_MainAlphaMaskMode", 0f);
                    presetMaterial.SetColor(
                        "_Color", new Color(1f, 1f, 1f, 1f));
                    presetMaterial.SetFloat("_Mode", 1f);
                    presetMaterial.SetFloat("_Cutoff", 0.5f);
                    presetMaterial.SetTexture("_MainTex", texture);
                    presetMaterial.SetTextureScale(
                        "_MainTex", Vector2.one);
                    presetMaterial.SetTextureOffset(
                        "_MainTex", Vector2.zero);
                    plainMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    mesh = HalfHoleSlotsMesh(1, 1);
                    var renderer = root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[]
                    {
                        presetMaterial, plainMaterial,
                    };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: the renderer must be " +
                        "analyzable");
                    foreach (AlphaSeparationSlotRefusal reason in
                             Enum.GetValues(
                                 typeof(AlphaSeparationSlotRefusal)))
                    {
                        if (reason == AlphaSeparationSlotRefusal.None)
                        {
                            continue;
                        }

                        Assert.That(
                            amuse.SlotRefusalCount(reason), Is.Zero,
                            "the sibling fixture must refuse nothing: " +
                            reason);
                    }

                    Assert.That(amuse.Separation, Is.Not.Null);
                    var plan = amuse.Separation.Renderers[0].Plan;
                    Assert.That(plan.Submeshes, Has.Count.EqualTo(2));
                    var presetSlot = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 0);
                    var plainSlot = plan.Submeshes.Single(
                        entry => entry.SourceMaterialBindingIndex == 1);
                    Assert.That(
                        presetSlot.Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "the cutout preset folds under the cutout " +
                        "pair's own preserve value");
                    Assert.That(
                        presetSlot.OpaqueTriangleOrdinals,
                        Has.Count.EqualTo(2));
                    Assert.That(
                        presetSlot.TransparentTriangleOrdinals, Is.Empty);
                    Assert.That(
                        plainSlot.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the plain sibling stays a split under the " +
                        "transparent pair's inert preserve value");
                    Assert.That(
                        plainSlot.OpaqueTriangleOrdinals,
                        Has.Count.EqualTo(1));
                    Assert.That(
                        plainSlot.TransparentTriangleOrdinals,
                        Has.Count.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(root);
                if (presetMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(presetMaterial);
                }

                if (plainMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(plainMaterial);
                }
            }
        }

        /// <summary>
        /// A full fold leaves no split in the plan, so the rebuilt plan
        /// answers RequiresAnySplit false. A fold beside a surviving
        /// genuine split keeps RequiresAnySplit true. A rewrite that
        /// keeps the stale aggregates answers true for the full fold and
        /// fails the first renderer's assertion.
        /// </summary>
        [Test]
        public void
            PreserveFold_RebuiltPlan_RequiresAnySplitTracksSurvivingSplits()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE preserve fold rebuilt plan");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            SetConvertCoverage(root, 0);

            var fullyFoldedChild = new GameObject("fully folded");
            fullyFoldedChild.transform.SetParent(root.transform, false);
            var foldedRenderer =
                fullyFoldedChild.AddComponent<SkinnedMeshRenderer>();

            var mixedChild = new GameObject("fold and survivor");
            mixedChild.transform.SetParent(root.transform, false);
            var survivorRenderer =
                mixedChild.AddComponent<SkinnedMeshRenderer>();

            Material foldedMaterial = null;
            Material survivorMaterial = null;
            Mesh foldedMesh = null;
            Mesh survivorMesh = null;
            AmusePlatformFinishState amuse = null;

            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = AlphaSeparationSplitTests
                        .ImportSplitAlphaTexture(
                            "preserve_fold_rebuilt");
                    foldedMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    survivorMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    foldedMesh = TwoTriangleSplitMesh();
                    foldedRenderer.sharedMesh = foldedMesh;
                    foldedRenderer.sharedMaterials = new[] { foldedMaterial };
                    survivorMesh =
                        SplitAndSurvivingSplitTwoSubmeshMesh();
                    survivorRenderer.sharedMesh = survivorMesh;
                    survivorRenderer.sharedMaterials = new[]
                    {
                        survivorMaterial, survivorMaterial,
                    };

                    amuse = RunBarrier(root);

                    Assert.That(amuse.AvatarRefusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        amuse.SemanticallyRefusedRendererCount, Is.Zero,
                        "fixture precondition: every renderer must be " +
                        "analyzable");
                    Assert.That(amuse.Separation, Is.Not.Null);
                    Assert.That(
                        amuse.Separation.Renderers, Has.Count.EqualTo(2));
                    var foldedPlan = amuse.Separation.Renderers.Single(
                        prepared =>
                            prepared.Target.Renderer == foldedRenderer)
                        .Plan;
                    Assert.That(
                        foldedPlan.RequiresAnySplit, Is.False,
                        "a full fold leaves no split, so the rebuilt " +
                        "aggregates answer false");
                    var survivorPlan = amuse.Separation.Renderers.Single(
                        prepared =>
                            prepared.Target.Renderer == survivorRenderer)
                        .Plan;
                    Assert.That(
                        survivorPlan.RequiresAnySplit, Is.True,
                        "a genuine surviving split keeps the rebuilt " +
                        "aggregates answering true");
                    Assert.That(
                        survivorPlan.Submeshes.Single(
                            entry => entry.SourceSubmeshIndex == 0)
                            .Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate));
                    Assert.That(
                        survivorPlan.Submeshes.Single(
                            entry => entry.SourceSubmeshIndex == 1)
                            .Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "the 99 percent share survives the fold");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (foldedMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(foldedMesh);
                }

                if (survivorMesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(survivorMesh);
                }

                UnityEngine.Object.DestroyImmediate(fullyFoldedChild);
                UnityEngine.Object.DestroyImmediate(mixedChild);
                UnityEngine.Object.DestroyImmediate(root);
                if (foldedMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(foldedMaterial);
                }

                if (survivorMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(survivorMaterial);
                }
            }
        }

        // --- Separator sub-switch arms at preparation -----------------------

        /// <summary>
        /// One comparable line per plan entry plus the triangle count,
        /// so two runs of the same fixture compare their whole plan
        /// shape. The digest names no prepared-slot count: a refused
        /// arm legitimately prepares fewer slots over an untouched
        /// plan. A plan that the separator switches must never touch
        /// digests identically across both switch states.
        /// </summary>
        private static string DescribePreparedPlans(
            AmusePlatformFinishState amuse)
        {
            var parts = new List<string>
            {
                "candidates=" + amuse.OpaqueCandidateTriangleCount,
            };
            if (amuse.Separation == null)
            {
                parts.Add("separation=none");
                return string.Join(";", parts);
            }

            foreach (var prepared in amuse.Separation.Renderers)
            {
                foreach (var entry in prepared.Plan.Submeshes)
                {
                    parts.Add(
                        entry.SourceMaterialBindingIndex + ":" +
                        entry.Disposition + ":opaque=" +
                        string.Join("|", entry.OpaqueTriangleOrdinals) +
                        ":transparent=" + string.Join(
                            "|", entry.TransparentTriangleOrdinals));
                }
            }

            return string.Join(";", parts);
        }

        /// <summary>
        /// One comparable count per refusal reason, so two runs compare
        /// their whole refusal table.
        /// </summary>
        private static string DescribeRefusalTable(
            AmusePlatformFinishState amuse)
        {
            var parts = new List<string>();
            foreach (AlphaSeparationSlotRefusal reason in
                     Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None)
                {
                    continue;
                }

                parts.Add(
                    reason + "=" + amuse.SlotRefusalCount(reason));
            }

            return string.Join(";", parts);
        }

        /// <summary>
        /// One two-slot separator arm: slot 0 binds the lilToon cutout
        /// conversion material and slot 1 binds the split-alpha
        /// material, both over one shared half-hole texture, and both
        /// slots stay split candidates under the inert default pairs.
        /// The serialized writes set the arm's separator sub-switches
        /// before the barrier runs. The fixture tears itself down, so
        /// only the recorded counts, plans and registry booleans stay
        /// readable afterwards.
        /// </summary>
        private static (
            AmusePlatformFinishState State,
            IReadOnlyList<string> Messages) RunSeparatorOffArm(
                bool cutoutOn,
                bool transparentOn,
                string armName)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE separator " + armName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetSeparatorSwitch(
                root, "_cutoutSeparatorEnabled", cutoutOn);
            SetSeparatorSwitch(
                root, "_transparentSeparatorEnabled", transparentOn);
            Material cutoutMaterial = null;
            Material transparentMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            IReadOnlyList<string> messages = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = ImportHalfHoleTexture(
                        "separator_off_" + armName);
                    cutoutMaterial =
                        LilToonFixtureTestBase
                            .CreateCutoutConversionMaterial();
                    cutoutMaterial.SetTexture("_MainTex", texture);
                    cutoutMaterial.SetTextureScale(
                        "_MainTex", Vector2.one);
                    cutoutMaterial.SetTextureOffset(
                        "_MainTex", Vector2.zero);
                    transparentMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    mesh = HalfHoleSlotsMesh(1, 1);
                    var renderer =
                        root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[]
                    {
                        cutoutMaterial, transparentMaterial,
                    };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));
                    messages = reports
                        .Select(report => report.TheError.ToMessage())
                        .ToArray();
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }

                UnityEngine.Object.DestroyImmediate(root);
                if (cutoutMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(cutoutMaterial);
                }

                if (transparentMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(
                        transparentMaterial);
                }
            }

            return (amuse, messages);
        }

        /// <summary>
        /// A preserve-qualifying cutout slot: one lilToon cutout
        /// conversion material over a half-hole texture whose 50 percent
        /// unproven share folds at the cutout arm's stored preserve
        /// value of 60. The serialized write sets the Cutout Separator
        /// before the barrier runs. The fixture tears itself down.
        /// </summary>
        private static (
            AmusePlatformFinishState State,
            IReadOnlyList<string> Messages) RunPreserveFoldCutoutArm(
                bool cutoutOn,
                string armName)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE preserve fold arm " + armName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetCutoutPreserveCoverage(root, 60);
            SetSeparatorSwitch(
                root, "_cutoutSeparatorEnabled", cutoutOn);
            Material material = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            IReadOnlyList<string> messages = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = ImportHalfHoleTexture(
                        "preserve_fold_arm_" + armName);
                    material =
                        LilToonFixtureTestBase
                            .CreateCutoutConversionMaterial();
                    material.SetTexture("_MainTex", texture);
                    material.SetTextureScale("_MainTex", Vector2.one);
                    material.SetTextureOffset(
                        "_MainTex", Vector2.zero);
                    mesh = HalfHoleSlotsMesh(1);
                    var renderer =
                        root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[] { material };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));
                    messages = reports
                        .Select(report => report.TheError.ToMessage())
                        .ToArray();
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }

                UnityEngine.Object.DestroyImmediate(root);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
            }

            return (amuse, messages);
        }

        /// <summary>
        /// One additive-layer conversion-state arm. When
        /// <paramref name="withCutoutSlot"/> is false the renderer holds
        /// one verified opaque Poiyomi slot, so every candidate slot
        /// sits in the transparent arm. When it is true the renderer
        /// holds a cutout-preset slot beside the verified opaque slot,
        /// so the two arms split across the two candidate slots. The
        /// renderer animates material._ZWrite on an additive layer, so
        /// the renderer-wide additive gate fires before the candidate
        /// loop. The fixture tears itself down.
        /// </summary>
        private static (
            AmusePlatformFinishState State,
            IReadOnlyList<string> Messages) RunAdditiveArm(
                bool cutoutOn,
                bool transparentOn,
                bool withCutoutSlot,
                string armName)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE additive arm " + armName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetSeparatorSwitch(
                root, "_cutoutSeparatorEnabled", cutoutOn);
            SetSeparatorSwitch(
                root, "_transparentSeparatorEnabled", transparentOn);
            Material presetMaterial = null;
            Material opaqueMaterial = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;
            AmusePlatformFinishState amuse = null;
            IReadOnlyList<string> messages = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    if (withCutoutSlot)
                    {
                        var texture = ImportHalfHoleTexture(
                            "additive_arm_" + armName);
                        presetMaterial =
                            PoiyomiFixtureTestBase
                                .CreateVerifiedMaterial();
                        PoiyomiFixtureTestBase.ApplyConvertibleRenderState(
                            presetMaterial);
                        presetMaterial.SetFloat("_AlphaForceOpaque", 0f);
                        presetMaterial.SetFloat("_MainAlphaMaskMode", 0f);
                        presetMaterial.SetColor(
                            "_Color", new Color(1f, 1f, 1f, 1f));
                        presetMaterial.SetFloat("_Mode", 1f);
                        presetMaterial.SetFloat("_Cutoff", 0.5f);
                        presetMaterial.SetTexture("_MainTex", texture);
                        presetMaterial.SetTextureScale(
                            "_MainTex", Vector2.one);
                        presetMaterial.SetTextureOffset(
                            "_MainTex", Vector2.zero);
                    }

                    opaqueMaterial = VerifiedOpaqueZWriteDefaultMaterial();
                    mesh = withCutoutSlot
                        ? HalfHoleSlotsMesh(1, 1)
                        : HalfHoleSlotsMesh(1);
                    var renderer =
                        root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = withCutoutSlot
                        ? new[] { presetMaterial, opaqueMaterial }
                        : new[] { opaqueMaterial };

                    clip = NewFloatClip(
                        "AMUSE separator additive " + armName,
                        string.Empty,
                        "material._ZWrite", 0f);
                    controller = AlphaSeparationTestLifecycle
                        .NewController(
                            root,
                            "AMUSE separator additive graph " + armName,
                            clip);
                    var layers = controller.layers;
                    layers[0].blendingMode =
                        AnimatorLayerBlendingMode.Additive;
                    controller.layers = layers;

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));
                    messages = reports
                        .Select(report => report.TheError.ToMessage())
                        .ToArray();
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                AlphaSeparationTestLifecycle.DestroyCommittedClone(
                    root, controller);
                if (mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }

                UnityEngine.Object.DestroyImmediate(root);
                if (presetMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(presetMaterial);
                }

                if (opaqueMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(opaqueMaterial);
                }

                if (clip != null)
                {
                    UnityEngine.Object.DestroyImmediate(clip);
                }

                if (controller != null)
                {
                    DestroyControllerGraph(controller);
                }
            }

            return (amuse, messages);
        }

        /// <summary>
        /// The file's mixed coverage table over one three-slot renderer:
        /// the cutout preserve pair folds slot 0, the cutout coverage
        /// minimum refuses slot 1, and the inert transparent pair keeps
        /// slot 2 a surviving split. When <paramref name="explicitOn"/>
        /// is true the arm stores both separator switches as true.
        /// Otherwise the component defaults stand. The fixture tears
        /// itself down.
        /// </summary>
        private static (
            AmusePlatformFinishState State,
            IReadOnlyList<string> Messages) RunMixedCoverageTableArm(
                bool explicitOn,
                string armName)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE mixed table " + armName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetConvertCoverage(root, 0);
            SetPreserveCoverage(root, 0);
            SetCutoutConvertCoverage(root, 40);
            SetCutoutPreserveCoverage(root, 60);
            if (explicitOn)
            {
                SetSeparatorSwitch(
                    root, "_cutoutSeparatorEnabled", true);
                SetSeparatorSwitch(
                    root, "_transparentSeparatorEnabled", true);
            }

            Material cutoutMaterial = null;
            Material transparentMaterial = null;
            Mesh mesh = null;
            AmusePlatformFinishState amuse = null;
            IReadOnlyList<string> messages = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = ImportHalfHoleTexture(
                        "mixed_table_" + armName);
                    cutoutMaterial =
                        LilToonFixtureTestBase
                            .CreateCutoutConversionMaterial();
                    cutoutMaterial.SetTexture("_MainTex", texture);
                    cutoutMaterial.SetTextureScale(
                        "_MainTex", Vector2.one);
                    cutoutMaterial.SetTextureOffset(
                        "_MainTex", Vector2.zero);
                    transparentMaterial =
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture);
                    mesh = HalfHoleSlotsMesh(1, 2, 1);
                    var renderer =
                        root.AddComponent<SkinnedMeshRenderer>();
                    renderer.sharedMesh = mesh;
                    renderer.sharedMaterials = new[]
                    {
                        cutoutMaterial, cutoutMaterial,
                        transparentMaterial,
                    };

                    var reports = ErrorReport.CaptureErrors(
                        () => amuse = RunBarrier(root));
                    messages = reports
                        .Select(report => report.TheError.ToMessage())
                        .ToArray();
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(amuse);
                if (mesh != null)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }

                UnityEngine.Object.DestroyImmediate(root);
                if (cutoutMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(cutoutMaterial);
                }

                if (transparentMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(
                        transparentMaterial);
                }
            }

            return (amuse, messages);
        }

        /// <summary>
        /// One cutout slot and one transparent slot, both split
        /// candidates, with the Cutout Separator off and the
        /// Transparent Separator on. The cutout slot is absent from the
        /// prepared set and the state carries SeparatorOffByPolicy for
        /// it. The transparent slot prepares exactly as in the both-on
        /// baseline run of the same fixture.
        /// </summary>
        [Test]
        public void
            DisabledCutoutArmRecordsSeparatorOffRefusalForCutoutSlots()
        {
            var baseline = RunSeparatorOffArm(true, true, "cutout base");
            var disabled = RunSeparatorOffArm(
                false, true, "cutout off");

            Assert.That(baseline.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                baseline.State.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the renderer must be " +
                "analyzable");
            Assert.That(baseline.State.Separation, Is.Not.Null,
                "fixture precondition: both slots must prepare with " +
                "both switches on");
            foreach (AlphaSeparationSlotRefusal reason in
                     Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None)
                {
                    continue;
                }

                Assert.That(
                    baseline.State.SlotRefusalCount(reason), Is.Zero,
                    "fixture precondition: the baseline must refuse " +
                    "nothing: " + reason);
            }

            Assert.That(
                DescribePreparedPlans(baseline.State),
                Is.EqualTo(DescribePreparedPlans(disabled.State)),
                "the refused arm changes no plan entry: the cutout " +
                "slot keeps its split entry and the transparent slot " +
                "prepares exactly as with both on");
            Assert.That(disabled.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                disabled.State.SemanticallyRefusedRendererCount, Is.Zero,
                "a disabled arm is a policy outcome, not a refusal");
            Assert.That(
                disabled.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal.SeparatorOffByPolicy),
                Is.EqualTo(1),
                "the disabled cutout arm must record its policy " +
                "refusal for the cutout slot exactly once");
            foreach (AlphaSeparationSlotRefusal reason in
                     Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None ||
                    reason ==
                        AlphaSeparationSlotRefusal.SeparatorOffByPolicy)
                {
                    continue;
                }

                Assert.That(
                    disabled.State.SlotRefusalCount(reason), Is.Zero,
                    "the disabled arm must refuse nothing else: " +
                    reason);
            }

            Assert.That(disabled.State.Separation, Is.Not.Null,
                "the enabled transparent slot must still prepare");
            var prepared = disabled.State.Separation.Renderers.Single();
            Assert.That(prepared.CandidateSlots, Has.Count.EqualTo(1),
                "the cutout slot must be absent from the prepared " +
                "set");
            Assert.That(
                prepared.Plan.Submeshes.Single(
                        entry =>
                            entry.SourceMaterialBindingIndex == 1)
                    .Disposition,
                Is.EqualTo(SubmeshSeparationDisposition.Split),
                "the transparent slot keeps its surviving split");
            Assert.That(
                prepared.Plan.Submeshes.Single(
                        entry =>
                            entry.SourceMaterialBindingIndex == 0)
                    .Disposition,
                Is.EqualTo(SubmeshSeparationDisposition.Split),
                "the refused cutout slot keeps its own split entry");
        }

        /// <summary>
        /// The same two-slot fixture with the Transparent Separator off
        /// and the Cutout Separator on: the transparent slot records
        /// SeparatorOffByPolicy and stays out of the prepared set,
        /// while the cutout slot prepares exactly as with both on.
        /// </summary>
        [Test]
        public void DisabledTransparentArmMirrorsTheCutoutBehavior()
        {
            var baseline = RunSeparatorOffArm(
                true, true, "transparent base");
            var disabled = RunSeparatorOffArm(
                true, false, "transparent off");

            Assert.That(baseline.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                baseline.State.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the renderer must be " +
                "analyzable");
            Assert.That(baseline.State.Separation, Is.Not.Null,
                "fixture precondition: both slots must prepare with " +
                "both switches on");
            foreach (AlphaSeparationSlotRefusal reason in
                     Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None)
                {
                    continue;
                }

                Assert.That(
                    baseline.State.SlotRefusalCount(reason), Is.Zero,
                    "fixture precondition: the baseline must refuse " +
                    "nothing: " + reason);
            }

            Assert.That(
                DescribePreparedPlans(baseline.State),
                Is.EqualTo(DescribePreparedPlans(disabled.State)),
                "the refused arm changes no plan entry: the " +
                "transparent slot keeps its split entry and the " +
                "cutout slot prepares exactly as with both on");
            Assert.That(disabled.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                disabled.State.SemanticallyRefusedRendererCount, Is.Zero,
                "a disabled arm is a policy outcome, not a refusal");
            Assert.That(
                disabled.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal.SeparatorOffByPolicy),
                Is.EqualTo(1),
                "the disabled transparent arm must record its policy " +
                "refusal for the transparent slot exactly once");
            foreach (AlphaSeparationSlotRefusal reason in
                     Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None ||
                    reason ==
                        AlphaSeparationSlotRefusal.SeparatorOffByPolicy)
                {
                    continue;
                }

                Assert.That(
                    disabled.State.SlotRefusalCount(reason), Is.Zero,
                    "the disabled arm must refuse nothing else: " +
                    reason);
            }

            Assert.That(disabled.State.Separation, Is.Not.Null,
                "the enabled cutout slot must still prepare");
            var prepared = disabled.State.Separation.Renderers.Single();
            Assert.That(prepared.CandidateSlots, Has.Count.EqualTo(1),
                "the transparent slot must be absent from the " +
                "prepared set");
            Assert.That(
                prepared.Plan.Submeshes.Single(
                        entry =>
                            entry.SourceMaterialBindingIndex == 0)
                    .Disposition,
                Is.EqualTo(SubmeshSeparationDisposition.Split),
                "the cutout slot keeps its surviving split");
        }

        /// <summary>
        /// A preserve-qualifying cutout slot with the Cutout Separator
        /// off never folds: no ForcedOpaque disclosure fires and the
        /// slot records SeparatorOffByPolicy. The same fixture with the
        /// switch on folds and discloses exactly once, so the silence
        /// proves the fold gate skipped the disabled arm.
        /// </summary>
        [Test]
        public void DisabledArmSkipsThePreserveFoldDisclosure()
        {
            var folded = RunPreserveFoldCutoutArm(true, "fold on");
            var skipped = RunPreserveFoldCutoutArm(false, "fold off");

            Assert.That(folded.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                folded.State.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the renderer must be " +
                "analyzable");
            Assert.That(folded.State.Separation, Is.Not.Null,
                "fixture precondition: the preserve value must fold " +
                "the qualifying cutout slot with the switch on");
            Assert.That(
                folded.State.Separation.Renderers[0].Plan.Submeshes
                    .Single().Disposition,
                Is.EqualTo(
                    SubmeshSeparationDisposition
                        .WhollyOpaqueCandidate),
                "fixture precondition: the fold moved the whole " +
                "slot onto the opaque list");
            Assert.That(
                folded.Messages,
                Has.Exactly(1).Contains(
                    "The moved triangles have no opacity proof."),
                "fixture precondition: the folded slot must " +
                "disclose its forced event with the switch on");

            Assert.That(skipped.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                skipped.State.SemanticallyRefusedRendererCount, Is.Zero,
                "a disabled arm is a policy outcome, not a refusal");
            Assert.That(skipped.State.Separation, Is.Null,
                "the disabled arm leaves no candidate to prepare");
            Assert.That(
                skipped.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal.SeparatorOffByPolicy),
                Is.EqualTo(1),
                "the disabled arm must record its policy refusal " +
                "instead of folding");
            Assert.That(
                skipped.Messages,
                Has.None.Contains(
                    "The moved triangles have no opacity proof."),
                "a skipped fold must never disclose a forced event");
        }

        /// <summary>
        /// Conversion-state additive bindings spare the disabled arm:
        /// when every candidate slot sits in a disabled arm, the
        /// renderer-wide additive gate records SeparatorOffByPolicy and
        /// no additive refusal at all. With the two arms split across
        /// two candidate slots, the disabled-arm slot keeps
        /// SeparatorOffByPolicy and the enabled-arm slot receives the
        /// additive refusal.
        /// </summary>
        [Test]
        public void AdditiveLayerGateSparesDisabledArmSlots()
        {
            // The verified opaque slot follows the Transparent
            // Separator, so the all-disabled arm turns that switch off.
            var allDisabled = RunAdditiveArm(
                true, false, false, "all disabled");
            var mixed = RunAdditiveArm(
                false, true, true, "mixed arms");

            Assert.That(allDisabled.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None),
                "the conversion-only binding must stay outside the " +
                "alpha request, so the analysis cannot refuse the " +
                "renderer for the additive layer");
            Assert.That(allDisabled.State.Separation, Is.Null,
                "the only candidate slot was refused, so nothing is " +
                "retained");
            Assert.That(
                allDisabled.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal.SeparatorOffByPolicy),
                Is.EqualTo(1),
                "the disabled arm must record its policy refusal for " +
                "the disabled-arm candidate slot");
            Assert.That(
                allDisabled.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .ConversionStateUnderAdditiveLayer),
                Is.Zero,
                "a disabled-arm candidate slot must never receive " +
                "the additive refusal");

            Assert.That(mixed.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(mixed.State.Separation, Is.Null,
                "every candidate slot was refused, so nothing is " +
                "retained");
            Assert.That(
                mixed.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal.SeparatorOffByPolicy),
                Is.EqualTo(1),
                "the disabled cutout arm must keep its policy " +
                "refusal beside the additive gate");
            Assert.That(
                mixed.State.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .ConversionStateUnderAdditiveLayer),
                Is.EqualTo(1),
                "the enabled transparent slot must receive the " +
                "additive refusal");
        }

        /// <summary>
        /// The file's mixed coverage table re-run with both separator
        /// switches explicitly on: the prepared plans and the refusal
        /// table are identical to the base run, so a vector that marks
        /// no arm disabled changes nothing.
        /// </summary>
        [Test]
        public void BothSwitchesOnReproducesBasePreparation()
        {
            var baseline = RunMixedCoverageTableArm(
                false, "base");
            var bothOn = RunMixedCoverageTableArm(
                true, "both on");

            Assert.That(baseline.State.AvatarRefusal,
                Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(
                baseline.State.SemanticallyRefusedRendererCount, Is.Zero,
                "fixture precondition: the renderer must be " +
                "analyzable");
            Assert.That(baseline.State.Separation, Is.Not.Null,
                "fixture precondition: the table must prepare");
            Assert.That(
                DescribeRefusalTable(baseline.State),
                Does.Contain("OpaqueCoverageBelowMinimum=1"),
                "fixture precondition: the coverage gate refuses the " +
                "below-minimum cutout slot in the base table");
            Assert.That(
                DescribePreparedPlans(baseline.State),
                Is.EqualTo(DescribePreparedPlans(bothOn.State)),
                "both switches on must reproduce the base prepared " +
                "plans exactly");
            Assert.That(
                DescribeRefusalTable(baseline.State),
                Is.EqualTo(DescribeRefusalTable(bothOn.State)),
                "both switches on must reproduce the base refusals " +
                "exactly");
        }

        // --- Fixture helpers ---------------------------------------------------


        /// <summary>
        /// Drives the real bindings-capture and barrier passes through the
        /// production entry, substituting the public-fixture seams for
        /// unavailable vendor source attestation and, by default, the fourth
        /// verified seam for the shader-family opaque-conversion step.
        /// </summary>
        private static AmusePlatformFinishState RunBarrier(
            GameObject root,
            AlphaMaterialRequestSelector selectRequest = null,
            ClosedAlphaMaterialCapturer capturer = null,
            CapturedAlphaMaterialSemanticsResolver resolveSemantics = null,
            VerifiedPoiyomiConversion poiyomiConversion = null,
            VerifiedLilToonConversion lilToonConversion = null,
            IPlatformAnimatorBindings animatorBindings = null)
        {
            // Every arm and scenario fixture runs through this one build
            // entry. The descriptor goes on here so each fixture creator
            // keeps its own shape and no fixture builds without it.
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, PreparationTestPlatform.Instance);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                animatorBindings ?? GenericPlatformAnimatorBindings.Instance;
            AmuseStructuralGraphCheck.Execute(context);

            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                selectRequest ?? VerifiedLilToonTestSeams
                    .SelectVerifiedFixtureRequest,
                capturer ?? VerifiedLilToonTestSeams
                    .CaptureVerifiedFixtureMaterials,
                resolveSemantics ?? VerifiedLilToonTestSeams.VerifiedAlphaOnly,
                poiyomiConversion ?? VerifiedPoiyomiTestSeams
                    .VerifiedConversion,
                lilToonConversion ?? VerifiedLilToonTestSeams
                    .VerifiedConversion);

            return context.GetState<AmusePlatformFinishState>();
        }

        /// <summary>
        /// Loads an installed lilToon shader by its production GUID pin.
        /// The GUID load is the only reliable resolve, because a name
        /// lookup can answer with a committed stand-in or a foreign
        /// shader that shares the vendor name.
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

        /// <summary>
        /// Loads the installed bundled Poiyomi 9.3 shader by its
        /// production GUID pin. The GUID load is the only reliable
        /// resolve, because the release name resolves the Poiyomi 10.x
        /// root shader on this install, not the bundled asset.
        /// </summary>
        private static Shader LoadInstalledPoiyomiShader()
        {
            var path = AssetDatabase.GUIDToAssetPath(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must load");
            return shader;
        }

        /// <summary>
        /// A material on the GUID-loaded bundled 9.3 shader at the same
        /// convertible state the retired stand-in fixture carried: the
        /// vendor force-opaque flag at one over the Fade preset render
        /// state. Every written fact is a vendor property a fresh
        /// installed material can carry. The caller owns destruction.
        /// </summary>
        private static Material NewRealPoiyomiOpaqueMaterial()
        {
            var material = new Material(LoadInstalledPoiyomiShader());
            material.SetFloat("_AlphaForceOpaque", 1f);
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            return material;
        }

        /// <summary>
        /// A material on the GUID-loaded bundled 9.3 shader at the same
        /// transparent state the retired stand-in fixture carried:
        /// force-opaque off, the alpha mask mode off, a half-alpha white
        /// color, over the Fade preset render state. The caller owns
        /// destruction.
        /// </summary>
        private static Material NewRealPoiyomiTransparentMaterial()
        {
            var material = new Material(LoadInstalledPoiyomiShader());
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            return material;
        }

        /// <summary>
        /// Drives the same bindings-capture and barrier passes through
        /// the production entry with no seam delegates: the production
        /// family selection, the production closed capture with real
        /// source attestation, the production alpha resolution, and the
        /// production conversion steps. The recording presenter fails
        /// on any consent subject, because a build over installed
        /// lilToon 2.4.1 materials must raise none.
        /// </summary>
        private static AmusePlatformFinishState RunProductionBarrier(
            GameObject root)
        {
            // The same one-build entry and descriptor rule as the seam
            // route above.
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, PreparationTestPlatform.Instance);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;
            AmuseStructuralGraphCheck.Execute(context);

            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                consentPresenter: subjects =>
                {
                    Assert.That(
                        subjects, Is.Empty,
                        "a barrier over installed lilToon materials must " +
                        "raise no consent subjects. A subject names what " +
                        "the installed attestation refused");
                    return true;
                });

            return context.GetState<AmusePlatformFinishState>();
        }

        /// <summary>
        /// The marker-stub override: when a test arms special clip names,
        /// the barrier is handed a stub host bindings that reports those
        /// clips as special motions. The marker stub gives the suite exact
        /// control over which clips count as special motions. The live
        /// marker route is exercised by the survival audit of stage 1b.
        /// </summary>
        // Kept stand-in reason (stage 5, 2026-11-10): the stub gives the
        // suite exact special-clip control. No vendor binding reports a
        // chosen clip as a special motion.
        private sealed class MarkerStubBindings : IPlatformAnimatorBindings
        {
            private readonly string[] specialClipNames;

            internal MarkerStubBindings(params string[] clipNames)
            {
                specialClipNames = clipNames;
            }

            public bool IsSpecialMotion(Motion motion)
            {
                return motion is AnimationClip clip &&
                       specialClipNames.Contains(clip.name);
            }

            public IEnumerable<(object, RuntimeAnimatorController, bool)>
                GetInnateControllers(GameObject root)
            {
                return GenericPlatformAnimatorBindings.Instance
                    .GetInnateControllers(root);
            }

            public void CommitControllers(
                GameObject root,
                IDictionary<object, RuntimeAnimatorController> controllers)
            {
                GenericPlatformAnimatorBindings.Instance.CommitControllers(
                    root, controllers);
            }
        }

        private static void DestroyControllerGraph(AnimatorController source)
        {
            if (source == null)
            {
                return;
            }

            foreach (var layer in source.layers)
            {
                UnityEngine.Object.DestroyImmediate(layer.stateMachine);
            }

            UnityEngine.Object.DestroyImmediate(source);
        }

        private static SkinnedMeshRenderer AddSingleTriangleRenderer(
            GameObject root,
            Material material,
            out Mesh mesh)
        {
            mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                },
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { material };
            return renderer;
        }

        private static SkinnedMeshRenderer AddTwoTriangleRenderer(
            GameObject root,
            Material first,
            Material second,
            out Mesh mesh)
        {
            mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { first, second };
            return renderer;
        }

        /// <summary>
        /// A single-triangle renderer on a named child, so two renderers can
        /// hold distinct animation paths in one fixture.
        /// </summary>
        private static SkinnedMeshRenderer AddNamedChildRenderer(
            GameObject root,
            string name,
            Material material,
            out Mesh mesh)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                },
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);

            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { material };
            return renderer;
        }

        private static AnimationClip NewFloatClip(
            string name,
            string rendererPath,
            string propertyName,
            float value)
        {
            var clip = new AnimationClip { name = name };
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(
                    rendererPath,
                    typeof(SkinnedMeshRenderer),
                    propertyName),
                AnimationCurve.Constant(0f, 1f, value));
            return clip;
        }

        /// <summary>
        /// The convertible opaque stand-in with a canonical serialized
        /// <c>_ZWrite</c> default, for the conversion-animation fixture that
        /// animates <c>_ZWrite</c> away from its serialized value and back:
        /// the Fade render state keeps the material convertible, and the
        /// untouched z-write keeps the animated-at-default case meaningful.
        /// </summary>
        private static Material VerifiedOpaqueZWriteDefaultMaterial()
        {
            var material = PoiyomiFixtureTestBase
                .CreateVerifiedOpaqueMaterial();
            material.SetFloat("_ZWrite", 1f);
            return material;
        }

        /// <summary>
        /// A non-forced Poiyomi material whose alpha proof is genuinely
        /// texture-backed with a non-identity <c>_MainTex</c> ST: every gate
        /// the attested source requires proven zero (design §3.2) is set
        /// explicitly, mirroring
        /// <c>PoiyomiAlphaTests.NonForcedMainTexNonIdentityStPreservesMappingAndClassifies</c>.
        /// The stand-in's Fade-preset render state keeps the material
        /// convertible instead of AlreadyOpaque.
        /// </summary>
        private static Material TextureBackedNonIdentityStMaterial(
            Texture texture, Vector2 scale, Vector2 offset)
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", Color.white);
            material.SetTexture("_MainTex", texture);
            material.SetTextureScale("_MainTex", scale);
            material.SetTextureOffset("_MainTex", offset);
            material.SetVector("_MainTexPan", Vector4.zero);
            material.SetFloat("_MainTexUV", 0f);
            material.SetFloat("_MainPixelMode", 0f);
            material.SetFloat("_MainTexStochastic", 0f);
            material.SetFloat("_PoiParallax", 0f);
            material.SetFloat("_PoiInternalParallax", 0f);
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            return material;
        }

        private const string UnverifiedPoiyomiTempFolder =
            "Assets/AmuseTests_UnverifiedPoiyomi";

        [Test]
        public void UnverifiedPoiyomi_RefusesConversionEvenWhenShaderNameGranted()
        {
            Material material = null;
            try
            {
                material = NewMaterial(
                    "unverified-poi-granted.shader",
                    PoiyomiMaterialSemantics.PoiyomiToonShaderName,
                    PoiyomiProperties());
                var captured = CaptureAdmittedPoiyomiMaterial(material);
                var granted = new[] { PoiyomiMaterialSemantics.PoiyomiToonShaderName };

                var refusal = ConvertAdmittedMaterialDirect(
                    material,
                    captured,
                    grantedShaderNames: granted,
                    out var opaque,
                    out var detail);

                Assert.That(refusal, Is.EqualTo(AlphaSeparationSlotRefusal.OpaqueConversionRefused));
                Assert.That(detail, Does.StartWith("SourceIdentity."));
                Assert.That(opaque, Is.Null);
            }
            finally
            {
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }

                if (AssetDatabase.IsValidFolder(UnverifiedPoiyomiTempFolder))
                {
                    AssetDatabase.DeleteAsset(UnverifiedPoiyomiTempFolder);
                }
            }
        }

        // --- Falsifier: a preparation pass that leaves an unproven
        // anisotropic slot silent records no refusal, so the console
        // never names the acceptance hint that would widen the proof. ---

        /// <summary>
        /// A resolved slot whose proof sampling is anisotropic under the
        /// conservative desktop policy proves no triangle, so its plan
        /// stays unchanged and the opaque-candidate gate would return
        /// before the candidate loop could report any cause. The
        /// preparation pass must evaluate such unproven slots before that
        /// gate and record the exact refusal once per slot.
        /// </summary>
        [Test]
        public void UnchangedSlotWithAnisotropicSampling_RecordsAnisotropyDifferencesRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE anisotropy refusal candidate");
            Mesh mesh = null;
            Material material = null;
            try
            {
                // The opt-in component on the avatar root is the pass's
                // trigger: without it the barrier returns before any
                // renderer is observed. Desktop acceptance is revoked, so
                // the build holds the conservative desktop policy.
                var optimizer = root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var optSerialized = new SerializedObject(optimizer);
                optSerialized.FindProperty("_acceptDesktopAnisotropyDifferences")
                    .boolValue = false;
                optSerialized.ApplyModifiedPropertiesWithoutUndo();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);

                // The mixed half field imports at authored level one, so
                // the conservative desktop policy projects an anisotropic
                // proof sampling and every triangle stays unproven.
                AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
                var mixed = AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "aniso_refusal_tex",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels());
                mesh = AmusePlatformFinishPluginTests.MixedHalfMesh();
                material = SampledAlphaMaterial(mixed);

                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                // Forced On quality: the refusal must ride the captured
                // policy, never the editor's quality mode.
                UnityEngine.QualitySettings.anisotropicFiltering =
                    UnityEngine.AnisotropicFiltering.ForceEnable;

                var context = AvatarProcessor.ProcessAvatar(
                    root, PreparationTestPlatform.Instance);
                context.GetState<AmusePlatformFinishState>()
                    .AnimatorBindings =
                    GenericPlatformAnimatorBindings.Instance;
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    VerifiedPoiyomiTestSeams.SelectVerifiedFixtureRequest,
                    VerifiedPoiyomiTestSeams.CaptureVerifiedFixtureMaterials,
                    VerifiedPoiyomiTestSeams.VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.AnisotropyDifferences),
                    Is.EqualTo(1),
                    "an unproven slot under conservative anisotropic " +
                    "sampling must record the AnisotropyDifferences refusal");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, null);
                UnityEngine.Object.DestroyImmediate(root);
                if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
                if (material != null)
                {
                    UnityEngine.Object.DestroyImmediate(material);
                }
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// The verified Poiyomi stand-in material bound to one main
        /// texture, with the force-opaque and mask-mode switches off, so
        /// the proof reads the texture's own alpha field.
        /// </summary>
        private static Material SampledAlphaMaterial(Texture2D mainTex)
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetTexture("_MainTex", mainTex);
            material.SetTextureScale("_MainTex", Vector2.one);
            material.SetTextureOffset("_MainTex", Vector2.zero);
            return material;
        }

        private static Material NewMaterial(
            string fileName,
            string shaderName,
            string properties)
        {
            if (!AssetDatabase.IsValidFolder(UnverifiedPoiyomiTempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_UnverifiedPoiyomi");
            }

            var path = UnverifiedPoiyomiTempFolder + "/" + fileName;
            var shader = TestShaderWriter.WriteStandInShader(
                path, shaderName, properties);
            return new Material(shader);
        }

        private static CapturedAlphaMaterial CaptureAdmittedPoiyomiMaterial(
            Material material)
        {
            var request = MaterialEvidenceRequest.Combine(
                PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                PoiyomiOpaqueConversion.ConversionEvidenceRequest);
            var inputs = new[]
            {
                new MaterialEvidenceCaptureInput(
                    material,
                    request)
            };
            var evidence = UnityMaterialEvidenceCapture.Capture(
                inputs, AlphaPolicyBounds.Inert);
            return new CapturedAlphaMaterial(
                CapturedAlphaMaterialFamily.Poiyomi,
                evidence[0],
                default,
                null,
                materialPath: material != null
                    ? AssetDatabase.GetAssetPath(material)
                    : null,
                materialName: material != null ? material.name : null,
                shaderName: material != null && material.shader != null
                    ? material.shader.name
                    : null);
        }

        private static AlphaSeparationSlotRefusal ConvertAdmittedMaterialDirect(
            Material live,
            CapturedAlphaMaterial captured,
            IReadOnlyCollection<string> grantedShaderNames,
            out Material opaque,
            out string detail)
        {
            return AlphaSeparationMaterialConverter.ConvertAdmittedMaterial(
                captured,
                live,
                Array.Empty<(CapturedFloatBinding, AnimatedPropertyRef)>(),
                Array.Empty<string>(),
                preparedOpaque: null,
                poiyomiConversion: null,
                lilToonConversion: null,
                allowDepthTestChange: false,
                grantedShaderNames: grantedShaderNames,
                out opaque,
                out _,
                out _,
                out detail);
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
        _AlphaMask (""Mask"", 2D) = ""white"" {}
        _AlphaMaskPan (""Pan"", Vector) = (0,0,0,0)
        _AlphaMaskUV (""UV"", Float) = 0
        _Cutoff (""Cutoff"", Range(0,1)) = 0.5
        _MipLevelRule (""Rule"", Float) = 0
        _MainVertexColoringEnabled (""Vertex"", Float) = 0
        _MainTexUV (""UV"", Float) = 0
        _MainTexPan (""Pan"", Vector) = (0,0,0,0)
        _MainPixelMode (""Pixel"", Float) = 0
        _MainTexStochastic (""Stochastic"", Float) = 0";
        }

        /// <summary>
        /// A material carrying every one of the canonical Opaque recipe's
        /// facts, so conversion classifies it AlreadyOpaque: a successful
        /// no-op that maps the source to itself and creates no clone.
        /// </summary>
        private static Material CanonicalOpaqueMaterial()
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            foreach (var (property, value) in PoiyomiOpaqueConversion
                         .CanonicalOpaqueProperties)
            {
                material.SetFloat(property, value);
            }

            material.renderQueue =
                PoiyomiOpaqueConversion.CanonicalOpaqueRenderQueue;
            material.SetOverrideTag(
                PoiyomiOpaqueConversion.RenderTypeTagName,
                PoiyomiOpaqueConversion.CanonicalOpaqueRenderType);
            return material;
        }

        private static HostLifecycleFacts SupportedFacts()
        {
            return new HostLifecycleFacts(
                "2022.3.22f1",
                "1.14.4",
                "3.10.4",
                "3.10.4",
                WellKnownPlatforms.VRChatAvatar30,
                AmuseBuildPath.NonPlayNdmfBuild,
                hasAssetSaver: true,
                hasAssetContainer: true,
                hasObjectRegistry: true,
                hasErrorReport: true);
        }

        private sealed class PreparationTestPlatform : INDMFPlatformProvider
        {
            internal static readonly PreparationTestPlatform Instance =
                new PreparationTestPlatform();

            public string QualifiedName =>
                "com.alrauna.amuse.tests.alpha-separation-preparation";
            public string DisplayName => "AMUSE alpha separation preparation";
        }
    }
}