using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    internal static class SurfaceImagePlan
    {
        internal static bool TryLayout(IReadOnlyList<SurfaceImageBinding> inputs, int levels, int maximumPageSize,
            bool resample, bool downscale, bool recompress, bool reducedCandidate, bool compressedCandidate,
            out SurfaceImages images, out SurfaceImageRefusal refusal)
        {
            images = null;
            refusal = SurfaceImageRefusal.Grid;
            if (levels < 1 || levels > 14 || inputs.Count == 0 || reducedCandidate && !downscale || compressedCandidate && !recompress)
                return false;
            int members = inputs.Select(b => b.Order).Distinct().Count();
            var result = new List<SurfaceImageBinding>(inputs.Count);
            bool reduced = false, compressed = false;
            foreach (var route in inputs.GroupBy(b => b.Property, StringComparer.Ordinal))
            {
                if (route.Select(b => b.Order).Distinct().Count() != members || route.Count() != members)
                { refusal = SurfaceImageRefusal.MissingBinding; return false; }
                var first = route.First();
                if (route.Any(b => !b.Sampler.Equals(first.Sampler) || b.Owner != first.Owner || b.Streaming != first.Streaming))
                { refusal = SurfaceImageRefusal.Sampler; return false; }
                if (route.Any(b => b.Role != first.Role || b.Srgb != first.Srgb || b.NormalMap != first.NormalMap))
                { refusal = SurfaceImageRefusal.Format; return false; }
                if (route.Any(b => !b.Identity)) { refusal = SurfaceImageRefusal.Coordinates; return false; }
                bool sameGrid = first.Shift >= 0 && route.All(b => b.Shift == first.Shift);
                bool sameFormat = route.All(b => b.Format == first.Format);
                if (sameGrid && sameFormat) { result.AddRange(route); continue; }
                if (first.Role == SurfaceImageRole.Other || first.Role == SurfaceImageRole.Main ||
                    route.Any(b => !b.Limits.Bake || b.Limits.Quality < 1 || b.Limits.Quality > 2 ||
                    b.Streaming && !b.Limits.LoseStreaming)) return false;
                bool normal = first.Role == SurfaceImageRole.Normal;
                if (normal != first.NormalMap || normal && (first.Srgb || !sameFormat ||
                    first.Format != GraphicsFormat.RG_BC5_UNorm && first.Format != GraphicsFormat.RGBA_DXT5_UNorm))
                { refusal = SurfaceImageRefusal.Format; return false; }
                var format = GraphicsFormatUtility.GetGraphicsFormat(TextureFormat.RGBA32, first.Srgb);
                if (compressedCandidate && !normal && route.All(b => b.Limits.Recompress))
                {
                    bool rgb = route.All(b => GraphicsFormatUtility.GetTextureFormat(b.Format) == TextureFormat.DXT1 ||
                        GraphicsFormatUtility.GetTextureFormat(b.Format) == TextureFormat.RGB24);
                    format = GraphicsFormatUtility.GetGraphicsFormat(rgb ? TextureFormat.DXT1 : TextureFormat.DXT5, first.Srgb);
                    compressed = true;
                }
                int block = (GraphicsFormatUtility.IsCompressedFormat(format) ? 4 : 1) << (levels - 1);
                bool Grid(int k) => route.All(b => b.MainWidth <= maximumPageSize && b.MainHeight <= maximumPageSize &&
                    b.MainWidth % (block << k) == 0 && b.MainHeight % (block << k) == 0);
                int shift = -1;
                for (int k = 0; k < 14 && Grid(k); ++k)
                {
                    if (route.Any(b => b.MainWidth >> k < b.Width || b.MainHeight >> k < b.Height)) break;
                    shift = k;
                }
                if (!sameGrid && reducedCandidate && Grid(shift + 1) && route.All(b =>
                    (b.MainWidth >> (shift + 1)) * 2 >= b.Width && (b.MainHeight >> (shift + 1)) * 2 >= b.Height))
                { shift++; reduced = true; }
                if (shift < 0) return false;
                if (sameFormat && !compressedCandidate && route.All(x => x.Shift == shift || x.Shift == shift - 1) &&
                    route.All(x => x.Shift >= 0)) format = first.Format;
                foreach (var b in route)
                {
                    int w = b.MainWidth >> shift, h = b.MainHeight >> shift;
                    bool shrink = w < b.Width || h < b.Height;
                    if (shrink && (!downscale || !b.Limits.Downscale)) return false;
                    int offset = w * 2 == b.Width && h * 2 == b.Height ? 1 : 0;
                    if (b.Mips < levels + offset || (w != b.Width || h != b.Height) && offset == 0 &&
                        (!resample || !b.Limits.Resample)) return false;
                    if (w == b.Width && h == b.Height && format == b.Format) { result.Add(b); continue; }
                    if (b.Sampler.Filter == FilterMode.Point || b.Sampler.AnisoLevel > 1)
                    { refusal = SurfaceImageRefusal.Sampler; return false; }
                    result.Add(b.Destination(SurfaceImageMode.PreparedPage, b.SourceId, shift, format, offset));
                }
            }
            if (reducedCandidate && !reduced || compressedCandidate && !compressed) return false;
            images = new SurfaceImages(result);
            refusal = SurfaceImageRefusal.None;
            return true;
        }
    }
}
