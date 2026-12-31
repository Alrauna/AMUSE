using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Core.Semantics;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Analysis
{
    public sealed class SurfaceLayoutPlannerTests
    {
        private static SurfaceUse Use(int slot, int key, int renderer = 0, int vertex = -1, bool locked = false) =>
            new SurfaceUse(renderer, slot, key, key / 2, new UvMapping(0, new Vector2(1 + key % 2, 1), Vector2.zero),
                new[] { vertex < 0 ? slot : vertex }, locked ? LayoutBlocker.Protected : null);

        [Test]
        public void SharedCornerBlocksOnlyIncompatibleDemandsAndKeepsExactReuse()
        {
            var inputs = new[] { Use(0, 0), Use(1, 1, vertex: 0), Use(2, 1) };
            var plan = SurfaceLayoutPlanner.Choose(inputs, null, 3);
            Assert.That(plan.Removed, Is.EqualTo(1));
            Assert.That(plan.Groups.Last().Slots, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(plan.RemappedVertices, Is.Zero);
            Assert.That(plan.Blockers.Any(b => b.Reason == LayoutBlocker.SharedVertexCost), Is.True);
            inputs[1] = Use(1, 1, vertex: 2);
            plan = SurfaceLayoutPlanner.Choose(inputs, null, 3);
            Assert.That(plan.Removed, Is.EqualTo(2));
            Assert.That(plan.RemappedVertices, Is.EqualTo(1));
            Assert.That(plan.ExtraVertices, Is.Zero);
            inputs[2] = Use(2, 1, locked: true);
            Assert.That(SurfaceLayoutPlanner.Choose(inputs, null, 3).Removed, Is.Zero);
        }

        [Test]
        public void CeilingPrefersExactReuseOnAnotherRendererAndNeverCrossesProtection()
        {
            var uses = new[] { Use(0, 0), Use(1, 1), Use(2, 1, locked: true), Use(3, 1), Use(0, 1, 1), Use(1, 1, 1) };
            var answer = SurfaceLayoutPlanner.Choose(uses, 5, 6);
            Assert.That(answer.RemappedVertices, Is.Zero);
            Assert.That(answer.Groups.Single(g => g.Slots.Count > 1).Renderer, Is.EqualTo(1));
            Assert.That(SurfaceLayoutPlanner.Choose(uses, 6, 6).Removed, Is.Zero);
            Assert.That(SurfaceLayoutPlanner.Choose(uses, 1, 6).Removed, Is.EqualTo(2));
            Assert.That(SurfaceLayoutPlanner.Choose(Array.Empty<SurfaceUse>(), null, 0).Groups, Is.Empty);
            Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceLayoutPlanner.Choose(uses, 0, 6));
            Assert.Throws<ArgumentException>(() => SurfaceLayoutPlanner.Choose(new[] { uses[1] }, null, 1));
        }

        [Test]
        public void AllSmallPartitionsAgreeOnCostAndEarliestRun()
        {
            for (int code = 0; code < 243; code++)
            {
                int n = code;
                var uses = new SurfaceUse[5];
                for (int i = 0; i < 5; i++, n /= 3) uses[i] = Use(i, n % 3);
                var scores = new List<(int removed, int vertices, int changed)>();
                for (int cuts = 0; cuts < 16; cuts++)
                {
                    int start = 0, removed = 0, vertices = 0, changed = 0;
                    for (int end = 0; end < 5; end++)
                    {
                        if (end < 4 && (cuts & (1 << end)) == 0) continue;
                        var group = uses.Skip(start).Take(end - start + 1).ToArray();
                        if (group.Any(u => u.Normalized != group[0].Normalized)) break;
                        if (group.Any(u => u.Original != group[0].Original)) vertices += group.Count(u => !u.Mapping.IsIdentity);
                        removed += end - start;
                        if (end != start) changed += group.Length;
                        start = end + 1;
                    }
                    if (start == 5) scores.Add((removed, vertices, changed));
                }
                foreach (int? target in new int?[] { null, 1, 2, 3, 4, 5 })
                {
                    var best = scores.OrderBy(s => Math.Max(0, 5 - s.removed - (target ?? 0)))
                        .ThenBy(s => s.vertices).ThenBy(s => s.changed).ThenByDescending(s => s.removed).First();
                    var result = SurfaceLayoutPlanner.Choose(uses, target, 5);
                    Assert.That((result.Removed, result.RemappedVertices, result.ChangedSlots), Is.EqualTo(best), $"{code}/{target}");
                }
            }
            var equal = new[] { Use(0, 0), Use(1, 0), Use(2, 0) };
            for (int i = 0; i < 2; i++)
                Assert.That(SurfaceLayoutPlanner.Choose(equal, 2, 3).Groups[0].Slots, Is.EqualTo(new[] { 0, 1 }));
        }
    }
}
