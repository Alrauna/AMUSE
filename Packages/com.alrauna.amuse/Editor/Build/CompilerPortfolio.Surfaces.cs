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
        // Only give storage back when the selected bindings own the last references.
        private Dictionary<Texture,List<(int order,int property)>> textureUses;
        private long Released(int[] orders, IEnumerable<Texture2D> sources, int property, bool residentOnly)
        {
            if (textureUses == null)
            {
                textureUses = new Dictionary<Texture,List<(int,int)>>();
                var references = NativePlan.ReferenceCounts(input.Slots, graph);
                var keyed = ReplacedObjectCleanup.CurveReferencedObjects(graph);
                for (int i = 0; i < input.Slots.Count; i++)
                {
                    var m = input.Slots[i].Material;
                    if (!m || !m.shader) continue;
                    foreach (int id in m.GetTexturePropertyNameIDs())
                    {
                        var texture = m.GetTexture(id);
                        if (!texture) continue;
                        if (!textureUses.TryGetValue(texture,out var list)) textureUses.Add(texture,list = new List<(int,int)>());
                        list.Add((keyed.Contains(texture) || keyed.Contains(m) || !references.ContainsKey(m) ? -1 : i,id));
                    }
                }
                foreach (var clip in graph.Layers.SelectMany(l => l.Clips).Distinct())
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip,binding))
                    if (key.value is Material m && m && m.shader)
                        foreach (int id in m.GetTexturePropertyNameIDs())
                            if (m.GetTexture(id) is Texture t && textureUses.TryGetValue(t,out var held)) held.Add((-1,id));
            }
            long bytes = 0;
            foreach (var t in sources.Distinct())
                if ((!residentOnly || !t.streamingMipmaps) && textureUses.TryGetValue(t,out var uses) &&
                    uses.All(pair => pair.property == property && Array.BinarySearch(orders,pair.order) >= 0))
                    bytes = checked(bytes + AvatarFootprint.FullChainBytes(t));
            return bytes;
        }

        private SurfaceObservation frozen;
        private readonly Dictionary<string,int> levelOf = new();
        private int surfaceLevel = -1;

        private static string PhysicalKey(SurfaceObservation observed,int group)
        {
            var hash = Hash128.Compute("surface:2");
            if (observed.Batches.TryGetValue(group,out var batch))
            {
                hash.Append(batch.Wide ? 1 : 0);
                foreach (var part in batch.Groups) { hash.Append(part.Length); hash.Append(part); }
                foreach (int child in batch.Children) Append(child);
            }
            else Append(group);
            return hash.ToString();

            void Append(int index)
            {
                if (observed.Parameters.TryGetValue(index,out var item))
                {
                    string program = item.Program?.ProgramKey ?? "native";
                    // Discovery stores the route separately. Preparation specializes its template for that array.
                    if (item.Program?.ArrayRole != null) program = program.Substring(("array:" + item.Program.ArrayRole + ":").Length);
                    hash.Append(program);
                    hash.Append(item.Pixels?.Fingerprint.ToString() ?? "uniform");
                    hash.Append((int)item.Changes); hash.Append(item.Tuple);
                    foreach (int order in item.Orders) hash.Append(order);
                    foreach (var rect in item.Rects) { var r = rect; hash.Append(ref r); }
                    if (item.Images != null) foreach (var input in item.Images.Bindings)
                    {
                        hash.Append(input.Order); hash.Append(input.Property); hash.Append((int)input.Mode);
                        hash.Append(input.Shift); hash.Append(input.MipOffset); hash.Append((int)input.TargetFormat);
                        var transform = input.Transform; hash.Append(ref transform);
                    }
                }
                if (index >= observed.Plans.Count) return;
                var plan = observed.Plans[index];
                foreach (var page in plan.Pages) Page(page);
                foreach (var image in plan.CompanionPages)
                {
                    hash.Append(image.Property); hash.Append(image.MainPageIndex); hash.Append(image.ScaleShift);
                    Page(image.Entry);
                }
                if (observed.Recipes.TryGetValue(index,out var recipes))
                    foreach (var pair in recipes.OrderBy(p => p.Key)) { hash.Append(pair.Key); hash.Append((int)pair.Value.Changes); }
            }
            void Page(AtlasPagePlanEntry page)
            {
                hash.Append(page.Width); hash.Append(page.Height); hash.Append((int)page.Format);
                // Equal rectangles with different copied prefixes can require different tail proofs.
                hash.Append(Math.Min(page.MipCount,observed.Settings.ProtectedMipLevelCount));
                hash.Append(page.MipCount); hash.Append(page.ExactTail ? 1 : 0);
                foreach (var p in page.Placements)
                {
                    hash.Append(p.SourceX); hash.Append(p.SourceY); hash.Append(p.Width); hash.Append(p.Height);
                    hash.Append(p.PageX); hash.Append(p.PageY); hash.Append(p.PageIndex);
                    foreach (int i in p.UseIndices) hash.Append(observed.Uses[i].CaptureOrder);
                    if (p.Island != null) foreach (int v in p.Island.Vertices) hash.Append(v);
                }
            }
        }
        private void PackedSurfaces()
        {
            var sources = input.Slots.Where(o => MergeUseCapture.SurfaceIngredient(o,true)).Select(o => o.Material.mainTexture)
                .OfType<Texture2D>().ToArray();
            if (sources.Length < 2) return;
            int maximum = Math.Min(14,sources.Max(t => t.mipmapCount));
            for (int levels = 1; levels <= maximum; ++levels)
            {
                if (replay != null && !replay.Levels.Contains(levels)) continue;
                if (sources.Count(t => t.mipmapCount >= levels) < 2) break;
                Surfaces(true,levels);
            }
        }

        private void Surfaces(bool pages = false, int levels = 1)
        {
            surfaceLevel = pages ? levels : 0;
            var options = Options(null);
            if (frozen == null)
            {
                frozen = AtlasAnalysis.Observe(Root,graph,state.AnimatorBindings,policies,state.Lifecycle.BuildPath,options);
                frozen.Snapshot = new AtlasUseCapture.Snapshot(Root,graph,state.AnimatorBindings);
                if (Receipt != null) ++Receipt.Discovery.Captures;
            }
            if (Receipt != null && pages) ++Receipt.Discovery.Levels;
            AtlasAnalysis.Capture(Root,graph,state.AnimatorBindings,options.MaximumAtlasPageSize,levels,
                AtlasBudgetLimits.Provider(),state.Lifecycle.BuildPath,pages,options,frozen)(null);
            surfaceLevel = -1;

            SurfaceOptions Options(string wanted, SurfaceImageRole? route = null, Texture2DArray array = null) =>
                new SurfaceOptions(compiler, (choices,ids,observation) =>
            {
                if (wanted != null)
                {
                    int found = -1;
                    for (int i = 0; i < choices.Count; ++i)
                    {
                        var members = choices[i].Uses.OrderBy(o => o).ToArray();
                        if (Key(PhysicalKey(observation,ids[i]),members) != wanted) continue;
                        if (found >= 0) return RetainedSelection.SelectOne(choices,-1);
                        found = i;
                    }
                    return RetainedSelection.SelectOne(choices,found);
                }
                for (int index = 0; index < choices.Count; index++)
                {
                    var candidate = choices[index];
                    int group = ids[index];
                    var orders = candidate.Uses.OrderBy(i => i).ToArray();
                    if (candidate.RendererBatch >= 0)
                    {
                        var batch = observation.Batches[group];
                        var children = batch.Children.Where(observation.Parameters.ContainsKey).Select(i => observation.Parameters[i]).ToArray();
                        if (children.Any(c => c.Layout?.Error > 0) || candidate.Error > 0) continue;
                        var batchId = Key(PhysicalKey(observation,group),orders);
                        var streamed = batch.Renderers.SelectMany(r => r.sharedMaterials).Where(m => m)
                            .SelectMany(m => m.GetTexturePropertyNameIDs().Select(id => m.GetTexture(id)))
                            .OfType<Texture2D>().Where(t => t.streamingMipmaps).Distinct().ToArray();
                        bool coupled = streamed.Length != 0 && (batch.Plan.Members.Count > 1 || children.Any(c => c.PageIndex >= 0));
                        long exposure = coupled ? streamed.Sum(t => AvatarFootprint.FullChainBytes(t)) : 0;
                        if (coupled && (exposure <= 0 || streamed.Any(t => !CompilerInventory.StreamId(t).isValid)))
                        { blockers.Add("A joined texture has unknown mip demand."); continue; }
                        var consent = coupled ? Review(orders,streamed,"Shared renderer demand",0,StreamingImpact.Coupled,exposure,batchId) : null;
                        var sources = batch.Renderers.Select(UnityRendererGeometryExtractor.SharedMeshOf).Distinct().ToArray();
                        var owners = new HashSet<Renderer>(batch.Renderers);
                        var cost = new long[(int)Metric.Count];
                        cost[(int)Metric.Submissions] = cost[(int)Metric.AllSubmissions] = -batch.Direct;
                        cost[(int)Metric.Renderers] = cost[(int)Metric.AllRenderers] = 1 - owners.Count;
                        cost[(int)Metric.Reads] = cost[(int)Metric.AllReads] = candidate.SettingsReads + candidate.ImageReads;
                        cost[(int)Metric.ReadSlots] = cost[(int)Metric.AllReadSlots] = cost[(int)Metric.Reads] > 0 ? batch.Groups.Count : 0;
                        long joined = batch.Bytes - batch.Vertices * 36L * batch.Plan.Members.Sum(f => (long)f.Frames);
                        foreach (var member in batch.Plan.Members)
                        {
                            var mesh = UnityRendererGeometryExtractor.SharedMeshOf(batch.Slots[member.Orders[0]].Renderer);
                            long duplicates = batch.Children.Count == 0 ? 0 : member.RemapVertices - member.Vertices;
                            joined += storage.Retained(mesh).Shapes + duplicates * 40L * member.Frames;
                            if (member.Weights != 0) joined -= member.RemapVertices + 8L *
                                (batch.Children.Count > 0 && member.RemapVertices > member.Vertices ? member.RemapVertices * 255 : member.Weights);
                        }
                        cost[(int)Metric.Mesh] = joined - sources.Where(m => !storage.IsHeld(m,owners)).Sum(m => storage.Retained(m).Bytes);
                        cost[(int)Metric.Exposure] = exposure;
                        cost[(int)Metric.Peak] = candidate.EditorPeak;
                        cost[(int)Metric.Resident] = cost[(int)Metric.Textures] = candidate.Costs.Where(c => c.Kind != ResourceKind.JoinedMesh).Sum(c => c.Bytes);
                        if (batch.Survivor is SkinnedMeshRenderer)
                            cost[(int)Metric.Skinned] = cost[(int)Metric.AllSkinned] = batch.Vertices - owners.Sum(r => UnityRendererGeometryExtractor.SharedMeshOf(r).vertexCount);
                        Add(batchId,batch.Animation != null ? "Animated material transfer" : "Renderer consolidation",orders,
                            batch.Direct,cost,Writers(orders).Append("surface").ToArray(),stage =>
                            {
                                var picked = Options(batchId);
                                var output = AtlasPass.Prepare(Root,state,picked,stage.Pending,AtlasPass.AcquireSource,out _,context:context);
                                if (output == null || state.PreparedBatches == null)
                                { stage.Refusal = "Renderer or animation preparation unavailable."; return; }
                                state.PreparedBatches.CollectTransfers(stage.Transfers);
                                if (consent != null && Receipt?.Measuring == true) state.PreparedBatches.PreviewParts(consent,Preview);
                            },approval:coupled ? 2 : 0,review:consent,effect:coupled ? StackEffect.NeedsComparison : Overlap(orders),specialized:children.Length > 0);
                        continue;
                    }
                    if (!SafeCollapse(orders) || candidate.Error != 0) continue;
                    observation.Parameters.TryGetValue(group, out var parameter);
                    bool page = parameter == null || parameter.PageIndex >= 0;
                    if (page && !pages || parameter?.Animation != null || parameter?.Layout?.Error > 0) continue;
                    if (!page && pages && parameter.Program?.Routes.Count is not > 0) continue;
                    var uses = orders.Select(i => input.Slots[i]).ToArray();
                    var renderer = uses[0].Renderer;
                    var source = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                    var key = Key(PhysicalKey(observation,group),orders);
                    if (parameter?.Program != null && !page)
                        foreach (var role in parameter.Program.Routes)
                        {
                            var layers = CompilerTextureArray.Sources(parameter,role,observation.Slots);
                            if (layers != null) Offer(role,layers);
                        }
                    Offer(null,null);

                    void Offer(SurfaceImageRole? role, Texture2D[] layers)
                    {
                        var sampled = layers ?? (page ? observation.Plans[group].AdmittedUseIndices.SelectMany(index =>
                        {
                            var use = observation.Uses[index];
                            var material = input.Slots[use.CaptureOrder].Material;
                            return use.Companions.Select(c => material.GetTexture(c.Property)).Append(material.mainTexture);
                        }).OfType<Texture2D>().Distinct().ToArray() : Array.Empty<Texture2D>());
                        var streaming = sampled.Where(t => t.streamingMipmaps).Distinct().ToArray();
                        var impact = CompilerTextureArray.Impact(streaming,role.HasValue);
                        if (impact == StreamingImpact.Unknown) { blockers.Add("Streaming cost unknown."); return; }
                        long textureCost = candidate.Costs.Where(c => c.Kind is ResourceKind.Parameter or ResourceKind.Page or ResourceKind.Fallback).Sum(c => c.Bytes);
                        if (layers != null) textureCost += layers.Sum(t => AvatarFootprint.FullChainBytes(t));
                        var d = new long[(int)Metric.Count];
                        int removed = orders.Length - 1;
                        d[(int)Metric.AllSubmissions] = -removed;
                        d[(int)Metric.AllReads] = candidate.SettingsReads + candidate.ImageReads - (layers == null ? 0 : layers.Length - 1);
                        d[(int)Metric.AllReadSlots] = d[(int)Metric.AllReads] == 0 ? 0 : 1;
                        if (renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.forceRenderingOff)
                        {
                            d[(int)Metric.Submissions] = -removed;
                            d[(int)Metric.Reads] = d[(int)Metric.AllReads];
                            d[(int)Metric.ReadSlots] = d[(int)Metric.AllReadSlots];
                        }
                        var size = storage.Retained(source);
                        long duplicates = MeshStorage.RowBytes(source) / 4 - source.vertexCount;
                        long projectedBytes = candidate.Costs.Where(c => c.Kind is ResourceKind.Mesh or ResourceKind.VertexRows).Sum(c => c.Bytes);
                        projectedBytes = checked(projectedBytes - size.Dense + size.Shapes + duplicates * (MeshStorage.DenseStride(source) / 36) * 4);
                        d[(int)Metric.Mesh] = projectedBytes - (storage.IsHeld(source,new HashSet<Renderer>{renderer}) ? 0 : size.Bytes);
                        int property = Shader.PropertyToID(layers == null ? "_MainTex" :
                            parameter.Images.Bindings.First(b => b.Role == role.Value).Property);
                        d[(int)Metric.Textures] = textureCost - Released(orders,sampled,property,false);
                        d[(int)Metric.Resident] = textureCost - Released(orders,sampled,property,true);
                        d[(int)Metric.Peak] = candidate.EditorPeak;
                        if (impact != StreamingImpact.Preserved) d[(int)Metric.Exposure] = Math.Max(textureCost,streaming.Sum(t => AvatarFootprint.FullChainBytes(t)));
                        string label = role.HasValue ? "Auxiliary texture array" : page ? "Texture page" :
                            parameter.Program?.Routes.Count > 0 ? "Separate texture bindings" : "Generated settings table";
                        var review = impact == StreamingImpact.Preserved ? null : Review(orders,streaming,label,0,impact,d[(int)Metric.Exposure],key + ":" + role);
                        Add(role.HasValue ? key + ":" + role : key,label,orders,removed,d,Writers(orders).Append("surface").ToArray(),stage =>
                        {
                            var texture = layers == null ? null : CompilerTextureArray.Build(layers);
                            if (layers != null && !texture) { stage.Refusal = "Cannot verify the texture array."; return; }
                            if (texture) stage.Own(texture);
                            var selected = Options(key,role,texture);
                            var outputs = AtlasPass.Prepare(Root,state,selected,stage.Pending,AtlasPass.AcquireSource,
                                out _,context:context);
                            if (outputs == null) { stage.Refusal = "Cannot prepare the selected surface."; return; }
                            var output = outputs.Single(o => o.HasChange && o.Renderer == renderer);
                            var mapped = output.NewSlots;
                            int[] slots = uses.Select(u => u.SlotIndex).ToArray();
                            if (slots.Any(i => mapped[i] != mapped[slots[0]]))
                            { stage.Refusal = "These inputs need separate pages."; return; }
                            var indices = Enumerable.Range(0,mapped.Length).Where(i => i == slots[0] || !slots.Contains(i)).ToArray();
                            var groups = indices.Select(i => i == slots[0] ? slots : new[] { i }).ToArray();
                            var mesh = stage.Own(MergeMeshBuilder.Build(output.NewMesh ?? source,groups));
                            stage.Assign(renderer,mesh,indices.Select(i => mapped[i]).ToArray());
                            if (review != null) foreach (var row in review)
                                Preview(row,mesh,mapped[slots[0]],Array.IndexOf(indices,slots[0]));
                            stage.ReleaseIntermediate(output.NewMesh);
                        },impact == StreamingImpact.Preserved ? 0 : 2,review:review,specialized:parameter?.Program != null);
                    }
                }
                return RetainedSelection.SelectOne(choices,-1);
            },levels,pages,joins:true,animation:true,arrayRole:route,array:array);
        }
    }
}
