using System;
using Alrauna.Amuse.Tests.Editor.Shared;
using UnityEditor;
using UnityEngine.SceneManagement;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Runtime;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Stats;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerComparisonTests
    {
        [Test]
        public void UnrelatedParticleRendererDoesNotDiscardTheOriginalMeasurement()
        {
            const string folder = "Assets/AmuseTests_CompilerParticle";
            var scene = new TestTransientScope(folder);
            var assets = new MergeDaoIntegrationTests.GatedObjects();
            try
            {
                scene.EnsureTempFolder();
                var root = scene.CreateSavedSceneRoot("Fabric");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                var material = assets.Track(new Material(Shader.Find("Unlit/Texture")));
                var cloth = MergeDaoIntegrationTests.AddSkinnedHalf(assets, root, "Cloth", false, 1, material);
                AssetDatabase.CreateAsset(material, folder + "/Fabric.mat");
                AssetDatabase.CreateAsset(cloth.sharedMesh, folder + "/Fabric.asset");
                var child = new GameObject("Effect");
                child.transform.SetParent(root.transform, false);
                child.AddComponent<ParticleSystem>();
                child.GetComponent<ParticleSystemRenderer>().sharedMaterial = material;
                scene.SaveOwnedScene();
                var signature = CompilerInputs.Signature(root);
                var sdk = new AvatarPerformanceStats(false);
                var arm = CompilerComparison.Process(compiler, true, null, signature, copy =>
                {
                    Assert.That(copy, Is.Not.SameAs(root));
                    Assert.That(copy.GetComponent<AmuseAvatarCompiler>(), Is.Null);
                    Assert.That(copy.GetComponentInChildren<ParticleSystemRenderer>(), Is.Not.Null);
                    AvatarPerformance.CalculatePerformanceStats(copy.name, copy, sdk, false);
                    return true;
                });
                Assert.That(sdk.materialCount, Is.Positive);
                Assert.That(arm.Stats.Slots, Is.EqualTo(sdk.materialCount));
                Assert.That(CompilerInputs.Signature(root), Is.EqualTo(signature));
                Assert.That(root.scene.isDirty, Is.False);
            }
            finally { scene.TearDown(); assets.Release(); }
        }

        [TestCase("throw")]
        [TestCase("false")]
        [TestCase("missing receipt")]
        public void FailedArmsRestoreSceneSelectionAndSource(string failure)
        {
            var scope = new TestTransientScope("Assets/AmuseTests_CompilerFailure");
            var selection = Selection.objects;
            try
            {
                scope.EnsureTempFolder();
                var root = scope.CreateSavedSceneRoot("Fabric");
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var compiler = root.AddComponent<AmuseAvatarCompiler>();
                scope.SaveOwnedScene();
                Selection.activeObject = root;
                int count = SceneManager.sceneCount;
                var active = SceneManager.GetActiveScene();
                bool called = false;
                var signature = CompilerInputs.Signature(root);
                Assert.Throws<InvalidOperationException>(() => CompilerComparison.Process(compiler, false, null, signature, copy =>
                {
                    called = true;
                    Assert.That(copy.scene, Is.Not.EqualTo(root.scene));
                    if (failure == "throw") throw new InvalidOperationException("Failed callback");
                    return failure != "false";
                }));
                Assert.That(called, Is.True);
                Assert.That(Selection.activeObject, Is.EqualTo(root));
                Assert.That(SceneManager.sceneCount, Is.EqualTo(count));
                Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(active));
                Assert.That(CompilerInputs.Signature(root), Is.EqualTo(signature));
                Assert.That(root.scene.isDirty, Is.False);
                CompilerComparison.Begin(compiler);
                try
                {
                    Assert.Throws<InvalidOperationException>(() => CompilerComparison.Begin(compiler));
                    CompilerComparison.Cancel();
                    Assert.That(CompilerComparison.Running, Is.False);
                    Assert.That(CompilerComparison.Current(compiler), Is.Null);
                }
                finally { CompilerComparison.Cancel(); }
            }
            finally { Selection.objects = selection; scope.TearDown(); }
        }

        [Test]
        public void CloneIdentityDoesNotHideRestTransformOrVendorSettingChanges()
        {
            var root = new GameObject("Weave");
            GameObject copy = null;
            try
            {
                var child = new GameObject("Part");
                child.transform.SetParent(root.transform, false);
                var renderer = child.AddComponent<SkinnedMeshRenderer>();
                renderer.rootBone = child.transform;
                root.AddComponent<AmuseAvatarCompiler>();
                copy = Object.Instantiate(root);
                copy.name = root.name;
                string original = CompilerInputs.Signature(root);
                Assert.That(CompilerInputs.Signature(copy), Is.EqualTo(original));
                copy.transform.GetChild(0).localPosition = Vector3.up;
                Assert.That(CompilerInputs.Signature(copy), Is.Not.EqualTo(original));
                renderer.enabled = false;
                Assert.That(CompilerInputs.Signature(root), Is.Not.EqualTo(original));
            }
            finally { Object.DestroyImmediate(copy); Object.DestroyImmediate(root); }
        }

        [Test]
        public void ComparisonIgnoresTheInspectorScaleLinkButDetectsActualScaleChanges()
        {
            var root = new GameObject("Weave");
            try
            {
                string original = CompilerInputs.Signature(root);
                using var transform = new SerializedObject(root.transform);
                var link = transform.FindProperty("m_ConstrainProportionsScale");
                link.boolValue = !link.boolValue;
                Assert.That(transform.ApplyModifiedPropertiesWithoutUndo(), Is.True);
                Assert.That(CompilerInputs.Signature(root), Is.EqualTo(original));

                root.transform.localScale = new Vector3(2, 1, 1);
                Assert.That(CompilerInputs.Signature(root), Is.Not.EqualTo(original));
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static CompilerArm Arm(int slots, string rating = "Good") => new CompilerArm
        {
            Stats = new CompilerSdkStats { Slots = slots, Rank = rating,
                Gaps = (slots < 0 ? MeasurementGap.MissingSlotCount : 0) |
                    (rating == null ? MeasurementGap.MissingRank : 0) }
        };

        [TestCase((int)MeasurementGap.MissingRank)]
        [TestCase((int)MeasurementGap.UnknownTextureSize)]
        [TestCase((int)MeasurementGap.MissingMesh)]
        [TestCase((int)MeasurementGap.TextureBindingsChanged)]
        [TestCase((int)MeasurementGap.MissingLateCount)]
        [TestCase((int)MeasurementGap.SlotCountChanged)]
        public void UnverifiedRawHitStillTriesTheAlternative(int gap)
        {
            var result = new CompilerComparisonResult { Goal = 8, Control = Arm(11), Options = new[] { Arm(7) } };
            var stats = result.Options[0].Stats;
            var missing = (MeasurementGap)gap;
            if (missing == MeasurementGap.MissingRank) stats.Rank = null;
            if (missing == MeasurementGap.MissingLateCount) stats.CheckLateCount(-1);
            else if (missing == MeasurementGap.SlotCountChanged) stats.CheckLateCount(8);
            else stats.Gaps |= missing;
            Assert.That(stats.Gaps, Is.EqualTo(missing));
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            Assert.That(result.Options[0].Stats.Slots, Is.EqualTo(7));
            Assert.That(result.Options[0].Decision, Is.Not.Empty);
            result.Options = new[] { result.Options[0], Arm(9) };
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Options[1]));
            Assert.That(result.Missed, Is.True);
        }

        [Test]
        public void MissingCountsNeverProveHitsMissesOrSavings()
        {
            var result = new CompilerComparisonResult { Goal = 8, Control = Arm(-1), Options = new[] { Arm(7) } };
            result.Choose();
            Assert.That(result.Verdict, Does.Contain("not verified"));
            Assert.That(result.Missed, Is.False);
            Assert.That(result.Selected, Is.SameAs(result.Control));
            Assert.Throws<InvalidOperationException>(() => CompilerTargetCheck.UseOnce(null, result));
            result.Control = Arm(11);
            result.Options[0] = Arm(-1);
            result.Options[0].Stats.CheckLateCount(7);
            Assert.That(result.Options[0].Stats.HasSlots, Is.False);
            result.Goal = 0;
            result.Choose();
            Assert.That(result.Verdict, Does.Contain("No verified improvement"));
            result.Control = Arm(8, null);
            result.Control.Stats.Gaps |= MeasurementGap.UnknownTextureSize;
            result.Goal = 8;
            result.Choose();
            Assert.That(result.Verdict, Does.Contain("Already met"));
        }

        [Test]
        public void CostsAreComparedWithTheOriginalAndTiesKeepTheEarlierOption()
        {
            var result = new CompilerComparisonResult { Goal = 8, Control = Arm(11), Options = new[] { Arm(8) } };
            result.Options = new[] { result.Options[0], Arm(8) };
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Options[0]));
            result.Options[0].Stats.TextureBytes++;
            result.Options[1].Stats.MeshBytes++;
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            Assert.That(result.Options[0].Decision, Does.Contain("Texture memory increases"));
            Assert.That(result.Options[1].Decision, Does.Contain("Mesh memory increases"));
            result.Control.Stats.MeshBytes++;
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Options[1]));
            result.Goal = 0;
            result.Control = Arm(11); // Equal memory as well as equal slots.
            result.Options[0] = Arm(11);
            result.Options = new[] { result.Options[0] };
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            Assert.That(result.Verdict, Is.EqualTo("No improvement over the existing stack."));
        }

        [Test]
        public void TiesAndRankRegressionsEarnNoCredit()
        {
            var result = new CompilerComparisonResult { Goal = 8, Control = Arm(7, "Good"), Options = new[] { Arm(7, "Good") } };
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            Assert.That(result.Verdict, Does.Contain("Already met without AMUSE"));
            result.Control = Arm(11, "Good");
            result.Options[0] = Arm(8, "Poor");
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Control));
            result.Options = new[] { result.Options[0], Arm(9, "Good") };
            result.Choose();
            Assert.That(result.Selected, Is.SameAs(result.Options[1]));
            Assert.That(result.Missed, Is.True);
        }
        [Test]
        public void ARejectedOrSkippedOptionDoesNotOverrideAnIndependentWin()
        {
            var result = new CompilerComparisonResult { Goal = 8, Control = Arm(11), Options = new[] {
                Arm(5), new CompilerArm { Status = ArmStatus.Skipped, Reason = "Unsupported" }, Arm(8) } };
            result.Options[0].Stats.CheckLateCount(6);
            result.Choose();
            Assert.That(result.SelectedIndex, Is.EqualTo(2));
            Assert.That(result.Missed, Is.False);
            Assert.That(result.Options[1].Decision, Is.EqualTo("Skipped."));
        }

    }
}
