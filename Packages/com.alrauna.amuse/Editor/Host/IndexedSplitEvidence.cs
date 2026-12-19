using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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
            var curves = new List<(string property, CapturedFloatBinding binding, bool exact)>();
            foreach (var clip in animation.Clips)
            foreach (var binding in clip.FloatBindings)
            {
                if (!AnimationBindingResolution.AddressesAnalyzedRenderer(binding.Path, binding.TypeName, path, type))
                    continue;
                var recognized = AnimationBindingResolution.TryStripPrefix(binding.PropertyName,
                    AnimationBindingResolution.MaterialPrefix, out var property);
                if (!recognized && !AnimationBindingResolution.TryStripIndexedMaterialPrefix(
                        binding.PropertyName, out property)) continue;
                curves.Add((property, binding, recognized && binding.IsFiniteExact &&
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
                        if (!AnimationBindingResolution.CouldAddress(curve.property, name)) continue;
                        animated = true;
                        break;
                    }
                    if ((!local && !global && !animated) || separateProof(material, name)) continue;
                    var before = Read(material, entry, local ? indexed : null);
                    var after = Read(material, entry, global ? wide : null);
                    result.inputs.Add((material.GetInstanceID(), name, (local ? 1 : 0) | (global ? 2 : 0), before, after));
                    if (!Finite(before.Components) || !before.Equals(after)) result.Equivalent = false;
                    if (!animated) continue;
                    foreach (var curve in curves)
                    {
                        if (!AnimationBindingResolution.CouldAddress(curve.property, name)) continue;
                        if (!curve.exact || !PreservesValue(curve.property, entry, before.Components, curve.binding.Values))
                            result.Equivalent = false;
                    }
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

        private static bool PreservesValue(string property, SchemaEntry entry, Vector4 value,
            IReadOnlyList<float> values)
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
            foreach (var key in values)
                if (key != value[component]) return false;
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
            switch (entry.Type)
            {
                case ShaderPropertyType.Range:
                case ShaderPropertyType.Float:
                    if (block != null && !block.HasFloat(name)) return unknown;
                    return new Vector4(block == null ? source.GetFloat(name) : block.GetFloat(name), 0f, 0f, 0f);
                case ShaderPropertyType.Color:
                    if (block != null && !block.HasVector(name)) return unknown;
                    return (Vector4)(block == null ? source.GetColor(name) : block.GetColor(name));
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
    }
}
