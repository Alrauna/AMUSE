using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Builds the table texture of a generated merge material. A saved
    /// material keeps only textures, ints, floats and colors, never
    /// array values, so the per-ID table lives in a texture that the
    /// material references and NDMF saves with the build. Spec section
    /// 6.5.
    /// <para>
    /// The texture is <c>RGBAFloat</c>, so every value keeps its exact
    /// float32 bits. Column <c>c</c> holds entry <c>c</c> of the layout,
    /// and row <c>k</c> holds ID <c>k</c>. Each texel holds what the
    /// shader would have read from the plain uniform. In linear color
    /// space Unity converts a color without the HDR flag and a float
    /// with the gamma flag from gamma to linear before the shader
    /// reads it, and leaves every other value alone (measured on
    /// 6000.0.67f1 through a render of each property kind, and matching
    /// lilToon 2.4.1 <c>lilOptimizer.ShouldLinear</c>). An entry named
    /// <c>&lt;texture&gt;_ST</c> holds the tiling and offset of a
    /// texture the shader declares. Unity hands that vector to the
    /// shader as the material holds it, so it is stored raw.
    /// </para>
    /// </summary>
    internal static class MergeTableTexture
    {
        /// <summary>
        /// The table of <paramref name="layout"/> for the values of each
        /// ID. <paramref name="shader"/> declares every table property,
        /// so its property flags decide each conversion. The caller owns
        /// the texture.
        /// </summary>
        internal static Texture2D Build(
            Shader shader,
            MergeTableLayout layout,
            IReadOnlyList<IReadOnlyDictionary<string, MergeValue>> valuesById)
        {
            if (shader == null)
            {
                throw new ArgumentNullException(nameof(shader));
            }

            if (layout == null)
            {
                throw new ArgumentNullException(nameof(layout));
            }

            if (valuesById == null)
            {
                throw new ArgumentNullException(nameof(valuesById));
            }

            if (layout.Entries.Count == 0)
            {
                throw new ArgumentException(
                    "A layout without table entries needs no table.",
                    nameof(layout));
            }

            if (valuesById.Count != layout.IdCount)
            {
                throw new ArgumentException(
                    "The table needs the values of " + layout.IdCount +
                    " IDs, not " + valuesById.Count + ".",
                    nameof(valuesById));
            }

            var width = layout.Entries.Count;
            var linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var converts = new bool[width];
            for (var column = 0; column < width; column++)
            {
                converts[column] =
                    linear && ReadsAsLinear(shader, layout.Entries[column]);
            }

            var texels = new float[width * layout.IdCount * 4];
            for (var id = 0; id < layout.IdCount; id++)
            {
                var values = valuesById[id] ??
                    throw new ArgumentNullException(nameof(valuesById));
                for (var column = 0; column < width; column++)
                {
                    var entry = layout.Entries[column];
                    if (!values.TryGetValue(entry.Property, out var value) ||
                        value.Kind != entry.Kind)
                    {
                        throw new ArgumentException(
                            "ID " + id + " has no " + entry.Kind +
                            " value of '" + entry.Property + "'.",
                            nameof(valuesById));
                    }

                    var offset = (id * width + column) * 4;
                    texels[offset] = Converted(value.X, converts[column]);
                    texels[offset + 1] = Converted(value.Y, converts[column]);
                    texels[offset + 2] = Converted(value.Z, converts[column]);
                    // Unity never converts the alpha of a color.
                    texels[offset + 3] = value.W;
                }
            }

            var table = new Texture2D(
                width, layout.IdCount, TextureFormat.RGBAFloat, false, true)
            {
                name = "AMUSE merge table",
                filterMode = FilterMode.Point,
                wrapMode = UnityEngine.TextureWrapMode.Clamp,
                anisoLevel = 0,
            };
            try
            {
                table.SetPixelData(texels, 0);
                // No CPU copy stays, as on an atlas page. The GPU copy
                // survives NDMF's asset save (measured on 6000.0.67f1),
                // and the budget counts it once.
                table.Apply(false, true);

                // A generated texture starts with streaming off. The
                // serialized flag is the only way on for a texture
                // without an importer, as for the atlas pages.
                using (var serialized = new SerializedObject(table))
                {
                    serialized.FindProperty("m_StreamingMipmaps")
                        .boolValue = true;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }

                return table;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(table);
                throw;
            }
        }

        /// <summary>
        /// Whether Unity converts the property from gamma to linear in
        /// linear color space: a color without the HDR flag, or a float
        /// or range with the gamma flag. Only the X, Y and Z components
        /// convert, as in a color.
        /// </summary>
        private static bool ReadsAsLinear(Shader shader, MergeTableEntry entry)
        {
            var index = shader.FindPropertyIndex(entry.Property);
            if (index < 0 && IsTilingOfDeclaredTexture(shader, entry.Property))
            {
                // Unity sets a texture's tiling and offset vector as the
                // material holds it, with no color conversion.
                return false;
            }

            if (index < 0)
            {
                throw new ArgumentException(
                    "The shader '" + shader.name + "' does not declare the" +
                    " table property '" + entry.Property + "'.",
                    nameof(shader));
            }

            var flags = shader.GetPropertyFlags(index);
            switch (shader.GetPropertyType(index))
            {
                case ShaderPropertyType.Color:
                    return (flags & ShaderPropertyFlags.HDR) == 0;
                case ShaderPropertyType.Float:
                case ShaderPropertyType.Range:
                    return (flags & ShaderPropertyFlags.Gamma) != 0;
                default:
                    return false;
            }
        }

        private static float Converted(float value, bool toLinear)
        {
            return toLinear ? Mathf.GammaToLinearSpace(value) : value;
        }

        /// <summary>
        /// Whether <paramref name="property"/> is the <c>_ST</c> tiling
        /// and offset vector of a texture the shader declares.
        /// </summary>
        private static bool IsTilingOfDeclaredTexture(Shader shader, string property)
        {
            const string suffix = "_ST";
            if (!property.EndsWith(suffix, StringComparison.Ordinal))
            {
                return false;
            }

            var texture = shader.FindPropertyIndex(
                property.Substring(0, property.Length - suffix.Length));
            return texture >= 0 &&
                   shader.GetPropertyType(texture) == ShaderPropertyType.Texture;
        }
    }
}
