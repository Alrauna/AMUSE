using System;
using System.Linq;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// Route builders that the feature groups of the reviewed Poiyomi
    /// 10.0 route share (2026-12-18 Poiyomi 10.0 atlas review,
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
                    : null,
                route.CoordinateSelector,
                customBoundReads: route.CustomBoundReads);
        }

        // Only a bound texture needs the extra channel check. Keep the
        // normal UV0 page rules, and protect every switch the check uses
        // from both animation and property blocks on the assigned route.
        internal static AtlasCompanionRoute BoundReadWhen(
            AtlasCompanionRoute standard, Func<Material, bool> readsSelector,
            params string[] conditions)
        {
            return new AtlasCompanionRoute(
                standard.Property,
                standard.Sampler,
                standard.TransformProperties.ToArray(),
                standard.ConditionProperties.Concat(conditions).ToArray(),
                standard.UseOf,
                standard.UnheldRequiredValue,
                standard.CoordinateSelector,
                customBoundReads: (material, reads) =>
                {
                    if (readsSelector(material))
                    {
                        standard.RecordBoundReads(material, reads);
                    }
                });
        }

        /// <summary>
        /// A route for a texture that the shader samples only at a
        /// coordinate that no page moves, such as a lookup at a light
        /// or color value. While the keyword is on, the texture stays
        /// bound and keyed; otherwise it is never read.
        /// </summary>
        internal static AtlasCompanionRoute Bound(
            string texture, AtlasCompanionSampler sampler, string keyword)
        {
            return new AtlasCompanionRoute(
                texture,
                sampler,
                Array.Empty<(string, Vector4)>(),
                Array.Empty<string>(),
                (material, outlineRow) => material.IsKeywordEnabled(keyword)
                    ? AtlasRouteUse.OtherCoordinates
                    : AtlasRouteUse.Inert);
        }
    }
}
