using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// Stage 1 of the merge planner: equal-material canonicalization
    /// inside one renderer. Every fixture is a list of captured uses
    /// built by hand, so each test changes one fact. Spec sections 6.3
    /// and 6.4.
    /// </summary>
    public sealed class MergeGroupPlannerTests
    {
        private const int OpaqueQueue = 2000;
        private const int TransparentQueue = 3000;

        private static readonly MergePlanSettings Strict =
            new MergePlanSettings(0, false, false);

        private static readonly MergePlanSettings AllowDrawOrder =
            new MergePlanSettings(0, true, false);

        private static readonly IReadOnlyList<D4rkPredictedGroup> NoD4rk =
            new List<D4rkPredictedGroup>();

        /// <summary>
        /// Builds one captured use. The capture order follows the list
        /// position, as the capture assigns it.
        /// </summary>
        private sealed class UseList
        {
            internal readonly List<CapturedMergeUse> Uses =
                new List<CapturedMergeUse>();

            internal UseList Add(
                int renderer,
                int slot,
                string liveKey,
                string header = "header",
                int queue = OpaqueQueue,
                bool blended = false,
                bool swapped = false,
                int mesh = 0,
                int[] blockSlots = null)
            {
                Uses.Add(new CapturedMergeUse(
                    renderer,
                    slot,
                    slot,
                    "Body" + renderer,
                    "lilToon",
                    liveKey,
                    header + "|" + queue,
                    new Dictionary<string, MergeValue>(),
                    new Dictionary<string, CapturedTextureBinding>(),
                    new string[0],
                    swapped,
                    new string[0],
                    blockSlots ?? new int[0],
                    queue,
                    blended,
                    !blended,
                    mesh == 0 ? 1000 + renderer : mesh,
                    2,
                    Uses.Count));
                return this;
            }
        }

        private static MergePlan Plan(UseList list, MergePlanSettings settings)
        {
            return MergeGroupPlanner.Plan(list.Uses, NoD4rk, settings);
        }

        private static MergeUseRefusal RefusalOf(MergePlan plan, int useIndex)
        {
            return plan.Refusals
                .Where(refusal => refusal.UseIndex == useIndex)
                .Select(refusal => refusal.Refusal)
                .DefaultIfEmpty(MergeUseRefusal.None)
                .Single();
        }

        /// <summary>
        /// Catches a planner that forms no group from live-equal uses,
        /// one that builds a generated stage for them, and one that
        /// gives the canonical group a table layout or added bytes.
        /// </summary>
        [Test]
        public void TwoAdjacentLiveEqualSlotsFormOneCanonicalGroup()
        {
            var list = new UseList()
                .Add(0, 0, "live")
                .Add(0, 1, "live");

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
            Assert.That(group.ShaderRowName, Is.EqualTo("lilToon"));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.IdOfUse[0], Is.EqualTo(0));
            Assert.That(group.IdOfUse[1], Is.EqualTo(0));
            Assert.That(group.Layout, Is.Null);
            Assert.That(group.TextureRoutes, Is.Empty);
            Assert.That(group.AddedBytes, Is.EqualTo(0));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 1: a planner that merges blended slots across a slot between them. ---
        [Test]
        public void BlendedSlotsWithAnotherBlendedSlotBetweenThemRefuseEvenWithTheAcceptance()
        {
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 1, "smoke", queue: TransparentQueue, blended: true)
                .Add(0, 2, "glass", queue: TransparentQueue, blended: true);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 2),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.None),
                "a use without a partner is not a refusal");
            Assert.That(
                plan.Refusals.Single(refusal => refusal.UseIndex == 0).Detail,
                Does.Contain("Submesh 1"),
                "the detail must name the submesh that draws between them");
        }

        /// <summary>
        /// Catches a planner that ignores Allow Draw Order Change for
        /// opaque uses, in either direction.
        /// </summary>
        [Test]
        public void OpaqueSlotsWithASlotBetweenThemMergeOnlyWithAllowDrawOrderChange()
        {
            var list = new UseList()
                .Add(0, 0, "skin")
                .Add(0, 1, "cloth")
                .Add(0, 2, "skin");

            var strict = Plan(list, Strict);
            var allowed = Plan(list, AllowDrawOrder);

            Assert.That(strict.Groups, Is.Empty);
            Assert.That(
                RefusalOf(strict, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(strict, 2),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                allowed.Groups.Single().UseIndices,
                Is.EqualTo(new[] { 0, 2 }));
            Assert.That(allowed.Refusals, Is.Empty);
        }

        /// <summary>
        /// Catches a planner that groups on the live value key alone
        /// and drops the render state, keyword and pass facts.
        /// </summary>
        [Test]
        public void SlotsWithEqualLiveKeysButDifferentHeadersStaySeparate()
        {
            var list = new UseList()
                .Add(0, 0, "live", header: "cull back")
                .Add(0, 1, "live", header: "cull off");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 2: a planner that forms a within-renderer group across two renderers. ---
        [Test]
        public void LiveEqualUsesOnTwoRenderersDoNotFormAWithinRendererGroup()
        {
            var list = new UseList()
                .Add(0, 0, "live")
                .Add(1, 0, "live");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 3: a planner that lets a swapped use join a canonical group. ---
        [Test]
        public void ASwappedUseNeverJoinsAGroup()
        {
            var list = new UseList()
                .Add(0, 0, "live")
                .Add(0, 1, "live", swapped: true);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
        }

        // --- Falsifier 4: a planner that counts a blended slot of another queue as a break. ---
        [Test]
        public void ABlendedSlotOfAnotherQueueBetweenTwoEqualBlendedSlotsDoesNotBreakThem()
        {
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 1, "late", queue: TransparentQueue + 100, blended: true)
                .Add(0, 2, "glass", queue: TransparentQueue, blended: true);

            var plan = Plan(list, Strict);

            Assert.That(
                plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 5: a planner that reads a submesh the capture refused as no draw at all. ---
        [Test]
        public void ASubmeshWithoutACapturedUseBetweenTwoEqualSlotsBreaksThem()
        {
            // Submesh 1 refused at capture, so its queue is unknown.
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 2, "glass", queue: TransparentQueue, blended: true);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        // --- Falsifier 6: a planner that drops the whole set when one member is cut off. ---
        [Test]
        public void TheContiguousPartOfABlendedSetStillMergesAndTheCutOffSlotRefuses()
        {
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 1, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 2, "smoke", queue: TransparentQueue, blended: true)
                .Add(0, 3, "glass", queue: TransparentQueue, blended: true);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(
                plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                RefusalOf(plan, 3),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(plan.Refusals, Has.Count.EqualTo(1));
        }

        // --- Falsifier 7: a planner that clones one shared mesh for two renderers that group it differently. ---
        [Test]
        public void RenderersThatShareAMeshAndGroupItDifferentlyRefuse()
        {
            const int sharedMesh = 77;
            var list = new UseList()
                .Add(0, 0, "live", mesh: sharedMesh)
                .Add(0, 1, "live", mesh: sharedMesh)
                .Add(1, 0, "red", mesh: sharedMesh)
                .Add(1, 1, "blue", mesh: sharedMesh);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            Assert.That(RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.None));
        }

        /// <summary>
        /// Catches a planner that refuses every shared mesh, which would
        /// lose the saving of renderers that group it the same way.
        /// </summary>
        [Test]
        public void RenderersThatShareAMeshAndGroupItTheSameWayBothMerge()
        {
            const int sharedMesh = 77;
            var list = new UseList()
                .Add(0, 0, "live", mesh: sharedMesh)
                .Add(0, 1, "live", mesh: sharedMesh)
                .Add(1, 0, "other", mesh: sharedMesh)
                .Add(1, 1, "other", mesh: sharedMesh);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Has.Count.EqualTo(2));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 8: a planner that merges a slot with its own property block, which then stays on a slot index that names another submesh. ---
        [Test]
        public void ASlotWithItsOwnPropertyBlockRefusesAndItsPartnerStaysAlone()
        {
            var blocks = new[] { 1 };
            var list = new UseList()
                .Add(0, 0, "live", blockSlots: blocks)
                .Add(0, 1, "live", blockSlots: blocks);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
            Assert.That(
                plan.Refusals.Single().Detail, Does.Contain("Slot 1"));
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.None),
                "the partner has no other partner, so it is not a refusal");
        }

        // --- Falsifier 9: a planner that merges slots below a slot with its own property block, so the renumbered block lands on another submesh. ---
        [Test]
        public void AGroupBelowASlotWithItsOwnPropertyBlockRefusesBecauseTheBlockWouldMove()
        {
            var blocks = new[] { 2 };
            var list = new UseList()
                .Add(0, 0, "live", blockSlots: blocks)
                .Add(0, 1, "live", blockSlots: blocks)
                .Add(0, 2, "other", blockSlots: blocks);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
            Assert.That(
                plan.Refusals.First().Detail, Does.Contain("Slot 2"));
            Assert.That(RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.None));
        }

        /// <summary>
        /// Catches a planner that refuses every renderer with a slot
        /// block, although a block below the group keeps its index.
        /// </summary>
        [Test]
        public void ASlotBlockBelowTheGroupKeepsItsIndexAndTheGroupMerges()
        {
            var blocks = new[] { 0 };
            var list = new UseList()
                .Add(0, 0, "other", blockSlots: blocks)
                .Add(0, 1, "live", blockSlots: blocks)
                .Add(0, 2, "live", blockSlots: blocks);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(
                plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        [Test]
        public void ANullUseListThrows()
        {
            Assert.That(
                () => MergeGroupPlanner.Plan(null, NoD4rk, Strict),
                Throws.ArgumentNullException);
        }
    }
}
