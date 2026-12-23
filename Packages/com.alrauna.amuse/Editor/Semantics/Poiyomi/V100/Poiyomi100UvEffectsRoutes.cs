using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q6 (UV and surface effects) of the reviewed
    /// Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0 atlas review, group
    /// Q6, docs/decisions.md "Attestation"; ledger rows P10-AT-260 to
    /// P10-AT-299). <see cref="Poiyomi100AtlasRoutes"/> joins it into the
    /// table. Line numbers name Poiyomi Toon.shader 10.0.29.
    /// <para>
    /// Several of these features read a mesh coordinate as data or write
    /// one: the parallax writes the coordinate it names, and the tile
    /// discard, the tile dissolve, the point to point gradient, the
    /// pathing gradient, the truchet pattern, the voronoi UV space, the
    /// CRT screen and the text layers read one. A page moves UV0, so the
    /// table rules below keep each such read off UV0. Every compare is
    /// exact, so a NaN or a fraction refuses.
    /// </para>
    /// </summary>
    internal static class Poiyomi100UvEffectsRoutes
    {
        private const string Distortion = "USER_LUT";
        private const string Parallax = "POI_PARALLAX";
        private const string UdimDiscard = "POI_UDIMDISCARD";
        private const string Dissolve = "DISTORT";
        private const string Pathing = "POI_PATHING";
        private const string Truchet = "POI_TRUCHET";
        private const string Voronoi = "POI_VORONOI";
        private const string VideoEffects = "POI_VIDEO_EFFECTS";
        private const string Text = "EFFECT_BUMP";
        private const string DepthFx = "GRAIN";

        private const string OtherCoordinates = "1, 2, 3, 4, 5, 8 or 9";

        /// <summary>
        /// The keywords of the group. Each adds reads that the routes and
        /// the table rules below cover.
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            Distortion, // P10-AT-260
            Parallax, // P10-AT-261
            UdimDiscard, // P10-AT-262
            Dissolve, // P10-AT-263
            Pathing, // P10-AT-264
            Truchet, // P10-AT-265
            Voronoi, // P10-AT-266
            VideoEffects, // P10-AT-267
            Text, // P10-AT-268
            DepthFx, // P10-AT-269
        };

        /// <summary>
        /// The flags of the tile discard grid, row by row (:2633-2651).
        /// </summary>
        private static readonly string[] UdimDiscardRowFlags = RowFlags("_UDIMDiscardRow");

        /// <summary>
        /// The flags of the face discard grid, row by row (:2661-2679).
        /// </summary>
        private static readonly string[] UdimFaceDiscardRowFlags =
            RowFlags("_UDIMFaceDiscardRow");

        /// <summary>
        /// The switch and the selector of each text layer (:36358-36377).
        /// </summary>
        private static readonly (string Enabled, string Selector)[] TextLayers =
        {
            ("_TextFPSEnabled", "_TextFPSUV"),
            ("_TextPositionEnabled", "_TextPositionUV"),
            ("_TextTimeEnabled", "_TextTimeUV"),
            ("_TextUTCTimeEnabled", "_TextUTCTimeUV"),
            ("_TextNumericEnabled", "_TextNumericUV"),
        };

        /// <summary>
        /// The values of the table rules of the group. No animation and
        /// no property block may touch one.
        /// </summary>
        internal static readonly string[] ConditionProperties = new[]
            {
                "_ParallaxUV",
                "_UDIMDiscardUV",
                "_EnableUDIMFaceDiscardOptions",
                "_UDIMFaceDiscardUV",
                "_UVTileDissolveEnabled",
                "_UVTileDissolveUV",
                "_DissolveType",
                "_DissolveP2PWorldLocal",
                "_DissolveP2PUV",
                "_PathSource",
                "_PathingUVSelect",
                "_TruchetUV",
                "_VoronoiSpace",
                "_VoronoiUV",
                "_VideoPixelateToResolution",
                "_VideoType",
            }
            .Concat(UdimDiscardRowFlags)
            .Concat(UdimFaceDiscardRowFlags)
            .Concat(TextLayers.SelectMany(layer => new[] { layer.Enabled, layer.Selector }))
            .ToArray();

        /// <summary>
        /// The companion routes of the group (P10-AT-270, P10-AT-273,
        /// P10-AT-274, P10-AT-277 to P10-AT-279, P10-AT-282, P10-AT-284,
        /// P10-AT-286, P10-AT-287, P10-AT-289, P10-AT-292 to P10-AT-294,
        /// P10-AT-296 to P10-AT-298).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            // P10-AT-270: the distortion samples its mask and flow
            // textures (:26189-26206) only to build the coordinate slot 7
            // (:26253, :37498). Every route and table rule refuses
            // selector 7 (P10-AT-009), so no admitted read sees slot 7.
            // The textures stay bound and keyed; a page would serve no
            // read.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_DistortionMask", AtlasCompanionSampler.Member, Distortion);
            yield return Poiyomi100CompanionRoutes.Bound(
                "_DistortionFlowTexture", AtlasCompanionSampler.Member, Distortion);
            yield return Poiyomi100CompanionRoutes.Bound(
                "_DistortionFlowTexture1", AtlasCompanionSampler.Member, Distortion);

            // P10-AT-273: :26387, :26440.
            yield return HeightMapRoute();

            // P10-AT-274: :26375-26376 sample the height mask with the
            // inline linear repeat sampler at its selector, transform and
            // pan, the standard pattern written out.
            yield return PoiyomiCompanionRoutes.Standard(
                "_Heightmask",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { Parallax },
                false);

            // P10-AT-277 and P10-AT-278: :12119, :12133 and :12139, the
            // standard pattern with the sampler of _MainTex. The vertex
            // stage reads the noise texture again at LOD 0 with the inline
            // linear repeat sampler at the same selector, transform and
            // pan (:12835, :12845). An inline sampler ignores the page
            // sampler state, so the member facts serve both reads.
            yield return PoiyomiCompanionRoutes.Standard(
                "_DissolveMask", AtlasCompanionSampler.Member, new[] { Dissolve }, false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_DissolveToTexture", AtlasCompanionSampler.Member, new[] { Dissolve }, false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_DissolveNoiseTexture", AtlasCompanionSampler.Member, new[] { Dissolve }, false);

            // P10-AT-279: the fragment and vertex calls (:12144, :12852)
            // require detail enabled. Mode 1 uses world-space dot noise
            // instead of the map (:11849-11862).
            yield return Poiyomi100CompanionRoutes.BoundReadWhen(
                PoiyomiCompanionRoutes.Standard(
                    "_DissolveDetailNoise",
                    AtlasCompanionSampler.InlineLinearRepeat,
                    new[] { Dissolve },
                    false),
                material => material.GetFloat("_DissolveDetailNoiseEnabled") != 0f &&
                            material.GetFloat("_DissolveDetailNoiseMode") != 1f,
                "_DissolveDetailNoiseEnabled", "_DissolveDetailNoiseMode");

            // P10-AT-282 and P10-AT-284: :35514-35518 and :35560.
            yield return PathingMapRoute();
            yield return PoiyomiCompanionRoutes.Standard(
                "_PathingColorMap", AtlasCompanionSampler.Member, new[] { Pathing }, false);

            // P10-AT-286 and P10-AT-287: :37146 is the standard pattern
            // written out; :37202 samples the truchet texture at the cell
            // coordinate of the pattern, which no page moves.
            yield return PoiyomiCompanionRoutes.Standard(
                "_TruchetMask", AtlasCompanionSampler.Member, new[] { Truchet }, false);
            yield return Poiyomi100CompanionRoutes.Bound(
                "_TruchetTex", AtlasCompanionSampler.Member, Truchet);

            // P10-AT-289: :36988 and :37001.
            yield return PoiyomiCompanionRoutes.Standard(
                "_VoronoiMask", AtlasCompanionSampler.Member, new[] { Voronoi }, false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_VoronoiNoise", AtlasCompanionSampler.Member, new[] { Voronoi }, false);

            // P10-AT-292 to P10-AT-294: :25115 and :31735, :25053 samples
            // the ramp with a clamp sampler at a brightness, and :25150.
            yield return VideoPixelTextureRoute();
            yield return Poiyomi100CompanionRoutes.Bound(
                "_VideoGameboyRamp", AtlasCompanionSampler.InlineClamp, VideoEffects);
            yield return PoiyomiCompanionRoutes.Standard(
                "_VideoMaskTexture", AtlasCompanionSampler.Member, new[] { VideoEffects }, false);

            // P10-AT-296: :36016 samples the glyphs with their own sampler
            // at the text cell coordinate, which no page moves.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_TextGlyphs", AtlasCompanionSampler.Own, Text);

            // P10-AT-297 and P10-AT-298: :35911 and :35935. Selector 8 of
            // the depth texture is a depth gradient (:35927-35930), not a
            // mesh coordinate, so the selector rule keeps it bound.
            yield return PoiyomiCompanionRoutes.Standard(
                "_DepthMask", AtlasCompanionSampler.Member, new[] { DepthFx }, false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_DepthTexture", AtlasCompanionSampler.Member, new[] { DepthFx }, false);
        }

        /// <summary>
        /// The first table rule of the group that the material breaks, as
        /// a sentence, or null.
        /// </summary>
        internal static string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads reads)
        {
            return UnheldParallaxTarget(material, reads) ??
                   UnheldUdimDiscard(material, reads) ??
                   UnheldDissolveUvTile(material, reads) ??
                   UnheldDissolvePointToPoint(material, reads) ??
                   UnheldPathingUvGradient(material, reads) ??
                   UnheldTruchetPattern(material, reads) ??
                   UnheldVoronoiUvSpace(material, reads) ??
                   UnheldVideoEffects(material) ??
                   UnheldTextLayers(material, reads);
        }

        /// <summary>
        /// P10-AT-272: the parallax writes its result into the coordinate
        /// that <c>_ParallaxUV</c> names (:26586-26596), before the main
        /// texture sample (:37540, :37545). The target must name another
        /// coordinate.
        /// </summary>
        private static string UnheldParallaxTarget(
            Material material, AtlasMeshChannelReads reads)
        {
            return material.IsKeywordEnabled(Parallax)
                ? UnheldDataSelector(material, reads, "_ParallaxUV", "the parallax writes that coordinate")
                : null;
        }

        /// <summary>
        /// P10-AT-275 and P10-AT-276: the tile discard and the face
        /// discard read the whole-number tile of the selected coordinate
        /// (:12392-12395, :26269, :26285) and discard the tiles whose row
        /// flag is set (:11332-11349). With no flag set nothing is
        /// discarded. A flag other than exactly 0, NaN included, counts
        /// as set. The face grid is read only while its options are on.
        /// </summary>
        private static string UnheldUdimDiscard(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(UdimDiscard))
            {
                return null;
            }

            var grid = UnheldDiscardGrid(material, reads, "_UDIMDiscardUV", UdimDiscardRowFlags);
            if (grid != null || material.GetFloat("_EnableUDIMFaceDiscardOptions") == 0f)
            {
                return grid;
            }

            return UnheldDiscardGrid(material, reads, "_UDIMFaceDiscardUV", UdimFaceDiscardRowFlags);
        }

        private static string UnheldDiscardGrid(
            Material material, AtlasMeshChannelReads reads,
            string selectorProperty, string[] flags)
        {
            foreach (var flag in flags)
            {
                var value = material.GetFloat(flag);
                if (value != 0f)
                {
                    var selector = material.GetFloat(selectorProperty);
                    if (PoiyomiCompanionRoutes.IsOtherCoordinate(selector))
                    {
                        reads.Record(selectorProperty, selector);
                        return null;
                    }

                    return "The property '" + flag + "' is " + Number(value) +
                           ". The route needs every row flag at 0, or '" +
                           selectorProperty + "' at " + OtherCoordinates +
                           ", because the discard reads the tile of the" +
                           " mesh coordinate.";
                }
            }

            return null;
        }

        /// <summary>
        /// P10-AT-280: the tile dissolve reads the tile of the selected
        /// coordinate (:12066, :12799-12802, :12837). The shader tests the
        /// switch at 0.5; here any value other than exactly 0, NaN
        /// included, counts as on.
        /// </summary>
        private static string UnheldDissolveUvTile(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(Dissolve) ||
                material.GetFloat("_UVTileDissolveEnabled") == 0f)
            {
                return null;
            }

            return UnheldDataSelector(
                material, reads, "_UVTileDissolveUV", "the tile dissolve reads that coordinate");
        }

        /// <summary>
        /// P10-AT-281: the point to point gradient reads the selected
        /// coordinate as its position in the UV space (:11990, :12155,
        /// :12836). Only type 2 calls it (:12026, :12152). Bypass only
        /// the other exact reviewed types and non-UV spaces, since the
        /// shader can truncate a fractional value to a live mode.
        /// </summary>
        private static string UnheldDissolvePointToPoint(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(Dissolve))
            {
                return null;
            }

            var type = material.GetFloat("_DissolveType");
            if (type == 1f || type == 3f || type == 4f)
            {
                return null;
            }

            var space = material.GetFloat("_DissolveP2PWorldLocal");
            if (space == 0f || space == 1f || space == 2f)
            {
                return null;
            }

            return UnheldDataSelector(
                material, reads, "_DissolveP2PUV", "the point to point gradient reads that coordinate");
        }

        /// <summary>
        /// P10-AT-283: every path source other than exactly 0 reads the
        /// selected coordinate as the path (:35523-35532).
        /// </summary>
        private static string UnheldPathingUvGradient(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(Pathing) || material.GetFloat("_PathSource") == 0f)
            {
                return null;
            }

            return UnheldDataSelector(
                material, reads, "_PathingUVSelect", "the UV gradient reads that coordinate");
        }

        /// <summary>
        /// P10-AT-285: the truchet pattern builds its cells from the
        /// selected coordinate (:37119).
        /// </summary>
        private static string UnheldTruchetPattern(
            Material material, AtlasMeshChannelReads reads)
        {
            return material.IsKeywordEnabled(Truchet)
                ? UnheldDataSelector(material, reads, "_TruchetUV", "the pattern reads that coordinate")
                : null;
        }

        /// <summary>
        /// P10-AT-288: the UV space of the voronoi reads the selected
        /// coordinate as its position (:36982-36985). The space is an int
        /// uniform (:19597), so only the exact local and world spaces (0,
        /// 1) leave the coordinate unread.
        /// </summary>
        private static string UnheldVoronoiUvSpace(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(Voronoi))
            {
                return null;
            }

            var space = material.GetFloat("_VoronoiSpace");
            if (space == 0f || space == 1f)
            {
                return null;
            }

            return UnheldDataSelector(material, reads, "_VoronoiUV", "the UV space reads that coordinate");
        }

        /// <summary>
        /// P10-AT-290 and P10-AT-291: the pixelate mode samples the member
        /// texture at the snapped UV0 (:25072-25109, :25120-25122), and the
        /// CRT screen reads UV0 as pixel data (:24996-24999, through
        /// :25147 and :31740). The screen type is an int (:24942), so only
        /// the exact other types leave UV0 unread.
        /// </summary>
        private static string UnheldVideoEffects(Material material)
        {
            if (!material.IsKeywordEnabled(VideoEffects))
            {
                return null;
            }

            var pixelate = material.GetFloat("_VideoPixelateToResolution");
            if (pixelate != 0f)
            {
                return "The property '_VideoPixelateToResolution' is " + Number(pixelate) +
                       ". The route needs 0, because the pixelate mode samples the" +
                       " main texture at a snapped UV0.";
            }

            var type = material.GetFloat("_VideoType");
            if (type == 0f || type == 1f || type == 3f || type == 4f || type == 5f)
            {
                return null;
            }

            return "The property '_VideoType' is " + Number(type) +
                   ". The route needs 0, 1, 3, 4 or 5, because the CRT screen" +
                   " reads UV0 as pixel data.";
        }

        /// <summary>
        /// P10-AT-295: each text layer reads its selected coordinate as
        /// the text position (:36358-36377). The shader tests each switch
        /// at 0.5; here any value other than exactly 0, NaN included,
        /// counts as on.
        /// </summary>
        private static string UnheldTextLayers(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(Text))
            {
                return null;
            }

            foreach (var layer in TextLayers)
            {
                if (material.GetFloat(layer.Enabled) == 0f)
                {
                    continue;
                }

                var unheld = UnheldDataSelector(
                    material, reads, layer.Selector, "the text layer reads that coordinate");
                if (unheld != null)
                {
                    return unheld;
                }
            }

            return null;
        }

        /// <summary>
        /// The sentence for a selector that a feature reads as data, or
        /// writes, and that does not name another coordinate
        /// (P10-AT-009).
        /// </summary>
        private static string UnheldDataSelector(
            Material material, AtlasMeshChannelReads reads,
            string selectorProperty, string reason)
        {
            var selector = material.GetFloat(selectorProperty);
            reads.Record(selectorProperty, selector);
            return PoiyomiCompanionRoutes.IsOtherCoordinate(selector)
                ? null
                : "The property '" + selectorProperty + "' is " + Number(selector) +
                  ". The route needs " + OtherCoordinates + ", because " + reason + ".";
        }

        /// <summary>
        /// P10-AT-273: the parallax march samples the height map at its
        /// coordinate plus offsets of the parallax coordinate (:26387,
        /// :26440, samples :26325 and :26330). A page scales the
        /// coordinate but not the offsets, so a UV0 use refuses. On
        /// another coordinate the height map stays bound.
        /// </summary>
        private static AtlasCompanionRoute HeightMapRoute()
        {
            const string selectorProperty = "_HeightMapUV";
            var use = PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { Parallax });
            return new AtlasCompanionRoute(
                "_HeightMap",
                AtlasCompanionSampler.Member,
                Array.Empty<(string, Vector4)>(),
                new[] { selectorProperty },
                use,
                material => use(material, false) == AtlasRouteUse.Uv0
                    ? "The property '" + selectorProperty + "' is " +
                      Number(material.GetFloat(selectorProperty)) +
                      ". The route needs " + OtherCoordinates + ", because the" +
                      " parallax samples the height map at offsets that a page" +
                      " does not scale."
                    : null,
                selectorProperty);
        }

        /// <summary>
        /// P10-AT-282: the pathing map follows the standard pattern with
        /// the inline point repeat sampler while <c>_PathPointSampling</c>
        /// is on, and the inline linear repeat sampler otherwise
        /// (:35512-35519). The route records the point repeat facts, so a
        /// UV0 use needs the switch at exactly 1.
        /// </summary>
        private static AtlasCompanionRoute PathingMapRoute()
        {
            const string samplingProperty = "_PathPointSampling";
            var standard = PoiyomiCompanionRoutes.Standard(
                "_PathingMap", AtlasCompanionSampler.InlinePointRepeat, new[] { Pathing }, false);
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties.Concat(new[] { samplingProperty }).ToArray(),
                standard.UseOf,
                material =>
                {
                    var unheld = standard.UnheldRequiredValue(material);
                    if (unheld != null || standard.UseOf(material, false) != AtlasRouteUse.Uv0)
                    {
                        return unheld;
                    }

                    var sampling = material.GetFloat(samplingProperty);
                    return sampling == 1f
                        ? null
                        : "The property '" + samplingProperty + "' is " + Number(sampling) +
                          ". The route needs 1, because the route records the point" +
                          " sampler of the pathing map.";
                },
                standard.CoordinateSelector);
        }

        /// <summary>
        /// P10-AT-292: the pixel texture is sampled at its coordinate
        /// times the video resolution (:25115, :31735), so a page can
        /// never serve it. A UV0 use refuses; on another coordinate the
        /// texture stays bound.
        /// </summary>
        private static AtlasCompanionRoute VideoPixelTextureRoute()
        {
            const string selectorProperty = "_VideoPixelTextureUV";
            var use = PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { VideoEffects });
            return new AtlasCompanionRoute(
                "_VideoPixelTexture",
                AtlasCompanionSampler.Member,
                Array.Empty<(string, Vector4)>(),
                new[] { selectorProperty },
                use,
                material => use(material, false) == AtlasRouteUse.Uv0
                    ? "The property '" + selectorProperty + "' is " +
                      Number(material.GetFloat(selectorProperty)) +
                      ". The route needs " + OtherCoordinates + ", because the" +
                      " pixel texture scales its coordinate by the video resolution."
                    : null,
                selectorProperty);
        }

        private static string[] RowFlags(string prefix)
        {
            var flags = new List<string>();
            for (var row = 0; row < 4; row++)
            {
                for (var column = 0; column < 4; column++)
                {
                    flags.Add(prefix + row + "_" + column);
                }
            }

            return flags.ToArray();
        }
    }
}
