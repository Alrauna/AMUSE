using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

[assembly: ExportsPlugin(typeof(
    Alrauna.Amuse.Tests.Editor.Build
        .TransientUnlockTransformationTests
        .TransientUnlockTransformationTestPlugin))]

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Transformation inside the unlock window: the full production pass
    /// sequence on an apply-capable platform, with the swap-in placed
    /// before capture. Every case drives the real barrier, the real apply
    /// pass, and the real window close, substituting only the verified
    /// fixture seams and the consent presenter. No build path consults
    /// or calls the vendor.
    /// </summary>
    /// <remarks>
    /// Stand-in locked pairs stay by design (2026-11-10). These tests prove
    /// the unlock window mechanics, not the identity of the original. Every
    /// test that keeps a stand-in pair sets
    /// <see cref="TransientUnlockTestKnobs.OriginalAttestation"/> to an
    /// explicit always-true stub. The gated real-lock tests prove identity.
    /// </remarks>
    public sealed class TransientUnlockTransformationTests
    {
        private readonly TestTransientScope _scope =
            new TestTransientScope(allowDestroyingAssets: true);
        private Func<BuildTarget> _originalBuildTarget;

        [SetUp]
        public void SetUp()
        {
            // The mirror runs the atlas pass behind the barrier. The
            // exact-count assertions below hold only when the target
            // gate stays quiet, so every test pins the Windows desktop
            // target. This holds whether or not a fixture turns
            // atlasing on. The editor active target differs between
            // machines.
            _originalBuildTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            TransientUnlockTestKnobs.Reset();
            TransientUnlockTransformationTestPlugin.ResetProbeState();
            TransientUnlockTestLifecycle.DeleteTempFolder();
            AssetDatabase.Refresh();
            TransientUnlockTestKnobs.DisableAaoForFixture();
            TransientUnlockTestLifecycle.OpenFixtureScene();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalBuildTarget;
            TransientUnlockTestKnobs.RestoreAaoAfterFixture();
            _scope.TearDown();
            TransientUnlockTestLifecycle.DiscardFixtureScene();
            TransientUnlockTestKnobs.Reset();
            TransientUnlockTransformationTestPlugin.ResetProbeState();
            TransientUnlockTestLifecycle.DeleteTempFolder();
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null)
            {
                _scope.Track(obj);
            }

            return obj;
        }

        /// <summary>
        /// The verified opaque Poiyomi stand-in the apply fixtures use: an
        /// unlocked, schema-complete material whose conversion produces
        /// the real canonical opaque clone. The stand-in's Fade-preset
        /// render state keeps it convertible instead of AlreadyOpaque.
        /// </summary>
        private static Material VerifiedOpaqueFixtureMaterial()
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            return material;
        }

        /// <summary>
        /// The increment's core proof: the locked slot reaches the
        /// pipeline as its unlocked clone, so capture reads U, the
        /// frontend computes semantics from the full property table, the
        /// canonical opaque derives from U, and apply performs its single
        /// mutation sequence on the unlocked world. First observed green
        /// only after the capture carried the swapped view; against the
        /// pre-increment capture it refused the renderer by name, which
        /// the report records with the probe evidence. The build path
        /// parameter proves the same reversion contract on both paths:
        /// no build path locks through the vendor, and the canonical
        /// output ships in its unlocked form on both.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void UnlockedSlotRunsTheWholePipelineInsideTheWindow(
            bool applyOnPlay)
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            TransientUnlockTestKnobs.BuildPath = applyOnPlay
                ? AmuseBuildPath.ApplyOnPlay
                : AmuseBuildPath.NonPlayNdmfBuild;

            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE pipeline window fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "PipelineCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            var lockedShaderBefore = locked.shader;
            var lockedFlagBefore = locked.GetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName);

            Material unlockedClone = null;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                unlockedClone = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards: the fixture must have exercised the whole
            // path, or the assertions below prove nothing.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(unlockedClone, Is.Not.Null,
                "the swapped pair must hold its unlocked clone at close");
            Assert.That(
                TransientUnlockTransformationTestPlugin.ConsentSubjectsSeen,
                Is.Empty,
                "the attested window combination must run without a " +
                "per-build consent dialog");
            Assert.That(locked, Is.Not.Null,
                "the locked original must survive untouched");
            Assert.That(locked.shader, Is.EqualTo(lockedShaderBefore),
                "the locked original keeps its locked stand-in shader");
            Assert.That(locked.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName),
                Is.EqualTo(lockedFlagBefore),
                "the locked original keeps its lock flag at the locked " +
                "stand-in form");

            // The pipeline ran on the unlocked world.
            Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                "the renderer must analyze: after the swap-in its only " +
                "slot holds an unlocked material");
            Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                "a swapped renderer carries no renderer refusal");
            Assert.That(state.Separation, Is.Not.Null,
                "the unlocked slot must be prepared");
            Assert.That(state.Separation.CreatedClones, Has.Count.EqualTo(1),
                "the canonical opaque must derive from U through the " +
                "existing per-family conversion");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1),
                "apply must perform its single mutation sequence");
            Assert.That(
                state.Separation.OpaqueBySource.ContainsKey(locked),
                Is.False,
                "the canonical opaque derives from U, never from L");
            var canonical = state.Separation.OpaqueBySource[unlockedClone];
            Assert.That(canonical, Is.Not.Null,
                "the canonical opaque is keyed by U");

            // The shipped slot carries apply's recorded write. The close
            // pass re-asserts apply's finalization slot write for a
            // transformed pair, so the canonical material derived from U
            // ships and the slot agrees with the committed curve. The
            // named wrong implementation is a close pass that
            // unconditionally re-asserts the re-locked clone, which
            // overwrites apply's canonical write after the phase-end
            // rebind applied the authored clip's stale t=0 value.
            var shipped = renderer.sharedMaterials[0];
            Assert.That(shipped, Is.EqualTo(canonical),
                "the transformed slot ships apply's recorded write");
            Assert.That(shipped, Is.Not.EqualTo(locked),
                "the locked original must not ship");
            Assert.That(shipped, Is.Not.EqualTo(unlockedClone),
                "the transformed slot does not ship the unlocked clone");
            Assert.That(TransientUnlockTestKnobs.Window.OpenPairs,
                Is.Empty, "a completed build holds zero open pairs");

            // The canonical output's lock state at the end of the build
            // is the same on every path: the close ships the canonical
            // output in its unlocked form, and the lock tool's own SDK
            // preprocess stage is what locks it after NDMF.
            var flagName =
                LockedMaterialIdentity.OptimizerEnabledPropertyName;
            Assert.That(canonical.shader.name, Does.Not.StartWith(
                    LockedMaterialIdentity.LockedShaderNamePrefix),
                "the close must leave the Poiyomi canonical output in " +
                "its unlocked form on every path");
            Assert.That(canonical.GetFloat(flagName),
                Is.EqualTo(0f),
                "the close must leave the canonical lock flag at the " +
                "unlocked zero");

            // The material-swap animation follows the transformation: the
            // committed curve references the canonical material derived
            // from U, through the L to U mapping composed with the
            // existing canonical mapping.
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the material swap");
            Assert.That(curveMaterials, Has.All.EqualTo(canonical),
                "curve maps L to U and then U to the canonical " +
                "through the existing rewrite machinery");
        }

        /// <summary>
        /// A build admits a locked material and opens the window with no
        /// vendor presence anywhere: the gate consults no vendor answer,
        /// and the restore runs the in-memory reconstruction. Falsified
        /// by any wiring that consults a vendor readiness answer before
        /// the window opens, which shut the window on a machine without
        /// the vendor.
        /// </summary>
        [Test]
        public void
            NonPlayPathAdmitsLockedMaterialAndOpensTheWindowWithoutVendor()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            TransientUnlockTestKnobs.BuildPath =
                AmuseBuildPath.NonPlayNdmfBuild;

            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE vendorless non-play fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "VendorlessCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var lockedShaderBefore = locked.shader;
            var lockedFlagBefore = locked.GetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName);
            TransientUnlockWindowState windowAtApply = null;
            var openPairsAtApply = 0;
            var slottedShaderAtApply = "";
            var slottedFlagAtApply = 1f;
            TransientUnlockTestKnobs.BeforeApply = context =>
            {
                windowAtApply = context
                    .GetState<TransientUnlockWindowState>();
                // Values, not live references: the apply pass writes the
                // canonical into the slot and the close pass drains the
                // window, so only this pre-apply snapshot proves the
                // open window's shape right after the swap-in.
                openPairsAtApply = windowAtApply.OpenPairs.Count;
                var slotted = renderer.sharedMaterials[0];
                slottedShaderAtApply = slotted.shader.name;
                slottedFlagAtApply = slotted.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName);
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);

            // No-op guards: the barrier and the close must have run.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);

            // The window opened without any vendor presence: the gate
            // never consulted the unresolvable seam, and the restore
            // ran no vendor call.
            Assert.That(windowAtApply, Is.Not.Null,
                "the pre-apply hook must observe the window state");
            Assert.That(windowAtApply.ConsentGranted, Is.True,
                "the non-play path must grant the window without a " +
                "vendor");
            Assert.That(openPairsAtApply, Is.EqualTo(1),
                "the locked material must be admitted and the window " +
                "must open");

            // The slot took the reconstructed clone while the window was
            // open, and the locked original stayed untouched.
            Assert.That(slottedShaderAtApply,
                Is.EqualTo("Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"),
                "the reconstruction must rebind the recorded original " +
                "shader");
            Assert.That(slottedFlagAtApply, Is.EqualTo(0f),
                "the reconstruction must clear the optimizer flag");
            Assert.That(locked.shader, Is.EqualTo(lockedShaderBefore),
                "the locked original keeps its locked stand-in shader");
            Assert.That(locked.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName),
                Is.EqualTo(lockedFlagBefore),
                "the locked original keeps its lock flag at the locked " +
                "stand-in form");

            // The renderer pre-check admitted the renderer, and the
            // whole cycle ran without any vendor presence.
        }

        /// <summary>
        /// F4. A mixed closed set degrades per slot: the member whose
        /// unlock fails keeps its original material while the sibling slot
        /// still optimizes. The named wrong implementation refuses the
        /// whole renderer on one member's failure, which kills the
        /// sibling's applied write.
        /// </summary>
        [Test]
        public void AMixedClosedSetDegradesPerSlot()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE mixed closed set fixture"));
            var failing = Track(
                TransientUnlockTestLifecycle.LockedMaterial("MismatchCape"));
            // The scripted vendor restore mode is superseded: the restore
            // is the in-memory reconstruction, so this member fails for
            // real through an unresolvable recorded GUID.
            failing.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                "0123456789abcdef0123456789abcdef");
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.TwoSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, failing, sibling));

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards.
            Assert.That(
                state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockRestoreMismatch),
                Is.EqualTo(1),
                "the failing member must take the named slot refusal");
            Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                "the renderer must still analyze");
            Assert.That(state.Separation, Is.Not.Null,
                "the sibling slot must still be prepared");

            // The failing member keeps its original material.
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(failing),
                "the failing member keeps its original locked material");

            // The sibling slot still optimizes.
            Assert.That(renderer.sharedMaterials[1],
                Is.EqualTo(state.Separation.OpaqueBySource[sibling]),
                "the sibling slot must still optimize");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1),
                "the sibling's applied write must survive one member's " +
                "failure");
            Assert.That(
                state.Separation.OpaqueBySource.ContainsKey(failing),
                Is.False,
                "the failing member never converts");
        }

        /// <summary>
        /// The restore-mismatch refusal reaches the NDMF console as the
        /// broken fact, not the bare cause name: the entry for a member
        /// that failed verification through an unresolvable recorded GUID
        /// renders the refusal sentence of the restore itself, because
        /// the restore detail is the sentence of the first broken step
        /// (A8.2). The unresolvable GUID is that first broken step for
        /// this shape.
        /// </summary>
        [Test]
        public void
            TransientUnlockRestoreMismatchEntryCarriesTheMismatchFact()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE mismatch report fixture"));
            var failing = Track(
                TransientUnlockTestLifecycle.LockedMaterial("ReportCape"));
            // The member fails verification for real: the recorded
            // original shader GUID resolves to no asset.
            failing.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                "0123456789abcdef0123456789abcdef");
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.TwoSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, failing, sibling));

            AmusePlatformFinishState state = null;
            var errors = ErrorReport.CaptureErrors(() =>
            {
                state = AvatarProcessor.ProcessAvatar(
                        root,
                        TransientUnlockTransformationTestPlugin
                            .PlatformInstance)
                    .GetState<AmusePlatformFinishState>();
            });

            // The scenario held: the restore failed and the named slot
            // refusal was recorded.
            Assert.That(state, Is.Not.Null,
                "the build must complete with the refused slot");
            Assert.That(
                state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockRestoreMismatch),
                Is.EqualTo(1),
                "the failing member must take the named slot refusal");

            var mismatchReports = new List<ErrorContext>();
            foreach (var entry in errors)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey ==
                    "amuse.slotSeparation" +
                    ".TransientUnlockRestoreMismatch")
                {
                    mismatchReports.Add(entry);
                }
            }

            Assert.That(
                mismatchReports, Has.Count.EqualTo(1),
                "NDMF console must receive exactly one " +
                "restore-mismatch report");
            var message = mismatchReports[0].TheError.ToMessage();
            Assert.That(message, Does.Contain(renderer.gameObject.name));
            Assert.That(message, Does.Contain("slot 0"));
            Assert.That(message, Does.Contain(
                    "the recorded original shader GUID does not " +
                    "resolve to a shader asset"),
                "the console description must carry the broken fact, " +
                "not the bare cause name");
        }

        /// <summary>
        /// F5. Suffixed clip bindings survive swap-in, transformation, and
        /// the reversion as live. The named wrong implementation renames
        /// a build copy for diagnostics, which orphans every suffixed
        /// binding; the committed float and material-swap assertions kill
        /// it. The close ships the user's own locked original, so every
        /// committed reference resolves against L again.
        /// </summary>
        [Test]
        public void SuffixedBindingsSurviveSwapInTransformationAndReversion()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE suffixed binding fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedMaterial("ParityCape"));
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.TwoSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked, sibling));
            var clip = TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            // This name adds a rename suffix to a presence-only property.
            TransientUnlockTestLifecycle.AddSuffixedFloatBinding(
                clip, root, renderer, "material._EmissionMap_ParityCape", 2f);

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards: the transformation ran and the non-play
            // close called no vendor.
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1),
                "the sibling slot must still optimize");
            Assert.That(renderer.sharedMaterials[1],
                Is.EqualTo(state.Separation.OpaqueBySource[sibling]),
                "the sibling slot must carry its canonical result");

            // The close reverts the pair, so the locked original ships
            // under its own exact name.
            var shipped = renderer.sharedMaterials[0];
            Assert.That(shipped, Is.EqualTo(locked),
                "the close reverts the pair, so the locked original " +
                "ships");
            Assert.That(shipped.name, Is.EqualTo("ParityCape"),
                "the shipped original keeps its exact name");

            // The suffixed binding survives the whole cycle: same
            // property, same constant value.
            var committed = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(committed, Is.Not.Null,
                "the committed animator must hold a clip");
            var bodyPath = AnimationUtility.CalculateTransformPath(
                renderer.transform, root.transform);
            var suffixed = AnimationUtility.GetEditorCurve(
                committed,
                EditorCurveBinding.FloatCurve(
                    bodyPath,
                    typeof(SkinnedMeshRenderer),
                    "material._EmissionMap_ParityCape"));
            Assert.That(suffixed, Is.Not.Null,
                "the suffixed binding must survive the cycle");
            Assert.That(suffixed.keys[suffixed.keys.Length - 1].value,
                Is.EqualTo(2f));

            // The material-swap curve references the locked original the
            // build ships, so the animation stays live against the
            // shipped material.
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(committed);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the material swap");
            Assert.That(curveMaterials, Has.All.EqualTo(shipped));

            Assert.That(TransientUnlockTestKnobs.Window.OpenPairs,
                Is.Empty, "a completed build holds zero open pairs");
        }

        /// <summary>
        /// F6. An unlock failure never widens refusal beyond the owning
        /// slot. The named wrong implementation records the restore
        /// mismatch as a renderer refusal, which populates the renderer
        /// buckets this test holds at zero.
        /// </summary>
        [Test]
        public void AnUnlockFailureNeverWidensRefusalBeyondTheOwningSlot()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE slot scoped refusal fixture"));
            var failing = Track(
                TransientUnlockTestLifecycle.LockedMaterial("OwnSlotCape"));
            // The scripted vendor restore mode is superseded: the restore
            // is the in-memory reconstruction, so this member fails for
            // real through an unresolvable recorded GUID.
            failing.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                "0123456789abcdef0123456789abcdef");
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.TwoSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, failing, sibling));

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // The owning slot takes the named refusal, exactly once.
            Assert.That(
                state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockRestoreMismatch),
                Is.EqualTo(1),
                "the owning slot takes the named slot refusal");
            foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason ==
                    AlphaSeparationSlotRefusal
                        .TransientUnlockRestoreMismatch ||
                    reason == AlphaSeparationSlotRefusal.None)
                {
                    continue;
                }

                Assert.That(
                    state.SlotRefusalCount(reason), Is.Zero,
                    "no other slot refusal bucket may fill: got " + reason);
            }

            // The refusal never widens to the renderer.
            Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                "one member's unlock failure must not refuse the " +
                "renderer");
            foreach (RendererAnalysisRefusal reason in Enum.GetValues(
                         typeof(RendererAnalysisRefusal)))
            {
                if (reason == RendererAnalysisRefusal.None)
                {
                    continue;
                }

                Assert.That(
                    state.RendererRefusalCount(reason), Is.Zero,
                    "no renderer refusal bucket may fill: got " + reason);
            }

            // The owning slot keeps its original material and the sibling
            // still optimizes.
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(failing),
                "the owning slot keeps its original locked material");
            Assert.That(renderer.sharedMaterials[1],
                Is.EqualTo(state.Separation.OpaqueBySource[sibling]),
                "the sibling slot must still optimize");
            Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                "the renderer must still analyze");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1),
                "the sibling's applied write must survive");
        }

        /// <summary>
        /// One U per L across slots and closure: a locked material held in
        /// one renderer's slot and a locked material referenced only by
        /// another renderer's clip each get exactly one clone, and the
        /// clip-only reference remaps and transforms with the rest. The
        /// named wrong implementation discovers locked materials from the
        /// slot arrays alone, which leaves the clip-only reference on L,
        /// refuses the referencing slot, and clones nothing for it.
        /// </summary>
        [Test]
        public void AClipOnlyLockedMaterialGetsItsCloneAndRemaps()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE clip only lock fixture"));
            var slotLocked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "SlotCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var clipLocked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "ClipCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var slotRenderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, slotLocked));
            var clipRenderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, sibling));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, clipRenderer, 0, clipLocked);

            Material slotClone = null;
            Material clipClone = null;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var pairs = context
                    .GetState<TransientUnlockWindowState>().OpenPairs;
                slotClone = pairs[0].UnlockedClone;
                clipClone = pairs[1].UnlockedClone;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards: two locked materials, exactly two clones.
            Assert.That(slotClone, Is.Not.Null,
                "the slot-held locked material gets its clone");
            Assert.That(clipClone, Is.Not.Null,
                "a locked material referenced only by clips gets its " +
                "own clone");

            // Both renderers analyze and both slots optimize.
            Assert.That(state.AnalyzedRendererCount, Is.EqualTo(2),
                "the swapped world analyzes everywhere");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(2),
                "both renderers take their applied write");
            Assert.That(
                state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockRestoreMismatch),
                Is.Zero, "both restores verified");

            // The clip-only reference remapped to the same one U, and the
            // transformation then mapped it to the canonical of U.
            var committed = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(committed, Is.Not.Null,
                "the committed animator must hold a clip");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(committed);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the clip-only swap");
            Assert.That(curveMaterials, Has.All.EqualTo(
                    state.Separation.OpaqueBySource[clipClone]),
                "the clip-only reference rides the same L to U mapping " +
                "and then the canonical mapping");
            Assert.That(slotRenderer.sharedMaterials[0],
                Is.EqualTo(state.Separation.OpaqueBySource[slotClone]),
                "the slot-held reference ships the canonical of its own " +
                "clone");
            Assert.That(clipRenderer.sharedMaterials[0],
                Is.EqualTo(state.Separation.OpaqueBySource[sibling]),
                "the referencing renderer's live slot carries apply's " +
                "recorded write");
        }

        /// <summary>
        /// The eligibility gate must see the same material universe as
        /// the consent-subject scan: a locked material whose only
        /// reference is a swap-curve keyframe makes the window eligible,
        /// so the documented clip-only unlock can fire. Scanning the
        /// slot arrays alone leaves the window closed for exactly this
        /// avatar, and the swap-in then no-ops on the ungranted consent.
        /// </summary>
        [Test]
        public void LockedMaterialReferencedOnlyByAClipMakesTheWindowEligible()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE clip only eligibility fixture"));
            var clipLocked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "ClipEligibilityCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var sibling = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var clipRenderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, sibling));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, clipRenderer, 0, clipLocked);

            Material clipClone = null;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var pairs = context
                    .GetState<TransientUnlockWindowState>().OpenPairs;
                clipClone = pairs.Count > 0
                    ? pairs[0].UnlockedClone
                    : null;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var window = context.GetState<TransientUnlockWindowState>();

            Assert.That(window.ConsentGranted, Is.True,
                "a locked material referenced only by a swap curve must " +
                "make the window eligible");
            Assert.That(clipClone, Is.Not.Null,
                "the granted window opens the documented clip-only " +
                "unlock");
        }

        /// <summary>
        /// Apply sweeps an output when no surviving slot uses it. The
        /// swept output must not touch the pair: the close reverts the
        /// untransformed pair to L through the primary reversion, with
        /// no vendor anywhere.
        /// </summary>
        [Test]
        public void ASweptCanonicalOutputStillRevertsThePairToL()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            TransientUnlockTestKnobs.BuildPath =
                AmuseBuildPath.ApplyOnPlay;

            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE swept output fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "SweptOutputCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var sourceMesh = Track(
                TransientUnlockTestLifecycle.OneSlotMesh());
            var replacementMesh = Track(
                TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer = Track(
                TransientUnlockTestLifecycle.AddRenderer(
                    root, sourceMesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            var lockedShaderBefore = locked.shader;

            Material unlockedClone = null;
            Material canonicalOutput = null;
            var outputPrepared = false;
            TransientUnlockTestKnobs.BeforeApply = context =>
            {
                unlockedClone = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
                var state = context
                    .GetState<AmusePlatformFinishState>();
                canonicalOutput =
                    state.Separation.OpaqueBySource[unlockedClone];
                outputPrepared = canonicalOutput != null &&
                    canonicalOutput != unlockedClone;
                renderer.sharedMesh = replacementMesh;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var finishState = context.GetState<AmusePlatformFinishState>();

            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(outputPrepared, Is.True,
                "preparation must create C before the mesh changes");
            Assert.That(finishState.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .RendererChangedSincePreparation),
                Is.EqualTo(1),
                "apply must refuse the changed renderer");
            Assert.That(finishState.AppliedRendererCount, Is.Zero,
                "apply must not write a renderer after that refusal");
            Assert.That(canonicalOutput == null, Is.True,
                "the unreferenced output C must be swept before close");
            Assert.That(renderer.sharedMesh == replacementMesh, Is.True,
                "close must preserve the mesh that replaced the prepared mesh");
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the untransformed pair reverts to the locked original");
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            Assert.That(TransientUnlockTestLifecycle.CurveMaterials(clip), Has.All.EqualTo(locked),
                "the committed references return to L after the " +
                "reversion");
            Assert.That(unlockedClone == null, Is.True,
                "the reverted pair's clone is destroyed after the " +
                "inversion");
            Assert.That(finishState.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.Zero,
                "a swept output must not name a retention");
            Assert.That(TransientUnlockTestKnobs.Window.OpenPairs,
                Is.Empty);
            Assert.That(locked.shader, Is.EqualTo(lockedShaderBefore));
        }

        /// <summary>
        /// The retention case on an Apply on Play build. The committed
        /// graph is unavailable to the close pass, so the close cannot
        /// prove the committed-curve inversion complete. The
        /// transformation's shipped state survives: the slot keeps the
        /// canonical write, the clone stays alive because the committed
        /// curve may still name it, and the retention is named once for
        /// the affected slot. The named wrong implementation is the
        /// close that destroys the clone anyway: a destroyed material
        /// that a committed curve still references would serialize as a
        /// missing reference.
        /// </summary>
        [Test]
        public void
            APlayPathCloseThatCannotProveTheCurveInversionRetainsTheClone()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            TransientUnlockTestKnobs.BuildPath =
                AmuseBuildPath.ApplyOnPlay;

            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE retained copies fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "RetainedCopiesCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            var lockedShaderBefore = locked.shader;

            Material unlockedClone = null;
            Material canonicalOutput = null;
            var canonicalDistinct = false;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                unlockedClone = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
                canonicalOutput = context
                    .GetState<AmusePlatformFinishState>()
                    .Separation.OpaqueBySource[unlockedClone];
                canonicalDistinct = canonicalOutput != null &&
                    canonicalOutput != unlockedClone;
                // The committed graph is unavailable to the close pass:
                // no host bindings were retained, so no curve inversion
                // can be proven complete.
                context.GetState<AmusePlatformFinishState>()
                    .AnimatorBindings = null;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards: the fixture must have exercised the real
            // barrier, the real transformation, and the real close, or
            // the assertions below prove nothing.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(unlockedClone, Is.Not.Null,
                "the swapped pair must hold its unlocked clone at " +
                "close");
            Assert.That(canonicalDistinct, Is.True,
                "the fixture must produce a distinct generated output " +
                "separate from U");
            Assert.That(state.Separation, Is.Not.Null,
                "the unlocked slot must be prepared");
            Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                "the renderer must analyze on the swapped world");
            Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                "a swapped renderer carries no renderer refusal");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1),
                "apply must perform its single mutation sequence and " +
                "write the canonical into the slot");

            // The transformation's shipped state survives the close even
            // though the committed graph could not be enumerated: the
            // reversion inverts exactly its own substitution, and the
            // slot holds apply's canonical write, not the clone.
            Assert.That(renderer.sharedMaterials[0],
                Is.EqualTo(canonicalOutput),
                "the transformed slot keeps apply's recorded write " +
                "even when the committed graph cannot be enumerated");

            // The committed curve was never proven invertible, so the
            // close cannot know what it names. It names the shipped
            // canonical, and the clone stays alive only because the
            // close cannot prove otherwise.
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the material swap");
            Assert.That(curveMaterials, Has.All.EqualTo(canonicalOutput),
                "the unproven committed curve still names the shipped " +
                "canonical output");

            // The clone stays alive with Unity equality: a destroyed
            // but referenced material would serialize as a missing
            // reference.
            Assert.That(unlockedClone == null, Is.False,
                "the close must keep the clone alive when the committed " +
                "graph cannot be enumerated");

            // The named outcome: the retention named once, and a
            // drained window.
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.EqualTo(1),
                "the retention of the clone is named once for the " +
                "affected slot, never silent");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Has.Count.EqualTo(1),
                "the retained pair stays in the window until a close " +
                "can prove the inversion");
            Assert.That(locked.shader, Is.EqualTo(lockedShaderBefore),
                "the locked original keeps its locked stand-in shader");
        }

        /// <summary>
        /// The close-time graph enumeration is an avatar refusal surface:
        /// when the close cannot enumerate the committed graph through the
        /// null-bindings sentinel, the retention it names must also reach
        /// the NDMF console as one avatar-scoped entry. The named wrong
        /// implementation is the close that retains the clone and names
        /// only the per-slot retention, leaving the avatar refusal
        /// unreported.
        /// </summary>
        [Test]
        public void CloseTimeGraphRefusalReportsOneAvatarEntry()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE close refusal report fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "CloseRefusalReportCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            Material unlockedClone = null;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                unlockedClone = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
                // The committed graph is unavailable to the close pass:
                // no host bindings were retained, so the close hits its
                // null-bindings sentinel.
                context.GetState<AmusePlatformFinishState>()
                    .AnimatorBindings = null;
            };

            AmusePlatformFinishState state = null;
            var errors = ErrorReport.CaptureErrors(() =>
            {
                state = AvatarProcessor.ProcessAvatar(
                        root,
                        TransientUnlockTransformationTestPlugin
                            .PlatformInstance)
                    .GetState<AmusePlatformFinishState>();
            });

            // No-op guards: the fixture must have exercised the real
            // barrier, the real transformation, and the real close, or
            // the assertions below prove nothing.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(unlockedClone, Is.Not.Null,
                "the swapped pair must hold its unlocked clone at " +
                "close");

            // The close retained the pair: the clone stays alive and the
            // retention is named once for the affected slot.
            Assert.That(unlockedClone == null, Is.False,
                "the close must keep the clone alive when the committed " +
                "graph cannot be enumerated");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.EqualTo(1),
                "the retention of the clone is named once for the " +
                "affected slot");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Has.Count.EqualTo(1),
                "the retained pair stays in the window until a close " +
                "can prove the inversion");

            // The avatar refusal the close hit is named on the console:
            // exactly one avatar-scoped entry.
            var avatarReports = new List<ErrorContext>();
            foreach (var entry in errors)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey.StartsWith("amuse.avatar."))
                {
                    avatarReports.Add(entry);
                }
            }

            Assert.That(
                avatarReports, Has.Count.EqualTo(1),
                "NDMF console must receive exactly one avatar-scoped " +
                "report for the close-time graph refusal");
        }

        /// <summary>
        /// The slot-less pair disposition, pinned on both close paths. A
        /// pair whose every swap failed records no slots, so the
        /// retention has no slot or renderer scope to name. On the
        /// refusal-driven path the close emits exactly the one
        /// avatar-scoped entry for the unproven graph, zero
        /// slot-separation retention entries, and keeps the pair open.
        /// On the proven path the clone is destroyed and the pair
        /// leaves the window with zero close entries. The build's
        /// informational summary is the only other report on both
        /// paths. Spec D6 decided doc-only.
        /// </summary>
        [Test]
        [TestCase(false)]
        [TestCase(true)]
        public void SlotLessPairDispositionIsPinned(bool retentionPath)
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            // Characterization: pins today's slot-less pair disposition. Spec D6 decided doc-only.
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE slot-less pair fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedMaterial(
                    "SlotLessCape"));
            var opaque = Track(VerifiedOpaqueFixtureMaterial());
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, opaque));
            // The swap clip names the material the slot already holds,
            // so the pipeline runs its real capture and apply while the
            // swap-in recognizes no locked identity and opens no pair.
            // The test then opens the pair through the window's own
            // OpenPair factory and performs no slot swaps, the direct
            // form of the swap-in's SwapSlot false path.
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, opaque);

            var pairAtClose =
                default(TransientUnlockWindowState.SwappedPair);
            var cloneAtClose = default(Material);
            var slotCountAtClose = -1;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var window = context
                    .GetState<TransientUnlockWindowState>();
                pairAtClose = window.OpenPair(locked);
                pairAtClose.UnlockedClone = Track(
                    UnityEngine.Object.Instantiate(locked));
                cloneAtClose = pairAtClose.UnlockedClone;
                slotCountAtClose = pairAtClose.Slots.Count;
                if (retentionPath)
                {
                    // The committed graph is unavailable to the close
                    // pass: no host bindings were retained, so the close
                    // hits its null-bindings sentinel.
                    context.GetState<AmusePlatformFinishState>()
                        .AnimatorBindings = null;
                }
            };

            AmusePlatformFinishState state = null;
            var errors = ErrorReport.CaptureErrors(() =>
            {
                state = AvatarProcessor.ProcessAvatar(
                        root,
                        TransientUnlockTransformationTestPlugin
                            .PlatformInstance)
                    .GetState<AmusePlatformFinishState>();
            });

            // The observed report keys, so a failure names the entries
            // the build carried instead of a bare count, and the
            // scope-split the assertions read. The plugin reports one
            // informational build summary on every analyzed build, so
            // the close-path counts read against that baseline.
            // The atlas pass runs after the close and reports its own
            // use lines, so the close-path counts leave them out.
            var observedKeys = new List<string>();
            var summaryReports = new List<ErrorContext>();
            var avatarReports = new List<ErrorContext>();
            var slotRetentionReports = new List<ErrorContext>();
            var nonAtlasCount = 0;
            foreach (var entry in errors)
            {
                observedKeys.Add(
                    entry.TheError is SimpleError simple
                        ? simple.TitleKey
                        : entry.TheError?.GetType().Name ?? "null error");
                if (!(entry.TheError is SimpleError keyed))
                {
                    nonAtlasCount++;
                    continue;
                }

                if (!keyed.TitleKey.StartsWith("amuse.atlas."))
                {
                    nonAtlasCount++;
                }

                if (keyed.TitleKey == "amuse.summary.Title")
                {
                    summaryReports.Add(entry);
                }

                if (keyed.TitleKey.StartsWith("amuse.avatar."))
                {
                    avatarReports.Add(entry);
                }

                if (keyed.TitleKey.StartsWith("amuse.slotSeparation."))
                {
                    slotRetentionReports.Add(entry);
                }
            }

            // No-op guards: the fixture must have exercised the real
            // barrier and the real close, and the pair the close saw
            // must have recorded no slots, or the assertions below
            // prove nothing.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(pairAtClose, Is.Not.Null,
                "the fixture must arm one open pair before the close");
            Assert.That(slotCountAtClose, Is.EqualTo(0),
                "the fixture's pair must record no slots");

            if (!retentionPath)
            {
                // The proven path: nothing names the clone, so the close
                // destroys it and drains the window without naming
                // anything. The build's informational summary is the
                // only captured entry.
                Assert.That(summaryReports, Has.Count.EqualTo(1),
                    "the build's informational summary is the " +
                    "baseline entry");
                Assert.That(avatarReports, Is.Empty,
                    "the proven close emits zero avatar entries");
                Assert.That(slotRetentionReports, Is.Empty,
                    "the proven close emits zero slot-separation " +
                    "entries");
                Assert.That(nonAtlasCount, Is.EqualTo(1),
                    "the close emits zero entries: the build carried " +
                    string.Join(", ", observedKeys));
                Assert.That(cloneAtClose == null, Is.True,
                    "the close destroyed the unlocked clone of the " +
                    "slot-less pair");
                Assert.That(
                    TransientUnlockTestKnobs.Window.OpenPairs,
                    Is.Empty,
                    "the destroyed pair left the window");
                return;
            }

            // The retention path: the close cannot prove the inversion,
            // the pair records no slots, so no slot-separation retention
            // entry is emitted and the avatar entry alone names the
            // cause for the whole build.
            Assert.That(
                summaryReports, Has.Count.EqualTo(1),
                "the build's informational summary is the " +
                "baseline entry");
            Assert.That(
                avatarReports, Has.Count.EqualTo(1),
                "the refusal-driven close names the cause for the " +
                "whole build in exactly one avatar-scoped entry");
            Assert.That(
                slotRetentionReports, Is.Empty,
                "a slot-less pair has no slot scope to report " +
                "against, so the retention emits zero " +
                "slot-separation entries");
            Assert.That(nonAtlasCount, Is.EqualTo(2),
                "the avatar entry is the close's whole report over " +
                "the build summary, but the build carried: " +
                string.Join(", ", observedKeys));
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.EqualTo(0),
                "a pair with no slots records no slot refusal");
            Assert.That(cloneAtClose == null, Is.False,
                "the close keeps the clone alive when it cannot " +
                "prove the inversion");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Has.Count.EqualTo(1),
                "the slot-less pair stays in the window: its " +
                "retention is silent by contract");
        }

        /// <summary>
        /// --- Falsifier 5: reporting the avatar refusal in both the
        /// barrier and the close pass. ---
        /// A barrier avatar refusal returns before the swap-in opens
        /// pairs, and the close exits when no pairs exist, so the
        /// close-time report can never duplicate the barrier's entry: the
        /// refused build carries exactly one avatar-scoped entry, the
        /// barrier's. The barrier entry count is asserted as a no-op
        /// guard, so a later change that silences the barrier cannot turn
        /// this test green.
        /// </summary>
        [Test]
        public void ClosePassAddsNoAvatarEntryWhenTheBarrierAlreadyRefused()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE barrier refused close fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "BarrierRefusedCloseCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            var clip = TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            // An animation event lies outside the admitted animation
            // value model. The planted event rides the authored clip,
            // the committed clone drops it, and the structural scan
            // still refuses through the registry provenance (V3, owner
            // decision of 2026-10-25), before the barrier's swap-in
            // can open a pair.
            AnimationUtility.SetAnimationEvents(clip, new[]
            {
                new AnimationEvent
                {
                    time = 0f,
                    functionName = "AmuseFalsifierFixture",
                },
            });

            AmusePlatformFinishState state = null;
            var errors = ErrorReport.CaptureErrors(() =>
            {
                state = AvatarProcessor.ProcessAvatar(
                        root,
                        TransientUnlockTransformationTestPlugin
                            .PlatformInstance)
                    .GetState<AmusePlatformFinishState>();
            });

            // No-op guards: the fixture must have exercised the real
            // barrier, the real transformation, and the real close, or
            // the assertions below prove nothing.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(
                state.AvatarRefusal,
                Is.EqualTo(
                    AvatarAnimationRefusal.AnimationEventPresent),
                "the fixture must refuse avatar-wide at the barrier");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Is.Empty,
                "a barrier-refused build never opens a pair, so the " +
                "close exits before any reporting");

            var avatarReports = new List<ErrorContext>();
            var barrierReports = new List<ErrorContext>();
            foreach (var entry in errors)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey.StartsWith("amuse.avatar."))
                {
                    avatarReports.Add(entry);
                    if (simple.TitleKey ==
                        "amuse.avatar.AnimationEventPresent")
                    {
                        barrierReports.Add(entry);
                    }
                }
            }

            // The no-op guard: the barrier named the cause exactly once.
            Assert.That(
                barrierReports, Has.Count.EqualTo(1),
                "the barrier must report the avatar refusal exactly " +
                "once, or the zero-entry assertion below proves " +
                "nothing");
            Assert.That(
                avatarReports, Has.Count.EqualTo(1),
                "the barrier's avatar entry is the build's only " +
                "avatar-scoped report: the close adds none");
        }

        /// <summary>
        /// The play path close is the reversion close and nothing else:
        /// the vendor is never called, the transformation's shipped state
        /// survives the close untouched, and the window drains. The named
        /// wrong implementation is the superseded close that submitted
        /// the generated output to a re-lock batch on this path.
        /// </summary>
        [Test]
        public void APlayPathCloseNeverCallsTheVendorAndLeavesTheShippedStateAlone()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            TransientUnlockTestKnobs.BuildPath =
                AmuseBuildPath.ApplyOnPlay;

            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE play close purity fixture"));
            var locked = Track(
                TransientUnlockTestLifecycle.LockedConvertibleMaterialWithOriginal(
                    "PurityCape",
                    "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                Track(TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked));
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            Material unlockedClone = null;
            Material canonicalOutput = null;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                unlockedClone = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
                canonicalOutput = context
                    .GetState<AmusePlatformFinishState>()
                    .Separation.OpaqueBySource[unlockedClone];
            };

            var context = AvatarProcessor.ProcessAvatar(
                root,
                TransientUnlockTransformationTestPlugin.PlatformInstance);
            var state = context.GetState<AmusePlatformFinishState>();

            // No-op guards: the fixture must have exercised the real
            // barrier, the real transformation, and the real close.
            Assert.That(
                TransientUnlockTransformationTestPlugin.LastBarrierError,
                Is.Null,
                "the barrier threw: " +
                TransientUnlockTransformationTestPlugin.LastBarrierError);
            Assert.That(
                TransientUnlockTestKnobs.LastCloseError,
                Is.Null,
                "the window close threw: " +
                TransientUnlockTestKnobs.LastCloseError);
            Assert.That(unlockedClone, Is.Not.Null,
                "the swapped pair must hold its unlocked clone at close");
            Assert.That(canonicalOutput, Is.Not.Null,
                "the fixture must produce a generated canonical output");
            Assert.That(canonicalOutput, Is.Not.EqualTo(unlockedClone),
                "the fixture's canonical output must be distinct from U");

            // The transformation's shipped state survives the close: the
            // slot and the committed curve keep the canonical write, and
            // the pair's clone is destroyed after the reversion.
            Assert.That(renderer.sharedMaterials[0],
                Is.EqualTo(canonicalOutput),
                "the transformed slot keeps apply's recorded write");
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the material swap");
            Assert.That(curveMaterials, Has.All.EqualTo(canonicalOutput),
                "the committed curve keeps the canonical write");
            Assert.That(unlockedClone == null, Is.True,
                "the reverted pair's clone is destroyed after the " +
                "reversion");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs, Is.Empty,
                "a completed build holds zero open pairs");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.Zero,
                "a provably inverted reversion retains nothing");
        }


        // --- Test-local platform and plugin --------------------------------

        internal const string TransformationPlatformName =
            "com.alrauna.amuse.tests.transient-unlock-transformation";

        /// <summary>
        /// The apply-capable window platform: the production plugin never
        /// runs here, so the test plugin below is the whole PlatformFinish
        /// phase, in the production order with the production topology.
        /// </summary>
        internal sealed class TransientUnlockTransformationTestPlatform :
            INDMFPlatformProvider
        {
            internal static readonly
                TransientUnlockTransformationTestPlatform Instance =
                new TransientUnlockTransformationTestPlatform();

            public string QualifiedName => TransformationPlatformName;

            public string DisplayName =>
                "AMUSE transient unlock transformation";
        }

        /// <summary>
        /// The full production pass sequence: structural check, then one
        /// animator scope over the bindings capture, the real barrier
        /// (whose swap-in now opens before capture), and the real apply,
        /// then the extension-free window close and the atlas pass. The
        /// seams
        /// substitute the verified fixture family, the consent dialog,
        /// and the original-shader attestation.
        /// </summary>
        [RunsOnPlatforms(TransformationPlatformName)]
        public sealed class TransientUnlockTransformationTestPlugin :
            Plugin<TransientUnlockTransformationTestPlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.transient-unlock-transformation-plugin";

            internal static readonly
                TransientUnlockTransformationTestPlatform PlatformInstance =
                TransientUnlockTransformationTestPlatform.Instance;

            internal static readonly List<string> ConsentSubjectsSeen =
                new List<string>();

            internal static Exception LastBarrierError;

            internal static void ResetProbeState()
            {
                ConsentSubjectsSeen.Clear();
                LastBarrierError = null;
            }

            protected override void Configure()
            {
                var sequence = InPhase(BuildPhase.PlatformFinish);

                sequence.Run(
                    "AMUSE test structural graph check",
                    AmuseStructuralGraphCheck.Execute);

                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner =>
                    {
                        inner.Run(
                            AmusePlatformFinishPlugin.BindingsCapturePassName,
                            AmuseAnimatorBindingsCapture.Execute);
                        inner.Run(
                            AmusePlatformFinishPlugin.BarrierPassName,
                            BarrierPass);
                        inner.Run(
                            AlphaSeparationApply.PassName,
                            ctx => AlphaSeparationApply.Execute(ctx));
                    });

                // The window close mirrors the production topology: an
                // extension-free pass after the animator scope has closed.
                sequence.Run(
                    TransientUnlockWindowClose.PassName, ClosePass);

                // Production pass six. The atlas pass runs extension
                // free after the window close.
                sequence.Run(
                    AtlasPass.PassName,
                    AtlasPass.Execute);

                // Production pass seven. The merge pass runs extension
                // free after the atlas pass.
                sequence.Run(
                    MergePass.PassName,
                    MergePass.Execute);
            }

            private static void BarrierPass(BuildContext context)
            {
                try
                {
                    AmusePlatformFinishPass.Execute(
                        context,
                        TransientUnlockTestLifecycle.SupportedFacts(),
                        VerifiedLilToonTestSeams.SelectVerifiedFixtureRequest,
                        VerifiedLilToonTestSeams.CaptureVerifiedFixtureMaterials,
                        VerifiedLilToonTestSeams.VerifiedAlphaOnly,
                        VerifiedPoiyomiTestSeams.VerifiedConversion,
                        null,
                        subjects =>
                        {
                            ConsentSubjectsSeen.AddRange(subjects);
                            return true;
                        },
                        TransientUnlockTestKnobs.OriginalAttestation);
                    TransientUnlockTestKnobs.BeforeApply?.Invoke(context);
                }
                catch (Exception exception)
                {
                    LastBarrierError = exception;
                    throw;
                }
            }

            private static void ClosePass(BuildContext context)
            {
                try
                {
                    TransientUnlockTestKnobs.BeforeClose?.Invoke(context);
                    TransientUnlockWindowClose.Execute(context);
                    TransientUnlockTestKnobs.Window = context
                        .GetState<TransientUnlockWindowState>();
                }
                catch (Exception exception)
                {
                    TransientUnlockTestKnobs.LastCloseError = exception;
                    throw;
                }
            }
        }
    }
}
