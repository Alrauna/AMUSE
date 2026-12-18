using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Pins decision V8 (T3): consent is never persisted. The consent-
    /// owned files may not touch a persistence store or any raw
    /// persistence API. EditorPrefs and PlayerPrefs had zero uses in
    /// product Editor source as of 2026-10-19, so those tokens are
    /// banned across the whole Editor tree. The ban has two named,
    /// justified carve-outs. First, PlayModeBuildStore writes
    /// SessionState for build caching, including the declined-consent
    /// row, outside the consent-owned scope. Second, as of 2026-12-17,
    /// D4rkSettingsCapture reads EditorPrefs. Spec section 6.2 needs
    /// d4rk's global settings, Optimize in Play Mode and the default
    /// settings, and d4rk keeps them only in EditorPrefs. AMUSE reads
    /// those keys and never writes them. So in that file every
    /// EditorPrefs member must be a read from an allow list, and any
    /// other member fails. PlayerPrefs stays banned there too. The
    /// scan asserts it saw the consent-owned files and the carve-out
    /// file, so a rename or a drifted root fails instead of passing
    /// vacuously.
    /// </summary>
    public sealed class ConsentMemoryBanTests
    {
        private static readonly string[] ConsentOwnedFiles =
        {
            "VersionConsentDialog.cs",
            "AmusePlatformFinishPass.cs",
        };

        private const string ReadOnlyPrefsFile = "D4rkSettingsCapture.cs";

        private const string EditorPrefsToken = "EditorPrefs.";

        private static readonly string[] EditorPrefsReads =
        {
            "GetBool",
            "GetInt",
            "GetFloat",
            "GetString",
            "HasKey",
        };

        private static readonly string[] StoreTokens =
        {
            "SessionState.",
        };

        private static readonly string[] PrefsTokens =
        {
            EditorPrefsToken,
            "PlayerPrefs.",
        };

        private static readonly string[] RawPersistenceTokens =
        {
            "File.WriteAllText",
            "File.AppendAllText",
            "new FileStream",
        };

        [Test]
        public void ConsentOwnedFiles_NeverTouchAPersistenceStore()
        {
            var root = PackageInfo.FindForAssembly(typeof(ConsentMemoryBanTests).Assembly)
                .assetPath + "/Editor";
            var files = Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories);
            var seen = new HashSet<string>();
            var violations = new List<string>();

            foreach (var file in files)
            {
                var name = Path.GetFileName(file);
                seen.Add(name);
                var text = File.ReadAllText(file);
                var isConsentOwned = ConsentOwnedFiles.Contains(name);
                var isReadOnlyPrefs = name == ReadOnlyPrefsFile;

                foreach (var token in StoreTokens.Concat(PrefsTokens)
                             .Concat(RawPersistenceTokens))
                {
                    if (isReadOnlyPrefs && token == EditorPrefsToken)
                    {
                        violations.AddRange(EditorPrefsNonReads(name, text));
                        continue;
                    }

                    var bannedHere = isConsentOwned
                        || PrefsTokens.Contains(token);
                    if (bannedHere && text.Contains(token))
                    {
                        violations.Add(name + " -> " + token);
                    }
                }
            }

            // The no-op guard: the read-only detector passes a read and
            // reports a write, so a vacuous detector fails here.
            Assert.That(
                EditorPrefsNonReads(
                    "synthetic.cs",
                    "EditorPrefs.GetBool(key); EditorPrefs.SetBool(key, true);"),
                Is.EqualTo(new[] { "synthetic.cs -> EditorPrefs.SetBool" }),
                "the read-only detector must report a write it reads");
            Assert.That(seen, Is.SupersetOf(ConsentOwnedFiles),
                "the scan must have covered the consent-owned files, or " +
                "it proved nothing");
            Assert.That(seen, Does.Contain(ReadOnlyPrefsFile),
                "the scan must have covered the read-only carve-out file," +
                " or a renamed file escapes the full ban");
            Assert.That(violations, Is.Empty,
                "consent must never persist anywhere (decision V8)");
        }

        /// <summary>
        /// Each EditorPrefs member in the text that is not a read from
        /// the allow list, as "file -> EditorPrefs.Member".
        /// </summary>
        private static IEnumerable<string> EditorPrefsNonReads(
            string name, string text)
        {
            var found = new List<string>();
            var index = text.IndexOf(
                EditorPrefsToken, System.StringComparison.Ordinal);
            while (index >= 0)
            {
                var start = index + EditorPrefsToken.Length;
                var end = start;
                while (end < text.Length
                       && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
                {
                    end++;
                }

                var member = text.Substring(start, end - start);
                if (!EditorPrefsReads.Contains(member))
                {
                    found.Add(name + " -> " + EditorPrefsToken + member);
                }

                index = text.IndexOf(
                    EditorPrefsToken, end, System.StringComparison.Ordinal);
            }

            return found;
        }
    }
}
