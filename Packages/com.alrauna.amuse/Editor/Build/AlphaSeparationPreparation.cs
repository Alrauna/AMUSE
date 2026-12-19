using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Substitutes only one family's shader-opaque-conversion step for one
    /// admitted material — attestation, eligibility and clone preparation —
    /// taking the depth-test policy the avatar chose and returning either a
    /// mapped opaque <see cref="Material"/> or a conversion refusal, plus
    /// whether eligibility admitted the source through that policy. They
    /// exist so public-package fixtures whose stand-in shaders deliberately
    /// fail source attestation can still drive the feature: the internal
    /// barrier overload takes them as optional final parameters, and
    /// production passes nothing and runs the real
    /// <see cref="PoiyomiOpaqueConversion"/> and
    /// <see cref="LilToonOpaqueTarget"/> paths.
    /// <para>
    /// The policy input and the divergence and normalization outputs make
    /// the seam boundary carry the same facts the real route reads off its
    /// eligibility result, so the per-slot disclosures see one contract on
    /// both routes.
    /// </para>
    /// <para>
    /// Delegates on an existing overload, not an interface, registry,
    /// adapter hierarchy, result framework, or a test fixture framework.
    /// </para>
    /// </summary>
    internal delegate bool VerifiedPoiyomiConversion(
        Material live,
        CapturedMaterialEvidence derived,
        bool allowDepthTestChange,
        Material preparedOpaque,
        out Material opaque,
        out PoiyomiOpaqueConversionRefusal refusal,
        out bool depthTestDivergence,
        out bool premultiplyNormalization);

    /// <summary>
    /// The verified-fixture seam for the lilToon conversion families
    /// (cutout and transparent) — the exact shape of
    /// <see cref="VerifiedPoiyomiConversion"/> with the
    /// lilToon refusal vocabulary.
    /// </summary>
    internal delegate bool VerifiedLilToonConversion(
        Material live,
        CapturedMaterialEvidence derived,
        bool allowDepthTestChange,
        Material preparedOpaque,
        out Material opaque,
        out LilToonOpaqueConversionRefusal refusal,
        out bool depthTestDivergence);

    /// <summary>
    /// Barrier-side alpha-separation preparation: conversion-relevance
    /// resolution, per-slot conversion admission, the shader-family branch,
    /// the opaque mapping, material clone creation and naming, and
    /// mesh clone creation. It runs inside the extension-free semantic barrier
    /// and mutates nothing but AMUSE-owned transient objects — no renderer, no
    /// clip, no source asset, and no asset saving.
    /// <para>
    /// The shader-family branch lives here and nowhere else: Poiyomi and
    /// the two lilToon alpha frontends (cutout and transparent) convert,
    /// the opaque lilToon frontend is already the canonical opaque answer
    /// and maps to itself, and every other family is refused with
    /// <see cref="AlphaSeparationSlotRefusal.OpaqueConversionUnsupportedFamily"/>.
    /// Adding a conversion family later means adding one case here and
    /// one entry in each family map, and nothing else in the feature.
    /// </para>
    /// </summary>
    internal static class AlphaSeparationPreparation
    {
        /// <summary>
        /// Prepares one renderer's alpha separation for the later apply pass.
        /// Returns the retained record, or null when no candidate slot
        /// survived preparation — in which case nothing was prepared and
        /// nothing is retained for the renderer.
        /// <para>
        /// Every admitted material of a candidate slot must map before that
        /// slot is prepared at all; a slot with any unmapped admitted value is
        /// dropped here and never reaches validation. Mappings are registered
        /// avatar-wide only after a slot's full admitted set has mapped, so a
        /// refused slot leaves no prepared state behind, and clones created
        /// for its earlier admitted materials are destroyed immediately —
        /// they are AMUSE-owned transients from this same call.
        /// </para>
        /// <para>
        /// The two percent vectors carry one pair per slot ordinal, selected
        /// from the slot's own recorded proof arm. Both gates read the slot's
        /// own pair, so a mixed renderer never folds or refuses one slot by
        /// another arm's value. The membership vector records which arm each
        /// slot selected and carries the fold cause the folded disclosures
        /// report. All three vectors cover the largest binding index plus
        /// one. The optional separator-off vector records which slot's arm
        /// a separator sub-switch disables. A null leaves every arm
        /// enabled. A disabled arm's slots never fold and never prepare:
        /// they record
        /// <see cref="AlphaSeparationSlotRefusal.SeparatorOffByPolicy"/>
        /// instead.
        /// </para>
        /// </summary>
        internal static PreparedRendererSeparation Prepare(
            AmusePlatformFinishState state,
            UnityRendererMutationTarget target,
            string rendererPath,
            MeshSeparationPlan plan,
            CapturedAnimationEvidence evidence,
            IReadOnlyList<Material> admittedLiveMaterials,
            VerifiedPoiyomiConversion poiyomiConversion,
            VerifiedLilToonConversion lilToonConversion,
            IReadOnlyList<int> coveragePercentsBySlot,
            IReadOnlyList<int> preservePercentsBySlot,
            IReadOnlyList<bool> cutoutMembershipBySlot = null,
            bool[] separatorOffBySlot = null,
            string rendererTypeName = null,
            bool allowDepthTestChange = false,
            IReadOnlyCollection<string> grantedShaderNames = null,
            IReadOnlyList<SlotResolutionResult> slotResults = null)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (rendererPath == null)
                throw new ArgumentNullException(nameof(rendererPath));
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));
            if (admittedLiveMaterials == null)
                throw new ArgumentNullException(nameof(admittedLiveMaterials));
            if (coveragePercentsBySlot == null)
            {
                throw new ArgumentNullException(nameof(coveragePercentsBySlot));
            }

            if (preservePercentsBySlot == null)
            {
                throw new ArgumentNullException(nameof(preservePercentsBySlot));
            }

            if (cutoutMembershipBySlot == null)
            {
                throw new ArgumentNullException(
                    nameof(cutoutMembershipBySlot));
            }

            // The preserve gate folds whole material slots whose every
            // submesh holds a strictly smaller unproven share than that
            // slot's own stored preserve value. A folded entry is an
            // ordinary wholly-opaque candidate for every later consumer
            // here, so no candidate-loop gate changes. The unproven count
            // per folded submesh feeds the forced report event of the
            // later report pass. A preserve value of 0 qualifies nothing,
            // so the original plan object flows through unchanged.
            var unprovenCountByFoldedSubmesh = new Dictionary<int, int>();
            var entriesByBindingIndex =
                new Dictionary<int, List<SubmeshSeparationPlan>>();
            foreach (var entry in plan.Submeshes)
            {
                if (!entriesByBindingIndex.TryGetValue(
                        entry.SourceMaterialBindingIndex,
                        out var slotEntries))
                {
                    slotEntries = new List<SubmeshSeparationPlan>();
                    entriesByBindingIndex.Add(
                        entry.SourceMaterialBindingIndex, slotEntries);
                }

                slotEntries.Add(entry);
            }

            var foldedEntries = new List<SubmeshSeparationPlan>();
            foreach (var slotGroup in entriesByBindingIndex)
            {
                if (separatorOffBySlot != null &&
                    slotGroup.Key < separatorOffBySlot.Length &&
                    separatorOffBySlot[slotGroup.Key])
                {
                    // The slot's arm is disabled by a separator
                    // sub-switch, so the slot never separates: the
                    // preserve fold must not fold it, and no folded
                    // entry may feed the forced report event of the
                    // later report pass.
                    continue;
                }

                if (!SlotTransformDecision.PreserveSlotQualifies(
                        slotGroup.Value,
                        preservePercentsBySlot[slotGroup.Key]))
                {
                    continue;
                }

                foreach (var entry in slotGroup.Value)
                {
                    var folded = MeshSeparationPlanner.Folded(entry);
                    unprovenCountByFoldedSubmesh.Add(
                        folded.SourceSubmeshIndex,
                        entry.TransparentTriangleOrdinals.Count);
                    foldedEntries.Add(folded);
                }
            }

            if (foldedEntries.Count > 0)
            {
                plan = MeshSeparationPlanner.WithFoldedSubmeshes(
                    plan, foldedEntries);
            }

            // An unproven slot whose own resolution samples anisotropically
            // refuses before the opaque-candidate gate: a renderer whose
            // every slot stayed unproven retains nothing, so the candidate
            // loop below never runs and the cause would go unreported. The
            // set keeps one refusal per slot, because several submeshes can
            // bind one material slot.
            var reportedAnisotropySlots = new HashSet<int>();
            var reportedSeparatorOffSlots = new HashSet<int>();
            if (slotResults != null)
            {
                foreach (var submesh in plan.Submeshes)
                {
                    if (submesh.Disposition ==
                        SubmeshSeparationDisposition.Unchanged)
                    {
                        var slotIndex = submesh.SourceMaterialBindingIndex;
                        if (slotIndex >= 0 &&
                            slotIndex < slotResults.Count &&
                            !reportedAnisotropySlots.Contains(slotIndex))
                        {
                            var slotResult = slotResults[slotIndex];
                            if (slotResult.IsResolved &&
                                slotResult.HasAnisotropicSampling &&
                                HasAnyUnknownOutcome(
                                    plan, submesh.SourceSubmeshIndex))
                            {
                                reportedAnisotropySlots.Add(slotIndex);
                                AmuseReports.RecordRefusal(
                                    state,
                                    target.Renderer,
                                    slotIndex,
                                    AlphaSeparationSlotRefusal
                                        .AnisotropyDifferences);
                            }
                        }
                    }
                }
            }

            if (!plan.HasAnyOpaqueCandidates)
            {
                return null;
            }

            var slots = RuntimeStateResolution.MaterialSlotsFor(
                evidence, rendererPath, UnityAnimationEvidenceCapture.MaterialSlotBindingParser, rendererTypeName);
            var colors = evidence.AdmittedMaterials.Any(UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord)
                ? Poiyomi100ColorEvidence.Capture(target.Renderer, admittedLiveMaterials, evidence,
                    rendererPath, rendererTypeName, slots)
                : null;
            var conversion = new ConversionContext(evidence, admittedLiveMaterials, rendererPath,
                rendererTypeName, allowDepthTestChange, colors);
            if (conversion.Refusal != AlphaSeparationSlotRefusal.None)
                return RefuseEveryCandidateSlot(target, state, plan, conversion.Refusal, separatorOffBySlot);

            var candidateSlots = new List<PreparedSlotSeparation>(
                plan.Submeshes.Count);

            foreach (var submesh in plan.Submeshes)
            {
                if (submesh.Disposition ==
                    SubmeshSeparationDisposition.Unchanged)
                {
                    // An unchanged slot holds no candidate and carries no
                    // refusal of its own. The pass above already reported
                    // the anisotropy-caused ones, and the set keeps a slot
                    // shared with a split submesh from reporting twice.
                    continue;
                }

                // A slot whose arm is disabled by a separator sub-switch
                // refuses before every later gate, so the slot keeps its
                // original material with its own policy cause instead of
                // a conversion or coverage cause. The set keeps one
                // refusal per slot, because several submeshes can bind
                // one material slot.
                var slotIndex = submesh.SourceMaterialBindingIndex;
                if (separatorOffBySlot != null &&
                    slotIndex < separatorOffBySlot.Length &&
                    separatorOffBySlot[slotIndex])
                {
                    if (reportedSeparatorOffSlots.Add(slotIndex))
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            target.Renderer,
                            slotIndex,
                            AlphaSeparationSlotRefusal
                                .SeparatorOffByPolicy);
                    }

                    continue;
                }

                if (submesh.Disposition ==
                        SubmeshSeparationDisposition.Split &&
                    SlotTransformDecision.OpaqueCoverageBelow(
                        coveragePercentsBySlot[
                            submesh.SourceMaterialBindingIndex],
                        submesh))
                {
                    var coverageSlotIndex =
                        submesh.SourceMaterialBindingIndex;
                    var anisotropicCause =
                        slotResults != null &&
                        coverageSlotIndex >= 0 &&
                        coverageSlotIndex < slotResults.Count &&
                        slotResults[coverageSlotIndex].IsResolved &&
                        slotResults[coverageSlotIndex]
                            .HasAnisotropicSampling &&
                        HasAnyUnknownOutcome(
                            plan, submesh.SourceSubmeshIndex);
                    if (anisotropicCause)
                    {
                        // The coverage shortfall follows the unproven
                        // triangles, and the unproven triangles follow the
                        // anisotropic proof sampling, so the report names
                        // the acceptance hint instead of the coverage
                        // minimum. One refusal per slot: the set folds the
                        // submeshes that bind one slot.
                        if (reportedAnisotropySlots.Add(coverageSlotIndex))
                        {
                            AmuseReports.RecordRefusal(
                                state,
                                target.Renderer,
                                coverageSlotIndex,
                                AlphaSeparationSlotRefusal
                                    .AnisotropyDifferences);
                        }
                    }
                    else
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            target.Renderer,
                            coverageSlotIndex,
                            AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum);
                    }

                    continue;
                }

                // Barrier-side marker-clip check: VirtualClip.SetObjectCurve
                // silently no-ops on a marker clip, so a special motion
                // carrying this slot's material-swap binding refuses the slot
                // before any conversion work is prepared for it. The apply
                // pass re-checks the live clip, which is the authoritative
                // one.
                var markerCarries = false;
                foreach (var clipEvidence in evidence.Clips)
                {
                    if (!clipEvidence.IsSpecialMotion)
                    {
                        continue;
                    }

                    foreach (var objectBinding in
                                 clipEvidence.ObjectBindings)
                    {
                        if (UnityAnimationEvidenceCapture
                                .TryParseMaterialSlotBindingFor(
                                    objectBinding.Path,
                                    objectBinding.TypeName,
                                    objectBinding.PropertyName,
                                    rendererPath,
                                    rendererTypeName,
                                    out var markerSlot) &&
                            markerSlot == slotIndex)
                        {
                            markerCarries = true;
                            break;
                        }
                    }

                    if (markerCarries)
                    {
                        break;
                    }
                }

                if (markerCarries)
                {
                    AmuseReports.RecordRefusal(
                        state,
                        target.Renderer,
                        slotIndex,
                        AlphaSeparationSlotRefusal
                            .MarkerClipCarriesSlotBinding);
                    continue;
                }

                var slotRefusal = conversion.MapSlot(slots[slotIndex],
                    submesh.Disposition == SubmeshSeparationDisposition.Split, out var result,
                    state, poiyomiConversion, lilToonConversion, grantedShaderNames);
                var collectedRefusals = result.Refusals;
                var slotDivergence = result.Divergence;
                var slotPremultiply = result.Premultiply;
                if (slotRefusal != AlphaSeparationSlotRefusal.None)
                {
                    var lastRefusal =
                        collectedRefusals[collectedRefusals.Count - 1];
                    AmuseReports.RecordRefusal(
                        state,
                        target.Renderer,
                        slotIndex,
                        slotRefusal,
                        offendingMaterial: lastRefusal.material,
                        detail: slotRefusal ==
                                AlphaSeparationSlotRefusal
                                    .OpaqueConversionRefused &&
                            !string.IsNullOrEmpty(lastRefusal.detail)
                            ? "OpaqueConversionRefused: " +
                              lastRefusal.detail
                            : null);
                    // The slot is dropped with nothing registered: clones
                    // created for its earlier admitted materials would be
                    // unreachable and unknown to the apply pass's sweep. They
                    // are AMUSE-owned transients created by this same call
                    // and are destroyed here.
                    foreach (var pending in result.PendingClones)
                    {
                        UnityEngine.Object.DestroyImmediate(pending);
                    }

                    continue;
                }
                // A slot that kept converting emits one entry per refused material,
                // so the console names every conversion that did not happen. The slot
                // is not refused, so this writes no census record.
                else if (collectedRefusals.Count > 0)
                {
                    foreach (var refusal in collectedRefusals)
                    {
                        AmuseReports.SlotSeparationRefusal(
                            target.Renderer, slotIndex, refusal.cause,
                            offendingMaterial: refusal.material,
                            detail: refusal.detail);
                    }
                }

                // Every admitted material of the slot mapped, so the slot is
                // prepared. Registration is avatar-wide and deduplicating;
                // doing it only after the full admitted set mapped keeps a
                // refused slot from leaving prepared state behind.
                foreach (var pair in result.Mapping)
                {
                    // A refused swap value maps to itself only in this slot.
                    // It is not an opaque artifact another slot can reuse.
                    if (collectedRefusals.Exists(item => ReferenceEquals(item.material, pair.Key))) continue;
                    RegisterPreparedOpaque(state, pair.Key, pair.Value);
                }

                candidateSlots.Add(new PreparedSlotSeparation(
                    submesh, result.Mapping, slotDivergence,
                    slotPremultiply, result.Colors));

                // One Information entry per prepared slot whose
                // conversion admitted a depth-test divergence, so the
                // build report names the change for every affected
                // slot. Unflagged slots keep their previous silence.
                if (slotDivergence)
                {
                    AmuseReports.SlotSeparationDivergence(
                        target.Renderer,
                        slotIndex,
                        target.Renderer != null
                            ? target.Renderer.gameObject.name
                            : null);
                }

                // One Information entry per folded surviving submesh, so
                // the build report names every triangle set that moved
                // onto the opaque material without an opacity proof. The
                // fold map holds one entry per folded submesh, so a
                // folded slot reports once per submesh, and a slot the
                // gate did not fold stays silent. A refused slot never
                // reaches this point, so a marker-clip refusal reports
                // alone. The membership vector names the fold cause, so
                // the disclosure names the setting that actually folded
                // the slot.
                var hasFoldedSubmesh =
                    unprovenCountByFoldedSubmesh.TryGetValue(
                        submesh.SourceSubmeshIndex,
                        out var foldedUnprovenCount);
                if (hasFoldedSubmesh)
                {
                    AmuseReports.SlotSeparationForcedOpaque(
                        target.Renderer,
                        slotIndex,
                        foldedUnprovenCount,
                        target.Renderer != null
                            ? target.Renderer.gameObject.name
                            : null,
                        causedByCutoutPreset:
                            cutoutMembershipBySlot[slotIndex]);
                }

                // One Information entry per prepared slot whose
                // conversion used the revised premultiply premise, so the
                // build report states the normalization through its own
                // sentence. A folded slot selects the folded entries,
                // which name the preserve setting instead of claiming
                // exact colors. The depth sentence stays depth-only, and
                // a slot without a premultiply conversion stays silent.
                if (slotPremultiply)
                {
                    AmuseReports.SlotSeparationPremultiplyNormalization(
                        target.Renderer,
                        slotIndex,
                        target.Renderer != null
                            ? target.Renderer.gameObject.name
                            : null,
                        hasFoldedSubmesh,
                        causedByCutoutPreset:
                            cutoutMembershipBySlot[slotIndex]);
                }
            }

            if (candidateSlots.Count == 0)
            {
                return null;
            }

            var expectedSubmeshIndexCounts = new int[target.ExpectedMesh.subMeshCount];
            for (var submesh = 0; submesh < expectedSubmeshIndexCounts.Length; submesh++)
            {
                expectedSubmeshIndexCounts[submesh] =
                    (int)target.ExpectedMesh.GetIndexCount(submesh);
            }

            var prepared = new PreparedRendererSeparation(
                target,
                rendererPath,
                plan,
                evidence,
                candidateSlots,
                EffectiveMaterialMaterialization.CaptureBlockState(target.Renderer),
                expectedSubmeshIndexCounts,
                rendererTypeName);

            // A mesh clone is created only when the plan requires a split and
            // at least one Split slot survived preparation; clones abandoned
            // by later validation failures are handled by the apply pass's
            // sweep, not by avoiding creation.
            if (plan.RequiresAnySplit &&
                candidateSlots.Any(
                    slot => slot.Plan.Disposition ==
                            SubmeshSeparationDisposition.Split))
            {
                prepared.MeshClone = UnityEngine.Object.Instantiate(
                    target.ExpectedMesh);
            }

            return prepared;
        }

        internal sealed class ConversionContext
        {
            private readonly CapturedAnimationEvidence evidence;
            private readonly IReadOnlyList<Material> admittedLiveMaterials;
            private readonly string rendererPath;
            private readonly string rendererTypeName;
            private readonly bool allowDepthTestChange;
            private readonly Poiyomi100ColorEvidence colors;
            private readonly Dictionary<MaterialEvidenceRequest,
                List<(CapturedFloatBinding Binding, AnimatedPropertyRef Reference)>> conversionBuckets = new();
            private readonly Dictionary<MaterialEvidenceRequest, HashSet<string>> conversionPropertyNamesByRequest = new();

            internal ConversionContext(CapturedAnimationEvidence evidence, IReadOnlyList<Material> materials,
                string path, string typeName, bool allowDepthTestChange, Poiyomi100ColorEvidence colors)
            {
                this.evidence = evidence;
                admittedLiveMaterials = materials;
                rendererPath = path;
                rendererTypeName = typeName;
                this.allowDepthTestChange = allowDepthTestChange;
                this.colors = colors;
                Refusal = GatherBindings();
            }

            internal AlphaSeparationSlotRefusal Refusal { get; }

            private AlphaSeparationSlotRefusal GatherBindings()
            {
                // Conversion relevance is re-resolved only for renderers that
                // produced opaque candidates AND carry a conversion-capable
                // family, and only against the union of those families' own
                // conversion requests: the alpha resolution that ran above is
                // bit-for-bit untouched, and the same captured bindings are
                // judged a second time under a different relevance. A renderer
                // with no conversion-capable family has no conversion that
                // could read animated state, so the whole relevance pass is
                // skipped rather than run against a foreign family's request.
                var requests = new List<MaterialEvidenceRequest>();
                foreach (var admitted in evidence.AdmittedMaterials)
                {
                    // A measured 10.0 Poiyomi record that no alpha review
                    // admitted never converts, so the 9.3 Poiyomi conversion
                    // request must not join the relevance through it and
                    // refuse its siblings. V100 shares the family but has a
                    // different write set, so bucket by request, not family.
                    if (UnityMaterialSemantics.IsPoiyomiOutsideNineThreeRules(
                            admitted) &&
                        !UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(
                            admitted))
                    {
                        continue;
                    }

                    var request = AlphaSeparationMaterialConverter.ConversionBindingRequestFor(admitted);
                    if (request != null && !requests.Contains(request))
                    {
                        requests.Add(request);
                    }
                }

                // Per-request buckets of the renderer-wide conversion bindings:
                // each recognized binding is re-resolved against every capable
                // family's own request, because relevance is a per-family fact
                // and the union only decides recognition and the renderer-wide
                // refusals below.
                if (requests.Count > 0)
                {
                    var unionRequest = MaterialEvidenceRequest.Combine(requests.ToArray());
                    var conversionBindings = new List<(
                        CapturedFloatBinding Binding,
                        AnimatedPropertyRef Reference)>();
                    var anyConversionBindingFromAdditiveLayer = false;
                    foreach (var clipEvidence in evidence.Clips)
                    {
                        foreach (var binding in clipEvidence.FloatBindings)
                        {
                            var resolution =
                                UnityAnimationEvidenceCapture
                                    .ResolveProofRelevant(
                                        binding,
                                        rendererPath,
                                        unionRequest,
                                        out var reference,
                                        rendererTypeName);
                            if (resolution ==
                                ProofRelevantBindingResolution
                                    .UnrecognizedMaterialBinding)
                            {
                                return AlphaSeparationSlotRefusal.ConversionBindingUnrecognized;
                            }

                            if (resolution ==
                                ProofRelevantBindingResolution.RendererWide)
                            {
                                anyConversionBindingFromAdditiveLayer |=
                                    clipEvidence.IsFromAdditiveLayer;
                                conversionBindings.Add((binding, reference));
                            }
                        }
                    }

                    // Conversion-relevant animated material state is
                    // renderer-wide by binding scope — a material.<Property>
                    // curve addresses no slot — so these two conditions
                    // invalidate every candidate slot of this renderer and
                    // nothing else: never the renderer's alpha analysis, never
                    // another renderer.
                    if (anyConversionBindingFromAdditiveLayer)
                    {
                        return AlphaSeparationSlotRefusal.ConversionStateUnderAdditiveLayer;
                    }

                    if (conversionBindings.Count > 0 &&
                        evidence.HasUnnormalizedDirectBlendTree)
                    {
                        return AlphaSeparationSlotRefusal.ConversionStateUnderUnnormalizedDirectBlendTree;
                    }

                    foreach (var request in requests)
                    {
                        var bucket = new List<(
                            CapturedFloatBinding Binding,
                            AnimatedPropertyRef Reference)>();
                        var names = new HashSet<string>();
                        foreach (var (binding, _) in conversionBindings)
                        {
                            if (UnityAnimationEvidenceCapture
                                    .ResolveProofRelevant(
                                        binding,
                                        rendererPath,
                                        request,
                                        out var familyReference,
                                        rendererTypeName) ==
                                ProofRelevantBindingResolution.RendererWide)
                            {
                                bucket.Add((binding, familyReference));
                                names.Add(familyReference.PropertyName);
                            }
                        }

                        conversionBuckets.Add(request, bucket);
                        conversionPropertyNamesByRequest.Add(request, names);
                    }
                }
                return AlphaSeparationSlotRefusal.None;
            }

            // Preview runs the same family gates and identity fallback but
            // never creates a clone or registers a mapping. A null successful
            // preview result means the family would have created a clone.
            internal AlphaSeparationSlotRefusal MapSlot(CapturedMaterialSlotEvidence slot, bool split,
                out SlotMapping result, AmusePlatformFinishState state = null,
                VerifiedPoiyomiConversion poiyomiConversion = null,
                VerifiedLilToonConversion lilToonConversion = null,
                IReadOnlyCollection<string> grantedShaderNames = null)
            {
                var preview = state == null;
                result = new SlotMapping(preview);
                if (Refusal != AlphaSeparationSlotRefusal.None) return Refusal;
                var isMultiMaterialSlot = slot.AdmittedMaterialIndices.Count > 1;
                foreach (var admittedIndex in slot.AdmittedMaterialIndices)
                {
                    var captured = evidence.AdmittedMaterials[admittedIndex];
                    var live = admittedLiveMaterials[admittedIndex];
                    if (!preview && result.Mapping.ContainsKey(live)) continue;

                    Poiyomi100ColorEvidence.Use? color = null;
                    if (UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured))
                    {
                        result.Colors = colors;
                        if (split && !colors.CanAppend(slot.SlotIndex))
                        {
                            const AlphaSeparationSlotRefusal changed = AlphaSeparationSlotRefusal.ConversionStateNotAdmitted;
                            result.Refusals.Add((changed, live, null));
                            return changed;
                        }
                        color = colors.Resolve(live, slot.SlotIndex, split);
                    }

                    // The avatar-wide map supplies only a reusable artifact,
                    // never a conversion decision: the conversion decision is
                    // per renderer/slot because conversion-relevant animation
                    // and admitted derived evidence are renderer-specific,
                    // while the generated opaque artifact is deduplicated
                    // avatar-wide by source material. Every renderer/slot
                    // therefore always performs its own family, admission,
                    // overwrite, attestation and eligibility validation; an
                    // already-prepared result is handed to the conversion
                    // boundary so no duplicate clone is created, and a
                    // refused renderer/slot never reuses the artifact.
                    Material preparedOpaque = null;
                    if (state?.Separation != null &&
                        state.Separation.TryGetOpaque(
                            live, out var registered))
                    {
                        preparedOpaque = registered;
                    }

                    // Only conversion-capable families read their bucket:
                    // the opaque lilToon arm maps to itself before
                    // admission and the unsupported arm refuses before it,
                    // so a null bucket never reaches an admission.
                    var request = AlphaSeparationMaterialConverter.ConversionBindingRequestFor(captured);
                    var familyBindings = request == null ? null : conversionBuckets[request];
                    var familyPropertyNames = request == null ? null : conversionPropertyNamesByRequest[request];
                    var conversionRefusal =
                        AlphaSeparationMaterialConverter.ConvertAdmittedMaterial(
                        captured,
                        live,
                        familyBindings,
                        familyPropertyNames,
                        preparedOpaque,
                        poiyomiConversion,
                        lilToonConversion,
                        allowDepthTestChange,
                        grantedShaderNames,
                        out var opaque,
                        out var materialDivergence,
                        out var materialPremultiply,
                        out var conversionRefusedDetail,
                        evidence, color, rendererPath, rendererTypeName, preview);
                    result.Divergence |= materialDivergence;
                    result.Premultiply |= materialPremultiply;
                    if (conversionRefusal != AlphaSeparationSlotRefusal.None)
                    {
                        result.Refusals.Add((conversionRefusal, live, conversionRefusedDetail));
                        if (!isMultiMaterialSlot) return conversionRefusal;
                        opaque = live;
                    }

                    // Identity is only a fallback if the new index would still
                    // show the source's colors, including both Two Pass draws.
                    if (ReferenceEquals(opaque, live) && color.HasValue &&
                        color.Value.Check(false, evidence, rendererPath, rendererTypeName) != AlphaSeparationSlotRefusal.None)
                    {
                        const AlphaSeparationSlotRefusal refused = AlphaSeparationSlotRefusal.ConversionStateNotAdmitted;
                        result.Refusals.Add((refused, live, null));
                        return refused;
                    }
                    result.HasConversion |= !ReferenceEquals(opaque, live);
                    if (preview) continue;
                    result.Mapping.Add(live, opaque);
                    if (!ReferenceEquals(opaque, live) && !ReferenceEquals(opaque, preparedOpaque))
                        result.PendingClones.Add(opaque);
                }
                return isMultiMaterialSlot && result.Refusals.Count == slot.AdmittedMaterialIndices.Count
                    ? result.Refusals[result.Refusals.Count - 1].cause
                    : AlphaSeparationSlotRefusal.None;
            }
        }

        internal sealed class SlotMapping
        {
            internal readonly Dictionary<Material, Material> Mapping;
            internal readonly List<Material> PendingClones;
            internal readonly List<(AlphaSeparationSlotRefusal cause, Material material, string detail)> Refusals = new();
            internal bool Divergence, Premultiply, HasConversion;
            internal Poiyomi100ColorEvidence Colors;

            internal SlotMapping(bool preview)
            {
                if (preview) return;
                Mapping = new Dictionary<Material, Material>();
                PendingClones = new List<Material>();
            }
        }

        /// <summary>
        /// Whether the source submesh behind this plan entry holds at
        /// least one triangle whose alpha outcome stayed unproven. The
        /// source input and the plan keep one entry per source submesh in
        /// the same order, so the plan's own submesh index addresses the
        /// source outcomes directly.
        /// </summary>
        private static bool HasAnyUnknownOutcome(
            MeshSeparationPlan plan,
            int submeshIndex)
        {
            if (plan.Source?.Submeshes == null ||
                submeshIndex < 0 ||
                submeshIndex >= plan.Source.Submeshes.Count)
            {
                return false;
            }

            var outcomes = plan.Source.Submeshes[submeshIndex].Outcomes;
            return outcomes?.Contains(TriangleAlphaOutcome.Unknown) == true;
        }

        /// <summary>
        /// Records one renderer-scoped refusal once per candidate slot it
        /// drops, so the buckets always count dropped slots, and retains
        /// nothing for the renderer. A candidate slot whose arm is
        /// disabled by a separator sub-switch records the slot's own
        /// policy cause instead of the renderer-wide reason. Only
        /// enabled-arm candidates receive that reason.
        /// </summary>
        private static PreparedRendererSeparation RefuseEveryCandidateSlot(
            UnityRendererMutationTarget target,
            AmusePlatformFinishState state,
            MeshSeparationPlan plan,
            AlphaSeparationSlotRefusal reason,
            bool[] separatorOffBySlot)
        {
            var reportedSeparatorOffSlots = new HashSet<int>();
            foreach (var submesh in plan.Submeshes)
            {
                if (submesh.Disposition ==
                    SubmeshSeparationDisposition.Unchanged)
                {
                    continue;
                }

                var slotIndex = submesh.SourceMaterialBindingIndex;
                if (separatorOffBySlot != null &&
                    slotIndex < separatorOffBySlot.Length &&
                    separatorOffBySlot[slotIndex])
                {
                    if (reportedSeparatorOffSlots.Add(slotIndex))
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            target.Renderer,
                            slotIndex,
                            AlphaSeparationSlotRefusal
                                .SeparatorOffByPolicy);
                    }

                    continue;
                }

                AmuseReports.RecordRefusal(
                    state,
                    target.Renderer,
                    slotIndex,
                    reason);
            }

            return null;
        }

        /// <summary>
        /// Registers one prepared opaque result in the avatar-wide
        /// deduplicating map, creating the retained record on first use.
        /// AlreadyOpaque identities are recorded in the mapping but never
        /// enter <see cref="PreparedAlphaSeparation.CreatedClones"/>, and a
        /// source that is already registered — shared across slots or
        /// renderers — returns its existing result, so two renderers
        /// referencing the same source material share one clone.
        /// </summary>
        private static Material RegisterPreparedOpaque(
            AmusePlatformFinishState state,
            Material source,
            Material opaque)
        {
            state.Separation ??= new PreparedAlphaSeparation();
            if (state.Separation.TryGetOpaque(source, out var existing))
            {
                return existing;
            }

            state.Separation.RegisterOpaque(source, opaque);
            return opaque;
        }
    }
}
