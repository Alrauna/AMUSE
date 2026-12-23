using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q5 (color, detail and masks) of the reviewed
    /// Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0 atlas review,
    /// groups Q1 and Q5, docs/decisions.md "Attestation"; ledger rows
    /// P10-AT-180 to P10-AT-197). <see cref="Poiyomi100AtlasRoutes"/>
    /// joins it into the table. Line numbers name Poiyomi Toon.shader
    /// 10.0.29.
    /// </summary>
    internal static class Poiyomi100ColorEffectsRoutes
    {
        private const string ColorAdjust = "COLOR_GRADING_HDR";
        private const string Detail = "FINALPASS";
        private const string RgbMask = "VIGNETTE";
        private const string GlobalMasks = "POI_GLOBALMASK_TEXTURES";
        private const string BackFace = "POI_BACKFACE";

        /// <summary>
        /// The keywords of the group. Each adds reads that the routes
        /// below cover.
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            ColorAdjust, // P10-AT-180
            Detail, // P10-AT-181
            RgbMask, // P10-AT-182
            GlobalMasks, // P10-AT-183
            BackFace, // P10-AT-184
            "POI_MIRROR_TEXTURE", // P10-AT-185
            "PROP_PPMASK", // P10-AT-186
        };

        /// <summary>
        /// The channels of the RGB mask: the color texture, the normal
        /// map, their texture keywords, and the channel transform that
        /// both read through <c>PoiUVMerge</c> (P10-AT-191).
        /// </summary>
        private static readonly (string Color, string ColorKeyword,
            string Normal, string NormalKeyword, string Merge)[] RgbChannels =
        {
            ("_RedTexture", "PROP_REDTEXTURE", "_RgbNormalR", "PROP_RGBNORMALR",
                "_RGBARedScaleOffset"),
            ("_GreenTexture", "PROP_GREENTEXTURE", "_RgbNormalG", "PROP_RGBNORMALG",
                "_RGBAGreenScaleOffset"),
            ("_BlueTexture", "PROP_BLUETEXTURE", "_RgbNormalB", "PROP_RGBNORMALB",
                "_RGBABlueScaleOffset"),
            ("_AlphaTexture", "PROP_ALPHATEXTURE", "_RgbNormalA", "PROP_RGBNORMALA",
                "_RGBAAlphaScaleOffset"),
        };

        /// <summary>
        /// The companion routes of the group (P10-AT-187 to
        /// P10-AT-195).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            // P10-AT-187: :25216 and :25306, the standard pattern with
            // the sampler of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_MainColorAdjustTexture",
                AtlasCompanionSampler.Member,
                new[] { ColorAdjust },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_MainTintTexture",
                AtlasCompanionSampler.Member,
                new[] { ColorAdjust },
                false);

            // P10-AT-188: :25266-25268 sample the gradation with the
            // inline linear clamp sampler at the color value, inside
            // the color adjust block.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                ColorAdjust,
                Poiyomi100CompanionRoutes.Bound(
                    "_MainGradationTex",
                    AtlasCompanionSampler.InlineClamp,
                    "PROP_MAINGRADATIONTEX"));

            // P10-AT-189: :26675, :26686, :26708, the standard pattern
            // with the sampler of _MainTex and the stochastic flag.
            foreach (var texture in new[] { "_DetailTex", "_DetailMask", "_DetailNormalMap" })
            {
                yield return PoiyomiCompanionRoutes.Standard(
                    texture,
                    AtlasCompanionSampler.Member,
                    new[] { Detail },
                    true);
            }

            // P10-AT-190: normals, color and PBR all replace the mask
            // with vertex color in mode 1 (:26915, :27014, :34272).
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                RgbMask,
                Poiyomi100CompanionRoutes.BoundReadWhen(
                    PoiyomiCompanionRoutes.Standard(
                        "_RGBMask",
                        AtlasCompanionSampler.Member,
                        new[] { "PROP_RGBMASK" },
                        false),
                    material => material.GetFloat("_RGBMaskType") != 1f,
                    "_RGBMaskType"));

            // P10-AT-191: :26943-26982 and :27020-27029.
            foreach (var channel in RgbChannels)
            {
                yield return Poiyomi100CompanionRoutes.InsideBlock(
                    RgbMask,
                    MergedTransformRoute(channel.Color, channel.ColorKeyword, channel.Merge));
                yield return Poiyomi100CompanionRoutes.InsideBlock(
                    RgbMask,
                    MergedTransformRoute(channel.Normal, channel.NormalKeyword, channel.Merge));
            }

            // P10-AT-192: :25561-25627.
            for (var slot = 0; slot < 4; slot++)
            {
                yield return GlobalMaskRoute(slot);
            }

            // P10-AT-193: :26834 and :26844, the standard pattern with
            // the sampler of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_BackFaceTexture",
                AtlasCompanionSampler.Member,
                new[] { BackFace },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_BackFaceMask",
                AtlasCompanionSampler.Member,
                new[] { BackFace },
                false);

            // P10-AT-194: :35869, the standard pattern with the sampler
            // of _MainTex, inside the mirror block.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                "POI_MIRROR",
                PoiyomiCompanionRoutes.Standard(
                    "_MirrorTexture",
                    AtlasCompanionSampler.Member,
                    new[] { "POI_MIRROR_TEXTURE" },
                    false));

            // P10-AT-195: :36436, the standard pattern with the sampler
            // of _MainTex, inside the post process block.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                "POSTPROCESS",
                PoiyomiCompanionRoutes.Standard(
                    "_PPMask",
                    AtlasCompanionSampler.Member,
                    new[] { "PROP_PPMASK" },
                    false));
        }

        /// <summary>
        /// P10-AT-191: an RGB color texture or normal map reads
        /// <c>poiUV(poiMesh.uv[&lt;T&gt;UV], PoiUVMerge(&lt;T&gt;_ST,
        /// merge))</c>, which multiplies the tiling and adds the offset
        /// of the channel transform (:26868-26873). A UV0 use needs both
        /// transforms at the identity, the pan at 0 and the stochastic
        /// flag at 0.
        /// </summary>
        private static AtlasCompanionRoute MergedTransformRoute(
            string texture, string keyword, string merge)
        {
            var standard = PoiyomiCompanionRoutes.Standard(
                texture, AtlasCompanionSampler.Member, new[] { keyword }, true);
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties
                    .Append((merge, IdentityScaleOffset))
                    .ToArray(),
                standard.ConditionProperties.Append(merge).ToArray(),
                standard.UseOf,
                standard.UnheldRequiredValue,
                standard.CoordinateSelector);
        }

        /// <summary>
        /// P10-AT-192: a global mask follows the standard pattern with
        /// the sampler of _MainTex (:25564). With split sampling on,
        /// :25568-25570 read the G, B and A channels again at the same
        /// selector through their own tiling and offset and their own
        /// pan. A UV0 use with split sampling on needs those at the
        /// identity and at 0 on x and y. The shader splits at 0.5; the
        /// compare here is exact, so a fraction or a NaN counts as on.
        /// </summary>
        private static AtlasCompanionRoute GlobalMaskRoute(int slot)
        {
            var texture = "_GlobalMaskTexture" + slot;
            var split = texture + "Split";
            var standard = PoiyomiCompanionRoutes.Standard(
                texture, AtlasCompanionSampler.Member, new[] { GlobalMasks }, false);
            var tilings = new[] { "G", "B", "A" }
                .Select(channel => texture + "SplitTilingOffset_" + channel)
                .ToArray();
            var pans = new[] { "G", "B", "A" }
                .Select(channel => texture + "SplitPan_" + channel)
                .ToArray();
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties
                    .Append(split)
                    .Concat(tilings)
                    .Concat(pans)
                    .ToArray(),
                standard.UseOf,
                material =>
                {
                    var unheld = standard.UnheldRequiredValue(material);
                    if (unheld != null ||
                        standard.UseOf(material, false) != AtlasRouteUse.Uv0 ||
                        material.GetFloat(split) == 0f)
                    {
                        return unheld;
                    }

                    foreach (var tiling in tilings)
                    {
                        var value = material.GetVector(tiling);
                        if (!(value.x == 1f && value.y == 1f &&
                              value.z == 0f && value.w == 0f))
                        {
                            return "The property '" + tiling + "' is " +
                                   Vector(value) + ". The route needs" +
                                   " (1, 1, 0, 0) while '" + split +
                                   "' is on.";
                        }
                    }

                    foreach (var pan in pans)
                    {
                        var value = material.GetVector(pan);
                        if (!(value.x == 0f && value.y == 0f))
                        {
                            return "The property '" + pan + "' is " +
                                   Vector(value) + ". The route needs 0" +
                                   " on x and y while '" + split + "' is on.";
                        }
                    }

                    return null;
                },
                standard.CoordinateSelector);
        }
    }
}
