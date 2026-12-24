using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The fourth PlatformFinish pass: validates every prepared candidate slot
    /// against live build state, finalizes against the surviving set, sweeps
    /// every transient no surviving slot references, and performs the single
    /// build-avatar mutation: the lifecycle gate, the preparation, and the
    /// apply run as one direct sequence inside <see cref="Execute"/>.
    /// <para>
    /// It requires an active <see cref="AnimatorServicesContext"/> so it can
    /// reach the reactivated <c>AnimationIndex</c>: validation reads live
    /// binding identity, real binding type and parsed slot, which only a
    /// reactivated extension observes. Correctness never depends on pass
    /// adjacency — every live fact is revalidated here and the material
    /// arrays are built from a fresh live snapshot, never from barrier-time
    /// state.
    /// </para>
    /// </summary>
    internal static class AlphaSeparationApply
    {
        internal const string PassName = "AMUSE alpha separation apply";

        internal static void Execute(BuildContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));

            var state = context.GetState<AmusePlatformFinishState>();
            var lifecycle = state.Lifecycle;
            if (lifecycle == null)
            {
                throw new ArgumentNullException(
                    nameof(state) + "." + nameof(lifecycle));
            }

            if (lifecycle.MayUsePositiveMutation)
            {
                // An unexpected preparation defect is not caught: it propagates
                // so NDMF records a build-blocking InternalError before
                // anything is mutated.
                var decision = PrepareSurvivingSet(
                    context, state, out var finalization);

                if (!decision.IsPrepared)
                {
                    // Only Refused(reason) may reach this branch. A defaulted
                    // struct would otherwise preserve the input while
                    // explaining nothing, so it is reported as the preparation
                    // defect it is.
                    if (decision.Refusal == PreparationRefusal.None)
                    {
                        throw new InvalidOperationException(
                            "A preparation refusal must be created through " +
                            "AmusePreparationDecision.Refused(reason).");
                    }
                }
                else if (decision.HasMutation)
                {
                    // First mutation boundary. An apply defect is not caught
                    // either, and nothing is rolled back. The finalization is
                    // recorded on the build state: the window close re-asserts
                    // these recorded slot writes after the animator rebind,
                    // whose stale t=0 application would otherwise win.
                    try
                    {
                        ApplyFinalization(finalization, state);
                    }
                    catch
                    {
                        // The sweep is best effort. A failure inside the
                        // sweep is logged and swallowed, so it never
                        // masks the apply defect that triggered it.
                        TransientUnlockWindowClose.RunAbortSweep(context);
                        throw;
                    }

                    state.AppliedFinalization = finalization;
                }
            }

            // The summary describes one analyzed run with the counts the
            // applied writes produced, so it is reported here - after the
            // mutation - and only when the barrier reached analysis. Builds
            // the barrier refused or silent-no-op'd keep their own reporting
            // and never gain a summary line.
            if (state.ReachedRendererAnalysis)
            {
                // The summary discloses the target and the policy the
                // barrier captured before analysis, so the report names
                // the proof scope this run actually used, even when the
                // run moved zero triangles.
                AmuseReports.AvatarSummary(
                    context.AvatarRootObject,
                    state.AnalyzedRendererCount,
                    state.AppliedOpaqueTriangleCount,
                    state.UntouchedRendererCount,
                    lifecycle.BuildPath,
                    state.AlphaPolicyActive,
                    state.CutoutSeparatorOff ||
                        state.TransparentSeparatorOff,
                    state.SamplingTarget,
                    state.SamplingPolicy);
            }

            if (lifecycle.BuildPath == AmuseBuildPath.ApplyOnPlay)
            {
                CaptureAndSavePlayModeBuildRecord(context, state);
            }
        }

        /// <summary>
        /// Validates every candidate slot, finalizes against the surviving
        /// set, and sweeps every transient no surviving slot references.
        /// Before any validation, the live build target and acceptance
        /// settings must re-select the policy the barrier captured; a
        /// stale target or acceptance refuses every prepared candidate,
        /// sweeps with empty survivor lists, and returns a refused
        /// decision. Reads and AMUSE-owned transient objects only: no
        /// renderer, no clip
        /// and no source asset is written. <see cref="Execute"/> calls it
        /// directly under the lifecycle gate.
        /// </summary>
        internal static AmusePreparationDecision PrepareSurvivingSet(
            BuildContext context,
            AmusePlatformFinishState state,
            out AlphaSeparationFinalization finalization)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (state == null) throw new ArgumentNullException(nameof(state));

            finalization = new AlphaSeparationFinalization(
                Array.Empty<AlphaSeparationRendererWrite>());

            var separation = state.Separation;
            if (separation == null || separation.Renderers.Count == 0)
            {
                return AmusePreparationDecision.NoMutation();
            }

            // --- Stale build-policy guard, before any survivor
            // validation. The prepared proof rests on the build target
            // and the acceptance settings the barrier captured once,
            // before per-renderer analysis. Between that capture and
            // this pass, the user or a foreign pass can change either,
            // so the live values must re-select the captured state
            // exactly. A live target with no proof policy refuses too:
            // no policy means no proof, so nothing prepared under the
            // captured policy may be applied. This is an ordinary
            // refusal, not a defect — like the renderer-scope checks
            // below it reads only live facts, writes nothing, and drops
            // every prepared candidate of the whole avatar.
            var optimizer = context.AvatarRootObject
                .GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var liveTarget = AmusePlatformFinishPlugin.ActiveBuildTarget();
            var livePolicyAdmitted = PlatformAlphaSamplingPolicy.TrySelect(
                liveTarget,
                optimizer != null &&
                    optimizer.AcceptDesktopAnisotropyDifferences,
                optimizer != null &&
                    optimizer.AcceptMobileAnisotropyDifferences,
                out var livePolicy);
            if (!state.HasSamplingPolicy ||
                !livePolicyAdmitted ||
                liveTarget != state.SamplingTarget ||
                livePolicy != state.SamplingPolicy)
            {
                // Every prepared candidate slot is stale, so every one
                // is recorded and reported, exactly as the renderer-
                // scoped refusals report one entry per dropped slot.
                foreach (var prepared in separation.Renderers)
                {
                    foreach (var candidate in prepared.CandidateSlots)
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            prepared.Target.Renderer,
                            candidate.Plan.SourceMaterialBindingIndex,
                            AlphaSeparationSlotRefusal
                                .SamplingPolicyChanged);
                    }
                }

                // Empty survivor lists sweep every transient: no
                // candidate survives, so the existing sweep destroys
                // every created material clone and every mesh clone,
                // and clears the generated-evidence caches exactly as
                // the surviving-set sweep does.
                SweepUnreferencedClones(
                    separation,
                    separation.Renderers
                        .Select(_ => new List<PreparedSlotSeparation>())
                        .ToList());

                return AmusePreparationDecision.Refused(
                    PreparationRefusal.StaleSamplingPolicy);
            }

            // The reactivated extension owns the only live view of the
            // committed animator graph. Validation reads binding identity,
            // real binding type and parsed slot through it, never clip names.
            var animationIndex = context.Extension<AnimatorServicesContext>()
                .AnimationIndex;

            // --- Validation. Every renderer and every candidate slot is
            // validated; no result short-circuits a sibling, and every
            // applicable refusal is recorded before anything is finalized.
            // Reads only: no renderer, no clip and no source asset is
            // written anywhere in this pass until apply.
            var rendererSurvivors =
                new List<List<PreparedSlotSeparation>>(separation.Renderers.Count);
            var rendererLive = new List<Material[]>(separation.Renderers.Count);
            var rendererTargetBindings = new List<
                List<(VirtualClip Clip,
                      EditorCurveBinding Binding,
                      ObjectReferenceKeyframe[] Curve,
                      int SlotIndex)>>(separation.Renderers.Count);

            // The open window's unlocked clones (A9). A candidate slot
            // whose live material is one of them re-runs the swap-in
            // property-block check at apply, because a later pass can
            // add a block after the swap-in gate saw none.
            var windowClones = new HashSet<Material>();
            foreach (var pair in context
                         .GetState<TransientUnlockWindowState>()
                         .OpenPairs)
            {
                if (pair.UnlockedClone != null)
                {
                    windowClones.Add(pair.UnlockedClone);
                }
            }

            foreach (var prepared in separation.Renderers)
            {
                var survivors = new List<PreparedSlotSeparation>();
                var targetBindings =
                    new List<(VirtualClip, EditorCurveBinding,
                              ObjectReferenceKeyframe[], int)>();
                var renderer = prepared.Target.Renderer;
                var currentMesh = UnityRendererGeometryExtractor.SharedMeshOf(renderer);
                // The prepared record carries the transform path from the
                // avatar root captured at preparation. The empty string is
                // the valid path of a renderer on the avatar root, so the
                // comparison is ordinal with no null-coalescing. A renderer
                // moved outside the root has no path from the root and
                // refuses. This refusal closes both named cases of the
                // investigation: the dead path left behind by a reparent,
                // and a foreign renderer that now owns the old path. The
                // enumeration below still reads the prepared path, so a
                // changed path refuses before any clip enumeration feeds
                // validation or the appended write.
                var liveRendererPath = renderer == null
                    ? null
                    : AnimationUtility.CalculateTransformPath(
                        renderer.transform, context.AvatarRootObject.transform);
                // Reference identity cannot see an in-place rewrite of the
                // shared mesh by a same-phase pass. The per-submesh index
                // counts captured at preparation detect any edit that changes
                // a submesh's index length. An edit that preserves every
                // count still passes, so the fingerprint narrows the window
                // to count-preserving edits. It does not close it.
                if (renderer == null ||
                    !ReferenceEquals(currentMesh, prepared.Target.ExpectedMesh) ||
                    renderer.sharedMaterials.Length !=
                        prepared.Target.ExpectedMaterialSlotCount ||
                    currentMesh == null ||
                    !SubmeshIndexCountsMatch(
                        currentMesh,
                        prepared.ExpectedSubmeshIndexCounts) ||
                    currentMesh.subMeshCount !=
                        prepared.Target.ExpectedMaterialSlotCount ||
                    !string.Equals(
                        liveRendererPath,
                        prepared.RendererPath,
                        StringComparison.Ordinal))
                {
                    // An ordinary refusal, not a defect: another pass in this
                    // phase may legitimately have replaced the mesh or the
                    // slot array. Every candidate slot of this renderer is
                    // dropped and nothing else is affected.
                    foreach (var candidate in prepared.CandidateSlots)
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            renderer,
                            candidate.Plan.SourceMaterialBindingIndex,
                            AlphaSeparationSlotRefusal
                                .RendererChangedSincePreparation);
                    }

                    rendererSurvivors.Add(survivors);
                    rendererLive.Add(null);
                    rendererTargetBindings.Add(targetBindings);
                    continue;
                }

                // The authoritative live statement of what the renderer
                // currently holds. Read exactly once; validation,
                // finalization and apply all work from this snapshot, and
                // unrelated same-length assignments by foreign passes are
                // carried through untouched.
                var live = renderer.sharedMaterials;

                // A proof survives revalidation only if the renderer still
                // shows the effective state it was proven under: the block
                // state at preparation. A changed block means every value
                // the renderer now shows is one the candidate was never
                // proven against, whatever the serialized materials say.
                // The write path below still works from the original live
                // references.
                if (!EffectiveMaterialMaterialization.BlockStateEquals(
                        prepared.BlockStateAtPreparation,
                        EffectiveMaterialMaterialization.CaptureBlockState(
                            renderer)))
                {
                    foreach (var candidate in prepared.CandidateSlots)
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            renderer,
                            candidate.Plan.SourceMaterialBindingIndex,
                            AlphaSeparationSlotRefusal
                                .RuntimeMaterialValueNotMapped,
                            provenMapping: candidate.OpaqueOfAdmitted);
                    }

                    rendererSurvivors.Add(
                        new List<PreparedSlotSeparation>());
                    rendererLive.Add(live);
                    rendererTargetBindings.Add(targetBindings);
                    continue;
                }

                // The captured object bindings of this renderer, keyed by the
                // exact triple a live binding is compared against. A target
                // binding whose triple is absent was not recorded by the
                // evidence, so the slot's runtime material behavior is not
                // fully described by what was proven.
                var capturedBindings = new HashSet<(string, string, string)>();
                foreach (var clipEvidence in prepared.Evidence.Clips)
                {
                    foreach (var objectBinding in clipEvidence.ObjectBindings)
                    {
                        capturedBindings.Add((objectBinding.Path,
                            objectBinding.TypeName,
                            objectBinding.PropertyName));
                    }
                }

                // Live target bindings, discovered by binding identity and
                // parsed slot. GetClipsForObjectPath returns the index's own
                // live set, so it is materialized before anything else reads
                // it; clips sharing a display name remain distinct objects
                // because the name participates in no lookup.
                var targetClips = animationIndex
                    .GetClipsForObjectPath(prepared.RendererPath)
                    .ToList();
                foreach (var clip in targetClips)
                {
                    foreach (var binding in clip.GetObjectCurveBindings())
                    {
                        if (!UnityAnimationEvidenceCapture
                                .TryParseMaterialSlotBindingFor(
                                    binding.path,
                                    binding.type.FullName,
                                    binding.propertyName,
                                    prepared.RendererPath,
                                    prepared.RendererTypeName,
                                    out var slotIndex))
                        {
                            continue;
                        }

                        targetBindings.Add((clip, binding,
                            clip.GetObjectCurve(binding), slotIndex));
                    }
                }

                var staleColorCurve = prepared.CandidateSlots.Any(slot => slot.ColorEvidence != null) &&
                    !Poiyomi100ColorEvidence.CurvesStillCovered(prepared, targetClips);
                var staleMaskedCurve = prepared.CandidateSlots.Any(slot =>
                    slot.ColorEvidence?.MasksRendererCurves(slot) == true) &&
                    !Poiyomi100ColorEvidence.CurvesStillCovered(prepared, targetClips, allMaterialCurves: true);
                var splitCount = 0;
                foreach (var candidate in prepared.CandidateSlots)
                {
                    var refusal = ValidateCandidateSlot(
                        prepared, candidate, live, capturedBindings,
                        targetBindings, splitCount, windowClones,
                        staleColorCurve || (staleMaskedCurve && candidate.ColorEvidence?.MasksRendererCurves(candidate) == true),
                        out var unmapped);
                    if (refusal != AlphaSeparationSlotRefusal.None)
                    {
                        AmuseReports.RecordRefusal(
                            state,
                            renderer,
                            candidate.Plan.SourceMaterialBindingIndex,
                            refusal,
                            offendingMaterial: unmapped,
                            provenMapping: candidate.OpaqueOfAdmitted);
                        continue;
                    }

                    if (candidate.Plan.Disposition ==
                        SubmeshSeparationDisposition.Split)
                    {
                        splitCount++;
                    }

                    survivors.Add(candidate);
                }

                rendererSurvivors.Add(survivors);
                rendererLive.Add(live);
                rendererTargetBindings.Add(targetBindings);
            }

            // --- Finalization against the complete surviving set. Appended
            // indexing, the generated mesh layout, the material arrays and
            // the curve-edit set are all products of this step, computed from
            // the validated live snapshots.
            var writes = new List<AlphaSeparationRendererWrite>();
            for (var rendererIndex = 0;
                 rendererIndex < separation.Renderers.Count;
                 rendererIndex++)
            {
                var prepared = separation.Renderers[rendererIndex];
                var survivors = rendererSurvivors[rendererIndex];
                if (survivors.Count == 0)
                {
                    continue;
                }

                var live = rendererLive[rendererIndex];
                var targetBindings = rendererTargetBindings[rendererIndex];
                var splitSurvivors = survivors
                    .Where(slot => slot.Plan.Disposition ==
                                   SubmeshSeparationDisposition.Split)
                    .ToList();
                var originalCount = live.Length;

                // The complete new sharedMaterials array. Surviving Split
                // slots, unexamined slots and foreign assignments keep their
                // validated live entry; surviving WhollyOpaqueCandidate slots
                // and one appended slot per surviving Split slot carry the
                // mapped opaque results. Every lookup here was validated
                // above, so none can fail.
                var materials = new Material[originalCount + splitSurvivors.Count];
                Array.Copy(live, materials, originalCount);
                foreach (var slot in survivors)
                {
                    if (slot.Plan.Disposition !=
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate)
                    {
                        continue;
                    }

                    var slotIndex = slot.Plan.SourceMaterialBindingIndex;
                    var opaque = slot.OpaqueOfAdmitted[live[slotIndex]];
                    materials[slotIndex] = opaque;
                }

                for (var appended = 0;
                     appended < splitSurvivors.Count;
                     appended++)
                {
                    var slot = splitSurvivors[appended];
                    materials[originalCount + appended] =
                        slot.OpaqueOfAdmitted[
                            live[slot.Plan.SourceMaterialBindingIndex]];
                }

                // Curve edits, in deterministic slot-then-binding order. A
                // surviving Split slot keeps its own curve and gains one new
                // binding per observed binding, each carrying identical times
                // and mapped values; a surviving WhollyOpaqueCandidate slot
                // has its own curves rewritten, and an edit whose every value
                // already maps to itself is skipped rather than written.
                var curveEdits = new List<AlphaSeparationCurveEdit>();
                foreach (var slot in survivors)
                {
                    var slotIndex = slot.Plan.SourceMaterialBindingIndex;
                    var split = slot.Plan.Disposition ==
                                SubmeshSeparationDisposition.Split;
                    foreach (var target in targetBindings)
                    {
                        if (target.SlotIndex != slotIndex ||
                            target.Curve == null ||
                            target.Curve.Length == 0)
                        {
                            continue;
                        }

                        var mappedCurve = MapCurve(
                            target.Curve,
                            slot.OpaqueOfAdmitted,
                            out var mappingChanged);
                        if (split)
                        {
                            // A Split slot's appended binding is new, so its
                            // curve is written even when every mapped value
                            // is the identity: "no value changes" never
                            // applies to a curve that does not exist yet.
                            curveEdits.Add(new AlphaSeparationCurveEdit(
                                target.Clip,
                                EditorCurveBinding.PPtrCurve(
                                    target.Binding.path,
                                    target.Binding.type,
                                    "m_Materials.Array.data[" +
                                    (originalCount +
                                     splitSurvivors.IndexOf(slot)) +
                                    "]"),
                                mappedCurve));
                        }
                        else if (mappingChanged)
                        {
                            curveEdits.Add(new AlphaSeparationCurveEdit(
                                target.Clip, target.Binding, mappedCurve));
                        }
                    }
                }

                // The finalized mesh layout, on the clone only, exactly per
                // the characterized recipe.
                Mesh mesh = null;
                if (splitSurvivors.Count > 0)
                {
                    if (prepared.MeshClone == null)
                    {
                        throw new InvalidOperationException(
                            "A surviving Split slot has no prepared mesh " +
                            "clone.");
                    }

                    mesh = FinalizeClone(
                        prepared,
                        splitSurvivors,
                        originalCount,
                        rendererIndex);
                }

                // A write exists only when at least one observable fact
                // changes; an all-AlreadyOpaque surviving set produces none.
                // The change test reads the finished array against the live
                // snapshot, so an identity-mapped whole slot can never pass
                // the rule by assigning the live material back to itself.
                // Appended split slots extend the array past the live
                // snapshot, and any appended slot is itself a change. An
                // assignment whose new value is one of the open window's
                // unlocked clones is transient: the window close reverts it
                // back to the locked original, so counting it as moved
                // claims a change the shipped avatar does not carry. That
                // is the session flip the 2026-11-03 bimodality closure
                // measured: the first build of a session assigns the clone
                // over the locked original and the later builds assign
                // nothing.
                var materialsDiffer = materials.Length != live.Length;
                for (var index = 0;
                    !materialsDiffer && index < live.Length;
                    index++)
                {
                    if (!ReferenceEquals(materials[index], live[index])
                        && !windowClones.Contains(materials[index]))
                    {
                        materialsDiffer = true;
                    }
                }

                if (mesh != null || materialsDiffer || curveEdits.Count > 0)
                {
                    writes.Add(new AlphaSeparationRendererWrite(
                        prepared.Target.Renderer,
                        mesh,
                        materials,
                        curveEdits));
                }
            }

            // --- Sweep. One pass, after the surviving set is fixed: every
            // AMUSE-created transient no surviving slot references is
            // destroyed, and nothing else ever is. No reference counting.
            SweepUnreferencedClones(separation, rendererSurvivors);

            // E2: every survivor the sweep kept is AMUSE owned. The
            // atlas pass reads this set, so its cleanup can destroy a
            // replaced clone later. The mesh clones and the canonical
            // materials are created before this pass runs, so the
            // survivors of the sweep are exactly the live owned
            // objects. An identity mapping names the user material
            // and never enters the set.
            foreach (var survivors in rendererSurvivors)
            {
                foreach (var slot in survivors)
                {
                    foreach (var pair in slot.OpaqueOfAdmitted)
                    {
                        if (!ReferenceEquals(pair.Key, pair.Value))
                        {
                            state.AmuseOwnedObjects.Add(pair.Value);
                        }
                    }
                }
            }

            for (var index = 0;
                index < separation.Renderers.Count;
                index++)
            {
                if (rendererSurvivors[index].Any(slot =>
                        slot.Plan.Disposition ==
                        SubmeshSeparationDisposition.Split))
                {
                    state.AmuseOwnedObjects.Add(
                        separation.Renderers[index].MeshClone);
                }
            }

            // --- Registration (B5, decision V9). Every material mapping
            // and mesh clone that survives the sweep is registered with
            // NDMF's object registry, so later passes and error reports
            // resolve AMUSE outputs back to their sources. The mapping
            // source of truth is the surviving slots' admitted-material
            // maps, the same iteration that built the sweep's survivor
            // set: a swept transient is destroyed, and NDMF's registry
            // throws on a destroyed object, so a candidate slot that was
            // refused or invalidated late contributes nothing here. No
            // generated asset is saved through the build's asset saver:
            // NDMF persists every referenced temporary at the end of the
            // build, which the persistence suite proves, and an eager save
            // during prepare would re-import the very objects the
            // finalization is about to assign.
            var expectedMeshByRenderer = new Dictionary<Renderer, Mesh>();
            foreach (var prepared in separation.Renderers)
            {
                expectedMeshByRenderer[prepared.Target.Renderer] =
                    prepared.Target.ExpectedMesh;
            }

            var registeredReplacements = new HashSet<UnityEngine.Object>();
            foreach (var survivors in rendererSurvivors)
            {
                foreach (var slot in survivors)
                {
                    foreach (var pair in slot.OpaqueOfAdmitted)
                    {
                        if (ReferenceEquals(pair.Key, pair.Value) ||
                            !registeredReplacements.Add(pair.Value))
                        {
                            continue;
                        }

                        ObjectRegistry.RegisterReplacedObject(
                            pair.Key, pair.Value);
                    }
                }
            }

            foreach (var write in writes)
            {
                if (write.Mesh == null ||
                    !registeredReplacements.Add(write.Mesh))
                {
                    continue;
                }

                ObjectRegistry.RegisterReplacedObject(
                    expectedMeshByRenderer[write.Renderer], write.Mesh);
            }
            state.SeparationSurvivingCandidates = rendererSurvivors;
            finalization = new AlphaSeparationFinalization(writes);
            return writes.Count > 0
                ? AmusePreparationDecision.Ready()
                : AmusePreparationDecision.NoMutation();
        }

        /// <summary>
        /// The single build-avatar mutation boundary: curve edits, then
        /// <c>sharedMesh</c>, then <c>sharedMaterials</c>, per renderer in
        /// deterministic order. An unexpected exception here is not caught
        /// and is build-fatal: the avatar may be half-mutated, which is
        /// precisely why it must not continue.
        /// </summary>
        internal static void ApplyFinalization(
            AlphaSeparationFinalization finalization,
            AmusePlatformFinishState state)
        {
            if (finalization == null)
                throw new ArgumentNullException(nameof(finalization));
            if (state == null) throw new ArgumentNullException(nameof(state));

            foreach (var write in finalization.Writes)
            {
                // A write whose every observable fact equals the live state
                // moves nothing: assigning it back would mark proven
                // triangles as moved without changing anything, which is
                // the report defect the 2026-11-03 bimodality closure
                // identified in the scratch repro. The apply skips such a
                // write entirely, so the row reads kept in every session.
                if (IsNoOpWrite(write))
                {
                    continue;
                }

                foreach (var edit in write.CurveEdits)
                {
                    edit.Clip.SetObjectCurve(edit.Binding, edit.Curve);
                }

                if (write.Mesh != null)
                {
                    if (write.Renderer is SkinnedMeshRenderer skinned)
                    {
                        skinned.sharedMesh = write.Mesh;
                    }
                    else
                    {
                        write.Renderer.GetComponent<MeshFilter>()
                            .sharedMesh = write.Mesh;
                    }
                }

                write.Renderer.sharedMaterials = write.Materials;

                state.AppliedRendererCount++;
                var rendererIndex = FindPreparedRendererIndex(
                    state, write.Renderer);
                state.AppliedOpaqueTriangleCount +=
                    CountOpaqueTriangles(state, rendererIndex);
                MarkAppliedChangedSlots(state, rendererIndex);
            }
        }

        /// <summary>
        /// Whether a write changes nothing observable: the mesh is null, no
        /// curve edit exists, and every material array entry is the same
        /// instance the renderer already holds. Such a write assigns the
        /// live state back to itself, so the apply skips it instead of
        /// counting its proven triangles as moved.
        /// </summary>
        private static bool IsNoOpWrite(AlphaSeparationRendererWrite write)
        {
            if (write.Mesh != null || write.CurveEdits.Count > 0)
            {
                return false;
            }

            var live = write.Renderer != null
                ? write.Renderer.sharedMaterials
                : null;
            if (live == null || live.Length != write.Materials.Length)
            {
                return false;
            }

            for (var index = 0; index < live.Length; index++)
            {
                if (!ReferenceEquals(live[index], write.Materials[index]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Locates the prepared renderer record for an applied write by
        /// reference identity of its target renderer.
        /// </summary>
        private static int FindPreparedRendererIndex(
            AmusePlatformFinishState state, Renderer renderer)
        {
            for (var index = 0; index < state.Separation.Renderers.Count;
                index++)
            {
                if (ReferenceEquals(
                    state.Separation.Renderers[index].Target.Renderer,
                    renderer))
                {
                    return index;
                }
            }

            throw new InvalidOperationException(
                "An applied alpha-separation write has no prepared " +
                "renderer record.");
        }

        /// <summary>
        /// The applied opaque triangle count for one prepared renderer:
        /// every surviving candidate's proven opaque ordinals, taken from
        /// the plan facts. Design decision of the 2026-11-01 bimodality
        /// investigation: material instance inequality undercounted
        /// window clone slots and overcounted refused slots, so the
        /// count follows the surviving plan instead.
        /// </summary>
        private static int CountOpaqueTriangles(
            AmusePlatformFinishState state,
            int rendererIndex)
        {
            var total = 0;
            var survivors = state.SeparationSurvivingCandidates[
                rendererIndex];
            foreach (var candidate in survivors)
            {
                total += candidate.Plan.OpaqueTriangleOrdinals.Count;
            }

            return total;
        }

        /// <summary>
        /// Marks every surviving candidate slot of one renderer as
        /// applied, so the play record reports the proven triangles as
        /// moved and the census entry reflects the plan facts.
        /// </summary>
        private static void MarkAppliedChangedSlots(
            AmusePlatformFinishState state, int rendererIndex)
        {
            var rows = state.SeparationSurvivingCandidates[rendererIndex];
            foreach (var candidate in rows)
            {
                var slot = candidate.Plan.SourceMaterialBindingIndex;
                state.AppliedChangedMaterialSlots.Add(
                    (state.Separation.Renderers[rendererIndex].Target
                        .Renderer, slot));
            }
        }

        /// <summary>
        /// Maps every keyframe value through the slot's prepared mapping with
        /// every time preserved exactly, reporting whether any value changed
        /// so an all-identity mapping can skip rewriting an existing curve —
        /// but never a Split slot's new appended binding, which must be
        /// written regardless.
        /// </summary>
        private static ObjectReferenceKeyframe[] MapCurve(
            ObjectReferenceKeyframe[] curve,
            IReadOnlyDictionary<Material, Material> mapping,
            out bool changed)
        {
            changed = false;
            foreach (var keyframe in curve)
            {
                var source = (Material)keyframe.value;
                if (!ReferenceEquals(mapping[source], source))
                {
                    changed = true;
                    break;
                }
            }

            var mapped = new ObjectReferenceKeyframe[curve.Length];
            for (var index = 0; index < curve.Length; index++)
            {
                mapped[index] = new ObjectReferenceKeyframe
                {
                    time = curve[index].time,
                    value = mapping[(Material)curve[index].value],
                };
            }

            return mapped;
        }

        /// <summary>
        /// Validates one candidate slot against live build state and returns
        /// the first applicable refusal, or <see
        /// cref="AlphaSeparationSlotRefusal.None"/> when the slot survives.
        /// </summary>
        private static AlphaSeparationSlotRefusal ValidateCandidateSlot(
            PreparedRendererSeparation prepared,
            PreparedSlotSeparation candidate,
            Material[] live,
            HashSet<(string, string, string)> capturedBindings,
            List<(VirtualClip Clip,
                  EditorCurveBinding Binding,
                  ObjectReferenceKeyframe[] Curve,
                  int SlotIndex)> targetBindings,
            int currentSplitCount,
            HashSet<Material> windowClones,
            bool staleColorCurve,
            out Material unmapped)
        {
            unmapped = null;
            if (candidate.Plan.Disposition ==
                SubmeshSeparationDisposition.Split)
            {
                var appendedIndex = live.Length + currentSplitCount;
                // An appended slot lands on a fresh index. Any binding that
                // points at that index but is absent from the evidence — a
                // tolerance-ignored out-of-range slot, a slot-scoped closure
                // failure, or a live target binding the capture did not
                // record — could write the appended slot at runtime after
                // the plan treated it as opaque, so the appended candidate
                // refuses.
                if (prepared.Evidence.IgnoredOutOfRangeSlots.Contains(appendedIndex) ||
                    prepared.Evidence.SlotClosureFailures.Any(
                        record => record.SlotIndex == appendedIndex) ||
                    targetBindings.Any(target => target.SlotIndex == appendedIndex))
                {
                    return AlphaSeparationSlotRefusal
                        .SlotBindingAbsentFromEvidence;
                }
            }

            var slotIndex = candidate.Plan.SourceMaterialBindingIndex;

            // A9 at apply. The live material is an unlocked clone of the
            // window, so the renderer must still carry no property block.
            // A later pass can add one after the swap-in gate saw none.
            if (windowClones.Contains(live[slotIndex]) &&
                prepared.Target.Renderer != null &&
                prepared.Target.Renderer.HasPropertyBlock())
            {
                return AlphaSeparationSlotRefusal
                    .LockedMaterialPropertyBlock;
            }

            if (candidate.ColorEvidence != null && (staleColorCurve ||
                !candidate.ColorEvidence.Matches(prepared, candidate)))
            {
                return AlphaSeparationSlotRefusal.RuntimeMaterialValueNotMapped;
            }

            foreach (var target in targetBindings)
            {
                if (target.SlotIndex != slotIndex)
                {
                    continue;
                }

                if (target.Curve == null || target.Curve.Length == 0)
                {
                    continue;
                }

                // The live clip is the authoritative marker check: editing
                // one would silently no-op, so the slot must be refused.
                if (target.Clip.IsMarkerClip)
                {
                    return AlphaSeparationSlotRefusal
                        .MarkerClipCarriesSlotBinding;
                }

                var triple = (target.Binding.path,
                    target.Binding.type.FullName,
                    target.Binding.propertyName);
                if (!capturedBindings.Contains(triple))
                {
                    return AlphaSeparationSlotRefusal
                        .SlotBindingAbsentFromEvidence;
                }

                // Every keyframe value must be a key in the slot's mapping.
                // A null or non-Material value cannot occur for a closed
                // renderer. NDMF declares GetObjectCurve nullable, the
                // discovery loop stores it unguarded, and both consumers
                // skip a null or empty curve. A value this slot did not
                // prove cannot be mapped.
                foreach (var keyframe in target.Curve)
                {
                    if (!(keyframe.value is Material source) ||
                        !candidate.OpaqueOfAdmitted.ContainsKey(source))
                    {
                        unmapped = keyframe.value as Material;
                        return AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped;
                    }
                }
            }

            // The live current material must also map, whether it arrives
            // from the current assignment or a curve keyframe: the condition
            // is identical and the arrival route carries no information. Fewer
            // live values than the captured admitted set is not a refusal.
            if (!(live[slotIndex] is Material current) ||
                !candidate.OpaqueOfAdmitted.ContainsKey(current))
            {
                unmapped = live[slotIndex];
                return AlphaSeparationSlotRefusal.RuntimeMaterialValueNotMapped;
            }

            return AlphaSeparationSlotRefusal.None;
        }

        /// <summary>
        /// Finalizes the clone's layout exactly per the characterized recipe:
        /// both bounds levels are captured first, the submesh count is raised
        /// (which recalculates both), the surviving split slots' transparent
        /// triples stay on their submesh while their opaque triples move to
        /// one appended submesh each, then every submesh — untouched, split
        /// and appended alike — is restored to its source submesh's bounds,
        /// and the mesh bounds are restored last. Base-vertex normalization
        /// on the rewritten submeshes is the characterized representation
        /// change.
        /// </summary>
        private static Mesh FinalizeClone(
            PreparedRendererSeparation prepared,
            List<PreparedSlotSeparation> splitSurvivors,
            int appendedStart,
            int rendererOrdinal)
        {
            var clone = prepared.MeshClone;
            var meshBounds = clone.bounds;
            var sourceSubmeshBounds = new Bounds[clone.subMeshCount];
            for (var submesh = 0; submesh < clone.subMeshCount; submesh++)
            {
                sourceSubmeshBounds[submesh] = clone.GetSubMesh(submesh).bounds;
            }

            // The source index arrays are read before any write: nothing
            // rewrote them — a replaced mesh was already refused — and the
            // sharedMesh identity check proved the clone still mirrors the
            // mesh the barrier analyzed.
            var sourceIndices = new int[splitSurvivors.Count][];
            for (var appended = 0; appended < splitSurvivors.Count; appended++)
            {
                sourceIndices[appended] = clone.GetIndices(
                    splitSurvivors[appended].Plan.SourceSubmeshIndex);
            }

            clone.subMeshCount = appendedStart + splitSurvivors.Count;
            for (var appended = 0; appended < splitSurvivors.Count; appended++)
            {
                var slot = splitSurvivors[appended];
                var indices = sourceIndices[appended];
                clone.SetIndices(
                    OrdinalIndices(
                        indices, slot.Plan.TransparentTriangleOrdinals),
                    MeshTopology.Triangles,
                    slot.Plan.SourceSubmeshIndex,
                    calculateBounds: false);
                clone.SetIndices(
                    OrdinalIndices(
                        indices, slot.Plan.OpaqueTriangleOrdinals),
                    MeshTopology.Triangles,
                    appendedStart + appended,
                    calculateBounds: false);
            }

            // Output submesh -> the source submesh whose bounds it inherits:
            // the rewritten split submesh and its appended sibling inherit
            // their source submesh's bounds, and every untouched submesh is
            // restored to its own.
            var inherited = new Bounds[clone.subMeshCount];
            for (var submesh = 0; submesh < appendedStart; submesh++)
            {
                inherited[submesh] = sourceSubmeshBounds[submesh];
            }

            for (var appended = 0; appended < splitSurvivors.Count; appended++)
            {
                inherited[appendedStart + appended] = sourceSubmeshBounds[
                    splitSurvivors[appended].Plan.SourceSubmeshIndex];
            }

            for (var submesh = 0; submesh < clone.subMeshCount; submesh++)
            {
                var descriptor = clone.GetSubMesh(submesh);
                descriptor.bounds = inherited[submesh];
                clone.SetSubMesh(
                    submesh, descriptor,
                    UnityEngine.Rendering.MeshUpdateFlags
                        .DontRecalculateBounds);
            }

            clone.bounds = meshBounds;
            clone.name = prepared.Target.ExpectedMesh.name +
                         " (AMUSE Separated " + rendererOrdinal + ")";
            return clone;
        }

        /// <summary>
        /// Expands triangle ordinals into the absolute index triples they
        /// address. The snapshot's indices are absolute
        /// (<c>Mesh.GetIndices</c> applies the base vertex), and the
        /// characterized base-vertex normalization on the rewritten submesh
        /// preserves <c>baseVertex + firstVertex</c>.
        /// </summary>
        private static int[] OrdinalIndices(
            int[] indices,
            System.Collections.Generic.IReadOnlyList<int> ordinals)
        {
            var result = new int[ordinals.Count * 3];
            for (var triangle = 0; triangle < ordinals.Count; triangle++)
            {
                var first = ordinals[triangle] * 3;
                result[triangle * 3] = indices[first];
                result[triangle * 3 + 1] = indices[first + 1];
                result[triangle * 3 + 2] = indices[first + 2];
            }

            return result;
        }

        /// <summary>
        /// Whether the live mesh still shows the per-submesh index counts
        /// captured at preparation. A null mesh or a changed submesh count
        /// refuses, and any changed submesh index count refuses.
        /// </summary>
        private static bool SubmeshIndexCountsMatch(
            Mesh mesh, IReadOnlyList<int> expected)
        {
            if (mesh == null || mesh.subMeshCount != expected.Count)
            {
                return false;
            }

            for (var submesh = 0; submesh < expected.Count; submesh++)
            {
                if (mesh.GetIndexCount(submesh) != (uint)expected[submesh])
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Destroys unreferenced temporary clones.
        /// Clears the generated texture evidence cache.
        /// </summary>
        internal static void SweepUnreferencedClones(
            PreparedAlphaSeparation separation,
            List<List<PreparedSlotSeparation>> rendererSurvivors)
        {
            var referencedMaterials = new HashSet<Material>();
            var referencedMeshes = new HashSet<Mesh>();
            foreach (var survivors in rendererSurvivors)
            {
                foreach (var slot in survivors)
                {
                    foreach (var mapped in slot.OpaqueOfAdmitted.Values)
                    {
                        referencedMaterials.Add(mapped);
                    }
                }
            }

            for (var rendererIndex = 0;
                 rendererIndex < separation.Renderers.Count;
                 rendererIndex++)
            {
                if (rendererSurvivors[rendererIndex].Any(slot =>
                        slot.Plan.Disposition ==
                        SubmeshSeparationDisposition.Split))
                {
                    referencedMeshes.Add(
                        separation.Renderers[rendererIndex].MeshClone);
                }
            }

            foreach (var clone in separation.CreatedClones)
            {
                if (!referencedMaterials.Contains(clone))
                {
                    UnityEngine.Object.DestroyImmediate(clone);
                }
            }

            foreach (var prepared in separation.Renderers)
            {
                if (prepared.MeshClone != null &&
                    !referencedMeshes.Contains(prepared.MeshClone))
                {
                    UnityEngine.Object.DestroyImmediate(prepared.MeshClone);
                }
            }

            AmuseSessionCaches.Clear();
        }
        internal static HashSet<(string path, int slot)> CollectAppliedSlots(
            AmusePlatformFinishState state)
        {
            var appliedSlots = new HashSet<(string path, int slot)>();
            var finalization = state?.AppliedFinalization;
            if (finalization != null && state.Separation != null)
            {
                var writesByRenderer = new HashSet<Renderer>(
                    finalization.Writes.Where(w => w.Renderer != null).Select(w => w.Renderer));

                for (var rIdx = 0; rIdx < state.Separation.Renderers.Count; rIdx++)
                {
                    var prepared = state.Separation.Renderers[rIdx];
                    var renderer = prepared.Target.Renderer;
                    if (renderer == null || !writesByRenderer.Contains(renderer)) continue;

                    var scenePath = (ObjectRegistry.ActiveRegistry as IObjectRegistry)?
                        .GetReference(renderer, false)?.Path;
                    var buildPath = prepared.RendererPath;

                    if (state.SeparationSurvivingCandidates == null ||
                        rIdx >= state.SeparationSurvivingCandidates.Count)
                    {
                        throw new InvalidOperationException(
                            "An applied finalization has no surviving-" +
                            "candidate list entry for prepared renderer " +
                            "index " + rIdx + ". The preparation pass " +
                            "writes one entry per prepared renderer before " +
                            "any finalization is applied, so a missing or " +
                            "short list is a state defect. Applying the " +
                            "prepared candidate slots would apply refused " +
                            "slots.");
                    }

                    var survivors = state.SeparationSurvivingCandidates[rIdx];

                    foreach (var candidate in survivors)
                    {
                        var slotIdx = candidate.Plan.SourceMaterialBindingIndex;
                        var isChanged = state.AppliedChangedMaterialSlots
                            .Contains((renderer, slotIdx));
                        if (!isChanged &&
                            candidate.Plan.Disposition !=
                            SubmeshSeparationDisposition.Split)
                        {
                            // This guard excludes candidate slots whose
                            // write was a no-op. The apply skips a no-op
                            // write entirely and marks nothing for it, so
                            // a skipped slot moved nothing and is not an
                            // applied slot. A surviving Split is different:
                            // the finalization keeps the slot's source
                            // material on its own submesh and moves the
                            // slot's opaque triangles to the appended
                            // submesh. A Split is always applied.
                            continue;
                        }

                        if (scenePath != null)
                        {
                            appliedSlots.Add((scenePath, slotIdx));
                        }
                        if (buildPath != null)
                        {
                            appliedSlots.Add((buildPath, slotIdx));
                        }
                    }
                }
            }
            return appliedSlots;
        }

        internal static void UpdateAppliedMovedTriangles(
            AmusePlatformFinishState state,
            HashSet<(string path, int slot)> appliedSlots)
        {
            if (state == null || appliedSlots == null) return;
            for (var i = 0; i < state.PlayModeRendererRows.Count; i++)
            {
                var row = state.PlayModeRendererRows[i];
                if (row.kind == MaterialTransformationRowKind.Slot && row.provenTriangles > 0)
                {
                    if (appliedSlots.Contains((row.rendererPath, row.slotIndex)))
                    {
                        row.movedTriangles = row.provenTriangles;
                        state.PlayModeRendererRows[i] = row;
                    }
                    else if (row.sentence != DryRun.RowText.SeparatorOffSlotSentence())
                    {
                        // A slot that the build did not apply is untouched.
                        // A separator-off slot keeps its own reason, the
                        // same sentence the preview shows.
                        row.movedTriangles = 0;
                        row.sentence = DryRun.RowText.UntouchableSlotSentence(row.totalTriangles);
                        state.PlayModeRendererRows[i] = row;
                    }
                }
            }
        }

        internal static void CaptureAndSavePlayModeBuildRecord(
            BuildContext context,
            AmusePlatformFinishState state)
        {
            if (context == null || state == null) return;

            if (state.Separation != null)
            {
                var appliedSlots = CollectAppliedSlots(state);

                if (state.PlayModeRendererRows.Count > 0)
                {
                    UpdateAppliedMovedTriangles(state, appliedSlots);
                }
                else
                {
                    foreach (var prepared in state.Separation.Renderers)
                    {
                        var renderer = prepared.Target.Renderer;
                        var scenePath = renderer != null
                            ? (ObjectRegistry.ActiveRegistry as IObjectRegistry)?
                                .GetReference(renderer, false)?.Path
                            : null;
                        var effectivePath = scenePath != null ? scenePath : prepared.RendererPath;
                        var rendererTypeName = prepared.RendererTypeName;
                        var materials = renderer != null ? renderer.sharedMaterials : null;

                        foreach (var candidate in prepared.CandidateSlots)
                        {
                            var slotIndex = candidate.Plan.SourceMaterialBindingIndex;
                            var proven = candidate.Plan.OpaqueTriangleOrdinals.Count;
                            var total = candidate.Plan.OpaqueTriangleOrdinals.Count +
                                candidate.Plan.TransparentTriangleOrdinals.Count;
                            var isApplied = appliedSlots.Contains((effectivePath, slotIndex));
                            var moved = isApplied ? proven : 0;

                            string sourcePath = string.Empty;
                            foreach (var sourceMat in candidate.OpaqueOfAdmitted.Keys)
                            {
                                var resolvedSource = sourceMat != null
                                    ? RegisteredSourceIdentity.Resolve(sourceMat) as Material ?? sourceMat
                                    : null;
                                sourcePath = resolvedSource != null ? AssetDatabase.GetAssetPath(resolvedSource) : string.Empty;
                                if (!string.IsNullOrEmpty(sourcePath)) break;
                            }
                            if (string.IsNullOrEmpty(sourcePath) && materials != null &&
                                slotIndex < materials.Length && materials[slotIndex] != null)
                            {
                                var rawMat = materials[slotIndex];
                                var resolvedMat = rawMat != null
                                    ? RegisteredSourceIdentity.Resolve(rawMat) as Material ?? rawMat
                                    : null;
                                sourcePath = resolvedMat != null ? AssetDatabase.GetAssetPath(resolvedMat) : string.Empty;
                            }

                            string sentence;
                            if (!isApplied)
                            {
                                sentence = DryRun.RowText.UntouchableSlotSentence(total);
                            }
                            else if (total > 0 && proven == total)
                            {
                                sentence = DryRun.RowText.ConvertableSlotSentence(total);
                            }
                            else if (proven > 0)
                            {
                                sentence = DryRun.RowText.SplittableSlotSentence(proven, total);
                            }
                            else
                            {
                                sentence = DryRun.RowText.UntouchableSlotSentence(total);
                            }

                            state.PlayModeRendererRows.Add(new SerializedTransformationRow
                            {
                                kind = MaterialTransformationRowKind.Slot,
                                rendererPath = effectivePath,
                                rendererTypeName = rendererTypeName,
                                sourceMaterialPath = sourcePath,
                                slotIndex = slotIndex,
                                movedTriangles = moved,
                                provenTriangles = proven,
                                totalTriangles = total,
                                sentence = sentence
                            });
                        }
                    }
                }
            }

            // The census reads the final rows. A row with a kept slot
            // carries no moved triangle and no refusal, so the console
            // holds no other trace of it. The census entry is that
            // trace. It counts only rows with polygons, so empty slots
            // stay out.
            var censusSlots = 0;
            var censusTriangles = 0;
            foreach (var row in state.PlayModeRendererRows)
            {
                if (row.kind == MaterialTransformationRowKind.Slot &&
                    row.movedTriangles == 0 &&
                    row.totalTriangles > 0)
                {
                    censusSlots++;
                    censusTriangles += row.totalTriangles;
                }
            }

            AmuseReports.UntouchableCensus(
                context.AvatarRootObject,
                censusSlots,
                censusTriangles);

            PlayModeBuildStore.SaveOutcome(context, state);
        }
    }

}
