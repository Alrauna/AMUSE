using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal readonly struct NativeTextureOptions
    {
        internal readonly bool Resample, Downscale, Recompress, StreamingLoss;
        internal readonly long Texels, Bytes;

        internal NativeTextureOptions(bool resample, bool downscale, bool recompress, bool streamingLoss,
            long texels = 128L * 1024 * 1024, long bytes = 192L * 1024 * 1024)
        {
            if (texels < 0 || bytes < 0) throw new ArgumentOutOfRangeException();
            Texels = texels;
            Bytes = bytes;
            Resample = resample;
            Downscale = downscale;
            Recompress = recompress;
            StreamingLoss = streamingLoss;
        }
    }

    [Flags]
    internal enum NativeTransform { Fold = 0, Resample = 1, Downscale = 2, Compress = 4 }

    // One original's measured contribution to a shared texture. Do not retain
    // its full source chain. Validation reacquires and remeasures before writing.
    internal readonly struct NativeTextureBake
    {
        internal readonly NativeTransform Transform;
        internal readonly SemanticError Charge;
        internal readonly string Origin;
        internal readonly bool Streaming;
        private readonly Hash128 original;
        private readonly NativePixels.Settings layout;
        private readonly float limit;
        private readonly Color multiplier;
        internal bool Reuse => Transform == NativeTransform.Fold && multiplier.Equals(Color.white) && !Streaming;

        private NativeTextureBake(NativeTextureSource source, Color color, NativeTransform transform,
            SemanticError charge, float tolerance)
        {
            original = source.Fingerprint;
            layout = source.Layout;
            Origin = source.Origin;
            Streaming = source.Streaming;
            multiplier = color;
            Transform = transform;
            Charge = charge;
            limit = tolerance;
        }

        internal static IEnumerable<NativeTransform> Alternatives(NativeTextureOptions options)
        {
            yield return NativeTransform.Fold;
            if (options.Recompress) yield return NativeTransform.Compress;
            if (options.Downscale)
            {
                yield return NativeTransform.Downscale;
                if (options.Recompress) yield return NativeTransform.Downscale | NativeTransform.Compress;
            }
            if (!options.Resample) yield break;
            yield return NativeTransform.Resample;
            if (options.Recompress) yield return NativeTransform.Resample | NativeTransform.Compress;
            if (!options.Downscale) yield break;
            yield return NativeTransform.Resample | NativeTransform.Downscale;
            if (options.Recompress) yield return NativeTransform.Resample | NativeTransform.Downscale | NativeTransform.Compress;
        }

        internal static NativeTextureRefusal TryBuild(NativeTextureSource source, Color color, bool mask,
            NativeTransform transform, float tolerance, out NativeTextureBake evidence, out NativePixels output)
        {
            evidence = default;
            output = null;
            if (color.a != 1 || (color.r != 0 && color.r != 1) || (color.g != 0 && color.g != 1) ||
                (color.b != 0 && color.b != 1) || mask && (color.g != 1 || color.b != 1))
                throw new InvalidOperationException("The reviewed bake requires a binary multiplier.");
            var image = source.Layout.Image;
            bool reduce = (transform & NativeTransform.Downscale) != 0;
            bool filter = (transform & NativeTransform.Resample) != 0;
            bool compress = (transform & NativeTransform.Compress) != 0;
            int width = image.Width, height = image.Height, mips = image.Mips;
            if ((reduce || filter) && (!Mathf.IsPowerOfTwo(width) || !Mathf.IsPowerOfTwo(height) ||
                width < 2 || height < 2 || filter && (image.Srgb || !reduce && mips == 1)))
                return NativeTextureRefusal.UnsupportedGrid;
            if (reduce)
            {
                if (mips == 1 && !filter) return NativeTextureRefusal.RequiresResampling;
                width /= 2;
                height /= 2;
                mips = Math.Max(1, mips - 1);
            }
            if (compress && (image.Srgb || width % 4 != 0 || height % 4 != 0))
                return NativeTextureRefusal.UnsupportedFormat;
            if (!compress && image.Format == GraphicsFormat.R8G8B8_UNorm) return NativeTextureRefusal.RequiresRecompression;
            if (GraphicsFormatUtility.IsCompressedFormat(image.Format) && !compress)
            {
                if (source.Blocks == null || !color.Equals(Color.white) || filter)
                    return NativeTextureRefusal.RequiresRecompression;
                if (!reduce) output = source.Blocks;
                else
                {
                    if (width % 4 != 0 || height % 4 != 0) return NativeTextureRefusal.UnsupportedGrid;
                    int size = (int)UnityTextureFormats.Instance.TextureBytes(width, height, image.Format, mips);
                    output = new NativePixels(new NativePixels.Settings(source.Layout, width, height, mips, image.Format),
                        source.Blocks.Data.Slice(source.Blocks.Data.Length - size).ToArray());
                }
                var copied = source.Rgba.Slice(reduce ? image.Width * image.Height * 4 : 0);
                var reason = Measure(source, color, mask, reduce, copied, tolerance, out var exact);
                if (reason != NativeTextureRefusal.None) { output = null; return reason; }
                evidence = new NativeTextureBake(source, color, transform, exact, tolerance);
                return NativeTextureRefusal.None;
            }

            var format = image.Srgb ? GraphicsFormat.R8G8B8A8_SRGB : GraphicsFormat.R8G8B8A8_UNorm;
            var pixels = new byte[checked((int)UnityTextureFormats.Instance.TextureBytes(width, height, format, mips))];
            if (filter) Resample(source, pixels, reduce, mips);
            else source.Rgba.Slice(reduce ? image.Width * image.Height * 4 : 0).CopyTo(pixels);
            var rgba = MemoryMarshal.Cast<byte, Color32>(pixels.AsSpan());
            bool opaque = true;
            for (int i = 0; i < rgba.Length; i++)
            {
                if (!NativeMath.TryBake(rgba[i], color, image.Srgb, out rgba[i]))
                    throw new InvalidOperationException("The reviewed bake requires a binary multiplier.");
                opaque &= rgba[i].a == 255;
            }
            byte[] encoded = pixels;
            if (compress)
            {
                var encoding = opaque ? TextureFormat.DXT1 : TextureFormat.DXT5;
                if (!SystemInfo.SupportsTextureFormat(encoding)) return NativeTextureRefusal.UnsupportedFormat;
                var scratch = new Texture2D(width, height, TextureFormat.RGBA32, mips, true);
                try
                {
                    scratch.LoadRawTextureData(pixels);
                    scratch.Apply(false);
                    EditorUtility.CompressTexture(scratch, encoding, TextureCompressionQuality.Best);
                    scratch.Apply(false);
                    if (scratch.format != encoding || scratch.width != width || scratch.height != height ||
                        scratch.mipmapCount != mips || !NativeTextureSource.DecodeLinear(scratch, pixels))
                        return NativeTextureRefusal.EncodeFailed;
                    format = scratch.graphicsFormat;
                    encoded = scratch.GetRawTextureData();
                    if (encoded.LongLength != UnityTextureFormats.Instance.TextureBytes(width, height, format, mips))
                        return NativeTextureRefusal.EncodeFailed;
                }
                finally { UnityEngine.Object.DestroyImmediate(scratch); }
            }
            var refusal = Measure(source, color, mask, reduce, pixels, tolerance, out var charge);
            if (refusal != NativeTextureRefusal.None) return refusal;
            output = new NativePixels(new NativePixels.Settings(source.Layout, width, height, mips, format), encoded);
            evidence = new NativeTextureBake(source, color, transform, charge, tolerance);
            return NativeTextureRefusal.None;
        }

        // Each linear box is integrated directly from the finest effective level.
        // Round once per output sample, never once per intermediate mip.
        private static void Resample(NativeTextureSource source, Span<byte> output, bool reduce, int mips)
        {
            int w = source.Layout.Image.Width, h = source.Layout.Image.Height;
            var input = source.Rgba;
            int offset = 0;
            for (int level = 0; level < mips; level++)
            {
                int step = 1 << (level + (reduce ? 1 : 0));
                int dx = Math.Min(w, step), dy = Math.Min(h, step), count = dx * dy;
                for (int y = 0; y < h; y += dy)
                for (int x = 0; x < w; x += dx)
                {
                    long r = 0, g = 0, b = 0, a = 0;
                    for (int j = y; j < y + dy; j++)
                    for (int i = x; i < x + dx; i++)
                    {
                        int p = (j * w + i) * 4;
                        r += input[p]; g += input[p + 1]; b += input[p + 2]; a += input[p + 3];
                    }
                    output[offset++] = (byte)((r + count / 2) / count);
                    output[offset++] = (byte)((g + count / 2) / count);
                    output[offset++] = (byte)((b + count / 2) / count);
                    output[offset++] = (byte)((a + count / 2) / count);
                }
            }
        }

        internal bool Reproduce(NativeTextureSource source, bool mask, NativePixels candidate) =>
            source.Streaming == Streaming && layout.Matches(source.Layout) && source.Fingerprint == original &&
            TryBuild(source, multiplier, mask, Transform, limit, out _, out var pixels) == NativeTextureRefusal.None &&
            candidate.SameOutput(pixels);

        internal bool Revalidate(NativeTextureSource source, bool mask, ReadOnlySpan<byte> final)
        {
            if (source.Streaming != Streaming || !layout.Matches(source.Layout) || source.Fingerprint != original)
                return false;
            return Measure(source, multiplier, mask, (Transform & NativeTransform.Downscale) != 0,
                final, limit, out var measured) == NativeTextureRefusal.None && measured.Spent == Charge.Spent;
        }

        // Equal grids have the same interpolation weights, including wrapping,
        // mip transitions and anisotropy. Bound scalar error per texel. A size
        // change also changes LOD: bound every possible pair of filtered samples
        // by the full-chain extrema. Nonlinear display distance is only allowed
        // for a constant response. Other channels and alpha always stay exact.
        private static NativeTextureRefusal Measure(NativeTextureSource source, Color color, bool mask, bool reduce,
            ReadOnlySpan<byte> decoded, float limit, out SemanticError worst)
        {
            worst = default;
            var original = MemoryMarshal.Cast<byte, Color32>(source.Rgba);
            var output = MemoryMarshal.Cast<byte, Color32>(decoded);
            var image = source.Layout.Image;
            var distribution = new ErrorDistribution();
            byte low = 255, high = 0;
            if (reduce)
            {
                foreach (var p in output)
                {
                    if (p.a != output[0].a) return NativeTextureRefusal.ChangedAlpha;
                    if (p.g != output[0].g || p.b != output[0].b || !mask && p.r != output[0].r)
                        return NativeTextureRefusal.UnverifiedFiltering;
                    low = Math.Min(low, p.r);
                    high = Math.Max(high, p.r);
                }
            }
            var first = original[0];
            bool uniform = true, different = false;
            int offset = 0;
            for (int mip = 0; mip < image.Mips; mip++)
            {
                int width = Math.Max(1, image.Width >> mip), height = Math.Max(1, image.Height >> mip);
                int end = offset + width * height;
                for (; offset < end; offset++)
                {
                    var input = original[offset];
                    if (color.r == 0) input.r = 0;
                    if (color.g == 0) input.g = 0;
                    if (color.b == 0) input.b = 0;
                    if (offset == 0) first = input;
                    var result = output[reduce ? 0 : offset];
                    if (input.a != result.a) return NativeTextureRefusal.ChangedAlpha;
                    if (mask)
                    {
                        if (input.g != result.g || input.b != result.b) return NativeTextureRefusal.UnverifiedFiltering;
                        int delta = reduce ? Math.Max(Math.Abs(input.r - low), Math.Abs(input.r - high)) : Math.Abs(input.r - result.r);
                        if (delta != 0 && image.Srgb) return NativeTextureRefusal.UnverifiedFiltering;
                        var error = new SemanticError();
                        error.Scalar(0, delta / 255d, limit);
                        if (!error.Fits) return NativeTextureRefusal.CumulativeLimit;
                        distribution.Sample(error);
                        if (error.Spent > worst.Spent) worst = error;
                    }
                    else
                    {
                        uniform &= Same(input, first) && Same(result, output[0]);
                        different |= !Same(input, result);
                        if (different && (!uniform || image.Srgb)) return NativeTextureRefusal.UnverifiedFiltering;
                    }
                }
                distribution.EndRegion();
            }
            if (different)
            {
                worst.Display(first, output[0], limit);
                distribution.Sample(worst);
            }
            return worst.Spent == 0 || distribution.Accepts(1, 1, 1) ? NativeTextureRefusal.None : NativeTextureRefusal.CumulativeLimit;
        }

        private static bool Same(Color32 a, Color32 b) =>
            a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;
    }
}
