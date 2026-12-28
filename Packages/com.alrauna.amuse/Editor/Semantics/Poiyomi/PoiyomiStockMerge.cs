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
            IReadOnlyList<string> overrides) => RefusalDetail(material, animated, overrides) == null;

        internal static string RefusalDetail(Material material, IReadOnlyList<string> animated,
            IReadOnlyList<string> overrides) => ControlsRefusal(material, animated, overrides, false);

        internal static string ControlsRefusal(Material material, IReadOnlyList<string> animated,
            IReadOnlyList<string> overrides, bool outline)
        {
            if (!PoiyomiSourceAttestation.TryAttestMaterial(material, out var row))
                return "The Poiyomi shader source could not be verified.";
            if (!PoiyomiSourceAttestation.SupportsStockMerge(row)) return "This Poiyomi variant has no merge model.";
            if (material.renderQueue > 2500) return "The render queue is " + material.renderQueue + ". The maximum is 2500.";
            if (!material.HasProperty("_Mode")) return "The shader has no _Mode property.";
            foreach (var name in animated)
                if (Controls.Contains(name)) return name + " is animated.";
            foreach (var name in overrides)
                if (Controls.Contains(name)) return name + " is overridden on the renderer.";
            var mode = material.GetFloat("_Mode");
            if (mode != 0 && mode != 1) return "_Mode must be 0 or 1.";
            foreach (var (name, value) in Required)
            {
                if (!material.HasProperty(name)) return "The shader has no " + name + " property.";
                if (outline && name == "_EnableOutlines") continue;
                if (material.GetFloat(name) != value) return name + " must be " + value + ".";
            }
            return null;
        }
    }
}
