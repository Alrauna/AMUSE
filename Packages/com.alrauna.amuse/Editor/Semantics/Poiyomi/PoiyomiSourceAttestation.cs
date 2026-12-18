using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi
{
    internal readonly struct PoiyomiSourceEvidence
    {
        internal string ShaderName { get; }
        internal bool IsLocked { get; }
        internal bool HasReadableSource { get; }
        internal string AssetGuid { get; }
        internal string NormalizedSourceHash { get; }
        internal bool HasRequiredSchema { get; }

        internal PoiyomiSourceEvidence(
            string shaderName,
            bool isLocked,
            bool hasReadableSource,
            string assetGuid,
            string normalizedSourceHash,
            bool hasRequiredSchema)
        {
            ShaderName = shaderName;
            IsLocked = isLocked;
            HasReadableSource = hasReadableSource;
            AssetGuid = assetGuid;
            NormalizedSourceHash = normalizedSourceHash;
            HasRequiredSchema = hasRequiredSchema;
        }
    }

    /// <summary>
    /// One admitted shader file. The digest covers the normalized file text.
    /// (K1, docs/superpowers/specs/2026-10-23-poiyomi-per-shader-
    /// attestation-design.md)
    /// <para>
    /// A row admits a measured byte stream, not a feature. Each feature
    /// admits a row through its own flag, and a consumer checks the
    /// generation together with its flag, because no 9.3 rule applies to
    /// a 10.0 row by inheritance (2026-12-17 Poiyomi 10.0 row
    /// measurement, docs/decisions.md "Attestation").
    /// </para>
    /// </summary>
    internal readonly struct PoiyomiAdmittedSource
    {
        internal string ShaderName { get; }
        internal bool IsTwoPass { get; }
        internal string AssetGuid { get; }
        internal string NormalizedSourceHash { get; }
        internal PoiyomiShaderGeneration Generation { get; }

        /// <summary>
        /// Whether the alpha frontend of this row's generation has
        /// reviewed the source. Only then does alpha separation read a
        /// material on this row.
        /// </summary>
        internal bool AlphaSeparationAdmitted { get; }

        internal bool LockedOriginalAdmitted { get; }

        /// <summary>
        /// Whether an atlas route review of this row's generation read
        /// the source of this row: the keyword review of 2026-11-23 for
        /// the two bundled 9.3 rows, and the 2026-12-18 Poiyomi 10.0
        /// atlas review for the two 10.0.29 rows. Only these rows take a
        /// reviewed route table.
        /// </summary>
        internal bool AtlasRouteReviewed { get; }

        internal PoiyomiAdmittedSource(
            string shaderName,
            bool isTwoPass,
            string assetGuid,
            string normalizedSourceHash,
            PoiyomiShaderGeneration generation,
            bool alphaSeparationAdmitted,
            bool lockedOriginalAdmitted,
            bool atlasRouteReviewed)
        {
            ShaderName = shaderName;
            IsTwoPass = isTwoPass;
            AssetGuid = assetGuid;
            NormalizedSourceHash = normalizedSourceHash;
            Generation = generation;
            AlphaSeparationAdmitted = alphaSeparationAdmitted;
            LockedOriginalAdmitted = lockedOriginalAdmitted;
            AtlasRouteReviewed = atlasRouteReviewed;
        }

        /// <summary>
        /// Whether the 9.3 alpha frontend may read a material on this
        /// row. A 10.0 row never reaches the 9.3 rules, whatever its flag.
        /// </summary>
        internal bool AdmitsNineThreeAlpha =>
            Generation == PoiyomiShaderGeneration.V93 &&
            AlphaSeparationAdmitted;
    }

    internal static class PoiyomiSourceAttestation
    {
        // Named row values. The row table below owns the full rows (K1,
        // docs/superpowers/specs/2026-10-23-poiyomi-per-shader-attestation-
        // design.md). A new row needs the K5 admission measurement first.
        internal const string PoiyomiToonShaderName = ".poiyomi/Poiyomi Toon";
        internal const string CanonicalShaderGuid =
            "9444ce77bf4418748b1e8591b9d97f85";

        internal const string PoiyomiTwoPassShaderName =
            ".poiyomi/Poiyomi Toon Two Pass";
        internal const string TwoPassCanonicalShaderGuid =
            "eda2412ac7ab2db45a47a521f6d7d8a6";

        // The admitted shader files (K1, K4, docs/superpowers/specs/
        // 2026-10-23-poiyomi-per-shader-attestation-design.md). One row per
        // measured shader file. The four 9.3 rows carry the measurement
        // date 2026-10-23. Rows one and two measure the 9.3.64 release.
        // Rows three and four measure the 9.3 shader files that the 10.x
        // package bundles. They were measured from Poiyomi 10.0.20 through
        // 10.0.27, which ship the same bundled bytes (docs/superpowers/
        // investigations/2026-10-23-poiyomi-bundled-9-3-source-identity-
        // investigation.md). The bundled files reuse the 9.3.64 proof
        // model (K4). The 10.0 rows follow them.
        //
        // Admission rule (K5): a maintainer admits a new 9.3 byte stream
        // only through the K5 procedure. Download the release from the
        // official index. Compute the digest with the production recipe.
        // Diff the normalized file against the 9.3.64 release. Admit the
        // row only when the includes, the text from SubShader onward, and
        // the read property declarations pass the K5 checks. Record the
        // measurement in a dated entry. A 10.0 byte stream needs its own
        // measured row and its own feature reviews. Until then a changed
        // byte stream refuses materials fail-closed.
        private const string ReleaseMainNormalizedSourceHash =
            "31f2ff15615c5e2ac9b05fea08b6310731394d1b5a928b16048e7bde8f8b1755";
        private const string ReleaseTwoPassNormalizedSourceHash =
            "b1d9ecd3072d21db97001dd23f88d089996b809e4039891a05f64d2ffcd4df67";
        private const string BundledMainNormalizedSourceHash =
            "c812d4d39ce3352b6198fdfcb5de87eb07678739a4bce7e4afd18cea28be19f4";
        private const string BundledTwoPassNormalizedSourceHash =
            "4fd1d8c1e35bd4e81a21c1dd6545ceb022542b67aa9996cb8341da7f3b64b65f";

        // The Poiyomi Toon 10.0 files (2026-12-17 Poiyomi 10.0 row
        // measurement, docs/decisions.md "Attestation"). 10.0 does not
        // meet the K5 equality with 9.3.64, so these rows reuse no 9.3
        // proof model. Each was measured from the official release zip
        // with the production recipe. 10.0.29 and 10.0.32 ship different
        // bytes, so each shader has one row per release.
        internal const string TenZeroMainShaderGuid =
            "e9f30272e2d12c945851329f504df73d";
        internal const string TenZeroTwoPassShaderGuid =
            "997f84ffc30f9ca439a796739ced421c";
        private const string TenZero29MainNormalizedSourceHash =
            "86241bb5aa720be7b281c0f9a701fbb735a753c5e50278445bf65566e1413448";
        private const string TenZero29TwoPassNormalizedSourceHash =
            "c134c73a4cc2f6df9d81c3187f19dd126d712d628f074f31e22d381fe83e2f25";
        private const string TenZero32MainNormalizedSourceHash =
            "585c588c59cdd4e6f16db6b44c9c485718cbdd95f73c66fbfa4819ffcd2f883d";
        private const string TenZero32TwoPassNormalizedSourceHash =
            "498eea2c86f0d4549956e2efe83067ee7401c3fc53ce32309cfa3a7a9525575d";

        private static readonly PoiyomiAdmittedSource[] AdmittedSourceRows =
        {
            new PoiyomiAdmittedSource(
                PoiyomiToonShaderName,
                false,
                CanonicalShaderGuid,
                ReleaseMainNormalizedSourceHash,
                PoiyomiShaderGeneration.V93,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: true,
                atlasRouteReviewed: false),
            new PoiyomiAdmittedSource(
                PoiyomiTwoPassShaderName,
                true,
                TwoPassCanonicalShaderGuid,
                ReleaseTwoPassNormalizedSourceHash,
                PoiyomiShaderGeneration.V93,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: true,
                atlasRouteReviewed: false),
            // The bundled 9.3 rows (Y13, stage 7 of the 2026-10-25
            // bundled locked original admission design, flipped on
            // 2026-10-30; K8.1 of the 2026-10-23 per-shader
            // attestation design as amended). The rows admit locked
            // originals under the same reconstruction contract as the
            // release rows. The primary support path is the bundled
            // 9.3 shader inside the Poiyomi 10 package. The keyword
            // review of 2026-11-23 read these two files, so only
            // these rows carry the reviewed atlas route.
            new PoiyomiAdmittedSource(
                ".poiyomi/Old Versions/9.3/Poiyomi Toon",
                false,
                CanonicalShaderGuid,
                BundledMainNormalizedSourceHash,
                PoiyomiShaderGeneration.V93,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: true,
                atlasRouteReviewed: true),
            new PoiyomiAdmittedSource(
                ".poiyomi/Old Versions/9.3/Poiyomi Toon Two Pass",
                true,
                TwoPassCanonicalShaderGuid,
                BundledTwoPassNormalizedSourceHash,
                PoiyomiShaderGeneration.V93,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: true,
                atlasRouteReviewed: true),
            // The 10.0 rows. The 2026-12-18 Poiyomi 10.0 lock review
            // read the installed 10.0.29 source and the Thry 2.74.4 lock
            // of it, and the reproduction routes 10.0 rows to the 10.0
            // rules. The locked-original flag stays false on every 10.0
            // row: a material locked with no keyword of a keyword set
            // that has no `_` entry passes the reproduction and renders
            // differently (P10-LK-020). The flip waits for a keyword-set
            // guard. The 2026-12-18 Poiyomi 10.0 alpha review read the
            // installed 10.0.29 source, so only the two 10.0.29 rows
            // admit alpha separation, through the 10.0 frontend
            // (Poiyomi100MaterialSemantics); no 9.3 alpha rule reads them.
            // The 2026-12-18 Poiyomi 10.0 atlas review read the same
            // source, so the two 10.0.29 rows take the 10.0 atlas route
            // (Poiyomi100AtlasRoutes); no 9.3 route reads them.
            // No 10.0.32 source is installed, so the 10.0.32 rows stay
            // unreviewed for every feature (H4). Every other feature flag
            // stays false until its own review.
            new PoiyomiAdmittedSource(
                PoiyomiToonShaderName,
                false,
                TenZeroMainShaderGuid,
                TenZero29MainNormalizedSourceHash,
                PoiyomiShaderGeneration.V100,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: false,
                atlasRouteReviewed: true),
            new PoiyomiAdmittedSource(
                PoiyomiTwoPassShaderName,
                true,
                TenZeroTwoPassShaderGuid,
                TenZero29TwoPassNormalizedSourceHash,
                PoiyomiShaderGeneration.V100,
                alphaSeparationAdmitted: true,
                lockedOriginalAdmitted: false,
                atlasRouteReviewed: true),
            new PoiyomiAdmittedSource(
                PoiyomiToonShaderName,
                false,
                TenZeroMainShaderGuid,
                TenZero32MainNormalizedSourceHash,
                PoiyomiShaderGeneration.V100,
                alphaSeparationAdmitted: false,
                lockedOriginalAdmitted: false,
                atlasRouteReviewed: false),
            new PoiyomiAdmittedSource(
                PoiyomiTwoPassShaderName,
                true,
                TenZeroTwoPassShaderGuid,
                TenZero32TwoPassNormalizedSourceHash,
                PoiyomiShaderGeneration.V100,
                alphaSeparationAdmitted: false,
                lockedOriginalAdmitted: false,
                atlasRouteReviewed: false),
        };

        // A read-only view. A caller cannot cast it back to the array and
        // cannot mutate it (K1.1).
        private static readonly ReadOnlyCollection<PoiyomiAdmittedSource>
            AdmittedSourceView = Array.AsReadOnly(AdmittedSourceRows);

        internal static IReadOnlyList<PoiyomiAdmittedSource> AdmittedSources()
        {
            return AdmittedSourceView;
        }

        // One row must equal all three values. Ordinal compare (K1.4).
        internal static bool TryMatchAdmittedSource(
            string shaderName,
            string assetGuid,
            string normalizedSourceHash,
            out PoiyomiAdmittedSource row)
        {
            for (var i = 0; i < AdmittedSourceRows.Length; i++)
            {
                var candidate = AdmittedSourceRows[i];
                if (string.Equals(
                        candidate.ShaderName,
                        shaderName,
                        StringComparison.Ordinal) &&
                    string.Equals(
                        candidate.AssetGuid,
                        assetGuid,
                        StringComparison.Ordinal) &&
                    string.Equals(
                        candidate.NormalizedSourceHash,
                        normalizedSourceHash,
                        StringComparison.Ordinal))
                {
                    row = candidate;
                    return true;
                }
            }

            row = default;
            return false;
        }

        // One predicate routes every admitted name (K3).
        internal static bool TryClassifyShaderName(
            string shaderName,
            out bool isTwoPass)
        {
            for (var i = 0; i < AdmittedSourceRows.Length; i++)
            {
                var candidate = AdmittedSourceRows[i];
                if (string.Equals(
                    candidate.ShaderName,
                    shaderName,
                    StringComparison.Ordinal))
                {
                    isTwoPass = candidate.IsTwoPass;
                    return true;
                }
            }

            isTwoPass = false;
            return false;
        }

        /// <summary>
        /// The generation whose lock reproduction rules apply to one
        /// resolved original: V100 when the name, the GUID, and the
        /// normalized hash match a measured 10.0 row, else V93. The 9.3
        /// answer is the rule set every other original already used.
        /// It holds because a locked material reaches the reproduction
        /// only after the locked-original attestation of
        /// LockedMaterialIdentity passes its original, and that gate
        /// admits only the 9.3 rows and the reviewed 10.0 rows. The
        /// negative form keeps the test fixtures that stand in for a 9.3
        /// original on the 9.3 rules
        /// (2026-12-18 Poiyomi 10.0 lock review, docs/decisions.md
        /// "Attestation").
        /// </summary>
        internal static PoiyomiShaderGeneration LockedSourceGeneration(
            string shaderName,
            string assetGuid,
            string normalizedSourceHash)
        {
            return TryMatchAdmittedSource(
                    shaderName, assetGuid, normalizedSourceHash, out var row) &&
                row.Generation == PoiyomiShaderGeneration.V100
                ? PoiyomiShaderGeneration.V100
                : PoiyomiShaderGeneration.V93;
        }

        // The locked-original tag gate (K8.4, docs/superpowers/specs/
        // 2026-10-23-poiyomi-per-shader-attestation-design.md). The dry
        // run reads the rows through this seam, so its accepted set cannot
        // drift from the locked-original rule. When some row holds both
        // the recorded name and the recorded GUID, those rows decide.
        // Otherwise the name decides alone only when every row with that
        // name admits locked originals. The 10.0 main shader shares its
        // name with the 9.3.64 release row (2026-12-17 Poiyomi 10.0 row
        // measurement, docs/decisions.md "Attestation"), so that name
        // passes only with a 9.3 GUID.
        internal static bool IsLockedOriginalAdmittedIdentity(
            string shaderName,
            string assetGuid)
        {
            if (string.IsNullOrEmpty(shaderName))
            {
                return false;
            }

            var guid = assetGuid?.ToLowerInvariant();
            var nameHeld = false;
            var nameAdmitted = true;
            var pairHeld = false;
            var pairAdmitted = true;
            for (var i = 0; i < AdmittedSourceRows.Length; i++)
            {
                var candidate = AdmittedSourceRows[i];
                if (!string.Equals(
                        candidate.ShaderName,
                        shaderName,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                nameHeld = true;
                nameAdmitted &= candidate.LockedOriginalAdmitted;
                if (string.Equals(
                        candidate.AssetGuid, guid, StringComparison.Ordinal))
                {
                    pairHeld = true;
                    pairAdmitted &= candidate.LockedOriginalAdmitted;
                }
            }

            return pairHeld ? pairAdmitted : nameHeld && nameAdmitted;
        }

        private static readonly Dictionary<string, (DateTime LastWriteUtc, string Hash)>
            SourceHashMemo = new(StringComparer.Ordinal);

        internal static string ComputeNormalizedSourceHash(string rawSource)
        {
            return NormalizedSourceHash.Compute(rawSource);
        }

        internal static bool TryReadNormalizedSourceHashCached(
            string assetPath,
            out string normalizedHash)
        {
            var lastWrite = File.GetLastWriteTimeUtc(assetPath);
            if (SourceHashMemo.TryGetValue(assetPath, out var cached) &&
                cached.LastWriteUtc == lastWrite)
            {
                normalizedHash = cached.Hash;
                return true;
            }

            normalizedHash = ComputeNormalizedSourceHash(
                File.ReadAllText(assetPath, Encoding.UTF8));
            SourceHashMemo[assetPath] = (lastWrite, normalizedHash);
            return true;
        }

        internal static bool ClearSourceHashMemo()
        {
            var droppedAny = SourceHashMemo.Count > 0;
            SourceHashMemo.Clear();
            return droppedAny;
        }

        /// <summary>
        /// The identity gate of the 9.3 alpha frontend. The source must
        /// match one row, and that row must admit the 9.3 alpha rules: a
        /// 10.0 row never does, so a 10.0 material never reaches a 9.3
        /// alpha rule through this gate (2026-12-17 Poiyomi 10.0 row
        /// measurement, docs/decisions.md "Attestation"). The generation
        /// gate runs before the schema gate, so a 10.0 material refuses
        /// for its generation, never for a 9.3 schema.
        /// </summary>
        internal static bool TryVerifyPoiyomiIdentity(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            if (!TryMatchSourceRow(evidence, out var row, out diagnostic))
            {
                return false;
            }

            if (!row.AdmitsNineThreeAlpha)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.UnsupportedShader,
                    "shader generation: the matched row is not admitted " +
                    "for the 9.3 alpha rules");
                return false;
            }

            return TryVerifySchema(evidence, out diagnostic);
        }

        /// <summary>
        /// The generation-blind source gate: the source matches one row
        /// and carries the required schema. It admits no feature. The
        /// caller checks the row's generation and its own feature flag.
        /// </summary>
        internal static bool TryVerifyPoiyomiSource(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiAdmittedSource row,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            return TryMatchSourceRow(evidence, out row, out diagnostic) &&
                TryVerifySchema(evidence, out diagnostic);
        }

        /// <summary>
        /// Whether the source matches a measured row that the 9.3 alpha
        /// rules do not admit. The alpha frontend answers such a material
        /// all-Unknown with <c>RowNotAdmittedForAlpha</c>.
        /// </summary>
        internal static bool IsRowNotAdmittedForAlpha(
            in PoiyomiSourceEvidence evidence)
        {
            return TryMatchSourceRow(evidence, out var row, out _) &&
                !row.AdmitsNineThreeAlpha;
        }

        private static bool TryMatchSourceRow(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiAdmittedSource row,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            row = default;

            // The gates follow the K2.1 table, in order (docs/superpowers/
            // specs/2026-10-23-poiyomi-per-shader-attestation-design.md).
            // The bytes are the whole semantic surface, so no package gate
            // exists (K2.2).
            if (!TryClassifyShaderName(evidence.ShaderName, out _))
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.UnsupportedShader,
                    $"shader name '{evidence.ShaderName}'");
                return false;
            }

            if (evidence.IsLocked)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.UnsupportedShader,
                    PoiyomiProperties.ShaderOptimizerEnabled);
                return false;
            }

            if (!evidence.HasReadableSource)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.MissingSourceEvidence,
                    "shader asset source");
                return false;
            }

            // The GUID gate: some row with this name has this GUID.
            var guidAdmitted = false;
            for (var i = 0; i < AdmittedSourceRows.Length; i++)
            {
                var candidate = AdmittedSourceRows[i];
                if (string.Equals(
                        candidate.ShaderName,
                        evidence.ShaderName,
                        StringComparison.Ordinal) &&
                    string.Equals(
                        candidate.AssetGuid,
                        evidence.AssetGuid,
                        StringComparison.Ordinal))
                {
                    guidAdmitted = true;
                    break;
                }
            }

            if (!guidAdmitted)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.MissingSourceEvidence,
                    "shader asset GUID");
                return false;
            }

            // The digest gate binds name, GUID, and digest to one row
            // (K2.3). The 9.3.64 file and a bundled file live at the same
            // path, so a package update can pair a fresh name with a stale
            // digest. The binding refuses that pair.
            if (!TryMatchAdmittedSource(
                    evidence.ShaderName,
                    evidence.AssetGuid,
                    evidence.NormalizedSourceHash,
                    out row))
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.ModifiedShaderSource,
                    "normalized source hash");
                return false;
            }

            diagnostic = null;
            return true;
        }

        private static bool TryVerifySchema(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            if (!evidence.HasRequiredSchema)
            {
                diagnostic = PoiyomiMaterialSemantics.MaterialDiagnostic(
                    PoiyomiSemanticDiagnosticCode.ModifiedShaderSource,
                    "required property schema");
                return false;
            }

            diagnostic = null;
            return true;
        }

        internal static PoiyomiSourceEvidence GatherAlphaSourceEvidence(
            Shader shader,
            CapturedMaterialEvidence evidence)
        {
            return GatherSourceEvidence(
                shader, evidence, PoiyomiAlphaInterpreter.AlphaRequiredSchemaProperties);
        }

        internal static PoiyomiSourceEvidence GatherSourceEvidence(
            Shader shader,
            CapturedMaterialEvidence evidence,
            IReadOnlyCollection<string> requiredSchemaProperties)
        {
            var shaderName = evidence.HasShaderName
                ? evidence.ShaderName
                : null;
            var isLocked = evidence.TryGetScalar(
                PoiyomiProperties.ShaderOptimizerEnabled, out var optimizerEnabled) &&
                optimizerEnabled != 0f;

            var assetPath = AssetDatabase.GetAssetPath(shader);

            var hasReadableSource = false;
            string assetGuid = null;
            string normalizedHash = null;
            if (!string.IsNullOrEmpty(assetPath) &&
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    shader,
                    out var guid,
                    out long _))
            {
                assetGuid = guid?.ToLowerInvariant();
                try
                {
                    if (File.Exists(assetPath) &&
                        TryReadNormalizedSourceHashCached(assetPath, out var cachedHash))
                    {
                        normalizedHash = cachedHash;
                        hasReadableSource = true;
                    }
                }
                catch (IOException)
                {
                    hasReadableSource = false;
                    normalizedHash = null;
                }
                catch (UnauthorizedAccessException)
                {
                    hasReadableSource = false;
                    normalizedHash = null;
                }
            }

            return new PoiyomiSourceEvidence(
                shaderName,
                isLocked,
                hasReadableSource,
                assetGuid,
                normalizedHash,
                HasRequiredSchema(evidence, requiredSchemaProperties));
        }

        private static bool HasRequiredSchema(
            CapturedMaterialEvidence evidence,
            IReadOnlyCollection<string> requiredSchemaProperties)
        {
            foreach (var property in requiredSchemaProperties)
            {
                if (!evidence.HasProperty(property))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
