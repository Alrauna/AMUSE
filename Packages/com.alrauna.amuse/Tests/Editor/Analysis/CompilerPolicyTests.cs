using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class CompilerPolicyTests
    {
        [Test]
        public void AVerifiedMemoryWinCountsEvenWhenTheSlotCountTies()
        {
            var original = new CompilerArm { Stats = new CompilerSdkStats { Rank = "Good", Slots = 5, MeshBytes = 256 } };
            var candidate = new CompilerArm { Stats = new CompilerSdkStats { Rank = "Good", Slots = 5, MeshBytes = 128 } };
            var comparison = new CompilerComparisonResult { Control = original, Options = new[] { candidate } };
            comparison.Choose();
            Assert.That(comparison.Selected, Is.SameAs(candidate));
        }
        [Test]
        public void PrioritiesChooseDifferentRealTradeoffsAndLimitsRemainHard()
        {
            var limits = new long[(int)Metric.Count];
            CompilerRecipe Option(string id, int slots, Metric gain, long cost = 0)
            {
                var values = new long[limits.Length];
                values[(int)Metric.Reads] = cost;
                values[(int)gain] = -1;
                return new CompilerRecipe(id, new CompilerDelta(values), slots);
            }
            var cpu = Option("cpu", 5, Metric.Submissions, 1);
            var gpu = Option("gpu", 6, Metric.Reads);
            var memory = Option("memory", 6, Metric.Mesh);
            Assert.That(new CompilerPolicy(0).Assess(cpu.Delta, true).Reason, Is.Not.Null);
            limits[(int)Metric.Reads] = 1;
            var policy = new CompilerPolicy(0, 1, 0, limits);
            Assert.That(policy.Assess(cpu.Delta, false).Reason, Is.Null);
            Assert.That(policy.Compare(cpu,gpu), Is.Negative);
            Assert.That(policy.WithPriority(2).Compare(cpu,gpu), Is.Positive);
            Assert.That(policy.WithPriority(3).Compare(memory,gpu), Is.Negative);
            Assert.That(new CompilerPolicy(0, 4, 4, limits).Compare(memory,cpu), Is.Negative);
            Assert.That(new CompilerPolicy(5, 2, 0, limits).Compare(cpu,gpu), Is.Negative);
            Assert.That(new CompilerPolicy(0, 5).Valid, Is.False);
            Assert.That(new CompilerPolicy(0, 4, -1).Valid, Is.False);
            limits[0] = -1;
            Assert.That(new CompilerPolicy(0, 0, 0, limits).Valid, Is.False);
            limits[0] = long.MaxValue;
            var max = new CompilerCost(limits);
            limits[0] = -1;
            Assert.Throws<OverflowException>(() => CompilerDelta.Between(new CompilerCost(limits), max));
        }

    }
}
