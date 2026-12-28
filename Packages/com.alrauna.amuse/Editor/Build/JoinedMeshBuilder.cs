using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Host;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class JoinedMeshBuilder
    {
        internal static Mesh Build(RendererBatch batch, IReadOnlyDictionary<Renderer, AtlasRendererOutput> sources,
            out Transform[] bones, out float[] shapeWeights)
        {
            var renderers = batch.Renderers.ToArray();
            var meshes = renderers.Select(r => sources[r].NewMesh ?? sources[r].Mesh).ToArray();
            var starts = new Dictionary<Renderer, int>();
            int vertices = 0;
            var bounds = meshes[0].bounds;
            for (int i = 0; i < meshes.Length; ++i)
            {
                starts.Add(renderers[i], vertices);
                vertices = checked(vertices + meshes[i].vertexCount);
                bounds.Encapsulate(meshes[i].bounds);
            }
            if (vertices > batch.Vertices) throw new InvalidOperationException("The joined vertex bound changed.");
            var layout = meshes[0].GetVertexAttributes();
            for (int i = 0; i < layout.Length; i++)
            {
                if (layout[i].attribute != VertexAttribute.TexCoord0) continue;
                if (meshes.Any(m => m.GetVertexAttributeFormat(VertexAttribute.TexCoord0) == VertexAttributeFormat.Float32))
                    layout[i].format = VertexAttributeFormat.Float32;
                layout[i].dimension = meshes.Max(m => m.GetVertexAttributeDimension(VertexAttribute.TexCoord0));
            }
            var result = new Mesh { name = "AMUSE joined mesh" };
            var writable = Mesh.AllocateWritableMeshData(1);
            bool applied = false;
            try
            {
                var target = writable[0];
                target.SetVertexBufferParams(vertices, layout);
                for (int i = 0; i < meshes.Length; i++)
                {
                    using var data = Mesh.AcquireReadOnlyMeshData(meshes[i]);
                    CopyVertices(data[0], target, starts[renderers[i]], meshes[i].GetVertexAttributes(), layout);
                }
                int count = checked((int)batch.Plan.Members.Sum(m => m.Indices));
                bool wide = MeshIndexLimits.Requires32BitIndices(vertices);
                target.SetIndexBufferParams(count, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
                var u32 = wide ? target.GetIndexData<uint>() : default;
                var u16 = wide ? default : target.GetIndexData<ushort>();
                int next = 0;
                var descriptors = new SubMeshDescriptor[batch.Groups.Count];
                for (int s = 0; s < batch.Groups.Count; ++s)
                {
                    int start = next, min = int.MaxValue, max = -1;
                    Bounds range = default;
                    foreach (int order in batch.Groups[s])
                    {
                        var slot = batch.Slots[order];
                        var source = sources[slot.Renderer];
                        var mesh = source.NewMesh ?? source.Mesh;
                        var sub = mesh.GetSubMesh(slot.SlotIndex);
                        if (next == start) range = sub.bounds;
                        else range.Encapsulate(sub.bounds);
                        int prefix = starts[slot.Renderer];
                        foreach (int index in mesh.GetIndices(slot.SlotIndex, true))
                        {
                            int value = checked(index + prefix);
                            if ((uint)index >= mesh.vertexCount) throw new InvalidOperationException("An index escaped its source mesh.");
                            min = Math.Min(min, value);
                            max = Math.Max(max, value);
                            if (wide) u32[next++] = (uint)value;
                            else u16[next++] = checked((ushort)value);
                        }
                    }
                    descriptors[s] = new SubMeshDescriptor(start, next - start) { firstVertex = min, vertexCount = max - min + 1, bounds = range };
                }
                if (next != count) throw new InvalidOperationException("The joined output lost a source submesh.");
                target.subMeshCount = descriptors.Length;
                for (int s = 0; s < descriptors.Length; s++) target.SetSubMesh(s, descriptors[s], MeshUpdateFlags.DontRecalculateBounds);
                Mesh.ApplyAndDisposeWritableMeshData(writable, result, MeshUpdateFlags.DontRecalculateBounds);
                applied = true;
                result.bounds = bounds;
                bones = Array.Empty<Transform>();
                shapeWeights = Array.Empty<float>();
                if (renderers[0] is SkinnedMeshRenderer)
                {
                    bones = CopySkin(renderers, meshes, result);
                    shapeWeights = CopyFrames(renderers, meshes, result);
                }
                if (MeshStorage.Bytes(result) > batch.Bytes) throw new InvalidOperationException("The joined mesh exceeded its reserved storage.");
                return result;
            }
            catch
            {
                Object.DestroyImmediate(result);
                throw;
            }
            finally { if (!applied) writable.Dispose(); }
        }

        private static void CopyVertices(Mesh.MeshData source, Mesh.MeshData target, int prefix,
            VertexAttributeDescriptor[] from, VertexAttributeDescriptor[] to)
        {
            if (from.Length != to.Length) throw new InvalidOperationException("The vertex layout changed.");
            if (from.SequenceEqual(to))
            {
                for (int s = 0; s < source.vertexBufferCount; s++)
                {
                    var input = source.GetVertexData<byte>(s);
                    NativeArray<byte>.Copy(input, 0, target.GetVertexData<byte>(s), prefix * target.GetVertexBufferStride(s), input.Length);
                }
                return;
            }
            for (int a = 0; a < from.Length; a++)
            {
                var attr = from[a];
                var input = source.GetVertexData<byte>(attr.stream);
                var output = target.GetVertexData<byte>(to[a].stream);
                int step = source.GetVertexBufferStride(attr.stream), stride = target.GetVertexBufferStride(to[a].stream);
                int read = source.GetVertexAttributeOffset(attr.attribute), write = target.GetVertexAttributeOffset(attr.attribute) + prefix * stride;
                int bytes = AtlasMeshBuilder.FormatSize(attr.format);
                if (!attr.Equals(to[a]) && (attr.attribute != VertexAttribute.TexCoord0 || to[a].format != VertexAttributeFormat.Float32 ||
                    attr.dimension > to[a].dimension)) throw new InvalidOperationException("Unexpected vertex format conversion.");
                for (int v = 0; v < source.vertexCount; v++, read += step, write += stride)
                {
                    if (attr.Equals(to[a])) NativeArray<byte>.Copy(input, read, output, write, bytes * attr.dimension);
                    else for (int c = 0; c < to[a].dimension; ++c)
                        AtlasMeshBuilder.WriteFloat(output, write + c * 4, c >= attr.dimension ? 0 :
                            AtlasMeshBuilder.ReadComponent(input, read + c * bytes, attr.format));
                }
            }
        }

        private static Transform[] CopySkin(Renderer[] renderers, Mesh[] meshes, Mesh result)
        {
            var bones = new List<Transform>();
            var poses = new List<Matrix4x4>();
            var ids = new Dictionary<(Transform, Matrix4x4), int>();
            using var counts = new NativeArray<byte>(result.vertexCount, Allocator.Temp);
            using var weights = new NativeArray<BoneWeight1>(meshes.Sum(m => m.GetAllBoneWeights().Length), Allocator.Temp);
            int vertex = 0, weight = 0;
            for (int i = 0; i < meshes.Length; i++)
            {
                var source = meshes[i];
                var transforms = ((SkinnedMeshRenderer)renderers[i]).bones;
                var bindposes = source.bindposes;
                var rows = source.GetBonesPerVertex();
                var values = source.GetAllBoneWeights();
                AtlasMeshBuilder.CheckBoneWeightRows(rows, values);
                NativeArray<byte>.Copy(rows, 0, counts, vertex, rows.Length);
                vertex += rows.Length;
                foreach (var original in values)
                {
                    var key = (transforms[original.boneIndex], bindposes[original.boneIndex]);
                    if (!ids.TryGetValue(key, out int id))
                    {
                        id = bones.Count;
                        ids.Add(key, id);
                        bones.Add(key.Item1);
                        poses.Add(key.Item2);
                    }
                    var value = original;
                    value.boneIndex = id;
                    var destination = weights;
                    destination[weight++] = value;
                }
            }
            result.bindposes = poses.ToArray();
            result.SetBoneWeights(counts, weights);
            var actual = result.GetAllBoneWeights();
            if (!result.GetBonesPerVertex().AsReadOnlySpan().SequenceEqual(counts.AsReadOnlySpan()) || actual.Length != weight)
                throw new InvalidOperationException("The joined mesh changed skin rows.");
            for (int i = 0; i < weight; i++)
                if (actual[i].boneIndex != weights[i].boneIndex || actual[i].weight != weights[i].weight)
                    throw new InvalidOperationException("The joined mesh changed bone weights.");
            return bones.ToArray();
        }

        private static float[] CopyFrames(Renderer[] renderers, Mesh[] meshes, Mesh target)
        {
            if (meshes.All(m => m.blendShapeCount == 0)) return Array.Empty<float>();
            var initial = new List<float>();
            var p = new Vector3[target.vertexCount]; var n = new Vector3[p.Length]; var t = new Vector3[p.Length];
            int offset = 0;
            for (int i = 0; i < meshes.Length; i++)
            {
                var source = meshes[i];
                int size = source.vertexCount;
                if (source.blendShapeCount != 0)
                {
                    var dp = new Vector3[size]; var dn = new Vector3[size]; var dt = new Vector3[size];
                    for (int s = 0; s < source.blendShapeCount; s++)
                    {
                        initial.Add(((SkinnedMeshRenderer)renderers[i]).GetBlendShapeWeight(s));
                        for (int f = 0; f < source.GetBlendShapeFrameCount(s); f++)
                        {
                            source.GetBlendShapeFrameVertices(s, f, dp, dn, dt);
                            dp.CopyTo(p, offset); dn.CopyTo(n, offset); dt.CopyTo(t, offset);
                            target.AddBlendShapeFrame(source.GetBlendShapeName(s), source.GetBlendShapeFrameWeight(s, f), p, n, t);
                        }
                    }
                    Array.Clear(p, offset, size); Array.Clear(n, offset, size); Array.Clear(t, offset, size);
                }
                offset += size;
            }
            return initial.ToArray();
        }
    }
}
