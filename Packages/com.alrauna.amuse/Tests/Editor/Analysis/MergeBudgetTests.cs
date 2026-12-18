using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// The Extra Memory budget of the merge: which groups fit one
    /// avatar limit, in which order, and what a refusal states. Spec
    /// sections 6.6, 6.8 and 6.10.
    /// </summary>
    public sealed class MergeBudgetTests
    {
        private static int _nextMesh = 1;

        /// <summary>
        /// A generated group of <paramref name="useCount"/> uses that
        /// adds <paramref name="ownBytes"/> by itself and needs a clone
        /// whose fixed cost is <paramref name="cloneBytes"/>, and the d4rk
        /// UV0 widening of <paramref name="wideningBytes"/> when not 0.
        /// </summary>
        private static MergeGroupPlan GroupOf(
            long ownBytes,
            int useCount = 2,
            int captureOrder = 0,
            long cloneBytes = 0,
            bool chargesClone = false,
            int mesh = 0,
            long wideningBytes = 0,
            bool chargesWidening = false)
        {
            var uses = Enumerable.Range(captureOrder, useCount).ToList();
            var meshId = mesh == 0 ? _nextMesh++ : mesh;
            var costs = new List<(string, long)>();
            var charged = new List<string>();
            if (cloneBytes > 0)
            {
                costs.Add((MergeGroupPlan.CloneCostKey(meshId), cloneBytes));
                if (chargesClone)
                {
                    charged.Add(MergeGroupPlan.CloneCostKey(meshId));
                }
            }

            if (wideningBytes > 0)
            {
                costs.Add((MergeD4rkSharing.WideningCostKey, wideningBytes));
                if (chargesWidening)
                {
                    charged.Add(MergeD4rkSharing.WideningCostKey);
                }
            }

            return new MergeGroupPlan(
                MergeGroupMode.WithinRenderer,
                MergeStage.Generated,
                "lilToon",
                uses,
                uses.ToDictionary(use => use, use => use - captureOrder),
                null,
                Array.Empty<(string, MergeTextureRoute)>(),
                null,
                Array.Empty<CapturedAtlasUse>(),
                0,
                ownBytes,
                costs,
                charged,
                new[] { (meshId, 0) },
                captureOrder);
        }

        // --- Review Focus 5 ---

        /// <summary>
        /// Catches a budget that compares with "less than", so a group
        /// that exactly fills the limit is refused.
        /// </summary>
        [Test]
        public void AGroupWhoseBytesEqualTheLimitIsAdmitted()
        {
            Assert.That(
                MergeBudget.Admit(new[] { GroupOf(1_000_000) }, 1_000_000)[0],
                Is.True);
        }

        /// <summary>
        /// Catches a budget that rounds the sum to whole MB, or that lets
        /// a group pass one byte over the limit. The detail states the
        /// value and the limit in MB and in bytes.
        /// </summary>
        [Test]
        public void OneByteOverTheLimitRefusesWithExtraMemoryBudget()
        {
            var group = GroupOf(1_000_001);

            Assert.That(
                MergeBudget.Admit(new[] { group }, 1_000_000)[0],
                Is.False);
            var verdict = MergeBudget.Decide(new[] { group }, 1_000_000)[0];
            Assert.That(verdict.ValueBytes, Is.EqualTo(1_000_001));
            Assert.That(
                MergeBudget.RefusalDetail(verdict.ValueBytes, 1_048_576),
                Is.EqualTo(
                    "With this merge the merged slots would add 1.0 MB" +
                    " (1000001 bytes). Extra Memory allows 1.0 MB" +
                    " (1048576 bytes)."));
        }

        /// <summary>
        /// Catches a budget that walks the groups in input order or in
        /// a hash order, so the same avatar keeps other groups on
        /// another run. Every permutation of the input admits the same
        /// groups.
        /// </summary>
        [Test]
        public void TheBudgetOrderIsTheSameOnEveryRun()
        {
            var groups = new[]
            {
                GroupOf(600, useCount: 2, captureOrder: 0),
                GroupOf(600, useCount: 4, captureOrder: 10),
                GroupOf(300, useCount: 2, captureOrder: 20),
                GroupOf(300, useCount: 2, captureOrder: 30),
            };
            var expected = new HashSet<MergeGroupPlan> { groups[1], groups[2] };

            foreach (var permutation in Permutations(groups))
            {
                var admitted = MergeBudget.Admit(permutation, 900);
                var kept = new HashSet<MergeGroupPlan>(
                    permutation.Where((group, index) => admitted[index]));
                Assert.That(kept.SetEquals(expected), Is.True,
                    "the most slots per byte go first, then the lowest" +
                    " capture order on a tie");
            }
        }

        /// <summary>
        /// Catches a budget that reads 0 MB as "no limit", or that
        /// refuses the groups that add nothing. The Safe preset keeps
        /// Extra Memory at 0, so only canonical groups and other
        /// zero-byte groups pass.
        /// </summary>
        [Test]
        public void SafeSettingsAdmitOnlyZeroByteGroups()
        {
            var groups = new[]
            {
                GroupOf(0, captureOrder: 0),
                GroupOf(1, captureOrder: 2),
                GroupOf(0, captureOrder: 4),
                GroupOf(48, captureOrder: 6),
            };

            Assert.That(
                MergeBudget.Admit(groups, 0),
                Is.EqualTo(new[] { true, false, true, false }));
        }

        /// <summary>
        /// --- Falsifier 1: a budget that stops at the first refusal.
        /// A small group after a refused large one still fits. ---
        /// </summary>
        [Test]
        public void ASmallerGroupStillFitsAfterALargerOneIsRefused()
        {
            var groups = new[]
            {
                GroupOf(800, useCount: 2, captureOrder: 0),
                GroupOf(500, useCount: 2, captureOrder: 2),
                GroupOf(400, useCount: 2, captureOrder: 4),
            };

            Assert.That(
                MergeBudget.Admit(groups, 1000),
                Is.EqualTo(new[] { false, true, true }));
        }

        /// <summary>
        /// --- Falsifier 2: a budget that charges the fixed cost of one
        /// clone once per group. Two groups on one clone pay the UV0
        /// growth once. ---
        /// </summary>
        [Test]
        public void TwoGroupsOnOneCloneChargeItsFixedCostOnce()
        {
            var groups = new[]
            {
                GroupOf(10, captureOrder: 0, cloneBytes: 100, chargesClone: true, mesh: 5),
                GroupOf(10, captureOrder: 2, cloneBytes: 100, mesh: 5),
            };

            var verdicts = MergeBudget.Decide(groups, 120);

            Assert.That(verdicts.Select(verdict => verdict.Admitted),
                Is.EqualTo(new[] { true, true }));
            Assert.That(verdicts.Sum(verdict => verdict.ChargedBytes),
                Is.EqualTo(120));
        }

        /// <summary>
        /// --- Falsifier 3: a budget that reads the plan's added bytes,
        /// which hold the clone cost on one group only. When that group
        /// is refused, the group that stays must pay the clone. ---
        /// </summary>
        [Test]
        public void AGroupThatKeepsTheClonePaysItsFixedCostWhenTheHolderIsRefused()
        {
            var groups = new[]
            {
                GroupOf(1000, captureOrder: 0, cloneBytes: 100, chargesClone: true, mesh: 6),
                GroupOf(10, captureOrder: 2, cloneBytes: 100, mesh: 6),
            };

            var verdicts = MergeBudget.Decide(groups, 200);

            Assert.That(verdicts[0].Admitted, Is.False);
            Assert.That(verdicts[1].Admitted, Is.True);
            Assert.That(verdicts[1].ChargedBytes, Is.EqualTo(110));
            Assert.That(verdicts[1].PaidCosts, Is.EqualTo(new[] { MergeGroupPlan.CloneCostKey(6) }));
            Assert.That(
                MergeBudget.Decide(groups, 109)[1].Admitted, Is.False,
                "the group needs its clone, so it cannot fit without it");
        }

        /// <summary>
        /// Catches a budget that prefers the cheaper group over the one
        /// that saves more slots per byte.
        /// </summary>
        [Test]
        public void TheGroupThatSavesMoreSlotsPerByteGoesFirst()
        {
            var groups = new[]
            {
                GroupOf(300, useCount: 2, captureOrder: 0),
                GroupOf(500, useCount: 6, captureOrder: 2),
            };

            Assert.That(
                MergeBudget.Admit(groups, 500),
                Is.EqualTo(new[] { false, true }));
        }

        private static IEnumerable<MergeGroupPlan[]> Permutations(
            MergeGroupPlan[] items)
        {
            if (items.Length <= 1)
            {
                yield return items;
                yield break;
            }

            for (var index = 0; index < items.Length; index++)
            {
                var rest = items.Where((_, other) => other != index).ToArray();
                foreach (var tail in Permutations(rest))
                {
                    yield return new[] { items[index] }.Concat(tail).ToArray();
                }
            }
        }

        /// <summary>
        /// --- Falsifier 4: a budget that charges one fixed cost per
        /// group, as when a group needed only its clone. A group on a
        /// mesh d4rk might merge needs its clone and the UV0 widening of
        /// every renderer d4rk might merge. Two such groups on two
        /// meshes pay each clone and the widening once. When the group
        /// that holds the widening is refused, the other pays it. ---
        /// </summary>
        [Test]
        public void GroupsOnMeshesD4rkMightMergePayTheirClonesAndTheWideningOnce()
        {
            var groups = new[]
            {
                GroupOf(10, captureOrder: 0, cloneBytes: 100, chargesClone: true, mesh: 7,
                    wideningBytes: 50, chargesWidening: true),
                GroupOf(10, captureOrder: 2, cloneBytes: 100, chargesClone: true, mesh: 8,
                    wideningBytes: 50),
            };

            var both = MergeBudget.Decide(groups, 270);

            Assert.That(both.Select(verdict => verdict.Admitted), Is.EqualTo(new[] { true, true }));
            Assert.That(both.Sum(verdict => verdict.ChargedBytes), Is.EqualTo(270));
            Assert.That(
                MergeBudget.Decide(groups, 269).Select(verdict => verdict.Admitted),
                Is.EqualTo(new[] { true, false }),
                "the second group still needs its own clone");

            groups[0] = GroupOf(1000, captureOrder: 0, cloneBytes: 100, chargesClone: true, mesh: 7,
                wideningBytes: 50, chargesWidening: true);
            var second = MergeBudget.Decide(groups, 200)[1];
            Assert.That(second.Admitted, Is.True);
            Assert.That(second.ChargedBytes, Is.EqualTo(160));
            Assert.That(
                second.PaidCosts,
                Is.EquivalentTo(new[] { MergeGroupPlan.CloneCostKey(8), MergeD4rkSharing.WideningCostKey }));
        }
    }
}
