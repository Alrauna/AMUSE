using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Semantics;

// Required: UnityEngine also declares TextureWrapMode, so the semantic enum
// must be named explicitly in this test file.
using TextureWrapMode = Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class AlphaSemanticsResolverTests
    {
        private static TextureSample Sample(
            TextureFilterMode filter = TextureFilterMode.Point,
            TextureWrapMode wrap = TextureWrapMode.Clamp,
            int uvChannel = 0,
            float scaleX = 1f,
            float scaleY = 1f,
            float offsetX = 0f,
            float offsetY = 0f)
        {
            return new TextureSample(
                new TextureSourceId("test:field"),
                new UvMapping(
                    uvChannel,
                    new Vector2(scaleX, scaleY),
                    new Vector2(offsetX, offsetY)),
                new TextureSampling(filter, wrap));
        }

        private static AlphaTextureData Field(int width, int height, byte value)
        {
            var bytes = new byte[width * height];
            for (var index = 0; index < bytes.Length; index++)
            {
                bytes[index] = value;
            }

            return new AlphaTextureData(width, height, bytes);
        }

        /// <summary>
        /// Half opaque (bottom row 255), half transparent (top row 0).
        /// </summary>
        private static AlphaTextureData MixedField()
        {
            return new AlphaTextureData(
                2, 2, new byte[] { 255, 255, 0, 0 });
        }

        private static AlphaMipChain Chain(params AlphaTextureData[] levels)
        {
            return new AlphaMipChain(levels);
        }

        /// <summary>One level of the named size and byte value.</summary>
        private static AlphaMipChain SingleLevelChain(
            int width, int height, byte value)
        {
            return Chain(Field(width, height, value));
        }

        /// <summary>
        /// A level the classifier answers Unknown for, by the only mechanism that
        /// actually produces Unknown from grid contents: exceeding
        /// TriangleAlphaClassifier.MaxSupportRegions. It must not be fully opaque or
        /// fully non-opaque, or the short-circuit answers before the budget check,
        /// so one texel is 254 and the rest are 255.
        /// <para>
        /// 512x256 against SpanningTriangle gives roughly 462x232 candidate texels,
        /// comfortably above the 65536 budget; its 256x128 successor gives roughly
        /// 232x116, comfortably below.
        /// </para>
        /// </summary>
        private static AlphaTextureData BudgetExceedingLevel()
        {
            var bytes = new byte[512 * 256];
            for (var index = 0; index < bytes.Length; index++)
            {
                bytes[index] = 255;
            }

            bytes[0] = 254;
            return new AlphaTextureData(512, 256, bytes);
        }

        /// <summary>2x2 fully opaque over 1x1 fully opaque.</summary>
        private static AlphaMipChain AllOpaqueChain()
        {
            return Chain(Field(2, 2, 255), Field(1, 1, 255));
        }

        /// <summary>
        /// Mip 0 fully opaque, mip 1 fully non-opaque. Mip-0-only reasoning would
        /// call this ProvenOpaque; the conjunction must not.
        /// </summary>
        private static AlphaMipChain OpaqueThenTransparentChain()
        {
            return Chain(Field(2, 2, 255), Field(1, 1, 0));
        }

        /// <summary>
        /// A chain whose per-level provenance the capture flagged. The grids
        /// are deliberately fully opaque: a fold that consults a flagged
        /// grid instead of its provenance answers ProvenOpaque, which is
        /// exactly the leak the flag exists to close.
        /// </summary>
        private static AlphaMipChain ChainWithProvenance(
            bool[] levelsWithoutEvidence,
            params AlphaTextureData[] levels)
        {
            return new AlphaMipChain(levels, levelsWithoutEvidence);
        }

        private static AlphaFieldProvider Providing(AlphaTextureData field)
        {
            return Providing(new AlphaMipChain(new[] { field }));
        }

        private static AlphaFieldProvider Providing(AlphaMipChain chain)
        {
            return (TextureSourceId source, TextureChannel channel,
                out AlphaMipChain result) =>
            {
                result = chain;
                return true;
            };
        }

        internal static AlphaFieldProvider ProvidingNothing()
        {
            return (TextureSourceId source, TextureChannel channel,
                out AlphaMipChain result) =>
            {
                result = null;
                return false;
            };
        }

        /// <summary>Nondegenerate lower-left corner triangle.</summary>
        internal static TriangleAlphaInput CornerTriangle()
        {
            return CornerTriangle(
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.45f));
        }

        /// <summary>
        /// The corner fixture over a caller's UV0 triple: the nondegenerate
        /// lower-left position triple with per-case UVs.
        /// </summary>
        internal static TriangleAlphaInput CornerTriangle(
            Vector2 uv0, Vector2 uv1, Vector2 uv2)
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                uv0,
                uv1,
                uv2);
        }

        private static TriangleAlphaInput OpaqueCornerTriangle() => CornerTriangle();

        /// <summary>
        /// The same shape in the upper half of UV space.
        /// </summary>
        private static TriangleAlphaInput TransparentCornerTriangle()
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.55f, 0.55f),
                new Vector2(0.95f, 0.55f),
                new Vector2(0.55f, 0.95f));
        }

        /// <summary>
        /// Spans all of UV space, so a half-opaque field cannot decide it.
        /// </summary>
        private static TriangleAlphaInput SpanningTriangle()
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.05f, 0.05f),
                new Vector2(0.95f, 0.05f),
                new Vector2(0.05f, 0.95f));
        }

        /// <summary>
        /// A nondegenerate triangle whose UV0 domain contains the whole
        /// unit square, so a 2x2 field is consulted in full.
        /// </summary>
        private static TriangleAlphaInput FlatTriangle()
        {
            return TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(2.5f, 0f),
                new Vector2(0f, 2.5f));
        }

        // --- Task 1: resolution boundary --------------------------------------

        [Test]
        public void UnknownAlphaSemanticsRefuses()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Unknown(),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.SemanticsUnknown));
        }

        [Test]
        public void DefaultSemanticOutputRefusesLikeExplicitUnknown()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                default(SemanticOutput<ScalarSemanticValue>),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.SemanticsUnknown));
        }

        [Test]
        public void RefusedResolutionCannotProduceAnOutcome()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Unknown(),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.Throws<InvalidOperationException>(
                () => resolution.Classify(OpaqueCornerTriangle()));
        }

        [Test]
        public void NullFieldProviderIsMalformed()
        {
            Assert.Throws<ArgumentNullException>(() => AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Constant(1f)),
                null, AlphaSamplingPolicy.ConservativeDesktop, 0));
        }

        // --- Task 2: constant alpha forms -------------------------------------

        private static AlphaResolution ResolveConstant(float value)
        {
            return AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Constant(value)),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);
        }

        [Test]
        public void ConstantOneIsProvenOpaqueForEveryTriangle()
        {
            var resolution = ResolveConstant(1f);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                resolution.Classify(TransparentCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [TestCase(0.5f)]
        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(0.99999994f)] // the largest float below 1
        public void ConstantBelowOneCanNeverBeOpaque(float value)
        {
            var resolution = ResolveConstant(value);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [TestCase(1.0000001f)] // the smallest float above 1
        [TestCase(2f)]
        public void ConstantAboveOneHasNoDefinedOpacityMeaning(float value)
        {
            var resolution = ResolveConstant(value);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        [Test]
        public void ConstantAlphaIgnoresDegenerateGeometryAndMissingUv()
        {
            var degenerate = TriangleAlphaInput.MissingUv0(
                Vector3.zero, Vector3.zero, Vector3.zero);

            Assert.That(
                ResolveConstant(1f).Classify(degenerate),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ConstantAlphaNeverConsultsTheFieldProvider()
        {
            var consulted = false;
            AlphaFieldProvider provider = (TextureSourceId source,
                TextureChannel channel, out AlphaMipChain result) =>
            {
                consulted = true;
                result = null;
                return false;
            };

            AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Constant(1f)),
                provider, AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(consulted, Is.False);
        }

        // --- Task 3: texture-sampled alpha ------------------------------------

        private static AlphaResolution ResolveSample(
            TextureSample sample,
            TextureChannel channel,
            AlphaFieldProvider provider,
            AlphaSamplingPolicy samplingPolicy =
                AlphaSamplingPolicy.ConservativeDesktop)
        {
            return AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Texture(sample, channel)),
                provider, samplingPolicy, 0);
        }

        private static SemanticOutput<ScalarSemanticValue> SampledAlpha()
        {
            return SemanticOutput<ScalarSemanticValue>.Complete(
                ScalarSemanticValue.Texture(Sample(), TextureChannel.Alpha));
        }

        [Test]
        public void SampledAlphaDelegatesToTheClassifier()
        {
            var field = MixedField();
            // The oracle compares against the plain captured sampling, so
            // this test's precondition is a footprint-free local proof.
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, Providing(field),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);
            var sampling = new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaClassifier.Classify(OpaqueCornerTriangle(), field, sampling, AlphaUvEnvelope.Zero, 0)));
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                resolution.Classify(TransparentCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        /// <summary>
        /// The selected policy decides the mixed field's opaque corner. The
        /// conservative desktop policy owns the documented authored level-one
        /// footprint, so the projected sampling stays anisotropic and the
        /// corner stays unproven. The accepted non-anisotropic policy drops
        /// every footprint, so the same evidence proves the same corner.
        /// The policy and outcome enums are internal, so a public NUnit
        /// TestCase cannot carry them as parameters (CS0051); the pair is
        /// enumerated inside one public test, like the channel sweep above.
        /// </summary>
        [Test]
        public void SelectedPolicyControlsMixedFieldProof()
        {
            var cases = new[]
            {
                (AlphaSamplingPolicy.ConservativeDesktop,
                    TriangleAlphaOutcome.Unknown),
                (AlphaSamplingPolicy.AcceptedNonAnisotropic,
                    TriangleAlphaOutcome.ProvenOpaque),
            };

            foreach (var (policy, expected) in cases)
            {
                var alpha = SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.Texture(Sample(), TextureChannel.Alpha));
                var resolution = AlphaSemanticsResolver.Resolve(
                    alpha, Providing(MixedField()), policy, 0);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        // The semantic and classifier enums are internal, so a public NUnit
        // TestCase cannot carry them as parameters (CS0051). These cases are
        // enumerated inside one public test instead.
        [Test]
        public void EveryScalarChannelUsesTheSameScalarField()
        {
            var channels = new[]
            {
                TextureChannel.Red,
                TextureChannel.Green,
                TextureChannel.Blue,
                TextureChannel.Alpha,
            };

            foreach (var channel in channels)
            {
                var requested = (TextureChannel?)null;
                AlphaFieldProvider provider = (TextureSourceId source,
                    TextureChannel requestedChannel,
                    out AlphaMipChain result) =>
                {
                    requested = requestedChannel;
                    result = Chain(MixedField());
                    return true;
                };

                var resolution = ResolveSample(Sample(), channel, provider,
                    AlphaSamplingPolicy.AcceptedNonAnisotropic);

                Assert.That(requested, Is.EqualTo(channel), channel.ToString());
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                    channel.ToString());
            }
        }

        [Test]
        public void SamplingMapsExhaustivelyAndExactly()
        {
            var field = MixedField();
            var triangles = new[]
            {
                OpaqueCornerTriangle(), TransparentCornerTriangle()
            };

            foreach (var filter in new[]
                     {
                         TextureFilterMode.Point, TextureFilterMode.Bilinear
                     })
            {
                foreach (var wrap in new[]
                         {
                             TextureWrapMode.Clamp, TextureWrapMode.Repeat
                         })
                {
                    // The oracle carries the plain captured sampling, so the
                    // local footprint must not interfere.
                    var resolution = ResolveSample(
                        Sample(filter, wrap),
                        TextureChannel.Alpha,
                        Providing(field),
                        AlphaSamplingPolicy.AcceptedNonAnisotropic);
                    var expected = new TextureSampling(filter, wrap);

                    foreach (var triangle in triangles)
                    {
                        Assert.That(
                            resolution.Classify(triangle),
                            Is.EqualTo(TriangleAlphaClassifier.Classify(triangle, field, expected, AlphaUvEnvelope.Zero, 0)),
                            filter + "/" + wrap);
                    }
                }
            }
        }

        [Test]
        public void MissingTextureEvidenceRefuses()
        {
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, ProvidingNothing());

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.MissingTextureEvidence));
        }

        [Test]
        public void NonIdentityChannelZeroMappingsResolveAndClassify()
        {
            var opaque = Providing(Field(4, 4, 255));
            var mappings = new[]
            {
                Sample(scaleX: 2f, scaleY: 2f),
                Sample(scaleX: 2f, scaleY: 2f, offsetX: 0.5f, offsetY: 0.25f),
                Sample(scaleX: 0f, scaleY: 0.5f),
            };

            foreach (var sample in mappings)
            {
                var resolution = ResolveSample(sample, TextureChannel.Alpha,
                    opaque, AlphaSamplingPolicy.AcceptedNonAnisotropic);

                // Falsifies: retaining the former identity-ST resolver gate.
                Assert.That(resolution.IsResolved, Is.True, sample.Coordinates.Scale.ToString());
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            }

            // Falsifies F3 (s = |s| in AffineUvTransform): a uniformly
            // opaque field cannot distinguish a mirrored placement from its
            // absolute-value placement, because the classifier's
            // fully-opaque short-circuit answers before any domain/hull math
            // runs. This mixed field puts its sole opaque texel only where
            // the true (negative) scale lands the hull; the absolute-value
            // scale lands the same hull in a transparent clamp-border region
            // instead, so only the correctly-signed transform proves opaque.
            var mirrorField = new AlphaTextureData(
                4,
                4,
                new byte[]
                {
                    0, 0, 0, 255,
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                });
            var mirrorTriangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(-0.4f, 0.05f),
                new Vector2(-0.38f, 0.05f),
                new Vector2(-0.4f, 0.07f));
            var mirrored = ResolveSample(
                Sample(scaleX: -2f, scaleY: 2f),
                TextureChannel.Alpha,
                Providing(mirrorField),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);

            Assert.That(mirrored.IsResolved, Is.True);
            Assert.That(
                mirrored.Classify(mirrorTriangle),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));

            foreach (var filter in new[]
                     {
                         TextureFilterMode.Point, TextureFilterMode.Bilinear
                     })
            {
                foreach (var wrap in new[]
                         {
                             TextureWrapMode.Clamp, TextureWrapMode.Repeat
                         })
                {
                    var resolution = ResolveSample(
                        Sample(filter, wrap, scaleX: 2f, scaleY: 2f),
                        TextureChannel.Alpha,
                        opaque,
                        AlphaSamplingPolicy.AcceptedNonAnisotropic);

                    // Falsifies: supporting only one classifier sampling mode.
                    Assert.That(resolution.IsResolved, Is.True, filter + "/" + wrap);
                    Assert.That(
                        resolution.Classify(OpaqueCornerTriangle()),
                        Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                        filter + "/" + wrap);
                }
            }
        }

        [Test]
        public void NonIdentityTransformChangesTheClassifiedDomain()
        {
            var field = new AlphaTextureData(
                4,
                4,
                new byte[]
                {
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 255,
                });
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.3f, 0.3f),
                new Vector2(0.4f, 0.3f),
                new Vector2(0.3f, 0.4f));
            var resolution = ResolveSample(
                Sample(scaleX: 2f, scaleY: 2f, offsetX: 0.5f, offsetY: 0.25f),
                TextureChannel.Alpha,
                Providing(field),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);

            // Falsifies: accepting ST but classifying the untransformed triangle.
            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(triangle),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void IdentityMappingPreservesTheExistingClassifierOracleIncludingZero()
        {
            var field = MixedField();
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector2.zero,
                new Vector2(0.2f, 0f),
                new Vector2(0f, 0.2f));
            // The oracle carries the plain captured sampling, so the local
            // footprint must not interfere.
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, Providing(field),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);
            var sampling = new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp);

            // Falsifies: routing identity through affine tier selection, which
            // changes the zero-containing hull's historical outcome.
            Assert.That(
                resolution.Classify(triangle),
                Is.EqualTo(TriangleAlphaClassifier.Classify(
                    triangle, field, sampling, AlphaUvEnvelope.Zero, 0)));
        }

        [Test]
        public void OverflowingAffineCornerIsUnknownRatherThanOpaque()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(1f, 0f),
                new Vector2(2f, 0f),
                new Vector2(1f, 1f));
            var resolution = ResolveSample(
                Sample(scaleX: Mathf.Pow(2f, 126f), scaleY: 1f),
                TextureChannel.Alpha,
                Providing(Field(2, 2, 255)));

            // Falsifies: treating a >= 2^127 exact affine corner as usable.
            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(triangle),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void CancellationMappingsNeverPromoteToProvenOpaque()
        {
            var adjacent = BitConverter.Int32BitsToSingle(
                BitConverter.SingleToInt32Bits(1f) + 1);
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(1f, 0.25f),
                new Vector2(adjacent, 0.25f),
                new Vector2(1f, 0.5f));
            var bytes = new byte[8 * 8];
            for (var index = 0; index < bytes.Length; index++)
            {
                bytes[index] = 255;
            }
            bytes[2 * 8 + 2] = 0;
            var opaque = Providing(new AlphaTextureData(8, 8, bytes));

            foreach (var scale in new[] { Mathf.Pow(2f, 20f), Mathf.Pow(2f, 40f) })
            {
                var resolution = ResolveSample(
                    Sample(
                        scaleX: scale,
                        scaleY: 1f,
                        offsetX: -scale,
                        offsetY: 0f),
                    TextureChannel.Alpha,
                    opaque,
                    AlphaSamplingPolicy.AcceptedNonAnisotropic);

                // Falsifies: deriving B_st from cancellation magnitude alone.
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(triangle),
                    Is.Not.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                    "scale " + scale);
            }
        }

        [Test]
        public void EveryMipReceivesTheSameAffineEnvelope()
        {
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0.3f, 0.3f),
                new Vector2(0.4f, 0.3f),
                new Vector2(0.3f, 0.4f));
            var mapping = new UvMapping(
                0, new Vector2(2f, 2f), new Vector2(0.5f, 0.25f));
            Assert.That(
                AffineUvTransform.TryTransform(
                    AffineUvTransform.Decode(mapping), triangle, out var transformed, out var envelope),
                Is.True);
            var sampling = new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp);
            var mipZero = Field(4, 4, 255);
            // The lower mip must be a mixed field. A uniform mip field cannot
            // defend the triangle/envelope plumbing: Classify short-circuits
            // fully opaque and fully non-opaque fields before reading either,
            // so only a mixed field makes the outcome depend on the supplied
            // triangle and envelope. Falsifies: applying the transformed
            // triangle/envelope only to mip 0.
            var lowerMip = new AlphaTextureData(
                2, 2, new byte[] { 255, 255, 255, 0 });

            Assert.That(
                TriangleAlphaClassifier.Classify(
                    transformed, mipZero, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                TriangleAlphaClassifier.Classify(
                    transformed, lowerMip, sampling, envelope, 0),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
            // Fixture precondition: the untransformed triangle with a zero
            // envelope proves the same mixed mip opaque, so the resolver-level
            // outcome below genuinely depends on the transform and envelope
            // reaching every mip.
            Assert.That(
                TriangleAlphaClassifier.Classify(
                    triangle, lowerMip, sampling, AlphaUvEnvelope.Zero, 0),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                ResolveSample(
                    Sample(scaleX: 2f, scaleY: 2f, offsetX: 0.5f, offsetY: 0.25f),
                    TextureChannel.Alpha,
                    Providing(Chain(mipZero, lowerMip)),
                    AlphaSamplingPolicy.AcceptedNonAnisotropic)
                    .Classify(triangle),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void UnsupportedUvMappingRefuses()
        {
            var unsupported = ResolveSample(
                Sample(TextureFilterMode.Point, TextureWrapMode.Clamp, 4),
                TextureChannel.Alpha,
                Providing(MixedField()));

            // Falsifies: retaining scale/offset as a resolver-level refusal.
            Assert.That(
                unsupported.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedUvMapping));

            foreach (var supported in new[]
                     {
                         Sample(scaleX: 2f, scaleY: 1f),
                         Sample(offsetX: 0.5f),
                         Sample(scaleX: 1.0000001f),
                     })
            {
                Assert.That(
                    ResolveSample(
                        supported, TextureChannel.Alpha, Providing(MixedField()))
                        .IsResolved,
                    Is.True);
            }
        }

        [Test]
        public void UnsupportedUvMappingIsCheckedBeforeTextureEvidence()
        {
            var resolution = ResolveSample(
                Sample(TextureFilterMode.Point, TextureWrapMode.Clamp, 4),
                TextureChannel.Alpha,
                ProvidingNothing());

            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedUvMapping));
        }

        // --- Task 4: the multiplier lemma -------------------------------------

        private static AlphaResolution ResolveMultiplied(
            float multiplier,
            AlphaFieldProvider provider,
            AlphaSamplingPolicy samplingPolicy =
                AlphaSamplingPolicy.ConservativeDesktop)
        {
            return AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.TextureTimesConstant(
                        Sample(), TextureChannel.Alpha, multiplier)),
                provider, samplingPolicy, 0);
        }

        [Test]
        public void MultiplierOfExactlyOnePreservesTheClassifierPredicate()
        {
            var field = MixedField();
            // The oracle compares against the plain captured sampling, so
            // this test's precondition is a footprint-free local proof.
            var resolution = ResolveMultiplied(1f, Providing(field),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);
            var sampling = new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaClassifier.Classify(OpaqueCornerTriangle(), field, sampling, AlphaUvEnvelope.Zero, 0)));
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [TestCase(0.5f)]
        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(0.99999994f)]
        public void MultiplierBelowOneIsNeverOpaqueWhateverTheFieldContains(
            float multiplier)
        {
            var opaqueField = ResolveMultiplied(
                multiplier, Providing(Field(2, 2, 255)));
            var emptyField = ResolveMultiplied(
                multiplier, Providing(Field(2, 2, 0)));

            Assert.That(
                opaqueField.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
            Assert.That(
                emptyField.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void MultiplierBelowOneStillRequiresTheRangeAttestingField()
        {
            var resolution = ResolveMultiplied(0.5f, ProvidingNothing());

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.MissingTextureEvidence));
        }

        [TestCase(1.0000001f)]
        [TestCase(2f)]
        public void MultiplierAboveOneIsRefusedWithoutTouchingEvidence(
            float multiplier)
        {
            var consulted = false;
            AlphaFieldProvider provider = (TextureSourceId source,
                TextureChannel channel, out AlphaMipChain result) =>
            {
                consulted = true;
                result = Chain(MixedField());
                return true;
            };

            var resolution = ResolveMultiplied(multiplier, provider);

            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
            Assert.That(consulted, Is.False);
        }

        [Test]
        public void MultiplierBelowOneIgnoresUnsupportedUvMapping()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.TextureTimesConstant(
                        Sample(TextureFilterMode.Point, TextureWrapMode.Clamp, 1),
                        TextureChannel.Alpha,
                        0.5f)),
                Providing(MixedField()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // --- Finding 50: NaN refuses in every multiplier arm -------------------

        private static ScalarSemanticValue ValueWithNaN(
            ScalarSemanticValueKind kind)
        {
            var constructor = typeof(ScalarSemanticValue).GetConstructor(
                BindingFlags.NonPublic | BindingFlags.Instance, null,
                new[]
                {
                    typeof(ScalarSemanticValueKind), typeof(float),
                    typeof(TextureSample), typeof(TextureChannel), typeof(float),
                    typeof(TextureSample[]), typeof(TextureChannel[]),
                    typeof(ScalarSemanticValue), typeof(ScalarSemanticValue),
                    typeof(AffineAlphaMap?[]), typeof(AffineAlphaMap)
                }, null);
            var isChain =
                kind == ScalarSemanticValueKind.ProductChainOfTextureSamples;
            var isConstant = kind == ScalarSemanticValueKind.Constant;
            return (ScalarSemanticValue)constructor.Invoke(new object[]
            {
                kind,
                isConstant ? float.NaN : default(float),
                Sample(),
                TextureChannel.Alpha,
                isConstant ? default(float) : float.NaN,
                isChain ? new[] { Sample() } : null,
                isChain ? new[] { TextureChannel.Alpha } : null,
                null, null, null, default(AffineAlphaMap)
            });
        }

        [Test]
        public void ScaledSampleArmRefusesNaNMultiplier()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ValueWithNaN(
                        ScalarSemanticValueKind.TextureSampleTimesConstant)),
                Providing(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        [Test]
        public void ProductChainArmRefusesNaNMultiplier()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ValueWithNaN(
                        ScalarSemanticValueKind.ProductChainOfTextureSamples)),
                Providing(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        [Test]
        public void ConstantArmRefusesNaNMultiplier()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ValueWithNaN(ScalarSemanticValueKind.Constant)),
                Providing(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        // --- Task 5: adversarial and pass-through coverage ---------------------

        [Test]
        public void ClassifierUnknownForDegenerateGeometryPassesThrough()
        {
            // The classifier itself must answer, so the footprint must not
            // preempt it with its own Unknown.
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, Providing(MixedField()),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);
            var degenerate = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                new Vector3(1f, 1f, 1f),
                new Vector3(2f, 2f, 2f),
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.45f));

            Assert.That(
                resolution.Classify(degenerate),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ClassifierUnknownForMissingUvPassesThrough()
        {
            // The classifier itself must answer, so the footprint must not
            // preempt it with its own Unknown.
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, Providing(MixedField()),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);

            Assert.That(
                resolution.Classify(TriangleAlphaInput.MissingUv0(
                    Vector3.zero, Vector3.right, Vector3.up)),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ClassifierWorkloadRefusalPassesThroughAsUnknown()
        {
            // The budget refusal is the classifier's own, so the footprint
            // must not preempt it with its own Unknown.
            var resolution = ResolveSample(
                Sample(TextureFilterMode.Point, TextureWrapMode.Repeat),
                TextureChannel.Alpha,
                Providing(MixedField()),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);
            var huge = TriangleAlphaInput.WithUv0(
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                new Vector2(0f, 0f),
                new Vector2(100000f, 0f),
                new Vector2(0f, 100000f));

            Assert.That(
                resolution.Classify(huge),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void MalformedTriangleStillThrowsThroughTheResolver()
        {
            var resolution = ResolveSample(
                Sample(), TextureChannel.Alpha, Providing(MixedField()));

            Assert.Throws<ArgumentException>(() => resolution.Classify(
                TriangleAlphaInput.MissingUv0(
                    new Vector3(float.NaN, 0f, 0f), Vector3.right, Vector3.up)));
        }

        [Test]
        public void RepeatedClassificationIsDeterministic()
        {
            // Bilinear classification determinism is the point, so the
            // footprint must not answer first.
            var resolution = ResolveSample(
                Sample(TextureFilterMode.Bilinear, TextureWrapMode.Repeat),
                TextureChannel.Alpha,
                Providing(MixedField()),
                AlphaSamplingPolicy.AcceptedNonAnisotropic);

            var first = resolution.Classify(TransparentCornerTriangle());
            for (var attempt = 0; attempt < 5; attempt++)
            {
                Assert.That(
                    resolution.Classify(TransparentCornerTriangle()),
                    Is.EqualTo(first));
            }
        }

        [Test]
        public void ProviderIsConsultedWithTheSemanticSourceIdentity()
        {
            var seen = default(TextureSourceId);
            AlphaFieldProvider provider = (TextureSourceId source,
                TextureChannel channel, out AlphaMipChain result) =>
            {
                seen = source;
                result = Chain(MixedField());
                return true;
            };

            ResolveSample(Sample(), TextureChannel.Alpha, provider);

            Assert.That(seen, Is.EqualTo(new TextureSourceId("test:field")));
        }

        [Test]
        public void EveryResolutionKeepsTheResolvedFailureInvariant()
        {
            var resolutions = new[]
            {
                AlphaSemanticsResolver.Resolve(
                    SemanticOutput<ScalarSemanticValue>.Unknown(),
                    ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0),
                ResolveConstant(1f),
                ResolveConstant(0.25f),
                ResolveConstant(3f),
                ResolveSample(
                    Sample(), TextureChannel.Alpha, Providing(MixedField())),
                ResolveSample(Sample(), TextureChannel.Alpha, ProvidingNothing()),
                ResolveMultiplied(0.5f, Providing(MixedField())),
                ResolveMultiplied(2f, Providing(MixedField())),
            };

            foreach (var resolution in resolutions)
            {
                Assert.That(
                    resolution.IsResolved,
                    Is.EqualTo(
                        resolution.Failure == AlphaResolutionFailure.None),
                    "A resolution is resolved exactly when it has no failure.");
            }
        }

        [Test]
        public void NoResolutionEverReportsProvenOpaqueWithoutProof()
        {
            var refusals = new[]
            {
                AlphaSemanticsResolver.Resolve(
                    SemanticOutput<ScalarSemanticValue>.Unknown(),
                    ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0),
                ResolveSample(Sample(), TextureChannel.Alpha, ProvidingNothing()),
                ResolveMultiplied(2f, Providing(MixedField())),
                ResolveSample(
                    Sample(TextureFilterMode.Point, TextureWrapMode.Clamp, 4),
                    TextureChannel.Alpha,
                    Providing(MixedField())),
            };

            foreach (var refusal in refusals)
            {
                Assert.That(refusal.IsResolved, Is.False);
                Assert.That(
                    refusal.Failure,
                    Is.Not.EqualTo(AlphaResolutionFailure.None));
                Assert.Throws<InvalidOperationException>(
                    () => refusal.Classify(OpaqueCornerTriangle()));
            }
        }

        // The three tests below pin `TryGetUniformOutcome` as an exact report of
        // stored state. They exist because conservative deduplication must read
        // a fact the resolution already holds; inferring uniformity by sampling
        // `Classify` would merge a Classified resolution into a Uniform one
        // whenever the sampled triangle happened to agree, which shrinks the
        // later intersection set without proof.

        [Test]
        public void UniformResolutionExposesItsExactStoredOutcome()
        {
            foreach (var expected in new[]
                     {
                         TriangleAlphaOutcome.ProvenOpaque,
                         TriangleAlphaOutcome.MustRemainTransparent,
                         TriangleAlphaOutcome.Unknown,
                     })
            {
                var resolution = AlphaResolution.Uniform(expected);

                Assert.That(
                    resolution.TryGetUniformOutcome(out var outcome), Is.True);
                Assert.That(outcome, Is.EqualTo(expected));
            }
        }

        [Test]
        public void ClassifiedResolutionReportsNoUniformOutcome()
        {
            // Deliberately a field whose every texel is opaque, so a
            // `Classify`-based implementation would look uniform.
            var resolution = AlphaResolution.Classified(Chain(Field(2, 2, 255)), new TextureSampling(
                TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.False);
            // ProvenOpaque is the zero value of TriangleAlphaOutcome, so a
            // defaulted `out` would answer "proven opaque" to a caller that
            // ignored the bool. The false path must fail closed.
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void RefusedResolutionReportsNoUniformOutcome()
        {
            var resolution = AlphaResolution.Refused(
                AlphaResolutionFailure.SemanticsUnknown);

            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.False);
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // The two tests below pin `HasAnisotropicSampling` as an exact report
        // of stored state, like the `TryGetUniformOutcome` pins above. A
        // consumer must read the fact the resolution already holds, not
        // infer anisotropy from a `Classify` answer, because the classifier
        // returns Unknown for anisotropic samples of mixed fields, and
        // fast paths answer fully opaque fields before the sampling check.

        [Test]
        public void ClassifiedResolution_ExposesAnisotropicSamplingStatus()
        {
            var chain = SingleLevelChain(8, 8, 255);
            var identity = new UvMapping(0, Vector2.one, Vector2.zero);
            var anisoSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Clamp,
                TextureAnisoMode.Anisotropic);
            var nonAnisoSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Clamp,
                TextureAnisoMode.None);

            var anisoResolution = AlphaResolution.Classified(
                chain, anisoSampling, identity, 0);
            var nonAnisoResolution = AlphaResolution.Classified(
                chain, nonAnisoSampling, identity, 0);
            var uniformResolution = AlphaResolution.Uniform(
                TriangleAlphaOutcome.ProvenOpaque);
            var refusedResolution = AlphaResolution.Refused(
                AlphaResolutionFailure.SemanticsUnknown);

            Assert.That(anisoResolution.HasAnisotropicSampling, Is.True);
            Assert.That(nonAnisoResolution.HasAnisotropicSampling, Is.False);
            Assert.That(uniformResolution.HasAnisotropicSampling, Is.False);
            Assert.That(refusedResolution.HasAnisotropicSampling, Is.False);
        }

        [Test]
        public void CompositeResolutions_PropagateAnisotropicSampling()
        {
            var chain = SingleLevelChain(8, 8, 255);
            var identity = new UvMapping(0, Vector2.one, Vector2.zero);
            var anisoSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Clamp,
                TextureAnisoMode.Anisotropic);
            var nonAnisoSampling = new TextureSampling(
                TextureFilterMode.Bilinear,
                TextureWrapMode.Clamp,
                TextureAnisoMode.None);

            var aniso = AlphaResolution.Classified(
                chain, anisoSampling, identity, 0);
            var nonAniso = AlphaResolution.Classified(
                chain, nonAnisoSampling, identity, 0);

            var product = AlphaResolution.Product(aniso, nonAniso);
            var disjunction = AlphaResolution.Or(aniso, nonAniso);
            var pureNonAnisoProduct = AlphaResolution.Product(nonAniso, nonAniso);

            Assert.That(product.HasAnisotropicSampling, Is.True);
            Assert.That(disjunction.HasAnisotropicSampling, Is.True);
            Assert.That(pureNonAnisoProduct.HasAnisotropicSampling, Is.False);
        }

        // --- Channel invariant --------------------------------------------

        /// <summary>
        /// `IsSupportedMapping` admits only UV channel 0
        /// (`AlphaSemanticsResolver.cs`), so a `Classified` resolution for
        /// any other channel is a programming defect, not a value the
        /// resolver's own admission path can ever produce. Design §6.1 step 2
        /// scopes the identity short-circuit to scale/offset only; the
        /// channel is `IsSupportedMapping`'s obligation. Without this
        /// invariant, a channel-non-zero mapping would silently reach
        /// `Classify` and have its scale/offset applied to `TriangleAlphaInput
        /// .Uv0` — another UV set's ST transforming set 0 — instead of being
        /// rejected outright.
        /// </summary>
        [Test]
        public void ClassifiedRejectsAnOutOfRangeUvChannel()
        {
            // Channels zero to three are the mesh channels the proof
            // carries; anything else refuses at the resolution boundary.
            Assert.Throws<ArgumentException>(() => AlphaResolution.Classified(
                Chain(Field(2, 2, 255)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp),
                new UvMapping(4, Vector2.one, Vector2.zero), 0));
        }

        // --- Mip chain aggregation --------------------------------------------

        [Test]
        public void EveryLevelOpaqueIsProvenOpaque()
        {
            var resolution = AlphaResolution.Classified(AllOpaqueChain(), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ALowerLevelTransparencyDefeatsAMipZeroOpaqueProof()
        {
            var resolution = AlphaResolution.Classified(OpaqueThenTransparentChain(), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void MipZeroTransparencyIsNotOverriddenByALowerOpaqueLevel()
        {
            var resolution = AlphaResolution.Classified(Chain(Field(2, 2, 0), Field(1, 1, 255)), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        /// <summary>
        /// Mip 0 genuinely answers Unknown (support budget exceeded) and the
        /// transparent level is deliberately LAST. An implementation that returns on
        /// the first Unknown reports Unknown and loses the refusal.
        /// </summary>
        [Test]
        public void TransparencyOutranksUnknownEvenWhenItComesLast()
        {
            var resolution = AlphaResolution.Classified(Chain(BudgetExceedingLevel(), Field(256, 128, 0)), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(SpanningTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        /// <summary>
        /// Mip 0 exceeds the classifier's support budget and answers Unknown; mip 1
        /// is fully opaque and answers ProvenOpaque. No level is transparent, so
        /// Unknown must survive to the end rather than being swallowed by the
        /// all-opaque conclusion.
        /// </summary>
        [Test]
        public void OneUnknownLevelWithNoTransparencyIsUnknown()
        {
            var resolution = AlphaResolution.Classified(Chain(BudgetExceedingLevel(), Field(256, 128, 255)), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(SpanningTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// Every level Unknown. A triangle with no UV0 is Unknown at every level
        /// regardless of contents, and the levels here are deliberately fully
        /// opaque so a short-circuiting implementation would answer ProvenOpaque.
        /// ProvenOpaque is also the zero value of TriangleAlphaOutcome, so an
        /// implementation that defaults instead of tracking sawUnknown reports it
        /// too.
        /// </summary>
        [Test]
        public void EveryLevelUnknownIsUnknown()
        {
            var resolution = AlphaResolution.Classified(AllOpaqueChain(), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            var noUv = TriangleAlphaInput.MissingUv0(
                Vector3.zero, Vector3.right, Vector3.up);

            Assert.That(
                resolution.Classify(noUv),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// Disagreement across levels must not be re-described as uniform either.
        /// </summary>
        [Test]
        public void ADisagreeingChainIsNotAUniformResolution()
        {
            var resolution = AlphaResolution.Classified(OpaqueThenTransparentChain(), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(resolution.TryGetUniformOutcome(out var outcome), Is.False);
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// A chain whose levels agree is still a classified resolution. Reporting it
        /// as uniform would let the deduplication consumer merge it.
        /// </summary>
        [Test]
        public void AnAgreeingChainIsStillNotAUniformResolution()
        {
            var resolution = AlphaResolution.Classified(AllOpaqueChain(), new TextureSampling(TextureFilterMode.Point, TextureWrapMode.Clamp), new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(resolution.TryGetUniformOutcome(out var outcome), Is.False);
            Assert.That(outcome, Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // --- Per-level without-evidence provenance -----------------------------

        /// <summary>
        /// Mip 0 carries no evidence (the capture flagged it, e.g. a
        /// non-resident consulted level) and its grid is fully opaque. A fold
        /// that consults the grid answers ProvenOpaque here; only the
        /// provenance forces Unknown for every triangle.
        /// </summary>
        [Test]
        public void ALevelWithoutEvidenceForcesUnknownEvenWhenEveryGridIsOpaque()
        {
            var resolution = AlphaResolution.Classified(
                ChainWithProvenance(
                    new[] { true, false }, Field(2, 2, 255), Field(1, 1, 255)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero),
                0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ALastLevelWithoutEvidenceForcesUnknown()
        {
            var resolution = AlphaResolution.Classified(
                ChainWithProvenance(
                    new[] { false, true }, Field(2, 2, 255), Field(1, 1, 255)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero),
                0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// MustRemainTransparent is absorbing, so a flagged level's Unknown
        /// must not swallow a later level's refusal either.
        /// </summary>
        [Test]
        public void TransparencyStillOutranksALevelWithoutEvidence()
        {
            var resolution = AlphaResolution.Classified(
                ChainWithProvenance(
                    new[] { true, false }, Field(2, 2, 255), Field(1, 1, 0)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero),
                0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        /// <summary>
        /// The consulted prefix is the proof's scope: a flagged level above
        /// the mip cap is outside every checked configuration, so it must not
        /// degrade a proof the cap already delimits.
        /// </summary>
        [Test]
        public void AFlaggedLevelAboveThePolicyCapDoesNotDegradeTheProof()
        {
            var resolution = AlphaResolution.Classified(
                ChainWithProvenance(
                    new[] { false, true }, Field(2, 2, 255), Field(1, 1, 255))
                    .LimitedTo(0),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero),
                0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void AProviderChainWithAFlaggedLevelClassifiesUnknown()
        {
            var resolution = ResolveSample(
                Sample(),
                TextureChannel.Alpha,
                Providing(ChainWithProvenance(
                    new[] { true, false },
                    Field(2, 2, 255), Field(1, 1, 255))));

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // --- A7 widenings: trilinear and anisotropic --------------------

        /// <summary>
        /// Trilinear selects two adjacent levels and blends them monotonically;
        /// the chain conjunction proves both operands, so every level opaque is
        /// still proven opaque and one non-opaque level still absorbs.
        /// </summary>
        [Test]
        public void TrilinearChainConjoinsEveryLevel()
        {
            var allOpaque = AlphaResolution.Classified(
                AllOpaqueChain(),
                new TextureSampling(
                    TextureFilterMode.Trilinear, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero), 0);
            Assert.That(
                allOpaque.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));

            var opaqueThenTransparent = AlphaResolution.Classified(
                OpaqueThenTransparentChain(),
                new TextureSampling(
                    TextureFilterMode.Trilinear, TextureWrapMode.Clamp),
                new UvMapping(0, Vector2.one, Vector2.zero), 0);
            Assert.That(
                opaqueThenTransparent.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        /// <summary>
        /// Anisotropy is provable exactly where the footprint stops mattering:
        /// a chain whose every level is fully opaque.
        /// </summary>
        [Test]
        public void AnisotropicAllOpaqueChainIsProvenOpaque()
        {
            var resolution = AlphaResolution.Classified(
                AllOpaqueChain(),
                new TextureSampling(
                    TextureFilterMode.Bilinear,
                    TextureWrapMode.Repeat,
                    TextureAnisoMode.Anisotropic),
                new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        /// <summary>
        /// One level that is neither fully opaque nor fully non-opaque leaves
        /// the anisotropic footprint unmodeled, so the conjunction refuses.
        /// </summary>
        [Test]
        public void AnisotropicPartlyOpaqueChainIsUnknown()
        {
            var resolution = AlphaResolution.Classified(
                Chain(MixedField()),
                new TextureSampling(
                    TextureFilterMode.Point,
                    TextureWrapMode.Clamp,
                    TextureAnisoMode.Anisotropic),
                new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        /// <summary>
        /// A fully non-opaque level absorbs before the anisotropic fallthrough:
        /// an average of values below the cutoff stays below it.
        /// </summary>
        [Test]
        public void AnisotropicChainWithANonOpaqueLevelIsAbsorbed()
        {
            var resolution = AlphaResolution.Classified(
                Chain(MixedField(), Field(1, 1, 0)),
                new TextureSampling(
                    TextureFilterMode.Point,
                    TextureWrapMode.Clamp,
                    TextureAnisoMode.Anisotropic),
                new UvMapping(0, Vector2.one, Vector2.zero), 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // --- product of two sampled terms (2026-09-07 design §5) --------

        private static TextureSample MaskSample(
            float scaleX = 1f,
            float scaleY = 1f,
            float offsetX = 0f,
            float offsetY = 0f)
        {
            return new TextureSample(
                new TextureSourceId("test:mask"),
                new UvMapping(
                    0,
                    new Vector2(scaleX, scaleY),
                    new Vector2(offsetX, offsetY)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp));
        }

        private static AlphaFieldProvider ProvidingTwo(
            AlphaMipChain mainChain,
            AlphaMipChain maskChain,
            bool provideMask = true)
        {
            return (TextureSourceId source, TextureChannel channel,
                out AlphaMipChain result) =>
            {
                if (source.Equals(new TextureSourceId("test:field")))
                {
                    result = mainChain;
                    return true;
                }

                if (provideMask &&
                    source.Equals(new TextureSourceId("test:mask")))
                {
                    result = maskChain;
                    return true;
                }

                result = null;
                return false;
            };
        }

        private static SemanticOutput<ScalarSemanticValue>
            ProductValue(float multiplier)
        {
            return SemanticOutput<ScalarSemanticValue>.Complete(
                ScalarSemanticValue.ProductChain(
                    new[] { Sample(), MaskSample() },
                    new[] { TextureChannel.Alpha, TextureChannel.Red },
                    multiplier));
        }

        // --- ProductChain: layered alpha products -----------------------------

        private static TextureSample ThirdSample()
        {
            return new TextureSample(
                new TextureSourceId("test:third"),
                new UvMapping(
                    0,
                    new Vector2(1f, 1f),
                    new Vector2(0f, 0f)),
                new TextureSampling(
                    TextureFilterMode.Point, TextureWrapMode.Clamp));
        }

        private static SemanticOutput<ScalarSemanticValue> ChainValue(
            float multiplier,
            int factorCount)
        {
            var samples = new List<TextureSample>();
            var channels = new List<TextureChannel>();
            var names = new[] { "test:field", "test:mask", "test:third" };
            for (var index = 0; index < factorCount; index++)
            {
                samples.Add(new TextureSample(
                    new TextureSourceId(names[index]),
                    new UvMapping(
                        0,
                        new Vector2(1f, 1f),
                        new Vector2(0f, 0f)),
                    new TextureSampling(
                        TextureFilterMode.Point, TextureWrapMode.Clamp)));
                channels.Add(index == 1
                    ? TextureChannel.Red
                    : TextureChannel.Alpha);
            }

            return SemanticOutput<ScalarSemanticValue>.Complete(
                ScalarSemanticValue.ProductChain(
                    samples, channels, multiplier));
        }

        private static AlphaFieldProvider ProvidingChainSources(
            AlphaMipChain mainChain,
            AlphaMipChain maskChain,
            AlphaMipChain thirdChain)
        {
            return (TextureSourceId source, TextureChannel channel,
                out AlphaMipChain result) =>
            {
                if (source.Equals(new TextureSourceId("test:field")))
                {
                    result = mainChain;
                    return true;
                }
                if (source.Equals(new TextureSourceId("test:mask")))
                {
                    result = maskChain;
                    return true;
                }
                if (source.Equals(new TextureSourceId("test:third")))
                {
                    result = thirdChain;
                    return true;
                }
                result = null;
                return false;
            };
        }

        [Test]
        public void ProductChainWithMultiplierAboveOneRefuses()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ChainValue(1.5f, 3), ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        [Test]
        public void ProductChainWithSubUnitMultiplierIsUniformlyTransparent()
        {
            // ProvidingNothing proves the lemma consults no texel: every
            // factor is bounded in [0,1] by the field contract, so a leading
            // constant below one keeps the whole product below one.
            var resolution = AlphaSemanticsResolver.Resolve(
                ChainValue(0.5f, 3), ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductChainOfAllOpaqueFieldsProvesTheTriangle()
        {
            // Three sampled factors: the falsifier is an implementation that
            // consults only the first two and never sees the third.
            var resolution = AlphaSemanticsResolver.Resolve(
                ChainValue(1f, 3),
                ProvidingChainSources(
                    AllOpaqueChain(), AllOpaqueChain(), AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop,
                0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                resolution.Classify(SpanningTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ProductChainWithOneTransparentFactorIsAbsorbed()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ChainValue(1f, 3),
                ProvidingChainSources(
                    AllOpaqueChain(),
                    OpaqueThenTransparentChain(),
                    AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop,
                0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductChainWithMissingFactorEvidenceFailsClosed()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ChainValue(1f, 3), ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.MissingTextureEvidence));
        }

        // --- SaturatingSum: layer alpha mode 3 --------------------------------

        [Test]
        public void SaturatingSumOfConstantsThatReachOneIsUniformlyOpaque()
        {
            // 0.6 + 0.6 saturates to exactly one: the fold must run through
            // the saturate, not through a plain transparent fallthrough.
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.SaturatingSum(
                        ScalarSemanticValue.Constant(0.6f),
                        ScalarSemanticValue.Constant(0.6f))),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome, Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void SaturatingSumWithOneConstantSide_PreservesTheOtherSide()
        {
            // saturate(1 + s) is exactly one for any s the field contract
            // attests in [0,1]: the constant-one side decides alone.
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Constant(1f),
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                Providing(MixedField()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome, Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void SaturatingSumOfTwoSampledTerms_ClassifiesByDisjunction()
        {
            // Each side alone proves its own opaque region and refutes its
            // own transparent region; the disjunction composes exactly that.
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(
                    MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(Chain(MixedField()), Chain(MixedField())),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out _), Is.False,
                "a disjunction of classified factors is never uniform");
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));

            // The transparent corner leaves each factor proven below one.
            // The fold composes no below-one proofs, because it carries no
            // additive classifier. The honest answer is Unknown. The shared
            // ruling mandates this expectation update.
            Assert.That(
                resolution.Classify(TransparentCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void SaturatingSumOfConstantsBelowOneIsUniformlyTransparent()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.SaturatingSum(
                        ScalarSemanticValue.Constant(0.25f),
                        ScalarSemanticValue.Constant(0.5f))),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void SaturatingSumOfMixedAndOpaqueClassifiesByDisjunction()
        {
            // Main: mip 0 opaque, mip 1 transparent (refutes every triangle
            // alone). Layer: all opaque (proves every triangle alone). The
            // disjunction lets the layer's proof carry the triangle that the
            // main refutes, which is exactly what saturate(1 + s) computes.
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(
                    MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(
                    OpaqueThenTransparentChain(), AllOpaqueChain()),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out _), Is.False,
                "a disjunction of classified factors is never uniform");
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void SaturatingSumOfTwoMixedFieldsIsUnknownWhereNeitherProves()
        {
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(
                    MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(
                    OpaqueThenTransparentChain(),
                    OpaqueThenTransparentChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            // Both factors refute every triangle through their second mip.
            // The absorbing arm now returns Unknown, because the fold
            // carries no additive classifier. The shared ruling mandates
            // this expectation update, because the old expectation pinned
            // a false proof claim.
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ComplementaryMasksSummingToIdenticallyOneAreNotProvenTransparent()
        {
            var fieldA = new AlphaTextureData(2, 2, new byte[] { 255, 255, 255, 0 });
            var fieldB = new AlphaTextureData(2, 2, new byte[] { 0, 255, 255, 255 });
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Texture(Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(Chain(fieldA), Chain(fieldB)), AlphaSamplingPolicy.ConservativeDesktop, 0);

            // The triangle must cover both zero texels with positive area,
            // so each factor holds a sub-one witness and neither factor
            // proves anything alone. The spanning corner triangle misses
            // texel (1, 1) in exact arithmetic, and the sound opaque arm
            // then answers ProvenOpaque from field A alone.
            Assert.That(
                resolution.Classify(FlatTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void SaturatingSumOfTransparentScaledSampleAndRefutingFieldIsUnknown()
        {
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.TextureTimesConstant(
                    Sample(), TextureChannel.Alpha, 0.5f),
                ScalarSemanticValue.Texture(MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(
                    Chain(Field(1, 1, 255)), OpaqueThenTransparentChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // --- layer UV channels: stage B ---------------------------------------

        /// <summary>
        /// Builds the corner triangle carrying two UV sets: uv0 in the
        /// transparent half of uv space and uv1 in the opaque half. A
        /// resolution naming channel one must select the uv1 set; an
        /// implementation that reads uv0 anyway answers transparent and
        /// fails.
        /// </summary>
        private static TriangleAlphaInput TwoChannelTriangle()
        {
            var uv0Set = new Vector2[][]
            {
                new[]
                {
                    new Vector2(0.55f, 0.55f),
                    new Vector2(0.95f, 0.55f),
                    new Vector2(0.55f, 0.95f),
                },
            };
            var uv1Set = new Vector2[]
            {
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.45f),
            };
            var input = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                uv0Set[0][0], uv0Set[0][1], uv0Set[0][2]);
            return input.WithChannels(
                new IReadOnlyList<Vector2>[] { uv1Set }, 0, 1, 2);
        }

        private static AlphaFieldProvider ProvidingLayerField(
            AlphaMipChain chain)
        {
            return (TextureSourceId source, TextureChannel channel,
                out AlphaMipChain result) =>
            {
                if (source.Equals(new TextureSourceId("test:layer")))
                {
                    result = chain;
                    return true;
                }

                result = null;
                return false;
            };
        }

        [Test]
        public void LayerChannelMapping_SelectsTheNamedChannel()
        {
            var value = ScalarSemanticValue.Texture(
                new TextureSample(
                    new TextureSourceId("test:layer"),
                    new UvMapping(
                        1,
                        new Vector2(1f, 1f),
                        new Vector2(0f, 0f)),
                    new TextureSampling(
                        TextureFilterMode.Point, TextureWrapMode.Clamp)),
                TextureChannel.Alpha);
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingLayerField(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(TwoChannelTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                "the uv1 coordinates name the opaque region; reading " +
                "uv0 instead would answer transparent");
        }

        [Test]
        public void LayerChannelMapping_MissingMeshChannel_IsUnknown()
        {
            var value = ScalarSemanticValue.Texture(
                new TextureSample(
                    new TextureSourceId("test:layer"),
                    new UvMapping(
                        1,
                        new Vector2(1f, 1f),
                        new Vector2(0f, 0f)),
                    new TextureSampling(
                        TextureFilterMode.Point, TextureWrapMode.Clamp)),
                TextureChannel.Alpha);
            var input = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.45f));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingLayerField(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            // The mesh carries no uv1 set, so the sampled coordinate is
            // unknowable and the triangle stays unproven.
            Assert.That(
                resolution.Classify(input),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void LayerChannelMapping_WithAffineTransform_TransformsChannelCoordinates()
        {
            var field = new AlphaTextureData(
                4,
                4,
                new byte[]
                {
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 0,
                    0, 0, 0, 255,
                });
            var uv0Set = new Vector2[][]
            {
                new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(0.1f, 0f),
                    new Vector2(0f, 0.1f),
                },
            };
            var uv1Set = new Vector2[]
            {
                new Vector2(0.3f, 0.3f),
                new Vector2(0.4f, 0.3f),
                new Vector2(0.3f, 0.4f),
            };
            var triangle = TriangleAlphaInput.WithUv0(
                Vector3.zero, Vector3.right, Vector3.up,
                uv0Set[0][0], uv0Set[0][1], uv0Set[0][2])
                .WithChannels(new IReadOnlyList<Vector2>[] { uv1Set }, 0, 1, 2);

            var value = ScalarSemanticValue.Texture(
                Sample(
                    TextureFilterMode.Point,
                    TextureWrapMode.Clamp,
                    uvChannel: 1,
                    scaleX: 2f,
                    scaleY: 2f,
                    offsetX: 0.5f,
                    offsetY: 0.25f),
                TextureChannel.Alpha);
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                Providing(field), AlphaSamplingPolicy.AcceptedNonAnisotropic,
                0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(triangle),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                "channel 1 coordinates (0.3, 0.3) scaled by (2, 2) and offset by (0.5, 0.25) " +
                "must land in the opaque corner (1.1, 0.85); untransformed channel 1 or " +
                "transformed channel 0 would remain transparent");
        }

        [Test]
        public void SaturatingSumWithMissingEvidenceFailsClosed()
        {
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Constant(1f),
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            // The constant-one side alone cannot prove the saturate without
            // the other side's range attestation, so a missing field must
            // refuse rather than answer opaque.
            Assert.That(resolution.IsResolved, Is.False);
        }

        // --- SaturatingDifference: layer alpha mode 4 -------------------------

        [Test]
        public void SaturatingDifferenceWithZeroConstantSubtrahend_PreservesTheMinuend()
        {
            var value = ScalarSemanticValue.SaturatingDifference(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Constant(0f));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                Providing(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void SaturatingDifferenceOfSampledTermsIsUniformlyTransparent()
        {
            // The field contract attests "strictly below one", never "exactly
            // zero", so m - s >= 1 is unprovable when the subtrahend samples.
            var value = ScalarSemanticValue.SaturatingDifference(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(
                    MaskSample(), TextureChannel.Red));
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingTwo(AllOpaqueChain(), AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void SaturatingDifferenceOfConstantsFoldsSaturating()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(
                    ScalarSemanticValue.SaturatingDifference(
                        ScalarSemanticValue.Constant(0.6f),
                        ScalarSemanticValue.Constant(0.6f))),
                ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductWithMultiplierAboveOneRefuses()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1.5f), ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.UnsupportedMultiplier));
        }

        [Test]
        public void ProductWithSubUnitMultiplierIsUniformMustRemainTransparent()
        {
            // ProvidingNothing proves the lemma consults no texel: both
            // factors are bounded in [0,1] by the field contract, so a
            // factor strictly below one keeps the product below one.
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(0.5f), ProvidingNothing(), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out var outcome),
                Is.True);
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductOfTwoAllOpaqueFieldsProvesTheTriangle()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1f),
                ProvidingTwo(AllOpaqueChain(), AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.True);
            Assert.That(
                resolution.TryGetUniformOutcome(out _),
                Is.False,
                "a product of two sampled fields is never uniform");
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ProductWithANonOpaqueSecondFactorMipIsAbsorbed()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1f),
                ProvidingTwo(
                    AllOpaqueChain(), OpaqueThenTransparentChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            // MustRemainTransparent is absorbing: the mask's transparent
            // mip vetoes the triangle even though the main field proves.
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductWithAnUnknownSecondFactorIsUnknown()
        {
            // The budget refusal is the classifier's own, so the footprint
            // must not preempt it with its own Unknown before the fold.
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1f),
                ProvidingTwo(
                    AllOpaqueChain(), Chain(BudgetExceedingLevel())),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 0);

            // Unknown must not exit early as ProvenOpaque: against the
            // spanning triangle the second factor's budget-exceeding level
            // answers Unknown, and the product is exactly one only when
            // both factors are one.
            Assert.That(
                resolution.Classify(SpanningTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        [Test]
        public void ProductWithMissingSecondFieldRefusesMissingEvidence()
        {
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1f),
                ProvidingTwo(AllOpaqueChain(), null, provideMask: false), AlphaSamplingPolicy.ConservativeDesktop, 0);

            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(
                resolution.Failure,
                Is.EqualTo(AlphaResolutionFailure.MissingTextureEvidence));
        }

        [Test]
        public void ProductWithMixedFactorsClassifiesEachTriangleIndependently()
        {
            // Both factors' per-triangle predicates are the point, so the
            // footprint must not answer first.
            var resolution = AlphaSemanticsResolver.Resolve(
                ProductValue(1f),
                ProvidingTwo(Chain(MixedField()), Chain(MixedField())),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 0);

            // Both factors are opaque only over the bottom half: the
            // corner triangle proves, the spanning triangle does not.
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                resolution.Classify(SpanningTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // --- noise density percent (2026-09-11 policy thresholds) ------------

        /// <summary>
        /// The percent travels from Resolve to the classifier: the same
        /// evidence proves with density 50 and refuses with density 0, so
        /// the value cannot be lost on the way.
        /// </summary>
        [Test]
        public void DensityPercentReachesClassificationThroughResolve()
        {
            // A chain whose sole level holds one erased texel beside
            // three opaque ones. The triangle covers the whole 2x2
            // region. Resolve with density 50 proves; Resolve with
            // density 0 does not. Same evidence, same provider. The
            // density verdict is the classifier's own, so the footprint
            // must not preempt either arm with its own Unknown.
            var flags = new byte[]
            {
                255, 255,
                255, AlphaTextureData.ErasedFlag,
            };
            var chain = Chain(new AlphaTextureData(2, 2, flags));
            var proven = AlphaSemanticsResolver.Resolve(
                SampledAlpha(), Providing(chain),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 50);
            var refused = AlphaSemanticsResolver.Resolve(
                SampledAlpha(), Providing(chain),
                AlphaSamplingPolicy.AcceptedNonAnisotropic, 0);

            Assert.That(
                proven.Classify(FlatTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
            Assert.That(
                refused.Classify(FlatTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent));
        }

        // --- mapped mask samples (threshold envelope) -------------------------

        private static AlphaResolution ResolveComplete(
            ScalarSemanticValue value,
            AlphaFieldProvider provider,
            AlphaSamplingPolicy samplingPolicy =
                AlphaSamplingPolicy.ConservativeDesktop)
        {
            return AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                provider, samplingPolicy, 0);
        }

        [Test]
        public void MappedSample_UniformlyBelowOne_NeedsNoTexel()
        {
            // The uniform arm still needs the provider's range attestation,
            // exactly like the scaled constant's lemma (the [0, 1] bound is
            // what keeps the endpoint image below one), so the provider here
            // serves a chain. The pin is the uniform outcome itself: an
            // implementation that skips the arms and classifies the all-
            // opaque chain answers ProvenOpaque per triangle and exposes no
            // uniform outcome, failing the first assertion.
            var map = AffineAlphaMap.FromBinary32(0.5f, 0f);
            var value = ScalarSemanticValue.MappedTexture(
                Sample(), TextureChannel.Red, map);
            var resolution = ResolveComplete(
                value, Providing(AllOpaqueChain()));
            Assert.That(resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(outcome, Is.EqualTo(
                TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void MappedSample_MissingField_RefusesByName()
        {
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var value = ScalarSemanticValue.MappedTexture(
                Sample(), TextureChannel.Red, map);
            var resolution = ResolveComplete(value, ProvidingNothing());
            Assert.That(resolution.IsResolved, Is.False);
            Assert.That(resolution.Failure, Is.EqualTo(
                AlphaResolutionFailure.MissingTextureEvidence));
        }

        [Test]
        public void MappedSample_ClassifiesThroughTheChain()
        {
            var map = AffineAlphaMap.FromBinary32(1f, 0.5f);
            var value = ScalarSemanticValue.MappedTexture(
                Sample(), TextureChannel.Red, map);
            var resolution = ResolveComplete(
                value, Providing(AllOpaqueChain()));
            Assert.That(resolution.TryGetUniformOutcome(out _), Is.False);
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void ProductChain_UniformTransparentFactor_AbsorbsTheProduct()
        {
            var main = Sample();
            var mask = Sample();
            var map = AffineAlphaMap.FromBinary32(0.5f, 0f);
            var value = ScalarSemanticValue.ProductChain(
                new[] { main, mask },
                new[] { TextureChannel.Alpha, TextureChannel.Red },
                1f,
                new AffineAlphaMap?[] { null, map });
            var resolution = ResolveComplete(
                value, Providing(AllOpaqueChain()));
            Assert.That(resolution.TryGetUniformOutcome(out var outcome), Is.True);
            Assert.That(outcome, Is.EqualTo(
                TriangleAlphaOutcome.MustRemainTransparent));
        }

        [Test]
        public void ProductChain_UniformOpaqueFactor_DropsOut()
        {
            var main = Sample();
            var mask = Sample();
            var map = AffineAlphaMap.FromBinary32(1f, 1f);
            var value = ScalarSemanticValue.ProductChain(
                new[] { main, mask },
                new[] { TextureChannel.Alpha, TextureChannel.Red },
                1f,
                new AffineAlphaMap?[] { null, map });
            var resolution = ResolveComplete(
                value, Providing(AllOpaqueChain()));
            Assert.That(
                resolution.Classify(OpaqueCornerTriangle()),
                Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque));
        }

        [Test]
        public void LayerSamplingSecondaryChannelWithNaN_YieldsUnknownOutcomeWithoutThrowing()
        {
            var value = ScalarSemanticValue.Texture(
                new TextureSample(
                    new TextureSourceId("test:layer"),
                    new UvMapping(
                        1,
                        new Vector2(1f, 1f),
                        new Vector2(0f, 0f)),
                    new TextureSampling(
                        TextureFilterMode.Point, TextureWrapMode.Clamp)),
                TextureChannel.Alpha);
            var resolution = AlphaSemanticsResolver.Resolve(
                SemanticOutput<ScalarSemanticValue>.Complete(value),
                ProvidingLayerField(AllOpaqueChain()), AlphaSamplingPolicy.ConservativeDesktop, 0);

            var uv1Set = new Vector2[]
            {
                new Vector2(float.NaN, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.45f),
            };
            var triangle = CornerTriangle()
                .WithChannels(new IReadOnlyList<Vector2>[] { uv1Set }, 0, 1, 2);

            Assert.That(resolution.IsResolved, Is.True);
            var outcome = TriangleAlphaOutcome.MustRemainTransparent;
            Assert.DoesNotThrow(() =>
            {
                outcome = resolution.Classify(triangle);
            });
            Assert.That(
                outcome,
                Is.EqualTo(TriangleAlphaOutcome.Unknown));
        }

        // --- explicit policy propagation (2026-10-10 platform plan, task 2) --

        /// <summary>
        /// The policy and outcome enums are internal, so a public NUnit
        /// TestCase cannot carry them as parameters (CS0051). Every paired
        /// test below enumerates the two policies inside the test body,
        /// exactly like <see cref="SelectedPolicyControlsMixedFieldProof"/>.
        /// </summary>
        private static (AlphaSamplingPolicy Policy,
                        TriangleAlphaOutcome Expected)[]
            PolicyPair(
                TriangleAlphaOutcome conservative,
                TriangleAlphaOutcome accepted)
        {
            return new[]
            {
                (AlphaSamplingPolicy.ConservativeDesktop, conservative),
                (AlphaSamplingPolicy.AcceptedNonAnisotropic, accepted),
            };
        }

        [Test]
        public void MappedSample_SelectedPolicyControlsTheLocalCorner()
        {
            // The classified mapped arm projects its sampling like the plain
            // arm: the conservative policy keeps the mixed field unproven,
            // and the accepted policy proves the same corner. The identity
            // pair cannot construct a map, so this fixture scales by two
            // and shifts by minus one half: the map's endpoint image still
            // crosses one, so the arm stays classified, and the corner's
            // mapped footprint lands inside the clamp-clamped opaque half.
            var map = AffineAlphaMap.FromBinary32(2f, -0.5f);
            var value = ScalarSemanticValue.MappedTexture(
                Sample(), TextureChannel.Alpha, map);

            foreach (var (policy, expected) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SemanticOutput<ScalarSemanticValue>.Complete(value),
                    Providing(MixedField()), policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        [Test]
        public void Product_MixedMaskFactorBlocksConservativeProof()
        {
            // The main factor is fully opaque, so the mask alone decides:
            // the conservative proof is blocked, and acceptance must reach
            // the second (mask) factor for the corner to prove.
            foreach (var (policy, expected) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    ProductValue(1f),
                    ProvidingTwo(AllOpaqueChain(), Chain(MixedField())),
                    policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        [Test]
        public void Product_MixedMainFactorBlocksConservativeProof()
        {
            // The mask factor is fully opaque, so the main alone decides:
            // the conservative proof is blocked, and acceptance must reach
            // the first (main) factor for the corner to prove.
            foreach (var (policy, expected) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    ProductValue(1f),
                    ProvidingTwo(Chain(MixedField()), AllOpaqueChain()),
                    policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        [Test]
        public void SaturatingSum_NestedSamplesRetainTheSelectedPolicy()
        {
            // A nested resolver that reverted to a default conservative
            // policy would answer Unknown on the accepted arm.
            var value = ScalarSemanticValue.SaturatingSum(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Texture(
                    MaskSample(), TextureChannel.Red));

            foreach (var (policy, expected) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SemanticOutput<ScalarSemanticValue>.Complete(value),
                    ProvidingTwo(Chain(MixedField()), Chain(MixedField())),
                    policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        [Test]
        public void ZeroSubtrahendDifference_NestedSampleRetainsThePolicy()
        {
            // saturate(m - 0) resolves the minuend through a nested call:
            // that call must carry the selected policy, not a default.
            var value = ScalarSemanticValue.SaturatingDifference(
                ScalarSemanticValue.Texture(
                    Sample(), TextureChannel.Alpha),
                ScalarSemanticValue.Constant(0f));

            foreach (var (policy, expected) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SemanticOutput<ScalarSemanticValue>.Complete(value),
                    Providing(MixedField()), policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(expected),
                    policy.ToString());
            }
        }

        [Test]
        public void FullyOpaqueChain_IsProvenOpaqueUnderBothPolicies()
        {
            // Anisotropy is provable exactly where the footprint stops
            // mattering: a chain whose every level is fully opaque.
            foreach (var (policy, _) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SampledAlpha(), Providing(AllOpaqueChain()), policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(TriangleAlphaOutcome.ProvenOpaque),
                    policy.ToString());
            }
        }

        [Test]
        public void UnknownFirstMipWithTransparentLaterMip_AbsorbsUnderBothPolicies()
        {
            // Mip 0 answers Unknown and the fully non-opaque later level is
            // absorbing, so transparent outranks Unknown in both modes.
            // Each level halves both axes, so the successor of the
            // 512x256 budget level is 256x128. The spanning triangle is
            // the one whose footprint exceeds the support budget, so mip 0
            // answers Unknown in both modes and the later level decides.
            var chain = Chain(BudgetExceedingLevel(), Field(256, 128, 0));
            foreach (var (policy, _) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SampledAlpha(), Providing(chain), policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(SpanningTriangle()),
                    Is.EqualTo(TriangleAlphaOutcome.MustRemainTransparent),
                    policy.ToString());
            }
        }

        [Test]
        public void MissingMipProvenance_IsNotAuthorizedByAcceptance()
        {
            // The flagged level's grid is fully opaque on purpose: a fold
            // that consulted the grid under the accepted policy would
            // fabricate a proof the capture never attested.
            var chain = ChainWithProvenance(
                new[] { true, false },
                Field(2, 2, 255), Field(1, 1, 255));
            foreach (var (policy, _) in PolicyPair(
                TriangleAlphaOutcome.Unknown,
                TriangleAlphaOutcome.ProvenOpaque))
            {
                var resolution = AlphaSemanticsResolver.Resolve(
                    SampledAlpha(), Providing(chain), policy, 0);
                Assert.That(resolution.IsResolved, Is.True);
                Assert.That(
                    resolution.Classify(OpaqueCornerTriangle()),
                    Is.EqualTo(TriangleAlphaOutcome.Unknown),
                    policy.ToString());
            }
        }

    }
}
