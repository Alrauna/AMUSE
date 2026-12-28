using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class SurfaceInputs
    {
        private static readonly AtlasCompanionRoute Mask = new AtlasCompanionRoute(SurfaceRecipe.Shadow,
            AtlasCompanionSampler.InlineTrilinearRepeat, Array.Empty<(string, Vector4)>(),
            new[] { "_UseShadow", "_ShadowMaskType", "_ShadowStrengthMaskLOD" }, (_, __) => AtlasRouteUse.Uv0);
        private static readonly AtlasCompanionRoute Light = new AtlasCompanionRoute(SurfaceRecipe.Backlight,
            AtlasCompanionSampler.Member, new[] { ("_BacklightColorTex_ST", new Vector4(1, 1, 0, 0)) },
            new[] { "_UseBacklight" }, (_, __) => AtlasRouteUse.Uv0);

        private static readonly AtlasCompanionRoute Blend = new AtlasCompanionRoute("_EmissionBlendMask",
            AtlasCompanionSampler.Member, new[] { ("_EmissionBlendMask_ST", new Vector4(1, 1, 0, 0)),
                ("_EmissionBlendMask_ScrollRotate", Vector4.zero) }, new[] { "_UseEmission" }, (_, __) => AtlasRouteUse.Uv0);

        internal static AtlasCompanionRoute EmissionMask(Material m) => m.HasTexture("_EmissionBlendMask") &&
            m.GetTexture("_EmissionBlendMask") != null && m.GetFloat("_UseEmission") == 1 &&
            LilToonNative.Admits(m, out var source) && source.CompiledFeatures.Contains("LIL_FEATURE_EmissionBlendMask") ? Blend : null;

        internal static AtlasCompanionRoute Companion(Material m, string name)
        {
            if (name != SurfaceRecipe.Shadow && name != SurfaceRecipe.Backlight ||
                !LilToonNative.Admits(m, out var source) || !LilToonNative.SurfaceInput(m, source, name)) return null;
            return name == SurfaceRecipe.Shadow ? Mask : Light;
        }

        internal static bool Capture(AtlasUseOutcome slot, SurfaceChanges changes, float limit,
            bool recompress, out SurfaceRecipe recipe, SurfaceImages images = null, bool outline = false)
        {
            recipe = default;
            var m = slot.Material;
            bool poi = !LilToonNative.Admits(m, out var lil);
            if (poi && !(outline ? PoiyomiOutline.Admits(m) : PoiyomiNative.Surface(m)) || MaterialKeyWalker.UnmappedFallback(slot, images) != null) return false;
            var fallback = m.GetTag("VRCFallback", false, string.Empty);
            var tint = Color.white;
            var main = (Texture2D)slot.MemberTexture;
            if ((changes & SurfaceChanges.Tint) != 0)
            {
                if (QualitySettings.activeColorSpace != ColorSpace.Linear ||
                    fallback != "Standard" && fallback != "Hidden" && fallback.Length != 0 ||
                    !MaterialKeyWalker.TrySavedColor(m, "_Color", out var saved) ||
                    !(saved.r >= 0 && saved.r <= 1 && saved.g >= 0 && saved.g <= 1 && saved.b >= 0 && saved.b <= 1 &&
                      saved.a >= 0 && saved.a <= 1) || !(poi ? PoiyomiNative.Tint(m) : LilToonNative.Tint(m)) ||
                    main.format != TextureFormat.RGB24 && main.format != TextureFormat.RGBA32 &&
                    !(recompress && (main.format == TextureFormat.DXT1 || main.format == TextureFormat.DXT5))) return false;
                var index = m.shader.FindPropertyIndex("_Color");
                if (index < 0 || m.shader.GetPropertyType(index) != ShaderPropertyType.Color ||
                    (m.shader.GetPropertyFlags(index) & ShaderPropertyFlags.HDR) != 0) return false;
                tint = saved.linear;
                foreach (var c in slot.Use.Companions) if (c.SourceTextureInstanceId == main.GetInstanceID()) return false;
                if (AtlasUseCapture.AttestRow(m, out _, out var table) != AtlasUseRefusal.None ||
                    slot.Use.PageAliasProperties.Any(name => !table.MemberCopyProperties.Contains(name))) return false;
            }
            if (!Read(SurfaceRecipe.Shadow, out var mask) || !Read(SurfaceRecipe.Backlight, out var light)) return false;
            var features = poi ? m.shaderKeywords : lil.CompiledFeatures;
            recipe = new SurfaceRecipe(changes, tint, limit, 0, MergeUseCapture.StockKey(m), mask, light, poi,
                !poi && lil.CompiledFeatures.Contains("LIL_FEATURE_MAIN_TONE_CORRECTION"), fallback.Length == 0,
                string.Join(";", features.OrderBy(f => f, StringComparer.Ordinal)));
            return true;

            bool Read(string name, out SurfaceInput input)
            {
                input = default;
                if (!SurfaceRecipe.Routed(changes, name)) return true;
                if (!(m.GetTexture(name) is Texture2D texture) || texture.dimension != TextureDimension.Tex2D ||
                    texture == main || AtlasUseCapture.SourceAssetProblem(texture) != null ||
                    !(poi ? PoiyomiNative.SurfaceInput(m, name) : LilToonNative.SurfaceInput(m, lil, name))) return false;
                var scale = m.GetTextureScale(name);
                var offset = m.GetTextureOffset(name);
                var st = new Vector4(scale.x, scale.y, offset.x, offset.y);
                for (int i = 0; i < 4; i++) if (!float.IsFinite(st[i])) return false;
                var sampler = !poi && name == SurfaceRecipe.Shadow
                    ? new AtlasSamplerFacts(FilterMode.Trilinear, UnityEngine.TextureWrapMode.Repeat,
                        UnityEngine.TextureWrapMode.Repeat, 0, 0) : slot.Use.Sampler;
                if (!poi && name == SurfaceRecipe.Shadow && !st.Equals(new Vector4(1, 1, 0, 0))) return false;
                input = new SurfaceInput(name, texture.GetInstanceID(), texture.width, texture.height,
                    texture.mipmapCount, texture.graphicsFormat, sampler, st);
                return true;
            }
        }
    }
}
