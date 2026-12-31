using System;
using System.Linq;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static Alrauna.Amuse.Editor.Core.Merge.CompilerCost;

namespace Alrauna.Amuse.Editor.Build
{
    internal enum StreamingImpact { Preserved, Coupled, Lost, Unknown }

    // No live handles cross the boundary between two disposable builds.
    internal sealed class CompilerInventory
    {
        private readonly CompilerSdkStats stats = new();
        private readonly Dictionary<Metric,Dictionary<Hash128,int>> opaque = new();
        private readonly Dictionary<Hash128, HashSet<Hash128>> demand = new();
        private long unknown;
        private readonly Dictionary<Hash128,(int active,int total)> draws = new();
        private static readonly ShaderTagId LightMode = new("LightMode");

        internal static Hash128 DrawKey(Material material)
        {
            var hash = Hash128.Compute(material.shader.name);
            hash.Append(unchecked((int)material.ComputeCRC()));
            return hash;
        }

        // A downstream optimizer may remove, clone or rewrite an emitted shader. Never copy
        // its projected draw count into the SDK arm without matching the surviving bindings.
        internal bool Reconcile(IReadOnlyCollection<Hash128> emitted,long[] estimate)
        {
            totals[(int)Metric.Peak] = estimate[(int)Metric.Peak];
            if (estimate[(int)Metric.AllReads] == 0 && estimate[(int)Metric.AllReadSlots] == 0 && emitted.Count == 0) return false;
            int active = 0, total = 0;
            foreach (var key in emitted)
            {
                if (!draws.TryGetValue(key,out var draw))
                {
                    const long mask = 15L << (int)Metric.Reads;
                    stats.Known &= ~mask;
                    Gap(mask,"Shader output was removed or changed after preparation.");
                    return true;
                }
                active += draw.active;
                total += draw.total;
            }
            if (total == 0) return false;
            int direction = estimate[(int)Metric.AllReadSlots] < 0 ? -1 : 1;
            totals[(int)Metric.AllReads] = estimate[(int)Metric.AllReads];
            totals[(int)Metric.Reads] = active == 0 ? 0 : estimate[(int)Metric.AllReads];
            totals[(int)Metric.AllReadSlots] = direction * total;
            totals[(int)Metric.ReadSlots] = direction * active;
            return direction > 0;
        }
        private long[] totals => stats.Totals;
        private MeasurementGap Gaps { get => stats.Gaps; set => stats.Gaps = value; }
        internal static CompilerSdkStats Capture(GameObject root, CommittedControllerGraphResult graph = null,
            IReadOnlyDictionary<Renderer,(Mesh Mesh, Material[] Slots)> staged = null, MeshStorage storage = null,
            IReadOnlyList<CurveTransfer> transfers = null, PreparedRendererBatches batches = null)
        {
            var capture = new CompilerInventory();
            capture.Collect(root, graph ?? CommittedControllerGraph.Enumerate(root, PreviewAnimatorBindings.Instance),staged,storage,transfers,batches);
            var result = capture.stats;
            result.Inventory = capture;
            result.Totals[(int)Metric.Mesh] = result.MeshBytes;
            result.Totals[(int)Metric.Textures] = result.TextureBytes;
            result.Totals[(int)Metric.Resident] = result.TextureBytes - result.StreamingBytes;
            result.Known = All & ~capture.unknown;
            return result;
        }

        internal static CompilerDelta Difference(CompilerSdkStats before, CompilerSdkStats after)
        {
            var a = before.Inventory;
            var b = after.Inventory;
            long known = before.Known & after.Known;
            if (a != null && b != null)
            {
                foreach (var metric in a.opaque.Keys)
                    if (a.SameUnknown(b,metric)) known |= Bit(metric);
                if (before.ComparableTextures(after)) known |= Bit(Metric.Textures) | Bit(Metric.Resident);
                if (a.demand.Count != b.demand.Count) known &= ~Bit(Metric.Exposure);
                else foreach (var pair in a.demand)
                    if (!b.demand.TryGetValue(pair.Key, out var users) || !users.SetEquals(pair.Value))
                    { known &= ~Bit(Metric.Exposure); break; }
            }
            var gaps = before.Gaps | after.Gaps;
            if ((gaps & MeasurementGap.MissingMesh) != 0) known &= ~Bit(Metric.Mesh);
            if (!before.ComparableTextures(after))
                known &= ~(Bit(Metric.Textures) | Bit(Metric.Resident));
            var values = CompilerDelta.Between(new CompilerCost(before.Totals, known), new CompilerCost(after.Totals, known)).Copy();
            values[(int)Metric.Mesh] = checked(after.MeshBytes - before.MeshBytes);
            values[(int)Metric.Textures] = checked(after.TextureBytes - before.TextureBytes);
            values[(int)Metric.Resident] = checked(values[(int)Metric.Textures] + before.StreamingBytes - after.StreamingBytes);
            // Removal of an unknown-size image proves no growth, not an exact saving.
            if (before.UnknownTextures?.Count > (after.UnknownTextures?.Count ?? 0))
            {
                values[(int)Metric.Textures] = Math.Max(0,values[(int)Metric.Textures]);
                values[(int)Metric.Resident] = Math.Max(0,values[(int)Metric.Resident]);
            }
            if ((known & Bit(Metric.Exposure)) == 0)
                values[(int)Metric.Exposure] = Math.Max(0,values[(int)Metric.Resident]);
            return new CompilerDelta(values, known);
        }

        internal bool SameUnknown(CompilerInventory other,Metric field)
        {
            if (other == null || ((unresolved | other.unresolved) & Bit(field)) != 0 ||
                !opaque.TryGetValue(field,out var left) || !other.opaque.TryGetValue(field,out var right) || left.Count != right.Count) return false;
            foreach (var pair in left)
                if (!right.TryGetValue(pair.Key,out int count) || count != pair.Value) return false;
            return true;
        }

        private long unresolved;
        private void Gap(long mask, string reason, Hash128 owner = default)
        {
            unknown |= mask;
            stats.GapCount++;
            if (stats.Details == null || !stats.Details.Contains(reason)) stats.Details += reason + " ";
            if (!owner.isValid) { unresolved |= mask; return; }
            owner.Append(reason);
            for (Metric m = 0; m < Metric.Count; ++m)
            {
                if ((mask & Bit(m)) == 0) continue;
                if (!opaque.TryGetValue(m,out var entries)) opaque.Add(m,entries = new Dictionary<Hash128,int>());
                entries.TryGetValue(owner,out int count);
                entries[owner] = checked(count + 1);
            }
        }

        internal static Hash128 Consumer(Renderer renderer, Mesh mesh, Bounds? stagedBounds = null)
        {
            var hash = Hash128.Compute(renderer.GetType().FullName);
            var bounds = stagedBounds ?? (renderer is SkinnedMeshRenderer ? renderer.localBounds : mesh ? mesh.bounds : renderer.localBounds);
            var matrix = renderer.localToWorldMatrix;
            hash.Append(ref bounds); hash.Append(ref matrix);
            hash.Append(renderer.enabled ? 1 : 0); hash.Append(renderer.forceRenderingOff ? 1 : 0);
            hash.Append(renderer.gameObject.activeInHierarchy ? 1 : 0);
            if (mesh && mesh.HasVertexAttribute(VertexAttribute.TexCoord0))
            {
                hash.Append(mesh.GetUVDistributionMetric(0));
                // Generated meshes may have no distribution metric. Keep UV and position evidence then.
                if (mesh.GetUVDistributionMetric(0) == 0 && mesh.isReadable)
                {
                    hash.Append(mesh.uv); hash.Append(mesh.vertices);
                }
            }
            return hash;
        }

        private static int SamplingRole(Material material,int id)
        {
            var shader = material.shader;
            for (int i = 0; i < shader.GetPropertyCount(); ++i)
            {
                if (shader.GetPropertyNameId(i) != id) continue;
                string property = shader.GetPropertyName(i);
                const string prefix = "_AmuseInput";
                if (shader.name.StartsWith(MergeShaderSource.ShaderNamePrefix,StringComparison.Ordinal) &&
                    property.StartsWith(prefix,StringComparison.Ordinal) && int.TryParse(property.Substring(prefix.Length).Split('_')[0],out int role))
                    return role;
                var source = SurfaceImageCapture.Role(property);
                return source == SurfaceImageRole.Other ? id : (int)source;
            }
            return id;
        }

        internal static Hash128 StreamId(Texture texture)
        {
            var stamp = Asset(texture);
            if (!stamp.isValid) return default;
            stamp.Append(texture is Texture2D tex ? tex.streamingMipmapsPriority : ((Cubemap)texture).streamingMipmapsPriority);
            stamp.Append(texture is Texture2D mip ? mip.activeMipmapLimit : 0);
            if (texture is Texture2D input)
            {
                stamp.Append(input.ignoreMipmapLimit ? 1 : 0);
                stamp.Append(input.mipmapLimitGroup ?? string.Empty);
            }
            stamp.Append(texture.mipmapCount);
            stamp.Append((int)texture.wrapModeU); stamp.Append((int)texture.wrapModeV);
            stamp.Append((int)texture.filterMode); stamp.Append(texture.anisoLevel); stamp.Append(texture.mipMapBias);
            stamp.Append(texture.imageContentsHash.ToString());
            return stamp;
        }

        // Approvals cover identified inputs only. Other streaming users must remain identical.
        internal bool CoversChanges(CompilerInventory after, CompilerDetail[] approvals, bool prepare = false)
        {
            if (after == null || ((unknown | after.unknown) & Bit(Metric.Exposure)) != 0 && !SameUnknown(after,Metric.Exposure)) return false;
            var allowed = new HashSet<Hash128>(approvals.Where(row => row.Request.Impact != StreamingImpact.Preserved).SelectMany(row => row.Streamed));
            if (allowed.Count == 0 || allowed.Any(id => !id.isValid || !demand.ContainsKey(id))) return false;
            if (after.demand.Keys.Any(id => !demand.ContainsKey(id))) return false;
            var change = Hash128.Compute("mip-demand");
            foreach (var id in demand.Keys.OrderBy(x => x))
            {
                var previous = demand[id];
                after.demand.TryGetValue(id,out var next);
                if (next != null && previous.SetEquals(next)) continue;
                if (!allowed.Contains(id)) return false;
                if (next != null && !next.IsSubsetOf(previous) && !approvals.Any(row =>
                        row.Request.Impact == StreamingImpact.Coupled && row.Streamed.Contains(id))) return false;
                change.Append(id.ToString());
                Append(previous);
                Append(next);
            }
            if (prepare) foreach (var row in approvals) row.ReviewedDemand = change;
            return approvals.All(row => row.ReviewedDemand == change);

            void Append(HashSet<Hash128> users)
            {
                change.Append(users?.Count ?? 0);
                if (users != null) foreach (var user in users.OrderBy(x => x)) change.Append(user.ToString());
            }
        }

        private static Hash128 Asset(UnityEngine.Object obj)
        {
            if (!obj || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj, out string guid, out long id) ||
                id == 0 || !Guid.TryParse(guid, out var value) || value == Guid.Empty) return default;
            var path = AssetDatabase.GetAssetPath(obj);
            if (string.IsNullOrEmpty(path)) return default;
            var hash = AssetDatabase.GetAssetDependencyHash(path);
            if (!hash.isValid) return default;
            hash.Append(guid);
            hash.Append(ref id);
            hash.Append(EditorUtility.GetDirtyCount(obj));
            return hash;
        }

        private void Collect(GameObject root, CommittedControllerGraphResult graph,
            IReadOnlyDictionary<Renderer,(Mesh Mesh, Material[] Slots)> staged, MeshStorage storage,
            IReadOnlyList<CurveTransfer> transfers, PreparedRendererBatches batches)
        {
            var meshes = new HashSet<Mesh>();
            var meshMaterials = new HashSet<Material>();
            var signatures = new Dictionary<Material,Hash128>();
            var seen = new Dictionary<Material,(List<(Texture texture,int id)> bound,List<Hash128> missing)>();
            var declared = new HashSet<int>();
            var saved = new HashSet<int>();
            var textures = new HashSet<Texture>();
            var slots = new List<Material>();
            var ids = new List<int>();
            var first = new Dictionary<int, Texture>();
            var particleMeshes = Array.Empty<Mesh>();
            var owner = default(Hash128);
            var consumer = default(Hash128);
            Renderer current = null;
            Mesh geometrySource = null;
            const long geometry = (3L << (int)Metric.Triangles) | (3L << (int)Metric.Vertices);
            const long work = geometry | (3L << (int)Metric.Submissions) | (3L << (int)Metric.Reads) | (3L << (int)Metric.ReadSlots);
            const long images = (1L << (int)Metric.Textures) | (1L << (int)Metric.Resident);
            var hierarchy = root.GetComponentsInChildren<Transform>(true);
            var indices = new Dictionary<Transform,int>();
            for (int i = 0; i < hierarchy.Length; i++) indices.Add(hierarchy[i],i);
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                (Mesh Mesh,Material[] Slots) replacement = default;
                if (staged != null && staged.TryGetValue(renderer,out replacement))
                {
                    if (replacement.Slots == null) continue;
                    slots.Clear();
                    slots.AddRange(replacement.Slots);
                }
                else renderer.GetSharedMaterials(slots);
                bool active = renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.forceRenderingOff;
                bool meshRenderer = renderer is MeshRenderer or SkinnedMeshRenderer;
                owner = Hash128.Compute(renderer.GetType().FullName);
                owner.Append(indices[renderer.transform]);
                owner.Append(active ? 1 : 0);
                var mesh = replacement.Mesh ? replacement.Mesh : meshRenderer ? UnityRendererGeometryExtractor.SharedMeshOf(renderer) : null;
                current = renderer;
                geometrySource = mesh;
                consumer = default;
                void Count(Metric field, long amount)
                {
                    checked
                    {
                        if (active) totals[(int)field] += amount;
                        totals[(int)field + 1] += amount;
                    }
                }
                if (meshRenderer)
                {
                    if (active) stats.ActiveSlots += slots.Count;
                    Count(Metric.Renderers,1);
                    if (mesh)
                    {
                        AddMesh(mesh);
                        if (renderer is SkinnedMeshRenderer) Count(Metric.Skinned, mesh.vertexCount);
                        if (mesh.subMeshCount > slots.Count) Gap(work, "Unassigned submesh.");
                    }
                    else
                    {
                        Gaps |= MeasurementGap.MissingMesh;
                        Gap(work | Bit(Metric.Mesh) | (3L << (int)Metric.Skinned), "Missing mesh.");
                    }
                }
                else
                {
                    Gaps |= MeasurementGap.OtherRenderer;
                    var key = owner;
                    bool stable = true;
                    foreach (var material in slots)
                    {
                        var asset = Asset(material);
                        stable &= asset.isValid;
                        key.Append(ref asset);
                        if (material) key.Append(unchecked((int)material.ComputeCRC()));
                    }
                    if (renderer is ParticleSystemRenderer particles)
                    {
                        if (particles.trailMaterial) AddMaterial(particles.trailMaterial);
                        int count = particles.meshCount;
                        if (count > 0)
                        {
                            if (particleMeshes.Length < count) particleMeshes = new Mesh[count];
                            int read = particles.GetMeshes(particleMeshes);
                            if (read != count) Gap(Bit(Metric.Mesh), "Missing particle mesh.");
                            for (int i = 0; i < read; i++)
                            {
                                var particleMesh = particleMeshes[i];
                                if (particleMesh) AddMesh(particleMesh);
                                var asset = Asset(particleMesh);
                                stable &= asset.isValid;
                                key.Append(ref asset);
                            }
                        }
                    }
                    Gap(work,"Non-mesh draw work.",stable ? key : default);
                }
                for (int i = 0; i < slots.Count; i++)
                {
                    var material = slots[i];
                    if (!material)
                    {
                        Gaps |= MeasurementGap.EmptyMaterialSlot;
                        using var so = new SerializedObject(renderer);
                        var slot = so.FindProperty($"m_Materials.Array.data[{i}]");
                        if (slot == null || slot.objectReferenceInstanceIDValue != 0) BindingGap("Missing serialized material.");
                        if (meshRenderer) Gap(work, "Missing draw material.");
                        continue;
                    }
                    if (meshRenderer) meshMaterials.Add(material);
                    if (mesh && mesh.subMeshCount > 0)
                    {
                        Count(Metric.Submissions,1);
                        if (material.shader)
                        {
                            if (!signatures.TryGetValue(material,out var key)) signatures.Add(material,key = DrawKey(material));
                            draws.TryGetValue(key,out var count);
                            draws[key] = (count.active + (active ? 1 : 0),count.total + 1);
                        }
                        int sub = Math.Min(i, mesh.subMeshCount - 1);
                        if (mesh.GetTopology(sub) != MeshTopology.Triangles || !material.shader || material.passCount <= 0)
                            Gap(geometry,"Unknown pass or topology.");
                        else
                        {
                            long refs = mesh.GetIndexCount(sub);
                            long triangles = refs / 3;
                            if (i < mesh.subMeshCount)
                            {
                                stats.GeometryTriangles += triangles;
                                if (active) stats.ActiveGeometryTriangles += triangles;
                            }
                            for (int pass = 0; pass < material.passCount; ++pass)
                            {
                                var mode = material.shader.FindPassTagValue(pass,LightMode).name;
                                if (!string.IsNullOrEmpty(mode) && !material.GetShaderPassEnabled(mode)) continue;
                                switch (mode?.ToUpperInvariant())
                                {
                                    // lilToon's Never pass only retains include dependencies in the Editor.
                                    case "NEVER": case "META": continue;
                                    case "FORWARDADD": stats.AdditiveTriangles += triangles; break;
                                    case "SHADOWCASTER": stats.ShadowTriangles += triangles; break;
                                    case "DEPTHONLY": case "DEPTHNORMALS": stats.DepthTriangles += triangles; break;
                                    case "DEFERRED": case "MOTIONVECTORS": case "PREPASSBASE": case "PREPASSFINAL":
                                        stats.OtherTriangles += triangles; break;
                                    case "FORWARDBASE": case "ALWAYS":
                                    case "" when material.shader.name is "Unlit/Color" or "Unlit/Texture":
                                    case null when material.shader.name is "Unlit/Color" or "Unlit/Texture":
                                        Count(Metric.Triangles,triangles);
                                        Count(Metric.Vertices,refs);
                                        break;
                                    default:
                                        stats.OtherTriangles += triangles;
                                        var unclassified = owner;
                                        unclassified.Append(material.shader.name); unclassified.Append(pass); unclassified.Append(ref refs);
                                        unclassified.Append(unchecked((int)material.ComputeCRC()));
                                        Gap(geometry,"Unclassified render pass.",unclassified);
                                        break;
                                }
                            }
                        }
                    }
                    AddMaterial(material);
                }
            }
            current = null;
            stats.Materials = meshMaterials.Count;
            foreach (var collider in root.GetComponentsInChildren<MeshCollider>(true))
                if (collider.sharedMesh) AddMesh(collider.sharedMesh);
            if (storage != null) foreach (var mesh in storage.Held) if (mesh) AddMesh(mesh);
            var edits = transfers?.Count > 0 ? transfers.ToLookup(t => t.Clip) : null;
            var clips = new HashSet<(int, AnimationClip)>();
            var writers = new HashSet<(int,string,Type,string,bool)>();
            if (graph.Refusal != AvatarAnimationRefusal.None)
                Gap(Bit(Metric.Bindings) | images | Bit(Metric.Mesh) | Bit(Metric.Exposure), "Controller coverage incomplete.");
            foreach (var layer in graph.Layers)
                foreach (var clip in layer.Clips) Visit(layer.NestedRoot ? indices[layer.NestedRoot.transform] : 0, clip);
            foreach (var animator in root.GetComponentsInChildren<Animator>(true))
                if (animator.runtimeAnimatorController)
                    foreach (var clip in animator.runtimeAnimatorController.animationClips) Visit(indices[animator.transform], clip);
            stats.BindingCount = writers.Count;
            totals[(int)Metric.Bindings] = writers.Count;

            void Visit(int ordinal, AnimationClip clip)
            {
                if (!clip || !clips.Add((ordinal,clip))) return;
                var moves = edits?[clip];
                foreach (var b in AnimationUtility.GetCurveBindings(clip))
                    if (moves?.Any(t => t.Old.Equals(b)) != true) Writer(b,false);
                foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    if (moves?.Any(t => t.Old.Equals(b)) != true) Objects(b,AnimationUtility.GetObjectReferenceCurve(clip,b));
                if (moves != null) foreach (var t in moves)
                    if (t.Destination is EditorCurveBinding to)
                    {
                        if (t.Objects == null) Writer(to,false);
                        else Objects(to,t.Objects);
                    }
                void Writer(EditorCurveBinding b,bool objects)
                {
                    if (typeof(Renderer).IsAssignableFrom(b.type)) writers.Add((ordinal,b.path,b.type,b.propertyName,objects));
                }
                void Objects(EditorCurveBinding b,ObjectReferenceKeyframe[] keys)
                {
                    Writer(b,true);
                    owner = Hash128.Compute(b.path);
                    owner.Append(ordinal);
                    owner.Append(b.propertyName);
                    owner.Append(clip.name);
                    foreach (var key in keys)
                    {
                        owner.Append(key.time);
                        if (key.value is Material m && m) AddMaterial(m);
                        else if (key.value is Mesh shape && shape) AddMesh(shape);
                        else if (key.value is Texture t && t) AddTexture(t);
                    }
                }
            }
            void AddMesh(Mesh value)
            {
                if (!meshes.Add(value)) return;
                var size = storage?.Retained(value) ?? new MeshStorage.Payload(value);
                checked
                {
                    stats.MeshBytes += size.Bytes;
                    stats.ShapeBytes += size.Shapes;
                    stats.ChangedShapeEntries += size.Entries;
                    stats.DenseShapeBound += size.Dense;
                    if (value.isReadable && value.bindposeCount > 0)
                        stats.SkinWeightBytes += value.GetAllBoneWeights().Length * 8L + value.GetBonesPerVertex().Length;
                }
                if (!size.Known) Gap(Bit(Metric.Mesh),"Unreadable blend shapes.",Asset(value));
            }
            void AddTexture(Texture texture, Material material = null,int id = 0)
            {
                bool streamed = texture is Texture2D image && image.streamingMipmaps || texture is Cubemap cube && cube.streamingMipmaps;
                if (streamed)
                {
                    var stamp = StreamId(texture);
                    if (!stamp.isValid) Gap(Bit(Metric.Exposure), "Streaming origin unknown.");
                    else
                    {
                        if (!demand.TryGetValue(stamp, out var users)) demand.Add(stamp, users = new HashSet<Hash128>());
                        if (current && !consumer.isValid)
                        {
                            consumer = Consumer(current,geometrySource,batches?.BoundsOf(current));
                            consumer.Append(AnimationUtility.CalculateTransformPath(current.transform,root.transform));
                        }
                        var use = current ? consumer : owner;
                        if (material)
                        {
                            use.Append(SamplingRole(material,id));
                            var scale = material.GetTextureScale(id);
                            var offset = material.GetTextureOffset(id);
                            use.Append(ref scale); use.Append(ref offset);
                        }
                        users.Add(use);
                    }
                }
                if (!textures.Add(texture)) return;
                long bytes = AvatarFootprint.FullChainBytes(texture);
                if (bytes > 0)
                {
                    stats.TextureBytes = checked(stats.TextureBytes + bytes);
                    if (streamed) stats.StreamingBytes = checked(stats.StreamingBytes + bytes);
                }
                else
                {
                    Gaps |= MeasurementGap.UnknownTextureSize;
                    if (!RecordUnknown(texture)) Gaps |= MeasurementGap.UnidentifiedTexture;
                    Gap(images, "Unmeasured texture.");
                }
            }
            void BindingGap(string reason)
            {
                Gaps |= MeasurementGap.TextureBindingsChanged;
                Gap(images | Bit(Metric.Exposure), reason);
            }
            void AddMaterial(Material material)
            {
                if (seen.TryGetValue(material, out var existing))
                {
                    foreach (var image in existing.bound) AddTexture(image.texture,material,image.id);
                    foreach (var key in existing.missing) Missing(key);
                    return;
                }
                var bound = new List<(Texture,int)>();
                var missing = new List<Hash128>();
                seen.Add(material,(bound,missing));
                var shader = material.shader;
                if (!shader) { Gaps |= MeasurementGap.MissingShader; Gap(images | work,"Missing shader."); return; }
                first.Clear();
                declared.Clear();
                saved.Clear();
                material.GetTexturePropertyNameIDs(ids);
                foreach (int id in ids)
                {
                    var texture = material.GetTexture(id);
                    if (!first.TryAdd(id, texture)) BindingGap("Duplicate texture property.");
                    if (!texture) continue;
                    bound.Add((texture,id));
                    AddTexture(texture,material,id);
                }
                for (int i = 0; i < shader.GetPropertyCount(); i++)
                {
                    if (shader.GetPropertyType(i) != ShaderPropertyType.Texture) continue;
                    int id = shader.GetPropertyNameId(i);
                    if (!declared.Add(id)) BindingGap("Duplicate shader declaration.");
                    if (!first.TryGetValue(id,out var value)) BindingGap("Unlisted texture property.");
                    else if (value) ++stats.DeclaredTextureBindings;
                }
                using var so = new SerializedObject(material);
                var entries = so.FindProperty("m_SavedProperties.m_TexEnvs");
                if (entries == null) BindingGap("Saved texture list unavailable.");
                else for (int i = 0; i < entries.arraySize; ++i)
                {
                    var pair = entries.GetArrayElementAtIndex(i);
                    string name = pair.FindPropertyRelative("first").stringValue;
                    int id = Shader.PropertyToID(name);
                    if (!saved.Add(id)) BindingGap("Duplicate saved texture property.");
                    var property = pair.FindPropertyRelative("second.m_Texture");
                    if (property.objectReferenceValue is Texture image && image)
                    {
                        if (!declared.Contains(id)) ++stats.SavedTextureAssignments;
                        if (!first.TryGetValue(id,out var value) || value != image)
                        {
                            bound.Add((image,id));
                            AddTexture(image,material,id);
                        }
                    }
                    else if (property.objectReferenceInstanceIDValue != 0)
                    {
                        ++stats.MissingTextureReferences;
                        var key = Asset(MaterialPolicyInputs.Original(material));
                        if (key.isValid)
                        {
                            key.Append(shader.name); key.Append(name.Length); key.Append(name);
                            key.Append(declared.Contains(id) ? 1 : 0);
                            key.Append(unchecked((int)material.ComputeCRC()));
                        }
                        missing.Add(key);
                        Missing(key);
                    }
                    else if (!declared.Contains(id)) ++stats.EmptySavedTextures;
                }
                material.GetTexturePropertyNameIDs(ids);
                if (first.Count != ids.Count) BindingGap("Texture list changed during measurement.");
                foreach (int id in ids)
                {
                    if (!first.TryGetValue(id, out var initial) || material.GetTexture(id) != initial)
                        BindingGap("Texture list changed during measurement.");
                    first.Remove(id);
                }
            }
            void Missing(Hash128 key)
            {
                if (key.isValid) key.Append(ref owner);
                Gap(images | Bit(Metric.Exposure),"Missing saved texture reference.",key);
            }
        }

        private bool RecordUnknown(Texture texture)
        {
            if (!EditorUtility.IsPersistent(texture) || texture.width <= 0 || texture.height <= 0 ||
                texture.mipmapCount <= 0 || texture.graphicsFormat == UnityEngine.Experimental.Rendering.GraphicsFormat.None ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(texture, out string guid, out long local) ||
                !Guid.TryParse(guid, out var asset) || asset == Guid.Empty || local == 0) return false;
            var path = AssetDatabase.GetAssetPath(texture);
            if (string.IsNullOrEmpty(path)) return false;
            var dependency = AssetDatabase.GetAssetDependencyHash(path);
            if (!dependency.isValid) return false;
            var descriptor = default(RenderTextureDescriptor);
            int layers = 1;
            switch (texture)
            {
                case RenderTexture rt:
                    descriptor = rt.descriptor;
                    if (descriptor.useDynamicScale) return false;
#if UNITY_6000_0_OR_NEWER
                    if (descriptor.useDynamicScaleExplicit) return false;
#endif
                    layers = descriptor.volumeDepth;
                    break;
                case Texture2DArray array: layers = array.depth; break;
                case CubemapArray cubes: layers = cubes.cubemapCount; break;
                case Texture3D volume: layers = volume.depth; break;
                case Texture2D _:
                case Cubemap _: break;
                default: return false;
            }
            if (layers <= 0) return false;
            var stamp = new Hash128();
            stamp.Append(guid);
            stamp.Append(ref local);
            stamp.Append(ref dependency);
            stamp.Append(texture.GetType().FullName);
            stamp.Append(texture.width);
            stamp.Append(texture.height);
            stamp.Append(layers);
            stamp.Append((int)texture.graphicsFormat);
            stamp.Append(texture.mipmapCount);
            var image = texture.imageContentsHash;
            stamp.Append(ref image);
            stamp.Append(unchecked((int)texture.updateCount));
            stamp.Append(EditorUtility.GetDirtyCount(texture));
            stats.UnknownTextures ??= new HashSet<(Hash128, RenderTextureDescriptor)>();
            return stats.UnknownTextures.Add((stamp, descriptor));
        }
    }
}
