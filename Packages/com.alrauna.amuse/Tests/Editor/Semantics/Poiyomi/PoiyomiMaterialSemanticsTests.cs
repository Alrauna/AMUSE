using System;
using System.Collections.Generic;
using System.IO;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    // Kept stand-in reason: the null and destroyed rows, the foreign shader
    // rows, the result contract rows, and the adversarial identity rows
    // need inputs no vendor produces, and the evidence request and
    // attestation pins read no material state. The Two Pass capture row
    // runs on the installed bundled Two Pass shader.
    public sealed class PoiyomiMaterialSemanticsTests
    {
        private readonly List<UnityEngine.Object> _created =
            new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        private Material NewMaterial(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            Assert.That(
                shader,
                Is.Not.Null,
                $"Test setup requires the built-in shader '{shaderName}'.");
            var material = new Material(shader);
            _created.Add(material);
            return material;
        }

        /// <summary>
        /// Tracks one material on the installed bundled Two Pass shader.
        /// The pinned GUID load is the only reliable resolve, because a
        /// name lookup can answer with a stand-in shader.
        /// </summary>
        private Material NewRealTwoPassMaterial()
        {
            var material = RealPoiyomiMaterial.TwoPass();
            _created.Add(material);
            return material;
        }

        [Test]
        public void AnalyzeBaseMaterial_NullMaterial_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(
                () => UnityAlphaMaterialCapture.AnalyzePoiyomi(null));
        }

        [Test]
        public void AnalyzeBaseMaterial_DestroyedMaterial_ThrowsArgumentException()
        {
            // A live C# reference to a destroyed Unity object is neither a
            // valid analyzable material nor a true null; it must be rejected
            // as a malformed argument, not analyzed.
            var material = NewMaterial("Unlit/Color");
            UnityEngine.Object.DestroyImmediate(material);
            _created.Remove(material);

            Assert.Throws<ArgumentException>(
                () => UnityAlphaMaterialCapture.AnalyzePoiyomi(material));
        }

        [Test]
        public void AnalyzeBaseMaterial_ValidNonPoiyomiShader_IsUnsupported()
        {
            var material = NewMaterial("Unlit/Color");

            var result = UnityAlphaMaterialCapture.AnalyzePoiyomi(material);

            Assert.That(result.IsSupportedMaterial, Is.False);
        }

        [Test]
        public void AnalyzeBaseMaterial_UnsupportedResult_HasUnknownAlphaAndOneMaterialDiagnostic()
        {
            var material = NewMaterial("Unlit/Color");

            var result = UnityAlphaMaterialCapture.AnalyzePoiyomi(material);

            Assert.That(result.Semantics, Is.Not.Null);
            Assert.That(result.Semantics.Alpha.IsComplete, Is.False);

            Assert.That(result.Diagnostics, Is.Not.Null);
            Assert.That(result.Diagnostics.Count, Is.EqualTo(1));
            Assert.That(
                result.Diagnostics[0].Output,
                Is.EqualTo(PoiyomiSemanticOutput.Material));
            Assert.That(
                result.Diagnostics[0].Detail,
                Is.Not.Null.And.Not.Empty);
        }

        [Test]
        public void AnalyzeBaseMaterial_Diagnostics_AreImmutableDefensiveCopy()
        {
            var material = NewMaterial("Unlit/Color");

            var result = UnityAlphaMaterialCapture.AnalyzePoiyomi(material);
            var mutableView =
                result.Diagnostics as IList<PoiyomiSemanticDiagnostic>;

            Assert.That(
                mutableView,
                Is.Not.Null,
                "Diagnostics should be a concrete read-only list for this probe.");
            Assert.Throws<NotSupportedException>(() => mutableView.Clear());
        }

        [Test]
        public void AnalyzeBaseMaterial_Result_DoesNotRetainInputMaterial()
        {
            var material = NewMaterial("Unlit/Color");

            var result = UnityAlphaMaterialCapture.AnalyzePoiyomi(material);
            UnityEngine.Object.DestroyImmediate(material);
            _created.Remove(material);

            // The result is a self-contained snapshot: destroying the source
            // material leaves every field fully readable.
            Assert.That(result.IsSupportedMaterial, Is.False);
            Assert.That(result.Diagnostics.Count, Is.EqualTo(1));
            Assert.That(
                result.Diagnostics[0].Output,
                Is.EqualTo(PoiyomiSemanticOutput.Material));
            Assert.That(result.Semantics.Alpha.IsComplete, Is.False);
        }

        [Test]
        public void FullTwoPassMaterialEvidenceRequest_ContainsAllRequiredSchemaPropertiesAndTwoPassAlphaProperties()
        {
            var request = PoiyomiMaterialSemantics.FullTwoPassMaterialEvidenceRequest;

            Assert.That(request, Is.Not.Null);
            Assert.That(request.PresenceProperties, Does.Contain("_BumpMap"));
            Assert.That(request.PresenceProperties, Does.Contain("_EmissionMap"));
            Assert.That(request.ScalarProperties, Does.Contain("_AlphaForceOpaque2"));
            Assert.That(request.ScalarProperties, Does.Contain("_ModeTwoPass"));
            Assert.That(request.ColorProperties, Does.Contain("_TwoPassColor"));
        }

        [Test]
        public void InterpretVerifiedTwoPassMaterial_CapturesSecondPassAlphaParameters()
        {
            var material = NewRealTwoPassMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            material.SetFloat("_AlphaForceOpaque2", 0f);
            material.SetColor("_TwoPassColor", new Color(1f, 1f, 1f, 0.5f));

            var singlePassResult = PoiyomiFixtureTestBase.Interpret(material);
            var twoPassResult = PoiyomiFixtureTestBase.InterpretTwoPass(material);

            Assert.That(
                singlePassResult.Semantics.Alpha.IsComplete,
                Is.True,
                "Single-pass interpretation ignores second-pass alpha inputs.");
            Assert.That(
                twoPassResult.Semantics.Alpha.IsComplete,
                Is.False,
                "Two-pass interpretation must capture second-pass alpha inputs.");
            Assert.That(
                twoPassResult.Diagnostics,
                Has.Some.Matches<PoiyomiSemanticDiagnostic>(
                    d => d.Output == PoiyomiSemanticOutput.Alpha &&
                         d.Detail.Contains("_TwoPassColor")));
        }
    }

    /// <summary>
    /// Exact source attestation: the normalized-source hash and the identity
    /// conjunction. These exercise the pure evidence logic with original short
    /// strings and constructed evidence; they never require the real Poiyomi
    /// shader in the project.
    /// </summary>
    public sealed class PoiyomiSourceAttestationTests : PoiyomiFixtureTestBase
    {
        private static string Hash(string source)
        {
            return PoiyomiSourceAttestation.ComputeNormalizedSourceHash(source);
        }

        // A digest argument of UsePin resolves to the 9.3.64 main row
        // digest. An explicit null stays null.
        private const string UsePin = "\0use-pinned-digest";

        private static PoiyomiSourceEvidence Evidence(
            string shaderName = PoiyomiMaterialSemantics.PoiyomiToonShaderName,
            bool isLocked = false,
            bool hasReadableSource = true,
            string assetGuid = PoiyomiMaterialSemantics.CanonicalShaderGuid,
            string normalizedSourceHash = UsePin,
            bool hasRequiredSchema = true)
        {
            var pinnedDigest = PoiyomiSourceAttestation
                .AdmittedSources()[0].NormalizedSourceHash;

            return new PoiyomiSourceEvidence(
                shaderName,
                isLocked,
                hasReadableSource,
                assetGuid,
                ReferenceEquals(normalizedSourceHash, UsePin)
                    ? pinnedDigest
                    : normalizedSourceHash,
                hasRequiredSchema);
        }

        [Test]
        public void NormalizedHash_IgnoresLeadingUtf8Bom()
        {
            Assert.That(Hash("﻿abc\ndef"), Is.EqualTo(Hash("abc\ndef")));
        }

        [Test]
        public void NormalizedHash_TreatsLfCrlfAndCrAsEqual()
        {
            var lf = Hash("a\nb\nc");

            Assert.That(Hash("a\r\nb\r\nc"), Is.EqualTo(lf));
            Assert.That(Hash("a\rb\rc"), Is.EqualTo(lf));
        }

        [Test]
        public void NormalizedHash_ChangesWhenOneCharacterChanges()
        {
            Assert.That(
                Hash("Poiyomi Toon"),
                Is.Not.EqualTo(Hash("Poiyomi Toom")));
        }

        [Test]
        public void NormalizedHash_IsLowercaseSha256Hex()
        {
            Assert.That(Hash("abc"), Does.Match("^[0-9a-f]{64}$"));
        }

        [Test]
        public void CachedSourceHash_ReturnsTheFirstHashWhileMtimeIsUnchanged()
        {
            EnsureSharedTempFolder();
            var path = Path.Combine(
                TempFolder,
                "hash_memo_unchanged_" + Guid.NewGuid().ToString("N") + ".shader");
            try
            {
                File.WriteAllText(path, "first source");
                // The platform stores file times with microsecond
                // precision. A fresh write time can carry finer detail.
                // Round the stamp through the same write path first. The
                // later set then restores a value the file system returns
                // unchanged.
                File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path));
                var stamp = File.GetLastWriteTimeUtc(path);
                var first = PoiyomiSourceAttestation
                    .TryReadNormalizedSourceHashCached(path, out var hash);
                Assert.That(first, Is.True);

                File.WriteAllText(path, "second source");
                File.SetLastWriteTimeUtc(path, stamp);

                var second = PoiyomiSourceAttestation
                    .TryReadNormalizedSourceHashCached(path, out var cached);
                Assert.That(second, Is.True);
                Assert.That(
                    cached,
                    Is.EqualTo(hash),
                    "an unchanged write time must reuse the memoized digest");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void CachedSourceHash_RefreshesWhenFileContentChanges()
        {
            EnsureSharedTempFolder();
            var path = Path.Combine(
                TempFolder,
                "hash_memo_refresh_" + Guid.NewGuid().ToString("N") + ".shader");
            try
            {
                File.WriteAllText(path, "first source");
                PoiyomiSourceAttestation.TryReadNormalizedSourceHashCached(
                    path, out _);

                File.WriteAllText(path, "second source");
                File.SetLastWriteTimeUtc(
                    path, File.GetLastWriteTimeUtc(path).AddSeconds(2));

                var refreshed = PoiyomiSourceAttestation
                    .TryReadNormalizedSourceHashCached(path, out var hash);
                Assert.That(refreshed, Is.True);
                Assert.That(
                    hash,
                    Is.EqualTo(PoiyomiSourceAttestation
                        .ComputeNormalizedSourceHash("second source")),
                    "a changed write time must refresh the memo");
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void CachedSourceHash_MissingFileThrows()
        {
            var path = Path.Combine(
                TempFolder,
                "hash_memo_missing_" + Guid.NewGuid().ToString("N") + ".shader");
            try
            {
                EnsureSharedTempFolder();
                Assert.Throws<FileNotFoundException>(() =>
                    PoiyomiSourceAttestation.TryReadNormalizedSourceHashCached(
                        path, out _));
            }
            finally
            {
                File.Delete(path);
            }
        }

        [Test]
        public void Identity_CanonicalUnlockedEvidence_IsSupported()
        {
            var supported = PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                Evidence(),
                out var diagnostic);

            Assert.That(supported, Is.True);
            Assert.That(diagnostic, Is.Null);
        }

        [Test]
        public void Identity_WrongShaderName_IsUnsupportedShader()
        {
            AssertUnsupported(
                Evidence(shaderName: "Standard"),
                PoiyomiSemanticDiagnosticCode.UnsupportedShader);
        }

        [Test]
        public void Identity_AlternateOfficialLookingName_IsUnsupportedShader()
        {
            // One character off the S10-admitted Two Pass name: the name
            // itself refuses before any provenance is consulted.
            AssertUnsupported(
                Evidence(shaderName: ".poiyomi/Poiyomi Toon Two Pas"),
                PoiyomiSemanticDiagnosticCode.UnsupportedShader);
        }

        [Test]
        public void Identity_TwoPassNameWithPlainProvenance_IsRefused()
        {
            // The Two Pass name is admitted, but this evidence carries the
            // plain shader's GUID and digest: the identity conjunction
            // refuses on the provenance, never falling through to the
            // plain identity.
            AssertUnsupported(
                Evidence(shaderName:
                    PoiyomiMaterialSemantics.PoiyomiTwoPassShaderName),
                PoiyomiSemanticDiagnosticCode.MissingSourceEvidence);
        }

        [Test]
        public void Identity_LockedShader_IsUnsupportedShader()
        {
            AssertUnsupported(
                Evidence(isLocked: true),
                PoiyomiSemanticDiagnosticCode.UnsupportedShader);
        }

        [Test]
        public void Identity_UnreadableSource_IsMissingSourceEvidence()
        {
            AssertUnsupported(
                Evidence(
                    hasReadableSource: false,
                    assetGuid: null,
                    normalizedSourceHash: null),
                PoiyomiSemanticDiagnosticCode.MissingSourceEvidence);
        }

        [Test]
        public void Identity_WrongGuid_IsMissingSourceEvidence()
        {
            AssertUnsupported(
                Evidence(assetGuid: "00000000000000000000000000000000"),
                PoiyomiSemanticDiagnosticCode.MissingSourceEvidence);
        }

        [Test]
        public void Identity_ModifiedSourceHash_IsModifiedShaderSource()
        {
            AssertUnsupported(
                Evidence(
                    normalizedSourceHash:
                        "0000000000000000000000000000000000000000000000000000000000000000"),
                PoiyomiSemanticDiagnosticCode.ModifiedShaderSource);
        }

        [Test]
        public void Identity_MissingRequiredSchema_IsModifiedShaderSource()
        {
            // A missing required property is contradictory source evidence,
            // not a runtime exception.
            AssertUnsupported(
                Evidence(hasRequiredSchema: false),
                PoiyomiSemanticDiagnosticCode.ModifiedShaderSource);
        }

        [TestCase(0)] // 9.3.64 main (characterization)
        [TestCase(1)] // 9.3.64 Two Pass (characterization)
        [TestCase(2)] // bundled main
        [TestCase(3)] // bundled Two Pass
        public void Identity_EveryAdmittedRowIsSupported(int rowIndex)
        {
            var row = PoiyomiSourceAttestation.AdmittedSources()[rowIndex];

            var supported = PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                Evidence(
                    shaderName: row.ShaderName,
                    assetGuid: row.AssetGuid,
                    normalizedSourceHash: row.NormalizedSourceHash),
                out var diagnostic);

            Assert.That(supported, Is.True);
            Assert.That(diagnostic, Is.Null);
        }

        // --- Falsifier 5: a digest gate that accepts any admitted digest
        // for an admitted name ---
        [Test]
        public void Identity_BundledNameWithReleaseDigest_IsModifiedShaderSource()
        {
            // The bundled main name carries the 9.3.64 main digest. A
            // digest lookup that ignores the name admits this pair.
            var releaseDigest = PoiyomiSourceAttestation
                .AdmittedSources()[0].NormalizedSourceHash;

            AssertUnsupported(
                Evidence(
                    shaderName: ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                    normalizedSourceHash: releaseDigest),
                PoiyomiSemanticDiagnosticCode.ModifiedShaderSource);
        }

        // Characterization: the reverse pairing refuses the same way.
        [Test]
        public void Identity_ReleaseNameWithBundledDigest_IsModifiedShaderSource()
        {
            var bundledDigest = PoiyomiSourceAttestation
                .AdmittedSources()[2].NormalizedSourceHash;

            AssertUnsupported(
                Evidence(normalizedSourceHash: bundledDigest),
                PoiyomiSemanticDiagnosticCode.ModifiedShaderSource);
        }

        // --- Falsifier 6: a GUID gate that accepts any admitted GUID ---
        [Test]
        public void Identity_BundledMainNameWithTwoPassGuid_IsMissingSourceEvidence()
        {
            // No admitted row pairs the bundled main name with the Two
            // Pass GUID. The GUID gate refuses before the digest gate.
            var bundledDigest = PoiyomiSourceAttestation
                .AdmittedSources()[2].NormalizedSourceHash;

            AssertUnsupported(
                Evidence(
                    shaderName: ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                    assetGuid: PoiyomiMaterialSemantics.TwoPassCanonicalShaderGuid,
                    normalizedSourceHash: bundledDigest),
                PoiyomiSemanticDiagnosticCode.MissingSourceEvidence);
        }

        [Test]
        public void AdmittedSourcesAreTheMeasuredRows()
        {
            var rows = PoiyomiSourceAttestation.AdmittedSources();

            Assert.That(
                rows.Count,
                Is.EqualTo(10),
                "A new row needs its dated measurement first.");

            for (var i = 0; i < 4; i++)
            {
                Assert.That(
                    rows[i].Generation,
                    Is.EqualTo(PoiyomiShaderGeneration.V93));
                Assert.That(rows[i].AlphaSeparationAdmitted, Is.True);
            }

            Assert.That(rows[0].ShaderName, Is.EqualTo(".poiyomi/Poiyomi Toon"));
            Assert.That(rows[0].IsTwoPass, Is.False);
            Assert.That(
                rows[0].AssetGuid,
                Is.EqualTo(PoiyomiMaterialSemantics.CanonicalShaderGuid));
            Assert.That(
                rows[0].NormalizedSourceHash,
                Is.EqualTo(
                    "31f2ff15615c5e2ac9b05fea08b6310731394d1b5a928b16048e7bde8f8b1755"));
            Assert.That(rows[0].LockedOriginalAdmitted, Is.True);

            Assert.That(
                rows[1].ShaderName,
                Is.EqualTo(".poiyomi/Poiyomi Toon Two Pass"));
            Assert.That(rows[1].IsTwoPass, Is.True);
            Assert.That(
                rows[1].AssetGuid,
                Is.EqualTo(PoiyomiMaterialSemantics.TwoPassCanonicalShaderGuid));
            Assert.That(
                rows[1].NormalizedSourceHash,
                Is.EqualTo(
                    "b1d9ecd3072d21db97001dd23f88d089996b809e4039891a05f64d2ffcd4df67"));
            Assert.That(rows[1].LockedOriginalAdmitted, Is.True);

            Assert.That(
                rows[2].ShaderName,
                Is.EqualTo(".poiyomi/Old Versions/9.3/Poiyomi Toon"));
            Assert.That(rows[2].IsTwoPass, Is.False);
            Assert.That(
                rows[2].AssetGuid,
                Is.EqualTo(PoiyomiMaterialSemantics.CanonicalShaderGuid));
            Assert.That(
                rows[2].NormalizedSourceHash,
                Is.EqualTo(
                    "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4"));
            Assert.That(
                rows[2].LockedOriginalAdmitted,
                Is.True,
                "the bundled rows admit locked originals since stage 7 " +
                "of the 2026-10-25 bundled locked original admission " +
                "design, flipped on 2026-10-30");

            Assert.That(
                rows[3].ShaderName,
                Is.EqualTo(".poiyomi/Old Versions/9.3/Poiyomi Toon Two Pass"));
            Assert.That(rows[3].IsTwoPass, Is.True);
            Assert.That(
                rows[3].AssetGuid,
                Is.EqualTo(PoiyomiMaterialSemantics.TwoPassCanonicalShaderGuid));
            Assert.That(
                rows[3].NormalizedSourceHash,
                Is.EqualTo(
                    "4fd1d8c1e35bd4e81a21c1dd6545ceb022542b67aa9996cb8341da7f3b64b65f"));
            Assert.That(
                rows[3].LockedOriginalAdmitted,
                Is.True,
                "the bundled rows admit locked originals since stage 7 " +
                "of the 2026-10-25 bundled locked original admission " +
                "design, flipped on 2026-10-30");

            // The 10.0 rows (2026-12-17 Poiyomi 10.0 row measurement,
            // docs/decisions.md "Attestation"): 10.0.29, 10.0.32 and 10.0.33.
            // All three releases admit alpha, atlas and locked originals
            // (lock reviews dated 2026-12-19 and 2026-12-28).
            var tenZero = new[]
            {
                (".poiyomi/Poiyomi Toon", false,
                    "e9f30272e2d12c945851329f504df73d",
                    "86241bb5aa720be7b281c0f9a701fbb735a753c5e50278445bf65566e1413448"),
                (".poiyomi/Poiyomi Toon Two Pass", true,
                    "997f84ffc30f9ca439a796739ced421c",
                    "c134c73a4cc2f6df9d81c3187f19dd126d712d628f074f31e22d381fe83e2f25"),
                (".poiyomi/Poiyomi Toon", false,
                    "e9f30272e2d12c945851329f504df73d",
                    "585c588c59cdd4e6f16db6b44c9c485718cbdd95f73c66fbfa4819ffcd2f883d"),
                (".poiyomi/Poiyomi Toon Two Pass", true,
                    "997f84ffc30f9ca439a796739ced421c",
                    "498eea2c86f0d4549956e2efe83067ee7401c3fc53ce32309cfa3a7a9525575d"),
                (".poiyomi/Poiyomi Toon", false,
                    "e9f30272e2d12c945851329f504df73d",
                    "6cb47305113f23266127aae7dc84b1c19a8eff625f0b8d0caf2e74242f47d542"),
                (".poiyomi/Poiyomi Toon Two Pass", true,
                    "997f84ffc30f9ca439a796739ced421c",
                    "14be21bc7370127592d7c15b65f24a795c5e0404d90fe07aefc44b7b1d94d5bb"),
            };
            for (var i = 0; i < tenZero.Length; i++)
            {
                var row = rows[4 + i];
                var (name, isTwoPass, guid, hash) = tenZero[i];
                Assert.That(row.ShaderName, Is.EqualTo(name));
                Assert.That(row.IsTwoPass, Is.EqualTo(isTwoPass));
                Assert.That(row.AssetGuid, Is.EqualTo(guid));
                Assert.That(row.NormalizedSourceHash, Is.EqualTo(hash));
                Assert.That(
                    row.Generation, Is.EqualTo(PoiyomiShaderGeneration.V100));
                Assert.That(row.AlphaSeparationAdmitted, Is.True);
                Assert.That(row.AdmitsNineThreeAlpha, Is.False);
                Assert.That(row.LockedOriginalAdmitted, Is.True);
                Assert.That(row.AtlasRouteReviewed, Is.True);
            }
        }

        [Test]
        public void RowsSharingANameShareTheTwoPassFlag()
        {
            var rows = PoiyomiSourceAttestation.AdmittedSources();

            for (var i = 0; i < rows.Count; i++)
            {
                for (var j = i + 1; j < rows.Count; j++)
                {
                    if (!string.Equals(
                        rows[i].ShaderName,
                        rows[j].ShaderName,
                        StringComparison.Ordinal))
                    {
                        continue;
                    }

                    Assert.That(
                        rows[j].IsTwoPass,
                        Is.EqualTo(rows[i].IsTwoPass),
                        "rows that share a name must share the Two Pass flag");
                }
            }
        }

        [Test]
        public void EveryRowHasAHexGuidAndAHexDigest()
        {
            var rows = PoiyomiSourceAttestation.AdmittedSources();

            for (var i = 0; i < rows.Count; i++)
            {
                Assert.That(
                    rows[i].AssetGuid,
                    Does.Match("^[0-9a-f]{32}$"),
                    $"row {i} GUID must be 32 lowercase hex characters");
                Assert.That(
                    rows[i].NormalizedSourceHash,
                    Does.Match("^[0-9a-f]{64}$"),
                    $"row {i} digest must be 64 lowercase hex characters");
            }
        }

        [TestCase(".poiyomi/Old Versions/9.3/Poiyomi Toon", false)]
        [TestCase(".poiyomi/Old Versions/9.3/Poiyomi Toon Two Pass", true)]
        [TestCase(".poiyomi/Poiyomi Toon", false)]
        [TestCase(".poiyomi/Poiyomi Toon Two Pass", true)]
        public void AdmittedNamesClassifyWithTheirTwoPassFlag(
            string name, bool expected)
        {
            var classified = PoiyomiSourceAttestation.TryClassifyShaderName(
                name,
                out var isTwoPass);

            Assert.That(classified, Is.True);
            Assert.That(isTwoPass, Is.EqualTo(expected));
        }

        [TestCase(".poiyomi/Old Versions/9.0/Poiyomi Toon")]
        [TestCase(".poiyomi/Old Versions/9.3/Poiyomi Toon World")]
        [TestCase(".poiyomi/Poiyomi Toon Two Pas")]
        [TestCase(null)]
        public void OtherNamesDoNotClassify(string name)
        {
            Assert.That(
                PoiyomiSourceAttestation.TryClassifyShaderName(name, out _),
                Is.False);
        }

        // --- Falsifier 4: a matcher that admits any known digest regardless
        // of the name ---
        [Test]
        public void MatchRequiresNameGuidAndDigestOfOneRow()
        {
            // A package update can pair a fresh name with a stale digest.
            // The match binds all three values to one row.
            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                    PoiyomiMaterialSemantics.CanonicalShaderGuid,
                    "31f2ff15615c5e2ac9b05fea08b6310731394d1b5a928b16048e7bde8f8b1755",
                    out _),
                Is.False);

            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    ".poiyomi/Poiyomi Toon",
                    PoiyomiMaterialSemantics.CanonicalShaderGuid,
                    "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4",
                    out _),
                Is.False);

            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                    PoiyomiMaterialSemantics.TwoPassCanonicalShaderGuid,
                    "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4",
                    out _),
                Is.False);

            var matched = PoiyomiSourceAttestation.TryMatchAdmittedSource(
                ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                PoiyomiMaterialSemantics.CanonicalShaderGuid,
                "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4",
                out var row);

            Assert.That(matched, Is.True);
            Assert.That(
                row.LockedOriginalAdmitted,
                Is.True,
                "the bundled rows admit locked originals since stage 7 " +
                "of the 2026-10-25 bundled locked original admission " +
                "design, flipped on 2026-10-30");
        }

        [Test]
        public void AdmittedSources_ReturnsAReadOnlyView()
        {
            var rows = PoiyomiSourceAttestation.AdmittedSources();

            Assert.That(
                rows,
                Is.Not.InstanceOf<PoiyomiAdmittedSource[]>(),
                "callers must not be able to mutate the row table");
            Assert.Throws<NotSupportedException>(
                () => ((ICollection<PoiyomiAdmittedSource>)rows).Clear());
        }

        private static void AssertUnsupported(
            PoiyomiSourceEvidence evidence,
            PoiyomiSemanticDiagnosticCode expectedCode)
        {
            var supported = PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                evidence,
                out var diagnostic);

            Assert.That(supported, Is.False);
            Assert.That(diagnostic, Is.Not.Null);
            Assert.That(diagnostic.Output, Is.EqualTo(PoiyomiSemanticOutput.Material));
            Assert.That(diagnostic.Code, Is.EqualTo(expectedCode));
            Assert.That(diagnostic.Detail, Is.Not.Null.And.Not.Empty);
        }
    }
}
