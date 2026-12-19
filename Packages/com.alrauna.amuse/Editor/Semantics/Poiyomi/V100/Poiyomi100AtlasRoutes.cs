using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Alrauna.Amuse.Editor.Semantics.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The reviewed atlas route data of the Poiyomi Toon 10.0.29 rows,
    /// main and Two Pass. Every entry comes from the 10.0.29 source
    /// text, not from the 9.3 route (2026-12-18 Poiyomi 10.0 atlas
    /// review, docs/decisions.md "Attestation"). Each entry cites its
    /// ledger row.
    /// <para>
    /// The review admits a keyword only when the code that it adds to
    /// the admitted variants reads no mesh coordinate and samples no
    /// texture, or when every such read is a reviewed route. The
    /// allowed list is an allow list, so every other keyword refuses
    /// with <c>KeywordNotAllowed</c>. Most feature keywords are not
    /// reviewed yet and stay off the list.
    /// </para>
    /// <para>
    /// This class holds the main color route, the table rule, the
    /// keyword sets and the hextile mode, and joins the feature groups
    /// that each sit in their own class, as the 9.3 route does:
    /// <see cref="Poiyomi100MatcapRimEmissionRoutes"/>,
    /// <see cref="Poiyomi100LightingRoutes"/>,
    /// <see cref="Poiyomi100ColorEffectsRoutes"/>,
    /// <see cref="Poiyomi100SpecularRoutes"/>,
    /// <see cref="Poiyomi100VertexAudioRoutes"/> and
    /// <see cref="Poiyomi100UvEffectsRoutes"/>.
    /// </para>
    /// </summary>
    internal static class Poiyomi100AtlasRoutes
    {
        /// <summary>
        /// The keywords of the main route. The first six are the
        /// keywords of a fresh 10.0.29 material (P10-AT-040 to
        /// P10-AT-045). The next 30 add no mesh coordinate read and no
        /// texture sample to the admitted variants (P10-AT-046 to
        /// P10-AT-075). Hextile sampling adds reads that the main rules
        /// cover (P10-AT-120). A test re-derives the reads from the
        /// installed files.
        /// </summary>
        private static readonly string[] MainKeywords =
        {
            "VIGNETTE_MASKED", // P10-AT-040
            "_LIGHTINGMODE_FLAT", // P10-AT-041
            "_RIMSTYLE_POIYOMI", // P10-AT-042
            "_RIM2STYLE_POIYOMI", // P10-AT-043
            "_STOCHASTICMODE_DELIOT_HEITZ", // P10-AT-044
            "_STYLIZEDREFLECTIONMODE_UNITYCHAN", // P10-AT-045
            "_LIGHTINGMODE_WRAPPED", // P10-AT-046
            "POI_BLACKLIGHTMASKING", // P10-AT-047
            "POI_MIRROR", // P10-AT-048
            "POSTPROCESS", // P10-AT-049
            "POIBS_BLOOMFOG", // P10-AT-050
            "_RIMSTYLE_UTS2", // P10-AT-051
            "_RIMSTYLE_LILTOON", // P10-AT-052
            "_RIM2STYLE_UTS2", // P10-AT-053
            "_RIM2STYLE_LILTOON", // P10-AT-054
            "_STYLIZEDREFLECTIONMODE_LILTOON", // P10-AT-055
            "_STOCHASTICMODE_NONE", // P10-AT-056
            "GGX_ANISOTROPICS", // P10-AT-057
            "POI_AL_DECAL", // P10-AT-058
            "POI_AL_VOLUMECOLOR", // P10-AT-059
            "POI_MATCAP0_CUSTOM_NORMAL", // P10-AT-060
            "POI_MATCAP1_CUSTOM_NORMAL", // P10-AT-061
            "POI_MATCAP2_CUSTOM_NORMAL", // P10-AT-062
            "POI_MATCAP3_CUSTOM_NORMAL", // P10-AT-063
            "PROP_MAINGRADATIONTEX", // P10-AT-064
            "PROP_RGBMASK", // P10-AT-065
            "PROP_RGBAMETALLICMAPS", // P10-AT-066
            "PROP_RGBASMOOTHNESSMAPS", // P10-AT-067
            "PROP_REDTEXTURE", // P10-AT-068
            "PROP_GREENTEXTURE", // P10-AT-069
            "PROP_BLUETEXTURE", // P10-AT-070
            "PROP_ALPHATEXTURE", // P10-AT-071
            "PROP_RGBNORMALR", // P10-AT-072
            "PROP_RGBNORMALG", // P10-AT-073
            "PROP_RGBNORMALB", // P10-AT-074
            "PROP_RGBNORMALA", // P10-AT-075
            "_STOCHASTICMODE_HEXTILE", // P10-AT-120
        };

        /// <summary>
        /// The keywords a use may hold: the main keywords, then the
        /// keywords of each feature group.
        /// </summary>
        internal static readonly string[] AllowedKeywords = MainKeywords
            .Concat(Poiyomi100MatcapRimEmissionRoutes.AllowedKeywords)
            .Concat(Poiyomi100LightingRoutes.AllowedKeywords)
            .Concat(Poiyomi100ColorEffectsRoutes.AllowedKeywords)
            .Concat(Poiyomi100SpecularRoutes.AllowedKeywords)
            .Concat(Poiyomi100VertexAudioRoutes.AllowedKeywords)
            .Concat(Poiyomi100UvEffectsRoutes.AllowedKeywords)
            .ToArray();

        /// <summary>
        /// The textures a fresh 10.0.29 material assigns, besides the
        /// member, that no admitted variant reads: only a keyword off
        /// the allowed list samples them (P10-AT-030). The ramp and the
        /// skin and cloth lookups are read under admitted lighting
        /// modes, so they carry routes instead (P10-AT-172), as do the
        /// glyphs and the distortion flow textures since the UV effects
        /// were admitted (P10-AT-270, P10-AT-296).
        /// </summary>
        internal static readonly string[] NeutralTextures =
        {
            "_PoiSkinLUT",
        };

        /// <summary>
        /// The scalar values of the main table rule. No animation and
        /// no property block may touch one. The two main transforms
        /// are conditions too.
        /// </summary>
        private static readonly string[] MainConditionProperties =
        {
            "_MainTexUV",
            "_MainPixelMode",
            "_MainTexStochastic",
            "_AlphaSharpenedA2C",
            "_AlphaToCoverage",
            "_RenderingAOBlockerEnabled",
            "_UVSettingsTiling0",
            "_UVSettingsOffset0",
            "_UVSettingsAngle0",
            "_UVSettingsPan0",
            "_UVSettingsRotate0",
            "_UVSettingsShiftBackfaceUV",
            "_MainTex_ST",
            "_MainTexPan",
        };

        /// <summary>
        /// The scalar values of the table rule: the main ones, then
        /// those of each feature group.
        /// </summary>
        internal static readonly string[] ConditionProperties =
            MainConditionProperties
                .Concat(Poiyomi100MatcapRimEmissionRoutes.ConditionProperties)
                .Concat(Poiyomi100LightingRoutes.ConditionProperties)
                .Concat(Poiyomi100VertexAudioRoutes.ConditionProperties)
                .Concat(Poiyomi100UvEffectsRoutes.ConditionProperties)
                .ToArray();

        /// <summary>
        /// The keyword sets of both 10.0.29 rows that a material
        /// controls, that hold two or more keywords, and that declare
        /// no <c>_</c> placeholder, in declaration order (P10-AT-080).
        /// Unity draws the first keyword of such a set when a material
        /// turns on none of them (INV1, 2026-12-18), so the capture
        /// refuses that state. The order differs from the 9.3 rows. A
        /// test re-derives the list from the installed files.
        /// </summary>
        internal static readonly string[][] PlaceholderFreeKeywordSets =
        {
            new[]
            {
                "_STOCHASTICMODE_DELIOT_HEITZ",
                "_STOCHASTICMODE_HEXTILE",
                "_STOCHASTICMODE_NONE",
            },
            new[]
            {
                "_LIGHTINGMODE_TEXTURERAMP",
                "_LIGHTINGMODE_MULTILAYER_MATH",
                "_LIGHTINGMODE_SHADEMAP",
                "_LIGHTINGMODE_REALISTIC",
                "_LIGHTINGMODE_WRAPPED",
                "_LIGHTINGMODE_SKIN",
                "_LIGHTINGMODE_FLAT",
                "_LIGHTINGMODE_CLOTH",
                "_LIGHTINGMODE_SDF",
            },
            new[]
            {
                "_RIMSTYLE_POIYOMI",
                "_RIMSTYLE_UTS2",
                "_RIMSTYLE_LILTOON",
            },
            new[]
            {
                "_RIM2STYLE_POIYOMI",
                "_RIM2STYLE_UTS2",
                "_RIM2STYLE_LILTOON",
            },
            new[]
            {
                "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                "_STYLIZEDREFLECTIONMODE_LILTOON",
            },
        };

        /// <summary>
        /// The companion routes of the admitted variants. The first four
        /// are the textures that admitted code samples with no keyword
        /// gate (P10-AT-020 to P10-AT-023); their texture assignment is
        /// the only gate. The Uzumore mask has no route, so an assigned
        /// one refuses as unlisted (P10-AT-024). The routes of each
        /// feature group follow. Most follow the standard Poiyomi
        /// pattern in 10.0.29: the selector <c>&lt;T&gt;UV</c>, the
        /// transform <c>&lt;T&gt;_ST</c> and the pan
        /// <c>&lt;T&gt;Pan</c>. The selector meanings are those of
        /// P10-AT-009.
        /// </summary>
        internal static AtlasCompanionRoute[] Routes()
        {
            var routes = new List<AtlasCompanionRoute>
            {
                // P10-AT-020: Poiyomi Toon.shader:25361 samples with
                // the sampler of _MainTex and the stochastic flag.
                PoiyomiCompanionRoutes.Standard(
                    "_BumpMap",
                    AtlasCompanionSampler.Member,
                    Array.Empty<string>(),
                    true),

                // P10-AT-021: :25172-25176, read only while
                // _MainAlphaMaskMode is not 0.
                AlphaMaskRoute(),

                // P10-AT-022: the vertex sample at :12984 reads LOD 0,
                // and the outline fragment sample at :68276 reads the
                // same selector, transform and pan. Both use the inline
                // linear repeat sampler.
                PoiyomiCompanionRoutes.Standard(
                    "_OutlineMask",
                    AtlasCompanionSampler.InlineLinearRepeat,
                    Array.Empty<string>(),
                    false),

                // P10-AT-023: :68297, the outline pass, with the
                // sampler of _MainTex.
                PoiyomiCompanionRoutes.Standard(
                    "_OutlineTexture",
                    AtlasCompanionSampler.Member,
                    Array.Empty<string>(),
                    false),
            };
            routes.AddRange(Poiyomi100MatcapRimEmissionRoutes.Routes());
            routes.AddRange(Poiyomi100LightingRoutes.Routes());
            routes.AddRange(Poiyomi100ColorEffectsRoutes.Routes());
            routes.AddRange(Poiyomi100SpecularRoutes.Routes());
            routes.AddRange(Poiyomi100VertexAudioRoutes.Routes());
            routes.AddRange(Poiyomi100UvEffectsRoutes.Routes());
            return routes.ToArray();
        }

        private static readonly string[] MainZeroScalars =
        {
            "_MainTexUV", // P10-AT-002
            "_MainPixelMode", // P10-AT-003
            "_MainTexStochastic", // P10-AT-004
        };

        /// <summary>
        /// The first table rule that the material breaks, as a
        /// sentence, or null: the main rules, then the rules of each
        /// feature group. Every compare is exact, so a NaN refuses.
        /// </summary>
        internal static string UnheldRequiredValue(Material material)
        {
            return UnheldMainValue(material) ??
                   Poiyomi100MatcapRimEmissionRoutes.UnheldRequiredValue(material) ??
                   Poiyomi100LightingRoutes.UnheldRequiredValue(material) ??
                   Poiyomi100VertexAudioRoutes.UnheldRequiredValue(material) ??
                   Poiyomi100UvEffectsRoutes.UnheldRequiredValue(material);
        }

        private static string UnheldMainValue(Material material)
        {
            foreach (var property in MainZeroScalars)
            {
                var value = material.GetFloat(property);
                if (value != 0f)
                {
                    return NeedsZero(property, value);
                }
            }

            // P10-AT-005: the sharpened alpha to coverage path reads
            // UV0 times the member texel size.
            if (material.GetFloat("_AlphaSharpenedA2C") != 0f &&
                material.GetFloat("_AlphaToCoverage") != 0f)
            {
                return "The properties '_AlphaSharpenedA2C' and" +
                       " '_AlphaToCoverage' are both on. The route needs" +
                       " one of them at 0.";
            }

            // P10-AT-006: the vertex stage reads UV0 for the blocker.
            var blocker = material.GetFloat("_RenderingAOBlockerEnabled");
            if (blocker != 0f)
            {
                return NeedsZero("_RenderingAOBlockerEnabled", blocker);
            }

            return UnheldUvSettings(material);
        }

        /// <summary>
        /// P10-AT-007 and P10-AT-008: 10.0 transforms UV0 before any
        /// sample (Poiyomi Toon.shader:37473 through
        /// <c>applyUVSettings</c> at :25918, and :37478-37480). A page
        /// moves UV0, so the transform must be the identity and the
        /// back face shift must be off. The shader reads the tiling,
        /// offset and pan as float2, so only x and y count.
        /// </summary>
        private static string UnheldUvSettings(Material material)
        {
            var tiling = material.GetVector("_UVSettingsTiling0");
            if (!(tiling.x == 1f && tiling.y == 1f))
            {
                return "The property '_UVSettingsTiling0' is " +
                       Vector(tiling) + ". The route needs 1 on x and y.";
            }

            foreach (var property in new[]
                     {
                         "_UVSettingsOffset0", "_UVSettingsPan0",
                     })
            {
                var value = material.GetVector(property);
                if (!(value.x == 0f && value.y == 0f))
                {
                    return "The property '" + property + "' is " +
                           Vector(value) + ". The route needs 0 on x and y.";
                }
            }

            foreach (var property in new[]
                     {
                         "_UVSettingsAngle0",
                         "_UVSettingsRotate0",
                         "_UVSettingsShiftBackfaceUV",
                     })
            {
                var value = material.GetFloat(property);
                if (value != 0f)
                {
                    return NeedsZero(property, value);
                }
            }

            return null;
        }

        private static string NeedsZero(string property, float value)
        {
            return "The property '" + property + "' is " + Number(value) +
                   ". The route needs 0.";
        }

        /// <summary>
        /// The alpha mask route (P10-AT-021). Mode 0 leaves the mask
        /// unread, so the use is inert. Any other mode, NaN included,
        /// reads the selector.
        /// </summary>
        private static AtlasCompanionRoute AlphaMaskRoute()
        {
            var selectorUse = PoiyomiCompanionRoutes.SelectorUse(
                "_AlphaMaskUV", Array.Empty<string>());

            Func<Material, bool, AtlasRouteUse> use =
                (material, outlineRow) =>
                    material.GetFloat("_MainAlphaMaskMode") == 0f
                        ? AtlasRouteUse.Inert
                        : selectorUse(material, outlineRow);

            return new AtlasCompanionRoute(
                "_AlphaMask",
                AtlasCompanionSampler.Member,
                new[]
                {
                    ("_AlphaMask_ST", IdentityScaleOffset),
                    ("_AlphaMaskPan", ZeroVector),
                },
                new[]
                {
                    "_MainAlphaMaskMode",
                    "_AlphaMaskUV",
                    "_AlphaMask_ST",
                    "_AlphaMaskPan",
                },
                use,
                material =>
                    use(material, false) == AtlasRouteUse.Uv0
                        ? PoiyomiCompanionRoutes.UnheldSelector(
                            material, "_AlphaMaskUV")
                        : null);
        }
    }
}
