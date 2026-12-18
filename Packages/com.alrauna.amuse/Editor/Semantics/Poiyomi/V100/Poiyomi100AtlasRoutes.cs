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
    /// </summary>
    internal static class Poiyomi100AtlasRoutes
    {
        /// <summary>
        /// The keywords a use may hold. The first six are the keywords
        /// of a fresh 10.0.29 material (P10-AT-040 to P10-AT-045). The
        /// next 30 add no mesh coordinate read and no texture sample to
        /// the admitted variants (P10-AT-046 to P10-AT-075). The last
        /// 12 add reads that the companion routes below cover: emission
        /// (P10-AT-100 to P10-AT-103), hextile sampling (P10-AT-120),
        /// matcaps (P10-AT-130 to P10-AT-133) and rim lighting
        /// (P10-AT-140 to P10-AT-142). A test re-derives the reads from
        /// the installed files.
        /// </summary>
        internal static readonly string[] AllowedKeywords =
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
            "_EMISSION", // P10-AT-100
            "POI_EMISSION_1", // P10-AT-101
            "POI_EMISSION_2", // P10-AT-102
            "POI_EMISSION_3", // P10-AT-103
            "_STOCHASTICMODE_HEXTILE", // P10-AT-120
            "POI_MATCAP0", // P10-AT-130
            "COLOR_GRADING_HDR_3D", // P10-AT-131
            "POI_MATCAP2", // P10-AT-132
            "POI_MATCAP3", // P10-AT-133
            "_GLOSSYREFLECTIONS_OFF", // P10-AT-140
            "POI_RIM2", // P10-AT-141
            "_POI_DEPTH_RIMLIGHT", // P10-AT-142
        };

        /// <summary>
        /// The textures a fresh 10.0.29 material assigns, besides the
        /// member. Only keywords off the allowed list sample them, so
        /// no admitted variant reads them (P10-AT-030).
        /// </summary>
        internal static readonly string[] NeutralTextures =
        {
            "_ToonRamp",
            "_SkinLUT",
            "_ClothDFG",
            "_TextGlyphs",
            "_DistortionFlowTexture",
            "_DistortionFlowTexture1",
            "_PoiSkinLUT",
        };

        /// <summary>
        /// The scalar values of the table rule. No animation and no
        /// property block may touch one. The two main transforms are
        /// conditions too, and so are the matcap blend selectors and
        /// blend vectors of the blend rule (P10-AT-137).
        /// </summary>
        internal static readonly string[] ConditionProperties =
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
            "_MatcapUVToBlend",
            "_MatCapBlendUV1",
            "_Matcap2UVToBlend",
            "_MatCap2ndBlendUV1",
            "_Matcap3UVToBlend",
            "_MatCap3rdBlendUV1",
            "_Matcap4UVToBlend",
            "_MatCap4thBlendUV1",
        };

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
        /// one refuses as unlisted (P10-AT-024). The emission, matcap
        /// and rim routes follow (P10-AT-110 to P10-AT-144). Most follow
        /// the standard Poiyomi pattern in 10.0.29: the selector
        /// <c>&lt;T&gt;UV</c>, the transform <c>&lt;T&gt;_ST</c> and the
        /// pan <c>&lt;T&gt;Pan</c>. The selector meanings are those of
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
            routes.AddRange(EmissionRoutes());
            routes.AddRange(MatcapRoutes());
            routes.AddRange(RimRoutes());
            return routes.ToArray();
        }

        // --- Q4 emission ------------------------------------------------

        /// <summary>
        /// The four emission slots (P10-AT-100 to P10-AT-103): the slot
        /// keyword and the suffix of the slot's property names. The
        /// slots 1 to 3 are renamed copies of slot 0 (:32325-33063).
        /// </summary>
        private static readonly (string Keyword, string Suffix)[] EmissionSlots =
        {
            ("_EMISSION", ""),
            ("POI_EMISSION_1", "1"),
            ("POI_EMISSION_2", "2"),
            ("POI_EMISSION_3", "3"),
        };

        private static IEnumerable<AtlasCompanionRoute> EmissionRoutes()
        {
            foreach (var slot in EmissionSlots)
            {
                // P10-AT-110 and P10-AT-111: :32350 and :32356.
                yield return EmissionMapRoute(slot.Keyword, slot.Suffix);

                // P10-AT-112: :32421, the standard pattern with the
                // sampler of _MainTex.
                yield return PoiyomiCompanionRoutes.Standard(
                    "_EmissionMask" + slot.Suffix,
                    AtlasCompanionSampler.Member,
                    new[] { slot.Keyword },
                    false);

                // P10-AT-113: :32383.
                yield return ScrollingCurveRoute(slot.Keyword, slot.Suffix);
            }
        }

        /// <summary>
        /// P10-AT-110 and P10-AT-111: the emission map follows the
        /// standard pattern, except in center out mode, where 10.0
        /// reads it at a view coordinate scaled by its transform
        /// (:32348-32357). No page can follow that read, so a UV0 use
        /// needs center out at 0. The shader branches at 0.5, and the
        /// compare here is exact, so a fraction or a NaN refuses. On
        /// another coordinate the map stays bound, so both reads keep
        /// their source.
        /// </summary>
        private static AtlasCompanionRoute EmissionMapRoute(
            string keyword, string suffix)
        {
            var centerOut = "_EmissionCenterOutEnabled" + suffix;
            var standard = PoiyomiCompanionRoutes.Standard(
                "_EmissionMap" + suffix,
                AtlasCompanionSampler.Member,
                new[] { keyword },
                false);
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties.Append(centerOut).ToArray(),
                standard.UseOf,
                material =>
                {
                    if (standard.UseOf(material, false) != AtlasRouteUse.Uv0)
                    {
                        return null;
                    }

                    var unheld = standard.UnheldRequiredValue(material);
                    if (unheld != null)
                    {
                        return unheld;
                    }

                    var value = material.GetFloat(centerOut);
                    return value == 0f
                        ? null
                        : "The property '" + centerOut + "' is " +
                          Number(value) + ". The route needs 0, because" +
                          " center out reads the map at a view coordinate.";
                });
        }

        /// <summary>
        /// P10-AT-113: the scrolling curve. 10.0 samples it only while
        /// scrolling and the curve are both on (:32370-32385), at the
        /// coordinate of the emission map selector plus a position and
        /// time offset. On UV0 no page can hold that read, so the route
        /// refuses it. On another coordinate the curve stays bound.
        /// With either flag at 0 the curve is never read. The shader
        /// branches at 0.5, and the compares here are exact, so a
        /// fraction or a NaN counts as on.
        /// </summary>
        private static AtlasCompanionRoute ScrollingCurveRoute(
            string keyword, string suffix)
        {
            var curve = "_EmissionScrollingCurve" + suffix;
            var mapSelector = "_EmissionMap" + suffix + "UV";
            var scrolling = "_ScrollingEmission" + suffix;
            var useCurve = "_EmissionScrollingUseCurve" + suffix;
            Func<Material, bool, AtlasRouteUse> use = (material, outlineRow) =>
            {
                if (!material.IsKeywordEnabled(keyword) ||
                    material.GetFloat(scrolling) == 0f ||
                    material.GetFloat(useCurve) == 0f)
                {
                    return AtlasRouteUse.Inert;
                }

                return PoiyomiCompanionRoutes.IsOtherCoordinate(
                    material.GetFloat(mapSelector))
                    ? AtlasRouteUse.OtherCoordinates
                    : AtlasRouteUse.Uv0;
            };
            return new AtlasCompanionRoute(
                curve,
                AtlasCompanionSampler.Member,
                Array.Empty<(string, Vector4)>(),
                new[] { mapSelector, scrolling, useCurve },
                use,
                material => use(material, false) == AtlasRouteUse.Uv0
                    ? "The texture '" + curve + "' scrolls from UV0 by a" +
                      " position offset, which no page can hold. The route" +
                      " needs '" + mapSelector + "' at 1, 2, 3, 4, 5, 8 or" +
                      " 9, or the curve off."
                    : null);
        }

        // --- Q3 matcaps -------------------------------------------------

        /// <summary>
        /// The four matcap slots (P10-AT-130 to P10-AT-133): the slot
        /// keyword, its custom normal keyword, the matcap texture, its
        /// mask, its custom normal map, and its blend selector and
        /// blend vector. The slots 1 to 3 are renamed copies of slot 0
        /// (:30797-31389).
        /// </summary>
        private static readonly (string Keyword, string CustomNormal,
            string Matcap, string Mask, string NormalMap, string UvToBlend,
            string BlendVector)[] MatcapSlots =
        {
            ("POI_MATCAP0", "POI_MATCAP0_CUSTOM_NORMAL", "_Matcap",
                "_MatcapMask", "_Matcap0NormalMap", "_MatcapUVToBlend",
                "_MatCapBlendUV1"),
            ("COLOR_GRADING_HDR_3D", "POI_MATCAP1_CUSTOM_NORMAL", "_Matcap2",
                "_Matcap2Mask", "_Matcap1NormalMap", "_Matcap2UVToBlend",
                "_MatCap2ndBlendUV1"),
            ("POI_MATCAP2", "POI_MATCAP2_CUSTOM_NORMAL", "_Matcap3",
                "_Matcap3Mask", "_Matcap2NormalMap", "_Matcap3UVToBlend",
                "_MatCap3rdBlendUV1"),
            ("POI_MATCAP3", "POI_MATCAP3_CUSTOM_NORMAL", "_Matcap4",
                "_Matcap4Mask", "_Matcap3NormalMap", "_Matcap4UVToBlend",
                "_MatCap4thBlendUV1"),
        };

        private static IEnumerable<AtlasCompanionRoute> MatcapRoutes()
        {
            foreach (var slot in MatcapSlots)
            {
                // P10-AT-134: :30854, the standard pattern with the
                // sampler of _MainTex.
                yield return PoiyomiCompanionRoutes.Standard(
                    slot.Mask,
                    AtlasCompanionSampler.Member,
                    new[] { slot.Keyword },
                    false);

                // P10-AT-135: :30838 through calculateNormal
                // (:7186-7188), the standard pattern with
                // sampler_MainTex, read only inside the slot block.
                yield return InsideBlock(
                    slot.Keyword,
                    PoiyomiCompanionRoutes.Standard(
                        slot.NormalMap,
                        AtlasCompanionSampler.Member,
                        new[] { slot.CustomNormal },
                        false));

                // P10-AT-136: :30858-30868. The blend rule of
                // P10-AT-137 is a table rule, see UnheldMatcapBlend.
                yield return MatcapTextureRoute(slot.Keyword, slot.Matcap);
            }
        }

        /// <summary>
        /// P10-AT-136: the matcap texture reads the view based matcap
        /// coordinate of <c>getMatcapUV</c> (:30717-30792), never a mesh
        /// coordinate of its own, so it stays bound while its slot is
        /// on. The table rule <see cref="UnheldMatcapBlend"/> keeps
        /// that coordinate free of UV0.
        /// </summary>
        private static AtlasCompanionRoute MatcapTextureRoute(
            string keyword, string matcap)
        {
            return new AtlasCompanionRoute(
                matcap,
                AtlasCompanionSampler.InlineTrilinearRepeat,
                Array.Empty<(string, Vector4)>(),
                Array.Empty<string>(),
                (material, outlineRow) => material.IsKeywordEnabled(keyword)
                    ? AtlasRouteUse.OtherCoordinates
                    : AtlasRouteUse.Inert);
        }

        /// <summary>
        /// P10-AT-137: the one mesh read of the matcap coordinate blends
        /// toward <c>poiMesh.uv[blend selector]</c> by the x and y of
        /// the blend vector (:30782). Toward UV0, or the polar or
        /// distorted UV0 data, no page can follow. The four slots share
        /// one coordinate, and a UV mode outside 0 to 4 keeps the value
        /// of the slot before it, so every slot that is on needs the
        /// rule, whether its own matcap is assigned or not. The blend
        /// selector rule is P10-AT-009. The compares are exact, so a
        /// fraction or a NaN refuses.
        /// </summary>
        private static string UnheldMatcapBlend(Material material)
        {
            foreach (var slot in MatcapSlots)
            {
                if (!material.IsKeywordEnabled(slot.Keyword))
                {
                    continue;
                }

                var selector = material.GetFloat(slot.UvToBlend);
                if (PoiyomiCompanionRoutes.IsOtherCoordinate(selector))
                {
                    continue;
                }

                var blend = material.GetVector(slot.BlendVector);
                if (blend.x == 0f && blend.y == 0f)
                {
                    continue;
                }

                return "The property '" + slot.UvToBlend + "' is " +
                       Number(selector) + ", and '" + slot.BlendVector +
                       "' blends the matcap toward that coordinate. The" +
                       " route needs the blend selector 1, 2, 3, 4, 5, 8" +
                       " or 9, or 0 on x and y of the blend vector.";
            }

            return null;
        }

        // --- Q3 rim lighting --------------------------------------------

        /// <summary>
        /// The textures of the two rim features and their styles
        /// (P10-AT-143). The shader reads each one only inside the
        /// block of its rim keyword and of its style keyword
        /// (:38304-38419, :38669-38690).
        /// </summary>
        private static readonly (string Keyword, string Style, string Texture)[]
            RimTextures =
        {
            ("_GLOSSYREFLECTIONS_OFF", "_RIMSTYLE_POIYOMI", "_RimMask"),
            ("_GLOSSYREFLECTIONS_OFF", "_RIMSTYLE_POIYOMI", "_RimTex"),
            ("_GLOSSYREFLECTIONS_OFF", "_RIMSTYLE_UTS2", "_Set_RimLightMask"),
            ("_GLOSSYREFLECTIONS_OFF", "_RIMSTYLE_LILTOON", "_RimColorTex"),
            ("POI_RIM2", "_RIM2STYLE_POIYOMI", "_Rim2Mask"),
            ("POI_RIM2", "_RIM2STYLE_POIYOMI", "_Rim2Tex"),
            ("POI_RIM2", "_RIM2STYLE_UTS2", "_Set_Rim2LightMask"),
            ("POI_RIM2", "_RIM2STYLE_LILTOON", "_Rim2ColorTex"),
        };

        private static IEnumerable<AtlasCompanionRoute> RimRoutes()
        {
            // P10-AT-143: the standard pattern with the sampler of
            // _MainTex.
            foreach (var rim in RimTextures)
            {
                yield return InsideBlock(
                    rim.Keyword,
                    PoiyomiCompanionRoutes.Standard(
                        rim.Texture,
                        AtlasCompanionSampler.Member,
                        new[] { rim.Style },
                        false));
            }

            // P10-AT-144: :33426, the standard pattern with the sampler
            // of _MainTex. [TextureNoSO] only hides the tiling field;
            // the shader reads _DepthRimMask_ST, so the transform must
            // hold its identity.
            yield return PoiyomiCompanionRoutes.Standard(
                "_DepthRimMask",
                AtlasCompanionSampler.Member,
                new[] { "_POI_DEPTH_RIMLIGHT" },
                false);
        }

        /// <summary>
        /// A route whose texture the shader reads only inside the block
        /// of one more keyword. With that keyword off the texture is
        /// never read, so the use is inert.
        /// </summary>
        private static AtlasCompanionRoute InsideBlock(
            string keyword, AtlasCompanionRoute route)
        {
            return new AtlasCompanionRoute(
                route.Property,
                route.Sampler,
                route.TransformProperties.ToArray(),
                route.ConditionProperties.ToArray(),
                (material, outlineRow) => material.IsKeywordEnabled(keyword)
                    ? route.UseOf(material, outlineRow)
                    : AtlasRouteUse.Inert,
                material => material.IsKeywordEnabled(keyword)
                    ? route.UnheldRequiredValue(material)
                    : null);
        }

        private static readonly string[] MainZeroScalars =
        {
            "_MainTexUV", // P10-AT-002
            "_MainPixelMode", // P10-AT-003
            "_MainTexStochastic", // P10-AT-004
        };

        /// <summary>
        /// The first table rule that the material breaks, as a
        /// sentence, or null. Every compare is exact, so a NaN refuses.
        /// </summary>
        internal static string UnheldRequiredValue(Material material)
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

            return UnheldUvSettings(material) ?? UnheldMatcapBlend(material);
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
