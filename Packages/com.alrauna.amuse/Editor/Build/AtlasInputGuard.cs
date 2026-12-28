using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    // Asset readback can run import callbacks. A slot identity check alone
    // misses in-place UV, texture, material and controller changes.
    internal sealed class AtlasInputGuard
    {
        private readonly Dictionary<Renderer, (Mesh Mesh, Hash128 Content)> geometry = new();
        private readonly Dictionary<Texture, (uint Revision, Hash128 Content)> images = new();
        private readonly Dictionary<Texture, (FilterMode, TextureWrapMode, TextureWrapMode, TextureWrapMode, int, float, bool)> samplers = new();

        internal AtlasInputGuard(AtlasAnalysisResult analysis)
        {
            foreach (var offer in analysis.ParameterOffers.Values)
                if (offer.Animation != null)
                    foreach (var target in offer.Animation.Sources[offer.Tuple])
                    foreach (int id in target.Material.GetTexturePropertyNameIDs())
                        if (target.Material.GetTexture(id) is Texture texture) Remember(texture);
            var captured = new HashSet<int>();
            foreach (var offer in analysis.ParameterOffers.Values)
            foreach (int order in offer.Orders)
            {
                if (!captured.Add(order)) continue;
                var slot = analysis.Parameters.Slots[order];
                if (!geometry.ContainsKey(slot.Renderer))
                {
                    var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                    geometry.Add(slot.Renderer, (mesh, GeneratedPageBindings.MeshContent(mesh)));
                }
                foreach (int id in slot.Material.GetTexturePropertyNameIDs())
                    if (slot.Material.GetTexture(id) is Texture texture) Remember(texture);
            }
            for (int g = 0; g < analysis.Plans.Count; g++)
            {
                // Budget and selection losers can become winners after a withdrawal.
                var refusal = analysis.Verdicts[g].Refusal;
                if (refusal != AtlasUseRefusal.None && refusal != AtlasUseRefusal.AvatarBudget &&
                    refusal != AtlasUseRefusal.Selection) continue;
                foreach (int i in analysis.Plans[g].AdmittedUseIndices)
                {
                    var slot = analysis.AdmittedOutcomes[i];
                    if (!geometry.ContainsKey(slot.Renderer))
                    {
                        var mesh = UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer);
                        geometry.Add(slot.Renderer, (mesh, GeneratedPageBindings.MeshContent(mesh)));
                    }
                    Remember(slot.MemberTexture);
                    foreach (var companion in slot.Use.Companions) Remember(slot.Material.GetTexture(companion.Property));
                    if (analysis.Recipes.TryGetValue(g, out var recipes))
                    {
                        var recipe = recipes[slot.Use.CaptureOrder];
                        if (recipe.Mask.Id != 0) Remember(slot.Material.GetTexture(recipe.Mask.Property));
                        if (recipe.Light.Id != 0) Remember(slot.Material.GetTexture(recipe.Light.Property));
                    }
                }
            }
        }

        private void Remember(Texture texture)
        {
            if (images.ContainsKey(texture)) return;
            images.Add(texture, (texture.updateCount, texture.imageContentsHash));
            samplers.Add(texture, Sampling(texture));
        }

        private static (FilterMode, TextureWrapMode, TextureWrapMode, TextureWrapMode, int, float, bool) Sampling(Texture t) =>
            (t.filterMode, t.wrapModeU, t.wrapModeV, t.wrapModeW, t.anisoLevel, t.mipMapBias, t is Texture2D image && image.streamingMipmaps);

        internal void Verify(GameObject root, CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings,
            int levels, AtlasAnalysisResult analysis, IEnumerable<int> selected, int onlyGroup = -1)
        {
            const string changed = "Atlas inputs changed during preparation.";
            var surface = new Dictionary<int, SurfaceRecipe>();
            var alternatives = new Dictionary<(SurfaceChanges, bool), IReadOnlyList<AtlasUseOutcome>>();
            foreach (var pair in analysis.Recipes)
            {
                if (analysis.Verdicts[pair.Key].Refusal != AtlasUseRefusal.None) continue;
                foreach (int i in analysis.Plans[pair.Key].AdmittedUseIndices)
                    surface.Add(i, pair.Value[analysis.Uses[i].CaptureOrder]);
            }
            var mapped = analysis.Parameters.Winners.Where(o => onlyGroup < 0 || o.Group == onlyGroup).ToList();
            bool generated = surface.Count != 0 || mapped.Count != 0;
            if (generated) MergeUseCapture.RefreshAttestation();
            var merge = generated ? MergeAnalysis.CaptureForMerge(root, graph, bindings, analysis.Policies) : null;
            var fresh = analysis.Outcomes.Count == 0 ? null : AtlasUseCapture.Capture(root, graph, bindings, levels);
            var checkedRenderers = new HashSet<Renderer>();
            var projections = new Dictionary<int, ParameterProjection>();
            var animated = new Dictionary<int, AtlasUseOutcome>();
            if (mapped.Any(o => o.Animation != null))
            {
                var writers = SurfaceAnimationCapture.Capture(root, graph, bindings, merge);
                foreach (var offer in mapped.Where(o => o.Animation != null))
                {
                    var animation = offer.Animation;
                    var requests = new Dictionary<int, SurfaceImageProjection>();
                    for (int k = 0; k < offer.Orders.Count; k++)
                    {
                        var original = animation.Sources[offer.Tuple][k];
                        int order = offer.Orders[k];
                        var path = original.Use.RendererPath;
                        if (writers.Witness(path) != animation.Capture.Witness(path) || original.Material == null ||
                            MergeUseCapture.StockKey(original.Material) != offer.Captures[k].StockKey ||
                            !ParameterCapture.TryCapture(original, analysis.Policies[order], false, out var freshInput, out _, animation: writers) ||
                            freshInput.Features != offer.Captures[k].Features) throw new InvalidOperationException(changed);
                        CheckGeometry(original.Renderer);
                        foreach (int property in original.Material.GetTexturePropertyNameIDs())
                            if (original.Material.GetTexture(property) is Texture tex) Check(tex);
                        if (offer.PageIndex >= 0) requests.Add(order, new SurfaceImageProjection(offer.Captures[k].Projection,
                            SurfaceChanges.None, original.Material, order, animation: animation.Plan));
                    }
                    if (offer.PageIndex < 0) continue;
                    var recaptured = AtlasUseCapture.CaptureImages(root, graph, bindings, levels, requests);
                    foreach (int i in analysis.Plans[offer.Group].AdmittedUseIndices)
                        animated.Add(i, recaptured[analysis.Uses[i].CaptureOrder]);
                }
            }
            var imagesByOrder = new Dictionary<int, SurfaceImageProjection>();
            if (mapped.Count != 0)
            {
                var original = analysis.Parameters.Slots;
                if (original.Count != merge.Count) throw new InvalidOperationException(changed);
                for (int i = 0; i < original.Count; i++)
                {
                    var a = original[i];
                    var b = merge[i];
                    if (a.Renderer != b.Renderer || a.Material != b.Material || a.SlotIndex != b.SlotIndex ||
                        a.Refusal != b.Refusal || a.Use?.HeaderKey != b.Use?.HeaderKey ||
                        a.Use?.LiveValueKey != b.Use?.LiveValueKey || a.Use?.MeshInstanceId != b.Use?.MeshInstanceId)
                        throw new InvalidOperationException(changed);
                }
                var optimizer = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                foreach (var offer in mapped.Where(o => o.Animation == null))
                for (int k = 0; k < offer.Orders.Count; k++)
                {
                    int order = offer.Orders[k];
                    var slot = merge[order];
                    var captured = offer.Captures[k];
                    var policy = analysis.Policies[order];
                    bool projectSettings = SurfaceOffers.MappingEnabled(optimizer) && policy.Allows(Alrauna.Amuse.Editor.Core.Exclusion.Bake);
                    if (slot.Renderer.forceRenderingOff && offer.Orders.Any(i => merge[i].Renderer != slot.Renderer))
                        throw new InvalidOperationException(changed);
                    if (offer.Images != null && (!SurfaceOffers.ImagesEnabled(optimizer) ||
                            !SurfaceOffers.Allows(optimizer, policy, offer.Changes, out _)) ||
                        offer.HasTable && (!SurfaceOffers.AllowsMapping(optimizer, policy, offer.PageIndex >= 0, out var quality) ||
                            quality != offer.Layout.Quality) ||
                        !ParameterCapture.TryCapture(slot, policy, optimizer._allowSimplerFallback, out var live, out _,
                            captured.Gains, projectSettings) ||
                        live.StockKey != captured.StockKey || live.Features != captured.Features || live.Header != captured.Header ||
                        live.ProjectedHeader != captured.ProjectedHeader || live.ProjectedKey != captured.ProjectedKey ||
                        slot.Renderer is MeshRenderer mr && mr.additionalVertexStreams != null || slot.Renderer.GetComponent<Cloth>() != null)
                        throw new InvalidOperationException(changed);
                    var projection = live.ForPage((offer.Changes & SurfaceChanges.Tint) != 0);
                    if (offer.Images != null) imagesByOrder.Add(order, new SurfaceImageProjection(projection, offer.Changes,
                        slot.Material, order, offer.Images));
                    else if (offer.PageIndex >= 0) projections.Add(order, projection);
                    CheckGeometry(slot.Renderer);
                    foreach (int id in slot.Material.GetTexturePropertyNameIDs())
                        if (slot.Material.GetTexture(id) is Texture texture) Check(texture);
                }
            }
            var imageUses = imagesByOrder.Count == 0 ? null : AtlasUseCapture.CaptureImages(root, graph, bindings, levels, imagesByOrder, independentVisibility: true);
            foreach (var pair in imagesByOrder)
                if (!MergeUseCapture.SurfaceAdmitted(merge[pair.Key], imageUses[pair.Key])) throw new InvalidOperationException(changed);
            if (imageUses != null)
                foreach (var offer in mapped.Where(o => o.Images != null && o.Animation == null && o.PageIndex < 0))
                    if (offer.Orders.Any(i => imageUses[i].Cohort != imageUses[offer.Orders[0]].Cohort))
                        throw new InvalidOperationException(changed);
            var exactLayout = new HashSet<int>();
            for (int g = 0; g < analysis.Plans.Count; g++)
                if (analysis.Verdicts[g].Refusal == AtlasUseRefusal.None && analysis.Plans[g].Pages.Count != 0 &&
                    analysis.Plans[g].Pages[0].ExactTail) exactLayout.UnionWith(analysis.Plans[g].AdmittedUseIndices);
            foreach (int i in selected)
            {
                var slot = analysis.AdmittedOutcomes[i];
                var use = slot.Use;
                var current = fresh[use.CaptureOrder];
                if (animated.TryGetValue(i, out var animatedSlot)) current = animatedSlot;
                else if (surface.TryGetValue(i, out var recipe))
                {
                    imagesByOrder.TryGetValue(use.CaptureOrder, out var request);
                    if (request != null) current = imageUses[use.CaptureOrder];
                    else
                    {
                        var key = (recipe.Changes, projections.ContainsKey(use.CaptureOrder));
                        if (!alternatives.TryGetValue(key, out var observations))
                        {
                            observations = AtlasUseCapture.CaptureSurfaces(root, graph, bindings, levels, recipe.Changes,
                                key.Item2 ? projections : null, independentVisibility: true);
                            alternatives.Add(key, observations);
                        }
                        current = observations[use.CaptureOrder];
                    }
                    if (!MergeUseCapture.SurfaceAdmitted(merge[use.CaptureOrder], current) ||
                        !SurfaceInputs.Capture(current, recipe.Changes, recipe.RgbLimit, true, out var now, request?.Images, merge[use.CaptureOrder].Outline) ||
                        !recipe.Equals(now.WithVariant(recipe.VariantId))) throw new InvalidOperationException(changed);
                    if (recipe.Mask.Id != 0) Check(slot.Material.GetTexture(recipe.Mask.Property));
                    if (recipe.Light.Id != 0) Check(slot.Material.GetTexture(recipe.Light.Property));
                }
                var live = current.Use;
                if (live == null || current.Cohort != slot.Cohort || live.SourceTextureInstanceId != use.SourceTextureInstanceId ||
                    live.SourceWidth != use.SourceWidth || live.SourceHeight != use.SourceHeight ||
                    live.SourceMipCount != use.SourceMipCount || live.UvRect != use.UvRect ||
                    exactLayout.Contains(i) && MaterialKeyWalker.UnmappedFallback(current) != null ||
                    !AtlasGroupKey.FromUse(use).Equals(AtlasGroupKey.FromUse(live)))
                    throw new InvalidOperationException(changed);
                Check(slot.MemberTexture);
                for (int j = 0; j < use.Companions.Count; j++)
                {
                    var route = use.Companions[j];
                    if (route.SourceTextureInstanceId != live.Companions[j].SourceTextureInstanceId ||
                        route.SourceMipCount != live.Companions[j].SourceMipCount)
                        throw new InvalidOperationException(changed);
                    Check(slot.Material.GetTexture(route.Property));
                }
                CheckGeometry(slot.Renderer);
            }

            void CheckGeometry(Renderer renderer)
            {
                if (!checkedRenderers.Add(renderer)) return;
                var original = geometry[renderer];
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                if (mesh != original.Mesh || mesh == null || GeneratedPageBindings.MeshContent(mesh) != original.Content)
                    throw new InvalidOperationException(changed);
            }

            void Check(Texture texture)
            {
                if (texture == null || !images.TryGetValue(texture, out var image) ||
                    texture.updateCount != image.Revision || texture.imageContentsHash != image.Content ||
                    !samplers[texture].Equals(Sampling(texture)))
                    throw new InvalidOperationException(changed);
            }
        }
    }
}
