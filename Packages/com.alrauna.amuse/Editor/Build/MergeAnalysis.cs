using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The merge analysis of one avatar: capture one use per renderer
    /// slot, plan the groups, and collect every refusal. It only reads.
    /// It creates no mesh, material or shader, so the inspector
    /// preview can run it on the scene avatar. Spec sections 6.1 to
    /// 6.4.
    /// </summary>
    internal static class MergeAnalysis
    {
        internal static MergeAnalysisResult Analyze(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings,
            MergePlanSettings settings,
            D4rkCapture d4rk)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            if (d4rk == null)
            {
                throw new ArgumentNullException(nameof(d4rk));
            }

            var outcomes = MergeUseCapture.Capture(avatarRoot, graph, bindings);
            var admittedOutcomes = new List<MergeUseOutcome>();
            var uses = new List<CapturedMergeUse>();
            var refusals = new List<MergeUseRefusalRecord>();
            foreach (var outcome in outcomes)
            {
                if (outcome.Refusal == MergeUseRefusal.None)
                {
                    admittedOutcomes.Add(outcome);
                    uses.Add(outcome.Use);
                    continue;
                }

                refusals.Add(new MergeUseRefusalRecord(
                    outcome.Renderer,
                    outcome.SlotIndex,
                    outcome.Material,
                    outcome.Refusal,
                    outcome.Detail));
            }

            var plan = KeepMeshesOfUncapturedRenderers(
                avatarRoot,
                uses,
                MergeGroupPlanner.Plan(
                    uses, new List<D4rkPredictedGroup>(), settings));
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
                graph, outcomes, admittedOutcomes, uses, plan, refusals);
        }

        /// <summary>
        /// The planner sees only renderers with a captured use. A
        /// renderer whose every slot refused, or that has no slot,
        /// keeps its mesh. Another renderer that shares that mesh
        /// would need its own clone, which duplicates the mesh. So
        /// every group on such a mesh refuses with
        /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>.
        /// Spec section 6.4, mesh sharing.
        /// </summary>
        private static MergePlan KeepMeshesOfUncapturedRenderers(
            GameObject avatarRoot,
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan)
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
            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            var keptMeshes = new Dictionary<int, string>();
            for (var index = 0; index < renderers.Length; index++)
            {
                if (captured.Contains(index))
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

            if (keptMeshes.Count == 0)
            {
                return plan;
            }

            var groups = new List<MergeGroupPlan>();
            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    plan.Refusals);
            foreach (var group in plan.Groups)
            {
                var mesh = uses[group.UseIndices[0]].MeshInstanceId;
                if (!keptMeshes.TryGetValue(mesh, out var path))
                {
                    groups.Add(group);
                    continue;
                }

                foreach (var index in group.UseIndices)
                {
                    refusals.Add((
                        index,
                        MergeUseRefusal.SharedMeshAssignmentDiffers,
                        "Renderer '" + path + "' uses the same mesh and" +
                        " merges none of its slots."));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }
    }
}
