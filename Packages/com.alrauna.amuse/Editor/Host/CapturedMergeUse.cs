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
            string remainderKey,
            string nonFallbackRemainderKey,
            IDictionary<string, MergeValue> tableValues,
            IDictionary<string, CapturedTextureBinding> textures,
            IEnumerable<string> animatedPropertyNames,
            bool swapped,
            IEnumerable<string> propertyBlockNames,
            IEnumerable<int> propertyBlockSlots,
            int renderQueue,
            bool blended,
            bool zWrite,
            bool drawsOneColorPass,
            int meshInstanceId,
            int uv0Dimension,
            int uv0Bytes,
            int vertexCount,
            int vertexBytes,
            long indexCount,
            int indexBytes,
            int submeshCount,
            int boneWeightBytes,
            int blendShapeBytes,
            IEnumerable<int> submeshVertices,
            IEnumerable<int> unadmittedSlots,
            IEnumerable<int> swappedSlots,
            IDictionary<string, MergeValue> slotZeroValues,
            IEnumerable<string> slotZeroLacks,
            IDictionary<string, string> animatedCurveSignatures,
            IDictionary<string, IReadOnlyList<int>> slotsReadingAnimated,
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
            RemainderKey = remainderKey ??
                throw new ArgumentNullException(nameof(remainderKey));
            NonFallbackRemainderKey = nonFallbackRemainderKey ??
                throw new ArgumentNullException(nameof(nonFallbackRemainderKey));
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
            DrawsOneColorPass = drawsOneColorPass;
            MeshInstanceId = meshInstanceId;
            Uv0Dimension = uv0Dimension;
            Uv0Bytes = uv0Bytes;
            VertexCount = vertexCount;
            VertexBytes = vertexBytes;
            IndexCount = indexCount;
            IndexBytes = indexBytes;
            SubmeshCount = submeshCount;
            BoneWeightBytes = boneWeightBytes;
            BlendShapeBytes = blendShapeBytes;
            SubmeshVertices = new ReadOnlyCollection<int>(
                new List<int>(
                    submeshVertices ??
                        throw new ArgumentNullException(
                            nameof(submeshVertices))));
            UnadmittedSlots = new ReadOnlyCollection<int>(
                new List<int>(
                    unadmittedSlots ??
                        throw new ArgumentNullException(
                            nameof(unadmittedSlots))));
            SwappedSlots = new ReadOnlyCollection<int>(
                new List<int>(
                    swappedSlots ??
                        throw new ArgumentNullException(
                            nameof(swappedSlots))));
            SlotZeroValues = new ReadOnlyDictionary<string, MergeValue>(
                new Dictionary<string, MergeValue>(
                    slotZeroValues ??
                        throw new ArgumentNullException(nameof(slotZeroValues)),
                    StringComparer.Ordinal));
            SlotZeroLacks = new ReadOnlyCollection<string>(
                new List<string>(
                    slotZeroLacks ??
                        throw new ArgumentNullException(
                            nameof(slotZeroLacks))));
            AnimatedCurveSignatures = new ReadOnlyDictionary<string, string>(
                new Dictionary<string, string>(
                    animatedCurveSignatures ??
                        throw new ArgumentNullException(nameof(animatedCurveSignatures)),
                    StringComparer.Ordinal));
            var reading = new Dictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
            foreach (var pair in slotsReadingAnimated ??
                     throw new ArgumentNullException(nameof(slotsReadingAnimated)))
            {
                reading.Add(pair.Key, new ReadOnlyCollection<int>(new List<int>(pair.Value)));
            }

            SlotsReadingAnimated = new ReadOnlyDictionary<string, IReadOnlyList<int>>(reading);
            CaptureOrder = captureOrder;
            MaterialInstanceId = materialInstanceId;
            SwapKeys = new ReadOnlyCollection<(string ClipName, float Time, int MaterialInstanceId)>(
                new List<(string ClipName, float Time, int MaterialInstanceId)>(
                    swapKeys ?? Array.Empty<(string, float, int)>()));
            SwapTargets = new ReadOnlyDictionary<int, CapturedMergeUse>(
                new Dictionary<int, CapturedMergeUse>(
                    swapTargets ?? new Dictionary<int, CapturedMergeUse>()));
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

        /// <summary>
        /// The material key under the dead set of the row with every
        /// table property and every texture of the row (with its tiling
        /// and offset) left out: everything a generated group can hold
        /// neither per ID nor through a texture route. It covers saved
        /// values the row does not declare but a VRChat fallback shader
        /// reads, and the override tags. Every use of a generated group
        /// must hold the same key, because the merged material copies
        /// these from its ID 0 use. Spec sections 6.4 and 6.6.
        /// </summary>
        internal string RemainderKey { get; }

        /// <summary>
        /// <see cref="RemainderKey"/> with every VRChat fallback property
        /// name left out too. When only <see cref="RemainderKey"/>
        /// differs between two uses, the difference lies in a
        /// fallback-visible value.
        /// </summary>
        internal string NonFallbackRemainderKey { get; }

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
        internal IReadOnlyList<(string ClipName, float Time, int MaterialInstanceId)> SwapKeys { get; }

        /// <summary>
        /// The evidence of each material of <see cref="SwapKeys"/> that
        /// the merge model admits, captured as if it sat in this slot,
        /// by instance id. A key material outside this map is not
        /// admitted, and its slot is in <see cref="UnadmittedSlots"/>.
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
        internal bool DrawsOneColorPass { get; }

        internal int MeshInstanceId { get; }

        /// <summary>The component count of UV0 on the mesh, or 0 without UV0.</summary>
        internal int Uv0Dimension { get; }

        /// <summary>The bytes of UV0 per vertex, or 0 without UV0.</summary>
        internal int Uv0Bytes { get; }

        /// <summary>The vertex count of the mesh.</summary>
        internal int VertexCount { get; }

        /// <summary>The bytes per vertex of every vertex stream of the mesh together.</summary>
        internal int VertexBytes { get; }

        /// <summary>The index count of every submesh of the mesh together.</summary>
        internal long IndexCount { get; }

        /// <summary>The bytes per index of the mesh: 2 for 16-bit and 4 for 32-bit indices.</summary>
        internal int IndexBytes { get; }

        /// <summary>The submesh count of the mesh.</summary>
        internal int SubmeshCount { get; }

        /// <summary>
        /// An upper bound of the bone weight bytes one copy of a vertex
        /// adds outside the vertex streams, or 0 without bone weights.
        /// Unity keeps four weights and indices per vertex (32 bytes)
        /// and, for more than four bones, a count byte and 8 bytes per
        /// weight. The bound holds both for the most bones any vertex
        /// of the mesh has.
        /// </summary>
        internal int BoneWeightBytes { get; }

        /// <summary>
        /// An upper bound of the blend shape bytes one copy of a vertex
        /// adds: 40 bytes (the vertex index and the position, normal
        /// and tangent deltas) per frame of every blend shape, or 0
        /// without blend shapes.
        /// </summary>
        internal int BlendShapeBytes { get; }

        /// <summary>
        /// The distinct vertex indices the submesh of the use draws,
        /// base vertex applied, ascending. A merge that writes an ID
        /// splits a vertex that submeshes with different IDs share.
        /// Spec section 6.4, mesh sharing.
        /// </summary>
        internal IReadOnlyList<int> SubmeshVertices { get; }

        /// <summary>
        /// The slot indices of the renderer whose material the merge
        /// model does not admit, or that an animation swaps to such a
        /// material, ascending. An empty slot, or a swap to no material,
        /// counts. Such a material may read UV0.zw, so no ID may be
        /// written on the mesh. It is a renderer fact: every use of one
        /// renderer holds the same list. Spec sections 6.8 and 6.9.
        /// </summary>
        internal IReadOnlyList<int> UnadmittedSlots { get; }

        /// <summary>
        /// The slot indices of the renderer that an animation swaps,
        /// ascending. It is a renderer fact: every use of one renderer
        /// holds the same list.
        /// </summary>
        internal IReadOnlyList<int> SwappedSlots { get; }

        /// <summary>
        /// The value that the material in slot 0 of the renderer holds
        /// for each animated property of
        /// <see cref="AnimatedPropertyNames"/> that it declares as a
        /// number. The animator takes the default of such a property
        /// from slot 0 and shows it on every slot whenever no curve
        /// writes it (<see cref="Analysis.PinnedSemantics.DefaultComesFromSlotZero"/>).
        /// It is a renderer fact: every use of one renderer holds the
        /// same values. Spec section 6.7.
        /// </summary>
        internal IReadOnlyDictionary<string, MergeValue> SlotZeroValues { get; }

        /// <summary>
        /// The animated properties of <see cref="AnimatedPropertyNames"/>
        /// that the material in slot 0 does not declare, so their
        /// default is zero
        /// (<see cref="Analysis.PinnedSemantics.SlotZeroWithoutThePropertyGivesZero"/>).
        /// An animated property in neither this list nor
        /// <see cref="SlotZeroValues"/> has a default the capture does
        /// not know, such as one of an empty slot 0 or a tiling and
        /// offset vector. It is a renderer fact.
        /// </summary>
        internal IReadOnlyList<string> SlotZeroLacks { get; }

        /// <summary>
        /// For each animated property of <see cref="AnimatedPropertyNames"/>,
        /// an instance-free text of every <c>material.&lt;property&gt;[.c]</c>
        /// float curve on the renderer's path, clip by clip in the walk
        /// order of the committed graph: the clip position, the
        /// component, the renderer type, the wrap modes and the bits of
        /// every key. Two renderers with equal texts follow the same
        /// animation of the property. It is a renderer fact. Spec
        /// section 6.7.
        /// </summary>
        internal IReadOnlyDictionary<string, string> AnimatedCurveSignatures { get; }

        /// <summary>
        /// For each animated property of <see cref="AnimatedPropertyNames"/>,
        /// the slot indices of the renderer whose material declares it,
        /// ascending, captured or not. A texture uniform counts on every
        /// slot with a material, because its declaration is not read.
        /// It is a renderer fact.
        /// </summary>
        internal IReadOnlyDictionary<string, IReadOnlyList<int>> SlotsReadingAnimated { get; }

        internal int CaptureOrder { get; }
    }
}
