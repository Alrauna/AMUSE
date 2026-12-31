using System;
using System.Collections.Generic;
using System.Text;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class MaterialKeyWalker
    {
        private const string MaterialNamePath = "m_Name";
        private const string CustomRenderQueuePath =
            "m_CustomRenderQueue";
        private const string InvalidKeywordsPath = "m_InvalidKeywords";
        private const string SavedPropertiesPath = "m_SavedProperties";
        private const string TexEnvsSectionName = "m_TexEnvs";
        private const string IntsSectionName = "m_Ints";
        private const string FloatsSectionName = "m_Floats";
        private const string ColorsSectionName = "m_Colors";

        /// <summary>
        /// The fallback names as a set, because the walk queries one
        /// saved name at a time.
        /// </summary>
        internal static readonly HashSet<string> FallbackPropertyNames =
            new HashSet<string>(VRChatFallbackProperties.Names);

        private readonly ISet<string> skippedTextureProperties;
        private readonly ISet<string> deadProperties;
        private readonly AtlasLiveValueModel liveValues;
        private readonly bool skipStaleSavedNames;
        private readonly bool keepInvalidKeywords;
        private readonly string projectedScalar;
        private readonly float projectedValue;
        private readonly NativeResponse response;
        private readonly string clearedTexture;
        private readonly SurfaceChanges surface;
        private readonly ParameterProjection parameters;
        private readonly HashSet<string> shaderPropertyNames =
            new HashSet<string>();
        private readonly StringBuilder builder =
            new StringBuilder(4096);

        internal MaterialKeyWalker(
            ISet<string> skippedTextureProperties,
            ISet<string> deadProperties,
            AtlasLiveValueModel liveValues,
            bool skipStaleSavedNames,
            bool keepInvalidKeywords,
            string projectedScalar = null,
            float projectedValue = 0,
            NativeResponse response = default,
            string clearedTexture = null, SurfaceChanges surface = SurfaceChanges.None,
            ParameterProjection parameters = null)
        {
            this.parameters = parameters;
            this.projectedScalar = projectedScalar;
            this.projectedValue = projectedValue;
            this.response = response;
            this.clearedTexture = clearedTexture;
            this.surface = surface;
            this.skippedTextureProperties = skippedTextureProperties;
            this.deadProperties = deadProperties;
            this.liveValues = liveValues;
            this.skipStaleSavedNames = skipStaleSavedNames;
            this.keepInvalidKeywords = keepInvalidKeywords;
        }

        internal string Walk(Material material) => Walk(material, false);
        internal string WalkWithIdentityMainTransform(Material material) => Walk(material, true);

        private string Walk(Material material, bool identityMain)
        {
            // The names feed the stale rule only, so a walk
            // without that rule skips the shader query.
            if (skipStaleSavedNames)
            {
                CollectShaderPropertyNames(material);
            }

            using var serialized = new SerializedObject(material);
            var property = serialized.GetIterator();
            var enterChildren = true;
            while (property.Next(enterChildren))
            {
                enterChildren = Visit(property);
            }

            AppendEffectiveQueue(material);
            AppendSavedProperties(serialized, identityMain);
            if (parameters != null) builder.Append(parameters.Canonical);
            return builder.ToString();
        }

        /// <summary>
        /// The property names of the row shader. A saved name
        /// that the row declares is live, whatever any model
        /// says about other rows.
        /// </summary>
        private void CollectShaderPropertyNames(Material material)
        {
            var shader = material.shader;
            if (shader == null)
            {
                return;
            }

            var count = shader.GetPropertyCount();
            for (var index = 0; index < count; index++)
            {
                shaderPropertyNames.Add(shader.GetPropertyName(index));
            }
        }

        /// <summary>
        /// Whether one path names a subtree that the generic walk
        /// must skip. The name is identity. The custom queue
        /// enters as the effective queue. An undeclared keyword
        /// cannot change rendering, unless a toon standard
        /// fallback tag makes VRChat copy it to the fallback
        /// shader. The saved properties enter by name after the
        /// walk.
        /// </summary>
        private bool IsSkippedSubtree(string path)
        {
            return string.Equals(
                       path, MaterialNamePath,
                       StringComparison.Ordinal) ||
                   string.Equals(
                       path, CustomRenderQueuePath,
                       StringComparison.Ordinal) ||
                   (!keepInvalidKeywords &&
                       string.Equals(
                           path, InvalidKeywordsPath,
                           StringComparison.Ordinal)) ||
                   string.Equals(
                       path, SavedPropertiesPath,
                       StringComparison.Ordinal);
        }

        private bool Visit(SerializedProperty property)
        {
            if (parameters?.BacklightKeyword == true && property.propertyPath == "m_ValidKeywords")
            {
                if (!property.isArray) throw new InvalidOperationException("Invalid keyword serialization.");
                for (int i = 0; i < property.arraySize; i++)
                {
                    var keyword = property.GetArrayElementAtIndex(i);
                    if (keyword.propertyType != SerializedPropertyType.String)
                        throw new InvalidOperationException("Invalid keyword entry.");
                    if (keyword.stringValue != "POI_BACKLIGHT") builder.Append("kw:").Append(keyword.stringValue).Append(';');
                }
                return false;
            }
            if (IsSkippedSubtree(property.propertyPath))
            {
                return false;
            }

            switch (property.propertyType)
            {
                case SerializedPropertyType.Generic:
                    builder.Append(property.propertyPath).Append("={");
                    return true;
                case SerializedPropertyType.ObjectReference:
                    builder.Append(property.propertyPath).Append('=');
                    var reference = property.objectReferenceValue;
                    builder.Append(
                        reference == null
                            ? "null"
                            : "o" + reference.GetInstanceID());
                    builder.Append(';');
                    return false;
                case SerializedPropertyType.String:
                    builder.Append(property.propertyPath)
                        .Append("=s")
                        .Append(property.stringValue ?? string.Empty)
                        .Append(';');
                    return false;
                case SerializedPropertyType.Integer:
                case SerializedPropertyType.LayerMask:
                case SerializedPropertyType.Enum:
                case SerializedPropertyType.Character:
                    AppendPath(property);
                    builder.Append('i')
                        .Append(property.intValue)
                        .Append(';');
                    return false;
                case SerializedPropertyType.Boolean:
                    AppendPath(property);
                    builder.Append('b')
                        .Append(property.boolValue ? 1 : 0)
                        .Append(';');
                    return false;
                case SerializedPropertyType.Float:
                    AppendPath(property);
                    builder.Append("f")
                        .Append(
                            BitConverter.SingleToInt32Bits(
                                property.floatValue)
                                .ToString("X8"))
                        .Append(';');
                    return false;
                case SerializedPropertyType.Vector2:
                    AppendPath(property);
                    var vector2 = property.vector2Value;
                    builder.Append("v2")
                        .Append(Bits(vector2.x))
                        .Append(',')
                        .Append(Bits(vector2.y))
                        .Append(';');
                    return false;
                case SerializedPropertyType.Vector3:
                    AppendPath(property);
                    var vector3 = property.vector3Value;
                    builder.Append("v3")
                        .Append(Bits(vector3.x))
                        .Append(',')
                        .Append(Bits(vector3.y))
                        .Append(',')
                        .Append(Bits(vector3.z))
                        .Append(';');
                    return false;
                case SerializedPropertyType.Vector4:
                    AppendPath(property);
                    var vector4 = property.vector4Value;
                    builder.Append("v4")
                        .Append(Bits(vector4.x))
                        .Append(',')
                        .Append(Bits(vector4.y))
                        .Append(',')
                        .Append(Bits(vector4.z))
                        .Append(',')
                        .Append(Bits(vector4.w))
                        .Append(';');
                    return false;
                case SerializedPropertyType.Color:
                    AppendPath(property);
                    var color = property.colorValue;
                    builder.Append("c")
                        .Append(Bits(color.r))
                        .Append(',')
                        .Append(Bits(color.g))
                        .Append(',')
                        .Append(Bits(color.b))
                        .Append(',')
                        .Append(Bits(color.a))
                        .Append(';');
                    return false;
                case SerializedPropertyType.ArraySize:
                    AppendPath(property);
                    builder.Append('n')
                        .Append(property.intValue)
                        .Append(';');
                    return false;
                default:
                    throw new InvalidOperationException(
                        "The material key walk met the unsupported " +
                        "serialized property type " +
                        property.propertyType + " at " +
                        property.propertyPath + ".");
            }
        }

        private void AppendEffectiveQueue(Material material)
        {
            // The shader reference is already in the key, so the
            // effective queue alone separates two page materials.
            // An explicit queue that equals the shader queue is
            // the same render state as no explicit queue.
            builder.Append("queue=i")
                .Append(material.renderQueue)
                .Append(';');
        }

        /// <summary>
        /// Appends the saved properties by name in four fixed
        /// sections. The saved array order follows the property
        /// order of earlier shaders, so keying by name keeps one
        /// key for one render state when a stale entry shifts
        /// the arrays. A dead property adds no token. A section
        /// that Unity does not write adds nothing. A direct
        /// child with an unknown name refuses the walk, because
        /// an unknown shape may hold a live value.
        /// </summary>
        private void AppendSavedProperties(
            SerializedObject serialized, bool identityMain)
        {
            var saved = serialized.FindProperty(SavedPropertiesPath);
            if (saved == null)
            {
                return;
            }

            SerializedProperty texEnvs = null;
            SerializedProperty ints = null;
            SerializedProperty floats = null;
            SerializedProperty colors = null;
            var child = saved.Copy();
            var end = child.GetEndProperty();
            var enterChildren = true;
            while (child.Next(enterChildren) &&
                   !SerializedProperty.EqualContents(child, end))
            {
                enterChildren = false;
                if (string.Equals(
                        child.name, TexEnvsSectionName,
                        StringComparison.Ordinal))
                {
                    texEnvs = child.Copy();
                }
                else if (string.Equals(
                             child.name, IntsSectionName,
                             StringComparison.Ordinal))
                {
                    ints = child.Copy();
                }
                else if (string.Equals(
                             child.name, FloatsSectionName,
                             StringComparison.Ordinal))
                {
                    floats = child.Copy();
                }
                else if (string.Equals(
                             child.name, ColorsSectionName,
                             StringComparison.Ordinal))
                {
                    colors = child.Copy();
                }
                else
                {
                    throw new InvalidOperationException(
                        "The material key walk met the unknown " +
                        "saved properties section '" + child.name +
                        "' at " + child.propertyPath + ".");
                }
            }

            AppendNamedSection(texEnvs, "t:", (name, value) => TexEnvValueOf(name, value, identityMain), true);
            AppendNamedSection(ints, "i:", IntValueOf, false);
            AppendNamedSection(floats, "f:", FloatValueOf, false);
            AppendNamedSection(colors, "c:", ColorValueOf, false);
        }

        /// <summary>
        /// Appends one saved section by name. The walk drops a
        /// dead family value, a stale saved name, and an empty
        /// texture entry known only to a fallback shader. A row
        /// can read a texture transform even without a texture,
        /// for example to derive cutout UVs from _MainTex_ST.
        /// </summary>
        private void AppendNamedSection(
            SerializedProperty array,
            string prefix,
            Func<string, SerializedProperty, string> formatValue,
            bool texEnvSection)
        {
            if (array == null)
            {
                return;
            }

            var count = array.arraySize;
            if (count == 0) return;
            var tokens = new List<(string Name, string Value)>(count);
            // Walk Unity's saved pairs once. Looking up both children by path
            // for every entry dominates key creation on large shaders.
            using var cursor = array.GetArrayElementAtIndex(0);
            var pairDepth = cursor.depth;
            for (var index = 0; index < count; index++)
            {
                if ((index != 0 && !cursor.Next(false)) || cursor.depth != pairDepth ||
                    !cursor.Next(true) || cursor.name != "first")
                    throw new InvalidOperationException("Expected a saved material property name in " + array.propertyPath);
                var name = ReadSavedName(cursor);
                if (!cursor.Next(false) || cursor.depth != pairDepth + 1 || cursor.name != "second")
                    throw new InvalidOperationException("Expected a saved material property value in " + array.propertyPath);
                if (parameters != null && parameters.Contains(name)) continue;
                if (deadProperties.Contains(name))
                {
                    continue;
                }

                if (skipStaleSavedNames && !shaderPropertyNames.Contains(name) &&
                    !liveValues.Declares(name) &&
                    !(texEnvSection && liveValues.Declares(name + "_ST")))
                {
                    if (!FallbackPropertyNames.Contains(name) ||
                        (texEnvSection && cursor.FindPropertyRelative("m_Texture").objectReferenceValue == null))
                    {
                        continue;
                    }
                }

                tokens.Add((name, formatValue(name, cursor)));
            }

            tokens.Sort((left, right) =>
            {
                var byName = string.Compare(
                    left.Name, right.Name, StringComparison.Ordinal);
                return byName != 0
                    ? byName
                    : string.Compare(
                        left.Value, right.Value,
                        StringComparison.Ordinal);
            });
            foreach (var token in tokens)
            {
                builder.Append(prefix)
                    .Append(token.Name)
                    .Append('=')
                    .Append(token.Value)
                    .Append(';');
            }
        }

        private string TexEnvValueOf(
            string name, SerializedProperty second, bool identityMain)
        {
            if (parameters?.Images?.Projects(name) == true || SurfaceRecipe.Routed(surface, name)) return "routed";
            var texture = second
                .FindPropertyRelative("m_Texture")
                .objectReferenceValue;
            var scale = second
                .FindPropertyRelative("m_Scale").vector2Value;
            var offset = second
                .FindPropertyRelative("m_Offset").vector2Value;
            if (identityMain && name == "_MainTex")
            {
                scale = Vector2.one;
                offset = Vector2.zero;
            }
            return TextureIdentityOf(name, texture) +
                   "," + Bits(scale.x) + "," + Bits(scale.y) +
                   "," + Bits(offset.x) + "," + Bits(offset.y);
        }

        /// <summary>
        /// The texture identity of one saved pair. A skipped
        /// texture is <c>member</c>, assigned or not, because the
        /// page serves every source of the group.
        /// </summary>
        private string TextureIdentityOf(
            string name, UnityEngine.Object texture)
        {
            if (name == clearedTexture || response.RemovesMask && name == NativeResponse.Mask) return "null";
            if (skippedTextureProperties.Contains(name))
            {
                return "member";
            }

            return texture == null
                ? "null"
                : "o" + texture.GetInstanceID();
        }

        private static string IntValueOf(
            string name, SerializedProperty second)
        {
            return second.intValue.ToString();
        }

        private string FloatValueOf(
            string name, SerializedProperty second)
        {
            return Bits(name == projectedScalar ? projectedValue : name == response.Property ? response.Value :
                second.floatValue);
        }

        private string ColorValueOf(
            string name, SerializedProperty second)
        {
            var color = name == response.Property && response.IsTint ? response.Tint : second.colorValue;
            if (name == "_Color" && (surface & SurfaceChanges.Tint) != 0) color.r = color.g = color.b = 1;
            return Bits(color.r) + "," + Bits(color.g) + "," +
                   Bits(color.b) + "," + Bits(color.a);
        }

        internal static bool TryParameters(SerializedObject serialized, IReadOnlyList<ParameterField> fields,
            out IReadOnlyList<ParameterValue> values)
        {
            values = null;
            var material = (Material)serialized.targetObject;
            var wanted = new Dictionary<string, ParameterField>(fields.Count, StringComparer.Ordinal);
            foreach (var field in fields) wanted.Add(field.Name, field);
            var saved = new Dictionary<string, Vector4>(fields.Count, StringComparer.Ordinal);
            if (!Read(FloatsSectionName) || !Read(ColorsSectionName) || !Read(IntsSectionName) || !Read(TexEnvsSectionName))
                return false;
            var result = new List<ParameterValue>(fields.Count);
            foreach (var f in fields)
            {
                bool color = f.Kind == ParameterKind.Color;
                if (!saved.TryGetValue(f.Name, out var raw))
                {
                    int index = material.shader.FindPropertyIndex(f.Name);
                    raw = color ? material.shader.GetPropertyDefaultVectorValue(index) :
                        new Vector4(material.shader.GetPropertyDefaultFloatValue(index), 0, 0, 0);
                }
                Vector4 value = raw;
                if (color)
                {
                    Color original = raw;
                    Color effective = material.GetColor(f.Name);
                    if (!effective.Equals(original) && !effective.Equals(original.linear.gamma)) return false;
                    if (!f.Hdr || f.Gamma) value = original.linear;
                    if (float.IsNaN(value.w) || float.IsInfinity(value.w)) return false;
                }
                else
                {
                    if (f.Gamma) value.x = Mathf.GammaToLinearSpace(raw.x);
                    float effective = material.GetFloat(f.Name);
                    if (effective != raw.x && (!f.Gamma || effective != Mathf.LinearToGammaSpace(value.x))) return false;
                    if (f.Kind == ParameterKind.Gain && value.x != 0 && value.x != 1) return false;
                }
                for (int i = 0; i < (color ? 3 : 1); i++)
                    if (!(raw[i] >= f.Min && raw[i] <= f.Max && value[i] >= f.Min && value[i] <= f.Max) ||
                        BitConverter.SingleToInt32Bits(raw[i]) == int.MinValue) return false;
                result.Add(new ParameterValue(f, value, raw));
            }
            values = result.AsReadOnly();
            return true;

            bool Read(string section)
            {
                var entries = serialized.FindProperty(SavedPropertiesPath + "." + section);
                int count = entries?.arraySize ?? 0;
                if (count == 0) return true;
                using var cursor = entries.GetArrayElementAtIndex(0);
                for (int i = 0; i < count; i++)
                {
                    if (i != 0 && !cursor.Next(false) || !cursor.Next(true) || cursor.name != "first") return false;
                    var name = ReadSavedName(cursor);
                    if (!cursor.Next(false) || cursor.name != "second") return false;
                    if (!wanted.TryGetValue(name, out var f)) continue;
                    if (saved.ContainsKey(name)) return false;
                    if (f.Kind == ParameterKind.Color && section == ColorsSectionName) saved.Add(name, cursor.colorValue);
                    else if (f.Kind != ParameterKind.Color && section == FloatsSectionName)
                        saved.Add(name, new Vector4(cursor.floatValue, 0, 0, 0));
                    else return false;
                }
                return true;
            }
        }

        // GetColor returns a linear -> gamma round trip, not the saved
        // value used by the key. Never measure a second round trip instead.
        internal static bool TrySavedColor(Material material, string property, out Color color)
        {
            color = default;
            using var serialized = new SerializedObject(material);
            var entries = serialized.FindProperty(SavedPropertiesPath + "." + ColorsSectionName);
            if (entries == null) return false;
            bool found = false;
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                if (SavedNameOf(entry) != property) continue;
                if (found) return false;
                color = entry.FindPropertyRelative("second").colorValue;
                found = true;
            }
            return found && material.GetColor(property).Equals(color.linear.gamma);
        }

        // A shader swap may expose a saved value not declared by the
        // active shader. The reviewed fallback defaults select UV0.
        internal static bool UsesDefaultUv(Material material, string selector)
        {
            if (material.HasProperty(selector))
            {
                if (material.HasInteger(selector)) return material.GetInteger(selector) == 0;
                return material.HasFloat(selector) && material.GetFloat(selector) == 0;
            }
            using var serialized = new SerializedObject(material);
            return Zero(FloatsSectionName) && Zero(IntsSectionName);

            bool Zero(string section)
            {
                var entries = serialized.FindProperty(SavedPropertiesPath + "." + section);
                if (entries == null) return false;
                for (int i = 0; i < entries.arraySize; i++)
                {
                    var pair = entries.GetArrayElementAtIndex(i);
                    if (SavedNameOf(pair) != selector) continue;
                    var value = pair.FindPropertyRelative("second");
                    if (section == IntsSectionName ? value.intValue != 0 : value.floatValue != 0) return false;
                }
                return true;
            }
        }

        // Equal bindings alone are insufficient for a relocated UV: even
        // an inert shader input can still sample UV0 in the fallback.
        internal static string UnmappedFallback(AtlasUseOutcome slot, SurfaceImages images = null)
        {
            var material = slot.Material;
            foreach (string name in FallbackPropertyNames)
                if (material.HasTexture(name) && material.GetTexture(name) != null && !Mapped(name)) return name;
            using var serialized = new SerializedObject(material);
            var entries = serialized.FindProperty(SavedPropertiesPath + "." + TexEnvsSectionName);
            if (entries == null) return "unknown saved texture bindings";
            for (int i = 0; i < entries.arraySize; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                var name = SavedNameOf(entry);
                if (FallbackPropertyNames.Contains(name) && !Mapped(name) &&
                    entry.FindPropertyRelative("second.m_Texture").objectReferenceValue != null) return name;
            }
            if (slot.Renderer.HasPropertyBlock())
            {
                var block = new MaterialPropertyBlock();
                slot.Renderer.GetPropertyBlock(block);
                foreach (string name in FallbackPropertyNames) if (block.HasTexture(name)) return name;
                slot.Renderer.GetPropertyBlock(block, slot.SlotIndex);
                foreach (string name in FallbackPropertyNames) if (block.HasTexture(name)) return name;
            }
            return null;

            bool Mapped(string name)
            {
                if (name == "_MainTex") return true;
                if (images?.Find(slot.Use.CaptureOrder, name)?.Mode == SurfaceImageMode.Routed) return true;
                foreach (var property in slot.Use.PageAliasProperties) if (name == property) return true;
                foreach (var companion in slot.Use.Companions) if (name == companion.Property) return true;
                return false;
            }
        }

        /// <summary>
        /// The saved property name of one array element. Unity
        /// stores the pair name either as a plain string under
        /// <c>first</c> or as <c>first.name</c> in the struct
        /// shape. An element without a readable name refuses
        /// the walk, because an unknown shape may hold a live
        /// value.
        /// </summary>
        private static string SavedNameOf(
            SerializedProperty element)
        {
            using var first = element.FindPropertyRelative("first");
            if (first == null)
                throw new InvalidOperationException("Missing saved material property name at " + element.propertyPath);
            return ReadSavedName(first);
        }

        private static string ReadSavedName(SerializedProperty first)
        {
            string name = null;
            if (first.propertyType == SerializedPropertyType.String)
            {
                name = first.stringValue;
            }
            else
            {
                using var inner = first.FindPropertyRelative("name");
                if (inner != null &&
                    inner.propertyType ==
                        SerializedPropertyType.String)
                {
                    name = inner.stringValue;
                }
            }

            if (name == null)
            {
                throw new InvalidOperationException(
                    "The material key walk met a saved property " +
                    "element without a readable name at " +
                    first.propertyPath + ".");
            }

            return name;
        }

        private void AppendPath(SerializedProperty property)
        {
            builder.Append(property.propertyPath).Append('=');
        }

        private static string Bits(float value)
        {
            return BitConverter.SingleToInt32Bits(value)
                .ToString("X8");
        }
    }
}
