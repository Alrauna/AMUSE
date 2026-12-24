using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class SemanticErrorTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void MeasuredCenterBalancesBothEndsWithoutWeightingRepeatedColors(bool hdr)
        {
            var low = hdr ? new Color(2, 2, 2) : Color.black;
            var high = hdr ? new Color(8, 8, 8) : Color.white;
            var center = new SemanticColorCenter(hdr);
            center.Include(low);
            center.Include(low);
            center.Include(high);
            // OKLab neutral L=1/2 means (1/2)^3 linear; equal relative
            // intensity error between 2 and 8 requires the harmonic mean.
            var color = center.Linear(0.5f);
            Assert.That(color.r, Is.EqualTo(hdr ? 3.2f : 0.125f).Within(1e-6));
            Assert.That(color.g, Is.EqualTo(color.r).Within(1e-6));
            Assert.That(color.b, Is.EqualTo(color.r).Within(1e-6));
            Assert.That(color.a, Is.EqualTo(0.5f));
        }

        [Test]
        public void LocalDamageCannotDisappearIntoTheGlobalAverage()
        {
            var image = new ErrorDistribution();
            for (var i = 0; i < 100; i++) image.Sample(default);
            image.EndRegion();
            var budget = new SemanticError();
            budget.Scalar(0, 0.75, 1);
            image.Sample(budget);
            image.Sample(budget);
            image.EndRegion();
            Assert.That(image.Typical, Is.LessThan(0.12));
            Assert.That(image.Hottest, Is.EqualTo(0.75));
            Assert.That(image.Accepts(0.12, 0.5, 1), Is.False);
            budget.Scalar(0.5, 0.8, 1);
            image.Sample(budget);
            Assert.That(image.Accepts(1, 1, 1), Is.False);
        }

        [Test]
        public void HdrHueAndIntensityHaveIndependentHardLimits()
        {
            var sameHue = new SemanticError();
            sameHue.Hdr(new Color(2, 0, 0), new Color(4, 0, 0), 0.5, 0);
            Assert.That(sameHue.Fits, Is.False);
            var hue = new SemanticError();
            hue.Hdr(new Color(2, 0, 0), new Color(0, 2, 0), 1, 0.5);
            Assert.That(hue.Fits, Is.False);
        }

        [Test]
        public void PerceptualDistanceAndAngleAreNotByteOrChannelDifferences()
        {
            var dark = new SemanticError();
            dark.Display(Color.black, new Color(0.001f, 0.001f, 0.001f), 0.05);
            Assert.That(dark.Fits, Is.False);
            var normal = new SemanticError();
            normal.Normal(Vector3.forward, new Vector3(1, 0, 1), 50);
            Assert.That(normal.Spent, Is.EqualTo(0.9).Within(1e-6));
            normal.Normal(Vector3.zero, Vector3.forward, 180);
            Assert.That(normal.Fits, Is.False);
        }

        [Test]
        public void NoToleranceAuthorizesAlphaOrNonfiniteSamples()
        {
            var alpha = new SemanticError();
            alpha.Display(Color.white, new Color(1, 1, 1, 0.999f), 1);
            Assert.That(alpha.Fits, Is.False);
            var invalid = new SemanticError();
            invalid.Scalar(0, double.NaN, 1);
            Assert.That(invalid.Fits, Is.False);
            Assert.That(new ErrorDistribution().Accepts(1, 1, 1), Is.False);
        }
    }
}
