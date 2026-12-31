using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class RendererJoinCapture
    {
        internal static IReadOnlyList<RendererJoinFacts> Capture(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, IReadOnlyList<MergeUseOutcome> slots, MaterialPolicies policies, D4rkCapture downstream,
            SurfaceAnimationCapture writers = null)
        {
            var result = new List<RendererJoinFacts>();
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var orders = Enumerable.Range(0, slots.Count).ToLookup(i => slots[i].Renderer);
            var paths = root.GetComponentsInChildren<Transform>(true).ToLookup(t => AnimationUtility.CalculateTransformPath(t, root.transform));
            var predicted = D4rkMergeRule.Predict(downstream).SelectMany(g => g.RendererIndices.Select(index =>
                (index, group: g.RendererIndices[0]))).ToDictionary(p => p.index, p => p.group);
            var held = References(root, graph, out bool missing);
            var clips = graph.Layers.SelectMany(l => l.Clips).Where(c => c != null).Distinct().ToArray();
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var clip in clips)
            foreach (var curve in AnimationUtility.GetCurveBindings(clip).Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                written.Add(curve.path);
            var animation = RendererAnimationFacts.ObserveGraph(graph, bindings);
            int filtered = -1;
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                ++filtered;
                int[] members = orders[r].ToArray();
                string path = AnimationUtility.CalculateTransformPath(r.transform, root.transform);
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(r);
                var state = new StringBuilder();
                var content = new Hash128();
                int stride = 0, frames = 0, weights = 0;
                long indices = 0, largest = 0;
                var shapes = new HashSet<string>(StringComparer.Ordinal);
                var refusal = Inspect();
                result.Add(new RendererJoinFacts(i, filtered, r.GetInstanceID(), mesh == null ? 0 : mesh.GetInstanceID(), path,
                    members, refusal, state.ToString(), content, mesh == null ? 0 : mesh.vertexCount, stride, indices,
                    mesh == null ? 0 : mesh.vertexCount + indices - largest, frames, mesh == null ? 0 : mesh.bindposeCount,
                    weights, shapes.ToArray()));

                RendererJoinRefusal Inspect()
                {
                    if (members.Length == 0 || members.Any(o => policies[o].Quality == 0 || !policies[o].Allows(Exclusion.Merge) ||
                        policies[o].IsolatedGroup != policies[members[0]].IsolatedGroup)) return RendererJoinRefusal.Policy;
                    if (!r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy || r.isPartOfStaticBatch ||
                        r.gameObject.isStatic || r.HasPropertyBlock() && (writers == null || members.Any(o => !writers.AnimatorDefaults(slots[o])))) return RendererJoinRefusal.Visibility;
                    if (downstream.Presence == D4rkPresence.PendingStandard)
                    {
                        if (filtered >= downstream.Renderers.Count) throw new InvalidOperationException("Renderer order changed.");
                        var d = downstream.Renderers[filtered];
                        if (d.Path != path || d.Excluded || d.HasCloth || d.IndependentToggles || d.SharedMeshUserCount > 1 ||
                            d.IsVisemeMesh || d.IsFaceTrackingMesh || d.ParticleSystemUses || d.DisableBatchingMaterial ||
                            d.MaterialContactReceivers.Length != 0 || downstream.MergeBarrierPaths.Any(p =>
                                p == path || path.StartsWith(p + "/", StringComparison.Ordinal))) return RendererJoinRefusal.Downstream;
                    }
                    else if (downstream.Presence != D4rkPresence.Absent) return RendererJoinRefusal.Downstream;
                    var t = r.transform;
                    if (t == root.transform || t.childCount != 0 || paths[path].Count() != 1 ||
                        r.GetComponents<Renderer>().Length != 1) return RendererJoinRefusal.Space;
                    for (Transform a = t.parent; a != root.transform; a = a.parent)
                        if (a.GetComponent<Renderer>() != null || paths[AnimationUtility.CalculateTransformPath(a, root.transform)].Count() != 1)
                            return RendererJoinRefusal.Space;
                    var world = t.localToWorldMatrix;
                    if (!float.IsFinite(world.determinant) || world.determinant == 0 || !Finite(world)) return RendererJoinRefusal.Space;
                    var filter = r.GetComponent<MeshFilter>();
                    if (missing || held.Contains(r) || held.Contains(t) || held.Contains(r.gameObject) || held.Contains(mesh) ||
                        filter != null && held.Contains(filter) || r.GetComponents<Component>().Any(c => !(c is Transform) && c != r && c != filter))
                        return RendererJoinRefusal.Reference;
                    var anim = RendererAnimationFacts.Of(root, r, animation, atlas: true);
                    bool controlled = writers?.Active(path) == true;
                    if ((!controlled && (written.Contains(path) || anim.SwappedSlots.Count != 0)) || anim.ShapeAnimated ||
                        RendererAnimationFacts.HasNestedController(t, root.transform)) return RendererJoinRefusal.Animation;
                    if (r is MeshRenderer mr && (filter == null || mr.additionalVertexStreams != null) ||
                        r is SkinnedMeshRenderer && filter != null ||
                        !controlled && r.probeAnchor == null && (r.lightProbeUsage != LightProbeUsage.Off || r.reflectionProbeUsage != ReflectionProbeUsage.Off))
                        return RendererJoinRefusal.RendererState;
                    if (mesh == null || !mesh.isReadable || mesh.vertexCount == 0 || mesh.subMeshCount != members.Length ||
                        !Finite(mesh.bounds) || r is MeshRenderer && (mesh.blendShapeCount != 0 || mesh.bindposeCount != 0))
                        return RendererJoinRefusal.Mesh;
                    state.Append(r.GetType().Name).Append(':').Append(t.parent.GetInstanceID()).Append(':').Append(r.gameObject.layer);
                    state.Append(":forecast:").Append(predicted.TryGetValue(filtered, out int group) ? group : -1).Append('|');
                    if (anim.VisibilityAnimated) state.Append(":visibility:").Append(i);
                    if (controlled && r.probeAnchor == null && (r.lightProbeUsage != LightProbeUsage.Off || r.reflectionProbeUsage != ReflectionProbeUsage.Off))
                        state.Append(":local:").Append(i);
                    Vector(t.localPosition); Vector(t.localScale);
                    var rotation = t.localRotation;
                    Vector(new Vector4(rotation.x, rotation.y, rotation.z, rotation.w));
                    for (int n = 0; n < 16; n++) Float(world[n]);
                    if (!Controls(r, state)) return RendererJoinRefusal.RendererState;
                    foreach (var attribute in mesh.GetVertexAttributes())
                        state.Append('|').Append((int)attribute.attribute).Append(':').Append((int)attribute.format)
                            .Append(':').Append(attribute.dimension).Append(':').Append(attribute.stream);
                    for (int stream = 0; stream < mesh.vertexBufferCount; stream++) stride += mesh.GetVertexBufferStride(stream);
                    if (mesh.HasVertexAttribute(VertexAttribute.TexCoord0) &&
                        mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) != VertexAttributeFormat.Float32)
                        stride += 4 * mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0);
                    content = GeneratedPageBindings.MeshContent(mesh);
                    if (controlled) content.Append(writers.Witness(path));
                    var bounds = mesh.bounds;
                    content.Append(ref bounds);
                    for (int s = 0; s < members.Length; ++s)
                    {
                        var slot = slots[members[s]];
                        if (!MergeUseCapture.SurfaceIngredient(slot, controlled) || slot.Use.SubmeshIndex != s || slot.SlotIndex != s ||
                            slot.Use.RenderQueue > 2500 || ReadsVertexId(slot.Material) || mesh.GetTopology(s) != MeshTopology.Triangles ||
                            mesh.GetIndexCount(s) == 0 || mesh.GetIndexCount(s) % 3 != 0 || !Finite(mesh.GetSubMesh(s).bounds))
                            return RendererJoinRefusal.Mesh;
                        foreach (int index in mesh.GetIndices(s, true))
                            if ((uint)index >= mesh.vertexCount) return RendererJoinRefusal.Mesh;
                        indices += mesh.GetIndexCount(s);
                        largest = Math.Max(largest, mesh.GetIndexCount(s));
                        content.Append(slot.Material.GetInstanceID());
                        content.Append(MergeUseCapture.StockKey(slot.Material));
                    }
                    if (!(r is SkinnedMeshRenderer skin)) return RendererJoinRefusal.None;
                    var bones = skin.bones;
                    if (skin.rootBone == null || !Finite(skin.localBounds) || bones.Length == 0 || bones.Length != mesh.bindposeCount ||
                        bones.Any(b => b == null)) return RendererJoinRefusal.Skin;
                    bounds = skin.localBounds;
                    content.Append(ref bounds);
                    state.Append(":root:").Append(skin.rootBone.GetInstanceID());
                    foreach (var bone in bones) content.Append(bone.GetInstanceID());
                    var poses = mesh.bindposes;
                    if (poses.Any(p => !Finite(p))) return RendererJoinRefusal.Skin;
                    content.Append(poses);
                    var rows = mesh.GetBonesPerVertex();
                    var all = mesh.GetAllBoneWeights();
                    if (rows.Length != mesh.vertexCount) return RendererJoinRefusal.Skin;
                    foreach (byte count in rows)
                    {
                        if (count == 0) return RendererJoinRefusal.Skin;
                        weights += count;
                    }
                    if (all.Length != weights) return RendererJoinRefusal.Skin;
                    foreach (var weight in all)
                        if ((uint)weight.boneIndex >= bones.Length || !float.IsFinite(weight.weight) || weight.weight <= 0)
                            return RendererJoinRefusal.Skin;
                    content.Append(rows); content.Append(all);
                    if (mesh.blendShapeCount == 0) return RendererJoinRefusal.None;
                    var pos = new Vector3[mesh.vertexCount];
                    var norm = new Vector3[pos.Length];
                    var tan = new Vector3[pos.Length];
                    for (int shape = 0; shape < mesh.blendShapeCount; shape++)
                    {
                        string name = mesh.GetBlendShapeName(shape);
                        float initial = skin.GetBlendShapeWeight(shape);
                        if (string.IsNullOrEmpty(name) || !shapes.Add(name) || !float.IsFinite(initial) || mesh.GetBlendShapeFrameCount(shape) == 0)
                            return RendererJoinRefusal.BlendShape;
                        content.Append(name); content.Append(initial);
                        float previous = float.NegativeInfinity;
                        for (int frame = 0; frame < mesh.GetBlendShapeFrameCount(shape); frame++)
                        {
                            float weight = mesh.GetBlendShapeFrameWeight(shape, frame);
                            if (!float.IsFinite(weight) || weight <= previous) return RendererJoinRefusal.BlendShape;
                            previous = weight;
                            mesh.GetBlendShapeFrameVertices(shape, frame, pos, norm, tan);
                            for (int v = 0; v < pos.Length; ++v)
                                if (!Finite(pos[v]) || !Finite(norm[v]) || !Finite(tan[v])) return RendererJoinRefusal.BlendShape;
                            content.Append(weight); content.Append(pos); content.Append(norm); content.Append(tan);
                            frames++;
                        }
                    }
                    return RendererJoinRefusal.None;
                }
                void Float(float f) => state.Append(':').Append(BitConverter.SingleToInt32Bits(f));
                void Vector(Vector4 v) { Float(v.x); Float(v.y); Float(v.z); Float(v.w); }
            }
            return result.AsReadOnly();
        }

        internal static bool ReadsVertexId(Material material)
        {
            if (!material.HasProperty("_IDMaskFrom") || material.GetFloat("_IDMaskFrom") < 8) return false;
            for (int i = 1; i <= 8; i++) if (material.GetFloat("_IDMask" + i) != 0) return true;
            return false;
        }

        private static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
        private static bool Finite(Bounds b) => Finite(b.center) && Finite(b.extents);
        private static bool Finite(Matrix4x4 m)
        {
            for (int i = 0; i < 16; i++) if (!float.IsFinite(m[i])) return false;
            return true;
        }

        private static bool Controls(Renderer renderer, StringBuilder state)
        {
            using var serialized = new SerializedObject(renderer);
            using var p = serialized.GetIterator();
            bool enter = true;
            while (p.Next(enter))
            {
                enter = false;
                if (p.propertyPath is "m_GameObject" or "m_Mesh" or "m_Materials" or "m_Bones" or "m_BlendShapeWeights" or "m_AABB") continue;
                state.Append('|').Append(p.propertyPath).Append('=');
                switch (p.propertyType)
                {
                    case SerializedPropertyType.Generic: enter = true; break;
                    case SerializedPropertyType.Boolean: state.Append(p.boolValue); break;
                    case SerializedPropertyType.Enum:
                    case SerializedPropertyType.LayerMask:
                    case SerializedPropertyType.ArraySize:
                    case SerializedPropertyType.Integer: state.Append(p.longValue); break;
                    case SerializedPropertyType.Float: state.Append(BitConverter.DoubleToInt64Bits(p.doubleValue)); break;
                    case SerializedPropertyType.ObjectReference: state.Append(p.objectReferenceInstanceIDValue); break;
                    case SerializedPropertyType.String: state.Append(p.stringValue.Length).Append(':').Append(p.stringValue); break;
                    case SerializedPropertyType.Vector4:
                        var v = p.vector4Value;
                        for (int i = 0; i < 4; i++) state.Append(':').Append(BitConverter.SingleToInt32Bits(v[i]));
                        break;
                    default: return false;
                }
            }
            return true;
        }

        internal static HashSet<Object> References(GameObject root, CommittedControllerGraphResult graph, out bool missing)
        {
            missing = false;
            var held = new HashSet<Object>();
            var assets = new HashSet<Object>();
            foreach (var component in root.GetComponentsInChildren<Component>(true))
            {
                if (component == null) { missing = true; continue; }
                if (component is Transform) continue;
                using var serialized = new SerializedObject(component);
                using var p = serialized.GetIterator();
                HashSet<long> seen = null;
                bool enter = true;
                while (p.Next(enter))
                {
                    enter = p.propertyType == SerializedPropertyType.Generic;
                    if (p.propertyType == SerializedPropertyType.ManagedReference) enter = (seen ??= new HashSet<long>()).Add(p.managedReferenceId);
                    if (p.propertyType != SerializedPropertyType.ObjectReference || p.propertyPath == "m_GameObject" ||
                        p.propertyPath == "m_Mesh" && (component is SkinnedMeshRenderer || component is MeshFilter)) continue;
                    var value = p.objectReferenceValue;
                    if (value is Renderer || value is MeshFilter || value is Mesh || value is Transform || value is GameObject) held.Add(value);
                    if (value is ScriptableObject || value is RuntimeAnimatorController || value is AnimationClip) assets.Add(value);
                }
            }
            MaterialPolicyInputs.FacialBindings(root, o => { if (o != null) held.Add(o); });
            foreach (var layer in graph.Layers)
                foreach (var clip in layer.Clips) if (clip != null) assets.Add(clip);
            if (assets.Count > 0)
                foreach (var value in EditorUtility.CollectDependencies(assets.ToArray()))
                    if (value is Renderer || value is MeshFilter || value is Mesh || value is Transform || value is GameObject) held.Add(value);
            return held;
        }
    }
}
