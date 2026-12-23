using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Evidence;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Builds the source-image route's alpha chain under an alpha policy.
    /// The builder averages every texel of a block. That plain average is
    /// what the imported mip chain stores, so both capture routes resolve
    /// each level against the same effective content. The builder
    /// publishes the policy verdict of the average: a block at or above
    /// the opaque bound stores 255, a block whose sum stays at or below
    /// (noise bound - 1) per texel carries the erased flag, and the rest
    /// store 0. The erase rule is conservative under store rounding: a
    /// block whose rounded-up average reaches the bound stays a live
    /// witness. All comparisons are exact integers. No float crosses a
    /// verdict.
    /// </summary>
    internal static class SourceImageMaskedChain
    {
        /// <summary>
        /// Reconstructs the decoded byte from an RGBA32 sample. The
        /// decode stored byte divided by 255 as the nearest float, so
        /// the rounded product returns every byte exactly; the test
        /// pins all 256 values.
        /// </summary>
        internal static byte DecodeByte(float sample)
        {
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(sample) * 255f);
        }

        internal static AlphaTextureData[] Build(
            IReadOnlyList<byte> mipZeroBytes,
            int width,
            int height,
            int mipCount,
            AlphaPolicyBounds bounds)
        {
            var levels = new AlphaTextureData[mipCount];
            var levelWidth = width;
            var levelHeight = height;
            for (var mip = 0; mip < mipCount; mip++)
            {
                var flags = new byte[levelWidth * levelHeight];
                for (var by = 0; by < levelHeight; by++)
                {
                    // Exact half-open source partition: block (bx, by)
                    // covers x in [bx * width / levelWidth,
                    // (bx + 1) * width / levelWidth). Integer bounds
                    // never drop a source texel and never double-count
                    // one, so odd sizes partition cleanly.
                    var sourceTop = by * height / levelHeight;
                    var sourceBottom = (by + 1) * height / levelHeight;
                    for (var bx = 0; bx < levelWidth; bx++)
                    {
                        var sourceLeft = bx * width / levelWidth;
                        var sourceRight = (bx + 1) * width / levelWidth;
                        flags[by * levelWidth + bx] = BuildBlock(
                            mipZeroBytes,
                            width,
                            sourceLeft,
                            sourceRight,
                            sourceTop,
                            sourceBottom,
                            bounds);
                    }
                }
                levels[mip] = new AlphaTextureData(levelWidth, levelHeight, flags);
                levelWidth = Mathf.Max(1, levelWidth >> 1);
                levelHeight = Mathf.Max(1, levelHeight >> 1);
            }
            return levels;
        }

        private static byte BuildBlock(
            IReadOnlyList<byte> source,
            int sourceWidth,
            int startX,
            int endX,
            int startY,
            int endY,
            AlphaPolicyBounds bounds)
        {
            long sum = 0;
            for (var y = startY; y < endY; y++)
            {
                for (var x = startX; x < endX; x++)
                {
                    sum += source[y * sourceWidth + x];
                }
            }
            var count = (long)(endX - startX) * (endY - startY);
            // Conservative under store rounding: erase only when the
            // block's sum stays at or below (noise bound - 1) per texel.
            // A rounded-up average that reaches the bound is a live
            // witness. Count 1 reduces to the per-texel rule, and
            // bound 0 keeps the disabled meaning.
            if (bounds.NoiseBound > 0
                && count > 0
                && sum <= (long)(bounds.NoiseBound - 1) * count)
            {
                return AlphaTextureData.ErasedFlag;
            }
            // Exact integer verdict: the plain average meets the opaque
            // bound exactly when sum >= bound * count.
            return sum >= (long)bounds.OpaqueBound * count
                ? byte.MaxValue
                : (byte)0;
        }
    }
}
