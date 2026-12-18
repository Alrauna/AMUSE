using System;
using System.IO;
using System.Text;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// The source digest memo joins the per-build clear list. The build
    /// boundary drops every memoized digest, so the next attestation read
    /// re-reads the shader asset from disk instead of trusting a digest
    /// memoized by an earlier build. The installed Poiyomi 10.0 files
    /// match their measured rows through the production recipe.
    /// </summary>
    public sealed class PoiyomiAttestationTests
    {
        private const string TempFolder = "Assets/AmuseTests_Temp";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        // A synthetic Poiyomi-shaped source. The memo hashes raw file text,
        // so the fixture needs no installed Poiyomi package.
        private const string FixtureSource =
            "Shader \"Poiyomi/Toon/AttestationFixture\"\n" +
            "{\n" +
            "    SubShader\n" +
            "    {\n" +
            "        Pass\n" +
            "        {\n" +
            "            CGPROGRAM\n" +
            "            #pragma vertex vert\n" +
            "            #pragma fragment frag\n" +
            "            #include \"UnityCG.cginc\"\n" +
            "            float4 vert(float4 v : POSITION) : SV_POSITION\n" +
            "            {\n" +
            "                return UnityObjectToClipPos(v);\n" +
            "            }\n" +
            "            fixed4 frag() : SV_Target\n" +
            "            {\n" +
            "                return fixed4(1, 0, 0, 1);\n" +
            "            }\n" +
            "            ENDCG\n" +
            "        }\n" +
            "    }\n" +
            "}\n";

        [Test]
        public void TheSourceHashMemoClearsAtTheBuildBoundary()
        {
            _scope.EnsureTempFolder();
            var fixturePath = Path.Combine(
                TempFolder,
                "attestation_memo_" + Guid.NewGuid().ToString("N") + ".shader");
            try
            {
                File.WriteAllText(fixturePath, FixtureSource);
                // The platform stores file times with microsecond
                // precision. Round the stamp through the same write path
                // first. The later set then restores a value the file
                // system returns unchanged.
                File.SetLastWriteTimeUtc(
                    fixturePath, File.GetLastWriteTimeUtc(fixturePath));
                var stamp = File.GetLastWriteTimeUtc(fixturePath);

                var primed = PoiyomiSourceAttestation
                    .TryReadNormalizedSourceHashCached(
                        fixturePath, out var seedDigest);
                Assert.That(primed, Is.True);

                var dropped = PoiyomiSourceAttestation.ClearSourceHashMemo();
                Assert.That(
                    dropped,
                    Is.True,
                    "the clear must drop the primed memo entry");

                // The content changes while the write time stays pinned.
                // A stale memo would return the seed digest. A cleared
                // memo must re-read the source and hash the new text.
                var editedSource = FixtureSource + "// after clear\n";
                File.WriteAllText(fixturePath, editedSource);
                File.SetLastWriteTimeUtc(fixturePath, stamp);

                var second = PoiyomiSourceAttestation
                    .TryReadNormalizedSourceHashCached(
                        fixturePath, out var reDigest);
                Assert.That(second, Is.True);
                Assert.That(
                    reDigest,
                    Is.EqualTo(PoiyomiSourceAttestation
                        .ComputeNormalizedSourceHash(editedSource)),
                    "a cleared memo must re-read the source from disk");
            }
            finally
            {
                File.Delete(fixturePath);
                _scope.TearDown();
            }
        }

        // The installed Poiyomi 10.0.29 files, loaded by their package
        // GUIDs. The production recipe reads the bytes on disk, so these
        // rows prove that the 10.0.29 row digests are the digests the
        // production recipe measures (2026-12-17 Poiyomi 10.0 row
        // measurement, docs/decisions.md "Attestation").
        private const string TenZeroMainGuid =
            "e9f30272e2d12c945851329f504df73d";

        private const string TenZeroTwoPassGuid =
            "997f84ffc30f9ca439a796739ced421c";

        [Test]
        public void TheInstalledTenZeroMainShaderMatchesItsRow()
        {
            AssertInstalledTenZeroShaderMatchesItsRow(
                TenZeroMainGuid, ".poiyomi/Poiyomi Toon", false);
        }

        [Test]
        public void TheInstalledTenZeroTwoPassShaderMatchesItsRow()
        {
            AssertInstalledTenZeroShaderMatchesItsRow(
                TenZeroTwoPassGuid, ".poiyomi/Poiyomi Toon Two Pass", true);
        }

        private static void AssertInstalledTenZeroShaderMatchesItsRow(
            string guid,
            string expectedName,
            bool expectedTwoPass)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed Poiyomi 10.0 shader " +
                "must resolve by its package GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(shader, Is.Not.Null);
            Assert.That(shader.name, Is.EqualTo(expectedName));

            var hash = PoiyomiSourceAttestation.ComputeNormalizedSourceHash(
                File.ReadAllText(path, Encoding.UTF8));

            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    shader.name, guid, hash, out var row),
                Is.True,
                "the installed 10.0 bytes must match one measured row");
            Assert.That(
                row.Generation, Is.EqualTo(PoiyomiShaderGeneration.V100));
            Assert.That(row.IsTwoPass, Is.EqualTo(expectedTwoPass));
            Assert.That(
                row.AlphaSeparationAdmitted, Is.True,
                "the 2026-12-18 Poiyomi 10.0 alpha review read the " +
                "installed 10.0.29 source");
            Assert.That(
                row.AdmitsNineThreeAlpha, Is.False,
                "no 10.0 row reaches the 9.3 alpha rules");
            Assert.That(
                row.AtlasRouteReviewed, Is.True,
                "the 2026-12-18 Poiyomi 10.0 atlas review read the " +
                "installed 10.0.29 source");
            Assert.That(
                row.LockedOriginalAdmitted,
                Is.True,
                "the 2026-12-18 Poiyomi 10.0 lock review read the installed " +
                "10.0.29 source and its real Thry 2.74.4 lock");
        }
    }
}
