using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteTable;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal static class PoiyomiAtlasTables
    {
        /// <summary>
        /// The route table of one attested Poiyomi row, or null when the
        /// row has no reviewed route table. The keyword review of
        /// 2026-11-23 read the two bundled 9.3 rows only, so a 9.3
        /// release row keeps the plain route until a review reads its
        /// source. A 10.0 row never gets a 9.3 table, because no 9.3
        /// rule applies to 10.0 by inheritance (2026-12-17 Poiyomi 10.0
        /// row measurement, docs/decisions.md "Attestation"). The
        /// 2026-12-18 atlas review and 2026-12-19 Poiyomi 10.0.32 admission
        /// cover only flagged rows (P10-AT-083). They take the 10.0 table.
        /// Every other 10.0 row refuses with NoRouteTable.
        /// </summary>
        internal static AtlasRouteTable ForRow(PoiyomiAdmittedSource row)
        {
            if (row.Generation == PoiyomiShaderGeneration.V100)
            {
                return row.AtlasRouteReviewed
                    ? Poiyomi100AtlasTables.ReviewedMainColor
                    : null;
            }

            if (row.Generation != PoiyomiShaderGeneration.V93)
            {
                return null;
            }

            return row.AtlasRouteReviewed ? ReviewedMainColor : MainColor;
        }

        // Keep the arrays before the tables whose initializers read them.
        private static readonly string[] PoiyomiKeyOnlyKeywords =
        {
            "PROP_MAINGRADATIONTEX",
            "POI_BLACKLIGHTMASKING",
            "GEOM_TYPE_MESH",
            "POI_VERTEX_GLITCHING",
            "POI_VERTEX_GLITCHING_TEXTURE",
            "POI_LTCGI",
            "VIGNETTE_MASKED",
            "_LIGHTINGMODE_REALISTIC",
            "_LIGHTINGMODE_WRAPPED",
            "_LIGHTINGMODE_FLAT",
            "_POI_DEPTH_RIMLIGHT",
            "POI_MIRROR",
            "POI_NORMALCORRECT",
            "POIBS_ENABLE",
            "POIBS_BLOOMFOG",
            "BSSBLOOMFOGTYPE_HEIGHT",
            "_STOCHASTICMODE_NONE",
        };

        private static readonly string[] PoiyomiKeyOnlyNeutralTextures =
        {
            "_MainGradationTex",
            "_ToonRamp",
            "_SkinLUT",
            "_ClothDFG",
            "_Matcap",
            "_Matcap2",
            "_Matcap3",
            "_Matcap4",
            "_CubeMap",
            "_ReflectionCubeTex",
            "_MochieReflCube",
            "_ClearCoatFallback",
            "_MetallicGlossMap",
            "_VideoGameboyRamp",
            "_DissolveEdgeGradient",
            "_TextGlyphs",
            "_VertexGlitchMap",
        };

        // The reviewed companion routes, built once. The field sits
        // above the tables, because the reviewed table initializer
        // reads it. Its build touches only the group classes, so the
        // initialization order stays safe.
        private static readonly AtlasCompanionRoute[]
            PoiyomiReviewedRoutes = CollectPoiyomiCompanionRoutes();

        private static AtlasCompanionRoute[] CollectPoiyomiCompanionRoutes()
        {
            var routes = new List<AtlasCompanionRoute>();
            routes.AddRange(PoiyomiAlwaysOnRoutes.Routes());
            routes.AddRange(PoiyomiLightingRoutes.Routes());
            routes.AddRange(PoiyomiMatcapRimEmissionRoutes.Routes());
            routes.AddRange(PoiyomiColorEffectsRoutes.Routes());
            return routes.ToArray();
        }

        /// <summary>
        /// The Poiyomi 9.3 main color route. The four admitted rows of
        /// <see cref="PoiyomiSourceAttestation"/> share it,
        /// because the release and bundled files declare the same route
        /// surface. Member: <c>_MainTex</c> on UV0. Neutral: the five
        /// vendor textures a fresh material assigns.
        /// </summary>
        internal static readonly AtlasRouteTable MainColor =
            new AtlasRouteTable(
                "_MainTex",
                new[]
                {
                    "_ToonRamp",
                    "_SkinLUT",
                    "_ClothDFG",
                    "_DistortionFlowTexture",
                    "_DistortionFlowTexture1",
                },
                new[]
                {
                    "BSSBLOOMFOGTYPE_HEIGHT",
                    "VIGNETTE_MASKED",
                    "_LIGHTINGMODE_FLAT",
                    "_RIMSTYLE_POIYOMI",
                    "_RIM2STYLE_POIYOMI",
                    "_STOCHASTICMODE_DELIOT_HEITZ",
                    "_STYLIZEDREFLECTIONMODE_UNITYCHAN",
                },
                new[]
                {
                    "_MainTexUV",
                    "_MainPixelMode",
                    "_MainTexStochastic",
                    "_AlphaSharpenedA2C",
                    "_AlphaToCoverage",
                    "_RenderingAOBlockerEnabled",
                    "_MainTex_ST",
                    "_MainTexPan",
                },
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                (material, meshChannelReads) =>
                    UnheldPoiyomiMainColorRequiredValue(material));

        /// <summary>
        /// The reviewed Poiyomi 9.3 main color route. It follows the
        /// keyword review of 2026-11-23, so only the two bundled 9.3
        /// rows use it. It is a superset of
        /// <see cref="MainColor"/>: the same member, the same
        /// main transform, the same conditions and required values,
        /// plus the KeyOnly keywords and neutrals of the review, plus
        /// the companion routes and families of the four feature
        /// groups. The allowed list stays an allow list, so a keyword
        /// the review did not class refuses.
        /// </summary>
        internal static readonly AtlasRouteTable ReviewedMainColor =
            new AtlasRouteTable(
                "_MainTex",
                PoiyomiReviewedNeutralProperties(),
                PoiyomiReviewedAllowedKeywords(),
                PoiyomiReviewedConditionProperties(),
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                UnheldPoiyomiReviewedRequiredValue,
                null,
                PoiyomiReviewedRoutes,
                null,
                PoiyomiLiveValues.Model,
                PoiyomiKeywordSets.PlaceholderFreeKeywordSets);

        /// <summary>
        /// The neutrals of the reviewed Poiyomi route: the old
        /// neutrals, the KeyOnly neutrals of the review, and the
        /// neutrals of the four groups. A texture that a group routes
        /// is never neutral, so a route always wins over the old
        /// neutral entry once the group fills.
        /// </summary>
        private static string[] PoiyomiReviewedNeutralProperties()
        {
            var routed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var route in PoiyomiReviewedRoutes)
            {
                routed.Add(route.Property);
            }

            var names = new List<string>();
            AppendNew(names, MainColor.NeutralProperties, routed);
            AppendNew(names, PoiyomiKeyOnlyNeutralTextures, routed);
            AppendNew(names, PoiyomiAlwaysOnRoutes.NeutralTextures, routed);
            AppendNew(names, PoiyomiLightingRoutes.NeutralTextures, routed);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.NeutralTextures,
                routed);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.NeutralTextures, routed);
            return names.ToArray();
        }

        /// <summary>
        /// The allowed keywords of the reviewed Poiyomi route: the
        /// seven keywords of the old table, the KeyOnly keywords of
        /// the review, and the keywords of the four groups.
        /// </summary>
        private static string[] PoiyomiReviewedAllowedKeywords()
        {
            var names = new List<string>();
            AppendNew(names, MainColor.AllowedKeywords, null);
            AppendNew(names, PoiyomiKeyOnlyKeywords, null);
            AppendNew(names, PoiyomiAlwaysOnRoutes.AllowedKeywords, null);
            AppendNew(names, PoiyomiLightingRoutes.AllowedKeywords, null);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.AllowedKeywords,
                null);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.AllowedKeywords, null);
            return names.ToArray();
        }

        private static string[] PoiyomiReviewedConditionProperties()
        {
            var names = new List<string>(
                MainColor.ConditionProperties);
            AppendNew(
                names, PoiyomiAlwaysOnRoutes.ConditionProperties, null);
            AppendNew(
                names, PoiyomiLightingRoutes.ConditionProperties, null);
            AppendNew(
                names,
                PoiyomiMatcapRimEmissionRoutes.ConditionProperties,
                null);
            AppendNew(
                names, PoiyomiColorEffectsRoutes.ConditionProperties, null);
            return names.ToArray();
        }

        /// <summary>
        /// The first failing sentence of the main color rule and
        /// then the four group rules, in group order. The group rules
        /// record their reads of the mesh channels UV1 to UV3.
        /// </summary>
        private static string UnheldPoiyomiReviewedRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return UnheldPoiyomiMainColorRequiredValue(material) ??
                   PoiyomiAlwaysOnRoutes.UnheldRequiredValue(material) ??
                   PoiyomiLightingRoutes.UnheldRequiredValue(
                       material, meshChannelReads) ??
                   PoiyomiMatcapRimEmissionRoutes.UnheldRequiredValue(
                       material, meshChannelReads) ??
                   PoiyomiColorEffectsRoutes.UnheldRequiredValue(
                       material, meshChannelReads);
        }

        private static void AppendNew(
            List<string> names,
            IReadOnlyCollection<string> additions,
            HashSet<string> excluded)
        {
            foreach (var name in additions)
            {
                if (excluded != null && excluded.Contains(name))
                {
                    continue;
                }

                if (names.Contains(name))
                {
                    continue;
                }

                names.Add(name);
            }
        }

        private static readonly string[] PoiyomiZeroScalars =
        {
            "_MainTexUV",
            "_MainPixelMode",
            "_MainTexStochastic",
        };

        private static string UnheldPoiyomiMainColorRequiredValue(
            Material material)
        {
            var zero = FirstNonZero(material, PoiyomiZeroScalars);
            if (zero != null)
            {
                return zero;
            }

            if (material.GetFloat("_AlphaSharpenedA2C") != 0f &&
                material.GetFloat("_AlphaToCoverage") != 0f)
            {
                return "The properties '_AlphaSharpenedA2C' and" +
                       " '_AlphaToCoverage' are both on. The route needs" +
                       " one of them at 0.";
            }

            return FirstNonZero(
                material, new[] { "_RenderingAOBlockerEnabled" });
        }
    }
}
