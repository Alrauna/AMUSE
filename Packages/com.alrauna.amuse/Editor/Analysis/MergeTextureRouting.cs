using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The texture routes of a generated group of
    /// <see cref="MergeGroupPlanner"/>. Spec section 6.6.
    /// </summary>
    internal static class MergeTextureRouting
    {
        /// <summary>
        /// The material key every atlas use of one merge group shares.
        /// The merged material holds each ID's values itself, so the
        /// pages of the group need equal page facts only.
        /// </summary>
        private const string MergeAtlasMaterialKey = "AMUSE merge group";

        /// <summary>
        /// Every texture property of the lilToon 2.4.1 reviewed atlas
        /// route: the member, its copies and the companion routes.
        /// </summary>
        private static readonly HashSet<string> AtlasRouteProperties =
            RoutePropertiesOf(AtlasRouteTable.LilToonReviewedMainColor);

        /// <summary>
        /// The formats a texture array layer may take: the 0.2.0 atlas
        /// page formats in their sRGB and linear forms, without the
        /// three-channel one. GPUs sample a three-channel 2D texture
        /// after Unity widens it on upload, but they cannot hold a
        /// three-channel array (measured on 6000.0.67f1: creating an
        /// <c>R8G8B8_SRGB</c> <c>Texture2DArray</c> fails). The list is
        /// fixed, so every machine plans alike.
        /// </summary>
        private static readonly HashSet<GraphicsFormat> ArrayFormats =
            new HashSet<GraphicsFormat>
            {
                GraphicsFormat.R8G8B8A8_SRGB,
                GraphicsFormat.R8G8B8A8_UNorm,
                GraphicsFormat.RGBA_DXT1_SRGB,
                GraphicsFormat.RGBA_DXT1_UNorm,
                GraphicsFormat.RGBA_DXT5_SRGB,
                GraphicsFormat.RGBA_DXT5_UNorm,
                GraphicsFormat.R_BC4_UNorm,
                GraphicsFormat.RG_BC5_UNorm,
                GraphicsFormat.RGBA_BC7_SRGB,
                GraphicsFormat.RGBA_BC7_UNorm,
            };

        private static HashSet<string> RoutePropertiesOf(AtlasRouteTable table)
        {
            var properties = new HashSet<string>(StringComparer.Ordinal)
            {
                table.MemberProperty,
            };
            properties.UnionWith(table.MemberCopyProperties);
            foreach (var route in table.CompanionRoutes)
            {
                properties.Add(route.Property);
            }

            return properties;
        }

        /// <summary>
        /// Gives every texture that differs between the members a route,
        /// in property order, and fills the routes and the
        /// bytes of <paramref name="verdict"/>. Returns false with the
        /// refusal in <paramref name="verdict"/> when a texture has no
        /// route. A texture the VRChat fallback sees may only take the
        /// atlas route. Any other texture takes an array when one can
        /// hold it, because an array is exact at every mip level, and
        /// the atlas route otherwise. Spec section 6.6.
        /// </summary>
        internal static bool RouteTextures(
            MergeGroupPlanner.Context context, List<int> members, MergeStageTwoRules.Stage2Verdict verdict)
        {
            var uses = context.Uses;
            var first = uses[members[0]];
            var properties = new List<string>(first.Textures.Keys);
            properties.Sort(StringComparer.Ordinal);
            var differing = new List<string>();
            var tilingDiffers = new List<string>();
            foreach (var property in properties)
            {
                var binding = first.Textures[property];
                var textureDiffers = false;
                var tilingDiffer = false;
                foreach (var index in members)
                {
                    var other = BindingOf(uses[index], property);
                    textureDiffers |= other.TextureInstanceId != binding.TextureInstanceId;
                    tilingDiffer |= other.ScaleOffset != binding.ScaleOffset;
                }

                if (textureDiffers)
                {
                    differing.Add(property);
                }

                if (tilingDiffer)
                {
                    tilingDiffers.Add(property);
                }
            }

            var unadmitted = AtlasRefusalOf(context, members);
            var placed = unadmitted == null
                ? PlacedProperties(context, members)
                : new HashSet<string>(StringComparer.Ordinal);
            var fallbackHidden = MergeStageTwoRules.IsHiddenFallback(first);
            var atlas = false;
            var arrayCandidates = new List<string>();
            foreach (var property in differing)
            {
                if (!fallbackHidden && MergeStageTwoRules.FallbackNames.Contains(property))
                {
                    if (placed.Contains(property))
                    {
                        atlas = true;
                        continue;
                    }

                    return Refuse(
                        verdict,
                        "The VRChat fallback shader reads the texture '" +
                        property + "', which differs between the slots. It" +
                        " may only move to an atlas page, and " +
                        (!AtlasRouteProperties.Contains(property)
                            ? "'" + property + "' is not on the atlas route."
                            : unadmitted ??
                              "the atlas capture does not place it on a" +
                              " page for every slot."));
                }

                var arrayRefusal = ArrayRefusal(context, members, property, out var refused);
                if (refused != null)
                {
                    verdict.Refusal = refused.Refusal;
                    verdict.Detail = refused.Detail;
                    return false;
                }

                if (arrayRefusal == null)
                {
                    arrayCandidates.Add(property);
                    continue;
                }

                if (placed.Contains(property))
                {
                    atlas = true;
                    continue;
                }

                return Refuse(verdict, arrayRefusal);
            }

            // The atlas route rewrites UV0 to page coordinates, so every
            // texture the page carries must move onto it. Only a texture
            // no page carries stays in an array then.
            foreach (var property in arrayCandidates)
            {
                if (!atlas || !placed.Contains(property))
                {
                    verdict.ArrayTextures.Add(property);
                }
            }

            if (atlas)
            {
                foreach (var property in tilingDiffers)
                {
                    if (placed.Contains(property))
                    {
                        return Refuse(
                            verdict,
                            "The tiling and offset of '" + property + "'" +
                            " differ between the slots. An atlas page needs" +
                            " them equal.");
                    }
                }

                var atlasRefusal = PlanAtlas(context, members, placed, verdict);
                if (atlasRefusal != null)
                {
                    return Refuse(verdict, atlasRefusal);
                }
            }

            foreach (var property in tilingDiffers)
            {
                if (!atlas || !placed.Contains(property))
                {
                    verdict.TilingDiffers.Add(property);
                }
            }

            AddArrayFacts(uses, members, verdict);
            verdict.Routes.Sort((left, right) =>
                string.CompareOrdinal(left.Property, right.Property));
            return true;
        }

        private static bool Refuse(MergeStageTwoRules.Stage2Verdict verdict, string detail)
        {
            verdict.Refusal = MergeUseRefusal.TextureNotMergeable;
            verdict.Detail = detail;
            return false;
        }

        /// <summary>
        /// Null when the atlas capture admitted every member under the
        /// row's reviewed route, or the end of a sentence that names why
        /// not.
        /// </summary>
        private static string AtlasRefusalOf(MergeGroupPlanner.Context context, List<int> members)
        {
            if (!context.Settings.AtlasSettingsInRange)
            {
                return "the atlas page settings are out of range.";
            }

            foreach (var index in members)
            {
                var atlasUse = context.AtlasUses[index];
                var use = context.Uses[index];
                if (atlasUse == null ||
                    !string.Equals(
                        atlasUse.ShaderRowName, use.ShaderRowName,
                        StringComparison.Ordinal))
                {
                    return "the atlas capture does not admit slot " +
                           MergeGroupPlanner.Text(use.SlotIndex) + ".";
                }
            }

            return null;
        }

        /// <summary>
        /// Null when the members' textures on <paramref name="property"/>
        /// can share an array, or the sentence that names why not. A
        /// changed lilToon install comes back in
        /// <paramref name="refused"/>.
        /// </summary>
        private static string ArrayRefusal(
            MergeGroupPlanner.Context context,
            List<int> members,
            string property,
            out MergeStageTwoRules.Stage2Verdict refused)
        {
            refused = null;
            var uses = context.Uses;
            var first = BindingOf(uses[members[0]], property);
            foreach (var index in members)
            {
                var binding = BindingOf(uses[index], property);
                if (binding.TextureInstanceId == 0)
                {
                    return "Slot " + MergeGroupPlanner.Text(uses[index].SlotIndex) + " has no" +
                           " texture on '" + property + "', so the slots" +
                           " cannot share a texture array.";
                }

                if (binding.Dimension != TextureDimension.Tex2D)
                {
                    return "The texture on '" + property + "' of slot " +
                           MergeGroupPlanner.Text(uses[index].SlotIndex) + " is not a 2D" +
                           " texture, so it cannot become an array layer.";
                }

                if (binding.Width != first.Width ||
                    binding.Height != first.Height ||
                    binding.MipCount != first.MipCount ||
                    binding.Format != first.Format ||
                    !binding.Sampler.Equals(first.Sampler))
                {
                    return "The textures on '" + property + "' differ in" +
                           " size, mip count, format or sampler state" +
                           " between the slots, so they cannot share a" +
                           " texture array.";
                }
            }

            if (!ArrayFormats.Contains(first.Format))
            {
                return "The textures on '" + property + "' use the format " +
                       first.Format + ", which a texture array cannot hold.";
            }

            var row = uses[members[0]].ShaderRowName;
            if (MergeStageTwoRules.FactsOf(context, row, out refused) == null)
            {
                return null;
            }

            if (!context.ArraySupport.TryGetValue((row, property), out var supported))
            {
                supported = LilToonMergeShaderGenerator.SupportsArrayTexture(row, property);
                context.ArraySupport.Add((row, property), supported);
            }

            return supported
                ? null
                : "lilToon reads '" + property + "' in a way a texture" +
                  " array cannot follow, and it differs between the slots.";
        }

        /// <summary>
        /// The routes and bytes of every array: one layer per ID, so the
        /// array holds the ID count of layers.
        /// </summary>
        private static void AddArrayFacts(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            MergeStageTwoRules.Stage2Verdict verdict)
        {
            foreach (var property in verdict.ArrayTextures)
            {
                verdict.Routes.Add((property, MergeTextureRoute.ArrayLayer));
                foreach (var index in members)
                {
                    var binding = BindingOf(uses[index], property);
                    verdict.TextureBytes += AtlasBudget.TextureBytes(
                        binding.Width, binding.Height, binding.Format, binding.MipCount);
                }
            }
        }

        /// <summary>
        /// The texture properties an atlas plan of the members would put
        /// on pages: the member texture, plus each alias and companion
        /// that the atlas evidence of every member places. The atlas
        /// capture admits a use while it leaves some route textures off
        /// the page, for example a companion its switch turns off or one
        /// read through another UV. Such a texture is not placed, so a
        /// difference in it must take another route or refuse.
        /// </summary>
        private static HashSet<string> PlacedProperties(
            MergeGroupPlanner.Context context, List<int> members)
        {
            HashSet<string> placed = null;
            foreach (var index in members)
            {
                var atlasUse = context.AtlasUses[index];
                var own = new HashSet<string>(
                    atlasUse.PageAliasProperties, StringComparer.Ordinal);
                foreach (var companion in atlasUse.Companions)
                {
                    own.Add(companion.Property);
                }

                if (placed == null)
                {
                    placed = own;
                }
                else
                {
                    placed.IntersectWith(own);
                }
            }

            placed = placed ?? new HashSet<string>(StringComparer.Ordinal);
            placed.Add(AtlasRouteTable.LilToonReviewedMainColor.MemberProperty);
            return placed;
        }

        /// <summary>
        /// Places the route textures of the members on one atlas page
        /// with the atlas placement planner, and routes each property of
        /// <paramref name="placed"/> to it. Null when one page holds
        /// them, or the sentence that names why not.
        /// </summary>
        private static string PlanAtlas(
            MergeGroupPlanner.Context context,
            List<int> members,
            HashSet<string> placed,
            MergeStageTwoRules.Stage2Verdict verdict)
        {
            var uses = context.Uses;
            var ordered = new List<int>(members);
            ordered.Sort((left, right) =>
                uses[left].CaptureOrder.CompareTo(uses[right].CaptureOrder));
            var atlasUses = new List<CapturedAtlasUse>(ordered.Count);
            foreach (var index in ordered)
            {
                var source = context.AtlasUses[index];
                atlasUses.Add(new CapturedAtlasUse(
                    source.RendererIndex,
                    source.SlotIndex,
                    source.SubmeshIndex,
                    source.ShaderRowName,
                    source.SourceTextureInstanceId,
                    source.SourceFormat,
                    source.SourceWidth,
                    source.SourceHeight,
                    source.SourceMipCount,
                    source.Sampler,
                    source.UvRect,
                    MergeAtlasMaterialKey,
                    source.AnimatedPropertyNames,
                    source.CaptureOrder,
                    source.Companions,
                    source.PageAliasProperties));
            }

            var plans = AtlasPlacementPlanner.Plan(
                atlasUses,
                context.Settings.MaximumAtlasPageSize,
                context.Settings.ProtectedMipLevelCount);
            if (plans.Count != 1)
            {
                return "The main textures of the slots differ in format," +
                       " sampler state or atlas companions, so they cannot" +
                       " share one atlas page.";
            }

            var plan = plans[0];
            if (plan.RefusedUses.Count > 0)
            {
                var refusedUse = plan.RefusedUses[0];
                var slot = MergeGroupPlanner.Text(atlasUses[refusedUse.UseIndex].SlotIndex);
                return refusedUse.Refusal == AtlasPlacementRefusal.PlacementTooLarge
                    ? "The texture region of slot " + slot + " needs " +
                      MergeGroupPlanner.Text(refusedUse.RegionWidth) + " by " +
                      MergeGroupPlanner.Text(refusedUse.RegionHeight) + " texels, more than the" +
                      " maximum atlas page size of " +
                      MergeGroupPlanner.Text(context.Settings.MaximumAtlasPageSize) + "."
                    : "A texture of slot " + slot + " is BC7, uses Clamp" +
                      " wrap, and its UV region reaches the texture edge," +
                      " so it cannot move to an atlas page.";
            }

            if (plan.Pages.Count != 1)
            {
                return "The textures need " + MergeGroupPlanner.Text(plan.Pages.Count) +
                       " atlas pages at the maximum page size of " +
                       MergeGroupPlanner.Text(context.Settings.MaximumAtlasPageSize) +
                       ". A merged material holds one page.";
            }

            var placementOf = new int[members.Count];
            var placements = plan.Pages[0].Placements;
            for (var p = 0; p < placements.Count; p++)
            {
                foreach (var rank in placements[p].UseIndices)
                {
                    placementOf[members.IndexOf(ordered[rank])] = p;
                }
            }

            verdict.Atlas = plan;
            verdict.AtlasUses.AddRange(atlasUses);
            verdict.PlacementOfMember = placementOf;
            verdict.TextureBytes += AtlasBudget.GroupRetainedBytes(plan);
            foreach (var property in placed)
            {
                verdict.Routes.Add((property, MergeTextureRoute.AtlasPage));
            }

            return null;
        }

        private static CapturedTextureBinding BindingOf(
            CapturedMergeUse use, string property)
        {
            if (!use.Textures.TryGetValue(property, out var binding))
            {
                throw new InvalidOperationException(
                    "Two uses with one header capture different texture" +
                    " properties.");
            }

            return binding;
        }
    }
}
