using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class ParameterOffer
    {
        internal readonly int Group, PageIndex, Direct, Conditional;
        internal readonly int RepresentativeSlot;
        internal readonly string RepresentativeRenderer;
        internal readonly long RowBytes, Retained;
        internal readonly IReadOnlyList<int> Orders;
        internal readonly IReadOnlyList<ParameterCapture> Captures;
        internal readonly ParameterLayout Layout;
        internal readonly SurfaceProgramLayout Program;
        internal readonly SurfaceImages Images;
        internal bool HasTable => Layout != null;
        internal readonly AnimatedSurface Animation;
        internal readonly int Tuple;
        internal bool SwapOnly => Tuple > 0;
        internal readonly IReadOnlyList<Vector4> Rects;
        internal readonly SurfaceChanges Changes;
        internal readonly NativePixels Pixels;
        internal string Key => Program == null ? "atlas:" + Group + ":0" : "surface:parameters:" + Group;
        internal bool Widen => Program?.Address == ParameterAddress.Uv0Z;
        internal int Template => Program?.MixedOutline == true ? Orders[Program.FirstOutlined] :
            Captures[0].Poiyomi && Captures[0].Gains != ParameterGain.None
            ? Orders[EnabledIndex(ParameterGain.Backlight)] : Orders[0];

        internal ParameterOffer(int group, int page, int[] orders, ParameterCapture[] captures, ParameterLayout layout,
            Vector4[] rects, SurfaceChanges changes, int direct, int conditional, long rowBytes, long retained,
            IReadOnlyList<MergeUseOutcome> slots, SurfaceProgramLayout program, SurfaceImages images,
            AnimatedSurface animation = null, int tuple = 0)
        {
            Group = group;
            Animation = animation;
            Tuple = tuple;
            PageIndex = page;
            var representative = slots[orders[0]];
            RepresentativeSlot = representative.SlotIndex;
            RepresentativeRenderer = orders.Any(i => slots[i].Renderer != representative.Renderer)
                ? " on " + representative.Renderer.name : string.Empty;
            Orders = Array.AsReadOnly(orders);
            Captures = Array.AsReadOnly(captures);
            Layout = layout;
            Rects = Array.AsReadOnly(rects);
            Changes = changes;
            Direct = direct;
            Conditional = conditional;
            RowBytes = rowBytes;
            Retained = retained;
            Images = images;
            Program = program;
            Pixels = layout == null ? null : NativePixels.FromParameters(layout);
        }

        internal int EnabledIndex(ParameterGain feature)
        {
            for (int i = 0; i < Captures.Count; i++)
                foreach (var v in Captures[i].Values)
                    if (v.Field.Kind == ParameterKind.Gain && v.Field.Feature == feature && v.Value.x == 1) return i;
            throw new InvalidOperationException("No enabled source for a mapped feature.");
        }
    }

    internal sealed class ParameterSelection
    {
        internal static readonly ParameterSelection Empty = new ParameterSelection();
        internal readonly IReadOnlyDictionary<int, ParameterOffer> Offers;
        internal readonly IReadOnlyList<int> Selected;
        internal readonly IReadOnlyDictionary<int, string> Keys;
        internal readonly IReadOnlyList<MergeUseOutcome> Slots;
        internal readonly IReadOnlyDictionary<int, ParameterRefusal> Refusals;
        internal readonly IReadOnlyDictionary<int, string> Details;
        internal readonly IReadOnlyDictionary<int, int> Resources;
        internal readonly long Bytes;
        internal readonly IReadOnlyDictionary<int, RendererBatch> Batches;
        internal readonly IReadOnlyList<RendererBatch> SelectedBatches;
        internal readonly HashSet<int> ReservedOrders;
        internal readonly HashSet<int> BatchOrders;
        internal readonly IReadOnlyDictionary<int, SurfaceAnimationRefusal> AnimationRefusals;
        internal IEnumerable<ParameterOffer> Winners => Selected.Select(g => Offers[g]);

        internal ParameterSelection(IReadOnlyDictionary<int, ParameterOffer> offers = null,
            IReadOnlyList<MergeUseOutcome> slots = null, IEnumerable<int> selected = null,
            Dictionary<int, string> keys = null, IReadOnlyDictionary<int, ParameterRefusal> refusals = null,
            Dictionary<int, int> resources = null, long bytes = 0, Dictionary<int, string> details = null,
            IReadOnlyDictionary<int, RendererBatch> batches = null, IEnumerable<int> selectedBatches = null,
            IReadOnlyDictionary<int, SurfaceAnimationRefusal> animationRefusals = null)
        {
            Offers = offers ?? new ReadOnlyDictionary<int, ParameterOffer>(new Dictionary<int, ParameterOffer>());
            Slots = slots ?? Array.Empty<MergeUseOutcome>();
            Selected = Array.AsReadOnly(selected?.ToArray() ?? Array.Empty<int>());
            Keys = new ReadOnlyDictionary<int, string>(keys ?? new Dictionary<int, string>());
            Details = new ReadOnlyDictionary<int, string>(details ?? new Dictionary<int, string>());
            Refusals = refusals ?? new ReadOnlyDictionary<int, ParameterRefusal>(new Dictionary<int, ParameterRefusal>());
            Resources = new ReadOnlyDictionary<int, int>(resources ?? new Dictionary<int, int>());
            Bytes = bytes;
            Batches = batches ?? new Dictionary<int, RendererBatch>();
            SelectedBatches = Array.AsReadOnly(selectedBatches?.Select(id => Batches[id]).ToArray() ?? Array.Empty<RendererBatch>());
            BatchOrders = new HashSet<int>(SelectedBatches.SelectMany(b => b.Plan.Orders));
            ReservedOrders = new HashSet<int>(BatchOrders);
            ReservedOrders.UnionWith(Keys.Keys);
            AnimationRefusals = animationRefusals ?? new Dictionary<int, SurfaceAnimationRefusal>();
        }
    }

    internal static class ParameterOffers
    {
        internal static string Summary(ParameterOffer offer, bool verified)
        {
            var layout = offer.Layout;
            string detail = string.Empty;
            if (offer.Images != null)
            {
                detail = "Consolidated texture inputs: " + string.Join(", ", offer.Images.Bindings.Select(b => b.Property).Distinct()) +
                    ". Up to " + offer.Images.ExtraReads + " extra image reads per affected pass.";
                if (offer.Images.Simplified.Count > 0) detail += " When shaders are blocked, omit " +
                    string.Join(", ", offer.Images.Simplified) + ".";
            }
            if (offer.Program?.MixedOutline == true) detail += " Mixed Poiyomi outlines. Merging outline passes can change which edge shows where parts overlap.";
            else if (offer.Program?.Outlined == true) detail += " All parts keep Poiyomi outlines.";
            if (offer.Animation != null) detail += offer.Animation.Summary;
            if (layout == null) return detail + (verified ? string.Empty : " Pending build verification.");
            var properties = layout.Lanes.Select(l => l.Field.Name).Distinct().ToArray();
            string encoding = layout.Encoding == ParameterEncoding.Unorm8 ? "UNorm8" : layout.Encoding.ToString();
            string address = offer.Widen ? "UV0.z adds up to " + offer.RowBytes + " bytes" : "Atlas regions";
            string summary = "Mapped shader settings: " + string.Join(", ", properties) + ". " +
                layout.Height + " rows. " + layout.Width + " x " + layout.Height + " " + encoding + ", " +
                layout.Payload.Count + " bytes. " + address + ". Up to " + layout.Width +
                " extra settings reads per fragment in each affected pass. Worst input error: " + Number(layout.Error) +
                ". Worst color error: " + Number(layout.ColorError) + ".";
            var gains = layout.Lanes.Where(l => l.Field.Kind == ParameterKind.Gain).Select(l => l.Field.Name).ToArray();
            if (gains.Length != 0) summary += " On and off: " + string.Join(", ", gains) + ".";
            if (layout.Fallback.Count != 0)
                summary += " Simpler fallback: slot " + offer.RepresentativeSlot + offer.RepresentativeRenderer +
                    " supplies " + string.Join(", ", layout.Fallback) + " when shaders are blocked.";
            if (detail.Length != 0) summary += " " + detail;
            return verified ? summary : summary + " Pending build verification.";
            string Number(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);
        }

        internal static IEnumerable<string> Lines(ParameterSelection selection, bool verified, ISet<int> missingProgram = null)
        {
            foreach (var offer in selection.Winners)
            {
                if (offer.SwapOnly) continue;
                bool separate = !selection.BatchOrders.Contains(offer.Orders[0]) &&
                    offer.Orders.Any(i => selection.Slots[i].Renderer != selection.Slots[offer.Orders[0]].Renderer);
                yield return Summary(offer, verified) + (separate
                    ? " One material is shared across separate renderers. Sharing alone saves no slots." : string.Empty);
            }
            foreach (var batch in selection.SelectedBatches)
                if (batch.Animation != null && batch.Children.Count == 0) yield return batch.Animation.Summary.Trim();
            foreach (var pair in selection.AnimationRefusals.OrderBy(p => p.Key))
            {
                if (selection.ReservedOrders.Contains(pair.Key)) continue;
                var slot = selection.Slots[pair.Key];
                string reason = pair.Value switch
                {
                    SurfaceAnimationRefusal.DefaultMismatch => "The saved value differs from the running slot-zero default.",
                    SurfaceAnimationRefusal.SlotClosure => "The material swaps do not change together.",
                    SurfaceAnimationRefusal.ResourceLimit => "The complete set exceeds a memory, row or control limit.",
                    SurfaceAnimationRefusal.MaskedLayer => "An animation layer uses an avatar mask.",
                    SurfaceAnimationRefusal.SourceClip => "The clip is not owned by this build.",
                    SurfaceAnimationRefusal.StateMismatch => "The parts do not share a compatible material and mesh layout.",
                    SurfaceAnimationRefusal.UnsupportedProperty => "A driven input has no verified shader or fallback route.",
                    SurfaceAnimationRefusal.UnknownWriter => "An animation writer is not supported.",
                    SurfaceAnimationRefusal.SpecialMotion => "The motion is special or shared with a nested animator.",
                    SurfaceAnimationRefusal.BindingCollision => "Two animation controls would use the same binding.",
                    _ => throw new ArgumentOutOfRangeException(nameof(pair))
                };
                yield return "Kept animation on " + slot.Renderer.name + " slot " + slot.SlotIndex + ". " + reason;
            }
            foreach (var pair in selection.Refusals.OrderBy(p => p.Key))
            {
                var slot = selection.Slots[pair.Key];
                string reason = (missingProgram?.Contains(pair.Key) == true ? ParameterRefusal.Program : pair.Value) switch
                {
                    ParameterRefusal.UnsupportedInput => "A static setting is unsupported or outside its range.",
                    ParameterRefusal.IncompatibleFeature => "The enabled shader features do not match.",
                    ParameterRefusal.Fallback => "Different settings affect the blocked shader view. Check Allow Simpler Fallback.",
                    ParameterRefusal.Address => "No safe atlas region or spare UV0.z can select the settings.",
                    ParameterRefusal.Precision => "Neither settings format preserves the required precision.",
                    ParameterRefusal.ReadLimit => "The settings exceed the extra texture read limit.",
                    ParameterRefusal.ParameterBudget => "Check Parameter Maps and Extra Memory.",
                    ParameterRefusal.Storage => "The build could not verify settings texture storage.",
                    ParameterRefusal.Program => "The build could not generate the required shader.",
                    _ => throw new ArgumentOutOfRangeException(nameof(pair))
                };
                if (selection.Details.TryGetValue(pair.Key, out var detail)) reason += " " + detail;
                yield return "Kept shader settings for " + slot.Renderer.name + " slot " + slot.SlotIndex + ". " + reason;
            }
        }

        internal static ParameterOffer IndependentPair(int[] orders, ParameterCapture[] captures, SurfaceImages images,
            IReadOnlyList<MergeUseOutcome> slots, bool shared)
        {
            var first = captures[0];
            ParameterLayout layout = null;
            if (!first.Values.SequenceEqual(captures[1].Values))
            {
                if (!ParameterPacking.TryPack(new[] { first.Values,captures[1].Values },1,false,out var packed,out _,true) ||
                    packed.Error != 0 || packed.Lanes.Any(l => MaterialKeyWalker.FallbackPropertyNames.Contains(l.Field.Name))) return null;
                layout = packed.WithAddress(ParameterAddress.Uv0Z,orders,Array.Empty<int>(),first.Features);
            }
            var identity = new Vector4(1,1,0,0);
            var program = new SurfaceProgramLayout(layout,ParameterAddress.Uv0Z,1,first.Features,orders,images,
                Array.Empty<int>(),new[] { identity,identity });
            return new ParameterOffer(-1,-1,orders,captures,layout,Array.Empty<Vector4>(),SurfaceChanges.None,
                shared ? 0 : 1,shared ? 1 : 0,0,layout?.Payload.Count ?? 0,slots,program,images);
        }

        internal static bool SamePrediction(D4rkCapture capture, IReadOnlyList<Renderer> renderers, ISet<Renderer> widened)
        {
            if (capture.Presence == D4rkPresence.Absent || widened.Count == 0) return true;
            if (capture.Presence != D4rkPresence.PendingStandard) return false;
            int index = 0;
            var changed = new HashSet<int>();
            foreach (var r in renderers)
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (widened.Contains(r))
                {
                    if (capture.Renderers[index].SharedMeshUserCount > 1) return false;
                    changed.Add(index);
                }
                index++;
            }
            if (changed.Count != widened.Count || index != capture.Renderers.Count) return false;
            var before = D4rkMergeRule.Predict(capture);
            var after = D4rkMergeRule.Predict(capture.WithPrivateUv0Z(changed));
            return before.Count == after.Count && before.Select((g, i) =>
                g.RendererIndices.SequenceEqual(after[i].RendererIndices)).All(same => same);
        }

        internal static IReadOnlyDictionary<int, ParameterOffer> Append(SurfaceObservation observation, bool pagesEnabled,
            int size, int levels, List<AtlasGroupPlan> plans, List<CapturedAtlasUse> uses, List<AtlasUseOutcome> admitted,
            out IReadOnlyDictionary<int, ParameterRefusal> refusals)
        {
            var failed = new Dictionary<int, ParameterRefusal>();
            refusals = new ReadOnlyDictionary<int, ParameterRefusal>(failed);
            var offers = new Dictionary<int, ParameterOffer>();
            var result = new ReadOnlyDictionary<int, ParameterOffer>(offers);
            var settings = observation.Settings;
            if (observation.AnimatedCohorts.Count != 0)
                AnimatedSurface.Append(observation, offers, pagesEnabled, size, levels, plans, uses, admitted);
            bool mapping = SurfaceOffers.MappingEnabled(settings);
            bool imagesEnabled = pagesEnabled && SurfaceOffers.ImagesEnabled(settings);
            bool outlines = SurfaceOffers.OutlinesEnabled(settings) && SurfaceOffers.Generated(settings);
            if (!mapping && !imagesEnabled && !outlines || observation.Graph == null || observation.Bindings == null ||
                observation.Slots.Count < 2 || MergePass.SharingLimitOf(observation.D4rk.Presence) != D4rkSharingLimit.None)
                return result;
            var slots = observation.Slots;
            var policies = observation.Policies;
            var unsafeMesh = new HashSet<Renderer>();
            var cannotWiden = new HashSet<Renderer>();
            var inspected = new HashSet<Renderer>();
            var cache = observation.Captures;
            var eligible = new List<int>();
            int light = 0, shade = 0, masks = 0, lights = 0;
            for (int i = 0; i < slots.Count; i++)
            {
                var slot = slots[i];
                var r = slot.Renderer;
                if (inspected.Add(r))
                {
                    if (r is MeshRenderer mr && mr.additionalVertexStreams != null || r.GetComponent<Cloth>() != null)
                        unsafeMesh.Add(r);
                }
                if (!MergeUseCapture.StaticSurface(slot)) { cannotWiden.Add(r); continue; }
                var m = slot.Material;
                if (RendererJoinCapture.ReadsVertexId(m)) unsafeMesh.Add(r);
                if (!(outlines && slot.Outline) && !SurfaceOffers.AllowsMapping(settings, policies[i], false, out _) &&
                    !(imagesEnabled && SurfaceOffers.Allows(settings, policies[i], SurfaceChanges.None, out _))) continue;
                eligible.Add(i);
                light |= m.GetFloat(m.HasProperty("_UseBacklight") ? "_UseBacklight" : "_BacklightEnabled") == 1 ? 1 : 2;
                if (m.HasProperty("_UseRimShade")) shade |= m.GetFloat("_UseRimShade") == 1 ? 1 : 2;
                if (m.GetTexture(SurfaceRecipe.Shadow) != null) masks++;
                if (m.GetTexture(SurfaceRecipe.Backlight) != null) lights++;
            }
            eligible.RemoveAll(i => unsafeMesh.Contains(slots[i].Renderer));
            if (eligible.Count < 2) return result;
            foreach (var r in eligible.Select(i => slots[i].Renderer).Distinct())
                if (!AtlasMeshBuilder.HasSpareRow(UnityRendererGeometryExtractor.SharedMeshOf(r))) cannotWiden.Add(r);

            var seen = new Dictionary<string, bool>();
            for (int union = 0; union < 4; union++)
            {
                var gains = (ParameterGain)union;
                if (!mapping && union != 0) continue;
                if ((union & 1) != 0 && light != 3 || (union & 2) != 0 && shade != 3) continue;
                var captures = new Dictionary<int, ParameterCapture>();
                foreach (int i in eligible)
                {
                    var policy = policies[i];
                    var key = (slots[i].Material, policy.Excluded, gains);
                    if (!cache.TryGetValue(key, out var c))
                    {
                        if (!ParameterCapture.TryCapture(slots[i], policy, settings._allowSimplerFallback, out c, out var reason, gains,
                        mapping && policy.Allows(Exclusion.Bake)) &&
                            gains == ParameterGain.None && eligible.Any(j => slots[j].Renderer == slots[i].Renderer &&
                                slots[j].Material != slots[i].Material && slots[j].Material.shader == slots[i].Material.shader))
                            Refuse(new[] { i }, reason);
                        cache.Add(key, c);
                    }
                    if (c != null) captures.Add(i, c);
                }
                if (captures.Count < 2) continue;
                if (mapping || outlines) Propose(captures, null, SurfaceChanges.None);
                if (!pagesEnabled) continue;
                for (int bits = 0; bits < 8; bits++)
                {
                    var changes = (SurfaceChanges)bits;
                    bool tint = (changes & SurfaceChanges.Tint) != 0;
                    if (tint && (!settings.BakeNativeTextures || settings._baseFallbackRgbSteps <= 0) ||
                        (bits & 2) != 0 && masks < 2 || (bits & 4) != 0 && (lights < 2 || (union & 1) != 0)) continue;
                    var projections = captures.ToDictionary(k => k.Key, k => k.Value.ForPage(tint));
                    if (imagesEnabled && ((bits & 6) == 0 || SurfaceOffers.Generated(settings)))
                    {
                        var requests = projections.ToDictionary(p => p.Key, p => new SurfaceImageProjection(
                            p.Value, changes, slots[p.Key].Material, p.Key));
                        Propose(captures, AtlasUseCapture.CaptureImages(observation.Root, observation.Graph,
                            observation.Bindings, levels, requests, independentVisibility: true,snapshot:observation.Snapshot), changes, true);
                    }
                    if (!mapping && !outlines) continue;
                    var atlas = AtlasUseCapture.CaptureSurfaces(observation.Root, observation.Graph, observation.Bindings,
                        levels, changes, projections, independentVisibility: true,snapshot:observation.Snapshot);
                    Propose(captures, atlas, changes);
                }
            }
            return result;

            void Refuse(IEnumerable<int> orders, ParameterRefusal reason)
            {
                if (reason == ParameterRefusal.None) throw new ArgumentOutOfRangeException(nameof(reason));
                foreach (int order in orders) if (!failed.ContainsKey(order)) failed.Add(order, reason);
            }

            void Propose(Dictionary<int, ParameterCapture> captures, IReadOnlyList<AtlasUseOutcome> atlas, SurfaceChanges changes, bool explore = false)
            {
                bool tint = (changes & SurfaceChanges.Tint) != 0;
                bool routed = (changes & SurfaceRecipe.Routes) != 0;
                var recipes = new Dictionary<int, SurfaceRecipe>();
                var buckets = new Dictionary<(string, string, string, AtlasGroupKey, int, int, Exclusion, int), List<int>>();
                foreach (var pair in captures)
                {
                    int i = pair.Key;
                    var capture = pair.Value;
                    var policy = policies[i];
                    int quality = Math.Min(policy.Quality, settings.NormalizationQuality);
                    if (!(outlines && slots[i].Outline) && !explore && !SurfaceOffers.AllowsMapping(settings, policy, atlas != null, out _)) continue;
                    string identity = capture.ComparisonKey;
                    AtlasGroupKey page = null;
                    if (atlas != null)
                    {
                        var a = atlas[i];
                        if (a.Use == null || !MergeUseCapture.SurfaceAdmitted(slots[i], a) ||
                            !SurfaceOffers.Allows(settings, policy, changes, out var limit) ||
                            !SurfaceInputs.Capture(a, changes, limit, settings._allowRecompression, out var recipe, outline: slots[i].Outline)) continue;
                        recipes.Add(i, recipe);
                        page = explore ? new AtlasGroupKey(a.Use.ShaderRowName, "surface", a.Use.SourceFormat,
                            a.Use.Sampler, a.Use.MaterialKey, a.Use.AnimatedPropertyNames, string.Join(";", a.Use.PageAliasProperties))
                            : AtlasGroupKey.FromUse(a.Use);
                        identity = a.Cohort;
                    }
                    var key = (identity, capture.ProjectedHeader, capture.Features, page, policy.IsolatedGroup, quality, policy.Excluded, slots[i].Renderer.forceRenderingOff ? slots[i].Renderer.GetInstanceID() : 0);
                    if (!buckets.TryGetValue(key, out var list)) buckets.Add(key, list = new List<int>());
                    list.Add(i);
                }
                var trials = new Dictionary<string, bool>();
                foreach (var bucket in buckets.Values)
                {
                    if (bucket.Count < 2) continue;
                    foreach (var local in bucket.GroupBy(i => slots[i].Renderer)) Partition(local.ToList());
                    foreach (var join in observation.Joins)
                    {
                        var members = bucket.FindAll(i => join.Orders.Contains(i));
                        if (members.Select(i => slots[i].Renderer).Distinct().Skip(1).Any()) Partition(members);
                    }
                    foreach (var group in observation.Sharing.Groups)
                    {
                        var shared = bucket.FindAll(i => group.RendererIndices.Contains(slots[i].Use.RendererIndex));
                        if (shared.Select(i => slots[i].Renderer).Distinct().Skip(1).Any()) Partition(shared);
                    }
                    if (bucket.Any(i => slots[i].Renderer != slots[bucket[0]].Renderer))
                    {
                        Partition(bucket);
                        var covered = observation.Covered(bucket);
                        if (covered.Count > 1) Partition(bucket.FindAll(i => covered.Contains(slots[i].Material)));
                    }
                }

                // Coarse keys identify *why* a group failed. Only groups with identical
                // protected fallback inputs may proceed to layout and scoring.
                void Partition(List<int> members)
                {
                    if (members.Count < 2) return;
                    var partitions = members.GroupBy(i => captures[i].ForPage(tint).Protected).ToList();
                    if (partitions.Count > 1) Refuse(members, ParameterRefusal.Fallback);
                    foreach (var part in partitions) Split(part.ToList());
                }

                void Split(List<int> orders)
                {
                    if (orders.Count < 2 || Try(orders, true)) return;
                    var ranked = orders.OrderBy(i => policies[i].PreferenceRank).ThenBy(i => i).ToList();
                    FirstFit();
                    if (settings._searchEffort == 1) { ranked.Reverse(); FirstFit(); }
                    void FirstFit()
                    {
                        var parts = new List<List<int>>();
                        foreach (int i in ranked)
                        {
                            bool added = false;
                            foreach (var part in parts)
                            {
                                part.Add(i);
                                if (Try(part, false)) { added = true; break; }
                                part.RemoveAt(part.Count - 1);
                            }
                            if (!added) parts.Add(new List<int> { i });
                        }
                        foreach (var part in parts) if (part.Count >= 2 && part.Count < orders.Count) Try(part, true);
                    }
                }

                bool Try(List<int> members, bool publish)
                {
                    var orders = members.OrderBy(i => i).ToArray();
                    if (!publish) return Fit(orders, false);
                    string key = string.Join(",", orders);
                    if (!trials.TryGetValue(key, out bool fits)) trials.Add(key, fits = Fit(orders, true));
                    return fits;
                }

                bool Fit(int[] orders, bool publish)
                {
                    int first = orders[0];
                    var source = orders.Select(i => captures[i]).ToArray();
                    var policy = policies[first];
                    bool widen = !orders.Any(i => cannotWiden.Contains(slots[i].Renderer)) &&
                        SamePrediction(observation.D4rk, observation.Projection.Renderers,
                            new HashSet<Renderer>(orders.Select(i => slots[i].Renderer)));
                    if (orders.All(i => slots[i].Material == slots[first].Material)) return true;
                    if (tint && orders.All(i => recipes[i].OriginalTint.Equals(recipes[first].OriginalTint))) return true;
                    if (routed && orders.All(i => recipes[i].Mask.Equals(recipes[first].Mask) &&
                        recipes[i].Light.Equals(recipes[first].Light))) return true;
                    var rows = source.Select(c => c.Values.Where(v => !tint || v.Field.Name != "_Color").ToArray()).ToArray();
                    for (int f = 0; f < rows[0].Length; f++)
                    {
                        var field = rows[0][f].Field;
                        if (field.Kind != ParameterKind.Gain) continue;
                        var enabled = Array.Find(rows, row => row[f].Value.x == 1);
                        if (enabled == null || rows.All(row => row[f].Value.x == 1)) return true;
                        foreach (var row in rows)
                            if (row[f].Value.x == 0)
                                for (int k = 0; k < row.Length; k++)
                                    if (k != f && row[k].Field.Feature == field.Feature) row[k] = enabled[k];
                    }
                    bool[] outline = null;
                    if (source.All(c => c.Projection.Outline) && orders.Any(i => slots[i].Material.GetFloat("_EnableOutlines") == 1))
                        outline = orders.Select(i => slots[i].Material.GetFloat("_EnableOutlines") == 1).ToArray();
                    bool mixed = outline != null && outline.Contains(false);
                    if (mixed && (!outlines || orders.Length > 32 || source[0].Gains != ParameterGain.None)) return false;
                    bool uniform = rows.All(row => row.SequenceEqual(rows[0]));
                    ParameterLayout packed = null;
                    if (!uniform && !ParameterPacking.TryPack(rows, Math.Min(policy.Quality, settings.NormalizationQuality),
                        !settings.Compiler && policy.Allows(Exclusion.Approximate), out packed, out var refusal, settings.Compiler))
                    {
                        if (publish) Refuse(orders, refusal);
                        return false;
                    }
                    if (uniform && !explore && !mixed) return true;
                    if (packed != null && (!mapping || !policy.Allows(Exclusion.Bake))) return false;
                    SurfaceImages images = null;
                    var selected = atlas;
                    if (atlas == null && !widen)
                    {
                        if (publish) Refuse(orders, ParameterRefusal.Address);
                        return false;
                    }
                    var fallback = packed?.Lanes.Select(l => l.Field.Name).Distinct()
                        .Where(MaterialKeyWalker.FallbackPropertyNames.Contains).ToArray() ?? Array.Empty<string>();
                    if (fallback.Length != 0 && !source[0].SimplerFallback)
                        throw new InvalidOperationException("An unapproved fallback difference reached the packer.");
                    if (atlas == null)
                        return Offer(null, ParameterAddress.Uv0Z, Array.Empty<int>(), Array.Empty<Vector4>(), null);

                    // A different settings row is not by itself a reason to build a page.
                    if (explore)
                    {
                        var local = policy.Restrict(Exclusion.None, quality: settings.NormalizationQuality);
                        var limits = new SurfaceImageLimits(local.Quality, settings.BakeNativeTextures && local.Allows(Exclusion.Bake),
                            settings._allowResampling, settings._allowDownscaling, settings._allowRecompression, settings._allowStreamingLoss,
                            local.Tolerance(settings._maskToleranceSteps), local.Tolerance(settings._displayToleranceSteps),
                            local.Tolerance(settings._hdrIntensitySteps), local.Tolerance(settings._hdrChromaSteps),
                            local.Allows(Exclusion.Approximate) && settings._normalToleranceDegrees >= 0 && settings._normalToleranceDegrees <= 180
                                ? settings._normalToleranceDegrees * local.Quality / 2f : 0);
                        var bindings = new List<SurfaceImageBinding>();
                        foreach (int i in orders)
                        {
                            if (!SurfaceImageCapture.Collect(atlas[i], limits, captures[i].Poiyomi, bindings)) return false;
                            observation.Variant(atlas[i].Use, recipes[i]);
                        }
                        if (bindings.Count == 0) return false;
                        bool accepted = false;
                        bool standaloneImages = widen && !tint && !routed && orders.All(i => atlas[i].MemberTexture == atlas[first].MemberTexture);
                        bool simpler = settings._allowSimplerFallbackImages && policy.Allows(Exclusion.Approximate) &&
                            orders.All(i => slots[i].Material.GetTag("VRCFallback", false, string.Empty) == "Standard");
                        int existingReads = ((changes & SurfaceChanges.ShadowInput) != 0 ? 1 : 0) +
                            ((changes & SurfaceChanges.BacklightInput) != 0 ? 1 : 0);
                        foreach (bool unpaged in standaloneImages ? new[] { false, true } : new[] { false })
                        foreach (var option in SurfaceImageCapture.Alternatives(bindings, orders, unpaged,
                            SurfaceOffers.Generated(settings), simpler, levels, size, Math.Min(policy.Quality, settings.NormalizationQuality), existingReads))
                        {
                            images = new SurfaceImages(option.Bindings.Select(b => observation.Variant(b)), option.ExtraReads);
                            var projections = orders.ToDictionary(i => i, i => new SurfaceImageProjection(captures[i].ForPage(tint),
                                changes, slots[i].Material, i, images));
                            selected = AtlasUseCapture.CaptureImages(observation.Root, observation.Graph, observation.Bindings, levels, projections, independentVisibility: true,snapshot:observation.Snapshot);
                            if (orders.Any(i => !MergeUseCapture.SurfaceAdmitted(slots[i], selected[i]) ||
                                !SurfaceInputs.Capture(selected[i], changes, recipes[i].RgbLimit, settings._allowRecompression, out _, images, slots[i].Outline) ||
                                selected[first].Cohort != selected[i].Cohort ||
                                !AtlasGroupKey.FromUse(selected[first].Use).Equals(AtlasGroupKey.FromUse(selected[i].Use)))) continue;
                            if (unpaged) accepted |= Offer(null, ParameterAddress.Uv0Z, Array.Empty<int>(), Array.Empty<Vector4>(), null);
                            else if (TryPage(true) || widen && TryPage(false)) accepted = true;
                        }
                        return accepted;
                    }
                    bool sameBinding = orders.All(i => captures[i].ProjectedKey == captures[first].ProjectedKey);
                    if (sameBinding && widen && !tint && !routed) return true;
                    var physical = new HashSet<int>();
                    foreach (int order in orders) physical.Add(observation.Variant(atlas[order].Use, recipes[order]));
                    bool regions = TryPage(true);
                    if (widen && (!regions || physical.Count < orders.Length) && physical.Count > 1)
                        return TryPage(false) || regions;
                    if (!regions && publish) Refuse(orders, ParameterRefusal.Address);
                    return regions;

                    bool TryPage(bool regionsOnly)
                    {
                        int pageCount = plans.Count;
                        int start = uses.Count;
                        var indices = new List<int>(orders.Length);
                        var projected = new Dictionary<int, SurfaceRecipe>();
                        for (int k = 0; k < orders.Length; k++)
                        {
                            int i = orders[k];
                            var a = selected[i];
                            int id = observation.Variant(a.Use, recipes[i], regionsOnly ? mixed || images?.ExtraReads > 0 ? k : packed?.Rows[k] ?? -1 : -1);
                            var use = a.Use.Prepare(id, recipes[i].Tint);
                            indices.Add(uses.Count);
                            uses.Add(use);
                            admitted.Add(new AtlasUseOutcome(a.Renderer, a.SlotIndex, use, a.Refusal, a.Material,
                                a.MemberTexture, a.Detail, a.Cohort));
                            projected.Add(i, recipes[i].WithVariant(id));
                        }
                        var plan = AtlasPlacementPlanner.SurfaceLayout(UnityTextureFormats.Instance,
                            AtlasGroupKey.FromUse(uses[start]), uses, indices, policies, size, levels);
                        bool accepted = false;
                        if (plan.RefusedUses.Count == 0 && plan.Pages.Count == 1)
                        {
                            var page = plan.Pages[0];
                            int count = page.Placements.Count;
                            if (count >= 2 && (!routed || count == 2) && (!regionsOnly || count <= 8) &&
                                SurfacePage.StrictInterior(page, uses))
                            {
                                var sorted = page.Placements.OrderBy(p => p.UseIndices.Min()).ToArray();
                                var assignments = regionsOnly ? sorted.Select(p => packed?.Rows[p.UseIndices[0] - start] ?? 0).ToArray() : Array.Empty<int>();
                                var rects = regionsOnly ? sorted.Select(p => SurfacePage.Bounds(p, page)).ToArray() : Array.Empty<Vector4>();
                                accepted = Offer(plan, regionsOnly ? ParameterAddress.AtlasRegion : ParameterAddress.Uv0Z,
                                    assignments, rects, projected);
                            }
                        }
                        if (plans.Count == pageCount)
                        {
                            uses.RemoveRange(start, orders.Length);
                            admitted.RemoveRange(start, orders.Length);
                        }
                        return accepted;
                    }

                    bool Offer(AtlasGroupPlan plan, ParameterAddress address, int[] assignments, Vector4[] rects,
                        Dictionary<int, SurfaceRecipe> projected)
                    {
                        if (!publish) return true;
                        var layout = packed?.WithAddress(address, orders, assignments, source[0].Features, fallback);
                        var inverses = new Vector4[orders.Length];
                        var parts = new List<int>();
                        if (plan == null) Array.Fill(inverses, new Vector4(1, 1, 0, 0));
                        else
                        {
                            var page = plan.Pages[0];
                            foreach (var placement in page.Placements.OrderBy(p => p.UseIndices.Min()))
                            {
                                parts.Add(Array.IndexOf(orders, uses[placement.UseIndices[0]].CaptureOrder));
                                foreach (int index in placement.UseIndices)
                                {
                                    var u = uses[index];
                                    inverses[Array.IndexOf(orders, u.CaptureOrder)] = new Vector4((float)page.Width / u.SourceWidth,
                                        (float)page.Height / u.SourceHeight, (float)(placement.SourceX - placement.PageX) / u.SourceWidth,
                                        (float)(placement.SourceY - placement.PageY) / u.SourceHeight);
                                }
                            }
                        }
                        var program = !mixed && layout == null && !(images?.ExtraReads > 0) ? null : new SurfaceProgramLayout(layout,
                            address, Math.Min(policy.Quality, settings.NormalizationQuality), source[0].Features, orders, images,
                            address == ParameterAddress.AtlasRegion ? parts : Array.Empty<int>(), inverses, outline, arrayRole: settings.ArrayRole);
                        string identity = string.Join(",", orders) + ":" + changes + ":" + program?.ProgramKey + ":" +
                            (images == null ? "" : string.Join(",", images.Bindings.Select(b => b.PreparedId)));
                        if (seen.TryGetValue(identity, out bool fit)) return fit;
                        long bytes = layout?.Payload.Count ?? 0;
                        if (plan != null) bytes = checked(bytes + AtlasBudget.GroupRetainedBytes(UnityTextureFormats.Instance, plan));
                        var keys = orders.ToDictionary(i => i, _ => program == null ? "atlas:" + plans.Count + ":0" : "surface:parameters:" + plans.Count);
                        if (!observation.Improves(keys, bytes, address == ParameterAddress.Uv0Z, out int direct,
                            out int conditional, out long rowBytes, out long total, out bool batchOnly))
                        {
                            seen.Add(identity, false);
                            if (total > observation.Projection.Budget.Extra)
                            {
                                Refuse(orders, ParameterRefusal.ParameterBudget);
                                foreach (int order in orders) observation.Details.TryAdd(order, "Extra Memory needs " +
                                    total + " bytes. Available: " + observation.Projection.Budget.Extra + " bytes.");
                            }
                            return false;
                        }
                        seen.Add(identity, true);
                        void Add(int group)
                        {
                            observation.Register(group, orders, batchOnly, direct, conditional);
                            offers.Add(group, new ParameterOffer(group, plan == null ? -1 : group,
                                orders, source, layout, rects, changes, direct, conditional, rowBytes, total, slots, program, images));
                        }
                        if (plan == null) observation.Standalone.Add(Add);
                        else
                        {
                            Add(plans.Count);
                            observation.Recipes.Add(plans.Count, new ReadOnlyDictionary<int, SurfaceRecipe>(projected));
                            observation.Conditional.Add(plans.Count, conditional);
                            plans.Add(plan);
                        }
                        return true;
                    }
                }
            }
        }
    }
}
