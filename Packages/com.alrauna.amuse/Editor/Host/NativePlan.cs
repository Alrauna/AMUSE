using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// A short-lived host plan. A projected key can predict a stock group but
    /// never authorizes a write. The build captures real keys again afterwards.
    /// </summary>
    internal sealed partial class NativePlan
    {
        private sealed class Candidate
        {
            internal readonly List<int> Indices = new List<int>();
            internal string Scalar;
            internal float Value;
            internal NativeResponse Response;
            internal List<NativeResponse> Inputs;
            internal string Multiplier;
            internal string Map;
            internal bool Mask;
            internal NativePixels Pixels;
            internal List<NativeTextureBake> Bakes;
            internal Texture2D Reuse;
            internal int ReuseIndex;
            internal string Ignored, Key;
            internal int OutputId, MaterialSaving;
            internal double Error;
            internal NativeAction Action;
            internal long Cost => Reuse == null && Pixels != null ? Pixels.Bytes : 0;
        }

        private readonly IReadOnlyList<MergeUseOutcome> sources;
        private readonly Func<CommittedControllerGraphResult, MaterialPolicies> recapture;
        internal MaterialPolicies Policies { get; }
        private readonly bool consolidate;
        private bool practicalStudy;
        private readonly MergeUseOutcome[] projected;
        private readonly Dictionary<int, string> keys = new Dictionary<int, string>();
        private readonly List<Candidate> groups = new List<Candidate>();
        private readonly List<string> lines = new List<string>();
        internal IReadOnlyList<string> Lines => lines;
        internal int FirstChange { get; private set; }
        internal int ChangeCount => groups.Count;
        internal IReadOnlyList<MergeUseOutcome> Projected => projected;
        internal long AddedBytes { get; private set; }
        internal RetainedSelection Selection { get; private set; }

        private NativePlan(IReadOnlyList<MergeUseOutcome> outcomes, MaterialPolicies policies, bool consolidate,
            Func<CommittedControllerGraphResult, MaterialPolicies> capture)
        {
            sources = outcomes;
            recapture = capture;
            Policies = policies;
            this.consolidate = consolidate;
            projected = outcomes.ToArray();
        }

        private static bool Written(CapturedMergeUse use, string property) =>
            use.AnimatedPropertyNames.Contains(property) || use.PropertyBlockNames.Contains(property);

        // Only defaults change. Swapped references remain intact and must
        // still pass the stock tuple proof if a merge follows normalization.
        private static bool AdmittedStates(CapturedMergeUse use) => use != null &&
            (!use.Swapped || (use.SwapKeys.Count > 0 && use.SwapKeys.All(key =>
                use.SwapTargets.ContainsKey(key.MaterialInstanceId))));

        private static bool StaticBake(CapturedMergeUse use, string multiplier, string texture, bool mask)
        {
            bool Dynamic(string name) => Written(use, name);
            if (Dynamic(multiplier) || Dynamic(texture) || Dynamic(texture + "_ST")) return false;
            return mask ? !Dynamic("_ShadowMaskType") && !Dynamic("_UseShadow") &&
                !Dynamic("_LightingMode") && !Dynamic("_ShadingEnabled") && !Dynamic("_ShadowStrengthMaskPan") &&
                !Dynamic("_ShadowStrengthMaskUV") && !Dynamic("_ShadowStrengthMaskLOD") :
                !Dynamic("_UseBacklight") && !Dynamic("_BacklightEnabled") &&
                !Dynamic("_BacklightColorTexPan") && !Dynamic("_BacklightColorTexUV");
        }

        internal static NativePlan Analyze(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, bool exact, bool bake, SemanticLimits limits,
            NativeTextureOptions options, SelectionBudget budget,
            Func<CommittedControllerGraphResult, MaterialPolicies> capture,
            Func<IReadOnlyList<MergeUseOutcome>, IReadOnlyList<SelectionCandidate>, MaterialPolicies, RetainedSelection> choose,
            IReadOnlyList<SelectionCandidate> atlas, ISet<int> reserved, bool practicalStudy,
            NativeMapOptions maps = default, bool consolidate = false)
        {
            MergeUseCapture.RefreshAttestation();
            var nativeOnly = new Dictionary<int, string>();
            var policies = capture(graph);
            var slots = MergeUseCapture.Capture(root, graph, bindings, nativeOnly, standardPolicies: consolidate ? policies : null);
            var plan = new NativePlan(slots, policies, consolidate, capture) { practicalStudy = practicalStudy };
            foreach (var pair in nativeOnly)
            {
                var slot = slots[pair.Key];
                plan.projected[pair.Key] = new MergeUseOutcome(slot.Renderer, slot.SlotIndex, null,
                    MergeUseRefusal.UnrecognizedRendererBinding, slot.Material, pair.Value);
            }
            var eligible = new List<int>();
            var proposals = new List<Candidate>();
            var references = ReferenceCounts(slots, graph);
            HashSet<Renderer> remapped = null;
            if (reserved != null && reserved.Count != 0 && (maps.Generate || maps.Fold))
            {
                remapped = new HashSet<Renderer>();
                foreach (var index in reserved) remapped.Add(slots[index].Renderer);
            }
            // A shared identity can let a later mesh optimizer join draws.
            // Keep dynamic and order-sensitive uses on the local proof path.
            bool Across(int i)
            {
                var use = slots[i].Use;
                var policy = plan.Policies[i];
                return consolidate && policy.Quality > 0 && policy.Allows(Exclusion.Merge) &&
                    !use.Blended && use.ZWrite && !use.Swapped && !nativeOnly.ContainsKey(i) &&
                    use.AnimatedPropertyNames.Count == 0 && use.PropertyBlockSlots.Count == 0 &&
                    !slots[i].Renderer.HasPropertyBlock();
            }

            for (var i = 0; i < slots.Count; i++)
            {
                if (reserved != null && reserved.Contains(i)) continue;
                var slot = slots[i];
                if (!AdmittedStates(slot.Use) || !references.ContainsKey(slot.Material))
                {
                    var reason = slot.Material != null && !references.ContainsKey(slot.Material)
                        ? "an animation retains this material"
                        : !string.IsNullOrEmpty(slot.Detail) ? slot.Detail
                        : slot.Use == null ? "unsupported renderer or binding (" + ObjectNames.NicifyVariableName(slot.Refusal.ToString()) + ")"
                        : "unverified material swap";
                    plan.lines.Add("Kept " + Slot(slot) + ": " + reason + ".");
                    continue;
                }
                var policy = plan.Policies[i];
                if (!(exact && policy.Allows(Exclusion.Exact)) && !(bake && policy.Allows(Exclusion.Bake)) &&
                    !(limits.Enabled && policy.Quality > 0 && policy.Allows(Exclusion.Approximate)) &&
                    !maps.Allowed(policy) && !Across(i))
                {
                    plan.lines.Add("Kept " + Slot(slot) +
                        ". Check Material Protection and local quality.");
                    continue;
                }
                if (slot.Use.ShaderRowName == "Standard")
                {
                    if (Across(i)) eligible.Add(i);
                    continue;
                }
                if ((LilToonNative.Admits(slot.Material) && !LilToonMergeModel.RenderStateProperties(slot.Use.ShaderRowName)
                    .Any(property => Written(slot.Use, property))) || PoiyomiNative.Admits(slot.Material))
                    eligible.Add(i);
                else plan.lines.Add("Kept " + Slot(slot) + ": unreviewed shader, render state or fallback.");
            }

            var samples = new NativeSamples();
            var textures = new NativeTextureSearch(options);
            HashSet<int> retained = null;
            foreach (var row in eligible.GroupBy(i => (Scope: Across(i) ? -1 : slots[i].Use.RendererIndex,
                         slots[i].Use.HeaderKey, plan.Policies[i].IsolatedGroup, plan.Policies[i].Quality,
                         plan.Policies[i].Excluded, Remapped: remapped != null && remapped.Contains(slots[i].Renderer))))
            {
                var members = row.ToList();
                // A source retained by another branch cannot be credited here.
                // Remove it before grouping so it cannot veto unrelated members.
                if (members.Any(i => references[slots[i].Material] > 1))
                {
                    var local = members.GroupBy(i => slots[i].Material).ToDictionary(g => g.Key, g => g.Count());
                    members.RemoveAll(i =>
                    {
                        if (local[slots[i].Material] == references[slots[i].Material]) return false;
                        plan.lines.Add("Kept " + Slot(slots[i]) + ": another group retains this material.");
                        (retained ??= new HashSet<int>()).Add(i);
                        return true;
                    });
                }
                if (members.Count == 0) continue;
                var policy = plan.Policies[members[0]];
                bool multiple = members.Count >= 2 && members.Any(i => slots[i].Material != slots[members[0]].Material);
                bool identityOnly = slots[members[0]].Use.ShaderRowName == "Standard";
                if (!identityOnly && multiple && (exact || bake || limits.Enabled))
                    plan.Propose(members, references, exact && policy.Allows(Exclusion.Exact),
                        bake && policy.Allows(Exclusion.Bake), limits, proposals, budget, samples, textures);
                if (!identityOnly && maps.Allowed(policy))
                {
                    var optionsForRow = maps;
                    if (row.Key.Remapped)
                    {
                        plan.lines.Add("Kept static UV map inputs on " + slots[members[0]].Renderer.name +
                            ": this renderer has an atlas UV rewrite.");
                        optionsForRow = new NativeMapOptions(false, maps.AddedWork, maps.Pack, false,
                            maps.Simplify, maps.ApproximateRemoval);
                    }
                    plan.ProposeMaps(members, references, multiple, optionsForRow, limits, budget, samples, textures, proposals);
                }
                // Exact identity sharing costs no pixels and needs no native
                // transformation permission. It competes with larger bakes.
                if (multiple && row.Key.Scope == -1)
                    foreach (var equal in members.GroupBy(i => slots[i].Use.LiveValueKey))
                    {
                        var first = slots[equal.First()];
                        if (!equal.Any(i => slots[i].Renderer != first.Renderer)) continue;
                        var saving = equal.Select(i => slots[i].Material).Distinct().Count() - 1;
                        if (saving == 0) continue;
                        var candidate = new Candidate { MaterialSaving = saving };
                        candidate.Indices.AddRange(equal.OrderBy(i => plan.Policies[i].PreferenceRank));
                        proposals.Add(candidate);
                    }
            }
            plan.Select(proposals, choose, atlas);
            foreach (var index in eligible)
            {
                if (plan.keys.ContainsKey(index) || retained != null && retained.Contains(index)) continue;
                var slot = slots[index];
                plan.lines.Add("Kept " + Slot(slot) + ": no selected native improvement. Check compatible " +
                    "neighbors, active controls, quality limits and remaining Extra Memory.");
            }
            return plan;
        }

        internal static Dictionary<Material, int> ReferenceCounts(
            IReadOnlyList<MergeUseOutcome> slots, CommittedControllerGraphResult graph)
        {
            var references = new Dictionary<Material, int>();
            foreach (var slot in slots)
            {
                if (slot.Material == null) continue;
                references.TryGetValue(slot.Material, out var count);
                references[slot.Material] = count + 1;
            }

            // Never count a swap-only material as released by replacing its default.
            foreach (var clip in graph.Layers.SelectMany(layer => layer.Clips).Distinct())
            {
                if (clip == null) continue;
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    foreach (var frame in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                        if (frame.value is Material m) references.Remove(m);
            }

            return references;
        }

        private Material Source(int index) => sources[index].Material;

        // Generate alternatives against the same unchanged inputs. A group
        // failing one representation must not consume members of another.
        private void Propose(List<int> members, Dictionary<Material, int> references,
            bool exact, bool bake, SemanticLimits limits, List<Candidate> proposals, SelectionBudget budget,
            NativeSamples samples, NativeTextureSearch textures)
        {
            var lil = LilToonNative.Admits(Source(members[0]));
            var policy = Policies[members[0]];
            var tolerance = policy.Tolerance(limits.Lighting);
            var refusals = new Dictionary<(Renderer Renderer, string Input, string Reason), SortedSet<int>>();
            void Refuse(int index, string input, string reason)
            {
                var key = (sources[index].Renderer, input, reason);
                if (!refusals.TryGetValue(key, out var affected))
                    refusals.Add(key, affected = new SortedSet<int>());
                affected.Add(sources[index].SlotIndex);
            }
            var metrics = new List<NativeMetric> { NativeMetric.None };
            if (policy.Tolerance(limits.Mask) > 0 || exact && members.Any(i => Source(i).GetTexture(NativeResponse.Mask) != null))
                metrics.Add(NativeMetric.Shadow);
            if (lil && policy.Tolerance(limits.Roughness) > 0) metrics.Add(NativeMetric.Roughness);
            if (lil && (policy.Tolerance(limits.Display) > 0 || policy.Tolerance(limits.Intensity) > 0 ||
                policy.Tolerance(limits.Chroma) > 0)) metrics.Add(NativeMetric.Backlight);
            if (lil && limits.Degrees <= 180 && policy.Tolerance(limits.Degrees) > 0) metrics.Add(NativeMetric.Normal);
            var buckets = new Dictionary<(string Key, string Scalar, string Ignored), List<int>>();
            var maps = new List<(string Color, string Texture, bool Mask)>();
            if (bake && QualitySettings.activeColorSpace == ColorSpace.Linear)
                foreach (var i in members)
                    foreach (var pair in lil ? LilToonNative.Bakes(Source(i)) : PoiyomiNative.Bakes(Source(i)))
                        if (!maps.Contains(pair)) maps.Add(pair);

            // Each alternative combines exact irrelevance, lighting and
            // one reviewed response or map. All use the unchanged originals.
            for (var pass = -metrics.Count; pass < maps.Count; pass++)
            {
                var free = pass < 0 ? new HashSet<int>(members) : null;
                var route = pass < 0 ? default : maps[pass];
                var metric = pass < 0 ? metrics[-pass - 1] : NativeMetric.None;
                var responses = metric == NativeMetric.None ? null : new Dictionary<int, NativeResponse>();
                var colors = metric == NativeMetric.Backlight ? new HashSet<Color>() : null;
                buckets.Clear();
                foreach (var i in members)
                {
                    var m = Source(i);
                    var use = sources[i].Use;
                    bool Dynamic(string property) => Written(use, property);
                    var dead = new HashSet<string>(StringComparer.Ordinal);
                    if (exact)
                    {
                        foreach (var property in lil ? LilToonNative.Irrelevant(m) : PoiyomiNative.Irrelevant(m))
                        {
                            if (Dynamic(property))
                            {
                                Refuse(i, property, "dynamic writer for " + property);
                                continue;
                            }
                            if (property == "_ShadowFlatBorder" || property == "_ShadowFlatBlur")
                            {
                                if (Dynamic("_ShadowMaskType"))
                                {
                                    Refuse(i, "Shadow", "dynamic writer for _ShadowMaskType");
                                    continue;
                                }
                            }
                            else if (metric == NativeMetric.Shadow) continue;
                            else if (Dynamic(NativeResponse.Mask))
                            {
                                Refuse(i, property, "dynamic writer for " + NativeResponse.Mask);
                                continue;
                            }
                            dead.Add(property);
                        }
                    }
                    var secondaryRim = exact && practicalStudy && AtlasUseCapture.IsToonStandardFallback(m) &&
                        !Dynamic("_RimColor") &&
                        (lil ? LilToonNative.RimInactive(m, Dynamic) : PoiyomiNative.RimInactive(m, Dynamic));
                    if (secondaryRim) dead.Add("_RimColor");
                    var ignored = string.Join(", ", dead.OrderBy(x => x, StringComparer.Ordinal));
                    var scalar = tolerance > 0 ? (lil ? LilToonNative.Scalars(m) : PoiyomiNative.Scalars(m)).SingleOrDefault() : null;
                    if (scalar != null && (Dynamic(scalar) || (!lil && !PoiyomiNative.OpacityStatic(Dynamic))))
                    {
                        Refuse(i, scalar, "dynamic writer for lighting or opacity");
                        scalar = null;
                    }
                    if (scalar != null) dead.Add(scalar);
                    var skipped = new HashSet<string>(StringComparer.Ordinal);
                    if (responses != null)
                    {
                        var refusal = NativeResponse.Capture(m, lil, metric, exact, Dynamic, samples, out var response);
                        if (refusal != null)
                        {
                            Refuse(i, metric.ToString(), refusal);
                            continue;
                        }
                        responses.Add(i, response);
                        dead.Add(response.Property);
                        if (response.RemovesMask) skipped.Add(NativeResponse.Mask);
                    }
                    if (pass >= 0)
                    {
                        if (!StaticBake(use, route.Color, route.Texture, route.Mask))
                        {
                            Refuse(i, route.Texture, "dynamic writer for bake input or control");
                            continue;
                        }
                        if (!(lil ? LilToonNative.Bakes(m) : PoiyomiNative.Bakes(m)).Contains(route)) continue;
                        dead.Add(route.Color);
                        skipped.Add(route.Texture);
                    }
                    if (dead.Count == 0) continue;
                    // Every dropped name, including texture identities and
                    // numerical inputs, must be outside the fallback surface.
                    if (skipped.Overlaps(MaterialKeyWalker.FallbackPropertyNames) ||
                        dead.Any(name => MaterialKeyWalker.FallbackPropertyNames.Contains(name) &&
                            !(secondaryRim && name == "_RimColor"))) continue;
                    var key = new MaterialKeyWalker(skipped, dead, null, false, true).Walk(m);
                    if (secondaryRim) key += "|rim-alpha:" + BitConverter.SingleToInt32Bits(m.GetColor("_RimColor").a);
                    var identity = (key, scalar, ignored);
                    if (!buckets.TryGetValue(identity, out var bucket))
                        buckets.Add(identity, bucket = new List<int>());
                    bucket.Add(i);
                }

                foreach (var pair in buckets)
                {
                    var bucket = pair.Value;
                    if (bucket.Count < 2) continue;
                    // The base pass already considers any lighting or dead
                    // differences. Only a bound mask has value to remove
                    // when the additional response is identical throughout.
                    if (responses != null && !bucket.Any(i => responses[i].RemovesMask && responses[i].HasMap) &&
                        bucket.All(i => responses[i].SameInput(responses[bucket[0]])))
                    {
                        foreach (var index in bucket) Refuse(index, metric.ToString(), "already identical");
                        continue;
                    }
                    if (bucket.Any(i => Policies[i].PreferredGroup > 0))
                        bucket = bucket.OrderBy(i => Policies[i].PreferenceRank).ToList();
                    if (pass >= 0 && bucket.All(i => sources[i].Use.LiveValueKey == sources[bucket[0]].Use.LiveValueKey))
                        continue;
                    var scalar = pair.Key.Scalar;
                    if (scalar != null) bucket = bucket.OrderBy(i => Source(i).GetFloat(scalar)).ToList();
                    if (responses != null) bucket = bucket.OrderBy(i => responses[i].Value).ToList();
                    if (pass >= 0)
                    {
                        var limit = policy.Tolerance(route.Mask ? limits.Mask : limits.Display);
                        // The Poiyomi backlight row is exact only. Numerical
                        // mask changes also need the force-opaque, no-BSS gate.
                        float Limit(int i) => lil || limit == 0 || route.Mask &&
                            PoiyomiNative.Supports(Source(i), NativeMetric.Shadow, name => Written(sources[i].Use, name))
                            ? limit : 0;
                        ProposeBakes(bucket, route, pair.Key.Ignored, scalar, tolerance, Limit, references,
                            textures, proposals, budget, Refuse);
                        continue;
                    }
                    for (var start = 0; start < bucket.Count - 1; start++)
                    {
                        var first = bucket[start];
                        if (!free.Contains(first)) continue;
                        var group = new Candidate { Scalar = scalar };
                        if (responses != null) group.Inputs = new List<NativeResponse>();
                        var values = new List<float>();
                        for (var j = start; j < bucket.Count; j++)
                        {
                            var index = bucket[j];
                            if (!free.Contains(index)) continue;
                            var m = Source(index);
                            float common = 0;
                            if (scalar != null)
                            {
                                values.Add(m.GetFloat(scalar));
                                if (!NativeMath.TryCommon(values, tolerance, out common))
                                {
                                    Refuse(index, scalar, "cumulative limit exceeded");
                                    values.RemoveAt(values.Count - 1);
                                    if (responses == null) break; // sorted lighting extrema
                                    continue;
                                }
                            }
                            if (responses != null)
                            {
                                group.Inputs.Add(responses[index]);
                                if (!NativeResponse.TryCommon(group.Inputs, values, ref common, limits, policy,
                                    colors, out var result, out var error))
                                {
                                    var firstTint = group.Inputs[0].Tint;
                                    var tint = responses[index].Tint;
                                    var reason = tint.a != firstTint.a ? "alpha must remain exact" :
                                        (tint.maxColorComponent > 1) != (firstTint.maxColorComponent > 1) ?
                                        "display and HDR inputs require separate groups" : "cumulative limit exceeded";
                                    Refuse(index, metric.ToString(), reason);
                                    group.Inputs.RemoveAt(group.Inputs.Count - 1);
                                    if (scalar != null) values.RemoveAt(values.Count - 1);
                                    if (index == first) break;
                                    continue;
                                }
                                group.Response = result;
                                group.Error = error;
                            }
                            group.Indices.Add(index);
                            group.Value = common;
                        }
                        if (group.Indices.Count < 2 || group.Indices[0] != first) continue;
                        var materials = group.Indices.GroupBy(Source).ToArray();
                        if (materials.Length < 2 || materials.Any(g => references[g.Key] != g.Count())) continue;
                        if (scalar != null && values.All(x => x == group.Value)) group.Scalar = null;
                        if (responses != null && !group.Inputs.Any(input => input.RemovesMask && input.HasMap) &&
                            group.Inputs.All(input => input.SameInput(group.Inputs[0]))) continue;
                        if (responses == null && group.Scalar == null && string.IsNullOrEmpty(pair.Key.Ignored)) continue;
                        group.Ignored = pair.Key.Ignored;
                        group.MaterialSaving = materials.Length - 1;
                        if (group.Scalar != null && responses == null)
                            group.Error = values.Max(v => Math.Abs((double)v - group.Value) / tolerance);
                        proposals.Add(group);
                        if (budget.Thorough && (scalar != null || responses != null) && start + group.Indices.Count < bucket.Count)
                            continue;
                        free.ExceptWith(group.Indices);
                    }
                }
            }
            foreach (var item in refusals)
                lines.Add(item.Key.Input + " candidate on " + item.Key.Renderer.name + " slot " +
                    string.Join(", slot ", item.Value) + ": " + item.Key.Reason + ".");
        }

        private void ProposeBakes(List<int> bucket, (string Color, string Texture, bool Mask) route,
            string ignored, string scalar, float lighting, Func<int, float> limit, Dictionary<Material, int> references,
            NativeTextureSearch textures, List<Candidate> proposals, SelectionBudget budget,
            Action<int, string, string> refuse)
        {
            var results = textures.Group(bucket, Source, route, limit, budget.Extra, refuse);
            foreach (var result in results)
            {
                var before = proposals.Count;
                // The material bucket is already sorted by lighting. A new
                // midpoint must still fit every earlier texture's own charge.
                var indices = bucket.Where(result.Inputs.ContainsKey).ToArray();
                for (int start = 0; start < indices.Length - 1; start++)
                {
                    var group = new Candidate { Scalar = scalar, Multiplier = route.Color, Map = route.Texture,
                        Mask = route.Mask, Pixels = result.Pixels, Ignored = ignored, Bakes = new List<NativeTextureBake>() };
                    var values = scalar == null ? null : new List<float>();
                    double lower = double.PositiveInfinity, upper = double.NegativeInfinity;
                    for (int j = start; j < indices.Length; j++)
                    {
                        int index = indices[j];
                        var bake = result.Inputs[index];
                        if (scalar != null)
                        {
                            // Minimize max_i(|x - value_i| / lighting + charge_i).
                            // Expand each original to the two endpoints that
                            // include its already spent texture allowance.
                            float value = Source(index).GetFloat(scalar);
                            values.Add(value);
                            double margin = lighting * bake.Charge.Spent;
                            lower = Math.Min(lower, value - margin);
                            upper = Math.Max(upper, value + margin);
                            double center = (lower + upper) * 0.5;
                            float common = (float)center;
                            foreach (float authored in values)
                                if (Math.Abs(authored - center) == Math.Abs(common - center))
                                {
                                    common = authored;
                                    break;
                                }
                            double worst = 0;
                            for (int k = 0; k < values.Count; k++)
                            {
                                var charge = result.Inputs[indices[start + k]].Charge;
                                charge.Scalar(values[k], common, lighting);
                                worst = Math.Max(worst, charge.Spent);
                            }
                            if (worst > 1)
                            {
                                refuse(index, route.Texture, "cumulative limit exceeded");
                                break;
                            }
                            group.Value = common;
                            group.Error = worst;
                        }
                        else group.Error = Math.Max(group.Error, bake.Charge.Spent);
                        group.Indices.Add(index);
                        group.Bakes.Add(bake);
                        if (!bake.Reuse) continue;
                        group.ReuseIndex = index;
                        group.Reuse = (Texture2D)Source(index).GetTexture(route.Texture);
                    }
                    if (group.Indices.Count < 2) continue;
                    var materials = group.Indices.GroupBy(Source).ToArray();
                    if (materials.Length < 2 || materials.Any(g => references[g.Key] != g.Count())) continue;
                    if (group.Indices.All(i => sources[i].Use.LiveValueKey == sources[indices[start]].Use.LiveValueKey)) continue;
                    if (scalar != null && group.Indices.All(i => Source(i).GetFloat(scalar) == group.Value))
                        group.Scalar = null;
                    if (group.Cost > budget.Extra)
                        lines.Add("Kept " + route.Texture + ". Its full mip chain needs " + group.Cost +
                            " bytes beyond the retained inputs. Check Extra Memory.");
                    else
                    {
                        group.MaterialSaving = materials.Length - 1;
                        proposals.Add(group);
                    }
                    start += group.Indices.Count - 1;
                }
                if (proposals.Count == before) textures.Release(result);
            }
        }

        private void Select(List<Candidate> proposals,
            Func<IReadOnlyList<MergeUseOutcome>, IReadOnlyList<SelectionCandidate>, MaterialPolicies, RetainedSelection> choose,
            IReadOnlyList<SelectionCandidate> atlas)
        {
            var offers = new List<SelectionCandidate>();
            if (atlas != null) offers.AddRange(atlas);
            var firstNative = offers.Count;
            var outputs = new Dictionary<(int Partition, Hash128 Pixels), List<Candidate>>();
            foreach (var group in proposals)
            {
                var first = group.Indices[0];
                if (group.Action == NativeAction.Layer || group.Action == NativeAction.Backlight)
                {
                    bool layer = group.Action == NativeAction.Layer;
                    group.Key = MergeUseCapture.ProjectedKey(sources[first], layer ? "_UseMain2ndTex" : "_UseBacklight",
                        0, default, layer ? SecondLayer : null);
                }
                else group.Key = group.Cost > 0 || group.Action == NativeAction.Pack ?
                    "native:" + first.ToString(CultureInfo.InvariantCulture) :
                    MergeUseCapture.ProjectedKey(sources[group.Reuse != null ? group.ReuseIndex : first],
                        group.Scalar, group.Value, group.Response);
                var costs = Array.Empty<ResourceCost>();
                if (group.Cost > 0)
                {
                    var hash = (Policies[first].IsolatedGroup, group.Pixels.Fingerprint);
                    if (!outputs.TryGetValue(hash, out var matches)) outputs.Add(hash, matches = new List<Candidate>());
                    var prior = matches.Find(other => other.Pixels.SameOutput(group.Pixels));
                    if (prior == null)
                    {
                        group.OutputId = offers.Count;
                        matches.Add(group);
                    }
                    else
                    {
                        group.OutputId = prior.OutputId;
                        group.Pixels = prior.Pixels;
                    }
                    var kind = group.Action == NativeAction.Parameter ? ResourceKind.Parameter : ResourceKind.Native;
                    costs = new[] { new ResourceCost(kind, group.OutputId, group.Cost) };
                }
                var parameter = group.Action == NativeAction.Parameter;
                var simplified = group.Action == NativeAction.Layer || group.Action == NativeAction.Backlight ||
                    group.Action == NativeAction.Fold;
                offers.Add(new SelectionCandidate(group.Indices, costs,
                    shared: parameter ? 0 : group.MaterialSaving, workSaved: parameter ? -1 : simplified ? group.Indices.Count : 0,
                    tier: parameter ? 4 : group.Pixels != null ? 3 : group.Error > 0 ? 2 : group.Inputs != null ? 1 : 0, error: group.Error,
                    stockKeys: Enumerable.Repeat(group.Key, group.Indices.Count).ToArray(),
                    originalUvRenderers: parameter || group.Action == NativeAction.Fold
                        ? new HashSet<int>(group.Indices.Select(i => sources[i].Use.RendererIndex)) : null));
            }
            Selection = choose(projected, offers, Policies);
            FirstChange = lines.Count;
            var charged = new HashSet<int>();
            foreach (var index in Selection.Indices)
            {
                if (index < firstNative) continue;
                var group = proposals[index - firstNative];
                Accept(group, group.Cost > 0 && charged.Add(group.OutputId) ? group.Cost : 0);
            }
            if (proposals.Count != 0 && groups.Count == 0)
                lines.Add("Kept the native inputs. Another choice ranked higher under the objective and remaining Extra Memory.");
        }

        private void Accept(Candidate group, long added)
        {
            foreach (var i in group.Indices)
            {
                var old = sources[i];
                keys.Add(i, MergeUseCapture.StockKey(old.Material));
                if (projected[i].Use == null) continue;
                projected[i] = new MergeUseOutcome(old.Renderer, old.SlotIndex,
                    old.Use.WithLiveValueKey(group.Key), old.Refusal, old.Material, old.Detail);
            }
            groups.Add(group);
            AddedBytes = checked(AddedBytes + added);
            lines.Add(Describe(group, added));
        }

        internal void Apply(GameObject root, IPlatformAnimatorBindings bindings, HashSet<Object> owned,
            Func<bool> consentUnchanged)
        {
            var assignments = Prepare(root, bindings, owned, consentUnchanged);
            if (assignments == null) return;
            foreach (var pair in assignments) pair.Key.sharedMaterials = pair.Value;
        }

        // Inspection borrows the prepared assignments, never renderer write authority.
        internal Dictionary<Renderer, Material[]> Prepare(GameObject root, IPlatformAnimatorBindings bindings,
            HashSet<Object> owned, Func<bool> consentUnchanged, Renderer inspect = null, int slotIndex = -1)
        {
            if (practicalStudy) throw new InvalidOperationException("Fallback qualification cannot authorize native writes.");
            if (groups.Count == 0) return null;
            int start = 0, end = groups.Count;
            if (inspect != null)
            {
                start = groups.FindIndex(group => group.Indices.Exists(i =>
                    sources[i].Renderer == inspect && sources[i].SlotIndex == slotIndex));
                if (start < 0) throw new InvalidOperationException("The requested slot has no native change.");
                end = start + 1;
            }
            var created = new List<Object>();
            var assignments = new Dictionary<Renderer, Material[]>();
            var outputs = new Dictionary<int, Texture2D>();
            try
            {
                for (int g = start; g < end; g++)
                {
                    var group = groups[g];
                    if (sources[group.Indices[0]].Use.ShaderRowName == "Standard" &&
                        (group.Action != NativeAction.None || CreatesMaterial(group) || group.Reuse != null))
                        throw new InvalidOperationException("Standard only supports exact material reuse.");
                    var first = Source(group.Reuse != null ? group.ReuseIndex : group.Indices[0]);
                    var output = first;
                    if (CreatesMaterial(group))
                    {
                        output = new Material(first) { name = first.name + " (AMUSE)" };
                        created.Add(output);
                        output.shaderKeywords = first.shaderKeywords;
                        if (group.Scalar != null)
                        {
                            output.SetFloat(group.Scalar, group.Value);
                            if (output.GetFloat(group.Scalar) != group.Value)
                                throw new InvalidOperationException("The prepared lighting response changed.");
                        }
                        group.Response.Apply(output);
                        if (group.Action == NativeAction.Layer || group.Action == NativeAction.Backlight)
                            DisableEffect(output, group.Action);
                        if (group.Pixels != null)
                        {
                            var texture = group.Reuse;
                            if (texture == null && !outputs.TryGetValue(group.OutputId, out texture))
                            {
                                texture = group.Pixels.Create();
                                texture.name = "AMUSE " + group.Map;
                                created.Add(texture);
                                outputs.Add(group.OutputId, texture);
                            }
                            output.SetTexture(group.Map, texture);
                            if (group.Action == NativeAction.Pack)
                            {
                                output.SetTexture(PoiyomiNative.SecondMask, texture);
                                if (output.GetTexture(PoiyomiNative.SecondMask) != texture)
                                    throw new InvalidOperationException("Prepared packed bindings changed.");
                            }
                            else if (group.Action == NativeAction.Fold)
                            {
                                output.SetFloat("_UseMain3rdTex", 0);
                                output.SetTexture(ThirdLayer, null);
                                if (output.GetFloat("_UseMain3rdTex") != 0 || output.GetTexture(ThirdLayer) != null)
                                    throw new InvalidOperationException("Prepared visible layer fold changed.");
                            }
                            else if (group.Action == NativeAction.Parameter || group.Mask)
                            {
                                var value = group.Action == NativeAction.Parameter ? group.Value : 1;
                                output.SetFloat(group.Multiplier, value);
                                if (output.GetFloat(group.Multiplier) != value)
                                    throw new InvalidOperationException("Prepared native strength changed.");
                            }
                            else
                            {
                                var color = new Color(1, 1, 1, first.GetColor(group.Multiplier).a);
                                output.SetColor(group.Multiplier, color);
                                if (!output.GetColor(group.Multiplier).Equals(color))
                                    throw new InvalidOperationException("Prepared native tint changed.");
                            }
                            if (output.GetTexture(group.Map) != texture)
                                throw new InvalidOperationException("The prepared native binding changed.");
                        }
                    }
                    foreach (var i in group.Indices)
                    {
                        var slot = sources[i];
                        if (!assignments.TryGetValue(slot.Renderer, out var slots))
                            assignments.Add(slot.Renderer, slots = slot.Renderer.sharedMaterials);
                        slots[slot.SlotIndex] = output;
                    }
                }
                // Nothing has touched a renderer yet. Reobserve the committed graph
                // and shader features, including sources that preparation has read.
                MergeUseCapture.RefreshAttestation();
                var graph = CommittedControllerGraph.Enumerate(root, bindings);
                var current = recapture(graph);
                Policies.Revalidate(current);
                var fresh = MergeUseCapture.Capture(root, graph, bindings, new Dictionary<int, string>(),
                    standardPolicies: consolidate ? current : null);
                var counts = ReferenceCounts(fresh, graph);
                var samples = new NativeSamples();
                var textures = new NativeTextureValidation(NativeTextureSource.Read);
                for (int g = start; g < end; g++)
                {
                    var group = groups[g];
                    if (CreatesMaterial(group))
                    {
                        var slot = sources[group.Indices[0]];
                        var output = assignments[slot.Renderer][slot.SlotIndex];
                        var original = Source(group.Reuse != null ? group.ReuseIndex : group.Indices[0]);
                        if (!new HashSet<string>(original.shaderKeywords, StringComparer.Ordinal).SetEquals(output.shaderKeywords))
                            throw new InvalidOperationException("The native material copy changed its enabled keywords.");
                    }
                    foreach (var shared in group.Indices.GroupBy(Source))
                        if (!counts.TryGetValue(shared.Key, out var count) || count != shared.Count())
                            throw new InvalidOperationException("A native material acquired another reference.");
                    if (group.Action == NativeAction.Parameter)
                        group.Pixels.ValidateStrip(outputs[group.OutputId]);
                    else if (group.Pixels != null)
                        textures.CheckOutput(group.Reuse != null ? group.Reuse : outputs[group.OutputId], group.Pixels);
                    var input = 0;
                    foreach (var i in group.Indices)
                    {
                        var m = Source(i);
                        MergeUseCapture.RevalidateStockUse(sources[i]);
                        if (i >= fresh.Count || fresh[i].Renderer != sources[i].Renderer ||
                            fresh[i].SlotIndex != sources[i].SlotIndex || !AdmittedStates(fresh[i].Use) ||
                            !fresh[i].Use.AnimatedPropertyNames.SequenceEqual(sources[i].Use.AnimatedPropertyNames) ||
                            !fresh[i].Use.SwapKeys.SequenceEqual(sources[i].Use.SwapKeys) ||
                            MergeUseCapture.StockKey(m) != keys[i] ||
                            (sources[i].Use.ShaderRowName == "Standard"
                                ? fresh[i].Use.ShaderRowName != "Standard" || fresh[i].Use.LiveValueKey != sources[i].Use.LiveValueKey
                                : !(LilToonNative.Admits(m) || PoiyomiNative.Admits(m))))
                            throw new InvalidOperationException("Native material inputs changed during preparation.");
                        if (group.Inputs != null)
                        {
                            var captured = group.Inputs[input++];
                            if (NativeResponse.Capture(m, LilToonNative.Admits(m), group.Response.Metric,
                                    captured.HasMap, name => Written(fresh[i].Use, name), samples, out var live) != null ||
                                !captured.SameInput(live))
                                throw new InvalidOperationException("A native response or sampled mip changed during preparation.");
                        }
                        if (group.Bakes == null) continue;
                        var routes = LilToonNative.Admits(m) ? LilToonNative.Bakes(m) : PoiyomiNative.Bakes(m);
                        if (QualitySettings.activeColorSpace != ColorSpace.Linear ||
                            !StaticBake(fresh[i].Use, group.Multiplier, group.Map, group.Mask) ||
                            group.Bakes[input].Charge.Spent > 0 && !LilToonNative.Admits(m) &&
                                (!group.Mask || !PoiyomiNative.Supports(m, NativeMetric.Shadow, name => Written(fresh[i].Use, name))) ||
                            !routes.Contains((group.Multiplier, group.Map, group.Mask)))
                            throw new InvalidOperationException("The native input or its shader route changed.");
                        input++;
                    }
                    // Never coalesce slot and writer checks. Once they all
                    // pass, measure each source's distinct proofs together.
                    if (group.Action != NativeAction.None) RevalidateAction(group, fresh, samples);
                    if (group.Bakes == null) continue;
                    foreach (var uses in Enumerable.Range(0, group.Indices.Count)
                        .GroupBy(k => (Texture2D)Source(group.Indices[k]).GetTexture(group.Map)))
                    foreach (int k in uses)
                        if (!textures.Matches(uses.Key, group.Bakes[k], group.Mask))
                            throw new InvalidOperationException("The native input or its shader route changed.");
                }
                if (!consentUnchanged())
                    throw new InvalidOperationException("Native material permissions changed during preparation.");
            }
            catch
            {
                foreach (var item in created) Object.DestroyImmediate(item);
                throw;
            }
            owned.UnionWith(created);
            return assignments;
        }
    }
}
