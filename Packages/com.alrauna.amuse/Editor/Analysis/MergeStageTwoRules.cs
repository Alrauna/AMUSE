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
            /// The animated table properties that become one uniform per
            /// ID, sorted ordinal. They never become table entries.
            /// </summary>
            internal List<string> PerIdAnimated { get; } = new List<string>();

            /// <summary>
            /// The animated table properties that stay one plain
            /// uniform, sorted ordinal.
            /// </summary>
            internal List<string> SharedAnimated { get; } = new List<string>();

            /// <summary>
            /// Whether one material cannot render every use: a table
            /// entry, an array, an atlas page or a per-ID uniform.
            /// </summary>
            internal bool NeedsGeneration =>
                Entries.Count > 0 || ArrayTextures.Count > 0 || Atlas != null ||
                PerIdAnimated.Count > 0;

            internal static Stage2Verdict Refused(MergeUseRefusal refusal, string detail)
            {
                return new Stage2Verdict { Refusal = refusal, Detail = detail };
            }
        }

        /// <summary>
        /// The stage 2 rules on uses with one header, on one renderer or
        /// on the renderers of a shared group, in order: the ID channel
        /// of every member renderer (unadmitted materials, swap targets
        /// included, and UV0), the texture routes, the values outside
        /// the table, then each differing property: fallback
        /// visibility, animation, property blocks and the table route.
        /// Uses that differ in no captured value refuse, because their
        /// live keys differ in something the model does not capture,
        /// unless <paramref name="liveEqual"/> states that they are
        /// live-equal, as one tuple of a generated swap group may be.
        /// Spec sections 6.4 to 6.6, 6.8 and 6.9.
        /// </summary>
        internal static Stage2Verdict Stage2(
            MergeGroupPlanner.Context context, List<int> members, bool liveEqual = false)
        {
            var uses = context.Uses;
            var first = uses[members[0]];
            var spansRenderers = false;
            foreach (var index in members)
            {
                spansRenderers |= uses[index].RendererIndex != first.RendererIndex;
            }

            var checkedRenderers = new HashSet<int>();
            foreach (var index in members)
            {
                var use = uses[index];
                if (!checkedRenderers.Add(use.RendererIndex))
                {
                    continue;
                }

                var refusal = IdChannelOfRenderer(use, spansRenderers);
                if (refusal != null)
                {
                    return refusal;
                }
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
            if (differing.Count == 0 && verdict.Routes.Count == 0 && !liveEqual)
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

            var animated = AnimatedForms(context, members, verdict, out var animatedRefusal);
            if (animatedRefusal != null)
            {
                return animatedRefusal;
            }

            foreach (var property in differing)
            {
                // Unity applies an animated material property through the
                // renderer's property block, so the animator writes that
                // block, and the curve rewrite moves its curves onto the
                // per-ID uniforms.
                if (animated.Contains(property))
                {
                    continue;
                }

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
                // An animated property never becomes a table entry: it
                // is a per-ID uniform, or no attested text reads it.
                if (animated.Contains(property))
                {
                    continue;
                }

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
        /// Null when the renderer of <paramref name="use"/> may carry the
        /// material ID, otherwise the refusal: a material the merge model
        /// does not admit, in a slot or as a swap target, or a UV0 that
        /// is missing or already wider than two components. The capture
        /// names every swap target, so a swap to an admitted material
        /// reads no UV0.zw. The detail names the renderer when the group
        /// spans several.
        /// </summary>
        private static Stage2Verdict IdChannelOfRenderer(CapturedMergeUse use, bool spansRenderers)
        {
            var where = spansRenderers ? " of renderer '" + use.RendererPath + "'" : string.Empty;
            if (use.UnadmittedSlots.Count > 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + MergeGroupPlanner.Text(use.UnadmittedSlots[0]) + where +
                    " has or swaps to a material that the merge model does not admit." +
                    " It could read UV0.zw.");
            }

            var mesh = spansRenderers ? "The mesh of renderer '" + use.RendererPath + "'" : "The mesh";
            if (use.Uv0Dimension == 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    mesh + " has no UV0.");
            }

            if (use.Uv0Dimension != 2)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    "UV0 of " + (spansRenderers ? "the mesh of renderer '" + use.RendererPath + "'" : "the mesh") +
                    " has " + MergeGroupPlanner.Text(use.Uv0Dimension) +
                    " components. Only a mesh with two can hold the ID.");
            }

            return null;
        }

        /// <summary>
        /// The forms of the animated table properties of the members
        /// (spec section 6.7, <c>docs/decisions.md</c>, Merging). Two
        /// views must both stay as they were. While the animator runs,
        /// every slot of a renderer that a curve of the property binds
        /// shows the default of slot 0 or the animated value. While it
        /// does not run, for a viewer who blocks the avatar's
        /// animations or with the animator off, every slot shows its
        /// own value. So a use on a bound renderer refuses unless its
        /// own value equals that default. The own values then decide
        /// the form with <see cref="MergeAnimatedPropertyRule.Decide"/>.
        /// The animation never applies in every admitted state, because
        /// the view without the animator is admitted. Per-ID uniforms
        /// take their defaults from slot 0, so they also need the
        /// merged material in slot 0 of every renderer of the members,
        /// and every such renderer bound with identical curves, with no
        /// slot outside the group that reads the property.
        /// Returns every animated table property. Those that are
        /// neither shared nor per-ID have no render effect.
        /// </summary>
        private static HashSet<string> AnimatedForms(
            MergeGroupPlanner.Context context,
            List<int> members,
            Stage2Verdict verdict,
            out Stage2Verdict refused)
        {
            refused = null;
            var uses = context.Uses;
            var first = uses[members[0]];
            var animated = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var index in members)
            {
                foreach (var name in uses[index].AnimatedPropertyNames)
                {
                    if (HasEntryValue(first, name))
                    {
                        animated.Add(name);
                    }
                }
            }

            foreach (var property in animated)
            {
                var ownValues = new List<MergeValue>(members.Count);
                foreach (var index in members)
                {
                    var use = uses[index];
                    var own = MergeGroupPlanner.EntryValueOf(use, property);
                    if (MergeGroupPlanner.Contains(use.AnimatedPropertyNames, property))
                    {
                        var detail = SlotZeroRefusal(use, property, own);
                        if (detail != null)
                        {
                            refused = Stage2Verdict.Refused(
                                MergeUseRefusal.AnimatedPropertyNotAdmitted, detail);
                            return null;
                        }
                    }

                    ownValues.Add(own);
                }

                var form = MergeAnimatedPropertyRule.Decide(
                    property, ownValues, false, PinnedSemantics.Measured);
                if (form == null)
                {
                    refused = Stage2Verdict.Refused(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + property + "'. No merged" +
                        " form keeps its value in every state.");
                    return null;
                }

                if (form == MergeAnimatedForm.SharedUniform)
                {
                    verdict.SharedAnimated.Add(property);
                    continue;
                }

                var outsideSlotZero = RendererWithoutSlotZero(uses, members);
                if (outsideSlotZero != null)
                {
                    refused = Stage2Verdict.Refused(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + property + "', and it" +
                        " differs between the slots. The merged material" +
                        " would not sit in slot 0 of renderer '" +
                        outsideSlotZero + "', where the animation reads" +
                        " its default.");
                    return null;
                }

                var unshared = PerIdAnimationRefusal(uses, members, property);
                if (unshared != null)
                {
                    refused = Stage2Verdict.Refused(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted, unshared);
                    return null;
                }

                var facts = FactsOf(context, first.ShaderRowName, out var unattested);
                if (facts == null)
                {
                    refused = unattested;
                    return null;
                }

                var entry = new MergeTableEntry(property, ownValues[0].Kind);
                if (facts.HasPerIdRoute(entry))
                {
                    verdict.PerIdAnimated.Add(property);
                    continue;
                }

                if (facts.IsNamed(property))
                {
                    refused = Stage2Verdict.Refused(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + property + "', and it" +
                        " differs between the slots. The merge shader" +
                        " cannot hold it per slot.");
                    return null;
                }

                // No attested text names the property outside the
                // Properties block, so it has no render effect.
            }

            return new HashSet<string>(animated, StringComparer.Ordinal);
        }

        /// <summary>
        /// Null when the use's own value equals the default that slot 0
        /// of its renderer gives, otherwise the detail of the refusal.
        /// </summary>
        private static string SlotZeroRefusal(
            CapturedMergeUse use, string property, MergeValue own)
        {
            var slot = "Slot " + MergeGroupPlanner.Text(use.SlotIndex);
            if (use.SlotZeroValues.TryGetValue(property, out var shown))
            {
                return shown == own
                    ? null
                    : "An animation drives '" + property + "'. " + slot +
                      " holds " + ValueText(own) + ", but its renderer" +
                      " shows " + ValueText(shown) + " from slot 0 whenever" +
                      " no curve writes it. A merged slot cannot show both.";
            }

            if (MergeGroupPlanner.Contains(use.SlotZeroLacks, property))
            {
                var zero = new MergeValue(own.Kind, 0f, 0f, 0f, 0f);
                return zero == own
                    ? null
                    : "An animation drives '" + property + "'. " + slot +
                      " holds " + ValueText(own) + ", but its renderer" +
                      " shows " + ValueText(zero) + " whenever no curve" +
                      " writes it, because slot 0 lacks the property. A" +
                      " merged slot cannot show both.";
            }

            return "An animation drives '" + property + "'. AMUSE cannot" +
                   " read the value that slot 0 of renderer '" +
                   use.RendererPath + "' gives it.";
        }

        /// <summary>
        /// Null when per-ID uniforms of the property are exact on every
        /// renderer of the members, otherwise the detail of the refusal.
        /// The write copies the curves of the property onto every
        /// renderer path of the group, and the plain uniform of the
        /// merged material is a copy of ID 0. So every member renderer
        /// must be bound, all of them must animate the property with
        /// identical curves, and no slot of theirs outside the group may
        /// read the property. Spec section 6.7.
        /// </summary>
        private static string PerIdAnimationRefusal(
            IReadOnlyList<CapturedMergeUse> uses, List<int> members, string property)
        {
            var prefix = "An animation drives '" + property + "', and it differs" +
                         " between the slots. ";
            foreach (var index in members)
            {
                var use = uses[index];
                if (!MergeGroupPlanner.Contains(use.AnimatedPropertyNames, property))
                {
                    return prefix + "Renderer '" + use.RendererPath + "' has no curve" +
                           " of it, so its slots show their own values. One uniform per" +
                           " slot would make them follow another renderer's animation.";
                }
            }

            var first = uses[members[0]];
            first.AnimatedCurveSignatures.TryGetValue(property, out var curves);
            foreach (var index in members)
            {
                var use = uses[index];
                if (curves == null ||
                    !use.AnimatedCurveSignatures.TryGetValue(property, out var other) ||
                    !string.Equals(other, curves, StringComparison.Ordinal))
                {
                    return prefix + "Renderers '" + first.RendererPath + "' and '" +
                           use.RendererPath + "' animate it differently, so one copy" +
                           " of the curves cannot serve both.";
                }
            }

            foreach (var index in members)
            {
                var use = uses[index];
                if (!use.SlotsReadingAnimated.TryGetValue(property, out var reading))
                {
                    return prefix + "AMUSE did not read which slots of renderer '" +
                           use.RendererPath + "' read it.";
                }

                foreach (var slot in reading)
                {
                    var member = false;
                    foreach (var other in members)
                    {
                        member |= uses[other].RendererIndex == use.RendererIndex &&
                                  uses[other].SlotIndex == slot;
                    }

                    if (!member)
                    {
                        return prefix + "Slot " + MergeGroupPlanner.Text(slot) +
                               " of renderer '" + use.RendererPath + "' reads it" +
                               " outside the group, and the animator would take its" +
                               " default from the merged material.";
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// The path of the first renderer of the members whose slot 0 is
        /// not a member, or null. A group takes the place of its lowest
        /// slot, so the merged material sits in slot 0 exactly when slot
        /// 0 is a member.
        /// </summary>
        private static string RendererWithoutSlotZero(
            IReadOnlyList<CapturedMergeUse> uses, List<int> members)
        {
            var holdsSlotZero = new Dictionary<int, bool>();
            var pathOf = new Dictionary<int, string>();
            foreach (var index in members)
            {
                var use = uses[index];
                holdsSlotZero.TryGetValue(use.RendererIndex, out var holds);
                holdsSlotZero[use.RendererIndex] = holds || use.SlotIndex == 0;
                pathOf[use.RendererIndex] = use.RendererPath;
            }

            foreach (var index in members)
            {
                var renderer = uses[index].RendererIndex;
                if (!holdsSlotZero[renderer])
                {
                    return pathOf[renderer];
                }
            }

            return null;
        }

        /// <summary>
        /// Whether the use holds a value for the property: a table
        /// property of the row, or the tiling and offset of a texture
        /// of the row.
        /// </summary>
        private static bool HasEntryValue(CapturedMergeUse use, string property)
        {
            if (use.TableValues.ContainsKey(property))
            {
                return true;
            }

            return property.EndsWith(MergeGroupPlanner.TilingSuffix, StringComparison.Ordinal) &&
                   use.Textures.ContainsKey(
                       property.Substring(0, property.Length - MergeGroupPlanner.TilingSuffix.Length));
        }

        /// <summary>A captured value as text, for example "(1, 0, 0, 1)" or "0.5".</summary>
        private static string ValueText(MergeValue value)
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            return value.Kind == MergeValueKind.Vector
                ? "(" + value.X.ToString("R", culture) + ", " +
                  value.Y.ToString("R", culture) + ", " +
                  value.Z.ToString("R", culture) + ", " +
                  value.W.ToString("R", culture) + ")"
                : value.X.ToString("R", culture);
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
