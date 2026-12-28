using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class RendererJoinPlanTests
    {
        private static RendererJoinFacts Part(int index, string state, int vertices, params string[] shapes) =>
            new RendererJoinFacts(index, index, index + 1, index + 4, index.ToString(), new[] { index },
                RendererJoinRefusal.None, state, default, vertices, 12, 3, vertices, shapes: shapes);

        // --- Falsifier 2: an unrelated pose or a colliding shape must not poison compatible siblings. ---
        [Test]
        public void CollisionsAndSeparateSpacesNeverEnterTheSameBatch()
        {
            var facts = new[] { Part(0, "a", 3, "one"), Part(1, "b", 3), Part(2, "a", 3, "one"), Part(3, "a", 3, "two") };
            var plans = RendererJoinPlan.Plan(facts, new MaterialPolicies(new MaterialPolicy(0, 2)), true);
            Assert.That(plans.Any(p => p.Orders.SequenceEqual(new[] { 0, 3 })), Is.True);
            Assert.That(plans.SelectMany(p => p.Orders), Has.No.Member(1));
            Assert.That(plans.Any(p => p.Orders.Contains(0) && p.Orders.Contains(2)), Is.False);
        }

        [TestCase(65535, 12), TestCase(65536, 24)]
        public void PromotedTriangleStorageIsReservedBeforeAllocation(int vertices, int indexBytes)
        {
            var plan = new RendererJoinPlan(new[] { Part(0, "a", 3), Part(1, "a", vertices - 3) });
            long bytes = plan.MeshBytes(false, false, out var peak, out _);
            Assert.That(bytes, Is.EqualTo(vertices * 12L + indexBytes));
            Assert.That(peak, Is.GreaterThan(bytes));
        }
    }
}
