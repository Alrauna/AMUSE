using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class RendererBatch
    {
        internal readonly int Id, Vertices;
        internal readonly RendererJoinPlan Plan;
        internal readonly IReadOnlyList<MergeUseOutcome> Slots;
        internal readonly IReadOnlyList<int[]> Groups;
        internal readonly IReadOnlyList<int> Children;
        internal readonly long Bytes, Peak;
        internal readonly bool Wide;
        internal readonly AnimatedSurface Animation;
        internal int Direct => Plan.Orders.Count - Groups.Count;
        internal Renderer Survivor => Slots[Plan.Orders[0]].Renderer;
        internal IEnumerable<Renderer> Renderers => Plan.Members.Select(m => Slots[m.Orders[0]].Renderer);

        internal RendererBatch(int id, RendererJoinPlan plan, IReadOnlyList<MergeUseOutcome> slots, List<int[]> groups,
            int[] children, bool wide, AnimatedSurface animation = null)
        {
            Id = id;
            Plan = plan;
            Slots = slots;
            Groups = groups.AsReadOnly();
            Children = Array.AsReadOnly(children);
            Animation = animation;
            Wide = wide;
            Bytes = plan.MeshBytes(children.Length > 0, wide, out Peak, out Vertices);
        }

        internal IEnumerable<MergeGroupRecord> Records(long bytes)
        {
            for (int i = 0; i < Groups.Count; ++i)
            {
                var group = Groups[i];
                if (group.Length < 2) continue;
                var members = group.Select(o => (Slots[o].Renderer, Slots[o].SlotIndex, Slots[o].Material)).ToList();
                yield return new MergeGroupRecord(Plan.Members.Count == 1 ? MergeGroupMode.WithinRenderer : MergeGroupMode.JoinedRenderers, Slots[group[0]].Use.ShaderRowName,
                    members.AsReadOnly(), bytes, 1, 0, i, bytes == 0 ? 0 : Plan.Members.Count - 1);
                bytes = 0;
            }
        }
    }

    internal static class RendererJoinOffers
    {
        internal static void Append(SurfaceObservation observation, List<AtlasGroupPlan> plans, List<CapturedAtlasUse> uses,
            List<AtlasUseOutcome> admitted, bool pagesEnabled, int size, int levels)
        {
            if (observation.JoinChildren.Count == 0 && observation.Joins.Count == 0 && observation.Animated.Count == 0) return;
            int next = Math.Max(plans.Count, observation.Parameters.Keys.DefaultIfEmpty(-1).Max() + 1);
            var slots = observation.Slots;
            var predicted = D4rkMergeRule.Predict(observation.D4rk).SelectMany(g =>
                g.RendererIndices.Select(index => (index, group: g))).ToDictionary(p => p.index, p => p.group);
            foreach (var animated in observation.Animated)
            {
                if (animated.Cohort.Members.Any(m => predicted.ContainsKey(m.DownstreamIndex))) continue;
                var batch = new RendererBatch(next++, animated.Cohort, slots, animated.Groups, animated.Children,
                    animated.Wide, animated);
                if (batch.Bytes <= observation.Projection.Budget.Extra) observation.Batches.Add(batch.Id, batch);
            }
            var children = new Dictionary<int, Dictionary<int, string>>();
            foreach (int child in observation.JoinChildren.OrderBy(g => g))
            {
                if (observation.Parameters.TryGetValue(child, out var animatedChild) && animatedChild.Animation != null) continue;
                var keys = new Dictionary<int, string>();
                if (observation.Parameters.TryGetValue(child, out var offer))
                    foreach (int order in offer.Orders) keys.Add(order, offer.Key);
                else AtlasSelection.AddPageKeys(keys, child, plans[child], uses, observation.Recipes[child].Values.First().Generated);
                children.Add(child, keys);
            }
            foreach (var join in observation.Joins)
            {
                // A predicted group can only contract to one draw. No partial child combination
                // can supply that draw: Collapse gives each distinct child its own material key.
                bool contraction = predicted.TryGetValue(join.Members[0].DownstreamIndex, out var prediction);
                if (contraction && !Complete(join, prediction)) continue;
                var options = new List<int[]> { Array.Empty<int>() };
                foreach (var pair in children)
                {
                    if (!pair.Value.Keys.All(join.Orders.Contains)) continue;
                    if (contraction)
                    {
                        if (pair.Value.Count == join.Orders.Count) options.Add(new[] { pair.Key });
                        continue;
                    }
                    int count = options.Count;
                    for (int k = 0; k < count; k++)
                    {
                        if (options[k].Any(id => children[id].Keys.Any(pair.Value.ContainsKey))) continue;
                        options.Add(options[k].Append(pair.Key).ToArray());
                        if (options.Count >= (observation.Settings._searchEffort == 1 ? 128 : 32)) break;
                    }
                }
                foreach (var option in options)
                {
                    var keys = option.SelectMany(g => children[g]).ToDictionary(p => p.Key, p => p.Value);
                    var groups = Collapse(join, slots, observation.Policies, keys);
                    if (contraction && groups.Count != 1) continue;
                    if (!groups.Any(group => group.Select(o => slots[o].Renderer).Distinct().Skip(1).Any()) &&
                        (!observation.Settings.Compiler || contraction || option.Length != 0)) continue;
                    if (option.Any(id => !groups.Any(group => children[id].Keys.All(group.Contains)))) continue;
                    bool wide = option.Any(g => observation.Parameters.TryGetValue(g, out var p) && p.Widen);
                    var batch = new RendererBatch(next++, join, slots, groups, option, wide);
                    if (batch.Bytes <= observation.Projection.Budget.Extra) observation.Batches.Add(batch.Id, batch);
                }
            }
        }

        private static List<int[]> Collapse(RendererJoinPlan join, IReadOnlyList<MergeUseOutcome> slots,
            MaterialPolicies policies, Dictionary<int, string> keys)
        {
            var uses = new List<CapturedMergeUse>();
            foreach (int order in join.Orders)
            {
                var u = slots[order].Use;
                var copy = new CapturedMergeUse(0, uses.Count, uses.Count, "joined", u.ShaderRowName, u.LiveValueKey,
                    u.HeaderKey, u.AnimatedPropertyNames, u.Swapped, u.PropertyBlockNames, u.PropertyBlockSlots,
                    u.RenderQueue, u.Blended, u.ZWrite, u.DrawsOneColorPass, -1, join.Orders.Count, order, u.MaterialInstanceId);
                uses.Add(keys.TryGetValue(order, out string key) ? copy.WithLiveValueKey(key) : copy);
            }
            var result = MergeGroupPlanner.Plan(uses, MergeD4rkSharing.None, new MergePlanSettings(long.MaxValue, true), policies);
            var byFirst = result.Groups.ToDictionary(g => g.UseIndices.Min(), g => g.UseIndices.OrderBy(i => i).ToArray());
            var included = new HashSet<int>(result.Groups.SelectMany(g => g.UseIndices));
            var groups = new List<int[]>();
            for (int i = 0; i < uses.Count; i++)
                if (byFirst.TryGetValue(i, out var group)) groups.Add(group.Select(k => join.Orders[k]).ToArray());
                else if (!included.Contains(i)) groups.Add(new[] { join.Orders[i] });
            return groups;
        }

        private static bool Complete(RendererJoinPlan plan, D4rkPredictedGroup group) =>
            plan.Members.Count == group.RendererIndices.Count &&
            plan.Members.All(m => group.RendererIndices.Contains(m.DownstreamIndex));

        internal static bool SamePrediction(D4rkCapture capture, IEnumerable<RendererBatch> selected,
            IReadOnlyList<Renderer> renderers, ISet<Renderer> widened)
        {
            if (capture.Presence == D4rkPresence.Absent) return true;
            if (capture.Presence != D4rkPresence.PendingStandard) return false;
            var before = D4rkMergeRule.Predict(capture).ToList();
            var batches = selected as IReadOnlyList<RendererBatch> ?? selected.ToArray();
            var occupied = new HashSet<int>();
            foreach (var batch in batches)
            {
                foreach (var member in batch.Plan.Members)
                    if (!occupied.Add(member.DownstreamIndex)) return false;
                var group = before.Find(g => batch.Plan.Members.Any(m => g.RendererIndices.Contains(m.DownstreamIndex)));
                if (group == null) continue;
                if (batch.Animation != null || batch.Groups.Count != 1 || !Complete(batch.Plan, group)) return false;
                before.Remove(group);
            }
            var survivors = batches.ToDictionary(b => b.Plan.Members[0].DownstreamIndex);
            var removed = new HashSet<int>(batches.SelectMany(b => b.Plan.Members.Skip(1)).Select(f => f.DownstreamIndex));
            var next = new List<D4rkRendererFacts>();
            var back = new List<int>();
            int index = -1;
            foreach (var renderer in renderers)
            {
                if (renderer is not MeshRenderer && renderer is not SkinnedMeshRenderer) continue;
                if (++index >= capture.Renderers.Count) return false;
                if (removed.Contains(index)) continue;
                var old = capture.Renderers[index];
                bool joined = survivors.TryGetValue(index, out var batch);
                if (joined && batch.Children.Count != 0 && batch.Plan.Members.Any(m => m.RemapVertices != m.Vertices)) return false;
                bool wide = widened.Contains(renderer) || joined && batch.Wide;
                if (wide && old.SharedMeshUserCount > 1) return false;
                back.Add(index);
                next.Add(old.AfterJoin(next.Count, batch?.Vertices ?? 0, batch?.Groups.Count ?? 0, wide, joined));
            }
            if (index + 1 != capture.Renderers.Count || occupied.Any(i => i < 0 || i > index)) return false;
            var simulated = new D4rkCapture(capture.Presence, capture.MergeStaticMeshesAsSkinned, capture.MMDCompatibility,
                capture.AllowMeshDataDuplication, capture.SharedMeshVertexCountExclusionThreshold, capture.MergeBarrierPaths, next);
            var after = D4rkMergeRule.Predict(simulated);
            return before.Count == after.Count && before.Select((g, i) =>
                g.RendererIndices.SequenceEqual(after[i].RendererIndices.Select(n => back[n]))).All(x => x);
        }
    }
}
