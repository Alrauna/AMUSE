using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class SwapTupleGroupsTests
    {
        private const int OpaqueQueue = 2000;

        private static readonly string Row =
            LilToonSourceAttestation.SupportedShaderName;

        private static readonly MergePlanSettings Strict =
            new MergePlanSettings(0, false);

        /// <summary>One material as the capture would see it in a slot.</summary>
        private sealed class Look
        {
            internal Look(int id, string liveKey, string state = "_Cull:00000002",
                string row = null, int queue = OpaqueQueue, bool oneColorPass = true)
            {
                Id = id;
                LiveKey = liveKey;
                State = state;
                ShaderRow = row ?? Row;
                Queue = queue;
                OneColorPass = oneColorPass;
            }

            internal int Id { get; }
            internal string LiveKey { get; }
            internal string State { get; }
            internal string ShaderRow { get; }
            internal int Queue { get; }
            internal bool OneColorPass { get; }
        }

        private static readonly Look RedLook = new Look(10, "red");
        private static readonly Look BlueLook = new Look(20, "blue");
        private static readonly Look DarkRedLook = new Look(11, "dark red");
        private static readonly Look DarkBlueLook = new Look(21, "dark blue");

        private sealed class Renderer
        {
            private readonly List<(Look Look, (string Clip, float Time, Look Look)[] Keys)> _slots =
                new List<(Look, (string, float, Look)[])>();

            internal Renderer Slot(Look look, params (string Clip, float Time, Look Look)[] keys)
            {
                _slots.Add((look, keys));
                return this;
            }

            internal List<CapturedMergeUse> Uses()
            {
                var uses = new List<CapturedMergeUse>();
                for (var slot = 0; slot < _slots.Count; slot++)
                {
                    var (look, keys) = _slots[slot];
                    var targets = new Dictionary<int, CapturedMergeUse>();
                    foreach (var key in keys)
                    {
                        targets[key.Look.Id] = NewUse(slot, key.Look, false, null, null);
                    }

                    uses.Add(NewUse(
                        slot,
                        look,
                        keys.Length > 0,
                        keys.Select(key => (key.Clip, key.Time, key.Look.Id)),
                        targets));
                }

                return uses;
            }
        }

        private static CapturedMergeUse NewUse(
            int slot,
            Look look,
            bool swapped,
            IEnumerable<(string, float, int)> keys,
            IDictionary<int, CapturedMergeUse> targets)
        {
            return new CapturedMergeUse(
                0,
                slot,
                slot,
                "Body",
                look.ShaderRow,
                look.LiveKey,
                "row=" + look.ShaderRow + "\nkeywords=\nqueue=" + look.Queue +
                "\npasses=ForwardBase:1 \ninstancing=0\nfallback=Hidden\nstate=" + look.State + "\n",
                new string[0],
                swapped,
                new string[0],
                new int[0],
                look.Queue,
                look.Queue > 2500,
                look.Queue <= 2500,
                look.OneColorPass,
                1000,
                8,
                slot,
                look.Id,
                keys,
                targets);
        }

        private static MergePlan PlanOf(List<CapturedMergeUse> uses)
        {
            return MergeGroupPlanner.Plan(
                uses, MergeD4rkSharing.None, Strict);
        }

        private static MergeUseRefusal RefusalOf(MergePlan plan, int useIndex)
        {
            return plan.Refusals
                .Where(refusal => refusal.UseIndex == useIndex)
                .Select(refusal => refusal.Refusal)
                .DefaultIfEmpty(MergeUseRefusal.None)
                .Single();
        }

        /// <summary>
        /// Catches a planner that keeps swapped slots apart, one that
        /// mixes up which use holds which target, and one that drops
        /// the default tuple. The merged slot needs a material for the
        /// defaults and one for the swap.
        /// </summary>
        [Test]
        public void TwoSlotsSwappedByTheSameClipAtTheSameTimeFormOneTupleGroup()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(new Look(20, "red"), ("Dark", 0f, new Look(21, "dark red")))
                .Uses();

            var group = SwapTupleGroups.Plan(uses).Single();
            var plan = PlanOf(uses);

            Assert.That(group.Refusal, Is.EqualTo(MergeUseRefusal.None));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                group.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
            var merged = plan.Groups.Single();
            Assert.That(merged.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(merged.Tuples, Is.Not.Null);
            Assert.That(
                merged.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
            Assert.That(plan.Refusals, Is.Empty);
        }

        /// <summary>
        /// Catches a planner that merges the slots although one clip
        /// swaps only one of them: the merged slot could not show that
        /// clip's mix of one swapped and one default material.
        /// </summary>
        [Test]
        public void AClipThatSwapsOnlyOneSlotRefusesBothWithSwapGroupNotClosed()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Light", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Uses();

            var group = SwapTupleGroups.Plan(uses).Single();
            var plan = PlanOf(uses);

            Assert.That(group.Refusal, Is.EqualTo(MergeUseRefusal.SwapGroupNotClosed));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(group.Detail, Does.Contain("Light"));
            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.SwapGroupNotClosed));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.SwapGroupNotClosed));
        }

        // --- Falsifier 1: tuple materials indexed by clip order instead of tuple identity. Two clips with the same targets share one tuple material. ---
        [Test]
        public void EqualTuplesFromDifferentClipsShareOneMaterial()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Night", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook), ("Night", 0f, DarkBlueLook))
                .Uses();

            var group = SwapTupleGroups.Plan(uses).Single();

            Assert.That(
                group.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
        }

        // --- Falsifier 2: a key that swaps every slot back to its default gets a tuple of its own instead of tuple 0. ---
        [Test]
        public void AKeyBackToTheDefaultsSelectsTupleZero()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Dark", 1f, RedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook), ("Dark", 1f, BlueLook))
                .Uses();

            var group = SwapTupleGroups.Plan(uses).Single();

            Assert.That(
                group.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void UnequalDefaultsOrUnequalSwapTargetsRefuseBothSlots(bool defaultsDiffer)
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(defaultsDiffer ? BlueLook : RedLook,
                    ("Dark", 0f, defaultsDiffer ? DarkRedLook : DarkBlueLook))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(plan.Refusals[0].Detail, Does.Contain(defaultsDiffer ? "tuple 0" : "tuple 1"));
        }

        // --- Falsifier 4: a planner that compares the render state only inside each tuple. The targets agree with each other, but cull differs from the defaults, and every tuple material draws on one shader in the one merged slot. ---
        [Test]
        public void SwapTargetsWithAnotherRenderStateThanTheDefaultsRefuse()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, new Look(11, "dark red", "_Cull:00000000")))
                .Slot(new Look(20, "red"), ("Dark", 0f, new Look(21, "dark red", "_Cull:00000000")))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
        }

        [Test]
        public void AnUnequalLaterTupleCannotHideBehindAnEqualFirstSwap()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Dark", 1f, BlueLook))
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Dark", 1f, DarkBlueLook))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(plan.Refusals.Select(item => item.UseIndex), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(plan.Refusals[0].Detail, Does.Contain("tuple 2"));
        }

        [Test]
        public void LiveEqualTuplesFormACanonicalSwapGroup()
        {
            var uses = new Renderer()
                .Slot(new Look(10, "white"), ("Dark", 0f, new Look(11, "black")))
                .Slot(new Look(20, "white"), ("Dark", 0f, new Look(21, "black")))
                .Uses();

            var group = PlanOf(uses).Groups.Single();

            Assert.That(group.AddedBytes, Is.Zero);
            Assert.That(
                group.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
        }

        // --- Falsifier 7: groups formed by any shared clip. Slots of one renderer that different clips swap are two swap groups, and a slot that swaps alone joins no group and refuses nothing. ---
        [Test]
        public void SlotsThatDifferentClipsSwapFormSeparateGroups()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Slot(new Look(30, "green"), ("Light", 0f, new Look(31, "lime")))
                .Slot(new Look(40, "cyan"), ("Light", 0f, new Look(41, "teal")))
                .Slot(new Look(50, "pink"), ("Alone", 0f, new Look(51, "rose")))
                .Uses();

            var groups = SwapTupleGroups.Plan(uses);

            Assert.That(
                groups.Select(group => group.UseIndices.ToArray()),
                Is.EqualTo(new[] { new[] { 0, 1 }, new[] { 2, 3 } }));
            Assert.That(groups.All(group => group.Refusal == MergeUseRefusal.None), Is.True);
            Assert.That(RefusalOf(PlanOf(uses), 4), Is.EqualTo(MergeUseRefusal.None));
        }

        // --- Falsifier 8: a part of a swap group that keeps a tuple for every tuple of the whole group. Slot 1 draws between slot 0 and the rest, so only slots 2 and 3 merge, and the two tuples that differ only in slot 0 fold into one. ---
        [Test]
        public void APartCutOffByDrawOrderKeepsOnlyTheTuplesItsUsesTellApart()
        {
            var pale = new Look(41, "pale");
            var otherPale = new Look(51, "pale");
            var uses = new Renderer()
                .Slot(new Look(30, "green"),
                    ("Dark", 0f, new Look(31, "lime")), ("Light", 0f, new Look(32, "teal")))
                .Slot(new Look(60, "between"))
                .Slot(RedLook, ("Dark", 0f, pale), ("Light", 0f, pale))
                .Slot(new Look(20, "red"), ("Dark", 0f, otherPale), ("Light", 0f, otherPale))
                .Uses();

            var plan = PlanOf(uses);

            var group = plan.Groups.Single();
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(
                group.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 41 }, new[] { 20, 51 } }));
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        private static Look Poiyomi(int id, string key) =>
            new Look(id, key, row: PoiyomiSourceAttestation.PoiyomiToonShaderName, oneColorPass: false);

        private static Look Glass(int id, string key) =>
            new Look(id, key, row: LilToonSourceAttestation.TransparentShaderName,
                queue: 3000, oneColorPass: false);

        [TestCase(false)]
        [TestCase(true)]
        public void OpaqueSwapBeforeABreakCannotAdmitAMultipassTransparentRun(bool allowDrawOrder)
        {
            var uses = new Renderer()
                .Slot(Poiyomi(30, "skin"), ("Dark", 0f, Poiyomi(31, "tan")))
                .Slot(new Look(40, "between"))
                .Slot(Glass(50, "clear"), ("Dark", 0f, Glass(51, "tinted")))
                .Slot(Glass(60, "clear"), ("Dark", 0f, Glass(61, "tinted")))
                .Slot(RedLook, ("Other", 0f, DarkRedLook))
                .Slot(new Look(20, "red"), ("Other", 0f, new Look(21, "dark red")))
                .Uses();

            var plan = MergeGroupPlanner.Plan(uses, MergeD4rkSharing.None,
                new MergePlanSettings(0, allowDrawOrder));

            Assert.That(plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 4, 5 }));
            Assert.That(RefusalOf(plan, 2), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(RefusalOf(plan, 3), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(plan.Refusals.Single(r => r.UseIndex == 2).Detail, Does.Contain("color pass"));
        }

        [Test]
        public void ARefusedTransparentHeadDoesNotBlockAnOpaqueSwapRunAfterABreak()
        {
            var uses = new Renderer()
                .Slot(Glass(50, "clear"), ("Dark", 0f, Glass(51, "tinted")))
                .Slot(Glass(60, "between"))
                .Slot(Poiyomi(30, "skin"), ("Dark", 0f, Poiyomi(31, "tan")))
                .Slot(Poiyomi(40, "skin"), ("Dark", 0f, Poiyomi(41, "tan")))
                .Uses();

            var plan = PlanOf(uses);

            var merged = plan.Groups.Single();
            Assert.That(merged.UseIndices, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(merged.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 30, 31 }, new[] { 40, 41 } }));
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        [Test]
        public void AllowDrawOrderStillPermitsOpaqueSwapsAcrossAnOpaqueDraw()
        {
            var uses = new Renderer()
                .Slot(Poiyomi(30, "skin"), ("Dark", 0f, Poiyomi(31, "tan")))
                .Slot(new Look(50, "between"))
                .Slot(Poiyomi(40, "skin"), ("Dark", 0f, Poiyomi(41, "tan")))
                .Uses();

            var plan = MergeGroupPlanner.Plan(uses, MergeD4rkSharing.None, new MergePlanSettings(0, true));

            Assert.That(plan.Groups.Single().UseIndices, Is.EqualTo(new[] { 0, 2 }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnOrderSensitiveLaterTargetCannotBorrowTheDefaultDrawOrder(bool allowDrawOrder)
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Dark", 1f, new Look(12, "clear")))
                .Slot(new Look(20, "red"), ("Dark", 0f, new Look(21, "dark red")),
                    ("Dark", 1f, Glass(22, "clear")))
                .Uses();

            var plan = MergeGroupPlanner.Plan(uses, MergeD4rkSharing.None,
                new MergePlanSettings(0, allowDrawOrder));

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
            Assert.That(plan.Refusals[0].Detail, Does.Contain("tuple 2"));
        }

        [Test]
        public void AnUnequalSwappedPairDoesNotBlockACanonicalPairOnAnotherClip()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Slot(new Look(30, "white"), ("Light", 0f, new Look(31, "black")))
                .Slot(new Look(40, "white"), ("Light", 0f, new Look(41, "black")))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.MaterialValuesDiffer));
            var group = plan.Groups.Single();
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
        }
    }
}
