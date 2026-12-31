using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Read-only analysis for preview and build. Atlas pages, when enabled, are already
    /// ordinary material inputs here. Exact grouping adds no texture or vertex data.
    /// </summary>
    internal static class MergeAnalysis
    {
        internal static IReadOnlyList<MergeUseOutcome> CaptureForMerge(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, MaterialPolicies policies, GeneratedPageBindings generated = null)
        {
            HashSet<int> outline = null;
            var settings = root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            if (SurfaceOffers.OutlinesEnabled(settings))
            {
                int order = 0;
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                foreach (var material in renderer.sharedMaterials)
                {
                    var policy = policies[order];
                    if (material != null && material.HasProperty("_EnableOutlines") && policy.Quality > 0 &&
                        policy.Allows(Exclusion.Merge | Exclusion.Approximate) &&
                        (material.GetFloat("_EnableOutlines") != 0 || MergeUseCapture.AdmitsOutline(material)))
                        (outline ??= new HashSet<int>()).Add(order);
                    ++order;
                }
            }
            return MergeUseCapture.Capture(root, graph, bindings, generatedPages: generated, outlineOrders: outline,
                standardPolicies: settings != null && MergePass.Consolidate(settings) ? policies : null);
        }

        internal static IReadOnlyList<MergeUseOutcome> WithOutlineRows(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer settings,
            CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings, MaterialPolicies policies,
            IReadOnlyList<MergeUseOutcome> projected)
        {
            if (projected != null && !SurfaceOffers.OutlinesEnabled(settings)) return projected;
            var fresh = CaptureForMerge(settings.gameObject, graph, bindings, policies);
            if (projected == null) return fresh;
            var result = new List<MergeUseOutcome>(projected);
            for (int i = 0; i < result.Count; ++i)
            {
                var old = result[i];
                var live = fresh[i];
                if ((live.Outline || live.Refusal == MergeUseRefusal.NoMergeModel) &&
                    old.Refusal == MergeUseRefusal.NoMergeModel && old.Use == null &&
                    old.Material == live.Material && old.Renderer == live.Renderer && old.SlotIndex == live.SlotIndex)
                    result[i] = live;
            }
            return result;
        }

        internal static MergeAnalysisResult Analyze(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings,
            MergePlanSettings settings,
            D4rkCapture d4rk,
            IReadOnlyList<MergeUseOutcome> captured = null,
            ArtistPolicyCapture artist = null, ISet<Renderer> pageCopies = null,
            MaterialSelection.Projection projection = null, GeneratedPageBindings generatedPages = null,
            ISet<int> reservedOrders = null,
            Func<IReadOnlyList<CapturedMergeUse>, MergePlan, MergePlan> selectGroups = null)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            if (d4rk == null)
            {
                throw new ArgumentNullException(nameof(d4rk));
            }

            artist ??= new ArtistPolicyCapture();
            var policies = projection?.Policies ?? artist.Capture(avatarRoot, graph);
            var outcomes = captured ?? CaptureForMerge(avatarRoot, graph, bindings, policies, generatedPages);
            // Even a refused use can be pinned. Absorbing an earlier slot
            // would move its index and rewrite all its swap curves.
            Dictionary<Renderer, int> lastPinned = null;
            if (policies.HasOverrides)
                for (int i = 0; i < outcomes.Count; i++)
                    if (!policies[i].Allows(Exclusion.Merge))
                    {
                        lastPinned ??= new Dictionary<Renderer, int>();
                        lastPinned[outcomes[i].Renderer] = outcomes[i].SlotIndex;
                    }
            var admittedOutcomes = new List<MergeUseOutcome>();
            var uses = new List<CapturedMergeUse>();
            var refusals = new List<MergeUseRefusalRecord>();
            for (int order = 0; order < outcomes.Count; order++)
            {
                if (reservedOrders?.Contains(order) == true) continue;
                var outcome = outcomes[order];
                if (lastPinned != null && lastPinned.TryGetValue(outcome.Renderer, out var last) &&
                    outcome.SlotIndex <= last)
                {
                    refusals.Add(new MergeUseRefusalRecord(outcome.Renderer, outcome.SlotIndex,
                        outcome.Material, MergeUseRefusal.ArtistPolicy, "Keep slot " + last + " at its original index."));
                    continue;
                }
                if (outcome.Refusal == MergeUseRefusal.None)
                {
                    admittedOutcomes.Add(outcome);
                    // Atlas produces a private mesh per touched renderer. A
                    // renderer ID is unique among both renderers and live meshes.
                    uses.Add(pageCopies != null && pageCopies.Contains(outcome.Renderer)
                        ? outcome.Use.OnPrivateMesh(outcome.Renderer.GetInstanceID()) : outcome.Use);
                    continue;
                }

                refusals.Add(new MergeUseRefusalRecord(
                    outcome.Renderer,
                    outcome.SlotIndex,
                    outcome.Material,
                    outcome.Refusal,
                    outcome.Detail));
            }

            var renderers = projection?.Renderers ?? avatarRoot.GetComponentsInChildren<Renderer>(true);
            var sharing = SharingOf(avatarRoot, d4rk, renderers, captured);
            var plan = KeepWritableGroups(
                avatarRoot, renderers, uses, MergeGroupPlanner.Plan(uses, sharing, settings, policies),
                graph, bindings, pageCopies);
            if (selectGroups != null) plan = selectGroups(uses, plan);
            var selection = new StockSelection(avatarRoot, renderers, uses, graph, settings, policies, ref plan, pageCopies, projection);
            foreach (var refusal in plan.Refusals)
            {
                var outcome = admittedOutcomes[refusal.UseIndex];
                refusals.Add(new MergeUseRefusalRecord(
                    outcome.Renderer,
                    outcome.SlotIndex,
                    outcome.Material,
                    refusal.Refusal,
                    refusal.Detail));
            }

            return new MergeAnalysisResult(
                graph, outcomes, admittedOutcomes, uses, plan, refusals, settings,
                sharing, renderers, policies, artist, selection, captured == null && projection == null ? bindings : null,
                generatedPages, reservedOrders?.Count > 0);
        }

        /// <summary>Map d4rk's mesh renderer indices to the capture's all-renderer order.</summary>
        internal static MergeD4rkSharing SharingOf(
            GameObject avatarRoot, D4rkCapture d4rk, IReadOnlyList<Renderer> renderers,
            IReadOnlyList<MergeUseOutcome> projection = null)
        {
            if (d4rk.Presence != D4rkPresence.PendingStandard)
            {
                return MergeD4rkSharing.None;
            }

            var captureIndexOf = new List<int>();
            for (var index = 0; index < renderers.Count; index++)
            {
                if (renderers[index] is SkinnedMeshRenderer || renderers[index] is MeshRenderer)
                {
                    captureIndexOf.Add(index);
                }
            }

            if (captureIndexOf.Count != d4rk.Renderers.Count)
            {
                throw new InvalidOperationException(
                    "The d4rk capture saw other renderers than the merge capture.");
            }

            var slots = new Dictionary<int, (string Path, string[] Shaders)>();
            var groups = new List<D4rkPredictedGroup>();
            foreach (var predicted in D4rkMergeRule.Predict(d4rk))
            {
                var members = new List<int>(predicted.RendererIndices.Count);
                foreach (var rendererIndex in predicted.RendererIndices)
                {
                    var facts = d4rk.Renderers[rendererIndex];
                    var index = captureIndexOf[rendererIndex];
                    var renderer = renderers[index];
                    if (UnityRendererGeometryExtractor.SharedMeshOf(renderer) == null ||
                        facts.Path != AnimationUtility.CalculateTransformPath(
                            renderer.transform, avatarRoot.transform))
                    {
                        throw new InvalidOperationException(
                            "A renderer d4rk might merge changed between the d4rk" +
                            " capture and the merge analysis.");
                    }

                    var materials = renderer.sharedMaterials;
                    var shaders = new string[materials.Length];
                    for (var slot = 0; slot < materials.Length; slot++)
                    {
                        var material = materials[slot];
                        shaders[slot] = material == null || material.shader == null ? null : material.shader.name;
                    }

                if (projection != null)
                    foreach (var candidate in projection)
                        if (candidate.Renderer == renderer && candidate.Use?.GeneratedProjection == true)
                            shaders[candidate.SlotIndex] = candidate.Use.ShaderRowName;
                    slots.Add(index, (facts.Path, shaders));
                    members.Add(index);
                }

                groups.Add(new D4rkPredictedGroup(members));
            }

            return new MergeD4rkSharing(groups, slots);
        }

        // NDMF commits special motions by identity. A tuple rewrites its own
        // bindings; absorbing any slot also renumbers every later slot, even
        // one that failed capture. Mesh aliases must keep identical layouts.
        internal static Dictionary<int, string> SpecialMotionConflicts(
            CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings,
            IReadOnlyList<Renderer> renderers, IReadOnlyList<CapturedMergeUse> uses, MergePlan plan)
        {
            var conflicts = new Dictionary<int, string>();
            if (graph == null || bindings == null) return conflicts;
            var seen = new HashSet<AnimationClip>();
            Dictionary<string, (Renderer Renderer, int Count, int Mesh)> byPath = null;
            var last = new Dictionary<int, (int Slot, string Clip)>();
            var protectedSlots = new Dictionary<(int Mesh, int Slot), string>();
            foreach (var layer in graph.AvatarLayers)
            {
                foreach (var clip in layer.Clips)
                {
                    if (!seen.Add(clip) || !(graph.HasNestedUse(clip) || bindings.IsSpecialMotion(clip))) continue;
                    foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    {
                        if (binding.type == null || !LiveAnimationObservation.TryParseMaterialSlotBinding(
                                binding.propertyName, out var slot)) continue;

                        if (byPath == null)
                        {
                            byPath = new Dictionary<string, (Renderer, int, int)>(StringComparer.Ordinal);
                            foreach (var use in uses)
                            {
                                if (byPath.ContainsKey(use.RendererPath)) continue;
                                var renderer = renderers[use.RendererIndex];
                                byPath.Add(use.RendererPath, (renderer, renderer.sharedMaterials.Length, use.MeshInstanceId));
                            }
                        }

                        if (!byPath.TryGetValue(binding.path, out var target) ||
                            !binding.type.IsInstanceOfType(target.Renderer) || slot >= target.Count) continue;

                        protectedSlots[(target.Mesh, slot)] = clip.name;
                        if (!last.TryGetValue(target.Mesh, out var previous) || slot > previous.Slot)
                            last[target.Mesh] = (slot, clip.name);
                    }
                }
            }

            if (last.Count == 0) return conflicts;
            for (var g = 0; g < plan.Groups.Count; g++)
            {
                var group = plan.Groups[g];
                var previousRenderer = -1;
                foreach (var index in group.UseIndices)
                {
                    var use = uses[index];
                    var absorbed = previousRenderer == use.RendererIndex;
                    previousRenderer = use.RendererIndex;
                    if (!last.TryGetValue(use.MeshInstanceId, out var marker)) continue;
                    if (group.Tuples != null &&
                        protectedSlots.TryGetValue((use.MeshInstanceId, use.SlotIndex), out var clip))
                        marker = (use.SlotIndex, clip);
                    else if (!absorbed || use.SlotIndex > marker.Slot)
                        continue;

                        conflicts.Add(g, "Merging would rewrite slot " + marker.Slot +
                            " of a special motion or clip shared with a nested Animator: '" + marker.Clip + "'.");
                    break;
                }
            }

            return conflicts;
        }

        /// <summary>
        /// The planner sees only renderers with a captured use. A
        /// renderer whose every slot refused, or that has no slot,
        /// keeps its mesh. Another renderer that shares that mesh
        /// would need its own clone, which duplicates the mesh. So
        /// every group on such a mesh refuses with
        /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, and
        /// each shared group whose draw order relies on the placement
        /// of such a group refuses with
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>.
        /// Spec section 6.4, mesh sharing.
        /// </summary>
        private static MergePlan KeepWritableGroups(
            GameObject avatarRoot,
            IReadOnlyList<Renderer> renderers,
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, ISet<Renderer> pageCopies)
        {
            if (plan.Groups.Count == 0)
            {
                return plan;
            }

            var captured = new HashSet<int>();
            foreach (var use in uses)
            {
                captured.Add(use.RendererIndex);
            }

            // The capture walks the renderers in this order, so the
            // position is the renderer index of a captured use.
            var keptMeshes = new Dictionary<int, string>();
            for (var index = 0; index < renderers.Count; index++)
            {
                if (captured.Contains(index) || pageCopies != null && pageCopies.Contains(renderers[index]))
                {
                    continue;
                }

                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(
                    renderers[index]);
                if (mesh != null && !keptMeshes.ContainsKey(mesh.GetInstanceID()))
                {
                    keptMeshes.Add(
                        mesh.GetInstanceID(),
                        AnimationUtility.CalculateTransformPath(
                            renderers[index].transform, avatarRoot.transform));
                }
            }

            var special = SpecialMotionConflicts(graph, bindings, renderers, uses, plan);
            if (keptMeshes.Count == 0 && special.Count == 0) return plan;

            var dropped = new Dictionary<int, (MergeUseRefusal Reason, string Detail)>();
            for (var g = 0; g < plan.Groups.Count; g++)
            {
                if (special.TryGetValue(g, out var conflict))
                {
                    dropped.Add(g, (MergeUseRefusal.UnrecognizedRendererBinding, conflict));
                    continue;
                }

                string path = null;
                foreach (var part in plan.Groups[g].MeshParts)
                {
                    if (path == null)
                    {
                        keptMeshes.TryGetValue(part.MeshInstanceId, out path);
                    }
                }

                if (path != null)
                {
                    dropped.Add(g, (MergeUseRefusal.SharedMeshAssignmentDiffers,
                        "Renderer '" + path + "' uses the same mesh and merges none of its slots."));
                }
            }

            if (dropped.Count == 0)
            {
                return plan;
            }
            return Drop(uses, plan, dropped);
        }

        internal static MergePlan Drop(IReadOnlyList<CapturedMergeUse> uses, MergePlan plan,
            Dictionary<int, (MergeUseRefusal Reason, string Detail)> dropped)
        {

            var orphans = MergeGroupPlanner.PlacementOrphans(uses, plan.Groups, dropped.Keys);
            var groups = new List<MergeGroupPlan>();
            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    plan.Refusals);
            for (var g = 0; g < plan.Groups.Count; g++)
            {
                var group = plan.Groups[g];
                if (dropped.TryGetValue(g, out var refusal))
                {
                    foreach (var index in group.UseIndices)
                    {
                        refusals.Add((index, refusal.Reason, refusal.Detail));
                    }
                }
                else if (orphans.TryGetValue(g, out var detail))
                {
                    foreach (var index in group.UseIndices)
                    {
                        refusals.Add((index, MergeUseRefusal.DrawOrderNotContiguous, detail));
                    }
                }
                else
                {
                    groups.Add(group);
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }
    }
}
