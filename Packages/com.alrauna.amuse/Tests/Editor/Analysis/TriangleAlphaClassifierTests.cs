using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Evidence;
using BigInteger = System.Numerics.BigInteger;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Semantics;
using TextureWrapMode = Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode;
using Alrauna.Amuse.Tests.Editor.ReferenceFixtures;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class TriangleAlphaClassifierTests
    {
        [TestCase("degenerate-triangle")]
        [TestCase("missing-uv0")]
        public void ExplicitUncertaintyMatchesOracle(string caseId)
        {
            AssertCaseMatchesOracle(caseId);
        }

        [Test]
        public void NonFiniteGeometryIsMalformed()
        {
            var triangle = TriangleAlphaInput.MissingUv0(
                new Vector3(float.NaN, 0f, 0f),
                Vector3.right,
                Vector3.up);
            var texture = new AlphaTextureData(1, 1, new byte[] { 255 });

            Assert.Throws<ArgumentException>(() => TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0));
        }

        [TestCase(0, 0, 0)]
        [TestCase(unchecked((int)0x80000000), 0, 0)]
        [TestCase(0x00000001, 1, -149)]
        [TestCase(unchecked((int)0xBFC00000), -3, -1)]
        [TestCase(0x41000000, 1, 3)]
        public void FloatDecoderProducesCanonicalExactDyadic(
            int bits,
            long expectedSignificand,
            int expectedExponent)
        {
            var value = BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
            var decoded = ExactUvGeometry.DecodeFloat(value);

            Assert.That(
                decoded.Significand,
                Is.EqualTo(new BigInteger(expectedSignificand)));
            Assert.That(decoded.Exponent, Is.EqualTo(expectedExponent));
        }

        [Test]
        public void GeometryDegeneracyUsesExactDecodedValues()
        {
            var degenerate = TriangleAlphaInput.MissingUv0(
                Vector3.zero,
                new Vector3(1f, 0.5f, 0.25f),
                new Vector3(2f, 1f, 0.5f));

            Assert.That(
                ExactUvGeometry.IsDegenerateGeometry(degenerate),
                Is.True);
        }

        [TestCase("fully-opaque-texture")]
        [TestCase("alpha-254-boundary")]
        [TestCase("fully-transparent-texture")]
        public void UniformAlphaCasesMatchOracle(string caseId)
        {
            AssertCaseMatchesOracle(caseId);
        }

        [Test]
        public void TextureDataCopiesCallerAlpha()
        {
            var source = new byte[] { 255 };
            var texture = new AlphaTextureData(1, 1, source);

            source[0] = 0;

            Assert.That(texture.GetAlpha(0, 0), Is.EqualTo(255));
            Assert.That(texture.IsFullyOpaque, Is.True);
        }

        [TestCase("mixed-alpha-texture")]
        [TestCase("triangle-in-opaque-region")]
        [TestCase("triangle-in-transparent-region")]
        [TestCase("triangle-crosses-alpha-boundary")]
        [TestCase("mixed-triangle-mesh")]
        [TestCase("outside-uv-clamp")]
        public void PointClampCasesMatchOracle(string caseId)
        {
            AssertCaseMatchesOracle(caseId);
        }

        [Test]
        public void PointClampCollapsedPointInOpaqueCellIsProvenOpaque()
        {
            Assert.That(
                ClassifyPointClamp(
                    new Vector2(0.25f, 0.5f),
                    new Vector2(0.25f, 0.5f),
                    new Vector2(0.25f, 0.5f)),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void PointClampCollapsedLineEnteringNonOpaqueCellRemainsTransparent()
        {
            Assert.That(
                ClassifyPointClamp(
                    new Vector2(0.25f, 0.5f),
                    new Vector2(0.75f, 0.5f),
                    new Vector2(0.25f, 0.5f)),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointClampUpperBoundaryBelongsOnlyToNextCell()
        {
            Assert.That(
                ClassifyPointClamp(
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f),
                    new Vector2(0.5f, 0.5f)),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointRepeatFixtureMatchesOracle()
        {
            AssertCaseMatchesOracle("outside-uv-repeat");
        }

        [TestCase(-4, -1, 0)]
        [TestCase(-5, -2, 3)]
        [TestCase(-3, -1, 1)]
        [TestCase(-1, -1, 3)]
        public void RepeatFloorArithmeticUsesMathematicalFloor(
            int value,
            int expectedQuotient,
            int expectedRemainder)
        {
            Assert.That(
                ExactUvGeometry.FloorDiv(value, 4),
                Is.EqualTo(new BigInteger(expectedQuotient)));
            Assert.That(
                ExactUvGeometry.FloorMod(value, 4),
                Is.EqualTo(expectedRemainder));
        }

        [Test]
        public void PointRepeatNegativeCoordinateWrapsIntoOpaqueTexel()
        {
            Assert.That(
                ClassifyPointRepeat(-0.25f, -0.25f, -0.25f),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void PointRepeatNegativeIntegerSeamSelectsPeriodCellZero()
        {
            Assert.That(
                ClassifyPointRepeat(-1f, -1f, -1f),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void PointRepeatIntegerPeriodTranslationPreservesOutcome()
        {
            var original = ClassifyPointRepeat(0.3f, 0.6f, 0.3f);
            var translated = ClassifyPointRepeat(17.3f, 17.6f, 17.3f, -22.5f);

            Assert.That(translated, Is.EqualTo(original));
        }

        [TestCase(0.1f, 1.3f)]
        [TestCase(0.1f, 10.1f)]
        public void PointRepeatSpanFindsNonOpaqueCell(float minimumU, float maximumU)
        {
            Assert.That(
                ClassifyPointRepeat(minimumU, maximumU, minimumU),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointRepeatOverBudgetMixedSpanIsUnknown()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0.5f),
                new Vector2(40000f, 0.5f),
                new Vector2(0f, 0.5f));
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Repeat), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void BilinearBoundaryFixtureMatchesOracle()
        {
            AssertCaseMatchesOracle("bilinear-filter-boundary");
        }

        [TestCase(0f, "ProvenOpaque")]
        [TestCase(0.1f, "ProvenOpaque")]
        [TestCase(0.25f, "ProvenOpaque")]
        [TestCase(0.375f, "MustRemainTransparent")]
        [TestCase(1f, "MustRemainTransparent")]
        public void BilinearClampPointUsesOnlyPositiveWeightSupport(
            float u,
            string expected)
        {
            Assert.That(ClassifyBilinearClamp(u, u, u).ToString(), Is.EqualTo(expected));
        }

        [Test]
        public void BilinearClampCollapsedLineWhollyOnOpaqueSideIsProvenOpaque()
        {
            Assert.That(
                ClassifyBilinearClamp(0f, 0.25f, 0f),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void BilinearClampOneTexelWideStillChecksVerticalSupport()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.5f, 0.75f),
                new Vector2(0.5f, 0.75f),
                new Vector2(0.5f, 0.75f));
            var texture = new AlphaTextureData(1, 2, new byte[] { 255, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(17f)]
        public void BilinearRepeatSupportCrossesIntegerSeam(float u)
        {
            Assert.That(
                ClassifyBilinearRepeat(u, u, u),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void BilinearRepeatIntegerTranslationPreservesOutcome()
        {
            Assert.That(
                ClassifyBilinearRepeat(0.125f, 0.125f, 0.125f),
                Is.EqualTo(ClassifyBilinearRepeat(19.125f, 19.125f, 19.125f)));
        }

        [Test]
        public void BilinearRepeatOneTexelOpaqueTextureIsProvenOpaque()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(-3f, 4f),
                new Vector2(7f, -8f),
                new Vector2(11f, 12f));
            var texture = new AlphaTextureData(1, 1, new byte[] { 255 });

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void BilinearRepeatOverBudgetMixedSpanIsUnknown()
        {
            Assert.That(
                ClassifyBilinearRepeat(0f, 40000f, 0f),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // --- Falsifier 1: the repeat walk that trusts the pre-filter past its bound ---
        [Test]
        public void RepeatWalkBeyondPreFilterBoundStillAnswersMustRemainTransparent()
        {
            var texture = StandDownRepeatTexture();
            var triangle = StandDownTriangle();
            var repeat = new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat);

            // No-op guards. The witness texel must be non-opaque, and the exact
            // intersection test must reach it. A degenerate fixture could
            // otherwise answer MustRemainTransparent through an empty window or
            // a fully opaque texture, so a later change could silence this case
            // without ever touching the walk it falsifies.
            Assert.That(
                texture.GetAlpha(WitnessTexelX, WitnessTexelY),
                Is.Not.EqualTo(byte.MaxValue));
            AssertStandDownExactOverlap(texture, triangle);

            // Every texel coordinate the walk feeds the pre-filter sits far
            // past the proven bound of 256. The witness is exactly reachable,
            // so only a walk that drops it can answer anything else.
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, repeat, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ClampWalkAtSameMagnitudesKeepsItsVerdictAcrossTheStandDown()
        {
            var texture = StandDownRepeatTexture();
            var triangle = StandDownTriangle();
            var clamp = new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Clamp);

            // The clamp walks translate every candidate and already stand down
            // past the bound, so the exact test decides at these magnitudes
            // before and after the repeat stand-down. The verdict must not move.
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, clamp, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // Repeat stand-down fixture. The texture is a 4093-class width with one
        // non-opaque texel at (2224, 4002). The triangle carries unwrapped
        // texel coordinates from about 2223.4 to 4503, every one of them past
        // the proven coordinate bound of 256. Its lowest edge crosses the
        // bilinear support of the witness texel at the exact distance of about
        // 4.3e-8 texels, a nonzero exact rational inside the error stack the
        // bound comment names, so the exact intersection test still reaches
        // the texel.
        private const int StandDownTextureWidth = 4093;
        private const int StandDownTextureHeight = 4093;
        private const int WitnessTexelX = 2224;
        private const int WitnessTexelY = 4002;

        private static AlphaTextureData StandDownRepeatTexture()
        {
            var alpha = new byte[StandDownTextureWidth * StandDownTextureHeight];
            Array.Fill(alpha, byte.MaxValue);
            alpha[WitnessTexelY * StandDownTextureWidth + WitnessTexelX] = 0;
            return new AlphaTextureData(StandDownTextureWidth, StandDownTextureHeight, alpha);
        }

        private static TriangleAlphaInput StandDownTriangle()
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.543226242f, 0.978133202f),
                new Vector2(1.10017097f, 0.984117806f),
                new Vector2(0.811977744f, 0.981674254f));
        }

        private static void AssertStandDownExactOverlap(
            AlphaTextureData texture,
            TriangleAlphaInput triangle)
        {
            var domain = ExactUvGeometry.NormalizeRepeat(
                ExactUvGeometry.CreateTextureScaledDomain(
                    triangle, texture.Width, texture.Height, AlphaUvEnvelope.Zero),
                texture.Width,
                texture.Height);
            var intervalX = StandDownBilinearFootprintInterval(domain.TexelScale, WitnessTexelX);
            var intervalY = StandDownBilinearFootprintInterval(domain.TexelScale, WitnessTexelY);

            Assert.That(
                ExactUvGeometry.Intersects(domain, intervalX, intervalY),
                Is.True);
        }

        // Mirrors the walk's own repeat footprint: the closed interval from one
        // half texel below the texel center to three half texels above it.
        private static ExactInterval StandDownBilinearFootprintInterval(
            BigInteger texelScale,
            int index)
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

        [Test]
        public void PreFilterRejectsSeparatedTexelSupportBox()
        {
            // Triangle with vertices at (2, 2), (4, 2), (2, 4).
            // Hypotenuse connects (4, 2) to (2, 4), satisfying x + y = 6.
            // Box [3.5, 5.5] x [3.5, 5.5] overlaps the triangle AABB [2, 4] x [2, 4].
            // The box lies strictly outside the hypotenuse because min x + y = 7 > 6.
            // Edge normal separation must reject this disjoint box.
            var separated = TriangleAlphaClassifier.ConservativeBilinearSupportOverlapsTriangle(
                3.5, 5.5,
                3.5, 5.5,
                2.0, 2.0,
                4.0, 2.0,
                2.0, 4.0);

            Assert.That(separated, Is.False);
        }

        [Test]
        public void PreFilterRetainsOverlappingTexelSupportBox()
        {
            // Triangle with vertices at (2, 2), (4, 2), (2, 4).
            // Box [1.5, 3.5] x [1.5, 3.5] contains vertex (2, 2).
            // Overlapping box must return true.
            var overlaps = TriangleAlphaClassifier.ConservativeBilinearSupportOverlapsTriangle(
                1.5, 3.5,
                1.5, 3.5,
                2.0, 2.0,
                4.0, 2.0,
                2.0, 4.0);

            Assert.That(overlaps, Is.True);
        }

        [Test]
        public void PreFilterNeverRejectsBoundaryTouchingTexel()
        {
            // Triangle with vertices at (2, 2), (4, 2), (2, 4).
            // Edge connects (4, 2) to (2, 4) along line x + y = 6.
            // Box [3.0, 5.0] x [3.0, 5.0] touches the hypotenuse at (3, 3).
            // Conservative filter must never reject a boundary point.
            var touches = TriangleAlphaClassifier.ConservativeBilinearSupportOverlapsTriangle(
                3.0, 5.0,
                3.0, 5.0,
                2.0, 2.0,
                4.0, 2.0,
                2.0, 4.0);

            Assert.That(touches, Is.True);

            // Also test a box just outside by less than numerical tolerance 1e-10.
            // The extreme point has x + y = 6.0 + 1e-10.
            // Filter must remain conservative and return true.
            var nearEdge = TriangleAlphaClassifier.ConservativeBilinearSupportOverlapsTriangle(
                3.0 + 5e-11, 5.0,
                3.0 + 5e-11, 5.0,
                2.0, 2.0,
                4.0, 2.0,
                2.0, 4.0);

            Assert.That(nearEdge, Is.True);
        }

        private static TriangleAlphaInput DiagonalTriangle(
            float u0x, float u0y, float u1x, float u1y, float u2x, float u2y)
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(u0x, u0y), new Vector2(u1x, u1y), new Vector2(u2x, u2y));
        }

        private static AlphaTextureData EightByEightOneWitnessTexture()
        {
            var bytes = new byte[64];
            Array.Fill(bytes, (byte)255);
            bytes[27] = 0;
            return new AlphaTextureData(8, 8, bytes);
        }

        [Test]
        public void BilinearClampLargeCoordinateRunMatchesSmallRunVerdict()
        {
            var texture = EightByEightOneWitnessTexture();
            var sampling = new TextureSampling(
                TextureFilterMode.Bilinear, TextureWrapMode.Clamp);

            // Small control: same shape near the origin, vertices in texel
            // units (-8, -8), (10, 10), (-8, 10), so UV units divide by 8.
            var small = TriangleAlphaClassifier.Classify(
                DiagonalTriangle(-1f, -1f, 1.25f, 1.25f, -1f, 1.25f),
                texture, sampling, AlphaUvEnvelope.Zero, 0);

            // Large run: the same shape near plus and minus 16 million texel
            // units, so UV units are the texel units divided by 8.
            // RED note: the plan expected the large run to return
            // ProvenOpaque before the fix. It did not. Witness indices 27,
            // 18, and 36 were tried, then all 64 indices were swept. The
            // large run matched the small run at every index. The plan's
            // diagonal is the line y = x. For that slope the separating
            // axis products cancel exactly in binary64 at these
            // magnitudes, so the old pre-filter cannot misfire here.
            var large = TriangleAlphaClassifier.Classify(
                DiagonalTriangle(
                    -2000000f, -2000000f,
                    2000000.25f, 2000000.25f,
                    -2000000f, 2000000.25f),
                texture, sampling, AlphaUvEnvelope.Zero, 0);

            Assert.That(small, Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
            Assert.That(large, Is.EqualTo(small));
        }

        [Test]
        public void BilinearClampSixteenTexelShiftedRunMatchesSmallRunVerdict()
        {
            var texture = EightByEightOneWitnessTexture();
            var sampling = new TextureSampling(
                TextureFilterMode.Bilinear, TextureWrapMode.Clamp);
            var shifted = TriangleAlphaClassifier.Classify(
                DiagonalTriangle(
                    -1999998f, -1999998f,
                    2000002.25f, 2000002.25f,
                    -1999998f, 2000002.25f),
                texture, sampling, AlphaUvEnvelope.Zero, 0);

            Assert.That(
                shifted, Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // --- A7 widenings: trilinear and anisotropic --------------------

        /// <summary>
        /// Trilinear's within-level footprint model is the bilinear one, so
        /// every bilinear verdict must carry over unchanged.
        /// </summary>
        [Test]
        public void TrilinearClampVerdictMatchesBilinearClamp()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.5f, 0.75f),
                new Vector2(0.5f, 0.75f),
                new Vector2(0.5f, 0.75f));
            var texture = new AlphaTextureData(1, 2, new byte[] { 255, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Trilinear, TextureWrapMode.Clamp),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void TrilinearRepeatVerdictMatchesBilinearRepeat()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(-3f, 4f),
                new Vector2(7f, -8f),
                new Vector2(11f, 12f));
            var texture = new AlphaTextureData(1, 1, new byte[] { 255 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Trilinear, TextureWrapMode.Repeat),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        /// <summary>
        /// An anisotropic footprint is unmodeled, so a level that is neither
        /// fully opaque nor fully non-opaque stays unknown.
        /// </summary>
        [Test]
        public void AnisotropicOnPartlyOpaqueLevelIsUnknown()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.25f, 0.25f),
                new Vector2(0.75f, 0.25f),
                new Vector2(0.25f, 0.75f));
            var texture = new AlphaTextureData(
                2, 2, new byte[] { 255, 255, 0, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Point,
                        TextureWrapMode.Clamp,
                        TextureAnisoMode.Anisotropic),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// The fully-opaque fast path answers before the anisotropic
        /// fallthrough: a fully opaque level proves every possible footprint.
        /// </summary>
        [Test]
        public void AnisotropicOnFullyOpaqueLevelIsProvenOpaque()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.25f, 0.25f),
                new Vector2(0.75f, 0.25f),
                new Vector2(0.25f, 0.75f));
            var texture = new AlphaTextureData(
                2, 2, new byte[] { 255, 255, 255, 255 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Bilinear,
                        TextureWrapMode.Clamp,
                        TextureAnisoMode.Anisotropic),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        /// <summary>
        /// The fully-non-opaque fast path also precedes the anisotropic
        /// fallthrough: an average of values below the cutoff stays below it,
        /// so absorbing remains sound.
        /// </summary>
        [Test]
        public void AnisotropicOnFullyNonOpaqueLevelIsAbsorbed()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.25f, 0.25f),
                new Vector2(0.75f, 0.25f),
                new Vector2(0.25f, 0.75f));
            var texture = new AlphaTextureData(
                2, 2, new byte[] { 0, 0, 0, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Point,
                        TextureWrapMode.Clamp,
                        TextureAnisoMode.Anisotropic),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ReversingWindingAndMatchingUvsPreservesOutcome()
        {
            var texture = new AlphaTextureData(2, 2, new byte[] { 255, 0, 0, 255 });
            var forward = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0.1f, 0.1f),
                new Vector2(0.9f, 0.9f),
                new Vector2(0.55f, 0.65f));
            var reversed = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.up, Vector3.right,
                new Vector2(0.1f, 0.1f),
                new Vector2(0.55f, 0.65f),
                new Vector2(0.9f, 0.9f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(reversed, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaClassifier.Classify(forward, texture, sampling, AlphaUvEnvelope.Zero, 0)));
        }

        [Test]
        public void PointTriangleVerticesInOpaqueCellsStillFindInteriorNonOpaqueCell()
        {
            var texture = new AlphaTextureData(2, 2, new byte[] { 255, 0, 0, 255 });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0.1f, 0.1f),
                new Vector2(0.9f, 0.9f),
                new Vector2(0.55f, 0.65f));

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointClampLongThinTriangleFindsNonOpaqueCell()
        {
            var texture = new AlphaTextureData(4, 1, new byte[] { 255, 255, 0, 255 });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0.1f, 0.5f),
                new Vector2(0.9f, 0.5f),
                new Vector2(0.1f, 0.5001f));

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void VeryLargeRepeatOffsetsPreservePointOutcome()
        {
            var baseline = ClassifyPointRepeat(0.125f, 0.125f, 0.125f);

            Assert.That(
                ClassifyPointRepeat(65536.125f, 65536.125f, 65536.125f),
                Is.EqualTo(baseline));
            Assert.That(
                ClassifyPointRepeat(-65535.875f, -65535.875f, -65535.875f),
                Is.EqualTo(baseline));
        }

        [TestCase("Point")]
        [TestCase("Bilinear")]
        [TestCase("Trilinear")]
        public void RepeatUvCoordinatesExceeding32BitRangeReturnUnknown(string filterMode)
        {
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                new Vector2(1e11f, 0f),
                new Vector2(0f, 1e11f));
            var mode = (TextureFilterMode)Enum.Parse(typeof(TextureFilterMode), filterMode);
            var sampling = new TextureSampling(mode, TextureWrapMode.Repeat);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [TestCase(255, "ProvenOpaque")]
        [TestCase(0, "MustRemainTransparent")]
        public void UniformFastPathPrecedesMixedSpanBudget(
            byte alpha,
            string expected)
        {
            var texture = new AlphaTextureData(1, 1, new[] { alpha });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                Vector2.zero,
                new Vector2(100000f, 100000f),
                new Vector2(-100000f, -100000f));

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat), AlphaUvEnvelope.Zero, 0)
                    .ToString(),
                Is.EqualTo(expected));
        }

        [Test]
        public void MissingUvNeverPromotesPresentUvResult()
        {
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            var present = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0.1f, 0.5f),
                new Vector2(0.2f, 0.5f),
                new Vector2(0.1f, 0.5f));
            var missing = TriangleAlphaInput.MissingUv0(
                Vector3.zero, Vector3.right, Vector3.up);
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(present, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(missing, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void MalformedInputsThrow()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new AlphaTextureData(0, 1, new byte[] { 255 }));
            Assert.Throws<ArgumentException>(
                () => new AlphaTextureData(2, 1, new byte[] { 255 }));

            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            var finite = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                Vector2.zero, Vector2.right, Vector2.up);
            var nonFiniteUv = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(float.PositiveInfinity, 0f), Vector2.right, Vector2.up);

            Assert.Throws<ArgumentOutOfRangeException>(() => TriangleAlphaClassifier.Classify(finite, texture, new TextureSampling((TextureFilterMode)99, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0));
            Assert.Throws<ArgumentException>(() => TriangleAlphaClassifier.Classify(nonFiniteUv, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0));
        }

        [TestCase("Point")]
        [TestCase("Bilinear")]
        public void Alpha254IsNonOpaqueForDirectInputs(string filterMode)
        {
            var texture = new AlphaTextureData(1, 1, new byte[] { 254 });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                Vector2.zero, Vector2.right, Vector2.up);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(
                    filterMode == "Point" ? TextureFilterMode.Point : TextureFilterMode.Bilinear,
                    TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // Task 3 envelope fixtures: each pairs an AlphaUvEnvelope.Zero control
        // with a nonzero envelope against an 8x8 texture holding exactly one
        // non-opaque texel. HalfUvTexel8x8 is half a UV texel per axis
        // (1/16 UV); after the X*width*T conversion it inflates the exact
        // hull by exactly half a domain texel (TexelScale/2).

        private static readonly AlphaUvEnvelope HalfUvTexel8x8 =
            new AlphaUvEnvelope(new ExactRational(1, 16), new ExactRational(1, 16));

        [Test]
        public void PointClampHalfTexelEnvelopeReachesExactlyTheBoundaryCell()
        {
            // TexelScale T = 16 (finest UV exponent -4). The domain spans
            // x in [0, 2.5T] and the non-opaque texel (3, 0) starts at 3T.
            // Only the X*width*T unit conversion moves the hull by T/2 so it
            // touches the closed cell boundary. Falsifies a missing width or
            // missing T factor: X*width moves the hull 0.5 domain units and
            // X*T moves it 1 unit; both stay inside cell 2.
            var texture = Opaque8x8Except(3, 0);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(0.3125f, 0f),
                new Vector2(0f, 0.0625f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointClampNonZeroEnvelopePullsBorderingNonOpaqueCell()
        {
            // TexelScale T = 16. The domain tops out at y = 4.5T; texel
            // (3, 5) begins at 5T. Zero envelope misses it; a T/2 y expansion
            // touches the closed lower boundary of row 5. Falsifies
            // classification that ignores or under-applies the envelope.
            var texture = Opaque8x8Except(3, 5);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.375f, 0.5f),
                new Vector2(0.4375f, 0.5f),
                new Vector2(0.4375f, 0.5625f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointRepeatEnvelopeCrossesPeriodBoundaryToWrappedCell()
        {
            // TexelScale T = 16. The domain spans x in [7T, 7.5T]; the
            // non-opaque texel (0, 3) sits one period away as unwrapped cell
            // x = 8 whose interval [8T, 9T) starts at the boundary the T/2
            // expansion exactly reaches. Falsifies a missing envelope, a
            // missing candidate past the period, or Clamp-instead-of-Repeat
            // ownership of the wrapped cell.
            var texture = Opaque8x8Except(0, 3);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.875f, 0.375f),
                new Vector2(0.9375f, 0.375f),
                new Vector2(0.875f, 0.4375f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Repeat);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void BilinearClampInflatedHullReachesFootprintTexel()
        {
            // TexelScale T = 32. Domain x tops out at 2.25T; texel (3, 4)
            // has the bilinear footprint interval [2.5T, 3.5T). Zero envelope
            // stays half a quarter texel short of the footprint; the T/2
            // x expansion reaches 2.75T inside it. Falsifies classification
            // that lets the envelope shrink the one-texel footprint or
            // ignores the envelope entirely.
            var texture = Opaque8x8Except(3, 4);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.125f, 0.5f),
                new Vector2(0.28125f, 0.5f),
                new Vector2(0.125f, 0.5625f));
            var sampling = new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void BilinearRepeatInflatedHullReachesFootprintAcrossNormalization()
        {
            // TexelScale T = 32. Domain x spans [7T, 7.25T]; texel (0, 2)
            // is the wrapped cell x = 8 with footprint interval
            // [7.5T, 9.5T). Zero envelope misses; the T/2 expansion reaches
            // 7.75T after Repeat normalization. Falsifies classification
            // that drops the wrapped footprint cell or skips inflation.
            var texture = Opaque8x8Except(0, 2);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.875f, 0.25f),
                new Vector2(0.90625f, 0.28125f),
                new Vector2(0.875f, 0.28125f));
            var sampling = new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void PointRepeatEnvelopeInflationExceedsSupportRegionBudget()
        {
            // TexelScale T = 16; the domain spans [0, 255.5T] per axis, so
            // the un-inflated candidate region is exactly 256*256 =
            // MaxSupportRegions and still classifies (the wrapped non-opaque
            // texel (3, 3) lies under the triangle). Inflation by T/2 per
            // side widens the range to 258*258 regions, over budget, and
            // must degrade to Unknown rather than classify unproven.
            var texture = Opaque8x8Except(3, 3);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(31.9375f, 0f),
                new Vector2(0f, 31.9375f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Repeat);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void DegenerateAxisAlignedUvSegmentExpandsToRectangleBeforeClassification()
        {
            // Two distinct UVs leave a two-vertex domain: the horizontal
            // segment from (2T, 4T) to (6T, 4T) with TexelScale T = 4. The
            // T/2 per-corner expansion sweeps the exact rectangle
            // [1.5T, 6.5T] x [3.5T, 4.5T]. Zero envelope classifies the
            // segment alone: texel (1, 3) is missed both in x (the segment
            // starts at its exclusive upper bound 2T) and in y (the segment
            // rides the exclusive upper bound of row 3). Each axis of the
            // expansion is load-bearing: inflating only x still misses the
            // row, inflating only y still misses the column. Falsifies
            // refusal of degenerate UV domains or single-axis expansion.
            var texture = Opaque8x8Except(1, 3);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.25f, 0.5f),
                new Vector2(0.75f, 0.5f),
                new Vector2(0.75f, 0.5f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void DegenerateDiagonalUvSegmentStaysOutsideItsHexagonHull()
        {
            // Two distinct UVs on the diagonal leave the segment from
            // (2T, 2T) to (6T, 6T) with TexelScale T = 4. The T/2
            // per-corner expansion is the exact Minkowski hexagon with
            // vertices (1.5T, 1.5T), (2.5T, 1.5T), (6.5T, 5.5T), (6.5T,
            // 6.5T), (5.5T, 6.5T), (1.5T, 2.5T) — not the bounding
            // rectangle [1.5T, 6.5T]^2. Texel (6, 1) overlaps that
            // rectangle (in [6T, 6.5T] x [1.5T, 2T]) but lies entirely
            // below the hexagon's cut corner, so an exact per-vertex
            // expansion proves the triangle opaque while a bounding-box
            // inflation would sample the texel and return
            // MustRemainTransparent. Falsifies replacing OutwardExpand
            // with bounding-box inflation.
            var texture = Opaque8x8Except(6, 1);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.25f, 0.25f),
                new Vector2(0.75f, 0.75f),
                new Vector2(0.75f, 0.75f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void DegenerateMeshStaysUnknownWithNonZeroEnvelope()
        {
            // A zero-area mesh returns Unknown before any UV-domain or
            // envelope work; a nonzero envelope must not promote it.
            var texture = Opaque8x8Except(3, 3);
            var triangle = TriangleAlphaInput.WithUv0(
                new Vector3(1f, 2f, 3f),
                new Vector3(1f, 2f, 3f),
                new Vector3(1f, 2f, 3f),
                new Vector2(0f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(0f, 0.5f));
            var sampling = new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                TriangleAlphaClassifier.Classify(triangle, texture, sampling, HalfUvTexel8x8, 0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        private static TriangleAlphaOutcome ClassifyBilinearRepeat(
            float u0,
            float u1,
            float u2)
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(u0, 0.5f),
                new Vector2(u1, 0.5f),
                new Vector2(u2, 0.5f));
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            return TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat), AlphaUvEnvelope.Zero, 0);
        }

        private static TriangleAlphaOutcome ClassifyBilinearClamp(
            float u0,
            float u1,
            float u2)
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(u0, 0.5f),
                new Vector2(u1, 0.5f),
                new Vector2(u2, 0.5f));
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            return TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0);
        }

        private static TriangleAlphaOutcome ClassifyPointRepeat(
            float u0,
            float u1,
            float u2,
            float v = 0.5f)
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(u0, v),
                new Vector2(u1, v),
                new Vector2(u2, v));
            var texture = new AlphaTextureData(4, 1, new byte[] { 255, 0, 255, 255 });
            return TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Repeat), AlphaUvEnvelope.Zero, 0);
        }

        private static TriangleAlphaOutcome ClassifyPointClamp(
            Vector2 uv0,
            Vector2 uv1,
            Vector2 uv2)
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                uv0,
                uv1,
                uv2);
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            return TriangleAlphaClassifier.Classify(triangle, texture, new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), AlphaUvEnvelope.Zero, 0);
        }

        // A null density routes the four-argument Classify; a value
        // routes the five-argument Classify with that density policy.
        private static TriangleAlphaOutcome[] ClassifyInputCase(
            FixtureInputCatalog inputs,
            string caseId,
            int? maxNoiseTexelPercent = null)
        {
            var fixtureCase = ReferenceFixtureData.FindCase(inputs, caseId);
            var textureRecord = inputs.textures.Single(item => item.id == fixtureCase.textureId);
            var meshRecord = inputs.meshes.Single(item => item.id == fixtureCase.meshId);
            var texture = new AlphaTextureData(
                textureRecord.width,
                textureRecord.height,
                textureRecord.alpha8BottomToTop
                    .Select(value => checked((byte)value))
                    .ToArray());
            var sampling = new TextureSampling(
                fixtureCase.filterMode == "Point"
                    ? TextureFilterMode.Point
                    : TextureFilterMode.Bilinear,
                fixtureCase.wrapMode == "Clamp"
                    ? TextureWrapMode.Clamp
                    : TextureWrapMode.Repeat);
            var results = new TriangleAlphaOutcome[
                meshRecord.triangleVertexIndices.Length / 3];

            for (var triangleIndex = 0; triangleIndex < results.Length; triangleIndex++)
            {
                var offset = triangleIndex * 3;
                var i0 = meshRecord.triangleVertexIndices[offset];
                var i1 = meshRecord.triangleVertexIndices[offset + 1];
                var i2 = meshRecord.triangleVertexIndices[offset + 2];
                var triangle = CreateTriangleInput(meshRecord, i0, i1, i2);
                results[triangleIndex] = maxNoiseTexelPercent.HasValue
                    ? TriangleAlphaClassifier.Classify(
                        triangle,
                        texture,
                        sampling,
                        AlphaUvEnvelope.Zero,
                        maxNoiseTexelPercent.Value)
                    : TriangleAlphaClassifier.Classify(triangle, texture, sampling, AlphaUvEnvelope.Zero, 0);
            }

            return results;
        }

        private static void AssertCaseMatchesOracle(
            string caseId,
            int? maxNoiseTexelPercent = null)
        {
            var catalogs = ReferenceFixtureData.Load();
            var actual = ClassifyInputCase(catalogs.Inputs, caseId, maxNoiseTexelPercent);
            var expected = ReferenceFixtureData.FindExpectation(
                    catalogs.Expectations,
                    caseId)
                .triangleOutcomes
                .OrderBy(item => item.triangleIndex)
                .Select(item => item.outcome)
                .ToArray();

            CollectionAssert.AreEqual(
                expected,
                actual.Select(item => item.ToString()),
                caseId);
        }

        private static TriangleAlphaInput CreateTriangleInput(
            MeshFixtureRecord mesh,
            int i0,
            int i1,
            int i2)
        {
            var p0 = PositionAt(mesh, i0);
            var p1 = PositionAt(mesh, i1);
            var p2 = PositionAt(mesh, i2);
            if (mesh.uv0Status == "Missing")
            {
                return TriangleAlphaInput.MissingUv0(p0, p1, p2);
            }

            return TriangleAlphaInput.WithUv0(
                p0,
                p1,
                p2,
                UvAt(mesh, i0),
                UvAt(mesh, i1),
                UvAt(mesh, i2));
        }

        private static Vector3 PositionAt(MeshFixtureRecord mesh, int index)
        {
            return new Vector3(
                mesh.positions[index * 3],
                mesh.positions[index * 3 + 1],
                mesh.positions[index * 3 + 2]);
        }

        private static Vector2 UvAt(MeshFixtureRecord mesh, int index)
        {
            return new Vector2(
                mesh.uv0[index * 2],
                mesh.uv0[index * 2 + 1]);
        }

        private static AlphaTextureData Opaque8x8Except(int x, int y)
        {
            var alpha = new byte[64];
            Array.Fill(alpha, byte.MaxValue);
            alpha[y * 8 + x] = 0;
            return new AlphaTextureData(8, 8, alpha);
        }

        private static TriangleAlphaOutcome ClassifyFullCover(
            AlphaTextureData texture,
            TextureFilterMode filter,
            int maxNoiseTexelPercent)
        {
            // A triangle whose UV0 footprint covers every texel of the
            // 2x2 texture: the corner (1, 1) sits on the exact boundary
            // x + y = 2, so the closed domain intersects all four texel
            // cells and the scan consults all four.
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f));
            return TriangleAlphaClassifier.Classify(
                triangle,
                texture,
                new TextureSampling(filter, TextureWrapMode.Clamp),
                AlphaUvEnvelope.Zero,
                maxNoiseTexelPercent);
        }

        [Test]
        public void SparseErasedStrayProvesOpaqueUnderTheGate()
        {
            // Four consulted texels, one erased: 1 * 100 < 50 * 4 is
            // true, so the stray substitutes and the triangle proves.
            var bytes = new byte[]
            {
                255, 255,
                255, AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Point, 50),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void DenseErasedNoiseRefusesUnderTheGate()
        {
            // Three erased among four: 3 * 100 < 50 * 4 is false, so
            // erasure does not fire and the triangle stays unproven.
            var bytes = new byte[]
            {
                255, AlphaTextureData.ErasedFlag,
                AlphaTextureData.ErasedFlag,
                AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Point, 50),
                Is.Not.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void EqualityAtTheCoverageBoundMoves()
        {
            // Two erased among four consulted: 2 * 100 <= 50 * 4 is
            // true, so exact equality moves. The coverage policy counts
            // a share at or under the cap, so this kills the strict <
            // the prefix gate used and any > in place of >=.
            var bytes = new byte[]
            {
                255, 255,
                AlphaTextureData.ErasedFlag,
                AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Point, 50),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ZeroDensityKeepsErasureInert()
        {
            var bytes = new byte[]
            {
                255, 255,
                255, AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Point, 0),
                Is.Not.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void WitnessByteAlwaysBlocksRegardlessOfDensity()
        {
            var bytes = new byte[]
            {
                255, 255,
                255, 200,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Point, 99),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void FourArgumentClassifyTreatsTheFlagAsWitness()
        {
            var bytes = new byte[]
            {
                255, 255,
                255, AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f));
            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle,
                    texture,
                    new TextureSampling(
                        TextureFilterMode.Point, TextureWrapMode.Clamp),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void BilinearClampSharesTheDensityRule()
        {
            var bytes = new byte[]
            {
                255, 255,
                255, AlphaTextureData.ErasedFlag,
            };
            var texture = new AlphaTextureData(2, 2, bytes);
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Bilinear, 50),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                ClassifyFullCover(
                    texture, TextureFilterMode.Bilinear, 0),
                Is.Not.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void DensityPercentOutsideZeroToHundredIsAProgrammingDefect()
        {
            var texture = new AlphaTextureData(2, 2, new byte[] { 255, 255, 255, 255 });

            Assert.Throws<ArgumentOutOfRangeException>(
                () => ClassifyFullCover(texture, TextureFilterMode.Point, 101));
            Assert.DoesNotThrow(
                () => ClassifyFullCover(texture, TextureFilterMode.Point, 100));
        }

        [TestCase("fully-opaque-texture")]
        [TestCase("alpha-254-boundary")]
        [TestCase("fully-transparent-texture")]
        [TestCase("mixed-alpha-texture")]
        [TestCase("triangle-in-opaque-region")]
        [TestCase("triangle-in-transparent-region")]
        [TestCase("triangle-crosses-alpha-boundary")]
        public void InertPolicyMatchesOracle(string caseId)
        {
            // Runs the oracle cases through the five-argument Classify
            // with density 0 and the bounds-inert four-argument path,
            // asserting both agree with the reference fixture oracle.
            AssertCaseMatchesOracle(caseId);
            AssertCaseMatchesOracle(caseId, 0);
        }

        // --- Task 3 mapped mask terms ------------------------------------

        [Test]
        public void ClassifyMapped_AllOpaqueDomain_ProvesThroughTheMap()
        {
            var texture = NewUniformTexture(4, 4, byte.MaxValue);
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var outcome = TriangleAlphaClassifier.ClassifyMapped(
                CornerTriangle(), texture, PointClampSettings(),
                AlphaUvEnvelope.Zero, map);
            // All-255 domain: red is exactly one, term is exactly one.
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ClassifyMapped_WitnessDomain_ProvesTransparentOnlyBelowOne()
        {
            var texture = NewUniformTexture(4, 4, byte.MaxValue);
            texture.SetTexel(0, 0, 0);
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var outcome = TriangleAlphaClassifier.ClassifyMapped(
                TriangleCoveringTexel(0, 0), texture, PointClampSettings(),
                AlphaUvEnvelope.Zero, map);
            // Witness red in [0, 1): term in [0.5, 1): unknown, not opaque.
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));

            var tight = AffineAlphaMap.FromBinary32(0.5f, 0f);
            var below = TriangleAlphaClassifier.ClassifyMapped(
                TriangleCoveringTexel(0, 0), texture, PointClampSettings(),
                AlphaUvEnvelope.Zero, tight);
            // Term in [0, 0.5): provably below one.
            Assert.That(below, Is.EqualTo(
                TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ClassifyMapped_ErasedTexel_ActsAsWitness()
        {
            var texture = NewUniformTexture(4, 4, byte.MaxValue);
            texture.SetTexel(0, 0, AlphaTextureData.ErasedFlag);
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var outcome = TriangleAlphaClassifier.ClassifyMapped(
                TriangleCoveringTexel(0, 0), texture, PointClampSettings(),
                AlphaUvEnvelope.Zero, map);
            // The mapped path never substitutes erasure: the red behind an
            // erased texel is unknown in [0, 1).
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ClassifyMapped_AnisotropicSampling_StaysUnknown()
        {
            var texture = NewUniformTexture(4, 4, 128);
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var outcome = TriangleAlphaClassifier.ClassifyMapped(
                CornerTriangle(), texture, AnisotropicSettings(),
                AlphaUvEnvelope.Zero, map);
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ClassifyMapped_NegativeScaleWitness_StaysUnknown()
        {
            // Falsifier: a negative scale makes the term decrease in red.
            // saturate(1 - r) equals one only at r = 0, so a witness domain
            // whose red can exceed zero must stay unknown. A witness arm
            // that reads only the red-zero endpoint fabricates
            // ProvenOpaque from Evaluate(0) == (1, 1).
            var texture = NewUniformTexture(4, 4, byte.MaxValue);
            texture.SetTexel(0, 0, 0);
            var map = AffineAlphaMap.FromBinary32(-1f, 1f);
            var outcome = TriangleAlphaClassifier.ClassifyMapped(
                TriangleCoveringTexel(0, 0), texture, PointClampSettings(),
                AlphaUvEnvelope.Zero, map);
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [TestCase("Point", "Repeat")]
        [TestCase("Bilinear", "Clamp")]
        [TestCase("Bilinear", "Repeat")]
        [TestCase("Trilinear", "Clamp")]
        [TestCase("Trilinear", "Repeat")]
        public void ClassifyMapped_EveryModeledGateAnswersBothWays(
            string filterName,
            string wrapName)
        {
            // The mapped dispatcher must cover exactly the raw dispatcher's
            // gate list. An all-opaque level proves through the fast path;
            // a witness level decides through the map: envelope unknown on
            // the (1, 0.5) map, provably below one on the (0.5, 0) map.
            var opaque = NewUniformTexture(4, 4, byte.MaxValue);
            var witness = NewUniformTexture(4, 4, byte.MaxValue);
            witness.SetTexel(0, 0, 0);
            var filter = (TextureFilterMode)Enum.Parse(
                typeof(TextureFilterMode), filterName);
            var wrap = (TextureWrapMode)Enum.Parse(
                typeof(TextureWrapMode), wrapName);
            var sampling = new TextureSampling(filter, wrap);

            Assert.That(
                TriangleAlphaClassifier.ClassifyMapped(
                    CornerTriangle(), opaque, sampling,
                    AlphaUvEnvelope.Zero,
                    AffineAlphaMap.FromBinary32(1f, 0.5f)),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.ClassifyMapped(
                    TriangleCoveringTexel(0, 0), witness, sampling,
                    AlphaUvEnvelope.Zero,
                    AffineAlphaMap.FromBinary32(1f, 0.5f)),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
            Assert.That(
                TriangleAlphaClassifier.ClassifyMapped(
                    TriangleCoveringTexel(0, 0), witness, sampling,
                    AlphaUvEnvelope.Zero,
                    AffineAlphaMap.FromBinary32(0.5f, 0f)),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void SamplingSettings_RejectMirrorWrapValue()
        {
            // Falsifier: Mirror wrap must not ride the repeat walk. FloorMod
            // tiling names different texels than mirror reflection, so a
            // repeat verdict is fabricated, not proven. Mirror has no name
            // in the classifier's closed wrap vocabulary: value 2 is
            // Unity's Mirror slot, and the sampling settings refuse it at
            // the construction site. That refusal keeps bilinear Mirror
            // from reaching any mapped walk today. The mapped dispatcher's
            // four explicit filter and wrap gates keep any future
            // vocabulary growth answering Unknown like the raw dispatcher.
            Assert.Throws<ArgumentOutOfRangeException>(
                () => new TextureSampling(
                    TextureFilterMode.Bilinear,
                    (TextureWrapMode)2,
                    TextureAnisoMode.None));
        }

        /// <summary>
        /// A staged texel pattern held in a mutable buffer: the production
        /// texture type is immutable, so witness fixtures mutate the buffer
        /// first and build the texture once the pattern is complete.
        /// </summary>
        private sealed class MutableTexture
        {
            private readonly byte[] _alpha;

            internal MutableTexture(int width, int height, byte[] alpha)
            {
                Width = width;
                Height = height;
                _alpha = alpha;
            }

            internal int Width { get; }
            internal int Height { get; }

            internal void SetTexel(int x, int y, byte alpha)
            {
                _alpha[y * Width + x] = alpha;
            }

            public static implicit operator AlphaTextureData(
                MutableTexture texture)
            {
                return new AlphaTextureData(
                    texture.Width,
                    texture.Height,
                    texture._alpha);
            }
        }

        private static MutableTexture NewUniformTexture(
            int width,
            int height,
            byte alpha)
        {
            var filled = new byte[width * height];
            Array.Fill(filled, alpha);
            return new MutableTexture(width, height, filled);
        }

        private static TriangleAlphaInput CornerTriangle()
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(0.5f, 0f),
                new Vector2(0f, 0.5f));
        }

        private static TriangleAlphaInput TriangleCoveringTexel(
            int x,
            int y)
        {
            // The unit-square cover intersects every texel cell, so it
            // contains whichever witness texel (x, y) the fixture names.
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f));
        }

        private static TextureSampling PointClampSettings()
        {
            return new TextureSampling(
                TextureFilterMode.Point,
                TextureWrapMode.Clamp);
        }

        private static TextureSampling AnisotropicSettings()
        {
            return new TextureSampling(
                TextureFilterMode.Point,
                TextureWrapMode.Clamp,
                TextureAnisoMode.Anisotropic);
        }

        [Test]
        public void RepeatCoordinateDifferenceOverflow_ReturnsUnknown()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.zero,
                Vector2.zero);
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });
            var bilinearSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Repeat);
            var pointSampling = new TextureSampling(
                TextureFilterMode.Point,
                TextureWrapMode.Repeat);

            var bilinearEnvelope = new AlphaUvEnvelope(
                new ExactRational(1073741823, 2),
                new ExactRational(BigInteger.Zero));
            var pointEnvelope = new AlphaUvEnvelope(
                new ExactRational(2147483647, 4),
                new ExactRational(BigInteger.Zero));
            var bilinearOutcome = TriangleAlphaClassifier.Classify(
                triangle,
                texture,
                bilinearSampling,
                bilinearEnvelope,
                0);
            Assert.That(
                bilinearOutcome,
                Is.EqualTo(TriangleAlphaOutcome.Unknown));

            var pointOutcome = TriangleAlphaClassifier.Classify(
                triangle,
                texture,
                pointSampling,
                pointEnvelope,
                0);
            Assert.That(
                pointOutcome,
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void WitnessRepeatCoordinateOverflow_ReturnsTrue()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.zero,
                Vector2.zero);
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });

            var bilinearEnvelope = new AlphaUvEnvelope(
                new ExactRational(1073741823, 2),
                new ExactRational(BigInteger.Zero));
            var pointEnvelope = new AlphaUvEnvelope(
                new ExactRational(2147483647, 4),
                new ExactRational(BigInteger.Zero));
            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    new TextureSampling(TextureFilterMode.Bilinear, TextureWrapMode.Repeat),
                    bilinearEnvelope),
                Is.True);

            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Repeat),
                    pointEnvelope),
                Is.True);
        }

        [Test]
        public void RepeatBoundaryCoordinates_PreventLoopRollover()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.zero,
                Vector2.zero);
            var texture = new AlphaTextureData(2, 1, new byte[] { 255, 0 });

            var pointXEnvelope = new AlphaUvEnvelope(
                new ExactRational(2147483647, 4),
                new ExactRational(BigInteger.Zero));
            var pointYEnvelope = new AlphaUvEnvelope(
                new ExactRational(BigInteger.Zero),
                new ExactRational(2147483647, 2));
            var pointSampling = new TextureSampling(
                TextureFilterMode.Point,
                TextureWrapMode.Repeat);
            var bilinearSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Repeat);

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle,
                    texture,
                    pointSampling,
                    pointXEnvelope,
                    0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));

            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    pointSampling,
                    pointXEnvelope),
                Is.True);

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle,
                    texture,
                    pointSampling,
                    pointYEnvelope,
                    0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));

            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    pointSampling,
                    pointYEnvelope),
                Is.True);

            var bilinearXEnvelope = new AlphaUvEnvelope(
                new ExactRational(1073741823, 2),
                new ExactRational(BigInteger.Zero));
            var bilinearYEnvelope = new AlphaUvEnvelope(
                new ExactRational(BigInteger.Zero),
                new ExactRational(1073741823));
            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle,
                    texture,
                    bilinearSampling,
                    bilinearXEnvelope,
                    0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));

            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    bilinearSampling,
                    bilinearXEnvelope),
                Is.True);

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle,
                    texture,
                    bilinearSampling,
                    bilinearYEnvelope,
                    0),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));

            Assert.That(
                TriangleAlphaClassifier.HasMappedWitness(
                    triangle,
                    texture,
                    bilinearSampling,
                    bilinearYEnvelope),
                Is.True);
        }

        [Test]
        public void TryGetUvSet_WithTruncatedChannelBuffer_ReturnsFalseWithoutThrowing()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(0.1f, 0.1f), new Vector2(0.2f, 0.2f) }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.right,
                Vector2.up)
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(1, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_WithNegativeVertexIndices_ReturnsFalseWithoutThrowing()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(0.1f, 0.1f), new Vector2(0.2f, 0.2f), new Vector2(0.3f, 0.3f) }
            };
            var triangleA = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.right,
                Vector2.up)
                .WithChannels(extraUvSets, -1, 1, 2);
            var triangleB = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.right,
                Vector2.up)
                .WithChannels(extraUvSets, 0, -1, 2);
            var triangleC = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                Vector2.right,
                Vector2.up)
                .WithChannels(extraUvSets, 0, 1, -1);

            Assert.That(triangleA.TryGetUvSet(1, out var a1, out var b1, out var c1), Is.False);
            Assert.That(a1, Is.EqualTo(Vector2.zero));
            Assert.That(b1, Is.EqualTo(Vector2.zero));
            Assert.That(c1, Is.EqualTo(Vector2.zero));

            Assert.That(triangleB.TryGetUvSet(1, out var a2, out var b2, out var c2), Is.False);
            Assert.That(a2, Is.EqualTo(Vector2.zero));
            Assert.That(b2, Is.EqualTo(Vector2.zero));
            Assert.That(c2, Is.EqualTo(Vector2.zero));

            Assert.That(triangleC.TryGetUvSet(1, out var a3, out var b3, out var c3), Is.False);
            Assert.That(a3, Is.EqualTo(Vector2.zero));
            Assert.That(b3, Is.EqualTo(Vector2.zero));
            Assert.That(c3, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsTrue_ForValidPrimaryChannelZero()
        {
            var uv0 = new Vector2(0.1f, 0.2f);
            var uv1 = new Vector2(0.3f, 0.4f);
            var uv2 = new Vector2(0.5f, 0.6f);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                uv0,
                uv1,
                uv2);

            var success = triangle.TryGetUvSet(0, out var a, out var b, out var c);

            Assert.That(success, Is.True);
            Assert.That(a, Is.EqualTo(uv0));
            Assert.That(b, Is.EqualTo(uv1));
            Assert.That(c, Is.EqualTo(uv2));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenPrimaryChannelContainsNaN()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(float.NaN, 0f),
                new Vector2(0.5f, 0.5f),
                new Vector2(0f, 1f));

            var success = triangle.TryGetUvSet(0, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenPrimaryChannelContainsInfinity()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(float.PositiveInfinity, 0.5f),
                new Vector2(0f, 1f));

            var success = triangle.TryGetUvSet(0, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenChannelIndexIsNegative()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f));

            var success = triangle.TryGetUvSet(-1, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenChannelIndexExceedsAvailableSets()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(0.1f, 0.1f), new Vector2(0.2f, 0.2f), new Vector2(0.3f, 0.3f) }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f))
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(2, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenSecondaryChannelContainsNaN()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(float.NaN, 0.1f), new Vector2(0.2f, 0.2f), new Vector2(0.3f, 0.3f) }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f))
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(1, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenSecondaryChannelContainsPositiveInfinity()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(0.1f, 0.1f), new Vector2(float.PositiveInfinity, 0.2f), new Vector2(0.3f, 0.3f) }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f))
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(1, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsFalse_WhenSecondaryChannelContainsNegativeInfinity()
        {
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { new Vector2(0.1f, 0.1f), new Vector2(0.2f, 0.2f), new Vector2(0.3f, float.NegativeInfinity) }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f))
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(1, out var a, out var b, out var c);

            Assert.That(success, Is.False);
            Assert.That(a, Is.EqualTo(Vector2.zero));
            Assert.That(b, Is.EqualTo(Vector2.zero));
            Assert.That(c, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void TryGetUvSet_ReturnsTrue_WhenSecondaryChannelContainsValidCoordinates()
        {
            var uvA = new Vector2(0.1f, 0.1f);
            var uvB = new Vector2(0.2f, 0.2f);
            var uvC = new Vector2(0.3f, 0.3f);
            var extraUvSets = new IReadOnlyList<Vector2>[]
            {
                new[] { uvA, uvB, uvC }
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f))
                .WithChannels(extraUvSets, 0, 1, 2);

            var success = triangle.TryGetUvSet(1, out var a, out var b, out var c);

            Assert.That(success, Is.True);
            Assert.That(a, Is.EqualTo(uvA));
            Assert.That(b, Is.EqualTo(uvB));
            Assert.That(c, Is.EqualTo(uvC));
        }

        [Test]
        public void BilinearClampIntegerUvTriangleStillFindsSubOpaqueTexel()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f));
            var texture = new AlphaTextureData(
                2, 2, new byte[] { 255, 255, 255, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, texture,
                    new TextureSampling(
                        TextureFilterMode.Bilinear, TextureWrapMode.Clamp),
                    AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }
    }
}
