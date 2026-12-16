using System;
using System.Collections.Generic;
using System.Globalization;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Plans the merge groups of one avatar from its captured uses.
    /// The planner is pure: it reads immutable evidence and returns a
    /// plan. Spec sections 6.3 and 6.4.
    /// <para>
    /// Stage 1 forms canonical groups inside one renderer: two or more
    /// uses with equal <see cref="CapturedMergeUse.LiveValueKey"/> and
    /// equal <see cref="CapturedMergeUse.HeaderKey"/>. A swapped use
    /// never joins. Draw order decides the rest:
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
    /// <see cref="MergeUseRefusal.PropertyBlockOnDifferingProperty"/>.
    /// A renderer-wide block does not refuse, because every property
    /// of a canonical group is equal.</item>
    /// </list>
    /// <para>
    /// Renderers that share one mesh share one clone. When their
    /// submesh grouping differs, every group on that mesh refuses with
    /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, so
    /// the mesh is never duplicated.
    /// </para>
    /// </summary>
    internal static class MergeGroupPlanner
    {
        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<D4rkPredictedGroup> d4rkGroups,
            MergePlanSettings settings)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            if (d4rkGroups == null)
            {
                throw new ArgumentNullException(nameof(d4rkGroups));
            }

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

            var groupsOfRenderer = new List<List<List<int>>>();
            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                groupsOfRenderer.Add(
                    CanonicalGroupsOf(uses, rendererUses, settings, refusals));
            }

            var refusedRenderers = RefuseDifferingSharedMeshes(
                uses, renderers, groupsOfRenderer, refusals);

            var groups = new List<MergeGroupPlan>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r))
                {
                    continue;
                }

                foreach (var members in groupsOfRenderer[r])
                {
                    groups.Add(CanonicalPlan(uses, members));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }

        /// <summary>
        /// The canonical groups of one renderer, each in submesh order,
        /// ordered by their first submesh. Refusals of cut-off members
        /// go to <paramref name="refusals"/>.
        /// </summary>
        private static List<List<int>> CanonicalGroupsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            MergePlanSettings settings,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var candidates = new List<List<int>>();
            var candidateOf = new Dictionary<(string, string), List<int>>();
            foreach (var index in rendererUses)
            {
                var use = uses[index];
                if (use.Swapped)
                {
                    continue;
                }

                var key = (use.LiveValueKey, use.HeaderKey);
                if (!candidateOf.TryGetValue(key, out var members))
                {
                    members = new List<int>();
                    candidateOf.Add(key, members);
                    candidates.Add(members);
                }

                members.Add(index);
            }

            var blockSlots = uses[rendererUses[0]].PropertyBlockSlots;
            var groups = new List<List<int>>();
            foreach (var candidate in candidates)
            {
                if (candidate.Count < 2)
                {
                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, candidate, blockSlots, refusals);
                if (members.Count < 2)
                {
                    continue;
                }

                if (!uses[members[0]].Blended && settings.AllowDrawOrderChange)
                {
                    groups.Add(members);
                    continue;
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

                    CloseRun(uses, run, groups, refusals, breaking);
                    run = new List<int> { members[m] };
                    lastBreak = breaking;
                }

                CloseRun(uses, run, groups, refusals, lastBreak);
            }

            RefuseGroupsThatMoveASlotBlock(uses, groups, blockSlots, refusals);
            groups.Sort((left, right) =>
                uses[left[0]].SubmeshIndex.CompareTo(uses[right[0]].SubmeshIndex));
            return groups;
        }

        /// <summary>
        /// The members without their own property block. A member with
        /// one refuses, because its block stays on its material index
        /// while the merge moves its triangles.
        /// </summary>
        private static List<int> WithoutSlotBlocks(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            IReadOnlyList<int> blockSlots,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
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

                refusals.Add((
                    index,
                    MergeUseRefusal.PropertyBlockOnDifferingProperty,
                    SlotBlockDetail(slot)));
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
            List<List<int>> groups,
            IReadOnlyList<int> blockSlots,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var lowestRemoved = int.MaxValue;
            foreach (var members in groups)
            {
                for (var m = 1; m < members.Count; m++)
                {
                    lowestRemoved = Math.Min(
                        lowestRemoved, uses[members[m]].SlotIndex);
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

            foreach (var members in groups)
            {
                foreach (var index in members)
                {
                    refusals.Add((
                        index,
                        MergeUseRefusal.PropertyBlockOnDifferingProperty,
                        SlotBlockDetail(moved)));
                }
            }

            groups.Clear();
        }

        private static bool Contains(IReadOnlyList<int> values, int value)
        {
            foreach (var item in values)
            {
                if (item == value)
                {
                    return true;
                }
            }

            return false;
        }

        private static string SlotBlockDetail(int slot)
        {
            return "Slot " + slot.ToString(CultureInfo.InvariantCulture) +
                   " has its own property block. A merge would move the" +
                   " block to another mesh part.";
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
        /// Keeps a run of two or more members as a group. A run of one
        /// member refuses, because a draw cuts it off from its partners.
        /// A run of one only exists next to a break, so
        /// <paramref name="breaking"/> names a submesh that cuts it off.
        /// </summary>
        private static void CloseRun(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> run,
            List<List<int>> groups,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals,
            int breaking)
        {
            if (run.Count >= 2)
            {
                groups.Add(run);
                return;
            }

            refusals.Add((
                run[0],
                MergeUseRefusal.DrawOrderNotContiguous,
                DrawOrderDetail(uses[run[0]], breaking)));
        }

        private static string DrawOrderDetail(
            CapturedMergeUse use, int breakingSubmesh)
        {
            return "Submesh " +
                   breakingSubmesh.ToString(CultureInfo.InvariantCulture) +
                   " draws between submesh " +
                   use.SubmeshIndex.ToString(CultureInfo.InvariantCulture) +
                   " and the other slots with an equal material." +
                   (use.Blended
                       ? " Blended slots merge only when no other draw" +
                         " can sit between them."
                       : " Allow Draw Order Change is off.");
        }

        /// <summary>
        /// Refuses every group of the renderers on one mesh when those
        /// renderers group the mesh differently. Returns the refused
        /// renderer positions.
        /// </summary>
        private static HashSet<int> RefuseDifferingSharedMeshes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<List<int>>> groupsOfRenderer,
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
                    foreach (var members in groupsOfRenderer[r])
                    {
                        foreach (var index in members)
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
        /// The submesh grouping of one renderer as text, for example
        /// "0,1;3,4". Two renderers can share a clone only when the
        /// texts are equal.
        /// </summary>
        private static string GroupingOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> groups)
        {
            var parts = new List<string>(groups.Count);
            foreach (var members in groups)
            {
                var submeshes = new List<string>(members.Count);
                foreach (var index in members)
                {
                    submeshes.Add(uses[index].SubmeshIndex.ToString(
                        CultureInfo.InvariantCulture));
                }

                parts.Add(string.Join(",", submeshes));
            }

            return string.Join(";", parts);
        }

        /// <summary>
        /// A canonical group: every use draws with one of the source
        /// materials, so no ID, table, texture route or byte is added.
        /// </summary>
        private static MergeGroupPlan CanonicalPlan(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members)
        {
            var idOfUse = new Dictionary<int, int>();
            foreach (var index in members)
            {
                idOfUse.Add(index, 0);
            }

            return new MergeGroupPlan(
                MergeGroupMode.WithinRenderer,
                MergeStage.Canonical,
                uses[members[0]].ShaderRowName,
                members,
                idOfUse,
                null,
                new List<(string Property, MergeTextureRoute Route)>(),
                0);
        }
    }
}
