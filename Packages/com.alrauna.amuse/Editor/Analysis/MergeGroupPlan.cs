using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// One planned merge group: its mode, its stage, its shader row,
    /// its uses with their IDs, its table layout, the route of each
    /// texture and the bytes it adds. Use indices point into the use
    /// list the planner read. The plan holds no live Unity reference.
    /// Spec sections 6.2 to 6.4.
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
            long addedBytes)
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
            AddedBytes = addedBytes;
        }

        internal MergeGroupMode Mode { get; }

        internal MergeStage Stage { get; }

        /// <summary>The name of the admitted shader row of every use.</summary>
        internal string ShaderRowName { get; }

        /// <summary>The uses of the group, in submesh order.</summary>
        internal IReadOnlyList<int> UseIndices { get; }

        /// <summary>
        /// The material ID of each use. Every use of a canonical group
        /// has ID 0, because the group draws one unchanged material.
        /// Each use of a generated group has its own ID, its position
        /// in <see cref="UseIndices"/>.
        /// </summary>
        internal IReadOnlyDictionary<int, int> IdOfUse { get; }

        /// <summary>The per-ID table layout, or null in a canonical group.</summary>
        internal MergeTableLayout Layout { get; }

        /// <summary>
        /// How each texture property reaches every ID, for every texture
        /// that does not stay bound as it was. It is empty in a
        /// canonical group, and in a generated group whose textures
        /// are equal across its IDs.
        /// </summary>
        internal IReadOnlyList<(string Property, MergeTextureRoute Route)>
            TextureRoutes { get; }

        /// <summary>
        /// The bytes the group adds against the Extra Memory budget:
        /// the vertex buffer growth of its clone.
        /// </summary>
        internal long AddedBytes { get; }
    }
}
