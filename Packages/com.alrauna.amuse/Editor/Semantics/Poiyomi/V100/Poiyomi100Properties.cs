namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The Poiyomi Toon 10.0 property names that more than one module
    /// reads. Each spelling is checked against the Properties block of
    /// both 10.0.29 files, and <c>_ModeTwoPass</c> against the Two Pass
    /// file that alone declares it (2026-12-18 Poiyomi 10.0 live-value review,
    /// docs/decisions.md "Attestation", rows P10-PR-01 to P10-PR-22).
    /// The 9.3 constants in <see cref="PoiyomiProperties"/> stay the
    /// 9.3 names; no 10.0 module reads them.
    /// </summary>
    internal static class Poiyomi100Properties
    {
        // P10-PR-01
        internal const string ShaderOptimizerEnabled = "_ShaderOptimizerEnabled";
        // P10-PR-02
        internal const string Mode = "_Mode";
        // P10-PR-03
        internal const string TwoPassMode = "_ModeTwoPass";
        // P10-PR-04
        internal const string Cutoff = "_Cutoff";
        // P10-PR-05
        internal const string AlphaForceOpaque = "_AlphaForceOpaque";
        // P10-PR-06
        internal const string MainTex = "_MainTex";
        // P10-PR-07
        internal const string Color = "_Color";
        // P10-PR-08
        internal const string MainTexUv = "_MainTexUV";
        // P10-PR-09
        internal const string MainTexPan = "_MainTexPan";
        // P10-PR-10
        internal const string EnableOutlines = "_EnableOutlines";
        // P10-PR-11
        internal const string OutlineOverrideAlpha = "_OutlineOverrideAlpha";
        // P10-PR-12
        internal const string LineColor = "_LineColor";
        // P10-PR-13
        internal const string OutlineTexture = "_OutlineTexture";
        // P10-PR-14
        internal const string OutlineTextureUv = "_OutlineTextureUV";
        // P10-PR-15
        internal const string OutlineTexturePan = "_OutlineTexturePan";
        // P10-PR-16
        internal const string SrcBlend = "_SrcBlend";
        // P10-PR-17
        internal const string DstBlend = "_DstBlend";
        // P10-PR-18
        internal const string BlendOp = "_BlendOp";
        // P10-PR-19
        internal const string SrcBlendAlpha = "_SrcBlendAlpha";
        // P10-PR-20
        internal const string DstBlendAlpha = "_DstBlendAlpha";
        // P10-PR-21
        internal const string BlendOpAlpha = "_BlendOpAlpha";
        // P10-PR-22
        internal const string AlphaToCoverage = "_AlphaToCoverage";
    }
}
