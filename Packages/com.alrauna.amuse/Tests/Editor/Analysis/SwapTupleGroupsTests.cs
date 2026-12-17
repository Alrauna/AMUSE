using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    /// <summary>
    /// The swap groups inside one renderer and their tuples, and how
    /// the merge planner turns them into groups. Every fixture is a list
    /// of captured uses built by hand, with the swap keys and swap
    /// target evidence the capture would read, so each test changes one
    /// fact. The table route rules read the real installed lilToon
    /// 2.4.1 sources. Spec section 6.9, tuple route.
    /// </summary>
    public sealed class SwapTupleGroupsTests
    {
        private const int OpaqueQueue = 2000;

        private static readonly string Row =
            LilToonSourceAttestation.SupportedShaderName;

        private static readonly MergePlanSettings Strict =
            new MergePlanSettings(0, false, false, 2048, 1);

        /// <summary>One material as the capture would see it in a slot.</summary>
        private sealed class Look
        {
            internal Look(int id, string liveKey, Color color, string state = "_Cull:00000002",
                string remainder = "rest")
            {
                Id = id;
                LiveKey = liveKey;
                Color = color;
                State = state;
                Remainder = remainder;
            }

            internal int Id { get; }
            internal string LiveKey { get; }
            internal Color Color { get; }
            internal string State { get; }
            internal string Remainder { get; }
        }

        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);
        private static readonly Color Blue = new Color(0.1f, 0.2f, 0.9f, 1f);
        private static readonly Color DarkRed = new Color(0.4f, 0.05f, 0.05f, 1f);
        private static readonly Color DarkBlue = new Color(0.05f, 0.1f, 0.4f, 1f);

        private static readonly Look RedLook = new Look(10, "red", Red);
        private static readonly Look BlueLook = new Look(20, "blue", Blue);
        private static readonly Look DarkRedLook = new Look(11, "dark red", DarkRed);
        private static readonly Look DarkBlueLook = new Look(21, "dark blue", DarkBlue);

        /// <summary>
        /// The uses of one renderer, slot by slot. Every slot is on
        /// renderer 0, and every use lists every slot of the renderer
        /// that swaps, as the capture's renderer facts do.
        /// </summary>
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
                var swapped = new List<int>();
                for (var slot = 0; slot < _slots.Count; slot++)
                {
                    if (_slots[slot].Keys.Length > 0)
                    {
                        swapped.Add(slot);
                    }
                }

                var uses = new List<CapturedMergeUse>();
                for (var slot = 0; slot < _slots.Count; slot++)
                {
                    var (look, keys) = _slots[slot];
                    var targets = new Dictionary<int, CapturedMergeUse>();
                    foreach (var key in keys)
                    {
                        targets[key.Look.Id] = NewUse(slot, key.Look, swapped, slot, null, null);
                    }

                    uses.Add(NewUse(
                        slot,
                        look,
                        swapped,
                        slot,
                        keys.Select(key => (key.Clip, key.Time, key.Look.Id)),
                        targets));
                }

                return uses;
            }
        }

        private static CapturedMergeUse NewUse(
            int slot,
            Look look,
            List<int> swappedSlots,
            int captureOrder,
            IEnumerable<(string, float, int)> keys,
            IDictionary<int, CapturedMergeUse> targets)
        {
            return new CapturedMergeUse(
                0,
                slot,
                slot,
                "Body",
                Row,
                look.LiveKey,
                "row=" + Row + "\nkeywords=\nqueue=" + OpaqueQueue +
                "\npasses=ForwardBase:1 \ninstancing=0\nfallback=Hidden\nstate=" + look.State + "\n",
                look.Remainder,
                look.Remainder,
                new Dictionary<string, MergeValue> { ["_Color"] = MergeValue.Vector(look.Color) },
                new Dictionary<string, CapturedTextureBinding>(),
                new string[0],
                swappedSlots.Contains(slot),
                new string[0],
                new int[0],
                OpaqueQueue,
                false,
                true,
                true,
                1000,
                2,
                8,
                4,
                20,
                0,
                2,
                8,
                0,
                0,
                new int[0],
                new int[0],
                swappedSlots,
                new Dictionary<string, MergeValue>(),
                new string[0],
                new Dictionary<string, string>(),
                new Dictionary<string, IReadOnlyList<int>>(),
                captureOrder,
                look.Id,
                keys,
                targets);
        }

        private static MergePlan PlanOf(List<CapturedMergeUse> uses, MergeD4rkSharing d4rk = null)
        {
            return MergeGroupPlanner.Plan(
                uses, new CapturedAtlasUse[uses.Count], d4rk ?? MergeD4rkSharing.None, Strict);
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
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Uses();

            var group = SwapTupleGroups.Plan(uses).Single();
            var plan = PlanOf(uses);

            Assert.That(group.Refusal, Is.EqualTo(MergeUseRefusal.None));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(
                group.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
            var merged = plan.Groups.Single();
            Assert.That(merged.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(merged.UseIndices, Is.EqualTo(new[] { 0, 1 }));
            Assert.That(merged.Tuples, Is.Not.Null);
            Assert.That(
                merged.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 11 }, new[] { 20, 21 } }));
            Assert.That(
                merged.Layout.Entries.Select(entry => entry.Property),
                Is.EqualTo(new[] { "_Color" }));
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

        // --- Falsifier 3: a planner that checks only the default tuple. The defaults are live-equal, but the swap targets differ in a value the table cannot hold, so no tuple material renders both. ---
        [Test]
        public void ASwapTupleThatNoMaterialCanRenderRefusesEveryUse()
        {
            var uses = new Renderer()
                .Slot(new Look(10, "white", Color.white), ("Dark", 0f, DarkRedLook))
                .Slot(new Look(20, "white", Color.white),
                    ("Dark", 0f, new Look(21, "dark blue", DarkBlue, remainder: "other")))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.NoMergeModel));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.NoMergeModel));
        }

        // --- Falsifier 4: a planner that compares the render state only inside each tuple. The targets agree with each other, but cull differs from the defaults, and every tuple material draws on one shader in the one merged slot. ---
        [Test]
        public void SwapTargetsWithAnotherRenderStateThanTheDefaultsRefuse()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, new Look(11, "dark red", DarkRed, "_Cull:00000000")))
                .Slot(BlueLook, ("Dark", 0f, new Look(21, "dark blue", DarkBlue, "_Cull:00000000")))
                .Uses();

            var plan = PlanOf(uses);

            Assert.That(plan.Groups, Is.Empty);
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.RenderStateDiffers));
        }

        // --- Falsifier 5: a byte count that holds one table for a swap group. Each tuple material has its own table texture. ---
        [Test]
        public void ASwapGroupCountsTheTableOfEveryTupleMaterial()
        {
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook), ("Dark", 1f, new Look(12, "pale", Color.white)))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook), ("Dark", 1f, new Look(22, "grey", Color.grey)))
                .Uses();

            var group = PlanOf(uses).Groups.Single();

            Assert.That(group.Tuples.TupleCount, Is.EqualTo(3));
            Assert.That(group.Layout.TableBytes, Is.EqualTo(1 * 2 * 16));
            Assert.That(group.TextureBytes, Is.EqualTo(3 * 1 * 2 * 16));
            Assert.That(group.OwnBytes, Is.GreaterThanOrEqualTo(group.TextureBytes));
        }

        // --- Falsifier 6: a planner that generates a shader where every tuple is live-equal. Each tuple then draws with one existing material, and nothing needs the ID channel. ---
        [Test]
        public void LiveEqualTuplesFormACanonicalSwapGroup()
        {
            var uses = new Renderer()
                .Slot(new Look(10, "white", Color.white), ("Dark", 0f, new Look(11, "black", Color.black)))
                .Slot(new Look(20, "white", Color.white), ("Dark", 0f, new Look(21, "black", Color.black)))
                .Uses();

            var group = PlanOf(uses).Groups.Single();

            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.Layout, Is.Null);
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
                .Slot(new Look(30, "green", Color.green), ("Light", 0f, new Look(31, "lime", Color.yellow)))
                .Slot(new Look(40, "cyan", Color.cyan), ("Light", 0f, new Look(41, "teal", Color.grey)))
                .Slot(new Look(50, "pink", Color.magenta), ("Alone", 0f, new Look(51, "rose", Color.white)))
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
            var pale = new Look(41, "pale", Color.white);
            var grey = new Look(51, "grey", Color.grey);
            var uses = new Renderer()
                .Slot(new Look(30, "green", Color.green),
                    ("Dark", 0f, new Look(31, "lime", Color.yellow)), ("Light", 0f, new Look(32, "teal", Color.cyan)))
                .Slot(new Look(60, "between", Color.black))
                .Slot(RedLook, ("Dark", 0f, pale), ("Light", 0f, pale))
                .Slot(BlueLook, ("Dark", 0f, grey), ("Light", 0f, grey))
                .Uses();

            var plan = PlanOf(uses);

            var group = plan.Groups.Single();
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
            Assert.That(
                group.Tuples.TupleMaterialIdsByUse,
                Is.EqualTo(new[] { new[] { 10, 41 }, new[] { 20, 51 } }));
            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.DrawOrderNotContiguous));
        }

        // --- Falsifier 9: a tuple group that writes the ID channel where d4rk's behavior is unknown (R17). It refuses, while a swap group whose tuples are live-equal needs no ID and still forms. ---
        [Test]
        public void AnUnknownD4rkRefusesAGeneratedSwapGroupButNotACanonicalOne()
        {
            var generated = MergeD4rkSharing.GeneratedRefusalOf(D4rkPresence.PendingUnknownSettings);
            var d4rk = new MergeD4rkSharing(
                new D4rkPredictedGroup[0],
                generated.Refusal,
                generated.Detail,
                new (int, string, int, int, int, int)[0]);
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Slot(new Look(30, "white", Color.white), ("Light", 0f, new Look(31, "black", Color.black)))
                .Slot(new Look(40, "white", Color.white), ("Light", 0f, new Look(41, "black", Color.black)))
                .Uses();

            var plan = PlanOf(uses, d4rk);

            Assert.That(RefusalOf(plan, 0), Is.EqualTo(MergeUseRefusal.IdChannelWouldChangeD4rkMerge));
            Assert.That(RefusalOf(plan, 1), Is.EqualTo(MergeUseRefusal.IdChannelWouldChangeD4rkMerge));
            var group = plan.Groups.Single();
            Assert.That(group.Stage, Is.EqualTo(MergeStage.Canonical));
            Assert.That(group.UseIndices, Is.EqualTo(new[] { 2, 3 }));
        }

        // --- Falsifier 10: a tuple group that writes IDs on a renderer d4rk might merge without the UV0 widening of every such renderer (R17). It must hold that fixed cost like any generated group. ---
        [Test]
        public void AGeneratedSwapGroupOnARendererD4rkMightMergeNeedsTheWidening()
        {
            var d4rk = new MergeD4rkSharing(
                new D4rkPredictedGroup[0],
                MergeUseRefusal.None,
                string.Empty,
                new[] { (0, "Body", 1000, 4, 2, 8), (1, "Hair", 1001, 4, 2, 8) });
            var uses = new Renderer()
                .Slot(RedLook, ("Dark", 0f, DarkRedLook))
                .Slot(BlueLook, ("Dark", 0f, DarkBlueLook))
                .Uses();

            var group = PlanOf(uses, d4rk).Groups.Single();

            Assert.That(group.Stage, Is.EqualTo(MergeStage.Generated));
            Assert.That(d4rk.WideningBytes, Is.GreaterThan(0));
            Assert.That(
                group.FixedCostOf(MergeD4rkSharing.WideningCostKey), Is.EqualTo(d4rk.WideningBytes));
            Assert.That(group.ChargedCosts, Does.Contain(MergeD4rkSharing.WideningCostKey));
        }
    }
}
