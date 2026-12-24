using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf.animator;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class AtlasSelection
    {
        internal static void AddPageKeys(Dictionary<int, string> keys, int group, AtlasGroupPlan plan,
            IReadOnlyList<CapturedAtlasUse> uses)
        {
            for (var p = 0; p < plan.Pages.Count; p++)
            {
                var key = "atlas:" + group + ":" + p;
                foreach (var placement in plan.Pages[p].Placements)
                foreach (var index in placement.UseIndices)
                {
                    var order = uses[index].CaptureOrder;
                    if (keys.TryGetValue(order, out var existing) && (existing != key || placement.Island == null))
                        throw new InvalidOperationException("An atlas slot has conflicting page assignments.");
                    keys[order] = key;
                }
            }
        }

        internal static (long Bytes, long Peak) Choose(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, IReadOnlyList<AtlasGroupPlan> plans,
            IReadOnlyList<CapturedAtlasUse> uses, IReadOnlyList<AtlasUseOutcome> outcomes, MaterialPolicies policies,
            AtlasBudgetVerdict[] verdicts, IReadOnlyDictionary<AtlasGroupPlan, (long Bytes, long Peak)> storage,
            AtlasBudgetLimits limits)
        {
            var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
            var allowance = optimizer == null ? limits.AvatarRetainedBytes : MergePass.SettingsOf(optimizer).ExtraMemoryBytes;
            var meshes = new Dictionary<int, long>();
            var offers = new List<SelectionCandidate>();
            var indices = new List<int>();
            var artist = new ArtistPolicyCapture();
            for (var g = 0; g < plans.Count; g++)
            {
                var plan = plans[g];
                if (verdicts[g].Refusal != AtlasUseRefusal.None || plan.AdmittedUseIndices.Count == 0) continue;
                var pages = storage[plan];
                if (pages.Bytes > limits.AvatarRetainedBytes)
                {
                    verdicts[g] = new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, pages.Bytes, limits.AvatarRetainedBytes);
                    continue;
                }
                var costs = new List<ResourceCost> { new ResourceCost(ResourceKind.Page, g, pages.Bytes) };
                var renderers = new HashSet<int>();
                var materials = new HashSet<Material>();
                var orders = new List<int>();
                long retained = pages.Bytes;
                foreach (var i in plan.AdmittedUseIndices)
                {
                    var use = uses[i];
                    orders.Add(use.CaptureOrder);
                    materials.Add(outcomes[i].Material);
                    if (!renderers.Add(use.RendererIndex)) continue;
                    if (!meshes.TryGetValue(use.RendererIndex, out var bytes))
                    {
                        var mesh = UnityRendererGeometryExtractor.SharedMeshOf(outcomes[i].Renderer);
                        meshes.Add(use.RendererIndex, bytes = MeshStorage.Bytes(mesh, atlas: true));
                    }
                    costs.Add(new ResourceCost(ResourceKind.Mesh, use.RendererIndex, bytes));
                    retained = checked(retained + bytes);
                }
                if (retained > allowance)
                {
                    verdicts[g] = new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, retained, allowance);
                    continue;
                }
                var keys = new Dictionary<int, string>();
                AddPageKeys(keys, g, plan, uses);
                indices.Add(g);
                // Count new sharing, not slots already using one material.
                // A page per input cannot claim the baseline stock merges.
                offers.Add(new SelectionCandidate(orders, costs, shared: materials.Count - plan.Pages.Count,
                    tier: 3, editorPeak: pages.Peak, stockKeys: orders.ConvertAll(order => keys[order])));
            }
            if (offers.Count == 0) return default;
            var choice = optimizer != null && MergePass.NativeEnabled(optimizer)
                ? MergePass.NativeOf(optimizer, graph, bindings, artist, atlas: offers, pageLimit: limits.AvatarRetainedBytes).Selection
                : MaterialSelection.Choose(optimizer, graph, bindings, artist,
                    MaterialSelection.Budget(optimizer, graph, allowance, limits.AvatarRetainedBytes), null, offers, policies);
            var kept = new HashSet<int>(choice.Indices);
            var counted = new HashSet<int>();
            long added = 0;
            var selectedOrders = new HashSet<int>();
            for (var i = 0; i < offers.Count; i++)
            {
                if (!kept.Contains(i)) continue;
                selectedOrders.UnionWith(offers[i].Uses);
                foreach (var cost in offers[i].Costs)
                    if (cost.Kind != ResourceKind.Mesh || counted.Add(cost.Id)) added = checked(added + cost.Bytes);
            }
            for (var i = 0; i < offers.Count; i++)
            {
                if (kept.Contains(i)) continue;
                if (selectedOrders.Overlaps(offers[i].Uses))
                {
                    // The two layouts are mutually exclusive, not additive.
                    verdicts[indices[i]] = new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
                    continue;
                }
                var pages = checked(choice.PageBytes + offers[i].Costs[0].Bytes);
                if (pages > limits.AvatarRetainedBytes)
                {
                    verdicts[indices[i]] = new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, pages, limits.AvatarRetainedBytes);
                    continue;
                }
                var total = choice.Bytes;
                foreach (var cost in offers[i].Costs)
                    if (cost.Kind != ResourceKind.Mesh || !counted.Contains(cost.Id)) total = checked(total + cost.Bytes);
                verdicts[indices[i]] = total > allowance
                    ? new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, total, allowance)
                    : new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
            }
            return (added, choice.EditorPeak);
        }
    }
}
