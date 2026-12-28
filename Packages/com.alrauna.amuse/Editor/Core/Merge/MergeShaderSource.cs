using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    internal sealed class MergeShaderSource
    {
        internal const string ShaderNamePrefix = "Hidden/AMUSE/Merged/";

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

        internal const string TemplateNameLine =
            "Shader \"" + ShaderNamePrefix + "\"";

        private const string LilToonWord = "lilToon";

        internal MergeShaderSource(
            string shaderTextTemplate,
            IReadOnlyDictionary<string, string> includes,
            string sourceShaderName, IEnumerable<string> frozenKeywords = null)
        {
            FrozenKeywords = frozenKeywords == null ? Array.Empty<string>() :
                (IReadOnlyList<string>)new List<string>(frozenKeywords).AsReadOnly();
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

        internal string ShaderName { get; }

        internal string ShaderText { get; }

        internal IReadOnlyDictionary<string, string> Includes { get; }

        internal string Digest { get; }
        internal IReadOnlyList<string> FrozenKeywords { get; }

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

        private static void Append(StringBuilder builder, string text)
        {
            builder.Append(text.Length).Append(':').Append(text).Append('\n');
        }
    }
}
