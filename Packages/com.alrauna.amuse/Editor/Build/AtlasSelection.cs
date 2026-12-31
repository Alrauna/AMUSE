using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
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
            IReadOnlyList<CapturedAtlasUse> uses, bool generated = false)
        {
            for (var p = 0; p < plan.Pages.Count; p++)
            {
                var key = (generated ? "surface:" : "atlas:") + group + ":" + p;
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

        internal static (long Bytes, long Peak, ParameterSelection Parameters) Choose(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, IReadOnlyList<AtlasGroupPlan> plans,
            IReadOnlyList<CapturedAtlasUse> uses, IReadOnlyList<AtlasUseOutcome> outcomes, MaterialPolicies policies,
            AtlasBudgetVerdict[] verdicts, IReadOnlyDictionary<AtlasGroupPlan, (long Bytes, long Peak)> storage,
            AtlasBudgetLimits limits, IReadOnlyDictionary<int, IReadOnlyDictionary<int, SurfaceRecipe>> recipes,
            IReadOnlyDictionary<int, int> conditional, SurfaceObservation observation,
            IReadOnlyDictionary<int, ParameterOffer> parameterOffers,
            IReadOnlyDictionary<int, ParameterRefusal> parameterRefusals, ISet<int> withdrawn)
        {
            var optimizer = observation.Settings.Legacy;
            var parameterSlots = parameterOffers.Count == 0 && parameterRefusals.Count == 0 && observation.Batches.Count == 0 && observation.AnimationRefusals.Count == 0
                ? Array.Empty<MergeUseOutcome>() : observation.Slots;
            var allowance = optimizer == null ? limits.AvatarRetainedBytes : MergePass.SettingsOf(optimizer).ExtraMemoryBytes;
            var meshes = new Dictionary<int, long>();
            var offers = new List<SelectionCandidate>();
            var indices = new List<int>();
            var artist = new ArtistPolicyCapture();
            for (var g = 0; g < plans.Count; g++)
            {
                if (parameterOffers.ContainsKey(g)) continue;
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
                bool surface = recipes != null && recipes.ContainsKey(g);
                bool generated = surface && recipes[g][orders[0]].Generated;
                if (generated && !observation.JoinChildren.Contains(g) && StockCovers(orders))
                {
                    verdicts[g] = new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
                    continue;
                }
                AddPageKeys(keys, g, plan, uses, generated);
                indices.Add(g);
                // Count new sharing, not slots already using one material.
                // A page per input cannot claim the baseline stock merges.
                int shared = surface && renderers.Count > 1 ? observation.MaterialReduction(orders, plan.Pages.Count) :
                    materials.Count - plan.Pages.Count;
                offers.Add(new SelectionCandidate(orders, costs, shared: shared, materialOnly: observation.MaterialOnly.Contains(g),
                    conditional: surface ? conditional[g] : 0, tier: generated ? 5 : surface ? 4 : 3,
                    editorPeak: pages.Peak, stockKeys: orders.ConvertAll(order => keys[order])));
            }
            bool StockCovers(List<int> orders)
            {
                for (var i = 0; i < offers.Count; i++)
                {
                    var earlier = indices[i];
                    if (recipes.TryGetValue(earlier, out var map) && map[offers[i].Uses[0]].Generated) continue;
                    foreach (var page in plans[earlier].Pages)
                    {
                        var remaining = new HashSet<int>(orders);
                        foreach (var placement in page.Placements)
                        foreach (int use in placement.UseIndices) remaining.Remove(uses[use].CaptureOrder);
                        if (remaining.Count == 0) return true;
                    }
                }
                return false;
            }
            var resources = new Dictionary<int, int>();
            var tables = new Dictionary<(int, Hash128), List<ParameterOffer>>();
            var failures = new Dictionary<int, ParameterRefusal>(parameterRefusals);
            var details = new Dictionary<int, string>(observation.Details);
            int nextId = -1;
            foreach (var item in parameterOffers.Values)
            {
                if (!item.HasTable) continue;
                var identity = (policies[item.Orders[0]].IsolatedGroup, item.Pixels.Fingerprint);
                if (!tables.TryGetValue(identity, out var matches)) tables.Add(identity, matches = new List<ParameterOffer>());
                var match = matches.Find(other => other.Pixels.SameOutput(item.Pixels));
                resources.Add(item.Group, match == null ? nextId-- : resources[match.Group]);
                if (match == null) matches.Add(item);
            }
            foreach (var item in parameterOffers.Values.OrderByDescending(o => o.Direct).ThenByDescending(o => o.Conditional)
                         .ThenBy(o => o.Widen).ThenBy(o => o.Group))
            {
                int group = item.Group;
                if (withdrawn != null && withdrawn.Contains(group))
                {
                    Reject(item, ParameterRefusal.Storage);
                    continue;
                }
                var costs = new List<ResourceCost>();
                long peak = checked((item.Pixels?.Bytes ?? 0) * 3);
                if (item.PageIndex >= 0)
                {
                    if (verdicts[group].Refusal != AtlasUseRefusal.None) continue;
                    var page = storage[plans[group]];
                    costs.Add(new ResourceCost(ResourceKind.Page, group, page.Bytes));
                    peak = checked(peak + page.Peak);
                }
                if (peak > limits.PeakTemporaryBytes)
                {
                    if (item.PageIndex >= 0) verdicts[group] = new AtlasBudgetVerdict(AtlasUseRefusal.PeakBudget, peak, limits.PeakTemporaryBytes);
                    Reject(item, ParameterRefusal.ParameterBudget, "Editor peak", peak, limits.PeakTemporaryBytes);
                    continue;
                }
                if (item.HasTable && !NativePixels.ParameterStorage(item.Pixels.Layout.Image.Format))
                {
                    if (item.PageIndex >= 0) verdicts[group] = new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
                    Reject(item, ParameterRefusal.Storage);
                    continue;
                }
                if (item.HasTable) costs.Add(new ResourceCost(ResourceKind.Parameter, resources[group], item.Pixels.Bytes));
                if (item.Images?.Simplified.Contains("_EmissionMap") == true)
                    costs.Add(new ResourceCost(ResourceKind.Fallback, policies[item.Orders[0]].IsolatedGroup, 4));
                var seen = new HashSet<int>();
                var materials = new HashSet<Material>();
                foreach (int order in item.Orders)
                {
                    var slot = parameterSlots[order];
                    materials.Add(slot.Material);
                    int index = slot.Use.RendererIndex;
                    if (!seen.Add(index)) continue;
                    var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                    if (!meshes.TryGetValue(index, out long bytes)) meshes.Add(index, bytes = MeshStorage.Bytes(mesh, atlas: true));
                    costs.Add(new ResourceCost(ResourceKind.Mesh, index, bytes));
                    if (item.Widen) costs.Add(new ResourceCost(ResourceKind.VertexRows, index, MeshStorage.RowBytes(mesh)));
                }
                indices.Add(group);
                int shared = item.SwapOnly ? 0 : seen.Count > 1 ? observation.MaterialReduction(item.Orders, 1) : materials.Count - 1;
                offers.Add(new SelectionCandidate(item.Orders, costs, shared: shared, materialOnly: observation.MaterialOnly.Contains(group),
                    conditional: item.Conditional, tier: item.Program == null ? 4 : item.Widen ? 7 : 6,
                    error: item.Layout?.Error ?? 0, editorPeak: peak,
                    stockKeys: Enumerable.Repeat(item.Key, item.Orders.Count).ToArray(), settingsReads: item.Layout?.Width ?? 0,
                    fallbackInputs: (item.Layout?.Fallback.Count ?? 0) + (item.Images?.Simplified.Count ?? 0),
                    imageReads: item.Images?.ExtraReads ?? 0));
            }

            void Reject(ParameterOffer item, ParameterRefusal reason, string limit = null, long needed = 0, long available = 0)
            {
                foreach (int order in item.Orders)
                {
                    if (failures.ContainsKey(order)) continue;
                    failures.Add(order, reason);
                    if (limit != null) details.Add(order, limit + " needs " + needed + " bytes. Available: " + available + " bytes.");
                }
            }

            var batchIds = new List<int>();
            var candidates = new Dictionary<int, SelectionCandidate>();
            if (observation.Batches.Count + observation.JoinChildren.Count != 0)
            {
                for (int k = offers.Count - 1; k >= 0; k--)
                {
                    int id = indices[k];
                    if (!observation.JoinChildren.Contains(id)) continue;
                    candidates.Add(id, offers[k]);
                    if (!observation.BatchOnly.Contains(id)) continue;
                    offers.RemoveAt(k);
                    indices.RemoveAt(k);
                    if (id < plans.Count) verdicts[id] = new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
                }
                foreach (var batch in observation.Batches.Values)
                {
                    if (withdrawn?.Contains(batch.Id) == true || !batch.Children.All(candidates.ContainsKey)) continue;
                    var children = batch.Children.Select(g => candidates[g]).ToArray();
                    var costs = children.SelectMany(c => c.Costs).Where(c => c.Kind != ResourceKind.Mesh && c.Kind != ResourceKind.VertexRows)
                        .GroupBy(c => (c.Kind, c.Id)).Select(g => g.First()).ToList();
                    costs.Add(new ResourceCost(ResourceKind.JoinedMesh, batch.Id, batch.Bytes));
                    long peak = checked(batch.Peak + children.Sum(c => c.EditorPeak));
                    if (peak > limits.PeakTemporaryBytes) continue;
                    int shared = batch.Plan.Orders.Select(o => batch.Slots[o].Material).Distinct().Count() - batch.Groups.Count;
                    indices.Add(batch.Id);
                    offers.Add(new SelectionCandidate(batch.Plan.Orders, costs, direct: batch.Direct, shared: Math.Max(0, shared),
                        tier: 3 + children.Sum(c => c.Tier), editorPeak: peak, settingsReads: children.Sum(c => c.SettingsReads),
                        imageReads: children.Sum(c => c.ImageReads), fallbackInputs: children.Sum(c => c.FallbackInputs),
                        rendererBatch: batch.Id));
                }
            }
            var mapped = new List<int>();
            var keysByOrder = new Dictionary<int, string>();
            long parameterBytes = 0;
            ParameterSelection Result() => new ParameterSelection(parameterOffers, parameterSlots, mapped, keysByOrder,
                new ReadOnlyDictionary<int, ParameterRefusal>(failures), resources, parameterBytes, details, observation.Batches, batchIds, observation.AnimationRefusals);
            RetainedSelection choice;
            while (true)
            {
                if (offers.Count == 0) return (0, 0, Result());
                choice = observation.Settings.Pick != null ? observation.Settings.Pick(offers, indices, observation) :
                    optimizer != null && MergePass.NativeEnabled(optimizer)
                    ? MergePass.NativeOf(optimizer, graph, bindings, artist, atlas: offers, pageLimit: limits.AvatarRetainedBytes, batches: observation.Batches).Selection
                    : MaterialSelection.Choose(optimizer, graph, bindings, artist,
                        MaterialSelection.Budget(optimizer, graph, allowance, limits.AvatarRetainedBytes), null, offers, policies, batches: observation.Batches);
                if (parameterOffers.Count == 0 && observation.Batches.Count == 0) break;
                var widened = new HashSet<Renderer>();
                int last = -1;
                foreach (int i in choice.Indices)
                    if (i < indices.Count && parameterOffers.TryGetValue(indices[i], out var item) && item.Widen)
                    {
                        foreach (int order in item.Orders) widened.Add(parameterSlots[order].Renderer);
                        last = i;
                    }
                var selected = choice.Indices.Where(i => i < offers.Count && offers[i].RendererBatch >= 0).ToArray();
                if (selected.Length > 0)
                {
                    if (RendererJoinOffers.SamePrediction(observation.D4rk, selected.Select(i => observation.Batches[indices[i]]),
                        observation.Projection.Renderers, widened)) break;
                    last = selected.Max();
                }
                else if (last < 0 || ParameterOffers.SamePrediction(observation.D4rk, observation.Projection.Renderers, widened)) break;
                int group = indices[last];
                if (parameterOffers.ContainsKey(group)) Reject(parameterOffers[group], ParameterRefusal.Address);
                if (group < plans.Count) verdicts[group] = new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
                indices.RemoveAt(last);
                offers.RemoveAt(last);
            }
            var kept = new HashSet<int>(choice.Indices);
            var consumed = new HashSet<int>();
            var counted = new HashSet<(ResourceKind, int)>();
            long added = 0, editorPeak = 0;
            for (int i = 0; i < offers.Count; i++)
            {
                if (!kept.Contains(i)) continue;
                var offer = offers[i];
                if (offer.RendererBatch >= 0)
                {
                    var batch = observation.Batches[offer.RendererBatch];
                    batchIds.Add(batch.Id);
                    foreach (var id in batch.Children)
                    {
                        consumed.Add(id);
                        if (parameterOffers.ContainsKey(id)) mapped.Add(id);
                        if (id < plans.Count) verdicts[id] = AtlasBudgetVerdict.Admitted;
                    }
                }
                if (parameterOffers.ContainsKey(indices[i])) mapped.Add(indices[i]);
                for (int k = 0; k < offer.Uses.Count; k++)
                {
                    int order = offer.Uses[k];
                    if (offer.RendererBatch < 0) keysByOrder.Add(order, offer.StockKeys[k]);
                    failures.Remove(order);
                    details.Remove(order);
                }
                editorPeak = Math.Max(editorPeak, offer.EditorPeak);
                foreach (var cost in offer.Costs)
                {
                    if (!counted.Add((cost.Kind, cost.Id))) continue;
                    added = checked(added + cost.Bytes);
                    if (cost.Kind == ResourceKind.Parameter) parameterBytes = checked(parameterBytes + cost.Bytes);
                }
            }
            for (int i = 0; i < offers.Count; i++)
            {
                if (kept.Contains(i)) continue;
                int group = indices[i];
                if (consumed.Contains(group)) continue;
                bool overlap = offers[i].Uses.Any(keysByOrder.ContainsKey);
                long pages = choice.PageBytes, total = choice.Bytes, maps = choice.ParameterBytes;
                foreach (var cost in offers[i].Costs)
                {
                    if (counted.Contains((cost.Kind, cost.Id))) continue;
                    total = checked(total + cost.Bytes);
                    if (cost.Kind == ResourceKind.Page) pages = checked(pages + cost.Bytes);
                    if (cost.Kind == ResourceKind.Parameter) maps = checked(maps + cost.Bytes);
                }
                if (!overlap && parameterOffers.TryGetValue(group, out var rejected))
                {
                    long limit = observation.Settings._parameterMemoryMegabytes * 1048576L;
                    if (maps > limit) Reject(rejected, ParameterRefusal.ParameterBudget, "Parameter Maps", maps, limit);
                    else if (total > allowance) Reject(rejected, ParameterRefusal.ParameterBudget, "Extra Memory", total, allowance);
                }
                if (group >= plans.Count) continue;
                verdicts[group] = !overlap && pages > limits.AvatarRetainedBytes
                    ? new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, pages, limits.AvatarRetainedBytes)
                    : !overlap && total > allowance ? new AtlasBudgetVerdict(AtlasUseRefusal.AvatarBudget, total, allowance)
                    : new AtlasBudgetVerdict(AtlasUseRefusal.Selection, 0, 0);
            }
            return (added, editorPeak, Result());
        }
    }
}
