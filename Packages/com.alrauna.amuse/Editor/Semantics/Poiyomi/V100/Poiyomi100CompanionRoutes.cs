using System.Linq;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// Route builders that the feature groups of the reviewed Poiyomi
    /// 10.0.29 route share (2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The standard pattern itself
    /// is <see cref="PoiyomiCompanionRoutes.Standard"/>.
    /// </summary>
    internal static class Poiyomi100CompanionRoutes
    {
        /// <summary>
        /// A route whose texture the shader reads only inside the block
        /// of one more keyword. With that keyword off the texture is
        /// never read, so the use is inert.
        /// </summary>
        internal static AtlasCompanionRoute InsideBlock(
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
    }
}
