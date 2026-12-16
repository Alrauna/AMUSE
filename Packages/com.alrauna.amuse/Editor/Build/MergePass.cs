using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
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

            // The barrier owns every shared report. This pass runs
            // only behind it, so a missing lifecycle verdict is a
            // caller defect, not a refusal.
            if (state.Lifecycle == null)
            {
                throw new InvalidOperationException(
                    "AMUSE merge pass ran before the barrier pass.");
            }

            var optimizer = AmusePlatformFinishPass.ActivatedOptimizer(
                context);
            if (optimizer == null)
            {
                return;
            }

            ExecuteMerge(context, state, optimizer);
            ReportFootprint(context, state);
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
            if (!optimizer.MaterialMergingEnabled)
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

            var settings = SettingsOf(optimizer);
            var d4rk = CaptureD4rk(avatarRoot, bindings, state.Lifecycle.BuildPath);
            state.D4rkSharingLimit = SharingLimitOf(d4rk.Presence);
            var analysis = MergeAnalysis.Analyze(
                avatarRoot, graph, bindings, settings, d4rk);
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
            if (before == null)
            {
                return;
            }

            var after = AvatarFootprint.Capture(context.AvatarRootObject);
            if (after.MaterialSlotCount == before.MaterialSlotCount &&
                after.Texture2DBytes == before.Texture2DBytes)
            {
                return;
            }

            AmuseReports.FootprintLine(
                context.AvatarRootObject, before, after);
        }

        /// <summary>
        /// The merge plan settings of the component. Extra Memory is in
        /// MB of 1,048,576 bytes. The build and the inspector view read
        /// the same settings.
        /// </summary>
        internal static MergePlanSettings SettingsOf(
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer)
        {
            return new MergePlanSettings(
                optimizer.ExtraMemoryMegabytes * 1_048_576L,
                optimizer.AllowDrawOrderChange,
                optimizer.AllowAddedShaderWork,
                optimizer.MaximumAtlasPageSize,
                optimizer.ProtectedMipLevelCount);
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

            if (target != PlatformAlphaSamplingPolicy.DesktopTarget)
            {
                return MergeAvatarRefusal.UnsupportedBuildTarget;
            }

            return MergeAvatarRefusal.None;
        }
    }
}
