using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    // Every operation is reconstructed on each disposable copy. Only value IDs leave the build.
    internal sealed partial class CompilerPortfolio
    {
        private readonly List<CompilerOffer> offers = new();
        private readonly Dictionary<string, Action<Staging>> prepare = new();
        private readonly Dictionary<string, string> labels = new();
        private readonly List<string> blockers = new();
        private CompilerPolicy policy;
        private CompilerTargetCheck.Replay replay;
        private BuildContext context;
        private AmuseAvatarCompiler compiler;
        private AmusePlatformFinishState state;
        private SurfaceLayoutCapture input;
        private CommittedControllerGraphResult graph;
        private IReadOnlyList<CompilerRecipe> recipes;
        internal bool Truncated { get; private set; }
        internal string Reasons => string.Join(" ", blockers.Distinct());
        internal string Describe(CompilerRecipe recipe) => string.Join(" + ", recipe.Operations.Select(id => labels[id]).Distinct());

        internal IReadOnlyList<CompilerRecipe> Discover(BuildContext build, AmuseAvatarCompiler owner, CompilerPolicy settings)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            compiler = owner;
            policy = settings;
            context = build;
            state = build.GetState<AmusePlatformFinishState>();
            graph = CommittedControllerGraph.Enumerate(owner.gameObject, state.AnimatorBindings);
            input = SurfaceLayoutBuild.Capture(owner, state.AnimatorBindings);
            replay = Receipt?.Review?.Selected.Replay ?? CompilerComparison.Replay(Receipt?.RequestedId);
            CaptureStack();
            var whole = SurfaceLayoutPlanner.Choose(input.Uses, null, input.Uses.Count);
            if (policy.Goal > 0) OfferLayout(SurfaceLayoutPlanner.Choose(input.Uses, policy.Goal, input.Uses.Count));
            OfferLayout(whole);
            foreach (var group in whole.Blockers.GroupBy(x => x.Detail ?? x.Reason.ToString())
                         .OrderByDescending(g => g.Select(x => (x.Renderer,x.Slot)).Distinct().Count()).ThenBy(g => g.Key, StringComparer.Ordinal))
                blockers.Add($"{group.Count()} affected: {group.Key}");
            policies = state.ArtistPolicy.Capture(Root,graph);
            if (state.Lifecycle.BuildPath != AmuseBuildPath.ApplyOnPlay)
            {
                Stock();
                IndependentPairs();
                if (replay == null || replay.Levels.Contains(0)) Surfaces();
                if (replay == null || replay.Levels.Any(l => l > 0)) PackedSurfaces();
                Details();
            }
            recipes = CompilerFrontier.Search(offers, policy, 8, out var cut);
            Truncated = cut;
            if (Receipt != null)
            {
                Receipt.Discovery.SearchMs = clock.ElapsedMilliseconds;
                Receipt.Discovery.Projections = frozen?.Snapshot.Evaluations ?? 0;
                Receipt.Discovery.Layouts = offers.Count;
                Receipt.Plans = recipes.Select(r => new CompilerTargetCheck.Replay { Id = r.Id,
                    Operations = r.Operations.ToArray(), Levels = r.Operations.Select(id => levelOf[id]).Distinct().ToArray() }).ToArray();
            }
            frozen = null;
            return recipes;
        }

        private void OfferLayout(SurfaceLayout plan)
        {
            if (plan.Removed == 0) return;
            var changes = plan.Groups.Where(g => g.Slots.Count > 1).ToArray();
            var key = Hash128.Compute(CompilerTargetCheck.Signature(plan));
            var delta = new long[(int)Metric.Count];
            foreach (var g in changes)
            {
                var renderer = input.Renderers[g.Renderer];
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                key.Append(GeneratedPageBindings.MeshContent(mesh).ToString());
                foreach (int slot in g.Slots) key.Append(unchecked((int)renderer.sharedMaterials[slot].ComputeCRC()));
                delta[(int)Metric.AllSubmissions] -= g.Slots.Count - 1;
                if (renderer.enabled && renderer.gameObject.activeInHierarchy && !renderer.forceRenderingOff)
                    delta[(int)Metric.Submissions] -= g.Slots.Count - 1;
            }
            var orders = changes.SelectMany(g => g.Slots.Select(slot => Order(g.Renderer,slot))).ToArray();
            // Stock planning can rediscover this exact partition. Dispatch the physical output only once.
            string id = plan.RemappedVertices > 0 ? key.ToString() : Key("stock:" + string.Join(";",
                changes.Select(g => string.Join(",",g.Slots.Select(slot => Order(g.Renderer,slot))))),orders);
            Add(id, plan.RemappedVertices > 0 ? "Tiling and slot reuse" : "Exact slot reuse", orders,
                plan.Removed, delta, changes.Select(g => "mesh:" + g.Renderer).Distinct().ToArray(), stage =>
                {
                    foreach (var run in plan.Groups.GroupBy(g => g.Renderer))
                    {
                        if (!run.Any(g => g.Slots.Count > 1)) continue;
                        var renderer = input.Renderers[run.Key];
                        var source = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                        var groups = run.ToArray();
                        var mesh = stage.Own(SurfaceLayoutBuild.PrepareMesh(source, groups));
                        var old = renderer.sharedMaterials;
                        var slots = new Material[groups.Length];
                        for (int i = 0; i < groups.Length; i++)
                        {
                            var group = groups[i];
                            if (group.Retained >= 0) slots[i] = old[group.Retained];
                            else
                            {
                                var material = stage.Own(new Material(old[group.Slots[0]]));
                                material.SetTextureScale("_MainTex", Vector2.one);
                                material.SetTextureOffset("_MainTex", Vector2.zero);
                                slots[i] = material;
                            }
                        }
                        stage.Assign(renderer,mesh,slots);
                    }
                },effect:plan.RemappedVertices > 0 ? StackEffect.Independent : Overlap(orders));
        }

        private int Order(int renderer, int slot)
        {
            for (int i = 0; i < input.Uses.Count; i++)
                if (input.Uses[i].Renderer == renderer && input.Uses[i].Slot == slot) return i;
            throw new InvalidOperationException("Missing compiler slot.");
        }

        private void Add(string id, string label, int[] orders, int removed, long[] delta, string[] writes,
            Action<Staging> stage, int approval = 0, ResourceCost[] costs = null, CompilerDetail[] review = null,
            StackEffect effect = StackEffect.Independent, bool specialized = false)
        {
            if (replay != null && !replay.Operations.Contains(id)) return;
            if (approval != 0)
            {
                if (review == null || !Exploring(approval) && !review.All(row => Receipt?.Grants?.Allows(row.Request) == true))
                { blockers.Add("A texture change needs review."); return; }
                requests[id] = review;
            }
            if (!prepare.TryAdd(id,stage)) return;
            levelOf.Add(id,surfaceLevel);
            labels.Add(id,label);
            Array.Sort(orders);
            var group = new SelectionCandidate(orders, costs ?? Array.Empty<ResourceCost>(), direct: removed);
            offers.Add(new CompilerOffer(id,label,group,new CompilerDelta(delta),input.Uses.Count - removed,writes,approval:approval,effect:effect,specialized:specialized,protectedLevels:Math.Max(0,surfaceLevel)));
        }

        private CompilerSdkStats baseline;
        private CompilerSdkStats Baseline => baseline ??= CompilerInventory.Capture(Root,graph,storage:storage);

        private bool PreservesTextureTier(long added)
        {
            if (added <= 0) return true;
            if (Baseline.PartialTextures) return false;
            return RetainedSelection.TextureTier(Baseline.TextureBytes) ==
                RetainedSelection.TextureTier(checked(Baseline.TextureBytes + added));
        }
        private bool CanApply(CompilerRecipe recipe) => recipe.Effect == StackEffect.Independent || Receipt?.Measuring == true ||
            Receipt?.Review is { SelectedIndex: >= 0 } review && Receipt.RequestedId == recipe.Id && review.Selected.Layout == recipe.Id;

        internal bool Eligible(CompilerRecipe recipe) => CanApply(recipe) && Authorized(recipe) && PreservesTextureTier(recipe.Delta[Metric.Textures]) &&
            policy.Assess(recipe.Delta, Authorized(recipe)).Reason == null && policy.Compare(recipe,
                new CompilerRecipe("unchanged", CompilerDelta.Zero, input.Uses.Count)) < 0;

        internal bool TryPublish(string recipeId, out string reason)
        {
            var recipe = recipes.FirstOrDefault(r => r.Id == recipeId);
            if (recipe == null || !CanApply(recipe)) { reason = "Reviewed layout changed. Compare again."; return false; }
            if (recipe.Compromise)
            {
                if (Receipt == null || !Receipt.Grants.Current || !Receipt.Measuring && !Authorized(recipe))
                { reason = "Review the texture changes again."; return false; }
                Receipt.Changes = recipe.Operations.Where(requests.ContainsKey).SelectMany(id => requests[id]).ToArray();
            }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var consent = SurfaceOptions.For(Root).Inputs;
            var curves = graph.Layers.SelectMany(l => l.Clips).Distinct().ToDictionary(c => c,MergeCurvePatch.Snapshot);
            using var stage = new Staging(this);
            foreach (var id in recipe.Operations)
            {
                prepare[id](stage);
                if (stage.Refusal != null) { reason = stage.Refusal; return false; }
            }
            if (Receipt != null) Receipt.Discovery.PrepareMs = clock.ElapsedMilliseconds;
            clock.Restart();
            SurfaceLayoutBuild.Validate(compiler, state.AnimatorBindings, input);
            policies.Revalidate(state.ArtistPolicy.Capture(Root,graph));
            if (consent != SurfaceOptions.For(Root).Inputs) throw new InvalidOperationException("Compiler policy changed.");
            foreach (var pair in curves) MergeCurvePatch.Check(pair.Key,pair.Value);
            if (recipe.Compromise && !Receipt.Grants.Current) throw new InvalidOperationException("Texture approval changed before publication.");
            if (Receipt != null) Receipt.Discovery.ValidationMs = clock.ElapsedMilliseconds;
            reason = stage.Publish(recipe);
            if (reason == null)
            {
                var after = CommittedControllerGraph.Enumerate(Root,state.AnimatorBindings);
                if (!graph.Layers.SelectMany(l => l.Clips).SequenceEqual(after.Layers.SelectMany(l => l.Clips)))
                    throw new InvalidOperationException("The committed clip set changed.");
                var transferred = new HashSet<AnimationClip>(stage.Transfers.Select(t => t.Clip));
                foreach (var pair in curves) if (!transferred.Contains(pair.Key)) MergeCurvePatch.Check(pair.Key,pair.Value);
            }
            return reason == null;
        }

        private sealed class Staging : IDisposable
        {
            private readonly CompilerPortfolio portfolio;
            private readonly List<(Renderer renderer, Mesh source, Mesh mesh, Material[] slots)> writes = new();
            private readonly List<UnityEngine.Object> generated = new();
            private readonly List<UnityEngine.Object> replaced = new();
            internal readonly List<CurveTransfer> Transfers = new();
            internal readonly HashSet<UnityEngine.Object> NativeOwned = new();
            internal List<UnityEngine.Object> Pending => generated;
            private bool published;
            internal void ReleaseIntermediate(Mesh mesh)
            {
                if (!mesh) return;
                generated.Remove(mesh);
                portfolio.state.AmuseOwnedObjects.Remove(mesh);
                UnityEngine.Object.DestroyImmediate(mesh);
            }
            internal CompilerTargetCheck.PartMapping Parts;
            internal string Refusal { get; set; }
            internal Staging(CompilerPortfolio p) => portfolio = p;
            internal T Own<T>(T obj) where T : UnityEngine.Object { generated.Add(obj); return obj; }
            internal void Assign(Renderer renderer, Mesh mesh, Material[] slots)
            {
                var source = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                writes.Add((renderer,source,mesh,slots));
                if (mesh != source) replaced.Add(source);
                replaced.AddRange(renderer.sharedMaterials);
            }
            internal string Publish(CompilerRecipe recipe)
            {
                var keep = new HashSet<UnityEngine.Object>();
                var staged = writes.ToDictionary(w => w.renderer,w => (w.mesh,w.slots));
                portfolio.state.PreparedBatches?.Project(staged);
                // One inventory for all writes: a removed holder only frees its last reference.
                if (portfolio.Receipt?.Measuring == true)
                {
                    var generatedDraws = staged.Values.Where(v => v.slots != null).SelectMany(v => v.slots)
                        .Where(m => m && m.shader && (m.shader.name.StartsWith(MergeShaderSource.ShaderNamePrefix,StringComparison.Ordinal) ||
                            recipe.Delta[Metric.AllReadSlots] < 0 && NativeOwned.Contains(m)));
                    portfolio.Receipt.Emitted = generatedDraws.Select(CompilerInventory.DrawKey).Distinct().ToArray();
                }
                var prepared = CompilerInventory.Capture(portfolio.Root,portfolio.graph,staged,portfolio.storage,Transfers,portfolio.state.PreparedBatches);
                var delta = CompilerInventory.Difference(portfolio.Baseline,prepared);
                var changes = portfolio.Receipt?.Changes;
                if ((delta.Known & CompilerCost.Bit(Metric.Exposure)) == 0 &&
                    (changes == null || !portfolio.Baseline.Inventory.CoversChanges(prepared.Inventory,changes,prepare:true)))
                    return "Cannot verify the affected textures' streaming demand.";
                if (portfolio.Receipt?.Measuring != true)
                {
                    var policy = portfolio.policy;
                    if (recipe.Delta[Metric.Exposure] > policy.Limit(Metric.Exposure)) return "Streaming exposure exceeds the allowed increase.";
                    if (delta[Metric.Resident] > policy.Limit(Metric.Resident)) return "Non-streaming texture memory increases.";
                    for (Metric m = Metric.Submissions; m <= Metric.AllVertices; m++)
                        if (delta[m] > policy.Limit(m)) return $"Prepared {m} exceeds the allowed increase.";
                    if (delta[Metric.Textures] > policy.Limit(Metric.Textures)) return "Texture memory exceeds the allowed increase.";
                    if (portfolio.Receipt?.Review == null && !portfolio.PreservesTextureTier(delta[Metric.Textures]))
                        return "Measure the final texture rank before choosing this change.";
                    if (delta[Metric.Mesh] > policy.Limit(Metric.Mesh)) return "Mesh memory exceeds the allowed increase.";
                    if ((delta.Known & CompilerCost.Bit(Metric.Mesh)) == 0 && staged.Any(w =>
                            w.Value.mesh != UnityRendererGeometryExtractor.SharedMeshOf(w.Key))) return "Mesh growth could not be verified.";
                }
                portfolio.state.GeneratedPages?.Validate();
                var batches = portfolio.state.PreparedBatches;
                batches?.Validate(portfolio.Root,portfolio.state);
                var patch = MergeCurvePatch.Prepare(portfolio.context,portfolio.graph,Transfers);
                patch.Apply();
                foreach (var w in writes)
                    if (w.mesh != w.source && generated.Contains(w.mesh)) ReplacedObjectCleanup.Register(ObjectRegistry.ActiveRegistry, w.source, w.mesh, keep);
                portfolio.state.AmuseOwnedObjects.UnionWith(generated);
                portfolio.state.AmuseOwnedObjects.UnionWith(NativeOwned);
                NativeOwned.Clear();
                generated.Clear();
                foreach (var w in writes)
                {
                    if (w.renderer is SkinnedMeshRenderer skin) skin.sharedMesh = w.mesh;
                    else w.renderer.GetComponent<MeshFilter>().sharedMesh = w.mesh;
                    w.renderer.sharedMaterials = w.slots;
                }
                batches?.Publish(portfolio.state,replaced,keep);
                if (Parts != null) portfolio.Receipt.Parts = Parts;
                published = true;
                patch.VerifyResult();
                ReplacedObjectCleanup.DestroyUnreferencedOwned(portfolio.state, portfolio.context.AvatarRootObject, replaced, keep,
                    ReplacedObjectCleanup.CurveReferencedObjects(portfolio.graph));
                return null;
            }
            public void Dispose()
            {
                if (!published)
                {
                    portfolio.state.PreparedBatches?.Release(portfolio.state);
                    portfolio.state.PreparedBatches = null;
                    portfolio.state.GeneratedPages = null;
                }
                foreach (var obj in generated)
                {
                    portfolio.state.AmuseOwnedObjects.Remove(obj);
                    if (obj) UnityEngine.Object.DestroyImmediate(obj);
                }
                foreach (var obj in NativeOwned) if (obj) UnityEngine.Object.DestroyImmediate(obj);
            }
        }
    }
}
