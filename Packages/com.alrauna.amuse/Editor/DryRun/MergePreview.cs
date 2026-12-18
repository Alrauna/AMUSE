using System;
using System.Globalization;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf.animator;
using UnityEditor;

namespace Alrauna.Amuse.Editor.DryRun
{
    /// <summary>
    /// The inspector merge view. It runs the shared
    /// <see cref="MergeAnalysis"/> on the avatar in the scene, so the
    /// view shows the same groups and the same refusals as a build of
    /// the same avatar. It reads only. It never calls the merge write,
    /// so it creates no mesh, material, texture or shader. A build can
    /// still differ: other tools change the build copy first, the d4rk
    /// component of the scene avatar can differ from the build, and a
    /// build withdraws a group when a source read fails. Spec section
    /// 6.11.
    /// </summary>
    internal static class MergePreview
    {
        /// <summary>
        /// The inputs that change the result without a scene change.
        /// The view computes again when the key changes.
        /// </summary>
        internal static string InputKey(
            AmuseAvatarOptimizer optimizer,
            BuildTarget target)
        {
            return string.Join(
                "\u001f",
                optimizer.AmuseDisabled.ToString(),
                optimizer.MaterialMergingEnabled.ToString(),
                optimizer.ExtraMemoryMegabytes.ToString(
                    CultureInfo.InvariantCulture),
                optimizer.AllowDrawOrderChange.ToString(),
                optimizer.AllowAddedShaderWork.ToString(),
                optimizer.MaximumAtlasPageSize.ToString(
                    CultureInfo.InvariantCulture),
                optimizer.ProtectedMipLevelCount.ToString(
                    CultureInfo.InvariantCulture),
                target.ToString(),
                (optimizer.transform.parent == null).ToString());
        }

        internal static MergePreviewResult Compute(
            AmuseAvatarOptimizer optimizer,
            BuildTarget target)
        {
            if (optimizer == null)
            {
                throw new ArgumentNullException(nameof(optimizer));
            }

            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return MergePreviewResult.Banner(
                    RowText.MergePlayModeSentence());
            }

            if (optimizer.transform.parent != null)
            {
                return MergePreviewResult.Banner(
                    RowText.BannerSentence(BannerKind.RootRequired));
            }

            if (optimizer.AmuseDisabled)
            {
                return MergePreviewResult.Banner(
                    RowText.BannerSentence(BannerKind.AmuseOff));
            }

            if (!optimizer.MaterialMergingEnabled)
            {
                return MergePreviewResult.Banner(RowText.MergeOffSentence());
            }

            var gate = MergePass.AvatarGate(optimizer, target);
            if (gate != MergeAvatarRefusal.None)
            {
                return AvatarRefusalBanner(gate);
            }

            var root = optimizer.gameObject;
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None)
            {
                return AvatarRefusalBanner(
                    MergeAvatarRefusal.AnimationGraphUnavailable);
            }

            var d4rk = MergePass.CaptureD4rk(
                root, bindings, AmuseBuildPath.NonPlayNdmfBuild);
            var analysis = MergeAnalysis.Analyze(
                root, graph, bindings, MergePass.SettingsOf(optimizer), d4rk);
            var groups = MergeGroupRecord.RecordsOf(
                analysis, analysis.Plan.Groups);
            var merged = 0;
            foreach (var group in groups)
            {
                merged += group.Uses.Count;
            }

            return MergePreviewResult.Computed(
                analysis.Outcomes.Count, merged, groups, analysis.Refusals);
        }

        private static MergePreviewResult AvatarRefusalBanner(
            MergeAvatarRefusal refusal)
        {
            var key = AmuseReportStrings.MergeKey(refusal);
            return MergePreviewResult.Banner(
                AmuseReportStrings.Get(key) + " " +
                AmuseReportStrings.Get(key + ":description"));
        }
    }
}
