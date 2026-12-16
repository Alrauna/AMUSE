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
            new MergePlanSettings(0, false, false);

        private static readonly MergePlanSettings AllowDrawOrder =
            new MergePlanSettings(0, true, false);

        private static readonly IReadOnlyList<D4rkPredictedGroup> NoD4rk =
            new List<D4rkPredictedGroup>();

        /// <summary>
        /// Builds one captured use. The capture order follows the list
        /// position, as the capture assigns it. The header follows the
        /// capture's fact lines. Its VRChat fallback is hidden unless a
        /// test names another one, so no value is fallback-visible.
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
                int indexBytes = 2)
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
                    !blended,
                    mesh == 0 ? 1000 + renderer : mesh,
                    uv0Dimension,
                    uv0Dimension == 0 ? 0 : uv0Dimension * 4,
                    vertexCount,
                    VertexBytes - Uv0Bytes + uv0Dimension * 4,
                    indexCount,
                    indexBytes,
                    vertices ?? new int[0],
                    unadmittedSlots ?? new int[0],
                    swappedSlots ?? (swapped ? new[] { slot } : new int[0]),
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
                () => MergeGroupPlanner.Plan(null, NoD4rk, Strict),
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
                group.AddedBytes, Is.EqualTo(6 * 8),
                "UV0 grows by two floats on each of the 6 vertices");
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
                Is.EqualTo(4 * 8 + 2 * wideVertex));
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
                Is.EqualTo(new[] { 4L * 8, 0L }));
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

        // --- Falsifier 13: a planner that writes the ID on a renderer whose swap targets it never saw. Live-equal slots still collapse. ---
        [Test]
        public void ASwappedSlotRefusesStageTwoButLiveEqualSlotsStillCollapse()
        {
            var swaps = new[] { 3 };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), swappedSlots: swaps)
                .Add(0, 1, "red", values: Color(1f, 0f, 0f), swappedSlots: swaps)
                .Add(0, 2, "blue", values: Color(0f, 0f, 1f), swappedSlots: swaps)
                .Add(0, 3, "red", values: Color(1f, 0f, 0f), swapped: true,
                    swappedSlots: swaps);

            var plan = Plan(list, AllowDrawOrder);

            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                RefusalOf(plan, 2),
                Is.EqualTo(MergeUseRefusal.IdChannelReadByMaterial));
            Assert.That(DetailOf(plan, 2), Does.Contain("swap targets"));
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.None));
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

        /// <summary>
        /// Catches a planner that merges different textures, or equal
        /// textures with different tiling, before texture routes exist.
        /// </summary>
        [Test]
        public void ADifferentTextureTilingRefusesWithTextureNotMergeable()
        {
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f),
                    textures: Texture(42, new Vector4(1f, 1f, 0f, 0f)))
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f),
                    textures: Texture(42, new Vector4(2f, 2f, 0f, 0f)));

            var plan = Plan(list, Strict);

            Assert.That(
                RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.TextureNotMergeable));
            Assert.That(DetailOf(plan, 0), Does.Contain("'_MainTex'"));
        }

        /// <summary>
        /// Catches a planner that puts an animated property into the
        /// table, where the animation can no longer reach it.
        /// </summary>
        [Test]
        public void AnAnimatedDifferingColorRefusesWithAnimatedPropertyNotAdmitted()
        {
            var animated = new[] { "_Color" };
            var list = new UseList()
                .Add(0, 0, "red", values: Color(1f, 0f, 0f), animated: animated)
                .Add(0, 1, "blue", values: Color(0f, 0f, 1f), animated: animated);

            var plan = Plan(list, Strict);

            Assert.That(
                RefusalOf(plan, 0),
                Is.EqualTo(MergeUseRefusal.AnimatedPropertyNotAdmitted));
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

            var widened = (long)vertexCount * 8 + (VertexBytes - Uv0Bytes + 16);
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
                    default,
                    MergeValue.Vector(scaleOffset)),
            };
        }
    }
}
