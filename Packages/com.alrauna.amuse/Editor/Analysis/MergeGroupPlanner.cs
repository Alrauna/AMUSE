using System;
using System.Collections.Generic;
using System.Globalization;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Plans the merge groups of one avatar from its captured uses.
    /// The planner reads immutable evidence and the attested lilToon
    /// sources, and returns a plan. Spec sections 6.3, 6.4, 6.6 and
    /// 6.8.
    /// <para>
    /// Inside one renderer, the unswapped uses with equal
    /// <see cref="CapturedMergeUse.HeaderKey"/> form candidate runs.
    /// Draw order decides the runs:
    /// </para>
    /// <list type="bullet">
    /// <item>Members are contiguous when every submesh between two of
    /// them is a captured, unswapped use of another queue. A submesh
    /// the capture refused, a swapped use, or a use of the same queue
    /// breaks the run, because its draw could sit between them.</item>
    /// <item>Blended members merge only in contiguous runs. Opaque and
    /// cutout members merge across a break only with Allow Draw Order
    /// Change.</item>
    /// <item>A member cut off from every partner refuses with
    /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>.</item>
    /// <item>A slot with its own property block never joins, and no
    /// group forms that would give such a slot a new index. Both
    /// refuse with
    /// <see cref="MergeUseRefusal.PropertyBlockOnDifferingProperty"/>.</item>
    /// </list>
    /// <para>
    /// A run whose uses are all live-equal (equal
    /// <see cref="CapturedMergeUse.LiveValueKey"/>) is a canonical
    /// group (stage 1). Any other run becomes a generated group (stage
    /// 2) when the ID channel is free, every texture has a route, every
    /// use holds the same <see cref="CapturedMergeUse.RemainderKey"/>
    /// (the merged material copies everything outside the table and
    /// the textures from its ID 0 use), and every differing table
    /// property has a table route or is ignored. Each use gets its own
    /// ID, in submesh order. A run that cannot become a generated group
    /// refuses its uses with the first failing rule, and its
    /// live-equal uses still form canonical groups where draw order
    /// allows. A run beyond <see cref="MergeTableLayout.MaximumIdCount"/>
    /// IDs or <see cref="MergeTableLayout.MaximumTableBytes"/> splits
    /// into groups in submesh order, and a use left alone refuses with
    /// <see cref="MergeUseRefusal.TableLimit"/>. An animated table
    /// property never enters the table: it stays one shared uniform or
    /// becomes one uniform per ID, as <see cref="MergeAnimatedPropertyRule"/>
    /// decides (spec section 6.7).
    /// </para>
    /// <para>
    /// Each texture property of a generated group takes one route
    /// (spec section 6.6), and a texture without one refuses the run
    /// with <see cref="MergeUseRefusal.TextureNotMergeable"/>:
    /// </para>
    /// <list type="bullet">
    /// <item>Equal textures stay one shared binding. A tiling and
    /// offset that differs becomes the table entry
    /// <c>&lt;texture&gt;_ST</c>.</item>
    /// <item>A texture of the lilToon 2.4.1 reviewed atlas route moves,
    /// with every other route texture, onto one atlas page when the
    /// atlas capture admits every use. The pages come from
    /// <see cref="AtlasPlacementPlanner"/>, whether or not Atlasing is
    /// on, and UV0 is rewritten per use.</item>
    /// <item>Any other texture becomes a texture array with one layer
    /// per ID when it is not fallback-visible, every ID binds a 2D
    /// texture of equal size, mip count, format (with its color space)
    /// and sampler state, and lilToon samples it so that an array can
    /// follow (<see cref="LilToonMergeShaderGenerator.SupportsArrayTexture"/>).
    /// A fallback-visible texture may only take the atlas route,
    /// because the VRChat fallback cannot sample an array.</item>
    /// </list>
    /// <para>
    /// A use that joins no group and has no other refusal refuses with
    /// the header difference to the first other unswapped use of its
    /// renderer: <see cref="MergeUseRefusal.KeywordsDiffer"/>,
    /// <see cref="MergeUseRefusal.PassStateDiffers"/>, or
    /// <see cref="MergeUseRefusal.RenderStateDiffers"/> for every other
    /// header fact. A use alone on its renderer is not a refusal.
    /// </para>
    /// <para>
    /// Renderers that share one mesh share one clone. When their
    /// submesh grouping, their IDs or their atlas regions differ, every
    /// group on that mesh refuses with
    /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, so
    /// the mesh is never duplicated. The vertex bytes of a clone count
    /// once, on the generated groups of the first renderer of the mesh.
    /// The planner applies no budget: the analysis subtracts the
    /// sources that lose every user and admits the groups against
    /// Extra Memory with <see cref="MergeBudget"/>.
    /// </para>
    /// </summary>
    internal static class MergeGroupPlanner
    {
        /// <summary>The suffix of a texture's tiling and offset vector.</summary>
        internal const string TilingSuffix = "_ST";

        /// <summary>The planner input and the caches of one plan.</summary>
        internal sealed class Context
        {
            internal Context(
                IReadOnlyList<CapturedMergeUse> uses,
                IReadOnlyList<CapturedAtlasUse> atlasUses,
                MergePlanSettings settings)
            {
                Uses = uses;
                AtlasUses = atlasUses;
                Settings = settings;
            }

            internal IReadOnlyList<CapturedMergeUse> Uses { get; }

            /// <summary>The admitted atlas evidence of each use, or null.</summary>
            internal IReadOnlyList<CapturedAtlasUse> AtlasUses { get; }

            internal MergePlanSettings Settings { get; }

            /// <summary>The attested uniform facts of each row, read once per plan.</summary>
            internal readonly Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>
                UniformFacts =
                    new Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>(
                        StringComparer.Ordinal);

            /// <summary>
            /// Whether each row and texture can become an array, read
            /// once per plan, because every answer reads and attests the
            /// sources again.
            /// </summary>
            internal readonly Dictionary<(string Row, string Property), bool> ArraySupport =
                new Dictionary<(string Row, string Property), bool>();
        }

        /// <summary>One planned group before it becomes a <see cref="MergeGroupPlan"/>.</summary>
        internal sealed class Candidate
        {
            internal Candidate(
                List<int> members, MergeTableLayout layout, MergeStageTwoRules.Stage2Verdict verdict)
            {
                Members = members;
                Layout = layout;
                Verdict = layout == null ? null : verdict;
            }

            /// <summary>The use indices in submesh order. A use's position is its ID.</summary>
            internal List<int> Members { get; }

            /// <summary>The table layout, or null for a canonical group.</summary>
            internal MergeTableLayout Layout { get; }

            /// <summary>The stage 2 verdict of a generated group, or null.</summary>
            internal MergeStageTwoRules.Stage2Verdict Verdict { get; }

            internal long OwnBytes { get; set; }

            internal long CloneBytes { get; set; }

            internal bool ChargesClone { get; set; }
        }

        /// <summary>The per-renderer planning state.</summary>
        private sealed class RendererPlan
        {
            internal readonly List<Candidate> Groups = new List<Candidate>();

            /// <summary>Draw order and slot block refusals. The first one per use wins.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Ordinary =
                new Dictionary<int, (MergeUseRefusal, string)>();

            /// <summary>Stage 2 refusals. They name the root cause, so they win over ordinary ones.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Stage2 =
                new Dictionary<int, (MergeUseRefusal, string)>();

            /// <summary>Refusals of grouped uses whose group was dropped. They win over all.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Forced =
                new Dictionary<int, (MergeUseRefusal, string)>();
        }

        /// <summary>
        /// The plan of <paramref name="uses"/>. <paramref name="atlasUses"/>
        /// holds, for each use at the same index, the atlas evidence of
        /// its slot when the atlas capture admitted it, or null.
        /// </summary>
        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<CapturedAtlasUse> atlasUses,
            IReadOnlyList<D4rkPredictedGroup> d4rkGroups,
            MergePlanSettings settings)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            if (atlasUses == null)
            {
                throw new ArgumentNullException(nameof(atlasUses));
            }

            if (atlasUses.Count != uses.Count)
            {
                throw new ArgumentException(
                    "The atlas evidence needs one entry per use.",
                    nameof(atlasUses));
            }

            if (d4rkGroups == null)
            {
                throw new ArgumentNullException(nameof(d4rkGroups));
            }

            var context = new Context(uses, atlasUses, settings);
            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>();

            // Renderers in capture order, each with its use indices in
            // submesh order.
            var renderers = new List<List<int>>();
            var rendererOf = new Dictionary<int, List<int>>();
            for (var index = 0; index < uses.Count; index++)
            {
                var rendererIndex = uses[index].RendererIndex;
                if (!rendererOf.TryGetValue(rendererIndex, out var list))
                {
                    list = new List<int>();
                    rendererOf.Add(rendererIndex, list);
                    renderers.Add(list);
                }

                list.Add(index);
            }

            var groupsOfRenderer = new List<List<Candidate>>();
            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                groupsOfRenderer.Add(GroupsOf(context, rendererUses, refusals));
            }

            var refusedRenderers = RefuseDifferingSharedMeshes(
                uses, renderers, groupsOfRenderer, refusals);
            MergeAddedBytes.CountAddedBytes(uses, renderers, groupsOfRenderer, refusedRenderers);

            var groups = new List<MergeGroupPlan>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r))
                {
                    continue;
                }

                foreach (var candidate in groupsOfRenderer[r])
                {
                    groups.Add(PlanOf(uses, candidate));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }

        /// <summary>
        /// The value of one table entry for a use: a table property of
        /// the row, or the tiling and offset vector of a texture of the
        /// row under its <c>_ST</c> name. The write fills the table with
        /// it.
        /// </summary>
        internal static MergeValue EntryValueOf(CapturedMergeUse use, string property)
        {
            if (use == null)
            {
                throw new ArgumentNullException(nameof(use));
            }

            if (property == null)
            {
                throw new ArgumentNullException(nameof(property));
            }

            if (use.TableValues.TryGetValue(property, out var value))
            {
                return value;
            }

            if (property.EndsWith(TilingSuffix, StringComparison.Ordinal) &&
                use.Textures.TryGetValue(
                    property.Substring(0, property.Length - TilingSuffix.Length),
                    out var binding))
            {
                return binding.ScaleOffset;
            }

            throw new InvalidOperationException(
                "Two uses with one header capture different table" +
                " properties.");
        }

        // --- one renderer ------------------------------------------------

        /// <summary>
        /// The groups of one renderer, ordered by their first submesh.
        /// Every use of the renderer that joins no group gets at most
        /// one refusal in <paramref name="refusals"/>.
        /// </summary>
        private static List<Candidate> GroupsOf(
            Context context,
            List<int> rendererUses,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var uses = context.Uses;
            var settings = context.Settings;
            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var eligible = new List<int>();
            var classes = new List<List<int>>();
            var classOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var index in rendererUses)
            {
                var use = uses[index];
                if (use.Swapped)
                {
                    continue;
                }

                eligible.Add(index);
                if (!classOf.TryGetValue(use.HeaderKey, out var members))
                {
                    members = new List<int>();
                    classOf.Add(use.HeaderKey, members);
                    classes.Add(members);
                }

                members.Add(index);
            }

            var plan = new RendererPlan();
            var blockSlots = uses[rendererUses[0]].PropertyBlockSlots;
            foreach (var headerClass in classes)
            {
                if (headerClass.Count < 2)
                {
                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, headerClass, blockSlots, plan.Ordinary);
                if (members.Count < 2)
                {
                    continue;
                }

                foreach (var run in RunsOf(
                    uses, useOfSubmesh, members, settings, plan.Ordinary))
                {
                    if (AllLiveEqual(uses, run))
                    {
                        plan.Groups.Add(new Candidate(run, null, null));
                        continue;
                    }

                    PlanStage2Run(context, useOfSubmesh, run, plan);
                }
            }

            RefuseGroupsThatMoveASlotBlock(uses, plan, blockSlots);
            plan.Groups.Sort((left, right) =>
                uses[left.Members[0]].SubmeshIndex.CompareTo(
                    uses[right.Members[0]].SubmeshIndex));

            var grouped = new HashSet<int>();
            foreach (var group in plan.Groups)
            {
                grouped.UnionWith(group.Members);
            }

            foreach (var index in rendererUses)
            {
                if (grouped.Contains(index))
                {
                    continue;
                }

                if (plan.Forced.TryGetValue(index, out var refusal) ||
                    plan.Stage2.TryGetValue(index, out refusal) ||
                    plan.Ordinary.TryGetValue(index, out refusal))
                {
                    refusals.Add((index, refusal.Item1, refusal.Item2));
                    continue;
                }

                if (uses[index].Swapped)
                {
                    continue;
                }

                foreach (var other in eligible)
                {
                    if (!string.Equals(
                            uses[other].HeaderKey, uses[index].HeaderKey,
                            StringComparison.Ordinal))
                    {
                        refusals.Add(MergeHeaderDifference.HeaderRefusal(index, uses[index], uses[other]));
                        break;
                    }
                }
            }

            return plan.Groups;
        }

        private static bool AllLiveEqual(
            IReadOnlyList<CapturedMergeUse> uses, List<int> members)
        {
            foreach (var index in members)
            {
                if (!string.Equals(
                        uses[index].LiveValueKey,
                        uses[members[0]].LiveValueKey,
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Plans one run of two or more uses that are not all
        /// live-equal. The run, or each piece of it that the table
        /// limits allow, becomes a generated group. A refused run keeps
        /// its live-equal uses together as canonical groups where draw
        /// order allows.
        /// </summary>
        private static void PlanStage2Run(
            Context context,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            RendererPlan plan)
        {
            var uses = context.Uses;
            var settings = context.Settings;
            var verdict = MergeStageTwoRules.Stage2(context, run);
            if (verdict.Refusal != MergeUseRefusal.None)
            {
                foreach (var index in run)
                {
                    plan.Stage2[index] = (verdict.Refusal, verdict.Detail);
                }

                AddCanonicalFallback(uses, useOfSubmesh, run, settings, plan);
                return;
            }

            if (!verdict.NeedsGeneration)
            {
                // Every differing property is ignored, so the first
                // material renders every use as it did.
                plan.Groups.Add(new Candidate(run, null, null));
                return;
            }

            var largestIdCount = verdict.Entries.Count == 0
                ? MergeTableLayout.MaximumIdCount
                : Math.Min(
                    MergeTableLayout.MaximumIdCount,
                    MergeTableLayout.MaximumTableBytes /
                    (verdict.Entries.Count * 16));
            if (run.Count <= largestIdCount)
            {
                plan.Groups.Add(new Candidate(run, LayoutOf(run, verdict), verdict));
                return;
            }

            for (var start = 0; start < run.Count; start += largestIdCount)
            {
                var piece = run.GetRange(
                    start, Math.Min(largestIdCount, run.Count - start));
                if (piece.Count < 2)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (
                            MergeUseRefusal.TableLimit,
                            MergeStageTwoRules.TableLimitDetail(largestIdCount, verdict.Entries.Count));
                    }

                    continue;
                }

                if (AllLiveEqual(uses, piece))
                {
                    plan.Groups.Add(new Candidate(piece, null, null));
                    continue;
                }

                // A piece is a subset of the run, so the rules that held
                // for the run hold for it. Its table and its textures
                // hold only what differs inside the piece.
                var pieceVerdict = MergeStageTwoRules.Stage2(context, piece);
                if (pieceVerdict.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (pieceVerdict.Refusal, pieceVerdict.Detail);
                    }

                    AddCanonicalFallback(uses, useOfSubmesh, piece, settings, plan);
                    continue;
                }

                plan.Groups.Add(
                    new Candidate(piece, LayoutOf(piece, pieceVerdict), pieceVerdict));
            }
        }

        /// <summary>
        /// The table layout of the members, or null when one material
        /// renders every member: no table entry, no array and no atlas
        /// page.
        /// </summary>
        private static MergeTableLayout LayoutOf(
            List<int> members, MergeStageTwoRules.Stage2Verdict verdict)
        {
            return !verdict.NeedsGeneration
                ? null
                : new MergeTableLayout(
                    members.Count,
                    verdict.Entries,
                    verdict.ArrayTextures,
                    verdict.PerIdAnimated,
                    verdict.SharedAnimated);
        }

        /// <summary>
        /// The canonical groups among the uses of a refused run: equal
        /// live keys, in runs that draw order allows. A use cut off here
        /// keeps its stage 2 refusal, which names the root cause.
        /// </summary>
        private static void AddCanonicalFallback(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            MergePlanSettings settings,
            RendererPlan plan)
        {
            var liveClasses = new List<List<int>>();
            var liveClassOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var index in run)
            {
                if (!liveClassOf.TryGetValue(uses[index].LiveValueKey, out var members))
                {
                    members = new List<int>();
                    liveClassOf.Add(uses[index].LiveValueKey, members);
                    liveClasses.Add(members);
                }

                members.Add(index);
            }

            var ignored = new Dictionary<int, (MergeUseRefusal, string)>();
            foreach (var liveClass in liveClasses)
            {
                if (liveClass.Count < 2)
                {
                    continue;
                }

                foreach (var canonical in RunsOf(
                    uses, useOfSubmesh, liveClass, settings, ignored))
                {
                    plan.Groups.Add(new Candidate(canonical, null, null));
                }
            }
        }


        // --- slot blocks and draw order ------------------------------------

        /// <summary>
        /// The members without their own property block. A member with
        /// one refuses, because its block stays on its material index
        /// while the merge moves its triangles.
        /// </summary>
        private static List<int> WithoutSlotBlocks(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            IReadOnlyList<int> blockSlots,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var free = new List<int>(members.Count);
            foreach (var index in members)
            {
                var slot = uses[index].SlotIndex;
                if (!Contains(blockSlots, slot))
                {
                    free.Add(index);
                    continue;
                }

                AddFirst(
                    refused,
                    index,
                    MergeUseRefusal.PropertyBlockOnDifferingProperty,
                    SlotBlockDetail(slot));
            }

            return free;
        }

        /// <summary>
        /// A merge removes every member slot but the first of each
        /// group, so every slot above the lowest removed slot gets a
        /// new index. A slot with its own property block there would
        /// keep its old index and color another mesh part. Then every
        /// group of the renderer refuses, which keeps every index.
        /// </summary>
        private static void RefuseGroupsThatMoveASlotBlock(
            IReadOnlyList<CapturedMergeUse> uses,
            RendererPlan plan,
            IReadOnlyList<int> blockSlots)
        {
            var lowestRemoved = int.MaxValue;
            foreach (var group in plan.Groups)
            {
                foreach (var index in group.Members)
                {
                    if (index != group.Members[0])
                    {
                        lowestRemoved = Math.Min(
                            lowestRemoved, uses[index].SlotIndex);
                    }
                }
            }

            var moved = -1;
            foreach (var slot in blockSlots)
            {
                if (slot > lowestRemoved)
                {
                    moved = slot;
                    break;
                }
            }

            if (moved < 0)
            {
                return;
            }

            foreach (var group in plan.Groups)
            {
                foreach (var index in group.Members)
                {
                    plan.Forced[index] = (
                        MergeUseRefusal.PropertyBlockOnDifferingProperty,
                        SlotBlockDetail(moved));
                }
            }

            plan.Groups.Clear();
        }

        private static string SlotBlockDetail(int slot)
        {
            return "Slot " + Text(slot) +
                   " has its own property block. A merge would move the" +
                   " block to another mesh part.";
        }

        /// <summary>
        /// The runs of two or more members that draw order allows, in
        /// submesh order. A member cut off from every partner refuses
        /// with <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> in
        /// <paramref name="refused"/>.
        /// </summary>
        private static List<List<int>> RunsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> members,
            MergePlanSettings settings,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var runs = new List<List<int>>();
            if (!uses[members[0]].Blended && settings.AllowDrawOrderChange)
            {
                runs.Add(new List<int>(members));
                return runs;
            }

            var run = new List<int> { members[0] };
            var lastBreak = -1;
            for (var m = 1; m < members.Count; m++)
            {
                var breaking = BreakingSubmesh(
                    uses, useOfSubmesh, members[m - 1], members[m]);
                if (breaking < 0)
                {
                    run.Add(members[m]);
                    continue;
                }

                CloseRun(uses, run, runs, refused, breaking);
                run = new List<int> { members[m] };
                lastBreak = breaking;
            }

            CloseRun(uses, run, runs, refused, lastBreak);
            return runs;
        }

        /// <summary>
        /// The first submesh strictly between two members whose draw
        /// can sit between them, or -1 when none can.
        /// </summary>
        private static int BreakingSubmesh(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            int earlier,
            int later)
        {
            var queue = uses[earlier].RenderQueue;
            for (var submesh = uses[earlier].SubmeshIndex + 1;
                submesh < uses[later].SubmeshIndex;
                submesh++)
            {
                if (!useOfSubmesh.TryGetValue(submesh, out var between) ||
                    uses[between].Swapped ||
                    uses[between].RenderQueue == queue)
                {
                    return submesh;
                }
            }

            return -1;
        }

        /// <summary>
        /// Keeps a run of two or more members. A run of one member
        /// refuses, because a draw cuts it off from its partners. A run
        /// of one only exists next to a break, so
        /// <paramref name="breaking"/> names a submesh that cuts it off.
        /// </summary>
        private static void CloseRun(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> run,
            List<List<int>> runs,
            Dictionary<int, (MergeUseRefusal, string)> refused,
            int breaking)
        {
            if (run.Count >= 2)
            {
                runs.Add(run);
                return;
            }

            AddFirst(
                refused,
                run[0],
                MergeUseRefusal.DrawOrderNotContiguous,
                DrawOrderDetail(uses[run[0]], breaking));
        }

        private static string DrawOrderDetail(
            CapturedMergeUse use, int breakingSubmesh)
        {
            return "Submesh " + Text(breakingSubmesh) +
                   " draws between submesh " + Text(use.SubmeshIndex) +
                   " and the other slots it could merge with." +
                   (use.Blended
                       ? " Blended slots merge only when no other draw" +
                         " can sit between them."
                       : " Allow Draw Order Change is off.");
        }

        // --- mesh sharing and bytes ----------------------------------------

        /// <summary>
        /// Refuses every group of the renderers on one mesh when those
        /// renderers group the mesh differently or write other IDs.
        /// Returns the refused renderer positions.
        /// </summary>
        private static HashSet<int> RefuseDifferingSharedMeshes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<Candidate>> groupsOfRenderer,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var renderersOfMesh = new Dictionary<int, List<int>>();
            for (var r = 0; r < renderers.Count; r++)
            {
                var mesh = uses[renderers[r][0]].MeshInstanceId;
                if (!renderersOfMesh.TryGetValue(mesh, out var list))
                {
                    list = new List<int>();
                    renderersOfMesh.Add(mesh, list);
                }

                list.Add(r);
            }

            var refused = new HashSet<int>();
            foreach (var sharing in renderersOfMesh.Values)
            {
                if (sharing.Count < 2)
                {
                    continue;
                }

                var first = GroupingOf(uses, groupsOfRenderer[sharing[0]]);
                var differing = -1;
                for (var s = 1; s < sharing.Count && differing < 0; s++)
                {
                    if (GroupingOf(uses, groupsOfRenderer[sharing[s]]) != first)
                    {
                        differing = sharing[s];
                    }
                }

                if (differing < 0)
                {
                    continue;
                }

                foreach (var r in sharing)
                {
                    var other = r == differing ? sharing[0] : differing;
                    var detail = "Renderer '" +
                                 uses[renderers[other][0]].RendererPath +
                                 "' uses the same mesh and " +
                                 (groupsOfRenderer[other].Count == 0
                                     ? "merges none of its slots."
                                     : "merges other slots.");
                    foreach (var group in groupsOfRenderer[r])
                    {
                        foreach (var index in group.Members)
                        {
                            refusals.Add((
                                index,
                                MergeUseRefusal.SharedMeshAssignmentDiffers,
                                detail));
                        }
                    }

                    refused.Add(r);
                }
            }

            return refused;
        }


        /// <summary>
        /// The submesh grouping, the IDs and the atlas regions of one
        /// renderer as text, for example "C0,1;G3:0,4:1". Two renderers
        /// can share a clone only when the texts are equal, because the
        /// clone holds the IDs and the rewritten UV0.
        /// </summary>
        private static string GroupingOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<Candidate> groups)
        {
            var parts = new List<string>(groups.Count);
            foreach (var group in groups)
            {
                var submeshes = new List<string>(group.Members.Count);
                for (var id = 0; id < group.Members.Count; id++)
                {
                    var submesh = Text(uses[group.Members[id]].SubmeshIndex);
                    if (group.Layout != null)
                    {
                        submesh += ":" + Text(id);
                    }

                    if (group.Verdict?.Atlas != null)
                    {
                        submesh += "@" + RegionText(group.Verdict, id);
                    }

                    submeshes.Add(submesh);
                }

                parts.Add(
                    (group.Layout == null ? "C" : "G") + string.Join(",", submeshes));
            }

            return string.Join(";", parts);
        }

        /// <summary>The UV0 map of one member onto its atlas page, as text.</summary>
        private static string RegionText(MergeStageTwoRules.Stage2Verdict verdict, int member)
        {
            var page = verdict.Atlas.Pages[0];
            var placement = page.Placements[verdict.PlacementOfMember[member]];
            var source = verdict.AtlasUses[placement.UseIndices[0]];
            return string.Join(
                "/",
                Text(source.SourceWidth),
                Text(source.SourceHeight),
                Text(placement.SourceX),
                Text(placement.SourceY),
                Text(placement.PageX),
                Text(placement.PageY),
                Text(page.Width),
                Text(page.Height));
        }

        private static MergeGroupPlan PlanOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Candidate candidate)
        {
            var idOfUse = new Dictionary<int, int>();
            var firstCaptureOrder = int.MaxValue;
            for (var id = 0; id < candidate.Members.Count; id++)
            {
                idOfUse.Add(
                    candidate.Members[id], candidate.Layout == null ? 0 : id);
                firstCaptureOrder = Math.Min(
                    firstCaptureOrder, uses[candidate.Members[id]].CaptureOrder);
            }

            var verdict = candidate.Verdict;
            return new MergeGroupPlan(
                MergeGroupMode.WithinRenderer,
                candidate.Layout == null
                    ? MergeStage.Canonical
                    : MergeStage.Generated,
                uses[candidate.Members[0]].ShaderRowName,
                candidate.Members,
                idOfUse,
                candidate.Layout,
                verdict == null
                    ? new List<(string Property, MergeTextureRoute Route)>()
                    : verdict.Routes,
                verdict?.Atlas,
                verdict == null ? new List<CapturedAtlasUse>() : verdict.AtlasUses,
                verdict?.TextureBytes ?? 0,
                candidate.OwnBytes,
                candidate.CloneBytes,
                candidate.ChargesClone,
                uses[candidate.Members[0]].MeshInstanceId,
                firstCaptureOrder);
        }

        // --- small helpers -------------------------------------------------

        internal static bool Contains<T>(IReadOnlyList<T> values, T value)
        {
            foreach (var item in values)
            {
                if (EqualityComparer<T>.Default.Equals(item, value))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddFirst(
            Dictionary<int, (MergeUseRefusal, string)> refused,
            int index,
            MergeUseRefusal refusal,
            string detail)
        {
            if (!refused.ContainsKey(index))
            {
                refused.Add(index, (refusal, detail));
            }
        }

        internal static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
