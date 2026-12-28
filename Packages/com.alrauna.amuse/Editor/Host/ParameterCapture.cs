using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    // Replace a whole declared entry exactly once, including implicit defaults.
    // The original key remains the authority for stale-input detection.
    internal sealed class ParameterProjection
    {
        private readonly HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
        internal readonly string Canonical, Protected;
        internal readonly bool BacklightKeyword, Outline;
        internal readonly IReadOnlyList<ParameterValue> Values;
        internal bool Contains(string property) => names.Contains(property);
        internal SurfaceImageProjection Images { get; private set; }
        internal ParameterProjection WithImages(SurfaceImageProjection images)
        {
            var copy = (ParameterProjection)MemberwiseClone();
            copy.Images = images;
            return copy;
        }

        internal ParameterProjection(IReadOnlyList<ParameterValue> values, bool fallback, bool backlightKeyword, bool outline = false)
        {
            BacklightKeyword = backlightKeyword;
            Outline = outline;
            if (outline) names.Add("_EnableOutlines");
            Values = values;
            var key = new StringBuilder();
            var protectedBits = new StringBuilder();
            foreach (var v in values)
            {
                string name = v.Field.Name;
                if (!names.Add(name)) throw new InvalidOperationException("Duplicate parameter descriptor: " + name);
                key.Append("p:").Append(name).Append('=');
                if (!fallback && MaterialKeyWalker.FallbackPropertyNames.Contains(name))
                    for (int c = 0; c < (v.Field.Kind == ParameterKind.Color ? 3 : 1); c++)
                        protectedBits.Append(BitConverter.SingleToInt32Bits(v.Raw[c]).ToString("X8"));
                if (v.Field.Kind == ParameterKind.Color) Bits(v.Raw.w);
                key.Append(';');
            }
            Canonical = key.ToString();
            Protected = protectedBits.ToString();
            void Bits(float value) => key.Append(BitConverter.SingleToInt32Bits(value).ToString("X8"));
        }
    }

    internal sealed class ParameterCapture
    {
        internal readonly string StockKey, Header, ProjectedHeader, ProjectedKey, ComparisonKey, Features;
        internal readonly ParameterProjection Projection;
        internal readonly ParameterGain Gains;
        internal readonly bool Poiyomi, SimplerFallback;
        internal IReadOnlyList<ParameterValue> Values => Projection.Values;

        private ParameterCapture(MergeUseOutcome slot, ParameterProjection projection, ParameterGain gains,
            bool poi, string features, bool simpler)
        {
            Projection = projection;
            Gains = gains;
            Poiyomi = poi;
            SimplerFallback = simpler;
            Features = (poi ? "P:" : "L:") + features;
            Header = slot.Use.HeaderKey;
            ProjectedHeader = MergeUseCapture.ParameterHeader(slot, projection);
            StockKey = MergeUseCapture.StockKey(slot.Material);
            ComparisonKey = MergeUseCapture.ParameterKey(slot.Material, projection);
            ProjectedKey = ComparisonKey + projection.Protected;
        }

        internal ParameterProjection ForPage(bool tint) => tint
            ? new ParameterProjection(Array.AsReadOnly(Values.Where(v => v.Field.Name != "_Color").ToArray()),
                SimplerFallback, Projection.BacklightKeyword, Projection.Outline) : Projection;

        internal static bool TryCapture(MergeUseOutcome slot, MaterialPolicy policy, bool simplerFallback,
            out ParameterCapture capture, out ParameterRefusal refusal, ParameterGain gains = ParameterGain.None,
            bool projectSettings = true, SurfaceAnimationCapture animation = null)
        {
            capture = null;
            refusal = ParameterRefusal.UnsupportedInput;
            if (policy.Quality == 0 || !policy.Allows(Exclusion.Merge) || animation == null && projectSettings && !policy.Allows(Exclusion.Bake) ||
                animation != null && !animation.AnimatorDefaults(slot) ||
                !MergeUseCapture.SurfaceIngredient(slot, animation != null) || !AtlasUseCapture.SupportsParameters(slot.Material)) return false;
            var m = slot.Material;
            bool poi = !LilToonNative.Admits(m);
            refusal = ParameterRefusal.IncompatibleFeature;
            if (!(poi ? PoiyomiParameters.TryDescribe(m, gains, out var fields, out var features, slot.Outline) :
                    LilToonParameters.TryDescribe(m, gains, out fields, out features))) return false;
            refusal = ParameterRefusal.UnsupportedInput;
            using var serialized = new UnityEditor.SerializedObject(m);
            IReadOnlyList<ParameterValue> values = Array.Empty<ParameterValue>();
            if (projectSettings && !MaterialKeyWalker.TryParameters(serialized, fields, out values)) return false;
            bool simpler = simplerFallback && policy.Allows(Exclusion.Approximate);
            var projection = new ParameterProjection(values, simpler, poi && gains.HasFlag(ParameterGain.Backlight), slot.Outline);
            capture = new ParameterCapture(slot, projection, gains, poi, features, simpler);
            refusal = ParameterRefusal.None;
            return true;
        }
    }
}
