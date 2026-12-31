using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed partial class CompilerPortfolio
    {
        private MaterialPolicies policies;
        private D4rkCapture downstream;
        private MeshStorage storage;
        private MergeD4rkSharing sharing;
        private readonly HashSet<int> possibleDownstream = new();

        private void CaptureStack()
        {
            downstream = MergePass.CaptureD4rk(Root,state.AnimatorBindings,state.Lifecycle.BuildPath);
            // SharingOf maps the predictor's mesh-only indices to the full renderer inventory.
            sharing = MergeAnalysis.SharingOf(Root, downstream, input.Renderers);
            if (downstream.Presence != D4rkPresence.PendingStandard) return;
            int index = 0;
            for (int i = 0; i < input.Renderers.Length; ++i)
                if (input.Renderers[i] is MeshRenderer or SkinnedMeshRenderer &&
                    D4rkMergeRule.MayMerge(downstream,downstream.Renderers[index++])) possibleDownstream.Add(i);
        }

        private StackEffect Overlap(int[] orders)
        {
            if (downstream.Presence == D4rkPresence.Absent) return StackEffect.Independent;
            if (downstream.Presence != D4rkPresence.PendingStandard ||
                orders.Any(i => possibleDownstream.Contains(input.Uses[i].Renderer) || sharing.Renderers.ContainsKey(input.Uses[i].Renderer))) return StackEffect.NeedsComparison;
            return StackEffect.Independent;
        }
        private GameObject Root => context.AvatarRootObject;
        private int[] RenderersOf(IEnumerable<int> slots) => slots.Select(i => input.Uses[i].Renderer).Distinct().OrderBy(i => i).ToArray();
        private string[] Writers(IEnumerable<int> slots) => RenderersOf(slots).Select(i => "mesh:" + i).ToArray();
        private string Key(string kind, IEnumerable<int> orders)
        {
            var hash = Hash128.Compute("recipe:1:" + kind);
            foreach (var i in orders)
            {
                var use = input.Uses[i];
                hash.Append(use.Renderer);
                hash.Append(use.Slot);
                var slot = input.Slots[i];
                if (slot.Material)
                {
                    hash.Append(slot.Material.shader.name);
                    hash.Append(unchecked((int)slot.Material.ComputeCRC()));
                }
            }
            foreach (int r in RenderersOf(orders))
            {
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(input.Renderers[r]);
                if (mesh && mesh.isReadable) hash.Append(GeneratedPageBindings.MeshContent(mesh).ToString());
            }
            return hash.ToString();
        }

        private void Stock()
        {
            storage = new MeshStorage(Root,graph);
            ShareMeshes();
            foreach (bool reorder in new[] { false,true })
            {
                var analysis = MergeAnalysis.Analyze(Root,graph,state.AnimatorBindings,
                    new MergePlanSettings(AtlasBudgetLimits.Provider().PeakTemporaryBytes,reorder),downstream,
                    artist:state.ArtistPolicy,selectGroups: Filter);
                if (analysis.Plan.Groups.Count == 0) continue;
                var orders = analysis.Plan.Groups.SelectMany(g => g.UseIndices.Select(i => analysis.Uses[i].CaptureOrder)).ToArray();
                int removed = analysis.Plan.Groups.Sum(g => g.UseIndices.Count - g.MeshParts.Count);
                if (removed == 0 || orders.Any(i => !policies[i].Allows(Exclusion.Merge))) continue;
                string shape = string.Join(";",analysis.Plan.Groups.Select(g => string.Join(",",g.UseIndices.Select(i => analysis.Uses[i].CaptureOrder))));
                var d = new long[(int)Metric.Count];
                d[(int)Metric.AllSubmissions] = -removed;
                foreach (var g in analysis.Plan.Groups)
                {
                    var r = analysis.AdmittedOutcomes[g.UseIndices[0]].Renderer;
                    if (r.enabled && r.gameObject.activeInHierarchy && !r.forceRenderingOff)
                        d[(int)Metric.Submissions] -= g.UseIndices.Count - 1;
                }
                foreach (int index in RenderersOf(orders))
                {
                    var owner = input.Renderers[index];
                    var mesh = UnityRendererGeometryExtractor.SharedMeshOf(owner);
                    var size = storage.Retained(mesh);
                    long repacked = MeshStorage.Bytes(mesh,repack:true) - size.Dense + size.Shapes;
                    d[(int)Metric.Mesh] += repacked - (storage.IsHeld(mesh,new HashSet<Renderer> { owner }) ? 0 : size.Bytes);
                }
                Add(Key("stock:" + shape,orders), "Stock material reuse", orders,removed,d,Writers(orders),stage =>
                {
                    MergeWrite.PrepareCompiler(Root,analysis,(r,mesh,slots) =>
                    {
                        stage.Own(mesh);
                        stage.Assign(r,mesh,slots);
                    },stage.Transfers);
                },effect:Overlap(orders));
            }
            Native(null);
        }

        private MergePlan Filter(IReadOnlyList<CapturedMergeUse> uses, MergePlan plan)
        {
            var rejected = new Dictionary<int,(MergeUseRefusal,string)>();
            for (int i = 0; i < plan.Groups.Count; i++)
            {
                var group = plan.Groups[i];
                var orders = group.UseIndices.Select(j => uses[j].CaptureOrder).OrderBy(j => j).ToArray();
                if (group.Mode != MergeGroupMode.WithinRenderer ||
                    !SafeCollapse(orders, group.Tuples != null)) rejected[i] = (MergeUseRefusal.Selection,"Ordering or binding conflict.");
            }
            return rejected.Count == 0 ? plan : MergeAnalysis.Drop(uses,plan,rejected);
        }

        private bool SafeCollapse(int[] orders, bool tuple = false)
        {
            if (orders.Length < 2) return false;
            int first = orders[0], last = orders[orders.Length - 1];
            var renderer = input.Slots[first].Renderer;
            if (input.Slots[last].Renderer != renderer || renderer.HasPropertyBlock() || renderer.GetComponent<Cloth>()) return false;
            var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
            if (!mesh || !mesh.isReadable || mesh.subMeshCount != renderer.sharedMaterials.Length) return false;
            for (int i = first; i < input.Slots.Count && input.Slots[i].Renderer == renderer; i++)
            {
                var item = input.Slots[i];
                if (!policies[i].Allows(Exclusion.Merge) || item.Use == null || item.Use.Swapped && (!tuple || Array.BinarySearch(orders,i) < 0) ||
                    item.Use.PropertyBlockSlots.Count != 0 || RendererJoinCapture.ReadsVertexId(item.Material)) return false;
                if (i > last || Array.BinarySearch(orders,i) >= 0) continue;
                if (!(renderer is MeshRenderer) || !Opaque(item)) return false;
                foreach (int moved in orders)
                    if (moved > i && (!Opaque(input.Slots[moved]) ||
                        mesh.GetSubMesh(item.SlotIndex).bounds.Intersects(mesh.GetSubMesh(input.Slots[moved].SlotIndex).bounds))) return false;
            }
            return true;

            bool Opaque(MergeUseOutcome slot) => MergeUseCapture.SingleOpaquePass(slot) &&
                slot.Use.RenderQueue == input.Slots[first].Use.RenderQueue &&
                (!slot.Material.HasProperty("_StencilPass") || slot.Material.GetInt("_StencilPass") == 0) &&
                (!slot.Material.HasProperty("_OffsetFactor") || slot.Material.GetFloat("_OffsetFactor") == 0) &&
                (!slot.Material.HasProperty("_OffsetUnits") || slot.Material.GetFloat("_OffsetUnits") == 0);
        }

        private void ShareMeshes()
        {
            var held = RendererJoinCapture.References(Root,graph,out bool missing);
            if (missing) return;
            var sources = new Dictionary<(Hash128,int), (int Index,Mesh Mesh)>();
            var renderers = input.Renderers;
            var groups = input.Uses.Select((u,i) => (u.Renderer,i)).GroupBy(t => t.Renderer);
            foreach (var group in groups)
            {
                int r = group.Key;
                var renderer = renderers[r];
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                var orders = group.Select(t => t.i).ToArray();
                int isolation = policies[orders[0]].IsolatedGroup;
                if (!mesh || !mesh.isReadable || held.Contains(mesh) || held.Contains(renderer) || renderer.GetComponent<Cloth>() ||
                    renderer is MeshRenderer mr && (mr.additionalVertexStreams || held.Contains(mr.GetComponent<MeshFilter>())) ||
                    storage.IsHeld(mesh,new HashSet<Renderer>{ renderer }) ||
                    orders.Any(i => !policies[i].Allows(Exclusion.Exact) || policies[i].IsolatedGroup != isolation)) continue;
                var key = (GeneratedPageBindings.MeshContent(mesh),isolation);
                if (!sources.TryGetValue(key,out var first)) { sources.Add(key,(r,mesh)); continue; }
                if (mesh == first.Mesh || !Identical(mesh,first.Mesh)) continue;
                var cost = new long[(int)Metric.Count];
                cost[(int)Metric.Mesh] = -storage.Retained(mesh).Bytes;
                Add(Key("mesh:" + first.Index,orders),"Shared mesh storage",orders,0,cost,new[] { "mesh:" + r, "mesh:" + first.Index },stage =>
                {
                    if (UnityRendererGeometryExtractor.SharedMeshOf(renderers[first.Index]) != first.Mesh ||
                        UnityRendererGeometryExtractor.SharedMeshOf(renderer) != mesh || !Identical(mesh,first.Mesh))
                        throw new InvalidOperationException("A shared mesh changed before publication.");
                    stage.Assign(renderer,first.Mesh,renderer.sharedMaterials);
                });
            }
        }

        private static bool Identical(Mesh a, Mesh b)
        {
            if (a.vertexCount != b.vertexCount || a.indexFormat != b.indexFormat || a.subMeshCount != b.subMeshCount ||
                !a.bounds.Equals(b.bounds) || a.blendShapeCount != b.blendShapeCount ||
                !a.GetVertexAttributes().SequenceEqual(b.GetVertexAttributes()) || !a.bindposes.SequenceEqual(b.bindposes) ||
                !a.GetBonesPerVertex().SequenceEqual(b.GetBonesPerVertex()) || !a.GetAllBoneWeights().SequenceEqual(b.GetAllBoneWeights())) return false;
            using var left = Mesh.AcquireReadOnlyMeshData(a);
            using var right = Mesh.AcquireReadOnlyMeshData(b);
            for (int i = 0; i < a.vertexBufferCount; i++)
                if (!left[0].GetVertexData<byte>(i).AsReadOnlySpan().SequenceEqual(right[0].GetVertexData<byte>(i).AsReadOnlySpan())) return false;
            if (!left[0].GetIndexData<byte>().AsReadOnlySpan().SequenceEqual(right[0].GetIndexData<byte>().AsReadOnlySpan())) return false;
            for (int i = 0; i < a.subMeshCount; i++) if (!a.GetSubMesh(i).Equals(b.GetSubMesh(i))) return false;
            if (a.blendShapeCount == 0) return true;
            var values = Enumerable.Range(0,6).Select(i => new Vector3[a.vertexCount]).ToArray();
            for (int i = 0; i < a.blendShapeCount; i++)
            {
                if (a.GetBlendShapeName(i) != b.GetBlendShapeName(i) || a.GetBlendShapeFrameCount(i) != b.GetBlendShapeFrameCount(i)) return false;
                for (int j = 0; j < a.GetBlendShapeFrameCount(i); j++)
                {
                    if (a.GetBlendShapeFrameWeight(i,j) != b.GetBlendShapeFrameWeight(i,j)) return false;
                    a.GetBlendShapeFrameVertices(i,j,values[0],values[1],values[2]);
                    b.GetBlendShapeFrameVertices(i,j,values[3],values[4],values[5]);
                    for (int k = 0; k < 3; k++) if (!values[k].SequenceEqual(values[k+3])) return false;
                }
            }
            return true;
        }

        private NativePlan Native(string requested)
        {
            var budget = new SelectionBudget(AtlasBudgetLimits.Provider().AvatarRetainedBytes, safe:false);
            return NativePlan.Analyze(Root,graph,state.AnimatorBindings,true,false,default,
                new NativeTextureOptions(false,false,false,false),budget,g => state.ArtistPolicy.Capture(Root,g),
                (slots,candidates,policySet) =>
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        var c = candidates[i];
                        if (c.WorkSaved <= 0 || c.Error != 0 || c.Costs.Count != 0) continue;
                        var orders = c.Uses.ToArray();
                        var id = Key("native:" + i, orders);
                        if (requested == id) return RetainedSelection.SelectOne(candidates,i);
                        if (requested != null) continue;
                        var d = new long[(int)Metric.Count];
                        d[(int)Metric.AllReadSlots] = -orders.Length;
                        d[(int)Metric.ReadSlots] = -orders.Count(o => slots[o].Renderer.enabled && slots[o].Renderer.gameObject.activeInHierarchy);
                        Add(id,"Exact static effect removal",orders,0,d,Writers(orders),stage =>
                        {
                            var live = Native(id);
                            var assignments = live.Prepare(Root,state.AnimatorBindings,stage.NativeOwned,
                                () => live.ChangeCount == 1 && compiler.enabled);
                            if (assignments == null) { stage.Refusal = "Static input changed."; return; }
                            foreach (var pair in assignments) stage.Assign(pair.Key,UnityRendererGeometryExtractor.SharedMeshOf(pair.Key),pair.Value);
                        });
                    }
                    return RetainedSelection.SelectOne(candidates,-1);
                },null,null,false,new NativeMapOptions(false,false,false,false,true,false),true);
        }
    }
}
