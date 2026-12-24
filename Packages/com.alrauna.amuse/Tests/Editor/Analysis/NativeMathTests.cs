using System;
using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class NativeMathTests
    {
        [Test]
        public void ExactProductsStayOnTheLinearSrgbSegment()
        {
            var tint = new Color(.5f, .25f, 1);
            Assert.That(NativeMath.TryBake(new Color32(10, 8, 50, 29), tint, true, out var pixel), Is.True);
            Assert.That(pixel, Is.EqualTo(new Color32(5, 2, 50, 29)));
            Assert.That(NativeMath.TryBake(new Color32(12, 8, 50, 29), tint, true, out _), Is.False);
        }

        // Error vectors in normalized scalar units, not recommended preset tolerances.
        [TestCase(2)]
        [TestCase(16)]
        [TestCase(256)]
        [TestCase(4096)]
        public void MeasurePerUseErrorsAcrossUnitInterval(int divisions)
        {
            double peak = 0, total = 0;
            float radius = 1f / divisions;
            for (int i = 0; i < divisions; i += 2)
            {
                float[] values = { (i + 2) * radius, i * radius, (i + 0.5f) * radius };
                Assert.That(NativeMath.TryCommon(values, radius, out float common), Is.True);
                Assert.That(common, Is.EqualTo((i + 1) * radius));
                foreach (float value in values)
                {
                    double error = Math.Abs((double)value - common);
                    Assert.That(error, Is.LessThanOrEqualTo((double)radius));
                    peak = Math.Max(peak, error);
                    total += error;
                }
            }
            double mean = total / (3 * divisions / 2);
            Assert.That(peak, Is.EqualTo((double)radius));
            Assert.That(mean, Is.EqualTo(5.0 * radius / 6));
            TestContext.WriteLine($"divisions={divisions}, mean={mean:R}, peak={peak:R}");
        }

        [Test]
        public void PairwiseChainCannotAdmitOutlyingOriginal()
        {
            Assert.That(NativeMath.TryCommon(new[] { 0f, .25f, .5f, .75f }, .25f, out _), Is.False);
        }

        [Test]
        public void PreferAuthoredTieAndCheckActualRoundedMidpoint()
        {
            const float step = 1f / 16777216;
            float[] values = { .5f, .5f + step, .5f + 3 * step };
            Assert.That(NativeMath.TryCommon(values, 2 * step, out float common), Is.True);
            Assert.That(common, Is.EqualTo(values[1]));
            Assert.That(NativeMath.TryCommon(values, 1.5f * step, out _), Is.False);
            Assert.That(NativeMath.TryCommon(new[] { .3f, .3f }, 0, out common), Is.True);
            Assert.That(common, Is.EqualTo(.3f));
        }

        [Test]
        public void NoCommonValueWithoutSamples()
        {
            Assert.That(NativeMath.TryCommon(null, 0, out _), Is.False);
            Assert.That(NativeMath.TryCommon(Array.Empty<float>(), 0, out _), Is.False);
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(-.1f)]
        [TestCase(1.1f)]
        public void InvalidInputsNeverBecomeNeutral(float invalid)
        {
            Assert.That(NativeMath.TryCommon(new[] { .5f, invalid }, 1, out _), Is.False);
            Assert.That(NativeMath.TryCommon(new[] { .5f }, invalid, out _), Is.False);
            Assert.That(NativeMath.TryBake(default, new Color(1, invalid, 0), true, out _), Is.False);
        }

        [Test]
        public void OnlyExactLinearProductsPreserveTheMask()
        {
            var source = new Color32(254, 128, 37, 19);
            Assert.That(NativeMath.TryBake(source, new Color(.5f, .25f, 1), false, out var pixel), Is.True);
            Assert.That(pixel, Is.EqualTo(new Color32(127, 32, 37, 19)));
            Assert.That(NativeMath.TryBake(source, new Color(1, 1, .5f), false, out _), Is.False);
            Assert.That(NativeMath.TryBake(new Color32(255, 0, 0, 0), new Color(1f / 255, 1, 1), false, out _), Is.False);
        }

        [Test]
        public void SrgbNeverScalesNonlinearCodesAsLinearBytes()
        {
            var source = new Color32(254, 128, 0, 97);
            Assert.That(NativeMath.TryBake(source, new Color(1, 0, .7f), true, out var pixel), Is.True);
            Assert.That(pixel, Is.EqualTo(new Color32(254, 0, 0, 97)));
            Assert.That(NativeMath.TryBake(source, new Color(.5f, 1, 1), true, out _), Is.False);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AlphaChangesAreNeverBaked(bool srgb)
        {
            Assert.That(NativeMath.TryBake(default, new Color(1, 1, 1, .5f), srgb, out _), Is.False);
        }
    }
}
