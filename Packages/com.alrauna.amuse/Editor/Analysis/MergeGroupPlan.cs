using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// One planned merge group: its mode, its stage, its shader row,
    /// its uses with their IDs, its table layout, the route of each
    /// texture and the bytes it adds. Use indices point into the use
    /// list the planner read. The plan holds no live Unity reference.
    /// Spec sections 6.2 to 6.4, 6.6 and 6.10.
    /// </summary>
    internal sealed class MergeGroupPlan
    {
        internal MergeGroupPlan(
            MergeGroupMode mode,
            MergeStage stage,
            string shaderRowName,
            IEnumerable<int> useIndices,
            IDictionary<int, int> idOfUse,
            MergeTableLayout layout,
            IEnumerable<(string Property, MergeTextureRoute Route)>
                textureRoutes,
            AtlasGroupPlan atlasPlan,
            IEnumerable<CapturedAtlasUse> atlasUses,
            long textureBytes,
            long ownBytes,
            IEnumerable<(string Key, long Bytes)> fixedCosts,
            IEnumerable<string> chargedCosts,
            IEnumerable<(int MeshInstanceId, int FirstSubmesh)> meshParts,
            int firstCaptureOrder,
            IEnumerable<(int Use, int Head)> placementDependencies = null,
            SwapTupleGroup tuples = null)
        {
            Mode = mode;
            Stage = stage;
            ShaderRowName = shaderRowName ??
                throw new ArgumentNullException(nameof(shaderRowName));
            UseIndices = new ReadOnlyCollection<int>(
                new List<int>(
                    useIndices ??
                        throw new ArgumentNullException(nameof(useIndices))));
            IdOfUse = new ReadOnlyDictionary<int, int>(
                new Dictionary<int, int>(
                    idOfUse ??
                        throw new ArgumentNullException(nameof(idOfUse))));
            Layout = layout;
            TextureRoutes =
                new ReadOnlyCollection<(string Property, MergeTextureRoute Route)>(
                    new List<(string Property, MergeTextureRoute Route)>(
                        textureRoutes ??
                            throw new ArgumentNullException(
                                nameof(textureRoutes))));
            AtlasPlan = atlasPlan;
            AtlasUses = new ReadOnlyCollection<CapturedAtlasUse>(
                new List<CapturedAtlasUse>(
                    atlasUses ??
                        throw new ArgumentNullException(nameof(atlasUses))));
            if ((atlasPlan == null) != (AtlasUses.Count == 0))
            {
                throw new ArgumentException(
                    "An atlas plan comes with its atlas uses, and only" +
                    " with them.",
                    nameof(atlasUses));
            }

            if (textureBytes < 0 || ownBytes < textureBytes)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(ownBytes), "A group adds no negative bytes.");
            }

            var costs = new List<(string Key, long Bytes)>(
                fixedCosts ?? throw new ArgumentNullException(nameof(fixedCosts)));
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var cost in costs)
            {
                if (cost.Key == null || cost.Bytes <= 0 || !keys.Add(cost.Key))
                {
                    throw new ArgumentException(
                        "A fixed cost has a unique key and adds bytes.",
                        nameof(fixedCosts));
                }
            }

            var charged = new List<string>(
                chargedCosts ?? throw new ArgumentNullException(nameof(chargedCosts)));
            foreach (var key in charged)
            {
                if (!keys.Contains(key))
                {
                    throw new ArgumentException(
                        "A group holds only fixed costs it needs.",
                        nameof(chargedCosts));
                }
            }

            MeshParts = new ReadOnlyCollection<(int MeshInstanceId, int FirstSubmesh)>(
                new List<(int MeshInstanceId, int FirstSubmesh)>(
                    meshParts ?? throw new ArgumentNullException(nameof(meshParts))));
            if (MeshParts.Count == 0)
            {
                throw new ArgumentException(
                    "A group draws at least one mesh.", nameof(meshParts));
            }

            TextureBytes = textureBytes;
            OwnBytes = ownBytes;
            FixedCosts = new ReadOnlyCollection<(string Key, long Bytes)>(costs);
            ChargedCosts = new ReadOnlyCollection<string>(charged);
            FirstCaptureOrder = firstCaptureOrder;
            PlacementDependencies = new ReadOnlyCollection<(int Use, int Head)>(
                new List<(int Use, int Head)>(
                    placementDependencies ?? new (int Use, int Head)[0]));
            Tuples = tuples;
            if (tuples != null &&
                (mode != MergeGroupMode.WithinRenderer ||
                 tuples.Refusal != Build.MergeUseRefusal.None ||
                 !SameIndices(tuples.UseIndices, UseIndices)))
            {
                throw new ArgumentException(
                    "A swap group lies inside one renderer and holds exactly the uses of its group.",
                    nameof(tuples));
            }
        }

        private static bool SameIndices(IReadOnlyList<int> left, IReadOnlyList<int> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var index = 0; index < left.Count; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// The tuples of a swap group, or null for a group whose uses do
        /// not swap. A swap group draws one material per tuple, all on
        /// the group's one shader and layout, and its merged slot swaps
        /// between them (spec section 6.9, tuple route).
        /// </summary>
        internal SwapTupleGroup Tuples { get; }

        /// <summary>
        /// The slots whose move this shared group relies on to keep the
        /// draw order once d4rk merges its renderers. Each entry is a
        /// use outside the group that another shared group moves ahead,
        /// with the first use of that group. The group forms only while
        /// each such use joins a kept group (spec section 6.4).
        /// </summary>
        internal IReadOnlyList<(int Use, int Head)> PlacementDependencies { get; }

        /// <summary>
        /// The key of the fixed cost of the clone of one source mesh.
        /// Every group that needs the clone names it, and the build
        /// adds it once.
        /// </summary>
        internal static string CloneCostKey(int meshInstanceId)
        {
            return "mesh " + meshInstanceId.ToString(CultureInfo.InvariantCulture);
        }

        internal MergeGroupMode Mode { get; }

        internal MergeStage Stage { get; }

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
        /// The material ID of each use. Every use of a canonical group
        /// has ID 0, because the group draws one unchanged material.
        /// Each use of a generated group has its own ID, its position
        /// in <see cref="UseIndices"/>, unique across every renderer of
        /// the group.
        /// </summary>
        internal IReadOnlyDictionary<int, int> IdOfUse { get; }

        /// <summary>The per-ID table layout, or null in a canonical group.</summary>
        internal MergeTableLayout Layout { get; }

        /// <summary>
        /// How each texture property reaches every ID, for every texture
        /// that does not stay bound as it was, sorted by property. It is
        /// empty in a canonical group, and in a generated group whose
        /// textures are equal across its IDs.
        /// </summary>
        internal IReadOnlyList<(string Property, MergeTextureRoute Route)>
            TextureRoutes { get; }

        /// <summary>
        /// The atlas pages of the group, or null when no texture takes
        /// the atlas route. The plan holds one main page. Its use
        /// indices point into <see cref="AtlasUses"/>.
        /// </summary>
        internal AtlasGroupPlan AtlasPlan { get; }

        /// <summary>
        /// The atlas evidence of each use of the group, in capture
        /// order, as the atlas placement planner read it. It is empty
        /// without an atlas plan.
        /// </summary>
        internal IReadOnlyList<CapturedAtlasUse> AtlasUses { get; }

        /// <summary>
        /// The bytes of the pages, arrays and table textures of the
        /// group: its one table, or one table per tuple in a swap group.
        /// No texture keeps a CPU copy, so each counts once.
        /// <see cref="OwnBytes"/> holds them. Their sources count as
        /// retained, as in the atlas budget, because proof that a source
        /// has no other reference is not available.
        /// </summary>
        internal long TextureBytes { get; }

        /// <summary>
        /// The bytes the group adds by itself: <see cref="TextureBytes"/>,
        /// and the vertices its IDs and atlas regions split, each with
        /// its widened UV0, bone weights and blend shape deltas.
        /// </summary>
        internal long OwnBytes { get; }

        /// <summary>
        /// The fixed costs the group needs, each added once by the
        /// build however many groups need it: the clone of each mesh
        /// it writes, where UV0 grows to four floats on every vertex and
        /// the index buffer grows when splits pass the 16-bit limit, and
        /// the UV0 widening of every renderer d4rk might merge (spec
        /// section 6.8).
        /// </summary>
        internal IReadOnlyList<(string Key, long Bytes)> FixedCosts { get; }

        /// <summary>
        /// The keys of <see cref="FixedCosts"/> that
        /// <see cref="AddedBytes"/> holds. One group per key holds it.
        /// </summary>
        internal IReadOnlyList<string> ChargedCosts { get; }

        /// <summary>
        /// The source mesh and the first merged submesh of each renderer
        /// part of the group. Groups with an equal part draw one clone.
        /// </summary>
        internal IReadOnlyList<(int MeshInstanceId, int FirstSubmesh)> MeshParts { get; }

        /// <summary>The capture order of the first use, for a stable order.</summary>
        internal int FirstCaptureOrder { get; }

        /// <summary>The sum of every fixed cost the group needs.</summary>
        internal long FixedBytes
        {
            get
            {
                long sum = 0;
                foreach (var cost in FixedCosts)
                {
                    sum += cost.Bytes;
                }

                return sum;
            }
        }

        /// <summary>
        /// The bytes the group adds against the Extra Memory budget:
        /// <see cref="OwnBytes"/>, plus each fixed cost it holds.
        /// </summary>
        internal long AddedBytes
        {
            get
            {
                var sum = OwnBytes;
                foreach (var cost in FixedCosts)
                {
                    if (MergeGroupPlanner.Contains(ChargedCosts, cost.Key))
                    {
                        sum += cost.Bytes;
                    }
                }

                return sum;
            }
        }

        /// <summary>The bytes of the fixed cost with this key, or 0.</summary>
        internal long FixedCostOf(string key)
        {
            foreach (var cost in FixedCosts)
            {
                if (string.Equals(cost.Key, key, StringComparison.Ordinal))
                {
                    return cost.Bytes;
                }
            }

            return 0;
        }

        /// <summary>
        /// The same group with other holders of its fixed costs.
        /// </summary>
        internal MergeGroupPlan WithChargedCosts(IEnumerable<string> chargedCosts)
        {
            return new MergeGroupPlan(
                Mode,
                Stage,
                ShaderRowName,
                UseIndices,
                new Dictionary<int, int>(IdOfUse),
                Layout,
                TextureRoutes,
                AtlasPlan,
                AtlasUses,
                TextureBytes,
                OwnBytes,
                FixedCosts,
                chargedCosts,
                MeshParts,
                FirstCaptureOrder,
                PlacementDependencies,
                Tuples);
        }
    }
}
