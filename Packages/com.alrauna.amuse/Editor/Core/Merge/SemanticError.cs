using System;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum NativeMetric { None, Shadow, Roughness, Backlight, Normal }

    internal readonly struct SemanticLimits
    {
        internal readonly int Lighting, Mask, Roughness, Display, Intensity, Chroma, Degrees;

        internal SemanticLimits(int lighting, int mask, int roughness, int display, int intensity, int chroma, int degrees)
        {
            Lighting = lighting;
            Mask = mask;
            Roughness = roughness;
            Display = display;
            Intensity = intensity;
            Chroma = chroma;
            Degrees = degrees;
        }

        internal bool Enabled => Lighting != 0 || Mask != 0 || Roughness != 0 || Display != 0 ||
            Intensity != 0 || Chroma != 0 || Degrees != 0;
    }

    // For two normalized costs |dx| + |dy| = max(|d(x+y)|, |d(x-y)|).
    // Centering these two intervals minimizes the worst cumulative charge.
    internal struct SemanticCenter
    {
        private bool started;
        private double minSum, maxSum, minDifference, maxDifference;

        internal void Include(double x, double y)
        {
            double sum = x + y, difference = x - y;
            if (!started)
            {
                minSum = maxSum = sum;
                minDifference = maxDifference = difference;
                started = true;
                return;
            }
            minSum = Math.Min(minSum, sum);
            maxSum = Math.Max(maxSum, sum);
            minDifference = Math.Min(minDifference, difference);
            maxDifference = Math.Max(maxDifference, difference);
        }

        internal (double X, double Y) Midpoint()
        {
            if (!started) throw new InvalidOperationException("A response center needs original samples.");
            double sum = minSum + maxSum, difference = minDifference + maxDifference;
            return ((sum + difference) / 4, (sum - difference) / 4);
        }
    }

    // One accumulator per original use/sample. Spend fractions, not raw units.
    // A later operation starts with the earlier charge, never a new allowance.
    internal struct SemanticError
    {
        internal double Spent { get; private set; }
        internal bool Fits => Spent <= 1;

        private void Charge(double distance, double limit)
        {
            if (!Finite(distance) || !Finite(limit) || limit < 0 || distance > limit)
                Spent = double.PositiveInfinity;
            else if (distance > 0) Spent += distance / limit;
        }

        internal void Scalar(double original, double result, double limit) => Charge(Math.Abs(result - original), limit);

        private static bool Finite(double x) => !double.IsInfinity(x) && !double.IsNaN(x);
        private static bool Valid(Color c) => c.r >= 0 && c.g >= 0 && c.b >= 0 &&
            Finite(c.r) && Finite(c.g) && Finite(c.b) && Finite(c.a);

        // Inputs are decoded linear RGB. Euclidean distance in OKLab (D65).
        internal void Display(Color a, Color b, double limit)
        {
            if (!Valid(a) || !Valid(b) || a.a != b.a || a.maxColorComponent > 1 || b.maxColorComponent > 1)
            {
                Spent = double.PositiveInfinity;
                return;
            }
            var x = Lab(a);
            var y = Lab(b);
            Charge(Math.Sqrt(Square(x.l - y.l) + Square(x.a - y.a) + Square(x.b - y.b)), limit);
        }

        private static double Square(double x) => x * x;

        internal static (double l, double a, double b) Lab(Color c)
        {
            double l = Math.Pow(0.4122214708 * c.r + 0.5363325363 * c.g + 0.0514459929 * c.b, 1.0 / 3);
            double m = Math.Pow(0.2119034982 * c.r + 0.6806995451 * c.g + 0.1073969566 * c.b, 1.0 / 3);
            double s = Math.Pow(0.0883024619 * c.r + 0.2817188376 * c.g + 0.6299787005 * c.b, 1.0 / 3);
            return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s,
                0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
        }

        // Linear intensity = sum RGB. Chromaticity = normalized RGB, total variation distance.
        internal void Hdr(Color a, Color b, double intensityLimit, double chromaLimit)
        {
            if (!Valid(a) || !Valid(b) || a.a != b.a)
            {
                Spent = double.PositiveInfinity;
                return;
            }
            double x = (double)a.r + a.g + a.b, y = (double)b.r + b.g + b.b;
            if (x == 0 || y == 0)
            {
                if (x != y) Spent = double.PositiveInfinity;
                return;
            }
            Charge(Math.Abs(y - x) / x, intensityLimit);
            Charge((Math.Abs(a.r / x - b.r / y) + Math.Abs(a.g / x - b.g / y) +
                Math.Abs(a.b / x - b.b / y)) * 0.5, chromaLimit);
        }

        internal void Normal(Vector3 a, Vector3 b, double degrees)
        {
            double dot = (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;
            double x = (double)a.y * b.z - (double)a.z * b.y;
            double y = (double)a.z * b.x - (double)a.x * b.z;
            double z = (double)a.x * b.y - (double)a.y * b.x;
            double cross = Math.Sqrt(x * x + y * y + z * z);
            if (dot == 0 && cross == 0) Spent = double.PositiveInfinity;
            else Charge(Math.Atan2(cross, dot) * (180 / Math.PI), degrees);
        }
    }

    // An offer, not a proof: convert the center back to representable RGB
    // and measure it against every original alongside the authored choices.
    internal struct SemanticColorCenter
    {
        private readonly bool hdr;
        private Vector3 low, high;
        private double minimum, maximum;

        internal SemanticColorCenter(bool hdr)
        {
            this.hdr = hdr;
            low = Vector3.positiveInfinity;
            high = Vector3.negativeInfinity;
            minimum = double.PositiveInfinity;
            maximum = 0;
        }

        internal void Include(Color linear)
        {
            Vector3 point;
            if (hdr)
            {
                double intensity = (double)linear.r + linear.g + linear.b;
                minimum = Math.Min(minimum, intensity);
                maximum = Math.Max(maximum, intensity);
                point = new Vector3((float)(linear.r / intensity), (float)(linear.g / intensity),
                    (float)(linear.b / intensity));
            }
            else
            {
                var lab = SemanticError.Lab(linear);
                point = new Vector3((float)lab.l, (float)lab.a, (float)lab.b);
            }
            low = Vector3.Min(low, point);
            high = Vector3.Max(high, point);
        }

        internal Color Linear(float alpha)
        {
            var p = (low + high) * 0.5f;
            if (hdr)
            {
                // Equalize relative error at the intensity extrema, then
                // project the chromaticity box center onto the RGB simplex.
                double intensity = 2 / (1 / minimum + 1 / maximum);
                double factor = intensity / ((double)p.x + p.y + p.z);
                return new Color((float)(p.x * factor), (float)(p.y * factor), (float)(p.z * factor), alpha);
            }

            // Inverse OKLab, D65. Clamp only this display proposal to gamut.
            double l = Cube(p.x + 0.3963377774 * p.y + 0.2158037573 * p.z);
            double m = Cube(p.x - 0.1055613458 * p.y - 0.0638541728 * p.z);
            double s = Cube(p.x - 0.0894841775 * p.y - 1.2914855480 * p.z);
            return new Color(
                Mathf.Clamp01((float)(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s)),
                Mathf.Clamp01((float)(-1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s)),
                Mathf.Clamp01((float)(-0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s)), alpha);
        }

        private static double Cube(double x) => x * x * x;
    }

    // Call EndRegion at each spatial tile / mip / state boundary. Partitioning
    // cannot hide a bad sample: the worst-case check is always mandatory.
    internal struct ErrorDistribution
    {
        private double sum, local, hottest;
        private long samples, region;
        internal double Worst { get; private set; }
        internal double Typical => Math.Sqrt(sum / samples);
        internal double Hottest => region == 0 ? hottest : Math.Max(hottest, Math.Sqrt(local / region));

        internal void Sample(SemanticError error)
        {
            Worst = Math.Max(Worst, error.Spent);
            double square = error.Spent * error.Spent;
            sum += square;
            local += square;
            samples++;
            region++;
        }

        internal void EndRegion()
        {
            hottest = Hottest;
            local = 0;
            region = 0;
        }

        internal bool Accepts(double typical, double hottestLimit, double worst) => samples != 0 &&
            Worst <= 1 && Worst <= worst && Hottest <= hottestLimit && Typical <= typical;
    }
}
