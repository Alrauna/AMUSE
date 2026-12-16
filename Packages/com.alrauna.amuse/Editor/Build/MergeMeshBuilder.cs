using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Builds the within-renderer merge mesh: a clone of the source
    /// whose submeshes concatenate the index ranges of each group, in
    /// original submesh order. The clone keeps every vertex attribute,
    /// blend shape, bind pose and bone weight, because it starts as a
    /// full copy and only its index layout changes. The source mesh
    /// never changes. Spec section 6.8.
    /// <para>
    /// The layout follows the characterized clone recipe of alpha
    /// separation: every index range and bound is read before the
    /// submesh count changes, the indices are written without a bounds
    /// recalculation, then each submesh gets the union of the bounds
    /// of its members and the mesh gets its source bounds back.
    /// </para>
    /// </summary>
    internal static class MergeMeshBuilder
    {
        /// <summary>The name suffix of every merge mesh.</summary>
        private const string NameSuffix = " (AMUSE merge)";

        /// <summary>
        /// Builds the clone. Each entry of
        /// <paramref name="submeshGroups"/> becomes one output submesh,
        /// in list order. Together the groups name every source submesh
        /// exactly once. A group of one submesh keeps its source
        /// topology, so a lines or points submesh that no group joins
        /// stays as it was. A group of two or more must draw triangles,
        /// because the capture refuses every other slot. With
        /// <paramref name="idOfSubmesh"/> null the clone keeps UV0 as
        /// it was and writes no material ID.
        /// </summary>
        internal static Mesh Build(
            Mesh source,
            IReadOnlyList<IReadOnlyList<int>> submeshGroups,
            IReadOnlyList<int> idOfSubmesh)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (submeshGroups == null)
            {
                throw new ArgumentNullException(nameof(submeshGroups));
            }

            if (idOfSubmesh != null)
            {
                throw new NotSupportedException(
                    "The merge mesh builder writes no material ID yet.");
            }

            var sourceCount = source.subMeshCount;
            var ordered = OrderedGroups(submeshGroups, sourceCount);

            var clone = UnityEngine.Object.Instantiate(source);
            try
            {
                var meshBounds = clone.bounds;
                var sourceIndices = new int[sourceCount][];
                var sourceBounds = new Bounds[sourceCount];
                var sourceTopology = new MeshTopology[sourceCount];
                for (var submesh = 0; submesh < sourceCount; submesh++)
                {
                    sourceIndices[submesh] = clone.GetIndices(submesh);
                    sourceBounds[submesh] = clone.GetSubMesh(submesh).bounds;
                    sourceTopology[submesh] = clone.GetTopology(submesh);
                }

                foreach (var members in ordered)
                {
                    if (members.Length < 2)
                    {
                        continue;
                    }

                    foreach (var member in members)
                    {
                        if (sourceTopology[member] != MeshTopology.Triangles)
                        {
                            throw new ArgumentException(
                                "Submesh " + member + " of a merge group" +
                                " does not draw triangles.",
                                nameof(submeshGroups));
                        }
                    }
                }

                clone.subMeshCount = ordered.Count;
                var outputBounds = new Bounds[ordered.Count];
                for (var output = 0; output < ordered.Count; output++)
                {
                    var members = ordered[output];
                    var length = 0;
                    foreach (var member in members)
                    {
                        length += sourceIndices[member].Length;
                    }

                    var indices = new int[length];
                    var start = 0;
                    var bounds = sourceBounds[members[0]];
                    foreach (var member in members)
                    {
                        Array.Copy(
                            sourceIndices[member], 0,
                            indices, start,
                            sourceIndices[member].Length);
                        start += sourceIndices[member].Length;
                        bounds.Encapsulate(sourceBounds[member]);
                    }

                    clone.SetIndices(
                        indices,
                        sourceTopology[members[0]],
                        output,
                        calculateBounds: false);
                    outputBounds[output] = bounds;
                }

                for (var output = 0; output < ordered.Count; output++)
                {
                    var descriptor = clone.GetSubMesh(output);
                    descriptor.bounds = outputBounds[output];
                    clone.SetSubMesh(
                        output,
                        descriptor,
                        MeshUpdateFlags.DontRecalculateBounds);
                }

                clone.bounds = meshBounds;
                clone.name = source.name + NameSuffix;
                return clone;
            }
            catch
            {
                // A half built clone must not leak.
                UnityEngine.Object.DestroyImmediate(clone);
                throw;
            }
        }

        /// <summary>
        /// The groups with their members in ascending submesh order. It
        /// throws when the groups miss a source submesh, name one twice,
        /// name one out of range, or hold an empty group.
        /// </summary>
        private static List<int[]> OrderedGroups(
            IReadOnlyList<IReadOnlyList<int>> submeshGroups,
            int sourceCount)
        {
            var seen = new bool[sourceCount];
            var seenCount = 0;
            var ordered = new List<int[]>(submeshGroups.Count);
            foreach (var group in submeshGroups)
            {
                if (group == null || group.Count == 0)
                {
                    throw new ArgumentException(
                        "A submesh group is empty.", nameof(submeshGroups));
                }

                var members = new int[group.Count];
                for (var index = 0; index < group.Count; index++)
                {
                    var submesh = group[index];
                    if (submesh < 0 || submesh >= sourceCount || seen[submesh])
                    {
                        throw new ArgumentException(
                            "Submesh " + submesh + " is out of range or" +
                            " named twice.",
                            nameof(submeshGroups));
                    }

                    seen[submesh] = true;
                    seenCount++;
                    members[index] = submesh;
                }

                Array.Sort(members);
                ordered.Add(members);
            }

            if (seenCount != sourceCount)
            {
                throw new ArgumentException(
                    "The submesh groups miss a submesh of the source mesh.",
                    nameof(submeshGroups));
            }

            return ordered;
        }
    }
}
