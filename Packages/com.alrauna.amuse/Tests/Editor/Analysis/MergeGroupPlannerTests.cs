using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// The merge planner inside one renderer: stage 1, equal-material
    /// canonicalization, and stage 2, the generated group of uses with
    /// different settings. Every fixture is a list of captured uses
    /// built by hand, so each test changes one fact. The table route
    /// rules read the real installed lilToon 2.4.1 sources. Spec
    /// sections 6.3, 6.4, 6.5 and 6.8.
    /// </summary>
    public sealed class MergeGroupPlannerTests
    {
        private const int OpaqueQueue = 2000;
        private const int TransparentQueue = 3000;

        /// <summary>Position (12 bytes) and a two-float UV0 (8 bytes).</summary>
        private const int VertexBytes = 20;
        private const int Uv0Bytes = 8;

        private static readonly string Row =
            LilToonSourceAttestation.SupportedShaderName;

        private static readonly MergePlanSettings Strict =
            new MergePlanSettings(0, false, false, 2048, 1);

        private static readonly MergePlanSettings AllowDrawOrder =
            new MergePlanSettings(0, true, false, 2048, 1);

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
                IDictionary<string, MergeValue> values = null,
                IDictionary<string, CapturedTextureBinding> textures = null,
                string[] animated = null,
                string[] blockNames = null,
                int[] swappedSlots = null,
                int[] unadmittedSlots = null,
                int uv0Dimension = 2,
                int[] vertices = null,
                int vertexCount = 4,
                string fallback = "Hidden",
                string keywords = "",
                string remainder = "rest",
                string nonFallbackRemainder = null,
                long indexCount = 0,
                int indexBytes = 2,
                int submeshCount = 8,
                int boneWeightBytes = 0,
                int blendShapeBytes = 0,
                IDictionary<string, MergeValue> slotZero = null,
                string[] slotZeroLacks = null,
                IDictionary<string, string> curves = null,
                IDictionary<string, IReadOnlyList<int>> readingSlots = null,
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
                    remainder,
                    nonFallbackRemainder ?? remainder,
                    values ?? new Dictionary<string, MergeValue>(),
                    textures ?? new Dictionary<string, CapturedTextureBinding>(),
                    animated ?? new string[0],
                    swapped,
                    blockNames ?? new string[0],
                    blockSlots ?? new int[0],
                    queue,
                    blended,
                    zWrite ?? !blended,
                    drawsOneColorPass,
                    mesh == 0 ? 1000 + renderer : mesh,
                    uv0Dimension,
                    uv0Dimension == 0 ? 0 : uv0Dimension * 4,
                    vertexCount,
                    VertexBytes - Uv0Bytes + uv0Dimension * 4,
                    indexCount,
                    indexBytes,
                    submeshCount,
                    boneWeightBytes,
                    blendShapeBytes,
                    vertices ?? new int[0],
                    unadmittedSlots ?? new int[0],
                    swappedSlots ?? (swapped ? new[] { slot } : new int[0]),
                    slotZero ?? new Dictionary<string, MergeValue>(),
                    slotZeroLacks ?? new string[0],
                    curves ?? new Dictionary<string, string>(),
                    readingSlots ?? new Dictionary<string, IReadOnlyList<int>>(),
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

        private static IDictionary<string, MergeValue> Color(
            float r, float g, float b)
        {
            return new Dictionary<string, MergeValue>
            {
                ["_Color"] = MergeValue.Vector(new Vector4(r, g, b, 1f)),
            };
        }

        private static IDictionary<string, MergeValue> Values(
            params (string Name, MergeValue Value)[] values)
        {
            return values.ToDictionary(pair => pair.Name, pair => pair.Value);
        }

        private static MergePlan Plan(UseList list, MergePlanSettings settings)
        {
            return MergeGroupPlanner.Plan(
                list.Uses, new CapturedAtlasUse[list.Uses.Count], NoD4rk, settings);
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

        // --- stage 1 ---------------------------------------------------------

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
            Assert.That(group.ShaderRowName, Is.EqualTo(Row));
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
                .Add(0, 0, "live", swappedSlots: new[] { 1 })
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
                () => MergeGroupPlanner.Plan(
                    null, Array.Empty<CapturedAtlasUse>(), NoD4rk, Strict),
                Throws.ArgumentNullException);
        }

        // --- stage 2 ---------------------------------------------------------

        /// <summary>
        /// Catches a planner that forms only canonical groups, one that
        /// puts an equal property into the table, one that gives two
        /// uses the same ID, and one that counts no bytes for the
        /// widened UV0.
        /// </summary>
        [Test]
        public void TwoSlotsWithDifferentColorsFormOneGeneratedGroupWithOneColorColumn()
        {
            var equalCutoff = ("_Cutoff", MergeValue.Float(0.5f));
            var red = ("_Color", MergeValue.Vector(new Vector4(1f, 0f, 0f, 1f)));
            var blue = ("_Color", MergeValue.Vector(new Vector4(0f, 0f, 1f, 1f)));
            var list = new UseList()
                .Add(0, 0, "red", values: Values(red, equalCutoff),
                    vertices: new[] { 0, 1, 2 }, vertexCount: 6)
                .Add(0, 1, "blue", values: Values(blue, equalCutoff),
                    vertices: new[] { 3, 4, 5 }, vertexCount: 6);

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.IdOfUse[0], Is.EqualTo(0));
            Assert.That(group.IdOfUse[1], Is.EqualTo(1));
            Assert.That(group.Layout.IdCount, Is.EqualTo(2));
            Assert.That(
                group.Layout.Entries.Select(entry => (entry.Property, entry.Kind)),
                Is.EqualTo(new[] { ("_Color", MergeValueKind.Vector) }));
            Assert.That(
                group.AddedBytes, Is.EqualTo(2 * 16 + 6 * 8),
                "the table holds one color per ID, and UV0 grows by two" +
                " floats on each of the 6 vertices");
            Assert.That(plan.Refusals, Is.Empty);
        }

        /// <summary>
        /// --- Falsifier 10: a vertex shared by two IDs keeps one ID, or
        /// is split without its bytes. The two submeshes share vertices
        /// 1 and 2, so the clone needs two more vertices, each with the
        /// widened UV0. ---
        /// </summary>
        [Test]
        public void TwoVerticesSharedByTwoIdsAreCountedAsTwoWidenedCopies()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f),
                    vertices: new[] { 0, 1, 2 })
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f),
                    vertices: new[] { 1, 2, 3 });

            var plan = Plan(list, Strict);

            var wideVertex = VertexBytes - Uv0Bytes + 16;
            Assert.That(
                plan.Groups.Single().AddedBytes,
                Is.EqualTo(2 * 16 + 4 * 8 + 2 * wideVertex));
        }

        /// <summary>
        /// Catches a planner that counts the bytes of a shared clone
        /// once per renderer, although both renderers draw one clone.
        /// </summary>
        [Test]
        public void TwoRenderersThatShareAMeshAndItsIdsCountTheCloneOnce()
        {
            const int sharedMesh = 77;
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), mesh: sharedMesh)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), mesh: sharedMesh)
                .Add(1, 0, "green", values: Color(0f, 1f, 0f), mesh: sharedMesh)
                .Add(1, 1, "white", values: Color(1f, 1f, 1f), mesh: sharedMesh);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Has.Count.EqualTo(2));
            Assert.That(
                plan.Groups.Select(group => group.AddedBytes),
                Is.EqualTo(new[] { 2L * 16 + 4 * 8, 2L * 16 }),
                "each group holds its own table");
        }

        // --- Falsifier 11: a planner that lets two renderers share one clone although one writes IDs and the other does not. ---
        [Test]
        public void RenderersThatShareAMeshButWriteDifferentIdsRefuse()
        {
            const int sharedMesh = 77;
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), mesh: sharedMesh)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), mesh: sharedMesh)
                .Add(1, 0, "white", values: Color(1f, 1f, 1f), mesh: sharedMesh)
                .Add(1, 1, "white", values: Color(1f, 1f, 1f), mesh: sharedMesh);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            foreach (var index in new[] { 0, 1, 2, 3 })
            {
                Assert.That(
                    RefusalOf(plan, index),
                    Is.EqualTo(MergeUseRefusal.SharedMeshAssignmentDiffers));
            }
        }

        /// <summary>
        /// Catches a planner that merges across a render state
        /// difference, and one that names no cause.
        /// </summary>
        [Test]
        public void DifferentCullValuesRefuseWithRenderStateDiffers()
        {
            var list = new UseList()
                .Add(0, 0, "red", state: "_Cull:00000002", values: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", state: "_Cull:00000000", values: Color(0f, 0f, 1f));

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
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), keywords: "ETC1_EXTERNAL_ALPHA ")
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f));

            var plan = Plan(list, AllowDrawOrder);

            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.KeywordsDiffer));
            Assert.That(DetailOf(plan, 0), Does.Contain("ETC1_EXTERNAL_ALPHA"));
        }

        /// <summary>
        /// Catches a planner that ignores the VRChat fallback, whose
        /// shader reads only the first material's color after a merge.
        /// </summary>
        [Test]
        public void ADifferentFallbackColorRefusesWithFallbackValueDiffers()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), fallback: "")
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), fallback: "");

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
            Assert.That(
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
            Assert.That(DetailOf(plan, 1), Does.Contain("'_Color'"));
        }

        // --- Falsifier 12: a planner that writes the ID although another slot of the renderer holds a material that may read UV0.zw. ---
        [Test]
        public void AnUnattestedMaterialOnAnotherSlotOfTheRendererRefusesWithIdChannelReadByMaterial()
        {
            // Slot 2 refused at capture, so the planner sees it only in
            // the renderer fact.
            var unadmitted = new[] { 2 };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), unadmittedSlots: unadmitted)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), unadmittedSlots: unadmitted);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.IdChannelReadByMaterial));
            Assert.That(DetailOf(plan, 0), Does.Contain("Slot 2"));
        }

        // --- Falsifier 13: a planner that writes the ID on a renderer whose slot an animation swaps to a material the merge model does not admit. Live-equal slots still collapse. ---
        [Test]
        public void ASlotSwappedToAnUnadmittedMaterialRefusesStageTwoButLiveEqualSlotsStillCollapse()
        {
            var swaps = new[] { 3 };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), swappedSlots: swaps,
                    unadmittedSlots: swaps)
                .Add(0, 1, "red", values: Color(1f, 0f, 0f), swappedSlots: swaps,
                    unadmittedSlots: swaps)
                .Add(0, 2, "blue", values: Color(0f, 0f, 1f), swappedSlots: swaps,
                    unadmittedSlots: swaps)
                .Add(0, 3, "red", values: Color(1f, 0f, 0f), swapped: true,
                    swappedSlots: swaps, unadmittedSlots: swaps);

            var plan = Plan(list, AllowDrawOrder);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                RefusalOf(plan, 2),
                Is.EqualTo(MergeUseRefusal.IdChannelReadByMaterial));
            Assert.That(DetailOf(plan, 2), Does.Contain("Slot 3"));
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.None));
        }

        // --- Falsifier 50: a planner that still refuses the ID channel for every swap once the capture names each swap target. A swap to an admitted material reads no UV0.zw. ---
        [Test]
        public void ASlotSwappedToAdmittedMaterialsLeavesTheIdChannelFree()
        {
            var swaps = new[] { 3 };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), swappedSlots: swaps)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), swappedSlots: swaps)
                .Add(0, 2, "green", values: Color(0f, 1f, 0f), swappedSlots: swaps)
                .Add(0, 3, "red", values: Color(1f, 0f, 0f), swapped: true,
                    swappedSlots: swaps);

            var plan = Plan(list, AllowDrawOrder);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1, 2 }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        /// <summary>
        /// Catches a planner that lets a property block override a
        /// per-ID value: the block would set one color for every ID.
        /// </summary>
        [Test]
        public void APropertyBlockOnTheDifferingColorRefusesWithPropertyBlockOnDifferingProperty()
        {
            var block = new[] { "_Color" };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), blockNames: block)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), blockNames: block);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_Color'"));
        }

        /// <summary>
        /// Catches a planner that refuses every renderer with a property
        /// block, although a block on an equal property sets the same
        /// value for every ID.
        /// </summary>
        [Test]
        public void APropertyBlockThatNamesOnlyAnEqualPropertyDoesNotRefuse()
        {
            var block = new[] { "_Cutoff" };
            var cutoff = ("_Cutoff", MergeValue.Float(0.5f));
            var list = new UseList()
                .Add(0, 0, "red", blockNames: block, values: Values(
                    ("_Color", MergeValue.Vector(new Vector4(1f, 0f, 0f, 1f))), cutoff))
                .Add(0, 1, "blue", blockNames: block, values: Values(
                    ("_Color", MergeValue.Vector(new Vector4(0f, 0f, 1f, 1f))), cutoff));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups.Single().Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 14: a planner that lets a group grow past the table limit, which the layout rejects with a throw that blocks the build. ---
        [Test]
        public void ThirtyThreeDistinctSlotsRefuseTheExtraOneWithTableLimit()
        {
            var list = new UseList();
            for (var slot = 0; slot < 33; slot++)
            {
                list.Add(0, slot, "color " + slot, values: Color(slot / 33f, 0f, 0f));
            }

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.UseIndices, Is.EqualTo(Enumerable.Range(0, 32)));
            Assert.That(group.Layout.IdCount, Is.EqualTo(MergeTableLayout.MaximumIdCount));
            Assert.That(
                plan.Refusals.Select(refusal => (refusal.UseIndex, refusal.Refusal)),
                Is.EqualTo(new[] { (32, MergeUseRefusal.TableLimit) }));
        }

        /// <summary>
        /// --- Falsifier 51: a byte count that leaves out the table
        /// texture of a generated group. The table holds 16 bytes per
        /// entry and ID, and the budget refuses the group one byte
        /// below its own bytes plus its clone. ---
        /// </summary>
        [Test]
        public void AGeneratedGroupCountsItsTableTextureAndRefusesOneByteBelowIt()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f),
                    vertices: new[] { 0, 1, 2 }, vertexCount: 6)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f),
                    vertices: new[] { 3, 4, 5 }, vertexCount: 6);

            var group = Plan(list, Strict).Groups.Single();

            Assert.That(group.Layout.TableBytes, Is.EqualTo(1 * 2 * 16));
            Assert.That(group.TextureBytes, Is.EqualTo(group.Layout.TableBytes));
            Assert.That(group.OwnBytes, Is.EqualTo(group.Layout.TableBytes),
                "the IDs share no vertex, so nothing splits");
            Assert.That(group.AddedBytes, Is.EqualTo(32 + 6 * 8));
            Assert.That(MergeBudget.Admit(new[] { group }, group.AddedBytes),
                Is.EqualTo(new[] { true }));
            Assert.That(MergeBudget.Admit(new[] { group }, group.AddedBytes - 1),
                Is.EqualTo(new[] { false }));
        }

        /// <summary>
        /// --- Falsifier 52: a table counted once per split run, or once
        /// per part of a shared group. Each piece of a run past the ID
        /// limit has its own table. A shared group has one table for
        /// the IDs of all its renderers. ---
        /// </summary>
        [Test]
        public void EachSplitPieceCountsItsOwnTableAndASharedGroupCountsOne()
        {
            var list = new UseList();
            for (var slot = 0; slot < 34; slot++)
            {
                list.Add(0, slot, "color " + slot, values: Color(slot / 34f, 0f, 0f));
            }

            var pieces = Plan(list, Strict).Groups;

            Assert.That(pieces.Select(group => group.Layout.IdCount),
                Is.EqualTo(new[] { 32, 2 }));
            Assert.That(pieces.Select(group => group.TextureBytes),
                Is.EqualTo(new[] { 32L * 16, 2L * 16 }));
            Assert.That(pieces.Select(group => group.OwnBytes),
                Is.EqualTo(new[] { 32L * 16, 2L * 16 }));

            var shared = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f));
            var d4rk = Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1));

            var group = Plan(shared, Strict, d4rk).Groups.Single();

            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk),
                "fixture precondition: the two renderers share one group");
            Assert.That(group.TextureBytes, Is.EqualTo(2 * 16));
            Assert.That(group.OwnBytes, Is.EqualTo(2 * 16));
        }

        // --- Falsifier 15: a planner that writes the ID over data the mesh already holds in UV0.zw. Live-equal slots still collapse. ---
        [Test]
        public void AFourComponentUv0RefusesStageTwoButStillCollapsesLiveEqualSlots()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), uv0Dimension: 4)
                .Add(0, 1, "red", values: Color(1f, 0f, 0f), uv0Dimension: 4)
                .Add(0, 2, "blue", values: Color(0f, 0f, 1f), uv0Dimension: 4);

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.IdChannelInUse));
        }

        /// <summary>
        /// Catches a planner that writes an ID into a mesh without UV0,
        /// and one that leaves the detail empty.
        /// </summary>
        [Test]
        public void AMeshWithoutUv0RefusesWithIdChannelInUse()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), uv0Dimension: 0)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), uv0Dimension: 0);

            var plan = Plan(list, Strict);

            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.IdChannelInUse));
            Assert.That(DetailOf(plan, 0), Does.Contain("no UV0"));
        }

        // --- texture routes (spec 6.6) ---------------------------------------

        /// <summary>
        /// Catches a planner that refuses equal textures whose tiling and
        /// offset differ, or that keeps the ID 0 tiling for every ID. The
        /// tiling becomes a table column, so each ID reads its own.
        /// </summary>
        [Test]
        public void EqualTexturesWithDifferentTilingReadTheTilingFromTheTable()
        {
            var list = new UseList()
                .Add(0, 0, "small",
                    textures: Texture(42, new Vector4(1f, 1f, 0f, 0f)))
                .Add(0, 1, "large",
                    textures: Texture(42, new Vector4(2f, 2f, 0f, 0f)));

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(
                group.Layout.Entries.Select(entry => (entry.Property, entry.Kind)),
                Is.EqualTo(new[] { ("_MainTex_ST", MergeValueKind.Vector) }));
            Assert.That(group.TextureRoutes, Is.Empty,
                "the texture itself stays one shared binding");
            Assert.That(
                MergeGroupPlanner.EntryValueOf(list.Uses[1], "_MainTex_ST"),
                Is.EqualTo(MergeValue.Vector(new Vector4(2f, 2f, 0f, 0f))));
        }

        /// <summary>
        /// Catches a planner that puts the tiling of a texture the VRChat
        /// fallback reads into the table, where the fallback cannot see
        /// it.
        /// </summary>
        [Test]
        public void ADifferentTilingOfAFallbackTextureRefusesWithFallbackValueDiffers()
        {
            var list = new UseList()
                .Add(0, 0, "small", fallback: "None",
                    textures: Texture(42, new Vector4(1f, 1f, 0f, 0f)))
                .Add(0, 1, "large", fallback: "None",
                    textures: Texture(42, new Vector4(2f, 2f, 0f, 0f)));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_MainTex_ST'"));
        }

        /// <summary>
        /// --- Falsifier 20: a planner that refuses every texture that
        /// differs, or that counts one layer per distinct texture while
        /// the shader reads one layer per ID. Two matcaps of one shape
        /// become one array of two layers, also under a visible
        /// fallback, because the fallback never reads the matcap. ---
        /// </summary>
        [Test]
        public void DifferentMatcapsOfOneShapeBecomeOneArrayWithOneLayerPerId()
        {
            var list = new UseList()
                .Add(0, 0, "gold", fallback: "None",
                    textures: Textures(("_MatCapTex", Binding(51))))
                .Add(0, 1, "silver", fallback: "None",
                    textures: Textures(("_MatCapTex", Binding(52))));

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.Layout.ArrayTextures, Is.EqualTo(new[] { "_MatCapTex" }));
            Assert.That(group.Layout.Entries, Is.Empty);
            Assert.That(group.TextureRoutes,
                Is.EqualTo(new[] { ("_MatCapTex", MergeTextureRoute.ArrayLayer) }));
            var layer = AtlasBudget.TextureBytes(4, 4, GraphicsFormat.R8G8B8A8_SRGB, 1);
            Assert.That(group.TextureBytes, Is.EqualTo(2 * layer));
        }

        /// <summary>
        /// --- Falsifier 21: a fallback-visible texture routed to an
        /// array. The VRChat fallback cannot sample an array, so a
        /// different main texture outside the atlas route refuses, and
        /// the detail names the atlas. ---
        /// </summary>
        [Test]
        public void ADifferentMainTextureOutsideTheAtlasRouteNeverBecomesAnArray()
        {
            var list = new UseList()
                .Add(0, 0, "red", fallback: "None",
                    textures: Texture(41, new Vector4(1f, 1f, 0f, 0f)))
                .Add(0, 1, "blue", fallback: "None",
                    textures: Texture(42, new Vector4(1f, 1f, 0f, 0f)));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.TextureNotMergeable));
            Assert.That(DetailOf(plan, 0),
                Does.Contain("'_MainTex'").And.Contain("atlas capture does not admit slot 0"));
        }

        /// <summary>
        /// Catches an array route that stretches, reformats or leaves an
        /// ID without a layer: a different size, a different sampler, a
        /// missing texture, a three-channel format the GPU cannot hold in
        /// an array, and a texture lilToon passes to a function
        /// each refuse.
        /// </summary>
        [Test]
        public void TexturesThatCannotShareAnArrayRefuseWithTextureNotMergeable()
        {
            var bilinear = new AtlasSamplerFacts(
                FilterMode.Bilinear, UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat, 0, 0f);
            var rgb = GraphicsFormat.R8G8B8_SRGB;
            var cases = new (string Property, CapturedTextureBinding First, CapturedTextureBinding Other, string Detail)[]
            {
                ("_MatCapTex", Binding(51), Binding(52, size: 8), "size, mip count, format or sampler"),
                ("_MatCapTex", Binding(51), Binding(52, sampler: bilinear), "size, mip count, format or sampler"),
                ("_MatCapTex", Binding(51), Binding(0), "has no texture"),
                ("_MatCapTex", Binding(51, format: rgb), Binding(52, format: rgb), "texture array cannot hold"),
                ("_Main2ndTex", Binding(51), Binding(52), "cannot follow"),
            };

            foreach (var (property, firstBinding, other, detail) in cases)
            {
                var list = new UseList()
                    .Add(0, 0, "first", textures: Textures((property, firstBinding)))
                    .Add(0, 1, "second", textures: Textures((property, other)));

                var plan = Plan(list, Strict);

                Assert.That(plan.Groups, Is.Empty, property + ": " + detail);
                Assert.That(
                    RefusalOf(plan, 0),
                    Is.EqualTo(MergeUseRefusal.TextureNotMergeable), detail);
                Assert.That(DetailOf(plan, 0), Does.Contain(detail));
            }
        }

        /// <summary>
        /// --- Falsifier 22: an array check that reads and attests the
        /// lilToon sources again for every run (D24). Three renderers
        /// with different matcaps read the sources twice in one plan:
        /// once for the uniform facts, once for the array answer. ---
        /// </summary>
        [Test]
        public void TheArrayAnswerIsReadOncePerRowAndTextureInOnePlan()
        {
            var list = new UseList();
            for (var renderer = 0; renderer < 3; renderer++)
            {
                list.Add(renderer, 0, "gold" + renderer,
                        textures: Textures(("_MatCapTex", Binding(51))))
                    .Add(renderer, 1, "silver" + renderer,
                        textures: Textures(("_MatCapTex", Binding(52))));
            }

            var reads = 0;
            Func<string, LilToonMergeShaderGenerator.Sources> counting = null;
            counting = row =>
            {
                reads++;
                LilToonMergeShaderGenerator.InstalledSourcesForTests = null;
                try
                {
                    return LilToonMergeShaderGenerator.ReadAttestedSources(row);
                }
                finally
                {
                    LilToonMergeShaderGenerator.InstalledSourcesForTests = counting;
                }
            };
            LilToonMergeShaderGenerator.InstalledSourcesForTests = counting;
            MergePlan plan;
            try
            {
                plan = Plan(list, Strict);
            }
            finally
            {
                LilToonMergeShaderGenerator.InstalledSourcesForTests = null;
            }

            Assert.That(plan.Groups, Has.Count.EqualTo(3),
                "fixture precondition: each renderer forms one array group");
            Assert.That(reads, Is.EqualTo(2));
        }

        /// <summary>
        /// --- Falsifier 23: an atlas route that moves the main textures
        /// without counting their page or the vertices whose regions
        /// differ. Two uses whose different main textures the atlas
        /// capture admits share one page, also under a visible
        /// fallback. Vertices 1 and 2 sit in both regions, so each gets
        /// one copy. When the uses do not name every submesh, every
        /// vertex may also be drawn elsewhere, and the count stays an
        /// upper bound. ---
        /// </summary>
        [Test]
        public void DifferentMainTexturesTheAtlasAdmitsShareOnePageAndCountTheirSplits()
        {
            foreach (var (submeshCount, copies) in new[] { (2, 2), (3, 6) })
            {
                var list = new UseList()
                    .Add(0, 0, "red", fallback: "None", submeshCount: submeshCount,
                        vertices: new[] { 0, 1, 2 },
                        textures: Texture(41, new Vector4(1f, 1f, 0f, 0f)))
                    .Add(0, 1, "blue", fallback: "None", submeshCount: submeshCount,
                        vertices: new[] { 1, 2, 3 },
                        textures: Texture(42, new Vector4(1f, 1f, 0f, 0f)));
                var atlas = new[] { AtlasUseOf(list.Uses[0], 41), AtlasUseOf(list.Uses[1], 42) };

                var plan = MergeGroupPlanner.Plan(list.Uses, atlas, NoD4rk, Strict);

                var group = plan.Groups.Single();
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(group.AtlasPlan.Pages, Has.Count.EqualTo(1));
                Assert.That(group.AtlasPlan.Pages[0].Placements, Has.Count.EqualTo(2));
                Assert.That(group.TextureRoutes,
                    Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.AtlasPage) }));
                Assert.That(group.TextureBytes,
                    Is.EqualTo(AtlasBudget.GroupRetainedBytes(group.AtlasPlan)));
                var wideVertex = VertexBytes - Uv0Bytes + 16;
                Assert.That(group.OwnBytes,
                    Is.EqualTo(group.TextureBytes + copies * wideVertex),
                    submeshCount + " submeshes");
                Assert.That(group.FixedCosts.Single().Bytes, Is.EqualTo(4 * 8));
            }
        }

        /// <summary>
        /// --- Falsifier 25 (C9.1): a route texture that differs but that
        /// the atlas evidence leaves off the page, for example a
        /// companion whose switch is off or one read through another UV.
        /// The main textures take the atlas route: the fallback sees
        /// them, or their sizes differ so no array can hold them. A
        /// planner that treats every route property as placed would
        /// merge, and the merged material would show ID 0's texture for
        /// every ID. Each such texture must take the other rules: a
        /// fallback texture refuses, and a texture lilToon cannot read
        /// from an array refuses. A companion that only one use places
        /// is not placed either. ---
        /// </summary>
        [Test]
        public void ADifferingRouteTextureTheAtlasDoesNotPlaceTakesTheOtherRules()
        {
            var bump = new CapturedAtlasCompanion(
                "_BumpMap", 61, GraphicsFormat.R8G8B8A8_UNorm, 64, 64, 7, default, 0);
            var cases = new (string Property, string Fallback, bool OnePlaces, string Detail)[]
            {
                ("_BumpMap", "None", false, "does not place it on a page"),
                ("_BumpMap", "None", true, "does not place it on a page"),
                ("_EmissionMap", "Hidden", false, "cannot follow"),
            };

            foreach (var (property, fallback, onePlaces, detail) in cases)
            {
                var list = new UseList()
                    .Add(0, 0, "red", fallback: fallback, vertices: new[] { 0, 1, 2 },
                        textures: Textures(
                            ("_MainTex", Binding(41)), (property, Binding(61, size: 64))))
                    .Add(0, 1, "blue", fallback: fallback, vertices: new[] { 1, 2, 3 },
                        textures: Textures(
                            ("_MainTex", Binding(42, size: 8)), (property, Binding(62, size: 64))));
                var atlas = new[]
                {
                    onePlaces
                        ? AtlasUseOf(list.Uses[0], 41, bump)
                        : AtlasUseOf(list.Uses[0], 41),
                    AtlasUseOf(list.Uses[1], 42),
                };

                var plan = MergeGroupPlanner.Plan(list.Uses, atlas, NoD4rk, Strict);

                Assert.That(plan.Groups, Is.Empty, property + " " + fallback);
                Assert.That(
                    RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.TextureNotMergeable));
                Assert.That(DetailOf(plan, 0),
                    Does.Contain("'" + property + "'").And.Contain(detail));
            }
        }

        /// <summary>
        /// --- Falsifier 26 (I9.1): a property block that sets a texture
        /// the merge moves to an array. The block's 2D texture would land
        /// on the array property, so the render would change. ---
        /// </summary>
        [Test]
        public void ABlockThatSetsAnArrayTextureRefusesWithPropertyBlockOnDifferingProperty()
        {
            var block = new[] { "_MatCapTex" };
            var list = new UseList()
                .Add(0, 0, "gold", blockNames: block,
                    textures: Textures(("_MatCapTex", Binding(51))))
                .Add(0, 1, "silver", blockNames: block,
                    textures: Textures(("_MatCapTex", Binding(52))));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_MatCapTex'"));
        }

        /// <summary>
        /// Plans two uses whose main textures differ, both admitted by
        /// the atlas capture. The second main texture has
        /// <paramref name="secondSize"/> texels. When
        /// <paramref name="companion"/> is set, each use also binds its
        /// own texture there, and the atlas evidence of both uses places
        /// it on the page.
        /// </summary>
        private static MergePlan PlanMainTexturePair(
            string fallback, int secondSize = 4, string companion = null)
        {
            var first = new List<(string, CapturedTextureBinding)> { ("_MainTex", Binding(41)) };
            var second = new List<(string, CapturedTextureBinding)>
            {
                ("_MainTex", Binding(42, size: secondSize)),
            };
            if (companion != null)
            {
                first.Add((companion, Binding(61)));
                second.Add((companion, Binding(62)));
            }

            var list = new UseList()
                .Add(0, 0, "red", fallback: fallback, vertices: new[] { 0, 1, 2 },
                    textures: Textures(first.ToArray()))
                .Add(0, 1, "blue", fallback: fallback, vertices: new[] { 1, 2, 3 },
                    textures: Textures(second.ToArray()));
            var atlas = companion == null
                ? new[] { AtlasUseOf(list.Uses[0], 41), AtlasUseOf(list.Uses[1], 42) }
                : new[]
                {
                    AtlasUseOf(list.Uses[0], 41, PlacedCompanion(companion, 61)),
                    AtlasUseOf(list.Uses[1], 42, PlacedCompanion(companion, 62)),
                };
            return MergeGroupPlanner.Plan(list.Uses, atlas, NoD4rk, Strict);
        }

        private static CapturedAtlasCompanion PlacedCompanion(string property, int sourceId)
        {
            return new CapturedAtlasCompanion(
                property, sourceId, GraphicsFormat.R8G8B8A8_SRGB, 64, 64, 7, default, 0);
        }

        /// <summary>
        /// --- Falsifier 53 (O3): today's order, which sends a differing
        /// texture to an atlas page whenever the atlas capture places
        /// it. A page keeps only the protected mip levels exact, so far
        /// views change. Under a hidden fallback, main textures of one
        /// shape become array layers, which are exact at every mip
        /// level, and no page is planned. No-op guard: under a visible
        /// fallback the same uses take the page, so the atlas capture
        /// admits them and the array is a choice, not the last route. ---
        /// </summary>
        [Test]
        public void UnderAHiddenFallbackDifferentMainTexturesOfOneShapeBecomeArrayLayers()
        {
            var guard = PlanMainTexturePair("None").Groups.Single();
            Assert.That(guard.TextureRoutes,
                Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.AtlasPage) }),
                "no-op guard: the atlas capture admits both uses");

            var group = PlanMainTexturePair("Hidden").Groups.Single();

            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.AtlasPlan, Is.Null);
            Assert.That(group.Layout.ArrayTextures, Is.EqualTo(new[] { "_MainTex" }));
            Assert.That(group.TextureRoutes,
                Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.ArrayLayer) }));
            var layer = AtlasBudget.TextureBytes(4, 4, GraphicsFormat.R8G8B8A8_SRGB, 1);
            Assert.That(group.TextureBytes, Is.EqualTo(2 * layer));
        }

        /// <summary>
        /// --- Falsifier 54 (O3): a planner that sends every texture
        /// that arrays can hold to an array. The VRChat fallback cannot
        /// sample an array, so a fallback-visible main texture keeps the
        /// atlas route. No-op guard: under a hidden fallback the same
        /// textures become array layers, so the array route admits
        /// them. ---
        /// </summary>
        [Test]
        public void UnderAVisibleFallbackDifferentMainTexturesStayOnTheAtlasRoute()
        {
            var guard = PlanMainTexturePair("Hidden").Groups.Single();
            Assert.That(guard.TextureRoutes,
                Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.ArrayLayer) }),
                "no-op guard: the array route admits both textures");

            var group = PlanMainTexturePair("None").Groups.Single();

            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.AtlasPlan?.Pages, Has.Count.EqualTo(1));
            Assert.That(group.Layout.ArrayTextures, Is.Empty);
            Assert.That(group.TextureRoutes,
                Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.AtlasPage) }));
        }

        /// <summary>
        /// --- Falsifier 55 (O3): a planner that refuses once the array
        /// route fails. Main textures of different sizes cannot share
        /// an array, and the atlas capture admits them, so under a
        /// hidden fallback they still share a page. No-op guard:
        /// without atlas evidence the same uses refuse with the array
        /// route's size detail. ---
        /// </summary>
        [Test]
        public void UnderAHiddenFallbackMainTexturesNoArrayCanHoldTakeTheAtlasRoute()
        {
            var list = new UseList()
                .Add(0, 0, "red", textures: Textures(("_MainTex", Binding(41))))
                .Add(0, 1, "blue", textures: Textures(("_MainTex", Binding(42, size: 8))));
            var guard = Plan(list, Strict);
            Assert.That(guard.Groups, Is.Empty);
            Assert.That(DetailOf(guard, 0), Does.Contain("size, mip count, format or sampler"),
                "no-op guard: no array can hold the two main textures");

            var group = PlanMainTexturePair("Hidden", secondSize: 8).Groups.Single();

            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.AtlasPlan?.Pages, Has.Count.EqualTo(1));
            Assert.That(group.Layout.ArrayTextures, Is.Empty);
            Assert.That(group.TextureRoutes,
                Is.EqualTo(new[] { ("_MainTex", MergeTextureRoute.AtlasPage) }));
        }

        /// <summary>
        /// --- Falsifier 56 (O3): a route decided per property. Once
        /// one differing texture needs the atlas route, UV0 is
        /// rewritten to page coordinates, so a texture the page carries
        /// that stayed in an array would be sampled at page
        /// coordinates. The rim color texture differs, arrays can hold
        /// it, and the page places it. It goes onto the page when the
        /// main texture needs the atlas route: because the fallback
        /// sees it, or because no array can hold it. No-op guard: under
        /// a hidden fallback with main textures of one shape, both
        /// textures become array layers. ---
        /// </summary>
        [Test]
        public void WhenOneTextureNeedsAPageEveryTextureThePageCarriesGoesOnIt()
        {
            var guard = PlanMainTexturePair("Hidden", companion: "_RimColorTex").Groups.Single();
            Assert.That(guard.TextureRoutes,
                Is.EqualTo(new[]
                {
                    ("_MainTex", MergeTextureRoute.ArrayLayer),
                    ("_RimColorTex", MergeTextureRoute.ArrayLayer),
                }),
                "no-op guard: the array route admits both textures");

            foreach (var (fallback, secondSize) in new[] { ("None", 4), ("Hidden", 8) })
            {
                var group = PlanMainTexturePair(
                    fallback, secondSize, companion: "_RimColorTex").Groups.Single();

                Assert.That(group.AtlasPlan?.Pages, Has.Count.EqualTo(1), fallback);
                Assert.That(group.Layout.ArrayTextures, Is.Empty, fallback);
                Assert.That(group.TextureRoutes,
                    Is.EqualTo(new[]
                    {
                        ("_MainTex", MergeTextureRoute.AtlasPage),
                        ("_RimColorTex", MergeTextureRoute.AtlasPage),
                    }),
                    fallback);
            }
        }

        /// <summary>
        /// --- Falsifier 24: split bytes that count the vertex streams
        /// only (H8). Each copy of a skinned vertex with blend shapes
        /// also copies its bone weights and every frame's deltas. ---
        /// </summary>
        [Test]
        public void ASplitVertexCountsItsBoneWeightsAndBlendShapeDeltas()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f),
                    vertices: new[] { 0, 1, 2 }, boneWeightBytes: 41, blendShapeBytes: 80)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f),
                    vertices: new[] { 1, 2, 3 }, boneWeightBytes: 41, blendShapeBytes: 80);

            var plan = Plan(list, Strict);

            var wideVertex = VertexBytes - Uv0Bytes + 16 + 41 + 80;
            Assert.That(
                plan.Groups.Single().AddedBytes,
                Is.EqualTo(2 * 16 + 4 * 8 + 2 * wideVertex));
        }

        /// <summary>
        /// Catches a planner that puts an animated property into the
        /// table, where the animation can no longer reach it, and a
        /// refusal that does not name the property and both values.
        /// Inside one renderer every slot shows the slot 0 value while
        /// the animator runs, but its own value while it does not, so
        /// the two views need equal values (spec section 6.7).
        /// </summary>
        [Test]
        public void AnAnimatedDifferingColorRefusesWithAnimatedPropertyNotAdmitted()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_Color'"));
            Assert.That(DetailOf(plan, 0), Does.Contain("(0, 0, 1, 1)"),
                "the detail names the own value of slot 1");
            Assert.That(DetailOf(plan, 0), Does.Contain("(1, 0, 0, 1)"),
                "the detail names the value slot 0 gives");
        }

        /// <summary>
        /// Catches a planner that refuses every animated property of a
        /// generated group, and one that puts an animated color that
        /// every slot shows alike into the table or into per-ID
        /// uniforms.
        /// </summary>
        [Test]
        public void AnAnimatedColorThatEverySlotSharesStaysOneSharedUniform()
        {
            var list = new UseList()
                .Add(0, 0, "lit", values: RedWithUnlit(0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f))
                .Add(0, 1, "unlit", values: RedWithUnlit(1f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f));

            var plan = Plan(list, Strict);

            var layout = plan.Groups.Single().Layout;
            Assert.That(layout, Is.Not.Null);
            Assert.That(layout.SharedAnimated, Is.EqualTo(new[] { "_Color" }));
            Assert.That(layout.PerIdAnimated, Is.Empty);
            Assert.That(
                layout.Entries.Select(entry => entry.Property),
                Is.EqualTo(new[] { "_AsUnlit" }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        // --- Falsifier 27: a planner that compares the animated values of the slots only with each other. Slot 0 outside the group gives another default, so the slots show it while the animator runs and their own value while it does not. ---
        [Test]
        public void AnAnimatedColorThatDiffersFromTheSlotZeroDefaultRefuses()
        {
            var blue = Color(0f, 0f, 1f);
            var list = new UseList()
                .Add(0, 0, "blue", state: "_Cull:00000000", values: blue,
                    animated: AnimatedColor, slotZero: blue)
                .Add(0, 1, "lit", values: RedWithUnlit(0f), animated: AnimatedColor,
                    slotZero: blue)
                .Add(0, 2, "unlit", values: RedWithUnlit(1f), animated: AnimatedColor,
                    slotZero: blue);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            foreach (var index in new[] { 1, 2 })
            {
                Assert.That(
                    RefusalOf(plan, index),
                    Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
                Assert.That(DetailOf(plan, index), Does.Contain("(1, 0, 0, 1)"));
                Assert.That(DetailOf(plan, index), Does.Contain("(0, 0, 1, 1)"));
            }
        }

        // --- Falsifier 28: a planner that reads a slot 0 without the property as no default at all. Unity then shows zero on every slot, so only a zero color is admitted. ---
        [TestCase(true)]
        [TestCase(false)]
        public void ASlotZeroWithoutTheAnimatedColorAdmitsOnlyAZeroColor(bool zero)
        {
            var color = zero ? 0f : 1f;
            var lacks = new[] { "_Color" };
            var list = new UseList()
                .Add(0, 1, "lit", values: Values(
                        ("_Color", MergeValue.Vector(new Vector4(color, 0f, 0f, color))),
                        ("_AsUnlit", MergeValue.Float(0f))),
                    animated: AnimatedColor, slotZeroLacks: lacks)
                .Add(0, 2, "unlit", values: Values(
                        ("_Color", MergeValue.Vector(new Vector4(color, 0f, 0f, color))),
                        ("_AsUnlit", MergeValue.Float(1f))),
                    animated: AnimatedColor, slotZeroLacks: lacks);

            var plan = Plan(list, Strict);

            if (zero)
            {
                Assert.That(plan.Groups.Single().Layout.SharedAnimated,
                    Is.EqualTo(new[] { "_Color" }));
                Assert.That(plan.Refusals, Is.Empty);
                return;
            }

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(DetailOf(plan, 0), Does.Contain("slot 0 lacks"));
        }

        // --- Falsifier 29: a planner that assumes a default it never read. The slot 0 default is unknown, so the animated color refuses. ---
        [Test]
        public void AnAnimatedColorWithAnUnknownSlotZeroDefaultRefuses()
        {
            var list = new UseList()
                .Add(0, 0, "lit", values: RedWithUnlit(0f), animated: AnimatedColor)
                .Add(0, 1, "unlit", values: RedWithUnlit(1f), animated: AnimatedColor);

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 1),
                Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(DetailOf(plan, 1), Does.Contain("cannot read"));
        }

        // --- Falsifier 30: one shared uniform, or a table entry, for uses of two renderers that show different defaults. Both renderers animate the color with identical curves, and no other slot reads it, so each ID keeps its own uniform, which the animation still reaches. ---
        [Test]
        public void UsesOfTwoRenderersThatShowDifferentDefaultsGetOneUniformPerId()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f), curves: Curves("same"),
                    readingSlots: Reading(0));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(verdict.Refusal, Is.EqualTo(MergeUseRefusal.None), verdict.Detail);
            Assert.That(verdict.PerIdAnimated, Is.EqualTo(new[] { "_Color" }));
            Assert.That(verdict.SharedAnimated, Is.Empty);
            Assert.That(verdict.Entries, Is.Empty,
                "an animated property never becomes a table entry");
            Assert.That(verdict.NeedsGeneration, Is.True);
        }

        // --- Falsifier 33: per-ID uniforms with a member on a renderer that no curve binds. The rewrite would copy the other renderer's curves onto it, so its slots would follow an animation that never reached them. ---
        [Test]
        public void PerIdUniformsRefuseAMemberOnARendererThatNoCurveBinds()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(
                verdict.Refusal, Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(verdict.Detail, Does.Contain("'Body1'"));
            Assert.That(verdict.Detail, Does.Contain("no curve"));
        }

        // --- Falsifier 34: per-ID uniforms on a renderer where a slot outside the group reads the property. That slot keeps the plain uniform, whose default the animator would then take from the merged material, a copy of another renderer's ID 0. ---
        [Test]
        public void PerIdUniformsRefuseWhereASlotOutsideTheGroupReadsTheProperty()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0, 2))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f), curves: Curves("same"),
                    readingSlots: Reading(0));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(
                verdict.Refusal, Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(verdict.Detail, Does.Contain("Slot 2"));
            Assert.That(verdict.Detail, Does.Contain("'Body0'"));
        }

        // --- Falsifier 35: per-ID uniforms for renderers that animate the property differently, or whose curves the capture did not record. One copy of the curves cannot serve both, and the write would throw on avatar input. ---
        [TestCase("other")]
        [TestCase(null)]
        public void PerIdUniformsRefuseRenderersWhoseCurvesDiffer(string secondCurves)
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f),
                    curves: secondCurves == null ? null : Curves(secondCurves),
                    readingSlots: Reading(0));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(
                verdict.Refusal, Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(verdict.Detail, Does.Contain("differently"));
        }

        private static IDictionary<string, string> Curves(string signature)
        {
            return new Dictionary<string, string> { ["_Color"] = signature };
        }

        private static IDictionary<string, IReadOnlyList<int>> Reading(params int[] slots)
        {
            return new Dictionary<string, IReadOnlyList<int>> { ["_Color"] = slots };
        }

        // --- Falsifier 31: per-ID uniforms where the merged material leaves slot 0. The animator then takes each per-ID default from another material, so the use refuses. ---
        [Test]
        public void PerIdUniformsRefuseWhereTheMergedMaterialWouldNotSitInSlotZero()
        {
            var list = new UseList()
                .Add(0, 1, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(
                verdict.Refusal, Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(verdict.Detail, Does.Contain("slot 0"));
            Assert.That(verdict.Detail, Does.Contain("'Body0'"));
        }

        // --- Falsifier 32: a planner that needs a slot 0 default on every renderer. A renderer that no curve binds shows its own values, so its use needs none. ---
        [Test]
        public void AUseOnARendererThatNoCurveBindsNeedsNoSlotZeroDefault()
        {
            var list = new UseList()
                .Add(0, 0, "lit", values: RedWithUnlit(0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f))
                .Add(1, 0, "unlit", values: RedWithUnlit(1f));

            var verdict = Stage2Of(list, 0, 1);

            Assert.That(verdict.Refusal, Is.EqualTo(MergeUseRefusal.None), verdict.Detail);
            Assert.That(verdict.SharedAnimated, Is.EqualTo(new[] { "_Color" }));
            Assert.That(
                verdict.Entries.Select(entry => entry.Property),
                Is.EqualTo(new[] { "_AsUnlit" }));
        }

        private static readonly string[] AnimatedColor = { "_Color" };

        private static IDictionary<string, MergeValue> RedWithUnlit(float asUnlit)
        {
            return Values(
                ("_Color", MergeValue.Vector(new Vector4(1f, 0f, 0f, 1f))),
                ("_AsUnlit", MergeValue.Float(asUnlit)));
        }

        private static MergeStageTwoRules.Stage2Verdict Stage2Of(
            UseList list, params int[] members)
        {
            return MergeStageTwoRules.Stage2(
                new MergeGroupPlanner.Context(
                    list.Uses, new CapturedAtlasUse[list.Uses.Count], Strict),
                members.ToList());
        }

        // --- shared groups for d4rk ------------------------------------------

        /// <summary>
        /// A renderer d4rk might merge, named and meshed as the use list
        /// names and meshes it.
        /// </summary>
        private static (int, string, int, int, int, int) MayMerge(
            int renderer, int uv0Dimension = 2, int vertexCount = 4, int mesh = 0)
        {
            return (renderer, "Body" + renderer, mesh == 0 ? 1000 + renderer : mesh,
                vertexCount, uv0Dimension, uv0Dimension * 4);
        }

        /// <summary>The Standard presence with its predicted groups and renderers.</summary>
        private static MergeD4rkSharing Standard(
            int[][] groups, params (int, string, int, int, int, int)[] mayMerge)
        {
            return new MergeD4rkSharing(
                groups.Select(group => new D4rkPredictedGroup(group)),
                MergeUseRefusal.None,
                string.Empty,
                mayMerge);
        }

        private static MergeD4rkSharing Refusing(D4rkPresence presence)
        {
            var generated = MergeD4rkSharing.GeneratedRefusalOf(presence);
            return new MergeD4rkSharing(
                new D4rkPredictedGroup[0],
                generated.Refusal,
                generated.Detail,
                new (int, string, int, int, int, int)[0]);
        }

        private static MergePlan Plan(
            UseList list, MergePlanSettings settings, MergeD4rkSharing d4rk)
        {
            return MergeGroupPlanner.Plan(
                list.Uses, new CapturedAtlasUse[list.Uses.Count], d4rk, settings);
        }

        // --- Falsifier 36: a shared group whose IDs restart on each renderer, so both renderers draw ID 0 once d4rk merges them, or one that takes a renderer outside the predicted d4rk group. Renderers 0 and 1 merge, renderer 2 stays apart. ---
        [Test]
        public void UsesOfTwoRenderersD4rkMergesFormOneSharedGeneratedGroupWithIdsUniqueAcrossThem()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f))
                .Add(2, 0, "green", values: Color(0f, 1f, 0f));
            var d4rk = Standard(
                new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1), MayMerge(2));

            var plan = Plan(list, Strict, d4rk);

            var group = plan.Groups.Single();
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk),
                "the write marks the uses of such a group as dependent on d4rk");
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.IdOfUse[0], Is.EqualTo(0));
            Assert.That(group.IdOfUse[1], Is.EqualTo(1));
            Assert.That(group.Layout.IdCount, Is.EqualTo(2));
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
                .Add(0, 0, "red", queue: queue, blended: blended, zWrite: zWrite,
                    values: Color(1f, 0f, 0f))
                .Add(1, 0, "blue", queue: queue, blended: blended, zWrite: zWrite,
                    values: Color(0f, 0f, 1f));

            var plan = Plan(
                list, Strict, Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));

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

        // --- Falsifier 38: a planner that writes the material ID while d4rk writes UV0.zw itself, rewrites every shader, or runs in a way AMUSE cannot predict (R15, R17). Every generated group of the avatar refuses with the cause, and live-equal slots still collapse. ---
        [TestCase("PendingWithIdChannelOptions", "IdChannelDisabledByD4rk")]
        [TestCase("PendingWithShaderRewrite", "ShaderRewrittenByD4rk")]
        [TestCase("PendingUnknownSettings", "IdChannelWouldChangeD4rkMerge")]
        [TestCase("VersionNotPinned", "IdChannelWouldChangeD4rkMerge")]
        [TestCase("MultipleComponents", "IdChannelWouldChangeD4rkMerge")]
        public void APresenceWithoutAPredictableIdChannelRefusesEveryGeneratedGroupWhileCanonicalGroupsRun(
            string presenceName, string refusalName)
        {
            var presence = (D4rkPresence)Enum.Parse(typeof(D4rkPresence), presenceName);
            var refusal = (MergeUseRefusal)Enum.Parse(typeof(MergeUseRefusal), refusalName);
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f))
                .Add(1, 0, "same")
                .Add(1, 1, "same");
            Assert.That(
                Plan(list, Strict).Groups.Select(group => group.Stage),
                Is.EqualTo(new[] { MergeStage.Generated, MergeStage.Canonical }),
                "fixture precondition: without d4rk the first pair generates");

            var plan = Plan(list, Strict, Refusing(presence));

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(refusal));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(refusal));
            Assert.That(DetailOf(plan, 0), Does.Contain("d4rk"));
        }

        // --- Falsifier 39 (R17): a planner that writes the material ID on a renderer d4rk might merge while another renderer d4rk might merge cannot take a widened UV0. d4rk merges only renderers whose UV0 uses zw alike, so that merge would stop. A renderer d4rk never merges still generates. ---
        [TestCase(4, "already uses UV0.zw")]
        [TestCase(0, "has no UV0")]
        public void ARendererD4rkMightMergeWithoutATwoComponentUv0RefusesTheIdOnEveryRendererD4rkMightMerge(
            int uv0Dimension, string cause)
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f))
                .Add(2, 0, "red", values: Color(1f, 0f, 0f))
                .Add(2, 1, "blue", values: Color(0f, 0f, 1f));

            var plan = Plan(
                list, Strict, Standard(new int[0][], MayMerge(0), MayMerge(1, uv0Dimension)));

            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.IdChannelWouldChangeD4rkMerge));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.IdChannelWouldChangeD4rkMerge));
            Assert.That(DetailOf(plan, 0), Does.Contain("'Body1'").And.Contain(cause));
            var group = plan.Groups.Single();
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(
                group.FixedCosts.Select(cost => cost.Key),
                Has.No.Member(MergeD4rkSharing.WideningCostKey),
                "nothing widens the renderers d4rk might merge");
        }

        // --- Falsifier 40 (R17): the UV0 widening of the renderers d4rk might merge charged with every generated group, counted per renderer instead of per mesh, or counted again in a clone. It is one fixed cost that every generated group on such a renderer needs and only the first holds. Renderer 3 shares the mesh of renderer 0. ---
        [Test]
        public void TheUv0WideningOfEveryRendererD4rkMightMergeIsOneFixedCostThatTheFirstGroupHolds()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f))
                .Add(2, 0, "red", values: Color(1f, 0f, 0f))
                .Add(2, 1, "blue", values: Color(0f, 0f, 1f));
            var d4rk = Standard(
                new int[0][],
                MayMerge(0),
                MayMerge(1, vertexCount: 10),
                MayMerge(2),
                MayMerge(3, mesh: 1000));
            const long widening = 4 * 8 + 10 * 8 + 4 * 8;
            Assert.That(d4rk.WideningBytes, Is.EqualTo(widening),
                "each mesh widens once from two to four floats");

            var plan = Plan(list, Strict, d4rk);

            Assert.That(plan.Groups, Has.Count.EqualTo(2));
            foreach (var group in plan.Groups)
            {
                Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
                Assert.That(
                    group.FixedCosts,
                    Is.EqualTo(new[] { (MergeD4rkSharing.WideningCostKey, widening) }),
                    "the clone grows by no UV0 bytes of its own");
            }

            Assert.That(plan.Groups[0].ChargedCosts, Is.EqualTo(new[] { MergeD4rkSharing.WideningCostKey }));
            Assert.That(plan.Groups[1].ChargedCosts, Is.Empty);
            Assert.That(
                plan.Groups.Sum(group => group.AddedBytes),
                Is.EqualTo(widening + plan.Groups.Sum(group => group.Layout.TableBytes)));
        }

        // --- Falsifier 41: per-ID animated uniforms in a shared group while another renderer of the predicted d4rk group holds none of its uses. The write copies the curves of the per-ID uniforms onto every renderer d4rk merges, and AMUSE never compared the curves of that renderer. Renderer 2 holds a use of another class, so a check for any use of the renderer would miss it. ---
        [Test]
        public void PerIdUniformsRefuseWhenARendererD4rkMergesHoldsNoneOfTheGroupsUses()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(2, 0, "cutout", queue: 2450);
            var pairOnly = Plan(
                list, Strict,
                Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1), MayMerge(2)));
            Assert.That(
                pairOnly.Groups.Single().Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk),
                "fixture precondition: without renderer 2 the pair shares");

            var plan = Plan(
                list, Strict,
                Standard(new[] { new[] { 0, 1, 2 } }, MayMerge(0), MayMerge(1), MayMerge(2)));

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_Color'").And.Contain("holds none of the slots"));
        }

        // --- Falsifier 42: a refused shared candidate that drops its live-equal uses, or that shares a live-equal class found on one renderer only. The candidate refuses with NoMergeModel, because the remainders differ. Its live-equal uses on both renderers still share one material, the live-equal pair on renderer 0 still collapses within its renderer, and the use left alone names the cause. ---
        [Test]
        public void ARefusedSharedCandidateKeepsItsLiveEqualUsesOfTwoRenderersAsOneCanonicalGroup()
        {
            var list = new UseList()
                .Add(0, 0, "same")
                .Add(0, 1, "red", values: Color(1f, 0f, 0f), remainder: "tag=A;")
                .Add(0, 2, "red", values: Color(1f, 0f, 0f), remainder: "tag=A;")
                .Add(1, 0, "same")
                .Add(1, 1, "blue", values: Color(0f, 0f, 1f), remainder: "tag=B;");

            var plan = Plan(
                list, Strict, Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));

            var shared = plan.Groups.Single(group => group.Mode == MergeGroupMode.SharedForD4rk);
            Assert.That(shared.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(shared.UseIndices, Is.EqualTo(new[] { 0, 3 }));
            var within = plan.Groups.Single(group => group.Mode == MergeGroupMode.WithinRenderer);
            Assert.That(within.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(within.UseIndices, Is.EqualTo(new[] { 1, 2 }),
                "a live-equal class on one renderer goes back to within-renderer planning");
            Assert.That(plan.Groups, Has.Count.EqualTo(2));
            Assert.That(RefusalOf(plan, 4), Is.EqualTo(MergeUseRefusal.NoMergeModel));
            Assert.That(DetailOf(plan, 4), Does.Contain("cannot hold per slot"));
        }

        // --- Falsifier 43: per-ID uniforms refused because each renderer's property block sets the animated property. Unity applies an animated material property through the renderer's property block, so the animator writes that block, and the curve rewrite moves those curves onto the per-ID uniforms. The end-to-end build shows such blocks once the animator binds. A block on a property no curve animates still refuses. ---
        [TestCase(true)]
        [TestCase(false)]
        public void APropertyBlockOnAnAnimatedPropertyDoesNotRefusePerIdUniforms(bool animated)
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), blockNames: AnimatedColor,
                    animated: animated ? AnimatedColor : null,
                    slotZero: Color(1f, 0f, 0f), curves: animated ? Curves("same") : null,
                    readingSlots: animated ? Reading(0) : null)
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), blockNames: AnimatedColor,
                    animated: animated ? AnimatedColor : null,
                    slotZero: Color(0f, 0f, 1f), curves: animated ? Curves("same") : null,
                    readingSlots: animated ? Reading(0) : null);

            var verdict = Stage2Of(list, 0, 1);

            if (animated)
            {
                Assert.That(verdict.Refusal, Is.EqualTo(MergeUseRefusal.None), verdict.Detail);
                Assert.That(verdict.PerIdAnimated, Is.EqualTo(new[] { "_Color" }));
                return;
            }

            Assert.That(
                verdict.Refusal, Is.EqualTo(MergeUseRefusal.PropertyBlockOnDifferingProperty));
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
                .Add(0, 0, "x", values: Color(1f, 0f, 0f))
                .Add(0, 1, "y", state: OtherCull)
                .Add(1, 0, "z", state: "_Cull:00000000")
                .Add(1, 1, "x'", values: Color(0f, 0f, 1f));

            var plan = Plan(
                list,
                allowDrawOrderChange ? AllowDrawOrder : Strict,
                Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));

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
                .Add(0, 0, "p", values: Color(1f, 0f, 0f))
                .Add(0, 1, "q", state: OtherCull)
                .Add(1, 0, "q", state: OtherCull)
                .Add(1, 1, "p'", values: Color(0f, 0f, 1f));

            var plan = Plan(
                list, Strict, Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));

            var group = plan.Groups.Single();
            Assert.That(group.Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        // --- Falsifier 46 (C12.1): a draw-order rule that refuses every later class on a renderer with several shared slots. A = [P, P, Q] and B = [P', Q']: d4rk draws [P+P'+P', Q+Q'], which keeps the order of both renderers, so both classes share, and the generated group numbers its four IDs renderer by renderer. ---
        [Test]
        public void SharedGroupsWithSeveralSlotsPerRendererKeepTheirOrderAndShare()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "green", values: Color(0f, 1f, 0f))
                .Add(0, 2, "q", state: OtherCull)
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f))
                .Add(1, 1, "q", state: OtherCull);

            var plan = Plan(
                list, Strict, Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));

            Assert.That(plan.Refusals, Is.Empty);
            var generated = SharedGroupOf(plan, 0);
            Assert.That(generated.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(generated.UseIndices, Is.EqualTo(new[] { 0, 1, 3 }));
            Assert.That(
                new[] { generated.IdOfUse[0], generated.IdOfUse[1], generated.IdOfUse[3] },
                Is.EqualTo(new[] { 0, 1, 2 }));
            var canonical = SharedGroupOf(plan, 2);
            Assert.That(canonical.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(canonical.UseIndices, Is.EqualTo(new[] { 2, 4 }));
            Assert.That(
                canonical.PlacementDependencies, Is.EqualTo(new[] { (3, 0) }),
                "Q' keeps its order only while P' joins the group of P");
            Assert.That(generated.PlacementDependencies, Is.Empty);
        }

        // --- Falsifier 48 (C12.1): a group kept although the group whose placement it relies on does not form. In the F46 pattern, the Q group keeps B's order only while P' moves ahead with P. Once anything drops the P group, the Q group must drop too. ---
        [Test]
        public void AGroupThatReliesOnTheDrawPlaceOfADroppedGroupIsAnOrphan()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "q", state: OtherCull)
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f))
                .Add(1, 1, "q", state: OtherCull);
            var plan = Plan(
                list, Strict, Standard(new[] { new[] { 0, 1 } }, MayMerge(0), MayMerge(1)));
            var groups = plan.Groups.ToList();
            var generated = groups.IndexOf(SharedGroupOf(plan, 0));
            var canonical = groups.IndexOf(SharedGroupOf(plan, 1));

            Assert.That(
                MergeGroupPlanner.PlacementOrphans(list.Uses, plan.Groups, new HashSet<int>()),
                Is.Empty, "nothing relies on a group that forms");
            var orphans = MergeGroupPlanner.PlacementOrphans(
                list.Uses, plan.Groups, new HashSet<int> { generated });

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
                .Add(1, 0, "red", values: Color(1f, 0f, 0f))
                .Add(1, 1, "q", state: OtherCull)
                .Add(2, 0, "blue", values: Color(0f, 0f, 1f))
                .Add(2, 1, "q", state: OtherCull);

            var plan = Plan(
                list, Strict,
                Standard(new[] { new[] { 0, 1, 2 } }, MayMerge(0), MayMerge(1), MayMerge(2)));

            Assert.That(SharedGroupOf(plan, 1).Stage, Is.EqualTo(MergeStage.Generated),
                "fixture precondition: P and P' share a generated material");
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

        // --- Falsifier 47 (I12.1, R19): per-ID uniforms while a renderer that d4rk might merge outside the predicted group animates the property. AMUSE reads a superset of d4rk's clips, so d4rk may merge that renderer with the group, and the per-ID curves AMUSE writes only on the predicted renderers would then stop that merge. A curve of another property there does not refuse. ---
        [TestCase("material._Color.r", true)]
        [TestCase("material._Cutoff", false)]
        public void PerIdUniformsRefuseWhenARendererD4rkMightAlsoMergeAnimatesTheProperty(
            string otherBinding, bool refuses)
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: AnimatedColor,
                    slotZero: Color(1f, 0f, 0f), curves: Curves("same"),
                    readingSlots: Reading(0))
                .Add(1, 0, "blue", values: Color(0f, 0f, 1f), animated: AnimatedColor,
                    slotZero: Color(0f, 0f, 1f), curves: Curves("same"),
                    readingSlots: Reading(0));
            var d4rk = new MergeD4rkSharing(
                new[] { new D4rkPredictedGroup(new[] { 0, 1 }) },
                MergeUseRefusal.None,
                string.Empty,
                new[] { MayMerge(0), MayMerge(1), MayMerge(2) },
                new Dictionary<int, string>
                {
                    [0] = string.Empty,
                    [1] = string.Empty,
                    [2] = "clip 1\nUnityEngine.SkinnedMeshRenderer|" + otherBinding + "|0,1\n",
                });

            var plan = Plan(list, Strict, d4rk);

            if (!refuses)
            {
                Assert.That(plan.Groups.Single().Mode, Is.EqualTo(MergeGroupMode.SharedForD4rk));
                return;
            }

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
            Assert.That(DetailOf(plan, 0), Does.Contain("'Body2'").And.Contain("'_Color'"));
        }

        /// <summary>
        /// Catches a planner that puts a value no lilToon code reads into
        /// the table, which the generator rejects with a throw, and one
        /// that refuses it although it has no render effect.
        /// </summary>
        [Test]
        public void AVersionStampThatNoShaderCodeReadsIsIgnored()
        {
            var list = new UseList()
                .Add(0, 0, "old", values: Values(
                    ("_lilToonVersion", MergeValue.Int(44))))
                .Add(0, 1, "new", values: Values(
                    ("_lilToonVersion", MergeValue.Int(45))));

            var plan = Plan(list, Strict);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical),
                "one material renders both, so no table is needed");
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        /// <summary>
        /// Catches a planner that puts a property into the table that the
        /// generated input base cannot read, so the generator throws, and
        /// one that ignores it although lilToon reads it.
        /// </summary>
        [Test]
        public void APropertyThatLilToonReadsWithoutATableRouteRefusesWithNoMergeModel()
        {
            var list = new UseList()
                .Add(0, 0, "off", values: Values(
                    ("_UseClippingCanceller", MergeValue.Int(0))))
                .Add(0, 1, "on", values: Values(
                    ("_UseClippingCanceller", MergeValue.Int(1))));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.NoMergeModel));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_UseClippingCanceller'"));
        }

        /// <summary>
        /// Catches a planner whose layout the generator rejects: a
        /// property of the wrong kind, or one the input base lacks. The
        /// ignored version stamp stays out of the table.
        /// </summary>
        [Test]
        public void APlannedLayoutAlwaysGenerates()
        {
            var list = new UseList()
                .Add(0, 0, "a", values: Values(
                    ("_Color", MergeValue.Vector(new Vector4(1f, 0f, 0f, 1f))),
                    ("_AsUnlit", MergeValue.Float(0f)),
                    ("_lilToonVersion", MergeValue.Int(44))))
                .Add(0, 1, "b", values: Values(
                    ("_Color", MergeValue.Vector(new Vector4(0f, 0f, 1f, 1f))),
                    ("_AsUnlit", MergeValue.Float(1f)),
                    ("_lilToonVersion", MergeValue.Int(45))));

            var plan = Plan(list, Strict);

            var layout = plan.Groups.Single().Layout;
            Assert.That(
                layout.Entries.Select(entry => entry.Property),
                Is.EqualTo(new[] { "_AsUnlit", "_Color" }));
            Assert.That(
                () => LilToonMergeShaderGenerator.Generate(Row, layout),
                Throws.Nothing);
        }

        // --- Falsifier 16: a planner that reads two different live keys with equal captured values as a merge with an empty table, although the difference is one the model does not see. ---
        [Test]
        public void ALiveKeyDifferenceThatNoCapturedValueShowsRefusesWithNoMergeModel()
        {
            var list = new UseList()
                .Add(0, 0, "a", values: Color(1f, 0f, 0f))
                .Add(0, 1, "b", values: Color(1f, 0f, 0f));

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.NoMergeModel));
        }

        // --- Falsifier 17: a generated group that copies a fallback-visible value the table does not hold from its ID 0 use. Slot 1 saved another stale _Glossiness, which the VRChat fallback reads. ---
        [Test]
        public void ADifferentFallbackValueOutsideTheTableRefusesWithFallbackValueDiffers()
        {
            var list = new UseList()
                .Add(0, 0, "a", fallback: "",
                    values: Values(("_AsUnlit", MergeValue.Float(0f))),
                    remainder: "f:_Glossiness=0.2", nonFallbackRemainder: "rest")
                .Add(0, 1, "b", fallback: "",
                    values: Values(("_AsUnlit", MergeValue.Float(1f))),
                    remainder: "f:_Glossiness=0.9", nonFallbackRemainder: "rest");

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
            Assert.That(
                RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
            Assert.That(DetailOf(plan, 0), Does.Contain("_Glossiness"));
        }

        /// <summary>
        /// Catches a generated group that drops any other material
        /// state outside the table, such as an override tag.
        /// </summary>
        [Test]
        public void AnyOtherDifferenceOutsideTheTableRefusesWithNoMergeModel()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), remainder: "tag=A;")
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), remainder: "tag=B;");

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.NoMergeModel));
            Assert.That(DetailOf(plan, 0), Does.Contain("tag"));
        }

        /// <summary>
        /// Catches a planner that collapses uses whose only table
        /// difference is ignored, although they differ in a
        /// fallback-visible value outside the table. The first
        /// material would then draw both.
        /// </summary>
        [Test]
        public void AnIgnoredOnlyDifferenceDoesNotCollapseADifferentRemainder()
        {
            var list = new UseList()
                .Add(0, 0, "old",
                    values: Values(("_lilToonVersion", MergeValue.Int(44))),
                    remainder: "f:_Glossiness=0.2", nonFallbackRemainder: "rest")
                .Add(0, 1, "new",
                    values: Values(("_lilToonVersion", MergeValue.Int(45))),
                    remainder: "f:_Glossiness=0.9", nonFallbackRemainder: "rest");

            var plan = Plan(list, Strict);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));
        }

        // --- Falsifier 18: a byte count that misses the index buffer, which grows to 32-bit indices once a split passes 65535 vertices. ---
        [Test]
        public void ASplitPastTheSixteenBitIndexLimitCountsTheWiderIndexBuffer()
        {
            const int vertexCount = 65535;
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), vertices: new[] { 0, 1, 2 },
                    vertexCount: vertexCount, indexCount: 6, indexBytes: 2)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), vertices: new[] { 2, 3, 4 },
                    vertexCount: vertexCount, indexCount: 6, indexBytes: 2);
            var wide = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), vertices: new[] { 0, 1, 2 },
                    vertexCount: vertexCount, indexCount: 6, indexBytes: 4)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), vertices: new[] { 2, 3, 4 },
                    vertexCount: vertexCount, indexCount: 6, indexBytes: 4);

            // The table holds one color per ID.
            var widened = 2 * 16 + (long)vertexCount * 8 + (VertexBytes - Uv0Bytes + 16);
            Assert.That(
                Plan(list, Strict).Groups.Single().AddedBytes,
                Is.EqualTo(widened + 6 * 2),
                "6 indices grow from 2 to 4 bytes each");
            Assert.That(
                Plan(wide, Strict).Groups.Single().AddedBytes,
                Is.EqualTo(widened),
                "32-bit indices do not grow");
        }

        // --- Falsifier 19: a planner that throws, and so blocks the build and the preview, when the installed lilToon sources differ from the pinned bytes. ---
        [Test]
        public void ChangedLilToonSourcesRefuseWithNoMergeModelInsteadOfThrowing()
        {
            var attested = LilToonMergeShaderGenerator.ReadAttestedSources(Row);
            var includes = attested.IncludeTexts.ToDictionary(
                pair => pair.Key, pair => pair.Value);
            includes["lil_common_input_base.hlsl"] += "\n// changed\n";
            var changed = new LilToonMergeShaderGenerator.Sources(
                attested.ShaderRowName,
                attested.RowText,
                attested.PassText,
                attested.ShaderFolder,
                attested.IncludeTree,
                includes);
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f));

            MergePlan plan;
            LilToonMergeShaderGenerator.InstalledSourcesForTests = row => changed;
            try
            {
                plan = Plan(list, Strict);
            }
            finally
            {
                LilToonMergeShaderGenerator.InstalledSourcesForTests = null;
            }

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.NoMergeModel));
            Assert.That(DetailOf(plan, 0), Does.Contain("lil_common_input_base.hlsl"));
        }

        private static IDictionary<string, CapturedTextureBinding> Texture(
            int instanceId, Vector4 scaleOffset)
        {
            return new Dictionary<string, CapturedTextureBinding>
            {
                ["_MainTex"] = new CapturedTextureBinding(
                    instanceId,
                    4,
                    4,
                    1,
                    GraphicsFormat.R8G8B8A8_SRGB,
                    UnityEngine.Rendering.TextureDimension.Tex2D,
                    default,
                    MergeValue.Vector(scaleOffset)),
            };
        }

        /// <summary>
        /// One bound 2D texture of <paramref name="size"/> texels with one
        /// mip and identity tiling, or an empty binding for id 0.
        /// </summary>
        private static CapturedTextureBinding Binding(
            int instanceId,
            int size = 4,
            AtlasSamplerFacts sampler = default,
            GraphicsFormat format = GraphicsFormat.R8G8B8A8_SRGB)
        {
            var identity = MergeValue.Vector(new Vector4(1f, 1f, 0f, 0f));
            return instanceId == 0
                ? new CapturedTextureBinding(
                    0, 0, 0, 0, GraphicsFormat.None,
                    UnityEngine.Rendering.TextureDimension.None, default, identity)
                : new CapturedTextureBinding(
                    instanceId, size, size, 1, format,
                    UnityEngine.Rendering.TextureDimension.Tex2D, sampler, identity);
        }

        private static IDictionary<string, CapturedTextureBinding> Textures(
            params (string Property, CapturedTextureBinding Binding)[] bindings)
        {
            return bindings.ToDictionary(pair => pair.Property, pair => pair.Binding);
        }

        /// <summary>
        /// The atlas evidence of a use whose 64 by 64 main texture
        /// <paramref name="sourceId"/> the atlas capture admitted, with
        /// UV0 inside the unit square.
        /// </summary>
        private static CapturedAtlasUse AtlasUseOf(
            CapturedMergeUse use,
            int sourceId,
            params CapturedAtlasCompanion[] companions)
        {
            return new CapturedAtlasUse(
                use.RendererIndex,
                use.SlotIndex,
                use.SubmeshIndex,
                use.ShaderRowName,
                sourceId,
                GraphicsFormat.R8G8B8A8_SRGB,
                64,
                64,
                7,
                new AtlasSamplerFacts(
                    FilterMode.Bilinear,
                    UnityEngine.TextureWrapMode.Repeat,
                    UnityEngine.TextureWrapMode.Repeat,
                    0,
                    0f),
                new AtlasUvRect(0d, 0d, 1d, 1d),
                "atlas key " + use.LiveValueKey,
                new string[0],
                use.CaptureOrder,
                companions);
        }
    }
}
