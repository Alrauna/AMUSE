using System;
using System.Collections.Generic;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;
using TextureWrapMode = Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode;
using BigInteger = System.Numerics.BigInteger;

namespace Alrauna.Amuse.Editor.Core.Analysis
{
    internal static class TriangleAlphaClassifier
    {
        internal const int MaxSupportRegions = 65536;

        // The clamp walks translate the triangle per candidate so the
        // support box sits on the square from -1 to 1, and the gate at
        // this constant bounds every translated coordinate. The repeat
        // walks consult the pre-filter only on hulls of exactly three
        // vertices. Such a hull comes from float-decoded UVs, whose
        // texel coordinates are dyadic rationals with an odd core of at
        // most 36 bits, so the conversion to doubles loses no bits. The
        // MaxSupportRegions window budget caps every separating-axis
        // product near twice 65536, so the whole rounding stack stays
        // near 1e-10, one order under the 1e-9 separation margin in
        // EdgeSeparates, and a support box that touches the triangle is
        // never reported as separated. Mapped walks never consult the
        // pre-filter on transformed coordinates: a nonzero envelope
        // expands the hull past three vertices, and the walk requires
        // exactly three. The pre-filter is sound on every reachable
        // input. This closes the open question recorded by D3 of the
        // 2026-10-15 deferred minors design. The two stand-down guards
        // in TriangleAlphaClassifierTests pin the contract: the
        // falsifier flips its witness into a loud ProvenOpaque failure
        // if a later change makes the coordinate conversion or the axis
        // test lossy past this bound, for example float32 intermediates,
        // or corrupts the texel scale or repeat normalization.
        private const double PreFilterSafeCoordinateBound = 256;

        /// <summary>
        /// Classifies with the per-polygon noise density policy, decoding
        /// the triangle's position validity first. The decoding overload
        /// below is the precomputed form a mip loop uses.
        /// </summary>
        internal static TriangleAlphaOutcome Classify(
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            TextureSampling sampling,
            AlphaUvEnvelope envelope,
            int maxNoiseTexelPercent)
        {
            var uv = default(UvDecodeCache);
            return Classify(
                triangle, texture, sampling, envelope, maxNoiseTexelPercent,
                ExactUvGeometry.DecodePositionValidity(triangle), ref uv);
        }

        /// <summary>
        /// Classifies with the per-polygon noise density policy. A policy
        /// of zero keeps erasure inert. An erased texel then behaves
        /// exactly like a witness byte. A positive policy lets an erased
        /// texel skip the witness check only when the erased share of
        /// the consulted texels stays at or under the policy.
        /// <para>
        /// The position validity — vertex finiteness and the exact
        /// degeneracy verdict — is mip-invariant, so a caller classifying a
        /// chain decodes it once per triangle and passes the record here
        /// for every level. The record keeps the malformed-geometry
        /// contract: a recorded non-finite vertex still throws from this
        /// entry, exactly as the per-level validation it replaced did.
        /// The UV decode is mip-invariant too: <paramref name="uv"/> holds
        /// it for one triangle across every level, and the walk fills it
        /// on first use.
        /// </para>
        /// </summary>
        internal static TriangleAlphaOutcome Classify(
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            TextureSampling sampling,
            AlphaUvEnvelope envelope,
            int maxNoiseTexelPercent,
            TrianglePositionValidity positionValidity,
            ref UvDecodeCache uv)
        {
            if (texture == null)
            {
                throw new ArgumentNullException(nameof(texture));
            }
            ValidateDensityPolicy(maxNoiseTexelPercent);
            if (!positionValidity.PositionsFinite)
            {
                throw new ArgumentException(
                    "Geometry positions must be finite.",
                    nameof(triangle));
            }

            if (positionValidity.IsDegenerate)
            {
                return TriangleAlphaOutcome.Unknown;
            }
            if (!triangle.HasUv0)
            {
                return TriangleAlphaOutcome.Unknown;
            }

            ValidateFinite(triangle.Uv0, nameof(triangle.Uv0));
            ValidateFinite(triangle.Uv1, nameof(triangle.Uv1));
            ValidateFinite(triangle.Uv2, nameof(triangle.Uv2));
            if (texture.IsFullyOpaque)
            {
                return TriangleAlphaOutcome.ProvenOpaque;
            }
            if (texture.IsFullyNonOpaque)
            {
                return TriangleAlphaOutcome.MustRemainTransparent;
            }

            // Anisotropy averages an elongated footprint that no per-filter
            // envelope model bounds, so it must be decided before any filter
            // dispatch: a level that is neither fully opaque nor fully
            // non-opaque - the fast paths above answered those - stays
            // unknown, and the chain conjunction then admits an anisotropic
            // triangle only when every level is fully opaque, which is
            // exactly the anisotropic soundness condition.
            if (sampling.Aniso == TextureAnisoMode.Anisotropic)
            {
                return TriangleAlphaOutcome.Unknown;
            }

            // Trilinear's within-level footprint is the bilinear one; the
            // between-level blend of the two adjacent selected levels is
            // monotone, and the chain conjunction in the resolver proves both
            // operands, so the bilinear per-level verdict carries over.
            if (!TryGetFootprint(sampling, out var footprint))
            {
                return TriangleAlphaOutcome.Unknown;
            }

            return ClassifyFootprint(
                footprint, ref uv, triangle, texture, envelope,
                maxNoiseTexelPercent);
        }

        /// <summary>
        /// Classifies one triangle's mapped mask term saturate(r * s + v)
        /// under the same filter dispatch as the raw path, decoding the
        /// triangle's position validity first. The precomputed form below
        /// is what a mip loop uses.
        /// </summary>
        internal static TriangleAlphaOutcome ClassifyMapped(
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            TextureSampling sampling,
            AlphaUvEnvelope envelope,
            AffineAlphaMap map)
        {
            var uv = default(UvDecodeCache);
            return ClassifyMapped(
                triangle, texture, sampling, envelope, map,
                ExactUvGeometry.DecodePositionValidity(triangle), ref uv);
        }

        /// <summary>
        /// Classifies one triangle's mapped mask term saturate(r * s + v)
        /// under the same filter dispatch as the raw path. The walk answers
        /// one question: does the triangle's contributing domain contain a
        /// texel below byte 255? The field contract then bounds the filtered
        /// red to [0, 1) on a witness and exactly 1 without one, so the map
        /// evaluated at the red bounds 0 and 1 decides the level. Mirror and
        /// MirrorOnce wrap answer Unknown like the raw dispatcher: floor
        /// division tiling names different texels than mirror reflection,
        /// so the repeat walk cannot bound a mirror footprint. Erased
        /// texels always count as witnesses: their red is unknown in [0, 1),
        /// and the raw erasure-substitution policy is a statement about the
        /// raw witness verdict, not about a red value this proof reads.
        /// <para>
        /// The position validity is mip-invariant and is decoded once per
        /// triangle by the chain caller; a recorded non-finite vertex still
        /// throws from this entry, exactly as the per-level validation it
        /// replaced did. The UV decode rides <paramref name="uv"/> the same
        /// way.
        /// </para>
        /// </summary>
        internal static TriangleAlphaOutcome ClassifyMapped(
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            TextureSampling sampling,
            AlphaUvEnvelope envelope,
            AffineAlphaMap map,
            TrianglePositionValidity positionValidity,
            ref UvDecodeCache uv)
        {
            if (texture == null)
            {
                throw new ArgumentNullException(nameof(texture));
            }
            if (map.Equals(default(AffineAlphaMap)))
            {
                throw new ArgumentException(
                    "A never-constructed map cannot classify: the zero " +
                    "scale pair routes to the constant arm and FromBinary32 " +
                    "refuses it.",
                    nameof(map));
            }
            ValidateDensityPolicy(0);
            if (!positionValidity.PositionsFinite)
            {
                throw new ArgumentException(
                    "Geometry positions must be finite.",
                    nameof(triangle));
            }

            if (positionValidity.IsDegenerate)
            {
                return TriangleAlphaOutcome.Unknown;
            }
            if (!triangle.HasUv0)
            {
                return TriangleAlphaOutcome.Unknown;
            }

            ValidateFinite(triangle.Uv0, nameof(triangle.Uv0));
            ValidateFinite(triangle.Uv1, nameof(triangle.Uv1));
            ValidateFinite(triangle.Uv2, nameof(triangle.Uv2));

            if (texture.IsFullyOpaque)
            {
                return DecideMapped(map, witness: false);
            }
            if (texture.IsFullyNonOpaque)
            {
                return DecideMapped(map, witness: true);
            }

            if (sampling.Aniso == TextureAnisoMode.Anisotropic)
            {
                return TriangleAlphaOutcome.Unknown;
            }

            if (!TryGetFootprint(sampling, out var footprint))
            {
                return TriangleAlphaOutcome.Unknown;
            }

            return DecideMapped(
                map,
                HasMappedWitness(footprint, ref uv, triangle, texture, envelope));
        }

        /// <summary>
        /// The mapped three-way lattice on the map's endpoint envelope: a
        /// lower bound at exactly one proves the term one everywhere; an
        /// upper bound below one proves the term below one everywhere; the
        /// rest is unknown. A witness spans the red interval, and both
        /// orders are monotone in r with the direction set by the scale
        /// sign, so the witness arm envelopes both endpoint evaluations
        /// instead of assuming which endpoint holds the extreme. A
        /// no-witness red is exactly one, a single point evaluation.
        /// </summary>
        private static TriangleAlphaOutcome DecideMapped(
            AffineAlphaMap map,
            bool witness)
        {
            if (witness)
            {
                var atZero = map.Evaluate(0f);
                var atOne = map.Evaluate(1f);
                var lower = Math.Min(atZero.Lower, atOne.Lower);
                var upper = Math.Max(atZero.Upper, atOne.Upper);
                if (lower == 1f)
                {
                    return TriangleAlphaOutcome.ProvenOpaque;
                }
                if (upper < 1f)
                {
                    return TriangleAlphaOutcome.MustRemainTransparent;
                }
            }
            else
            {
                var atOne = map.Evaluate(1f);
                if (atOne.Lower == 1f)
                {
                    return TriangleAlphaOutcome.ProvenOpaque;
                }
                if (atOne.Upper < 1f)
                {
                    return TriangleAlphaOutcome.MustRemainTransparent;
                }
            }
            return TriangleAlphaOutcome.Unknown;
        }

        /// <summary>
        /// The four sampling footprints the walks support. Each one names a
        /// candidate window rule, a texel fold, a pre-filter box, and a
        /// support interval. Trilinear walks the bilinear footprint.
        /// </summary>
        private enum Footprint
        {
            PointClamp,
            PointRepeat,
            BilinearClamp,
            BilinearRepeat,
        }

        /// <summary>
        /// Maps a sampling state to its footprint. Mirror and MirrorOnce
        /// wrap, and any other filter, have no footprint and answer
        /// Unknown: floor division tiling names different texels than
        /// mirror reflection.
        /// </summary>
        private static bool TryGetFootprint(
            TextureSampling sampling,
            out Footprint footprint)
        {
            footprint = default;
            var repeat = sampling.Wrap == TextureWrapMode.Repeat;
            if (!repeat && sampling.Wrap != TextureWrapMode.Clamp)
            {
                return false;
            }

            switch (sampling.Filter)
            {
                case TextureFilterMode.Point:
                    footprint = repeat
                        ? Footprint.PointRepeat
                        : Footprint.PointClamp;
                    return true;
                case TextureFilterMode.Bilinear:
                case TextureFilterMode.Trilinear:
                    footprint = repeat
                        ? Footprint.BilinearRepeat
                        : Footprint.BilinearClamp;
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The candidate window of one triangle on one level: the domain,
        /// the index bounds, and the pre-filter vertices. Repeat bounds are
        /// unwrapped indices; clamp bounds are texel indices.
        /// </summary>
        private readonly struct CandidateWindow
        {
            internal readonly Footprint Footprint;
            internal readonly AlphaTextureData Texture;
            internal readonly ExactUvDomain Domain;
            internal readonly int MinimumX;
            internal readonly int MaximumX;
            internal readonly int MinimumY;
            internal readonly int MaximumY;
            internal readonly bool CanPreFilter;
            internal readonly double V0x;
            internal readonly double V0y;
            internal readonly double V1x;
            internal readonly double V1y;
            internal readonly double V2x;
            internal readonly double V2y;

            internal CandidateWindow(
                Footprint footprint,
                AlphaTextureData texture,
                ExactUvDomain domain,
                int minimumX,
                int maximumX,
                int minimumY,
                int maximumY)
            {
                Footprint = footprint;
                Texture = texture;
                Domain = domain;
                MinimumX = minimumX;
                MaximumX = maximumX;
                MinimumY = minimumY;
                MaximumY = maximumY;
                CanPreFilter = domain.Vertices.Count == 3;
                V0x = V0y = V1x = V1y = V2x = V2y = 0;
                if (CanPreFilter)
                {
                    ExtractTexelVertices(
                        domain,
                        out V0x, out V0y,
                        out V1x, out V1y,
                        out V2x, out V2y);
                }
            }

            internal bool Wraps =>
                Footprint == Footprint.PointRepeat ||
                Footprint == Footprint.BilinearRepeat;
        }

        /// <summary>
        /// Builds the candidate window of one footprint. It returns false
        /// when the window is unbounded: a cell index past the int range,
        /// a bound that would roll the walk loop over, or more candidates
        /// than <see cref="MaxSupportRegions"/>. The classified walk then
        /// answers Unknown, and the mapped walk answers witness.
        /// </summary>
        private static bool TryOpenWindow(
            Footprint footprint,
            ref UvDecodeCache uv,
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            AlphaUvEnvelope envelope,
            out CandidateWindow window)
        {
            window = default;
            var domain = ExactUvGeometry.CreateTextureScaledDomain(
                ref uv, triangle, texture.Width, texture.Height, envelope);
            if (footprint == Footprint.PointClamp ||
                footprint == Footprint.BilinearClamp)
            {
                var minimumX = PointClampIndex(
                    ExactUvGeometry.Minimum(domain, true),
                    texture.Width,
                    domain.TexelScale);
                var maximumX = PointClampIndex(
                    ExactUvGeometry.Maximum(domain, true),
                    texture.Width,
                    domain.TexelScale);
                var minimumY = PointClampIndex(
                    ExactUvGeometry.Minimum(domain, false),
                    texture.Height,
                    domain.TexelScale);
                var maximumY = PointClampIndex(
                    ExactUvGeometry.Maximum(domain, false),
                    texture.Height,
                    domain.TexelScale);
                if (footprint == Footprint.BilinearClamp)
                {
                    // The bilinear footprint reaches one texel past the
                    // point window on each side, inside the texture.
                    minimumX = Math.Max(0, minimumX - 1);
                    maximumX = Math.Min(texture.Width - 1, maximumX + 1);
                    minimumY = Math.Max(0, minimumY - 1);
                    maximumY = Math.Min(texture.Height - 1, maximumY + 1);
                }

                var candidateCount = (long)(maximumX - minimumX + 1) *
                                     (maximumY - minimumY + 1);
                if (candidateCount > MaxSupportRegions)
                {
                    return false;
                }

                window = new CandidateWindow(
                    footprint, texture, domain,
                    minimumX, maximumX, minimumY, maximumY);
                return true;
            }

            domain = ExactUvGeometry.NormalizeRepeat(
                domain, texture.Width, texture.Height);
            if (!TryGetCellIndex(
                    ExactUvGeometry.Minimum(domain, true),
                    domain.TexelScale,
                    out var minCellX) ||
                !TryGetCellIndex(
                    ExactUvGeometry.Maximum(domain, true),
                    domain.TexelScale,
                    out var maxCellX) ||
                !TryGetCellIndex(
                    ExactUvGeometry.Minimum(domain, false),
                    domain.TexelScale,
                    out var minCellY) ||
                !TryGetCellIndex(
                    ExactUvGeometry.Maximum(domain, false),
                    domain.TexelScale,
                    out var maxCellY))
            {
                return false;
            }

            if (minCellX <= int.MinValue || maxCellX >= int.MaxValue ||
                minCellY <= int.MinValue || maxCellY >= int.MaxValue)
            {
                return false;
            }

            var minimumCellX = minCellX;
            var maximumCellX = maxCellX;
            var minimumCellY = minCellY;
            var maximumCellY = maxCellY;
            if (footprint == Footprint.BilinearRepeat)
            {
                // The bilinear footprint reaches one cell past the point
                // window on each side.
                minimumCellX = minCellX - 1;
                maximumCellX = maxCellX + 1;
                minimumCellY = minCellY - 1;
                maximumCellY = maxCellY + 1;
                if (minimumCellX <= int.MinValue || maximumCellX >= int.MaxValue ||
                    minimumCellY <= int.MinValue || maximumCellY >= int.MaxValue)
                {
                    return false;
                }
            }

            var spanX = (long)maximumCellX - minimumCellX + 1L;
            var spanY = (long)maximumCellY - minimumCellY + 1L;
            if (spanX <= 0L || spanY <= 0L ||
                spanX > MaxSupportRegions || spanY > MaxSupportRegions ||
                spanX * spanY > MaxSupportRegions)
            {
                return false;
            }

            window = new CandidateWindow(
                footprint, texture, domain,
                minimumCellX, maximumCellX, minimumCellY, maximumCellY);
            return true;
        }

        /// <summary>
        /// Classifies one triangle on one level through its footprint
        /// window. A policy of zero keeps the plain walk. A positive policy
        /// collects the existence verdict and the density evidence in one
        /// walk, and falls back to the full count only when the collected
        /// share could still flip the verdict.
        /// </summary>
        private static TriangleAlphaOutcome ClassifyFootprint(
            Footprint footprint,
            ref UvDecodeCache uv,
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            AlphaUvEnvelope envelope,
            int maxNoiseTexelPercent)
        {
            if (!TryOpenWindow(
                    footprint, ref uv, triangle, texture, envelope,
                    out var window))
            {
                return TriangleAlphaOutcome.Unknown;
            }

            // The density gate decides whether erased texels act as
            // witnesses. A policy of zero keeps the plain walk: erased
            // texels stay witnesses, and no density evidence is collected.
            if (maxNoiseTexelPercent == 0)
            {
                return HasWitness(window, false)
                    ? TriangleAlphaOutcome.MustRemainTransparent
                    : TriangleAlphaOutcome.ProvenOpaque;
            }

            // The gate is on: one walk collects the existence verdict and
            // the density evidence together. Opaque texels never witness,
            // so they stay unconsulted here. A consulted mid byte witnesses
            // under either substitution verdict, so the walk returns on it
            // at once. A consulted erased texel is only a candidate: it
            // witnesses when substitution fails, and the substitution share
            // is not known until the window has been fully walked.
            var consulted = 0L;
            var erased = 0L;
            for (var unwrappedY = window.MinimumY; unwrappedY <= window.MaximumY; unwrappedY++)
            {
                var y = FoldY(window, unwrappedY);
                for (var unwrappedX = window.MinimumX; unwrappedX <= window.MaximumX; unwrappedX++)
                {
                    var alpha = texture.GetAlpha(FoldX(window, unwrappedX), y);
                    if (alpha == byte.MaxValue)
                    {
                        continue;
                    }
                    if (PreFilterRejects(window, unwrappedX, unwrappedY))
                    {
                        continue;
                    }
                    if (!Contributes(window, unwrappedX, unwrappedY))
                    {
                        continue;
                    }
                    consulted++;
                    if (alpha == AlphaTextureData.ErasedFlag)
                    {
                        erased++;
                        continue;
                    }
                    return TriangleAlphaOutcome.MustRemainTransparent;
                }
            }

            // Every consulted texel that reached the counters is an erased
            // candidate: the mid bytes returned above. When the collected
            // share meets the policy, the full count meets it too, because
            // the full count also consults opaque texels. No witness
            // remains, so the window proves opaque.
            if (erased * 100 <= (long)maxNoiseTexelPercent * consulted)
            {
                return TriangleAlphaOutcome.ProvenOpaque;
            }

            // The collected share exceeds the policy, so a candidate could
            // flip the verdict: the opaque consults may pull the share back
            // to or under the cap. The fallback decides with the full count
            // and the plain walk, exactly as the old two-pass did.
            var substituteErased = SubstitutesErasedTexels(
                window, maxNoiseTexelPercent);
            return HasWitness(window, substituteErased)
                ? TriangleAlphaOutcome.MustRemainTransparent
                : TriangleAlphaOutcome.ProvenOpaque;
        }

        /// <summary>
        /// The mapped mirror of <see cref="ClassifyFootprint"/>: the same
        /// window and interval intersection, but the walk only asks whether
        /// one contributing texel stores a byte below the opaque maximum.
        /// Erased texels count as witnesses: the raw substitution policy
        /// speaks to the raw witness verdict, not to a red value this proof
        /// reads. An unbounded window cannot claim a bounded witness set,
        /// so it returns true: the witness bound that keeps red in [0, 1)
        /// and the decision honest through the map.
        /// </summary>
        private static bool HasMappedWitness(
            Footprint footprint,
            ref UvDecodeCache uv,
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            AlphaUvEnvelope envelope)
        {
            return !TryOpenWindow(
                       footprint, ref uv, triangle, texture, envelope,
                       out var window) ||
                   HasWitness(window, false);
        }

        /// <summary>
        /// The mapped witness walk for one sampling state. A sampling state
        /// with no footprint answers witness, the sound unknown.
        /// </summary>
        internal static bool HasMappedWitness(
            TriangleAlphaInput triangle,
            AlphaTextureData texture,
            TextureSampling sampling,
            AlphaUvEnvelope envelope)
        {
            var uv = default(UvDecodeCache);
            return !TryGetFootprint(sampling, out var footprint) ||
                   HasMappedWitness(footprint, ref uv, triangle, texture, envelope);
        }

        /// <summary>
        /// The existence walk: one pass over the candidate window. Opaque
        /// texels never witness. An erased texel witnesses unless
        /// substitution skips it. The pre-filter stands down on clamp edges.
        /// </summary>
        private static bool HasWitness(
            in CandidateWindow window,
            bool substituteErased)
        {
            for (var unwrappedY = window.MinimumY; unwrappedY <= window.MaximumY; unwrappedY++)
            {
                var y = FoldY(window, unwrappedY);
                for (var unwrappedX = window.MinimumX; unwrappedX <= window.MaximumX; unwrappedX++)
                {
                    var alpha = window.Texture.GetAlpha(FoldX(window, unwrappedX), y);
                    if (alpha == byte.MaxValue)
                    {
                        continue;
                    }
                    if (alpha == AlphaTextureData.ErasedFlag && substituteErased)
                    {
                        continue;
                    }
                    if (PreFilterRejects(window, unwrappedX, unwrappedY))
                    {
                        continue;
                    }
                    if (Contributes(window, unwrappedX, unwrappedY))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Decides whether the erased texels in the candidate window
        /// substitute for witnesses. The gate counts every candidate whose
        /// support interval intersects the domain. Opaque candidates count
        /// too. Erasure substitutes when the erased share of the consulted
        /// candidates stays at or under the policy. Equality moves. The
        /// collection walk runs first, so this full count runs only when
        /// the collected share exceeds the policy and the verdict could
        /// still flip.
        /// </summary>
        private static bool SubstitutesErasedTexels(
            in CandidateWindow window,
            int maxNoiseTexelPercent)
        {
            if (!WindowHoldsErasedTexel(window))
            {
                return false;
            }

            var consulted = 0L;
            var erased = 0L;
            for (var unwrappedY = window.MinimumY; unwrappedY <= window.MaximumY; unwrappedY++)
            {
                var y = FoldY(window, unwrappedY);
                for (var unwrappedX = window.MinimumX; unwrappedX <= window.MaximumX; unwrappedX++)
                {
                    if (!Contributes(window, unwrappedX, unwrappedY))
                    {
                        continue;
                    }
                    consulted++;
                    if (window.Texture.GetAlpha(FoldX(window, unwrappedX), y) ==
                        AlphaTextureData.ErasedFlag)
                    {
                        erased++;
                    }
                }
            }

            return erased * 100 <= (long)maxNoiseTexelPercent * consulted;
        }

        /// <summary>
        /// Reports whether any texel under the candidate window stores the
        /// erased flag. A repeat window may span several texture tiles, so
        /// the walk folds every unwrapped index back onto the stored texels.
        /// The density pre-pass walks the window once for this check. This
        /// avoids the exact intersection count when the window holds no
        /// erasure.
        /// </summary>
        private static bool WindowHoldsErasedTexel(in CandidateWindow window)
        {
            for (var unwrappedY = window.MinimumY; unwrappedY <= window.MaximumY; unwrappedY++)
            {
                var y = FoldY(window, unwrappedY);
                for (var unwrappedX = window.MinimumX; unwrappedX <= window.MaximumX; unwrappedX++)
                {
                    if (window.Texture.GetAlpha(FoldX(window, unwrappedX), y) ==
                        AlphaTextureData.ErasedFlag)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static int FoldX(in CandidateWindow window, int unwrappedX)
        {
            return window.Wraps
                ? ExactUvGeometry.FloorMod(unwrappedX, window.Texture.Width)
                : unwrappedX;
        }

        private static int FoldY(in CandidateWindow window, int unwrappedY)
        {
            return window.Wraps
                ? ExactUvGeometry.FloorMod(unwrappedY, window.Texture.Height)
                : unwrappedY;
        }

        /// <summary>
        /// The cheap rejection before the exact intersection. It answers
        /// true only when the support box and the triangle are certainly
        /// separated. A clamp edge texel's exact support interval is a half
        /// line or the whole line at width or height one, so the finite
        /// pre-filter box may not decide for it while the triangle reaches
        /// past the box edge: past the first support edge at the first
        /// index, past the last support edge at the last index. Every
        /// repeat support interval is bounded, so a repeat box never needs
        /// a clamp edge guard.
        /// </summary>
        private static bool PreFilterRejects(
            in CandidateWindow window,
            int unwrappedX,
            int unwrappedY)
        {
            if (!window.CanPreFilter)
            {
                return false;
            }

            switch (window.Footprint)
            {
                case Footprint.PointRepeat:
                    return !ConservativeBilinearSupportOverlapsTriangle(
                        unwrappedX, unwrappedX + 1,
                        unwrappedY, unwrappedY + 1,
                        window.V0x, window.V0y,
                        window.V1x, window.V1y,
                        window.V2x, window.V2y);
                case Footprint.BilinearRepeat:
                    return !ConservativeBilinearSupportOverlapsTriangle(
                        unwrappedX - 0.5, unwrappedX + 1.5,
                        unwrappedY - 0.5, unwrappedY + 1.5,
                        window.V0x, window.V0y,
                        window.V1x, window.V1y,
                        window.V2x, window.V2y);
            }

            // Clamp: the point support edge sits on the texel edge and its
            // box spans half a texel each way. The bilinear support edge
            // sits half a texel further out, and its box spans one texel.
            var edge = window.Footprint == Footprint.PointClamp ? 0.0 : -0.5;
            var half = window.Footprint == Footprint.PointClamp ? 0.5 : 1.0;
            var width = window.Texture.Width;
            var height = window.Texture.Height;
            var isBoundary = width == 1 || height == 1 ||
                             (unwrappedX == 0 && (window.V0x < edge || window.V1x < edge || window.V2x < edge)) ||
                             (unwrappedX == width - 1 && (window.V0x > width + edge || window.V1x > width + edge || window.V2x > width + edge)) ||
                             (unwrappedY == 0 && (window.V0y < edge || window.V1y < edge || window.V2y < edge)) ||
                             (unwrappedY == height - 1 && (window.V0y > height + edge || window.V1y > height + edge || window.V2y > height + edge));
            // The translated extraction returns false past the proven
            // bound. Then no cheap rejection happens, and the exact
            // intersection test decides alone.
            return !isBoundary &&
                   TryExtractTexelVerticesRelativeToCandidate(
                       window.Domain, unwrappedX, unwrappedY,
                       out var c0x, out var c0y,
                       out var c1x, out var c1y,
                       out var c2x, out var c2y) &&
                   !ConservativeBilinearSupportOverlapsTriangle(
                       -half, half, -half, half,
                       c0x, c0y, c1x, c1y, c2x, c2y);
        }

        /// <summary>
        /// The exact test: whether the support interval of the candidate
        /// intersects the domain.
        /// </summary>
        private static bool Contributes(
            in CandidateWindow window,
            int unwrappedX,
            int unwrappedY)
        {
            var scale = window.Domain.TexelScale;
            var width = window.Texture.Width;
            var height = window.Texture.Height;
            switch (window.Footprint)
            {
                case Footprint.PointClamp:
                    return ExactUvGeometry.Intersects(
                        window.Domain,
                        PointClampInterval(unwrappedX, width, scale),
                        PointClampInterval(unwrappedY, height, scale));
                case Footprint.PointRepeat:
                    return ExactUvGeometry.Intersects(
                        window.Domain,
                        PointRepeatInterval(unwrappedX, scale),
                        PointRepeatInterval(unwrappedY, scale));
                case Footprint.BilinearClamp:
                    return ExactUvGeometry.Intersects(
                        window.Domain,
                        BilinearClampInterval(unwrappedX, width, scale),
                        BilinearClampInterval(unwrappedY, height, scale));
                default:
                    return ExactUvGeometry.Intersects(
                        window.Domain,
                        BilinearRepeatInterval(unwrappedX, scale),
                        BilinearRepeatInterval(unwrappedY, scale));
            }
        }

        private static ExactInterval BilinearRepeatInterval(
            int index,
            BigInteger texelScale)
        {
            var halfTexel = texelScale / 2;
            var center = new BigInteger(index) * texelScale;
            return new ExactInterval(
                true,
                new ExactRational(center - halfTexel),
                false,
                true,
                new ExactRational(center + 3 * halfTexel),
                false);
        }

        private static ExactInterval BilinearClampInterval(
            int index,
            int size,
            BigInteger texelScale)
        {
            if (size == 1)
            {
                return new ExactInterval(
                    false,
                    default,
                    false,
                    false,
                    default,
                    false);
            }

            var halfTexel = texelScale / 2;
            if (index == 0)
            {
                return new ExactInterval(
                    false,
                    default,
                    false,
                    true,
                    new ExactRational(3 * halfTexel),
                    false);
            }

            var center = new BigInteger(index) * texelScale;
            if (index == size - 1)
            {
                return new ExactInterval(
                    true,
                    new ExactRational(center - halfTexel),
                    false,
                    false,
                    default,
                    false);
            }
            return new ExactInterval(
                true,
                new ExactRational(center - halfTexel),
                false,
                true,
                new ExactRational(center + 3 * halfTexel),
                false);
        }

        /// <summary>
        /// Conservatively tests whether the bilinear reconstruction support box
        /// can intersect the triangle. Returns false only when the shapes are
        /// definitely separated. Returns true if they overlap or are within
        /// numerical tolerance.
        /// </summary>
        internal static bool ConservativeBilinearSupportOverlapsTriangle(
            double boxMinX, double boxMaxX,
            double boxMinY, double boxMaxY,
            double v0x, double v0y,
            double v1x, double v1y,
            double v2x, double v2y)
        {
            // Axis 1 and 2: AABB check.
            var triMinX = Math.Min(v0x, Math.Min(v1x, v2x));
            var triMaxX = Math.Max(v0x, Math.Max(v1x, v2x));
            if (boxMaxX < triMinX || boxMinX > triMaxX)
            {
                return false;
            }

            var triMinY = Math.Min(v0y, Math.Min(v1y, v2y));
            var triMaxY = Math.Max(v0y, Math.Max(v1y, v2y));
            if (boxMaxY < triMinY || boxMinY > triMaxY)
            {
                return false;
            }

            // Axis 3, 4, 5: Triangle edge normal half planes.
            if (EdgeSeparates(v0x, v0y, v1x, v1y, v2x, v2y, boxMinX, boxMaxX, boxMinY, boxMaxY))
            {
                return false;
            }
            if (EdgeSeparates(v1x, v1y, v2x, v2y, v0x, v0y, boxMinX, boxMaxX, boxMinY, boxMaxY))
            {
                return false;
            }
            if (EdgeSeparates(v2x, v2y, v0x, v0y, v1x, v1y, boxMinX, boxMaxX, boxMinY, boxMaxY))
            {
                return false;
            }

            return true;
        }

        private static bool EdgeSeparates(
            double aX, double aY,
            double bX, double bY,
            double cX, double cY,
            double boxMinX, double boxMaxX,
            double boxMinY, double boxMaxY)
        {
            var nx = -(bY - aY);
            var ny = bX - aX;

            // Sign of third triangle vertex.
            var cDot = nx * (cX - aX) + ny * (cY - aY);
            if (Math.Abs(cDot) < 1e-12)
            {
                return false;
            }

            // Find the box vertex that extends farthest toward the triangle interior.
            // If that extreme box vertex is outside, the whole box is outside.
            var extremeX = cDot > 0 ? (nx >= 0 ? boxMaxX : boxMinX) : (nx >= 0 ? boxMinX : boxMaxX);
            var extremeY = cDot > 0 ? (ny >= 0 ? boxMaxY : boxMinY) : (ny >= 0 ? boxMinY : boxMaxY);

            var extremeDot = nx * (extremeX - aX) + ny * (extremeY - aY);
            if (cDot > 0)
            {
                return extremeDot < -1e-9;
            }

            return extremeDot > 1e-9;
        }

        private static void ExtractTexelVertices(
            ExactUvDomain domain,
            out double v0x, out double v0y,
            out double v1x, out double v1y,
            out double v2x, out double v2y)
        {
            var scale = (double)domain.TexelScale;
            var pt0 = domain.Vertices[0];
            var pt1 = domain.Vertices[1];
            var pt2 = domain.Vertices[2];
            v0x = (double)pt0.X.Numerator / (double)pt0.X.Denominator / scale;
            v0y = (double)pt0.Y.Numerator / (double)pt0.Y.Denominator / scale;
            v1x = (double)pt1.X.Numerator / (double)pt1.X.Denominator / scale;
            v1y = (double)pt1.Y.Numerator / (double)pt1.Y.Denominator / scale;
            v2x = (double)pt2.X.Numerator / (double)pt2.X.Denominator / scale;
            v2y = (double)pt2.Y.Numerator / (double)pt2.Y.Denominator / scale;
        }

        /// <summary>
        /// Extracts the triangle vertices in texel units relative to one
        /// candidate support box center at (x + 0.5, y + 0.5). The
        /// subtraction runs on exact rationals, so the translation adds no
        /// error. The conversion to doubles stays inside the proven error
        /// stack only while every translated magnitude is at or below
        /// PreFilterSafeCoordinateBound. Returns false past that bound, and
        /// the caller then skips the pre-filter and falls through to the
        /// exact intersection test.
        /// </summary>
        private static bool TryExtractTexelVerticesRelativeToCandidate(
            ExactUvDomain domain,
            int x,
            int y,
            out double v0x, out double v0y,
            out double v1x, out double v1y,
            out double v2x, out double v2y)
        {
            var scale = domain.TexelScale;
            var centerX = new ExactRational(2 * (BigInteger)x + 1, 2);
            var centerY = new ExactRational(2 * (BigInteger)y + 1, 2);
            var first = TryTranslatedTexelVertex(
                domain.Vertices[0], scale, centerX, centerY, out v0x, out v0y);
            var second = TryTranslatedTexelVertex(
                domain.Vertices[1], scale, centerX, centerY, out v1x, out v1y);
            var third = TryTranslatedTexelVertex(
                domain.Vertices[2], scale, centerX, centerY, out v2x, out v2y);
            return first && second && third;
        }

        private static bool TryTranslatedTexelVertex(
            ExactUvPoint point,
            BigInteger scale,
            ExactRational centerX,
            ExactRational centerY,
            out double vx,
            out double vy)
        {
            var rx = ExactRational.Subtract(
                ExactRational.Divide(point.X, new ExactRational(scale)),
                centerX);
            var ry = ExactRational.Subtract(
                ExactRational.Divide(point.Y, new ExactRational(scale)),
                centerY);
            vx = (double)rx.Numerator / (double)rx.Denominator;
            vy = (double)ry.Numerator / (double)ry.Denominator;
            return Math.Abs(vx) <= PreFilterSafeCoordinateBound &&
                   Math.Abs(vy) <= PreFilterSafeCoordinateBound;
        }

        private static bool TryGetCellIndex(
            ExactRational coordinate,
            BigInteger texelScale,
            out int index)
        {
            var div = ExactUvGeometry.FloorDiv(
                coordinate.Numerator,
                coordinate.Denominator * texelScale);
            if (div < int.MinValue || div > int.MaxValue)
            {
                index = 0;
                return false;
            }
            index = (int)div;
            return true;
        }

        private static ExactInterval PointRepeatInterval(
            int index,
            BigInteger texelScale)
        {
            var center = new BigInteger(index) * texelScale;
            return new ExactInterval(
                true,
                new ExactRational(center),
                true,
                true,
                new ExactRational(center + texelScale),
                false);
        }

        private static int PointClampIndex(
            ExactRational coordinate,
            int size,
            BigInteger texelScale)
        {
            if (coordinate.CompareTo(new ExactRational(BigInteger.Zero)) <= 0)
            {
                return 0;
            }
            if (coordinate.CompareTo(new ExactRational(size * texelScale)) >= 0)
            {
                return size - 1;
            }
            return (int)(coordinate.Numerator /
                (coordinate.Denominator * texelScale));
        }

        private static ExactInterval PointClampInterval(
            int index,
            int size,
            BigInteger texelScale)
        {
            if (size == 1)
            {
                return new ExactInterval(
                    false,
                    default,
                    false,
                    false,
                    default,
                    false);
            }
            if (index == 0)
            {
                return new ExactInterval(
                    false,
                    default,
                    false,
                    true,
                    new ExactRational(texelScale),
                    false);
            }
            if (index == size - 1)
            {
                return new ExactInterval(
                    true,
                    new ExactRational(index * texelScale),
                    true,
                    false,
                    default,
                    false);
            }
            return new ExactInterval(
                true,
                new ExactRational(index * texelScale),
                true,
                true,
                new ExactRational((index + 1) * texelScale),
                false);
        }

        /// <summary>
        /// The density policy is a percentage. A value above 100 would let
        /// a fully erased consulted set prove a triangle without opaque
        /// evidence. Values outside the range are programming defects, so
        /// the classifier refuses them instead of repairing them.
        /// </summary>
        private static void ValidateDensityPolicy(int maxNoiseTexelPercent)
        {
            if (maxNoiseTexelPercent < 0 || maxNoiseTexelPercent > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(maxNoiseTexelPercent));
            }
        }


        private static void ValidateFinite(Vector2 value, string parameterName)
        {
            if (!IsFinite(value.x) || !IsFinite(value.y))
            {
                throw new ArgumentException("UV0 values must be finite.", parameterName);
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
