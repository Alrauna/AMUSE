using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class MergeGroupPlannerTests
    {
        private const int OpaqueQueue = 2000;
        private const int TransparentQueue = 3000;

        private static readonly string Row =
            LilToonSourceAttestation.SupportedShaderName;

        private static readonly MergePlanSettings Strict =
            new MergePlanSettings(0, false);

        private static readonly MergePlanSettings AllowDrawOrder =
            new MergePlanSettings(0, true);

        private static readonly MergeD4rkSharing NoD4rk = MergeD4rkSharing.None;

        /// <summary>
        /// Builds one captured use. The capture order follows the list
        /// position, as the capture assigns it. The header follows the
        /// capture's fact lines. Its VRChat fallback is hidden unless a
        /// test names another one, so no value is fallback-visible. Its
        /// row draws one color pass, as the one pass transparent row
        /// does, unless a test says otherwise.
        /// </summary>
        private sealed class UseList
        {
            internal readonly List<CapturedMergeUse> Uses =
                new List<CapturedMergeUse>();

            internal UseList Add(
                int renderer,
                int slot,
                string liveKey,
                string state = "_Cull:00000002",
                int queue = OpaqueQueue,
                bool blended = false,
                bool swapped = false,
                int mesh = 0,
                int[] blockSlots = null,
                string[] animated = null,
                string[] blockNames = null,
                string fallback = "Hidden",
                string keywords = "",
                int submeshCount = 8,
                bool? zWrite = null,
                bool drawsOneColorPass = true)
            {
                Uses.Add(new CapturedMergeUse(
                    renderer,
                    slot,
                    slot,
                    "Body" + renderer,
                    Row,
                    liveKey,
                    Header(state, queue, fallback, keywords),
                    animated ?? new string[0],
                    swapped,
                    blockNames ?? new string[0],
                    blockSlots ?? new int[0],
                    queue,
                    blended,
                    zWrite ?? !blended,
                    drawsOneColorPass,
                    mesh == 0 ? 1000 + renderer : mesh,
                    submeshCount,
                    Uses.Count));
                return this;
            }
        }

        private static string Header(
            string state, int queue, string fallback, string keywords)
        {
            return "row=" + Row + "\n" +
                   "keywords=" + keywords + "\n" +
                   "queue=" + queue + "\n" +
                   "passes=ForwardBase:1 \n" +
                   "instancing=0\n" +
                   "fallback=" + fallback + "\n" +
                   "state=" + state + "\n";
        }

        private static MergePlan Plan(
            UseList list, MergePlanSettings settings, MergeD4rkSharing d4rk = null)
        {
            return MergeGroupPlanner.Plan(list.Uses, d4rk ?? NoD4rk, settings);
        }

        private static MergeUseRefusal RefusalOf(MergePlan plan, int useIndex)
        {
            return plan.Refusals
                .Where(refusal => refusal.UseIndex == useIndex)
                .Select(refusal => refusal.Refusal)
                .DefaultIfEmpty(MergeUseRefusal.None)
                .Single();
        }

        private static string DetailOf(MergePlan plan, int useIndex)
        {
            return plan.Refusals.Single(refusal => refusal.UseIndex == useIndex)
                .Detail;
        }

        [Test]
        public void TwoAdjacentLiveEqualSlotsFormOneCanonicalGroup()
        {
            var list = new UseList()
                .Add(0, 0, "live")
                .Add(0, 1, "live");

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.WithinRenderer));
            Assert.That(group.ShaderRowName, Is.EqualTo(Row));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.AddedBytes, Is.EqualTo(0));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 1: a planner that merges blended slots across a slot between them. ---
        [Test]
        public void BlendedSlotsWithAnotherBlendedSlotBetweenThemRefuseEvenWithTheAcceptance()
        {
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true)
                .Add(0, 1, "smoke", state: "_Cull:00000000",
                    queue: TransparentQueue, blended: true)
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
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.RenderStateDiffers),
                "the slot between them differs in render state");
            Assert.That(
                DetailOf(plan, 0),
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
                .Add(0, 1, "cloth", state: "_Cull:00000000")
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
            Assert.That(
                allowed.Refusals.Select(refusal => refusal.UseIndex),
                Is.EqualTo(new[] { 1 }));
        }

        // --- Falsifier 57 (R28): a planner that merges blended slots of a row with more than one color pass. A merged submesh draws the first pass of every member before the second pass of any. ---
        [TestCase("glass")]
        [TestCase("tinted glass")]
        public void BlendedSlotsOfARowWithSeveralColorPassesNeverMerge(string secondLiveKey)
        {
            var list = new UseList()
                .Add(0, 0, "glass", queue: TransparentQueue, blended: true,
                    drawsOneColorPass: false)
                .Add(0, 1, secondLiveKey, queue: TransparentQueue, blended: true,
                    drawsOneColorPass: false);

            foreach (var settings in new[] { Strict, AllowDrawOrder })
            {
                var plan = Plan(list, settings);

                Assert.That(plan.Groups, Is.Empty);
                Assert.That(
                    RefusalOf(plan, 0),
                    Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
                Assert.That(
                    RefusalOf(plan, 1),
                    Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
                Assert.That(
                    DetailOf(plan, 0), Does.Contain("more than one color pass"));
            }
        }

        // --- Falsifier 58 (R28): a planner that treats a slot that writes no depth like one that does. Without depth, the pass order decides what shows. ---
        [Test]
        public void SlotsThatWriteNoDepthOfARowWithSeveralColorPassesNeverMerge()
        {
            var list = new UseList()
                .Add(0, 0, "skin", queue: TransparentQueue, zWrite: false,
                    drawsOneColorPass: false)
                .Add(0, 1, "skin", queue: TransparentQueue, zWrite: false,
                    drawsOneColorPass: false);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(DetailOf(plan, 0), Does.Contain("does not write depth"));
            Assert.That(DetailOf(plan, 0), Does.Contain("more than one color pass"));
        }

        // --- Falsifier 59 (R28, R28b): Allow Draw Order Change that admits a merge of opaque slots that write no depth across a slot between them. Any overlap between them could change. ---
        [Test]
        public void OpaqueSlotsThatWriteNoDepthNeverMergeEvenWithAllowDrawOrderChange()
        {
            var list = new UseList()
                .Add(0, 0, "skin", zWrite: false)
                .Add(0, 1, "cloth", state: "_Cull:00000000", zWrite: false)
                .Add(0, 2, "skin", zWrite: false);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 2),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(DetailOf(plan, 0), Does.Contain("does not write depth"));
        }

        // --- Falsifier 60 (R28b): a planner that merges blended slots in queue 2500 or below. There Unity can draw the submeshes of one renderer out of submesh order, so the order before the merge is unknown. ---
        [Test]
        public void BlendedSlotsMergeOnlyAboveQueue2500()
        {
            var sorted = Plan(
                new UseList()
                    .Add(0, 0, "glass", queue: 2500, blended: true)
                    .Add(0, 1, "glass", queue: 2500, blended: true),
                Strict);
            var ordered = Plan(
                new UseList()
                    .Add(0, 0, "glass", queue: 2501, blended: true)
                    .Add(0, 1, "glass", queue: 2501, blended: true),
                Strict);

            Assert.That(sorted.Groups, Is.Empty);
            Assert.That(
                RefusalOf(sorted, 0),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(sorted, 1),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(DetailOf(sorted, 0), Does.Contain("queue 2500"));
            Assert.That(
                ordered.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 1 }));
        }

        /// <summary>
        /// Catches a planner that groups on the live value key alone
        /// and drops the render state, keyword and pass facts.
        /// </summary>
        [Test]
        public void SlotsWithEqualLiveKeysButDifferentHeadersStaySeparate()
        {
            var list = new UseList()
                .Add(0, 0, "live", state: "_Cull:00000002")
                .Add(0, 1, "live", state: "_Cull:00000000");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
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
            Assert.That(
                plan.Refusals.Select(refusal => refusal.UseIndex),
                Is.EqualTo(new[] { 1 }),
                "only the slot of the other queue refuses");
            Assert.That(DetailOf(plan, 1), Does.Contain("render queue"));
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
                .Add(0, 2, "smoke", state: "_Cull:00000000",
                    queue: TransparentQueue, blended: true)
                .Add(0, 3, "glass", queue: TransparentQueue, blended: true);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(
                plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                RefusalOf(plan, 3),
                Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(
                RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(plan.Refusals, Has.Count.EqualTo(2));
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
                .Add(1, 1, "blue", state: "_Cull:00000000", mesh: sharedMesh);

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            Assert.That(
                RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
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
            Assert.That(DetailOf(plan, 0), Does.Contain("Slot 2"));
            Assert.That(
                RefusalOf(plan, 2),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty),
                "the slot with its own block never joins");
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
            Assert.That(
                plan.Refusals.Select(refusal => refusal.UseIndex),
                Is.EqualTo(new[] { 0 }),
                "only the slot with its own block refuses");
        }

        [Test]
        public void ANullUseListThrows()
        {
            Assert.That(
                () => MergeGroupPlanner.Plan(null, NoD4rk, Strict),
                Throws.ArgumentNullException);
        }

        /// <summary>
        /// Catches a planner that merges across a render state
        /// difference, and one that names no cause.
        /// </summary>
        [Test]
        public void DifferentCullValuesRefuseWithRenderStateDiffers()
        {
            var list = new UseList()
                .Add(0, 0, "red", state: "_Cull:00000002")
                .Add(0, 1, "blue", state: "_Cull:00000000");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_Cull'"));
            Assert.That(DetailOf(plan, 0), Does.Contain("Slot 1"));
        }

        /// <summary>
        /// Catches a planner that maps every header difference to the
        /// render state cause, so a keyword difference reads wrong.
        /// </summary>
        [Test]
        public void DifferentKeywordsRefuseWithKeywordsDiffer()
        {
            var list = new UseList()
                .Add(0, 0, "red", keywords: "ETC1_EXTERNAL_ALPHA ")
                .Add(0, 1, "blue");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.KeywordsDiffer));
            Assert.That(DetailOf(plan, 0), Does.Contain("ETC1_EXTERNAL_ALPHA"));
        }

        [TestCase("c:_Color=red;", "c:_Color=blue;", "_Color")]
        [TestCase("t:_MainTex=o10;", "t:_MainTex=o20;", "_MainTex")]
        [TestCase("t:_MatCapTex=o10,1;", "t:_MatCapTex=o10,2;", "_MatCapTex")]
        [TestCase("f:_Version=1;", "f:_Version=2;", "_Version")]
        public void UnequalLiveValuesNameTheDifferingPropertyAndOtherSlot(
            string first, string second, string property)
        {
            var list = new UseList()
                .Add(0, 0, first, fallback: "")
                .Add(0, 1, second, fallback: "");

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(DetailOf(plan, 0), Does.Contain("'" + property + "'").And.Contain("slot 1"));
            Assert.That(DetailOf(plan, 1), Does.Contain("'" + property + "'").And.Contain("slot 0"));
        }

        [Test]
        public void ASharedAnimationOrPropertyBlockCannotEraseAnUnequalDefault()
        {
            var color = new[] { "_Color" };
            var list = new UseList()
                .Add(0, 0, "red", animated: color, blockNames: color)
                .Add(0, 1, "red", animated: color, blockNames: color)
                .Add(0, 2, "blue", animated: color, blockNames: color);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
        }

        [Test]
        public void IdenticalSlotCountsOnASharedMeshRequireIdenticalSubmeshGroups()
        {
            var list = new UseList()
                .Add(0, 0, "a", mesh: 77)
                .Add(0, 1, "a", mesh: 77)
                .Add(0, 2, "b", mesh: 77)
                .Add(1, 0, "a", mesh: 77)
                .Add(1, 1, "b", mesh: 77)
                .Add(1, 2, "b", mesh: 77);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            foreach (var index in new[] { 0, 1, 4, 5 })
            {
                Assert.That(RefusalOf(plan, index), Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            }
        }

        private static MergeD4rkSharing Standard(UseList list, params int[] renderers)
        {
            var slots = renderers.ToDictionary(
                renderer => renderer,
                renderer => ("Body" + renderer, Enumerable.Repeat(Row, list.Uses
                    .Where(use => use.RendererIndex == renderer)
                    .Max(use => use.SlotIndex) + 1).ToArray()));
            return new MergeD4rkSharing(new[] { new D4rkPredictedGroup(renderers) }, slots);
        }

        [Test]
        public void OnlyEqualSlotsWithinThePredictedGroupShareAcrossRenderers()
        {
            var list = new UseList()
                .Add(0, 0, "red")
                .Add(1, 0, "red")
                .Add(2, 0, "red");
            var d4rk = Standard(list, 0, 1);

            var plan = Plan(list, Strict, d4rk);

            var group = plan.Groups.Single();
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk),
                "the write marks the uses of such a group as dependent on d4rk");
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.MeshParts, Is.EqualTo(new[] { (1000, 0), (1001, 0) }));
            Assert.That(plan.Refusals, Is.Empty);
            Assert.That(Plan(list, Strict).Groups, Is.Empty,
                "without d4rk no group crosses renderers");
        }

        // --- Falsifier 37: a planner that shares one material across renderers for slots that blend or write no depth. d4rk draws its merged mesh in one fixed order, while Unity sorts such renderers by distance every frame. Cutout slots write depth, so they share. ---
        [TestCase(2450, false, true, true)]
        [TestCase(TransparentQueue, true, false, false)]
        [TestCase(OpaqueQueue, false, false, false)]
        public void OnlyOpaqueAndCutoutSlotsThatWriteDepthShareAcrossRenderers(
            int queue, bool blended, bool zWrite, bool shares)
        {
            var list = new UseList()
                .Add(0, 0, "red", queue: queue, blended: blended, zWrite: zWrite)
                .Add(1, 0, "red", queue: queue, blended: blended, zWrite: zWrite);

            var plan = Plan(
                list, Strict, Standard(list, 0, 1));

            if (shares)
            {
                Assert.That(plan.Groups.Single().Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                Assert.That(plan.Refusals, Is.Empty);
                return;
            }

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.BlendedAcrossRenderers));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.BlendedAcrossRenderers));
            Assert.That(DetailOf(plan, 0), Does.Contain("'Body1'"));
        }

        [Test]
        public void DifferingValuesAcrossPredictedRenderersStaySeparate()
        {
            var list = new UseList()
                .Add(0, 0, "c:_Color=red;")
                .Add(1, 0, "c:_Color=blue;");

            var plan = Plan(list, AllowDrawOrder,
                Standard(list, 0, 1));

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(DetailOf(plan, 1), Does.Contain("'_Color'").And.Contain("'Body0'"));
        }

        [Test]
        public void ARefusedSharedCandidateKeepsItsLiveEqualUsesOfTwoRenderersAsOneCanonicalGroup()
        {
            var list = new UseList()
                .Add(0, 0, "same")
                .Add(0, 1, "red")
                .Add(0, 2, "red")
                .Add(1, 0, "same")
                .Add(1, 1, "blue");

            var plan = Plan(
                list, Strict, Standard(list, 0, 1));

            var shared = plan.Groups.Single(group => group.Mode == MergeGroupMode.SharedForD4rk);
            Assert.That(shared.UseIndices, Is.EqualTo(new[] { 0, 3 }));
            var within = plan.Groups.Single(group => group.Mode == MergeGroupMode.WithinRenderer);
            Assert.That(within.UseIndices, Is.EqualTo(new[] { 1, 2 }),
                "a live-equal class on one renderer goes back to within-renderer planning");
            Assert.That(plan.Groups, Has.Count.EqualTo(2));
            Assert.That(RefusalOf(plan, 4), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
        }

        private const string OtherCull = "_Cull:00000001";

        private static MergeGroupPlan SharedGroupOf(MergePlan plan, int useIndex)
        {
            return plan.Groups.Single(group =>
                group.Mode == MergeGroupMode.SharedForD4rk && group.UseIndices.Contains(useIndex));
        }

        // --- Falsifier 44 (C12.1): a shared part that d4rk moves ahead of a slot of its own renderer. d4rk joins equal slots by first match and draws the joined slot where the first part sits, so on renderer B = [Z, X'] the slot X' would draw before Z. All slots use queue 2000. With Allow Draw Order Change on, the part stays. ---
        [TestCase(false)]
        [TestCase(true)]
        public void ASharedPartAfterASlotOfItsQueueOnItsRendererRefusesWithoutAllowDrawOrderChange(
            bool allowDrawOrderChange)
        {
            var list = new UseList()
                .Add(0, 0, "x")
                .Add(0, 1, "y", state: OtherCull)
                .Add(1, 0, "z", state: "_Cull:00000000")
                .Add(1, 1, "x");

            var plan = Plan(
                list,
                allowDrawOrderChange ? AllowDrawOrder : Strict,
                Standard(list, 0, 1));

            if (allowDrawOrderChange)
            {
                Assert.That(SharedGroupOf(plan, 0).UseIndices, Is.EqualTo(new[] { 0, 3 }));
                Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.None));
                return;
            }

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(DetailOf(plan, 3), Does.Contain("'Body0'").And.Contain("Submesh 0"));
        }

        // --- Falsifier 45 (C12.1): crossed classes. A = [P, Q] and B = [Q', P']. Sharing both would draw [P+P', Q+Q'] after d4rk, so P' would move ahead of Q' on B. The planner shares the class whose order d4rk keeps (Q) and refuses the other part. ---
        [Test]
        public void CrossedClassesShareOnlyTheClassWhoseOrderD4rkKeeps()
        {
            var list = new UseList()
                .Add(0, 0, "p")
                .Add(0, 1, "q", state: OtherCull)
                .Add(1, 0, "q", state: OtherCull)
                .Add(1, 1, "p");

            var plan = Plan(
                list, Strict, Standard(list, 0, 1));

            var group = plan.Groups.Single();
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        [Test]
        public void SharedGroupsWithSeveralSlotsPerRendererKeepTheirOrderAndShare()
        {
            var list = new UseList()
                .Add(0, 0, "red")
                .Add(0, 1, "red")
                .Add(0, 2, "q", state: OtherCull)
                .Add(1, 0, "red")
                .Add(1, 1, "q", state: OtherCull);

            var plan = Plan(
                list, Strict, Standard(list, 0, 1));

            Assert.That(plan.Refusals, Is.Empty);
            var first = SharedGroupOf(plan, 0);
            Assert.That(first.UseIndices, Is.EqualTo(new[] { 0, 1, 3 }));
            var canonical = SharedGroupOf(plan, 2);
            Assert.That(canonical.UseIndices, Is.EqualTo(new[] { 2, 4 }));
            Assert.That(
                canonical.PlacementDependencies, Is.EqualTo(new[] { (3, 0) }),
                "Q' keeps its order only while P' joins the group of P");
            Assert.That(first.PlacementDependencies, Is.Empty);
        }

        // --- Falsifier 48 (C12.1): a group kept although the group whose placement it relies on does not form. In the F46 pattern, the Q group keeps B's order only while P' moves ahead with P. Once anything drops the P group, the Q group must drop too. ---
        [Test]
        public void AGroupThatReliesOnTheDrawPlaceOfADroppedGroupIsAnOrphan()
        {
            var list = new UseList()
                .Add(0, 0, "red")
                .Add(0, 1, "q", state: OtherCull)
                .Add(1, 0, "red")
                .Add(1, 1, "q", state: OtherCull);
            var plan = Plan(
                list, Strict, Standard(list, 0, 1));
            var groups = plan.Groups.ToList();
            var first = groups.IndexOf(SharedGroupOf(plan, 0));
            var canonical = groups.IndexOf(SharedGroupOf(plan, 1));

            Assert.That(
                MergeGroupPlanner.PlacementOrphans(list.Uses, plan.Groups, new HashSet<int>()),
                Is.Empty, "nothing relies on a group that forms");
            var orphans = MergeGroupPlanner.PlacementOrphans(
                list.Uses, plan.Groups, new HashSet<int> { first });

            Assert.That(orphans.Keys, Is.EqualTo(new[] { canonical }));
            Assert.That(orphans[canonical], Does.Contain("slot 0 of renderer 'Body1'")
                .And.Contain("slot 0 of renderer 'Body0'"));
        }

        // --- Falsifier 49 (G12.4): a canonical shared group placed at its first member although a renderer of the predicted group that the planner leaves out, ranked earlier, may hold an equal material. d4rk then starts the joined slot there, so no part may rely on a placement, the first one included. Renderer 0 has a slot block, so the planner leaves it out. With a slot of other live values there, the group shares. ---
        [TestCase("q", false)]
        [TestCase("other", true)]
        public void ACanonicalGroupWhoseMaterialMayAlsoSitOnAnEarlierRendererLeftOutReliesOnNoPlacement(
            string leftOutKey, bool shares)
        {
            var list = new UseList()
                .Add(0, 0, leftOutKey, state: OtherCull, blockSlots: new[] { 0 }, submeshCount: 1)
                .Add(1, 0, "red")
                .Add(1, 1, "q", state: OtherCull)
                .Add(2, 0, "red")
                .Add(2, 1, "q", state: OtherCull);

            var plan = Plan(
                list, Strict,
                Standard(list, 0, 1, 2));

            Assert.That(SharedGroupOf(plan, 1).UseIndices, Is.EqualTo(new[] { 1, 3 }));
            if (shares)
            {
                Assert.That(SharedGroupOf(plan, 2).UseIndices, Is.EqualTo(new[] { 2, 4 }));
                return;
            }

            Assert.That(plan.Groups, Has.Count.EqualTo(1));
            Assert.That(RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(RefusalOf(plan, 4), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(DetailOf(plan, 4), Does.Contain("'Body0'").And.Contain("may hold a material"));
        }
    }
}
