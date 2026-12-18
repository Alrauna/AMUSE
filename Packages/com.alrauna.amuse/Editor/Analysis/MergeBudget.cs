using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The Extra Memory budget of the merge. Every group that adds
    /// bytes competes for one avatar limit. Spec sections 6.6, 6.8 and
    /// 6.10.
    /// <para>
    /// The order is deterministic: the group that saves the most slots
    /// per added byte comes first, and ties go to the lowest
    /// <see cref="MergeGroupPlan.FirstCaptureOrder"/>, then to the
    /// input position. A group's bytes in this order are its own bytes
    /// plus every fixed cost it needs, so the order never depends on
    /// which group happens to hold a fixed cost in the plan.
    /// </para>
    /// <para>
    /// Walking that order, each group adds its own bytes and each of
    /// its fixed costs that no admitted group paid yet: the clone of
    /// each mesh it writes, and the UV0 widening of the renderers d4rk
    /// might merge. A group that adds 0 bytes is always admitted. A
    /// group that would take the sum past the limit is refused, and the
    /// walk goes on, so a smaller later group can still fit. A sum
    /// equal to the limit fits.
    /// </para>
    /// </summary>
    internal static class MergeBudget
    {
        /// <summary>
        /// Whether each group, in input order, fits the limit.
        /// </summary>
        internal static IReadOnlyList<bool> Admit(
            IReadOnlyList<MergeGroupPlan> groups, long limitBytes)
        {
            var verdicts = Decide(groups, limitBytes);
            var admitted = new bool[verdicts.Count];
            for (var index = 0; index < admitted.Length; index++)
            {
                admitted[index] = verdicts[index].Admitted;
            }

            return admitted;
        }

        /// <summary>
        /// The verdict of each group, in input order. An admitted group
        /// holds the bytes it was charged and the keys of the fixed
        /// costs it paid. A refused group holds the sum it would have
        /// reached.
        /// </summary>
        internal static IReadOnlyList<(bool Admitted, long ValueBytes, long ChargedBytes, IReadOnlyList<string> PaidCosts)>
            Decide(IReadOnlyList<MergeGroupPlan> groups, long limitBytes)
        {
            if (groups == null)
            {
                throw new ArgumentNullException(nameof(groups));
            }

            if (limitBytes < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(limitBytes), limitBytes,
                    "The Extra Memory limit is never negative.");
            }

            var order = new List<int>(groups.Count);
            for (var index = 0; index < groups.Count; index++)
            {
                if (groups[index] == null)
                {
                    throw new ArgumentNullException(nameof(groups));
                }

                order.Add(index);
            }

            order.Sort((left, right) => Compare(groups, left, right));

            var verdicts =
                new (bool Admitted, long ValueBytes, long ChargedBytes, IReadOnlyList<string> PaidCosts)[groups.Count];
            var paid = new HashSet<string>(StringComparer.Ordinal);
            long sum = 0;
            checked
            {
                foreach (var index in order)
                {
                    var group = groups[index];
                    var pays = new List<string>();
                    var bytes = group.OwnBytes;
                    foreach (var cost in group.FixedCosts)
                    {
                        if (!paid.Contains(cost.Key))
                        {
                            pays.Add(cost.Key);
                            bytes += cost.Bytes;
                        }
                    }

                    if (bytes == 0 || sum + bytes <= limitBytes)
                    {
                        sum += bytes;
                        paid.UnionWith(pays);
                        verdicts[index] = (true, sum, bytes, pays);
                        continue;
                    }

                    verdicts[index] = (false, sum + bytes, 0, new string[0]);
                }
            }

            return verdicts;
        }

        /// <summary>
        /// The detail of a refused group: the sum it would reach and the
        /// limit, each in MB and in bytes.
        /// </summary>
        internal static string RefusalDetail(long valueBytes, long limitBytes)
        {
            return "With this merge the merged slots would add " +
                   AmuseReports.ByteSizePhrase(valueBytes) +
                   ". Extra Memory allows " +
                   AmuseReports.ByteSizePhrase(limitBytes) + ".";
        }

        /// <summary>
        /// The budget order: more slots saved per byte first, then the
        /// lowest first capture order, then the input position. Groups
        /// of 0 bytes sort first, because they always fit.
        /// </summary>
        private static int Compare(
            IReadOnlyList<MergeGroupPlan> groups, int left, int right)
        {
            var a = groups[left];
            var b = groups[right];
            var aBytes = a.OwnBytes + a.FixedBytes;
            var bBytes = b.OwnBytes + b.FixedBytes;
            if ((aBytes == 0) != (bBytes == 0))
            {
                return aBytes == 0 ? -1 : 1;
            }

            if (aBytes != 0)
            {
                // saved(a) / aBytes > saved(b) / bBytes, without division.
                var aSaved = (decimal)(a.UseIndices.Count - 1);
                var bSaved = (decimal)(b.UseIndices.Count - 1);
                var byRatio = (bSaved * aBytes).CompareTo(aSaved * bBytes);
                if (byRatio != 0)
                {
                    return byRatio;
                }
            }

            var byCapture = a.FirstCaptureOrder.CompareTo(b.FirstCaptureOrder);
            return byCapture != 0 ? byCapture : left.CompareTo(right);
        }
    }
}
