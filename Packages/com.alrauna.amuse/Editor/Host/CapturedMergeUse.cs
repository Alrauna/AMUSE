using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Semantics;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// One captured merge use as immutable evidence. A use is one
    /// material slot of one renderer. The record holds instance ids,
    /// names, strings and values only. It never holds a live Unity
    /// reference, and every collection is a read-only copy. The live
    /// renderer stays on the <see cref="MergeUseOutcome"/> that
    /// carries this record. Spec sections 6.2 to 6.4.
    /// </summary>
    internal sealed class CapturedMergeUse
    {
        internal CapturedMergeUse(
            int rendererIndex,
            int slotIndex,
            int submeshIndex,
            string rendererPath,
            string shaderRowName,
            string liveValueKey,
            string headerKey,
            IDictionary<string, MergeValue> tableValues,
            IDictionary<string, CapturedTextureBinding> textures,
            IEnumerable<string> animatedPropertyNames,
            bool swapped,
            IEnumerable<string> propertyBlockNames,
            IEnumerable<int> propertyBlockSlots,
            int renderQueue,
            bool blended,
            bool zWrite,
            int meshInstanceId,
            int uv0Dimension,
            int captureOrder)
        {
            RendererIndex = rendererIndex;
            SlotIndex = slotIndex;
            SubmeshIndex = submeshIndex;
            RendererPath = rendererPath ??
                throw new ArgumentNullException(nameof(rendererPath));
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            LiveValueKey = liveValueKey ??
                throw new ArgumentNullException(nameof(liveValueKey));
            HeaderKey = headerKey ??
                throw new ArgumentNullException(nameof(headerKey));
            TableValues = new ReadOnlyDictionary<string, MergeValue>(
                new Dictionary<string, MergeValue>(
                    tableValues ??
                        throw new ArgumentNullException(nameof(tableValues)),
                    StringComparer.Ordinal));
            Textures = new ReadOnlyDictionary<string, CapturedTextureBinding>(
                new Dictionary<string, CapturedTextureBinding>(
                    textures ??
                        throw new ArgumentNullException(nameof(textures)),
                    StringComparer.Ordinal));
            AnimatedPropertyNames = new ReadOnlyCollection<string>(
                new List<string>(
                    animatedPropertyNames ??
                        throw new ArgumentNullException(
                            nameof(animatedPropertyNames))));
            Swapped = swapped;
            PropertyBlockNames = new ReadOnlyCollection<string>(
                new List<string>(
                    propertyBlockNames ??
                        throw new ArgumentNullException(
                            nameof(propertyBlockNames))));
            PropertyBlockSlots = new ReadOnlyCollection<int>(
                new List<int>(
                    propertyBlockSlots ??
                        throw new ArgumentNullException(
                            nameof(propertyBlockSlots))));
            RenderQueue = renderQueue;
            Blended = blended;
            ZWrite = zWrite;
            MeshInstanceId = meshInstanceId;
            Uv0Dimension = uv0Dimension;
            CaptureOrder = captureOrder;
        }

        internal int RendererIndex { get; }

        internal int SlotIndex { get; }

        internal int SubmeshIndex { get; }

        /// <summary>The renderer transform path below the avatar root.</summary>
        internal string RendererPath { get; }

        internal string ShaderRowName { get; }

        /// <summary>
        /// The material key under the dead set of the row, computed as
        /// the atlas computes it. Uses with equal keys render alike.
        /// Spec section 6.3, stage 1.
        /// </summary>
        internal string LiveValueKey { get; }

        /// <summary>
        /// The facts every use of one group must share: the row, the
        /// sorted enabled keywords, the effective queue, the pass
        /// enable states, the instancing flag, the VRChat fallback tag
        /// and the render state values. Spec section 6.4.
        /// </summary>
        internal string HeaderKey { get; }

        /// <summary>Every table property of the row with its value.</summary>
        internal IReadOnlyDictionary<string, MergeValue> TableValues { get; }

        /// <summary>Every texture property of the row with its binding.</summary>
        internal IReadOnlyDictionary<string, CapturedTextureBinding> Textures { get; }

        /// <summary>
        /// The stripped names of the material properties an animation
        /// drives on the renderer, in observation order.
        /// </summary>
        internal IReadOnlyList<string> AnimatedPropertyNames { get; }

        /// <summary>Whether an animation swaps the material of this slot.</summary>
        internal bool Swapped { get; }

        /// <summary>
        /// The row property names that a property block on the
        /// renderer or on this slot sets, sorted ordinal. It is empty
        /// without a block.
        /// </summary>
        internal IReadOnlyList<string> PropertyBlockNames { get; }

        /// <summary>
        /// The slot indices of the renderer that carry their own
        /// property block, ascending. A block on one material index
        /// stays on that index when a merge renumbers the slots, so it
        /// would move to another submesh. It is a renderer fact: every
        /// use of one renderer holds the same list, which also names
        /// slots the capture refused.
        /// </summary>
        internal IReadOnlyList<int> PropertyBlockSlots { get; }

        /// <summary>The render queue in effect.</summary>
        internal int RenderQueue { get; }

        /// <summary>
        /// Whether the use blends: a queue above 2500, or a color
        /// blend of a drawing pass other than One and Zero.
        /// </summary>
        internal bool Blended { get; }

        /// <summary>Whether every drawing pass of the row writes depth.</summary>
        internal bool ZWrite { get; }

        internal int MeshInstanceId { get; }

        /// <summary>The component count of UV0 on the mesh, or 0 without UV0.</summary>
        internal int Uv0Dimension { get; }

        internal int CaptureOrder { get; }
    }
}
