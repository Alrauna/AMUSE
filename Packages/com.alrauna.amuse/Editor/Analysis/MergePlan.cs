using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Build;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The merge plan of one avatar: the groups to build, then the
    /// uses the planner refused, each with its cause and a detail
    /// sentence that names the exact value. A use that simply has no
    /// partner is neither grouped nor refused. Use indices point into
    /// the use list the planner read.
    /// </summary>
    internal sealed class MergePlan
    {
        internal MergePlan(
            IEnumerable<MergeGroupPlan> groups,
            IEnumerable<(int UseIndex, MergeUseRefusal Refusal, string Detail)>
                refusals)
        {
            Groups = new ReadOnlyCollection<MergeGroupPlan>(
                new List<MergeGroupPlan>(
                    groups ?? throw new ArgumentNullException(nameof(groups))));
            var copied =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    refusals ??
                        throw new ArgumentNullException(nameof(refusals)));
            foreach (var refusal in copied)
            {
                if (refusal.Refusal == MergeUseRefusal.None)
                {
                    throw new ArgumentException(
                        "MergeUseRefusal.None is not a refusal.",
                        nameof(refusals));
                }
            }

            Refusals =
                new ReadOnlyCollection<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    copied);
        }

        /// <summary>The groups, in renderer order, then in submesh order.</summary>
        internal IReadOnlyList<MergeGroupPlan> Groups { get; }

        /// <summary>The planner refusals, in use order.</summary>
        internal IReadOnlyList<(int UseIndex, MergeUseRefusal Refusal, string Detail)>
            Refusals { get; }
    }
}
