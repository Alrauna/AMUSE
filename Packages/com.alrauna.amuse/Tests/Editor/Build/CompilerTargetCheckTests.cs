using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerTargetCheckTests
    {
        [Test]
        public void LateGuardCountsInactiveSlotsAndConsumesTheReviewedMissOnlyOnTheRightRoot()
        {
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Weave");
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                var settings = new SerializedObject(compiler);
                settings.FindProperty("_useSlotTarget").boolValue = true;
                settings.ApplyModifiedPropertiesWithoutUndo();
                var material = MergeDaoIntegrationTests.NewHiddenFallbackLilToon(scope, "Cloth", Color.red);
                void Add(int i)
                {
                    var r = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Panel" + i, false, 1, material);
                    if (i == 1) r.gameObject.SetActive(false);
                }
                var guard = new CompilerTargetCheck();
                var review = new CompilerComparisonResult { Goal = 8, Fingerprint = "input", SelectedIndex = 0,
                    Options = new[] { new CompilerArm { Layout = "same", Stats = new CompilerSdkStats { Slots = 9, Rank = "Good" } } } };
                bool Build(CompilerTargetCheck.Approval permission = null)
                {
                    Assert.That(CompilerTargetCheck.Begin(root), Is.True);
                    var receipt = CompilerTargetCheck.For(root);
                    receipt.Source = root;
                    receipt.Permission = permission;
                    receipt.Layout = "same";
                    receipt.Fingerprint = "input";
                    receipt.Reached = true;
                    receipt.Reason = "Protected trim.";
                    return guard.OnPreprocessAvatar(root);
                }
                void ExpectMiss() => UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                    new System.Text.RegularExpressions.Regex("Slot target missed.*Protected trim"));
                for (int i = 0; i < 7; i++) Add(i);
                Assert.That(Build(), Is.True);
                Add(7);
                Add(8);
                ExpectMiss();
                Assert.That(Build(), Is.False);
                var once = new CompilerTargetCheck.Approval(root, review);
                Assert.That(Build(once), Is.True);
                ExpectMiss();
                Assert.That(Build(once), Is.False);
                Add(9);
                ExpectMiss();
                Assert.That(Build(new CompilerTargetCheck.Approval(root, review)), Is.False);
                Assert.That(settings.FindProperty("_maximumSlots").intValue, Is.EqualTo(8));
                Assert.That(CompilerTargetCheck.Begin(root), Is.True);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("Compiler did not run"));
                Assert.That(guard.OnPreprocessAvatar(root), Is.False);
                var nested = new GameObject("Nested");
                nested.transform.SetParent(root.transform, false);
                nested.AddComponent<AmuseAvatarCompiler>();
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("one AMUSE Avatar Compiler"));
                Assert.That(CompilerTargetCheck.Begin(root), Is.False);
                Object.DestroyImmediate(nested);
                root.AddComponent<AmuseAvatarOptimizer>();
                UnityEngine.TestTools.LogAssert.Expect(LogType.Error, new System.Text.RegularExpressions.Regex("not both"));
                Assert.That(CompilerTargetCheck.Begin(root), Is.False);
            }
            finally
            {
                CompilerTargetCheck.Clear(root);
                Object.DestroyImmediate(root);
                scope.Release();
            }
        }

        [Test]
        public void OnlyExactMeasuredMissOnOriginalInputCanBeUsedOnce()
        {
            var source = new GameObject("Fabric");
            var other = new GameObject("Fabric");
            try
            {
                var review = new CompilerComparisonResult { Goal = 8, Fingerprint = "input", SelectedIndex = 0,
                    Options = new[] { new CompilerArm { Layout = "one", Stats = new CompilerSdkStats { Slots = 9, Rank = "Good" } } } };
                bool Attempt(GameObject avatar, int slots = 9, string signature = "input", string layout = "one")
                {
                    var permission = new CompilerTargetCheck.Approval(source, review);
                    return permission.Take(avatar, signature, 8, layout, slots);
                }
                Assert.That(Attempt(other), Is.False);
                Assert.That(Attempt(source, 10), Is.False);
                Assert.That(Attempt(source, signature: "edited"), Is.False);
                Assert.That(Attempt(source, layout: "different"), Is.False);
                var once = new CompilerTargetCheck.Approval(source, review);
                Assert.That(once.Take(source, "input", 8, "one", 9), Is.True);
                Assert.That(once.Take(source, "input", 8, "one", 9), Is.False);
                Assert.That(review.Goal, Is.EqualTo(8));
            }
            finally { Object.DestroyImmediate(source); Object.DestroyImmediate(other); }
        }

        [Test]
        public void AHitRequiresBothTheCompilerReceiptAndTheSdkCount()
        {
            Assert.That(CompilerTargetCheck.Accepts(8, 7, true, false), Is.True);
            Assert.That(CompilerTargetCheck.Accepts(8, 9, true, false), Is.False);
            Assert.That(CompilerTargetCheck.Accepts(8, 9, true, true), Is.True);
            Assert.That(CompilerTargetCheck.Accepts(8, -1, true, true), Is.False);
            Assert.That(CompilerTargetCheck.Accepts(8, 7, false, false), Is.False);
            Assert.That(CompilerTargetCheck.Accepts(0, 9, false, false), Is.True);
        }
    }
}
