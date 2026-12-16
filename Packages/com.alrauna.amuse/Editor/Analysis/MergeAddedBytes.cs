using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Counts the bytes each group of <see cref="MergeGroupPlanner"/> adds.
    /// </summary>
    internal static class MergeAddedBytes
    {
        /// <summary>The bytes of UV0 per vertex once it holds four floats.</summary>
        private const int WideUv0Bytes = 16;

        /// <summary>
        /// Counts the bytes each group adds. Every group starts with the
        /// bytes of its pages and arrays. On the first renderer of each
        /// mesh, each generated group then adds the vertices its split
        /// copies: each copy carries the widened vertex streams, the
        /// bone weights and the blend shape deltas of the original, as
        /// upper bounds the capture states.
        /// <para>
        /// A vertex is copied once per extra atlas region, then once per
        /// extra ID inside each region (the atlas mesh is built first,
        /// then the ID split runs on it). Submeshes outside atlas groups
        /// share one region, where a vertex that submeshes with k
        /// different IDs share gets k - 1 copies, each counted on the
        /// group whose ID added it. An atlas group counts every region
        /// of its own on a vertex that any other submesh also draws, or
        /// every region but one on a vertex only it draws. When the
        /// renderer's uses do not name every submesh of the mesh, every
        /// vertex counts as also drawn elsewhere. The counts stay upper
        /// bounds for any subset of groups the budget keeps.
        /// </para>
        /// <para>
        /// The fixed cost of the clone goes on every generated group of
        /// the mesh, and the first holds it in its added bytes: UV0
        /// grows to four floats on every vertex, and when the copies
        /// push a mesh with 16-bit indices past 65535 vertices, every
        /// index of the mesh grows by 2 bytes. A clone that several
        /// renderers share counts once. On a mesh of
        /// <paramref name="widenedMeshes"/>, the UV0 widening belongs to
        /// the fixed cost that widens every renderer d4rk might merge,
        /// so the clone counts only the index growth. A part of a shared
        /// group counts the splits on its own renderer, with the IDs of
        /// its group. Its group holds the pages and arrays once. Spec
        /// sections 6.4 and 6.8.
        /// </para>
        /// </summary>
        internal static void CountAddedBytes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<MergeGroupPlanner.Candidate>> groupsOfRenderer,
            HashSet<int> refusedRenderers,
            HashSet<int> widenedMeshes)
        {
            for (var r = 0; r < renderers.Count; r++)
            {
                foreach (var group in groupsOfRenderer[r])
                {
                    group.OwnBytes = group.Shared == null
                        ? group.Verdict?.TextureBytes ?? 0
                        : 0;
                }
            }

            var counted = new HashSet<int>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r) ||
                    !counted.Add(uses[renderers[r][0]].MeshInstanceId))
                {
                    continue;
                }

                var copies = CountSplits(uses, renderers[r], groupsOfRenderer[r]);
                MergeGroupPlanner.Candidate firstGenerated = null;
                var facts = uses[renderers[r][0]];
                var cloneBytes = widenedMeshes.Contains(facts.MeshInstanceId)
                    ? 0
                    : (long)facts.VertexCount * (WideUv0Bytes - facts.Uv0Bytes);
                if (facts.IndexBytes == 2 &&
                    facts.VertexCount + copies >
                        MergeMeshBuilder.MaximumSixteenBitVertexCount)
                {
                    cloneBytes += facts.IndexCount * 2;
                }

                foreach (var group in groupsOfRenderer[r])
                {
                    if (group.Layout == null)
                    {
                        continue;
                    }

                    group.CloneBytes = cloneBytes;
                    if (firstGenerated == null)
                    {
                        group.ChargesClone = true;
                        firstGenerated = group;
                    }
                }
            }
        }

        /// <summary>
        /// Adds the split vertex bytes of each generated group of one
        /// renderer to its own bytes, and returns the copy count.
        /// </summary>
        private static long CountSplits(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            List<MergeGroupPlanner.Candidate> groups)
        {
            var facts = uses[rendererUses[0]];
            var copyBytes = (long)facts.VertexBytes - facts.Uv0Bytes + WideUv0Bytes +
                            facts.BoneWeightBytes + facts.BlendShapeBytes;

            // The submeshes that draw each vertex, for the atlas rule.
            var submeshesOfVertex = new Dictionary<int, List<int>>();
            var named = new HashSet<int>();
            foreach (var index in rendererUses)
            {
                named.Add(uses[index].SubmeshIndex);
                foreach (var vertex in uses[index].SubmeshVertices)
                {
                    if (!submeshesOfVertex.TryGetValue(vertex, out var list))
                    {
                        list = new List<int>();
                        submeshesOfVertex.Add(vertex, list);
                    }

                    list.Add(uses[index].SubmeshIndex);
                }
            }

            var everySubmeshNamed = named.Count == facts.SubmeshCount;
            var idsOutsideAtlas = new Dictionary<int, HashSet<int>>();
            var copies = 0L;
            foreach (var group in groups)
            {
                if (group.Layout == null)
                {
                    continue;
                }

                if (group.Verdict.Atlas == null)
                {
                    for (var position = 0; position < group.Members.Count; position++)
                    {
                        var id = group.IdOf(position);
                        foreach (var vertex in uses[group.Members[position]].SubmeshVertices)
                        {
                            if (!idsOutsideAtlas.TryGetValue(vertex, out var ids))
                            {
                                ids = new HashSet<int>();
                                idsOutsideAtlas.Add(vertex, ids);
                            }

                            if (ids.Add(id) && ids.Count > 1)
                            {
                                group.OwnBytes += copyBytes;
                                copies++;
                            }
                        }
                    }

                    continue;
                }

                var ownSubmeshes = new HashSet<int>();
                var idsOfRegion = new Dictionary<int, Dictionary<int, HashSet<int>>>();
                for (var position = 0; position < group.Members.Count; position++)
                {
                    var id = group.IdOf(position);
                    var use = uses[group.Members[position]];
                    ownSubmeshes.Add(use.SubmeshIndex);
                    var region = group.Verdict.PlacementOfMember[id];
                    foreach (var vertex in use.SubmeshVertices)
                    {
                        if (!idsOfRegion.TryGetValue(vertex, out var regions))
                        {
                            regions = new Dictionary<int, HashSet<int>>();
                            idsOfRegion.Add(vertex, regions);
                        }

                        if (!regions.TryGetValue(region, out var ids))
                        {
                            ids = new HashSet<int>();
                            regions.Add(region, ids);
                        }

                        ids.Add(id);
                    }
                }

                foreach (var pair in idsOfRegion)
                {
                    var drawnElsewhere = !everySubmeshNamed;
                    foreach (var submesh in submeshesOfVertex[pair.Key])
                    {
                        drawnElsewhere |= !ownSubmeshes.Contains(submesh);
                    }

                    var vertexCopies = (long)pair.Value.Count - (drawnElsewhere ? 0 : 1);
                    foreach (var ids in pair.Value.Values)
                    {
                        vertexCopies += ids.Count - 1;
                    }

                    group.OwnBytes += vertexCopies * copyBytes;
                    copies += vertexCopies;
                }
            }

            return copies;
        }
    }
}
