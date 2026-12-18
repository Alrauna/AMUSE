using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// The form of an animated property in a merge group. The base
    /// value of an ID is the value its use shows whenever no curve
    /// writes the property, as the pinned semantics define it. Unity
    /// facts come from <see cref="PinnedSemantics.Measured"/>, and a
    /// test that needs another Unity states it through the
    /// constructor. Spec section 6.7.
    /// </summary>
    public sealed class MergeAnimatedPropertyRuleTests
    {
        private const string Property = "_Color";

        private static readonly MergeValue Red =
            MergeValue.Vector(new Vector4(0.8f, 0.25f, 0.2f, 1f));

        private static readonly MergeValue Green =
            MergeValue.Vector(new Vector4(0.2f, 0.75f, 0.3f, 1f));

        private static MergeAnimatedForm? Decide(
            bool animationAlwaysApplies,
            PinnedSemantics semantics,
            params MergeValue[] baseValuesById)
        {
            return MergeAnimatedPropertyRule.Decide(
                Property, baseValuesById, animationAlwaysApplies, semantics);
        }

        /// <summary>
        /// A Unity that differs from the measured one in the named
        /// facts only.
        /// </summary>
        private static PinnedSemantics Unity(
            bool animatedValueReachesEverySlot = true,
            bool writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite = true,
            bool writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite = true)
        {
            var measured = PinnedSemantics.Measured;
            return new PinnedSemantics(
                animatedValueReachesEverySlot,
                measured.DefaultComesFromSlotZero,
                measured.SlotZeroWithoutThePropertyGivesZero,
                writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite,
                writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite,
                measured.WriteDefaultsOnRestoresTheDefault,
                measured.WriteDefaultsOffKeepsTheLastWrittenValue,
                measured.SlotWithoutThePropertyIsUntouched,
                measured.RendererWithoutACurveShowsOwnValues);
        }

        /// <summary>
        /// The common case: the slots of one renderer had different own
        /// values, and Unity showed the slot 0 value on all of them, so
        /// every use shows the same default. Catches a rule that
        /// renames per ID whenever the property is animated.
        /// </summary>
        [Test]
        public void UsesThatShowOneDefaultKeepOneSharedUniform()
        {
            Assert.That(
                Decide(false, PinnedSemantics.Measured, Red, Red, Red),
                Is.EqualTo(MergeAnimatedForm.SharedUniform));
        }

        // --- Falsifier 1: a rule that keeps one shared uniform when slots had different defaults that Unity shows separately. ---
        [Test]
        public void UsesThatShowDifferentDefaultsGetOneUniformPerId()
        {
            Assert.That(
                Decide(false, PinnedSemantics.Measured, Red, Green),
                Is.EqualTo(MergeAnimatedForm.PerIdRenamed));
        }

        // --- Falsifier 2: a rule that renames per ID when the animation always applies, which would add uniforms for nothing. ---
        [Test]
        public void AnAnimationThatAlwaysAppliesKeepsOneSharedUniformEvenWithDifferentDefaults()
        {
            Assert.That(
                Decide(true, PinnedSemantics.Measured, Red, Green),
                Is.EqualTo(MergeAnimatedForm.SharedUniform));
        }

        // --- Falsifier 3: a rule that compares only the color channels and misses a default that differs in alpha. ---
        [Test]
        public void DefaultsThatDifferOnlyInAlphaGetOneUniformPerId()
        {
            var translucent =
                MergeValue.Vector(new Vector4(0.8f, 0.25f, 0.2f, 0.5f));

            Assert.That(
                Decide(false, PinnedSemantics.Measured, Red, translucent),
                Is.EqualTo(MergeAnimatedForm.PerIdRenamed));
        }

        // --- Falsifier 4: a rule that trusts one default per use in a Unity that shows each slot's own value before the first write. ---
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        public void AUnityThatShowsOwnValuesBeforeTheFirstWriteRefusesTheProperty(
            bool writeDefaultsOnShowsTheDefault,
            bool writeDefaultsOffShowsTheDefault,
            bool equalDefaults)
        {
            var unity = Unity(
                writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite:
                    writeDefaultsOnShowsTheDefault,
                writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite:
                    writeDefaultsOffShowsTheDefault);

            Assert.That(
                Decide(false, unity, Red, equalDefaults ? Red : Green),
                Is.Null,
                "the own values of the slots show for a while, and no" +
                " base value describes them");
            Assert.That(Decide(true, unity, Red, Green),
                Is.EqualTo(MergeAnimatedForm.SharedUniform),
                "an animation that always applies writes before any" +
                " render, so the own values never show");
        }

        // --- Falsifier 5: a rule that trusts the animation to reach every ID in a Unity whose curve skips some slots. ---
        [TestCase(true)]
        [TestCase(false)]
        public void AUnityWhoseCurveSkipsSlotsRefusesTheProperty(
            bool animationAlwaysApplies)
        {
            var unity = Unity(animatedValueReachesEverySlot: false);

            Assert.That(Decide(animationAlwaysApplies, unity, Red, Red),
                Is.Null);
            Assert.That(Decide(animationAlwaysApplies, unity, Red, Green),
                Is.Null);
        }

        /// <summary>
        /// A caller that passes no property, no IDs or no semantics has
        /// a bug. Catches a rule that answers a form for missing input.
        /// </summary>
        [Test]
        public void MissingInputIsAProgrammingError()
        {
            var values = new List<MergeValue> { Red, Green };

            Assert.That(
                () => MergeAnimatedPropertyRule.Decide(
                    null, values, false, PinnedSemantics.Measured),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => MergeAnimatedPropertyRule.Decide(
                    string.Empty, values, false, PinnedSemantics.Measured),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => MergeAnimatedPropertyRule.Decide(
                    Property, null, false, PinnedSemantics.Measured),
                Throws.InstanceOf<ArgumentNullException>());
            Assert.That(
                () => MergeAnimatedPropertyRule.Decide(
                    Property, new List<MergeValue>(), false,
                    PinnedSemantics.Measured),
                Throws.InstanceOf<ArgumentException>());
            Assert.That(
                () => MergeAnimatedPropertyRule.Decide(
                    Property, values, false, null),
                Throws.InstanceOf<ArgumentNullException>());
        }
    }
}
