using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Tests.Editor.Build;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class RendererJoinCaptureTests : JoinFixture
    {
        // --- Falsifier 3: a component on an inactive branch can still own an active renderer. ---
        [Test]
        public void ExternalReferencesAndVisibilityInvalidateOnlyTheTarget()
        {
            Siblings(false);
            Assert.That(Evidence().All(e => e.Refusal == RendererJoinRefusal.None), Is.True);
            var go = new GameObject("Owner");
            go.transform.SetParent(root.transform, false);
            go.SetActive(false);
            var lod = go.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(.4f, new[] { parts[1] }) });
            var held = Evidence();
            Assert.That(held[1].Refusal, Is.EqualTo(RendererJoinRefusal.Reference));
            Assert.That(held[0].Refusal, Is.EqualTo(RendererJoinRefusal.None));
            parts[0].forceRenderingOff = true;
            Assert.That(Evidence()[0].Refusal, Is.EqualTo(RendererJoinRefusal.Visibility));
        }

        [Test]
        public void TheWitnessIncludesMaterialMeshBonesAndIndependentTransforms()
        {
            Siblings(true);
            var first = Evidence()[0];
            Assert.That(first.Matches(Evidence()[0]), Is.True);
            parts[0].transform.localPosition = Vector3.right;
            Assert.That(first.Matches(Evidence()[0]), Is.False);
            parts[0].transform.localPosition = Vector3.zero;
            var skin = (SkinnedMeshRenderer)parts[0];
            skin.bones = new[] { bones[1] };
            Assert.That(first.Matches(Evidence()[0]), Is.False);
            skin.bones = new[] { bones[0] };
            originals[0].SetColor("_Color", Color.blue);
            Assert.That(first.Matches(Evidence()[0]), Is.False);
            originals[0].SetColor("_Color", originals[1].GetColor("_Color"));
            Assert.That(first.Matches(Evidence()[0]), Is.True);
            sources[0].SetTriangles(new[] { 0, 2, 1, 1, 3, 2 }, 0);
            Assert.That(first.Matches(Evidence()[0]), Is.False);
        }

        [Test]
        public void PredictionMembershipIsConditionalButManualBarriersRemainAbsolute()
        {
            Siblings(true);
            var original = Evidence();
            var pending = new D4rkCapture(D4rkPresence.PendingStandard, true, false, false, 0, new string[0],
                original.Select(f => new D4rkRendererFacts(f.Index, f.Path, true)));
            Assert.That(D4rkMergeRule.Predict(pending).Count, Is.EqualTo(1));
            Assert.That(Evidence(pending).Select(f => f.Refusal), Is.All.EqualTo(RendererJoinRefusal.None));
            var barrier = new D4rkCapture(D4rkPresence.PendingStandard, true, false, false, 0,
                new[] { original[0].Path }, pending.Renderers);
            Assert.That(Evidence(barrier)[0].Refusal, Is.EqualTo(RendererJoinRefusal.Downstream));
            foreach (var cause in new[] { "excluded", "toggle", "alias" })
            {
                var blocked = new D4rkCapture(D4rkPresence.PendingStandard, true, false, false, 0, new string[0],
                    original.Select(f => new D4rkRendererFacts(f.Index, f.Path, true, excluded: cause == "excluded",
                        independentToggles: cause == "toggle", sharedMeshUserCount: cause == "alias" ? 2 : 1)));
                Assert.That(Evidence(blocked)[0].Refusal, Is.EqualTo(RendererJoinRefusal.Downstream));
            }
            Assert.That(Evidence(D4rkCapture.OfPresence(D4rkPresence.PendingUnknownSettings))[0].Refusal,
                Is.EqualTo(RendererJoinRefusal.Downstream));
        }
    }
}
