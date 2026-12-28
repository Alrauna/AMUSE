using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal static class PoiyomiOutline
    {
        private static readonly Dictionary<string, float> Required = Controls();
        internal static IReadOnlyCollection<string> RenderState { get; } = PoiyomiStockMerge.RenderState
            .Concat(Required.Keys).Concat(new[] { "_OutlineStencilRef", "_OutlineStencilReadMask", "_OutlineStencilWriteMask" })
            .Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();

        private static Dictionary<string, float> Controls()
        {
            var result = new Dictionary<string, float>(StringComparer.Ordinal)
            {
                ["_EnableOutlinesRenderFeature"] = 0, ["_OutlineCull"] = 1, ["_OutlineZTest"] = 4,
                ["_OutlineZWrite"] = 1, ["_OutlineBlendOp"] = 0, ["_OutlineSrcBlend"] = 1, ["_OutlineDstBlend"] = 0,
                ["_OutlineBlendOpAlpha"] = 4, ["_OutlineSrcBlendAlpha"] = 1, ["_OutlineDstBlendAlpha"] = 0,
                ["_OutlineStencilType"] = 0
            };
            foreach (string face in new[] { "_OutlineStencil", "_OutlineStencilFront", "_OutlineStencilBack" })
            {
                result.Add(face + "CompareFunction", 8);
                foreach (string op in new[] { "PassOp", "FailOp", "ZFailOp" }) result.Add(face + op, 0);
            }
            return result;
        }

        internal static bool Admits(Material m) => Refusal(m, Array.Empty<string>(), Array.Empty<string>()) == null;

        internal static string Refusal(Material material, IReadOnlyList<string> animated, IReadOnlyList<string> overrides)
        {
            var refusal = PoiyomiStockMerge.ControlsRefusal(material, animated, overrides, true);
            if (refusal != null) return refusal;
            refusal = PoiyomiNative.OutlineSurfaceRefusal(material);
            if (refusal != null) return refusal;
            if (animated.Count != 0 || overrides.Count != 0) return "The outline has dynamic inputs.";
            if (material.FindPass("Outline") < 0 || !material.GetShaderPassEnabled("ForwardBase") ||
                !material.GetShaderPassEnabled("Outline")) return "The outline pass is disabled.";
            const string depth = "_OutlineZTest";
            const string unsupported = "Unsupported outline state: ";
            if (!material.HasProperty(depth)) return unsupported + depth;
            var zTest = material.GetFloat(depth);
            // Less stays distinct from LessEqual. With opaque fragment alpha, OneMinusSrcAlpha is zero.
            bool less = zTest == 2;
            if (!less && zTest != Required[depth]) return unsupported + depth;
            foreach (var entry in Required)
            {
                if (entry.Key == depth) continue;
                float expected = entry.Value;
                if (less && entry.Key == "_OutlineBlendOpAlpha") expected = 0;
                if (less && entry.Key == "_OutlineDstBlendAlpha") expected = 10;
                if (!material.HasProperty(entry.Key) || material.GetFloat(entry.Key) != expected)
                    return unsupported + entry.Key;
            }
            foreach (var name in RenderState)
                if (!Required.ContainsKey(name) && (!material.HasProperty(name) || !float.IsFinite(material.GetFloat(name))))
                    return "Invalid state: " + name;
            foreach (var name in new[] { "_LineWidth", "_OutlineSpace", "_OutlineMaskUV", "_OutlineTextureUV", "_OutlineMaskChannel" })
                if (!material.HasProperty(name) || !float.IsFinite(material.GetFloat(name))) return "Invalid outline input: " + name;
            var value = material.GetFloat("_EnableOutlines");
            return value == 0 || value == 1 ? null : "The outline switch must be zero or one.";
        }
    }
}
