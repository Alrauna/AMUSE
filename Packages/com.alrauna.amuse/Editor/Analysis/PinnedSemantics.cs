namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// What Unity shows when an animator writes a material property
    /// of a renderer with several materials. Each fact is a
    /// measurement of <c>MergeAnimatedPropertySemanticsTests</c>, which
    /// renders real lilToon 2.4.1 materials under a real animator. The
    /// constructor exists so that tests can state a Unity that behaves
    /// otherwise. Production reads <see cref="Measured"/> only. Spec
    /// section 6.7 and the entry of 2026-12-16 in the "Merging" section
    /// of <c>docs/decisions.md</c>.
    /// </summary>
    internal sealed class PinnedSemantics
    {
        /// <summary>The facts measured on Unity 6000.0.67f1.</summary>
        internal static readonly PinnedSemantics Measured =
            new PinnedSemantics(
                animatedValueReachesEverySlot: true,
                defaultComesFromSlotZero: true,
                slotZeroWithoutThePropertyGivesZero: true,
                writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite: true,
                writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite: true,
                writeDefaultsOnRestoresTheDefault: true,
                writeDefaultsOffKeepsTheLastWrittenValue: true,
                slotWithoutThePropertyIsUntouched: true,
                rendererWithoutACurveShowsOwnValues: true);

        internal PinnedSemantics(
            bool animatedValueReachesEverySlot,
            bool defaultComesFromSlotZero,
            bool slotZeroWithoutThePropertyGivesZero,
            bool writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite,
            bool writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite,
            bool writeDefaultsOnRestoresTheDefault,
            bool writeDefaultsOffKeepsTheLastWrittenValue,
            bool slotWithoutThePropertyIsUntouched,
            bool rendererWithoutACurveShowsOwnValues)
        {
            AnimatedValueReachesEverySlot = animatedValueReachesEverySlot;
            DefaultComesFromSlotZero = defaultComesFromSlotZero;
            SlotZeroWithoutThePropertyGivesZero =
                slotZeroWithoutThePropertyGivesZero;
            WriteDefaultsOnShowsTheDefaultBeforeTheFirstWrite =
                writeDefaultsOnShowsTheDefaultBeforeTheFirstWrite;
            WriteDefaultsOffShowsTheDefaultBeforeTheFirstWrite =
                writeDefaultsOffShowsTheDefaultBeforeTheFirstWrite;
            WriteDefaultsOnRestoresTheDefault =
                writeDefaultsOnRestoresTheDefault;
            WriteDefaultsOffKeepsTheLastWrittenValue =
                writeDefaultsOffKeepsTheLastWrittenValue;
            SlotWithoutThePropertyIsUntouched =
                slotWithoutThePropertyIsUntouched;
            RendererWithoutACurveShowsOwnValues =
                rendererWithoutACurveShowsOwnValues;
        }

        /// <summary>
        /// A curve on <c>material.&lt;property&gt;</c> writes the same
        /// value to every slot whose material has the property.
        /// Measured by
        /// <c>WriteDefaultsOnShowsTheAnimatedValueOnEverySlotWhileTheStateIsActive</c>.
        /// </summary>
        internal bool AnimatedValueReachesEverySlot { get; }

        /// <summary>
        /// For a renderer that some curve of the property binds, the
        /// animator captures one default per renderer and property,
        /// the value of the material in slot 0, and shows it on every
        /// slot whenever no curve writes the property. The own values
        /// of the other slots never show once the animator binds.
        /// Measured by
        /// <c>WriteDefaultsOnShowsTheSlotZeroValueOnEverySlotBeforeTheStateFirstRuns</c>
        /// and
        /// <c>WriteDefaultsOnRestoresTheSlotZeroValueToEverySlotAfterTheStateExits</c>.
        /// </summary>
        internal bool DefaultComesFromSlotZero { get; }

        /// <summary>
        /// When the material in slot 0 lacks the property, the captured
        /// default is zero. The animator does not look for a later slot
        /// that has the property. Measured by
        /// <c>ASlotZeroWithoutThePropertyMakesZeroTheDefaultOfEverySlot</c>.
        /// </summary>
        internal bool SlotZeroWithoutThePropertyGivesZero { get; }

        /// <summary>
        /// Under write defaults on, the first evaluation writes the
        /// captured default to every slot before any curve of the
        /// property runs. Measured by
        /// <c>WriteDefaultsOnShowsTheSlotZeroValueOnEverySlotBeforeTheStateFirstRuns</c>.
        /// </summary>
        internal bool WriteDefaultsOnShowsTheDefaultBeforeTheFirstWrite { get; }

        /// <summary>
        /// Under write defaults off, the first evaluation also writes
        /// the captured default to every slot before any curve of the
        /// property runs. Measured by
        /// <c>WriteDefaultsOffShowsTheSlotZeroValueOnEverySlotBeforeAnyWrite</c>.
        /// </summary>
        internal bool WriteDefaultsOffShowsTheDefaultBeforeTheFirstWrite { get; }

        /// <summary>
        /// Under write defaults on, a state without a curve of the
        /// property writes the captured default again. Measured by
        /// <c>WriteDefaultsOnRestoresTheSlotZeroValueToEverySlotAfterTheStateExits</c>.
        /// </summary>
        internal bool WriteDefaultsOnRestoresTheDefault { get; }

        /// <summary>
        /// Under write defaults off, a state without a curve of the
        /// property keeps the last written value on every slot.
        /// Measured by
        /// <c>WriteDefaultsOffKeepsTheAnimatedValueOnEverySlotAfterTheStateExits</c>.
        /// </summary>
        internal bool WriteDefaultsOffKeepsTheLastWrittenValue { get; }

        /// <summary>
        /// A slot whose material lacks the property renders as it did
        /// without the animator in every state. Measured by
        /// <c>ASecondSlotWithoutThePropertyKeepsItsOwnRenderInEveryState</c>.
        /// </summary>
        internal bool SlotWithoutThePropertyIsUntouched { get; }

        /// <summary>
        /// A renderer that no curve of the property binds gets no write
        /// from the animator, even while another renderer under the
        /// same animator is animated. Each of its slots shows its own
        /// material value. The slot 0 default above holds only for a
        /// renderer that some curve of the property binds. Measured by
        /// <c>ARendererThatNoCurveBindsShowsTheOwnValueOfEverySlot</c>.
        /// </summary>
        internal bool RendererWithoutACurveShowsOwnValues { get; }
    }
}
