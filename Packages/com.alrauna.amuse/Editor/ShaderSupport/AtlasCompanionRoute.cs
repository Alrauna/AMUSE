using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.ShaderSupport
{
    /// <summary>
    /// One texture property that a row samples at the main UV0
    /// coordinate under a material condition. An assigned texture on
    /// a UV0 route moves into a companion page. The page uses the main
    /// page layout, scaled by a power of two.
    /// <para>
    /// The transform properties must hold their identity, because the
    /// page moves one UV region. The condition properties decide the
    /// use, so no clip and no property block may touch them while the
    /// texture is assigned.
    /// </para>
    /// </summary>
    internal sealed class AtlasCompanionRoute
    {
        internal string Property { get; }

        internal AtlasCompanionSampler Sampler { get; }

        internal IReadOnlyList<(string Property, Vector4 Identity)>
            TransformProperties { get; }

        /// <summary>
        /// The material properties that decide <see cref="UseOf"/> or
        /// <see cref="UnheldRequiredValue"/>.
        /// </summary>
        internal IReadOnlyCollection<string> ConditionProperties { get; }

        /// <summary>
        /// The property whose value 1, 2, or 3 names the mesh channel
        /// UV1, UV2, or UV3 that the shader reads the texture at on an
        /// <see cref="AtlasRouteUse.OtherCoordinates"/> use, or null
        /// when no such selector exists. The capture reads it only for
        /// an assigned texture on that use, because the texture then
        /// stays bound while the atlas rewrites UV0.
        /// </summary>
        internal string CoordinateSelector { get; }

        // A conditional sample or several reads of one texture can
        // replace the ordinary single-selector rule.
        internal Action<Material, AtlasMeshChannelReads> CustomBoundReads { get; }

        private readonly Func<Material, bool, AtlasRouteUse> use;
        private readonly string[] switches;

        private readonly Func<Material, string> unheldRequiredValue;

        internal AtlasCompanionRoute(
            string property,
            AtlasCompanionSampler sampler,
            (string, Vector4)[] transformProperties,
            string[] conditionProperties,
            Func<Material, bool, AtlasRouteUse> use,
            Func<Material, string> unheldRequiredValue = null,
            string coordinateSelector = null,
            string[] switches = null,
            Action<Material, AtlasMeshChannelReads> customBoundReads = null)
        {
            Property = property;
            Sampler = sampler;
            TransformProperties = Array.AsReadOnly(transformProperties);
            this.switches = switches ?? Array.Empty<string>();
            if (conditionProperties.Length == 0 || this.switches.Length == 0)
            {
                ConditionProperties = Array.AsReadOnly(
                    this.switches.Length == 0 ? conditionProperties : switches);
            }
            else
            {
                var all = new string[switches.Length + conditionProperties.Length];
                switches.CopyTo(all, 0);
                conditionProperties.CopyTo(all, switches.Length);
                ConditionProperties = Array.AsReadOnly(all);
            }

            this.use = use;
            this.unheldRequiredValue = unheldRequiredValue;
            CoordinateSelector = coordinateSelector;
            CustomBoundReads = customBoundReads;
        }

        /// <summary>
        /// Record the coordinates of an assigned texture that stays bound.
        /// A view-only or disabled sample may have no mesh read. The route
        /// conditions must guard every switch that can enable a selector.
        /// </summary>
        internal void RecordBoundReads(Material material, AtlasMeshChannelReads reads)
        {
            if (CustomBoundReads != null)
            {
                CustomBoundReads(material, reads);
            }
            else if (CoordinateSelector != null)
            {
                reads.Record(CoordinateSelector, material.GetFloat(CoordinateSelector));
            }
        }

        /// <summary>
        /// How the material uses the texture. The outline flag is true
        /// for a row whose shader has an outline pass.
        /// </summary>
        internal AtlasRouteUse UseOf(Material material, bool outlineRow)
        {
            return SwitchesAllow(material, null)
                ? use(material, outlineRow)
                : AtlasRouteUse.Inert;
        }

        /// <summary>
        /// An otherwise inert texture can become readable only if every
        /// off switch can change. Keywords and row gates still apply.
        /// </summary>
        internal bool CanActivate(
            Material material, bool outlineRow, Func<string, bool> isDynamic)
        {
            return switches.Length != 0 &&
                   SwitchesAllow(material, isDynamic) &&
                   use(material, outlineRow) != AtlasRouteUse.Inert;
        }

        private bool SwitchesAllow(Material material, Func<string, bool> isDynamic)
        {
            foreach (var property in switches)
            {
                if (material.GetFloat(property) == 0f &&
                    isDynamic?.Invoke(property) != true)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The sentence for a route value the material does not hold
        /// on a UV0 use, or null.
        /// </summary>
        internal string UnheldRequiredValue(Material material)
        {
            return unheldRequiredValue != null && SwitchesAllow(material, null)
                ? unheldRequiredValue(material)
                : null;
        }
    }
}
