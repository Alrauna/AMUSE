using System;
using System.Collections.Generic;
using Unity.Collections;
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
        /// The most vertices a mesh with 16-bit indices can name. A
        /// split past it switches the clone to 32-bit indices.
        /// </summary>
        internal const int MaximumSixteenBitVertexCount = 65535;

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
        /// <para>
        /// Otherwise <paramref name="idOfSubmesh"/> holds one entry per
        /// source submesh: the material ID its triangles draw with, or
        /// -1 when the submesh draws with a material that reads no ID.
        /// UV0 becomes four floats, and every vertex gets
        /// <c>uv0.zw = (id, 0)</c>. A vertex that submeshes with k
        /// different IDs share is split into k vertices: the original
        /// keeps the ID of the first such submesh, and one copy per
        /// other ID is appended in the order the submeshes reach it,
        /// with every attribute, bone weight and blend shape delta of
        /// the original. A vertex
        /// that only -1 submeshes draw gets ID 0. The source must have
        /// a two-component UV0, because a wider one may hold data
        /// (spec section 6.8). When the copies take the clone past
        /// <see cref="MaximumSixteenBitVertexCount"/> vertices, the clone
        /// switches from 16-bit to 32-bit indices.
        /// </para>
        /// <para>
        /// With <paramref name="padUv0"/> and no IDs, UV0 becomes four
        /// floats and every vertex gets <c>uv0.zw = (0, 1)</c>, the
        /// values the input assembler supplies for a missing component,
        /// so no material reads a change. d4rk merges only renderers
        /// whose UV0 uses zw alike, so a renderer d4rk might merge gets
        /// this padding when another one gets IDs (spec section 6.8).
        /// Padding also needs a two-component UV0.
        /// </para>
        /// </summary>
        internal static Mesh Build(
            Mesh source,
            IReadOnlyList<IReadOnlyList<int>> submeshGroups,
            IReadOnlyList<int> idOfSubmesh,
            bool padUv0 = false)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (submeshGroups == null)
            {
                throw new ArgumentNullException(nameof(submeshGroups));
            }

            if (idOfSubmesh != null && padUv0)
            {
                throw new ArgumentException(
                    "A clone carries IDs or padding, not both.", nameof(padUv0));
            }

            if (idOfSubmesh != null && idOfSubmesh.Count != source.subMeshCount)
            {
                throw new ArgumentException(
                    "The IDs name " + idOfSubmesh.Count + " submeshes," +
                    " and the source mesh has " + source.subMeshCount + ".",
                    nameof(idOfSubmesh));
            }

            if ((idOfSubmesh != null || padUv0) &&
                (!source.HasVertexAttribute(VertexAttribute.TexCoord0) ||
                 source.GetVertexAttributeDimension(VertexAttribute.TexCoord0) != 2))
            {
                throw new ArgumentException(
                    "A material ID or its padding needs a source mesh whose" +
                    " UV0 has two components.",
                    nameof(source));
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

                if (idOfSubmesh != null)
                {
                    WriteIds(source, clone, sourceIndices, sourceTopology, idOfSubmesh);
                }

                if (padUv0)
                {
                    var uvs = new List<Vector4>(clone.vertexCount);
                    clone.GetUVs(0, uvs);
                    for (var vertex = 0; vertex < uvs.Count; vertex++)
                    {
                        uvs[vertex] = new Vector4(uvs[vertex].x, uvs[vertex].y, 0f, 1f);
                    }

                    clone.SetUVs(0, uvs);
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
        /// Writes the ID of each vertex into UV0.zw of the clone and
        /// splits every vertex that submeshes with different IDs share.
        /// The index arrays of <paramref name="sourceIndices"/> change in
        /// place to name the copies.
        /// </summary>
        private static void WriteIds(
            Mesh source,
            Mesh clone,
            int[][] sourceIndices,
            MeshTopology[] sourceTopology,
            IReadOnlyList<int> idOfSubmesh)
        {
            var vertexCount = clone.vertexCount;
            var idOfVertex = new int[vertexCount];
            for (var vertex = 0; vertex < vertexCount; vertex++)
            {
                idOfVertex[vertex] = -1;
            }

            var copyOf = new Dictionary<(int Vertex, int Id), int>();
            var copies = new List<(int Vertex, int Id)>();
            for (var submesh = 0; submesh < sourceIndices.Length; submesh++)
            {
                var id = idOfSubmesh[submesh];
                if (id < 0)
                {
                    continue;
                }

                if (sourceTopology[submesh] != MeshTopology.Triangles)
                {
                    throw new ArgumentException(
                        "Submesh " + submesh + " has an ID but does not" +
                        " draw triangles.",
                        nameof(idOfSubmesh));
                }

                var indices = sourceIndices[submesh];
                for (var position = 0; position < indices.Length; position++)
                {
                    var vertex = indices[position];
                    if (idOfVertex[vertex] < 0)
                    {
                        idOfVertex[vertex] = id;
                        continue;
                    }

                    if (idOfVertex[vertex] == id)
                    {
                        continue;
                    }

                    if (!copyOf.TryGetValue((vertex, id), out var copy))
                    {
                        copy = vertexCount + copies.Count;
                        copyOf.Add((vertex, id), copy);
                        copies.Add((vertex, id));
                    }

                    indices[position] = copy;
                }
            }

            if (copies.Count > 0)
            {
                // The copies take indices past the source vertices, so a
                // 16-bit index buffer that cannot name them grows first.
                if (vertexCount + copies.Count > MaximumSixteenBitVertexCount &&
                    clone.indexFormat == IndexFormat.UInt16)
                {
                    clone.indexFormat = IndexFormat.UInt32;
                }

                AppendCopies(source, clone, copies);
            }

            var uvs = new List<Vector4>(vertexCount + copies.Count);
            clone.GetUVs(0, uvs);
            for (var vertex = 0; vertex < vertexCount; vertex++)
            {
                var uv = uvs[vertex];
                uvs[vertex] = new Vector4(
                    uv.x, uv.y, Math.Max(idOfVertex[vertex], 0), 0f);
            }

            for (var copy = 0; copy < copies.Count; copy++)
            {
                var uv = uvs[vertexCount + copy];
                uvs[vertexCount + copy] =
                    new Vector4(uv.x, uv.y, copies[copy].Id, 0f);
            }

            clone.SetUVs(0, uvs);
        }

        /// <summary>
        /// Appends one copy of each listed source vertex to the clone:
        /// byte for byte in every vertex stream, with its bone weights
        /// and its delta in every blend shape frame. The vertex layout
        /// stays as it was. The index buffers name only original
        /// vertices at this point, so they stay valid.
        /// </summary>
        private static void AppendCopies(
            Mesh source,
            Mesh clone,
            List<(int Vertex, int Id)> copies)
        {
            var vertexCount = source.vertexCount;
            var total = vertexCount + copies.Count;
            var streams = new byte[source.vertexBufferCount][];
            using (var meshData = Mesh.AcquireReadOnlyMeshData(source))
            {
                for (var stream = 0; stream < streams.Length; stream++)
                {
                    var stride = source.GetVertexBufferStride(stream);
                    if (stride == 0)
                    {
                        continue;
                    }

                    var bytes = new byte[total * stride];
                    NativeArray<byte>.Copy(
                        meshData[0].GetVertexData<byte>(stream),
                        0, bytes, 0, vertexCount * stride);
                    for (var copy = 0; copy < copies.Count; copy++)
                    {
                        Buffer.BlockCopy(
                            bytes, copies[copy].Vertex * stride,
                            bytes, (vertexCount + copy) * stride,
                            stride);
                    }

                    streams[stream] = bytes;
                }
            }

            var bonesPerVertex = source.GetBonesPerVertex().ToArray();
            var weights = source.GetAllBoneWeights().ToArray();
            var shapes = BlendShapesOf(source, copies);

            clone.ClearBlendShapes();
            const MeshUpdateFlags flags =
                MeshUpdateFlags.DontRecalculateBounds |
                MeshUpdateFlags.DontValidateIndices;
            clone.SetVertexBufferParams(total, source.GetVertexAttributes());
            for (var stream = 0; stream < streams.Length; stream++)
            {
                if (streams[stream] != null)
                {
                    clone.SetVertexBufferData(
                        streams[stream], 0, 0, streams[stream].Length, stream, flags);
                }
            }

            if (bonesPerVertex.Length > 0)
            {
                SetBoneWeights(clone, bonesPerVertex, weights, copies);
            }

            foreach (var (name, frames) in shapes)
            {
                foreach (var (weight, positions, normals, tangents) in frames)
                {
                    clone.AddBlendShapeFrame(name, weight, positions, normals, tangents);
                }
            }
        }

        private static void SetBoneWeights(
            Mesh clone,
            byte[] bonesPerVertex,
            BoneWeight1[] weights,
            List<(int Vertex, int Id)> copies)
        {
            var vertexCount = bonesPerVertex.Length;
            var start = new int[vertexCount];
            for (var vertex = 1; vertex < vertexCount; vertex++)
            {
                start[vertex] = start[vertex - 1] + bonesPerVertex[vertex - 1];
            }

            var extraWeights = 0;
            foreach (var copy in copies)
            {
                extraWeights += bonesPerVertex[copy.Vertex];
            }

            var newBones = new byte[vertexCount + copies.Count];
            var newWeights = new BoneWeight1[weights.Length + extraWeights];
            Array.Copy(bonesPerVertex, newBones, vertexCount);
            Array.Copy(weights, newWeights, weights.Length);
            var next = weights.Length;
            for (var copy = 0; copy < copies.Count; copy++)
            {
                var vertex = copies[copy].Vertex;
                newBones[vertexCount + copy] = bonesPerVertex[vertex];
                for (var bone = 0; bone < bonesPerVertex[vertex]; bone++)
                {
                    newWeights[next++] = weights[start[vertex] + bone];
                }
            }

            using (var bones = new NativeArray<byte>(newBones, Allocator.Temp))
            using (var boneWeights = new NativeArray<BoneWeight1>(
                newWeights, Allocator.Temp))
            {
                clone.SetBoneWeights(bones, boneWeights);
            }
        }

        /// <summary>
        /// Every blend shape of the source with its frames, each delta
        /// array grown by the deltas of the copied vertices.
        /// </summary>
        private static List<(string Name,
                List<(float Weight, Vector3[] Positions, Vector3[] Normals, Vector3[] Tangents)> Frames)>
            BlendShapesOf(Mesh source, List<(int Vertex, int Id)> copies)
        {
            var vertexCount = source.vertexCount;
            var total = vertexCount + copies.Count;
            var shapes =
                new List<(string,
                    List<(float, Vector3[], Vector3[], Vector3[])>)>();
            for (var shape = 0; shape < source.blendShapeCount; shape++)
            {
                var frames = new List<(float, Vector3[], Vector3[], Vector3[])>();
                for (var frame = 0;
                    frame < source.GetBlendShapeFrameCount(shape);
                    frame++)
                {
                    var positions = new Vector3[vertexCount];
                    var normals = new Vector3[vertexCount];
                    var tangents = new Vector3[vertexCount];
                    source.GetBlendShapeFrameVertices(
                        shape, frame, positions, normals, tangents);
                    frames.Add((
                        source.GetBlendShapeFrameWeight(shape, frame),
                        Grown(positions, total, copies),
                        Grown(normals, total, copies),
                        Grown(tangents, total, copies)));
                }

                shapes.Add((source.GetBlendShapeName(shape), frames));
            }

            return shapes;
        }

        private static Vector3[] Grown(
            Vector3[] deltas, int total, List<(int Vertex, int Id)> copies)
        {
            var grown = new Vector3[total];
            Array.Copy(deltas, grown, deltas.Length);
            for (var copy = 0; copy < copies.Count; copy++)
            {
                grown[deltas.Length + copy] = deltas[copies[copy].Vertex];
            }

            return grown;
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
