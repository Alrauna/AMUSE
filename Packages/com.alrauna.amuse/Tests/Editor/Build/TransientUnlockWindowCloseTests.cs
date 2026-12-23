using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Tests.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEngine;
using Alrauna.Amuse.Editor.Build;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEditor.Animations;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The window close pass: reference reversion as the only close
    /// outcome on every build path, and the fallback discipline that
    /// inverts the whole swap-in remap before the clone is destroyed.
    /// Every case drives the real pass through the window test
    /// lifecycle with only the falsified seam injected.
    /// </summary>
    /// <remarks>
    /// Stand-in locked pairs stay by design (2026-11-10). These tests prove
    /// the unlock window mechanics, not the identity of the original. Every
    /// test that keeps a stand-in pair sets
    /// <see cref="TransientUnlockTestKnobs.OriginalAttestation"/> to an
    /// explicit always-true stub. The gated real-lock tests prove identity.
    /// </remarks>
    public sealed class TransientUnlockWindowCloseTests
    {
        private readonly TestTransientScope _scope =
            new TestTransientScope(allowDestroyingAssets: true);

        [SetUp]
        public void SetUp()
        {
            TransientUnlockTestKnobs.Reset();
            TransientUnlockTestLifecycle.DeleteTempFolder();
            AssetDatabase.Refresh();
            TransientUnlockTestKnobs.DisableAaoForFixture();
            TransientUnlockTestLifecycle.OpenFixtureScene();
        }

        [TearDown]
        public void TearDown()
        {
            TransientUnlockTestKnobs.RestoreAaoAfterFixture();
            _scope.TearDown();
            TransientUnlockTestLifecycle.DiscardFixtureScene();
            TransientUnlockTestKnobs.Reset();
            TransientUnlockTestLifecycle.DeleteTempFolder();
        }

        private T Track<T>(T obj) where T : Object
        {
            if (obj != null)
            {
                _scope.Track(obj);
            }

            return obj;
        }

        /// <summary>
        /// The primary close outcome: every slot that
        /// held the unlocked clone holds the locked original again, every
        /// committed reference remapped to the clone names L, the clone is
        /// destroyed, and the vendor lock is never called. The
        /// plausible wrong implementation is the close this test
        /// replaced: it submitted U to the vendor, re-locked the clone,
        /// and shipped it, so the vendor-call and slot assertions both
        /// failed before the close changed.
        /// </summary>
        [Test]
        public void CloseRevertsEveryOpenPairToTheLockedOriginal()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE close reversion fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "RevertedCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var cloneRef = default(Object);
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                cloneRef = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            var state = context.GetState<AmusePlatformFinishState>();

            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "every slot that held the unlocked clone holds L after " +
                "the close");
            // Unity destroys the clone natively, so the captured wrapper
            // is fake null: destroyed but not managed null.
            Assert.That(cloneRef == null, Is.True,
                "the close destroys U only after the inversion, and the " +
                "reversion is the primary path");
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the material-swap curve must survive the reversion");
            Assert.That(curveMaterials, Has.All.EqualTo(locked),
                "every committed reference remapped to U names L again");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs, Is.Empty,
                "a build that completes holds zero open pairs");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.Zero,
                "a provably inverted reversion retains nothing");
        }

        /// <summary>
        /// The impostor half of the reversion. A pair whose unlocked
        /// clone already looks locked on its lock flag but still carries
        /// an unlocked shader name must not tempt the close into a vendor
        /// call: the reversion is the primary path, the impostor reverts
        /// to L, and no lock call runs. The wrong implementation this
        /// replaced submitted the impostor to the vendor and shipped the
        /// re-locked clone, so the vendor-call and slot assertions failed
        /// before the close changed.
        /// </summary>
        [Test]
        public void AnAlreadyLockedLookingCloneStillRevertsToTheLockedOriginal()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE impostor pair fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "ImpostorCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var flagName =
                LockedMaterialIdentity.OptimizerEnabledPropertyName;
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var pair = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0];
                // The impostor: flag at one, shader still the unlocked
                // original. The close must not relock it; it reverts.
                pair.UnlockedClone.SetFloat(flagName, 1f);
            };

            AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);

            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the impostor pair reverts to the locked original, so " +
                "no unlocked shader name can ship");
        }

        /// <summary>
        /// The reversion inverts the whole swap-in remap through the
        /// fallback machinery, which is the primary close path now: slot
        /// arrays and every recorded closure reference back to L, and the
        /// clone destroyed only after the inversion. No surviving
        /// reference to the clone remains, no exception escapes, and no
        /// refusal is recorded, because a reverting close needs no vendor.
        /// </summary>
        [Test]
        public void CloseInvertsTheRemapBackToL()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE reversion fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "FallbackCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var cloneRef = default(Object);
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                cloneRef = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            var state = context.GetState<AmusePlatformFinishState>();
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);

            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the reversion puts the original locked material back in " +
                "the slot");
            // Unity destroys the clone natively, so the captured wrapper
            // is fake null: destroyed but not managed null. The Unity
            // equality operator is the check that observes the destroy;
            // NUnit's Is.Null would demand a managed null no destroyed
            // Unity object can ever satisfy.
            Assert.That(cloneRef == null, Is.True,
                "the close destroys the clone only after every " +
                "reference is back on L, so no reference to U survives");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the material-swap curve must survive the reversion");
            Assert.That(curveMaterials, Has.All.EqualTo(locked),
                "no surviving curve reference may point at the clone");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.Zero,
                "a provably inverted reversion retains nothing");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs, Is.Empty);
        }

        /// <summary>
        /// The reversion family, blend-tree coverage. A material swap clip
        /// that lives under a blend tree state is rewritten by the swap-in
        /// through the animation index like any other object curve, so the
        /// reversion must invert it on the committed clips too: every
        /// keyframe back to L, no surviving reference to the clone, and
        /// the clone destroyed only after the inversion.
        /// </summary>
        [Test]
        public void ABlendTreeResidentSwapClipRevertsToL()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE blend tree reversion fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "TreeCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddBlendTreeSwapAnimation(
                root, renderer, 0, locked);

            var cloneRef = default(Object);
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                cloneRef = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0].UnlockedClone;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);

            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the reversion puts the original locked material back in " +
                "the slot");
            Assert.That(cloneRef == null, Is.True,
                "the close destroys the clone, but only after every " +
                "reference is back on L");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the blend-tree-resident material-swap curve must " +
                "survive the reversion");
            Assert.That(curveMaterials, Has.All.EqualTo(locked),
                "no surviving curve reference may point at the clone");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs, Is.Empty);
        }

        /// <summary>
        /// A bindings stand-in whose committed-graph enumeration refuses:
        /// the innate-controller entry carries an override controller,
        /// which is a runtime controller but not an AnimatorController,
        /// so the graph reports an unsupported controller form. This is
        /// the shape the close pass must treat as "a committed curve may
        /// still reference the clone": the fallback cannot prove the
        /// curve inversion complete, so the clone must stay alive, and
        /// the retention must be named.
        /// </summary>
        private sealed class RefusingStubBindings :
            nadena.dev.ndmf.animator.IPlatformAnimatorBindings
        {
            private readonly AnimatorOverrideController controller;

            internal RefusingStubBindings(
                AnimatorOverrideController trackedController)
            {
                controller = trackedController;
            }

            public bool IsSpecialMotion(Motion motion)
            {
                return false;
            }

            public System.Collections.Generic.IEnumerable<
                (object, RuntimeAnimatorController, bool)>
                GetInnateControllers(GameObject root)
            {
                yield return (null, controller, false);
            }

            public void CommitControllers(
                GameObject root,
                System.Collections.Generic.IDictionary<
                    object, RuntimeAnimatorController> controllers)
            {
                throw new System.InvalidOperationException(
                    "the close pass never commits controllers");
            }
        }

        /// <summary>
        /// The third outcome of the close, named. A reverting pair whose
        /// committed-curve inversion cannot be proven complete keeps the
        /// unlocked clone alive, because a destroyed material that a
        /// committed curve still references would serialize as a missing
        /// reference. The named wrong implementation is the close pass
        /// that retains the clone silently: the slot reverts to L and no
        /// record names the retained unlocked reference.
        /// </summary>
        [Test]
        public void AReversionWithoutProvenInversionNamesTheRetainedClone()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE retained clone fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "RetainedCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var cloneRef = default(Object);
            var stub = new RefusingStubBindings(
                Track(new AnimatorOverrideController()));
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var pair = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0];
                cloneRef = pair.UnlockedClone;
                // Replace the retained host bindings after the swap-in,
                // so the close pass's committed-graph enumeration refuses
                // and the curve inversion cannot be proven complete.
                context.GetState<AmusePlatformFinishState>()
                    .AnimatorBindings = stub;
            };

            var context = AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            var state = context.GetState<AmusePlatformFinishState>();
            var clip = TransientUnlockTestLifecycle.CommittedClip(root);

            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");
            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the fallback puts the original locked material back in " +
                "the slot");
            Assert.That(cloneRef == null, Is.False,
                "the close pass must keep the clone alive when a " +
                "committed curve may still reference it");
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Has.Some.EqualTo(cloneRef),
                "the fixture precondition: a committed curve still " +
                "references the clone, which is why the clone stays " +
                "alive");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.EqualTo(1),
                "the retention of the unlocked clone must be named, " +
                "never pass silently");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Has.Count.EqualTo(1),
                "the retained pair stays in the window until a close " +
                "can prove the inversion");
        }

        /// <summary>
        /// A slot the pair never recorded can still name the unlocked
        /// clone. The destroy gate must scan every renderer slot array
        /// under the avatar root, not only the committed curves. When an
        /// unrecorded slot names the clone, the close cannot prove the
        /// inversion complete. The clone stays alive, the retention is
        /// named, and the pair stays open in the window.
        /// </summary>
        [Test]
        public void
            ACloneThatAnUnrecordedSlotNamesIsRetainedAndThePairStaysOpen()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE foreign slot fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "ForeignSlotCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);
            TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);

            var cloneRef = default(Object);
            TransientUnlockTestKnobs.BeforeClose = context =>
            {
                var pair = context
                    .GetState<TransientUnlockWindowState>()
                    .OpenPairs[0];
                cloneRef = pair.UnlockedClone;
                var holder = Track(new GameObject("AMUSE foreign holder"));
                holder.transform.SetParent(root.transform, false);
                var foreignRenderer = holder.AddComponent<MeshRenderer>();
                foreignRenderer.sharedMaterials =
                    new[] { pair.UnlockedClone };
            };

            var context = AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            var state = context.GetState<AmusePlatformFinishState>();

            Assert.That(cloneRef == null, Is.False,
                "the close must keep the clone alive when an " +
                "unrecorded slot still names it");
            Assert.That(state.SlotRefusalCount(
                    AlphaSeparationSlotRefusal
                        .TransientUnlockCloneRetained),
                Is.EqualTo(1),
                "the retention of the clone must be named, never " +
                "pass silently");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs,
                Has.Count.EqualTo(1),
                "the retained pair stays in the window until a close " +
                "can prove the inversion");
        }

        /// <summary>
        /// F13. The locked original is never destroyed; only references
        /// drop, and the clone is the only destroyable side. The named
        /// wrong implementation is a sweep that destroys the original.
        /// </summary>
        [Test]
        public void TheFallbackNeverDestroysTheLockedOriginal()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE fallback survival fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "SurvivorCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var shaderBefore = locked.shader;
            var flagBefore = locked.GetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName);
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);

            AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);

            Assert.That(locked, Is.Not.Null,
                "the fallback is never destroyed");
            Assert.That(locked.shader, Is.EqualTo(shaderBefore),
                "the fallback's shader reference never moves");
            Assert.That(locked.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName),
                Is.EqualTo(flagBefore),
                "the fallback's lock flag never changes");
        }

        /// <summary>
        /// A close pass over an empty window is a counted no-op: the
        /// avatar keeps its materials and the vendor lock is never called.
        /// </summary>
        [Test]
        public void CloseWithoutOpenPairsIsANoOp()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);
            TransientUnlockTestKnobs.SkipSwapIn = true;

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE empty window fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "UncycledCape"));
            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    root, mesh, locked);

            AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);

            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked));
        }

        /// <summary>
        /// The behavior-neutral round trip, and a frozen regression: a
        /// locked material goes in locked and the user's own locked
        /// original ships, with the marker at one, a locked shader name,
        /// its suffixed clip binding still live, and every material that
        /// was never locked untouched. Increment 3 flips the admission
        /// stance; this test must still pass unchanged then, so it
        /// depends only on build outcomes, never on where the swap-in
        /// sits in the pass list.
        /// </summary>
        [Test]
        public void LockedMaterialShipsTheUntouchedLockedOriginal()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE round trip fixture"));
            var body = Track(new GameObject("Body"));
            body.transform.SetParent(root.transform, false);
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "Cape"));
            var unLocked = Track(new Material(
                Shader.Find("Unlit/Color")) { name = "Plain" });
            var mesh = Track(TransientUnlockTestLifecycle.TwoSlotMesh());
            var renderer =
                TransientUnlockTestLifecycle.AddRenderer(
                    body, mesh, locked, unLocked);
            var clip = TransientUnlockTestLifecycle.AddMaterialSwapAnimation(
                root, renderer, 0, locked);
            // A rename suffix of a requested property can refuse the
            // renderer under K9. This name adds a rename suffix to a
            // presence-only property.
            TransientUnlockTestLifecycle.AddSuffixedFloatBinding(
                clip, root, renderer, "material._EmissionMap_Cape", 2f);

            AvatarProcessor.ProcessAvatar(
                root, TransientUnlockTestPlatform.Instance);
            clip = TransientUnlockTestLifecycle.CommittedClip(root);
            Assert.That(clip, Is.Not.Null,
                "the committed animator must hold a clip");

            Assert.That(TransientUnlockTestKnobs.LastSwapError, Is.Null,
                "swap-in threw: " + TransientUnlockTestKnobs.LastSwapError);
            Assert.That(TransientUnlockTestKnobs.LastCloseError, Is.Null,
                "close threw: " + TransientUnlockTestKnobs.LastCloseError);
            Assert.That(
                TransientUnlockTestKnobs.LastSwapSummary.SlotsSwapped,
                Is.EqualTo(1),
                "swap-in must have swapped the slot");
            Assert.That(
                TransientUnlockTestKnobs.Window.OpenPairs, Is.Empty,
                "the window must drain");

            // The swapped pair went in locked and the locked original
            // ships: the close reverts the pair, so the shipped material
            // is L itself.
            var shipped = renderer.sharedMaterials[0];
            Assert.That(shipped, Is.EqualTo(locked),
                "the close reverts the pair, so the locked original " +
                "ships");
            Assert.That(shipped.name, Is.EqualTo("Cape"),
                "the shipped original keeps its exact name");
            Assert.That(shipped.shader.name, Does.StartWith(
                    LockedMaterialIdentity.LockedShaderNamePrefix),
                "the shipped shader is the locked form");
            Assert.That(shipped.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName),
                Is.EqualTo(1f),
                "the lock marker equals one on the shipped original");

            // The locked original came through untouched and alive.
            Assert.That(locked, Is.Not.Null);
            Assert.That(locked.name, Is.EqualTo("Cape"));
            Assert.That(locked.GetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName),
                Is.EqualTo(1f));

            // The suffixed float binding stays live across the cycle:
            // same property, same constant value.
            var bodyPath = AnimationUtility.CalculateTransformPath(
                renderer.transform, root.transform);
            var suffixed = AnimationUtility.GetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(
                    bodyPath,
                    typeof(SkinnedMeshRenderer),
                    "material._EmissionMap_Cape"));
            Assert.That(suffixed, Is.Not.Null,
                "the suffixed binding must survive the cycle");
            Assert.That(suffixed.keys[suffixed.keys.Length - 1].value,
                Is.EqualTo(2f));

            // The material-swap curve references the locked original the
            // build ships, so the animation the user authored keeps
            // working. The non-empty guard keeps the all-equal
            // constraint from passing vacuously.
            var curveMaterials = TransientUnlockTestLifecycle.CurveMaterials(clip);
            Assert.That(curveMaterials, Is.Not.Empty,
                "the committed animator must carry the material swap");
            Assert.That(curveMaterials, Has.All.EqualTo(shipped));

            // The material that was never locked is untouched.
            Assert.That(renderer.sharedMaterials[1], Is.EqualTo(unLocked),
                "analyzed and unlocked materials stay untouched");
        }

        /// <summary>
        /// The close pass enumerates clips from virtualized controllers
        /// on child transforms. The enumeration must include both innate
        /// and virtualized clips.
        /// </summary>
        [Test]
        public void CommittedClips_IncludesVirtualizedAnimatorControllerOnChildTransform()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE virtualized child clip fixture"));
            var innateClip = Track(new AnimationClip { name = "InnateClip" });
            var innateController = Track(
                new AnimatorController { name = "InnateController" });
            innateController.AddLayer("Base");
            var innateState =
                innateController.layers[0].stateMachine.AddState("InnateState");
            innateState.motion = innateClip;

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = innateController;

            var child = Track(new GameObject("ChildTransform"));
            child.transform.SetParent(root.transform, false);

            var childClip = Track(new AnimationClip { name = "ChildClip" });
            var childController = Track(
                new AnimatorController { name = "ChildController" });
            childController.AddLayer("Base");
            var childState =
                childController.layers[0].stateMachine.AddState("ChildState");
            childState.motion = childClip;

            var virtualized = child.AddComponent<VirtualizedControllerProbe>();
            virtualized.AnimatorController = childController;

            var context = new BuildContext(
                root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var clips = TransientUnlockWindowClose.CommittedClips(context).ToList();

            Assert.That(clips, Does.Contain(innateClip),
                "committed clips must contain innate controller clips");
            Assert.That(clips, Does.Contain(childClip),
                "committed clips must contain child virtualized controller clips");
        }

        /// <summary>
        /// The close pass enumerates clips in sub-state machines and blend trees.
        /// Duplicate clips and duplicate controllers must not cause cycles.
        /// Each clip must appear once in the result.
        /// </summary>
        [Test]
        public void CommittedClips_HandlesSubStateMachinesAndBlendTreesWithoutCycles()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE sub-state blend tree fixture"));
            var sharedClip = Track(new AnimationClip { name = "SharedClip" });
            var subClip = Track(new AnimationClip { name = "SubClip" });
            var blendClip = Track(new AnimationClip { name = "BlendClip" });

            var controller = Track(
                new AnimatorController { name = "ComplexController" });
            controller.AddLayer("Base");
            var machine = controller.layers[0].stateMachine;
            var rootState = machine.AddState("RootState");
            rootState.motion = sharedClip;

            var subMachine = machine.AddStateMachine("SubMachine");
            var subState = subMachine.AddState("SubState");
            subState.motion = subClip;

            var blendTree = Track(new BlendTree
            {
                name = "DirectTree",
                blendType = BlendTreeType.Direct,
            });
            blendTree.AddChild(sharedClip);
            blendTree.AddChild(blendClip);

            var nestedTreeState = subMachine.AddState("BlendTreeState");
            nestedTreeState.motion = blendTree;

            var child1 = Track(new GameObject("ChildOne"));
            child1.transform.SetParent(root.transform, false);
            var virtualized1 = child1.AddComponent<VirtualizedControllerProbe>();
            virtualized1.AnimatorController = controller;

            var child2 = Track(new GameObject("ChildTwo"));
            child2.transform.SetParent(root.transform, false);
            var virtualized2 = child2.AddComponent<VirtualizedControllerProbe>();
            virtualized2.AnimatorController = controller;

            var context = new BuildContext(
                root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var clips = TransientUnlockWindowClose.CommittedClips(context).ToList();

            Assert.That(clips, Does.Contain(sharedClip),
                "committed clips must contain the shared clip");
            Assert.That(clips, Does.Contain(subClip),
                "committed clips must contain the sub-state machine clip");
            Assert.That(clips, Does.Contain(blendClip),
                "committed clips must contain the blend tree clip");
            Assert.That(clips.Count, Is.EqualTo(3),
                "duplicate references must not duplicate clips or loop infinitely");
        }

        /// <summary>
        /// The close pass inverts committed curves even when the transform path
        /// was not recorded in the swapped pair.
        /// Every keyframe referencing the unlocked clone returns to the locked original.
        /// </summary>
        [Test]
        public void InvertCommittedCurves_RestoresKeyframesToLockedOriginal_EvenWhenPathNotRecorded()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE unrecorded path fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial("LockedMat"));
            var clone = Track(Object.Instantiate(locked));
            clone.name = locked.name + "_AmuseUnlockedClone";

            var pair = new TransientUnlockWindowState.SwappedPair(locked)
            {
                UnlockedClone = clone,
            };

            var clip = Track(new AnimationClip { name = "UnrecordedClip" });
            var binding = EditorCurveBinding.PPtrCurve(
                "UnrecordedChild",
                typeof(MeshRenderer),
                "m_Materials.Array.data[0]");
            var keyframes = new[]
            {
                new ObjectReferenceKeyframe
                {
                    time = 0f,
                    value = clone,
                },
            };
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);

            var controller = Track(new AnimatorController { name = "UnrecordedController" });
            controller.AddLayer("Base");
            var state = controller.layers[0].stateMachine.AddState("State");
            state.motion = clip;

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var committedClips = TransientUnlockWindowClose
                .CommittedClips(context)
                .ToList();
            TransientUnlockWindowClose.InvertCommittedCurves(
                committedClips, pair);

            var restoredCurve = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            Assert.That(restoredCurve, Is.Not.Null);
            Assert.That(restoredCurve.Length, Is.EqualTo(1));
            Assert.That(restoredCurve[0].value, Is.EqualTo(locked),
                "unrecorded path keyframe must revert to the locked original");
        }

        /// <summary>
        /// The close pass inverts committed curves across different renderer types.
        /// It restores keyframes when the recorded binding type and curve binding type differ.
        /// </summary>
        [Test]
        public void InvertCommittedCurves_RestoresKeyframesAcrossSkinnedMeshAndMeshRendererBindings()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE asymmetric renderer fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial("LockedMat"));
            var clone = Track(Object.Instantiate(locked));
            clone.name = locked.name + "_AmuseUnlockedClone";

            var pair = new TransientUnlockWindowState.SwappedPair(locked)
            {
                UnlockedClone = clone,
            };

            var clip = Track(new AnimationClip { name = "AsymmetricClip" });
            var clipBinding = EditorCurveBinding.PPtrCurve(
                "Body",
                typeof(SkinnedMeshRenderer),
                "m_Materials.Array.data[0]");
            var keyframes = new[]
            {
                new ObjectReferenceKeyframe
                {
                    time = 0f,
                    value = clone,
                },
            };
            AnimationUtility.SetObjectReferenceCurve(clip, clipBinding, keyframes);

            var controller = Track(new AnimatorController { name = "AsymmetricController" });
            controller.AddLayer("Base");
            var state = controller.layers[0].stateMachine.AddState("State");
            state.motion = clip;

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var committedClips = TransientUnlockWindowClose
                .CommittedClips(context)
                .ToList();
            TransientUnlockWindowClose.InvertCommittedCurves(
                committedClips, pair);

            var restoredCurve = AnimationUtility.GetObjectReferenceCurve(clip, clipBinding);
            Assert.That(restoredCurve, Is.Not.Null);
            Assert.That(restoredCurve.Length, Is.EqualTo(1));
            Assert.That(restoredCurve[0].value, Is.EqualTo(locked),
                "asymmetric renderer binding keyframe must revert to the locked original");
        }

        /// <summary>
        /// The close pass inverts only the clips the caller hands it.
        /// A clip that the call list excludes keeps its clone reference.
        /// The full list reverts the keyframe to the locked original.
        /// </summary>
        [Test]
        public void InvertCommittedCurves_InvertsOnlyTheClipsItIsGiven()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE explicit list fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial("LockedMat"));
            var clone = Track(Object.Instantiate(locked));
            clone.name = locked.name + "_AmuseUnlockedClone";

            var pair = new TransientUnlockWindowState.SwappedPair(locked)
            {
                UnlockedClone = clone,
            };

            var clip = Track(new AnimationClip { name = "ExplicitListClip" });
            var binding = EditorCurveBinding.PPtrCurve(
                "UnrecordedChild",
                typeof(MeshRenderer),
                "m_Materials.Array.data[0]");
            var keyframes = new[]
            {
                new ObjectReferenceKeyframe
                {
                    time = 0f,
                    value = clone,
                },
            };
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);

            var controller = Track(new AnimatorController { name = "ExplicitListController" });
            controller.AddLayer("Base");
            var state = controller.layers[0].stateMachine.AddState("State");
            state.motion = clip;

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var committedClips = TransientUnlockWindowClose
                .CommittedClips(context)
                .ToList();
            Assert.That(committedClips, Does.Contain(clip),
                "the harness clip must be committed before the inversion");

            var excluded = committedClips.Where(item => item != clip).ToList();
            TransientUnlockWindowClose.InvertCommittedCurves(excluded, pair);

            var untouchedCurve = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            Assert.That(untouchedCurve, Is.Not.Null);
            Assert.That(untouchedCurve.Length, Is.EqualTo(1));
            Assert.That(untouchedCurve[0].value, Is.EqualTo(clone),
                "a clip the call list excludes must keep the clone reference");

            TransientUnlockWindowClose.InvertCommittedCurves(committedClips, pair);

            var restoredCurve = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            Assert.That(restoredCurve, Is.Not.Null);
            Assert.That(restoredCurve.Length, Is.EqualTo(1));
            Assert.That(restoredCurve[0].value, Is.EqualTo(locked),
                "the full list keyframe must revert to the locked original");
        }

        /// <summary>
        /// CurveInversionWasComplete returns false when an animation clip on the avatar retains a keyframe referencing the unlocked clone.
        /// </summary>
        [Test]
        public void CurveInversionWasComplete_ReturnsFalse_WhenAnyClipRetainsCloneReference()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE retain clone reference fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial("LockedMat"));
            var clone = Track(Object.Instantiate(locked));
            clone.name = locked.name + "_AmuseUnlockedClone";

            var pair = new TransientUnlockWindowState.SwappedPair(locked)
            {
                UnlockedClone = clone,
            };

            var clip = Track(new AnimationClip { name = "RetainedCloneClip" });
            var binding = EditorCurveBinding.PPtrCurve(
                "Body",
                typeof(MeshRenderer),
                "m_Materials.Array.data[0]");
            var keyframes = new[]
            {
                new ObjectReferenceKeyframe
                {
                    time = 0f,
                    value = clone,
                },
            };
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);

            var controller = Track(new AnimatorController { name = "RetainedCloneController" });
            controller.AddLayer("Base");
            var state = controller.layers[0].stateMachine.AddState("State");
            state.motion = clip;

            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                System.Array.Empty<CommittedLayer>());

            var result = TransientUnlockWindowClose.CurveInversionWasComplete(
                context, pair, new[] { clip }, graph);

            Assert.That(result, Is.False,
                "CurveInversionWasComplete must return false when a clip retains a clone reference.");
        }

        /// <summary>
        /// CurveInversionWasComplete returns false when the committed controller graph returns a refusal.
        /// </summary>
        [Test]
        public void CurveInversionWasComplete_ReturnsFalse_WhenCommittedGraphReturnsRefusal()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE refused graph fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial("LockedMat"));
            var clone = Track(Object.Instantiate(locked));
            clone.name = locked.name + "_AmuseUnlockedClone";

            var pair = new TransientUnlockWindowState.SwappedPair(locked)
            {
                UnlockedClone = clone,
            };

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            var refusedGraph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour,
                System.Array.Empty<CommittedLayer>());

            var result = TransientUnlockWindowClose.CurveInversionWasComplete(
                context, pair, System.Array.Empty<AnimationClip>(), refusedGraph);

            Assert.That(result, Is.False,
                "CurveInversionWasComplete must return false when the committed graph returns a refusal.");
        }

        /// <summary>
        /// ClipsInMotion terminates cleanly without throwing an exception when a blend tree contains a cycle.
        /// </summary>
        [Test]
        public void ClipsInMotion_TerminatesCleanly_WhenBlendTreeContainsCycle()
        {
            var treeA = Track(new BlendTree { name = "TreeA" });
            var treeB = Track(new BlendTree { name = "TreeB" });
            var clip = Track(new AnimationClip { name = "CyclicClip" });

            treeA.AddChild(clip);
            treeA.AddChild(treeB);
            treeB.AddChild(treeA);

            var seenClips = new HashSet<AnimationClip>();
            var visitedMotions = new HashSet<Motion>();

            var clips = TransientUnlockWindowClose.ClipsInMotion(
                treeA, seenClips, visitedMotions).ToList();

            Assert.That(clips, Does.Contain(clip),
                "ClipsInMotion must yield the clip within the cyclic blend tree.");
            Assert.That(clips.Count, Is.EqualTo(1),
                "ClipsInMotion must terminate cleanly and yield each clip once.");
        }

        /// <summary>
        /// ClipsInStateMachine terminates cleanly without throwing an exception when a state machine contains a cycle.
        /// </summary>
        [Test]
        public void ClipsInStateMachine_TerminatesCleanly_WhenStateMachineContainsCycle()
        {
            var rootMachine = Track(new AnimatorStateMachine { name = "RootMachine" });
            var subMachine = rootMachine.AddStateMachine("SubMachine");
            var clip = Track(new AnimationClip { name = "StateMachineClip" });
            var state = subMachine.AddState("SubState");
            state.motion = clip;

            var seenClips = new HashSet<AnimationClip>();
            var visitedStateMachines = new HashSet<AnimatorStateMachine> { subMachine };
            var visitedMotions = new HashSet<Motion>();

            var clips = TransientUnlockWindowClose.ClipsInStateMachine(
                rootMachine, seenClips, visitedStateMachines, visitedMotions).ToList();

            Assert.That(clips, Is.Empty,
                "ClipsInStateMachine must terminate cleanly without entering already visited cyclic state machines.");

            visitedStateMachines.Clear();
            var firstPass = TransientUnlockWindowClose.ClipsInStateMachine(
                rootMachine, seenClips, visitedStateMachines, visitedMotions).ToList();
            Assert.That(firstPass, Does.Contain(clip));

            var secondPass = TransientUnlockWindowClose.ClipsInStateMachine(
                rootMachine, seenClips, visitedStateMachines, visitedMotions).ToList();
            Assert.That(secondPass, Is.Empty,
                "Re-entering an already visited state machine must terminate cleanly.");
        }

        /// <summary>
        /// CommittedClips terminates cleanly and yields each clip once when a blend tree is shared across layers.
        /// </summary>
        [Test]
        public void CommittedClips_TerminatesCleanly_WhenSharedBlendTreeExistsAcrossLayers()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE shared blend tree across layers fixture"));
            var sharedClip = Track(new AnimationClip { name = "SharedAcrossLayersClip" });

            var sharedTree = Track(new BlendTree
            {
                name = "SharedTreeAcrossLayers",
                blendType = BlendTreeType.Direct,
            });
            sharedTree.AddChild(sharedClip);

            var controller = Track(new AnimatorController { name = "MultiLayerController" });
            controller.AddLayer("Layer0");
            controller.AddLayer("Layer1");

            var state0 = controller.layers[0].stateMachine.AddState("State0");
            state0.motion = sharedTree;

            var state1 = controller.layers[1].stateMachine.AddState("State1");
            state1.motion = sharedTree;

            var child = Track(new GameObject("ChildWithController"));
            child.transform.SetParent(root.transform, false);
            var probe = child.AddComponent<VirtualizedControllerProbe>();
            probe.AnimatorController = controller;

            var context = new BuildContext(
                root, TransientUnlockTestLifecycle.TempFolder);
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            var clips = TransientUnlockWindowClose.CommittedClips(context).ToList();

            Assert.That(clips, Does.Contain(sharedClip),
                "CommittedClips must contain the clip from the shared blend tree.");
            Assert.That(clips.Count, Is.EqualTo(1),
                "CommittedClips must not duplicate clips from a blend tree shared across layers.");
        }

        /// <summary>
        /// An exception during reference inversion on one pair must not abort
        /// reversion and cleanup for subsequent pairs.
        /// </summary>
        [Test]
        public void ExceptionDuringPairReversionDoesNotAbortSubsequentPairs()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE exception isolation fixture"));
            var locked1 = Track(TransientUnlockTestLifecycle.LockedMaterial("Locked1"));
            var clone1 = Track(Object.Instantiate(locked1));
            clone1.name = locked1.name + "_AmuseUnlockedClone";

            var locked2 = Track(TransientUnlockTestLifecycle.LockedMaterial("Locked2"));
            var clone2 = Track(Object.Instantiate(locked2));
            clone2.name = locked2.name + "_AmuseUnlockedClone";

            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer1 = TransientUnlockTestLifecycle.AddRenderer(root, mesh, clone1);
            var renderer2 = TransientUnlockTestLifecycle.AddRenderer(root, mesh, clone2);

            var context = new BuildContext(root, TransientUnlockTestLifecycle.TempFolder);
            var finishState = context.GetState<AmusePlatformFinishState>();
            finishState.Lifecycle = HostLifecycleCapability.Evaluate(
                TransientUnlockTestLifecycle.SupportedFacts());
            finishState.AnimatorBindings = GenericPlatformAnimatorBindings.Instance;

            var window = context.GetState<TransientUnlockWindowState>();
            var pair1 = window.OpenPair(locked1);
            pair1.UnlockedClone = clone1;
            pair1.AddSlot(renderer1, 0);

            var pair2 = window.OpenPair(locked2);
            pair2.UnlockedClone = clone2;
            pair2.AddSlot(renderer2, 0);
            var holder = Track(new GameObject("AMUSE un-inverted holder"));
            holder.transform.SetParent(root.transform, false);
            var foreignRenderer = holder.AddComponent<MeshRenderer>();
            foreignRenderer.sharedMaterials = new[] { clone1 };

            // Destroy renderer1's gameObject to provoke an exception during renderer access
            Object.DestroyImmediate(renderer1.gameObject);

            TransientUnlockWindowClose.Execute(context);

            Assert.That(clone1 != null, Is.True, "faulted pair must retain clone");
            Assert.That(finishState.SlotRefusalCount(
                AlphaSeparationSlotRefusal.TransientUnlockCloneRetained), Is.GreaterThan(0));

            Assert.That(renderer2.sharedMaterials[0], Is.EqualTo(locked2));
            Assert.That(clone2 == null, Is.True, "subsequent pair must complete reversion and destroy clone");
            Assert.That(window.PairFor(locked2), Is.Null, "successful pair must be removed from window");
        }

        /// <summary>
        /// The abort sweep composes the two proven cleanup halves for a
        /// build that throws while the unlock window is open. On a
        /// prepared state that holds one open pair with a live clone and
        /// a separation record with clones and no survivors, the sweep
        /// reverts the pair to the locked original, destroys the pair
        /// clone, and destroys every unreferenced separation clone, both
        /// the material clone and the mesh clone. This pins the new
        /// composition itself, so its first run is expected green.
        /// </summary>
        [Test]
        public void RunAbortSweepRevertsOpenPairAndSweepsSeparationClones()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);

            var root = Track(FixtureAvatarIdentity.CreateOptedRoot(
                "AMUSE abort sweep fixture"));
            var locked = Track(TransientUnlockTestLifecycle.LockedMaterial(
                "SweepLocked"));
            var pairClone = Track(Object.Instantiate(locked));
            pairClone.name = locked.name + "_AmuseUnlockedClone";

            var mesh = Track(TransientUnlockTestLifecycle.OneSlotMesh());
            var renderer = TransientUnlockTestLifecycle.AddRenderer(
                root, mesh, pairClone);

            var context = new BuildContext(
                root, TransientUnlockTestLifecycle.TempFolder);
            var finishState = context.GetState<AmusePlatformFinishState>();
            finishState.Lifecycle = HostLifecycleCapability.Evaluate(
                TransientUnlockTestLifecycle.SupportedFacts());
            finishState.AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;

            // The sweep half: one prepared renderer whose clones have no
            // surviving candidates, so the sweep destroys both clones.
            // The construction follows the direct prepared-record
            // pattern of the apply tests.
            var opaqueClone = Track(Object.Instantiate(locked));
            var meshClone = Track(Object.Instantiate(mesh));
            var mapping = new Dictionary<Material, Material>
            {
                [locked] = opaqueClone,
            };
            var plan = new Alrauna.Amuse.Editor.Core.Analysis.MeshSeparationPlan(
                null,
                new[]
                {
                    new Alrauna.Amuse.Editor.Core.Analysis.SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, new int[0],
                        Alrauna.Amuse.Editor.Core.Analysis
                            .SubmeshSeparationDisposition
                            .WhollyOpaqueCandidate),
                },
                true, false, 5, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], mapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    new string[0],
                    new string[0],
                    new string[0],
                    new string[0],
                    new TexturePropertyEvidenceRequest[0]),
                new CapturedClipEvidence[0],
                new Alrauna.Amuse.Editor.Semantics.CapturedAlphaMaterial[0],
                new[] { 0 },
                false);
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                string.Empty,
                plan,
                evidence,
                candidates,
                new BlockStateEntry[0],
                new int[0])
            {
                MeshClone = meshClone,
            };
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            separation.RegisterOpaque(locked, opaqueClone);
            finishState.Separation = separation;

            var window = context.GetState<TransientUnlockWindowState>();
            var pair = window.OpenPair(locked);
            pair.UnlockedClone = pairClone;
            pair.AddSlot(renderer, 0);

            TransientUnlockWindowClose.RunAbortSweep(context);

            Assert.That(renderer.sharedMaterials[0], Is.EqualTo(locked),
                "the abort sweep reverts every open pair to the " +
                "locked original");
            Assert.That(pairClone == null, Is.True,
                "the abort sweep destroys the reverted pair clone " +
                "through the close half");
            Assert.That(opaqueClone == null, Is.True,
                "the abort sweep destroys the unreferenced separation " +
                "material clone through the sweep half");
            Assert.That(meshClone == null, Is.True,
                "the abort sweep destroys the unreferenced separation " +
                "mesh clone through the sweep half");
            Assert.That(window.PairFor(locked), Is.Null,
                "a swept pair leaves the window");
        }
    }
}
