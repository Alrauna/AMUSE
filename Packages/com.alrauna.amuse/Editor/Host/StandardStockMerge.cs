using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class StandardStockMerge
    {
        internal const string Unsupported = "Only static opaque Unity Standard materials with matching settings can merge.";
        internal static readonly string[] RenderState = { "_Mode", "_SrcBlend", "_DstBlend", "_ZWrite" };
        private static readonly float[] Opaque = { 0, 1, 0, 1 };
        private static readonly string[] Modes = { "FORWARDBASE", "FORWARDADD", "SHADOWCASTER", "DEFERRED", "META" };
        private static readonly ShaderTagId LightMode = new ShaderTagId("LightMode");

        internal static string Refusal(Material material)
        {
            if (material == null || !StandardSourceAttestation.TryAttest(material.shader) || material.renderQueue != 2000 ||
                material.IsKeywordEnabled("_ALPHATEST_ON") || material.IsKeywordEnabled("_ALPHABLEND_ON") ||
                material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON") || material.GetTag("VRCFallback", false, "") != "" ||
                material.passCount != Modes.Length) return Unsupported;
            for (int i = 0; i < RenderState.Length; i++)
                if (!material.HasFloat(RenderState[i]) || material.GetFloat(RenderState[i]) != Opaque[i]) return Unsupported;
            for (int i = 0; i < Modes.Length; i++)
                if (material.shader.FindPassTagValue(i, LightMode).name != Modes[i] ||
                    !material.GetShaderPassEnabled(Modes[i])) return Unsupported;
            return null;
        }
    }
}
