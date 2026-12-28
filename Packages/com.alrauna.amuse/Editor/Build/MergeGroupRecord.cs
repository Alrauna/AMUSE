using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// One stock merge group. Live slot references support clickable reports.
    /// </summary>
    internal sealed class MergeGroupRecord
    {
        internal MergeGroupRecord(
            MergeGroupMode mode,
            string shaderRowName,
            IReadOnlyList<(Renderer Renderer, int Slot, Material Material)>
                uses,
            long addedBytes,
            int rendererParts, int canonicalIndex, int destination = -1, int removedRenderers = 0)
        {
            Mode = mode;
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            Uses = uses ?? throw new ArgumentNullException(nameof(uses));
            AddedBytes = addedBytes;
            Destination = destination;
            RemovedRenderers = removedRenderers;
            Labels = uses.Select(u => u.Renderer != null ? u.Renderer.name : "a removed renderer").ToArray();
            CanonicalIndex = canonicalIndex;
            DirectSlotReduction = uses.Count - rendererParts;
            ConditionalSlotReduction = rendererParts - 1;
            for (int i = 1; i < uses.Count; i++)
            {
                if (uses[i].Renderer != uses[i - 1].Renderer || uses[i].Slot == uses[i - 1].Slot + 1) continue;
                OrderReview = "Review draw order: joining nonadjacent slots may change overlapping surfaces at equal depth.";
                break;
            }
            if (uses.Count > 0 && uses[0].Material != null && uses[0].Material.HasProperty("_EnableOutlines") &&
                !uses[0].Material.HasProperty("_AmuseOutline0") && uses.All(u => u.Material != null &&
                    u.Material.HasProperty("_EnableOutlines") && u.Material.GetFloat("_EnableOutlines") == 1))
                OrderReview = (OrderReview == null ? "" : OrderReview + " ") +
                    "All parts keep Poiyomi outlines. Merging outline passes can change which edge shows where parts overlap.";
        }

        internal int Destination { get; }
        internal int RemovedRenderers { get; }
        internal IReadOnlyList<string> Labels { get; }
        internal int CanonicalIndex { get; }
        internal string OrderReview { get; }

        internal static int CanonicalUse(MergeAnalysisResult analysis, MergeGroupPlan group)
        {
            var canonical = group.UseIndices[0];
            foreach (var index in group.UseIndices)
            {
                var order = analysis.Uses[index].CaptureOrder;
                var selected = analysis.Uses[canonical].CaptureOrder;
                var rank = group.Tuples == null
                    ? analysis.Policies[order].PreferenceRank.CompareTo(analysis.Policies[selected].PreferenceRank)
                    : 0;
                if (rank < 0 || rank == 0 && order < selected) canonical = index;
            }
            return canonical;
        }

        internal MergeGroupMode Mode { get; }

        /// <summary>The name of the admitted shader row of the group.</summary>
        internal string ShaderRowName { get; }

        /// <summary>The uses of the group.</summary>
        internal IReadOnlyList<(Renderer Renderer, int Slot, Material Material)>
            Uses { get; }


        /// <summary>The bytes the group adds against the Extra Memory budget.</summary>
        internal long AddedBytes { get; }

        internal int DirectSlotReduction { get; }
        internal int ConditionalSlotReduction { get; }
        internal bool D4rkDependent => Mode == MergeGroupMode.SharedForD4rk;

        /// <summary>
        /// One record per kept group of the analysis, in plan order.
        /// </summary>
        internal static IReadOnlyList<MergeGroupRecord> RecordsOf(
            MergeAnalysisResult analysis,
            IReadOnlyList<MergeGroupPlan> kept)
        {
            if (analysis == null)
            {
                throw new ArgumentNullException(nameof(analysis));
            }

            if (kept == null)
            {
                throw new ArgumentNullException(nameof(kept));
            }

            var records = new List<MergeGroupRecord>(kept.Count);
            var counted = new HashSet<int>();
            foreach (var group in kept)
            {
                var uses =
                    new List<(Renderer Renderer, int Slot, Material Material)>();
                int canonical = CanonicalUse(analysis, group), canonicalIndex = 0;
                foreach (var index in group.UseIndices)
                {
                    if (index == canonical) canonicalIndex = uses.Count;
                    var outcome = analysis.AdmittedOutcomes[index];
                    uses.Add((outcome.Renderer, outcome.SlotIndex, outcome.Material));
                }

                records.Add(new MergeGroupRecord(
                    group.Mode,
                    group.ShaderRowName,
                    uses,
                    analysis.Selection.AddedBytes(group, counted),
                    group.MeshParts.Count, canonicalIndex));
            }

            return records;
        }
    }
}
