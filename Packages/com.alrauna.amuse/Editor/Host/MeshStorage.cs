using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Analysis;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class MeshStorage
    {
        // The builders preserve vertex streams and every shape frame. Dense
        // position/normal/tangent deltas are a conservative payload estimate,
        // not a measurement of Unity's sparse or runtime representation.
        internal static long Bytes(Mesh mesh, bool atlas = false, bool repack = false)
        {
            checked
            {
                long stride = 0, indices = 0, largest = 0;
                for (var i = 0; i < mesh.vertexBufferCount; i++) stride += mesh.GetVertexBufferStride(i);
                for (var i = 0; i < mesh.blendShapeCount; i++) stride += 36L * mesh.GetBlendShapeFrameCount(i);
                for (var i = 0; i < mesh.subMeshCount; i++)
                {
                    var count = mesh.GetIndexCount(i);
                    indices += count;
                    largest = Math.Max(count, largest);
                }
                long vertices = mesh.vertexCount;
                var wide = mesh.indexFormat == IndexFormat.UInt32;
                if (atlas)
                {
                    // One output per renderer, regardless of the number of
                    // groups. The largest submesh cannot duplicate itself.
                    vertices = UpperBound(mesh, indices, largest);
                    if (mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32)
                        stride += 4 * mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0);
                    wide |= MeshIndexLimits.Requires32BitIndices(vertices);
                }
                else if (!repack && mesh.subMeshCount > 0)
                {
                    // Source ranges may overlap, or contain gaps. Both builders
                    // concatenate the ranges, so the output can actually grow.
                    using var data = MeshUtility.AcquireReadOnlyMeshData(mesh);
                    indices = wide ? data[0].GetIndexData<uint>().Length : data[0].GetIndexData<ushort>().Length;
                }
                return vertices * stride + indices * (wide ? 4 : 2) + mesh.bindposeCount * 64L;
            }
        }

        private static long UpperBound(Mesh mesh, long indices, long largest) => checked(mesh.vertexCount + indices - largest);

        internal static long RowBytes(Mesh mesh)
        {
            long indices = 0, largest = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                long count = mesh.GetIndexCount(s);
                indices = checked(indices + count);
                largest = Math.Max(largest, count);
            }
            return checked(4 * UpperBound(mesh, indices, largest));
        }

        // A stock clone replaces all its shared renderer bindings together.
        // Inspect other holders (colliders, particles, inactive filters, clips
        // and indirect asset references) before treating that as zero growth.
        private readonly HashSet<Mesh> held = new();
        private readonly Dictionary<Mesh, List<Renderer>> owners = new();
        private readonly Dictionary<Mesh, (long? Source, long Repacked)> costs = new();

        internal MeshStorage(GameObject root, CommittedControllerGraphResult graph)
        {
            var assets = new HashSet<Object>();
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component is Transform) continue;
                Renderer owner = component is SkinnedMeshRenderer skinned ? skinned :
                    component is MeshFilter filter ? filter.GetComponent<MeshRenderer>() : null;
                using var serialized = new SerializedObject(component);
                HashSet<long> visited = null;
                var iterator = serialized.GetIterator();
                var descend = true;
                while (iterator.Next(descend))
                {
                    descend = iterator.propertyType == SerializedPropertyType.Generic;
                    // IDs are local to one serialized host. A back-edge must
                    // not hide sibling fields after a managed reference.
                    if (iterator.propertyType == SerializedPropertyType.ManagedReference)
                    {
                        visited ??= new HashSet<long>();
                        descend = visited.Add(iterator.managedReferenceId);
                        continue;
                    }
                    if (iterator.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var value = iterator.objectReferenceValue;
                    if (value is Mesh mesh)
                    {
                        if (owner == null || iterator.propertyPath != "m_Mesh") held.Add(mesh);
                        else
                        {
                            if (!owners.TryGetValue(mesh, out var renderers))
                                owners.Add(mesh, renderers = new List<Renderer>());
                            renderers.Add(owner);
                        }
                    }
                    else if (value is ScriptableObject || value is RuntimeAnimatorController || value is AnimationClip)
                        assets.Add(value);
                }
            }
            if (graph != null)
                foreach (var layer in graph.Layers)
                    foreach (var clip in layer.Clips) if (clip != null) assets.Add(clip);
            if (assets.Count != 0)
            {
                var roots = new Object[assets.Count];
                assets.CopyTo(roots);
                foreach (var dependency in EditorUtility.CollectDependencies(roots))
                    if (dependency is Mesh mesh) held.Add(mesh);
            }
        }

        internal bool IsHeld(Mesh mesh, ISet<Renderer> replaced = null)
        {
            if (held.Contains(mesh)) return true;
            if (owners.TryGetValue(mesh, out var renderers))
                foreach (var owner in renderers)
                    if (replaced == null || !replaced.Contains(owner)) return true;
            return false;
        }

        internal long Charge(Mesh mesh, ISet<Renderer> replaced)
        {
            if (!costs.TryGetValue(mesh, out var bytes))
            {
                bytes = (null, Bytes(mesh, repack: true));
                costs.Add(mesh, bytes);
            }
            if (IsHeld(mesh, replaced)) return bytes.Repacked;
            if (!bytes.Source.HasValue)
            {
                bytes.Source = Bytes(mesh);
                costs[mesh] = bytes;
            }
            return Math.Max(0, bytes.Repacked - bytes.Source.Value);
        }
    }
}
