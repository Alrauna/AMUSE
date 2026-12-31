using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine.Rendering;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.LilToon
{
    /// <summary>
    /// Stock opaque 2.4.1 only. None of these names is a Standard, Toon
    /// Standard or Unlit/Texture fallback input. In particular Hidden does
    /// not relax the proof: lilToneCorrection precedes _Color, so even a
    /// nominally neutral HSVG does not authorize a main texture bake.
    /// </summary>
    internal static class LilToonNative
    {
        internal static bool Admits(Material m) => Admits(m, out _);

        internal static bool Admits(Material m, out LilToonSourceEvidence source)
        {
            source = null;
            const string stamp = LilToonSourceAttestation.ShaderFormatVersionProperty;
            if (m == null || m.shader == null ||
                m.shader.name != LilToonSourceAttestation.SupportedShaderName || !m.HasProperty(stamp) ||
                string.IsNullOrEmpty(AssetDatabase.GetAssetPath(m.shader)))
                return false;

            var fallback = m.GetTag("VRCFallback", false, string.Empty);
            if (fallback != string.Empty && fallback != "Standard" && fallback != "Hidden" &&
                !string.Equals(fallback, "toonstandard", StringComparison.OrdinalIgnoreCase)) return false;

            var identity = new CapturedMaterialEvidence(true, m.shader.name, false, default,
                Array.Empty<CapturedMaterialEvidence.PresenceEntry>(),
                new[] { new CapturedMaterialEvidence.ScalarEntry(stamp, true, m.GetFloat(stamp)) },
                Array.Empty<CapturedMaterialEvidence.ColorEntry>(),
                Array.Empty<CapturedMaterialEvidence.VectorEntry>(),
                Array.Empty<CapturedMaterialEvidence.TextureEntry>(), Array.Empty<CapturedTextureEvidence>());
            source = LilToonSourceAttestation.GatherSourceEvidence(m.shader, identity);
            return source.HasPackage && source.PackageVersion == "2.4.1" &&
                   LilToonSourceAttestation.TryVerifyExactRowIdentity(source) &&
                   m.renderQueue <= 2500 && m.GetFloat("_ZWrite") == 1 && m.GetFloat("_ZTest") == 4 &&
                   m.GetFloat("_SrcBlend") == 1 && m.GetFloat("_DstBlend") == 0 && m.GetFloat("_BlendOp") == 0 &&
                   m.GetFloat("_StencilPass") == 0 && m.GetFloat("_StencilFail") == 0 &&
                   m.GetFloat("_StencilZFail") == 0;
        }

        // Forward and shadow paths form uvMain from UV0 and _MainTex_ST.
        // Exclude independent readers, including absent channels supplied as UV0.
        internal static bool TryMainMapping(Material material, out UvMapping mapping, out string detail)
        {
            mapping = default;
            detail = "Requires stock opaque lilToon 2.4.1 with hidden fallback.";
            if (!Admits(material) || material.GetTag("VRCFallback", false) != "Hidden") return false;
            detail = "An assigned 2D main image and static UV0 are required.";
            if (!(material.GetTexture("_MainTex") is Texture2D image) ||
                material.shaderKeywords.Length != 0 ||
                !material.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero)) return false;
            var reads = new AtlasMeshChannelReads();
            detail = LilToonAtlasTables.MainColor.UnheldRequiredValue(material, reads);
            if (detail != null) return false;
            detail = "Another effect reads mesh coordinates.";
            if (reads.Reads.Count != 0) return false;
            var shader = material.shader;
            for (int i = 0; i < shader.GetPropertyCount(); i++)
            {
                string name = shader.GetPropertyName(i);
                if (shader.GetPropertyType(i) == ShaderPropertyType.Texture)
                {
                    if (name == "_MainTex") continue;
                    var other = material.GetTexture(name);
                    if (!other || (name == "_BaseMap" || name == "_BaseColorMap") && other == image) continue;
                }
                else if (!name.StartsWith("_Use", StringComparison.Ordinal) || material.GetFloat(name) == 0) continue;
                detail = name + " has an independent input.";
                return false;
            }
            detail = "The main transform is not a finite static saved value.";
            var scale = material.GetTextureScale("_MainTex");
            var offset = material.GetTextureOffset("_MainTex");
            if (!float.IsFinite(scale.x) || !float.IsFinite(scale.y) ||
                !float.IsFinite(offset.x) || !float.IsFinite(offset.y)) return false;
            using var so = new SerializedObject(material);
            var pairs = so.FindProperty("m_SavedProperties.m_TexEnvs");
            var colors = so.FindProperty("m_SavedProperties.m_Colors");
            if (pairs == null || colors == null) return false;
            for (int i = 0; i < colors.arraySize; i++)
                if (colors.GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue == "_MainTex_ST") return false;
            int found = 0;
            for (int i = 0; i < pairs.arraySize; i++)
            {
                var pair = pairs.GetArrayElementAtIndex(i);
                if (pair.FindPropertyRelative("first").stringValue != "_MainTex") continue;
                var value = pair.FindPropertyRelative("second");
                if (++found > 1 || !value.FindPropertyRelative("m_Scale").vector2Value.Equals(scale) ||
                    !value.FindPropertyRelative("m_Offset").vector2Value.Equals(offset) ||
                    value.FindPropertyRelative("m_Texture").objectReferenceValue != image) return false;
            }
            if (found != 1) return false;
            mapping = new UvMapping(0, scale, offset);
            detail = null;
            return true;
        }

        // lilGetShading reads the strength mask with trilinear-repeat at
        // fd.uvMain (not the mask ST). Keep the scalar live; the new mask
        // selects between zero and that scalar before any dynamic lighting.
        internal static string ParameterRefusal(Material m, Func<string, bool> written)
        {
            if (!Supports(m, NativeMetric.Shadow, written)) return "unreviewed shadow branch";
            if (m.GetTexture("_ShadowStrengthMask") != null) return "occupied shadow strength mask";
            if (m.GetFloat("_UseParallax") != 0) return "parallax changes UV0";
            if (m.GetFloat("_ShiftBackfaceUV") != 0 || !m.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero) ||
                !m.GetTextureOffset("_MainTex").Equals(Vector2.zero) || !m.GetTextureScale("_MainTex").Equals(Vector2.one))
                return "transformed main UV0";
            return null;
        }

        internal static bool LayerControl(string name) => name == "_UseMain2ndTex" || name == "_Color2nd" ||
            name == "_AudioLink2Main2nd" || name.StartsWith("_Main2nd", StringComparison.Ordinal);

        internal static bool FoldControl(string name) => LayerControl(name) || name == "_UseMain3rdTex" ||
            name == "_Color3rd" || name == "_AudioLink2Main3rd" || name.StartsWith("_Main3rd", StringComparison.Ordinal);

        // Main2nd then Main3rd precede lighting. Both use their own
        // texture samplers; the later Base/Add blends have zero weight
        // only at full EnableLighting. Never replace _MainTex or _Color.
        internal static string FoldRefusal(Material m)
        {
            var reason = LayerRefusal(m);
            if (reason != null) return reason;
            if (!Admits(m, out var source) || !source.CompiledFeatures.Contains("LIL_FEATURE_MAIN3RD") ||
                !source.CompiledFeatures.Contains("LIL_FEATURE_Main3rdTex") || m.GetFloat("_UseMain3rdTex") != 1)
                return "missing active third layer sample";
            if (m.GetFloat("_Main3rdEnableLighting") != 1) return "third layer has post-lighting work";
            var fade = m.GetVector("_Main3rdDistanceFade");
            if (m.GetFloat("_Main3rdTexAlphaMode") != 0 || m.GetFloat("_Main3rdTexBlendMode") != 0 ||
                m.GetFloat("_Main3rdTexIsMSDF") != 0 || m.GetFloat("_Main3rdTexIsDecal") != 0 ||
                m.GetFloat("_AudioLink2Main3rd") != 0 || m.GetVector("_Main3rdDissolveParams").x != 0 ||
                m.GetTexture("_Main3rdBlendMask") != null || fade.z != 0 || fade.x == fade.y ||
                !m.GetVector("_Main3rdTex_ScrollRotate").Equals(Vector4.zero) ||
                !m.GetVector("_Main3rdTexDecalAnimation").Equals(new Vector4(1, 1, 1, 30)) ||
                m.GetFloat("_Main3rdTex_UVMode") != 0 || !m.GetColor("_Color2nd").Equals(Color.white) ||
                !m.GetColor("_Color3rd").Equals(Color.white)) return "unsupported third layer blend, tint or dynamic control";
            if (m.GetFloat("_UseParallax") != 0 || !Plain("_Main2ndTex") || !Plain("_Main3rdTex"))
                return "layer UVs must coincide without decal or parallax";
            return null;

            bool Plain(string texture) => m.GetFloat(texture + "Angle") == 0 && m.GetFloat(texture + "_Cull") == 0 &&
                m.GetFloat(texture + "IsLeftOnly") == 0 && m.GetFloat(texture + "IsRightOnly") == 0 &&
                m.GetFloat(texture + "ShouldCopy") == 0 && m.GetFloat(texture + "ShouldFlipCopy") == 0 &&
                m.GetFloat(texture + "ShouldFlipMirror") == 0 && m.GetTextureOffset(texture).Equals(Vector2.zero) &&
                m.GetTextureScale(texture).Equals(Vector2.one) &&
                m.GetVector(texture + "DecalSubParam").Equals(new Vector4(1, 1, 0, 1));
        }

        // A zero-alpha sample leaves both normal blends at weight zero,
        // including ForwardAdd's compensating lerp. Dissolve has a separate
        // emission consumer, MSDF replaces alpha, and layer alpha modes can
        // promote the blend weight to one. None is covered by this recipe.
        internal static string LayerRefusal(Material m)
        {
            if (!Admits(m, out var source) || !source.CompiledFeatures.Contains("LIL_FEATURE_MAIN2ND") ||
                !source.CompiledFeatures.Contains("LIL_FEATURE_Main2ndTex") || m.GetFloat("_UseMain2ndTex") != 1)
                return "missing active second layer sample";
            if (m.GetVector("_Main2ndDissolveParams").x != 0) return "independent layer dissolve emission";
            var fade = m.GetVector("_Main2ndDistanceFade");
            var tint = m.GetColor("_Color2nd");
            if (m.GetFloat("_Main2ndTexAlphaMode") != 0 || m.GetFloat("_Main2ndTexBlendMode") != 0 ||
                m.GetFloat("_Main2ndTexIsMSDF") != 0 || m.GetFloat("_Main2ndTexIsDecal") != 0 ||
                m.GetFloat("_AudioLink2Main2nd") != 0 || m.GetFloat("_Main2ndEnableLighting") != 1 ||
                m.GetTexture("_Main2ndBlendMask") != null || fade.z != 0 || fade.x == fade.y ||
                !m.GetVector("_Main2ndTex_ScrollRotate").Equals(Vector4.zero) ||
                !m.GetVector("_Main2ndTexDecalAnimation").Equals(new Vector4(1, 1, 1, 30)) ||
                m.GetFloat("_Main2ndTex_UVMode") != 0 || !(tint.a >= 0 && tint.a <= 1) ||
                !(tint.r >= 0 && tint.g >= 0 && tint.b >= 0 && tint.maxColorComponent <= 1))
                return "unsupported layer alpha, blend or dynamic control";
            return null;
        }

        internal static bool RimInactive(Material m, Func<string, bool> written) =>
            !written("_UseRim") && m.GetFloat("_UseRim") == 0;

        // lil_common_functions: desktop (RG / DXT5nm), not ASTC or RGB.
        internal static Vector2 UnpackXY(Color sample) =>
            new Vector2(sample.a * sample.r * 2 - 1, sample.g * 2 - 1);

        internal static Vector3 Decoded(Vector2 normal, float scale)
        {
            var xy = normal * scale;
            return new Vector3(xy.x, xy.y, Mathf.Sqrt(1 - xy.sqrMagnitude));
        }

        internal static double Roughness(float smoothness) => (1f - smoothness) * (1f - smoothness);

        internal static bool Supports(Material m, NativeMetric metric, Func<string, bool> written)
        {
            if (!Admits(m, out var source)) return false;
            var features = source.CompiledFeatures;
            switch (metric)
            {
                case NativeMetric.Shadow:
                    // Mask type 0 consumes only R. Without the sample, black
                    // cannot be substituted for the live strength.
                    return !written("_UseShadow") && !written("_ShadowMaskType") &&
                        !written("_ShadowStrengthMaskLOD") && m.GetFloat("_UseShadow") == 1 &&
                        m.GetFloat("_ShadowMaskType") == 0 && features.Contains("LIL_FEATURE_SHADOW") &&
                        features.Contains("LIL_FEATURE_ShadowStrengthMask");
                case NativeMetric.Roughness:
                    // lilReflection: (1 - smoothness)^2 only without GSAA,
                    // texture modulation and anisotropic perceptual roughness.
                    return !written("_UseReflection") && !written("_SmoothnessTex") &&
                        !written("_GSAAStrength") && !written("_UseAnisotropy") &&
                        m.GetFloat("_UseReflection") == 1 && m.GetTexture("_SmoothnessTex") == null &&
                        m.GetFloat("_GSAAStrength") == 0 && m.GetFloat("_UseAnisotropy") == 0 &&
                        features.Contains("LIL_FEATURE_REFLECTION");
                case NativeMetric.Backlight:
                    return !written("_UseBacklight") && !written("_BacklightColorTex") &&
                        m.GetFloat("_UseBacklight") == 1 && m.GetTexture("_BacklightColorTex") == null &&
                        features.Contains("LIL_FEATURE_BACKLIGHT");
                case NativeMetric.Normal:
                    // The first normal is +Z so lilBlendNormal returns exactly
                    // the second decoded tangent normal. Opaque forces alpha 1.
                    return !written("_UseBumpMap") && !written("_UseBump2ndMap") &&
                        !written("_Bump2ndScaleMask") && !written("_Bump2ndMap_UVMode") &&
                        m.GetFloat("_UseBumpMap") == 0 && m.GetFloat("_UseBump2ndMap") == 1 &&
                        m.GetTexture("_Bump2ndScaleMask") == null && features.Contains("LIL_FEATURE_Bump2ndMap");
                default:
                    return false;
            }
        }

        internal static IEnumerable<string> Irrelevant(Material m)
        {
            if (!Admits(m)) yield break;
            // lilGetShading: type 1 uses both; type 2 also reads blur in its SDF.
            if (m.GetFloat("_ShadowMaskType") == 0)
            {
                yield return "_ShadowFlatBorder";
                yield return "_ShadowFlatBlur";
            }

            // An unbound strength map is white at every derivative.
            if (m.GetTexture("_ShadowStrengthMask") == null) yield return "_ShadowStrengthMaskLOD";
        }

        internal static bool SurfaceInput(Material m, LilToonSourceEvidence source, string property)
        {
            var features = source.CompiledFeatures;
            if (property == "_ShadowStrengthMask")
                return m.GetFloat("_UseShadow") == 1 && m.GetFloat("_ShadowMaskType") == 0 &&
                    m.GetFloat("_ShadowStrengthMaskLOD") == 0 && features.Contains("LIL_FEATURE_SHADOW") &&
                    features.Contains("LIL_FEATURE_ShadowStrengthMask");
            return property == "_BacklightColorTex" && m.GetFloat("_UseBacklight") == 1 &&
                features.Contains("LIL_FEATURE_BACKLIGHT") && features.Contains("LIL_FEATURE_BacklightColorTex");
        }

        internal static bool Tint(Material m) => m.GetVector("_MainTexHSVG").Equals(new Vector4(0, 1, 1, 1)) &&
            m.GetFloat("_MainGradationStrength") == 0 && m.GetTexture("_MainColorAdjustMask") == null &&
            m.GetFloat("_UseMain2ndTex") == 0 && m.GetFloat("_UseMain3rdTex") == 0;

        internal static IEnumerable<(string Color, string Texture, bool Mask)> Bakes(Material m)
        {
            if (!Admits(m, out var source)) yield break;
            // The canonical pass hash deliberately ignores generated feature defines.
            // A stripped texture sample leaves the multiplier live on its own.
            var features = source.CompiledFeatures;
            if (m.GetFloat("_UseBacklight") == 1 && m.GetTexture("_BacklightColorTex") is Texture2D &&
                features.Contains("LIL_FEATURE_BACKLIGHT") && features.Contains("LIL_FEATURE_BacklightColorTex"))
            {
                // lilBacklight multiplies before view/light modulation. Both alphas stay live.
                var c = m.GetColor("_BacklightColor");
                if (Binary(c.r) && Binary(c.g) && Binary(c.b))
                    yield return ("_BacklightColor", "_BacklightColorTex", false);
            }

            // Both ForwardBase and the optional ForwardAdd shadow path use the
            // same strength * mask.r. Neither Meta nor ShadowCaster reads it.
            if (m.GetFloat("_UseShadow") == 1 && m.GetFloat("_ShadowMaskType") == 0 &&
                m.GetTexture("_ShadowStrengthMask") is Texture2D && Binary(m.GetFloat("_ShadowStrength")) &&
                features.Contains("LIL_FEATURE_SHADOW") && features.Contains("LIL_FEATURE_ShadowStrengthMask"))
                yield return ("_ShadowStrength", "_ShadowStrengthMask", true);
        }

        private static bool Binary(float value) => value == 0 || value == 1;

        internal static IEnumerable<string> Scalars(Material m)
        {
            if (!Admits(m)) yield break;
            // lil_common_macro: lerp(lightColor, lilGray(lightColor), weight).
            // The opaque path establishes coverage before lighting.
            var weight = m.GetFloat("_MonochromeLighting");
            if (weight >= 0 && weight <= 1) yield return "_MonochromeLighting";
        }
    }
}
