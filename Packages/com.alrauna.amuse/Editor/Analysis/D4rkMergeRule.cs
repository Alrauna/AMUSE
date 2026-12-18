using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The pinned reimplementation of d4rkAvatarOptimizer's skinned mesh
    /// merge rule for its Standard preset. It reads only the captured
    /// facts and calls no d4rk code. Spec section 6.2.
    /// <para>
    /// Every line citation names <c>Editor/d4rkAvatarOptimizer.cs</c>
    /// of d4rk 4.7.5, which is identical to 4.7.6. A clause that AMUSE
    /// cannot read exactly is ported to predict fewer merges, never
    /// more. A wrong prediction only loses the saving.
    /// </para>
    /// </summary>
    internal static class D4rkMergeRule
    {
        /// <summary>
        /// The groups of two or more renderers that d4rk is predicted to
        /// merge. Any presence other than
        /// <see cref="D4rkPresence.PendingStandard"/> predicts no group.
        /// </summary>
        internal static IReadOnlyList<D4rkPredictedGroup> Predict(
            D4rkCapture capture)
        {
            if (capture == null)
            {
                throw new ArgumentNullException(nameof(capture));
            }

            var result = new List<D4rkPredictedGroup>();
            if (capture.Presence != D4rkPresence.PendingStandard)
            {
                return result;
            }

            var barriers = new HashSet<string>(
                capture.MergeBarrierPaths, StringComparer.Ordinal);
            foreach (var renderer in capture.Renderers)
            {
                // :4402 an exclusion without children is a barrier.
                if (IsSharedMeshExcluded(capture, renderer))
                {
                    barriers.Add(renderer.Path);
                }
            }

            // :1993-2000 the candidate order. d4rk sorts under an
            // invariant culture scope (:156).
            var ordered = capture.Renderers
                .OrderBy(r => r.HasExtraMaterialSlots ? 1 : 0)
                .ThenBy(r => r.Path == "Body" ? 0 : 1)
                .ThenBy(r => r.HasRendererChildren ? 1 : 0)
                .ThenBy(r => r.IsVisemeMesh ? 0 : 1)
                .ThenBy(r => r.Path.Count(c => c == '/'))
                .ThenBy(r => r.Path, StringComparer.InvariantCulture)
                .ToList();

            var groups = new List<List<D4rkRendererFacts>>();
            foreach (var renderer in ordered)
            {
                // :2006-2016 no slot, excluded, unused, meshless or penetrator.
                // :4290-4297 a shared mesh above the vertex threshold.
                if (renderer.Excluded || IsSharedMeshExcluded(capture, renderer))
                {
                    continue;
                }

                // :2018-2024
                if (!IsBasicCombinable(capture, renderer))
                {
                    continue;
                }

                // :2026-2038 first fit in group order.
                var found = false;
                foreach (var group in groups)
                {
                    if (CanCombineRendererWith(group, renderer, barriers))
                    {
                        group.Add(renderer);
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    groups.Add(new List<D4rkRendererFacts> { renderer });
                }
            }

            foreach (var group in groups)
            {
                // :2041-2062 d4rk splits off static mesh renderers whose
                // materials it does not merge. AMUSE cannot read that
                // material rule, so it predicts every static mesh
                // renderer split off.
                var members = group
                    .Where(r => r.IsSkinned)
                    .Select(r => r.RendererIndex)
                    .ToList();
                if (members.Count >= 2)
                {
                    result.Add(new D4rkPredictedGroup(members));
                }
            }

            return result;
        }

        /// <summary>
        /// Whether d4rk might merge the renderer with another one: its
        /// ported basic eligibility (:1349-1383) is not certainly an
        /// error. The answer errs toward true, never false, because a
        /// material ID on a renderer d4rk merges with one that has no ID
        /// would stop that merge (:1523). So the facts the capture reads
        /// more widely than d4rk never rule a renderer out: independent
        /// toggles and DisableBatching swaps come from a superset of
        /// d4rk's clips, particle uses from every particle system, and
        /// the sub animator exclusion covers a whole subtree. Any
        /// presence other than <see cref="D4rkPresence.PendingStandard"/>
        /// answers false. Spec section 6.8.
        /// </summary>
        internal static bool MayMerge(D4rkCapture capture, D4rkRendererFacts candidate)
        {
            if (capture == null)
            {
                throw new ArgumentNullException(nameof(capture));
            }

            if (candidate == null)
            {
                throw new ArgumentNullException(nameof(candidate));
            }

            if (capture.Presence != D4rkPresence.PendingStandard)
            {
                return false;
            }

            // :2006-2016, :4290-4297
            if ((candidate.Excluded && !candidate.ExcludedBySubAnimatorOnly)
                || IsSharedMeshExcluded(capture, candidate))
            {
                return false;
            }

            // :1354, :1356, :1358, :1360, :1364, :1366
            return !(candidate.HasExtraMaterialSlots && candidate.SubMeshCount == 0)
                && !(candidate.HasExtraMaterialSlots
                    && candidate.Path == "Body"
                    && capture.MMDCompatibility)
                && !candidate.HasCloth
                && !candidate.OnRoot
                && (candidate.IsSkinned || capture.MergeStaticMeshesAsSkinned)
                && (candidate.IsSkinned || candidate.Layer != 12);
        }

        /// <summary>
        /// :4290-4297 without Allow Mesh Data Duplication, a skinned
        /// mesh shared by several renderers above the threshold is
        /// excluded.
        /// </summary>
        private static bool IsSharedMeshExcluded(
            D4rkCapture capture, D4rkRendererFacts renderer)
        {
            return !capture.AllowMeshDataDuplication
                && renderer.IsSkinned
                && renderer.SharedMeshVertexCount
                    > capture.SharedMeshVertexCountExclusionThreshold
                && renderer.SharedMeshUserCount > 1;
        }

        /// <summary>
        /// :1349-1383 <c>IsBasicCombinableRendererError</c>. Merge
        /// Skinned Meshes (:1351) is on for every Standard presence.
        /// </summary>
        internal static bool IsBasicCombinable(
            D4rkCapture capture, D4rkRendererFacts candidate)
        {
            // :1354
            if (candidate.HasExtraMaterialSlots && candidate.SubMeshCount == 0)
            {
                return false;
            }

            // :1356
            if (candidate.HasExtraMaterialSlots
                && candidate.Path == "Body"
                && capture.MMDCompatibility)
            {
                return false;
            }

            // :1358
            if (candidate.HasCloth)
            {
                return false;
            }

            // :1360
            if (candidate.OnRoot)
            {
                return false;
            }

            // :1362
            if (candidate.IndependentToggles)
            {
                return false;
            }

            // :1364
            if (!candidate.IsSkinned && !capture.MergeStaticMeshesAsSkinned)
            {
                return false;
            }

            // :1366
            if (!candidate.IsSkinned && candidate.Layer == 12)
            {
                return false;
            }

            // :1368
            if (candidate.ParticleSystemUses)
            {
                return false;
            }

            // :1370-1381
            return !candidate.DisableBatchingMaterial;
        }

        /// <summary>
        /// :1474-1541 <c>CanCombineRendererWith</c> with shader toggles,
        /// NaNimation and Keep Default Enabled State off, as Standard sets
        /// them (:347-367).
        /// </summary>
        private static bool CanCombineRendererWith(
            List<D4rkRendererFacts> list,
            D4rkRendererFacts candidate,
            HashSet<string> barriers)
        {
            var head = list[0];

            // :1478-1480 FaceTrackingMergeError. AMUSE does not compare
            // the face tracking blend shape curves, so two face tracking
            // meshes never share a predicted group.
            if (candidate.IsFaceTrackingMesh
                && list.Any(r => r.IsSkinned && r.IsFaceTrackingMesh))
            {
                return false;
            }

            // :1481-1482 needs NaNimation, which Standard leaves off.
            // :1483-1486
            var groupHasExtraMaterialSlots = list.Any(r => r.HasExtraMaterialSlots);
            if (candidate.HasExtraMaterialSlots && groupHasExtraMaterialSlots)
            {
                return false;
            }

            // :1487-1488
            if (groupHasExtraMaterialSlots)
            {
                return false;
            }

            // :1489-1490
            if (head.Layer != candidate.Layer)
            {
                return false;
            }

            // :1491-1492
            if (head.ShadowCasting != candidate.ShadowCasting)
            {
                return false;
            }

            // :1493-1494
            if (head.ReceiveShadows != candidate.ReceiveShadows)
            {
                return false;
            }

            // :1495-1496
            if (head.RootBoneScaleSign != candidate.RootBoneScaleSign)
            {
                return false;
            }

            // :1511-1513
            if (ParentBarrierSplits(
                    head.Path, new[] { ParentPath(candidate.Path) }, barriers))
            {
                return false;
            }

            // :1514-1516
            if (ParentBarrierSplits(
                    candidate.Path,
                    list.Select(r => ParentPath(r.Path)).ToArray(),
                    barriers))
            {
                return false;
            }

            // :1517-1522 needs NaNimation, which Standard leaves off.
            // :1523-1524
            if (list.Any(r => r.UsesUv0Zw != candidate.UsesUv0Zw))
            {
                return false;
            }

            // :1525-1527 MaterialContactReceiversMergeError.
            if (!string.Equals(
                    head.MaterialContactReceivers,
                    candidate.MaterialContactReceivers,
                    StringComparison.Ordinal))
            {
                return false;
            }

            // :1528-1531 CanCombineRendererWithBasicMerge, then :1532
            // returns its error because shader toggles are off. Each
            // member already matched the head (:1439-1444), so the
            // candidate must match the head (:1445).
            return RenderersHaveSameAnimationCurves(head, candidate);
        }

        /// <summary>
        /// :1709-1833 <c>RenderersHaveSameAnimationCurves</c>. Every
        /// clip carries the same relevant bindings with the same keys
        /// on both paths, which the captured signatures encode.
        /// </summary>
        private static bool RenderersHaveSameAnimationCurves(
            D4rkRendererFacts a, D4rkRendererFacts b)
        {
            return string.Equals(
                a.AnimationCurveSignature,
                b.AnimationCurveSignature,
                StringComparison.Ordinal);
        }

        /// <summary>
        /// :1497-1510 <c>OneOfParentsIsMergeBarrierThatTheOthersArentChildrenOf</c>.
        /// Walks the ancestors of <paramref name="path"/> below the root.
        /// </summary>
        private static bool ParentBarrierSplits(
            string path, string[] otherPaths, HashSet<string> barriers)
        {
            var current = ParentPath(path);
            while (current.Length > 0)
            {
                var ancestor = current;
                if (barriers.Contains(ancestor)
                    && otherPaths.All(p => !IsSameOrChild(p, ancestor)))
                {
                    return true;
                }

                current = ParentPath(current);
            }

            return false;
        }

        // :1505
        private static bool IsSameOrChild(string otherPath, string path)
        {
            return otherPath == path
                || otherPath.StartsWith(path + "/", StringComparison.Ordinal);
        }

        private static string ParentPath(string path)
        {
            var slash = path.LastIndexOf('/');
            return slash < 0 ? string.Empty : path.Substring(0, slash);
        }
    }
}
