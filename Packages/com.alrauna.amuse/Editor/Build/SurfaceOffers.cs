using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf.animator;
using UnityEngine;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class SurfaceObservation
    {
        internal readonly GameObject Root;
        internal readonly SurfaceOptions Settings;
        internal readonly CommittedControllerGraphResult Graph;
        internal readonly IPlatformAnimatorBindings Bindings;
        internal readonly MaterialPolicies Policies;
        internal readonly AmuseBuildPath Path;
        internal readonly Dictionary<int, IReadOnlyDictionary<int, SurfaceRecipe>> Recipes = new();
        internal readonly Dictionary<int, string> Details = new();
        internal readonly Dictionary<int, int> Conditional = new();
        internal readonly Dictionary<int, RendererBatch> Batches = new();
        internal readonly HashSet<int> JoinChildren = new();
        internal readonly HashSet<int> BatchOnly = new();
        internal readonly HashSet<int> MaterialOnly = new();
        internal readonly List<Action<int>> Standalone = new();
        internal IReadOnlyList<RendererJoinPlan> Joins = Array.Empty<RendererJoinPlan>();
        internal IReadOnlyDictionary<int, ParameterOffer> Parameters;
        internal SurfaceAnimationCapture Animation;
        internal readonly List<AnimatedSurface> Animated = new();
        internal IReadOnlyList<RendererJoinPlan> AnimatedCohorts = Array.Empty<RendererJoinPlan>();
        internal readonly Dictionary<int, SurfaceAnimationRefusal> AnimationRefusals = new();

        internal void FinalizeOffers(int pageCount)
        {
            foreach (var add in Standalone) add(pageCount++);
            Standalone.Clear();
        }

        internal bool CrossesJoin(IEnumerable<int> orders)
        {
            if (Joins.Count == 0) return false;
            var set = orders as ICollection<int> ?? orders.ToArray();
            return set.Select(o => Slots[o].Renderer).Distinct().Skip(1).Any() && Joins.Any(j => set.All(j.Orders.Contains));
        }

        internal AtlasUseCapture.Snapshot Snapshot;
        internal IReadOnlyList<AtlasGroupPlan> Plans;
        internal IReadOnlyList<CapturedAtlasUse> Uses;
        internal Dictionary<(Material, Exclusion, ParameterGain), ParameterCapture> Captures = new();
        private readonly Dictionary<(SurfaceChanges,int), IReadOnlyList<AtlasUseOutcome>> surfaces = new();
        private readonly Dictionary<(int, Color, int, Vector4, int, Vector4, int), int> variants = new();
        private readonly Dictionary<(int, string, int, int, UnityEngine.Experimental.Rendering.GraphicsFormat, int, int), int> imageVariants = new();
        private readonly ArtistPolicyCapture artist = new();
        private IReadOnlyList<MergeUseOutcome> slots;
        private D4rkCapture d4rk;
        private MaterialSelection.Projection projection;
        private MergeD4rkSharing sharing;
        private HashSet<int> ids;
        private int nextId = int.MinValue;
        private (int Direct, int Conditional)? baseline;
        private Dictionary<Material, int> references;

        // Count each assigned default once. A clip or any outside user keeps its source alive.
        internal HashSet<Material> Covered(IEnumerable<int> orders)
        {
            references ??= NativePlan.ReferenceCounts(Slots, Graph);
            var counts = new Dictionary<Material, int>();
            foreach (int order in orders.Distinct())
            {
                var material = Slots[order].Material;
                if (material == null || !references.ContainsKey(material)) continue;
                counts.TryGetValue(material, out int count);
                counts[material] = count + 1;
            }
            var covered = new HashSet<Material>();
            foreach (var pair in counts)
                if (references[pair.Key] == pair.Value) covered.Add(pair.Key);
            return covered;
        }

        internal int MaterialReduction(IEnumerable<int> orders, int outputs) => Math.Max(0, Covered(orders).Count - outputs);

        internal void Register(int group, IReadOnlyList<int> orders, bool batchOnly, int direct, int conditional)
        {
            if (CrossesJoin(orders)) JoinChildren.Add(group);
            if (batchOnly) BatchOnly.Add(group);
            else if (direct == 0 && conditional == 0) MaterialOnly.Add(group);
        }

        internal SurfaceObservation(GameObject root, CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings,
            MaterialPolicies policies, AmuseBuildPath path, SurfaceOptions? options = null)
        {
            Root = root;
            Settings = options ?? new SurfaceOptions(root.GetComponent<AmuseAvatarOptimizer>());
            Graph = graph;
            Bindings = bindings;
            Policies = policies;
            Path = path;
        }

        internal SurfaceObservation ForLevel(SurfaceOptions settings)
        {
            var next = new SurfaceObservation(Root,Graph,Bindings,Policies,Path,settings)
            {
                slots = Slots, d4rk = D4rk, Snapshot = Snapshot, Captures = Captures,
                Animation = Animation, Joins = Joins, AnimatedCohorts = AnimatedCohorts
            };
            foreach (var pair in AnimationRefusals) next.AnimationRefusals.Add(pair.Key,pair.Value);
            return next;
        }

        internal IReadOnlyList<MergeUseOutcome> Slots => slots ??= MergeAnalysis.CaptureForMerge(Root, Graph, Bindings, Policies);
        internal D4rkCapture D4rk => d4rk ??= MergePass.CaptureD4rk(Root, Bindings, Path);
        internal MaterialSelection.Projection Projection => projection ??= new MaterialSelection.Projection(Root, Policies,
            Settings.Budget(Graph));
        internal MergeD4rkSharing Sharing => sharing ??= MergeAnalysis.SharingOf(Root, D4rk, Projection.Renderers);

        internal IReadOnlyList<AtlasUseOutcome> Surfaces(SurfaceChanges changes, int levels)
        {
            if (!surfaces.TryGetValue((changes,levels), out var result))
                surfaces.Add((changes,levels), result = AtlasUseCapture.CaptureSurfaces(Root, Graph, Bindings, levels, changes, independentVisibility: true,snapshot:Snapshot));
            return result;
        }

        internal int Variant(CapturedAtlasUse use, SurfaceRecipe recipe, int row = -1)
        {
            if (ids == null)
            {
                ids = new HashSet<int>();
                foreach (var slot in Slots)
                {
                    if (slot.Use == null || slot.Material == null) continue;
                    foreach (int property in slot.Material.GetTexturePropertyNameIDs())
                        if (slot.Material.GetTexture(property) is Texture texture) ids.Add(texture.GetInstanceID());
                }
            }
            var key = (use.SourceTextureInstanceId, recipe.OriginalTint, recipe.Mask.Id, recipe.Mask.Transform,
                recipe.Light.Id, recipe.Light.Transform, row);
            if (variants.TryGetValue(key, out int id)) return id;
            while (ids.Contains(nextId)) nextId++;
            variants.Add(key, id = nextId++);
            return id;
        }

        internal SurfaceImageBinding Variant(SurfaceImageBinding image)
        {
            if (image.Mode != SurfaceImageMode.PreparedPage) return image;
            var key = (image.SourceId, image.Property, image.TargetWidth, image.TargetHeight, image.TargetFormat,
                image.MipOffset, BitConverter.SingleToInt32Bits(image.Strength));
            if (!imageVariants.TryGetValue(key, out int id))
            {
                while (ids.Contains(nextId)) nextId++;
                imageVariants.Add(key, id = nextId++);
            }
            return image.Destination(image.Mode, id, image.Shift, image.TargetFormat, image.MipOffset);
        }

        internal bool Improves(IReadOnlyDictionary<int, string> keys, long cost, bool widen,
            out int direct, out int conditional, out long rowBytes, out long retained, out bool batchOnly)
        {
            direct = conditional = 0;
            batchOnly = false;
            rowBytes = 0;
            var copies = new HashSet<Renderer>();
            var projected = Slots.ToArray();
            foreach (var pair in keys)
            {
                var slot = Slots[pair.Key];
                if (copies.Add(slot.Renderer))
                {
                    var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                    cost = checked(cost + MeshStorage.Bytes(mesh, atlas: true));
                    if (widen) rowBytes = checked(rowBytes + MeshStorage.RowBytes(mesh));
                }
                projected[pair.Key] = new MergeUseOutcome(slot.Renderer, slot.SlotIndex,
                    slot.Use.WithLiveValueKey(pair.Value), slot.Refusal, slot.Material, slot.Detail);
            }
            retained = checked(cost + rowBytes);
            if (retained > Projection.Budget.Extra) return false;
            baseline ??= Score(Slots, null, 0);
            var score = Score(projected, copies, retained);
            direct = score.Direct - baseline.Value.Direct;
            conditional = Math.Max(0, score.Conditional - baseline.Value.Conditional);
            if (direct > 0 || direct == 0 && (conditional > 0 || copies.Count > 1 && MaterialReduction(keys.Keys, 1) > 0))
                return true;
            batchOnly = CrossesJoin(keys.Keys);
            return batchOnly;
        }

        private (int Direct, int Conditional) Score(IReadOnlyList<MergeUseOutcome> projected, ISet<Renderer> copies, long cost)
        {
            var result = MergeAnalysis.Analyze(Root, Graph, Bindings,
                new MergePlanSettings(Projection.Budget.Extra - cost, Settings.AllowDrawOrderChange), D4rk,
                projected, artist, copies, Projection);
            int direct = 0, extra = 0;
            foreach (var group in result.Plan.Groups)
            {
                direct += group.UseIndices.Count - group.MeshParts.Count;
                if (group.MeshParts.Count > 1 && group.UseIndices.Select(i =>
                    result.Uses[i].MaterialInstanceId).Distinct().Skip(1).Any()) extra += group.MeshParts.Count - 1;
            }
            return (direct, extra);
        }
    }

    internal static class SurfaceOffers
    {
        internal static bool Enabled(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings.AtlasingEnabled && settings.Consolidate &&
            settings.PagesAllowed;

        internal static bool Generated(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings._generateMergeShaders && settings._allowNativeShaderWork && settings.Valid &&
            settings.Consolidate && settings.ExtraMemoryMegabytes > 0 &&
            AmusePlatformFinishPlugin.ActiveBuildTarget() == PlatformAlphaSamplingPolicy.DesktopTarget &&
            QualitySettings.activeColorSpace == ColorSpace.Linear &&
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11;

        internal static bool AnimationEnabled(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings._mergeAnimatedInputs && settings.Consolidate && settings.Valid &&
            settings.ExtraMemoryMegabytes > 0 && AmusePlatformFinishPlugin.ActiveBuildTarget() == PlatformAlphaSamplingPolicy.DesktopTarget;

        internal static bool JoinEnabled(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings._joinCompatibleRenderers && settings.Consolidate && settings.Valid &&
            settings.ExtraMemoryMegabytes > 0 && AmusePlatformFinishPlugin.ActiveBuildTarget() == PlatformAlphaSamplingPolicy.DesktopTarget;

        internal static bool OutlinesEnabled(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings._mergePoiyomiOutlines && settings.Consolidate && settings.Valid &&
            AmusePlatformFinishPlugin.ActiveBuildTarget() == PlatformAlphaSamplingPolicy.DesktopTarget;

        internal static bool Standalone(SurfaceOptions settings) => AnimationEnabled(settings) || JoinEnabled(settings) || MappingEnabled(settings) ||
            OutlinesEnabled(settings) && Generated(settings);

        internal static bool ImagesEnabled(SurfaceOptions settings) => Enabled(settings) &&
            settings._consolidateTextureInputs && settings.Valid && settings.ExtraMemoryMegabytes > 0 &&
            settings.NormalizationQuality > 0 && settings.NormalizationQuality <= 2 &&
            QualitySettings.activeColorSpace == ColorSpace.Linear &&
            SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Direct3D11;

        internal static bool MappingEnabled(SurfaceOptions settings) => settings.Present && !settings.AmuseDisabled &&
            settings._mapShaderSettings && settings._generateMergeShaders && settings._allowNativeShaderWork &&
            settings.Consolidate && settings.Valid &&
            settings._parameterMemoryMegabytes > 0 && settings.ExtraMemoryMegabytes > 0 &&
            AmusePlatformFinishPlugin.ActiveBuildTarget() == PlatformAlphaSamplingPolicy.DesktopTarget &&
            QualitySettings.activeColorSpace == ColorSpace.Linear;

        internal static bool AllowsMapping(SurfaceOptions settings, MaterialPolicy policy, bool atlas, out int quality)
        {
            quality = !settings.Present ? 0 : Math.Min(policy.Quality, settings.NormalizationQuality);
            return quality > 0 && MappingEnabled(settings) && policy.Allows(Exclusion.Merge | Exclusion.Bake) &&
                (!atlas || policy.Allows(Exclusion.Atlas) && Enabled(settings));
        }

        internal static bool Allows(SurfaceOptions settings, MaterialPolicy policy, SurfaceChanges changes,
            out float limit)
        {
            policy = policy.Restrict(Exclusion.None, quality: settings.NormalizationQuality);
            limit = settings.BakeNativeTextures && policy.Allows(Exclusion.Bake)
                ? policy.Tolerance(settings._baseFallbackRgbSteps) : 0;
            return policy.Quality != 0 && policy.Allows(Exclusion.Atlas | Exclusion.Merge) &&
                ((changes & SurfaceChanges.Tint) == 0 || limit > 0) &&
                ((changes & SurfaceRecipe.Routes) == 0 || settings._generateMergeShaders && settings._allowNativeShaderWork);
        }

        internal static string D4rkInputs(GameObject root, IPlatformAnimatorBindings bindings, AmuseBuildPath path)
            => D4rkInputs(root, MergePass.CaptureD4rk(root, bindings, path).Presence);

        internal static string D4rkInputs(GameObject root, D4rkPresence presence)
        {
            var stamp = new System.Text.StringBuilder().Append(presence);
            D4rkSettingsCapture.AppendPreviewInputs(root, stamp);
            return stamp.ToString();
        }

        internal static void Append(SurfaceObservation observation, List<AtlasGroupPlan> plans, List<CapturedAtlasUse> uses,
            List<AtlasUseOutcome> admitted, IReadOnlyList<AtlasUseOutcome> originals, int size, int levels)
        {
            var settings = observation.Settings;
            var policies = observation.Policies;
            if (!Enabled(settings) || observation.Bindings == null || observation.Graph == null || originals.Count < 2) return;
            bool tint = settings.BakeNativeTextures && settings._baseFallbackRgbSteps > 0 && settings._baseFallbackRgbSteps <= 255;
            int masks = 0, lights = 0, both = 0;
            foreach (var original in originals)
            {
                var m = original.Material;
                if (m == null || m.shader == null) continue;
                bool mask = m.HasTexture(SurfaceRecipe.Shadow) && m.GetTexture(SurfaceRecipe.Shadow) != null;
                bool light = m.HasTexture(SurfaceRecipe.Backlight) && m.GetTexture(SurfaceRecipe.Backlight) != null;
                if (mask) masks++;
                if (light) lights++;
                if (mask && light) both++;
            }
            bool plain = observation.Joins.Count != 0;
            if (!plain && ImagesEnabled(settings))
            {
                var animation = RendererAnimationFacts.ObserveGraph(observation.Graph, observation.Bindings);
                plain = originals.Select(o => o.Renderer).Distinct().Any(r => !r.forceRenderingOff &&
                    (!r.enabled || !r.gameObject.activeInHierarchy ||
                     RendererAnimationFacts.Of(observation.Root, r, animation, atlas: true).VisibilityAnimated));
            }
            if (!plain && !tint && masks < 2 && lights < 2) return;
            var slots = observation.Slots;
            if (slots.Count < 2) return;
            var sharing = observation.Sharing;
            var generated = settings._generateMergeShaders && settings._allowNativeShaderWork &&
                MergePass.SharingLimitOf(observation.D4rk.Presence) == D4rkSharingLimit.None;
            for (int bits = 0; bits <= (generated ? 7 : 1); bits++)
            {
                var changes = (SurfaceChanges)bits;
                if (!tint && (changes & SurfaceChanges.Tint) != 0) continue;
                bool routed = (changes & SurfaceRecipe.Routes) != 0;
                if (changes == 0 && !plain && masks < 2 && lights < 2 ||
                    (changes & SurfaceChanges.ShadowInput) != 0 && masks < 2 ||
                    (changes & SurfaceChanges.BacklightInput) != 0 && lights < 2 ||
                    (changes & SurfaceRecipe.Routes) == SurfaceRecipe.Routes && both < 2) continue;
                var capture = observation.Surfaces(changes, levels);
                var byIndex = new Dictionary<int, SurfaceRecipe>();
                var buckets = new Dictionary<(AtlasGroupKey, string, string, int, int, Exclusion, string), List<int>>();
                for (int order = 0; order < capture.Count; order++)
                {
                    var slot = slots[order];
                    var observed = capture[order];
                    var policy = policies[order];
                    if (observed.Use == null || !Allows(settings, policy, changes, out var limit) ||
                        !MergeUseCapture.SurfaceAdmitted(slot, observed) ||
                        !SurfaceInputs.Capture(observed, changes, limit, settings._allowRecompression, out var recipe, outline: slot.Outline)) continue;
                    var use = observed.Use;
                    if (changes == 0 && !plain && !use.Companions.Any(c => c.Property == SurfaceRecipe.Shadow ||
                        c.Property == SurfaceRecipe.Backlight)) continue;
                    int id = observation.Variant(use, recipe);
                    var index = uses.Count;
                    use = use.Prepare(id, recipe.Tint);
                    uses.Add(use);
                    admitted.Add(new AtlasUseOutcome(slot.Renderer, slot.SlotIndex, use, observed.Refusal,
                        slot.Material, observed.MemberTexture, observed.Detail, observed.Cohort));
                    byIndex.Add(index, recipe.WithVariant(id));
                    var key = (AtlasGroupKey.FromUse(use), slot.Use.HeaderKey, observed.Cohort, policy.IsolatedGroup,
                        Math.Min(settings.NormalizationQuality, policy.Quality), policy.Excluded, recipe.Features);
                    if (!buckets.TryGetValue(key, out var bucket)) buckets.Add(key, bucket = new List<int>());
                    bucket.Add(index);
                }
                foreach (var pair in buckets)
                {
                    if (pair.Value.Count < 2) continue;
                    var tried = new HashSet<string>();
                    var published = new HashSet<string>();
                    foreach (var local in pair.Value.GroupBy(i => uses[i].RendererIndex)) Propose(local.ToList());
                    foreach (var join in observation.Joins)
                    {
                        var joined = pair.Value.FindAll(i => join.Orders.Contains(uses[i].CaptureOrder));
                        if (joined.Select(i => uses[i].RendererIndex).Distinct().Skip(1).Any()) Propose(joined);
                    }
                    foreach (var predicted in sharing.Groups)
                    {
                        var combined = pair.Value.FindAll(i => predicted.RendererIndices.Contains(uses[i].RendererIndex));
                        if (combined.Select(i => uses[i].RendererIndex).Distinct().Skip(1).Any()) Propose(combined);
                    }
                    if (pair.Value.Any(i => uses[i].RendererIndex != uses[pair.Value[0]].RendererIndex))
                    {
                        Propose(pair.Value);
                        var covered = observation.Covered(pair.Value.Select(i => uses[i].CaptureOrder));
                        if (covered.Count > 1) Propose(pair.Value.FindAll(i => covered.Contains(admitted[i].Material)));
                    }

                    void Propose(List<int> members)
                    {
                        if (members.Count < 2 || !tried.Add(string.Join(",", members))) return;
                        if (!routed)
                        {
                            var full = Layout(members);
                            if (full.Pages.Count == 1 && full.RefusedUses.Count == 0) Offer(full);
                            else foreach (var page in full.Pages)
                                if (page.Placements.Count > 1)
                                    Offer(Layout(page.Placements.SelectMany(p => p.UseIndices).OrderBy(i => i).ToList()));
                            return;
                        }
                        var regions = members.GroupBy(i => (uses[i].PreparedSourceId,
                            string.Join(",", uses[i].Companions.Select(c => c.SourceTextureInstanceId))))
                            .OrderBy(g => g.Min(i => policies[uses[i].CaptureOrder].PreferenceRank)).ThenBy(g => g.First()).ToList();
                        for (int a = 0; a < regions.Count; ++a)
                        for (int b = a + 1; b < regions.Count; ++b)
                            Offer(Layout(regions[a].Concat(regions[b]).OrderBy(i => i).ToList()));
                    }

                    AtlasGroupPlan Layout(List<int> indices) => AtlasPlacementPlanner.SurfaceLayout(UnityTextureFormats.Instance,
                        pair.Key.Item1, uses, indices, policies, size, levels);

                    void Offer(AtlasGroupPlan plan)
                    {
                        if (plan.RefusedUses.Count != 0 || plan.Pages.Count != 1 || plan.Pages[0].Placements.Count < 2) return;
                        var members = plan.AdmittedUseIndices;
                        var first = byIndex[members[0]];
                        if (first.Tint && members.All(i => byIndex[i].OriginalTint.Equals(first.OriginalTint))) return;
                        if (members.All(i => admitted[i].Material == admitted[members[0]].Material)) return;
                        var orders = members.Select(i => uses[i].CaptureOrder).ToArray();
                        if (!published.Add(string.Join(",", orders.OrderBy(o => o)))) return;
                        if (routed && (plan.Pages[0].Placements.Count != 2 ||
                            members.All(i => byIndex[i].Mask.Equals(first.Mask) && byIndex[i].Light.Equals(first.Light)) &&
                            members.All(i => capture[uses[i].CaptureOrder].Use.SourceTextureInstanceId == uses[members[0]].SourceTextureInstanceId)))
                            return;
                        var keys = new Dictionary<int, string>();
                        AtlasSelection.AddPageKeys(keys, plans.Count, plan, uses, routed);
                        long cost = AtlasBudget.GroupRetainedBytes(UnityTextureFormats.Instance, plan);
                        if (!observation.Improves(keys, cost, false, out var direct, out var extra, out _, out _, out bool batchOnly)) return;
                        observation.Register(plans.Count, orders, batchOnly, direct, extra);
                        observation.Conditional.Add(plans.Count, extra);
                        observation.Recipes.Add(plans.Count, new ReadOnlyDictionary<int, SurfaceRecipe>(
                            members.ToDictionary(i => uses[i].CaptureOrder, i => byIndex[i])));
                        plans.Add(plan);
                    }
                }
            }
        }
    }
}
