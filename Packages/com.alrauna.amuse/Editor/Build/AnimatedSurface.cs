using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    // A candidate is a complete sequence of jointly reachable tuples. The caller never selects a single frame.
    internal sealed class AnimatedSurface
    {
        internal readonly RendererJoinPlan Cohort;
        internal readonly SurfaceAnimationCapture Capture;
        internal readonly SurfaceAnimationPlan Plan;
        internal readonly SwapTupleGroup Tuples;
        internal readonly MergeUseOutcome[][] Sources;
        internal readonly ParameterCapture[][] Ingredients;
        internal readonly List<int[]> Groups;
        internal readonly int[] Children;
        internal readonly bool Wide;
        internal readonly string Summary;
        internal readonly Dictionary<int, Material> Prepared = new();

        internal bool RequiresPatch => Cohort.Members.Count > 1 || Tuples != null;
        internal IEnumerable<AnimationClip> Clips => Cohort.Members.SelectMany(m => Capture.Tracks(m.Path)).Select(t => t.Clip).Distinct();

        private AnimatedSurface(RendererJoinPlan cohort, SurfaceAnimationCapture capture, SurfaceAnimationPlan plan,
            SwapTupleGroup tuples, MergeUseOutcome[][] sources, ParameterCapture[][] inputs, bool generated, bool pages)
        {
            Cohort = cohort;
            Capture = capture;
            Plan = plan;
            Tuples = tuples;
            Sources = sources;
            Ingredients = inputs;
            Groups = new List<int[]>();
            foreach (int order in cohort.Orders)
                if (order == plan.Orders[0]) Groups.Add(plan.Orders.ToArray());
                else if (!plan.Orders.Contains(order)) Groups.Add(new[] { order });
            Children = generated || pages ? new int[sources.Length] : Array.Empty<int>();
            Wide = generated && !pages;
            Summary = " Animated inputs. " + plan.TupleCount + " reachable material tuples. The still shows the default only.";
            if (plan.Shared.Count != 0) Summary += " Shared: " + string.Join(", ", plan.Shared) + ".";
            if (plan.Independent) Summary += " Independent: " + string.Join(", ", plan.Drivers.Select(d => d.Field.Name).Distinct()) + ".";
        }

        internal static void Append(SurfaceObservation observation, Dictionary<int, ParameterOffer> offers, bool pagesEnabled,
            int size, int levels, List<AtlasGroupPlan> plans, List<CapturedAtlasUse> uses, List<AtlasUseOutcome> admitted)
        {
            foreach (var cohort in observation.AnimatedCohorts)
            {
                var refusal = TryOffer(observation, cohort, offers, pagesEnabled, size, levels, plans, uses, admitted);
                if (refusal != SurfaceAnimationRefusal.None)
                    foreach (int order in cohort.Orders) observation.AnimationRefusals.TryAdd(order, refusal);
                // Slots with a different clock remain real slots. Only move their indices, never combine their states.
                if (refusal == SurfaceAnimationRefusal.SlotClosure && cohort.Members.Count == 1)
                {
                    var tracks = observation.Animation.Tracks(cohort.Members[0].Path);
                    if (tracks.Any(t => t.Slot < 0)) continue;
                    string Clock(int order) => string.Join("|", tracks.Where(t => t.Slot == observation.Slots[order].SlotIndex)
                        .Select(t => t.Clip.GetInstanceID() + ":" + string.Join(",", t.Keys.Select(k => BitConverter.SingleToInt32Bits(k.time)))));
                    foreach (var run in cohort.Orders.GroupBy(Clock))
                    {
                        var members = run.ToArray();
                        if (run.Key.Length == 0 || members.Length < 2 || members.Length == cohort.Orders.Count ||
                            members.Last() - members.First() + 1 != members.Length) continue;
                        TryOffer(observation, cohort, offers, pagesEnabled, size, levels, plans, uses, admitted, members);
                    }
                }
            }
        }

        private static SurfaceAnimationRefusal TryOffer(SurfaceObservation o, RendererJoinPlan cohort,
            Dictionary<int, ParameterOffer> offers, bool pagesEnabled, int size, int levels, List<AtlasGroupPlan> plans,
            List<CapturedAtlasUse> uses, List<AtlasUseOutcome> admitted, int[] subgroup = null)
        {
            var settings = o.Settings;
            var orders = subgroup ?? cohort.Orders.ToArray();
            var slots = orders.Select(i => o.Slots[i]).ToArray();
            var writers = o.Animation;
            var policy = o.Policies[orders[0]];
            int quality = Math.Min(settings.NormalizationQuality, policy.Quality);
            if (orders.Length > 32 || orders.Any(i => !policy.Equals(o.Policies[i])) ||
                MergePass.SharingLimitOf(o.D4rk.Presence) != D4rkSharingLimit.None) return SurfaceAnimationRefusal.StateMismatch;
            var tracks = slots.Select(s => writers.Tracks(s.Use.RendererPath)).ToArray();
            var swaps = tracks.Select((list, i) => list.Where(t => t.Slot == slots[i].SlotIndex).ToArray()).ToArray();
            SwapTupleGroup tuples = null;
            if (swaps.Any(s => s.Length != 0))
            {
                var ordered = new List<CapturedMergeUse>();
                for (int i = 0; i < slots.Length; i++)
                {
                    if (swaps[i].Length == 0 || !swaps[i].Select(t => (t.Clip, t.Binding.type)).SequenceEqual(
                        swaps[0].Select(t => (t.Clip, t.Binding.type)))) return SurfaceAnimationRefusal.SlotClosure;
                    for (int c = 0; c < swaps[i].Length; c++)
                        if (!swaps[i][c].Keys.Select(k => BitConverter.SingleToInt32Bits(k.time)).SequenceEqual(
                            swaps[0][c].Keys.Select(k => BitConverter.SingleToInt32Bits(k.time)))) return SurfaceAnimationRefusal.SlotClosure;
                    ordered.Add(slots[i].Use.WithClipOrdinals(swaps[i].SelectMany((s, n) => s.Keys.Select(k =>
                        (n.ToString(CultureInfo.InvariantCulture), k.time, k.value.GetInstanceID())))));
                }
                tuples = SwapTupleGroups.CaptureTuples(ordered, Enumerable.Range(0, slots.Length).ToArray());
                if (tuples == null || tuples.Refusal != MergeUseRefusal.None) return SurfaceAnimationRefusal.SlotClosure;
            }
            int count = tuples?.TupleCount ?? 1;
            if (!SurfaceAnimationPlan.Fits(count, orders.Length, 0)) return SurfaceAnimationRefusal.ResourceLimit;
            var inputs = new ParameterCapture[count][];
            var sources = new MergeUseOutcome[count][];
            var outline = new bool[count][];
            bool paged = false, gate = false;
            for (int t = 0; t < count; ++t)
            {
                inputs[t] = new ParameterCapture[orders.Length];
                sources[t] = new MergeUseOutcome[orders.Length];
                outline[t] = new bool[orders.Length];
                for (int k = 0; k < slots.Length; ++k)
                {
                    var original = slots[k];
                    var evidence = t == 0 ? original.Use : SwapTupleGroups.EvidenceOf(original.Use, tuples, k, t);
                    if (evidence == null) return SurfaceAnimationRefusal.SlotClosure;
                    var m = t == 0 ? original.Material : EditorUtility.InstanceIDToObject(evidence.MaterialInstanceId) as Material;
                    if (m == null || m.shader != slots[0].Material.shader) return SurfaceAnimationRefusal.StateMismatch;
                    sources[t][k] = new MergeUseOutcome(original.Renderer, original.SlotIndex, evidence, MergeUseRefusal.None,
                        m, string.Empty, original.Outline);
                    outline[t][k] = original.Outline && m.GetFloat("_EnableOutlines") == 1;
                    if (!ParameterCapture.TryCapture(sources[t][k], policy, settings._allowSimplerFallback, out var input,
                        out _, animation: writers)) return SurfaceAnimationRefusal.UnsupportedProperty;
                    inputs[t][k] = input;
                    if (input.Features != inputs[0][0].Features || input.ProjectedHeader != inputs[0][0].ProjectedHeader ||
                        input.Projection.Protected != inputs[t][0].Projection.Protected ||
                        !input.Values.Select(v => v.Field).SequenceEqual(inputs[0][0].Values.Select(v => v.Field)))
                        return SurfaceAnimationRefusal.StateMismatch;
                    paged |= input.ProjectedKey != inputs[t][0].ProjectedKey;
                }
                gate |= outline[t].Any(b => b) && outline[t].Any(b => !b);
            }
            if (paged && (!pagesEnabled || !SurfaceOffers.Enabled(settings) || !policy.Allows(Exclusion.Atlas)))
                return SurfaceAnimationRefusal.StateMismatch;
            var floats = tracks.Select(list => list.Where(t => t.Slot < 0).ToList()).ToArray();
            var names = floats.SelectMany(list => list.Select(t => t.Property)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            var shared = new List<string>();
            var independent = new List<(int Renderer, ParameterValue Value, string Type, int Components)>();
            foreach (string name in names)
            {
                var defaults = inputs[0].Select(c => c.Values.FirstOrDefault(v => v.Field.Name == name)).ToArray();
                var field = defaults[0].Field;
                if (field.Name == null || field.Kind == ParameterKind.Gain || floats.SelectMany(l => l).Any(t => t.Property == name &&
                    (t.Suffix.Length != 0) != (field.Kind == ParameterKind.Color))) return SurfaceAnimationRefusal.UnsupportedProperty;
                for (int k = 0; k < slots.Length; k++)
                {
                    int zero = Array.FindIndex(slots, s => s.Renderer == slots[k].Renderer && s.SlotIndex == 0);
                    if (zero < 0 || !defaults[k].Raw.Equals(defaults[zero].Raw) || inputs.Any(set =>
                        !set[k].Values.Single(v => v.Field.Name == name).Raw.Equals(defaults[k].Raw)))
                        return SurfaceAnimationRefusal.DefaultMismatch;
                }
                string Signature(int index) => string.Join("|", floats[index].Where(t => t.Property == name)
                    .OrderBy(t => t.Signature, StringComparer.Ordinal).Select(t => t.Signature));
                bool common = Enumerable.Range(0, slots.Length).All(i => defaults[i].Raw.Equals(defaults[0].Raw) && Signature(i) == Signature(0));
                if (common) { shared.Add(name); continue; }
                if (MaterialKeyWalker.FallbackPropertyNames.Contains(name) ||
                    field.Kind == ParameterKind.Color && inputs[0][0].Poiyomi && name == "_ShadowColor")
                    return SurfaceAnimationRefusal.UnsupportedProperty;
                var shader = slots[0].Material.shader;
                int index = shader.FindPropertyIndex(name);
                string type = shader.GetPropertyType(index).ToString();
                if (type == "Range")
                {
                    var limits = shader.GetPropertyRangeLimits(index);
                    type = FormattableString.Invariant($"Range({limits.x:R},{limits.y:R})");
                }
                for (int k = 0; k < slots.Length; ++k)
                {
                    if (slots[k].SlotIndex != 0) continue;
                    int mask = 0;
                    foreach (var track in floats[k].Where(t => t.Property == name)) mask |= 1 << track.Channel;
                    independent.Add((slots[k].Use.RendererIndex, defaults[k], type, mask));
                }
            }
            var drivers = independent.OrderBy(p => p.Renderer).ThenBy(p => p.Value.Field.Name, StringComparer.Ordinal)
                .Select((d, i) => new SurfaceDriver(d.Value.Field, d.Renderer, i, d.Value.Raw, d.Type, d.Components)).ToArray();
            if (!SurfaceAnimationPlan.Fits(count, orders.Length, drivers.Sum(d => d.Field.Kind == ParameterKind.Color ? 4 : 1)))
                return SurfaceAnimationRefusal.ResourceLimit;
            if (drivers.Any(d => slots[0].Material.HasProperty(d.Name))) return SurfaceAnimationRefusal.BindingCollision;
            var plan = new SurfaceAnimationPlan(drivers, shared, slots.Select(s => s.Use.RendererIndex).ToArray(), orders, count, gate);
            var rows = inputs.SelectMany(tuple => tuple.Select(c => c.Values.Where(v => !plan.Driven(v.Field.Name)).ToArray())).ToArray();
            ParameterLayout table = null;
            if (!rows.All(r => r.SequenceEqual(rows[0])))
            {
                if (!SurfaceOffers.AllowsMapping(settings, policy, paged, out _) ||
                    !ParameterPacking.TryPack(rows, quality, !settings.Compiler && policy.Allows(Exclusion.Approximate), out table, out _, settings.Compiler))
                    return SurfaceAnimationRefusal.ResourceLimit;
            }
            bool generated = table != null || plan.Independent || gate;
            if (generated && !SurfaceOffers.Generated(settings) || !generated && !paged && cohort.Members.Count == 1 ||
                !generated && !paged && tuples != null) return SurfaceAnimationRefusal.StateMismatch;
            if (!paged && generated && slots.Any(s => !AtlasMeshBuilder.HasSpareRow(UnityRendererGeometryExtractor.SharedMeshOf(s.Renderer))))
                return SurfaceAnimationRefusal.ResourceLimit;
            if (tuples == null && cohort.Members.Count > 1 && !generated && !paged &&
                slots.Any(s => s.Use.LiveValueKey != slots[0].Use.LiveValueKey)) return SurfaceAnimationRefusal.StateMismatch;
            var candidate = new AnimatedSurface(cohort, writers, plan, tuples, sources, inputs, generated, paged);
            int start = uses.Count;
            var pages = new List<AtlasGroupPlan>();
            var recipes = new List<Dictionary<int, SurfaceRecipe>>();
            var bounds = Array.Empty<Vector4>();
            int[] regions = Array.Empty<int>();
            if (paged)
            {
                if (orders.Length > 8) return SurfaceAnimationRefusal.ResourceLimit;
                for (int t = 0; t < count; ++t)
                {
                    var requests = orders.Select((order, k) => (order, k)).ToDictionary(p => p.order, p =>
                        new SurfaceImageProjection(inputs[t][p.k].Projection, SurfaceChanges.None, sources[t][p.k].Material, p.order, animation: plan));
                    var observed = AtlasUseCapture.CaptureImages(o.Root, o.Graph, o.Bindings, levels, requests,snapshot:o.Snapshot);
                    var indices = new List<int>();
                    var map = new Dictionary<int, SurfaceRecipe>();
                    for (int k = 0; k < orders.Length; ++k)
                    {
                        int order = orders[k];
                        var a = observed[order];
                        if (a.Use == null || !SurfaceInputs.Capture(a, SurfaceChanges.None, 0, false, out var recipe, outline: slots[k].Outline) ||
                            !AtlasGroupKey.FromUse(a.Use).Equals(AtlasGroupKey.FromUse(observed[orders[0]].Use)) ||
                            a.Cohort != observed[orders[0]].Cohort) return Rollback();
                        if (t > 0 && !SameGrid(uses[start + k], a.Use)) return Rollback();
                        int id = o.Variant(a.Use, recipe, k);
                        var use = a.Use.Prepare(id, false);
                        map.Add(order, recipe.WithVariant(id));
                        indices.Add(uses.Count);
                        uses.Add(use);
                        admitted.Add(new AtlasUseOutcome(a.Renderer, a.SlotIndex, use, a.Refusal, a.Material, a.MemberTexture, a.Detail, a.Cohort, a.TargetOverride));
                    }
                    var page = AtlasPlacementPlanner.SurfaceLayout(UnityTextureFormats.Instance, AtlasGroupKey.FromUse(uses[indices[0]]),
                        uses, indices, o.Policies, size, levels);
                    if (page.Pages.Count != 1 || page.RefusedUses.Count != 0 || !SurfacePage.StrictInterior(page.Pages[0], uses)) return Rollback();
                    var entry = page.Pages[0];
                    var regionsNow = entry.Placements.OrderBy(p => p.UseIndices.Min()).ToArray();
                    var now = regionsNow.Select(p => SurfacePage.Bounds(p, entry)).ToArray();
                    if (t > 0 && !now.SequenceEqual(bounds) || regionsNow.Length != orders.Length) return Rollback();
                    bounds = now;
                    regions = regionsNow.Select(p => Array.IndexOf(orders, uses[p.UseIndices[0]].CaptureOrder)).ToArray();
                    pages.Add(page);
                    recipes.Add(map);
                }
            }
            var address = paged ? ParameterAddress.AtlasRegion : ParameterAddress.Uv0Z;
            var layout = table?.WithAddress(address, Enumerable.Range(0, rows.Length).ToArray(),
                regions.Select(k => table.Rows[k]).ToArray(), inputs[0][0].Features,
                table.Lanes.Select(l => l.Field.Name).Distinct().Where(MaterialKeyWalker.FallbackPropertyNames.Contains));
            for (int tuple = 0; tuple < candidate.Children.Length; tuple++)
            {
                int t = tuple;
                var program = generated ? new SurfaceProgramLayout(layout, address, quality, inputs[t][0].Features, orders, null,
                    regions, new Vector4[orders.Length], gate || outline[t].Any(b => b) ? outline[t] : null, plan, t) : null;
                void Add(int id)
                {
                    candidate.Children[t] = id;
                    o.JoinChildren.Add(id);
                    o.BatchOnly.Add(id);
                    offers.Add(id, new ParameterOffer(id, paged ? id : -1, orders, inputs[t], layout, bounds, SurfaceChanges.None,
                        orders.Length - 1, 0, 0, 0, o.Slots, program, null, candidate, t));
                }
                if (!paged) o.Standalone.Add(Add);
                else
                {
                    Add(plans.Count);
                    o.Recipes.Add(plans.Count, recipes[t]);
                    o.Conditional.Add(plans.Count, 0);
                    plans.Add(pages[t]);
                }
            }
            o.Animated.Add(candidate);
            return SurfaceAnimationRefusal.None;

            SurfaceAnimationRefusal Rollback()
            {
                uses.RemoveRange(start, uses.Count - start);
                admitted.RemoveRange(start, admitted.Count - start);
                return SurfaceAnimationRefusal.StateMismatch;
            }
        }

        private static bool SameGrid(CapturedAtlasUse a, CapturedAtlasUse b) => a.SourceWidth == b.SourceWidth &&
            a.SourceHeight == b.SourceHeight && a.SourceFormat == b.SourceFormat && a.Sampler.Equals(b.Sampler) && a.RouteSignature == b.RouteSignature;
    }
}
