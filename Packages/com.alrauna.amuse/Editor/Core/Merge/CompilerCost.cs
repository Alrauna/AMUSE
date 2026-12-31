using System;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal enum Metric
    {
        Submissions, AllSubmissions, Renderers, AllRenderers, Skinned, AllSkinned, Bindings,
        Reads, AllReads, ReadSlots, AllReadSlots, Triangles, AllTriangles, Vertices, AllVertices,
        Exposure, Resident, Textures, Mesh, Peak, Count
    }

    internal readonly struct CompilerCost
    {
        internal const long All = (1L << (int)Metric.Count) - 1;
        private readonly long[] values;
        internal readonly long Known;
        internal long this[Metric key] => values?[(int)key] ?? 0;
        internal long[] Copy() => values == null ? new long[(int)Metric.Count] : (long[])values.Clone();
        internal static long Bit(Metric key) => 1L << (int)key;
        internal CompilerCost(long[] totals, long known = All)
        {
            if (totals.Length != (int)Metric.Count) throw new ArgumentException(nameof(totals));
            values = (long[])totals.Clone();
            Known = known;
        }
    }

    internal readonly struct CompilerDelta
    {
        private readonly CompilerCost change;
        internal long Known => change.Known;
        internal long this[Metric key] => change[key];
        internal CompilerDelta(long[] values, long known = CompilerCost.All) => change = new CompilerCost(values, known);
        internal static CompilerDelta Zero => new CompilerDelta(new long[(int)Metric.Count]);
        internal long[] Copy() => change.Copy();
        internal static CompilerDelta Between(CompilerCost before, CompilerCost after)
        {
            var result = new long[(int)Metric.Count];
            for (Metric k = 0; k < Metric.Count; k++) result[(int)k] = checked(after[k] - before[k]);
            return new CompilerDelta(result, before.Known & after.Known);
        }
    }
}
