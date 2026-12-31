using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    // The original slots must still exist while later passes resolve their committed animation bindings.
    internal sealed class PreparedRendererBatches
    {
        private sealed class Output
        {
            internal RendererBatch Batch;
            internal Mesh Mesh;
            internal Material[] Materials;
            internal Transform[] Bones;
            internal float[] Weights;
            internal Bounds Bounds;
            internal long Bytes;
            internal Hash128 Geometry;
            internal string[] TupleKeys;
            internal string[] Keys;
        }

        private readonly List<Output> outputs = new();
        private readonly MaterialPolicies policies;
        private readonly string consent;
        private readonly string downstreamSettings;
        private readonly IReadOnlyList<D4rkPredictedGroup> predictions;
        private readonly Dictionary<Texture, (uint, Hash128, FilterMode, TextureWrapMode, TextureWrapMode, float, int)> textures = new();
        internal readonly HashSet<int> Orders;
        internal readonly long ReservedMeshBytes;
        private bool published;

        internal PreparedRendererBatches(AmusePlatformFinishState state, AtlasAnalysisResult analysis,
            Dictionary<Renderer, AtlasRendererOutput> sources, List<Object> pending, SurfaceOptions settings,
            D4rkCapture downstream)
        {
            policies = analysis.Policies;
            consent = settings.Inputs;
            predictions = D4rkMergeRule.Predict(downstream);
            downstreamSettings = SurfaceOffers.D4rkInputs(settings.gameObject, downstream.Presence);
            Orders = analysis.Parameters.BatchOrders;
            foreach (var batch in analysis.Parameters.SelectedBatches)
            {
                var output = new Output { Batch = batch };
                output.Mesh = JoinedMeshBuilder.Build(batch, sources, out output.Bones, out output.Weights);
                pending.Add(output.Mesh);
                state.AmuseOwnedObjects.Add(output.Mesh);
                output.Geometry = GeneratedPageBindings.MeshContent(output.Mesh);
                output.Bytes = MeshStorage.Bytes(output.Mesh);
                if (output.Bones.Length > 0) output.Bytes = checked(output.Bytes + output.Mesh.GetAllBoneWeights().Length * 8L + output.Mesh.vertexCount);
                if (output.Bytes > batch.Bytes) throw Changed();
                output.Materials = batch.Groups.Select(g => MaterialAt(batch.Slots[g[0]])).ToArray();
                output.Keys = output.Materials.Select(MergeUseCapture.StockKey).ToArray();
                if (batch.Animation != null)
                {
                    output.TupleKeys = batch.Animation.Prepared.OrderBy(p => p.Key).Select(p => MergeUseCapture.StockKey(p.Value)).ToArray();
                    foreach (var material in batch.Animation.Prepared.Values.Concat(batch.Animation.Sources.SelectMany(t => t.Select(s => s.Material))))
                    foreach (int property in material.GetTexturePropertyNameIDs())
                        if (material.GetTexture(property) is Texture texture) textures[texture] = Sampling(texture);
                }
                foreach (var material in output.Materials.Concat(batch.Plan.Orders.Select(o => batch.Slots[o].Material)))
                foreach (int property in material.GetTexturePropertyNameIDs())
                    if (material.GetTexture(property) is Texture texture) textures[texture] = Sampling(texture);
                if (batch.Survivor is SkinnedMeshRenderer skin)
                {
                    output.Bounds = skin.localBounds;
                    foreach (var r in batch.Renderers.Cast<SkinnedMeshRenderer>()) output.Bounds.Encapsulate(r.localBounds);
                }
                ReservedMeshBytes = checked(ReservedMeshBytes + batch.Bytes);
                outputs.Add(output);
            }

            Material MaterialAt(MergeUseOutcome slot)
            {
                var source = sources[slot.Renderer];
                return (source.NewSlots ?? source.Slots)[slot.SlotIndex];
            }
        }

        private static (uint, Hash128, FilterMode, TextureWrapMode, TextureWrapMode, float, int) Sampling(Texture t) =>
            (t.updateCount, t.imageContentsHash, t.filterMode, t.wrapModeU, t.wrapModeV, t.mipMapBias, t.anisoLevel);

        internal void Validate(GameObject root, AmusePlatformFinishState state)
        {
            var settings = SurfaceOptions.For(root);
            if (!SurfaceOffers.Standalone(settings) || consent != settings.Inputs) throw Changed();
            var bindings = state.AnimatorBindings;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            if (graph.Refusal != AvatarAnimationRefusal.None) throw Changed();
            var current = state.ArtistPolicy.Capture(root, graph);
            var downstream = MergePass.CaptureD4rk(root, bindings, state.Lifecycle?.BuildPath ?? AmuseBuildPath.NonPlayNdmfBuild);
            // Other page and row writes may already be visible. Do not take them as a new baseline.
            if (SurfaceOffers.D4rkInputs(root, downstream.Presence) != downstreamSettings) throw Changed();
            var livePredictions = D4rkMergeRule.Predict(downstream);
            if (livePredictions.Count != predictions.Count) throw Changed();
            for (int i = 0; i < predictions.Count; ++i)
                if (!predictions[i].RendererIndices.SequenceEqual(livePredictions[i].RendererIndices)) throw Changed();
            MergeUseCapture.RefreshAttestation();
            var slots = MergeAnalysis.CaptureForMerge(root, graph, bindings, current);
            var writers = outputs.Any(o => o.Batch.Animation != null)
                ? SurfaceAnimationCapture.Capture(root, graph, bindings, slots) : null;
            var facts = RendererJoinCapture.Capture(root, graph, bindings, slots, current, downstream, writers).ToDictionary(f => f.Index);
            foreach (var output in outputs)
            {
                if (output.Batch.Animation != null)
                {
                    var animation = output.Batch.Animation;
                    if (!output.TupleKeys.SequenceEqual(animation.Prepared.OrderBy(p => p.Key).Select(p => MergeUseCapture.StockKey(p.Value))))
                        throw Changed();
                    for (int t = 0; t < animation.Sources.Length; t++)
                    for (int k = 0; k < animation.Sources[t].Length; k++)
                    {
                        var original = animation.Sources[t][k];
                        if (original.Material == null || MergeUseCapture.StockKey(original.Material) != animation.Ingredients[t][k].StockKey)
                            throw Changed();
                    }
                }
                foreach (var old in output.Batch.Plan.Members)
                {
                    if (!facts.TryGetValue(old.Index, out var live) || !old.Matches(live)) throw Changed();
                    foreach (int order in old.Orders) if (!current[order].Equals(policies[order])) throw Changed();
                }
                if (output.Mesh == null || GeneratedPageBindings.MeshContent(output.Mesh) != output.Geometry ||
                    !output.Keys.SequenceEqual(output.Materials.Select(MergeUseCapture.StockKey))) throw Changed();
            }
            foreach (var pair in textures) if (pair.Key == null || !pair.Value.Equals(Sampling(pair.Key))) throw Changed();
            if (!RendererJoinOffers.SamePrediction(downstream, outputs.Select(o => o.Batch),
                root.GetComponentsInChildren<Renderer>(true), new HashSet<Renderer>())) throw Changed();
        }

        internal bool TryInspection(Renderer renderer, int slot, out Mesh geometry, out Material material)
        {
            foreach (var output in outputs)
            for (int index = 0; index < output.Batch.Groups.Count; ++index)
            {
                var range = output.Mesh.GetSubMesh(index);
                foreach (int order in output.Batch.Groups[index])
                {
                    var source = output.Batch.Slots[order];
                    int count = checked((int)UnityRendererGeometryExtractor.SharedMeshOf(source.Renderer).GetIndexCount(source.SlotIndex));
                    if (source.Renderer == renderer && source.SlotIndex == slot)
                    {
                        // Only the disposable inspection mesh is narrowed, never an avatar or a build output.
                        range.indexCount = count;
                        geometry = output.Mesh;
                        geometry.SetSubMesh(0, range, UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds);
                        material = output.Materials[index];
                        return true;
                    }
                    range.indexStart += count;
                }
            }
            geometry = null;
            material = null;
            return false;
        }

        private static InvalidOperationException Changed() => new InvalidOperationException("The prepared renderer join changed before publication.");

        internal Bounds? BoundsOf(Renderer renderer)
        {
            foreach (var o in outputs)
                if (o.Batch.Survivor == renderer) return renderer is SkinnedMeshRenderer ? o.Bounds : o.Mesh.bounds;
            return null;
        }

        internal void PreviewParts(IEnumerable<CompilerDetail> rows,Action<CompilerDetail,Mesh,Material,int> preview)
        {
            foreach (var output in outputs)
            foreach (var row in rows)
            for (int i = 0; i < output.Batch.Groups.Count; ++i)
                if (output.Batch.Groups[i].Contains(row.Order)) preview(row,output.Mesh,output.Materials[i],i);
        }

        internal void Project(Dictionary<Renderer,(Mesh Mesh,Material[] Slots)> staged)
        {
            foreach (var output in outputs)
                foreach (var renderer in output.Batch.Renderers)
                    staged.Add(renderer, renderer == output.Batch.Survivor ? (output.Mesh,output.Materials) : default);
        }

        internal void CollectTransfers(List<CurveTransfer> transfers)
        {
            foreach (var output in outputs) if (output.Batch.Animation != null) MergeCurveRewrite.CollectBatch(output.Batch, transfers);
        }

        internal void Publish(AmusePlatformFinishState state, List<Object> replaced, HashSet<Object> keepAlive)
        {
            foreach (var output in outputs)
            {
                var batch = output.Batch;
                var survivor = batch.Survivor;
                long bytes = output.Bytes;
                foreach (var record in batch.Records(bytes))
                {
                    state.MergeGroups.Add(record);
                    state.MergedUseCount += record.Uses.Count;
                }
                state.MergeAddedBytes = checked(state.MergeAddedBytes + bytes);
                ReplacedObjectCleanup.Register(ObjectRegistry.ActiveRegistry,
                    UnityRendererGeometryExtractor.SharedMeshOf(survivor), output.Mesh, keepAlive);
                var renderers = batch.Renderers.ToArray();
                foreach (var renderer in renderers) replaced.Add(UnityRendererGeometryExtractor.SharedMeshOf(renderer));
                if (survivor is SkinnedMeshRenderer skin)
                {
                    skin.sharedMesh = output.Mesh;
                    skin.bones = output.Bones;
                    skin.localBounds = output.Bounds;
                    for (int i = 0; i < output.Weights.Length; ++i) skin.SetBlendShapeWeight(i, output.Weights[i]);
                }
                else survivor.GetComponent<MeshFilter>().sharedMesh = output.Mesh;
                survivor.sharedMaterials = output.Materials;
                for (int i = 1; i < renderers.Length; ++i)
                {
                    var filter = renderers[i].GetComponent<MeshFilter>();
                    Object.DestroyImmediate(renderers[i]);
                    if (filter != null) Object.DestroyImmediate(filter);
                }
            }
            published = true;
        }

        internal void Release(AmusePlatformFinishState state)
        {
            if (published) return;
            foreach (var output in outputs)
                if (output.Mesh != null && state.AmuseOwnedObjects.Remove(output.Mesh)) Object.DestroyImmediate(output.Mesh);
        }
    }
}
