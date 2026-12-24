namespace Alrauna.Amuse.Editor.Core.Atlas
{
    /// <summary>Placement and merge routing accept the same atlas settings.</summary>
    internal static class AtlasPlacementLimits
    {
        // The VRChat SDK cannot check generated pages, so enforce its texture limit here.
        private const int MaximumPageSize = 8192;

        // The full mip chain of the largest supported page has 14 levels.
        private const int MaximumProtectedMipLevelCount = 14;

        internal static bool IsPageSizeInRange(int size) =>
            size >= 1 && size <= MaximumPageSize;

        internal static bool IsProtectedMipLevelCountInRange(int count) =>
            count >= 1 && count <= MaximumProtectedMipLevelCount;
    }
}
