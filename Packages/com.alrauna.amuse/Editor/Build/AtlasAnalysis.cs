using System;

using System.Linq;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The read-only part of the atlas path: capture one use per
    /// renderer slot, plan the groups, and admit them against the
    /// budget. The build pass and the inspector view both call it, so
    /// the view shows the same grouping and the same refusals as the
    /// build. It creates no texture, no material, and no mesh.
    /// </summary>
    internal static class AtlasAnalysis
    {
        internal static AtlasAnalysisResult Analyze(
            GameObject avatarRoot, CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings,
            int maximumPageSize, int protectedMipLevelCount, AtlasBudgetLimits limits) =>
            Capture(avatarRoot, graph, bindings, maximumPageSize, protectedMipLevelCount, limits)(null);

        internal static SurfaceObservation Observe(GameObject avatarRoot, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, MaterialPolicies policies, AmuseBuildPath path, SurfaceOptions optimizer)
        {
            var observation = new SurfaceObservation(avatarRoot, graph, bindings, policies, path, optimizer);
            if ((SurfaceOffers.JoinEnabled(optimizer) || SurfaceOffers.AnimationEnabled(optimizer)) && graph != null &&
                graph.Refusal == AvatarAnimationRefusal.None && bindings != null)
            {
                if (SurfaceOffers.AnimationEnabled(optimizer))
                    observation.Animation = SurfaceAnimationCapture.Capture(avatarRoot, graph, bindings, observation.Slots);
                var facts = RendererJoinCapture.Capture(avatarRoot, graph, bindings, observation.Slots, policies,
                    observation.D4rk, observation.Animation);
                bool Active(RendererJoinFacts f) => observation.Animation?.Active(f.Path) == true;
                if (SurfaceOffers.JoinEnabled(optimizer))
                    observation.Joins = RendererJoinPlan.Plan(facts.Where(f => !Active(f)).ToArray(), policies, optimizer._searchEffort == 1);
                if (observation.Animation != null)
                {
                    var animated = facts.Where(f => Active(f) && f.Refusal == RendererJoinRefusal.None && f.Orders.Count >= 2)
                        .Select(f => new RendererJoinPlan(new[] { f })).ToList();
                    if (SurfaceOffers.JoinEnabled(optimizer))
                        animated.AddRange(RendererJoinPlan.Plan(facts, policies, optimizer._searchEffort == 1).Where(j => j.Members.Any(Active)));
                    observation.AnimatedCohorts = animated;
                    foreach (var f in facts)
                    {
                        var why = observation.Animation.Refusal(f.Path);
                        if (why == SurfaceAnimationRefusal.None || f.Orders.All(i => observation.Slots[i].Use == null ||
                            !observation.Slots[i].Use.Swapped && observation.Slots[i].Use.AnimatedPropertyNames.Count == 0)) continue;
                        foreach (int i in f.Orders) observation.AnimationRefusals.TryAdd(i, why);
                    }
                }
            }
            return observation;
        }

        // Freeze the observed inputs and layout proofs. A failed acquisition can
        // remove offers, but must not recapture changed inputs as a new baseline.
        internal static Func<ISet<int>, AtlasAnalysisResult> Capture(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings,
            int maximumPageSize,
            int protectedMipLevelCount,
            AtlasBudgetLimits limits, AmuseBuildPath path = AmuseBuildPath.NonPlayNdmfBuild, bool pagesEnabled = true, SurfaceOptions? options = null,
            SurfaceObservation frozen = null)
        {
            var policies = frozen?.Policies ?? new ArtistPolicyCapture().Capture(avatarRoot, graph);
            var outcomes = pagesEnabled ? AtlasUseCapture.Capture(
                avatarRoot,
                graph,
                bindings,
                protectedMipLevelCount,frozen?.Snapshot) : Array.Empty<AtlasUseOutcome>();

            var refusals = new List<AtlasUseRefusalRecord>();
            var admittedOutcomes = new List<AtlasUseOutcome>();
            for (var i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                if (!policies[i].Allows(Exclusion.Atlas))
                {
                    refusals.Add(new AtlasUseRefusalRecord(outcome.Renderer, outcome.SlotIndex,
                        AtlasUseRefusal.ArtistPolicy, outcome.Material, outcome.MemberTexture, string.Empty));
                }
                else if (outcome.Refusal != AtlasUseRefusal.None)
                {
                    refusals.Add(new AtlasUseRefusalRecord(
                        outcome.Renderer,
                        outcome.SlotIndex,
                        outcome.Refusal,
                        outcome.Material,
                        outcome.MemberTexture,
                        outcome.Detail));
                }
                else
                {
                    admittedOutcomes.Add(outcome);
                }
            }

            var uses = new List<CapturedAtlasUse>(admittedOutcomes.Count);
            foreach (var outcome in admittedOutcomes)
            {
                uses.Add(outcome.Use);
            }

            var optimizer = options ?? new SurfaceOptions(avatarRoot.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
            if (uses.Count == 0 && !SurfaceOffers.Enabled(optimizer) && !SurfaceOffers.Standalone(optimizer))
            {
                return _ => new AtlasAnalysisResult(
                    outcomes,
                    admittedOutcomes,
                    uses,
                    Array.Empty<AtlasGroupPlan>(),
                    Array.Empty<AtlasBudgetVerdict>(),
                    refusals, policies);
            }

            var rectangles = pagesEnabled ? AtlasPlacementPlanner.Plan(UnityTextureFormats.Instance, uses, maximumPageSize,
                protectedMipLevelCount, policies, admittedOutcomes.ConvertAll(o => o.Cohort)) : Array.Empty<AtlasGroupPlan>();
            var plans = new List<AtlasGroupPlan>(rectangles);
            var islandReasons = new string[rectangles.Count];
            var rectangleFailures = new string[rectangles.Count];
            var alternatives = new Dictionary<int, int>();
            for (int g = 0; g < rectangles.Count; g++)
            {
                plans[g] = AtlasIslandLayout.Consider(rectangles[g], uses, admittedOutcomes, policies,
                    maximumPageSize, protectedMipLevelCount, limits, out var alternative,
                    out rectangleFailures[g], out islandReasons[g]);
                if (alternative == null) continue;
                alternatives.Add(g, plans.Count);
                plans.Add(alternative);
            }
            var observation = frozen?.ForLevel(optimizer) ?? Observe(avatarRoot,graph,bindings,policies,path,optimizer);
            observation.Plans = plans;
            observation.Uses = uses;
            if (pagesEnabled) SurfaceOffers.Append(observation, plans, uses, admittedOutcomes, outcomes, maximumPageSize, protectedMipLevelCount);
            var parameters = ParameterOffers.Append(observation, pagesEnabled, maximumPageSize, protectedMipLevelCount,
                plans, uses, admittedOutcomes, out var parameterRefusals);
            observation.Parameters = parameters;
            observation.FinalizeOffers(plans.Count);
            RendererJoinOffers.Append(observation, plans, uses, admittedOutcomes, pagesEnabled, maximumPageSize, protectedMipLevelCount);
            var recipes = new System.Collections.ObjectModel.ReadOnlyDictionary<int, IReadOnlyDictionary<int, SurfaceRecipe>>(observation.Recipes);
            var conditional = observation.Conditional;
            var storage = new Dictionary<AtlasGroupPlan, (long Bytes, long Peak)>();
            var admitted = AdmitOrSkip(plans, uses, protectedMipLevelCount, limits, storage);
            for (int g = 0; g < rectangles.Count; g++)
                if (rectangleFailures[g] != null)
                    admitted[g] = new AtlasBudgetVerdict(AtlasUseRefusal.Layout, 0, 0);
            int captureRefusals = refusals.Count;
            return withdrawn =>
            {
                var verdicts = (AtlasBudgetVerdict[])admitted.Clone();
                if (withdrawn != null)
                    foreach (var index in withdrawn)
                        if (index < verdicts.Length) verdicts[index] = new AtlasBudgetVerdict(AtlasUseRefusal.SourceAcquisitionFailed, 0, 0);
                var selected = AtlasSelection.Choose(avatarRoot, graph, bindings, plans, uses, admittedOutcomes,
                    policies, verdicts, storage, limits, recipes, conditional, observation, parameters, parameterRefusals, withdrawn);
                refusals.RemoveRange(captureRefusals, refusals.Count - captureRefusals);
                CollectRefusals(rectangles.Count, plans, alternatives, verdicts, admittedOutcomes, maximumPageSize,
                    rectangleFailures, islandReasons, refusals);
                var reported = refusals;
                if (recipes.Count != 0 || selected.Parameters.Selected.Count != 0)
                {
                    var winners = new HashSet<(Renderer, int)>();
                    foreach (var item in selected.Parameters.Winners)
                        foreach (int order in item.Orders)
                        {
                            var slot = observation.Slots[order];
                            winners.Add((slot.Renderer, slot.SlotIndex));
                        }
                    for (int g = 0; g < plans.Count; ++g)
                        if (verdicts[g].Refusal == AtlasUseRefusal.None)
                            foreach (var i in plans[g].AdmittedUseIndices)
                                winners.Add((admittedOutcomes[i].Renderer, admittedOutcomes[i].SlotIndex));
                    // A complete surface offer can fail its budget even when
                    // each unmodified material would be a singleton. Report the
                    // actual constraint once, never a losing proposal on a winner.
                    var blocked = new Dictionary<(Renderer, int), AtlasBudgetVerdict>();
                    foreach (int g in recipes.Keys)
                    {
                        var verdict = verdicts[g];
                        if (verdict.Refusal != AtlasUseRefusal.AvatarBudget && verdict.Refusal != AtlasUseRefusal.PeakBudget &&
                            verdict.Refusal != AtlasUseRefusal.GroupBudget) continue;
                        foreach (int i in plans[g].AdmittedUseIndices)
                        {
                            var slot = admittedOutcomes[i];
                            var key = (slot.Renderer, slot.SlotIndex);
                            if (!blocked.ContainsKey(key)) blocked.Add(key, verdict);
                        }
                    }
                    reported = new List<AtlasUseRefusalRecord>();
                    foreach (var refusal in refusals)
                    {
                        var key = (refusal.Renderer, refusal.Slot);
                        if (winners.Contains(key)) continue;
                        reported.Add(blocked.TryGetValue(key, out var budget)
                            ? new AtlasUseRefusalRecord(refusal.Renderer, refusal.Slot, budget.Refusal, refusal.Material,
                                refusal.Texture, string.Empty, budget.ValueBytes, budget.LimitBytes)
                            : refusal);
                    }
                }
                return new AtlasAnalysisResult(outcomes, admittedOutcomes, uses, plans, verdicts,
                    reported, policies, selected.Bytes, selected.Peak, recipes, selected.Parameters);
            };
        }

        private static void CollectRefusals(int groupCount, List<AtlasGroupPlan> plans,
            Dictionary<int, int> alternatives, AtlasBudgetVerdict[] verdicts, List<AtlasUseOutcome> admittedOutcomes,
            int maximumPageSize, string[] rectangleFailures, string[] islandReasons, List<AtlasUseRefusalRecord> refusals)
        {

            // Alternatives overlap their parent rectangle. Report one
            // outcome per original slot, never a rejected losing proposal.
            // When the rectangle did not fit, report the feasible island
            // proposal's actual budget/selection result instead.
            for (var group = 0; group < groupCount; group++)
            {
                int report = group;
                bool hasAlternative = alternatives.TryGetValue(group, out var alternative);
                if (hasAlternative)
                {
                    var rectangular = verdicts[group];
                    var packed = verdicts[alternative];
                    // If neither fits, show the lower cost that would admit
                    // each slot. Overflow slots still need the packed layout.
                    bool cheaperSubset = rectangular.Refusal == AtlasUseRefusal.AvatarBudget &&
                        packed.Refusal == AtlasUseRefusal.AvatarBudget && rectangular.ValueBytes < packed.ValueBytes;
                    if (packed.Refusal == AtlasUseRefusal.None || plans[group].AdmittedUseIndices.Count == 0 ||
                        rectangular.Refusal != AtlasUseRefusal.None && !cheaperSubset)
                        report = alternative;
                }
                var plan = plans[report];
                foreach (var refused in plan.RefusedUses)
                {
                    var outcome = admittedOutcomes[refused.UseIndex];
                    if (hasAlternative)
                    {
                        var other = verdicts[alternative];
                        refusals.Add(new AtlasUseRefusalRecord(outcome.Renderer, outcome.SlotIndex,
                            other.Refusal, outcome.Material, outcome.MemberTexture, string.Empty,
                            other.ValueBytes, other.LimitBytes));
                        continue;
                    }
                    refusals.Add(new AtlasUseRefusalRecord(
                        outcome.Renderer,
                        outcome.SlotIndex,
                        MapPlacementRefusal(refused.Refusal),
                        outcome.Material,
                        outcome.MemberTexture,
                        PlacementDetail(
                            refused, outcome, maximumPageSize) +
                        (islandReasons[group] == null ? "" : " " + islandReasons[group])));
                }
                var verdict = verdicts[report];
                if (verdict.Refusal == AtlasUseRefusal.None)
                {
                    continue;
                }

                foreach (var useIndex in plan.AdmittedUseIndices)
                {
                    var outcome = admittedOutcomes[useIndex];
                    refusals.Add(new AtlasUseRefusalRecord(
                        outcome.Renderer,
                        outcome.SlotIndex,
                        verdict.Refusal,
                        outcome.Material,
                        outcome.MemberTexture,
                        verdict.Refusal == AtlasUseRefusal.SingleSourceGroup
                            ? AtlasRefusalDetail.SingleSourceGroup(
                                outcome.MemberTexture)
                            : verdict.Refusal == AtlasUseRefusal.Layout ? rectangleFailures[group] : string.Empty,
                        verdict.ValueBytes,
                        verdict.LimitBytes));
                }
            }
        }

        /// <summary>
        /// Skips each group whose pages hold exactly one placement,
        /// then admits the other groups against the budget. One
        /// placement is one source set, so its page would only copy
        /// the source and add memory. A skipped group adds no bytes to
        /// the avatar sum. The verdicts keep plan order.
        /// </summary>
        private static AtlasBudgetVerdict[] AdmitOrSkip(
            IReadOnlyList<AtlasGroupPlan> plans,
            IReadOnlyList<CapturedAtlasUse> uses,
            int protectedMipLevelCount,
            AtlasBudgetLimits limits, Dictionary<AtlasGroupPlan, (long Bytes, long Peak)> storage)
        {
            var verdicts = new AtlasBudgetVerdict[plans.Count];
            var admittable = new List<AtlasGroupPlan>(plans.Count);
            var admittableIndices = new List<int>(plans.Count);
            for (var group = 0; group < plans.Count; group++)
            {
                var placementCount = 0;
                foreach (var page in plans[group].Pages)
                {
                    placementCount += page.Placements.Count;
                }

                if (placementCount == 1)
                {
                    verdicts[group] = new AtlasBudgetVerdict(
                        AtlasUseRefusal.SingleSourceGroup, 0, 0);
                    continue;
                }

                admittable.Add(plans[group]);
                admittableIndices.Add(group);
            }

            var admitted = AtlasBudgetAdmission.Admit(
                admittable,
                uses,
                protectedMipLevelCount,
                limits, storage);
            for (var index = 0; index < admitted.Count; index++)
            {
                verdicts[admittableIndices[index]] = admitted[index];
            }

            return verdicts;
        }

        /// <summary>
        /// The report facts of one group whose pages all build. The
        /// source count and bytes cover the distinct sources of the
        /// admitted uses, as the budget counts them. The members follow
        /// the admitted use order of the plan.
        /// </summary>
        internal static AtlasPageSet PageSetOf(
            AtlasAnalysisResult analysis,
            int groupIndex, double? worst = null)
        {
            var plan = analysis.Plans[groupIndex];
            var sources = new HashSet<int>();
            foreach (var useIndex in plan.AdmittedUseIndices)
            {
                sources.Add(analysis.Uses[useIndex].SourceTextureInstanceId);
                foreach (var companion in analysis.Uses[useIndex].Companions)
                {
                    sources.Add(companion.SourceTextureInstanceId);
                }
            }

            var pages = new List<AtlasPageSetPage>(plan.Pages.Count);
            var pageIndexByUse = new Dictionary<int, int>();
            for (var pageIndex = 0; pageIndex < plan.Pages.Count; pageIndex++)
            {
                var page = plan.Pages[pageIndex];
                pages.Add(new AtlasPageSetPage(
                    page.Width,
                    page.Height,
                    page.Format,
                    page.MipCount,
                    page.Placements.Count, page.Compact, page.ExactTail));
                foreach (var placement in page.Placements)
                {
                    foreach (var useIndex in placement.UseIndices)
                    {
                        pageIndexByUse[useIndex] = pageIndex;
                    }
                }
            }

            foreach (var companionPage in plan.CompanionPages)
            {
                var entry = companionPage.Entry;
                pages.Add(new AtlasPageSetPage(
                    entry.Width,
                    entry.Height,
                    entry.Format,
                    entry.MipCount,
                    entry.Placements.Count, entry.Compact, entry.ExactTail,
                    companionPage.Property,
                    companionPage.MainPageIndex));
            }

            var members = new List<AtlasPageSetMember>(
                plan.AdmittedUseIndices.Count);
            foreach (var useIndex in plan.AdmittedUseIndices)
            {
                var outcome = analysis.AdmittedOutcomes[useIndex];
                var use = analysis.Uses[useIndex];
                members.Add(new AtlasPageSetMember(
                    outcome.Renderer,
                    outcome.SlotIndex,
                    outcome.Material,
                    outcome.MemberTexture,
                    use.SourceWidth,
                    use.SourceHeight,
                    pageIndexByUse[useIndex]));
            }

            return new AtlasPageSet(
                groupIndex,
                plan.Key.ShaderRowName,
                plan.Pages.Count,
                plan.AdmittedUseIndices.Count,
                AtlasBudget.GroupRetainedBytes(UnityTextureFormats.Instance, plan),
                sources.Count,
                AtlasBudget.SourceBytes(UnityTextureFormats.Instance, plan, analysis.Uses),
                pages,
                members, plan.Pages.Count != 0 && plan.Pages[0].Compact, Summary());

            string Summary()
            {
                if (!analysis.Recipes.TryGetValue(groupIndex, out var map)) return "Stock atlas.";
                var recipe = map[analysis.Uses[plan.AdmittedUseIndices[0]].CaptureOrder];
                bool mapped = analysis.ParameterOffers.TryGetValue(groupIndex, out var offer);
                var summary = recipe.Generated ? "Generated texture inputs: " : mapped ? string.Empty : "Stock atlas.";
                if (recipe.Generated)
                {
                    var names = new List<string>();
                    if (recipe.Mask.Id != 0) names.Add(recipe.Mask.Property);
                    if (recipe.Light.Id != 0) names.Add(recipe.Light.Property);
                    summary += string.Join(", ", names) + ". Extra samples per site: " + names.Count + ".";
                }
                if (recipe.Tint)
                {
                    summary += " Baked base tint. Base and fallback RGB limit: " + Number(recipe.RgbLimit) + ".";
                    if (worst.HasValue) summary += " Worst sampled difference: " + Number(worst.Value) + ".";
                }
                if (mapped) summary = (summary + " " + ParameterOffers.Summary(offer, worst.HasValue)).Trim();
                if (mapped && offer.Images != null && worst.HasValue && !recipe.Tint)
                    summary += " Worst image error as a fraction of the input limit: " + Number(worst.Value) + ".";
                else if (!worst.HasValue && (recipe.Tint || recipe.Generated)) summary += " Pending build verification.";
                return summary;

                string Number(double value) => value.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private static string PlacementDetail(
            AtlasRefusedUse refused,
            AtlasUseOutcome outcome,
            int maximumPageSize)
        {
            switch (refused.Refusal)
            {
                case AtlasPlacementRefusal.PlacementTooLarge:
                    return AtlasRefusalDetail.PlacementTooLarge(
                        refused.RegionWidth,
                        refused.RegionHeight,
                        maximumPageSize);
                case AtlasPlacementRefusal.ClampEdgeOnBc7:
                    return refused.RouteProperty == null
                        ? AtlasRefusalDetail.ClampEdgeOnBc7(
                            outcome.MemberTexture)
                        : AtlasRefusalDetail.RouteTexture(
                            refused.RouteProperty,
                            "The texture is BC7, uses Clamp wrap, and its" +
                            " UV region reaches the texture edge.");
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(refused));
            }
        }

        /// <summary>
        /// Maps a placement refusal of the Analysis layer onto the
        /// use refusal of the Build layer.
        /// </summary>
        private static AtlasUseRefusal MapPlacementRefusal(
            AtlasPlacementRefusal refusal)
        {
            switch (refusal)
            {
                case AtlasPlacementRefusal.PlacementTooLarge:
                    return AtlasUseRefusal.PlacementTooLarge;
                case AtlasPlacementRefusal.ClampEdgeOnBc7:
                    return AtlasUseRefusal.ClampEdgeOnBc7;
                default:
                    throw new ArgumentOutOfRangeException(
                        nameof(refusal));
            }
        }
    }
}
