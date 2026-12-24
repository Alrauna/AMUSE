using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The merge pass guards and avatar gates. The build tests drive
    /// the real passes in the production order: the structural graph
    /// check, the barrier with exact supported lifecycle facts, the
    /// atlas pass, then the merge pass. The tests pin the build target
    /// through the shared test override, because the editor active
    /// build target differs between machines.
    /// </summary>
    public sealed class MergePassTests
    {
        private Func<BuildTarget> _originalTarget;

        private readonly List<UnityEngine.Object> _created =
            new List<UnityEngine.Object>();

        [SetUp]
        public void PinWindowsBuildTarget()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
        }

        [TearDown]
        public void RestorePinnedBuildTarget()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            foreach (var created in _created)
            {
                if (created != null)
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        private static HostLifecycleFacts SupportedFacts()
        {
            return new HostLifecycleFacts(
                "2022.3.22f1",
                "1.14.4",
                "3.10.4",
                "3.10.4",
                WellKnownPlatforms.VRChatAvatar30,
                AmuseBuildPath.NonPlayNdmfBuild,
                hasAssetSaver: true,
                hasAssetContainer: true,
                hasObjectRegistry: true,
                hasErrorReport: true);
        }

        /// <summary>
        /// An opted-in avatar root with no renderer. Alpha separation
        /// and atlasing are off unless a test asks for alpha
        /// separation, so merging is the only feature switch on.
        /// </summary>
        private GameObject NewMergeFixture(
            bool mergingOn,
            int extraMemoryMegabytes = 0,
            bool alphaSeparatorOn = false)
        {
            var root = new GameObject("AMUSE merge gate fixture");
            _created.Add(root);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            var alphaSwitch =
                serialized.FindProperty("_alphaSeparatorEnabled");
            Assert.That(alphaSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
            alphaSwitch.boolValue = alphaSeparatorOn;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            SetMergeFields(component, mergingOn, extraMemoryMegabytes);
            return root;
        }


        private static void SetMergeFields(
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer component,
            bool mergingOn,
            int extraMemoryMegabytes)
        {
            var serialized = new SerializedObject(component);
            var mergeSwitch =
                serialized.FindProperty("_materialMergingEnabled");
            Assert.That(mergeSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._materialMergingEnabled field pin");
            mergeSwitch.boolValue = mergingOn;
            var extraMemory =
                serialized.FindProperty("_extraMemoryMegabytes");
            Assert.That(extraMemory, Is.Not.Null,
                "AmuseAvatarOptimizer._extraMemoryMegabytes field pin");
            extraMemory.intValue = extraMemoryMegabytes;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private Alrauna.Amuse.Runtime.AmuseAvatarOptimizer With(int extraMb)
        {
            var holder = new GameObject("AMUSE merge gate settings");
            _created.Add(holder);
            var component =
                holder.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            SetMergeFields(component, mergingOn: true, extraMb);
            return component;
        }

        /// <summary>
        /// Drives the four passes in the production order and returns
        /// the report entries of the merge pass alone.
        /// </summary>
        private static List<ErrorContext> DrivePasses(
            GameObject root,
            out BuildContext context,
            out AmusePlatformFinishState state)
        {
            context = AvatarProcessor.ProcessAvatar(
                root, MergeTestPlatform.Instance);
            state = context.GetState<AmusePlatformFinishState>();
            state.AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;
            AmuseStructuralGraphCheck.Execute(context);

            var capturedContext = context;
            ErrorReport.CaptureErrors(
                () => AmusePlatformFinishPass.Execute(
                    capturedContext,
                    SupportedFacts(),
                    consentPresenter: subjects => true));
            ErrorReport.CaptureErrors(
                () => AtlasPass.Execute(capturedContext));
            return ErrorReport.CaptureErrors(
                () => MergePass.Execute(capturedContext));
        }

        private static int CountEntriesWithPrefix(
            List<ErrorContext> reports, string titleKeyPrefix)
        {
            var count = 0;
            foreach (var entry in reports)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey.StartsWith(titleKeyPrefix))
                {
                    count++;
                }
            }

            return count;
        }

        [Test]
        public void TheMergePassThrowsWhenItRunsTwice()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeFixture(mergingOn: true);
            DrivePasses(root, out var context, out _);

            Assert.That(
                () => MergePass.Execute(context),
                Throws.InvalidOperationException,
                "a second merge pass run on the same build is a caller" +
                " defect");
        }

        [Test]
        public void TheMergePassThrowsWhenTheBarrierDidNotRun()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeFixture(mergingOn: true);
            var context = AvatarProcessor.ProcessAvatar(
                root, MergeTestPlatform.Instance);
            Assert.That(
                context.GetState<AmusePlatformFinishState>().Lifecycle,
                Is.Null,
                "fixture precondition: no barrier ran");

            Assert.That(
                () => MergePass.Execute(context),
                Throws.InvalidOperationException,
                "a merge pass without the barrier verdict is a caller" +
                " defect, not a refusal");
        }

        [Test]
        public void AnExtraMemoryValueAbove500RefusesBeforeTheTargetGate()
        {
            Assert.That(
                MergePass.AvatarGate(With(extraMb: 501), BuildTarget.Android),
                Is.EqualTo(MergeAvatarRefusal.ExtraMemoryOutOfRange));
        }

        [Test]
        public void ANegativeExtraMemoryValueRefuses()
        {
            Assert.That(
                MergePass.AvatarGate(
                    With(extraMb: -1), BuildTarget.StandaloneWindows64),
                Is.EqualTo(MergeAvatarRefusal.ExtraMemoryOutOfRange));
        }

        [Test]
        public void TheLimitsOfTheExtraMemoryRangePassOnWindows()
        {
            Assert.That(
                MergePass.AvatarGate(
                    With(extraMb: 0), BuildTarget.StandaloneWindows64),
                Is.EqualTo(MergeAvatarRefusal.None));
            Assert.That(
                MergePass.AvatarGate(
                    With(extraMb: 500), BuildTarget.StandaloneWindows64),
                Is.EqualTo(MergeAvatarRefusal.None));
        }

        [Test]
        public void AnAndroidTargetRefusesTheWholeMerge()
        {
            Assert.That(
                MergePass.AvatarGate(With(extraMb: 0), BuildTarget.Android),
                Is.EqualTo(MergeAvatarRefusal.UnsupportedBuildTarget));
        }

        [Test]
        public void AnAndroidBuildRecordsAndReportsTheTargetRefusal()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.Android;
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeFixture(mergingOn: true);

            var reports = DrivePasses(root, out _, out var state);

            Assert.That(state.MergeAvatarRefusal,
                Is.EqualTo(MergeAvatarRefusal.UnsupportedBuildTarget));
            Assert.That(state.ReachedMergeAnalysis, Is.False,
                "a refused avatar must not reach the merge analysis");
            Assert.That(
                CountEntriesWithPrefix(
                    reports, "amuse.merge.UnsupportedBuildTarget"),
                Is.EqualTo(1),
                "the refusal must report exactly once");
        }

        [Test]
        public void AMergeOnlyWindowsBuildReachesMergeAnalysis()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeFixture(mergingOn: true);

            DrivePasses(root, out _, out var state);

            Assert.That(state.SharedGatesPassed, Is.True,
                "merging alone must pass the shared gates");
            Assert.That(state.FootprintBefore, Is.Not.Null,
                "the barrier must capture the footprint for merging");
            Assert.That(state.ReachedRendererAnalysis, Is.False,
                "a merge-only build must start no alpha work");
            Assert.That(state.MergeAvatarRefusal,
                Is.EqualTo(MergeAvatarRefusal.None));
            Assert.That(state.ReachedMergeAnalysis, Is.True);
        }

        [Test]
        public void ABuildWithEverySwitchOffDoesNotReachTheSharedGates()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewMergeFixture(mergingOn: false);

            var reports = DrivePasses(root, out _, out var state);

            Assert.That(state.SharedGatesPassed, Is.False);
            Assert.That(state.FootprintBefore, Is.Null);
            Assert.That(state.ReachedMergeAnalysis, Is.False);
            Assert.That(reports, Is.Empty);
        }

        [Test]
        public void ARefusalRecordRejectsNone()
        {
            var holder = new GameObject("AMUSE merge record fixture");
            _created.Add(holder);
            var r = holder.AddComponent<MeshRenderer>();
            var m = new Material(Shader.Find("Hidden/InternalErrorShader"));
            _created.Add(m);

            Assert.Throws<ArgumentException>(
                () => new MergeUseRefusalRecord(
                    r, 0, m, MergeUseRefusal.None, ""));
        }

        [Test]
        public void TheStateRejectsANullRefusalRecord()
        {
            var state = new AmusePlatformFinishState();

            Assert.Throws<ArgumentNullException>(
                () => state.RecordMergeUseRefusal(null));
        }

        [Test]
        public void MergingOffLeavesTheAvatarUntouched()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.Android;
            using var assets = new OverrideTemporaryDirectoryScope(null);
            // Alpha separation stays on so the shared gates pass and
            // the merge switch alone keeps the merge pass out.
            var root = NewMergeFixture(
                mergingOn: false,
                extraMemoryMegabytes: 501,
                alphaSeparatorOn: true);

            var reports = DrivePasses(root, out _, out var state);

            Assert.That(state.SharedGatesPassed, Is.True,
                "fixture precondition: the shared gates must pass");
            Assert.That(state.MergeGroups, Is.Empty);
            Assert.That(state.MergeUseRefusals, Is.Empty);
            Assert.That(state.MergeAvatarRefusal,
                Is.EqualTo(MergeAvatarRefusal.None),
                "a switched-off merge must run no avatar gate, even" +
                " with a bad setting and an Android target");
            Assert.That(state.ReachedMergeAnalysis, Is.False);
            Assert.That(reports, Is.Empty,
                "a switched-off merge must report nothing");
        }

        // --- d4rk ------------------------------------------------------------

        /// <summary>
        /// --- Falsifier 1: a limit that names the wrong cause, or none,
        /// for a d4rk presence that disables the shared-material mode.
        /// Only an avatar without d4rk and the Standard presence share. ---
        /// </summary>
        [Test]
        public void EachD4rkPresenceMapsToItsSharingLimit()
        {
            var expected = new Dictionary<D4rkPresence, D4rkSharingLimit>
            {
                [D4rkPresence.Absent] = D4rkSharingLimit.None,
                [D4rkPresence.PendingStandard] = D4rkSharingLimit.None,
                [D4rkPresence.PendingWithIdChannelOptions] = D4rkSharingLimit.UsesIdChannel,
                [D4rkPresence.PendingWithShaderRewrite] = D4rkSharingLimit.RewritesShaders,
                [D4rkPresence.PendingUnknownSettings] = D4rkSharingLimit.SettingsUnknown,
                [D4rkPresence.VersionNotPinned] = D4rkSharingLimit.VersionNotPinned,
                [D4rkPresence.MultipleComponents] = D4rkSharingLimit.MultipleComponents,
            };

            Assert.That(
                expected.Keys,
                Is.EquivalentTo(Enum.GetValues(typeof(D4rkPresence))),
                "every presence is named once");
            foreach (var pair in expected)
            {
                Assert.That(
                    MergePass.SharingLimitOf(pair.Key), Is.EqualTo(pair.Value),
                    pair.Key.ToString());
            }
        }

        /// <summary>
        /// An avatar root with the d4rk component of the Standard
        /// presence and an animator whose controller plays
        /// <paramref name="clip"/>.
        /// </summary>
        private GameObject NewD4rkAvatar(AnimationClip clip)
        {
            var root = new GameObject("AMUSE merge d4rk capture fixture");
            _created.Add(root);
            D4rkTestFixture.AddStandard(root);
            var controller = new AnimatorController();
            _created.Add(controller);
            controller.AddLayer("Base");
            controller.layers[0].stateMachine.AddState("Clip").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return root;
        }

        private AnimationClip NewToggle(string path)
        {
            var clip = new AnimationClip();
            _created.Add(clip);
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0f, 0f, 0f));
            return clip;
        }

        /// <summary>
        /// --- Falsifier 2: a pass that captures d4rk without the clips
        /// of the avatar's controllers (H10). d4rk reads every clip of
        /// the descriptor's controllers, so a toggled GameObject is a
        /// merge barrier in the prediction. ---
        /// </summary>
        [Test]
        public void TheD4rkCaptureReadsTheClipsOfTheAvatarControllers()
        {
            var saved = D4rkTestFixture.SaveAndClearPrefs();
            try
            {
                var root = NewD4rkAvatar(NewToggle("Group"));

                var capture = MergePass.CaptureD4rk(
                    root,
                    GenericPlatformAnimatorBindings.Instance,
                    AmuseBuildPath.NonPlayNdmfBuild);

                Assert.That(capture.Presence, Is.EqualTo(D4rkPresence.PendingStandard),
                    "fixture precondition: the installed d4rk is a pinned version");
                Assert.That(capture.MergeBarrierPaths, Is.EqualTo(new[] { "Group" }));
            }
            finally
            {
                D4rkTestFixture.RestorePrefs(saved);
            }
        }

        /// <summary>
        /// --- Falsifier 3: a pass that captures every build as an
        /// upload (H10). With d4rk's "optimize in Play mode" off, d4rk
        /// skips a Play mode build, so only that build path captures
        /// d4rk as absent. ---
        /// </summary>
        [Test]
        public void ThePlayModeBuildPathReachesTheD4rkCapture()
        {
            var saved = D4rkTestFixture.SaveAndClearPrefs();
            try
            {
                EditorPrefs.SetBool(D4rkSettingsCapture.DoOptimizeInPlayModeKey, false);
                var root = NewD4rkAvatar(NewToggle("Group"));
                var bindings = GenericPlatformAnimatorBindings.Instance;

                Assert.That(
                    MergePass.CaptureD4rk(root, bindings, AmuseBuildPath.ApplyOnPlay).Presence,
                    Is.EqualTo(D4rkPresence.Absent));
                Assert.That(
                    MergePass.CaptureD4rk(root, bindings, AmuseBuildPath.NonPlayNdmfBuild).Presence,
                    Is.EqualTo(D4rkPresence.PendingStandard));
            }
            finally
            {
                D4rkTestFixture.RestorePrefs(saved);
            }
        }

        private sealed class MergeTestPlatform : INDMFPlatformProvider
        {
            internal static readonly MergeTestPlatform Instance =
                new MergeTestPlatform();

            public string QualifiedName =>
                "com.alrauna.amuse.tests.merge-pass";

            public string DisplayName => "AMUSE merge pass test generic";
        }
    }
}
