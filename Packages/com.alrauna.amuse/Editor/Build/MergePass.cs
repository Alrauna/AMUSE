using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The seventh and last AMUSE pass. It reads the shared gate
    /// verdict the barrier recorded and applies every avatar-scope
    /// merge gate, naming each refusal. Behind the gates it analyzes,
    /// writes and reports the merge. It then reports the footprint of
    /// the whole AMUSE run. Spec sections 6.1 and 6.11.
    /// <para>
    /// The check order below is part of the contract. The once-only
    /// guard runs first, so a double registration can never report
    /// twice. The settings gate runs before the target gate, so a
    /// wrong setting names itself on every machine.
    /// </para>
    /// </summary>
    internal static class MergePass
    {
        internal const string PassName = "AMUSE merge";

        internal static bool Consolidate(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer) =>
            optimizer.MaterialMergingEnabled && optimizer.AllowDrawOrderChange &&
            (optimizer.NormalizationQuality == 1 || optimizer.NormalizationQuality == 2);

        internal static bool NativeEnabled(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer) =>
            optimizer.NormalizeExact || optimizer.BakeNativeTextures || optimizer.ApproximateLighting || Limits(optimizer).Enabled ||
            optimizer._generateParameterMaps || optimizer._packNativeChannels || optimizer._foldStaticLayers ||
            optimizer._simplifyStaticEffects || Consolidate(optimizer);

        private static SemanticLimits Limits(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer settings) =>
            new SemanticLimits(settings.ApproximateLighting ? settings.LightingToleranceSteps : 0,
                settings._maskToleranceSteps, settings._roughnessToleranceSteps, settings._displayToleranceSteps,
                settings._hdrIntensitySteps, settings._hdrChromaSteps, settings._normalToleranceDegrees);

        internal static NativePlan NativeOf(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer,
            CommittedControllerGraphResult graph, IPlatformAnimatorBindings bindings, ArtistPolicyCapture artist = null,
            long spent = 0, IReadOnlyList<SelectionCandidate> atlas = null,
            ISet<int> reserved = null, long pageLimit = long.MaxValue,
            IReadOnlyDictionary<int, string> existingPages = null, bool practicalStudy = false, long parameterSpent = 0,
            IReadOnlyDictionary<int, RendererBatch> batches = null, ISet<int> batchOrders = null)
        {
            artist ??= new ArtistPolicyCapture();
            var budget = MaterialSelection.Budget(optimizer, graph, SettingsOf(optimizer, spent).ExtraMemoryBytes, pageLimit, parameterSpent);
            return NativePlan.Analyze(optimizer.gameObject, graph, bindings, optimizer.NormalizeExact,
                optimizer.BakeNativeTextures, Limits(optimizer),
                new NativeTextureOptions(optimizer._allowResampling, optimizer._allowDownscaling,
                    optimizer._allowRecompression, optimizer._allowStreamingLoss),
                budget, current => artist.Capture(optimizer.gameObject, current),
                (slots, offers, policies) => MaterialSelection.Choose(optimizer, graph, bindings, artist,
                    budget, slots, offers, policies, existingPages, batches, batchOrders), atlas, reserved, practicalStudy,
                new NativeMapOptions(optimizer._generateParameterMaps, optimizer._allowNativeShaderWork,
                    optimizer._packNativeChannels, optimizer._foldStaticLayers, optimizer._simplifyStaticEffects,
                    optimizer._allowApproximateRemoval), Consolidate(optimizer));
        }

        internal static void Execute(BuildContext context)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            var state = context.GetState<AmusePlatformFinishState>();
            if (state.HasMergeExecuted)
            {
                throw new InvalidOperationException(
                    "AMUSE merge pass executed more than once.");
            }

            state.HasMergeExecuted = true;
            if (state.AtlasFailed) return;

            // The barrier owns every shared report. This pass runs
            // only behind it, so a missing lifecycle verdict is a
            // caller defect, not a refusal.
            if (state.Lifecycle == null)
            {
                throw new InvalidOperationException(
                    "AMUSE merge pass ran before the barrier pass.");
            }

            try
            {
                state.GeneratedPages?.Validate();
                state.PreparedBatches?.Validate(context.AvatarRootObject, state);
                var optimizer = AmusePlatformFinishPass.ActivatedOptimizer(context);
                if (optimizer == null) return;
                ExecuteMerge(context, state, optimizer);
                ReportFootprint(context, state);
            }
            finally
            {
                state.PreparedBatches?.Release(state);
                state.PreparedBatches = null;
            }
        }

        /// <summary>
        /// The merge path behind the shared gates: the switch, the
        /// barrier verdict, then the avatar gate. Each early return
        /// leaves the avatar unchanged by this pass.
        /// </summary>
        private static void ExecuteMerge(
            BuildContext context,
            AmusePlatformFinishState state,
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer)
        {
            if (!optimizer.MaterialMergingEnabled && !NativeEnabled(optimizer))
            {
                return;
            }

            if (!state.SharedGatesPassed)
            {
                // The barrier already reported the cause.
                return;
            }

            var gate = AvatarGate(
                optimizer, AmusePlatformFinishPlugin.ActiveBuildTarget());
            if (gate != MergeAvatarRefusal.None)
            {
                state.MergeAvatarRefusal = gate;
                AmuseReports.MergeRefusal(context.AvatarRootObject, gate);
                return;
            }

            state.ReachedMergeAnalysis = true;
            Run(context, state, optimizer);
        }

        /// <summary>
        /// The merge path after the analysis point: enumerate the
        /// committed animation graph again, analyze, record every
        /// refusal, write, then report. A graph the pass cannot read
        /// refuses the whole merge, because no use can be proven.
        /// </summary>
        private static void Run(
            BuildContext context,
            AmusePlatformFinishState state,
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer)
        {
            var avatarRoot = context.AvatarRootObject;

            // The graph is enumerated again after the animator scope
            // closed, as the atlas pass does, because the stored
            // structural graph predates the curves that alpha apply
            // added.
            var bindings = state.AnimatorBindings;
            var graph = bindings == null
                ? null
                : CommittedControllerGraph.Enumerate(avatarRoot, bindings);
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None)
            {
                state.MergeAvatarRefusal =
                    MergeAvatarRefusal.AnimationGraphUnavailable;
                AmuseReports.MergeRefusal(
                    avatarRoot, MergeAvatarRefusal.AnimationGraphUnavailable);
                return;
            }

            // Do not mutate other native slots before checking for late animation
            // or a new material writer on any generated output.
            if (state.GeneratedPages != null)
                MergeAnalysis.CaptureForMerge(avatarRoot, graph, bindings, state.ArtistPolicy.Capture(avatarRoot, graph), state.GeneratedPages);
            if (NativeEnabled(optimizer))
            {
                var consent = MaterialSelection.Inputs(optimizer);
                var native = NativeOf(optimizer, graph, bindings, state.ArtistPolicy, state.AtlasAddedBytes + (state.PreparedBatches?.ReservedMeshBytes ?? 0),
                    reserved: state.AtlasedSlots, parameterSpent: state.MappedParameterBytes, batchOrders: state.PreparedBatches?.Orders);
                native.Apply(avatarRoot, bindings, state.AmuseOwnedObjects,
                    () => optimizer != null && consent == MaterialSelection.Inputs(optimizer));
                state.NativeAddedBytes = native.AddedBytes;
                state.Observe?.Invoke(AmusePlatformFinishState.Boundary.AfterNative);
                foreach (var line in native.Lines) AmuseReports.NativeLine(avatarRoot, line);
                if (!optimizer.MaterialMergingEnabled)
                {
                    if (native.ChangeCount != 0) AmuseReports.NativeLine(avatarRoot,
                        "Material Merging is off. Direct slot reduction: 0. Additional slots conditional on d4rk: 0.");
                    return;
                }
                for (int i = 0; native.Policies.HasOverrides && i < native.Projected.Count; i++)
                {
                    var slot = native.Projected[i];
                    state.ArtistPolicy.RememberGroup(slot.Renderer, slot.SlotIndex, native.Policies[i]);
                }
            }
            var d4rk = CaptureD4rk(avatarRoot, bindings, state.Lifecycle.BuildPath);
            state.D4rkSharingLimit = SharingLimitOf(d4rk.Presence);
            var settings = SettingsOf(optimizer, state.AtlasAddedBytes + state.NativeAddedBytes +
                (state.PreparedBatches?.ReservedMeshBytes ?? 0));
            var analysis = MergeAnalysis.Analyze(
                avatarRoot, graph, bindings, settings, d4rk, artist: state.ArtistPolicy,
                generatedPages: state.GeneratedPages, reservedOrders: state.PreparedBatches?.Orders);
            state.MergeSlotCount = analysis.Outcomes.Count;
            foreach (var refusal in analysis.Refusals)
            {
                state.RecordMergeUseRefusal(refusal);
            }

            MergeWrite.Apply(state, analysis, context);
            Report(context, state);
        }

        /// <summary>
        /// One summary line for the avatar, then one line per merge
        /// group in plan order, then one line per refused use in record
        /// order. The report runs after the write, so a thrown
        /// invariant failure reports nothing.
        /// </summary>
        private static void Report(
            BuildContext context,
            AmusePlatformFinishState state)
        {
            AmuseReports.MergeSummaryLine(
                context.AvatarRootObject,
                state.MergeSlotCount,
                state.MergedUseCount,
                state.MergeGroups,
                state.MergeAddedBytes,
                state.D4rkDependentUseCount,
                state.MergeUseRefusals);

            for (var index = 0; index < state.MergeGroups.Count; index++)
            {
                AmuseReports.MergeGroupLine(
                    context.AvatarRootObject, index, state.MergeGroups[index]);
            }

            foreach (var refusal in state.MergeUseRefusals)
            {
                AmuseReports.MergeUseLine(refusal);
            }
        }

        /// <summary>
        /// Reports the material slots and 2D texture bytes before and
        /// after AMUSE. The merge pass is the last AMUSE pass, so the
        /// second capture is the final AMUSE state. It reports for
        /// alpha separation and atlasing too, so it runs whether or
        /// not merging ran. An avatar that AMUSE did not change gets
        /// no entry.
        /// </summary>
        private static void ReportFootprint(
            BuildContext context,
            AmusePlatformFinishState state)
        {
            var before = state.FootprintBefore;
            // After a close-time binding loss, assigned slots alone cannot
            // be compared with the original graph-inclusive footprint.
            if (before == null || state.AnimatorBindings == null)
            {
                return;
            }

            var finalGraph = CommittedControllerGraph.Enumerate(context.AvatarRootObject, state.AnimatorBindings);
            var after = AvatarFootprint.Capture(context.AvatarRootObject, finalGraph);
            if (state.NativeAddedBytes == 0 && state.AtlasAddedBytes == 0 && state.MergeAddedBytes == 0 &&
                after.MaterialSlotCount == before.MaterialSlotCount &&
                after.DistinctMaterialCount == before.DistinctMaterialCount &&
                after.TextureBytes == before.TextureBytes &&
                after.SwapOnlyBytes == before.SwapOnlyBytes &&
                after.MeshBytes == before.MeshBytes &&
                after.SwapCoverageKnown == before.SwapCoverageKnown &&
                after.UnknownTextureCount == before.UnknownTextureCount &&
                after.StreamingEligibleBytes == before.StreamingEligibleBytes)
            {
                return;
            }

            AmuseReports.FootprintLine(
                context.AvatarRootObject, before, after, state.AtlasTemporaryPeak,
                checked(state.AtlasAddedBytes + state.NativeAddedBytes + state.MergeAddedBytes));
        }

        /// <summary>
        /// The merge plan settings of the component. Extra Memory is in
        /// MB of 1,048,576 bytes. The build and the inspector view read
        /// the same settings.
        /// </summary>
        internal static MergePlanSettings SettingsOf(
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer, long spent = 0)
        {
            return new MergePlanSettings(
                checked(optimizer.ExtraMemoryMegabytes * 1_048_576L - spent),
                optimizer.AllowDrawOrderChange);
        }

        /// <summary>
        /// The limit of the shared-material mode for a d4rk presence.
        /// Only an avatar without d4rk and the Standard presence have
        /// none. Spec section 6.2.
        /// </summary>
        internal static D4rkSharingLimit SharingLimitOf(D4rkPresence presence)
        {
            switch (presence)
            {
                case D4rkPresence.Absent:
                case D4rkPresence.PendingStandard:
                    return D4rkSharingLimit.None;
                case D4rkPresence.PendingWithIdChannelOptions:
                    return D4rkSharingLimit.UsesIdChannel;
                case D4rkPresence.PendingWithShaderRewrite:
                    return D4rkSharingLimit.RewritesShaders;
                case D4rkPresence.PendingUnknownSettings:
                    return D4rkSharingLimit.SettingsUnknown;
                case D4rkPresence.VersionNotPinned:
                    return D4rkSharingLimit.VersionNotPinned;
                case D4rkPresence.MultipleComponents:
                    return D4rkSharingLimit.MultipleComponents;
                default:
                    throw new ArgumentOutOfRangeException(nameof(presence), presence, null);
            }
        }

        /// <summary>
        /// The d4rk capture of the avatar with the clips d4rk reads and
        /// the Play mode flag of the build path: every clip of each
        /// controller the animator bindings name, the descriptor's
        /// playable layers and any other animator's controller. d4rk
        /// reads the descriptor's layers, so the clips are a superset of
        /// its clips. Spec section 6.2.
        /// </summary>
        internal static D4rkCapture CaptureD4rk(
            GameObject avatarRoot,
            IPlatformAnimatorBindings bindings,
            AmuseBuildPath buildPath)
        {
            var controllers = new List<RuntimeAnimatorController>();
            foreach (var entry in bindings.GetInnateControllers(avatarRoot))
            {
                controllers.Add(entry.Item2);
            }

            return D4rkSettingsCapture.Capture(
                avatarRoot,
                D4rkSettingsCapture.UsedAnimationClips(controllers),
                buildPath == AmuseBuildPath.ApplyOnPlay);
        }

        /// <summary>
        /// The avatar-scope settings and target gates, in contract
        /// order: the Extra Memory range, then the build target. It
        /// returns the first cause, or
        /// <see cref="MergeAvatarRefusal.None"/>.
        /// </summary>
        internal static MergeAvatarRefusal AvatarGate(
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer,
            BuildTarget target)
        {
            if (optimizer.ExtraMemoryMegabytes < 0 ||
                optimizer.ExtraMemoryMegabytes >
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer
                        .MaximumExtraMemoryMegabytes)
            {
                return MergeAvatarRefusal.ExtraMemoryOutOfRange;
            }
            if (!MaterialSelection.Valid(optimizer)) return MergeAvatarRefusal.SelectionOutOfRange;

            if (target != PlatformAlphaSamplingPolicy.DesktopTarget)
            {
                return MergeAvatarRefusal.UnsupportedBuildTarget;
            }

            return MergeAvatarRefusal.None;
        }
    }
}
