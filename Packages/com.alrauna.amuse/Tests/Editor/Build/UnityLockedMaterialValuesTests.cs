using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The live material view of a locked clone. The tests here read a
    /// material of the installed bundled 9.3 shader through the
    /// production reader and the production consistency check. They
    /// read the vendor condition text at run time and commit none of
    /// it.
    /// </summary>
    public sealed class UnityLockedMaterialValuesTests
    {
        private const string ConditionDetail =
            "A removed condition block does not hold on the material.";

        private const string Dithering = "_AlphaDithering";

        private const string DitheringCondition =
            Dithering + "==0 && isNotAnimated(" + Dithering + ")";

        // --- Falsifier 1: an Animated tag that is not a whole number reads as not animated. ---
        // Thry 2.74.4 counts a property as animated whenever its tag is
        // present and not exactly "0" (ShaderOptimizer.cs:703-706). Its
        // own legacy upgrade writes any nonzero float as text, such as
        // "0.5". For the real bundled 9.3 condition
        // "X==0 && isNotAnimated(X)" with X at 0 and one of these tags,
        // the vendor reads the condition false and keeps the block. A
        // zero-and-zero record checks the condition strict, so the
        // clone must refuse. A wrong implementation that reads only
        // whole numbers takes "true", "0.5" and "1.0" as not animated,
        // and takes "00" and "-0" as the number 0. It holds the
        // condition and accepts a pair that the vendor kept.
        [TestCase("true")]
        [TestCase("0.5")]
        [TestCase("1.0")]
        [TestCase("00")]
        [TestCase("-0")]
        public void ATagThatIsPresentAndNotExactlyZeroFailsTheStrictCondition(string tag)
        {
            var detail = CheckDitheringPair(tag);

            Assert.That(detail, Is.EqualTo(ConditionDetail),
                "the vendor counts the tag " + tag + " as animated");
        }

        // Guard: a whole number other than 0 stays animated.
        [Test]
        public void AWholeNumberTagFailsTheStrictCondition()
        {
            var detail = CheckDitheringPair("1");

            Assert.That(detail, Is.EqualTo(ConditionDetail),
                "the vendor counts the tag 1 as animated");
        }

        // No-op guard of Falsifier 1: the tag "0" is not animated, so
        // the condition holds and the same pair passes the check. The
        // fixture reaches the condition check.
        [Test]
        public void TheTagZeroHoldsTheStrictCondition()
        {
            var detail = CheckDitheringPair("0");

            Assert.That(detail, Is.Null,
                detail ?? "the vendor counts the tag 0 as not animated");
        }

        // Guard: an absent tag is not animated, so the condition holds.
        [Test]
        public void AnAbsentTagHoldsTheStrictCondition()
        {
            var detail = CheckDitheringPair(null);

            Assert.That(detail, Is.Null,
                detail ?? "the vendor counts an absent tag as not animated");
        }

        /// <summary>
        /// Checks one strict zero-and-zero record of the real bundled 9.3
        /// dithering condition against a material of the installed
        /// shader. The material holds the property at 0 and carries the
        /// given Animated tag, or no tag for null.
        /// </summary>
        private static string CheckDitheringPair(string tag)
        {
            var row = BundledMainRow();
            Assert.That(
                InstalledConditions(row),
                Has.Member(DitheringCondition),
                "fixture precondition: the installed file holds the condition");

            var properties = new[]
            {
                new LockedSourceProperty(
                    Dithering, ShaderPropertyType.Float, false, false, 0f),
            };
            var source = new AlignedLockedSource(
                PoiyomiLockEra.Bundled9364,
                PoiyomiShaderGeneration.V93,
                null,
                new Dictionary<string, LockedPropertyState>
                {
                    { Dithering, LockedPropertyState.Live },
                },
                new Dictionary<string, string>(),
                new Dictionary<string, string>(),
                new Dictionary<string, int>(),
                new Dictionary<string, string>(),
                new IReadOnlyList<string>[] { new[] { "OPTIMIZER_ENABLED" } },
                new[]
                {
                    new LockedBlockRecord(
                        LockedBlockKind.Ifex,
                        LockedBlockOutcome.Removed,
                        DitheringCondition,
                        true,
                        10),
                },
                "");

            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(row.AssetGuid));
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed shader loads");
            var material = new Material(shader);
            try
            {
                material.SetFloat(Dithering, 0f);
                if (tag != null)
                {
                    material.SetOverrideTag(Dithering + "Animated", tag);
                }

                return LockedSourceReproduction.CheckConsistency(
                    source, properties, new UnityLockedMaterialValues(material));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        private static PoiyomiAdmittedSource BundledMainRow()
        {
            return PoiyomiSourceAttestation.AdmittedSources().Single(
                row => row.ShaderName ==
                    ".poiyomi/Old Versions/9.3/Poiyomi Toon");
        }

        // Reads every ifex condition of the installed bundled file after
        // its attested digest matches.
        private static IEnumerable<string> InstalledConditions(
            PoiyomiAdmittedSource row)
        {
            var path = AssetDatabase.GUIDToAssetPath(row.AssetGuid);
            Assert.That(path, Is.Not.Empty,
                "fixture precondition: the row must resolve by its GUID");
            var text = File.ReadAllText(path, Encoding.UTF8);
            Assert.That(
                NormalizedSourceHash.Compute(text),
                Is.EqualTo(row.NormalizedSourceHash),
                "fixture precondition: the installed file must hold the" +
                " bytes that the row attests");

            return text.Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("//ifex ", StringComparison.Ordinal))
                .Select(line => line.Substring(6).TrimStart())
                .ToList();
        }
    }
}
