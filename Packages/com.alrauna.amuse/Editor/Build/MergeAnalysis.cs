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
        private const string TexEnvsPath = "m_SavedProperties.m_TexEnvs";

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
            plan = AdmitAgainstExtraMemory(
                avatarRoot, graph, uses, admittedOutcomes, plan,
                settings.ExtraMemoryBytes);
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
        /// Subtracts from each group the sources that lose every user,
        /// then admits the groups against Extra Memory with
        /// <see cref="MergeBudget"/>. A refused group's uses refuse with
        /// <see cref="MergeUseRefusal.ExtraMemoryBudget"/>. Renderers
        /// that share a mesh share its clone, so a group on another
        /// renderer that merges the same submeshes of the same mesh
        /// refuses with its partner, and the budget runs again on the
        /// groups left, until no group changes. Each kept group then
        /// holds the bytes the budget charged it. Spec sections 6.6 and
        /// 6.10.
        /// </summary>
        private static MergePlan AdmitAgainstExtraMemory(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<MergeUseOutcome> admittedOutcomes,
            MergePlan plan,
            long limitBytes)
        {
            if (plan.Groups.Count == 0)
            {
                return plan;
            }

            var users = TextureUsersOf(avatarRoot, graph);
            var groups = new List<MergeGroupPlan>(plan.Groups.Count);
            foreach (var group in plan.Groups)
            {
                groups.Add(group.WithBytes(
                    CreditedTextureBytes(group, admittedOutcomes, users),
                    group.ChargesClone));
            }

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
                kept.Add(group.WithBytes(
                    group.TextureBytes, verdicts[position].PaidClone));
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
        /// The page and array bytes of the group less the sources that
        /// no longer have any user once it merges, never below 0. A
        /// source keeps a user when any material slot outside the group
        /// references it, when a member slot references it on a texture
        /// the group keeps, or when an animation curve references a
        /// material that holds it.
        /// </summary>
        private static long CreditedTextureBytes(
            MergeGroupPlan group,
            IReadOnlyList<MergeUseOutcome> admittedOutcomes,
            Dictionary<int, List<(Renderer Renderer, int Slot, string Property)>> users)
        {
            if (group.RouteSources.Count == 0)
            {
                return group.TextureBytes;
            }

            var members = new HashSet<(Renderer, int)>();
            foreach (var index in group.UseIndices)
            {
                var outcome = admittedOutcomes[index];
                members.Add((outcome.Renderer, outcome.SlotIndex));
            }

            var routed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var route in group.TextureRoutes)
            {
                routed.Add(route.Property);
            }

            var credit = 0L;
            foreach (var (textureInstanceId, bytes) in group.RouteSources)
            {
                if (!users.TryGetValue(textureInstanceId, out var list))
                {
                    continue;
                }

                var freed = true;
                foreach (var user in list)
                {
                    freed &= user.Renderer != null &&
                             members.Contains((user.Renderer, user.Slot)) &&
                             routed.Contains(user.Property);
                }

                if (freed)
                {
                    credit += bytes;
                }
            }

            return Math.Max(0, group.TextureBytes - credit);
        }

        /// <summary>
        /// Every texture reference of the avatar: each saved texture of
        /// each material slot of each renderer, by slot and property,
        /// and each saved texture of a material an animation curve
        /// references, with no renderer.
        /// </summary>
        private static Dictionary<int, List<(Renderer Renderer, int Slot, string Property)>>
            TextureUsersOf(GameObject avatarRoot, CommittedControllerGraphResult graph)
        {
            var users = new Dictionary<int, List<(Renderer Renderer, int Slot, string Property)>>();
            var texturesOf = new Dictionary<Material, List<(int Texture, string Property)>>();
            foreach (var renderer in avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                var slots = renderer.sharedMaterials;
                for (var slot = 0; slot < slots.Length; slot++)
                {
                    AddUsers(users, texturesOf, slots[slot], renderer, slot);
                }
            }

            foreach (var referenced in ReplacedObjectCleanup.CurveReferencedObjects(graph))
            {
                AddUsers(users, texturesOf, referenced as Material, null, -1);
            }

            return users;
        }

        private static void AddUsers(
            Dictionary<int, List<(Renderer Renderer, int Slot, string Property)>> users,
            Dictionary<Material, List<(int Texture, string Property)>> texturesOf,
            Material material,
            Renderer renderer,
            int slot)
        {
            if (material == null)
            {
                return;
            }

            if (!texturesOf.TryGetValue(material, out var textures))
            {
                textures = SavedTexturesOf(material);
                texturesOf.Add(material, textures);
            }

            foreach (var (texture, property) in textures)
            {
                if (!users.TryGetValue(texture, out var list))
                {
                    list = new List<(Renderer Renderer, int Slot, string Property)>();
                    users.Add(texture, list);
                }

                list.Add((renderer, slot, property));
            }
        }

        /// <summary>
        /// Every saved texture of the material with its property name,
        /// including saved entries the shader does not declare, because
        /// the build keeps every texture a material references.
        /// </summary>
        private static List<(int Texture, string Property)> SavedTexturesOf(
            Material material)
        {
            var textures = new List<(int Texture, string Property)>();
            using (var serialized = new SerializedObject(material))
            {
                var texEnvs = serialized.FindProperty(TexEnvsPath);
                if (texEnvs == null)
                {
                    return textures;
                }

                for (var index = 0; index < texEnvs.arraySize; index++)
                {
                    var element = texEnvs.GetArrayElementAtIndex(index);
                    var texture = element
                        .FindPropertyRelative("second")
                        .FindPropertyRelative("m_Texture")
                        .objectReferenceValue;
                    if (texture != null)
                    {
                        textures.Add((
                            texture.GetInstanceID(),
                            element.FindPropertyRelative("first").stringValue));
                    }
                }
            }

            return textures;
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
