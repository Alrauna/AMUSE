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
        /// That value depends on whether some curve of the property
        /// binds the use's renderer. On a bound renderer it is not the
        /// material's own value: it is the value of the material in
        /// slot 0 of that renderer, or zero when that material lacks
        /// the property (<see cref="PinnedSemantics.DefaultComesFromSlotZero"/>,
        /// <see cref="PinnedSemantics.SlotZeroWithoutThePropertyGivesZero"/>).
        /// So the slots of one bound renderer always show one default.
        /// On a renderer that no curve of the property binds, it is the
        /// use's own material value
        /// (<see cref="PinnedSemantics.RendererWithoutACurveShowsOwnValues"/>),
        /// so the slots of such a renderer can show different values.
        /// </para>
        /// <para>
        /// Both forms keep their captured default only while the
        /// writer keeps the slot 0 value of every bound renderer. A
        /// shared uniform must hold the shown default wherever the
        /// generated material takes slot 0. Per-ID uniforms take their
        /// captured defaults from slot 0 too, so that form is exact
        /// only where the generated material sits in slot 0. The
        /// caller checks that and refuses otherwise.
        /// </para>
        /// </summary>
        /// <param name="animationAlwaysApplies">
        /// True when a curve writes the property in every admitted
        /// state on every renderer of the group's uses, so no default
        /// ever shows. A group with a renderer that no curve binds is
        /// never in this case, because that renderer always shows its
        /// own values.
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
