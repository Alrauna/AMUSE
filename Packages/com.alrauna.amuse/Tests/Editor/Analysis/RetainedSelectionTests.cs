using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class RetainedSelectionTests
    {
        private static SelectionCandidate Offer(int[] slots, int direct, params ResourceCost[] costs) =>
            new SelectionCandidate(slots, costs, direct);

        // --- Falsifier: a material-only choice consumes half of two disjoint direct wins in Fast. ---
        [TestCase(false), TestCase(true)]
        public void SharingCannotDisplaceTwoIndependentDrawSavings(bool first)
        {
            var direct = Offer(new[] { 0, 1 }, 1);
            var other = Offer(new[] { 2, 3 }, 1);
            var table = new SelectionCandidate(new[] { 0, 2, 4, 5 }, new[] { new ResourceCost(ResourceKind.Parameter, 1, 4) },
                shared: 3, materialOnly: true);
            var options = first ? new[] { table, direct, other } : new[] { direct, other, table };
            var choice = RetainedSelection.Choose(new SelectionBudget(8, 8, safe: false), options,
                stock: (selected, _) => (Count(selected), 0L));
            Assert.That(choice.DirectSlots, Is.EqualTo(2));
            Assert.That(choice.Indices, Is.EqualTo(first ? new[] { 1, 2 } : new[] { 0, 1 }));

            int Count(IReadOnlyList<int> chosen)
            {
                int count = 0;
                foreach (int i in chosen) count += options[i].Direct;
                return count;
            }
        }

        [TestCase(0, 1), TestCase(1, 1), TestCase(2, 0)]
        public void OnlyMemoryFirstPrefersFewerSavingsAtZeroCost(int objective, int expected)
        {
            var free = new SelectionCandidate(new[] { 0, 1 }, Array.Empty<ResourceCost>(), shared: 1);
            var table = new SelectionCandidate(new[] { 0, 1, 2 }, new[] { new ResourceCost(ResourceKind.Parameter, 1, 8) },
                shared: 2, materialOnly: true);
            var budget = new SelectionBudget(8, 8, false, objective);
            Assert.That(RetainedSelection.Choose(budget, new[] { free, table }, stock: (_, __) => (0, 0L)).Indices,
                Is.EqualTo(new[] { expected }));
            var equal = new SelectionCandidate(table.Uses, table.Costs, shared: 1, materialOnly: true);
            Assert.That(RetainedSelection.Choose(budget, new[] { equal, free }, stock: (_, __) => (0, 0L)).Indices,
                Is.EqualTo(new[] { 1 }));
        }

        // --- Falsifier 1: native strips and settings tables compete for one sublimit. ---
        [TestCase(84, 16, 3), TestCase(83, 16, 2), TestCase(84, 15, 2)]
        public void RowsAndTablesShareCostsButNotNativeResourceIds(int extra, int parameter, int slots)
        {
            var mesh = new ResourceCost(ResourceKind.Mesh, 0, 40);
            var rows = new ResourceCost(ResourceKind.VertexRows, 0, 28);
            var map = new ResourceCost(ResourceKind.Parameter, -1, 8);
            var native = new ResourceCost(ResourceKind.Parameter, 0, 8);
            var result = RetainedSelection.Choose(new SelectionBudget(extra, parameter, safe: false), new[] {
                Offer(new[] { 0, 1 }, 1, mesh, rows, map), Offer(new[] { 2, 3 }, 1, mesh, rows, map),
                Offer(new[] { 4, 5 }, 1, native) });
            Assert.That(result.DirectSlots, Is.EqualTo(slots));
            Assert.That(result.MeshBytes, Is.EqualTo(68));
            Assert.That(result.ParameterBytes, Is.EqualTo(slots == 3 ? 16 : 8));
            Assert.That(result.PageBytes, Is.Zero);
            Assert.That(result.Bytes, Is.EqualTo(68 + result.ParameterBytes));
        }

        [Test]
        public void AStripCannotDependOnTheOriginalUvsOfAPrivateWidenedMesh()
        {
            var mapped = Offer(new[] { 0, 1 }, 1, new ResourceCost(ResourceKind.Mesh, 7, 8),
                new ResourceCost(ResourceKind.VertexRows, 7, 4));
            var strip = new SelectionCandidate(new[] { 2, 3 }, new[] { new ResourceCost(ResourceKind.Parameter, 0, 8) },
                direct: 1, originalUvRenderers: new HashSet<int> { 7 });
            foreach (var offers in new[] { new[] { mapped, strip }, new[] { strip, mapped } })
                Assert.That(RetainedSelection.Choose(new SelectionBudget(100, 100, false), offers).DirectSlots, Is.EqualTo(1));
        }

        [TestCase(0, false, 0)]
        [TestCase(6, true, 0)]
        [TestCase(6, false, 1)]
        public void ParameterMapsNeedBothAllowancesAndSafeDoesNotGrow(int limit, bool safe, int expected)
        {
            var budget = new SelectionBudget(10, limit, safe);
            var map = new ResourceCost(ResourceKind.Parameter, 0, 6);
            var page = new ResourceCost(ResourceKind.Page, 0, 5);
            var selected = RetainedSelection.Choose(budget, new[] {
                Offer(new[] { 0, 1, 2 }, 2, page, map), Offer(new[] { 0, 1 }, 1, map) });
            Assert.That(selected.DirectSlots, Is.EqualTo(expected));
            Assert.That(selected.Bytes, Is.EqualTo(expected * 6));
        }

        [Test]
        public void AtlasSafetyCeilingIsIndependentOfNativeChoices()
        {
            var budget = new SelectionBudget(100, pageLimit: 50, thorough: true);
            var groups = new[] {
                Offer(new[] { 0, 1 }, 1, new ResourceCost(ResourceKind.Page, 0, 40)),
                Offer(new[] { 2, 3, 4 }, 2, new ResourceCost(ResourceKind.Page, 1, 30)),
                Offer(new[] { 5, 6 }, 1, new ResourceCost(ResourceKind.Native, 2, 25)) };
            Assert.That(RetainedSelection.Choose(budget, groups).Indices, Is.EqualTo(new[] { 1, 2 }));
        }

        [Test]
        public void LocalSafeCannotBeOverriddenByALargerAvatarMapBudget()
        {
            var policies = new MaterialPolicies(default, new List<MaterialPolicy> {
                new MaterialPolicy(0, 2), new MaterialPolicy(0, 0) });
            var budget = new SelectionBudget(100, 100, safe: false);
            var candidate = Offer(new[] { 0, 1 }, 1, new ResourceCost(ResourceKind.Parameter, 0, 6));
            Assert.That(RetainedSelection.Choose(budget, new[] { candidate }, policies).Bytes, Is.Zero);
        }

        [Test]
        public void AcceptableErrorDoesNotJustifyExtraMemoryAndPeakIsNotAddedToRetainedCost()
        {
            var slots = new[] { 0, 1 };
            var costs = new[] { new ResourceCost(ResourceKind.Native, 1, 1) };
            var result = RetainedSelection.Choose(new SelectionBudget(4), new[] {
                new SelectionCandidate(slots, costs, 1, tier: 3),
                new SelectionCandidate(slots, Array.Empty<ResourceCost>(), 1, tier: 2, error: 0.2, editorPeak: 100),
                new SelectionCandidate(slots, Array.Empty<ResourceCost>(), 1, tier: 2, error: 0.1, editorPeak: 200) });
            Assert.That(result.Indices, Is.EqualTo(new[] { 2 }));
            Assert.That(result.EditorPeak, Is.EqualTo(200));
            Assert.That(result.Bytes, Is.Zero);
        }

        [Test]
        public void SharedPagesAreChargedOnceAndConflictingSizesThrow()
        {
            var page = new ResourceCost(ResourceKind.Page, 0, 20);
            var mesh = new ResourceCost(ResourceKind.Mesh, 0, 8);
            var alternatives = new[] {
                Offer(new[] { 0, 1 }, 1, page), Offer(new[] { 2, 3 }, 1, page, mesh) };
            var result = RetainedSelection.Choose(new SelectionBudget(28), alternatives);
            Assert.That(result.DirectSlots, Is.EqualTo(2));
            Assert.That(result.Bytes, Is.EqualTo(28));
            Assert.That(RetainedSelection.Choose(new SelectionBudget(27), alternatives).DirectSlots, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(() => RetainedSelection.Choose(new SelectionBudget(50),
                new[] { alternatives[0], Offer(new[] { 2, 3 }, 1, new ResourceCost(ResourceKind.Page, 0, 18)) }));
        }

        [TestCase(SelectionObjective.Balanced, 1)]
        [TestCase(SelectionObjective.Rendering, 2)]
        [TestCase(SelectionObjective.Memory, 0)]
        public void ObjectivesCompareTheCompleteGroupWithNoChange(int objective, int winner)
        {
            var budget = new SelectionBudget(100, objective: objective, thorough: true);
            var result = RetainedSelection.Choose(budget, new[] {
                Offer(new[] { 0, 1 }, 1),
                Offer(new[] { 0, 1, 2, 3 }, 3, new ResourceCost(ResourceKind.Page, 1, 2)),
                Offer(new[] { 0, 1, 2, 3, 4 }, 4, new ResourceCost(ResourceKind.Page, 2, 100)) });
            Assert.That(result.Indices, Is.EqualTo(new[] { winner }));
        }

        [TestCase(9, true, 1)]
        [TestCase(10, true, 0)]
        [TestCase(9, false, 0)]
        public void OnlyADirectReachableLimitingCategoryCanAffectMemoryPriority(int slots, bool enabled, int expected)
        {
            var budget = new SelectionBudget(20, objective: SelectionObjective.Memory,
                rankAware: enabled, slots: slots, textureBytes: 0);
            var result = RetainedSelection.Choose(budget, new[] {
                new SelectionCandidate(new[] { 0, 1, 2 }, Array.Empty<ResourceCost>(), conditional: 2),
                Offer(new[] { 0, 1 }, 1, new ResourceCost(ResourceKind.Page, 1, 10)),
                Offer(new[] { 0, 1, 2 }, 2, new ResourceCost(ResourceKind.Page, 2, 21)) });
            Assert.That(result.DirectSlots, Is.EqualTo(expected));
            Assert.That(result.Bytes, Is.EqualTo(expected * 10));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void StockBaselineCompetesWithEveryCompletePortfolio(bool thorough)
        {
            var budget = new SelectionBudget(100, objective: SelectionObjective.Rendering, thorough: thorough);
            var candidates = new[] {
                new SelectionCandidate(new[] { 0, 1 }, new[] { new ResourceCost(ResourceKind.Page, 0, 20) }, shared: 1),
                new SelectionCandidate(new[] { 2, 3 }, new[] { new ResourceCost(ResourceKind.Native, 1, 30) }, shared: 1) };
            var selected = RetainedSelection.Choose(budget, candidates, stock: (indices, remaining) =>
                remaining >= 70 ? (3, 70L) : (2, 0L));
            Assert.That(selected.Indices, Is.EqualTo(new[] { 0 }));
            Assert.That(selected.DirectSlots, Is.EqualTo(3));
            Assert.That(selected.TotalBytes, Is.EqualTo(90));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PreferencesBreakTiesButNeverBypassPartitionsOrBudget(bool thorough)
        {
            var policies = new MaterialPolicies(default, new List<MaterialPolicy> {
                new MaterialPolicy(0, 1, 1), new MaterialPolicy(0, 1), new MaterialPolicy(0, 1, 1),
                new MaterialPolicy(0, 1, 1, 7) });
            var result = RetainedSelection.Choose(new SelectionBudget(0, thorough: thorough), new[] {
                Offer(new[] { 0, 1 }, 1), Offer(new[] { 0, 2 }, 1), Offer(new[] { 0, 2, 3 }, 2),
                Offer(new[] { 0, 1, 2 }, 2, new ResourceCost(ResourceKind.Native, 1, 1)) }, policies);
            Assert.That(result.Indices, Is.EqualTo(new[] { 1 }));
        }

        [TestCase(false, 2)]
        [TestCase(true, 3)]
        public void ThoroughCanKeepTwoSmallerCompatibleGroupsInsteadOfAnEarlyChoice(bool thorough, int direct)
        {
            var budget = new SelectionBudget(0, thorough: thorough);
            var result = RetainedSelection.Choose(budget, new[] {
                Offer(new[] { 0, 1, 2 }, 2), Offer(new[] { 0, 3 }, 1), Offer(new[] { 1, 2, 4 }, 2) });
            Assert.That(result.DirectSlots, Is.EqualTo(direct));
        }
    }
}
