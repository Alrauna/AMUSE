using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed partial class CompilerPortfolio
    {
        // Leave independent renderers and their controls intact. Only a verified downstream
        // cohort can make sharing alone profitable, and only the final SDK result earns credit.
        private void IndependentPairs()
        {
            if (Receipt?.Measuring != true && Receipt?.Review == null) return;
            if (downstream.Presence is not (D4rkPresence.Absent or D4rkPresence.PendingStandard))
            { blockers.Add("Cannot verify the texture selector after downstream shader or mesh changes."); return; }
            var groups = new Dictionary<(int,string,string,string,string),List<(int order,ParameterCapture capture)>>();
            int considered = 0, offered = 0;
            for (int i = 0; i < input.Slots.Count; ++i)
            {
                var slot = input.Slots[i];
                var material = slot.Material;
                if (!input.Uses[i].Writable || material.mainTexture is not Texture2D ||
                    !policies[i].Allows(Exclusion.Merge | Exclusion.Exact) || !MergeUseCapture.StaticSurface(slot)) continue;
                if (!AtlasMeshBuilder.HasSpareRow(UnityRendererGeometryExtractor.SharedMeshOf(slot.Renderer)))
                { blockers.Add("Texture selection needs a free UV0.z."); continue; }
                if (material.GetFloat("_UseParallax") != 0 || !material.GetVector("_MainTex_ScrollRotate").Equals(Vector4.zero) ||
                    !material.mainTextureScale.Equals(Vector2.one) || !material.mainTextureOffset.Equals(Vector2.zero) ||
                    material.GetFloat("_ShiftBackfaceUV") != 0) continue;
                if (!ParameterCapture.TryCapture(slot,policies[i],false,out var capture,out _,projectSettings:policies[i].Allows(Exclusion.Bake))) continue;
                var key = SurfaceImageCapture.PairKey(material,capture.Projection);
                var group = (policies[i].IsolatedGroup,capture.ProjectedHeader,capture.Features,key,capture.Projection.Protected);
                if (!groups.TryGetValue(group,out var matches)) groups.Add(group,matches = new());
                foreach (var prior in matches)
                {
                    var other = input.Slots[prior.order];
                    bool shared = other.Renderer != slot.Renderer;
                    if (!shared && other.SlotIndex + 1 != slot.SlotIndex) continue;
                    if (shared && !sharing.Groups.Any(g => g.RendererIndices.Contains(input.Uses[i].Renderer) &&
                        g.RendererIndices.Contains(input.Uses[prior.order].Renderer))) continue;
                    if (other.Material == material) continue;
                    ++considered;
                    var orders = new[] { prior.order,i };
                    if (!shared && !SafeCollapse(orders)) continue;
                    if (!ParameterOffers.SamePrediction(downstream,input.Renderers,new HashSet<Renderer> { slot.Renderer,other.Renderer }))
                    { blockers.Add("The selector changes a downstream renderer group."); continue; }
                    if (!SurfaceImageCapture.PairInputs(orders,input.Slots,out var images)) continue;
                    var pair = ParameterOffers.IndependentPair(orders,new[] { prior.capture,capture },images,input.Slots,shared);
                    if (pair == null) { blockers.Add("The two surfaces need different unsupported settings."); continue; }
                    if (OfferPair(orders,pair,shared)) ++offered;
                }
                matches.Add((i,capture));
            }
            if (considered > 0) blockers.Insert(0,$"Texture pairs considered: {considered}. Offered: {offered}.");
        }

        private bool OfferPair(int[] orders, ParameterOffer pair, bool shared)
        {
            var first = input.Slots[orders[0]];
            var fallback = first.Material.GetTag("VRCFallback",false,string.Empty);
            bool simpler = fallback != "Hidden" && pair.Images.Bindings.Any(b => MaterialKeyWalker.FallbackPropertyNames.Contains(b.Property));
            if (simpler && (fallback != "Standard" || orders.Any(i => !policies[i].Allows(Exclusion.Approximate))))
            { blockers.Add("The visible fallback cannot represent both texture sets."); return false; }
            var textures = pair.Images.Bindings.Select(b => (Texture2D)input.Slots[b.Order].Material.GetTexture(b.Property)).Distinct().ToArray();
            var streamed = textures.Where(t => t.streamingMipmaps).ToArray();
            bool coupled = shared && streamed.Length > 0;
            var id = Key("independent:" + pair.Program.ProgramKey + ":" + pair.Pixels?.Fingerprint + ":" + fallback,orders);
            int approval = (simpler ? 4 : 0) | (coupled ? 2 : 0);
            long exposure = coupled ? streamed.Sum(t => AvatarFootprint.FullChainBytes(t)) : 0;
            var review = approval == 0 ? null : Review(orders,textures,"Independent texture sets",0,
                coupled ? StreamingImpact.Coupled : StreamingImpact.Preserved,exposure,id,simpler);
            if (approval != 0 && (review == null || !Exploring(approval) && !review.All(row => Receipt.Grants.Allows(row.Request))))
            { blockers.Add(simpler ? "Review a simpler visible fallback for these surfaces." : "Sharing these images changes streaming demand."); return false; }
            var d = new long[(int)Metric.Count];
            bool active = orders.Any(i => input.Slots[i].Renderer.enabled && input.Slots[i].Renderer.gameObject.activeInHierarchy && !input.Slots[i].Renderer.forceRenderingOff);
            d[(int)Metric.AllSubmissions] = shared ? 0 : -1;
            d[(int)Metric.AllReads] = pair.Images.ExtraReads + (pair.Layout?.Width ?? 0);
            d[(int)Metric.AllReadSlots] = shared ? 2 : 1;
            d[(int)Metric.Textures] = d[(int)Metric.Resident] = pair.Pixels?.Bytes ?? 0;
            d[(int)Metric.Exposure] = exposure;
            if (active)
            {
                d[(int)Metric.Submissions] = d[(int)Metric.AllSubmissions];
                d[(int)Metric.Reads] = d[(int)Metric.AllReads];
                d[(int)Metric.ReadSlots] = d[(int)Metric.AllReadSlots];
            }
            var owners = orders.Select(i => input.Slots[i].Renderer).Distinct().ToArray();
            foreach (var owner in owners)
            {
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(owner);
                long rows = MeshStorage.RowBytes(mesh);
                long peak = checked(MeshStorage.Bytes(mesh,atlas:true) + rows);
                d[(int)Metric.Mesh] += checked(peak - MeshStorage.Bytes(mesh) + (rows / 4 - mesh.vertexCount) * (MeshStorage.DenseStride(mesh) / 36) * 4);
                d[(int)Metric.Peak] = checked(d[(int)Metric.Peak] + 2 * peak);
            }
            if (d[(int)Metric.Peak] > AtlasBudgetLimits.Provider().PeakTemporaryBytes)
            { blockers.Add("The texture selector exceeds the preparation limit."); return false; }
            Add(id,"Independent texture sets",orders,shared ? 0 : 1,d,Writers(orders).Append("surface").ToArray(),stage =>
            {
                if (!SurfaceShader.TryGenerate(first.Material,SurfaceChanges.None,pair.Program,out var program,out var reason))
                { stage.Refusal = reason; return; }
                var shader = MergeShaderStore.Persist(context,program);
                if (!EditorUtility.IsPersistent(shader)) stage.Own(shader);
                var output = stage.Own(new Material(first.Material));
                Texture2D table = null;
                if (pair.Pixels != null)
                {
                    if (!pair.Pixels.TryCreateParameters(out table)) { stage.Refusal = "Cannot prepare exact settings."; return; }
                    stage.Own(table);
                }
                SurfacePage.BindParameters(output,first.Material,shader,program,pair,table);
                SurfacePage.BindInputs(output,pair,input.Slots);
                MergeShaderStore.Validate(output,program);
                state.GeneratedPages = new GeneratedPageBindings(() => MergeShaderStore.VerifyFiles(shader,program));
                state.GeneratedPages.RegisterStaged(output,first.Material,program,pair.Pixels);
                var parts = new CompilerTargetCheck.PartMapping(output);
                foreach (var owner in owners)
                {
                    var affected = orders.Where(i => input.Slots[i].Renderer == owner).ToArray();
                    var maps = affected.Select(i => new AtlasSubmeshRemap(input.Slots[i].SlotIndex,pair.Program.PartByOrder[i])).ToArray();
                    var source = UnityRendererGeometryExtractor.SharedMeshOf(owner);
                    var mesh = stage.Own(AtlasMeshBuilder.Build(source,maps));
                    var slots = owner.sharedMaterials.ToList();
                    int destination = maps[0].SubmeshIndex;
                    slots[destination] = output;
                    if (!shared)
                    {
                        var groups = Enumerable.Range(0,slots.Count).Where(i => i != destination + 1)
                            .Select(i => i == destination ? new[] { i,i+1 } : new[] { i }).ToArray();
                        var merged = stage.Own(MergeMeshBuilder.Build(mesh,groups));
                        stage.ReleaseIntermediate(mesh);
                        mesh = merged;
                        slots.RemoveAt(destination + 1);
                    }
                    // Match the incoming metric at this boundary. AAO may still be holding an
                    // unserialized mesh. The final SDK inventory independently checks both outputs.
                    if (mesh.GetUVDistributionMetric(0) != source.GetUVDistributionMetric(0)) mesh.RecalculateUVDistributionMetrics();
                    parts.Record(mesh,destination);
                    stage.Assign(owner,mesh,slots.ToArray());
                    if (review != null) foreach (var row in review.Where(r => affected.Contains(r.Order))) Preview(row,mesh,output,destination);
                }
                stage.Parts = parts;
            },approval,review:review,effect:StackEffect.NeedsComparison,specialized:true);
            return true;
        }
    }
}
