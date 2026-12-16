using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    /// <summary>
    /// The d4rk capture reads the installed d4rkAvatarOptimizer component
    /// through serialized data and the global d4rk EditorPrefs. Each
    /// test changes one fact and names the wrong capture it catches.
    /// The EditorPrefs keys the capture reads are saved and restored.
    /// </summary>
    public sealed class D4rkSettingsCaptureTests
    {
        private const string D4rkComponentTypeName =
            "d4rkAvatarOptimizer, d4rkpl4y3r.d4rkavataroptimizer.Editor";

        private const string PinnedVersion = "4.7.5";

        private static readonly string[] BoolKeys =
        {
            D4rkSettingsCapture.DoOptimizeWithDefaultSettingsWhenNoComponentKey,
            D4rkSettingsCapture.DoOptimizeInPlayModeKey,
        };

        private readonly TestTransientScope _scope = new TestTransientScope();
        private readonly Dictionary<string, bool?> _savedBools = new Dictionary<string, bool?>();
        private int? _savedThreshold;

        [SetUp]
        public void SetUp()
        {
            foreach (var key in BoolKeys)
            {
                _savedBools[key] = EditorPrefs.HasKey(key) ? EditorPrefs.GetBool(key) : (bool?)null;
                EditorPrefs.DeleteKey(key);
            }

            var thresholdKey = D4rkSettingsCapture.SharedMeshVertexCountExclusionThresholdKey;
            _savedThreshold = EditorPrefs.HasKey(thresholdKey) ? EditorPrefs.GetInt(thresholdKey) : (int?)null;
            EditorPrefs.DeleteKey(thresholdKey);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var pair in _savedBools)
            {
                if (pair.Value.HasValue)
                {
                    EditorPrefs.SetBool(pair.Key, pair.Value.Value);
                }
                else
                {
                    EditorPrefs.DeleteKey(pair.Key);
                }
            }

            var thresholdKey = D4rkSettingsCapture.SharedMeshVertexCountExclusionThresholdKey;
            if (_savedThreshold.HasValue)
            {
                EditorPrefs.SetInt(thresholdKey, _savedThreshold.Value);
            }
            else
            {
                EditorPrefs.DeleteKey(thresholdKey);
            }

            _scope.TearDown();
        }

        // --- fixtures ------------------------------------------------------

        private static Type D4rkType()
        {
            var type = Type.GetType(D4rkComponentTypeName);
            if (type == null)
            {
                Assert.Ignore("Vendor package absent: d4rkpl4y3r.d4rkavataroptimizer.");
            }

            return type;
        }

        private GameObject NewAvatar()
        {
            return _scope.Track(new GameObject("AMUSE d4rk capture avatar"));
        }

        private Component AddD4rk(GameObject target, Action<SerializedObject> configure = null)
        {
            var component = target.AddComponent(D4rkType());
            var settings = new SerializedObject(component);
            settings.FindProperty("settings.ApplyOnUpload").boolValue = true;
            settings.FindProperty("settings.WritePropertiesAsStaticValues").boolValue = false;
            settings.FindProperty("settings.MergeSkinnedMeshes").boolValue = true;
            settings.FindProperty("settings.MergeSkinnedMeshesWithShaderToggle").intValue = 0;
            settings.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 0;
            settings.FindProperty("settings.MergeStaticMeshesAsSkinned").boolValue = false;
            settings.FindProperty("settings.MergeDifferentPropertyMaterials").boolValue = false;
            configure?.Invoke(settings);
            settings.ApplyModifiedPropertiesWithoutUndo();
            return component;
        }

        private SkinnedMeshRenderer AddSkinned(GameObject parent, string name, Mesh mesh = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var renderer = go.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh ?? NewMesh();
            renderer.sharedMaterials = new[] { _scope.Track(new Material(Shader.Find("Standard"))) };
            return renderer;
        }

        private Mesh NewMesh(int vertexCount = 3)
        {
            var mesh = _scope.Track(new Mesh());
            mesh.vertices = new Vector3[vertexCount];
            mesh.triangles = new[] { 0, 1, 2 };
            return mesh;
        }

        private static D4rkCapture Capture(
            GameObject avatar,
            IEnumerable<AnimationClip> clips = null,
            bool isPlayMode = false,
            string version = PinnedVersion,
            bool windows = true)
        {
            return D4rkSettingsCapture.Capture(
                avatar, clips ?? new AnimationClip[0], isPlayMode, version, windows);
        }

        private static AnimationClip Toggle(string path, float value)
        {
            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 0, value));
            return clip;
        }

        private static D4rkRendererFacts FactsOf(D4rkCapture capture, string path)
        {
            return capture.Renderers.Single(r => r.Path == path);
        }

        // --- presence ------------------------------------------------------

        // Catches a capture that answers Pending without a component.
        [Test]
        public void AnAvatarWithoutD4rkCapturesAbsent()
        {
            D4rkType();
            Assert.That(Capture(NewAvatar()).Presence, Is.EqualTo(D4rkPresence.Absent));
        }

        // Catches a capture that ignores Always Optimize on Upload (AvatarBuildHook.cs:37).
        [Test]
        public void DefaultSettingsWhenNoComponentCapturesPendingUnknownSettings()
        {
            D4rkType();
            EditorPrefs.SetBool(D4rkSettingsCapture.DoOptimizeWithDefaultSettingsWhenNoComponentKey, true);
            Assert.That(
                Capture(NewAvatar()).Presence, Is.EqualTo(D4rkPresence.PendingUnknownSettings));
        }

        // Catches a capture that predicts with the first of two components (AvatarBuildHook.cs:31).
        [Test]
        public void TwoActiveComponentsCaptureMultipleComponents()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var child = new GameObject("Second");
            child.transform.SetParent(avatar.transform, false);
            AddD4rk(child);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.MultipleComponents));
        }

        // Catches a capture that counts components on inactive objects (AvatarBuildHook.cs:30).
        [Test]
        public void AComponentOnAnInactiveObjectIsNotCounted()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var child = new GameObject("Second");
            child.transform.SetParent(avatar.transform, false);
            AddD4rk(child);
            child.SetActive(false);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.PendingStandard));
        }

        // Catches a capture that ignores Apply on Upload (AvatarBuildHook.cs:52).
        [Test]
        public void ApplyOnUploadOffCapturesAbsent()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.ApplyOnUpload").boolValue = false);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.Absent));
        }

        // Catches a capture that ignores Optimize in Play Mode, or applies it to uploads (AvatarBuildHook.cs:59-64).
        [Test]
        public void OptimizeInPlayModeOffCapturesAbsentOnPlayModeBuildsOnly()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            EditorPrefs.SetBool(D4rkSettingsCapture.DoOptimizeInPlayModeKey, false);
            Assert.That(Capture(avatar, isPlayMode: true).Presence, Is.EqualTo(D4rkPresence.Absent));
            Assert.That(Capture(avatar, isPlayMode: false).Presence, Is.EqualTo(D4rkPresence.PendingStandard));
        }

        // Catches a capture that reads the Optimize in Play Mode default as false (AvatarOptimizerSettings.cs:24).
        [Test]
        public void OptimizeInPlayModeDefaultsToOn()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            Assert.That(
                Capture(avatar, isPlayMode: true).Presence, Is.EqualTo(D4rkPresence.PendingStandard));
        }

        // Catches a capture that predicts for any installed version.
        [Test]
        public void ADifferentD4rkVersionCapturesVersionNotPinned()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            Assert.That(Capture(avatar, version: "4.7.4").Presence, Is.EqualTo(D4rkPresence.VersionNotPinned));
            Assert.That(Capture(avatar, version: "4.8.0").Presence, Is.EqualTo(D4rkPresence.VersionNotPinned));
            Assert.That(Capture(avatar, version: null).Presence, Is.EqualTo(D4rkPresence.VersionNotPinned));
        }

        // Catches a pin that admits only one of the two identical rule versions.
        [Test]
        public void BothPinnedVersionsCapturePendingStandard()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            Assert.That(Capture(avatar, version: "4.7.5").Presence, Is.EqualTo(D4rkPresence.PendingStandard));
            Assert.That(Capture(avatar, version: "4.7.6").Presence, Is.EqualTo(D4rkPresence.PendingStandard));
        }

        // Catches a version read that does not come from the package.json of d4rk.
        [Test]
        public void TheInstalledVersionIsTheVersionOfThePackageJson()
        {
            D4rkType();
            var info = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                "Packages/" + D4rkSettingsCapture.PackageName);
            Assert.That(info, Is.Not.Null);
            var text = File.ReadAllText(Path.Combine(info.resolvedPath, "package.json"));
            Assert.That(text, Does.Contain("\"version\": \"" + D4rkSettingsCapture.InstalledVersion() + "\""));
        }

        // --- Falsifier 3: a rule that treats NaNimation 2 as off. Capture answers PendingWithIdChannelOptions. ---
        [Test]
        public void NaNimationAutoCapturesPendingWithIdChannelOptions()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 2);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.PendingWithIdChannelOptions));
        }

        // Catches a capture that treats shader toggle auto (2) as off.
        [Test]
        public void ShaderToggleAutoCapturesPendingWithIdChannelOptions()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.MergeSkinnedMeshesWithShaderToggle").intValue = 2);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.PendingWithIdChannelOptions));
        }

        // Catches a capture that ignores Merge Different Property Materials.
        [Test]
        public void MergeDifferentPropertyMaterialsCapturesPendingWithIdChannelOptions()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.MergeDifferentPropertyMaterials").boolValue = true);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.PendingWithIdChannelOptions));
        }

        // Catches a capture that ignores Write Properties as Static Values (d4rkAvatarOptimizer.cs:246-248).
        [Test]
        public void WritePropertiesAsStaticValuesOnWindowsCapturesPendingWithShaderRewrite()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.WritePropertiesAsStaticValues").boolValue = true);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.PendingWithShaderRewrite));
        }

        // Catches a capture that reads the raw flag instead of the effective
        // property, which needs custom shader support (d4rkAvatarOptimizer.cs:244, :247).
        [Test]
        public void WritePropertiesAsStaticValuesOffWindowsHasNoEffect()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.WritePropertiesAsStaticValues").boolValue = true);
            Assert.That(Capture(avatar, windows: false).Presence, Is.EqualTo(D4rkPresence.PendingStandard));
        }

        // Catches a port of :246-248 that drops a disjunct or the shader toggle gate of :251.
        [Test]
        public void EffectiveWritePropertiesAsStaticValuesFollowsTheVendorProperty()
        {
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(true, false, true, 0, false), Is.False);
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(true, true, true, 0, false), Is.True);
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(true, false, true, 2, false), Is.True);
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(true, false, false, 1, false), Is.False);
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(true, false, false, 0, true), Is.True);
            Assert.That(D4rkSettingsCapture.EffectiveWritePropertiesAsStaticValues(false, true, true, 1, true), Is.False);
        }

        // Catches a capture that answers Pending when d4rk merges nothing (:1351).
        [Test]
        public void MergeSkinnedMeshesOffCapturesAbsent()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar, s => s.FindProperty("settings.MergeSkinnedMeshes").boolValue = false);
            Assert.That(Capture(avatar).Presence, Is.EqualTo(D4rkPresence.Absent));
        }

        // --- renderer facts ------------------------------------------------

        // --- Falsifier 1: a rule that ignores m_IsActive curves. Two renderers toggled by different clips never group. ---
        [Test]
        public void IsActiveCurvesInDifferentClipsGiveDifferentSignatures()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            AddSkinned(avatar, "B");
            AddSkinned(avatar, "C");
            AddSkinned(avatar, "D");
            var shared = Toggle("C", 1);
            AnimationUtility.SetEditorCurve(
                shared,
                EditorCurveBinding.FloatCurve("D", typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 0, 1));
            var capture = Capture(avatar, new[] { Toggle("A", 1), Toggle("B", 1), shared });
            Assert.That(FactsOf(capture, "A").AnimationCurveSignature, Is.Not.Empty);
            Assert.That(
                FactsOf(capture, "A").AnimationCurveSignature,
                Is.Not.EqualTo(FactsOf(capture, "B").AnimationCurveSignature));
            Assert.That(
                FactsOf(capture, "C").AnimationCurveSignature,
                Is.EqualTo(FactsOf(capture, "D").AnimationCurveSignature));
        }

        // Catches a signature that keeps blend shape curves (:1767).
        [Test]
        public void BlendShapeCurvesAreNotInTheSignature()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve("A", typeof(SkinnedMeshRenderer), "blendShape.Smile"),
                AnimationCurve.Constant(0, 0, 100));
            Assert.That(FactsOf(Capture(avatar, new[] { clip }), "A").AnimationCurveSignature, Is.Empty);
        }

        // Catches a signature that keeps material curves of missing properties (:1731-1758).
        [Test]
        public void MaterialCurvesCountOnlyForExistingProperties()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            var missing = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                missing,
                EditorCurveBinding.FloatCurve("A", typeof(SkinnedMeshRenderer), "material._AmuseMissing"),
                AnimationCurve.Constant(0, 0, 1));
            Assert.That(FactsOf(Capture(avatar, new[] { missing }), "A").AnimationCurveSignature, Is.Empty);

            var existing = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                existing,
                EditorCurveBinding.FloatCurve("A", typeof(SkinnedMeshRenderer), "material._Color.r"),
                AnimationCurve.Constant(0, 0, 1));
            Assert.That(
                FactsOf(Capture(avatar, new[] { existing }), "A").AnimationCurveSignature,
                Does.Contain("material._Color.r"));
        }

        // Catches a signature that ignores key values.
        [Test]
        public void DifferentKeysGiveDifferentSignatures()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            AddSkinned(avatar, "B");
            var clip = Toggle("A", 1);
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve("B", typeof(GameObject), "m_IsActive"),
                AnimationCurve.Constant(0, 0, 0));
            var capture = Capture(avatar, new[] { clip });
            Assert.That(
                FactsOf(capture, "A").AnimationCurveSignature,
                Is.Not.EqualTo(FactsOf(capture, "B").AnimationCurveSignature));
        }

        // Catches a capture without :1658-1704.
        [Test]
        public void IndependentRendererAndGameObjectTogglesAreCaptured()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            AddSkinned(avatar, "B");
            var rendererToggle = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                rendererToggle,
                EditorCurveBinding.FloatCurve("A", typeof(SkinnedMeshRenderer), "m_Enabled"),
                AnimationCurve.Constant(0, 0, 1));
            var together = Toggle("B", 1);
            AnimationUtility.SetEditorCurve(
                together,
                EditorCurveBinding.FloatCurve("B", typeof(SkinnedMeshRenderer), "m_Enabled"),
                AnimationCurve.Constant(0, 0, 1));
            var capture = Capture(avatar, new[] { Toggle("A", 1), rendererToggle, together });
            Assert.That(FactsOf(capture, "A").IndependentToggles, Is.True);
            Assert.That(FactsOf(capture, "B").IndependentToggles, Is.False);
        }

        // Catches a capture that ignores manual exclusions or their children flag (:4263).
        [Test]
        public void ManualExclusionsExcludeTheirChildrenOnlyWhenAsked()
        {
            var avatar = NewAvatar();
            var withChildren = new GameObject("WithChildren");
            withChildren.transform.SetParent(avatar.transform, false);
            var withoutChildren = new GameObject("WithoutChildren");
            withoutChildren.transform.SetParent(avatar.transform, false);
            AddSkinned(withChildren, "A");
            AddSkinned(withoutChildren, "B");
            AddD4rk(avatar, s =>
            {
                var transforms = s.FindProperty("ExcludeTransforms");
                transforms.arraySize = 2;
                transforms.GetArrayElementAtIndex(0).objectReferenceValue = withChildren.transform;
                transforms.GetArrayElementAtIndex(1).objectReferenceValue = withoutChildren.transform;
                var children = s.FindProperty("ExcludeTransformChildren");
                children.arraySize = 2;
                children.GetArrayElementAtIndex(0).boolValue = true;
                children.GetArrayElementAtIndex(1).boolValue = false;
            });
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "WithChildren/A").Excluded, Is.True);
            Assert.That(FactsOf(capture, "WithoutChildren/B").Excluded, Is.False);
            Assert.That(capture.MergeBarrierPaths, Does.Contain("WithoutChildren"));
            Assert.That(capture.MergeBarrierPaths, Does.Not.Contain("WithChildren"));
        }

        // Catches a capture that forgets GameObject toggles are barriers (:4436).
        [Test]
        public void GameObjectTogglePathsAreMergeBarriers()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            Assert.That(
                Capture(avatar, new[] { Toggle("Group", 0) }).MergeBarrierPaths,
                Is.EqualTo(new[] { "Group" }));
        }

        // Catches a capture that keeps renderers d4rk deletes as unused (:4310, :4338, :4698).
        [Test]
        public void UnusedRenderersAreExcluded()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "Inactive").gameObject.SetActive(false);
            AddSkinned(avatar, "Toggled").gameObject.SetActive(false);
            AddSkinned(avatar, "Disabled").enabled = false;
            AddSkinned(avatar, "EditorOnly").gameObject.tag = "EditorOnly";
            AddSkinned(avatar, "Used");
            var capture = Capture(avatar, new[] { Toggle("Toggled", 1) });
            Assert.That(FactsOf(capture, "Inactive").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Toggled").Excluded, Is.False);
            Assert.That(FactsOf(capture, "Disabled").Excluded, Is.True);
            Assert.That(FactsOf(capture, "EditorOnly").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Used").Excluded, Is.False);
        }

        // Catches a capture that counts users per renderer instead of per mesh (:4293-4297).
        [Test]
        public void SharedMeshUsersAndVerticesAreCaptured()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var mesh = NewMesh(2000);
            AddSkinned(avatar, "A", mesh);
            AddSkinned(avatar, "B", mesh);
            AddSkinned(avatar, "C");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "A").SharedMeshUserCount, Is.EqualTo(2));
            Assert.That(FactsOf(capture, "A").SharedMeshVertexCount, Is.EqualTo(2000));
            Assert.That(FactsOf(capture, "C").SharedMeshUserCount, Is.EqualTo(1));
            Assert.That(capture.SharedMeshVertexCountExclusionThreshold, Is.EqualTo(1024));
        }

        // Catches a capture that ignores the global threshold pref (AvatarOptimizerSettings.cs:42).
        [Test]
        public void TheSharedMeshThresholdComesFromEditorPrefs()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            EditorPrefs.SetInt(D4rkSettingsCapture.SharedMeshVertexCountExclusionThresholdKey, 10);
            Assert.That(Capture(avatar).SharedMeshVertexCountExclusionThreshold, Is.EqualTo(10));
            EditorPrefs.SetInt(D4rkSettingsCapture.SharedMeshVertexCountExclusionThresholdKey, -5);
            Assert.That(Capture(avatar).SharedMeshVertexCountExclusionThreshold, Is.EqualTo(0));
        }

        // Catches a capture that reads the renderer scale instead of the root bone (:1450-1456).
        [Test]
        public void RootBoneScaleSignComesFromTheRootBone()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var bone = new GameObject("Bone");
            bone.transform.SetParent(avatar.transform, false);
            bone.transform.localScale = new Vector3(-1, 1, 1);
            AddSkinned(avatar, "A").rootBone = bone.transform;
            Assert.That(
                FactsOf(Capture(avatar), "A").RootBoneScaleSign, Is.EqualTo(new Vector3Int(-1, 1, 1)));
        }
    }
}
