namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Which merge stage built a group: the canonical lilToon shader
    /// with per-ID tables, or a generated shader.
    /// </summary>
    internal enum MergeStage
    {
        /// <summary>Stage 1: the group draws with the canonical shader of its row.</summary>
        Canonical,

        /// <summary>Stage 2: the group draws with a generated shader that reads the material ID.</summary>
        Generated,
    }
}
