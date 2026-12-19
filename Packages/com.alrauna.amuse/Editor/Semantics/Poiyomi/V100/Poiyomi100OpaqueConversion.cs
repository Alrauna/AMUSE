using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The opaque conversion of the Poiyomi Toon 10.0 main shader: the
    /// attested and admitted 10.0 material takes the vendor Opaque
    /// preset except for premultiplication, on a clone that keeps its
    /// shader. The Two Pass shader never converts.
    /// <para>
    /// The recipe is the <c>_Mode</c> value 0 action list in both
    /// releases (line 48 of each file): 22 property writes,
    /// the render queue 2000, and the RenderType tag Opaque, plus
    /// <c>_Mode</c> itself (P10-AS-037). The reference preset equals
    /// the 9.3 one, but the writes and proof obligations do not. See
    /// 2026-12-19 Poiyomi 10.0 final proof review, P10-AS-035 and
    /// P10-AS-039 in docs/decisions.md, Attestation.
    /// </para>
    /// <para>
    /// 10.0.32 adds a fifth Main cutoff in EarlyZ (:16249). The
    /// opaque preset forces alpha one and cutoff zero. The reviewed
    /// gates exclude later alpha changes, so the moved triangle also
    /// survives this depth pass. The extra Two Pass cutoff (:16381)
    /// follows first Base, not the second pass cutoff. Two Pass remains
    /// ineligible for conversion (2026-12-19 Poiyomi 10.0.32 admission,
    /// P10-AS-043).
    /// </para>
    /// </summary>
    internal static class Poiyomi100OpaqueConversion
    {
        private static readonly (string Property, float Value)[] CanonicalOpaqueTuple =
        {
            (Poiyomi100Properties.Mode, 0f),
            (Poiyomi100Properties.AlphaForceOpaque, 1f),
            (Poiyomi100Properties.BlendOp, 0f),
            (Poiyomi100Properties.BlendOpAlpha, 4f),
            (Poiyomi100Properties.Cutoff, 0f),
            (Poiyomi100Properties.SrcBlend, 1f),
            (Poiyomi100Properties.DstBlend, 0f),
            (Poiyomi100Properties.SrcBlendAlpha, 1f),
            (Poiyomi100Properties.DstBlendAlpha, 1f),
            ("_AddSrcBlend", 1f),
            ("_AddDstBlend", 1f),
            ("_AddSrcBlendAlpha", 0f),
            ("_AddDstBlendAlpha", 1f),
            (Poiyomi100Properties.AlphaToCoverage, 0f),
            ("_ZWrite", 1f),
            ("_ZTest", 4f),
            ("_AlphaPremultiply", 0f),
            ("_OutlineSrcBlend", 1f),
            ("_OutlineDstBlend", 0f),
            ("_OutlineSrcBlendAlpha", 1f),
            ("_OutlineDstBlendAlpha", 0f),
            ("_OutlineBlendOp", 0f),
            ("_OutlineBlendOpAlpha", 4f),
        };

        internal static IReadOnlyList<(string Property, float Value)>
            CanonicalOpaqueProperties { get; } =
                new ReadOnlyCollection<(string, float)>(CanonicalOpaqueTuple);

        // Base, Add and Outline multiply color before force-opaque and
        // cutout (:38536, :58538, :74636). Retain that operation, even
        // for folded triangles. Its input need not equal output alpha.
        internal static readonly (string Property, float Value)[] OpaqueWrites =
            Array.FindAll(CanonicalOpaqueTuple, pair => pair.Property != "_AlphaPremultiply");

        internal const string AddOperation = "_AddBlendOp";
        internal const string AlphaBoost = "_AlphaBoostFA";

        private static readonly string[] ConversionSchema = BuildConversionSchema();

        /// <summary>
        /// Capture the preset and the two ForwardAdd inputs. Only a
        /// Transparent source needs the extra binding proof.
        /// </summary>
        internal static MaterialEvidenceRequest ConversionEvidenceRequest { get; } =
            new MaterialEvidenceRequest(
                shaderName: true,
                activeColorSpace: false,
                presenceProperties: ConversionSchema,
                scalarProperties: BuildScalarProperties(),
                colorProperties: Array.Empty<string>(),
                vectorProperties: Array.Empty<string>(),
                textureProperties:
                    Array.Empty<TexturePropertyEvidenceRequest>());

        internal static readonly MaterialEvidenceRequest WriteRequest =
            new MaterialEvidenceRequest(false, false, Array.Empty<string>(),
                Array.ConvertAll(OpaqueWrites, pair => pair.Property),
                Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<TexturePropertyEvidenceRequest>());

        internal static readonly MaterialEvidenceRequest AddOperationRequest =
            ForwardAddRequest(AddOperation);

        internal static readonly MaterialEvidenceRequest AlphaBoostRequest =
            ForwardAddRequest(AlphaBoost);

        private static MaterialEvidenceRequest ForwardAddRequest(string scalar) =>
            new MaterialEvidenceRequest(false, false, Array.Empty<string>(),
                new[] { scalar }, Array.Empty<string>(), Array.Empty<string>(),
                Array.Empty<TexturePropertyEvidenceRequest>());

        /// <summary>
        /// The eligibility of already captured evidence that passed
        /// <see cref="TryVerifyConversionIdentity"/>. Keep the base
        /// eligibility order and require a neutral ForwardAdd multiplier
        /// when changing the branch that applies it.
        /// </summary>
        internal static PoiyomiOpaqueConversionEligibility EvaluateVerifiedEligibility(
            CapturedMaterialEvidence evidence,
            int effectiveRenderQueue,
            string effectiveRenderType,
            bool allowDepthTestChange = false)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));

            var eligibility = PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                evidence,
                effectiveRenderQueue,
                effectiveRenderType,
                allowDepthTestChange);
            if (eligibility.Outcome != PoiyomiOpaqueConversionOutcome.Convertible)
            {
                return eligibility;
            }

            if (!ForwardAddIsSafe(evidence))
            {
                return PoiyomiOpaqueConversionEligibility.Refused(
                    PoiyomiOpaqueConversionRefusal.UnsupportedForwardAddBlendEquation);
            }

            return PoiyomiOpaqueConversionEligibility.Convertible(eligibility.DepthTestDivergence);
        }

        // :58705-58714. Only Transparent skips the multiplication with
        // Max. Other operations never apply the boost. Cutout and opaque
        // both set alpha to one before applying it.
        internal static bool ForwardAddIsSafe(CapturedMaterialEvidence evidence) =>
            evidence.TryGetScalar(Poiyomi100Properties.Mode, out var mode) &&
            (mode != 3f || (evidence.TryGetScalar(AddOperation, out var operation) &&
                            EvidenceGates.IsFinite(operation) && (operation != 4f || HasUnitBoost(evidence))));

        internal static bool HasUnitBoost(CapturedMaterialEvidence evidence) =>
            evidence.TryGetScalar(AlphaBoost, out var boost) && EvidenceGates.IsFinite(boost) && boost >= 1f;

        /// <summary>
        /// The conversion source gate: the 10.0 alpha identity over the
        /// conversion schema.
        /// </summary>
        internal static bool TryVerifyConversionIdentity(
            in PoiyomiSourceEvidence evidence,
            out PoiyomiSemanticDiagnostic diagnostic)
        {
            return Poiyomi100MaterialSemantics.TryVerifyTenZeroAlphaIdentity(
                evidence, out diagnostic);
        }

        internal static PoiyomiSourceEvidence GatherConversionSourceEvidence(
            UnityEngine.Shader shader,
            CapturedMaterialEvidence evidence)
        {
            return PoiyomiSourceAttestation.GatherSourceEvidence(
                shader, evidence, ConversionSchema);
        }

        internal static bool TryFindNonCanonicalFact(
            UnityEngine.Material candidate,
            out string factName)
        {
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));

            return CanonicalOpaqueVerification.TryFindNonCanonicalFact(
                candidate, OpaqueWrites, out factName);
        }

        /// <summary>
        /// Clones the source, writes the recipe, and reads back every
        /// canonical fact. The source is never written, and nothing is
        /// saved.
        /// </summary>
        internal static UnityEngine.Material PrepareCanonicalOpaqueClone(
            UnityEngine.Material source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));

            return CanonicalOpaqueVerification.PrepareCanonicalClone(
                source,
                null,
                OpaqueWrites,
                null,
                clone => clone.GetFloat("_AlphaPremultiply") == source.GetFloat("_AlphaPremultiply")
                    ? null : "_AlphaPremultiply",
                "Generated opaque material did not preserve the source shader.");
        }

        private static string[] BuildConversionSchema()
        {
            var schema = new string[CanonicalOpaqueTuple.Length];
            for (var index = 0; index < CanonicalOpaqueTuple.Length; index++)
            {
                schema[index] = CanonicalOpaqueTuple[index].Property;
            }

            return schema;
        }

        private static string[] BuildScalarProperties()
        {
            var scalars = new string[ConversionSchema.Length + 3];
            Array.Copy(ConversionSchema, scalars, ConversionSchema.Length);
            scalars[ConversionSchema.Length] =
                Poiyomi100Properties.ShaderOptimizerEnabled;
            scalars[ConversionSchema.Length + 1] = AddOperation;
            scalars[ConversionSchema.Length + 2] = AlphaBoost;
            return scalars;
        }
    }
}
