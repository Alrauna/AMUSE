using System;
using System.Collections.Generic;
using System.Reflection;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.Dynamics;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Stats;

namespace Alrauna.Amuse.Editor.Build
{
    [Flags]
    internal enum MeasurementGap
    {
        None = 0, ConstraintRefreshUnavailable = 1, MissingSlotCount = 2, MissingRank = 4,
        OtherRenderer = 8, MissingMesh = 16, EmptyMaterialSlot = 32, MissingShader = 64,
        TextureBindingsChanged = 128, UnknownTextureSize = 256, UnidentifiedTexture = 512,
        MissingLateCount = 1024, SlotCountChanged = 2048
    }

    [Serializable]
    internal sealed class CompilerSdkStats
    {
        public int Slots = -1;
        public int ActiveSlots;
        public int Materials;
        public string Rank;
        public long MeshBytes, ShapeBytes, ChangedShapeEntries, DenseShapeBound, SkinWeightBytes;
        public long TextureBytes;
        public MeasurementGap Gaps;
        internal bool HasSlots => Slots >= 0;
        internal bool HasRank => Rank is "Excellent" or "Good" or "Medium" or "Poor" or "VeryPoor";

        internal void CheckLateCount(int late)
        {
            if (late < 0) Gaps |= MeasurementGap.MissingLateCount;
            else if (HasSlots && Slots != late) Gaps |= MeasurementGap.SlotCountChanged;
        }

        internal static int ReadValues(int? slots, PerformanceRating rating, out string rank, out MeasurementGap gaps)
        {
            gaps = MeasurementGap.None;
            rank = rating is PerformanceRating.Excellent or PerformanceRating.Good or PerformanceRating.Medium
                or PerformanceRating.Poor or PerformanceRating.VeryPoor ? rating.ToString() : null;
            if (rank == null) gaps |= MeasurementGap.MissingRank;
            if (slots >= 0) return slots.Value;
            gaps |= MeasurementGap.MissingSlotCount;
            return -1;
        }

        // Called on a disposable PC build, never the scene inventory. Refreshing
        // constraints matches the SDK panel and can mutate the supplied copy.
        internal static int ReadSdk(GameObject processedRoot, out string rank, out MeasurementGap gaps)
        {
            if (!processedRoot) return ReadValues(null, PerformanceRating.None, out rank, out gaps);
            // The SDK panel has friend access to this internal Dynamics type.
            var refresh = typeof(VRCConstraintBase).Assembly.GetType("VRC.Dynamics.VRCConstraintManager")
                ?.GetMethod("Sdk_ManuallyRefreshGroups", BindingFlags.Static | BindingFlags.Public |
                    BindingFlags.NonPublic, null, new[] { typeof(VRCConstraintBase[]) }, null);
            refresh?.Invoke(null, new object[] { processedRoot.GetComponentsInChildren<VRCConstraintBase>(true) });
            var stats = new AvatarPerformanceStats(false);
            AvatarPerformance.CalculatePerformanceStats(processedRoot.name, processedRoot, stats, false);
            var rating = refresh == null ? PerformanceRating.None :
                stats.GetPerformanceRatingForCategory(AvatarPerformanceCategory.Overall);
            int slots = ReadValues(stats.materialCount, rating, out rank, out gaps);
            if (refresh == null) gaps |= MeasurementGap.ConstraintRefreshUnavailable;
            return slots;
        }

        internal static CompilerSdkStats Measure(GameObject processedRoot)
        {
            var result = processedRoot ? CompilerInventory.Capture(processedRoot) : new CompilerSdkStats();
            result.Slots = ReadSdk(processedRoot, out result.Rank, out var gaps);
            result.Gaps |= gaps;
            return result;
        }

        // Comparison-local evidence only. History stores the decision, never resource identities.
        [NonSerialized] internal HashSet<(Hash128 stamp, RenderTextureDescriptor descriptor)> UnknownTextures;
        private const MeasurementGap UnresolvedTextures = MeasurementGap.MissingShader |
            MeasurementGap.TextureBindingsChanged | MeasurementGap.UnidentifiedTexture;
        public int DeclaredTextureBindings, SavedTextureAssignments, EmptySavedTextures, MissingTextureReferences;
        internal bool PartialTextures => MissingTextureReferences != 0 || (Gaps & (UnresolvedTextures | MeasurementGap.UnknownTextureSize)) != 0;

        public long[] Totals = new long[(int)Metric.Count];
        public long Known = CompilerCost.All;
        public long StreamingBytes;
        public long GeometryTriangles, ActiveGeometryTriangles, AdditiveTriangles, ShadowTriangles, DepthTriangles, OtherTriangles;
        public int BindingCount, GapCount;
        public string Details;
        [NonSerialized] internal CompilerInventory Inventory;
        internal bool CanRuleOutTextureGrowthFrom(CompilerSdkStats before) =>
            TextureBytes <= before.TextureBytes && before.ComparableTextures(this);

        internal bool ComparableTextures(CompilerSdkStats option)
        {
            if (((Gaps | option.Gaps) & UnresolvedTextures) != 0) return false;
            if ((MissingTextureReferences != 0 || option.MissingTextureReferences != 0) &&
                Inventory?.SameUnknown(option.Inventory,Metric.Textures) != true) return false;
            var before = this;
            if (before.Gaps.HasFlag(MeasurementGap.UnknownTextureSize) && !(before.UnknownTextures?.Count > 0)) return false;
            if (!option.Gaps.HasFlag(MeasurementGap.UnknownTextureSize)) return true;
            return option.UnknownTextures?.Count > 0 && before.UnknownTextures != null &&
                option.UnknownTextures.IsSubsetOf(before.UnknownTextures);
        }
    }
}
