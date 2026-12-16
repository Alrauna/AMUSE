using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;

namespace Alrauna.Amuse.Editor.Semantics
{
    /// <summary>
    /// The texts of one generated merge shader: the shader file and the
    /// include files it names by file name. Spec section 6.5.
    /// <para>
    /// The digest is the lowercase hex SHA-256 of every text: the
    /// shader text with its name left empty, then each include in
    /// ordinal file name order. The digest names the shader, so the
    /// name itself cannot be part of the hashed text. Equal texts give
    /// an equal digest, an equal name and one shared shader.
    /// </para>
    /// </summary>
    internal sealed class MergeShaderSource
    {
        /// <summary>The name prefix of every generated merge shader.</summary>
        internal const string ShaderNamePrefix = "Hidden/AMUSE/Merged/";

        /// <summary>
        /// The first line of a shader text template: the shader name
        /// without its digest.
        /// </summary>
        internal const string TemplateNameLine =
            "Shader \"" + ShaderNamePrefix + "\"";

        /// <summary>
        /// Builds a source from a shader text whose first line is
        /// <see cref="TemplateNameLine"/> and from its includes. An
        /// include name is a plain file name, so every text sits in
        /// one folder.
        /// </summary>
        internal MergeShaderSource(
            string shaderTextTemplate,
            IReadOnlyDictionary<string, string> includes)
        {
            if (shaderTextTemplate == null)
            {
                throw new ArgumentNullException(nameof(shaderTextTemplate));
            }

            if (includes == null)
            {
                throw new ArgumentNullException(nameof(includes));
            }

            if (!shaderTextTemplate.StartsWith(
                    TemplateNameLine + "\n", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    "A merge shader template starts with the line " +
                    TemplateNameLine + ".",
                    nameof(shaderTextTemplate));
            }

            var copy = new SortedDictionary<string, string>(
                StringComparer.Ordinal);
            foreach (var include in includes)
            {
                if (string.IsNullOrEmpty(include.Key) ||
                    include.Key.IndexOfAny(new[] { '/', '\\', '"' }) >= 0 ||
                    include.Value == null)
                {
                    throw new ArgumentException(
                        "A merge shader include is a plain file name " +
                        "with a text.",
                        nameof(includes));
                }

                copy.Add(include.Key, include.Value);
            }

            Includes = new ReadOnlyDictionary<string, string>(copy);
            Digest = DigestOf(shaderTextTemplate, copy);
            ShaderName = ShaderNamePrefix + Digest;
            ShaderText = "Shader \"" + ShaderName + "\"" +
                shaderTextTemplate.Substring(TemplateNameLine.Length);
        }

        /// <summary>The shader name, <c>Hidden/AMUSE/Merged/</c> and the digest.</summary>
        internal string ShaderName { get; }

        /// <summary>The text of the shader file.</summary>
        internal string ShaderText { get; }

        /// <summary>Each include file name with its text, in ordinal name order.</summary>
        internal IReadOnlyDictionary<string, string> Includes { get; }

        /// <summary>The lowercase hex SHA-256 of every text.</summary>
        internal string Digest { get; }

        private static string DigestOf(
            string shaderTextTemplate,
            SortedDictionary<string, string> includes)
        {
            var builder = new StringBuilder();
            Append(builder, shaderTextTemplate);
            foreach (var include in includes)
            {
                Append(builder, include.Key);
                Append(builder, include.Value);
            }

            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(
                    new UTF8Encoding(false).GetBytes(builder.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                foreach (var value in hash)
                {
                    hex.Append(value.ToString("x2"));
                }

                return hex.ToString();
            }
        }

        /// <summary>
        /// Appends one text with its length first, so no two text lists
        /// share one hashed string.
        /// </summary>
        private static void Append(StringBuilder builder, string text)
        {
            builder.Append(text.Length).Append(':').Append(text).Append('\n');
        }
    }
}
