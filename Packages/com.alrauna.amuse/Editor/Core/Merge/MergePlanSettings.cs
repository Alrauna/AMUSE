namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal readonly struct MergePlanSettings
    {
        internal MergePlanSettings(long extraMemoryBytes, bool allowDrawOrderChange)
        {
            ExtraMemoryBytes = extraMemoryBytes;
            AllowDrawOrderChange = allowDrawOrderChange;
        }

        internal long ExtraMemoryBytes { get; }
        internal bool AllowDrawOrderChange { get; }
    }
}
