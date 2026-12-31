using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Core
{
    internal static class SelectionObjective
    {
        internal const int Balanced = 0, Rendering = 1, Memory = 2;
    }

    internal readonly struct SelectionBudget
    {
        internal readonly long Extra, Parameter, PageLimit;
        internal readonly int Objective, Slots;
        internal readonly bool Thorough, RankAware, Safe;
        internal readonly long? TextureBytes;

        internal SelectionBudget(long extra, long parameter = 0, bool safe = true,
            int objective = SelectionObjective.Balanced, bool thorough = false, bool rankAware = false,
            int slots = 0, long? textureBytes = null, long pageLimit = long.MaxValue)
        {
            if (extra < 0 || parameter < 0 || pageLimit < 0 || slots < 0 || textureBytes < 0 || objective < 0 || objective > 2)
                throw new ArgumentOutOfRangeException(nameof(extra));
            Extra = extra;
            Parameter = parameter;
            PageLimit = pageLimit;
            Safe = safe;
            Objective = objective;
            Thorough = thorough;
            RankAware = rankAware;
            Slots = slots;
            TextureBytes = textureBytes;
        }

        internal SelectionBudget WithExtra(long remaining) => new SelectionBudget(remaining, Parameter,
            Safe, Objective, Thorough, RankAware, Slots, TextureBytes, PageLimit);
    }

    internal enum ResourceKind { Native, Parameter, Page, Mesh, VertexRows, Fallback, JoinedMesh }

    // IDs are local to a single search and kind. An output shared by several
    // groups must describe the same storage. A replacement has no credit by
    // default: only the host can prove the last original reference disappears.
    internal readonly struct ResourceCost
    {
        internal readonly ResourceKind Kind;
        internal readonly int Id;
        internal readonly long Bytes;
        internal ResourceCost(ResourceKind kind, int id, long bytes)
        {
            if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));
            Kind = kind;
            Id = id;
            Bytes = bytes;
        }
    }

    // Each candidate is a whole compatible group, never a pairwise edge.
    // Capture orders are exclusive. Conditional downstream savings are never
    // counted as a direct slot reduction, a rank improvement or a budget credit.
    internal sealed class SelectionCandidate
    {
        internal readonly IReadOnlyList<int> Uses;
        internal readonly IReadOnlyList<ResourceCost> Costs;
        internal readonly int Direct, Shared, Conditional, WorkSaved, Tier, SettingsReads, FallbackInputs, ImageReads;
        internal readonly double Error;
        internal readonly int RendererBatch = -1;
        internal readonly bool MaterialOnly;
        internal readonly long EditorPeak;
        internal readonly IReadOnlyList<string> StockKeys;
        internal readonly IReadOnlyList<SelectionCandidate> Linked;
        internal readonly ISet<int> OriginalUvRenderers;

        internal SelectionCandidate(IReadOnlyList<int> uses, IReadOnlyList<ResourceCost> costs,
            int direct = 0, int shared = 0, int conditional = 0, int workSaved = 0, int tier = 0,
            double error = 0, long editorPeak = 0, IReadOnlyList<string> stockKeys = null,
            ISet<int> originalUvRenderers = null, int settingsReads = 0, int fallbackInputs = 0, int imageReads = 0, int rendererBatch = -1,
            bool materialOnly = false)
        {
            if (uses.Count == 0 || direct < 0 || direct >= uses.Count || shared < 0 || conditional < 0 ||
                tier < 0 || error < 0 || double.IsNaN(error) || double.IsInfinity(error) || editorPeak < 0)
                throw new ArgumentException("Invalid group benefit or cost.");
            if (stockKeys != null && stockKeys.Count != uses.Count)
                throw new ArgumentException("Each projected slot needs a material key.");
            StockKeys = stockKeys;
            OriginalUvRenderers = originalUvRenderers;
            Uses = uses;
            Costs = costs;
            Direct = direct;
            Shared = shared;
            Conditional = conditional;
            WorkSaved = workSaved;
            SettingsReads = settingsReads;
            FallbackInputs = fallbackInputs;
            ImageReads = imageReads;
            RendererBatch = rendererBatch;
            MaterialOnly = materialOnly;
            Tier = tier;
            Error = error;
            EditorPeak = editorPeak;
        }

        // Equal layouts on aliases are one decision, not one material.
        // Each constituent still has its own isolation and preference check.
        internal SelectionCandidate(IReadOnlyList<SelectionCandidate> linkedStockGroups)
        {
            var slots = new List<int>();
            var resources = new List<ResourceCost>();
            foreach (var part in linkedStockGroups)
            {
                slots.AddRange(part.Uses);
                resources.AddRange(part.Costs);
                Direct = checked(Direct + part.Direct);
                Shared = checked(Shared + part.Shared);
                Conditional = checked(Conditional + part.Conditional);
            }
            Linked = linkedStockGroups;
            Uses = slots;
            Costs = resources;
        }
    }

    internal sealed class RetainedSelection
    {
        private readonly List<int> indices;
        internal IReadOnlyList<int> Indices => indices;
        internal readonly long Bytes, ParameterBytes, PageBytes, MeshBytes, EditorPeak;
        internal int DirectSlots { get; private set; }
        internal long TotalBytes { get; private set; }
        internal readonly int ConditionalSlots;
        private readonly int shared, work, preference, tier, settingsReads, fallbackInputs, imageReads;
        private readonly double error;

        private RetainedSelection() { indices = new List<int>(); }

        private RetainedSelection(RetainedSelection previous, int index, SelectionCandidate group,
            long added, long maps, long pages, long mesh, int preferred)
        {
            indices = new List<int>(previous.indices.Count + 1);
            indices.AddRange(previous.indices);
            indices.Add(index);
            checked
            {
                Bytes = previous.Bytes + added;
                ParameterBytes = previous.ParameterBytes + maps;
                PageBytes = previous.PageBytes + pages;
                MeshBytes = previous.MeshBytes + mesh;
                EditorPeak = Math.Max(previous.EditorPeak, group.EditorPeak);
                DirectSlots = previous.DirectSlots + group.Direct;
                ConditionalSlots = previous.ConditionalSlots + group.Conditional;
                shared = previous.shared + group.Shared;
                work = previous.work + group.WorkSaved;
                preference = previous.preference + preferred;
                tier = previous.tier + group.Tier;
                settingsReads = previous.settingsReads + group.SettingsReads;
                fallbackInputs = previous.fallbackInputs + group.FallbackInputs;
                imageReads = previous.imageReads + group.ImageReads;
                error = Math.Max(previous.error, group.Error);
            }
        }

        // A streaming beam avoids exponential subset enumeration. Keep the
        // empty baseline available at every step, even in single-path Fast.
        internal static RetainedSelection Choose(SelectionBudget budget, IReadOnlyList<SelectionCandidate> groups,
            MaterialPolicies policies = default,
            Func<IReadOnlyList<int>, long, (int Direct, long MeshBytes)> stock = null)
        {
            var width = budget.Thorough ? 8 : 1;
            var empty = new RetainedSelection();
            ScoreStock(empty);
            bool prioritizeDraws = false, materialOnly = false, other = false;
            if (!budget.Safe && stock != null)
                foreach (var group in groups)
                {
                    prioritizeDraws |= group.Shared > 0;
                    if (group.MaterialOnly) materialOnly = true;
                    else other = true;
                }

            // Fast retains only one path. Preserve the original alternatives even if a
            // material-only offer crowded out an intermediate step of a better portfolio.
            Dictionary<(RetainedSelection, int), RetainedSelection> cache = null;
            if (!materialOnly || !other) return Search(false);
            cache = new Dictionary<(RetainedSelection, int), RetainedSelection>();
            var baseline = Search(true);
            var expanded = Search(false);
            return expanded.BetterThan(baseline, budget, prioritizeDraws) ? expanded : baseline;

            RetainedSelection Search(bool skipMaterialOnly)
            {
                var beam = new List<RetainedSelection>(width + 1) { empty };
                var next = new List<RetainedSelection>(width + 1);
                var sizes = new Dictionary<(ResourceKind, int), long>();
                var outputs = new HashSet<(ResourceKind, int)>();
                var occupied = new HashSet<int>();
                var preferred = new HashSet<int>();
                for (var index = 0; index < groups.Count; index++)
                {
                    var group = groups[index];
                    if (skipMaterialOnly && group.MaterialOnly) continue;
                    var parts = group.Linked;
                    var matches = 0;
                    var allowed = true;
                    var safe = !policies.HasOverrides && budget.Safe;
                    occupied.Clear();
                    for (var part = 0; part < (parts?.Count ?? 1); part++)
                    {
                        var uses = parts == null ? group.Uses : parts[part].Uses;
                        var partition = policies[uses[0]].IsolatedGroup;
                        preferred.Clear();
                        foreach (var use in uses)
                        {
                            var policy = policies[use];
                            if (policies.HasOverrides && policy.Quality == 0) safe = true;
                            if (policy.IsolatedGroup != partition || !policy.Allows(Exclusion.None)) allowed = false;
                            if (!occupied.Add(use)) throw new InvalidOperationException("A group contains the same slot twice.");
                            if (policy.PreferredGroup > 0 && !preferred.Add(policy.PreferredGroup)) matches++;
                        }
                    }
                    if (!allowed) continue;
                    foreach (var cost in group.Costs)
                    {
                        if (safe && cost.Kind == ResourceKind.Parameter && cost.Bytes != 0) allowed = false;
                        var id = (cost.Kind, cost.Id);
                        if (sizes.TryGetValue(id, out var size) && size != cost.Bytes)
                            throw new InvalidOperationException("Inconsistent size for a shared output.");
                        sizes[id] = cost.Bytes;
                    }
                    if (!allowed) continue;

                    next.Clear();
                    next.AddRange(beam);
                    for (var b = 0; b <= beam.Count; b++)
                    {
                        var path = b == beam.Count ? empty : beam[b];
                        if (path == empty && b == beam.Count && beam[beam.Count - 1] == empty) continue;
                        outputs.Clear();
                        var conflict = false;
                        foreach (var chosen in path.indices)
                        {
                            var prior = groups[chosen];
                            if (ChangesUvs(prior, group) || ChangesUvs(group, prior)) { conflict = true; break; }
                            foreach (var use in prior.Uses)
                                if (occupied.Contains(use)) { conflict = true; break; }
                            if (conflict) break;
                            foreach (var cost in prior.Costs) outputs.Add((cost.Kind, cost.Id));
                        }
                        if (conflict) continue;
                        long added = 0, maps = 0, pages = 0, mesh = 0;
                        checked
                        {
                            foreach (var cost in group.Costs)
                            {
                                if (!outputs.Add((cost.Kind, cost.Id))) continue;
                                added += cost.Bytes;
                                if (cost.Kind == ResourceKind.Parameter) maps += cost.Bytes;
                                if (cost.Kind == ResourceKind.Page) pages += cost.Bytes;
                                if (cost.Kind == ResourceKind.JoinedMesh || cost.Kind == ResourceKind.Mesh || cost.Kind == ResourceKind.VertexRows) mesh += cost.Bytes;
                            }
                        }
                        if (added > budget.Extra - path.Bytes || maps > budget.Parameter - path.ParameterBytes ||
                            pages > budget.PageLimit - path.PageBytes) continue;
                        if (cache == null || !cache.TryGetValue((path, index), out var candidate))
                        {
                            candidate = new RetainedSelection(path, index, group, added, maps, pages, mesh, matches);
                            ScoreStock(candidate);
                            if (skipMaterialOnly) cache.Add((path, index), candidate);
                        }
                        var position = 0;
                        while (position < next.Count && !candidate.BetterThan(next[position], budget, prioritizeDraws)) position++;
                        if (position >= width) continue;
                        next.Insert(position, candidate);
                        if (next.Count > width) next.RemoveAt(width);
                    }
                    (next, beam) = (beam, next);
                }
                return beam[0];
            }

            // Stock is an alternative even for the empty representation set.
            // Recompute it for each branch with only that branch's remainder.
            void ScoreStock(RetainedSelection choice)
            {
                choice.TotalBytes = choice.Bytes;
                if (stock == null) return;
                var remaining = budget.Extra - choice.Bytes;
                var result = stock(choice.indices, remaining);
                if (result.Direct < 0 || result.MeshBytes < 0 || result.MeshBytes > remaining)
                    throw new InvalidOperationException("Stock projection exceeded its remaining budget.");
                choice.DirectSlots = result.Direct;
                choice.TotalBytes += result.MeshBytes;
            }
        }

        // A compiler recipe has already chosen a complete group. Preserve the same storage ledger.
        internal static RetainedSelection SelectOne(IReadOnlyList<SelectionCandidate> offers, int index)
        {
            var empty = new RetainedSelection();
            if (index < 0) return empty;
            var offer = offers[index];
            long added = 0, maps = 0, pages = 0, mesh = 0;
            var seen = new HashSet<(ResourceKind,int)>();
            checked
            {
                foreach (var item in offer.Costs)
                {
                    if (!seen.Add((item.Kind,item.Id))) continue;
                    added += item.Bytes;
                    if (item.Kind == ResourceKind.Parameter) maps += item.Bytes;
                    if (item.Kind == ResourceKind.Page) pages += item.Bytes;
                    if (item.Kind is ResourceKind.Mesh or ResourceKind.JoinedMesh or ResourceKind.VertexRows) mesh += item.Bytes;
                }
            }
            var result = new RetainedSelection(empty,index,offer,added,maps,pages,mesh,0);
            result.TotalBytes = added;
            return result;
        }

        private static bool ChangesUvs(SelectionCandidate rewrite, SelectionCandidate other)
        {
            if (other.OriginalUvRenderers == null) return false;
            foreach (var cost in rewrite.Costs)
                if (cost.Kind == ResourceKind.Mesh && other.OriginalUvRenderers.Contains(cost.Id)) return true;
            return false;
        }

        // Windows SDK StatsLevels/{Excellent,Good,Medium,Poor}_Windows.asset.
        // Only compare the limiting tracked category, never predict overall rank.
        internal static int TextureTier(long textures) => textures <= 40L << 20 ? 0 : textures <= 75L << 20 ? 1 : textures <= 110L << 20 ? 2 :
                textures <= 150L << 20 ? 3 : 4;

        private int LimitingCategory(SelectionBudget budget)
        {
            var slots = budget.Slots - DirectSlots;
            var textures = checked(budget.TextureBytes.Value + (Bytes - MeshBytes));
            return Math.Max(slots <= 4 ? 0 : slots <= 8 ? 1 : slots <= 16 ? 2 : slots <= 32 ? 3 : 4,
                TextureTier(textures));
        }

        private bool BetterThan(RetainedSelection other, SelectionBudget budget, bool prioritizeDraws)
        {
            if (budget.RankAware && budget.TextureBytes.HasValue)
            {
                var category = LimitingCategory(budget).CompareTo(other.LimitingCategory(budget));
                if (category != 0) return category < 0;
            }
            if (budget.Objective == SelectionObjective.Memory && TotalBytes != other.TotalBytes) return TotalBytes < other.TotalBytes;
            if (prioritizeDraws)
            {
                if (DirectSlots != other.DirectSlots) return DirectSlots > other.DirectSlots;
                if (shared != other.shared) return shared > other.shared;
            }
            // For an equal saving, keep the blocked-shader view when an
            // independently authorized tint bake or stock route can provide it.
            if (DirectSlots == other.DirectSlots && shared == other.shared && ConditionalSlots == other.ConditionalSlots &&
                fallbackInputs != other.fallbackInputs) return fallbackInputs < other.fallbackInputs;
                if (DirectSlots == other.DirectSlots && shared == other.shared && ConditionalSlots == other.ConditionalSlots &&
                    imageReads != other.imageReads) return imageReads < other.imageReads;
            if (budget.Objective == SelectionObjective.Balanced && TotalBytes != other.TotalBytes)
            {
                // Compare benefit per relative budget use. A complete allowance
                // doubles the denominator. No GPU time or draw weights assumed.
                decimal left = DirectSlots + shared, right = other.DirectSlots + other.shared;
                var comparison = (left * (budget.Extra + (decimal)other.TotalBytes))
                    .CompareTo(right * (budget.Extra + (decimal)TotalBytes));
                if (comparison != 0) return comparison > 0;
            }
            if (DirectSlots != other.DirectSlots) return DirectSlots > other.DirectSlots;
            if (settingsReads != other.settingsReads && shared == other.shared && ConditionalSlots == other.ConditionalSlots)
                return settingsReads < other.settingsReads;
            if (work != other.work) return work > other.work;
            if (shared != other.shared) return shared > other.shared;
            if (TotalBytes != other.TotalBytes) return TotalBytes < other.TotalBytes;
            if (error != other.error) return error < other.error;
            if (tier != other.tier) return tier < other.tier;
            if (ConditionalSlots != other.ConditionalSlots) return ConditionalSlots > other.ConditionalSlots;
            return preference > other.preference;
        }
    }
}
