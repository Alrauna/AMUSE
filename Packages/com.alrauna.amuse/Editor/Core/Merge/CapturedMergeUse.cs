using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// One captured merge use as immutable evidence. A use is one
    /// material slot of one renderer. The record holds instance ids,
    /// names, strings and values only. It never holds a live Unity
    /// reference, and every collection is a read-only copy. The live
    /// renderer stays on the <c>MergeUseOutcome</c> that
    /// carries this record. Spec sections 6.2 to 6.4.
    /// </summary>
    internal sealed class CapturedMergeUse
    {
        private static readonly IReadOnlyDictionary<int, CapturedMergeUse> NoSwapTargets =
            new ReadOnlyDictionary<int, CapturedMergeUse>(new Dictionary<int, CapturedMergeUse>());

        internal CapturedMergeUse(
            int rendererIndex,
            int slotIndex,
            int submeshIndex,
            string rendererPath,
            string shaderRowName,
            string liveValueKey,
            string headerKey,
            IEnumerable<string> animatedPropertyNames,
            bool swapped,
            IEnumerable<string> propertyBlockNames,
            IEnumerable<int> propertyBlockSlots,
            int renderQueue,
            bool blended,
            bool zWrite,
            bool drawsOneColorPass,
            int meshInstanceId,
            int submeshCount,
            int captureOrder,
            int materialInstanceId = 0,
            IEnumerable<(string ClipName, float Time, int MaterialInstanceId)> swapKeys = null,
            IDictionary<int, CapturedMergeUse> swapTargets = null)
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
            DrawsOneColorPass = drawsOneColorPass;
            MeshInstanceId = meshInstanceId;
            SubmeshCount = submeshCount;
            CaptureOrder = captureOrder;
            MaterialInstanceId = materialInstanceId;
            SwapKeys = swapKeys == null
                ? Array.Empty<(string, float, int)>()
                : new ReadOnlyCollection<(string, float, int)>(
                    new List<(string, float, int)>(swapKeys));
            SwapTargets = swapTargets == null || swapTargets.Count == 0
                ? NoSwapTargets
                : new ReadOnlyDictionary<int, CapturedMergeUse>(
                    new Dictionary<int, CapturedMergeUse>(swapTargets));
            foreach (var target in SwapTargets.Values)
            {
                if (target == null || target.SwapKeys.Count != 0 || target.SwapTargets.Count != 0)
                {
                    throw new ArgumentException(
                        "A swap target is captured without swaps of its own.",
                        nameof(swapTargets));
                }
            }
        }

        internal int RendererIndex { get; }

        internal int SlotIndex { get; }

        internal int SubmeshIndex { get; }

        /// <summary>The renderer transform path below the avatar root.</summary>
        internal string RendererPath { get; }

        internal string ShaderRowName { get; private set; }

        /// <summary>
        /// The material key under the dead set of the row, computed as
        /// the atlas computes it. Uses with equal keys render alike.
        /// </summary>
        internal string LiveValueKey { get; private set; }
        internal bool GeneratedProjection { get; private set; }

        // Preview may project equivalence without changing the live evidence
        // needed at write time. All collections are immutable and safe to share.
        internal CapturedMergeUse WithLiveValueKey(string key)
        {
            if (key == null) throw new ArgumentNullException(nameof(key));
            var projected = (CapturedMergeUse)MemberwiseClone();
            projected.LiveValueKey = key;
            // Projection only. Never consulted by live capture or a writer.
            if (key.StartsWith("surface:", StringComparison.Ordinal))
            {
                projected.GeneratedProjection = true;
                projected.ShaderRowName = "Hidden/AMUSE/Preview/" + key;
                projected.HeaderKey = key.StartsWith("surface:parameters:", StringComparison.Ordinal)
                    ? projected.ShaderRowName : projected.ShaderRowName + "\n" + HeaderKey;
                projected.DrawsOneColorPass = false;
            }
            return projected;
        }

        /// <summary>
        /// The facts every use of one group must share: the row, the
        /// sorted enabled keywords, the effective queue, the pass
        /// enable states, the instancing flag, the VRChat fallback tag
        /// and the render state values. Spec section 6.4.
        /// </summary>
        internal string HeaderKey { get; private set; }

        /// <summary>
        /// The stripped names of the material properties an animation
        /// drives on the renderer, in observation order.
        /// </summary>
        internal IReadOnlyList<string> AnimatedPropertyNames { get; }

        /// <summary>Whether an animation swaps the material of this slot.</summary>
        internal bool Swapped { get; }

        /// <summary>The instance id of the slot material at capture.</summary>
        internal int MaterialInstanceId { get; }

        /// <summary>
        /// Every key of every material slot curve of the committed graph
        /// that swaps this slot, clip by clip in walk order, each curve
        /// in key order. The clip name stays apart from another clip of
        /// the same name by its walk position. The material id is 0 for
        /// a key without a material. It is empty for a slot that does
        /// not swap. Spec section 6.9.
        /// </summary>
        internal IReadOnlyList<(string ClipName, float Time, int MaterialInstanceId)> SwapKeys { get; private set; }
        internal CapturedMergeUse WithClipOrdinals(IEnumerable<(string, float, int)> keys)
        {
            var copy = (CapturedMergeUse)MemberwiseClone();
            copy.SwapKeys = new List<(string, float, int)>(keys).AsReadOnly();
            return copy;
        }

        /// <summary>
        /// The evidence of each material of <see cref="SwapKeys"/> that
        /// the merge model admits, captured as if it sat in this slot,
        /// by instance id. A key material outside this map is not admitted.
        /// </summary>
        internal IReadOnlyDictionary<int, CapturedMergeUse> SwapTargets { get; }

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

        /// <summary>
        /// Whether the row draws exactly one pass that writes color on
        /// every light path. A row with a forward add pass, an outline
        /// pass or a second transparent pass draws more than one.
        /// </summary>
        internal bool DrawsOneColorPass { get; private set; }

        internal int MeshInstanceId { get; private set; }

        internal CapturedMergeUse OnPrivateMesh(int identity)
        {
            var projected = (CapturedMergeUse)MemberwiseClone();
            projected.MeshInstanceId = identity;
            return projected;
        }

        /// <summary>The submesh count of the mesh.</summary>
        internal int SubmeshCount { get; }

        internal int CaptureOrder { get; }
    }
}
