using System;
using System.Collections.Generic;
using System.IO;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.ShaderSupport;
using Alrauna.Amuse.Tests.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The family-aware verified-fixture seams: selection, closed capture,
    /// and alpha resolution for every fixture family the public suite can
    /// stand in for. They encode production's own family requests and
    /// interpreters, so they are shared rather than copied: a second copy
    /// could drift from production while still passing. Only the vendor
    /// source attestation is bypassed, because no stand-in shader can pass
    /// it — exactly the reason the other verified seams exist.
    /// <para>
    /// Fixtures are distinguished by shader reference, never by name
    /// comparison: a material whose shader is not one of the fixture
    /// shaders selects nothing, and a fixture material renamed away from
    /// its fixture shader fails visibly as an unsupported family, never
    /// silently.
    /// </para>
    /// <para>
    /// The conversion seam below runs the real lilToon eligibility and clone
    /// recipe while substituting only vendor identity and target resolution.
    /// </para>
    /// </summary>
    internal static class VerifiedLilToonTestSeams
    {
        /// <summary>
        /// Family selection across all fixture families. The schema-complete
        /// cutout source stand-in selects <c>LilToonCutout</c> and the
        /// schema-complete transparent source stand-in selects
        /// <c>LilToonTransparent</c>, each with the combined
        /// alpha/conversion capture schema. Both opaque stand-ins select
        /// ordinary <c>LilToon</c> with its alpha-only request. The Poiyomi
        /// stand-in delegates to the existing Poiyomi seam, and the Two Pass
        /// stand-in selects the Two Pass family with the Two Pass request,
        /// whose capture schema is the alpha request alone because
        /// conversion never admits the family. Anything else selects
        /// nothing.
        /// </summary>
        internal static bool SelectVerifiedFixtureRequest(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            if (UsesFixtureShader(
                    material, LilToonFixtureTestBase.CutoutConversionShaderName))
            {
                family = CapturedAlphaMaterialFamily.LilToonCutout;
                alphaRelevance =
                    LilToonCutoutMaterialSemantics.AlphaEvidenceRequest;
                captureSchema = MaterialEvidenceRequest.Combine(
                    alphaRelevance,
                    LilToonCutoutSourceEligibility.ConversionEvidenceRequest);
                return true;
            }

            if (UsesFixtureShader(
                    material, LilToonFixtureTestBase.TransparentConversionShaderName))
            {
                family = CapturedAlphaMaterialFamily.LilToonTransparent;
                alphaRelevance =
                    LilToonTransparentMaterialSemantics.AlphaEvidenceRequest;
                captureSchema = MaterialEvidenceRequest.Combine(
                    alphaRelevance,
                    LilToonTransparentSourceEligibility
                        .ConversionEvidenceRequest);
                return true;
            }

            if (UsesFixtureShader(material, LilToonFixtureTestBase.FixtureShaderName) ||
                UsesFixtureShader(
                    material, LilToonFixtureTestBase.OpaqueConversionShaderName))
            {
                family = CapturedAlphaMaterialFamily.LilToon;
                alphaRelevance = LilToonMaterialSemantics.AlphaEvidenceRequest;
                captureSchema = LilToonMaterialSemantics.AlphaEvidenceRequest;
                return true;
            }

            if (UsesFixtureShader(
                    material, PoiyomiFixtureTestBase.FixtureShaderName))
            {
                return VerifiedPoiyomiTestSeams.SelectVerifiedFixtureRequest(
                    material, out family, out alphaRelevance,
                    out captureSchema);
            }

            if (UsesFixtureShader(
                    material, PoiyomiFixtureTestBase.TwoPassFixtureShaderName))
            {
                family = CapturedAlphaMaterialFamily.PoiyomiTwoPass;
                alphaRelevance =
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest;
                captureSchema =
                    PoiyomiMaterialSemantics.TwoPassAlphaEvidenceRequest;
                return true;
            }

            family = CapturedAlphaMaterialFamily.Unsupported;
            alphaRelevance = null;
            captureSchema = null;
            return false;
        }

        /// <summary>
        /// The closed capture for a mixed batch: one capture under the union
        /// request, then per-family source-evidence gathering with vendor
        /// attestation bypassed — the gathered evidence objects are the
        /// production ones; verification simply never runs here, because
        /// every stand-in would fail it. The two arm caps ride the delegate
        /// shape only. This fixture keeps the smallest-cap bucket merge,
        /// because it serves attestation and never sees the build's arm
        /// values.
        /// </summary>
        internal static bool CaptureVerifiedFixtureMaterials(
            IReadOnlyList<Material> materials,
            IReadOnlyList<CapturedAlphaMaterialFamily> families,
            MaterialEvidenceRequest request,
            AlphaPolicyBounds bounds,
            int cutoutRawMipCap,
            int exactRawMipCap,
            out ClosedAlphaCaptureOutcome captured)
        {
            var shaders = new Shader[materials.Count];
            var inputs = new MaterialEvidenceCaptureInput[materials.Count];
            var declaresCutoff = new bool[materials.Count];
            for (var index = 0; index < materials.Count; index++)
            {
                shaders[index] = materials[index] == null
                    ? null
                    : materials[index].shader;
                var predicate = UnityMaterialSemantics
                    .AlphaPredicateRequestFor(
                        materials[index], families[index]);
                inputs[index] = new MaterialEvidenceCaptureInput(
                    materials[index],
                    request,
                    predicate);
                declaresCutoff[index] =
                    UnityMaterialSemantics.PredicateDeclaresCutoff(
                        predicate);
            }

            var evidence = UnityMaterialEvidenceCapture.Capture(
                inputs, bounds);
            var result = new CapturedAlphaMaterial[materials.Count];
            for (var index = 0; index < result.Length; index++)
            {
                var poiyomi = default(PoiyomiSourceEvidence);
                LilToonSourceEvidence lilToon = null;
                LilToonMultiResolutionRecord multiResolution = null;
                var family = families[index];
                if (family == CapturedAlphaMaterialFamily.LilToonMulti)
                {
                    // The profile injection seam the Task 6 verify fixtures
                    // established: the captured evidence resolves against
                    // one test-only container row plus the matching
                    // synthetic identity, with the keyword-request fact the
                    // shared batch request carries. The verdict order, the
                    // stored record, and the family rewrite are the
                    // production ones; only the row source is injected,
                    // so the synthetic identity stays isolated from the
                    // production AdmittedMultiVersions rows.
                    multiResolution = ResolveMultiThroughProfileSeam(
                        evidence[index],
                        request.CaptureKeywords,
                        out family);
                    if (multiResolution.IsResolved)
                    {
                        lilToon = multiResolution.SourceEvidence;
                        // The same resolution-point re-derivation the
                        // production build runs: the container's union
                        // request declares every resolved mode's cutoff,
                        // so the resolved family's own predicate decides.
                        declaresCutoff[index] = UnityMaterialSemantics
                            .PredicateDeclaresCutoff(
                                UnityMaterialSemantics
                                    .AlphaPredicateRequestFor(
                                        materials[index], family));
                    }
                }
                else
                {
                    switch (family)
                    {
                        case CapturedAlphaMaterialFamily.Poiyomi:
                            poiyomi = PoiyomiSourceAttestation
                                .GatherAlphaSourceEvidence(
                                    shaders[index], evidence[index]);
                            break;
                        case CapturedAlphaMaterialFamily.PoiyomiTwoPass:
                            // Both Poiyomi identities verify through one
                            // conjunction, so the gather is the same function
                            // the plain family uses.
                            poiyomi = PoiyomiSourceAttestation
                                .GatherAlphaSourceEvidence(
                                    shaders[index], evidence[index]);
                            break;
                        case CapturedAlphaMaterialFamily.LilToon:
                            lilToon = LilToonSourceAttestation.GatherSourceEvidence(
                                shaders[index], evidence[index]);
                            break;
                        case CapturedAlphaMaterialFamily.LilToonCutout:
                            lilToon = LilToonSourceAttestation
                                .GatherCutoutSourceEvidence(
                                    shaders[index], evidence[index]);
                            break;
                        case CapturedAlphaMaterialFamily.LilToonTransparent:
                            lilToon = LilToonSourceAttestation
                                .GatherTransparentSourceEvidence(
                                    shaders[index], evidence[index]);
                            break;
                    }
                }

                var source = materials[index];
                var names = new CapturedMaterialNames(
                    source != null ? AssetDatabase.GetAssetPath(source) : null,
                    source != null ? source.name : null,
                    source != null && source.shader != null ? source.shader.name : null);
                result[index] = family switch
                {
                    CapturedAlphaMaterialFamily.Unsupported =>
                        new UnsupportedAlphaMaterial(evidence[index], names, declaresCutoff[index]),
                    CapturedAlphaMaterialFamily.Poiyomi or CapturedAlphaMaterialFamily.PoiyomiTwoPass =>
                        new CapturedPoiyomiMaterial(
                            family, evidence[index], poiyomi, names, declaresCutoff[index]),
                    _ => new CapturedLilToonMaterial(
                        family, evidence[index], lilToon, multiResolution, names, declaresCutoff[index]),
                };
            }

            captured = new ClosedAlphaCaptureOutcome(
                result, Array.Empty<int>());
            return true;
        }

        /// <summary>
        /// Resolves one captured Multi material through the profile
        /// injection seam: the synthetic identity evidence and the test-only
        /// row that match by construction, named after the container the
        /// captured evidence carries. A refusal keeps the Multi family,
        /// exactly as the production hub stores it.
        /// </summary>
        private static LilToonMultiResolutionRecord
            ResolveMultiThroughProfileSeam(
                CapturedMaterialEvidence evidence,
                bool keywordsRequested,
                out CapturedAlphaMaterialFamily family)
        {
            var containerName = evidence.HasShaderName
                ? evidence.ShaderName
                : LilToonMultiResolutionTests.BaseContainerName;
            var sourceEvidence =
                LilToonMultiResolutionTests.MatchingSourceEvidence(
                    containerName);
            var resolved = LilToonMultiResolution.Resolve(
                evidence,
                sourceEvidence,
                LilToonMultiResolutionTests.MatchingProfile(containerName),
                keywordsRequested,
                out var variant,
                out _,
                out var refusal);
            family = CapturedLilToonMaterial.FamilyFor(variant);
            if (!resolved)
            {
                return LilToonMultiResolutionRecord.Refused(refusal);
            }

            return LilToonMultiResolutionRecord.Admitted(sourceEvidence);
        }

        /// <summary>
        /// Alpha-only resolution routed per family to the four production
        /// interpreters; a material no fixture family attests is
        /// all-Unknown, the conservative answer.
        /// </summary>
        internal static CapturedAlphaSemantics VerifiedAlphaOnly(
            CapturedAlphaMaterial material)
        {
            AlphaUnknownReason unknownReason;
            SemanticOutput<ScalarSemanticValue> alpha;
            switch (material.Family)
            {
                case CapturedAlphaMaterialFamily.Poiyomi:
                    alpha = PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                        material.Evidence, out unknownReason);
                    break;
                case CapturedAlphaMaterialFamily.PoiyomiTwoPass:
                    alpha = PoiyomiMaterialSemantics
                        .InterpretVerifiedTwoPassAlpha(
                            material.Evidence, out unknownReason);
                    break;
                case CapturedAlphaMaterialFamily.LilToon:
                    alpha = LilToonMaterialSemantics.InterpretVerifiedAlpha(
                        material.Evidence, out unknownReason);
                    break;
                case CapturedAlphaMaterialFamily.LilToonCutout:
                    alpha = LilToonCutoutMaterialSemantics
                        .InterpretVerifiedCutoutAlpha(
                            material.Evidence, out unknownReason);
                    break;
                case CapturedAlphaMaterialFamily.LilToonTransparent:
                    alpha = LilToonTransparentMaterialSemantics
                        .InterpretVerifiedTransparentAlpha(
                            material.Evidence, out unknownReason);
                    break;
                default:
                    // Production parity: a material no family selects is
                    // all-Unknown, and the report names the shader the
                    // capture recorded.
                    return new CapturedAlphaSemantics(
                        MaterialSemantics.AllUnknown(),
                        AlphaUnknownReason.UnsupportedShader(
                            material.ShaderName));
            }

            return new CapturedAlphaSemantics(
                new MaterialSemantics(alpha),
                unknownReason);
        }

        /// <summary>
        /// The fifth verified-fixture seam, substituting only the
        /// cutout-family opaque-conversion step for one admitted material:
        /// effective render state, real <c>LilToonCutoutSourceEligibility</c>
        /// eligibility, and the real canonical clone recipe with the
        /// tuple-carrying opaque stand-in shader passed as the attested
        /// target. Only the source-identity check and the production
        /// target-asset resolution are skipped, because no stand-in can pass
        /// the former and the vendor package is absent from this project —
        /// exactly the reason the other verified seams exist. Admission,
        /// relevance resolution, planning, validation, finalization, the
        /// sweep and the apply boundary are the production code in every
        /// caller.
        /// </summary>
        internal static bool VerifiedConversion(
            Material live,
            CapturedMaterialEvidence derived,
            bool allowDepthTestChange,
            Material preparedOpaque,
            out Material opaque,
            out LilToonOpaqueConversionRefusal refusal,
            out bool depthTestDivergence)
        {
            return VerifiedOpaqueConversion(
                LilToonCutoutSourceEligibility.EvaluateVerifiedEligibility,
                live,
                derived,
                allowDepthTestChange,
                preparedOpaque,
                out opaque,
                out refusal,
                out depthTestDivergence);
        }

        /// <summary>
        /// The verified-fixture seam for the transparent conversion family
        /// — the exact shape of <see cref="VerifiedConversion"/> with the
        /// transparent eligibility substituted: effective render state,
        /// real <c>LilToonTransparentSourceEligibility</c> eligibility, and
        /// the same canonical clone recipe with the tuple-carrying opaque
        /// stand-in shader passed as the attested target. Only the
        /// source-identity check and the production target-asset resolution
        /// are skipped, exactly as for the cutout seam.
        /// </summary>
        internal static bool VerifiedTransparentConversionStep(
            Material live,
            CapturedMaterialEvidence derived,
            bool allowDepthTestChange,
            Material preparedOpaque,
            out Material opaque,
            out LilToonOpaqueConversionRefusal refusal,
            out bool depthTestDivergence)
        {
            return VerifiedOpaqueConversion(
                LilToonTransparentSourceEligibility.EvaluateVerifiedEligibility,
                live,
                derived,
                allowDepthTestChange,
                preparedOpaque,
                out opaque,
                out refusal,
                out depthTestDivergence);
        }

        /// <summary>
        /// The shared body of the two conversion seams: effective render
        /// state, the caller's family eligibility evaluation, and the real
        /// canonical clone recipe with the tuple-carrying opaque stand-in
        /// shader passed as the attested target. Only the source-identity
        /// check and the production target-asset resolution are skipped,
        /// because no stand-in can pass the former and the vendor package
        /// is absent from this project — exactly the reason the other
        /// verified seams exist.
        /// </summary>
        private static bool VerifiedOpaqueConversion(
            Func<
                CapturedMaterialEvidence,
                int,
                string,
                bool,
                LilToonOpaqueConversionEligibility> evaluateEligibility,
            Material live,
            CapturedMaterialEvidence derived,
            bool allowDepthTestChange,
            Material preparedOpaque,
            out Material opaque,
            out LilToonOpaqueConversionRefusal refusal,
            out bool depthTestDivergence)
        {
            EffectiveRenderState.ReadEffectiveRenderState(
                live, out var queue, out var renderType);
            var eligibility = evaluateEligibility(
                derived, queue, renderType, allowDepthTestChange);
            // The tuple-carrying opaque stand-in is the attested target.
            return AlphaSeparationMaterialConverter.TryMapLilToonOutcome(
                eligibility,
                () => preparedOpaque ??
                    LilToonOpaqueTarget.PrepareCanonicalOpaqueClone(
                        live, Shader.Find(
                            LilToonFixtureTestBase
                                .OpaqueConversionShaderName),
                        UnityMaterialEvidenceCapture.CaptureWithoutPredicate),
                out opaque, out refusal, out depthTestDivergence);
        }

        /// <summary>
        /// Fixtures are matched by shader reference: the material's shader
        /// must be the very shader object the fixture name resolves to.
        /// </summary>
        private static bool UsesFixtureShader(
            Material material,
            string fixtureShaderName)
        {
            if (material == null || material.shader == null)
            {
                return false;
            }

            var fixture = Shader.Find(fixtureShaderName);
            return fixture != null && fixture == material.shader;
        }

        // --- D3 approved-range vendor fixture -------------------------------
        //
        // The production capture derives the package version from the
        // installed package, so an approval routing test that runs the real
        // capture needs a shader the package database answers for. The
        // embedded stand-in package below declares an approved, non-row
        // lilToon version, and its stand-in digests mismatch every measured
        // pin by construction: a byte-changed in-range install.

        /// <summary>The embedded package's own name.</summary>
        internal const string ApprovedRangeVendorPackageName =
            "com.alrauna.amuse.tests.vendor";

        /// <summary>
        /// The default declared package version: an approved, non-row
        /// version, one patch past the newest admitted row. It pairs that
        /// row for the attestation-side pins and rides the version-keyed
        /// routing arms in the pipeline fixtures. Deriving it from the row
        /// list keeps it outside the rows through every future admission,
        /// so no test edit ships with a new row (spec B3, amended
        /// 2026-10-20). The scope's constructor takes another version, so
        /// a boundary test can install the same package out of range.
        /// </summary>
        internal static readonly string ApprovedRangeVendorVersion =
            ApprovedWitnessVersion();

        /// <summary>
        /// The version the given number of patches past the newest
        /// admitted row. Strictly past the newest row by construction, so
        /// it is never a row itself and always pairs that row.
        /// </summary>
        internal static string ApprovedWitnessVersion(int patchesPast = 1)
        {
            var rows = LilToonSourceAttestation.AdmittedRows();
            var newest = Version.Parse(rows[rows.Count - 1].Version);
            return new Version(
                newest.Major, newest.Minor, newest.Build + patchesPast)
                .ToString();
        }

        private static string ApprovedRangeVendorFolder()
        {
            return Path.Combine(
                Path.GetDirectoryName(Application.dataPath),
                "Packages",
                ApprovedRangeVendorPackageName);
        }

        private const string CheckedInCutoutConversionShaderPath =
            "Packages/com.alrauna.amuse/Tests/Editor/Semantics/LilToon/" +
            "LilToonCutoutConversionTest.shader";

        /// <summary>
        /// One test's embedded vendor package: the package manifest plus
        /// any stand-in shaders the test installs. Registration rides the
        /// package client's resolve, which completes on editor updates, so
        /// a test yields until <see cref="IsRegistered"/> answers true.
        /// TearDown removes the folder and re-resolves, which unregisters
        /// the package again.
        /// </summary>
        internal sealed class ApprovedRangeVendorScope
        {
            private const string ManifestFileName = "package.json";
            private const string CutoutShaderFileName = "VendorCutout.shader";

            private readonly string manifestVersion;

            /// <summary>
            /// Uses the approved in-range default version. A boundary test
            /// passes its own version to pin the range edge.
            /// </summary>
            internal ApprovedRangeVendorScope()
                : this(ApprovedRangeVendorVersion)
            {
            }

            /// <summary>
            /// Uses the given manifest version, so the same embedded
            /// package can stand in for an out-of-range install.
            /// </summary>
            internal ApprovedRangeVendorScope(string manifestVersion)
            {
                this.manifestVersion = manifestVersion;
            }

            private static string CutoutShaderProjectPath
                => "Packages/" + ApprovedRangeVendorPackageName + "/" +
                    CutoutShaderFileName;

            /// <summary>
            /// The vendor cutout stand-in carries the plain vendor cutout
            /// name, so the production family classification admits it with
            /// no selector seam. The name is shared with the real installed
            /// vendor asset by design. Every consumer resolves the fixture
            /// by shader instance or asset path, never by name lookup.
            /// </summary>
            internal const string CutoutShaderName = "Hidden/lilToonCutout";

            /// <summary>
            /// The imported cutout stand-in, or null before registration.
            /// </summary>
            internal Shader CutoutShader
                => AssetDatabase.LoadAssetAtPath<Shader>(
                    CutoutShaderProjectPath);

            /// <summary>
            /// Writes the manifest and the cutout stand-in shader into the
            /// embedded package folder. No import happens here: the package
            /// is not registered yet, so the database cannot import the
            /// file. The schema is the checked-in cutout conversion
            /// fixture's, with only the shader name substituted: one
            /// executable specification, two assets.
            /// </summary>
            internal void InstallCutoutShader()
            {
                WriteManifest();
                var sourceFullPath = Path.Combine(
                    Path.GetDirectoryName(Application.dataPath),
                    CheckedInCutoutConversionShaderPath);
                File.WriteAllText(
                    Path.Combine(ApprovedRangeVendorFolder(),
                        CutoutShaderFileName),
                    File.ReadAllText(sourceFullPath).Replace(
                        "Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest",
                        CutoutShaderName));
            }

            /// <summary>
            /// True once the package database answers for the installed
            /// fixture shader, so the production gather's package read
            /// presents the declared version.
            /// </summary>
            internal bool IsRegistered()
            {
                return CutoutShader != null &&
                    UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                        CutoutShaderProjectPath) != null;
            }

            /// <summary>
            /// Asks the package client to register the embedded package.
            /// The resolve and the refresh complete on editor updates, so
            /// the caller yields before asking <see cref="IsRegistered"/>.
            /// </summary>
            internal void RequestRegistration()
            {
                WriteManifest();
                UnityEditor.PackageManager.Client.Resolve();
                AssetDatabase.Refresh();
            }

            /// <summary>
            /// Removes the package folder, then re-resolves so the package
            /// database unregisters it. Safe to call when nothing exists.
            /// </summary>
            internal void TearDown()
            {
                var folder = ApprovedRangeVendorFolder();
                if (!Directory.Exists(folder))
                {
                    return;
                }

                Directory.Delete(folder, true);
                if (File.Exists(folder + ".meta"))
                {
                    File.Delete(folder + ".meta");
                }

                AssetDatabase.Refresh();
                UnityEditor.PackageManager.Client.Resolve();
            }

            private void WriteManifest()
            {
                var folder = ApprovedRangeVendorFolder();
                Directory.CreateDirectory(folder);
                var manifestPath = Path.Combine(folder, ManifestFileName);
                if (File.Exists(manifestPath))
                {
                    return;
                }

                File.WriteAllText(
                    manifestPath,
                    "{\"name\":\"" + ApprovedRangeVendorPackageName +
                    "\",\"version\":\"" + manifestVersion +
                    "\",\"displayName\":\"AMUSE approved-range test vendor\"}");
            }
        }
    }
}
