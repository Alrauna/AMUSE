using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q1 (lighting modes and light data) of the
    /// reviewed Poiyomi 10.0 route (2026-12-18 Poiyomi 10.0 atlas
    /// review, groups Q1 and Q5, docs/decisions.md "Attestation";
    /// ledger rows P10-AT-150 to P10-AT-174).
    /// <see cref="Poiyomi100AtlasRoutes"/> joins it into the table.
    /// Line numbers name Poiyomi Toon.shader 10.0.29.
    /// </summary>
    internal static class Poiyomi100LightingRoutes
    {
        private const string TextureRamp = "_LIGHTINGMODE_TEXTURERAMP";
        private const string MultilayerMath = "_LIGHTINGMODE_MULTILAYER_MATH";
        private const string ShadeMap = "_LIGHTINGMODE_SHADEMAP";
        private const string Skin = "_LIGHTINGMODE_SKIN";
        private const string Cloth = "_LIGHTINGMODE_CLOTH";
        private const string Sdf = "_LIGHTINGMODE_SDF";
        private const string LightDataSdfMap = "PROP_LIGHTDATASDFMAP";

        /// <summary>
        /// The keywords of the group. Each adds reads that the routes
        /// and the table rules below cover, or none.
        /// </summary>
        internal static readonly string[] AllowedKeywords =
        {
            TextureRamp, // P10-AT-150
            MultilayerMath, // P10-AT-151
            ShadeMap, // P10-AT-152
            "_LIGHTINGMODE_REALISTIC", // P10-AT-153
            Skin, // P10-AT-154
            Cloth, // P10-AT-155
            Sdf, // P10-AT-156
            "PROP_LIGHTINGAOMAPS", // P10-AT-157
            "PROP_LIGHTINGDETAILSHADOWMAPS", // P10-AT-158
            "PROP_LIGHTINGSHADOWMASKS", // P10-AT-159
            LightDataSdfMap, // P10-AT-160
        };

        /// <summary>
        /// The values of the table rules of the group. No animation and
        /// no property block may touch one.
        /// </summary>
        internal static readonly string[] ConditionProperties =
        {
            "_ToonRampCount",
            "_ToonRampUVSelector",
            "_LightDataSDFMapLOD",
        };

        /// <summary>
        /// The companion routes of the group (P10-AT-161 to
        /// P10-AT-171).
        /// </summary>
        internal static IEnumerable<AtlasCompanionRoute> Routes()
        {
            // P10-AT-161: :28965 samples the ramp with the inline
            // linear clamp sampler at the light coordinate. The row
            // rule is UnheldRampRow.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_ToonRamp", AtlasCompanionSampler.InlineClamp, TextureRamp);

            // P10-AT-162: :28971, :29100, :29121, :29131, :29143, the
            // standard pattern with the sampler of _MainTex.
            foreach (var texture in new[]
                     {
                         "_MultilayerMathBlurMap", "_ShadowStrengthMask",
                         "_ShadowColorTex", "_Shadow2ndColorTex",
                         "_Shadow3rdColorTex",
                     })
            {
                yield return PoiyomiCompanionRoutes.Standard(
                    texture,
                    AtlasCompanionSampler.Member,
                    new[] { MultilayerMath },
                    false);
            }

            // P10-AT-163: :29044-29052.
            yield return ShadowBorderMaskRoute();

            // P10-AT-164: :28678, :28685, the standard pattern with the
            // sampler of _MainTex.
            foreach (var texture in new[] { "_1st_ShadeMap", "_2nd_ShadeMap" })
            {
                yield return PoiyomiCompanionRoutes.Standard(
                    texture,
                    AtlasCompanionSampler.Member,
                    new[] { ShadeMap },
                    false);
            }

            // P10-AT-165: :29395, the standard pattern with the sampler
            // of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_SkinThicknessMap",
                AtlasCompanionSampler.Member,
                new[] { Skin },
                false);

            // P10-AT-166: :29455 samples the lookup with the inline
            // linear clamp sampler at the light and scatter coordinate.
            yield return Poiyomi100CompanionRoutes.Bound(
                "_SkinLUT", AtlasCompanionSampler.InlineClamp, Skin);

            // P10-AT-167: :28571, the standard pattern with the sampler
            // of _MainTex.
            yield return PoiyomiCompanionRoutes.Standard(
                "_ClothMetallicSmoothnessMap",
                AtlasCompanionSampler.Member,
                new[] { Cloth },
                false);

            // P10-AT-168: :28482 samples the lookup with the inline
            // linear clamp sampler at (NoV, roughness).
            yield return Poiyomi100CompanionRoutes.Bound(
                "_ClothDFG", AtlasCompanionSampler.InlineClamp, Cloth);

            // P10-AT-169: :29476.
            yield return SdfShadingRoute();

            // P10-AT-170: :37941, :37961, :37973, the standard pattern
            // with the sampler of _MainTex, gated only on the texture
            // keyword that Thry keeps on while the map is assigned.
            yield return PoiyomiCompanionRoutes.Standard(
                "_LightingDetailShadowMaps",
                AtlasCompanionSampler.Member,
                new[] { "PROP_LIGHTINGDETAILSHADOWMAPS" },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_LightingShadowMasks",
                AtlasCompanionSampler.Member,
                new[] { "PROP_LIGHTINGSHADOWMASKS" },
                false);
            yield return PoiyomiCompanionRoutes.Standard(
                "_LightingAOMaps",
                AtlasCompanionSampler.Member,
                new[] { "PROP_LIGHTINGAOMAPS" },
                false);

            // P10-AT-171: :24098-24106, the standard pattern with the
            // inline linear repeat sampler. The LOD rule is
            // UnheldLightDataSdfLod.
            yield return PoiyomiCompanionRoutes.Standard(
                "_LightDataSDFMap",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { LightDataSdfMap },
                false);
        }

        /// <summary>
        /// The first table rule of the group that the material breaks,
        /// as a sentence, or null.
        /// </summary>
        internal static string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads reads)
        {
            return UnheldRampRow(material, reads) ?? UnheldLightDataSdfLod(material);
        }

        /// <summary>
        /// P10-AT-161: with more than one ramp row, :28960-28963 picks
        /// the row from <c>poiMesh.uv[_ToonRampUVSelector].y</c>. A page
        /// moves UV0, so the selector must name another coordinate
        /// (P10-AT-009), or the count must be at most 1. The shader
        /// branches on a count above 1; the compare here admits only a
        /// count at most 1, so a NaN counts as a row pick.
        /// </summary>
        private static string UnheldRampRow(
            Material material, AtlasMeshChannelReads reads)
        {
            if (!material.IsKeywordEnabled(TextureRamp))
            {
                return null;
            }

            var count = material.GetFloat("_ToonRampCount");
            if (count <= 1f)
            {
                return null;
            }

            var selector = material.GetFloat("_ToonRampUVSelector");
            if (PoiyomiCompanionRoutes.IsOtherCoordinate(selector))
            {
                reads.Record("_ToonRampUVSelector", selector);
                return null;
            }

            return "The property '_ToonRampCount' is " + Number(count) +
                   ", and '_ToonRampUVSelector' is " + Number(selector) +
                   ". The route needs a count of at most 1, or a ramp" +
                   " row selector of 1, 2, 3, 4, 5, 8 or 9.";
        }

        /// <summary>
        /// P10-AT-171: above LOD 0, :24098-24101 samples the SDF map
        /// with the gradients <c>max(poiMesh.dx, sdfLod)</c> and
        /// <c>max(poiMesh.dy, sdfLod)</c>, the derivatives of UV0
        /// (:37470-37471). A page moves UV0, so the mip of the map
        /// changes on any coordinate. An assigned map needs LOD 0; the
        /// compare is exact, so a NaN refuses. An unassigned map reads
        /// the white default at every LOD.
        /// </summary>
        private static string UnheldLightDataSdfLod(Material material)
        {
            if (!material.IsKeywordEnabled(LightDataSdfMap) ||
                material.GetTexture("_LightDataSDFMap") == null)
            {
                return null;
            }

            var lod = material.GetFloat("_LightDataSDFMapLOD");
            return lod == 0f
                ? null
                : "The property '_LightDataSDFMapLOD' is " + Number(lod) +
                  ". The route needs 0, because the LOD branch reads the" +
                  " UV0 derivatives.";
        }

        /// <summary>
        /// P10-AT-163: the shadow border mask follows the standard
        /// pattern with the inline linear repeat sampler while its LOD
        /// is 0 (:29051). Any other LOD, NaN included, takes the branch
        /// at :29047, which samples with explicit derivatives floored
        /// by a constant that does not scale with a page. So a UV0 use
        /// needs LOD 0. On another coordinate the mask stays bound and
        /// reads its own derivatives.
        /// </summary>
        private static AtlasCompanionRoute ShadowBorderMaskRoute()
        {
            const string lodProperty = "_ShadowBorderMaskLOD";
            var standard = PoiyomiCompanionRoutes.Standard(
                "_ShadowBorderMask",
                AtlasCompanionSampler.InlineLinearRepeat,
                new[] { MultilayerMath },
                false);
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties.Append(lodProperty).ToArray(),
                standard.UseOf,
                material =>
                {
                    var unheld = standard.UnheldRequiredValue(material);
                    if (unheld != null ||
                        standard.UseOf(material, false) != AtlasRouteUse.Uv0)
                    {
                        return unheld;
                    }

                    var lod = material.GetFloat(lodProperty);
                    return lod == 0f
                        ? null
                        : "The property '" + lodProperty + "' is " +
                          Number(lod) + ". The route needs 0, because the" +
                          " LOD branch samples with explicit derivatives.";
                },
                standard.CoordinateSelector);
        }

        /// <summary>
        /// P10-AT-169: :29476 multiplies the SDF coordinate by
        /// <c>float2(filpU, 1)</c>, where <c>filpU</c> follows the side
        /// of the light. No page can follow that flip, so a UV0 use
        /// refuses. On another coordinate the texture stays bound.
        /// </summary>
        private static AtlasCompanionRoute SdfShadingRoute()
        {
            const string selectorProperty = "_SDFShadingTextureUV";
            Func<Material, bool, AtlasRouteUse> use =
                PoiyomiCompanionRoutes.SelectorUse(selectorProperty, new[] { Sdf });
            return new AtlasCompanionRoute(
                "_SDFShadingTexture",
                AtlasCompanionSampler.Member,
                Array.Empty<(string, Vector4)>(),
                new[] { selectorProperty },
                use,
                material => use(material, false) == AtlasRouteUse.Uv0
                    ? "The property '" + selectorProperty + "' is " +
                      Number(material.GetFloat(selectorProperty)) +
                      ". The route needs 1, 2, 3, 4, 5, 8 or 9, because" +
                      " the SDF sample flips its coordinate with the light."
                    : null,
                selectorProperty);
        }
    }
}
