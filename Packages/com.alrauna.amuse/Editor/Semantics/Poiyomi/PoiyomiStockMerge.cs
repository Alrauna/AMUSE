using System;
using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The Main rows can reuse one unchanged stock material. Combining
    /// submeshes batches their passes, so a second surface, a depth
    /// prepass, stencil writes or order-dependent blending are unsafe.
    /// This is not a model of the shader's texture or ID channel reads.
    /// </summary>
    internal static class PoiyomiStockMerge
    {
        private static readonly (string Name, float Value)[] Required =
        {
            (PoiyomiProperties.ShaderOptimizerEnabled, 0),
            ("_RenderingEarlyZEnabled", 0), ("_EnableOutlines", 0),
            ("_ZWrite", 1), ("_ZTest", 4), ("_BlendOp", 0),
            ("_SrcBlend", 1), ("_DstBlend", 0),
            ("_StencilPassOp", 0), ("_StencilFailOp", 0), ("_StencilZFailOp", 0),
            ("_StencilFrontPassOp", 0), ("_StencilFrontFailOp", 0), ("_StencilFrontZFailOp", 0),
            ("_StencilBackPassOp", 0), ("_StencilBackFailOp", 0), ("_StencilBackZFailOp", 0),
        };

        private static readonly HashSet<string> Controls = new HashSet<string>(
            Array.ConvertAll(Required, pair => pair.Name), StringComparer.Ordinal) { "_Mode" };

        internal static IReadOnlyCollection<string> RenderState => Controls;

        internal static bool Admits(Material material, IReadOnlyList<string> animated,
            IReadOnlyList<string> overrides)
        {
            if (!PoiyomiSourceAttestation.TryAttestMaterial(material, out var row) ||
                !PoiyomiSourceAttestation.SupportsStockMerge(row) ||
                material.renderQueue > 2500 || !material.HasProperty("_Mode") ||
                Controls.Overlaps(animated) || Controls.Overlaps(overrides))
            {
                return false;
            }

            var mode = material.GetFloat("_Mode");
            if (mode != 0f && mode != 1f) return false;
            foreach (var (name, value) in Required)
            {
                if (!material.HasProperty(name) || material.GetFloat(name) != value) return false;
            }

            return true;
        }
    }
}
