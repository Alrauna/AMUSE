using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Picks the form of an animated property in a merge group so that
    /// every use sees, in every admitted state, the value it saw
    /// before. It decides the form only. Which states are admitted is
    /// the 0.2.0 state admission's answer, and the caller combines the
    /// two. Spec section 6.7 and the entry of 2026-12-16 in the
    /// "Merging" section of <c>docs/decisions.md</c>.
    /// </summary>
    internal static class MergeAnimatedPropertyRule
    {
        /// <summary>
        /// Returns the form of <paramref name="property"/>, which some
        /// curve of the group's renderers writes, or null when no form
        /// is exact. Null maps to
        /// <c>MergeUseRefusal.AnimatedPropertyNotAdmitted</c>.
        /// <para>
        /// <paramref name="baseValuesById"/> holds, for each ID, the
        /// value its use shows whenever no curve writes the property.
        /// The only caller,
        /// <c>MergeStageTwoRules</c>, passes each use's own material
        /// value (the second 2026-12-16 entry of the "Merging" section
        /// of <c>docs/decisions.md</c>). Two views must stay as
        /// they were. While the animator runs, every slot of a renderer
        /// that a curve of the property binds shows the default of slot
        /// 0 (<see cref="PinnedSemantics.DefaultComesFromSlotZero"/>,
        /// <see cref="PinnedSemantics.SlotZeroWithoutThePropertyGivesZero"/>).
        /// While it does not run, every slot shows its own value
        /// (<see cref="PinnedSemantics.RendererWithoutACurveShowsOwnValues"/>).
        /// So the caller refuses a use on a bound renderer whose own
        /// value differs from that slot 0 default, and the own value is
        /// then the value in both views.
        /// </para>
        /// <para>
        /// Per-ID uniforms take their captured defaults from slot 0,
        /// so that form is exact only where the generated material sits
        /// in slot 0 of every bound renderer. The caller checks that and
        /// refuses otherwise.
        /// </para>
        /// </summary>
        /// <param name="animationAlwaysApplies">
        /// True when a curve writes the property in every admitted
        /// state on every renderer of the group's uses, so no default
        /// ever shows. The caller passes false, because the view
        /// without the animator is an admitted state.
        /// </param>
        internal static MergeAnimatedForm? Decide(
            string property,
            IReadOnlyList<MergeValue> baseValuesById,
            bool animationAlwaysApplies,
            PinnedSemantics semantics)
        {
            if (string.IsNullOrEmpty(property))
            {
                throw new ArgumentException(
                    "An animated property needs a name.", nameof(property));
            }

            if (baseValuesById == null)
            {
                throw new ArgumentNullException(nameof(baseValuesById));
            }

            if (baseValuesById.Count == 0)
            {
                throw new ArgumentException(
                    "A merge group has at least one ID.",
                    nameof(baseValuesById));
            }

            if (semantics == null)
            {
                throw new ArgumentNullException(nameof(semantics));
            }

            // A curve that skips some slots leaves them on values no
            // merged form can tell apart from the animated ones.
            if (!semantics.AnimatedValueReachesEverySlot)
            {
                return null;
            }

            // Every use sees the animated value at all times, and every
            // ID of a shared uniform receives it.
            if (animationAlwaysApplies)
            {
                return MergeAnimatedForm.SharedUniform;
            }

            // If the own material values showed before the first write,
            // a use would show two values that no curve wrote, and one
            // base value per ID could not describe it.
            if (!semantics.WriteDefaultsOnShowsTheDefaultBeforeTheFirstWrite ||
                !semantics.WriteDefaultsOffShowsTheDefaultBeforeTheFirstWrite)
            {
                return null;
            }

            for (var id = 1; id < baseValuesById.Count; id++)
            {
                if (!baseValuesById[id].Equals(baseValuesById[0]))
                {
                    return MergeAnimatedForm.PerIdRenamed;
                }
            }

            return MergeAnimatedForm.SharedUniform;
        }
    }
}
