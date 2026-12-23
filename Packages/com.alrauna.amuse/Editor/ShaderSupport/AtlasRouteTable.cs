using System;
using System.Collections.Generic;
using UnityEngine;
using static Alrauna.Amuse.Editor.ShaderSupport.AtlasRouteValues;

namespace Alrauna.Amuse.Editor.ShaderSupport
{
    /// <summary>
    /// One admitted shader row's atlas route: the member texture that
    /// moves into a page, the assigned textures no reachable code
    /// samples, the local feature keywords a use may hold, the
    /// condition properties no animation or property block may touch,
    /// and the required values a material must hold.
    /// <para>
    /// The keyword list is an allowed list, so it is complete by
    /// construction. A keyword that is not on the list refuses the use.
    /// A feature that a review missed therefore cannot pass. The source
    /// review of 2026-11-19 fixed the entries against the pinned shader
    /// digests, so a pinned row cannot gain an unlisted feature.
    /// </para>
    /// <para>
    /// <see cref="UnheldRequiredValue"/> covers the scalar required
    /// values only. The texture transform has its own capture step and
    /// its own refusal, because a moved texture with non-identity
    /// tiling needs a different hint than a wrong feature value. The
    /// transform properties are listed separately with the identity
    /// vector each must hold.
    /// </para>
    /// </summary>
    internal sealed class AtlasRouteTable
    {
        /// <summary>
        /// The reviewed live value model of the row. It is null on
        /// every table that no source review covers. The capture
        /// consults it when it builds the material key.
        /// </summary>
        internal AtlasLiveValueModel LiveValues { get; }

        internal string MemberProperty { get; }

        internal IReadOnlyCollection<string> NeutralProperties { get; }

        internal IReadOnlyCollection<string> AllowedKeywords { get; }

        /// <summary>
        /// The properties whose value is a route condition. No clip and
        /// no property block may target one. The list holds the scalar
        /// conditions and the two transform properties.
        /// </summary>
        internal IReadOnlyCollection<string> ConditionProperties { get; }

        /// <summary>
        /// The transform properties of the member texture with the exact
        /// identity vector each must hold. The capture reads each
        /// through <see cref="Material.GetVector"/> and compares with
        /// exact equality.
        /// </summary>
        internal IReadOnlyList<(string Property, Vector4 Identity)>
            TransformProperties { get; }

        /// <summary>
        /// Texture properties that no shader code samples. The page
        /// material sets each one the material declares to the main
        /// page, so it keeps naming the moved texture.
        /// </summary>
        internal IReadOnlyCollection<string> MemberCopyProperties { get; }

        /// <summary>
        /// The companion routes in review order. An assigned texture on
        /// any other property that is not the member, a member copy, or
        /// neutral refuses the use.
        /// </summary>
        internal IReadOnlyList<AtlasCompanionRoute> CompanionRoutes { get; }

        /// <summary>
        /// The keyword sets of the row that declare no <c>_</c>
        /// placeholder, each in declaration order. A use whose
        /// material turns on no keyword of one set refuses, because
        /// Unity then draws the first keyword of the set. The list is
        /// empty on every table that no source review covers.
        /// </summary>
        internal IReadOnlyList<IReadOnlyList<string>>
            PlaceholderFreeKeywordSets { get; }

        private readonly Func<Material, AtlasMeshChannelReads, string>
            unheldRequiredValue;

        private readonly Func<string, bool> hasOutlinePass;

        internal AtlasRouteTable(
            string memberProperty,
            string[] neutralProperties,
            string[] allowedKeywords,
            string[] conditionProperties,
            (string, Vector4)[] transformProperties,
            Func<Material, AtlasMeshChannelReads, string> unheldRequiredValue,
            string[] memberCopyProperties = null,
            AtlasCompanionRoute[] companionRoutes = null,
            Func<string, bool> hasOutlinePass = null,
            AtlasLiveValueModel liveValues = null,
            IReadOnlyList<IReadOnlyList<string>> placeholderFreeKeywordSets = null)
        {
            MemberProperty = memberProperty;
            NeutralProperties = Array.AsReadOnly(neutralProperties);
            AllowedKeywords = Array.AsReadOnly(allowedKeywords);
            ConditionProperties = Array.AsReadOnly(conditionProperties);
            TransformProperties = Array.AsReadOnly(transformProperties);
            this.unheldRequiredValue = unheldRequiredValue;
            MemberCopyProperties = Array.AsReadOnly(
                memberCopyProperties ?? Array.Empty<string>());
            CompanionRoutes = Array.AsReadOnly(
                companionRoutes ?? Array.Empty<AtlasCompanionRoute>());
            this.hasOutlinePass = hasOutlinePass ?? (_ => false);
            LiveValues = liveValues;
            PlaceholderFreeKeywordSets = placeholderFreeKeywordSets ??
                Array.Empty<IReadOnlyList<string>>();
        }

        /// <summary>
        /// Whether the shader row has an outline pass.
        /// </summary>
        internal bool HasOutlinePass(string shaderRowName)
        {
            return hasOutlinePass(shaderRowName);
        }

        /// <summary>
        /// The first scalar required value of the row that the material
        /// does not hold, as a sentence that names the property, its
        /// value, and the value the route needs. Null when the material
        /// holds every value. Every flag compare is exact, because
        /// these are authored flags and not measured values. So a NaN
        /// flag refuses. A rule that the material passes with a read of
        /// the mesh channel UV1, UV2, or UV3 records that read.
        /// </summary>
        internal string UnheldRequiredValue(
            Material material, AtlasMeshChannelReads meshChannelReads)
        {
            return unheldRequiredValue(material, meshChannelReads);
        }

        /// <summary>
        /// The sentence for the first property that must be zero and is
        /// not, or null when every property is zero.
        /// </summary>
        internal static string FirstNonZero(
            Material material, string[] properties)
        {
            var property = FirstSetFlag(material, properties);
            return property == null
                ? null
                : "The property '" + property + "' is " +
                  Number(material.GetFloat(property)) +
                  ". The route needs 0.";
        }

        internal static string FirstSetFlag(Material material, string[] flags)
        {
            foreach (var flag in flags)
            {
                if (material.GetFloat(flag) != 0f)
                {
                    return flag;
                }
            }

            return null;
        }
    }
}
