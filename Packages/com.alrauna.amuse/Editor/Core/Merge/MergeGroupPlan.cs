using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>A group sharing an existing material, or one existing material per swap tuple.</summary>
    internal sealed class MergeGroupPlan
    {
        internal MergeGroupPlan(
            MergeGroupMode mode,
            string shaderRowName,
            IEnumerable<int> useIndices,
            IEnumerable<(int MeshInstanceId, int FirstSubmesh)> meshParts,
            int firstCaptureOrder,
            IEnumerable<(int Use, int Head)> placementDependencies = null,
            SwapTupleGroup tuples = null)
        {
            Mode = mode;
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            UseIndices = new ReadOnlyCollection<int>(
                new List<int>(
                    useIndices ??
                        throw new ArgumentNullException(nameof(useIndices))));
            MeshParts = new ReadOnlyCollection<(int MeshInstanceId, int FirstSubmesh)>(
                new List<(int MeshInstanceId, int FirstSubmesh)>(
                    meshParts ?? throw new ArgumentNullException(nameof(meshParts))));
            if (MeshParts.Count == 0)
            {
                throw new ArgumentException(
                    "A group draws at least one mesh.", nameof(meshParts));
            }

            FirstCaptureOrder = firstCaptureOrder;
            PlacementDependencies = new ReadOnlyCollection<(int Use, int Head)>(
                new List<(int Use, int Head)>(
                    placementDependencies ?? Array.Empty<(int Use, int Head)>()));
            Tuples = tuples;
            if (tuples != null &&
                (mode != MergeGroupMode.WithinRenderer ||
                 tuples.Refusal != MergeUseRefusal.None ||
                 !tuples.UseIndices.SequenceEqual(UseIndices)))
            {
                throw new ArgumentException(
                    "A swap group lies inside one renderer and holds exactly the uses of its group.",
                    nameof(tuples));
            }
        }

        /// <summary>Null for an unswapped group.</summary>
        internal SwapTupleGroup Tuples { get; }

        /// <summary>
        /// The slots whose move this shared group relies on to keep the
        /// draw order once d4rk merges its renderers. Each entry is a
        /// use outside the group that another shared group moves ahead,
        /// with the first use of that group. The group forms only while
        /// each such use joins a kept group (spec section 6.4).
        /// </summary>
        internal IReadOnlyList<(int Use, int Head)> PlacementDependencies { get; }

        internal MergeGroupMode Mode { get; }

        /// <summary>The name of the admitted shader row of every use.</summary>
        internal string ShaderRowName { get; }

        /// <summary>
        /// The uses of the group. A within-renderer group lists them in
        /// submesh order. A shared group lists them renderer by
        /// renderer, in the d4rk merge order of the predicted group,
        /// each renderer in submesh order.
        /// </summary>
        internal IReadOnlyList<int> UseIndices { get; }

        /// <summary>
        /// The source mesh and the first merged submesh of each renderer
        /// part of the group. Groups with an equal part draw one clone.
        /// </summary>
        internal IReadOnlyList<(int MeshInstanceId, int FirstSubmesh)> MeshParts { get; }

        /// <summary>The capture order of the first use, for a stable order.</summary>
        internal int FirstCaptureOrder { get; }

        /// <summary>Exact grouping reuses existing materials and adds no vertex or texture data.</summary>
        internal long AddedBytes => 0;
    }
}
