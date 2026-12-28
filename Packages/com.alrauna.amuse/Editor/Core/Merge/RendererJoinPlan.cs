using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Analysis;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal sealed class RendererJoinPlan
    {
        internal readonly IReadOnlyList<RendererJoinFacts> Members;
        internal readonly IReadOnlyList<int> Orders;

        internal RendererJoinPlan(IEnumerable<RendererJoinFacts> members)
        {
            Members = Array.AsReadOnly(members.OrderBy(f => f.Index).ToArray());
            Orders = Array.AsReadOnly(Members.SelectMany(m => m.Orders).ToArray());
        }

        internal static IReadOnlyList<RendererJoinPlan> Plan(IReadOnlyList<RendererJoinFacts> facts, MaterialPolicies policies, bool thorough)
        {
            var results = new List<RendererJoinPlan>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cohort in facts.Where(f => f.Refusal == RendererJoinRefusal.None && f.Orders.Count != 0)
                .GroupBy(f => (f.State, policies[f.Orders[0]].IsolatedGroup)))
            {
                var candidates = cohort.OrderBy(f => policies[f.Orders[0]].PreferenceRank).ThenBy(f => f.Index).ToArray();
                if (candidates.Length < 2) continue;
                Collect();
                if (thorough) { Array.Reverse(candidates); Collect(); }

                void Collect()
                {
                    var runs = new List<List<RendererJoinFacts>>();
                    foreach (var f in candidates)
                    {
                        var fit = runs.FirstOrDefault(r => r.All(m => !m.Shapes.Intersect(f.Shapes, StringComparer.Ordinal).Any()));
                        if (fit == null) runs.Add(fit = new List<RendererJoinFacts>());
                        fit.Add(f);
                    }
                    foreach (var run in runs)
                    {
                        if (run.Count < 2) continue;
                        Add(run);
                        // A large join may lose on resources or have an unrelated surface. Retain local pairs as alternatives.
                        if (run.Count > 2)
                            for (int a = 0; a < run.Count; ++a)
                            for (int b = a + 1; b < Math.Min(run.Count, a + (thorough ? 33 : 9)); ++b)
                                Add(new[] { run[a], run[b] });
                    }
                }
                void Add(IEnumerable<RendererJoinFacts> set)
                {
                    var plan = new RendererJoinPlan(set);
                    if (seen.Add(string.Join(",", plan.Orders))) results.Add(plan);
                }
            }
            return results.AsReadOnly();
        }

        internal long MeshBytes(bool remap, bool wide, out long peak, out int vertices)
        {
            checked
            {
                long count = Members.Sum(f => remap ? f.RemapVertices : f.Vertices);
                long indices = Members.Sum(f => f.Indices);
                peak = long.MaxValue;
                vertices = 0;
                if (count > int.MaxValue || indices > int.MaxValue) return long.MaxValue;
                vertices = (int)count;
                long frames = Members.Sum(f => (long)f.Frames);
                long stride = Members.Max(f => f.Stride) + (wide ? 4 : 0) + 36L * frames;
                long triangleBytes = indices * (MeshIndexLimits.Requires32BitIndices(count) ? 4 : 2);
                long skin = Members.Sum(f => f.Bones * 64L + (f.Weights == 0 ? 0 :
                    (remap && f.RemapVertices > f.Vertices ? f.RemapVertices * 255 : f.Weights) * 8L + f.RemapVertices));
                long result = count * stride + triangleBytes + skin;
                peak = result * (remap ? 3 : 2) + indices * 8L + (frames > 0 ? 72L * count : 0) + skin;
                return result;
            }
        }
    }
}
