using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// One merge group the merge pass built and kept: its mode, its
    /// stage, its shader row, its uses in ID order, the route of each
    /// texture, the bytes it added, and whether its saving depends on
    /// d4rk. The report emits one line per record. Spec section 6.11.
    /// <para>
    /// TRANSIENT HOST DATA: the uses keep live references, so the
    /// report can make them clickable. No consumer stores the record
    /// past the build or the inspector view.
    /// </para>
    /// </summary>
    internal sealed class MergeGroupRecord
    {
        internal MergeGroupRecord(
            MergeGroupMode mode,
            MergeStage stage,
            string shaderRowName,
            IReadOnlyList<(Renderer Renderer, int Slot, Material Material)>
                uses,
            IReadOnlyList<(string Property, MergeTextureRoute Route)>
                textureRoutes,
            long addedBytes,
            bool d4rkDependent)
        {
            Mode = mode;
            Stage = stage;
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            Uses = uses ?? throw new ArgumentNullException(nameof(uses));
            TextureRoutes = textureRoutes ??
                throw new ArgumentNullException(nameof(textureRoutes));
            AddedBytes = addedBytes;
            D4rkDependent = d4rkDependent;
        }

        internal MergeGroupMode Mode { get; }

        internal MergeStage Stage { get; }

        /// <summary>The name of the admitted shader row of the group.</summary>
        internal string ShaderRowName { get; }

        /// <summary>The uses of the group. The index of a use is its material ID.</summary>
        internal IReadOnlyList<(Renderer Renderer, int Slot, Material Material)>
            Uses { get; }

        internal IReadOnlyList<(string Property, MergeTextureRoute Route)>
            TextureRoutes { get; }

        /// <summary>The bytes the group adds against the Extra Memory budget.</summary>
        internal long AddedBytes { get; }

        /// <summary>True when the saving of the group needs d4rk to merge the meshes.</summary>
        internal bool D4rkDependent { get; }

        /// <summary>
        /// One record per kept group of the analysis, in plan order.
        /// When a withdrawn group held a fixed cost that kept groups
        /// still need, the first of them holds it instead, so the
        /// records state the bytes the build adds. Every use of a
        /// shared group saves its draw call only when d4rk merges the
        /// meshes, so it counts as d4rk-dependent. The merge write and
        /// the inspector view both read these records.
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

            var paid = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in kept)
            {
                paid.UnionWith(group.ChargedCosts);
            }

            var records = new List<MergeGroupRecord>(kept.Count);
            foreach (var group in kept)
            {
                var uses =
                    new List<(Renderer Renderer, int Slot, Material Material)>();
                foreach (var index in group.UseIndices)
                {
                    var outcome = analysis.AdmittedOutcomes[index];
                    uses.Add((outcome.Renderer, outcome.SlotIndex, outcome.Material));
                }

                var addedBytes = group.AddedBytes;
                foreach (var cost in group.FixedCosts)
                {
                    if (paid.Add(cost.Key))
                    {
                        addedBytes += cost.Bytes;
                    }
                }

                records.Add(new MergeGroupRecord(
                    group.Mode,
                    group.Stage,
                    group.ShaderRowName,
                    uses,
                    group.TextureRoutes,
                    addedBytes,
                    group.Mode == MergeGroupMode.SharedForD4rk));
            }

            return records;
        }
    }
}
