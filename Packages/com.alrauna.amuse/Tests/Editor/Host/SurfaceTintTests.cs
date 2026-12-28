using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class SurfaceTintTests
    {
        private static SurfaceRecipe Recipe(float multiplier, float limit) => new SurfaceRecipe(SurfaceChanges.Tint,
            new Color(multiplier, multiplier, multiplier, 1), limit, 1, "source", default, default, false, true, false, "");

        // --- Falsifier 1: testing only the top level misses quantization to black at mip one. ---
        [Test]
        public void WorstProtectedMipUsesTheMeasuredPerceptualLimit()
        {
            var source = Image(TextureFormat.RGBA32, true, new Color32(0, 0, 0, 255), new Color32(1, 1, 1, 132));
            Assert.That(SurfaceTint.TryBake(source, Recipe(.004f, 4f / 255), false, out var refused, out _), Is.False);
            Assert.That(refused, Is.Null);
            Assert.That(SurfaceTint.TryBake(source, Recipe(.004f, 8f / 255), false, out var baked, out var worst), Is.True);
            Assert.That(worst, Is.InRange(0.024, 0.026));
            Assert.That(baked.RawLevels[1][0], Is.Zero);
            Assert.That(baked.RawLevels[1][3], Is.EqualTo(132));
            Assert.That(source.RawLevels[1][0], Is.EqualTo(1));
        }

        [TestCase(TextureFormat.RGBA32, true, 64)]
        [TestCase(TextureFormat.RGB24, false, 92)]
        [TestCase(TextureFormat.RGBA32, false, 92)]
        public void TransferFunctionPrecedesAndFollowsMultiplication(TextureFormat format, bool linear, int expected)
        {
            var source = Image(format, linear, new Color32(128, 128, 128, 199), new Color32(128, 128, 128, 177));
            Assert.That(SurfaceTint.TryBake(source, Recipe(.5f, .01f), false, out var baked, out _), Is.True);
            Assert.That(baked.Level0[0].r, Is.EqualTo(expected));
            Assert.That(baked.RawLevels[1][0], Is.EqualTo(expected));
            Assert.That(baked.Level0[0].a, Is.EqualTo(source.Level0[0].a));
            Assert.That(source.Level0[0].r, Is.EqualTo(128));
        }

        [TestCase(TextureFormat.DXT1)]
        [TestCase(TextureFormat.DXT5)]
        public void BlockFormatsNeedPermissionAndDecodedAlphaMustMatch(TextureFormat format)
        {
            byte alpha = format == TextureFormat.DXT1 ? (byte)255 : (byte)84;
            var color = new Color32(200, 185, 203, alpha);
            var source = Image(format, true, color, color);
            Assert.That(SurfaceTint.TryBake(source, Recipe(.5f, .05f), false, out _, out _), Is.False);
            Assert.That(SurfaceTint.TryBake(source, Recipe(.5f, .05f), true, out var baked, out _), Is.True);
            Assert.That(baked.Level0[0].a, Is.EqualTo(alpha));
            Assert.That(baked.Level0[0].r, Is.InRange(90, 110));
            Assert.That(baked.Format, Is.EqualTo(source.Format));
        }

        private static AtlasSourceImage Image(TextureFormat format, bool linear, Color32 top, Color32 tail)
        {
            var compressed = format == TextureFormat.DXT1 || format == TextureFormat.DXT5;
            var texture = new Texture2D(8, 8, compressed ? TextureFormat.RGBA32 : format, 2, linear);
            try
            {
                texture.SetPixels32(Enumerable.Repeat(top, 64).ToArray(), 0);
                texture.SetPixels32(Enumerable.Repeat(tail, 16).ToArray(), 1);
                texture.Apply(false);
                if (compressed) EditorUtility.CompressTexture(texture, format, TextureCompressionQuality.Best);
                Assert.That(texture.format, Is.EqualTo(format));
                return new AtlasSourceImage(8, 8, texture.graphicsFormat, 2,
                    new[] { texture.GetPixelData<byte>(0).ToArray(), texture.GetPixelData<byte>(1).ToArray() },
                    texture.GetPixels32());
            }
            finally { Object.DestroyImmediate(texture); }
        }
    }
}
