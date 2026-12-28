using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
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
            return ArtistPolicyCapture.PreviewFingerprint(optimizer, target);
        }

        internal static MergePreviewResult Compute(
            AmuseAvatarOptimizer optimizer,
            BuildTarget target) => Compute(optimizer, target, out _);

        internal static MergePreviewResult Compute(AmuseAvatarOptimizer optimizer, BuildTarget target,
            out NativePlan native)
        {
            native = null;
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

            if (!optimizer.MaterialMergingEnabled && !MergePass.NativeEnabled(optimizer))
            {
                return MergePreviewResult.Banner(RowText.MergeOffSentence());
            }

            var gate = MergePass.AvatarGate(optimizer, target);
            if (gate != MergeAvatarRefusal.None)
            {
                return AvatarRefusalBanner(gate);
            }

            var root = optimizer.gameObject;
            var bindings = PreviewAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None)
            {
                return AvatarRefusalBanner(
                    MergeAvatarRefusal.AnimationGraphUnavailable);
            }

            AtlasAnalysisResult atlas = null;
            HashSet<int> reserved = null;
            IReadOnlyDictionary<int, string> pages = null;
            bool pagesEnabled = optimizer.AtlasingEnabled && AtlasPass.AvatarGate(optimizer, target) == AtlasUseRefusal.None;
            if (pagesEnabled || SurfaceOffers.Standalone(optimizer))
            {
                atlas = AtlasAnalysis.Capture(root, graph, bindings, optimizer.MaximumAtlasPageSize,
                    optimizer.ProtectedMipLevelCount, AtlasBudgetLimits.Provider(), AmuseBuildPath.NonPlayNdmfBuild,
                    pagesEnabled)(null);
                pages = atlas.Parameters.Keys;
                reserved = atlas.Parameters.ReservedOrders;
            }
            var spent = atlas?.AddedBytes ?? 0;
            native = MergePass.NativeEnabled(optimizer)
                ? MergePass.NativeOf(optimizer, graph, bindings, spent: spent, reserved: reserved, existingPages: pages,
                    parameterSpent: atlas?.ParameterBytes ?? 0, batchOrders: atlas?.Parameters.BatchOrders) : null;
            if (!optimizer.MaterialMergingEnabled)
                return MergePreviewResult.Computed(native.Projected.Count, 0,
                    Array.Empty<MergeGroupRecord>(), Array.Empty<MergeUseRefusalRecord>(), native, atlas?.Parameters);

            var d4rk = MergePass.CaptureD4rk(
                root, bindings, AmuseBuildPath.NonPlayNdmfBuild);
            var projected = native?.Projected;
            if (SurfaceOffers.OutlinesEnabled(optimizer))
                projected = MergeAnalysis.WithOutlineRows(optimizer, graph, bindings,
                    native?.Policies ?? new ArtistPolicyCapture().Capture(root, graph), projected);
            HashSet<UnityEngine.Renderer> pageCopies = null;
            if (reserved != null && reserved.Count != 0)
            {
                var slots = new List<MergeUseOutcome>(projected ?? MergeAnalysis.CaptureForMerge(root, graph, bindings,
                    new ArtistPolicyCapture().Capture(root, graph)));
                pageCopies = new HashSet<UnityEngine.Renderer>();
                foreach (var pair in pages)
                {
                    var old = slots[pair.Key];
                    pageCopies.Add(old.Renderer);
                    if (old.Use != null && !old.Use.Swapped)
                        slots[pair.Key] = new MergeUseOutcome(old.Renderer, old.SlotIndex, old.Use.WithLiveValueKey(pair.Value),
                            old.Refusal, old.Material, old.Detail);
                }
                projected = slots;
            }
            var analysis = MergeAnalysis.Analyze(
                root, graph, bindings, MergePass.SettingsOf(optimizer, spent + (native?.AddedBytes ?? 0)),
                d4rk, projected, pageCopies: pageCopies, reservedOrders: atlas?.Parameters.BatchOrders);
            var groups = new List<MergeGroupRecord>(MergeGroupRecord.RecordsOf(analysis, analysis.Plan.Groups));
            if (atlas != null)
                foreach (var batch in atlas.Parameters.SelectedBatches) groups.AddRange(batch.Records(batch.Bytes));
            var merged = 0;
            foreach (var group in groups)
            {
                merged += group.Uses.Count;
            }

            return MergePreviewResult.Computed(
                analysis.Outcomes.Count, merged, groups, analysis.Refusals, native, atlas?.Parameters);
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
