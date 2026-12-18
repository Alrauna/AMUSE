using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Build;

namespace Alrauna.Amuse.Editor.DryRun
{
    /// <summary>
    /// The result of one inspector merge view computation. It holds a
    /// banner, an error flag, or the planned groups and refusals.
    /// TRANSIENT HOST DATA: the groups and the refusals keep live
    /// references, so the view can draw object fields.
    /// </summary>
    internal sealed class MergePreviewResult
    {
        private MergePreviewResult(
            string bannerSentence,
            bool errored,
            int slotCount,
            int mergedSlotCount,
            IReadOnlyList<MergeGroupRecord> groups,
            IReadOnlyList<MergeUseRefusalRecord> refusals)
        {
            BannerSentence = bannerSentence;
            Errored = errored;
            SlotCount = slotCount;
            MergedSlotCount = mergedSlotCount;
            Groups = new ReadOnlyCollection<MergeGroupRecord>(
                new List<MergeGroupRecord>(groups));
            Refusals = new ReadOnlyCollection<MergeUseRefusalRecord>(
                new List<MergeUseRefusalRecord>(refusals));
        }

        /// <summary>Null when the analysis ran.</summary>
        internal string BannerSentence { get; }

        internal bool Errored { get; }

        internal int SlotCount { get; }

        internal int MergedSlotCount { get; }

        internal IReadOnlyList<MergeGroupRecord> Groups { get; }

        internal IReadOnlyList<MergeUseRefusalRecord> Refusals { get; }

        internal static MergePreviewResult Banner(string sentence)
        {
            if (string.IsNullOrEmpty(sentence))
            {
                throw new ArgumentException(
                    "A banner needs its sentence.", nameof(sentence));
            }

            return new MergePreviewResult(
                sentence,
                false,
                0,
                0,
                Array.Empty<MergeGroupRecord>(),
                Array.Empty<MergeUseRefusalRecord>());
        }

        internal static MergePreviewResult Error()
        {
            return new MergePreviewResult(
                null,
                true,
                0,
                0,
                Array.Empty<MergeGroupRecord>(),
                Array.Empty<MergeUseRefusalRecord>());
        }

        internal static MergePreviewResult Computed(
            int slotCount,
            int mergedSlotCount,
            IReadOnlyList<MergeGroupRecord> groups,
            IReadOnlyList<MergeUseRefusalRecord> refusals)
        {
            return new MergePreviewResult(
                null,
                false,
                slotCount,
                mergedSlotCount,
                groups,
                refusals);
        }
    }
}
