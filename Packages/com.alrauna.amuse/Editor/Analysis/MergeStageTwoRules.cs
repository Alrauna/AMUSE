using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The stage 2 rules of <see cref="MergeGroupPlanner"/>: whether
    /// uses of one renderer with one header can become a generated group.
    /// </summary>
    internal static class MergeStageTwoRules
    {
        /// <summary>
        /// The VRChat fallback tag value that hides the mesh. A hidden
        /// fallback reads no property, so no value is fallback-visible.
        /// </summary>
        private const string HiddenFallback = "Hidden";

        internal static readonly HashSet<string> FallbackNames =
            new HashSet<string>(VRChatFallbackProperties.Names, StringComparer.Ordinal);

        /// <summary>The outcome of the stage 2 rules on a set of uses.</summary>
        internal sealed class Stage2Verdict
        {
            /// <summary>The first failing rule, or None.</summary>
            internal MergeUseRefusal Refusal { get; set; } = MergeUseRefusal.None;

            internal string Detail { get; set; } = string.Empty;

            /// <summary>The table entries, sorted ordinal.</summary>
            internal List<MergeTableEntry> Entries { get; } = new List<MergeTableEntry>();

            /// <summary>The textures that become arrays, sorted ordinal.</summary>
            internal List<string> ArrayTextures { get; } = new List<string>();

            /// <summary>
            /// The textures whose tiling and offset differ and that stay
            /// off the atlas, sorted ordinal.
            /// </summary>
            internal List<string> TilingDiffers { get; } = new List<string>();

            /// <summary>The atlas plan of one main page, or null.</summary>
            internal AtlasGroupPlan Atlas { get; set; }

            /// <summary>The atlas uses in capture order, as the atlas plan reads them.</summary>
            internal List<CapturedAtlasUse> AtlasUses { get; } = new List<CapturedAtlasUse>();

            /// <summary>
            /// The placement on the main page of each member, by member
            /// position, or null without an atlas plan.
            /// </summary>
            internal int[] PlacementOfMember { get; set; }

            internal List<(string Property, MergeTextureRoute Route)> Routes { get; } =
                new List<(string Property, MergeTextureRoute Route)>();

            /// <summary>The bytes of the pages and arrays.</summary>
            internal long TextureBytes { get; set; }

            /// <summary>
            /// Whether one material cannot render every use: a table
            /// entry, an array or an atlas page.
            /// </summary>
            internal bool NeedsGeneration =>
                Entries.Count > 0 || ArrayTextures.Count > 0 || Atlas != null;

            internal static Stage2Verdict Refused(MergeUseRefusal refusal, string detail)
            {
                return new Stage2Verdict { Refusal = refusal, Detail = detail };
            }
        }

        /// <summary>
        /// The stage 2 rules on uses of one renderer with one header, in
        /// order: the ID channel (swaps, unadmitted materials, UV0),
        /// the texture routes, the values outside the table, then each
        /// differing property: fallback visibility, animation, property
        /// blocks and the table route. Spec sections 6.4 to 6.6 and 6.8.
        /// </summary>
        internal static Stage2Verdict Stage2(MergeGroupPlanner.Context context, List<int> members)
        {
            var uses = context.Uses;
            var first = uses[members[0]];
            if (first.SwappedSlots.Count > 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + MergeGroupPlanner.Text(first.SwappedSlots[0]) + " has an animated" +
                    " material swap. Its swap targets are not captured, so" +
                    " they could read UV0.zw.");
            }

            if (first.UnadmittedSlots.Count > 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + MergeGroupPlanner.Text(first.UnadmittedSlots[0]) + " has a" +
                    " material that the merge model does not admit. It could" +
                    " read UV0.zw.");
            }

            if (first.Uv0Dimension == 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    "The mesh has no UV0.");
            }

            if (first.Uv0Dimension != 2)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    "UV0 of the mesh has " + MergeGroupPlanner.Text(first.Uv0Dimension) +
                    " components. Only a mesh with two can hold the ID.");
            }

            var verdict = new Stage2Verdict();
            if (!MergeTextureRouting.RouteTextures(context, members, verdict))
            {
                return verdict;
            }

            // The merged material copies everything outside the table
            // and the textures from its ID 0 use, so it must be equal
            // for every use.
            foreach (var index in members)
            {
                var other = uses[index];
                if (!string.Equals(
                        other.NonFallbackRemainderKey,
                        first.NonFallbackRemainderKey,
                        StringComparison.Ordinal))
                {
                    return Stage2Verdict.Refused(
                        MergeUseRefusal.NoMergeModel,
                        "The slots differ in '" +
                        FirstKeyDifference(
                            first.NonFallbackRemainderKey,
                            other.NonFallbackRemainderKey) +
                        "', which the merge table cannot hold per slot.");
                }

                if (!string.Equals(
                        other.RemainderKey,
                        first.RemainderKey,
                        StringComparison.Ordinal))
                {
                    return Stage2Verdict.Refused(
                        MergeUseRefusal.FallbackValueDiffers,
                        "The slots differ in the saved value '" +
                        FirstKeyDifference(first.RemainderKey, other.RemainderKey) +
                        "', which the VRChat fallback shader reads and the" +
                        " merge table cannot hold per slot.");
                }
            }

            var differing = new List<string>();
            foreach (var pair in first.TableValues)
            {
                foreach (var index in members)
                {
                    if (MergeGroupPlanner.EntryValueOf(uses[index], pair.Key) != pair.Value)
                    {
                        differing.Add(pair.Key);
                        break;
                    }
                }
            }

            foreach (var texture in verdict.TilingDiffers)
            {
                differing.Add(texture + MergeGroupPlanner.TilingSuffix);
            }

            differing.Sort(StringComparer.Ordinal);
            if (differing.Count == 0 && verdict.Routes.Count == 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.NoMergeModel,
                    "The slots differ in a value that the merge model does" +
                    " not capture.");
            }

            if (!IsHiddenFallback(first))
            {
                foreach (var property in differing)
                {
                    if (IsFallbackVisible(property))
                    {
                        return Stage2Verdict.Refused(
                            MergeUseRefusal.FallbackValueDiffers,
                            "The VRChat fallback shader reads '" + property +
                            "', and it differs between the slots.");
                    }
                }
            }

            foreach (var property in differing)
            {
                if (MergeGroupPlanner.Contains(first.AnimatedPropertyNames, property))
                {
                    return Stage2Verdict.Refused(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + property + "', and it" +
                        " differs between the slots.");
                }
            }

            foreach (var property in differing)
            {
                foreach (var index in members)
                {
                    if (MergeGroupPlanner.Contains(uses[index].PropertyBlockNames, property))
                    {
                        return Stage2Verdict.Refused(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty,
                            "A property block sets '" + property + "', and" +
                            " it differs between the slots.");
                    }
                }
            }

            // A block that sets a routed texture would bind its own 2D
            // texture where the merged material holds a page or an
            // array, so every ID would render the block's texture in a
            // way the shader no longer reads it.
            foreach (var (property, _) in verdict.Routes)
            {
                foreach (var index in members)
                {
                    if (MergeGroupPlanner.Contains(uses[index].PropertyBlockNames, property))
                    {
                        return Stage2Verdict.Refused(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty,
                            "A property block sets the texture '" + property +
                            "', which the merge moves to " +
                            (verdict.ArrayTextures.Contains(property)
                                ? "a texture array."
                                : "an atlas page."));
                    }
                }
            }

            if (differing.Count == 0)
            {
                return verdict;
            }

            var facts = FactsOf(context, first.ShaderRowName, out var unattested);
            if (facts == null)
            {
                return unattested;
            }

            foreach (var property in differing)
            {
                var entry = new MergeTableEntry(
                    property, MergeGroupPlanner.EntryValueOf(first, property).Kind);
                if (facts.HasTableRoute(entry))
                {
                    verdict.Entries.Add(entry);
                    continue;
                }

                if (facts.IsNamed(property))
                {
                    return Stage2Verdict.Refused(
                        MergeUseRefusal.NoMergeModel,
                        "lilToon reads '" + property + "', and the merge" +
                        " shader cannot read it per slot.");
                }

                // No attested text names the property outside the
                // Properties block, so it has no render effect.
            }

            return verdict;
        }

        /// <summary>
        /// The attested uniform facts of the row, read once per plan, or
        /// null with the refusal of a changed install in
        /// <paramref name="refused"/>. A changed install is environment
        /// input, so it refuses instead of throwing.
        /// </summary>
        internal static LilToonMergeShaderGenerator.UniformFacts FactsOf(
            MergeGroupPlanner.Context context, string row, out Stage2Verdict refused)
        {
            if (!context.UniformFacts.TryGetValue(row, out var known))
            {
                LilToonMergeShaderGenerator.TryUniformFactsOf(
                    row, out var read, out var unattested);
                known = (read, unattested);
                context.UniformFacts.Add(row, known);
            }

            refused = known.Facts != null
                ? null
                : Stage2Verdict.Refused(
                    MergeUseRefusal.NoMergeModel,
                    "The installed lilToon sources do not match the" +
                    " attested 2.4.1 bytes at " + known.Unattested + ".");
            return known.Facts;
        }

        internal static bool IsHiddenFallback(CapturedMergeUse use)
        {
            return string.Equals(
                MergeHeaderDifference.HeaderValue(use.HeaderKey, "fallback"), HiddenFallback,
                StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the VRChat fallback reads the property: a fallback
        /// name, or the tiling and offset of a fallback texture.
        /// </summary>
        private static bool IsFallbackVisible(string property)
        {
            return FallbackNames.Contains(property) ||
                   (property.EndsWith(MergeGroupPlanner.TilingSuffix, StringComparison.Ordinal) &&
                    FallbackNames.Contains(
                        property.Substring(0, property.Length - MergeGroupPlanner.TilingSuffix.Length)));
        }

        /// <summary>
        /// The name part of the first ';'-separated token of one key that
        /// the other key lacks, for a detail sentence.
        /// </summary>
        private static string FirstKeyDifference(string key, string otherKey)
        {
            var token = MergeHeaderDifference.FirstTokenDifference(key, otherKey, ';');
            var equals = token.IndexOf('=');
            return equals < 0 ? token : token.Substring(0, equals);
        }

        internal static string TableLimitDetail(int largestIdCount, int entryCount)
        {
            return "A merge group holds at most " + MergeGroupPlanner.Text(largestIdCount) +
                   " slots when " + MergeGroupPlanner.Text(entryCount) +
                   (entryCount == 1 ? " property differs." : " properties differ.") +
                   " This slot is left over.";
        }
    }
}
