using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The locked identity classifier. The two falsifiers here are F7's two
    /// directions: stale identity tags on an unlocked material are never
    /// lock evidence, and removed tags never strip a locked material of its
    /// lock. Each one kills one named wrong implementation, so the classifier
    /// must read both required signals.
    /// </summary>
    public sealed class LockedMaterialIdentityTests
    {
        [Test]
        public void UnlockedMaterialWithStaleTagsIsNotLocked()
        {
            // F7, first direction. The shader name still carries the locked
            // prefix and the serialization still carries stale Thry tags,
            // but the optimizer flag is off. A classifier that reads the
            // name prefix alone reads this material as locked. That is
            // exactly the misidentification this falsifier kills.
            var identity = LockedMaterialIdentity.Classify(
                new LockedMaterialIdentity.Serialization(
                    LockedMaterialIdentity.LockedShaderNamePrefix +
                        ".poiyomi/Poiyomi Toon",
                    hasOptimizerEnabled: true,
                    optimizerEnabled: 0f,
                    originalShaderTag: ".poiyomi/Poiyomi Toon",
                    originalShaderGuidTag: "0123456789abcdef0123456789abcdef"));

            Assert.That(
                identity.IsLocked,
                Is.False,
                "stale tags are never lock evidence while the optimizer " +
                "flag is off");
        }

        [Test]
        public void LockedMaterialWithRemovedTagsIsStillLocked()
        {
            // F7, second direction. Both required signals hold, and every
            // identity tag is gone. A classifier that reads the tags alone
            // refuses this material its lock. That is the opposite
            // misidentification this falsifier kills.
            var identity = LockedMaterialIdentity.Classify(
                new LockedMaterialIdentity.Serialization(
                    LockedMaterialIdentity.LockedShaderNamePrefix +
                        ".poiyomi/Poiyomi Toon",
                    hasOptimizerEnabled: true,
                    optimizerEnabled: 1f,
                    originalShaderTag: null,
                    originalShaderGuidTag: null));

            Assert.That(
                identity.IsLocked,
                Is.True,
                "the locked name prefix plus the optimizer flag at one is " +
                "the lock, with or without tags");
        }

        [Test]
        public void LockedIdentityRecordsTheOriginalShaderFacts()
        {
            // The classification records the two identity tags verbatim,
            // because later increments restore against exactly these
            // facts.
            var identity = LockedMaterialIdentity.Classify(
                new LockedMaterialIdentity.Serialization(
                    LockedMaterialIdentity.LockedShaderNamePrefix +
                        ".poiyomi/Poiyomi Toon",
                    hasOptimizerEnabled: true,
                    optimizerEnabled: 1f,
                    originalShaderTag: ".poiyomi/Poiyomi Toon",
                    originalShaderGuidTag: "0123456789abcdef0123456789abcdef"));

            Assert.That(identity.IsLocked, Is.True);
            Assert.That(
                identity.OriginalShader, Is.EqualTo(".poiyomi/Poiyomi Toon"));
            Assert.That(
                identity.OriginalShaderGuid,
                Is.EqualTo("0123456789abcdef0123456789abcdef"));
        }

        [Test]
        public void UnlockedMaterialWithoutTagsRecordsNulls()
        {
            // Absent tags stay absent on the record. Nothing fabricates an
            // original shader the serialization never named.
            var identity = LockedMaterialIdentity.Classify(
                new LockedMaterialIdentity.Serialization(
                    "Unlit/Color",
                    hasOptimizerEnabled: false,
                    optimizerEnabled: 0f,
                    originalShaderTag: null,
                    originalShaderGuidTag: null));

            Assert.That(identity.IsLocked, Is.False);
            Assert.That(identity.OriginalShader, Is.Null);
            Assert.That(identity.OriginalShaderGuid, Is.Null);
        }

        // --- Attestation and pre-check on unverified original shaders -----

        private const string LockedStandInShaderName =
            "Hidden/Locked/Alrauna/AmuseTests/LockedStandIn";

        private const string TempFolder = "Assets/AmuseTests_LockedIdentity";

        private const string BundledRowLockedStandInShaderName =
            "Hidden/Locked/Alrauna/AmuseTests/BundledRowPrecheckStandIn";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        [TearDown]
        public void DestroyOwnedObjects()
        {
            _scope.TearDown();
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            return _scope.Track(obj);
        }

        [Test]
        public void LockedPoiyomi_UnverifiedOriginalShaderAlwaysRefuses()
        {
            var shader = Shader.Find(LockedStandInShaderName) ??
                Shader.Find("Unlit/Color");
            var material = Track(new Material(shader));
            material.shader = shader;
            material.SetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderTagName,
                ".poiyomi/Old Versions/9.0/Poiyomi Toon");
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                "0123456789abcdef0123456789abcdef");

            var attests = LockedMaterialIdentity.OriginalShaderAttested(material);
            var refusal = LockedMaterialIdentity.PreCheckRefusal(material);

            Assert.That(attests, Is.False);
            Assert.That(
                refusal,
                Is.EqualTo(RendererAnalysisRefusal.LockedPoiyomiOriginalShaderUnattested));
        }

        // --- Locked-original attestation (K8) ---------------------------

        /// <summary>
        /// Builds the evidence of one admitted row.
        /// </summary>
        private static PoiyomiSourceEvidence EvidenceOf(
            PoiyomiAdmittedSource row)
        {
            return new PoiyomiSourceEvidence(
                row.ShaderName,
                isLocked: false,
                hasReadableSource: true,
                assetGuid: row.AssetGuid,
                normalizedSourceHash: row.NormalizedSourceHash,
                hasRequiredSchema: true);
        }

        private static PoiyomiAdmittedSource ReleaseMainRow()
        {
            return PoiyomiSourceAttestation.AdmittedSources().Single(
                row => row.ShaderName == ".poiyomi/Poiyomi Toon" &&
                    row.Generation == PoiyomiShaderGeneration.V93);
        }

        private static PoiyomiAdmittedSource BundledMainRow()
        {
            return PoiyomiSourceAttestation.AdmittedSources().Single(
                row => row.ShaderName ==
                    ".poiyomi/Old Versions/9.3/Poiyomi Toon");
        }

        [Test]
        public void ReleaseMainRowWithMatchingTagAttestsTheLockedOriginal()
        {
            var row = ReleaseMainRow();

            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(
                    row.ShaderName, EvidenceOf(row)),
                Is.True,
                "the 9.3.64 main row with a matching name tag is the " +
                "admitted locked original");
        }

        // --- Falsifier 7: a precondition that reuses the identity gate ---
        // The bundled rows attest through the identity gate, so this
        // falsifier guards the row admission rule itself. Since stage 7
        // of the 2026-10-25 admission design, flipped on 2026-10-30,
        // the row admission bit is true and the row attests.
        [Test]
        public void BundledRowWithAMatchingTagAttestsTheLockedOriginal()
        {
            var row = BundledMainRow();

            // No-op guard: the bundled row evidence must pass the identity
            // gate. Without this guard a broken identity gate would let
            // the attestation assertion pass while proving nothing.
            Assert.That(
                PoiyomiSourceAttestation.TryVerifyPoiyomiIdentity(
                    EvidenceOf(row), out _),
                Is.True,
                "the bundled row evidence must pass the identity gate, " +
                "or this falsifier proves nothing");

            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(
                    row.ShaderName, EvidenceOf(row)),
                Is.True,
                "the bundled rows admit locked originals since stage 7 " +
                "of the 2026-10-25 bundled locked original admission " +
                "design, flipped on 2026-10-30");
        }

        /// <summary>
        /// Y12 of the 2026-10-25 bundled locked original admission
        /// design, stage 6, rewritten for stage 7. The same bundled row
        /// evidence as a live locked material passes the pre-check,
        /// because the row admission bit is true since the stage 7
        /// flag change of 2026-10-30.
        /// </summary>
        [Test]
        public void BundledRowLockedMaterialPrecheckPassesAfterAdmission()
        {
            var material = NewBundledRowLockedMaterial();

            Assert.That(
                LockedMaterialIdentity.PreCheckRefusal(material),
                Is.EqualTo(RendererAnalysisRefusal.None),
                "the bundled rows admit locked originals since stage 7 " +
                "of the 2026-10-25 bundled locked original admission " +
                "design, flipped on 2026-10-30");
        }

        /// <summary>
        /// The bundled row locked fixture material. The identity tags
        /// carry the bundled row's name and GUID, so the recorded
        /// original shader resolves by the pinned row GUID to the
        /// installed bundled file. The material's own shader needs the
        /// locked name prefix, and no in-memory shader can carry one,
        /// so the fixture writes one scratch stand-in shader asset. The
        /// scope deletes the folder with the asset and its meta after
        /// the test.
        /// </summary>
        private Material NewBundledRowLockedMaterial()
        {
            var row = BundledMainRow();
            var assetPath = AssetDatabase.GUIDToAssetPath(row.AssetGuid);
            var bundledShader = string.IsNullOrEmpty(assetPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<Shader>(assetPath);
            if (bundledShader == null)
            {
                Assert.Ignore(
                    "the bundled 9.3 shader asset does not resolve from " +
                    "its pinned row GUID. Install the Poiyomi package to " +
                    "run this pin");
            }

            var lockedShader =
                Shader.Find(BundledRowLockedStandInShaderName);
            if (lockedShader == null)
            {
                _scope.EnsureTempFolder();
                lockedShader = TestShaderWriter.WriteStandInShader(
                    TempFolder + "/bundled_row_precheck_stand_in.shader",
                    BundledRowLockedStandInShaderName,
                    "_ShaderOptimizerEnabled " +
                    "(\"Shader Optimizer Enabled\", Float) = 0");
            }

            var material = _scope.Track(new Material(lockedShader));
            material.SetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderTagName,
                row.ShaderName);
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                row.AssetGuid);

            Assert.That(
                LockedMaterialIdentity.RecognizedLockedIdentity(material),
                Is.True,
                "the fixture must carry the recognized locked identity, " +
                "or the pin proves nothing");

            return material;
        }

        // --- Falsifier 8: a precondition that ignores the recorded original name ---
        [Test]
        public void ReleaseMainEvidenceWithAnotherAdmittedTagRefuses()
        {
            // The tag names the 9.3.64 Two Pass shader. The resolved
            // evidence is the 9.3.64 main row. An implementation that
            // ignores the tag accepts this pair. The swap-in would then
            // refuse the restore it promised.
            var resolved = EvidenceOf(ReleaseMainRow());

            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(
                    PoiyomiSourceAttestation.PoiyomiTwoPassShaderName,
                    resolved),
                Is.False,
                "the name tag must equal the resolved shader name, so a " +
                "tag that names another admitted shader refuses");
        }

        [TestCase(null)]
        [TestCase("")]
        public void MissingOriginalShaderTagRefuses(string tag)
        {
            // The resolved evidence is the 9.3.64 main row. An absent or
            // empty tag names no original shader, so it never attests.
            var resolved = EvidenceOf(ReleaseMainRow());

            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(tag, resolved),
                Is.False,
                "an absent or empty name tag never attests a locked " +
                "original");
        }

        // --- Falsifier 3: locked-original admission by name only. ---
        // The 10.0 main shader carries the same name as the 9.3.64
        // release row, and that row admits locked originals. A gate that
        // reads the name tag alone admits every locked 10.0 material and
        // sends it to the 9.3 reproduction. Only the 10.0.29 rows admit
        // locked originals (2026-12-18 Poiyomi 10.0 lock review), and
        // their originals take the 10.0 rules. The 10.0.32 row shares
        // the name and the GUID, and still refuses. The real Thry lock is
        // gated, so the locked material is synthetic: a locked stand-in
        // shader with the Thry identity tags of the installed 10.0 file.
        [Test]
        public void ALockedTenZeroMaterialAttestsOnlyThroughAnAdmittedTenZeroRow()
        {
            var installed = TenZeroMainRow();
            var other = PoiyomiSourceAttestation.AdmittedSources().Single(
                candidate => candidate.Generation == PoiyomiShaderGeneration.V100 &&
                    candidate.ShaderName == installed.ShaderName &&
                    candidate.NormalizedSourceHash != installed.NormalizedSourceHash);
            var patch = VendorOptInGate.QualifyPoiyomi10032;
            var row = patch ? other : installed;
            var unadmitted = patch ? installed : other;
            Assert.That(
                row.ShaderName,
                Is.EqualTo(ReleaseMainRow().ShaderName),
                "fixture precondition: the 10.0 main row shares the name " +
                "of the 9.3.64 release row");
            Assert.That(
                ReleaseMainRow().LockedOriginalAdmitted, Is.True,
                "fixture precondition: the name alone would pass");
            Assert.That(
                unadmitted.LockedOriginalAdmitted, Is.False,
                "fixture precondition: the 10.0.32 main row has no lock review");

            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(
                    row.ShaderName, EvidenceOf(row)),
                Is.True,
                "the 10.0.29 main row admits locked originals");
            Assert.That(
                PoiyomiSourceAttestation.LockedSourceGeneration(
                    row.ShaderName, row.AssetGuid, row.NormalizedSourceHash),
                Is.EqualTo(PoiyomiShaderGeneration.V100),
                "an admitted 10.0 original takes the 10.0 rules");
            Assert.That(
                LockedMaterialIdentity.AttestsLockedOriginal(
                    unadmitted.ShaderName, EvidenceOf(unadmitted)),
                Is.False,
                "the 10.0.32 row does not admit locked originals");
            Assert.That(
                PoiyomiSourceAttestation.IsLockedOriginalAdmittedIdentity(
                    row.ShaderName, row.AssetGuid),
                Is.False,
                "the dry run's tag check cannot tell 10.0.29 from 10.0.32, " +
                "so it refuses");
            Assert.That(
                PoiyomiSourceAttestation.IsLockedOriginalAdmittedIdentity(
                    ReleaseMainRow().ShaderName,
                    ReleaseMainRow().AssetGuid),
                Is.True,
                "no-op guard: the release identity still passes");
            Assert.That(
                PoiyomiSourceAttestation.IsLockedOriginalAdmittedIdentity(
                    row.ShaderName, null),
                Is.False,
                "the shared name without a GUID tag cannot tell 9.3 from " +
                "10.0, so it refuses");

            var material = NewTenZeroLockedMaterial(installed);
            Assert.That(LockedMaterialIdentity.OriginalShaderAttested(material), Is.EqualTo(!patch));
            Assert.That(
                LockedMaterialIdentity.PreCheckRefusal(material) ==
                    RendererAnalysisRefusal.LockedPoiyomiOriginalShaderUnattested,
                Is.EqualTo(patch),
                "the stand-in resolves to the installed bytes, not the other row with the same GUID");
        }

        private const string TenZeroLockedStandInShaderName =
            "Hidden/Locked/Alrauna/AmuseTests/TenZeroPrecheckStandIn";

        /// <summary>
        /// Resolve the installed row independently of lock admission.
        /// </summary>
        private static PoiyomiAdmittedSource TenZeroMainRow()
        {
            var guid = PoiyomiSourceAttestation.TenZeroMainShaderGuid;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed 10.0 shader must " +
                "resolve from its row GUID");
            var hash = PoiyomiSourceAttestation.ComputeNormalizedSourceHash(
                System.IO.File.ReadAllText(path, System.Text.Encoding.UTF8));
            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    PoiyomiSourceAttestation.PoiyomiToonShaderName,
                    guid,
                    hash,
                    out var row),
                Is.True,
                "fixture precondition: the installed 10.0 bytes match a " +
                "measured row");
            Assert.That(
                row.Generation, Is.EqualTo(PoiyomiShaderGeneration.V100));
            return row;
        }

        private Material NewTenZeroLockedMaterial(PoiyomiAdmittedSource row)
        {
            var assetPath = AssetDatabase.GUIDToAssetPath(row.AssetGuid);
            Assert.That(
                assetPath, Is.Not.Empty,
                "fixture precondition: the installed 10.0 shader must " +
                "resolve from its row GUID");

            var lockedShader = Shader.Find(TenZeroLockedStandInShaderName);
            if (lockedShader == null)
            {
                _scope.EnsureTempFolder();
                lockedShader = TestShaderWriter.WriteStandInShader(
                    TempFolder + "/ten_zero_precheck_stand_in.shader",
                    TenZeroLockedStandInShaderName,
                    "_ShaderOptimizerEnabled " +
                    "(\"Shader Optimizer Enabled\", Float) = 0");
            }

            var material = _scope.Track(new Material(lockedShader));
            material.SetFloat(
                LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderTagName,
                row.ShaderName);
            material.SetOverrideTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                row.AssetGuid);

            Assert.That(
                LockedMaterialIdentity.RecognizedLockedIdentity(material),
                Is.True,
                "the fixture must carry the recognized locked identity, " +
                "or the pin proves nothing");

            return material;
        }
    }
}
