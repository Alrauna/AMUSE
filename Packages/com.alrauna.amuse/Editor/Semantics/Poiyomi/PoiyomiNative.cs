using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// Bundled 9.3, 10.0.29 and 10.0.32 Main only. All changed names are outside
    /// the Standard and Toon Standard fallback surfaces. Hidden grants no
    /// extra rights: POI_SAFE_RGB0 also reads untinted _MainTex.rgb.
    /// </summary>
    internal static class PoiyomiNative
    {
        // Feature-specific review, not inherited by the next stock or alpha row.
        private const string Bundled93 = "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4";
        private const string Main10029 = "86241bb5aa720be7b281c0f9a701fbb735a753c5e50278445bf65566e1413448";
        // Native equation review: docs/decisions.md, 2026-12-23.
        private const string Main10032 = "585c588c59cdd4e6f16db6b44c9c485718cbdd95f73c66fbfa4819ffcd2f883d";

        private static bool ReviewedSurface(string hash) =>
            hash == Main10032 || hash == PoiyomiSourceAttestation.TenZero33MainNormalizedSourceHash;

        internal static bool Admits(Material m)
        {
            if (m == null || !PoiyomiStockMerge.Admits(m, Array.Empty<string>(), Array.Empty<string>()) ||
                !PoiyomiSourceAttestation.TryAttestMaterial(m, out var row)) return false;

            var fallback = m.GetTag("VRCFallback", false, string.Empty);
            if (fallback != string.Empty && fallback != "Standard" && fallback != "Hidden" &&
                !string.Equals(fallback, "toonstandard", StringComparison.OrdinalIgnoreCase)) return false;
            return (row.Generation == PoiyomiShaderGeneration.V93 && row.NormalizedSourceHash == Bundled93) ||
                   (row.Generation == PoiyomiShaderGeneration.V100 &&
                    (row.NormalizedSourceHash == Main10029 || ReviewedSurface(row.NormalizedSourceHash)));
        }

        internal static string OutlineSurfaceRefusal(Material material)
        {
            if (!PoiyomiSourceAttestation.TryAttestMaterial(material, out var row) || !ReviewedSurface(row.NormalizedSourceHash))
                return "The outline needs a verified Poiyomi 10.0.32 or 10.0.33 Main shader.";
            return OpaqueRefusal(material) ?? (material.GetTag("VRCFallback", false, string.Empty) is "" or "Standard" or "Hidden"
                ? null : "The outline fallback is not supported.");
        }

        internal static bool Surface(Material material) => Admits(material) && Opaque(material) &&
            PoiyomiSourceAttestation.TryAttestMaterial(material, out var row) && ReviewedSurface(row.NormalizedSourceHash);

        // _RimColor feeds only the _RIMSTYLE_LILTOON branch. The Study
        // may ignore secondary fallback RGB, never its alpha or base color.
        internal static bool RimInactive(Material m, Func<string, bool> written) =>
            !written("_EnableRimLighting") && !written("_RimStyle") &&
            m.GetFloat("_EnableRimLighting") == 0 && !m.IsKeywordEnabled("_GLOSSYREFLECTIONS_OFF") &&
            !m.IsKeywordEnabled("_RIMSTYLE_LILTOON") && m.GetFloat("_RimStyle") == 0;

        internal static bool OpacityStatic(Func<string, bool> written) =>
            !written(PoiyomiProperties.AlphaForceOpaque) && !written(PoiyomiProperties.AlphaToCoverage) &&
            !written("_BSSEnabled") && !written(PoiyomiProperties.Mode);

        internal static bool Supports(Material m, NativeMetric metric, Func<string, bool> written) =>
            metric == NativeMetric.Shadow && Admits(m) && Opaque(m) && OpacityStatic(written) &&
            !written("_LightingMode") && !written("_ShadingEnabled") && !written("_ShadowMaskType") &&
            !written("_ShadowStrengthMaskPan") && !written("_ShadowStrengthMaskUV") &&
            m.GetFloat("_ShadowMaskType") == 0 && m.GetFloat("_ShadingEnabled") == 1 &&
            m.IsKeywordEnabled("VIGNETTE_MASKED") && m.GetFloat("_LightingMode") == 1 && MultilayerOnly(m);

        internal const string SecondMask = "_Matcap2Mask";

        // 9.3 samples twice; 10.0.29 shares matcap2MaskSample. Both use
        // sampler_MainTex and index the same two channels in Base and Add.
        // Keep A even if smoothness is disabled. Never touch _MatcapMask:
        // that first mask has a Toon Standard fallback consumer.
        internal static string PackingRefusal(Material m, Func<string, bool> written)
        {
            if (!Admits(m) || m.GetFloat("_ShadingEnabled") != 1 || !m.IsKeywordEnabled("VIGNETTE_MASKED") ||
                m.GetFloat("_LightingMode") != 1 || !MultilayerOnly(m) || m.GetFloat("_ShadowMaskType") != 0 ||
                m.GetFloat("_Matcap2Enable") != 1 || !m.IsKeywordEnabled("COLOR_GRADING_HDR_3D"))
                return "unreviewed shadow or second MatCap branch";
            if (written("_Matcap2MaskChannel") || m.GetFloat("_Matcap2MaskChannel") != 1)
                return "_Matcap2MaskChannel must select static green";
            if (written("_Matcap2MaskSmoothnessChannel") || m.GetFloat("_Matcap2MaskSmoothnessChannel") != 3)
                return "second MatCap smoothness channel must remain alpha";
            if (written("_LightingMode") || written("_ShadingEnabled") || written("_ShadowMaskType") ||
                written("_Matcap2Enable") || written(SecondMask) || written("_ShadowStrengthMask"))
                return "dynamic mask or feature writer";
            return null;
        }

        internal static IEnumerable<string> Irrelevant(Material m)
        {
            if (!Admits(m)) yield break;
            // Only the flat-normal branch reads either control, in both generations.
            if (m.GetFloat("_ShadowMaskType") == 0)
            {
                yield return "_ShadowFlatBorder";
                yield return "_ShadowFlatBlur";
            }

            // Panning the default white texture is neutral. Thry removes
            // the unbound sample altogether and starts its value at one.
            if (m.GetTexture("_ShadowStrengthMask") == null) yield return "_ShadowStrengthMaskPan";
        }

        internal static IEnumerable<(string Color, string Texture, bool Mask)> Bakes(Material m)
        {
            if (!Admits(m)) yield break;
            // ApplyBacklight: 9.3 multiplies RGB, 10.0.29 multiplies RGBA and
            // reads the resulting alpha separately. Neither input alpha moves.
            if (m.GetFloat("_BacklightEnabled") == 1 && m.IsKeywordEnabled("POI_BACKLIGHT") &&
                m.GetTexture("_BacklightColorTex") is Texture2D)
            {
                var c = m.GetColor("_BacklightColor");
                if (Binary(c.r) && Binary(c.g) && Binary(c.b))
                    yield return ("_BacklightColor", "_BacklightColorTex", false);
            }

            // Only multilayer math uses strength * mask.r in both Base and Add.
            // The unmasked light factors differ by generation and stay in the shader.
            if (m.GetFloat("_ShadowMaskType") == 0 && Binary(m.GetFloat("_ShadowStrength")) &&
                m.GetTexture("_ShadowStrengthMask") is Texture2D && m.GetFloat("_ShadingEnabled") == 1 &&
                m.IsKeywordEnabled("VIGNETTE_MASKED") && m.GetFloat("_LightingMode") == 1 &&
                MultilayerOnly(m))
                yield return ("_ShadowStrength", "_ShadowStrengthMask", true);
        }

        private static bool Binary(float value) => value == 0 || value == 1;

        internal static bool SurfaceInput(Material m, string name) =>
            m.GetFloat(name + "UV") == 0 && m.GetVector(name + "Pan").Equals(Vector4.zero) &&
            (name == "_ShadowStrengthMask" ? m.GetFloat("_ShadowMaskType") == 0 && m.GetFloat("_ShadingEnabled") == 1 &&
                m.IsKeywordEnabled("VIGNETTE_MASKED") && m.GetFloat("_LightingMode") == 1 && MultilayerOnly(m) :
                name == "_BacklightColorTex" && m.GetFloat("_BacklightEnabled") == 1 && m.IsKeywordEnabled("POI_BACKLIGHT"));

        internal static bool Tint(Material m) => m.GetFloat("_ColorThemeIndex") == 0 &&
            m.GetFloat("_MainColorAdjustToggle") == 0 && !m.IsKeywordEnabled("COLOR_GRADING_HDR") &&
            m.GetFloat("_BackFaceEnabled") == 0 && !m.IsKeywordEnabled("POI_BACKFACE") &&
            m.GetFloat("_VideoEffectsEnable") == 0 && !m.IsKeywordEnabled("POI_VIDEO_EFFECTS") &&
            m.GetFloat("_DecalEnabled") == 0 && m.GetFloat("_DecalEnabled1") == 0 &&
            m.GetFloat("_DecalEnabled2") == 0 && m.GetFloat("_DecalEnabled3") == 0;

        internal static bool MultilayerOnly(Material m)
        {
            const string multilayer = "_LIGHTINGMODE_MULTILAYER_MATH";
            if (!m.IsKeywordEnabled(multilayer)) return false;
            foreach (var keyword in m.shaderKeywords)
                if (keyword != multilayer && keyword.StartsWith("_LIGHTINGMODE_", StringComparison.Ordinal))
                    return false;
            return true;
        }

        private static bool Opaque(Material m) => OpaqueRefusal(m) == null;

        private static string OpaqueRefusal(Material m)
        {
            if (m.GetFloat(PoiyomiProperties.Mode) != 0) return "The outline needs opaque mode.";
            if (m.GetFloat(PoiyomiProperties.AlphaForceOpaque) != 1) return "The outline needs forced opacity.";
            if (m.GetFloat(PoiyomiProperties.AlphaToCoverage) != 0) return "The outline cannot use alpha to coverage.";
            if (m.GetFloat("_BSSEnabled") != 0 || m.IsKeywordEnabled("POIBS_ENABLE")) return "The outline cannot use BSS.";
            return null;
        }

        internal static IEnumerable<string> Scalars(Material m)
        {
            // RGB-to-luminance lerp in light data. Force opacity after rim and
            // matcap intensity writers; exclude the later emission-to-alpha path.
            if (!Admits(m) || !Opaque(m)) yield break;
            var weight = m.GetFloat("_LightingMonochromatic");
            if (weight >= 0 && weight <= 1) yield return "_LightingMonochromatic";
        }
    }
}
