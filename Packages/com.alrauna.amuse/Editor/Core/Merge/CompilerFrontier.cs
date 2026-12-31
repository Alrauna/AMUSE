using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum StackEffect { Independent, NeedsComparison, AlreadyCovered }

    internal sealed class CompilerOffer
    {
        internal readonly string Id, Kind;
        internal readonly SelectionCandidate Group;
        internal readonly CompilerDelta Delta;
        internal readonly IReadOnlyList<string> Reads, Writes, Requires;
        internal readonly int Approval, Remaining, ProtectedLevels;
        internal readonly StackEffect Effect;
        internal readonly bool Specialized;

        internal CompilerOffer(string id, string kind, SelectionCandidate group, CompilerDelta delta, int remaining,
            string[] writes, string[] reads = null, string[] requires = null, int approval = 0,
            StackEffect effect = StackEffect.Independent, bool specialized = false, int protectedLevels = 0)
        {
            Id = id;
            Kind = kind;
            Group = group;
            Delta = delta;
            Remaining = remaining;
            Reads = Array.AsReadOnly(reads ?? Array.Empty<string>());
            Writes = Array.AsReadOnly(writes);
            Requires = Array.AsReadOnly(requires ?? Array.Empty<string>());
            Approval = approval;
            ProtectedLevels = protectedLevels;
            Effect = effect;
            Specialized = specialized;
        }
    }

    internal static class CompilerFrontier
    {
        private const int Width = 32;
        internal static IReadOnlyList<CompilerRecipe> Search(IReadOnlyList<CompilerOffer> offers, CompilerPolicy policy, int limit) =>
            Search(offers, policy, limit, out _);

        internal static IReadOnlyList<CompilerRecipe> Search(IReadOnlyList<CompilerOffer> offers, CompilerPolicy policy,
            int limit, out bool truncated)
        {
            if (limit is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(limit));
            truncated = false;
            var map = new Dictionary<string,CompilerOffer>(StringComparer.Ordinal);
            var beam = new List<CompilerRecipe>();
            foreach (var offer in offers.OrderBy(o => o.Group.Uses[0]).ThenBy(o => o.Kind, StringComparer.Ordinal)
                         .ThenBy(o => o.Id, StringComparer.Ordinal))
            {
                if (!map.TryAdd(offer.Id, offer)) continue;
                for (int k = beam.Count - 1; k >= -1; k--)
                {
                    var path = k < 0 ? null : beam[k];
                    if (path != null && path.Operations.Any(id => Conflict(map[id], offer))) continue;
                    var ids = new string[(path?.Operations.Count ?? 0) + 1];
                    if (path != null) for (int n = 0; n < ids.Length - 1; n++) ids[n] = path.Operations[n];
                    ids[ids.Length - 1] = offer.Id;
                    beam.Add(Combine(ids, map));
                }
                // The empty path is implicit and can start a new portfolio at any offer.
                if (beam.Count >= Width)
                {
                    truncated = true;
                    beam = Reserve(beam, Width - 1, policy, map);
                }
            }
            beam.RemoveAll(r => r.Operations.Any(id => map[id].Requires.Any(need => !r.Operations.Contains(need)) ||
                map[id].Effect == StackEffect.AlreadyCovered && !r.Operations.Any(other => map[other].Requires.Contains(id))));
            var frontier = beam.Where(b => !beam.Any(a => a != b && Dominates(a, b, map))).ToList();
            truncated |= frontier.Count > limit;
            return Reserve(frontier, limit, policy, map);
        }

        private static bool Conflict(CompilerOffer a, CompilerOffer b) =>
            a.Group.Uses.Intersect(b.Group.Uses).Any() || a.Writes.Intersect(b.Writes).Any() ||
            a.Writes.Intersect(b.Reads).Any() || b.Writes.Intersect(a.Reads).Any();

        private static CompilerRecipe Combine(string[] ids, Dictionary<string,CompilerOffer> map)
        {
            var d = new long[(int)Metric.Count];
            var shared = new Dictionary<(ResourceKind,int),long>();
            long known = CompilerCost.All;
            int removed = 0, changed = 0, approval = 0;
            var hash = Hash128.Compute("layout:1");
            checked
            {
                foreach (string id in ids)
                {
                    var o = map[id];
                    hash.Append(id.Length); hash.Append(id);
                    known &= o.Delta.Known;
                    removed += o.Group.Direct;
                    changed += o.Group.Uses.Count;
                    approval |= o.Approval;
                    for (Metric m = 0; m < Metric.Count; ++m)
                        d[(int)m] = (m is Metric.Reads or Metric.AllReads or Metric.Peak) && id != ids[0] ?
                            Math.Max(d[(int)m],o.Delta[m]) : d[(int)m] + o.Delta[m];
                    foreach (var resource in o.Group.Costs)
                    {
                        var key = (resource.Kind,resource.Id);
                        if (shared.TryAdd(key,resource.Bytes)) continue;
                        if (shared[key] != resource.Bytes) throw new InvalidOperationException("Resource cost changed.");
                        bool mesh = resource.Kind is ResourceKind.Mesh or ResourceKind.JoinedMesh or ResourceKind.VertexRows;
                        d[(int)(mesh ? Metric.Mesh : Metric.Textures)] -= resource.Bytes;
                        if (!mesh) d[(int)Metric.Resident] -= resource.Bytes;
                    }
                }
            }
            var first = map[ids[0]];
            return new CompilerRecipe(ids.Length == 1 ? ids[0] : hash.ToString(), new CompilerDelta(d, known),
                first.Remaining + first.Group.Direct - removed, changed, approval != 0, ids,
                ids.Any(id => map[id].Effect == StackEffect.NeedsComparison) ? StackEffect.NeedsComparison : StackEffect.Independent,
                ids.Any(id => map[id].Specialized));
        }

        private static int ClassOf(CompilerRecipe recipe, Dictionary<string,CompilerOffer> map) =>
            recipe.Operations.Aggregate(0,(mask,id) => mask | map[id].Approval);

        private static bool Dominates(CompilerRecipe a, CompilerRecipe b, Dictionary<string,CompilerOffer> map)
        {
            // An inexpensive short prefix can fail the unprotected tail check during acquisition.
            if (a.Operations.Max(id => map[id].ProtectedLevels) < b.Operations.Max(id => map[id].ProtectedLevels)) return false;
            if (a.Effect != b.Effect || a.Specialized != b.Specialized) return false;
            // A larger detail drop, or a change on another input, is not the same permission.
            if (a.Compromise && !a.Operations.Where(id => map[id].Approval != 0)
                    .SequenceEqual(b.Operations.Where(id => map[id].Approval != 0))) return false;
            if (a.Slots > b.Slots || a.Delta.Known != CompilerCost.All || b.Delta.Known != CompilerCost.All ||
                ClassOf(a,map) != ClassOf(b,map)) return false;
            bool better = a.Slots < b.Slots;
            for (Metric m = 0; m < Metric.Count; m++)
            {
                if (a.Delta[m] > b.Delta[m]) return false;
                better |= a.Delta[m] < b.Delta[m];
            }
            return better;
        }

        private static List<CompilerRecipe> Reserve(List<CompilerRecipe> rows, int count, CompilerPolicy policy,
            Dictionary<string,CompilerOffer> map)
        {
            rows.Sort(policy.Compare);
            if (rows.Count <= count) return rows;
            var result = new List<CompilerRecipe>(count);
            void Take(CompilerRecipe row)
            {
                if (row != null && result.Count < count && !result.Contains(row)) result.Add(row);
            }
            Take(rows.FirstOrDefault(r => !r.Compromise && r.Specialized));
            Take(rows.FirstOrDefault(r => !r.Compromise && r.Effect == StackEffect.Independent && policy.Assess(r.Delta,false).Reason == null));
            Take(rows.FirstOrDefault(r => !r.Compromise && policy.Assess(r.Delta,false).Reason == null));
            Take(rows.OrderByDescending(r => r.Operations.Max(id => map[id].ProtectedLevels)).First());
            Take(rows[0]);
            for (int p = 0; p <= 3; p++)
            {
                var order = policy.WithPriority(p);
                Take(rows.Aggregate((a,b) => order.Compare(a,b) <= 0 ? a : b));
            }
            Take(rows.OrderBy(r => r.Slots).First());
            for (int bit = 1; bit <= 4; bit *= 2) Take(rows.FirstOrDefault(r => (ClassOf(r,map) & bit) != 0));
            foreach (var row in rows) Take(row);
            result.Sort(policy.Compare);
            return result;
        }
    }
}
