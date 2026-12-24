using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class StockSelection
    {
        private readonly Dictionary<int, long> charges;
        private readonly string consent;

        internal StockSelection(GameObject root, IReadOnlyList<Renderer> renderers, IReadOnlyList<CapturedMergeUse> uses,
            CommittedControllerGraphResult graph, MergePlanSettings settings, MaterialPolicies policies, ref MergePlan plan,
            ISet<Renderer> pageCopies, MaterialSelection.Projection projection)
        {
            if (plan.Groups.Count == 0) return;
            var optimizer = projection == null ? root.GetComponent<AmuseAvatarOptimizer>() : null;
            if (projection == null) consent = MaterialSelection.Inputs(optimizer);
            charges = new Dictionary<int, long>();
            var budget = projection?.Budget.WithExtra(settings.ExtraMemoryBytes) ??
                MaterialSelection.Budget(optimizer, graph, settings.ExtraMemoryBytes);
            var storage = projection?.Storage ?? new MeshStorage(root, graph);
            if (projection != null) projection.Storage = storage;
            while (plan.Groups.Count != 0)
            {
                var previous = plan;
                plan = Select(storage, renderers, uses, policies, budget, previous, pageCopies);
                if (plan == previous) break;
                // Withdrawal (including d4rk placement orphans) can leave an
                // original in use. Price the actual survivors before writing.
                charges.Clear();
            }
        }

        private MergePlan Select(MeshStorage storage, IReadOnlyList<Renderer> renderers, IReadOnlyList<CapturedMergeUse> uses,
            MaterialPolicies policies, SelectionBudget budget, MergePlan plan,
            ISet<Renderer> pageCopies)
        {
            var replaced = new HashSet<Renderer>();
            foreach (var group in plan.Groups)
                foreach (var index in group.UseIndices) replaced.Add(renderers[uses[index].RendererIndex]);
            if (pageCopies != null) replaced.UnionWith(pageCopies);
            foreach (var renderer in replaced)
            {
                if (pageCopies != null && pageCopies.Contains(renderer))
                {
                    // The private atlas mesh is already charged, with a
                    // contiguous index buffer. Stock repacks it in place of
                    // that copy; retained references still name the original.
                    charges.Add(renderer.GetInstanceID(), 0);
                    continue;
                }
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                var id = mesh.GetInstanceID();
                if (!charges.ContainsKey(id)) charges.Add(id, storage.Charge(mesh, replaced));
            }
            var members = new List<SelectionCandidate>(plan.Groups.Count);
            foreach (var group in plan.Groups)
            {
                var costs = new List<ResourceCost>();
                foreach (var part in group.MeshParts)
                    costs.Add(new ResourceCost(ResourceKind.Mesh, part.MeshInstanceId, charges[part.MeshInstanceId]));
                var slots = group.UseIndices.Select(i => uses[i].CaptureOrder).ToArray();
                var parts = group.MeshParts.Count;
                members.Add(new SelectionCandidate(slots, costs, slots.Length - parts,
                    shared: parts - 1, conditional: parts - 1));
            }
            // Grouping already proved identical submesh assignments across
            // every renderer alias. One decision must cover the same part on
            // all of them, even when their material partitions differ. Price
            // paid choices first so restarting Fast cannot discard free joins.
            var assignments = Enumerable.Range(0, members.Count)
                .GroupBy(i => plan.Groups[i].MeshParts[0])
                .Select(g => g.ToArray())
                .OrderByDescending(g => members[g[0]].Costs.Any(cost => cost.Bytes > 0)).ToArray();
            var candidates = new SelectionCandidate[assignments.Length];
            for (var i = 0; i < assignments.Length; i++)
            {
                var assignment = assignments[i];
                candidates[i] = assignment.Length == 1 ? members[assignment[0]] :
                    new SelectionCandidate(assignment.Select(index => members[index]).ToArray());
            }
            var selected = RetainedSelection.Choose(budget, candidates, policies);
            if (selected.Indices.Count == candidates.Length) return plan;

            var kept = new HashSet<int>(selected.Indices);
            var counted = new HashSet<int>();
            foreach (var i in kept)
                foreach (var cost in candidates[i].Costs) counted.Add(cost.Id);
            var dropped = new Dictionary<int, (MergeUseRefusal, string)>();
            for (var i = 0; i < candidates.Length; i++)
            {
                if (kept.Contains(i)) continue;
                var needed = selected.Bytes;
                var additional = new HashSet<int>();
                foreach (var cost in candidates[i].Costs)
                    if (!counted.Contains(cost.Id) && additional.Add(cost.Id)) needed = checked(needed + cost.Bytes);
                foreach (var index in assignments[i])
                    dropped.Add(index, needed > budget.Extra
                        ? (MergeUseRefusal.ExtraMemoryBudget, AmuseReports.MergeBudgetRefusalDetail(needed, budget.Extra))
                        : (MergeUseRefusal.Selection, "Another compatible group ranked higher."));
            }
            return MergeAnalysis.Drop(uses, plan, dropped);
        }

        internal long AddedBytes(MergeGroupPlan group, HashSet<int> counted)
        {
            long sum = 0;
            foreach (var part in group.MeshParts)
                if (counted.Add(part.MeshInstanceId)) sum = checked(sum + charges[part.MeshInstanceId]);
            return sum;
        }

        internal void Revalidate(GameObject root, CommittedControllerGraphResult graph, HashSet<Renderer> replaced,
            IEnumerable<(Mesh Source, Mesh Output)> prepared)
        {
            if (consent != MaterialSelection.Inputs(root.GetComponent<AmuseAvatarOptimizer>()))
                throw new InvalidOperationException("Material selection settings changed before the stock write.");
            var live = new MeshStorage(root, graph);
            foreach (var (source, output) in prepared)
                if (charges[source.GetInstanceID()] != live.Charge(source, replaced) ||
                    MeshStorage.Bytes(output) > MeshStorage.Bytes(source, repack: true))
                    throw new InvalidOperationException("Stock mesh storage changed after selection.");
        }
    }
}
