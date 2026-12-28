using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal static class PoiyomiParameters
    {
        // One-based expression lines in the exact, normalized source. Declarations and
        // alpha-only consumers are deliberately absent. The source digest is checked first.
        internal static readonly IReadOnlyDictionary<string, int[]> Reads = new Dictionary<string, int[]>
        {
            ["_BacklightBlur"] = new[] { 39693, 59790, 76232 },
            ["_BacklightBorder"] = new[] { 39693, 59790, 76232 },
            ["_BacklightColor"] = new[] { 39668, 59765, 76207 },
            ["_BacklightDirectivity"] = new[] { 39677, 59774, 76216 },
            ["_BacklightEnabled"] = new[] { 39718, 59815, 76257 },
            ["_BacklightMainStrength"] = new[] { 39713, 59810, 76252 },
            ["_BacklightNormalStrength"] = new[] { 39673, 59770, 76212 },
            ["_BacklightViewStrength"] = new[] { 39678, 59775, 76217 },
            ["_Bump2ndScale"] = new[] { 13903, 28358, 51255, 71222, 82678 },
            ["_BumpScale"] = new[] { 13883, 28338, 51235, 71202, 82658 },
            ["_Color"] = new[] { 13715, 13725, 13730, 28170, 28180, 28185, 51067, 51077, 51082, 71034, 71044, 71049, 82490, 82500, 82505 },
            ["_EmissionColor"] = new[] { 35321, 35335, 35338 },
            ["_EmissionStrength"] = new[] { 35308 },
            ["_Metallic"] = new[] { 38306, 59007 },
            ["_MochieMetallicMultiplier"] = new[] { 37082, 57829 },
            ["_MochieRoughnessMultiplier"] = new[] { 37080, 57827 },
            ["_Reflectance"] = new[] { 38310, 59011 },
            ["_ReflectionColor"] = new[] { 38315, 59016 },
            ["_RimBaseColorMix"] = new[] { 41330, 61408 },
            ["_RimBlendStrength"] = new[] { 41330, 61408 },
            ["_RimBlur"] = new[] { 41330, 61408 },
            ["_RimBlurLil"] = new[] { 41656, 61572 },
            ["_RimBorder"] = new[] { 41656, 61572 },
            ["_RimBrightness"] = new[] { 41330, 61408 },
            ["_RimColor"] = new[] { 41656, 61572 },
            ["_RimEnableLighting"] = new[] { 41656, 61572 },
            ["_RimFresnelPower"] = new[] { 41656, 61572 },
            ["_RimLightColor"] = new[] { 41330, 61408 },
            ["_RimMainStrength"] = new[] { 41656, 61572 },
            ["_RimNormalStrength"] = new[] { 41656, 61572 },
            ["_RimPower"] = new[] { 41330, 61408 },
            ["_RimShadowMask"] = new[] { 41656, 61572 },
            ["_RimStrength"] = new[] { 41330, 61408 },
            ["_RimWidth"] = new[] { 41330, 61408 },
            ["_Shadow2ndBlur"] = new[] { 32059, 32066, 53646, 53653, 73396, 73403 },
            ["_Shadow2ndBorder"] = new[] { 32059, 32066, 53646, 53653, 73396, 73403 },
            ["_Shadow2ndColor"] = new[] { 32113, 53700, 73450 },
            ["_Shadow2ndNormalStrength"] = new[] { 31962, 31979, 40684, 53549, 53566, 60776, 73299, 73316, 77051 },
            ["_Shadow2ndReceive"] = new[] { 31970, 31979, 31982, 32053, 53557, 53566, 53569, 53640, 73307, 73316, 73319, 73390 },
            ["_Shadow3rdBlur"] = new[] { 32060, 32067, 53647, 53654, 73397, 73404 },
            ["_Shadow3rdBorder"] = new[] { 32060, 32067, 53647, 53654, 73397, 73404 },
            ["_Shadow3rdColor"] = new[] { 32125, 53712, 73462 },
            ["_Shadow3rdNormalStrength"] = new[] { 31963, 31985, 40685, 53550, 53572, 60777, 73300, 73322, 77052 },
            ["_Shadow3rdReceive"] = new[] { 31971, 31985, 31988, 32054, 53558, 53572, 53575, 53641, 73308, 73322, 73325, 73391 },
            ["_ShadowBlur"] = new[] { 32058, 32061, 32065, 32068, 53645, 53648, 53652, 53655, 73395, 73398, 73402, 73405 },
            ["_ShadowBorder"] = new[] { 32058, 32061, 32065, 32068, 53645, 53648, 53652, 53655, 73395, 73398, 73402, 73405 },
            ["_ShadowBorderColor"] = new[] { 32132, 53719, 73469 },
            ["_ShadowBorderRange"] = new[] { 32061, 32068, 53648, 53655, 73398, 73405 },
            ["_ShadowColor"] = new[] { 32103, 53690, 73440 },
            ["_ShadowEnvStrength"] = new[] { 32135, 53722, 73472 },
            ["_ShadowMainStrength"] = new[] { 32130, 53717, 73467 },
            ["_ShadowNormalStrength"] = new[] { 31961, 31979, 31985, 40683, 53548, 53566, 53572, 60775, 73298, 73316, 73322, 77050 },
            ["_ShadowReceive"] = new[] { 31969, 31976, 31979, 31985, 32052, 53556, 53563, 53566, 53572, 53639, 73306, 73313, 73316, 73322, 73389 },
            ["_ShadowStrength"] = new[] { 31905, 53492, 73242 },
            ["_Smoothness"] = new[] { 38298, 58999 },
        };

        internal static bool TryDescribe(Material material, out IReadOnlyList<ParameterField> fields) =>
            TryDescribe(material, ParameterGain.None, out fields, out _);

        internal static bool TryDescribe(Material m, ParameterGain gains, out IReadOnlyList<ParameterField> fields,
            out string features, bool outline = false)
        {
            fields = null;
            features = null;
            if (!(outline ? PoiyomiOutline.Admits(m) : PoiyomiNative.Surface(m)) || (gains & ParameterGain.RimShade) != 0) return false;
            bool On(string name, string keyword) => m.GetFloat(name) == 1 && m.IsKeywordEnabled(keyword);
            bool Zero(string name) => m.GetFloat(name) == 0;
            bool mixed = (gains & ParameterGain.Backlight) != 0;
            bool light = On("_BacklightEnabled", "POI_BACKLIGHT");
            if (mixed && (!light && (!Zero("_BacklightEnabled") || m.IsKeywordEnabled("POI_BACKLIGHT")) ||
                m.GetTexture("_BacklightColorTex") != null || !Zero("_BacklightGlobalMask") ||
                !Zero("_BacklightApplyGlobalMaskIndex") || !Zero("_BacklightReceiveShadow"))) return false;
            var keywords = new SortedSet<string>(m.shaderKeywords, StringComparer.Ordinal);
            if (mixed) keywords.Add("POI_BACKLIGHT");
            features = string.Join(",", keywords);
            var catalog = new ParameterCatalog(m);
            if (PoiyomiNative.Tint(m)) catalog.Add("_Color");
            if (m.GetTexture("_BumpMap") != null) catalog.Add("_BumpScale", 0, 10);
            if (On("_UseBump2ndMap", "POI_BUMP2NDMAP") && m.GetTexture("_Bump2ndMap") != null)
                catalog.Add("_Bump2ndScale", -10, 10);
            if (On("_ShadingEnabled", "VIGNETTE_MASKED") && m.GetFloat("_LightingMode") == 1 &&
                PoiyomiNative.MultilayerOnly(m) && Zero("_ShadowMaskType")) catalog.Shadow(true, true, true);
            if ((light || mixed) && Zero("_BacklightApplyGlobalMaskIndex")) catalog.Backlight("_BacklightEnabled", mixed, true);
            if (On("_MochieBRDF", "MOCHIE_PBR"))
            {
                catalog.Add("_MochieMetallicMultiplier");
                catalog.Add("_MochieRoughnessMultiplier");
            }
            if (On("_StylizedSpecular", "POI_STYLIZED_StylizedSpecular") &&
                On("_StylizedReflectionMode", "_STYLIZEDREFLECTIONMODE_LILTOON") &&
                !m.IsKeywordEnabled("_STYLIZEDREFLECTIONMODE_UNITYCHAN") && m.GetFloat("_UseReflection") == 1)
                catalog.Reflection();
            if (On("_EnableRimLighting", "_GLOSSYREFLECTIONS_OFF") && Zero("_RimLightColorThemeIndex") &&
                Zero("_RimApplyAlpha") && Zero("_Rim2ApplyAlpha") && Zero("_RimApplyGlobalMaskIndex") &&
                Zero("_Rim2ApplyGlobalMaskIndex") && Zero("_RimMaskOnlyMask") && Zero("_Rim2MaskOnlyMask") &&
                keywords.Count(k => k.StartsWith("_RIMSTYLE_", StringComparison.Ordinal)) == 1)
            {
                if (Zero("_RimStyle") && keywords.Contains("_RIMSTYLE_POIYOMI"))
                {
                    catalog.Add("_RimLightColor");
                    catalog.Add("_RimBlendStrength");
                    catalog.Add("_RimBaseColorMix");
                    catalog.Add("_RimBrightness", 0, 10);
                    catalog.Add("_RimStrength", 0, 20);
                    catalog.Add("_RimWidth");
                    catalog.Add("_RimBlur");
                    catalog.Add("_RimPower", 0, 10);
                }
                if (m.GetFloat("_RimStyle") == 2 && keywords.Contains("_RIMSTYLE_LILTOON")) catalog.Rim(true);
            }
            if (On("_EnableEmission", "_EMISSION") && Zero("_EmissionColorThemeIndex"))
            {
                catalog.Add("_EmissionColor");
                catalog.Add("_EmissionStrength", 0, 20);
            }
            return catalog.Finish(out fields);
        }
    }
}
