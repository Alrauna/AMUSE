using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature groups Q4 (emission) and Q3 (matcaps and rim) of
    /// the reviewed Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0
    /// atlas review, groups Q4, Q8 and Q3, docs/decisions.md
    /// "Attestation"; ledger rows P10-AT-100 to P10-AT-146).
    /// <see cref="Poiyomi100AtlasRoutes"/> joins them into the table.
    /// </summary>
    internal static class Poiyomi100MatcapRimEmissionRoutes
    {
        /// <summary>
        /// The keywords of the group. Each adds reads that the routes
        /// below cover: emission (P10-AT-100 to P10-AT-103), matcaps
        /// (P10-AT-130 to P10-AT-133) and rim lighting (P10-AT-140 to
        /// P10-AT-142).
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            "_EMISSION", // P10-AT-100
            "POI_EMISSION_1", // P10-AT-101
            "POI_EMISSION_2", // P10-AT-102
            "POI_EMISSION_3", // P10-AT-103
            "POI_MATCAP0", // P10-AT-130
            "COLOR_GRADING_HDR_3D", // P10-AT-131
            "POI_MATCAP2", // P10-AT-132
            "POI_MATCAP3", // P10-AT-133
            "_GLOSSYREFLECTIONS_OFF", // P10-AT-140
            "POI_RIM2", // P10-AT-141
            "_POI_DEPTH_RIMLIGHT", // P10-AT-142
        };

        /// <summary>
        /// The matcap blend selectors and blend vectors of the blend
        /// rule (P10-AT-137). No animation and no property block may
        /// touch one.
        /// </summary>
        internal static readonly string[] ConditionProperties =
        {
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
        /// The emission, matcap and rim routes (P10-AT-110 to
        /// P10-AT-144).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            return EmissionRoutes().Concat(MatcapRoutes()).Concat(RimRoutes());
        }

        /// <summary>
        /// The table rule of the group: the matcap blend rule
        /// (P10-AT-137).
        /// </summary>
        internal static string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads reads)
        {
            return UnheldMatcapBlend(material, reads);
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
                },
                standard.CoordinateSelector,
                customBoundReads: (material, reads) =>
                {
                    // P10-AT-111: center out samples by view, not by the selector.
                    if (material.GetFloat(centerOut) != 1f)
                    {
                        standard.RecordBoundReads(material, reads);
                    }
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
                if (!material.IsKeywordEnabled(keyword))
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
                new[] { mapSelector },
                use,
                material => use(material, false) == AtlasRouteUse.Uv0
                    ? "The texture '" + curve + "' scrolls from UV0 by a" +
                      " position offset, which no page can hold. The route" +
                      " needs '" + mapSelector + "' at 1, 2, 3, 4, 5, 8 or" +
                      " 9, or the curve off."
                    : null,
                coordinateSelector: mapSelector,
                switches: new[] { scrolling, useCurve });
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
                yield return Poiyomi100CompanionRoutes.InsideBlock(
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
        private static string UnheldMatcapBlend(
            Material material, AtlasMeshChannelReads reads)
        {
            foreach (var slot in MatcapSlots)
            {
                if (!material.IsKeywordEnabled(slot.Keyword))
                {
                    continue;
                }

                var blend = material.GetVector(slot.BlendVector);
                if (blend.x == 0f && blend.y == 0f)
                {
                    continue;
                }

                var selector = material.GetFloat(slot.UvToBlend);
                if (PoiyomiCompanionRoutes.IsOtherCoordinate(selector))
                {
                    reads.Record(slot.UvToBlend, selector);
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
                yield return Poiyomi100CompanionRoutes.InsideBlock(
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
    }
}
