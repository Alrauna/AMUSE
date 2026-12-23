using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    // One additional reviewed response alongside the lighting weight. The
    // captured value is already in its effective (unmasked) representation.
    internal readonly struct NativeResponse
    {
        internal const string Mask = "_ShadowStrengthMask";
        internal readonly NativeMetric Metric;
        internal readonly string Property;
        internal readonly float Value;
        internal readonly Color Tint;
        private readonly Vector2 normal;
        private readonly NativeSample proof;
        internal bool RemovesMask => Metric == NativeMetric.Shadow;
        internal bool IsTint => Metric == NativeMetric.Backlight;
        internal bool HasMap => proof != null;

        private NativeResponse(NativeMetric metric, string property, float value, Color tint,
            Vector2 normal = default, NativeSample proof = null)
        {
            Metric = metric;
            Property = property;
            Value = value;
            Tint = tint;
            this.normal = normal;
            this.proof = proof;
        }

        // Null means admitted. Distinguish a live writer from an unsupported
        // static equation without duplicating the family's dependency list.
        internal static string Capture(Material material, bool lil, NativeMetric metric, bool exact,
            Func<string, bool> written, NativeSamples samples, out NativeResponse response)
        {
            response = default;
            string writer = null;
            bool Dynamic(string name)
            {
                if (!written(name)) return false;
                writer = name;
                return true;
            }
            if (QualitySettings.activeColorSpace != ColorSpace.Linear) return "requires linear project color";
            if (!(lil ? LilToonNative.Supports(material, metric, Dynamic) : PoiyomiNative.Supports(material, metric, Dynamic)))
                return writer != null ? "dynamic writer for " + writer : "missing reviewed shader capability";
            string property;
            NativeSample pixels = null;
            Vector2 xy = default;
            float multiplier = 1;
            switch (metric)
            {
                case NativeMetric.Shadow:
                    property = "_ShadowStrength";
                    if (Dynamic(property) || Dynamic(Mask) || Dynamic(Mask + "_ST")) return "dynamic writer for " + writer;
                    var map = material.GetTexture(Mask);
                    if (map != null)
                    {
                        if (!exact) return "removing a bound mask requires Normalize Exact";
                        if (!(map is Texture2D mask)) return "unsupported texture for " + Mask;
                        pixels = samples.Read(mask, out var status);
                        if (status == NativeSampleStatus.Nonuniform) return "nonuniform red channel across " + Mask + " mips";
                        if (status == NativeSampleStatus.Nonbinary) return "uniform mask is not an exact zero or one";
                        if (pixels == null) return "unsupported texture or unverified mip data for " + Mask;
                        byte red = pixels.First.r;
                        if (red != 0 && red != 255) return "uniform mask is not an exact zero or one";
                        multiplier = red == 0 ? 0 : 1;
                    }
                    break;
                case NativeMetric.Roughness:
                    property = "_Smoothness";
                    break;
                case NativeMetric.Normal:
                    property = "_Bump2ndScale";
                    var device = SystemInfo.graphicsDeviceType;
                    if (device != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 &&
                        device != UnityEngine.Rendering.GraphicsDeviceType.Direct3D12) return "unreviewed normal decoding backend";
                    if (Dynamic(property) || Dynamic("_Bump2ndMap") || Dynamic("_Bump2ndMap_ST"))
                        return "dynamic writer for " + writer;
                    if (!(material.GetTexture("_Bump2ndMap") is Texture2D texture) || texture.width != 1 ||
                        texture.height != 1 || texture.isDataSRGB || (pixels = samples.Read(texture, out _)) == null)
                        return "unsupported texture: requires a verified linear 1x1 second normal";
                    xy = LilToonNative.UnpackXY(pixels.First);
                    if (xy.sqrMagnitude >= 1) return "second normal reaches the decode clamp";
                    break;
                case NativeMetric.Backlight:
                    property = "_BacklightColor";
                    if (written(property)) return "dynamic writer for " + property;
                    if (!MaterialKeyWalker.TrySavedColor(material, property, out var tint)) return "unverified saved backlight color";
                    if (!(tint.r >= 0 && tint.g >= 0 && tint.b >= 0) || float.IsInfinity(tint.maxColorComponent) ||
                        float.IsNaN(tint.a) || float.IsInfinity(tint.a)) return "invalid backlight color";
                    response = new NativeResponse(metric, property, 0, tint);
                    return null;
                default:
                    throw new ArgumentOutOfRangeException(nameof(metric));
            }
            float value = material.GetFloat(property);
            if (written(property)) return "dynamic writer for " + property;
            if (!(value >= 0 && value <= 1)) return property + " outside [0, 1]";
            response = new NativeResponse(metric, property, value * multiplier, default, xy, pixels);
            return null;
        }

        internal bool SameInput(NativeResponse other) => Metric == other.Metric && Value == other.Value &&
            Tint.Equals(other.Tint) && (ReferenceEquals(proof, other.proof) || proof != null && proof.SameOutput(other.proof));

        internal void Apply(Material output)
        {
            if (Property == null) return;
            if (RemovesMask && output.GetTexture(Mask) != null) output.SetTexture(Mask, null);
            if (IsTint) output.SetColor(Property, Tint);
            else output.SetFloat(Property, Value);
            if ((RemovesMask && output.GetTexture(Mask) != null) ||
                (IsTint ? !MaterialKeyWalker.TrySavedColor(output, Property, out var saved) || !saved.Equals(Tint)
                        : output.GetFloat(Property) != Value))
                throw new InvalidOperationException("Prepared native response differs from the measured " + Property + ".");
        }

        private static double AngleLimit(SemanticLimits limits, MaterialPolicy policy) =>
            limits.Degrees <= 180 && limits.Degrees > 0 && policy.Allows(Exclusion.Approximate)
                ? limits.Degrees * policy.Quality * 0.5 : 0;

        internal double BacklightRemoval(SemanticLimits limits, MaterialPolicy policy)
        {
            if (!IsTint) throw new InvalidOperationException("Only the reviewed backlight tint can be removed.");
            var error = new SemanticError();
            Measure(new NativeResponse(Metric, Property, 0, new Color(0, 0, 0, Tint.a)), limits, policy, ref error);
            return error.Spent;
        }
        internal double AngleTo(NativeResponse result)
        {
            var error = new SemanticError();
            error.Normal(LilToonNative.Decoded(normal, Value), LilToonNative.Decoded(normal, result.Value), 180);
            return error.Spent * 180;
        }


        private void Measure(NativeResponse output, SemanticLimits limits, MaterialPolicy policy, ref SemanticError error)
        {
            switch (Metric)
            {
                case NativeMetric.Shadow:
                    error.Scalar(Value, output.Value, policy.Tolerance(limits.Mask));
                    break;
                case NativeMetric.Roughness:
                    error.Scalar(LilToonNative.Roughness(Value), LilToonNative.Roughness(output.Value),
                        policy.Tolerance(limits.Roughness));
                    break;
                case NativeMetric.Normal:
                    error.Normal(LilToonNative.Decoded(normal, Value), LilToonNative.Decoded(normal, output.Value),
                        AngleLimit(limits, policy));
                    break;
                case NativeMetric.Backlight:
                    if (Tint.maxColorComponent > 1)
                        error.Hdr(Tint.linear, output.Tint.linear, policy.Tolerance(limits.Intensity), policy.Tolerance(limits.Chroma));
                    else error.Display(Tint.linear, output.Tint.linear, policy.Tolerance(limits.Display));
                    break;
            }
        }

        // Compare authored representatives and a minimax midpoint in the
        // response domain. Use the actual representable output for admission.
        internal static bool TryCommon(List<NativeResponse> inputs, List<float> lighting, ref float commonLighting,
            SemanticLimits limits, MaterialPolicy policy, HashSet<Color> colors, out NativeResponse result, out double worst)
        {
            var first = inputs[0];
            double radius = first.normal.magnitude;
            double scale = first.Metric == NativeMetric.Roughness ? policy.Tolerance(limits.Roughness) :
                first.Metric == NativeMetric.Normal ? AngleLimit(limits, policy) : policy.Tolerance(limits.Mask);
            double lightingScale = policy.Tolerance(limits.Lighting);
            var center = new SemanticCenter();
            var colorCenter = new SemanticColorCenter(first.Tint.maxColorComponent > 1);
            colors?.Clear();
            Vector4 min = first.Tint, max = first.Tint;
            for (int i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                if (first.IsTint)
                {
                    if (input.Tint.a != first.Tint.a || (input.Tint.maxColorComponent > 1) != (first.Tint.maxColorComponent > 1))
                    {
                        result = default;
                        worst = double.PositiveInfinity;
                        return false;
                    }
                    if (!colors.Add(input.Tint)) continue;
                    colorCenter.Include(input.Tint.linear);
                    min = Vector4.Min(min, input.Tint);
                    max = Vector4.Max(max, input.Tint);
                    continue;
                }
                double y = first.Metric == NativeMetric.Roughness ? LilToonNative.Roughness(input.Value) :
                    first.Metric == NativeMetric.Normal ? Math.Asin(radius * input.Value) * (180 / Math.PI) :
                    input.Value;
                center.Include(lighting.Count == 0 ? 0 : lighting[i] / lightingScale, scale == 0 ? 0 : y / scale);
            }
            float value = first.Value;
            if (!first.IsTint && scale > 0)
            {
                var (x, y) = center.Midpoint();
                if (lighting.Count != 0) commonLighting = (float)(x * lightingScale);
                y *= scale;
                value = first.Metric == NativeMetric.Roughness ? (float)(1 - Math.Sqrt(y)) :
                    first.Metric == NativeMetric.Normal && radius > 0 ? (float)(Math.Sin(y * Math.PI / 180) / radius) :
                    (float)y;
            }
            float chosenLighting = commonLighting;
            var best = new NativeResponse(first.Metric, first.Property, value, first.Tint);
            var score = first.IsTint && colors.Count > 1 ? double.PositiveInfinity : Score(best);
            if (first.IsTint && colors.Count > 1)
            {
                // Remeasure each distinct representable choice. Prefer an
                // authored value on a tie, retaining the old RGB alternative.
                Consider(colorCenter.Linear(first.Tint.a).gamma, false);
                Consider((min + max) * 0.5f, false);
                colors.Clear();
                foreach (var input in inputs)
                    if (colors.Add(input.Tint)) Consider(input.Tint, true);
            }
            result = best;
            worst = score;
            return score <= 1;

            void Consider(Color tint, bool authored)
            {
                if (!authored && colors.Contains(tint)) return;
                var offer = new NativeResponse(first.Metric, first.Property, 0, tint);
                var candidate = Score(offer);
                if (candidate > score || !authored && candidate == score) return;
                score = candidate;
                best = offer;
            }

            double Score(NativeResponse output)
            {
                if (!(output.Value >= 0 && output.Value <= 1 && chosenLighting >= 0 && chosenLighting <= 1))
                    return double.PositiveInfinity;
                var distribution = new ErrorDistribution();
                for (int i = 0; i < inputs.Count; i++)
                {
                    var error = new SemanticError();
                    if (lighting.Count != 0) error.Scalar(lighting[i], chosenLighting, lightingScale);
                    if (first.IsTint && (inputs[i].Tint.maxColorComponent > 1) != (output.Tint.maxColorComponent > 1))
                        return double.PositiveInfinity;
                    inputs[i].Measure(output, limits, policy, ref error);
                    distribution.Sample(error);
                    distribution.EndRegion();
                    if (!error.Fits) return double.PositiveInfinity;
                }
                return distribution.Accepts(1, 1, 1) ? distribution.Worst : double.PositiveInfinity;
            }
        }
    }
}
