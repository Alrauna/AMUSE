using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The merge analysis of one avatar: every capture outcome, the
    /// admitted uses, the plan and every refusal. The analysis creates
    /// no mesh, material or shader. The write builds them from this
    /// result.
    /// <para>
    /// TRANSIENT HOST DATA: the outcomes, the refusal records and the
    /// graph keep live references, so the write can reach the exact
    /// slots and clips. No consumer stores the result past the build
    /// or the inspector view.
    /// </para>
    /// </summary>
    internal sealed class MergeAnalysisResult
    {
        internal MergeAnalysisResult(
            CommittedControllerGraphResult graph,
            IReadOnlyList<MergeUseOutcome> outcomes,
            IReadOnlyList<MergeUseOutcome> admittedOutcomes,
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan,
            IReadOnlyList<MergeUseRefusalRecord> refusals,
            MergePlanSettings settings)
        {
            Graph = graph;
            Outcomes = ReadOnly(outcomes);
            AdmittedOutcomes = ReadOnly(admittedOutcomes);
            Uses = ReadOnly(uses);
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            Refusals = ReadOnly(refusals);
            Settings = settings;
        }

        /// <summary>The committed animation graph the capture read, or null without one.</summary>
        internal CommittedControllerGraphResult Graph { get; }

        /// <summary>One outcome per renderer slot, in capture order.</summary>
        internal IReadOnlyList<MergeUseOutcome> Outcomes { get; }

        /// <summary>
        /// The admitted outcomes. Index i matches <see cref="Uses"/>[i]
        /// and the use indices of the plan.
        /// </summary>
        internal IReadOnlyList<MergeUseOutcome> AdmittedOutcomes { get; }

        internal IReadOnlyList<CapturedMergeUse> Uses { get; }

        internal MergePlan Plan { get; }

        /// <summary>
        /// Capture refusals in outcome order, then planner refusals in
        /// use order.
        /// </summary>
        internal IReadOnlyList<MergeUseRefusalRecord> Refusals { get; }

        /// <summary>The settings the analysis planned with.</summary>
        internal MergePlanSettings Settings { get; }

        private static IReadOnlyList<T> ReadOnly<T>(IReadOnlyList<T> items)
        {
            return new ReadOnlyCollection<T>(
                new List<T>(
                    items ?? throw new ArgumentNullException(nameof(items))));
        }
    }
}
