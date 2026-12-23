using System;
using System.Collections.Generic;
using System.Globalization;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// Groups uses with the same render header and live material values. Shared
    /// groups are planned in d4rk merge order first; the remaining uses can still
    /// collapse on their own renderer. Swapped slots require equality at every
    /// tuple. The planner never creates a material or changes vertex data.
    /// </summary>
    internal static class MergeGroupPlanner
    {
        /// <summary>
        /// The last queue in which Unity sorts the draws of one renderer
        /// like opaque draws, so not always in submesh order.
        /// </summary>
        private const int LastSortedQueue = 2500;
        private const string IsolationDetail = "These slots are in different Isolated Groups.";

        private sealed class Context
        {
            internal Context(
                IReadOnlyList<CapturedMergeUse> uses, MergeD4rkSharing sharing, MergePlanSettings settings,
                MaterialPolicies policies)
            {
                Uses = uses;
                D4rk = sharing;
                Settings = settings;
                Policies = policies;
            }

            internal IReadOnlyList<CapturedMergeUse> Uses { get; }
            internal MergeD4rkSharing D4rk { get; }
            internal MergePlanSettings Settings { get; }
            internal MaterialPolicies Policies { get; }
        }

        /// <summary>
        /// One planned group of one renderer before it becomes a
        /// <see cref="MergeGroupPlan"/>: a within-renderer group, or the
        /// part of a shared group on one renderer.
        /// </summary>
        private sealed class Candidate
        {
            internal Candidate(List<int> members)
            {
                Members = members;
            }

            /// <summary>The use indices of this renderer, in submesh order.</summary>
            internal List<int> Members { get; }

            /// <summary>The shared group this candidate is a part of, or null.</summary>
            internal SharedGroup Shared { get; set; }

            /// <summary>The tuples of a swap group, or null.</summary>
            internal SwapTupleGroup Tuples { get; set; }
        }

        /// <summary>
        /// One shared-material group across the renderers of one
        /// predicted d4rk merge group, with one part per renderer.
        /// </summary>
        private sealed class SharedGroup
        {
            internal SharedGroup(List<int> members, List<(int Use, int Head)> dependencies)
            {
                Members = members;
                Dependencies = dependencies;
            }

            internal List<int> Members { get; }
            internal List<(int Use, int Head)> Dependencies { get; }

            /// <summary>The part on each renderer, in the order of <see cref="Members"/>.</summary>
            internal List<Candidate> Parts { get; } = new List<Candidate>();
        }

        /// <summary>The per-renderer planning state.</summary>
        private sealed class RendererPlan
        {
            internal readonly List<Candidate> Groups = new List<Candidate>();

            /// <summary>Within-renderer refusals, including blocked slots and swap tuple mismatches.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Refused =
                new Dictionary<int, (MergeUseRefusal, string)>();
        }

        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            MergeD4rkSharing sharing,
            MergePlanSettings settings,
            MaterialPolicies policies = default)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            if (sharing == null)
            {
                throw new ArgumentNullException(nameof(sharing));
            }

            var context = new Context(uses, sharing, settings, policies);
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

            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
            }

            var tupleGroups = SwapTupleGroups.Plan(uses, policies);

            var cross = new Dictionary<int, (MergeUseRefusal, string)>();
            var shared = PlanSharedGroups(context, rendererOf, cross);
            var partsOf = new Dictionary<int, List<Candidate>>();
            var taken = new HashSet<int>();
            foreach (var group in shared)
            {
                taken.UnionWith(group.Members);
                foreach (var part in group.Parts)
                {
                    var rendererIndex = uses[part.Members[0]].RendererIndex;
                    if (!partsOf.TryGetValue(rendererIndex, out var parts))
                    {
                        parts = new List<Candidate>();
                        partsOf.Add(rendererIndex, parts);
                    }

                    parts.Add(part);
                }
            }

            var groupsOfRenderer = new List<List<Candidate>>();
            foreach (var rendererUses in renderers)
            {
                partsOf.TryGetValue(uses[rendererUses[0]].RendererIndex, out var parts);
                groupsOfRenderer.Add(GroupsOf(
                    context, rendererUses, refusals, parts, taken, cross, tupleGroups));
            }

            var refusedRenderers = RefuseDifferingSharedMeshes(
                uses, renderers, groupsOfRenderer, refusals);
            foreach (var r in refusedRenderers)
            {
                foreach (var candidate in groupsOfRenderer[r])
                {
                    if (candidate.Shared != null)
                    {
                        throw new InvalidOperationException(
                            "A shared group has a part on a renderer whose mesh" +
                            " another renderer shares.");
                    }
                }
            }

            var emitted = new HashSet<SharedGroup>();
            var groups = new List<MergeGroupPlan>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r))
                {
                    continue;
                }

                foreach (var candidate in groupsOfRenderer[r])
                {
                    if (candidate.Shared != null && !emitted.Add(candidate.Shared))
                    {
                        continue;
                    }

                    groups.Add(PlanOf(uses, candidate));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }

        /// <summary>
        /// The groups of one renderer, ordered by their first submesh:
        /// its parts of shared groups, then the within-renderer groups
        /// of its other uses. Every use of the renderer that joins no
        /// group gets at most one refusal in <paramref name="refusals"/>.
        /// A refusal from shared planning in <paramref name="cross"/>
        /// names the cause only when the renderer itself has none.
        /// </summary>
        private static List<Candidate> GroupsOf(
            Context context,
            List<int> rendererUses,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals,
            List<Candidate> sharedParts,
            HashSet<int> taken,
            Dictionary<int, (MergeUseRefusal, string)> cross,
            IReadOnlyList<SwapTupleGroup> tupleGroups)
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
            var classOf = new Dictionary<(string Header, int Isolation), List<int>>();
            foreach (var index in rendererUses)
            {
                var use = uses[index];
                if (use.Swapped)
                {
                    continue;
                }

                eligible.Add(index);
                if (taken.Contains(index))
                {
                    continue;
                }

                var key = (use.HeaderKey, context.Policies[use.CaptureOrder].IsolatedGroup);
                if (!classOf.TryGetValue(key, out var members))
                {
                    members = new List<int>();
                    classOf.Add(key, members);
                    classes.Add(members);
                }

                members.Add(index);
            }

            var plan = new RendererPlan();
            if (sharedParts != null)
            {
                plan.Groups.AddRange(sharedParts);
            }

            var blockSlots = uses[rendererUses[0]].PropertyBlockSlots;
            foreach (var headerClass in classes)
            {
                if (headerClass.Count < 2)
                {
                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, headerClass, blockSlots, plan.Refused);
                if (members.Count < 2)
                {
                    continue;
                }

                foreach (var run in RunsOf(
                    uses, useOfSubmesh, members, settings, plan.Refused))
                {
                    AddEqualGroups(uses, useOfSubmesh, run, settings, plan);
                }
            }

            PlanSwapGroups(context, rendererUses, useOfSubmesh, blockSlots, tupleGroups, plan);

            RefuseGroupsThatMoveASlotBlock(uses, plan, blockSlots);
            if (sharedParts != null && plan.Groups.Count < sharedParts.Count)
            {
                throw new InvalidOperationException(
                    "A shared group has a part on a renderer with its own" +
                    " property block on a slot.");
            }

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

                if (plan.Refused.TryGetValue(index, out var refusal) ||
                    cross.TryGetValue(index, out refusal))
                {
                    refusals.Add((index, refusal.Item1, refusal.Item2));
                    continue;
                }

                // Isolation can leave a single swapped use in each partition.
                // Such uses have no tuple group to carry their refusal.
                if (uses[index].Swapped)
                {
                    if (context.Policies.HasOverrides && SwapTupleGroups.HasIsolatedPartner(
                            uses, rendererUses, index, context.Policies))
                        refusals.Add((index, MergeUseRefusal.ArtistPolicy, IsolationDetail));
                    continue;
                }

                var otherHeader = -1;
                foreach (var other in eligible)
                {
                    if (uses[other].HeaderKey != uses[index].HeaderKey)
                    {
                        if (otherHeader < 0)
                        {
                            otherHeader = other;
                        }
                    }
                    else if (uses[other].LiveValueKey != uses[index].LiveValueKey)
                    {
                        refusals.Add((index, MergeUseRefusal.MaterialValuesDiffer,
                            DifferenceDetail(uses[index], uses[other])));
                        otherHeader = -1;
                        break;
                    }
                    else if (context.Policies[uses[index].CaptureOrder].IsolatedGroup !=
                             context.Policies[uses[other].CaptureOrder].IsolatedGroup)
                    {
                        refusals.Add((index, MergeUseRefusal.ArtistPolicy, IsolationDetail));
                        otherHeader = -1;
                        break;
                    }
                }

                if (otherHeader >= 0)
                {
                    refusals.Add(MergeHeaderDifference.HeaderRefusal(index, uses[index], uses[otherHeader]));
                }
            }

            return plan.Groups;
        }

        internal static string DifferenceDetail(CapturedMergeUse use, CapturedMergeUse other)
        {
            // Saved properties appear as e.g. c:_Color=...; in the live key.
            // Decode only for diagnostics; equality always uses the entire key.
            var key = use.LiveValueKey;
            var otherKey = other.LiveValueKey;
            var difference = 0;
            while (difference < key.Length && difference < otherKey.Length &&
                   key[difference] == otherKey[difference])
            {
                difference++;
            }

            var start = difference == 0 ? 0 : key.LastIndexOf(';', difference - 1) + 1;
            var equals = key.IndexOf('=', start);
            if (equals < 0 || equals >= difference)
            {
                // A saved property can be absent on one side.
                key = MergeHeaderDifference.FirstTokenDifference(key, otherKey, ';');
                start = 0;
                equals = key.IndexOf('=');
            }

            if (equals > start + 2 && key[start + 1] == ':')
            {
                start += 2;
            }

            var property = equals > start ? key.Substring(start, equals - start) : null;
            return (property == null ? "Material values differ" : "Material property '" + property + "' differs") +
                   " between slot " + Text(use.SlotIndex) + " of renderer '" + use.RendererPath +
                   "' and slot " + Text(other.SlotIndex) + " of renderer '" + other.RendererPath + "'.";
        }

        /// <summary>
        /// Plans the swap groups of one renderer (spec section 6.9,
        /// tuple route). A group that a clip swaps only in part refuses
        /// every use. Otherwise each run that draw order allows, among
        /// the uses without their own property block, becomes one
        /// group, or refuses every use of the run with the cause from
        /// <see cref="SwapTupleGroups.PlanRun"/>.
        /// </summary>
        private static void PlanSwapGroups(
            Context context,
            List<int> rendererUses,
            Dictionary<int, int> useOfSubmesh,
            IReadOnlyList<int> blockSlots,
            IReadOnlyList<SwapTupleGroup> tupleGroups,
            RendererPlan plan)
        {
            var uses = context.Uses;
            foreach (var group in tupleGroups)
            {
                if (uses[group.UseIndices[0]].RendererIndex != uses[rendererUses[0]].RendererIndex)
                {
                    continue;
                }

                if (group.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in group.UseIndices)
                    {
                        plan.Refused[index] = (group.Refusal, group.Detail);
                    }

                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, new List<int>(group.UseIndices), blockSlots, plan.Refused);
                if (members.Count < 2)
                {
                    continue;
                }

                foreach (var run in RunsOf(
                    uses, useOfSubmesh, members, context.Settings, plan.Refused))
                {
                    var (tuples, refusal, detail) = SwapTupleGroups.PlanRun(uses, group, run);
                    if (tuples != null)
                    {
                        plan.Groups.Add(new Candidate(run) { Tuples = tuples });
                        continue;
                    }

                    if (refusal == MergeUseRefusal.None)
                    {
                        continue;
                    }

                    foreach (var index in run)
                    {
                        plan.Refused[index] = (refusal, detail);
                    }
                }
            }
        }

        private static void AddEqualGroups(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            MergePlanSettings settings,
            RendererPlan plan)
        {
            var equal = true;
            for (var i = 1; i < run.Count; i++)
            {
                if (uses[run[i]].LiveValueKey != uses[run[0]].LiveValueKey)
                {
                    equal = false;
                    break;
                }
            }

            if (equal)
            {
                plan.Groups.Add(new Candidate(run));
                return;
            }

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

            foreach (var liveClass in liveClasses)
            {
                if (liveClass.Count < 2)
                {
                    continue;
                }

                foreach (var canonical in RunsOf(
                    uses, useOfSubmesh, liveClass, settings, plan.Refused))
                {
                    plan.Groups.Add(new Candidate(canonical));
                }
            }
        }

        // --- shared groups for d4rk ------------------------------------------
        private static List<SharedGroup> PlanSharedGroups(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            var uses = context.Uses;
            var result = new List<SharedGroup>();
            if (context.D4rk.Groups.Count == 0)
            {
                return result;
            }

            var renderersOfMesh = new Dictionary<int, int>();
            foreach (var rendererUses in rendererOf.Values)
            {
                var mesh = uses[rendererUses[0]].MeshInstanceId;
                renderersOfMesh.TryGetValue(mesh, out var count);
                renderersOfMesh[mesh] = count + 1;
            }

            foreach (var predicted in context.D4rk.Groups)
            {
                // The place of each renderer in d4rk merge order, and the
                // place where d4rk draws the slot of each use that an
                // earlier shared group of this predicted group holds.
                var order = new D4rkOrder(predicted);

                // Keep first-use order across all live classes. An earlier group
                // can make it safe for a later group to move with it.
                var classes = new List<List<List<int>>>();
                var classOf = new Dictionary<(string Header, string Live, int Isolation), List<List<int>>>();
                var byHeader = new Dictionary<string, (int First, int Another)>(StringComparer.Ordinal);
                foreach (var rendererIndex in predicted.RendererIndices)
                {
                    if (!rendererOf.TryGetValue(rendererIndex, out var rendererUses))
                    {
                        continue;
                    }

                    var head = uses[rendererUses[0]];
                    if (head.PropertyBlockSlots.Count > 0 ||
                        renderersOfMesh[head.MeshInstanceId] > 1)
                    {
                        continue;
                    }

                    foreach (var index in rendererUses)
                    {
                        if (uses[index].Swapped)
                        {
                            continue;
                        }

                        var use = uses[index];
                        if (!byHeader.TryGetValue(use.HeaderKey, out var pair))
                        {
                            byHeader.Add(use.HeaderKey, (index, -1));
                        }
                        else if (pair.Another < 0 && uses[pair.First].RendererIndex != rendererIndex)
                        {
                            byHeader[use.HeaderKey] = (pair.First, index);
                        }

                        var key = (use.HeaderKey, use.LiveValueKey, context.Policies[use.CaptureOrder].IsolatedGroup);
                        if (!classOf.TryGetValue(key, out var perRenderer))
                        {
                            perRenderer = new List<List<int>>();
                            classOf.Add(key, perRenderer);
                            classes.Add(perRenderer);
                        }

                        if (perRenderer.Count == 0 ||
                            uses[perRenderer[perRenderer.Count - 1][0]].RendererIndex != rendererIndex)
                        {
                            perRenderer.Add(new List<int>());
                        }

                        perRenderer[perRenderer.Count - 1].Add(index);
                    }
                }

                foreach (var perRenderer in classes)
                {
                    var any = uses[perRenderer[0][0]];
                    if (perRenderer.Count < 2)
                    {
                        var pair = byHeader[any.HeaderKey];
                        var other = uses[pair.First].RendererIndex == any.RendererIndex ? pair.Another : pair.First;
                        if (other >= 0)
                        {
                            foreach (var index in perRenderer[0])
                            {
                                if (uses[index].LiveValueKey == uses[other].LiveValueKey)
                                    AddFirst(cross, index, MergeUseRefusal.ArtistPolicy, IsolationDetail);
                                else
                                    AddFirst(cross, index, MergeUseRefusal.MaterialValuesDiffer,
                                        DifferenceDetail(uses[index], uses[other]));
                            }
                        }

                        continue;
                    }

                    if (any.Blended || !any.ZWrite)
                    {
                        RefuseAcrossRenderers(uses, perRenderer, cross);
                        continue;
                    }

                    var members = new List<int>();
                    foreach (var onRenderer in perRenderer)
                    {
                        members.AddRange(FirstRun(
                            uses, rendererOf[uses[onRenderer[0]].RendererIndex],
                            onRenderer, context.Settings));
                    }

                    members = KeepD4rkDrawOrder(
                        context, rendererOf, order, members, cross, out var dependencies);
                    if (members.Count > 1 &&
                        uses[members[0]].RendererIndex != uses[members[members.Count - 1]].RendererIndex)
                    {
                        var group = SharedOf(uses, members, dependencies);
                        var head = members[0];
                        var place = (order.RankOf[uses[head].RendererIndex], uses[head].SubmeshIndex, head);
                        foreach (var index in members)
                        {
                            order.Placed.Add(index, place);
                        }

                        result.Add(group);
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Records <see cref="MergeUseRefusal.BlendedAcrossRenderers"/>
        /// for every use of a live class whose uses blend or write no
        /// depth, naming a use of the class on another renderer.
        /// </summary>
        private static void RefuseAcrossRenderers(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> perRenderer,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            for (var r = 0; r < perRenderer.Count; r++)
            {
                var other = uses[perRenderer[r == 0 ? 1 : 0][0]];
                foreach (var index in perRenderer[r])
                {
                    var use = uses[index];
                    AddFirst(
                        cross,
                        index,
                        MergeUseRefusal.BlendedAcrossRenderers,
                        (use.Blended ? "The slot blends" : "The slot does not write depth") +
                        ", and slot " + Text(other.SlotIndex) + " of renderer '" +
                        other.RendererPath + "' has the same settings. d4rk merges" +
                        " both renderers and would draw such slots in a fixed order," +
                        " so they never share a material across renderers.");
                }
            }
        }

        /// <summary>
        /// The first run of <paramref name="members"/> on one renderer
        /// that draw order allows, of one member or more.
        /// </summary>
        private static List<int> FirstRun(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            List<int> members,
            MergePlanSettings settings)
        {
            if (settings.AllowDrawOrderChange)
            {
                return members;
            }

            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var run = new List<int> { members[0] };
            for (var m = 1; m < members.Count; m++)
            {
                if (BreakingSubmesh(uses, useOfSubmesh, members[m - 1], members[m]) >= 0)
                {
                    break;
                }

                run.Add(members[m]);
            }

            return run;
        }

        /// <summary>
        /// Where d4rk draws the slots of one predicted group: the rank of
        /// each renderer in d4rk merge order, and, for each use of a
        /// shared group formed so far, the place of its joined slot with
        /// the first use of its group.
        /// </summary>
        private sealed class D4rkOrder
        {
            internal D4rkOrder(D4rkPredictedGroup predicted)
            {
                Predicted = predicted;
                for (var rank = 0; rank < predicted.RendererIndices.Count; rank++)
                {
                    RankOf[predicted.RendererIndices[rank]] = rank;
                }
            }

            internal D4rkPredictedGroup Predicted { get; }

            internal Dictionary<int, int> RankOf { get; } = new Dictionary<int, int>();

            internal Dictionary<int, (int Rank, int Submesh, int Head)> Placed { get; } =
                new Dictionary<int, (int Rank, int Submesh, int Head)>();
        }

        /// <summary>
        /// The members whose draw order d4rk keeps once it merges the
        /// renderers, renderer by renderer, and in
        /// <paramref name="dependencies"/> the uses of earlier shared
        /// groups whose move that relies on. d4rk joins equal slots by
        /// first match and draws each joined slot where its first slot
        /// sits in the merged mesh. The skinned merge appends the
        /// submeshes of each renderer in merge order
        /// (<c>d4rkAvatarOptimizer.cs:6468-6480</c>). Then
        /// <c>CombineAndOptimizeMaterials</c> (<c>:5656</c>) matches the
        /// slots by first match (<c>FindAllMergeAbleMaterials</c>,
        /// <c>:5526-5555</c>) and builds one submesh per match group in
        /// first-seen order (<c>:5721</c>).
        /// <para>
        /// So the part on every later renderer moves to the place of
        /// the first member, ahead of every slot before it on its own
        /// renderer. That keeps the draw order only when each such slot
        /// is a captured, unswapped use of another queue, or one that an
        /// earlier shared group already moves ahead of that place. The
        /// group then depends on that earlier group, and refuses
        /// whenever that group does not form. The order between
        /// renderers already changes with the camera.
        /// </para>
        /// <para>
        /// A shared group draws the material of
        /// one of its uses. When a slot ahead of the first member may
        /// hold an equal material (d4rk joins equal materials,
        /// <c>CanCombineMaterialsError</c>, <c>:5364-5398</c>), d4rk may
        /// start the joined slot there, so no place is known: every
        /// part, the first one too, must keep its order without relying
        /// on any placement.
        /// </para>
        /// <para>
        /// A part that fails refuses with
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> in
        /// <paramref name="cross"/>. With Allow Draw Order Change on,
        /// every member stays, because shared groups hold opaque and
        /// cutout uses only.
        /// </para>
        /// </summary>
        private static List<int> KeepD4rkDrawOrder(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            List<int> members,
            Dictionary<int, (MergeUseRefusal, string)> cross,
            out List<(int Use, int Head)> dependencies)
        {
            dependencies = new List<(int Use, int Head)>();
            if (context.Settings.AllowDrawOrderChange)
            {
                return members;
            }

            var uses = context.Uses;
            var head = uses[members[0]];
            var earlierStart = EqualMaterialAhead(context, rendererOf, order, members[0]);
            var target = earlierStart == null
                ? (Rank: order.RankOf[head.RendererIndex], Submesh: head.SubmeshIndex)
                : (Rank: -1, Submesh: -1);
            var kept = new List<int>(members.Count);
            var start = 0;
            while (start < members.Count)
            {
                var rendererIndex = uses[members[start]].RendererIndex;
                var end = start;
                while (end < members.Count && uses[members[end]].RendererIndex == rendererIndex)
                {
                    end++;
                }

                var relied = new List<(int Use, int Head)>();
                var breaking = start == 0 && earlierStart == null
                    ? -1
                    : SubmeshDrawnAfterAMovedPart(
                        uses, rendererOf[rendererIndex], order.Placed, target, members[start], relied);
                if (breaking < 0)
                {
                    for (var m = start; m < end; m++)
                    {
                        kept.Add(members[m]);
                    }

                    dependencies.AddRange(relied);
                }
                else
                {
                    var detail = earlierStart == null
                        ? "d4rk merges this renderer with renderer '" + head.RendererPath +
                          "' and would draw the shared slot where slot " + Text(head.SlotIndex) +
                          " of that renderer draws."
                        : "d4rk merges this renderer with renderer '" + earlierStart.Value.Path +
                          "', whose slot " + Text(earlierStart.Value.Slot) + " may hold a" +
                          " material equal to the shared one, so d4rk may draw the shared" +
                          " slot there.";
                    for (var m = start; m < end; m++)
                    {
                        AddFirst(
                            cross,
                            members[m],
                            MergeUseRefusal.DrawOrderNotContiguous,
                            detail + " Submesh " + Text(breaking) + " of this renderer would" +
                            " then draw after it, not before. Allow Draw Order Change is off.");
                    }
                }

                start = end;
            }

            return kept;
        }

        /// <summary>
        /// The first slot in d4rk merge order ahead of the use
        /// <paramref name="head"/> that may hold a material equal to its
        /// material, or null when none may. A captured unswapped use may
        /// when its shader and live values equal the head's, because
        /// equal content needs equal live values. A slot without a
        /// captured use may when its shader is the head's, or when
        /// AMUSE knows no shader for it.
        /// </summary>
        private static (string Path, int Slot)? EqualMaterialAhead(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            int head)
        {
            var uses = context.Uses;
            var headUse = uses[head];
            var headRank = order.RankOf[headUse.RendererIndex];
            for (var rank = 0; rank <= headRank; rank++)
            {
                var rendererIndex = order.Predicted.RendererIndices[rank];
                var useOfSlot = new Dictionary<int, int>();
                var renderer = context.D4rk.Renderers[rendererIndex];
                var shaders = renderer.Shaders;
                if (rendererOf.TryGetValue(rendererIndex, out var rendererUses))
                {
                    foreach (var index in rendererUses)
                    {
                        useOfSlot[uses[index].SlotIndex] = index;
                    }
                }

                var limit = rank == headRank ? headUse.SlotIndex : Math.Max(shaders.Count, 1);
                for (var slot = 0; slot < limit; slot++)
                {
                    bool mayEqual;
                    if (useOfSlot.TryGetValue(slot, out var other))
                    {
                        mayEqual = !uses[other].Swapped &&
                                   string.Equals(uses[other].ShaderRowName, headUse.ShaderRowName, StringComparison.Ordinal) &&
                                   string.Equals(uses[other].LiveValueKey, headUse.LiveValueKey, StringComparison.Ordinal);
                    }
                    else
                    {
                        mayEqual = slot >= shaders.Count ||
                                   string.Equals(shaders[slot], headUse.ShaderRowName, StringComparison.Ordinal);
                    }

                    if (mayEqual)
                    {
                        return (renderer.Path, slot);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// The first submesh before <paramref name="first"/> on its
        /// renderer whose draw d4rk would move after the part that
        /// moves to <paramref name="target"/>, or -1 when none would.
        /// Each earlier slot that a shared group moves ahead of the
        /// target enters <paramref name="relied"/>.
        /// </summary>
        private static int SubmeshDrawnAfterAMovedPart(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            Dictionary<int, (int Rank, int Submesh, int Head)> placed,
            (int Rank, int Submesh) target,
            int first,
            List<(int Use, int Head)> relied)
        {
            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var queue = uses[first].RenderQueue;
            for (var submesh = 0; submesh < uses[first].SubmeshIndex; submesh++)
            {
                if (!useOfSubmesh.TryGetValue(submesh, out var before))
                {
                    return submesh;
                }

                if (uses[before].Swapped || uses[before].RenderQueue == queue)
                {
                    if (placed.TryGetValue(before, out var place) &&
                        (place.Rank < target.Rank ||
                         (place.Rank == target.Rank && place.Submesh < target.Submesh)))
                    {
                        relied.Add((before, place.Head));
                        continue;
                    }

                    return submesh;
                }
            }

            return -1;
        }

        /// <summary>
        /// The shared group of the members with one part per renderer.
        /// </summary>
        private static SharedGroup SharedOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            List<(int Use, int Head)> dependencies)
        {
            var group = new SharedGroup(members, dependencies);
            var start = 0;
            while (start < members.Count)
            {
                var rendererIndex = uses[members[start]].RendererIndex;
                var end = start;
                while (end < members.Count && uses[members[end]].RendererIndex == rendererIndex)
                {
                    end++;
                }

                group.Parts.Add(new Candidate(members.GetRange(start, end - start)) { Shared = group });
                start = end;
            }

            return group;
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
                    plan.Refused[index] = (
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
        /// <para>
        /// Members that blend or write no depth see what drew before
        /// them, so their draw order decides the pixels. They merge
        /// only in contiguous runs, and only under
        /// <see cref="OrderSensitiveRefusal"/>'s conditions. Ordinary
        /// members share a header. Swap groups need not, so
        /// <see cref="SwapTupleGroups.PlanRun"/> checks each run's
        /// defaults and targets after splitting.
        /// </para>
        /// </summary>
        private static List<List<int>> RunsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> members,
            MergePlanSettings settings,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var runs = new List<List<int>>();
            var head = uses[members[0]];
            if (!head.Swapped)
            {
                var detail = OrderSensitiveRefusal(head);
                if (detail != null)
                {
                    foreach (var index in members)
                    {
                        AddFirst(
                            refused,
                            index,
                            MergeUseRefusal.DrawOrderNotContiguous,
                            detail);
                    }

                    return runs;
                }

                if (settings.AllowDrawOrderChange && !OrderSensitive(head))
                {
                    runs.Add(members);
                    return runs;
                }
            }

            var start = 0;
            var lastBreak = -1;
            for (var m = 1; m < members.Count; m++)
            {
                if (settings.AllowDrawOrderChange &&
                    !OrderSensitive(uses[members[m - 1]]) && !OrderSensitive(uses[members[m]]))
                {
                    continue;
                }

                var breaking = BreakingSubmesh(
                    uses, useOfSubmesh, members[m - 1], members[m]);
                if (breaking < 0)
                {
                    continue;
                }

                CloseRun(uses, members.GetRange(start, m - start), runs, refused, breaking);
                start = m;
                lastBreak = breaking;
            }

            var last = start == 0 ? members : members.GetRange(start, members.Count - start);
            CloseRun(uses, last, runs, refused, lastBreak);
            return runs;
        }

        private static bool OrderSensitive(CapturedMergeUse use) => use.Blended || !use.ZWrite;

        /// <summary>
        /// Null when a use may merge in a contiguous run, otherwise the
        /// detail of its refusal. For uses that blend or write no depth, two
        /// conditions must hold (the 2026-12-17 entry "Blended merges"
        /// in the "Merging" section of <c>docs/decisions.md</c>):
        /// <list type="bullet">
        /// <item>The queue is above <see cref="LastSortedQueue"/>. In
        /// queue 2500 and below Unity can draw the submeshes of one
        /// renderer in another order than submesh order, so the order
        /// before the merge is unknown. Measured with the merge end to
        /// end fixtures on Unity 6000.0.67f1.</item>
        /// <item>The row draws exactly one color pass on every light
        /// path (<see cref="CapturedMergeUse.DrawsOneColorPass"/>).
        /// Unity draws every pass of one submesh before the next
        /// submesh, so a merged submesh would draw the first pass of
        /// every member before the second pass of any.</item>
        /// </list>
        /// </summary>
        internal static string OrderSensitiveRefusal(CapturedMergeUse use)
        {
            if (!OrderSensitive(use))
            {
                return null;
            }

            var what = use.Blended
                ? "The slot blends."
                : "The slot does not write depth.";
            if (use.RenderQueue <= LastSortedQueue)
            {
                return what + " Its render queue is " + Text(use.RenderQueue) +
                       ". In queue 2500 and below, Unity can draw the" +
                       " mesh parts of one renderer out of their order." +
                       " Such a slot merges only above queue 2500.";
            }

            if (!use.DrawsOneColorPass)
            {
                return what + " Its shader draws more than one color pass." +
                       " A merge would draw the first pass of every slot" +
                       " before the second pass of any slot.";
            }

            return null;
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
                   (use.Blended || !use.ZWrite
                       ? " Slots that blend or write no depth merge only" +
                         " when no other draw can sit between them."
                       : " Allow Draw Order Change is off.");
        }

        // --- mesh sharing --------------------------------------------------

        /// <summary>
        /// Refuses every group of the renderers on one mesh when those
        /// renderers group the mesh differently.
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

                var first = groupsOfRenderer[sharing[0]];
                var differing = -1;
                for (var s = 1; s < sharing.Count && differing < 0; s++)
                {
                    if (!SameGrouping(uses, first, groupsOfRenderer[sharing[s]]))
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

        private static bool SameGrouping(
            IReadOnlyList<CapturedMergeUse> uses, List<Candidate> left, List<Candidate> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var group = 0; group < left.Count; group++)
            {
                var a = left[group].Members;
                var b = right[group].Members;
                if (a.Count != b.Count)
                {
                    return false;
                }

                for (var member = 0; member < a.Count; member++)
                {
                    if (uses[a[member]].SubmeshIndex != uses[b[member]].SubmeshIndex)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static MergeGroupPlan PlanOf(IReadOnlyList<CapturedMergeUse> uses, Candidate candidate)
        {
            var shared = candidate.Shared;
            var members = shared?.Members ?? candidate.Members;
            var meshParts = new List<(int MeshInstanceId, int FirstSubmesh)>(shared?.Parts.Count ?? 1);
            var firstCaptureOrder = int.MaxValue;
            var previousRenderer = -1;
            foreach (var index in members)
            {
                var use = uses[index];
                firstCaptureOrder = Math.Min(firstCaptureOrder, use.CaptureOrder);
                if (previousRenderer != use.RendererIndex)
                {
                    meshParts.Add((use.MeshInstanceId, use.SubmeshIndex));
                    previousRenderer = use.RendererIndex;
                }
            }

            return new MergeGroupPlan(
                shared == null ? MergeGroupMode.WithinRenderer : MergeGroupMode.SharedForD4rk,
                uses[members[0]].ShaderRowName, members, meshParts, firstCaptureOrder,
                shared?.Dependencies, candidate.Tuples);
        }

        /// <summary>
        /// The groups of <paramref name="groups"/> that are not in
        /// <paramref name="dropped"/> but rely on the d4rk draw place of
        /// a use that no kept group holds, directly or through another
        /// such group, each with the detail of its
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> refusal.
        /// </summary>
        internal static Dictionary<int, string> PlacementOrphans(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<MergeGroupPlan> groups,
            ICollection<int> dropped)
        {
            var orphans = new Dictionary<int, string>();
            if (dropped.Count == 0)
            {
                return orphans;
            }

            bool changed;
            do
            {
                changed = false;
                var held = new HashSet<int>();
                for (var g = 0; g < groups.Count; g++)
                {
                    if (!dropped.Contains(g) && !orphans.ContainsKey(g))
                    {
                        held.UnionWith(groups[g].UseIndices);
                    }
                }

                for (var g = 0; g < groups.Count; g++)
                {
                    if (dropped.Contains(g) || orphans.ContainsKey(g))
                    {
                        continue;
                    }

                    foreach (var dependency in groups[g].PlacementDependencies)
                    {
                        if (held.Contains(dependency.Use))
                        {
                            continue;
                        }

                        var use = uses[dependency.Use];
                        var head = uses[dependency.Head];
                        orphans.Add(
                            g,
                            "d4rk keeps the draw order of these slots only while slot " +
                            Text(use.SlotIndex) + " of renderer '" + use.RendererPath +
                            "' joins the merge group of slot " + Text(head.SlotIndex) +
                            " of renderer '" + head.RendererPath + "'. That group does" +
                            " not form, so d4rk would draw slot " + Text(use.SlotIndex) +
                            " after these slots. Allow Draw Order Change is off.");
                        changed = true;
                        break;
                    }
                }
            }
            while (changed);

            return orphans;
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
