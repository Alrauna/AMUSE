using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static Alrauna.Amuse.Editor.Host.EffectiveMaterialMaterialization;

namespace Alrauna.Amuse.Editor.Host
{
    // An indexed block suppresses the whole renderer-wide store, including
    // material curves. A new index sees only that wide store. Check every
    // admitted shader schema, not just the currently assigned material.
    internal sealed class IndexedSplitEvidence
    {
        private readonly struct Value
        {
            internal readonly Vector4 Components;
            internal readonly int Integer;
            internal Value(int value) { Integer = value; Components = default; }
            private Value(Vector4 value) { Components = value; Integer = default; }
            public static implicit operator Value(Vector4 value) => new Value(value);
            public override string ToString() => Integer.ToString(CultureInfo.InvariantCulture) + ":" +
                Components.ToString("R", CultureInfo.InvariantCulture);
        }

        private readonly List<(int material, string name, int stores, Value original, Value appended)> inputs = new();
        internal bool Equivalent { get; private set; } = true;

        internal static IndexedSplitEvidence Capture(Renderer renderer, int slot, IEnumerable<Material> materials,
            CapturedAnimationEvidence animation, string path, string type, Func<Material, string, bool> separateProof)
        {
            var indexed = new MaterialPropertyBlock();
            var wide = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(indexed, slot);
            renderer.GetPropertyBlock(wide);
            var schemas = new Dictionary<Shader, List<SchemaEntry>>();
            var result = new IndexedSplitEvidence();
            var curves = new List<(CapturedClipEvidence clip, string property, CapturedFloatBinding binding, bool exact)>();
            foreach (var clip in animation.Clips)
            foreach (var binding in clip.FloatBindings)
            {
                if (!AnimationBindingResolution.AddressesAnalyzedRenderer(binding.Path, binding.TypeName, path, type))
                    continue;
                var recognized = AnimationBindingResolution.TryStripPrefix(binding.PropertyName,
                    AnimationBindingResolution.MaterialPrefix, out var property);
                if (!recognized && !AnimationBindingResolution.TryStripIndexedMaterialPrefix(
                        binding.PropertyName, out property)) continue;
                curves.Add((clip, property, binding, recognized && binding.IsFiniteExact &&
                    !clip.IsFromAdditiveLayer && !animation.HasUnnormalizedDirectBlendTree));
            }

            // Ordering independent of the runtime mapping dictionary.
            foreach (var material in materials.OrderBy(item => item.GetInstanceID()))
            {
                var schema = SchemaFor(material, schemas);
                if (schema == null)
                {
                    result.Equivalent = false;
                    continue;
                }
                foreach (var entry in schema)
                {
                    var name = entry.Name;
                    var local = indexed.HasProperty(name);
                    var global = wide.HasProperty(name);
                    var animated = false;
                    foreach (var curve in curves)
                    {
                        if (!Addresses(entry, curve.property)) continue;
                        animated = true;
                        break;
                    }
                    if ((!local && !global && !animated) || separateProof(material, name)) continue;
                    var before = Read(material, entry, local ? indexed : null);
                    var after = !local && !global ? before : Read(material, entry, global ? wide : null);
                    result.inputs.Add((material.GetInstanceID(), name, (local ? 1 : 0) | (global ? 2 : 0), before, after));
                    if (!Finite(before.Components) || !before.Equals(after)) result.Equivalent = false;
                    if (!animated) continue;
                    // An animation writes a complete vector. Without a wide
                    // value the unsupplied components start at zero. Never
                    // borrow a missing component from another clip.
                    var required = RequiredComponents(entry, before.Components, global);
                    var missing = 0;
                    CapturedClipEvidence current = null;
                    foreach (var curve in curves)
                    {
                        if (!Addresses(entry, curve.property)) continue;
                        if (!ReferenceEquals(current, curve.clip))
                        {
                            if (missing != 0) result.Equivalent = false;
                            current = curve.clip;
                            missing = required;
                        }
                        if (!curve.exact || !PreservesValue(curve.property, entry, before.Components,
                                curve.binding.Values, ref missing)) result.Equivalent = false;
                    }
                    if (missing != 0) result.Equivalent = false;
                }
            }
            return result;
        }

        internal bool Matches(IndexedSplitEvidence other) =>
            other.Equivalent && inputs.SequenceEqual(other.inputs);

        internal void AppendFingerprint(List<string> parts)
        {
            parts.Add(Equivalent ? "preserved" : "changed");
            foreach (var input in inputs)
            {
                parts.Add(input.material + ":" + input.name + ":" + input.stores);
                parts.Add(input.original.ToString());
                parts.Add(input.appended.ToString());
            }
        }

        private static bool Addresses(SchemaEntry entry, string property)
        {
            if (!AnimationBindingResolution.CouldAddress(property, entry.Name)) return false;
            // Only the exact managed texture transform belongs to its own
            // vector. Unknown or renamed suffixes still need the K9 refusal.
            return entry.Type != ShaderPropertyType.Texture ||
                !AnimationBindingResolution.TrySplitComponent(property, "xyzw", out var stem, out _) ||
                stem != entry.Name + AnimationBindingResolution.TextureScaleOffsetSuffix;
        }

        private static int RequiredComponents(SchemaEntry entry, Vector4 value, bool wide)
        {
            // A wide vector seeds a partial vector write. A color write can
            // re-encode existing vector channels, so do not assume that for RGB.
            if (entry.Type != ShaderPropertyType.Color && (entry.Type != ShaderPropertyType.Vector || wide)) return 0;
            var required = 0;
            for (var i = 0; i < 4; i++)
                if (value[i] != 0f) required |= 1 << i;
            return required;
        }

        private static bool PreservesValue(string property, SchemaEntry entry, Vector4 value,
            IReadOnlyList<float> values, ref int missing)
        {
            var component = 0;
            if (entry.Type == ShaderPropertyType.Vector || entry.Type == ShaderPropertyType.Color)
            {
                if (!AnimationBindingResolution.TrySplitComponent(property,
                        entry.Type == ShaderPropertyType.Color ? "rgba" : "xyzw", out var stem, out component) ||
                    stem != entry.Name) return false;
            }
            else if (property != entry.Name || entry.Type == ShaderPropertyType.Texture ||
                     entry.Type == ShaderPropertyType.Int) return false;
            // Renderer curves use the block's setter convention, not the
            // material's flags: raw scalars and vectors, converted RGB.
            var convert = entry.Type == ShaderPropertyType.Color && component != 3 &&
                QualitySettings.activeColorSpace == ColorSpace.Linear;
            foreach (var key in values)
                if ((convert ? Mathf.GammaToLinearSpace(key) : key) != value[component]) return false;
            missing &= ~(1 << component);
            return true;
        }

        private static bool Finite(Vector4 value)
        {
            for (var i = 0; i < 4; i++)
                if (float.IsNaN(value[i]) || float.IsInfinity(value[i])) return false;
            return true;
        }

        // Texture instance IDs only. Never retain a live texture.
        private static Value Read(Material source, SchemaEntry entry, MaterialPropertyBlock block)
        {
            var name = entry.Name;
            var unknown = new Vector4(float.NaN, 0f, 0f, 0f);
            if (block == null && !source.HasProperty(name))
            {
                if (!name.EndsWith("_ST", StringComparison.Ordinal)) return unknown;
                var texture = name.Substring(0, name.Length - 3);
                if (!source.HasProperty(texture)) return unknown;
                var scale = source.GetTextureScale(texture);
                var offset = source.GetTextureOffset(texture);
                return new Vector4(scale.x, scale.y, offset.x, offset.y);
            }
            if (block == null && QualitySettings.activeColorSpace == ColorSpace.Linear)
            {
                var shader = source.shader;
                var index = shader.FindPropertyIndex(name);
                if (index >= 0)
                {
                    var flags = shader.GetPropertyFlags(index);
                    if ((flags & ShaderPropertyFlags.Gamma) != 0 ||
                        (entry.Type == ShaderPropertyType.Color && (flags & ShaderPropertyFlags.HDR) == 0))
                        return LinearMaterialValue(source, entry);
                }
            }
            switch (entry.Type)
            {
                case ShaderPropertyType.Range:
                case ShaderPropertyType.Float:
                    if (block != null && !block.HasFloat(name)) return unknown;
                    return new Vector4(block == null ? source.GetFloat(name) : block.GetFloat(name), 0f, 0f, 0f);
                case ShaderPropertyType.Color:
                    // GetColor reverses SetColor but cannot distinguish a
                    // raw SetVector. GetVector exposes the uploaded channels.
                case ShaderPropertyType.Vector:
                    if (block != null && !block.HasVector(name)) return unknown;
                    return block == null ? source.GetVector(name) : block.GetVector(name);
                case ShaderPropertyType.Texture:
                    if (block != null && !block.HasTexture(name)) return unknown;
                    var texture = block == null ? source.GetTexture(name) : block.GetTexture(name);
                    return new Value(texture == null ? 0 : texture.GetInstanceID());
                case ShaderPropertyType.Int:
                    if (block != null && !block.HasInteger(name)) return unknown;
                    return new Value(block == null ? source.GetInteger(name) : block.GetInteger(name));
                default:
                    return unknown;
            }
        }

        // The material getter performs a lossy inverse transfer (negative
        // inputs even read back as zero). Start from the saved property,
        // then apply Unity's forward transfer exactly once. P10-AS-035,
        // 2026-12-19 Poiyomi 10.0 final proof review.
        private static Vector4 LinearMaterialValue(Material material, SchemaEntry entry)
        {
            var unknown = new Vector4(float.NaN, 0f, 0f, 0f);
            var color = entry.Type == ShaderPropertyType.Color;
            if (material.isVariant || (!color && entry.Type != ShaderPropertyType.Float &&
                entry.Type != ShaderPropertyType.Range)) return unknown;
            using var serialized = new SerializedObject(material);
            var pairs = serialized.FindProperty(color ? "m_SavedProperties.m_Colors" : "m_SavedProperties.m_Floats");
            if (pairs == null || !pairs.isArray) return unknown;
            var result = unknown;
            var found = false;
            for (var i = 0; i < pairs.arraySize; i++)
            {
                using var pair = pairs.GetArrayElementAtIndex(i);
                using var key = pair.FindPropertyRelative("first");
                if (key == null || key.propertyType != SerializedPropertyType.String) return unknown;
                if (key.stringValue != entry.Name) continue;
                if (found) return unknown;
                found = true;
                using var value = pair.FindPropertyRelative("second");
                if (value == null) return unknown;
                if (color && value.propertyType == SerializedPropertyType.Color)
                    result = value.colorValue.linear;
                else if (!color && value.propertyType == SerializedPropertyType.Float)
                    result = new Vector4(Mathf.GammaToLinearSpace(value.floatValue), 0f, 0f, 0f);
            }
            return result;
        }
    }
}
