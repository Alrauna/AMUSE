using System;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// One use-scope merge refusal: the renderer, the slot, the slot
    /// material, the cause, and a detail sentence that names the exact
    /// value that refused.
    /// <para>
    /// TRANSIENT HOST DATA: the record keeps live references, the same
    /// way <see cref="AtlasUseRefusalRecord"/> does, so the report can
    /// make the renderer and the material clickable. No consumer
    /// stores it past the build or the inspector view.
    /// </para>
    /// </summary>
    internal sealed class MergeUseRefusalRecord
    {
        internal MergeUseRefusalRecord(
            Renderer renderer,
            int slotIndex,
            Material material,
            MergeUseRefusal refusal,
            string detail)
        {
            if (refusal == MergeUseRefusal.None)
            {
                throw new ArgumentException(
                    "MergeUseRefusal.None is not a refusal.",
                    nameof(refusal));
            }

            Renderer = renderer;
            SlotIndex = slotIndex;
            Material = material;
            Refusal = refusal;
            Detail = detail ?? string.Empty;
        }

        internal Renderer Renderer { get; }

        internal int SlotIndex { get; }

        /// <summary>The slot material, or null when the slot has none.</summary>
        internal Material Material { get; }

        internal MergeUseRefusal Refusal { get; }

        /// <summary>
        /// One or more sentences that name the exact bad value. It is
        /// empty when the cause has no detail.
        /// </summary>
        internal string Detail { get; }
    }
}
