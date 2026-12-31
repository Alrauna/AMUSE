using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.ShaderSupport;
using Alrauna.Amuse.Editor.Semantics;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class SurfaceImageProjection
    {
        internal readonly ParameterProjection Parameters, Original;
        internal readonly SurfaceChanges Changes;

        internal readonly SurfaceImages Images;
        internal readonly SurfaceAnimationPlan Animation;
        internal readonly Material Target;
        private readonly HashSet<string> projected = new(StringComparer.Ordinal);
        internal bool Projects(string property) => projected.Contains(property);
        internal bool AlternateGrid(int order, string property) => Projects(property) ||
            Images?.Find(order, property)?.Mode == SurfaceImageMode.PreparedPage;

        internal SurfaceImageProjection(ParameterProjection parameters, SurfaceChanges changes, Material material,
            int order, SurfaceImages images = null, SurfaceAnimationPlan animation = null)
        {
            Original = parameters;
            Animation = animation;
            if (animation != null)
            {
                if (!animation.Orders.Contains(order)) throw new InvalidOperationException("Missing animation part.");
                Target = material;
                Changes = changes;
                Parameters = parameters;
                return;
            }
            Changes = changes;
            Images = images;
            Parameters = parameters.WithImages(this);
            if (AtlasUseCapture.AttestRow(material, out var row, out var table) != AtlasUseRefusal.None) return;
            if (SurfaceInputs.EmissionMask(material) != null && (images == null ||
                images.Find(order, "_EmissionBlendMask")?.Mode == SurfaceImageMode.Routed)) projected.Add("_EmissionBlendMask");
            foreach (var route in table.CompanionRoutes)
            {
                string name = route.Property;
                if (SurfaceImageCapture.Role(name) == SurfaceImageRole.Other || !material.HasTexture(name) ||
                    material.GetTexture(name) == null || route.UseOf(material, table.HasOutlinePass(row)) != AtlasRouteUse.Uv0) continue;
                if (images == null || images.Find(order, name)?.Mode == SurfaceImageMode.Routed) projected.Add(name);
            }
        }
    }

    internal static class SurfaceImageCapture
    {
        internal static SurfaceImageRole Role(string name) => name switch
        {
            "_MainTex" => SurfaceImageRole.Main,
            "_BumpMap" => SurfaceImageRole.Normal,
            "_EmissionMap" => SurfaceImageRole.Emission,
            SurfaceRecipe.Shadow => SurfaceImageRole.Shadow,
            SurfaceRecipe.Backlight => SurfaceImageRole.Backlight,
            "_EmissionBlendMask" => SurfaceImageRole.EmissionBlend,
            "_MatCapBlendMask" => SurfaceImageRole.MatCapBlend,
            "_EmissionMask" => SurfaceImageRole.EmissionMask,
            "_MatcapMask" => SurfaceImageRole.MatcapMask,
            _ => SurfaceImageRole.Other
        };

        internal static string PairKey(Material material,ParameterProjection projection) =>
            new MaterialKeyWalker(PairMaps,new HashSet<string>(),null,false,true,parameters:projection).Walk(material);

        private static readonly HashSet<string> PairMaps = new(StringComparer.Ordinal)
            { "_MainTex", "_BumpMap", "_MatCapBlendMask" };

        // Original 2D inputs use the source main sampler. No atlas rectangle, format conversion or page alignment.
        internal static bool PairInputs(int[] orders, IReadOnlyList<MergeUseOutcome> slots, out SurfaceImages images)
        {
            images = null;
            var a = slots[orders[0]].Material;
            var b = slots[orders[1]].Material;
            if (!UnityTextureEvidence.TryGetAtlasSampler(a.mainTexture,out var first) ||
                !UnityTextureEvidence.TryGetAtlasSampler(b.mainTexture,out var second) || !first.Equals(second)) return false;
            var bindings = new List<SurfaceImageBinding>();
            foreach (string property in PairMaps)
            {
                if (a.GetTexture(property) == b.GetTexture(property)) continue;
                if (property == "_BumpMap" && a.GetFloat("_UseBumpMap") != 1 ||
                    property == "_MatCapBlendMask" && a.GetFloat("_UseMatCap") != 1) return false;
                foreach (int order in orders)
                {
                    var m = slots[order].Material;
                    if (m.GetTexture(property) is not Texture2D t || !UnityTextureEvidence.TryGetAtlasSampler(t,out var sampler)) return false;
                    var scale = m.GetTextureScale(property);
                    var offset = m.GetTextureOffset(property);
                    if (!float.IsFinite(scale.x) || !float.IsFinite(scale.y) || !float.IsFinite(offset.x) || !float.IsFinite(offset.y)) return false;
                    var captured = new CapturedAtlasCompanion(property,t.GetInstanceID(),t.graphicsFormat,t.width,t.height,t.mipmapCount,sampler,0);
                    var image = new SurfaceImageBinding(order,m.mainTexture.width,m.mainTexture.height,captured,Role(property),SurfaceSampler.Main,
                        new Vector4(scale.x,scale.y,offset.x,offset.y),t.streamingMipmaps,property == "_BumpMap",m.GetFloat("_BumpScale"),true,default);
                    bindings.Add(image.Destination(SurfaceImageMode.Routed,t.GetInstanceID(),0,t.graphicsFormat));
                }
            }
            if (bindings.Count == 0) return false;
            images = new SurfaceImages(bindings,bindings.Count / 2);
            return true;
        }

        internal static IEnumerable<SurfaceImages> Alternatives(List<SurfaceImageBinding> inputs, int[] orders,
            bool standalone, bool generated, bool simpler, int levels, int size, int quality, int existingReads)
        {
            var routed = new List<SurfaceImageBinding>();
            var coordinated = new List<SurfaceImageBinding>();
            int reads = existingReads;
            foreach (var byProperty in inputs.GroupBy(b => b.Property, StringComparer.Ordinal))
            {
                var route = byProperty.ToArray();
                if (route.Length != orders.Length) yield break;
                var first = route[0];
                bool identical = route.All(b => b.SourceId == first.SourceId && b.Transform.Equals(first.Transform) &&
                    b.Sampler.Equals(first.Sampler));
                if (standalone && identical)
                {
                    routed.AddRange(route.Select(b => b.Destination(SurfaceImageMode.Original, b.SourceId, b.Shift, b.Format)));
                    continue;
                }
                bool exact = route.All(b => b.Identity && b.Shift >= 0 && b.Shift == first.Shift && b.Format == first.Format);
                if (!standalone && exact) { coordinated.AddRange(route); continue; }
                if (!generated || route.Any(b => !b.CanRoute || b.Protected && !simpler))
                {
                    if (standalone) yield break;
                    coordinated.AddRange(route);
                    continue;
                }
                routed.AddRange(route.Select(b => b.Destination(SurfaceImageMode.Routed, b.SourceId, b.Shift, b.Format)));
                reads += (standalone ? route.Select(b => (b.SourceId, b.Transform, b.Sampler)).Distinct().Count() : orders.Length) - 1;
            }
            var grants = inputs[0].Limits;
            if (!standalone)
            {
                for (int pass = 0; pass < 4; pass++)
                {
                    if (!SurfaceImagePlan.TryLayout(inputs, levels, size, grants.Resample, grants.Downscale,
                        grants.Recompress, pass >= 2, (pass & 1) != 0, out var images, out _)) continue;
                    if (images.Bindings.Any(b => b.Mode == SurfaceImageMode.PreparedPage))
                        yield return new SurfaceImages(images.Bindings, existingReads);
                }
            }
            if (reads <= existingReads || reads > quality * 2 || orders.Length > 32) yield break;
            if (coordinated.Count != 0)
            {
                if (!SurfaceImagePlan.TryLayout(coordinated, levels, size, grants.Resample, grants.Downscale,
                    grants.Recompress, false, false, out var pages, out _)) yield break;
                routed.AddRange(pages.Bindings);
            }
            yield return new SurfaceImages(routed, reads);
        }

        internal static bool Collect(AtlasUseOutcome slot, SurfaceImageLimits limits,
            bool poi, List<SurfaceImageBinding> result)
        {
            var use = slot.Use;
            var m = slot.Material;
            if (use == null || AtlasUseCapture.AttestRow(m, out _, out var table) != AtlasUseRefusal.None) return false;
            foreach (var c in use.Companions)
            {
                string name = c.Property;
                var texture = (Texture2D)m.GetTexture(name);
                var role = Role(name);
                var route = AtlasUseCapture.RouteOf(table, name) ?? SurfaceInputs.Companion(m, name) ?? SurfaceInputs.EmissionMask(m);
                if (route == null) return false;
                var owner = route.Sampler == AtlasCompanionSampler.Member ? SurfaceSampler.Main :
                    route.Sampler == AtlasCompanionSampler.Own ? SurfaceSampler.Own : SurfaceSampler.Inline;
                var scale = m.GetTextureScale(name);
                var offset = m.GetTextureOffset(name);
                var transform = new Vector4(scale.x, scale.y, offset.x, offset.y);
                for (int j = 0; j < 4; j++) if (!float.IsFinite(transform[j])) return false;
                var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) as TextureImporter;
                if (importer == null || EditorUtility.IsDirty(importer)) return false;
                bool normal = importer.textureType == TextureImporterType.NormalMap;
                float strength = role == SurfaceImageRole.Normal ? m.GetFloat("_BumpScale") : 1;
                bool canRoute = (poi || m.GetFloat("_UseParallax") == 0 &&
                    (role != SurfaceImageRole.Emission || m.GetFloat("_EmissionParallaxDepth") == 0)) &&
                     role != SurfaceImageRole.Other && role != SurfaceImageRole.Shadow && role != SurfaceImageRole.Backlight &&
                    (!poi || m.GetFloat(name + "UV") == 0 && m.GetVector(name + "Pan").Equals(Vector4.zero) &&
                        (role != SurfaceImageRole.Normal || m.GetFloat("_BumpMapStochastic") == 0) &&
                        (role != SurfaceImageRole.Emission || m.GetFloat("_EmissionCenterOutEnabled") == 0));
                result.Add(new SurfaceImageBinding(use.CaptureOrder, use.SourceWidth, use.SourceHeight, c, role, owner,
                    transform, texture.streamingMipmaps, normal, strength, canRoute, limits));
            }
            return true;
        }
    }
}
