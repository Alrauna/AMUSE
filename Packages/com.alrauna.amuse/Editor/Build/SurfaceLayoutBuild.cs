using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class SurfaceLayoutBuild
    {
        internal static CompilerPolicy PolicyOf(AmuseAvatarCompiler compiler)
        {
            var limits = new long[(int)Metric.Count];
            limits[(int)Metric.Mesh] = compiler._extraMeshKiB * 1024L;
            limits[(int)Metric.Textures] = compiler._extraTextureKiB * 1024L;
            limits[(int)Metric.Resident] = compiler._extraTextureKiB * 1024L;
            limits[(int)Metric.Submissions] = limits[(int)Metric.AllSubmissions] = compiler._extraSubmissions;
            limits[(int)Metric.Renderers] = limits[(int)Metric.AllRenderers] = compiler._extraRenderers;
            limits[(int)Metric.Skinned] = limits[(int)Metric.AllSkinned] = compiler._extraSkinnedVertices;
            limits[(int)Metric.Bindings] = compiler._extraBindings;
            limits[(int)Metric.Triangles] = limits[(int)Metric.AllTriangles] = compiler._extraPassTriangles;
            limits[(int)Metric.Vertices] = limits[(int)Metric.AllVertices] = compiler._extraPassVertices;
            limits[(int)Metric.Reads] = limits[(int)Metric.AllReads] = compiler._extraShaderReads;
            limits[(int)Metric.Exposure] = compiler._extraStreamingKiB * 1024L;
            limits[(int)Metric.ReadSlots] = limits[(int)Metric.AllReadSlots] = compiler._extraShaderReads > 0 ? long.MaxValue : 0;
            return new CompilerPolicy(compiler._useSlotTarget ? compiler._maximumSlots : 0,
                (int)compiler._priority, (int)compiler._customOrder, limits);
        }

        internal static SurfaceLayoutCapture Capture(AmuseAvatarCompiler compiler, IPlatformAnimatorBindings bindings)
        {
            var root = compiler.gameObject;
            MergeUseCapture.RefreshAttestation();
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            var policies = new Dictionary<Renderer, MaterialPolicy>();
            var inputs = new MaterialPolicyInputs();
            var protect = new List<Object>(compiler._protectedInputs);
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
            {
                var policy = default(MaterialPolicy);
                if (!inputs.TrySourceBranch(renderer, root.transform, out var source))
                    policy = policy.Restrict(Exclusion.Protected);
                else if (source && source != renderer.transform) Visit(source);
                Visit(renderer.transform);
                policies.Add(renderer, policy);
                void Visit(Transform branch)
                {
                    for (var t = branch; t != null; t = t.parent)
                    {
                        if (t.TryGetComponent<AmuseMaterialPolicy>(out var rule) && rule.enabled)
                        {
                            if (rule._protect) protect.Add(renderer);
                            var excluded = rule._excludeMerging || rule._excludeLilToon ? Exclusion.Merge : Exclusion.None;
                            if (rule._excludeExactNormalization) excluded |= Exclusion.Exact;
                            policy = policy.Restrict(excluded, isolated: rule._isolatedGroup);
                        }
                        if (t == root.transform) break;
                    }
                }
            }
            return SurfaceLayoutCapture.Read(root, graph, bindings, protect, policies);
        }

        private static Hash128 Rig(GameObject root)
        {
            var hash = new Hash128();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                hash.Append(t.GetInstanceID());
                hash.Append(t.parent ? t.parent.GetInstanceID() : 0);
                hash.Append(t.name);
                var p = t.localPosition;
                var r = t.localRotation;
                var s = t.localScale;
                hash.Append(ref p);
                hash.Append(ref r);
                hash.Append(ref s);
            }
            return hash;
        }

        internal static void Validate(AmuseAvatarCompiler compiler, IPlatformAnimatorBindings bindings,
            SurfaceLayoutCapture input)
        {
            if (Capture(compiler, bindings).Evidence != input.Evidence)
                throw new InvalidOperationException("AMUSE layout is stale. Inputs changed before publication.");
            for (int i = 0; i < input.Uses.Count; i++)
                if (input.Uses[i].Writable) MergeUseCapture.RevalidateStockUse(input.Slots[i]);
        }

        internal static Mesh PrepareMesh(Mesh source, IReadOnlyList<SurfaceLayout.Group> groups)
        {
            var maps = new List<AtlasSubmeshRemap>();
            foreach (var group in groups)
            for (int i = 0; i < group.Slots.Count; i++)
                if (group.Mappings[i].HasValue)
                    maps.Add(new AtlasSubmeshRemap(group.Slots[i], group.Mappings[i].Value));
            var mapped = maps.Count == 0 ? null : AtlasMeshBuilder.Build(source, maps, keepOriginalIndices: true);
            try
            {
                var mesh = MergeMeshBuilder.Build(mapped ? mapped : source, groups.Select(g => g.Slots).ToArray());
                if (mesh.vertexCount != source.vertexCount || mesh.vertexBufferCount != source.vertexBufferCount ||
                    !mesh.bounds.Equals(source.bounds) || mesh.blendShapeCount != source.blendShapeCount ||
                    !mesh.GetVertexAttributes().SequenceEqual(source.GetVertexAttributes()) ||
                    Enumerable.Range(0, mesh.vertexBufferCount).Any(s => mesh.GetVertexBufferStride(s) != source.GetVertexBufferStride(s)))
                {
                    Object.DestroyImmediate(mesh);
                    throw new InvalidOperationException("The compiled layout changed the mesh format or bounds.");
                }
                return mesh;
            }
            finally { if (mapped) Object.DestroyImmediate(mapped); }
        }

        internal static void Execute(BuildContext context, AmuseAvatarCompiler compiler)
        {
            if (!compiler.enabled) return;
            var root = context.AvatarRootObject;
            var state = context.GetState<AmusePlatformFinishState>();
            if (root.GetComponent<AmuseAvatarOptimizer>())
                throw new InvalidOperationException("Use either AMUSE Avatar Optimizer or AMUSE Avatar Compiler on this root, not both.");
            if (compiler._useSlotTarget && compiler._maximumSlots < 1)
                throw new InvalidOperationException("Enter a slot limit of at least 1.");
            if (state.Lifecycle == null || !state.Lifecycle.MayUsePositiveMutation || state.Lifecycle.ConsentSubjects.Count != 0 ||
                AmusePlatformFinishPlugin.ActiveBuildTarget() != BuildTarget.StandaloneWindows64 ||
                state.StructuralGraph?.Refusal != AvatarAnimationRefusal.None || state.AnimatorBindings == null)
            {
                Debug.LogWarning($"AMUSE kept the original layout. Check PC host support and animation bindings: {state.Lifecycle?.Refusal}, {state.StructuralGraph?.Refusal}.", root);
                return;
            }
            var committed = CommittedControllerGraph.Enumerate(root, state.AnimatorBindings);
            if (committed.Refusal != AvatarAnimationRefusal.None)
            {
                Debug.LogWarning("AMUSE kept the original layout: " + committed.Refusal, root);
                return;
            }
            if (state.Lifecycle.BuildPath == AmuseBuildPath.ApplyOnPlay &&
                PlayModeBuildStore.BypassCompiler(root.transform)) return;
            int CountSlots() => root.GetComponentsInChildren<Renderer>(true)
                .Where(r => r is SkinnedMeshRenderer or MeshRenderer).Sum(r => r.sharedMaterials.Length);
            var rig = Rig(root);
            var receipt = CompilerTargetCheck.For(root);
            var portfolio = state.CompilerPortfolio = new CompilerPortfolio();
            try
            {
                var recipes = portfolio.Discover(context, compiler, PolicyOf(compiler));
                if (receipt != null)
                {
                    receipt.Reached = true;
                    receipt.HasLocalCounts = true;
                    receipt.LocalSlotsBefore = receipt.LocalSlotsAfter = CountSlots();
                    receipt.Layout = "unchanged";
                    receipt.Reason = portfolio.Reasons;
                    if (receipt.Bypass) return;
                    if (receipt.Measuring && receipt.RequestedId == null)
                    {
                        receipt.Remaining = recipes.Skip(1).Select(r => r.Id).ToArray();
                        receipt.Truncated = portfolio.Truncated;
                    }
                }
                bool specific = receipt?.RequestedId != null;
                foreach (var recipe in recipes)
                {
                    if (specific && recipe.Id != receipt.RequestedId) continue;
                    if (receipt?.Measuring != true && !specific && !portfolio.Eligible(recipe)) continue;
                    if (!portfolio.TryPublish(recipe.Id, out string reason))
                    {
                        if (receipt == null) continue;
                        receipt.Reason = reason;
                        if (!receipt.Measuring && !specific) continue;
                        receipt.Permission = null;
                        receipt.Skipped = true;
                        if (receipt.Measuring) receipt.Layout = recipe.Id;
                        return;
                    }
                    if (receipt != null)
                    {
                        receipt.Layout = recipe.Id;
                        receipt.LocalSlotsAfter = CountSlots();
                        receipt.Label = portfolio.Describe(recipe);
                        receipt.Changed = recipe.Changed;
                        receipt.Estimate = recipe.Delta.Copy();
                    }
                    var graph = CommittedControllerGraph.Enumerate(root, state.AnimatorBindings);
                    if (graph.Refusal != AvatarAnimationRefusal.None || Rig(root) != rig)
                        throw new InvalidOperationException("AMUSE changed the rig or animation bindings.");
                    return;
                }
                if (specific)
                {
                    receipt.Permission = null;
                    receipt.Skipped = true;
                    receipt.Reason = "Reviewed layout changed. Compare again.";
                    if (receipt.Measuring) receipt.Layout = receipt.RequestedId;
                    else Debug.LogWarning(receipt.Reason, root);
                }
            }
            finally { state.CompilerPortfolio = null; }
        }
    }
}
