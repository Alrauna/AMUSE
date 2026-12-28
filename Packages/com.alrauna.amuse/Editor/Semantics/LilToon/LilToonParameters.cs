using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    internal static class LilToonParameters
    {
        // One-based expression lines in the exact, normalized source. Declarations and
        // alpha-only consumers are deliberately absent. The source digest is checked first.
        internal static readonly IReadOnlyDictionary<string, int[]> Reads = new Dictionary<string, int[]>
        {
            ["_BacklightBlur"] = new[] { 1255 },
            ["_BacklightBorder"] = new[] { 1255 },
            ["_BacklightColor"] = new[] { 1244 },
            ["_BacklightDirectivity"] = new[] { 1250 },
            ["_BacklightMainStrength"] = new[] { 1260 },
            ["_BacklightNormalStrength"] = new[] { 1240 },
            ["_BacklightViewStrength"] = new[] { 1251 },
            ["_Bump2ndScale"] = new[] { 593 },
            ["_BumpScale"] = new[] { 570 },
            ["_Color"] = new[] { 357 },
            ["_EmissionBlend"] = new[] { 1861 },
            ["_EmissionColor"] = new[] { 1819 },
            ["_EmissionMainStrength"] = new[] { 1860 },
            ["_Metallic"] = new[] { 1441 },
            ["_Reflectance"] = new[] { 1446 },
            ["_ReflectionColor"] = new[] { 1448 },
            ["_RimBlur"] = new[] { 1677, 1716 },
            ["_RimBorder"] = new[] { 1677, 1716 },
            ["_RimColor"] = new[] { 1649, 1700 },
            ["_RimEnableLighting"] = new[] { 1692, 1694, 1724, 1726 },
            ["_RimFresnelPower"] = new[] { 1672, 1714 },
            ["_RimMainStrength"] = new[] { 1656, 1704 },
            ["_RimNormalStrength"] = new[] { 1664, 1709 },
            ["_RimShadeBlur"] = new[] { 1210 },
            ["_RimShadeBorder"] = new[] { 1210 },
            ["_RimShadeColor"] = new[] { 1215 },
            ["_RimShadeFresnelPower"] = new[] { 1209 },
            ["_RimShadeNormalStrength"] = new[] { 1206 },
            ["_RimShadowMask"] = new[] { 1680, 1681, 1720 },
            ["_Shadow2ndBlur"] = new[] { 985 },
            ["_Shadow2ndBorder"] = new[] { 1020, 1030 },
            ["_Shadow2ndColor"] = new[] { 1106 },
            ["_Shadow2ndNormalStrength"] = new[] { 929 },
            ["_Shadow2ndReceive"] = new[] { 977 },
            ["_Shadow3rdBlur"] = new[] { 987 },
            ["_Shadow3rdBorder"] = new[] { 1023, 1033 },
            ["_Shadow3rdColor"] = new[] { 1112 },
            ["_Shadow3rdNormalStrength"] = new[] { 931 },
            ["_Shadow3rdReceive"] = new[] { 979 },
            ["_ShadowBlur"] = new[] { 984 },
            ["_ShadowBorder"] = new[] { 1019, 1021, 1029, 1031 },
            ["_ShadowBorderColor"] = new[] { 1130 },
            ["_ShadowBorderRange"] = new[] { 1021, 1031 },
            ["_ShadowColor"] = new[] { 1103 },
            ["_ShadowEnvStrength"] = new[] { 1125 },
            ["_ShadowMainStrength"] = new[] { 1118 },
            ["_ShadowNormalStrength"] = new[] { 928 },
            ["_ShadowReceive"] = new[] { 976, 1058 },
            ["_ShadowStrength"] = new[] { 1049 },
            ["_Smoothness"] = new[] { 1432 },
            ["_UseBacklight"] = new[] { 1261 },
            ["_UseRimShade"] = new[] { 1215 },
        };

        internal static bool TryDescribe(Material material, out IReadOnlyList<ParameterField> fields) =>
            TryDescribe(material, ParameterGain.None, out fields, out _);

        internal static bool TryDescribe(Material m, ParameterGain gains, out IReadOnlyList<ParameterField> fields,
            out string features)
        {
            fields = null;
            features = null;
            if (!LilToonNative.Admits(m, out var source)) return false;
            features = string.Join(",", source.CompiledFeatures.OrderBy(x => x, System.StringComparer.Ordinal));
            bool Has(string token) => source.CompiledFeatures.Contains("LIL_FEATURE_" + token);
            bool On(string name) => m.GetFloat(name) == 1;
            var catalog = new ParameterCatalog(m);
            if (LilToonNative.Tint(m)) catalog.Add("_Color");
            bool normals = Has("NORMAL_1ST") || Has("NORMAL_2ND");
            if (Has("NORMAL_1ST") && Has("BumpMap") && On("_UseBumpMap") && m.GetTexture("_BumpMap") != null)
                catalog.Add("_BumpScale", -10, 10);
            if (Has("NORMAL_2ND") && Has("Bump2ndMap") && On("_UseBump2ndMap") && m.GetTexture("_Bump2ndMap") != null)
                catalog.Add("_Bump2ndScale", -10, 10);
            if (On("_UseShadow") && Has("SHADOW") && m.GetFloat("_ShadowMaskType") == 0)
                catalog.Shadow(Has("SHADOW_3RD"), normals, Has("RECEIVE_SHADOW"));
            bool light = (gains & ParameterGain.Backlight) != 0;
            bool shade = (gains & ParameterGain.RimShade) != 0;
            if (light && (!Has("BACKLIGHT") || m.GetTexture("_BacklightColorTex") != null) ||
                shade && (!Has("RIMSHADE") || m.GetTexture("_RimShadeMask") != null)) return false;
            if (Has("BACKLIGHT") && (On("_UseBacklight") || light)) catalog.Backlight("_UseBacklight", light, normals);
            if (On("_UseReflection") && Has("REFLECTION")) catalog.Reflection();
            if (On("_UseRim") && Has("RIMLIGHT")) catalog.Rim(normals);
            if (Has("RIMSHADE") && (On("_UseRimShade") || shade))
            {
                const ParameterGain feature = ParameterGain.RimShade;
                if (shade) catalog.Add("_UseRimShade", feature: feature, gain: true);
                catalog.Add("_RimShadeColor", feature: feature);
                if (normals) catalog.Add("_RimShadeNormalStrength", feature: feature);
                catalog.Add("_RimShadeBorder", feature: feature);
                catalog.Add("_RimShadeBlur", feature: feature);
                catalog.Add("_RimShadeFresnelPower", .01f, 50, feature);
            }
            if (On("_UseEmission") && Has("EMISSION_1ST"))
            {
                catalog.Add("_EmissionColor");
                catalog.Add("_EmissionBlend");
                catalog.Add("_EmissionMainStrength");
            }
            return catalog.Finish(out fields);
        }
    }
}
