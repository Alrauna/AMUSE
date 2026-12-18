using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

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

            var renderers = avatarRoot.GetComponentsInChildren<Renderer>(true);
            var sharing = SharingOf(avatarRoot, d4rk, renderers);
            var atlasUses = AtlasEvidenceOf(
                avatarRoot, graph, bindings, settings, admittedOutcomes);
            var plan = PlanWithinExtraMemory(avatarRoot, uses, atlasUses, sharing, settings);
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
                sharing, renderers);
        }

        /// <summary>
        /// What the plan must respect about d4rk, with each renderer
        /// index in the merge capture order. Under the Standard presence
        /// it holds the predicted groups and every renderer d4rk might
        /// merge, with the mesh facts the UV0 rule reads. Any presence
        /// that allows no generated group holds that refusal only. The
        /// d4rk capture lists the skinned and static mesh renderers in
        /// the same walk as <paramref name="renderers"/>, so the n-th of
        /// them is d4rk's renderer n. Spec sections 6.2 and 6.8.
        /// </summary>
        private static MergeD4rkSharing SharingOf(
            GameObject avatarRoot, D4rkCapture d4rk, IReadOnlyList<Renderer> renderers)
        {
            var generated = MergeD4rkSharing.GeneratedRefusalOf(d4rk.Presence);
            if (generated.Refusal != MergeUseRefusal.None)
            {
                return new MergeD4rkSharing(
                    new D4rkPredictedGroup[0],
                    generated.Refusal,
                    generated.Detail,
                    new (int, string, int, int, int, int)[0]);
            }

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

            var mayMerge =
                new List<(int RendererIndex, string Path, int MeshInstanceId, int VertexCount, int Uv0Dimension, int Uv0Bytes)>();
            var curveSignatures = new Dictionary<int, string>();
            var slotShaders = new Dictionary<int, IReadOnlyList<string>>();
            foreach (var facts in d4rk.Renderers)
            {
                if (!D4rkMergeRule.MayMerge(d4rk, facts))
                {
                    continue;
                }

                var index = captureIndexOf[facts.RendererIndex];
                var renderer = renderers[index];
                var mesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                if (mesh == null ||
                    facts.Path != AnimationUtility.CalculateTransformPath(
                        renderer.transform, avatarRoot.transform))
                {
                    throw new InvalidOperationException(
                        "A renderer d4rk might merge changed between the d4rk" +
                        " capture and the merge analysis.");
                }

                var hasUv0 = mesh.HasVertexAttribute(VertexAttribute.TexCoord0);
                mayMerge.Add((
                    index,
                    facts.Path,
                    mesh.GetInstanceID(),
                    mesh.vertexCount,
                    hasUv0 ? mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0) : 0,
                    hasUv0 ? MergeUseCapture.Uv0BytesOf(mesh) : 0));
                curveSignatures.Add(index, facts.AnimationCurveSignature);
                var shaders = new List<string>();
                foreach (var material in renderer.sharedMaterials)
                {
                    shaders.Add(material == null || material.shader == null ? null : material.shader.name);
                }

                slotShaders.Add(index, shaders);
            }

            var groups = new List<D4rkPredictedGroup>();
            foreach (var predicted in D4rkMergeRule.Predict(d4rk))
            {
                var members = new List<int>(predicted.RendererIndices.Count);
                foreach (var index in predicted.RendererIndices)
                {
                    members.Add(captureIndexOf[index]);
                }

                groups.Add(new D4rkPredictedGroup(members));
            }

            return new MergeD4rkSharing(
                groups, MergeUseRefusal.None, string.Empty, mayMerge, curveSignatures, slotShaders);
        }

        /// <summary>
        /// Plans the groups and admits them against Extra Memory. Each
        /// use of a generated group that the budget drops may then join
        /// only canonical groups, so the plan runs again with every
        /// planner rule in force, until the budget drops no generated
        /// group of a use that could still join one. Stage 1 adds no
        /// bytes and needs no ID, so a dropped group still merges its
        /// equal uses where draw order and d4rk allow. The set of such
        /// uses only grows, so the loop ends after at most one round
        /// per use. Spec section 6.3.
        /// </summary>
        private static MergePlan PlanWithinExtraMemory(
            GameObject avatarRoot,
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<CapturedAtlasUse> atlasUses,
            MergeD4rkSharing sharing,
            MergePlanSettings settings)
        {
            var canonicalOnly = new Dictionary<int, (MergeUseRefusal Refusal, string Detail)>();
            while (true)
            {
                var plan = KeepMeshesOfUncapturedRenderers(
                    avatarRoot,
                    uses,
                    MergeGroupPlanner.Plan(uses, atlasUses, sharing, settings, canonicalOnly));
                var count = canonicalOnly.Count;
                plan = AdmitAgainstExtraMemory(uses, plan, settings.ExtraMemoryBytes, canonicalOnly);
                if (canonicalOnly.Count == count)
                {
                    return plan;
                }
            }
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
        /// refuses with its partner. A shared group whose draw order
        /// relies on the placement of a refused group refuses with
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>
        /// (<see cref="MergeGroupPlanner.PlacementOrphans"/>). The
        /// budget runs again on the groups left, until no group
        /// changes. Each kept group then
        /// holds the bytes the budget charged it. The sources of pages
        /// and arrays are never subtracted: as in the atlas budget, they
        /// count as retained, because proof that a source has no other
        /// reference is not available. Each use of a dropped generated
        /// group enters <paramref name="canonicalOnly"/> with its
        /// refusal, unless it is there already. Spec sections 6.4, 6.6
        /// and 6.10.
        /// </summary>
        private static MergePlan AdmitAgainstExtraMemory(
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan,
            long limitBytes,
            Dictionary<int, (MergeUseRefusal Refusal, string Detail)> canonicalOnly)
        {
            if (plan.Groups.Count == 0)
            {
                return plan;
            }

            var groups = new List<MergeGroupPlan>(plan.Groups);

            var refusedDetail = new Dictionary<int, string>();
            var orphanDetail = new Dictionary<int, string>();
            List<int> alive;
            IReadOnlyList<(bool Admitted, long ValueBytes, long ChargedBytes, IReadOnlyList<string> PaidCosts)> verdicts;
            while (true)
            {
                alive = new List<int>();
                for (var index = 0; index < groups.Count; index++)
                {
                    if (!refusedDetail.ContainsKey(index) && !orphanDetail.ContainsKey(index))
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

                changed |= RefuseSharedMeshPartners(groups, refusedDetail);
                var dropped = new HashSet<int>(refusedDetail.Keys);
                dropped.UnionWith(orphanDetail.Keys);
                foreach (var orphan in MergeGroupPlanner.PlacementOrphans(uses, groups, dropped))
                {
                    orphanDetail.Add(orphan.Key, orphan.Value);
                    changed = true;
                }

                if (!changed)
                {
                    break;
                }
            }

            if (refusedDetail.Count == 0 && orphanDetail.Count == 0 &&
                !ChargesDiffer(groups, alive, verdicts))
            {
                return new MergePlan(groups, plan.Refusals);
            }

            var kept = new List<MergeGroupPlan>(alive.Count);
            for (var position = 0; position < alive.Count; position++)
            {
                var group = groups[alive[position]];
                kept.Add(group.WithChargedCosts(verdicts[position].PaidCosts));
            }

            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    plan.Refusals);
            foreach (var pair in refusedDetail)
            {
                AddRefusals(
                    groups[pair.Key], MergeUseRefusal.ExtraMemoryBudget, pair.Value, refusals, canonicalOnly);
            }

            foreach (var pair in orphanDetail)
            {
                AddRefusals(
                    groups[pair.Key], MergeUseRefusal.DrawOrderNotContiguous, pair.Value, refusals, canonicalOnly);
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(kept, refusals);
        }

        /// <summary>
        /// Refuses every use of a dropped group, and makes each use of
        /// a dropped generated group canonical-only with that refusal.
        /// </summary>
        private static void AddRefusals(
            MergeGroupPlan group,
            MergeUseRefusal refusal,
            string detail,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals,
            Dictionary<int, (MergeUseRefusal Refusal, string Detail)> canonicalOnly)
        {
            foreach (var index in group.UseIndices)
            {
                refusals.Add((index, refusal, detail));
                if (group.Stage == MergeStage.Generated && !canonicalOnly.ContainsKey(index))
                {
                    canonicalOnly.Add(index, (refusal, detail));
                }
            }
        }

        private static bool ChargesDiffer(
            List<MergeGroupPlan> groups,
            List<int> alive,
            IReadOnlyList<(bool Admitted, long ValueBytes, long ChargedBytes, IReadOnlyList<string> PaidCosts)> verdicts)
        {
            for (var position = 0; position < alive.Count; position++)
            {
                var charged = new HashSet<string>(
                    groups[alive[position]].ChargedCosts, StringComparer.Ordinal);
                if (!charged.SetEquals(verdicts[position].PaidCosts))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Refuses every group that merges the same submeshes of the
        /// same mesh as a refused group, on another renderer, with the
        /// same detail, because both renderers draw one clone. Returns
        /// whether it refused a group.
        /// </summary>
        private static bool RefuseSharedMeshPartners(
            List<MergeGroupPlan> groups,
            Dictionary<int, string> refusedDetail)
        {
            var changed = false;
            var refused = new List<int>(refusedDetail.Keys);
            foreach (var index in refused)
            {
                foreach (var part in groups[index].MeshParts)
                {
                    for (var other = 0; other < groups.Count; other++)
                    {
                        if (refusedDetail.ContainsKey(other) ||
                            !MergeGroupPlanner.Contains(groups[other].MeshParts, part))
                        {
                            continue;
                        }

                        refusedDetail[other] = refusedDetail[index];
                        changed = true;
                    }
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
        /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, and
        /// each shared group whose draw order relies on the placement
        /// of such a group refuses with
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>.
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

            var dropped = new Dictionary<int, string>();
            for (var g = 0; g < plan.Groups.Count; g++)
            {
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
                    dropped.Add(g, path);
                }
            }

            var orphans = MergeGroupPlanner.PlacementOrphans(uses, plan.Groups, dropped.Keys);
            var groups = new List<MergeGroupPlan>();
            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>(
                    plan.Refusals);
            for (var g = 0; g < plan.Groups.Count; g++)
            {
                var group = plan.Groups[g];
                if (dropped.TryGetValue(g, out var path))
                {
                    foreach (var index in group.UseIndices)
                    {
                        refusals.Add((
                            index,
                            MergeUseRefusal.SharedMeshAssignmentDiffers,
                            "Renderer '" + path + "' uses the same mesh and" +
                            " merges none of its slots."));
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
