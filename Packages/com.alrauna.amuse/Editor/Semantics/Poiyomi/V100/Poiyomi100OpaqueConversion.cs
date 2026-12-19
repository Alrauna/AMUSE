using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The opaque conversion of the Poiyomi Toon 10.0 main shader: the
    /// attested and admitted 10.0 material is normalized to the
    /// vendor's own Opaque preset, on a transient clone that keeps its
    /// shader. The Two Pass shader never converts.
    /// <para>
    /// The recipe is the <c>_Mode</c> value 0 action list in both
    /// releases (line 48 of each file): 22 property writes,
    /// the render queue 2000, and the RenderType tag Opaque, plus
    /// <c>_Mode</c> itself (P10-AS-037). The review found every fact the
    /// 9.3 eligibility argument stands on in the 10.0 text unchanged: the
    /// cutoff <c>clip(alpha - _Cutoff)</c> in four passes of 10.0.29
    /// (:38790, :58698, :74750, :82170), the premultiply in three passes
    /// (:38536, :58538, :74636), the pass blend states, and an add pass
    /// whose new color scaling is the identity at alpha one (:58711,
    /// P10-AS-038, P10-AS-039). The eligibility therefore evaluates the
    /// same pure rule over the 10.0 recipe, which a test pins to the
    /// installed preset and to the 9.3 recipe
    /// (2026-12-18 Poiyomi 10.0 alpha review, docs/decisions.md
    /// "Attestation").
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

        private static readonly string[] ConversionSchema = BuildConversionSchema();

        /// <summary>
        /// The conversion's own request: the recipe properties as the
        /// presence schema and the scalars, plus the locked-state flag
        /// the source gatherer reads.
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

        /// <summary>
        /// The eligibility of already captured evidence that passed
        /// <see cref="TryVerifyConversionIdentity"/>. The rule is the
        /// reviewed one: AlreadyOpaque, then premultiply, coverage, depth
        /// test, base blend, add blend, outline blend, and clip, over the
        /// recipe properties above.
        /// </summary>
        internal static PoiyomiOpaqueConversionEligibility EvaluateVerifiedEligibility(
            CapturedMaterialEvidence evidence,
            int effectiveRenderQueue,
            string effectiveRenderType,
            bool allowDepthTestChange = false)
        {
            if (evidence == null) throw new ArgumentNullException(nameof(evidence));

            return PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                evidence,
                effectiveRenderQueue,
                effectiveRenderType,
                allowDepthTestChange);
        }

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
                candidate, CanonicalOpaqueTuple, out factName);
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
                CanonicalOpaqueTuple,
                _ => { },
                _ => null,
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
            var scalars = new string[ConversionSchema.Length + 1];
            Array.Copy(ConversionSchema, scalars, ConversionSchema.Length);
            scalars[ConversionSchema.Length] =
                Poiyomi100Properties.ShaderOptimizerEnabled;
            return scalars;
        }
    }
}
