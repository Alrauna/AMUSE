using System;
using System.Collections.Generic;
using System.Text;
using Alrauna.Amuse.Editor.Semantics;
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
            new HashSet<string>(Semantics.VRChatFallbackProperties.Names);

        private readonly ISet<string> skippedTextureProperties;
        private readonly ISet<string> deadProperties;
        private readonly AtlasLiveValueModel liveValues;
        private readonly bool skipStaleSavedNames;
        private readonly bool keepInvalidKeywords;
        private readonly HashSet<string> shaderPropertyNames =
            new HashSet<string>();
        private readonly StringBuilder builder =
            new StringBuilder(4096);

        internal MaterialKeyWalker(
            ISet<string> skippedTextureProperties,
            ISet<string> deadProperties,
            AtlasLiveValueModel liveValues,
            bool skipStaleSavedNames,
            bool keepInvalidKeywords)
        {
            this.skippedTextureProperties = skippedTextureProperties;
            this.deadProperties = deadProperties;
            this.liveValues = liveValues;
            this.skipStaleSavedNames = skipStaleSavedNames;
            this.keepInvalidKeywords = keepInvalidKeywords;
        }

        internal string Walk(Material material)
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
            AppendSavedProperties(serialized);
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
            SerializedObject serialized)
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

            AppendNamedSection(texEnvs, "t:", TexEnvValueOf, true);
            AppendNamedSection(ints, "i:", IntValueOf, false);
            AppendNamedSection(floats, "f:", FloatValueOf, false);
            AppendNamedSection(colors, "c:", ColorValueOf, false);
        }

        /// <summary>
        /// Appends one saved section by name. The walk drops a
        /// dead family value, a stale saved name, and a fallback
        /// texture entry that holds no texture. A stale name is
        /// one that the row does not declare, that no reviewed
        /// uniform list declares, and that no VRChat fallback
        /// shader reads. Such a value cannot reach a shader.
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

            var tokens = new List<(string Name, string Value)>();
            for (var index = 0; index < array.arraySize; index++)
            {
                var element = array.GetArrayElementAtIndex(index);
                var name = SavedNameOf(element);
                if (deadProperties.Contains(name))
                {
                    continue;
                }

                if (skipStaleSavedNames && IsStaleSavedName(name))
                {
                    continue;
                }

                if (texEnvSection && HoldsNoFallbackTexture(name, element))
                {
                    continue;
                }

                tokens.Add((name, formatValue(name, element)));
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

        private bool IsStaleSavedName(string name)
        {
            return !shaderPropertyNames.Contains(name) &&
                   !liveValues.Declares(name) &&
                   !FallbackPropertyNames.Contains(name);
        }

        /// <summary>
        /// Whether the entry names a fallback texture property
        /// and holds no texture. A missing entry and a null entry
        /// are the same material state, so the pair adds no
        /// token. The rule needs a model, because only a
        /// reviewed row knows the fallback names.
        /// </summary>
        private bool HoldsNoFallbackTexture(
            string name, SerializedProperty element)
        {
            if (liveValues == null ||
                !FallbackPropertyNames.Contains(name))
            {
                return false;
            }

            var texture = element
                .FindPropertyRelative("second")
                .FindPropertyRelative("m_Texture")
                .objectReferenceValue;
            return texture == null;
        }

        private string TexEnvValueOf(
            string name, SerializedProperty element)
        {
            var second = element.FindPropertyRelative("second");
            var texture = second
                .FindPropertyRelative("m_Texture")
                .objectReferenceValue;
            var scale = second
                .FindPropertyRelative("m_Scale").vector2Value;
            var offset = second
                .FindPropertyRelative("m_Offset").vector2Value;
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
            if (skippedTextureProperties.Contains(name))
            {
                return "member";
            }

            return texture == null
                ? "null"
                : "o" + texture.GetInstanceID();
        }

        private static string IntValueOf(
            string name, SerializedProperty element)
        {
            return element.FindPropertyRelative("second")
                .intValue.ToString();
        }

        private static string FloatValueOf(
            string name, SerializedProperty element)
        {
            return Bits(element.FindPropertyRelative("second")
                .floatValue);
        }

        private static string ColorValueOf(
            string name, SerializedProperty element)
        {
            var color = element.FindPropertyRelative("second")
                .colorValue;
            return Bits(color.r) + "," + Bits(color.g) + "," +
                   Bits(color.b) + "," + Bits(color.a);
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
            var first = element.FindPropertyRelative("first");
            string name = null;
            if (first != null &&
                first.propertyType ==
                    SerializedPropertyType.String)
            {
                name = first.stringValue;
            }
            else if (first != null)
            {
                var inner = first.FindPropertyRelative("name");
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
                    element.propertyPath + ".");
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
