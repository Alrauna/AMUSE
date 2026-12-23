using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Core.Analysis
{
    // Read only the two facts the verdict ladder needs. Covariant lists let
    // both the build and preview use their existing snapshots without copying.
    internal interface IAlphaSlotSampling
    {
        bool HasAnisotropicSampling { get; }
    }

    internal interface IAlphaCutoffFacts
    {
        bool PredicatesDeclareCutoff { get; }
    }

    /// <summary>
    /// One material slot's outcome under the shared verdict ladder. The
    /// names mirror the slot refusals the barrier reports, so a verdict
    /// maps onto a refusal or a plan action without a translation table.
    /// </summary>
    internal enum SlotTransformOutcome
    {
        None,
        Split,
        Fold,
        CoverageBelowMinimum,
        AnisotropyDifferences,
        AlreadyOpaque,
        OpaqueConversionRefused,

        /// <summary>
        /// A slot the owner excluded by a separator sub-switch. A policy
        /// fact, not a proof fact. Ranked after AlreadyOpaque.
        /// </summary>
        SeparatorOffByPolicy,
    }

    /// <summary>
    /// The counts behind one slot's outcome. The dry run shows them beside
    /// the verdict.
    /// </summary>
    internal readonly struct SlotTransformVerdict
    {
        internal int SlotIndex { get; }
        internal SlotTransformOutcome Outcome { get; }
        internal int ProvenTriangles { get; }
        internal int TotalTriangles { get; }

        internal SlotTransformVerdict(
            int slotIndex,
            SlotTransformOutcome outcome,
            int provenTriangles,
            int totalTriangles)
        {
            SlotIndex = slotIndex;
            Outcome = outcome;
            ProvenTriangles = provenTriangles;
            TotalTriangles = totalTriangles;
        }
    }

    /// <summary>
    /// The per-slot verdict ladder shared by the PlatformFinish barrier and
    /// the edit-time dry run. Both read one function, so the dropdown a
    /// user sees can never drift from the plan the build prepares.
    /// </summary>
    internal static class SlotTransformDecision
    {
        // One decision per material slot, in ascending slot index order.
        // Decision ladder, fixed: the preserve fold gate first. Then, for a
        // slot whose every submesh stayed Unchanged, AnisotropyDifferences
        // when the slot result carries HasAnisotropicSampling. Then, on a
        // slot with Split submeshes, CoverageBelowMinimum when the convert
        // coverage predicate refuses. Then Split. AlreadyOpaque comes from
        // the caller-supplied per-slot flag and wins over everything. A
        // slot with no plan entry and no flag gets None. Both gates read
        // the slot's own percent pair, so one plan can carry two proof
        // arms. The ladder reads percents and never sees a family.
        // SeparatorOffByPolicy sits after AlreadyOpaque and before the
        // preserve fold for slots with a candidate plan entry. An
        // unchanged slot never reports it.
        internal static IReadOnlyList<SlotTransformVerdict> Decide(
            MeshSeparationPlan plan,
            IReadOnlyList<IAlphaSlotSampling> slotResults,
            IReadOnlyList<bool> alreadyOpaqueBySlot,
            IReadOnlyList<int> minimumOpaqueCoveragePercents,
            IReadOnlyList<int> minimumOpaqueCoverageToPreservePercents,
            IReadOnlyList<bool> separatorOffBySlot = null,
            IReadOnlyList<bool> unsupportedConversionBySlot = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (minimumOpaqueCoveragePercents == null)
            {
                throw new ArgumentNullException(
                    nameof(minimumOpaqueCoveragePercents));
            }

            if (minimumOpaqueCoverageToPreservePercents == null)
            {
                throw new ArgumentNullException(
                    nameof(minimumOpaqueCoverageToPreservePercents));
            }

            var entriesByBindingIndex =
                new Dictionary<int, List<SubmeshSeparationPlan>>();
            var slotCount = 0;
            foreach (var entry in plan.Submeshes)
            {
                if (!entriesByBindingIndex.TryGetValue(
                        entry.SourceMaterialBindingIndex,
                        out var slotEntries))
                {
                    slotEntries = new List<SubmeshSeparationPlan>();
                    entriesByBindingIndex.Add(
                        entry.SourceMaterialBindingIndex, slotEntries);
                }

                slotEntries.Add(entry);
                if (entry.SourceMaterialBindingIndex + 1 > slotCount)
                {
                    slotCount = entry.SourceMaterialBindingIndex + 1;
                }
            }

            // The caller contracts both vectors to the largest binding
            // index plus one. A shorter vector would make a slot read a
            // foreign pair, so the defect is named here and not at the
            // gate.
            if (minimumOpaqueCoveragePercents.Count < slotCount)
            {
                throw new ArgumentException(
                    "The coverage vector must cover the largest binding " +
                    "index plus one.",
                    nameof(minimumOpaqueCoveragePercents));
            }

            if (minimumOpaqueCoverageToPreservePercents.Count < slotCount)
            {
                throw new ArgumentException(
                    "The preserve vector must cover the largest binding " +
                    "index plus one.",
                    nameof(minimumOpaqueCoverageToPreservePercents));
            }

            if (alreadyOpaqueBySlot != null &&
                alreadyOpaqueBySlot.Count > slotCount)
            {
                slotCount = alreadyOpaqueBySlot.Count;
            }

            if (slotResults != null && slotResults.Count > slotCount)
            {
                slotCount = slotResults.Count;
            }

            var verdicts = new List<SlotTransformVerdict>(slotCount);
            for (var slotIndex = 0; slotIndex < slotCount; slotIndex++)
            {
                verdicts.Add(DecideSlot(
                    entriesByBindingIndex, slotIndex, slotResults,
                    alreadyOpaqueBySlot, separatorOffBySlot, unsupportedConversionBySlot,
                    minimumOpaqueCoveragePercents,
                    minimumOpaqueCoverageToPreservePercents));
            }

            return verdicts;
        }

        /// <summary>
        /// The three per-slot coverage vectors both callers build: the
        /// barrier before preparation and the dry run before the ladder.
        /// Each slot reads the pair of its own recorded proof arm, keyed
        /// on the captured material's <c>PredicatesDeclareCutoff</c>, so
        /// the build and the dry run cannot select different pairs for
        /// one renderer. One shared function is the whole rule; a family
        /// key would route a Poiyomi cutout preset and a plain Poiyomi
        /// sibling to the same pair.
        /// </summary>
        internal static (int[] CoveragePercentsBySlot,
                int[] PreservePercentsBySlot,
                bool[] CutoutMembershipBySlot) CoverageVectorsBySlot(
            IReadOnlyList<IAlphaCutoffFacts> currentMaterials,
            int transparentCoveragePercent,
            int transparentPreservePercent,
            int cutoutCoveragePercent,
            int cutoutPreservePercent)
        {
            if (currentMaterials == null)
            {
                throw new ArgumentNullException(nameof(currentMaterials));
            }

            var coverage = new int[currentMaterials.Count];
            var preserve = new int[currentMaterials.Count];
            var cutout = new bool[currentMaterials.Count];
            for (var slot = 0; slot < currentMaterials.Count; slot++)
            {
                var captured = currentMaterials[slot];
                if (captured != null && captured.PredicatesDeclareCutoff)
                {
                    coverage[slot] = cutoutCoveragePercent;
                    preserve[slot] = cutoutPreservePercent;
                    cutout[slot] = true;
                    continue;
                }

                coverage[slot] = transparentCoveragePercent;
                preserve[slot] = transparentPreservePercent;
            }

            return (coverage, preserve, cutout);
        }

        /// <summary>
        /// Whether each slot's arm is disabled by the separator sub-switches.
        /// A slot whose current material declares cutoff follows the Cutout
        /// Separator. Every other slot follows the Transparent Separator.
        /// Both switches on answers false everywhere.
        /// </summary>
        internal static bool[] SeparatorOffBySlot(
            IReadOnlyList<bool> cutoutMembershipBySlot,
            bool cutoutSeparatorEnabled,
            bool transparentSeparatorEnabled)
        {
            if (cutoutMembershipBySlot == null)
            {
                throw new ArgumentNullException(nameof(cutoutMembershipBySlot));
            }

            var separatorOff = new bool[cutoutMembershipBySlot.Count];
            for (var slot = 0; slot < separatorOff.Length; slot++)
            {
                separatorOff[slot] = cutoutMembershipBySlot[slot]
                    ? !cutoutSeparatorEnabled
                    : !transparentSeparatorEnabled;
            }

            return separatorOff;
        }

        /// <summary>
        /// Whether every submesh of the slot holds a strictly smaller
        /// unproven share than the stored preserve value. Moved verbatim
        /// from the barrier's fold gate, so preparation and the dry run
        /// cannot qualify different slots. A preserve value of 0 qualifies
        /// nothing.
        /// </summary>
        internal static bool PreserveSlotQualifies(
            IReadOnlyList<SubmeshSeparationPlan> slotEntries,
            int minimumOpaqueCoverageToPreservePercent)
        {
            var slotQualifies = true;
            foreach (var entry in slotEntries)
            {
                var totalTriangles =
                    entry.OpaqueTriangleOrdinals.Count +
                    entry.TransparentTriangleOrdinals.Count;
                if (entry.Disposition !=
                        SubmeshSeparationDisposition.Split ||
                    entry.TransparentTriangleOrdinals.Count * 100 >=
                    minimumOpaqueCoverageToPreservePercent *
                    totalTriangles)
                {
                    slotQualifies = false;
                    break;
                }
            }

            return slotQualifies;
        }

        /// <summary>
        /// Whether the split's proven-opaque share is strictly below
        /// the user's minimum. Exact integer arithmetic, and a share
        /// exactly at the minimum proceeds. Unknown and transparent
        /// triangles both count in the denominator, because neither is
        /// proven opaque.
        /// </summary>
        internal static bool OpaqueCoverageBelow(
            int minimumOpaqueCoveragePercent,
            SubmeshSeparationPlan submesh)
        {
            var totalTriangles =
                submesh.OpaqueTriangleOrdinals.Count +
                submesh.TransparentTriangleOrdinals.Count;
            return submesh.OpaqueTriangleOrdinals.Count * 100 <
                   minimumOpaqueCoveragePercent * totalTriangles;
        }

        private static SlotTransformVerdict DecideSlot(
            Dictionary<int, List<SubmeshSeparationPlan>> entriesByBindingIndex,
            int slotIndex,
            IReadOnlyList<IAlphaSlotSampling> slotResults,
            IReadOnlyList<bool> alreadyOpaqueBySlot,
            IReadOnlyList<bool> separatorOffBySlot,
            IReadOnlyList<bool> unsupportedConversionBySlot,
            IReadOnlyList<int> minimumOpaqueCoveragePercents,
            IReadOnlyList<int> minimumOpaqueCoverageToPreservePercents)
        {
            entriesByBindingIndex.TryGetValue(
                slotIndex, out var slotEntries);
            var hasEntries = slotEntries != null;
            var proven = 0;
            var unproven = 0;
            var everySubmeshUnchanged = hasEntries;
            var splitSubmeshBelowCoverage = false;
            if (hasEntries)
            {
                foreach (var entry in slotEntries)
                {
                    proven += entry.OpaqueTriangleOrdinals.Count;
                    unproven += entry.TransparentTriangleOrdinals.Count;
                    if (entry.Disposition !=
                        SubmeshSeparationDisposition.Unchanged)
                    {
                        everySubmeshUnchanged = false;
                    }

                    if (entry.Disposition ==
                            SubmeshSeparationDisposition.Split &&
                        OpaqueCoverageBelow(
                            minimumOpaqueCoveragePercents[slotIndex],
                            entry))
                    {
                        splitSubmeshBelowCoverage = true;
                    }
                }
            }

            var outcome = SlotTransformOutcome.None;
            if (alreadyOpaqueBySlot != null &&
                slotIndex < alreadyOpaqueBySlot.Count &&
                alreadyOpaqueBySlot[slotIndex])
            {
                outcome = SlotTransformOutcome.AlreadyOpaque;
            }
            else if (hasEntries &&
                     !everySubmeshUnchanged &&
                     separatorOffBySlot != null &&
                     slotIndex < separatorOffBySlot.Count &&
                     separatorOffBySlot[slotIndex])
            {
                outcome = SlotTransformOutcome.SeparatorOffByPolicy;
            }
            else if (unsupportedConversionBySlot != null &&
                     slotIndex < unsupportedConversionBySlot.Count &&
                     unsupportedConversionBySlot[slotIndex])
            {
                outcome = SlotTransformOutcome.OpaqueConversionRefused;
            }
            else if (hasEntries &&
                     PreserveSlotQualifies(
                         slotEntries,
                         minimumOpaqueCoverageToPreservePercents[
                             slotIndex]))
            {
                outcome = SlotTransformOutcome.Fold;
            }
            else if (hasEntries &&
                     everySubmeshUnchanged &&
                     slotResults != null &&
                     slotIndex < slotResults.Count &&
                     slotResults[slotIndex].HasAnisotropicSampling)
            {
                outcome = SlotTransformOutcome.AnisotropyDifferences;
            }
            else if (splitSubmeshBelowCoverage)
            {
                outcome = SlotTransformOutcome.CoverageBelowMinimum;
            }
            else if (hasEntries)
            {
                outcome = SlotTransformOutcome.Split;
            }

            return new SlotTransformVerdict(
                slotIndex,
                outcome,
                proven,
                proven + unproven);
        }
    }
}
