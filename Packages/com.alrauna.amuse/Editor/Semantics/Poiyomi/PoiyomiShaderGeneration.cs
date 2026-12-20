namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The Poiyomi Toon generation an admitted row measures. Each feature
    /// admits a generation through its own review, so a consumer checks
    /// the generation and its feature flag before it applies a rule. No
    /// 9.3 rule applies to a 10.0 row by inheritance (2026-12-17 Poiyomi
    /// 10.0 row measurement, docs/decisions.md "Attestation").
    /// </summary>
    internal enum PoiyomiShaderGeneration
    {
        V93,
        V100,
    }
}
