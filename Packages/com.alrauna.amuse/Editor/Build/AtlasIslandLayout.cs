using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class AtlasIslandLayout
    {
        internal static AtlasGroupPlan Consider(AtlasGroupPlan rectangle, IReadOnlyList<CapturedAtlasUse> uses,
            IReadOnlyList<AtlasUseOutcome> outcomes, MaterialPolicies policies, int limit, int levels,
            AtlasBudgetLimits limits, out AtlasGroupPlan compact, out string rectangleFailure, out string islandFailure)
        {
            compact = null;
            rectangleFailure = islandFailure = null;
            if (rectangle.AdmittedUseIndices.Count + rectangle.RefusedUses.Count < 2) return rectangle;
            var indices = new List<int>(rectangle.AdmittedUseIndices);
            foreach (var refusal in rectangle.RefusedUses) indices.Add(refusal.UseIndex);
            indices.Sort();
            var first = uses[indices[0]];
            if (!indices.Exists(i => DifferentSources(first, uses[i]))) return rectangle;

            var islands = new List<List<AtlasIsland>>(indices.Count);
            var channels = new Dictionary<Mesh, Vector2[]>();
            var triangles = new Dictionary<int, int[]>();
            bool split = false;
            foreach (int i in indices)
            {
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(outcomes[i].Renderer);
                var corners = mesh.GetTriangles(uses[i].SubmeshIndex);
                triangles.Add(i, corners);
                if (!channels.TryGetValue(mesh, out var uv)) channels.Add(mesh, uv = mesh.uv);
                var failure = AtlasIsland.Split(uv, corners, out var pieces, out bool disconnected);
                split |= disconnected;
                islandFailure ??= failure;
                islands.Add(pieces);
            }
            // The contract follows the entire original alternative set.
            // Dropping an oversized source cannot relax the requirements
            // for its connected peers on a smaller rectangular page.
            if (!split) return rectangle;
            var formats = UnityTextureFormats.Instance;
            var tails = new Dictionary<int, uint?>();
            rectangle = AtlasPlacementPlanner.ExactLayout(formats, rectangle.Key, uses, indices, null, policies, limit, levels);
            rectangleFailure = Validate(rectangle);
            if (islandFailure != null) return rectangle;
            var candidate = AtlasPlacementPlanner.ExactLayout(formats, rectangle.Key, uses, indices, islands, policies, limit, levels);
            if (candidate == null) return rectangle;
            if (rectangleFailure == null && rectangle.RefusedUses.Count == 0 && rectangle.Pages.Count == 1 &&
                AtlasBudget.GroupRetainedBytes(formats, candidate) >= AtlasBudget.GroupRetainedBytes(formats, rectangle))
                return rectangle;
            islandFailure = Validate(candidate);
            if (islandFailure == null) compact = candidate;
            return rectangle;

            string Validate(AtlasGroupPlan plan)
            {
                // Do not acquire a page that the common peak gate will refuse.
                if (AtlasBudget.PredictPeakBytes(formats, plan, uses, levels) > limits.PeakTemporaryBytes) return null;
                foreach (int i in plan.AdmittedUseIndices)
                {
                    var fallback = MaterialKeyWalker.UnmappedFallback(outcomes[i]);
                    if (fallback != null) return "Unverified fallback UV binding: " + fallback + ".";
                }
                foreach (var main in plan.Pages)
                {
                    foreach (var placement in main.Placements)
                    foreach (var i in placement.UseIndices)
                    {
                        var use = uses[i];
                        var mesh = UnityRendererGeometryExtractor.SharedMeshOf(outcomes[i].Renderer);
                        if (mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32)
                            return "Island relocation requires readable float UV0.";
                        var uv = channels[mesh];
                        foreach (int vertex in placement.Island?.Vertices ?? triangles[i])
                        {
                            double x = uv[vertex].x * (double)use.SourceWidth - placement.SourceX + placement.PageX;
                            double y = uv[vertex].y * (double)use.SourceHeight - placement.SourceY + placement.PageY;
                            if ((float)(x / main.Width) * (double)main.Width != x ||
                                (float)(y / main.Height) * (double)main.Height != y)
                                return "UV translation would lose texel precision.";
                        }
                    }
                    var failure = Check(main, "_MainTex");
                    if (failure != null) return failure;
                }
                foreach (var companion in plan.CompanionPages)
                {
                    var failure = Check(companion.Entry, companion.Property);
                    if (failure != null) return failure;
                }
                return null;
            }

            string Check(AtlasPagePlanEntry entry, string property)
            {
                uint? tail = null;
                foreach (var placement in entry.Placements)
                {
                    int id = placement.SourceTextureInstanceId;
                    var texture = (Texture2D)outcomes[placement.UseIndices[0]].Material.GetTexture(property);
                    foreach (int i in placement.UseIndices)
                    {
                        var bounds = placement.Island?.Bounds ?? uses[i].UvRect;
                        if (!AtlasIsland.Covers(bounds, placement, texture.width, texture.height, levels))
                            return property + ": unverified mip transition or oblique footprint.";
                    }
                    if (!tails.TryGetValue(id, out var value))
                    {
                        if (!ReadTail(texture, levels, ref value)) value = null;
                        tails.Add(id, value);
                    }
                    if (!value.HasValue || tail.HasValue && tail != value)
                        return property + ": lower mip samples do not have a verified common tail.";
                    tail = value;
                }
                return null;
            }
        }

        private static bool DifferentSources(CapturedAtlasUse a, CapturedAtlasUse b)
        {
            if (a.SourceTextureInstanceId != b.SourceTextureInstanceId) return true;
            for (int i = 0; i < a.Companions.Count; i++)
                if (a.Companions[i].SourceTextureInstanceId != b.Companions[i].SourceTextureInstanceId) return true;
            return false;
        }

        // Lower mips collapse unrelated islands into the same texels. Only
        // substitute an exact common value, including alpha, through 1x1.
        // Read the effective GPU chain, not an importer approximation.
        internal static bool ReadTail(Texture2D texture, int levels, ref uint? common, AtlasSourceImage copy = null)
        {
            if (!NativePixels.ReadableRgba(texture) || texture.mipmapCount <= levels ||
                texture.streamingMipmaps && texture.loadedMipmapLevel != 0) return false;
            for (int m = copy == null ? levels : 0; m < texture.mipmapCount; m++)
            {
                var request = AsyncGPUReadback.Request(texture, m);
                request.WaitForCompletion();
                if (!request.done || request.hasError || request.layerCount != 1 ||
                    request.width != Math.Max(1, texture.width >> m) ||
                    request.height != Math.Max(1, texture.height >> m)) return false;
                if (m < levels)
                {
                    if (!request.GetData<byte>().AsReadOnlySpan().SequenceEqual(copy.RawLevels[m])) return false;
                    continue;
                }
                var texels = request.GetData<uint>().AsReadOnlySpan();
                if (texels.Length != request.width * request.height) return false;
                uint value = common ?? texels[0];
                foreach (uint pixel in texels) if (pixel != value) return false;
                common = value;
            }
            return true;
        }

        internal static bool VerifyPage(Texture2D page, int levels, uint expected)
        {
            for (int m = levels; m < page.mipmapCount; m++)
                foreach (uint pixel in page.GetPixelData<uint>(m).AsReadOnlySpan())
                    if (pixel != expected) return false;
            return NativePixels.MatchesGpu(page, page.GetRawTextureData<byte>().AsSpan());
        }
    }
}
