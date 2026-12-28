using System;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class SurfaceImagePrepare
    {
        internal static bool TryPrepare(AtlasSourceImage source, SurfaceImageBinding binding, int levels,
            out AtlasSourceImage prepared, out double error, out SurfaceImageRefusal refusal)
        {
            prepared = null;
            error = 0;
            refusal = SurfaceImageRefusal.Source;
            int offset = binding.MipOffset;
            if (source == null || levels < 1 || source.Width != binding.Width || source.Height != binding.Height ||
                source.Format != binding.Format || source.MipCount != binding.Mips || source.RawLevels.Count < levels + offset ||
                binding.Mode != SurfaceImageMode.PreparedPage || !binding.Limits.Bake) return false;
            bool normal = binding.Role == SurfaceImageRole.Normal;
            var format = GraphicsFormatUtility.GetTextureFormat(binding.TargetFormat);
            if (normal && (!binding.NormalMap || binding.Srgb || !float.IsFinite(binding.Strength) ||
                source.Format != GraphicsFormat.RG_BC5_UNorm && source.Format != GraphicsFormat.RGBA_DXT5_UNorm) ||
                !SystemInfo.SupportsTextureFormat(format)) { refusal = SurfaceImageRefusal.Format; return false; }
            bool copy = binding.TargetFormat == source.Format && binding.TargetWidth == source.LevelWidth(offset) &&
                binding.TargetHeight == source.LevelHeight(offset);
            var raw = new byte[levels][];
            Level prior = default;
            Color32[] top = null;
            double worst = 0;
            for (int level = 0; level < levels; level++)
            {
                int mip = level + offset;
                int w = source.LevelWidth(mip), h = source.LevelHeight(mip);
                int tw = binding.TargetWidth >> level, th = binding.TargetHeight >> level;
                if (tw < 1 || th < 1 || source.RawLevels[mip].LongLength != AtlasSourceImage.LevelBytes(w, h, source.Format)) return false;
                var input = new Texture2D(w, h, GraphicsFormatUtility.GetTextureFormat(source.Format), false, !binding.Srgb);
                Texture2D output = null;
                try
                {
                    if (input.graphicsFormat != source.Format) return false;
                    input.LoadRawTextureData(source.RawLevels[mip]);
                    var before = input.GetPixels32();
                    if (mip == 0 && !System.Runtime.InteropServices.MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(source.Level0.AsSpan()))) return false;
                    bool ag = normal && source.Format == GraphicsFormat.RGBA_DXT5_UNorm;
                    if (normal && Array.Exists(before, c => ag ? c.r != 255 : c.a != 255)) return false;
                    if (copy)
                    {
                        raw[level] = source.RawLevels[mip];
                        if (level == 0) top = before;
                        continue;
                    }
                    var src = new Grid(w, h, before, binding);
                    var pixels = new Color32[tw * th];
                    for (int y = 0; y < th; y++)
                    for (int x = 0; x < tw; x++)
                    {
                        var c = src.Filter(x, y, tw, th, normal);
                        if (normal)
                        {
                            var n = new Vector3(c.r, c.g, c.b);
                            if (!(n.sqrMagnitude > 0) || !float.IsFinite(n.sqrMagnitude)) return false;
                            n.Normalize();
                            c = new Color(ag ? 1 : n.x * .5f + .5f, n.y * .5f + .5f, 1, ag ? n.x * .5f + .5f : 1);
                        }
                        pixels[y * tw + x] = new Color32(SurfaceTint.Encode(c.r, !binding.Srgb), SurfaceTint.Encode(c.g, !binding.Srgb),
                            SurfaceTint.Encode(c.b, !binding.Srgb), SurfaceTint.Encode(c.a, true));
                    }
                    output = new Texture2D(tw, th, TextureFormat.RGBA32, false, !binding.Srgb);
                    output.SetPixels32(pixels);
                    output.Apply(false);
                    if (format != TextureFormat.RGBA32)
                    {
                        if (!binding.Limits.Recompress || format != TextureFormat.DXT1 && format != TextureFormat.DXT5) return false;
                        EditorUtility.CompressTexture(output, format, TextureCompressionQuality.Best);
                        output.Apply(false);
                    }
                    if (output.graphicsFormat != binding.TargetFormat || output.mipmapCount != 1) return false;
                    raw[level] = output.GetRawTextureData();
                    if (raw[level].LongLength != AtlasSourceImage.LevelBytes(tw, th, binding.TargetFormat)) return false;
                    var after = output.GetPixels32();
                    if (level == 0) top = after;
                    var current = new Level(src, new Grid(tw, th, after, binding));
                    if (!Verify(current, prior, level != 0, binding, ref worst))
                    { refusal = SurfaceImageRefusal.Precision; return false; }
                    prior = current;
                }
                finally
                {
                    if (output != null) Object.DestroyImmediate(output);
                    Object.DestroyImmediate(input);
                }
            }
            if (offset != 0)
            {
                // Negative LOD clamps to level zero, not to the first footprint shared by the two chains.
                var magnified = new Level(new Grid(source.Width, source.Height, source.Level0, binding),
                    new Grid(binding.TargetWidth, binding.TargetHeight, top, binding));
                if (!Verify(magnified, default, false, binding, ref worst))
                { refusal = SurfaceImageRefusal.Precision; return false; }
            }
            prepared = new AtlasSourceImage(binding.TargetWidth, binding.TargetHeight, binding.TargetFormat, levels, raw, top);
            refusal = SurfaceImageRefusal.None;
            error = worst;
            return true;
        }

        private readonly struct Grid
        {
            internal readonly int W, H;
            private readonly Color32[] pixels;
            private readonly SurfaceImageBinding binding;
            internal Grid(int w, int h, Color32[] data, SurfaceImageBinding image)
            { W = w; H = h; pixels = data; binding = image; }

            private static int Tap(int i, int length, TextureWrapMode wrap) => wrap == TextureWrapMode.Repeat
                ? (i % length + length) % length : Mathf.Clamp(i, 0, length - 1);

            private Color Read(int x, int y) => SurfaceTint.Decode(pixels[Tap(y, H, binding.Sampler.WrapV) * W +
                Tap(x, W, binding.Sampler.WrapU)], !binding.Srgb);

            internal Color Sample(float u, float v)
            {
                float x = u * W - .5f, y = v * H - .5f;
                int i = Mathf.FloorToInt(x), j = Mathf.FloorToInt(y);
                return Color.LerpUnclamped(Color.LerpUnclamped(Read(i, j), Read(i + 1, j), x - i),
                    Color.LerpUnclamped(Read(i, j + 1), Read(i + 1, j + 1), x - i), y - j);
            }

            // A one-texel box interpolates between adjacent centers. A wider box integrates covered areas.
            internal Color Filter(int x, int y, int width, int height, bool normal)
            {
                float dx = (float)W / width, dy = (float)H / height;
                float cx = (x + .5f) * dx, cy = (y + .5f) * dy;
                dx = Mathf.Max(1, dx); dy = Mathf.Max(1, dy);
                float l = cx - dx / 2, r = cx + dx / 2, b = cy - dy / 2, t = cy + dy / 2;
                Color sum = default;
                for (int j = Mathf.FloorToInt(b); j < t; ++j)
                for (int i = Mathf.FloorToInt(l); i < r; ++i)
                {
                    var c = Read(i, j);
                    if (normal)
                    {
                        var n = Unpack(c, 1);
                        c = new Color(n.x, n.y, n.z, 1);
                    }
                    sum += c * ((Mathf.Min(i + 1, r) - Mathf.Max(i, l)) * (Mathf.Min(j + 1, t) - Mathf.Max(j, b)));
                }
                return sum / (dx * dy);
            }
        }

        private readonly struct Level
        {
            internal readonly Grid Before, After;
            internal Level(Grid before, Grid after) { Before = before; After = after; }
        }

        private static Vector3 Unpack(Color c, float scale)
        {
            float x = (c.r * c.a * 2 - 1) * scale, y = (c.g * 2 - 1) * scale;
            return new Vector3(x, y, Mathf.Sqrt(Mathf.Max(0, 1 - x * x - y * y)));
        }

        private static bool Verify(Level level, Level previous, bool hasPrevious, SurfaceImageBinding b, ref double worst)
        {
            float lod = Mathf.Log(Mathf.Max((float)level.After.W / level.Before.W, (float)level.After.H / level.Before.H), 2);
            for (int grid = 0; grid < 2; grid++)
            {
                var g = grid == 0 ? level.Before : level.After;
                if (grid == 1 && g.W == level.Before.W && g.H == level.Before.H) break;
                for (int j = 0; j <= 2 * g.H; j++)
                for (int i = 0; i <= 2 * g.W; i++)
                {
                    float u = (float)i / (2 * g.W), v = (float)j / (2 * g.H);
                    var a = level.Before.Sample(u, v);
                    var z = level.After.Sample(u, v);
                    if (!Measure(a, z, b, ref worst)) return false;
                    if (!hasPrevious) continue;
                    var x = previous.Before.Sample(u, v);
                    var y = previous.After.Sample(u, v);
                    if (lod != 0 && (!Measure(Color.Lerp(x, a, 1 - lod), z, b, ref worst) ||
                        !Measure(x, Color.Lerp(y, z, lod), b, ref worst))) return false;
                    if (b.Sampler.Filter == FilterMode.Trilinear &&
                        !Measure(Color.Lerp(x, a, .5f), Color.Lerp(y, z, .5f + lod), b, ref worst)) return false;
                }
            }
            return true;
        }

        private static bool Measure(Color a, Color z, SurfaceImageBinding b, ref double worst)
        {
            var e = new SemanticError();
            var limits = b.Limits;
            if (b.Role == SurfaceImageRole.Normal)
            {
                e.Normal(Unpack(a, 1), Unpack(z, 1), limits.Degrees);
                worst = Math.Max(worst, e.Spent);
                if (!e.Fits) return false;
                e = default;
                e.Normal(Unpack(a, b.Strength), Unpack(z, b.Strength), limits.Degrees);
            }
            else if (a.a != z.a) return false;
            else if (b.Role == SurfaceImageRole.Emission) e.Hdr(a, z, limits.Intensity, limits.Chroma);
            else if (b.Role == SurfaceImageRole.Backlight) e.Display(a, z, limits.Display);
            else for (int i = 0; i < 4; ++i)
            {
                if ((a[i] == 0) != (z[i] == 0) || (a[i] == 1) != (z[i] == 1)) return false;
                e.Scalar(a[i], z[i], limits.Mask);
            }
            worst = Math.Max(worst, e.Spent);
            return e.Fits;
        }
    }
}
