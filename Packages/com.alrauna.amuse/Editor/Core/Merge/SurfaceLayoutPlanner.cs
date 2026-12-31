using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Semantics;
using static Alrauna.Amuse.Editor.Core.Merge.SurfaceLayout;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class SurfaceLayoutPlanner
    {
        private sealed class Path
        {
            internal readonly Path Next;
            internal readonly int Length, Removed, Vertices, Changed;
            internal readonly bool Normalize;
            internal Path() { }
            internal Path(Path next, int length, int vertices, bool normalize)
            {
                Next = next;
                Length = length;
                Normalize = normalize;
                Removed = next.Removed + length - 1;
                Vertices = next.Vertices + vertices;
                Changed = next.Changed + (length == 1 ? 0 : length);
            }
        }

        internal static SurfaceLayout Choose(IReadOnlyList<SurfaceUse> uses, int? targetSlots, int inputSlots)
        {
            if (targetSlots <= 0) throw new ArgumentOutOfRangeException(nameof(targetSlots));
            if (inputSlots < uses.Count) throw new ArgumentOutOfRangeException(nameof(inputSlots));
            var issues = new List<Issue>();
            var demands = new Dictionary<(int renderer, int vertex), (int first, int last, UvMapping map, int conflict)>();
            var cost = new int[uses.Count];
            var hasRemap = false;
            foreach (var use in uses)
                if (use.Writable && use.Normalized >= 0 && !use.Mapping.IsIdentity) { hasRemap = true; break; }
            for (int i = 0; i < uses.Count; i++)
            {
                var u = uses[i];
                var prev = i == 0 ? null : uses[i - 1];
                if (prev != null && prev.Renderer > u.Renderer ||
                    u.Slot != (prev?.Renderer == u.Renderer ? prev.Slot + 1 : 0))
                    throw new ArgumentException("Expected contiguous slots in renderer order.");
                if (!u.Writable)
                    issues.Add(new Issue(u.Renderer, u.Slot, -1, u.Blocker ?? LayoutBlocker.UnavailableEvidence, u.Detail, u.Refusal));
                else if (prev?.Renderer == u.Renderer && prev.Writable && !Exact(prev, u) && !Compatible(prev, u))
                    issues.Add(new Issue(u.Renderer, prev.Slot, u.Slot, u.Normalized < 0 || prev.Normalized < 0
                        ? LayoutBlocker.UnsupportedCoordinate : LayoutBlocker.DifferentInput,
                        prev.Detail ?? u.Detail ?? "Material inputs or render state differ."));
                if (!hasRemap) continue;
                foreach (int v in u.Vertices)
                {
                    var key = (u.Renderer, v);
                    if (!demands.TryGetValue(key, out var d))
                    {
                        demands.Add(key, (i, i, u.Mapping, -1));
                        if (!u.Mapping.IsIdentity) cost[i]++;
                    }
                    else demands[key] = (d.first, i, d.map, d.conflict < 0 && !d.map.Equals(u.Mapping) ? i : d.conflict);
                }
            }
            // A vertex is charged once at its first use. A movable interval
            // must contain the entire demand range for every moved vertex.
            var ranges = new (int left, int right, int conflict)[uses.Count];
            for (int i = 0; i < uses.Count; i++)
            {
                var u = uses[i];
                int left = i, right = i, conflict = -1;
                if (hasRemap && u.Writable && u.Normalized >= 0 && !u.Mapping.IsIdentity)
                foreach (int v in u.Vertices)
                {
                    var d = demands[(u.Renderer, v)];
                    left = Math.Min(left, d.first);
                    right = Math.Max(right, d.last);
                    if (conflict < 0 && d.conflict >= 0) conflict = d.conflict == i ? d.first : d.conflict;
                }
                ranges[i] = (left, right, conflict);
            }

            // A suffix cannot cross a renderer boundary. Sharing the count table
            // at that boundary joins renderer choices without a Cartesian product.
            int need = Math.Max(0, inputSlots - (targetSlots ?? 0));
            var paths = new Dictionary<int, Path>[uses.Count + 1];
            paths[uses.Count] = new Dictionary<int, Path> { [0] = new Path() };
            for (int start = uses.Count - 1; start >= 0; start--)
            {
                var first = uses[start];
                var choices = paths[start] = new Dictionary<int, Path>();
                if (!targetSlots.HasValue && first.Writable && start + 1 < uses.Count &&
                    first.Renderer == uses[start + 1].Renderer && uses[start + 1].Writable &&
                    Exact(first, uses[start + 1]) && (!hasRemap || first.Normalized < 0))
                {
                    Offer(1 + paths[start + 1][0].Length, 0, false);
                    continue;
                }
                Offer(1, 0, false);
                if (!first.Writable || need == 0) continue;
                bool exact = true, normalized = first.Normalized >= 0;
                int lastNeeded = start, vertices = 0, conflict = -1, source = start;
                for (int end = start; end < uses.Count; end++)
                {
                    var u = uses[end];
                    if (u.Renderer != first.Renderer || !u.Writable) break;
                    exact &= Exact(first, u);
                    normalized &= Compatible(first, u);
                    if (!exact && !normalized) break;
                    if (normalized && !u.Mapping.IsIdentity)
                    {
                        vertices += cost[end];
                        var range = ranges[end];
                        if (conflict < 0 && (range.left < start || range.conflict >= 0))
                        {
                            conflict = range.left < start ? range.left : range.conflict;
                            source = end;
                        }
                        if (range.right > lastNeeded && conflict < 0) { lastNeeded = range.right; source = end; }
                    }
                    if (end == start) continue;
                    if (exact) Offer(end - start + 1, 0, false);
                    else if (conflict < 0 && lastNeeded <= end) Offer(end - start + 1, vertices, true);
                    else if (conflict >= 0 || end + 1 == uses.Count || uses[end + 1].Renderer != u.Renderer ||
                        !uses[end + 1].Writable || !Compatible(first, uses[end + 1]))
                    {
                        issues.Add(new Issue(u.Renderer, uses[source].Slot, uses[conflict < 0 ? lastNeeded : conflict].Slot,
                            LayoutBlocker.SharedVertexCost, "A shared vertex needs different coordinates."));
                        break;
                    }
                }

                void Offer(int length, int cost, bool remap)
                {
                    foreach (var next in paths[start + length].Values)
                    {
                        int removed = next.Removed + length - 1;
                        int key = targetSlots.HasValue ? Math.Min(need, removed) : 0;
                        if (choices.TryGetValue(key, out var old))
                        {
                            int cmp = targetSlots.HasValue ? 0 : old.Removed.CompareTo(removed);
                            if (cmp == 0) cmp = (cost + next.Vertices).CompareTo(old.Vertices);
                            if (cmp == 0) cmp = (next.Changed + (length == 1 ? 0 : length)).CompareTo(old.Changed);
                            if (cmp == 0) cmp = old.Removed.CompareTo(removed);
                            if (cmp == 0) cmp = old.Length.CompareTo(length);
                            if (cmp >= 0) continue;
                        }
                        choices[key] = new Path(next, length, cost, remap);
                    }
                }
            }
            int best = 0;
            foreach (int k in paths[0].Keys) best = Math.Max(best, k);
            var chosen = paths[0][best];
            var groups = new List<Group>();
            int index = 0;
            for (var p = chosen; p.Next != null; p = p.Next)
            {
                groups.Add(new Group(uses, index, p.Length, p.Normalize));
                index += p.Length;
            }
            return new SurfaceLayout(groups, issues, chosen.Removed, chosen.Vertices, chosen.Changed);
        }

        private static bool Exact(SurfaceUse a, SurfaceUse b) => a.Original >= 0 && a.Original == b.Original;
        private static bool Compatible(SurfaceUse a, SurfaceUse b) => a.Normalized >= 0 && a.Normalized == b.Normalized;
    }
}
