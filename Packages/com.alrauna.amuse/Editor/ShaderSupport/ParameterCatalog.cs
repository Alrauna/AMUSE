using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.ShaderSupport
{
    // Only called for explicit, source-attested reads. Shader property metadata
    // controls conversion, never eligibility.
    internal sealed class ParameterCatalog
    {
        private readonly Shader shader;
        private readonly List<ParameterField> fields = new List<ParameterField>();
        private bool valid = true;

        internal ParameterCatalog(Material material) => shader = material.shader;

        internal bool Finish(out IReadOnlyList<ParameterField> result)
        {
            fields.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            result = fields.AsReadOnly();
            return valid;
        }

        internal void Add(string name, float min = 0, float max = 1, ParameterGain feature = ParameterGain.None,
            bool gain = false)
        {
            int index = shader.FindPropertyIndex(name);
            bool rgb = name.EndsWith("Color", StringComparison.Ordinal);
            if (index < 0 || (rgb ? shader.GetPropertyType(index) != ShaderPropertyType.Color :
                shader.GetPropertyType(index) != ShaderPropertyType.Float && shader.GetPropertyType(index) != ShaderPropertyType.Range))
            {
                valid = false;
                return;
            }
            var flags = shader.GetPropertyFlags(index);
            fields.Add(new ParameterField(name, rgb ? ParameterKind.Color : gain ? ParameterKind.Gain : ParameterKind.Scalar,
                min, rgb && name != "_Color" ? 65504 : max, (flags & ShaderPropertyFlags.Gamma) != 0,
                (flags & ShaderPropertyFlags.HDR) != 0, feature));
        }

        internal void Shadow(bool third, bool normals, bool receive)
        {
            Add("_ShadowStrength");
            Add("_ShadowMainStrength");
            Add("_ShadowEnvStrength");
            Add("_ShadowBorderRange");
            Add("_ShadowBorderColor");
            Layer("_Shadow");
            Layer("_Shadow2nd");
            if (third) Layer("_Shadow3rd");
            void Layer(string prefix)
            {
                Add(prefix + "Color");
                Add(prefix + "Border");
                Add(prefix + "Blur");
                if (normals) Add(prefix + "NormalStrength");
                if (receive) Add(prefix + "Receive");
            }
        }

        internal void Backlight(string controller, bool mixed, bool normals)
        {
            const ParameterGain feature = ParameterGain.Backlight;
            if (mixed) Add(controller, feature: feature, gain: true);
            Add("_BacklightColor", feature: feature);
            Add("_BacklightMainStrength", feature: feature);
            if (normals) Add("_BacklightNormalStrength", feature: feature);
            Add("_BacklightBorder", feature: feature);
            Add("_BacklightBlur", feature: feature);
            Add("_BacklightViewStrength", feature: feature);
            Add("_BacklightDirectivity", 0, 64, feature);
        }

        internal void Reflection()
        {
            Add("_Smoothness");
            Add("_Metallic");
            Add("_Reflectance");
            Add("_ReflectionColor");
        }

        internal void Rim(bool normals)
        {
            Add("_RimColor");
            Add("_RimMainStrength");
            if (normals) Add("_RimNormalStrength");
            Add("_RimBorder");
            Add("_RimBlur");
            Add("_RimFresnelPower", .01f, 50);
            Add("_RimEnableLighting");
            Add("_RimShadowMask");
        }
    }
}
