using System;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class SurfaceTint
    {
        internal static bool TryBake(AtlasSourceImage source, SurfaceRecipe recipe, bool allowRecompression,
            out AtlasSourceImage baked, out double worstError)
        {
            baked = null;
            worstError = 0;
            var format = GraphicsFormatUtility.GetTextureFormat(source.Format);
            bool compressed = format == TextureFormat.DXT1 || format == TextureFormat.DXT5;
            if (!recipe.Tint || !(recipe.RgbLimit > 0 && recipe.RgbLimit <= 1) ||
                QualitySettings.activeColorSpace != ColorSpace.Linear || !Valid(recipe.OriginalTint) ||
                (compressed ? !allowRecompression : format != TextureFormat.RGBA32 && format != TextureFormat.RGB24) ||
                !SystemInfo.SupportsTextureFormat(format)) return false;
            bool linear = !GraphicsFormatUtility.IsSRGBFormat(source.Format);
            var raw = new byte[source.RawLevels.Count][];
            Color32[] top = null;
            Level previous = default;
            var tint = recipe.OriginalTint;
            for (int mip = 0; mip < raw.Length; mip++)
            {
                int w = source.LevelWidth(mip), h = source.LevelHeight(mip);
                if (compressed && (w % 4 != 0 || h % 4 != 0) ||
                    source.RawLevels[mip].LongLength != AtlasSourceImage.LevelBytes(w, h, source.Format)) return false;
                var input = new Texture2D(w, h, format, false, linear);
                var output = new Texture2D(w, h, compressed ? TextureFormat.RGBA32 : format, false, linear);
                try
                {
                    if (input.graphicsFormat != source.Format) return false;
                    input.LoadRawTextureData(source.RawLevels[mip]);
                    var before = input.GetPixels32();
                    if (mip == 0 && !System.Runtime.InteropServices.MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(source.Level0.AsSpan()))) return false;
                    var pixels = new Color32[before.Length];
                    for (int i = 0; i < before.Length; ++i)
                    {
                        var c = Decode(before[i], linear);
                        pixels[i] = new Color32(Encode(c.r * tint.r, linear), Encode(c.g * tint.g, linear),
                            Encode(c.b * tint.b, linear), before[i].a);
                    }
                    output.SetPixels32(pixels);
                    output.Apply(false);
                    if (compressed)
                    {
                        EditorUtility.CompressTexture(output, format, TextureCompressionQuality.Best);
                        output.Apply(false);
                    }
                    if (output.graphicsFormat != source.Format || output.mipmapCount != 1 ||
                        output.width != w || output.height != h) return false;
                    raw[mip] = output.GetRawTextureData();
                    if (raw[mip].Length != source.RawLevels[mip].Length) return false;
                    input.LoadRawTextureData(raw[mip]);
                    var after = input.GetPixels32();
                    if (mip == 0) top = after;
                    var level = new Level(w, h, before, after, linear);
                    if (!Verify(level, previous, recipe, ref worstError)) return false;
                    previous = level;
                }
                finally
                {
                    Object.DestroyImmediate(output);
                    Object.DestroyImmediate(input);
                }
            }
            baked = new AtlasSourceImage(source.Width, source.Height, source.Format, source.MipCount, raw, top);
            return true;
        }

        private static bool Valid(Color c) => c.r >= 0 && c.g >= 0 && c.b >= 0 && c.r <= 1 && c.g <= 1 && c.b <= 1;

        internal static byte Encode(float x, bool linear)
        {
            if (!linear) x = x <= .0031308f ? 12.92f * x : 1.055f * Mathf.Pow(x, 1f / 2.4f) - .055f;
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(x) * 255);
        }

        internal static Color Decode(Color32 pixel, bool linear)
        {
            Color c = pixel;
            return linear ? c : c.linear;
        }

        private readonly struct Level
        {
            internal readonly int Width, Height;
            internal readonly Color32[] Before, After;
            private readonly bool linear;
            internal Level(int w, int h, Color32[] before, Color32[] after, bool linear)
            {
                Width = w;
                Height = h;
                Before = before;
                After = after;
                this.linear = linear;
            }

            internal Color Sample(Color32[] data, int x, int y, bool horizontal, bool vertical)
            {
                int i = y * Width + x;
                Color value = Decode(data[i], linear);
                if (horizontal) value = (value + Decode(data[i + 1], linear)) * .5f;
                if (!vertical) return value;
                Color next = Decode(data[i + Width], linear);
                if (horizontal) next = (next + Decode(data[i + Width + 1], linear)) * .5f;
                return (value + next) * .5f;
            }
        }

        // Texel centers, edge midpoints and bilinear centers. At the same UV,
        // a lower-level texel center is a higher-level bilinear center.
        private static bool Verify(Level level, Level previous, SurfaceRecipe recipe, ref double worst)
        {
            for (int y = 0; y < 2 * level.Height - 1; y++)
            for (int x = 0; x < 2 * level.Width - 1; x++)
            {
                bool h = (x & 1) != 0, v = (y & 1) != 0;
                var a = level.Sample(level.Before, x / 2, y / 2, h, v);
                var b = level.Sample(level.After, x / 2, y / 2, h, v);
                if (a.a != b.a || !Measure(a, b, recipe, ref worst)) return false;
                if (previous.Width == 0) continue;
                bool dx = previous.Width > 1, dy = previous.Height > 1;
                a = (a + previous.Sample(previous.Before, x, y, dx, dy)) * .5f;
                b = (b + previous.Sample(previous.After, x, y, dx, dy)) * .5f;
                if (!Measure(a, b, recipe, ref worst)) return false;
            }
            return true;
        }

        private static bool Measure(Color a, Color b, SurfaceRecipe recipe, ref double worst)
        {
            var tint = recipe.OriginalTint;
            tint.a = 1;
            if (!Check(a * tint, b, ref worst)) return false;
            if (recipe.Untagged && !Check(a, b, ref worst)) return false;
            if (recipe.ToneCorrection && !Check(Tone(a) * tint, Tone(b), ref worst)) return false;
            if (recipe.Poiyomi)
            {
                // POI_SAFE_RGB0 is added independently of the themed base color.
                var source = a * tint + a * .0001f;
                var result = b + b * .0001f;
                if (!Check(source, result, ref worst)) return false;
            }
            return worst <= recipe.RgbLimit;
        }

        private static bool Check(Color a, Color b, ref double worst)
        {
            var error = new SemanticError();
            error.Display(a, b, 1);
            worst = Math.Max(worst, error.Spent);
            return error.Fits;
        }

        // Reviewed neutral lilToneCorrection: the epsilon and branch ties
        // matter for dark colors, even with nominally identity HSVG.
        private static Color Tone(Color c)
        {
            float p = Mathf.Max(c.b, c.g), low = Mathf.Min(c.b, c.g);
            float high = Mathf.Max(p, c.r), other = Mathf.Min(p, c.r);
            float sector = p > c.r ? (c.b > c.g ? 2f / 3 : -1f / 3) : (c.b > c.g ? -1 : 0);
            float d = high - Mathf.Min(other, low);
            float hue = Mathf.Abs(sector + (other - low) / (6 * d + 1e-10f));
            float chroma = high * Mathf.Clamp01(d / (high + 1e-10f));
            float Channel(float shift) => high - chroma + chroma *
                Mathf.Clamp01(Mathf.Abs((hue + shift - Mathf.Floor(hue + shift)) * 6 - 3) - 1);
            return new Color(Channel(1), Channel(2f / 3), Channel(1f / 3), c.a);
        }
    }
}
