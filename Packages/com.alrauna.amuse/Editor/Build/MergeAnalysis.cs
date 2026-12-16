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
    /// slot, capture the atlas evidence of the same slots, plan the
    /// groups, admit them against Extra Memory, and collect every
    /// refusal. It only reads. It creates no mesh, material, texture or
    /// shader, so the inspector preview can run it on the scene avatar.
    /// Spec sections 6.1 to 6.4, 6.6 and 6.10.
    /// <para>
    /// The atlas evidence comes from the atlas capture, whether or not
    /// Atlasing is on. When Atlasing is on, the atlas pass has already
    /// run, so its page materials are ordinary inputs here.
    /// </para>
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

            var atlasUses = AtlasEvidenceOf(
                avatarRoot, graph, bindings, settings, admittedOutcomes);
            var plan = KeepMeshesOfUncapturedRenderers(
                avatarRoot,
                uses,
                MergeGroupPlanner.Plan(
                    uses, atlasUses, new List<D4rkPredictedGroup>(), settings));
            plan = AdmitAgainstExtraMemory(uses, plan, settings.ExtraMemoryBytes);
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
                graph, outcomes, admittedOutcomes, uses, plan, refusals, settings);
        }

        /// <summary>
        /// The atlas evidence of each admitted merge use: the captured
        /// atlas use of the same slot when the atlas capture admits it,
        /// or null. Settings outside the atlas range leave every entry
        /// null, so no texture takes the atlas route.
        /// </summary>
        private static IReadOnlyList<CapturedAtlasUse> AtlasEvidenceOf(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings,
            MergePlanSettings settings,
            IReadOnlyList<MergeUseOutcome> admittedOutcomes)
        {
            var evidence = new CapturedAtlasUse[admittedOutcomes.Count];
            if (admittedOutcomes.Count == 0 || !settings.AtlasSettingsInRange)
            {
                return evidence;
            }

            var admitted = new Dictionary<(Renderer, int), CapturedAtlasUse>();
            foreach (var outcome in AtlasUseCapture.Capture(
                avatarRoot, graph, bindings, settings.ProtectedMipLevelCount))
            {
                if (outcome.Refusal == AtlasUseRefusal.None)
                {
                    admitted[(outcome.Renderer, outcome.SlotIndex)] = outcome.Use;
                }
            }

            for (var index = 0; index < evidence.Length; index++)
            {
                var outcome = admittedOutcomes[index];
                admitted.TryGetValue(
                    (outcome.Renderer, outcome.SlotIndex), out evidence[index]);
            }

            return evidence;
        }

        /// <summary>
        /// Admits the groups against Extra Memory with
        /// <see cref="MergeBudget"/>. A refused group's uses refuse with
        /// <see cref="MergeUseRefusal.ExtraMemoryBudget"/>. Renderers
        /// that share a mesh share its clone, so a group on another
        /// renderer that merges the same submeshes of the same mesh
        /// refuses with its partner, and the budget runs again on the
        /// groups left, until no group changes. Each kept group then
        /// holds the bytes the budget charged it. The sources of pages
        /// and arrays are never subtracted: as in the atlas budget, they
        /// count as retained, because proof that a source has no other
        /// reference is not available. Spec sections 6.6 and 6.10.
        /// </summary>
        private static MergePlan AdmitAgainstExtraMemory(
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan,
            long limitBytes)
        {
            if (plan.Groups.Count == 0)
            {
                return plan;
            }

            var groups = new List<MergeGroupPlan>(plan.Groups);

            var refusedDetail = new Dictionary<int, string>();
            List<int> alive;
            IReadOnlyList<(bool Admitted, long ValueBytes, long ChargedBytes, bool PaidClone)> verdicts;
            while (true)
            {
                alive = new List<int>();
                for (var index = 0; index < groups.Count; index++)
                {
                    if (!refusedDetail.ContainsKey(index))
                    {
                        alive.Add(index);
                    }
                }

                var candidates = new List<MergeGroupPlan>(alive.Count);
                foreach (var index in alive)
                {
                    candidates.Add(groups[index]);
                }

                verdicts = MergeBudget.Decide(candidates, limitBytes);
                var changed = false;
                for (var position = 0; position < alive.Count; position++)
                {
                    if (!verdicts[position].Admitted)
                    {
                        refusedDetail[alive[position]] = MergeBudget.RefusalDetail(
                            verdicts[position].ValueBytes, limitBytes);
                        changed = true;
                    }
                }

                changed |= RefuseSharedMeshPartners(uses, groups, refusedDetail);
                if (!changed)
                {
                    break;
                }
            }

            if (refusedDetail.Count == 0 && !ChargesDiffer(groups, alive, verdicts))
            {
                return new MergePlan(groups, plan.Refusals);
            }

            var kept = new List<MergeGroupPlan>(alive.Count);
            for (var position = 0; position < alive.Count; position++)
            {
                var group = groups[alive[position]];
                kept.Add(group.WithChargedClone(verdicts[position].PaidClone));
            }

            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    plan.Refusals);
            foreach (var pair in refusedDetail)
            {
                foreach (var index in groups[pair.Key].UseIndices)
                {
                    refusals.Add((index, MergeUseRefusal.ExtraMemoryBudget, pair.Value));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(kept, refusals);
        }

        private static bool ChargesDiffer(
            List<MergeGroupPlan> groups,
            List<int> alive,
            IReadOnlyList<(bool Admitted, long ValueBytes, long ChargedBytes, bool PaidClone)> verdicts)
        {
            for (var position = 0; position < alive.Count; position++)
            {
                if (groups[alive[position]].ChargesClone != verdicts[position].PaidClone)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Refuses every group that merges the same submeshes of the
        /// same mesh as a refused group on another renderer, with the
        /// same detail, because both renderers draw one clone. Returns
        /// whether it refused a group.
        /// </summary>
        private static bool RefuseSharedMeshPartners(
            IReadOnlyList<CapturedMergeUse> uses,
            List<MergeGroupPlan> groups,
            Dictionary<int, string> refusedDetail)
        {
            var changed = false;
            var refused = new List<int>(refusedDetail.Keys);
            foreach (var index in refused)
            {
                var group = groups[index];
                var submesh = uses[group.UseIndices[0]].SubmeshIndex;
                for (var other = 0; other < groups.Count; other++)
                {
                    if (refusedDetail.ContainsKey(other) ||
                        groups[other].MeshInstanceId != group.MeshInstanceId ||
                        uses[groups[other].UseIndices[0]].SubmeshIndex != submesh)
                    {
                        continue;
                    }

                    refusedDetail[other] = refusedDetail[index];
                    changed = true;
                }
            }

            return changed;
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
