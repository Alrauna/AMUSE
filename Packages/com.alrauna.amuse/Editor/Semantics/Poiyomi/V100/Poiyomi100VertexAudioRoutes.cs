using System.Collections.Generic;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q7 (vertex effects, AudioLink and BeatSaber)
    /// of the reviewed Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0
    /// atlas review, groups Q2 and Q7, docs/decisions.md "Attestation";
    /// ledger rows P10-AT-230 to P10-AT-254).
    /// <see cref="Poiyomi100AtlasRoutes"/> joins it into the table.
    /// Line numbers name Poiyomi Toon.shader 10.0.29.
    /// <para>
    /// The vertex effects move positions only. They read mesh
    /// coordinates through <c>vertexUV</c> to sample their masks at
    /// LOD 0, and write no coordinate. A page moves UV0 in the mesh, so
    /// a mask on UV0 moves with it.
    /// </para>
    /// </summary>
    internal static class Poiyomi100VertexAudioRoutes
    {
        private const string VertexBasics = "AUTO_EXPOSURE";
        private const string AudioLink = "POI_AUDIOLINK";
        private const string AudioLinkDecal = "POI_AL_DECAL";
        private const string AudioLinkVolumeColor = "POI_AL_VOLUMECOLOR";

        /// <summary>
        /// The keywords of the group. Each adds reads that the routes
        /// and the table rules below cover, or none.
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            VertexBasics, // P10-AT-230
            "POI_VERTEX_LOOKAT", // P10-AT-231
            "POI_VERTEX_GLITCHING", // P10-AT-232
            "POI_DEPTHBULGE", // P10-AT-233
            AudioLink, // P10-AT-234
            "POIBS_ENABLE", // P10-AT-235
        };

        /// <summary>
        /// The values of the table rules of the group. No animation and
        /// no property block may touch one.
        /// </summary>
        internal static readonly string[] ConditionProperties =
        {
            "_AudioLinkDebugEnabled",
            "_ALDecalUV",
            "_ALVolumeColorUV",
            "_VertexSpectrumMotion",
            "_VertexSpectrumUV",
        };

        /// <summary>
        /// The companion routes of the group (P10-AT-240 to
        /// P10-AT-249).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            // P10-AT-240 and P10-AT-241: :12487 and :12601.
            yield return VertexBasicsMaskRoute();

            // P10-AT-242 and P10-AT-244: :12535 and :12697 sample at LOD 0
            // with the inline linear repeat sampler at
            // poiUV(vertexUV(v, <T>UV), <T>_ST) plus the pan, the
            // standard pattern written out.
            yield return PoiyomiCompanionRoutes.Standard(
                "_VertexManipulationHeightMask",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { VertexBasics },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_LookAtMask",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { "POI_VERTEX_LOOKAT" },
                false);

            // P10-AT-245: :13108-13109 sample the glitch map with the
            // inline linear repeat sampler at a world height coordinate.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_VertexGlitchMap",
                AtlasCompanionSampler.InlineLinearRepeat,
                "POI_VERTEX_GLITCHING");

            // P10-AT-246 and P10-AT-247: :13154 and :22185 sample at LOD 0
            // with the inline linear repeat sampler at
            // poiUV(vertexUV(…, <T>UV), <T>_ST), with no pan.
            yield return VertexMaskRoute(
                "_VertexGlitchingMask", "POI_VERTEX_GLITCHING");
            yield return VertexMaskRoute("_DepthBulgeMask", "POI_DEPTHBULGE");

            // P10-AT-249: :31493, the standard pattern with the sampler of
            // _MainTex, inside the AudioLink block.
            yield return Poiyomi100CompanionRoutes.InsideBlock(
                AudioLink,
                PoiyomiCompanionRoutes.Standard(
                    "_ALDecalColorMask",
                    AtlasCompanionSampler.Member,
                    new[] { AudioLinkDecal },
                    false));
        }

        /// <summary>
        /// The first table rule of the group that the material breaks,
        /// as a sentence, or null.
        /// </summary>
        internal static string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(AudioLink))
            {
                return null;
            }

            return UnheldDebugVisualizer(material) ??
                   UnheldCoordinateAsData(
                       material, reads, AudioLinkDecal, "_ALDecalUV", "the decal") ??
                   UnheldCoordinateAsData(
                       material, reads, AudioLinkVolumeColor, "_ALVolumeColorUV", "the volume color") ??
                   UnheldSpectrum(material, reads);
        }

        /// <summary>
        /// P10-AT-248: the AudioLink debug display reads
        /// <c>poiMesh.uv[0]</c> as data in six of its modes
        /// (:11612-11682). The shader returns early below 0.5; here any
        /// value other than exactly 0, NaN included, counts as on.
        /// </summary>
        private static string UnheldDebugVisualizer(Material material)
        {
            var debug = material.GetFloat("_AudioLinkDebugEnabled");
            return debug == 0f
                ? null
                : "The property '_AudioLinkDebugEnabled' is " + Number(debug) +
                  ". The route needs 0, because the debug display reads UV0" +
                  " as data.";
        }

        /// <summary>
        /// P10-AT-250 and P10-AT-251: the AudioLink decal (:31502) and the
        /// volume color (:31772) read the selected mesh coordinate as
        /// data, not through a texture. A page moves UV0, so the
        /// selector must name another coordinate (P10-AT-009).
        /// </summary>
        private static string UnheldCoordinateAsData(
            Material material, AtlasMeshChannelReads reads,
            string keyword, string selectorProperty, string feature)
        {
            if (!material.IsKeywordEnabled(keyword))
            {
                return null;
            }

            var selector = material.GetFloat(selectorProperty);
            reads.Record(selectorProperty, selector);
            return PoiyomiCompanionRoutes.IsOtherCoordinate(selector)
                ? null
                : "The property '" + selectorProperty + "' is " + Number(selector) +
                  ". The route needs 1, 2, 3, 4, 5, 8 or 9, because " + feature +
                  " reads the mesh coordinate as data.";
        }

        /// <summary>
        /// P10-AT-243: with the vertex effects on, the spectrum motion
        /// reads <c>vertexUV(v, _VertexSpectrumUV)</c> as data (:12477-12480).
        /// The shader tests the motion at 0.5; here any value other than
        /// exactly 0, NaN included, counts as on.
        /// </summary>
        private static string UnheldSpectrum(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(VertexBasics) ||
                material.GetFloat("_VertexSpectrumMotion") == 0f)
            {
                return null;
            }

            var selector = material.GetFloat("_VertexSpectrumUV");
            reads.Record("_VertexSpectrumUV", selector);
            return PoiyomiCompanionRoutes.IsOtherCoordinate(selector)
                ? null
                : "The property '_VertexSpectrumUV' is " + Number(selector) +
                  ". The route needs 1, 2, 3, 4, 5, 8 or 9 while" +
                  " '_VertexSpectrumMotion' is on, because the spectrum" +
                  " motion reads the mesh coordinate as data.";
        }

        /// <summary>
        /// P10-AT-240 and P10-AT-241: the vertex basics mask reads its
        /// selector, which has no leading underscore
        /// (<c>VertexBasicsMaskUV</c>), with its tiling and offset and the
        /// pan <c>_VertexBasicsMaskUVPan</c> (:12487). The wind reads the
        /// same texture at a world position through the same tiling and
        /// offset (:12599-12601). A page would replace the texture under
        /// that world read, so a UV0 use needs the wind off. The shader
        /// tests the wind at 0.5; here any value other than exactly 0,
        /// NaN included, counts as on. On another coordinate the texture
        /// stays bound and both reads keep their source.
        /// </summary>
        private static AtlasCompanionRoute VertexBasicsMaskRoute()
        {
            const string selectorProperty = "VertexBasicsMaskUV";
            const string windProperty = "_VertexWindEnabled";
            return new AtlasCompanionRoute(
                "_VertexBasicsMask",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[]
                {
                    ("_VertexBasicsMask_ST", IdentityScaleOffset),
                    ("_VertexBasicsMaskUVPan", ZeroVector),
                },
                new[]
                {
                    selectorProperty,
                    "_VertexBasicsMask_ST",
                    "_VertexBasicsMaskUVPan",
                    windProperty,
                },
                PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { VertexBasics }),
                material =>
                {
                    var unheld = PoiyomiCompanionRoutes.UnheldSelector(
                        material, selectorProperty);
                    if (unheld != null)
                    {
                        return unheld;
                    }

                    var wind = material.GetFloat(windProperty);
                    return wind == 0f
                        ? null
                        : "The property '" + windProperty + "' is " + Number(wind) +
                          ". The route needs 0, because the wind reads the" +
                          " mask at a world position.";
                },
                selectorProperty);
        }

        /// <summary>
        /// A vertex mask with a selector and a tiling and offset but no
        /// pan. A UV0 use needs selector 0 and the identity transform.
        /// </summary>
        private static AtlasCompanionRoute VertexMaskRoute(string texture, string keyword)
        {
            var selectorProperty = texture + "UV";
            var transformProperty = texture + "_ST";
            return new AtlasCompanionRoute(
                texture,
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { (transformProperty, IdentityScaleOffset) },
                new[] { selectorProperty, transformProperty },
                PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { keyword }),
                material => PoiyomiCompanionRoutes.UnheldSelector(material, selectorProperty),
                selectorProperty);
        }
    }
}
