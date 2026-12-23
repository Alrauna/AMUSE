namespace Alrauna.Amuse.Editor.Core.Semantics
{
    /// <summary>
    /// Why a material's alpha has no proven answer. The report names this
    /// reason so the author can act on it; classification never reads it.
    /// Closed on purpose: every value has its own report sentence, and a
    /// new value without a sentence fails the report completeness tests.
    /// </summary>
    internal enum AlphaUnknownKind
    {
        /// <summary>
        /// The material's shader names no family AMUSE knows, so no frontend
        /// answers for it at all.
        /// </summary>
        UnsupportedShader,

        /// <summary>
        /// The material names a known family, but its source identity does
        /// not attest: a wrong version, a digest mismatch, or a locked
        /// serialization whose original shader cannot be resolved.
        /// </summary>
        UnattestedShader,

        /// <summary>
        /// An attested material uses a shader feature the family frontend
        /// does not model. <see cref="AlphaUnknownReason.Feature"/> names it
        /// in words and <see cref="AlphaUnknownReason.Property"/> names the
        /// exact shader property that carries it.
        /// </summary>
        UnsupportedFeature,

        /// <summary>
        /// A lilToon Multi material refused at the Multi resolution point.
        /// <see cref="AlphaUnknownReason.Feature"/> names the refusal value
        /// in words, for example "clipping canceller enabled".
        /// </summary>
        UnsupportedMultiState,

        /// <summary>
        /// A supported vendor feature is active and the family retains the
        /// material by rule. <see cref="AlphaUnknownReason.Feature"/> names the
        /// feature in words and <see cref="AlphaUnknownReason.Property"/> names
        /// the exact shader property, exactly like UnsupportedFeature. The
        /// slot refusal value differs: retention, not missing support.
        /// </summary>
        FeatureRetention,

        /// <summary>
        /// The material's shader source matches a measured Poiyomi 10.0
        /// row, but no alpha frontend has reviewed that row yet. 10.0
        /// does not reuse the 9.3 alpha rules, so the alpha stays Unknown
        /// (2026-12-17 Poiyomi 10.0 row measurement, docs/decisions.md
        /// "Attestation").
        /// </summary>
        RowNotAdmittedForAlpha,
    }

    /// <summary>
    /// One immutable answer to "why is this alpha unknown". Built by the
    /// frontends when they answer Unknown, and carried unchanged to the
    /// slot-refusal report. A reason is evidence about a refusal, never an
    /// input to a proof.
    /// </summary>
    internal sealed record AlphaUnknownReason
    {
        internal AlphaUnknownKind Kind { get; }

        /// <summary>The feature in plain words, for example "Dissolve".
        /// For UnsupportedMultiState it names the refusal value in words.
        /// Non-null for UnsupportedFeature, UnsupportedMultiState, and
        /// FeatureRetention. Null for every other kind.</summary>
        internal string Feature { get; }

        /// <summary>The exact shader property that carries the feature, for
        /// example "_DissolveParams". Non-null for UnsupportedFeature and
        /// FeatureRetention. Null for every other kind.</summary>
        internal string Property { get; }

        /// <summary>The live shader name captured at capture time. Set for
        /// the three shader kinds (UnsupportedShader, UnattestedShader, and
        /// RowNotAdmittedForAlpha), null for every other kind.</summary>
        internal string ShaderName { get; }

        private AlphaUnknownReason(
            AlphaUnknownKind kind,
            string feature,
            string property,
            string shaderName)
        {
            Kind = kind;
            Feature = feature;
            Property = property;
            ShaderName = shaderName;
        }

        internal static AlphaUnknownReason UnsupportedShader(
            string shaderName)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.UnsupportedShader, null, null, shaderName);
        }

        internal static AlphaUnknownReason UnattestedShader(
            string shaderName)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.UnattestedShader, null, null, shaderName);
        }

        internal static AlphaUnknownReason UnsupportedFeature(
            string feature, string property)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.UnsupportedFeature, feature, property, null);
        }

        internal static AlphaUnknownReason FeatureRetention(
            string feature, string property)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.FeatureRetention, feature, property, null);
        }

        internal static AlphaUnknownReason UnsupportedMultiState(
            string feature)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.UnsupportedMultiState, feature, null, null);
        }

        internal static AlphaUnknownReason RowNotAdmittedForAlpha(
            string shaderName)
        {
            return new AlphaUnknownReason(
                AlphaUnknownKind.RowNotAdmittedForAlpha,
                null,
                null,
                shaderName);
        }
    }
}
