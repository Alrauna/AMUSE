using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;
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
            IReadOnlyList<MergeUseRefusalRecord> refusals,
            NativePlan native = null, ParameterSelection parameters = null)
        {
            NativeLines = native?.Lines ?? Array.Empty<string>();
            NativeSlots = native?.ChangedSlots() ?? Array.Empty<(Renderer, int, Material)>();
            NativeBytes = native?.AddedBytes ?? 0;
            FirstChange = native?.FirstChange ?? 0;
            ChangeCount = native?.ChangeCount ?? 0;
            parameters ??= ParameterSelection.Empty;
            MappedParameterBytes = parameters.Bytes;
            ParameterLines = new List<string>(ParameterOffers.Lines(parameters, false)).AsReadOnly();
            var slots = new List<(Renderer, int, Material)>();
            foreach (var offer in parameters.Winners)
                if (!offer.SwapOnly)
                foreach (int order in offer.Orders)
                {
                    var slot = parameters.Slots[order];
                    var use = (slot.Renderer, slot.SlotIndex, slot.Material);
                    slots.Add(use);
                    mappedGroups.Add(use, offer.Group);
                }
            ParameterSlots = slots.AsReadOnly();
            foreach (var group in groups)
            {
                DirectSlots += group.DirectSlotReduction;
                ConditionalSlots += group.ConditionalSlotReduction;
                MeshBytes += group.AddedBytes;
            }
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

        internal int FirstChange { get; }
        internal int ChangeCount { get; }
        internal IReadOnlyList<string> NativeLines { get; }
        internal IReadOnlyList<string> ParameterLines { get; }
        internal long MappedParameterBytes { get; }
        internal IReadOnlyList<(Renderer Renderer, int Slot, Material Material)> ParameterSlots { get; }
        private readonly Dictionary<(Renderer, int, Material), int> mappedGroups = new();
        internal bool MappedGroup((Renderer, int, Material) use, out int group) => mappedGroups.TryGetValue(use, out group);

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

        internal IReadOnlyList<(Renderer Renderer, int Slot, Material Material)> NativeSlots { get; }
        internal long NativeBytes { get; }
        internal long MeshBytes { get; }
        internal int DirectSlots { get; }
        internal int ConditionalSlots { get; }

        internal static MergePreviewResult Computed(
            int slotCount,
            int mergedSlotCount,
            IReadOnlyList<MergeGroupRecord> groups,
            IReadOnlyList<MergeUseRefusalRecord> refusals,
            NativePlan native = null, ParameterSelection parameters = null)
        {
            return new MergePreviewResult(
                null,
                false,
                slotCount,
                mergedSlotCount,
                groups,
                refusals, native, parameters);
        }
    }
}
