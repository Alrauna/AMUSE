using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class ParameterPackingTests
    {
        private static ParameterValue Scalar(float x, string name = "_A", float low = 0, float high = 1) =>
            new ParameterValue(new ParameterField(name, min: low, max: high), new Vector4(x, 0, 0, 0));

        private static ParameterLayout Pack(int quality, bool rounded, params ParameterValue[][] rows)
        {
            Assert.That(ParameterPacking.TryPack(rows, quality, rounded, out var layout, out var reason), Is.True, reason.ToString());
            return layout;
        }

        private static ParameterValue[] Tuple(int lanes, float v) => Enumerable.Range(0, lanes)
            .Select(i => Scalar(v, "_F" + i.ToString("D2"))).ToArray();

        [Test]
        public void FourLanesUseEightBytesAndEqualTuplesShareTheirFirstRow()
        {
            var a = Tuple(5, 0);
            var b = Tuple(5, 1);
            b[3] = a[3];
            var layout = Pack(1, false, a, b, a);
            Assert.That(layout.Rows, Is.EqualTo(new[] { 0, 1, 0 }));
            Assert.That(layout.Width, Is.EqualTo(1));
            Assert.That(layout.Height, Is.EqualTo(2));
            Assert.That(layout.Lanes.Select(l => l.Field.Name), Does.Not.Contain("_F03"));
            Assert.That(layout.Payload, Is.EqualTo(new byte[] { 0, 0, 0, 0, 255, 255, 255, 255 }));
            Assert.That(layout.Error, Is.Zero);
        }

        [TestCase(1, 32), TestCase(2, 64)]
        public void ExtraReadsAreBoundedByQuality(int quality, int lanes)
        {
            Assert.That(Pack(quality, false, Tuple(lanes, 0), Tuple(lanes, 1)).Width, Is.EqualTo(lanes / 4));
            Assert.That(ParameterPacking.TryPack(new[] { Tuple(lanes + 1, 0), Tuple(lanes + 1, 1) },
                quality, true, out var layout, out var reason), Is.False);
            Assert.That(layout, Is.Null);
            Assert.That(reason, Is.EqualTo(ParameterRefusal.ReadLimit));
        }

        [Test]
        public void ThirtyTwoUniqueRowsFitButNotThirtyThree()
        {
            var rows = Enumerable.Range(0, 33).Select(i => new[] { Scalar(i / 32f) }).ToArray();
            Assert.That(Pack(1, true, rows.Take(32).ToArray()).Height, Is.EqualTo(32));
            Assert.That(ParameterPacking.TryPack(rows, 2, true, out var layout, out var reason), Is.False);
            Assert.That(layout, Is.Null);
            Assert.That(reason, Is.EqualTo(ParameterRefusal.Address));
        }

        [TestCase(1, true, false), TestCase(2, true, true), TestCase(2, false, false)]
        public void MidpointSelectsTheLeastCostProvenEncoding(int quality, bool rounded, bool narrow)
        {
            var layout = Pack(quality, rounded, Tuple(1, 0), Tuple(1, .5f), Tuple(1, 1));
            Assert.That(layout.Encoding, Is.EqualTo(narrow ? ParameterEncoding.Unorm8 : ParameterEncoding.Half));
            Assert.That(layout.Payload.Count, Is.EqualTo(narrow ? 12 : 24));
            Assert.That(layout.Payload[narrow ? 4 : 9], Is.EqualTo(narrow ? 128 : 56));
            var pixels = NativePixels.FromParameters(layout);
            Assert.That(pixels.TryCreateParameters(out var table), Is.True);
            try
            {
                Assert.That(pixels.MatchesParameters(table), Is.True);
                Assert.That(table.isReadable, Is.False);
                Assert.That(table.isDataSRGB, Is.False);
                Assert.That(table.filterMode, Is.EqualTo(FilterMode.Point));
                Assert.That(table.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
                Assert.That(table.mipmapCount, Is.EqualTo(1));
                Assert.That(table.ignoreMipmapLimit, Is.True);
                table.filterMode = FilterMode.Bilinear;
                Assert.That(pixels.MatchesParameters(table), Is.False);
            }
            finally { Object.DestroyImmediate(table); }
            Assert.That(NativePixels.ParameterStorage(GraphicsFormat.R8_UNorm), Is.False);
        }

        [TestCase(float.NaN), TestCase(float.PositiveInfinity), TestCase(-.1f), TestCase(1.01f), TestCase(0f), TestCase(1f)]
        public void InvalidOrConstantInputsHaveNoOffer(float v)
        {
            var rows = new[] { Tuple(1, v == 1 ? 1 : 0), Tuple(1, v) };
            Assert.That(ParameterPacking.TryPack(rows, 1, true, out var layout, out _), Is.False);
            Assert.That(layout, Is.Null);
        }

        [Test]
        public void ShadowDecisionAndSignArePreservedEvenWhenRoundingIsAllowed()
        {
            ParameterValue[] Shadow(float s) => new[] { Scalar(.5f, "_Shadow2ndReceive"), Scalar(s, "_ShadowReceive") };
            Assert.That(Pack(2, true, Shadow(0), Shadow(.5f), Shadow(1)).Encoding, Is.EqualTo(ParameterEncoding.Half));
            ParameterValue[] Bump(float s) => new[] { Scalar(s, "_BumpScale", -10, 10) };
            Assert.That(Pack(2, true, Bump(-.25f), Bump(0), Bump(.25f)).Encoding, Is.EqualTo(ParameterEncoding.Half));
            // 128/255 is still unequal to the uniform .5. The extra exact .5 row
            // below forces Half, where .50001 would alias that row.
            Assert.That(Pack(2, true, Shadow(0), Shadow(.50001f), Shadow(1)).Encoding,
                Is.EqualTo(ParameterEncoding.Unorm8));
            foreach (var v in new[] { .000001f, .50001f })
            {
                var rows = new[] { Shadow(0), Shadow(.5f), Shadow(v), Shadow(1) };
                Assert.That(ParameterPacking.TryPack(rows, 2, true, out var layout, out var reason), Is.False);
                Assert.That(layout, Is.Null);
                Assert.That(reason, Is.EqualTo(ParameterRefusal.Precision));
            }
        }

        [TestCase(true), TestCase(false)]
        public void PerceptualLimitsProtectDarkColorsAndPartialVectors(bool hdr)
        {
            ParameterValue[] ColorRow(float r) => new[] { new ParameterValue(
                new ParameterField("_Color", ParameterKind.Color, 0, hdr ? 65504 : 1, hdr: hdr), new Vector4(r, 0, 0, .65f)) };
            var result = Pack(2, true, ColorRow(0), ColorRow(.001f), ColorRow(hdr ? 10 : 1));
            Assert.That(result.Lanes.Single().Channel, Is.Zero);
            Assert.That(result.Encoding, Is.EqualTo(ParameterEncoding.Half));
            Assert.That(result.ColorError, Is.LessThanOrEqualTo(2d / 255));
        }

        // --- Falsifier 1: Half readback must check the second half of each texel too. ---
        [Test]
        public void HalfReadbackAcceptsEveryByteAndDetectsTheLastByteChanging()
        {
            var texture = new Texture2D(1, 2, TextureFormat.RGBAHalf, false, true);
            try
            {
                var bytes = new byte[16];
                bytes[15] = 60;
                texture.LoadRawTextureData(bytes);
                texture.Apply(false, true);
                Assert.That(NativePixels.MatchesGpu(texture, bytes), Is.True);
                bytes[15] = 0;
                Assert.That(NativePixels.MatchesGpu(texture, bytes), Is.False);
            }
            finally { Object.DestroyImmediate(texture); }
        }
    }
}
