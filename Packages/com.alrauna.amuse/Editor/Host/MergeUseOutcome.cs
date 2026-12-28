using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// The capture result of one renderer slot: the captured use, or
    /// the first refusal that stopped it.
    /// <para>
    /// TRANSIENT HOST OBSERVATION ONLY: the outcome keeps the live
    /// renderer and the slot material, so the pass can write back to
    /// the exact slot and the report can name it. The captured record
    /// beside them holds no live reference.
    /// </para>
    /// </summary>
    internal sealed class MergeUseOutcome
    {
        internal MergeUseOutcome(
            Renderer renderer,
            int slotIndex,
            CapturedMergeUse use,
            MergeUseRefusal refusal,
            Material material,
            string detail, bool outline = false)
        {
            Renderer = renderer;
            SlotIndex = slotIndex;
            Use = use;
            Refusal = refusal;
            Material = material;
            Detail = detail ?? string.Empty;
            Outline = outline;
        }

        internal Renderer Renderer { get; }
        internal bool Outline { get; }

        internal int SlotIndex { get; }

        /// <summary>The immutable record of the use, or null when the use refused.</summary>
        internal CapturedMergeUse Use { get; }

        /// <summary>
        /// The refusal that stopped the capture, or
        /// <see cref="MergeUseRefusal.None"/> when the use was captured.
        /// </summary>
        internal MergeUseRefusal Refusal { get; }

        /// <summary>The slot material, or null when the slot has none.</summary>
        internal Material Material { get; }

        /// <summary>
        /// The sentence that names the exact bad value. It is empty when
        /// the use was captured or when the cause has no detail.
        /// </summary>
        internal string Detail { get; }
    }
}
