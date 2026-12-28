using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Analysis;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class SurfaceImagePrepareTests
    {
        // --- Falsifier 3: verification must see the stored pixels and every protected source mip. ---
        [Test]
        public void AChangedMaskRequiresRealErrorRoomAndNeverBorrowsAnAlphaAllowance()
        {
            var pixels = Enumerable.Repeat(new Color32(100, 100, 100, 255), 64).ToArray();
            var levels = new[] { new byte[256], new byte[64] };
            var image = new AtlasSourceImage(8, 8, GraphicsFormat.R8G8B8A8_UNorm, 4, levels, pixels);
            bool Convert(float limit)
            {
                System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()).CopyTo(levels[0]);
                System.Array.Copy(levels[0], levels[1], levels[1].Length);
                var b = SurfaceImagePlanTests.Mask(0, 8, 8, 1, limit).Destination(SurfaceImageMode.PreparedPage, -1,
                    0, GraphicsFormat.R8G8B8A8_UNorm);
                return SurfaceImagePrepare.TryPrepare(image, b, 2, out _, out _, out _);
            }
            Assert.That(Convert(0), Is.True);
            pixels[0].r = 104;
            Assert.That(Convert(0), Is.False);
            Assert.That(Convert(.05f), Is.True);
            pixels[0].a = 254;
            Assert.That(Convert(1), Is.False);
        }

        // --- Falsifier 5: selecting an existing mip is not proof that a close-up still samples the same mask. ---
        [Test]
        public void AnExistingMipCannotEraseAZeroMaskDecisionAtMagnification()
        {
            var pixels = Enumerable.Repeat(new Color32(180, 180, 180, 255), 256).ToArray();
            var raw = new[] { new byte[1024], new byte[256], new byte[64] };
            foreach (var level in raw) System.Runtime.InteropServices.MemoryMarshal.AsBytes(pixels.AsSpan()).Slice(0, level.Length).CopyTo(level);
            var b = SurfaceImagePlanTests.Mask(0, 16, 16, 0, 1).Destination(SurfaceImageMode.PreparedPage, -1, 1,
                GraphicsFormat.R8G8B8A8_UNorm, 1);
            var source = new AtlasSourceImage(16, 16, GraphicsFormat.R8G8B8A8_UNorm, 4, raw, pixels);
            Assert.That(SurfaceImagePrepare.TryPrepare(source, b, 2, out _, out _, out _), Is.True);
            pixels[0].r = raw[0][0] = 0;
            Assert.That(SurfaceImagePrepare.TryPrepare(source, b, 2, out _, out _, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo(SurfaceImageRefusal.Precision));
        }
    }
}
