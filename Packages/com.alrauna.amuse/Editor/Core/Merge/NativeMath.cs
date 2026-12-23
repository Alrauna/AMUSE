using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal static class NativeMath
    {
        private static bool Normalized(float value) => value >= 0 && value <= 1;

        internal static bool TryCommon(IReadOnlyList<float> values, float tolerance, out float common)
        {
            common = 0;
            if (values == null || values.Count == 0 || !Normalized(tolerance)) return false;

            float low = 1, high = 0;
            for (int i = 0; i < values.Count; i++)
            {
                float value = values[i];
                if (!Normalized(value)) return false;
                low = Math.Min(low, value);
                high = Math.Max(high, value);
            }

            // The exact midpoint can lie halfway between adjacent floats. Among
            // equally good authored candidates, choose the smaller regardless of order.
            double midpoint = ((double)low + high) * 0.5;
            float candidate = (float)midpoint;
            double distance = Math.Abs(candidate - midpoint);
            bool authored = false;
            for (int i = 0; i < values.Count; i++)
            {
                float value = values[i];
                if (Math.Abs(value - midpoint) == distance && (!authored || value < candidate))
                {
                    candidate = value;
                    authored = true;
                }
            }

            for (int i = 0; i < values.Count; i++)
                if (Math.Abs((double)values[i] - candidate) > tolerance) return false;

            common = candidate;
            return true;
        }

        internal static bool TryBake(Color32 source, Color multiplier, bool srgb, out Color32 pixel)
        {
            pixel = default;
            if (multiplier.a != 1 ||
                !TryChannel(source.r, multiplier.r, srgb, out byte r) ||
                !TryChannel(source.g, multiplier.g, srgb, out byte g) ||
                !TryChannel(source.b, multiplier.b, srgb, out byte b)) return false;

            pixel = new Color32(r, g, b, source.a);
            return true;
        }

        private static bool TryChannel(byte source, float factor, bool srgb, out byte result)
        {
            result = 0;
            if (!Normalized(factor)) return false;
            if (source == 0 || factor == 0) return true;
            if (factor == 1)
            {
                result = source;
                return true;
            }

            // Only codes 0..10 are on the linear limb of the sRGB transfer curve
            // (code / 255 <= 0.04045). A normalized factor cannot leave that limb.
            if (srgb && source > 10) return false;

            // A byte times a binary32 significand fits exactly in binary64.
            double product = source * (double)factor;
            result = (byte)product;
            return product == result;
        }
    }
}
