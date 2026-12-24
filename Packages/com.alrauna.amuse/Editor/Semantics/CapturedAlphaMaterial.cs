using System;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;

namespace Alrauna.Amuse.Editor.Semantics
{
    internal enum CapturedAlphaMaterialFamily
    {
        Unsupported,
        Poiyomi,

        /// <summary>
        /// The Two Pass generated shader of the pinned Poiyomi frontend. It
        /// routes through the Poiyomi interpreter with its own request, whose
        /// second-family scalars the plain request never names. Opaque
        /// conversion refuses for this family through the existing
        /// unsupported-family default, because the plain conversion recipe
        /// was derived from the plain shader's own preset metadata.
        /// </summary>
        PoiyomiTwoPass,
        LilToon,
        LilToonCutout,
        LilToonTransparent,

        /// <summary>
        /// A supported Multi container between classification and
        /// resolution. The one post-capture resolution point maps an
        /// admitted material onto the resolved regular family, so the
        /// downstream switches never dispatch on this member. It survives
        /// only on a refusal, whose material answers all-Unknown alpha
        /// through the named Multi cause kind.
        /// </summary>
        LilToonMulti,
    }

    internal readonly struct CapturedMaterialNames
    {
        internal string MaterialPath { get; }
        internal string MaterialName { get; }
        internal string ShaderName { get; }

        internal CapturedMaterialNames(
            string materialPath = null,
            string materialName = null,
            string shaderName = null)
        {
            MaterialPath = materialPath;
            MaterialName = materialName;
            ShaderName = shaderName;
        }
    }

    internal abstract class CapturedAlphaMaterial : IAlphaCutoffFacts
    {
        internal abstract CapturedAlphaMaterialFamily Family { get; }
        internal CapturedMaterialEvidence Evidence { get; }
        protected CapturedMaterialNames Names { get; }

        /// <summary>
        /// The named renderer refusal the capture recorded for this
        /// material's recognized locked identity, or None. Recognition
        /// happens once, at capture time, where the live material's
        /// serialization is still readable. When set, a slot that would
        /// refuse this material as semantics-unknown refuses with this
        /// name instead. Every other refusal path ignores it.
        /// </summary>
        internal RendererAnalysisRefusal LockedIdentityRefusal { get; }

        /// <summary>
        /// The material's project asset path, name, and live shader name,
        /// read once at capture time where the live material is still in
        /// hand. Immutable strings, never live references: the evidence
        /// discipline holds. All three are null for a material built by a
        /// path that had no live material, and the path is empty for an
        /// in-memory material, so the report falls back name-first.
        /// </summary>
        internal string MaterialPath => Names.MaterialPath;
        internal string MaterialName => Names.MaterialName;
        internal string ShaderName => Names.ShaderName;

        /// <summary>
        /// Whether the material's own predicate request declares a cutoff
        /// property. The stored family alone cannot answer this: a Poiyomi
        /// cutout preset and a plain preset share one family, and a Multi
        /// container's union request carries every resolved mode's
        /// declaration. Later coverage selection reads this recorded fact
        /// instead of re-deriving the predicate at the far end of capture.
        /// </summary>
        public bool PredicatesDeclareCutoff { get; }

        /// <summary>
        /// Whether the failed capture that produced this sentinel carried
        /// an approved package version with an identity failure. Only the
        /// sentinel builder sets it true. Live captures leave it false.
        /// The preview's cause note routes on it (spec B4).
        /// </summary>
        internal bool CapturedVersionApproved { get; }

        protected CapturedAlphaMaterial(
            CapturedMaterialEvidence evidence,
            CapturedMaterialNames names,
            bool predicatesDeclareCutoff,
            RendererAnalysisRefusal lockedIdentityRefusal = RendererAnalysisRefusal.None,
            bool capturedVersionApproved = false)
        {
            if (!Enum.IsDefined(
                    typeof(RendererAnalysisRefusal),
                    lockedIdentityRefusal))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(lockedIdentityRefusal));
            }

            Evidence = evidence
                ?? throw new ArgumentNullException(nameof(evidence));
            Names = names;
            LockedIdentityRefusal = lockedIdentityRefusal;
            PredicatesDeclareCutoff = predicatesDeclareCutoff;
            CapturedVersionApproved = capturedVersionApproved;
        }

        internal abstract CapturedAlphaMaterial WithEvidence(CapturedMaterialEvidence evidence);
    }

    internal sealed class CapturedLilToonMaterial : CapturedAlphaMaterial
    {
        internal readonly LilToonAlphaIdentity Identity;
        internal override CapturedAlphaMaterialFamily Family => FamilyFor(Identity.Variant);

        internal CapturedLilToonMaterial(
            CapturedAlphaMaterialFamily family,
            CapturedMaterialEvidence evidence,
            LilToonSourceEvidence source,
            LilToonMultiResolutionRecord multiResolution = null,
            CapturedMaterialNames names = default,
            bool predicatesDeclareCutoff = false)
            : base(evidence, names, predicatesDeclareCutoff)
        {
            var variant = family switch
            {
                CapturedAlphaMaterialFamily.LilToon => LilToonAlphaVariant.Opaque,
                CapturedAlphaMaterialFamily.LilToonCutout => LilToonAlphaVariant.Cutout,
                CapturedAlphaMaterialFamily.LilToonTransparent => LilToonAlphaVariant.Transparent,
                CapturedAlphaMaterialFamily.LilToonMulti => LilToonAlphaVariant.UnresolvedMulti,
                _ => throw new ArgumentOutOfRangeException(nameof(family)),
            };
            Identity = new LilToonAlphaIdentity(variant, source, multiResolution);
        }

        internal static CapturedAlphaMaterialFamily FamilyFor(LilToonAlphaVariant variant)
        {
            return variant switch
            {
                LilToonAlphaVariant.Opaque => CapturedAlphaMaterialFamily.LilToon,
                LilToonAlphaVariant.Cutout => CapturedAlphaMaterialFamily.LilToonCutout,
                LilToonAlphaVariant.Transparent => CapturedAlphaMaterialFamily.LilToonTransparent,
                LilToonAlphaVariant.UnresolvedMulti => CapturedAlphaMaterialFamily.LilToonMulti,
                _ => throw new ArgumentOutOfRangeException(nameof(variant)),
            };
        }

        private CapturedLilToonMaterial(CapturedLilToonMaterial original, CapturedMaterialEvidence evidence)
            : base(evidence, original.Names, original.PredicatesDeclareCutoff)
        {
            Identity = original.Identity;
        }

        internal override CapturedAlphaMaterial WithEvidence(CapturedMaterialEvidence evidence)
        {
            return new CapturedLilToonMaterial(this, evidence);
        }
    }

    internal sealed class CapturedPoiyomiMaterial : CapturedAlphaMaterial
    {
        internal readonly PoiyomiAlphaIdentity Identity;
        internal override CapturedAlphaMaterialFamily Family => Identity.IsTwoPass
            ? CapturedAlphaMaterialFamily.PoiyomiTwoPass
            : CapturedAlphaMaterialFamily.Poiyomi;

        internal CapturedPoiyomiMaterial(
            CapturedAlphaMaterialFamily family,
            CapturedMaterialEvidence evidence,
            in PoiyomiSourceEvidence source,
            CapturedMaterialNames names = default,
            bool predicatesDeclareCutoff = false)
            : base(evidence, names, predicatesDeclareCutoff)
        {
            bool twoPass = family switch
            {
                CapturedAlphaMaterialFamily.Poiyomi => false,
                CapturedAlphaMaterialFamily.PoiyomiTwoPass => true,
                _ => throw new ArgumentOutOfRangeException(nameof(family)),
            };
            Identity = new PoiyomiAlphaIdentity(source, twoPass);
        }

        private CapturedPoiyomiMaterial(CapturedPoiyomiMaterial original, CapturedMaterialEvidence evidence)
            : base(evidence, original.Names, original.PredicatesDeclareCutoff)
        {
            Identity = original.Identity;
        }

        internal override CapturedAlphaMaterial WithEvidence(CapturedMaterialEvidence evidence)
        {
            return new CapturedPoiyomiMaterial(this, evidence);
        }
    }

    internal sealed class UnsupportedAlphaMaterial : CapturedAlphaMaterial
    {
        internal override CapturedAlphaMaterialFamily Family => CapturedAlphaMaterialFamily.Unsupported;

        internal UnsupportedAlphaMaterial(
            CapturedMaterialEvidence evidence,
            CapturedMaterialNames names = default,
            bool predicatesDeclareCutoff = false,
            RendererAnalysisRefusal lockedIdentityRefusal = RendererAnalysisRefusal.None,
            bool capturedVersionApproved = false)
            : base(evidence, names,
                predicatesDeclareCutoff, lockedIdentityRefusal, capturedVersionApproved)
        {
        }

        internal override CapturedAlphaMaterial WithEvidence(CapturedMaterialEvidence evidence)
        {
            // Only the original capture-failure sentinel marks an approved version.
            return new UnsupportedAlphaMaterial(
                evidence, Names, PredicatesDeclareCutoff, LockedIdentityRefusal);
        }
    }
}
