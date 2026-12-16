namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// The merge settings the planner reads, in planner units. The
    /// merge pass converts the Extra Memory value of the component
    /// from MB into bytes, with 1 MB = 1,048,576 bytes. Spec section
    /// 6.10.
    /// </summary>
    internal readonly struct MergePlanSettings
    {
        internal MergePlanSettings(
            long extraMemoryBytes,
            bool allowDrawOrderChange,
            bool allowAddedShaderWork)
        {
            ExtraMemoryBytes = extraMemoryBytes;
            AllowDrawOrderChange = allowDrawOrderChange;
            AllowAddedShaderWork = allowAddedShaderWork;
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
    }
}
