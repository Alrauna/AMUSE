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
    /// The digest is the SHA-256 of the source shader name and every
    /// text: the shader text with its name left empty, then each
    /// include in ordinal file name order. The digest is part of the
    /// name, so the name itself cannot be part of the hashed text.
    /// Equal inputs give an equal digest, an equal name and one shared
    /// shader.
    /// </para>
    /// <para>
    /// The name is <see cref="ShaderNamePrefix"/>, the digest, a slash
    /// and the source shader name with each <c>lilToon</c> replaced by
    /// <c>Toon</c>. lilToon shaders carry no <c>VRCFallback</c> tag,
    /// so VRChat derives the fallback of an untagged material from the
    /// words of its shader name (<see cref="FallbackNameWords"/>). The
    /// part AMUSE adds spells none of those words, so the generated
    /// name keeps the fallback of the source name. lilToon's own build
    /// step scans every shader whose name holds <c>lilToon</c>, so the
    /// name leaves that word out. A <c>VRCFallback</c> tag on the
    /// source material is a material tag, and the generated material
    /// copies it. See the entry "Generated shader names keep the
    /// fallback words" in <c>docs/decisions.md</c>.
    /// </para>
    /// </summary>
    internal sealed class MergeShaderSource
    {
        /// <summary>The name prefix of every generated merge shader.</summary>
        internal const string ShaderNamePrefix = "Hidden/AMUSE/Merged/";

        /// <summary>
        /// The words that VRChat's fallback searches in a shader name
        /// when a material carries no <c>VRCFallback</c> tag. Pinned
        /// from "Shader Fallback System" on creators.vrchat.com
        /// (https://creators.vrchat.com/avatars/shader-fallback-system),
        /// section "Fallback Shader Name Searches". That page matches
        /// with case. AMUSE checks without case, so a change of case on
        /// VRChat's side cannot add a match.
        /// </summary>
        internal static readonly IReadOnlyList<string> FallbackNameWords =
            new ReadOnlyCollection<string>(new[]
            {
                "Unlit",
                "VertexLit",
                "Toon",
                "Outline",
                "Transparent",
                "Fade",
                "Cutout",
                "Particle",
                "Sprite",
                "MatCap",
            });

        /// <summary>
        /// The first line of a shader text template: the shader name
        /// without its digest and its source name.
        /// </summary>
        internal const string TemplateNameLine =
            "Shader \"" + ShaderNamePrefix + "\"";

        /// <summary>The word lilToon's build step scans shader names for.</summary>
        private const string LilToonWord = "lilToon";

        /// <summary>
        /// Builds a source from a shader text whose first line is
        /// <see cref="TemplateNameLine"/>, from its includes and from
        /// the name of the source shader whose fallback it keeps. An
        /// include name is a plain file name, so every text sits in
        /// one folder.
        /// </summary>
        internal MergeShaderSource(
            string shaderTextTemplate,
            IReadOnlyDictionary<string, string> includes,
            string sourceShaderName)
        {
            if (shaderTextTemplate == null)
            {
                throw new ArgumentNullException(nameof(shaderTextTemplate));
            }

            if (includes == null)
            {
                throw new ArgumentNullException(nameof(includes));
            }

            if (string.IsNullOrEmpty(sourceShaderName) ||
                sourceShaderName.IndexOf('"') >= 0)
            {
                throw new ArgumentException(
                    "A merge shader keeps the name of a source shader.",
                    nameof(sourceShaderName));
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
            Digest = DigestOf(shaderTextTemplate, copy, sourceShaderName);
            var addedPart = ShaderNamePrefix + Digest + "/";
            var sourcePart = sourceShaderName.Replace(LilToonWord, "Toon");
            if (SpellsFallbackWord(addedPart) ||
                sourcePart.IndexOf(LilToonWord, StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException(
                    "The generated name '" + addedPart + sourcePart +
                    "' would change the fallback of its source.");
            }

            ShaderName = addedPart + sourcePart;
            ShaderText = "Shader \"" + ShaderName + "\"" +
                shaderTextTemplate.Substring(TemplateNameLine.Length);
        }

        /// <summary>
        /// The shader name: <c>Hidden/AMUSE/Merged/</c>, the digest, a
        /// slash and the source shader name with <c>lilToon</c>
        /// replaced by <c>Toon</c>.
        /// </summary>
        internal string ShaderName { get; }

        /// <summary>The text of the shader file.</summary>
        internal string ShaderText { get; }

        /// <summary>Each include file name with its text, in ordinal name order.</summary>
        internal IReadOnlyDictionary<string, string> Includes { get; }

        /// <summary>The SHA-256 of the source name and every text, in decimal digits.</summary>
        internal string Digest { get; }

        private static bool SpellsFallbackWord(string text)
        {
            foreach (var word in FallbackNameWords)
            {
                if (text.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static string DigestOf(
            string shaderTextTemplate,
            SortedDictionary<string, string> includes,
            string sourceShaderName)
        {
            var builder = new StringBuilder();
            Append(builder, sourceShaderName);
            Append(builder, shaderTextTemplate);
            foreach (var include in includes)
            {
                Append(builder, include.Key);
                Append(builder, include.Value);
            }

            using (var sha = SHA256.Create())
            {
                return EncodeDigest(sha.ComputeHash(
                    new UTF8Encoding(false).GetBytes(builder.ToString())));
            }
        }

        /// <summary>
        /// The text form of a SHA-256 hash in a shader name: each run
        /// of eight bytes as one number of 20 decimal digits. Digits
        /// spell no word, so no fallback word can appear by chance.
        /// </summary>
        internal static string EncodeDigest(byte[] hash)
        {
            if (hash == null || hash.Length % 8 != 0)
            {
                throw new ArgumentException(
                    "A digest hash has a multiple of eight bytes.",
                    nameof(hash));
            }

            var digits = new StringBuilder(hash.Length / 8 * 20);
            for (var start = 0; start < hash.Length; start += 8)
            {
                ulong value = 0;
                for (var index = start; index < start + 8; index++)
                {
                    value = (value << 8) | hash[index];
                }

                digits.Append(value.ToString(
                    "D20", System.Globalization.CultureInfo.InvariantCulture));
            }

            return digits.ToString();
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
