using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class CompilerFrontierTests
    {
        private static CompilerOffer Pair(int i, string write, string[] requires = null)
        {
            var cost = new long[(int)Metric.Count];
            cost[(int)Metric.Mesh] = 80;
            var group = new SelectionCandidate(new[] { 2*i, 2*i+1 },
                new[] { new ResourceCost(ResourceKind.Mesh, 0, 80) }, direct: 1);
            return new CompilerOffer(i.ToString(), "pair", group, new CompilerDelta(cost), 19,
                new[] { write }, requires: requires);
        }

        [Test]
        public void BestLegalPartitionMatchesSmallExhaustiveSearchAndChargesReferencesOnce()
        {
            Assert.That(CompilerFrontier.Search(Array.Empty<CompilerOffer>(), default, 8), Is.Empty);
            for (int n = 1; n <= 5; n++)
            for (int mod = 1; mod <= n; mod++)
            {
                var offers = Enumerable.Range(0,n).Select(i => Pair(i,(i%mod).ToString())).ToArray();
                var best = Enumerable.Range(0,1 << n).Select(mask => Enumerable.Range(0,n)
                    .Where(i => (mask & (1 << i)) != 0).ToArray()).Where(set => set.Select(i => i%mod).Distinct().Count() == set.Length)
                    .Max(set => set.Length);
                var search = CompilerFrontier.Search(offers, default, 8);
                Assert.That(search.Min(r => r.Slots), Is.EqualTo(20 - best));
                Assert.That(search.All(r => r.Delta[Metric.Mesh] == 80), Is.True);
                Assert.That(search.Select(r => r.Id), Is.EqualTo(CompilerFrontier.Search(offers.Reverse().ToArray(), default, 8).Select(r => r.Id)));
            }
        }

        [Test]
        public void SearchDropsOrphansAndReturnsEightDistinctConflictingOptions()
        {
            var offers = Enumerable.Range(0,10).Select(i => Pair(i,"same")).ToArray();
            var result = CompilerFrontier.Search(offers.Concat(offers).ToArray(), default, 8, out var cut);
            Assert.That(cut, Is.True);
            Assert.That(result.Select(r => r.Id).Distinct().Count(), Is.EqualTo(8));
            Assert.That(CompilerFrontier.Search(new[] { Pair(1,"a",new[] { "missing" }) }, default, 8), Is.Empty);
        }
        [Test]
        public void CoveredWorkOnlySurvivesAsAPrerequisiteAndUncertainWorkRequiresComparison()
        {
            CompilerOffer Offer(int i, StackEffect effect, string[] requires = null)
            {
                var pair = Pair(i,i.ToString());
                return new CompilerOffer(pair.Id,pair.Kind,pair.Group,pair.Delta,19,new[] { pair.Id },requires:requires,effect:effect);
            }
            var covered = Offer(0,StackEffect.AlreadyCovered);
            Assert.That(CompilerFrontier.Search(new[] { covered }, default, 8), Is.Empty);
            var combination = CompilerFrontier.Search(new[] { covered,Offer(1,StackEffect.NeedsComparison,new[] { "0" }) },default,8).Single();
            Assert.That(combination.Operations, Is.EqualTo(new[] { "0", "1" }));
            Assert.That(combination.Effect, Is.EqualTo(StackEffect.NeedsComparison));
        }
    }
}
