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
    }
}
