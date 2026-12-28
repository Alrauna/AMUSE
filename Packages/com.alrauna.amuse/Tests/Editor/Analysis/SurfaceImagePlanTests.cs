using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Evidence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class SurfaceImagePlanTests
    {
        internal static SurfaceImageBinding Mask(int order, int w, int h, int shift, float limit = 0,
            GraphicsFormat format = GraphicsFormat.R8G8B8A8_UNorm, int aniso = 0, bool streaming = false)
        {
            var c = new CapturedAtlasCompanion("_MatCapBlendMask", order + 1, format, w, h, 4,
                new AtlasSamplerFacts(FilterMode.Bilinear, UnityEngine.TextureWrapMode.Repeat, UnityEngine.TextureWrapMode.Clamp, aniso, 0), shift);
            return new SurfaceImageBinding(order, 16, 16, c, SurfaceImageRole.MatCapBlend, SurfaceSampler.Main,
                new Vector4(1, 1, 0, 0), streaming, false, 1, true,
                new SurfaceImageLimits(2, true, true, true, true, false, limit, 0, 0, 0, 0));
        }

        // --- Falsifier 2: a group cannot choose a different companion grid per member. ---
        [Test]
        public void TheCommonGridPreservesBothInputsUnlessReductionWasGranted()
        {
            var pair = new[] { Mask(0, 8, 8, 1), Mask(1, 16, 16, 0) };
            bool Plan(bool resize, bool shrink, out SurfaceImages result) =>
                SurfaceImagePlan.TryLayout(pair, 2, 64, resize, shrink, false, shrink, false, out result, out _);
            Assert.That(Plan(false, false, out _), Is.False);
            Assert.That(Plan(true, false, out var full), Is.True);
            Assert.That(full.Bindings.Select(b => b.TargetWidth), Is.EqualTo(new[] { 16, 16 }));
            Assert.That(Plan(false, true, out var small), Is.True);
            Assert.That(small.Bindings.Select(b => b.TargetWidth), Is.EqualTo(new[] { 8, 8 }));
            Assert.That(small.Bindings[1].MipOffset, Is.EqualTo(1));
            pair[0] = Mask(0, 8, 4, -1);
            Assert.That(Plan(false, true, out _), Is.False);
            Assert.That(Plan(true, false, out _), Is.True);
            pair[0] = Mask(0, 8, 8, 1, aniso: 2);
            Assert.That(Plan(true, false, out _), Is.False);
            pair[0] = Mask(0, 8, 8, 1, streaming: true);
            Assert.That(Plan(true, false, out _), Is.False);
            pair[0] = Mask(0, 8, 8, 1, format: GraphicsFormat.R8G8B8A8_SRGB);
            Assert.That(Plan(true, false, out _), Is.False);
        }

        [TestCase(1, 3, true), TestCase(1, 4, false), TestCase(2, 5, true), TestCase(2, 6, false)]
        public void TheSampleLimitCountsAdditionalImagesNotSettingsRows(int quality, int count, bool accepted)
        {
            var orders = Enumerable.Range(0, count).ToArray();
            var bindings = orders.Select(i => Mask(i, 16, 16, 0)).ToList();
            var options = Alrauna.Amuse.Editor.Host.SurfaceImageCapture.Alternatives(bindings, orders, true, true,
                false, 2, 64, quality, 0).ToList();
            Assert.That(options.Any(), Is.EqualTo(accepted));
            if (accepted) Assert.That(options.Single().ExtraReads, Is.EqualTo(count - 1));
        }

        [Test]
        public void AThirdPartMayReuseAnOriginalWithoutSpendingAnExtraRead()
        {
            var inputs = new[] { Mask(0, 16, 16, 0), Mask(1, 16, 16, 0), Mask(2, 16, 16, 0) };
            var c = new CapturedAtlasCompanion("_MatCapBlendMask", 1, inputs[0].Format, 16, 16, 4, inputs[0].Sampler, 0);
            inputs[2] = new SurfaceImageBinding(2, 16, 16, c, SurfaceImageRole.MatCapBlend, SurfaceSampler.Main,
                inputs[0].Transform, false, false, 1, true, inputs[0].Limits);
            var result = Alrauna.Amuse.Editor.Host.SurfaceImageCapture.Alternatives(inputs.ToList(), new[] { 0, 1, 2 },
                true, true, false, 2, 64, 1, 0).Single();
            Assert.That(result.ExtraReads, Is.EqualTo(1));
        }

        [Test]
        public void MixedCompressedAndRawMembersHaveOneVerifiedDestinationFormat()
        {
            var route = new[] { Mask(0, 16, 16, 0), Mask(1, 16, 16, 0, format: GraphicsFormatUtility.GetGraphicsFormat(TextureFormat.DXT1, false)),
                Mask(2, 16, 16, 0, format: GraphicsFormat.RGBA_DXT5_UNorm) };
            bool Layout(bool permit, bool compress, out SurfaceImages images) => SurfaceImagePlan.TryLayout(route,
                2, 64, false, false, permit, false, compress, out images, out _);
            Assert.That(Layout(false, false, out var exact), Is.True);
            Assert.That(exact.Bindings.Select(b => b.TargetFormat), Is.All.EqualTo(GraphicsFormat.R8G8B8A8_UNorm));
            Assert.That(Layout(false, true, out _), Is.False);
            Assert.That(Layout(true, true, out var compressed), Is.True);
            Assert.That(compressed.Bindings.Select(b => b.TargetFormat), Is.All.EqualTo(GraphicsFormat.RGBA_DXT5_UNorm));
        }
    }
}
