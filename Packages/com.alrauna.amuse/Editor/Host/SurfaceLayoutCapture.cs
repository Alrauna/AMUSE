using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    // Live only for preparation and revalidation. The planner sees Uses alone.
    internal sealed class SurfaceLayoutCapture
    {
        internal IReadOnlyList<SurfaceUse> Uses { get; private set; }
        internal IReadOnlyList<MergeUseOutcome> Slots { get; private set; }
        internal Renderer[] Renderers { get; private set; }
        internal Hash128 Evidence { get; private set; }

        internal static SurfaceLayoutCapture Read(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, IReadOnlyList<Object> protectedInputs,
            IReadOnlyDictionary<Renderer, MaterialPolicy> policies = null)
        {
            var valid = bindings != null && graph != null && graph.Refusal == AvatarAnimationRefusal.None;
            var observed = valid ? RendererAnimationFacts.ObserveGraph(graph, bindings) : null;
            var slots = MergeUseCapture.Capture(root, graph, bindings, observed: observed);
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var uses = new List<SurfaceUse>(slots.Count);
            var keys = new Dictionary<string, int>(StringComparer.Ordinal);
            int Intern(string key)
            {
                if (!keys.TryGetValue(key, out int id)) keys.Add(key, id = keys.Count);
                return id;
            }
            var hash = new Hash128();
            foreach (var item in protectedInputs) hash.Append(item ? item.GetInstanceID() : 0);
            bool missing = !valid;
            var held = valid ? RendererJoinCapture.References(root, graph, out missing) : new HashSet<Object>();
            var protectedSet = new HashSet<Object>();
            var paths = root.GetComponentsInChildren<Transform>(true).ToLookup(t => AnimationUtility.CalculateTransformPath(t, root.transform));
            if (!missing && protectedInputs.Count != 0)
                missing = !ResolveProtection(root, graph, paths, protectedInputs, protectedSet);
            var meshes = renderers.Select(UnityRendererGeometryExtractor.SharedMeshOf).ToArray();
            var shared = meshes.Where(m => m).GroupBy(m => m).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            for (int r = 0; r < renderers.Length; r++)
            {
                var renderer = renderers[r];
                var mesh = meshes[r];
                int first = uses.Count, count = 0;
                while (first + count < slots.Count && slots[first + count].Renderer == renderer) count++;
                if (count == 0) continue;
                var animation = RendererAnimationFacts.Of(root, renderer, observed, atlas: true);
                var policy = default(MaterialPolicy);
                policies?.TryGetValue(renderer, out policy);
                LayoutBlocker? block = null;
                string cause = null;
                if (missing) { block = LayoutBlocker.UnavailableEvidence; cause = "Unresolved protection or animation evidence."; }
                else if (!policy.Allows(Exclusion.Merge) || protectedSet.Contains(MaterialPolicyInputs.Original(renderer)))
                { block = LayoutBlocker.Protected; cause = "Protected part or shared input."; }
                else if (!mesh || mesh.subMeshCount != count || !mesh.isReadable ||
                    mesh.indexFormat == IndexFormat.UInt16 && mesh.vertexCount > ushort.MaxValue)
                { block = LayoutBlocker.IncompatibleState; cause = "No readable one-to-one submesh layout."; }
                else if (shared.Contains(mesh) || held.Contains(mesh) || held.Contains(renderer) ||
                    renderer is MeshRenderer mr && (mr.additionalVertexStreams || held.Contains(mr.GetComponent<MeshFilter>())) ||
                    renderer.GetComponent<Cloth>())
                { block = LayoutBlocker.SharedResource; cause = "Another component depends on this renderer or mesh."; }
                else if (renderer.HasPropertyBlock() || animation.ShapeAnimated ||
                    animation.AnimatedFloatProperties.Count != 0 || animation.TextureWriters?.Count > 0 ||
                    paths[AnimationUtility.CalculateTransformPath(renderer.transform, root.transform)].Count() != 1 ||
                    RendererAnimationFacts.HasNestedController(renderer.transform, root.transform))
                { block = LayoutBlocker.UnknownWriter; cause = "A material, mesh or indexed slot can change."; }
                // Removing any earlier slot would renumber this binding. Later collapses leave it untouched.
                int lastSwap = animation.SwappedSlots.Count == 0 ? -1 : animation.SwappedSlots.Max();
                var uv = !block.HasValue && mesh.HasVertexAttribute(VertexAttribute.TexCoord0) &&
                    mesh.GetVertexAttributeFormat(VertexAttribute.TexCoord0) == VertexAttributeFormat.Float32 &&
                    mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) >= 2 ? mesh.uv : null;
                hash.Append(renderer.GetInstanceID());
                if (!block.HasValue)
                {
                    hash.Append(mesh.GetInstanceID());
                    hash.Append(GeneratedPageBindings.MeshContent(mesh).ToString());
                    // Instantiating a mesh can advance its Editor dirty counter
                    // without changing a byte. Compare skinning, shapes and bounds
                    // by value as well as the raw streams and submesh descriptors.
                    hash.Append(EditorJsonUtility.ToJson(mesh));
                }
                for (int i = 0; i < count; i++)
                {
                    var live = slots[first + i];
                    var material = live.Material;
                    var reason = block;
                    string detail = cause ?? live.Detail;
                    if (reason == null && i <= lastSwap)
                    {
                        reason = LayoutBlocker.UnknownWriter;
                        detail = "A material swap needs this slot or its current index.";
                    }
                    int original = -1, normalized = -1;
                    var mapping = new UvMapping(0, Vector2.one, Vector2.zero);
                    var indices = block.HasValue ? Array.Empty<int>() : mesh.GetIndices(i);
                    if (!reason.HasValue && live.Use != null)
                    {
                        if (!MergeUseCapture.StaticSurface(live) || !LilToonNative.Admits(material) ||
                            RendererJoinCapture.ReadsVertexId(material) || indices.Length == 0)
                        { reason = LayoutBlocker.IncompatibleState; detail = "Requires static opaque lilToon triangles."; }
                        else
                        {
                            string header = policy.IsolatedGroup + ":" + material.shader.GetInstanceID() + ":" + live.Use.HeaderKey + ":";
                            string key = header + MergeUseCapture.StockKey(material);
                            original = Intern(key);
                            hash.Append(material.GetInstanceID());
                            hash.Append(key);
                            if (material.mainTexture)
                            {
                                hash.Append(material.mainTexture.updateCount);
                                hash.Append(material.mainTexture.imageContentsHash.ToString());
                            }
                            detail = "Requires writable float32 UV0.";
                            if (uv != null && policy.Allows(Exclusion.Exact) && LilToonNative.TryMainMapping(material, out var map, out detail))
                            {
                                if (indices.All(v => (uint)v < uv.Length && float.IsFinite(uv[v].x * map.Scale.x + map.Offset.x) &&
                                    float.IsFinite(uv[v].y * map.Scale.y + map.Offset.y)))
                                {
                                    mapping = map;
                                    normalized = Intern(header + MergeUseCapture.IdentityMainKey(material));
                                }
                                else detail = "The transformed coordinates are not finite.";
                            }
                        }
                    }
                    if (i > 0 && normalized >= 0 && uses[first + i - 1].Normalized >= 0 &&
                        uses[first + i - 1].Normalized != normalized)
                    {
                        var previous = slots[first + i - 1];
                        detail = previous.Material.mainTexture != material.mainTexture ? "Different main texture." :
                            previous.Use.HeaderKey != live.Use.HeaderKey ? "Different render state." :
                            "Another saved material input differs.";
                    }
                    hash.Append((int?)reason ?? -1);
                    hash.Append((int)live.Refusal);
                    hash.Append(normalized);
                    uses.Add(new SurfaceUse(r, i, original, normalized, mapping, indices, reason, live.Refusal, detail));
                }
            }
            return new SurfaceLayoutCapture { Slots = slots, Uses = uses.AsReadOnly(), Renderers = renderers, Evidence = hash };
        }

        internal static bool ResolveProtection(GameObject root, CommittedControllerGraphResult graph,
            ILookup<string, Transform> paths, IReadOnlyList<Object> inputs, HashSet<Object> visited)
        {
            var links = new Dictionary<Object, HashSet<Object>>();
            var pending = new Queue<Object>();
            void Link(Object a, Object b)
            {
                if (!a || !b) return;
                a = MaterialPolicyInputs.Original(a);
                b = MaterialPolicyInputs.Original(b);
                if (!links.TryGetValue(a, out var set)) links.Add(a, set = new HashSet<Object>());
                set.Add(b);
            }
            void Share(Object a, Object b) { Link(a, b); Link(b, a); }
            void MaterialInputs(Material material)
            {
                if (!material || !material.shader) return;
                foreach (int id in material.GetTexturePropertyNameIDs()) Share(material, material.GetTexture(id));
            }
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                Share(t, t.gameObject);
                if (t != root.transform) Link(t.parent, t);
                foreach (var renderer in t.GetComponents<Renderer>())
                {
                    Link(t, renderer);
                    Share(renderer, UnityRendererGeometryExtractor.SharedMeshOf(renderer));
                    foreach (var material in renderer.sharedMaterials)
                    {
                        Share(renderer, material);
                        MaterialInputs(material);
                    }
                }
            }
            foreach (var clip in graph.Layers.SelectMany(l => l.Clips).Distinct())
            {
                if (!clip) return false;
                foreach (var curve in AnimationUtility.GetCurveBindings(clip)
                    .Concat(AnimationUtility.GetObjectReferenceCurveBindings(clip)))
                {
                    // Humanoid muscle curves bind the root Animator, not every
                    // renderer below it. Only connect concrete target branches.
                    if (curve.type == typeof(Animator)) continue;
                    foreach (var target in paths[curve.path])
                    {
                        if (curve.type == typeof(GameObject) || curve.type == typeof(Transform))
                        {
                            Share(clip, target);
                            foreach (var r in target.GetComponentsInChildren<Renderer>(true)) Link(r, clip);
                        }
                        else if (typeof(Renderer).IsAssignableFrom(curve.type) || curve.type == typeof(MeshFilter))
                            Share(clip, target.GetComponent<Renderer>());
                    }
                    if (!curve.isPPtrCurve) continue;
                    foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, curve))
                    {
                        if (key.value is Material m) MaterialInputs(m);
                        Share(clip, key.value);
                    }
                }
            }
            foreach (var input in inputs)
            {
                if (!input) return false;
                var branch = input is GameObject go ? go.transform : (input as Component)?.transform;
                if (branch && branch.IsChildOf(root.transform) &&
                    paths[AnimationUtility.CalculateTransformPath(branch, root.transform)].Count() != 1) return false;
                var original = MaterialPolicyInputs.Original(input);
                if (!links.ContainsKey(original)) return false;
                pending.Enqueue(original);
            }
            while (pending.Count > 0)
            {
                var item = pending.Dequeue();
                if (!visited.Add(item) || !links.TryGetValue(item, out var next)) continue;
                foreach (var linked in next) pending.Enqueue(linked);
            }
            return true;
        }
    }
}
