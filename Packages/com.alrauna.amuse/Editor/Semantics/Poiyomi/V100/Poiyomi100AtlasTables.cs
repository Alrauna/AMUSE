using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    internal static class Poiyomi100AtlasTables
    {
        /// <summary>
        /// The four reviewed 10.0 rows share this main color route
        /// (2026-12-19 Poiyomi 10.0.32 admission, P10-AT-300). No 9.3
        /// route entry carries over. The member, the
        /// keywords, the neutrals, the companions, the table rule and
        /// the keyword sets come from the 2026-12-18 Poiyomi 10.0 atlas
        /// review (<see cref="Poiyomi100AtlasRoutes"/>), and the live
        /// value model from the 10.0 live-value review.
        /// </summary>
        internal static readonly AtlasRouteTable ReviewedMainColor =
            new AtlasRouteTable(
                "_MainTex",
                Poiyomi100AtlasRoutes.NeutralTextures,
                Poiyomi100AtlasRoutes.AllowedKeywords,
                Poiyomi100AtlasRoutes.ConditionProperties,
                new (string, Vector4)[]
                {
                    ("_MainTex_ST", new Vector4(1f, 1f, 0f, 0f)),
                    ("_MainTexPan", new Vector4(0f, 0f, 0f, 0f)),
                },
                Poiyomi100AtlasRoutes.UnheldRequiredValue,
                null,
                Poiyomi100AtlasRoutes.Routes(),
                null,
                Poiyomi100LiveValues.Model,
                Poiyomi100KeywordSets.PlaceholderFreeKeywordSets);
    }
}
