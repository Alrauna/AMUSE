using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class NativeMapMath
    {
        // The material samples this data with linear repeat, irrespective
        // of its texture settings. Cover both neighbours, the repeat seam
        // and a guard for coordinate rounding. Only an axis constant over
        // each triangle is safe even at extrapolated MSAA sample positions.
        // No mip chain: increasing derivatives cannot mix different islands.
        internal static byte[] Strip(IReadOnlyList<(Vector2 Uv, bool On)> samples, bool u, bool v, out bool vertical)
        {
            const int maximum = 64;
            Span<byte> row = stackalloc byte[maximum];
            for (int size = 2; size <= maximum; size++)
            for (int axis = 0; axis < 2; axis++)
            {
                if (axis == 0 ? !u : !v) continue;
                row.Clear();
                bool conflict = false;
                for (int sample = 0; sample < samples.Count; sample++)
                {
                    var point = samples[sample];
                    float center = point.Uv[axis] * size - .5f;
                    int start = Mathf.FloorToInt(center - .0625f);
                    int end = Mathf.CeilToInt(center + .0625f);
                    byte value = point.On ? (byte)255 : (byte)1;
                    for (int i = start; i <= end; i++)
                    {
                        int pixel = (i + size) % size;
                        if (row[pixel] != 0 && row[pixel] != value) { conflict = true; break; }
                        row[pixel] = value;
                    }
                    if (conflict) break;
                }
                if (conflict) continue;
                for (int i = 0; i < size; i++) if (row[i] == 1) row[i] = 0;
                vertical = axis == 1;
                return row.Slice(0, size).ToArray();
            }
            vertical = false;
            return null;
        }

        // A bucketing hint only. The authoritative comparison still reads
        // every R/G/A byte in MatchesPacked, never the spare blue channel.
        internal static int PackedKey(ReadOnlySpan<byte> data)
        {
            int key = 0;
            for (int i = 0; i < data.Length; i += 4)
                key = unchecked(key * 397 ^ (data[i] | data[i + 1] << 8 | data[i + 3] << 16));
            return key;
        }

        // With identical point sampling, at most one of the two original
        // normal blends has nonzero weight. Keep that exact RGBA operand,
        // including fractional alpha, rather than reassociating two lerps.
        internal static bool FoldDisjoint(ReadOnlySpan<byte> lower, ReadOnlySpan<byte> upper,
            ReadOnlySpan<byte> expected, out byte[] result)
        {
            if (lower.Length != upper.Length || lower.Length % 4 != 0 ||
                !expected.IsEmpty && expected.Length != lower.Length)
                throw new InvalidOperationException("Mismatched layer grids.");
            result = null;
            bool usesLower = false, usesUpper = false;
            for (int i = 0; i < lower.Length; i += 4)
            {
                bool a = lower[i + 3] != 0, b = upper[i + 3] != 0;
                if (a && b) return false;
                usesLower |= a;
                usesUpper |= b;
                if (!expected.IsEmpty && !(b ? upper : lower).Slice(i, 4).SequenceEqual(expected.Slice(i, 4)))
                    return false;
            }
            if (!usesLower || !usesUpper) return false;
            if (!expected.IsEmpty) return true;
            result = lower.ToArray();
            for (int i = 0; i < upper.Length; i += 4)
                if (upper[i + 3] != 0) upper.Slice(i, 4).CopyTo(result.AsSpan(i, 4));
            return true;
        }

        // All levels are concatenated in native order. Alpha is shared,
        // not spare: the second consumer may read it for smoothness.
        internal static bool TryPack(ReadOnlySpan<byte> red, ReadOnlySpan<byte> green, out byte[] packed,
            out bool reuseRed, out bool reuseGreen)
        {
            if (red.Length != green.Length || red.Length % 4 != 0)
                throw new InvalidOperationException("Mismatched RGBA mask grids.");
            reuseRed = reuseGreen = true;
            packed = null;
            for (int i = 0; i < red.Length; i += 4)
            {
                if (red[i + 3] != green[i + 3]) return false;
                reuseRed &= red[i + 1] == green[i + 1];
                reuseGreen &= red[i] == green[i];
            }
            if (reuseRed || reuseGreen) return true;
            packed = red.ToArray();
            for (int i = 1; i < packed.Length; i += 4) packed[i] = green[i];
            return true;
        }

        internal static bool MatchesPacked(ReadOnlySpan<byte> red, ReadOnlySpan<byte> green, ReadOnlySpan<byte> output)
        {
            if (red.Length != green.Length || red.Length != output.Length || output.Length % 4 != 0) return false;
            for (int i = 0; i < output.Length; i += 4)
                if (red[i] != output[i] || green[i + 1] != output[i + 1] ||
                    red[i + 3] != output[i + 3] || green[i + 3] != output[i + 3]) return false;
            return true;
        }
    }
}
