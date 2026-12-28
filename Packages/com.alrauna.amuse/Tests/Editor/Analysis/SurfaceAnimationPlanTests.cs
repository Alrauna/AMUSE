using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class SurfaceAnimationPlanTests
    {
        // --- Falsifier 4: the authored default is one of the reachable tuples. ---
        [TestCase(32, 32, true), TestCase(33, 32, false), TestCase(32, 33, false)]
        public void ACompleteTupleSequenceMustFitBothIndependentLimits(int tuples, int controls, bool fits)
        {
            Assert.That(SurfaceAnimationPlan.Fits(tuples, 2, controls), Is.EqualTo(fits));
        }
    }
}
