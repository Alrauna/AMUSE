namespace Alrauna.Amuse.Editor.Core.Analysis
{
    internal static class MeshIndexLimits
    {
        // Keep the highest 16-bit index unused, even when a split adds just one vertex.
        internal static bool Requires32BitIndices(long vertexCount) =>
            vertexCount > ushort.MaxValue;
    }
}
