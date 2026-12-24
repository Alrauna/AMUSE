using System;

namespace Alrauna.Amuse.Editor.Core.Evidence
{
    internal readonly struct TextureSourceId : IEquatable<TextureSourceId>
    {
        internal string Value { get; }

        internal TextureSourceId(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(
                    "Texture source identity must be non-empty.",
                    nameof(value));
            }

            Value = value;
        }

        public bool Equals(TextureSourceId other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is TextureSourceId other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value == null
                ? 0
                : StringComparer.Ordinal.GetHashCode(Value);
        }
    }

    internal enum TextureFilterMode
    {
        Point,
        Bilinear,

        /// <summary>
        /// Bilinear within the selected level, plus a monotone blend of the
        /// two adjacent levels the hardware selects. The classifier models
        /// the within-level footprint as bilinear; the mip-chain conjunction
        /// supplies both levels' proofs.
        /// </summary>
        Trilinear
    }

    internal enum TextureWrapMode
    {
        Clamp,
        Repeat
    }

    /// <summary>
    /// Whether the texture is sampled anisotropically. Anisotropy averages an
    /// elongated footprint the classifier does not model, so an anisotropic
    /// sample is provable only where the proof no longer needs the footprint:
    /// a fully opaque level answers every possible footprint at once.
    /// </summary>
    internal enum TextureAnisoMode
    {
        None,
        Anisotropic
    }

    internal readonly struct TextureSampling : IEquatable<TextureSampling>
    {
        private const TextureAnisoMode DefaultAniso = TextureAnisoMode.None;
        private const bool DefaultForceAnisotropyEligible = true;

        internal TextureFilterMode Filter { get; }
        internal TextureWrapMode Wrap { get; }
        internal TextureAnisoMode Aniso { get; }

        /// <summary>
        /// Whether the authored sampler could sample this texture
        /// anisotropically at all. Authored level zero is never eligible,
        /// and authored levels of one or above always are. Capture reads
        /// this fact from the import state; a proof policy reads it later.
        /// </summary>
        internal bool ForceAnisotropyEligible { get; }

        /// <summary>
        /// The common sampling shape: no anisotropy.
        /// </summary>
        internal TextureSampling(
            TextureFilterMode filter,
            TextureWrapMode wrap)
            : this(filter, wrap, DefaultAniso)
        {
        }

        internal TextureSampling(
            TextureFilterMode filter,
            TextureWrapMode wrap,
            TextureAnisoMode aniso,
            bool forceAnisotropyEligible = DefaultForceAnisotropyEligible)
        {
            if (!Enum.IsDefined(typeof(TextureFilterMode), filter))
            {
                throw new ArgumentOutOfRangeException(nameof(filter));
            }
            if (!Enum.IsDefined(typeof(TextureWrapMode), wrap))
            {
                throw new ArgumentOutOfRangeException(nameof(wrap));
            }
            if (!Enum.IsDefined(typeof(TextureAnisoMode), aniso))
            {
                throw new ArgumentOutOfRangeException(nameof(aniso));
            }
            if (aniso == TextureAnisoMode.Anisotropic &&
                !forceAnisotropyEligible)
            {
                throw new InvalidOperationException(
                    "An anisotropic sample must stay eligible for forced " +
                    "anisotropy.");
            }

            Filter = filter;
            Wrap = wrap;
            Aniso = aniso;
            ForceAnisotropyEligible = forceAnisotropyEligible;
        }

        public bool Equals(TextureSampling other)
        {
            return Filter == other.Filter && Wrap == other.Wrap &&
                   Aniso == other.Aniso &&
                   ForceAnisotropyEligible == other.ForceAnisotropyEligible;
        }

        public override bool Equals(object obj)
        {
            return obj is TextureSampling other && Equals(other);
        }

        public override int GetHashCode()
        {
            var baseHash = (((int)Filter * 397) ^ (int)Wrap) * 397 ^
                           (int)Aniso;
            return baseHash * 397 ^ (ForceAnisotropyEligible ? 1 : 0);
        }
    }

    internal enum TextureColorInterpretation
    {
        Linear,
        Srgb
    }

    internal enum TextureChannel
    {
        Red,
        Green,
        Blue,
        Alpha
    }
}
