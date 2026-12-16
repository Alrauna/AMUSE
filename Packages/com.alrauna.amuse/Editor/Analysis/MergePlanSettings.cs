namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The merge settings the planner reads, in planner units. The
    /// merge pass converts the Extra Memory value of the component
    /// from MB into bytes, with 1 MB = 1,048,576 bytes. The atlas
    /// route of merging reads the atlas page settings of the component,
    /// whether or not Atlasing is on. Spec sections 6.6 and 6.10.
    /// </summary>
    internal readonly struct MergePlanSettings
    {
        internal MergePlanSettings(
            long extraMemoryBytes,
            bool allowDrawOrderChange,
            bool allowAddedShaderWork,
            int maximumAtlasPageSize,
            int protectedMipLevelCount)
        {
            ExtraMemoryBytes = extraMemoryBytes;
            AllowDrawOrderChange = allowDrawOrderChange;
            AllowAddedShaderWork = allowAddedShaderWork;
            MaximumAtlasPageSize = maximumAtlasPageSize;
            ProtectedMipLevelCount = protectedMipLevelCount;
        }

        /// <summary>The most bytes the kept groups may add to the avatar.</summary>
        internal long ExtraMemoryBytes { get; }

        /// <summary>
        /// True when opaque and cutout uses of one renderer may merge
        /// although other draws sit between them.
        /// </summary>
        internal bool AllowDrawOrderChange { get; }

        /// <summary>True when a use may run shader work it did not run before.</summary>
        internal bool AllowAddedShaderWork { get; }

        /// <summary>The largest atlas page edge, in texels.</summary>
        internal int MaximumAtlasPageSize { get; }

        /// <summary>
        /// The mip levels an atlas page keeps exact, and the levels a
        /// source needs at least.
        /// </summary>
        internal int ProtectedMipLevelCount { get; }

        /// <summary>
        /// Whether the atlas settings sit in the range the atlas
        /// placement planner accepts. Outside it, no texture takes the
        /// atlas route.
        /// </summary>
        internal bool AtlasSettingsInRange =>
            MaximumAtlasPageSize >= 1 &&
            MaximumAtlasPageSize <= AtlasPlacementPlanner.MaximumSupportedPageSize &&
            ProtectedMipLevelCount >= 1 &&
            ProtectedMipLevelCount <=
                AtlasPlacementPlanner.MaximumSupportedProtectedMipLevelCount;
    }
}
