using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Research.Census;
using Alrauna.Amuse.Research.Collection;
using NUnit.Framework;

namespace Alrauna.Amuse.Research.Tests.Editor.Collection
{
    /// <summary>
    /// Drift detection for the census vocabulary. Every mirror in
    /// CensusCategories is a snapshot of AMUSE's own enums; these tests are the
    /// half of the snapshot contract that watches AMUSE rather than the census,
    /// and they are the reason a new AMUSE value fails loudly in CI instead of
    /// being miscounted in a private run.
    /// </summary>
    public sealed class CensusVocabularyTests
    {
        [Test]
        public void FriendGrantsExposeAmuseInternalsToBothResearchAssemblies()
        {
            // Naming RendererAnalysisRefusal here proves the grant to the test
            // assembly; this file would not compile without it. CensusVocabulary
            // names the same internal enum in its own signature, so it could not
            // compile without the grant to the collector assembly. Asserted as
            // behaviour rather than assumed: if either grant is missing, every
            // later collector test fails for a reason that looks unrelated.
            Assert.That(
                CensusVocabulary.ToCensus(RendererAnalysisRefusal.None),
                Is.EqualTo(RendererRefusal.None));
        }

        [Test]
        public void RendererRefusalMirrorsAmuse()
        {
            // The census mirror is a snapshot, not a live view: it retains
            // retired AMUSE names so recorded census data keeps its category.
            // The effective-state design removed MaterialPropertyOverridesPresent
            // from AMUSE on 2026-09-14. The vendor lock handover orphaned
            // LockedPoiyomiThryUnattested on 2026-09-24, so the mirror
            // contract is now one-directional: every AMUSE refusal keeps its
            // same-named census mirror, and the snapshot may hold retired
            // names beyond that set.
            var amuseNames = System.Enum.GetNames(
                typeof(RendererAnalysisRefusal));
            var censusNames = System.Enum.GetNames(typeof(RendererRefusal));
            foreach (var name in amuseNames)
            {
                Assert.That(
                    censusNames, Does.Contain(name),
                    "AMUSE refusal '" + name + "' has no census mirror.");
            }

            Assert.That(
                censusNames, Does.Contain("MaterialPropertyOverridesPresent"),
                "The retired category stays in the snapshot so recorded " +
                "census data keeps its category.");

            Assert.That(
                censusNames, Does.Contain("LockedPoiyomiThryUnattested"),
                "The retired category stays in the snapshot so recorded " +
                "census data keeps its category.");
        }

        [Test]
        public void AlphaResolutionFailureMirrorsAmuse()
        {
            CollectionAssert.AreEquivalent(
                System.Enum.GetNames(typeof(AlphaResolutionFailure)),
                System.Enum.GetNames(
                    typeof(Alrauna.Amuse.Editor.Core.Analysis
                        .AlphaResolutionFailure)));
        }

        [Test]
        public void SeparationDispositionMirrorsAmuse()
        {
            CollectionAssert.AreEquivalent(
                System.Enum.GetNames(typeof(SeparationDisposition)),
                System.Enum.GetNames(
                    typeof(Alrauna.Amuse.Editor.Core.Analysis
                        .SubmeshSeparationDisposition)));
        }

        [Test]
        public void EveryAmuseRefusalMapsToTheSameCensusName()
        {
            // Exhaustiveness with identity. RendererRefusal is a one-to-one
            // mirror, so a mapping is only correct if it lands on the member of
            // the same name: this catches an unmapped value (ToCensus throws,
            // failing here) and a misdirected one (a refusal quietly counted as
            // a different category) alike, which a count or set comparison
            // cannot.
            //
            // No AMUSE refusal is intentionally excluded from the census today.
            // If one ever is, it belongs here as its own named exception with
            // its own reason - never as a catch-all arm, which would restore
            // exactly the silent drift this test exists to prevent.
            foreach (RendererAnalysisRefusal value in System.Enum.GetValues(
                         typeof(RendererAnalysisRefusal)))
            {
                Assert.That(
                    CensusVocabulary.ToCensus(value).ToString(),
                    Is.EqualTo(value.ToString()),
                    "Unmapped or misdirected AMUSE refusal: " + value);
            }
        }

        [Test]
        public void EveryAmuseAlphaFailureMaps()
        {
            // Exhaustiveness, checked by driving every value through the
            // mapping. A missing arm throws rather than guessing, so a gap
            // surfaces here rather than as a miscategorized census row.
            foreach (Alrauna.Amuse.Editor.Core.Analysis.AlphaResolutionFailure value
                     in System.Enum.GetValues(
                         typeof(Alrauna.Amuse.Editor.Core.Analysis
                             .AlphaResolutionFailure)))
            {
                Assert.That(
                    System.Enum.IsDefined(
                        typeof(AlphaResolutionFailure),
                        CensusVocabulary.ToCensus(value)),
                    Is.True,
                    "Unmapped: " + value);
            }
        }

        [Test]
        public void EveryAmuseDispositionMaps()
        {
            foreach (Alrauna.Amuse.Editor.Core.Analysis.SubmeshSeparationDisposition
                         value in System.Enum.GetValues(
                             typeof(Alrauna.Amuse.Editor.Core.Analysis
                                 .SubmeshSeparationDisposition)))
            {
                Assert.That(
                    System.Enum.IsDefined(
                        typeof(SeparationDisposition),
                        CensusVocabulary.ToCensus(value)),
                    Is.True,
                    "Unmapped: " + value);
            }
        }

        [Test]
        public void UnattestedMaterialHasNoShaderFamily()
        {
            var material = new UnityEngine.Material(
                UnityEngine.Shader.Find("Standard"));
            try
            {
                Assert.That(
                    new CensusShaderFamily().Of(material),
                    Is.EqualTo(ShaderFamilyAttestation.None));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        [Test]
        public void NullMaterialHasNoShaderFamily()
        {
            // An empty material slot is an ordinary observation, not an error.
            Assert.That(
                new CensusShaderFamily().Of(null),
                Is.EqualTo(ShaderFamilyAttestation.None));
        }

        [Test]
        public void BorrowingThePoiyomiNameDoesNotAttestAnUnknownShader()
        {
            var shader = UnityEditor.ShaderUtil.CreateShaderAsset(
                "Shader \".poiyomi/Poiyomi Toon\" { SubShader { Pass { } } }");
            var material = new UnityEngine.Material(shader);
            try
            {
                Assert.That(shader.name, Is.EqualTo(".poiyomi/Poiyomi Toon"));
                Assert.That(new CensusShaderFamily().Of(material),
                    Is.EqualTo(ShaderFamilyAttestation.None));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(material);
                UnityEngine.Object.DestroyImmediate(shader);
            }
        }

        [Test]
        public void AmuseDeclaresNoShaderFrontendTheCensusDoesNotMeasure()
        {
            // The census names Poiyomi and lilToon directly in its attestation
            // trial; production depends on no naming convention. This is the
            // other half of that bargain: pin every namespace, even when
            // another frontend (V100) measures the same family (Poiyomi).
            // A new namespace must trigger an explicit coverage decision.
            //
            // Blind spot, recorded rather than hidden: a frontend added inside
            // an existing vendor namespace creates no new namespace and would
            // not fail this test.
            var namespaces = new System.Collections.Generic.SortedSet<string>(
                System.StringComparer.Ordinal);
            // Include every AMUSE assembly, not just the host or the two
            // measured families. A new family can ship in its own assembly.
            foreach (var assembly in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!assembly.GetName().Name.StartsWith(
                        "Alrauna.Amuse.", System.StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var type in assembly.GetTypes())
                {
                    if (type.Namespace != null && type.Namespace.StartsWith(
                            "Alrauna.Amuse.Editor.Semantics.",
                            System.StringComparison.Ordinal))
                    {
                        namespaces.Add(type.Namespace);
                    }
                }
            }

            CollectionAssert.AreEqual(
                new[]
                {
                    "Alrauna.Amuse.Editor.Semantics.LilToon",
                    "Alrauna.Amuse.Editor.Semantics.Poiyomi",
                    "Alrauna.Amuse.Editor.Semantics.Poiyomi.V100",
                },
                namespaces);
        }
    }
}
