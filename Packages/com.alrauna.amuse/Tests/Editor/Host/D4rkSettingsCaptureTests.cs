using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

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

        // --- capture ports -------------------------------------------------

        private const string ProbeShaderSource =
            "Shader \"Hidden/AMUSE d4rk probe {0}\" {{"
            + " Properties {{ {1} }}"
            + " SubShader {{ Tags {{ {2} }} Pass {{ }} }} }}";

        private Shader ProbeShader(string name, string properties, string tags = "")
        {
            return _scope.Track(ShaderUtil.CreateShaderAsset(
                string.Format(ProbeShaderSource, name, properties, tags)));
        }

        private Material ProbeMaterial(string name, string properties, string tags = "")
        {
            return _scope.Track(new Material(ProbeShader(name, properties, tags)));
        }

        private static GameObject Child(GameObject parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            return go;
        }

        private MeshRenderer AddStatic(GameObject parent, string name, Material material = null)
        {
            var go = Child(parent, name);
            go.AddComponent<MeshFilter>().sharedMesh = NewMesh();
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new[]
            {
                material ?? _scope.Track(new Material(Shader.Find("Standard"))),
            };
            return renderer;
        }

        private static Type VrcType(string fullName)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(fullName))
                .FirstOrDefault(t => t != null);
            if (type == null)
            {
                Assert.Ignore("VRChat SDK type absent: " + fullName + ".");
            }

            return type;
        }

        // Catches a penetrator exclusion that covers the penetrator
        // renderer only. d4rk excludes it with its children (:4289,
        // :4421-4423), detected by the SPS material property (:4623-4636).
        [Test]
        public void SpsPenetratorExcludesItsWholeSubtree()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var sps = ProbeMaterial("sps", "_SPS_Length (\"L\", Float) = 1");
            var penetrator = AddSkinned(avatar, "Penetrator");
            penetrator.sharedMaterials = new[] { sps };
            AddSkinned(penetrator.gameObject, "Child");
            AddSkinned(avatar, "Other");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Penetrator").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Penetrator/Child").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Other").Excluded, Is.False);
        }

        // Catches a TPS port that ignores the enabled value (:4608-4621).
        [Test]
        public void TpsPenetratorIsExcludedOnlyWhenEnabled()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var on = ProbeMaterial("tps on", "_TPSPenetratorEnabled (\"T\", Float) = 1");
            var off = ProbeMaterial("tps off", "_TPSPenetratorEnabled (\"T\", Float) = 0");
            AddSkinned(avatar, "On").sharedMaterials = new[] { on };
            AddSkinned(avatar, "Off").sharedMaterials = new[] { off };
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "On").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Off").Excluded, Is.False);
        }

        // Catches a capture without the DPS tip light detection (:4584-4606),
        // or one that forgets the children of the DPS root.
        [Test]
        public void DpsPenetratorIsExcludedWithItsChildren()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var dpsRoot = Child(avatar, "Dps");
            AddStatic(dpsRoot, "Mesh", ProbeMaterial("dps", "_Length (\"L\", Float) = 1"));
            var light = Child(dpsRoot, "Tip").AddComponent<Light>();
            light.type = LightType.Point;
            light.renderMode = LightRenderMode.ForceVertex;
            light.color = Color.black;
            light.range = 0.49f;
            AddSkinned(dpsRoot.transform.Find("Mesh").gameObject, "Under");
            AddSkinned(avatar, "Other");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Dps/Mesh").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Dps/Mesh/Under").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Other").Excluded, Is.False);
        }

        // Catches a capture without the real-kiss exclusion (:4282-4288):
        // the first skinned child of the sender's parent, with children.
        [Test]
        public void RealKissMeshIsExcludedWithItsChildren()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var senderType = VrcType("VRC.SDK3.Dynamics.Contact.Components.VRCContactSender");
            var kiss = Child(avatar, "Kiss");
            var mesh = AddSkinned(kiss, "Mesh");
            AddSkinned(mesh.gameObject, "Inner");
            AddSkinned(kiss, "Second");
            var sender = Child(kiss, "Sender").AddComponent(senderType);
            var serialized = new SerializedObject(sender);
            var tags = serialized.FindProperty("collisionTags");
            tags.arraySize = 1;
            tags.GetArrayElementAtIndex(0).stringValue = "superneko.realkiss.contact.mouth";
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Kiss/Mesh").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Kiss/Mesh/Inner").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Kiss/Second").Excluded, Is.False);
        }

        // Catches a capture that ignores sub animators (:4260, :4373-4392)
        // or excludes for an animator without a controller.
        [Test]
        public void SubAnimatorWithAControllerExcludesItsSubtree()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var animated = Child(avatar, "Animated");
            animated.AddComponent<Animator>().runtimeAnimatorController =
                _scope.Track(new UnityEditor.Animations.AnimatorController());
            AddSkinned(animated, "Mesh");
            var idle = Child(avatar, "Idle");
            idle.AddComponent<Animator>();
            AddSkinned(idle, "Mesh");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Animated/Mesh").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Idle/Mesh").Excluded, Is.False);
        }

        // --- Falsifier 5: a capture that reads a renderer under a sub animator as one d4rk can never merge. d4rk excludes only the paths that sub animator animates (:4373-4392), so the renderer stays in the set of renderers d4rk might merge, unless another rule excludes it. ---
        [Test]
        public void ARendererUnderASubAnimatorIsExcludedBySubAnimatorOnlyUnlessAnotherRuleExcludesIt()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var animated = Child(avatar, "Animated");
            animated.AddComponent<Animator>().runtimeAnimatorController =
                _scope.Track(new UnityEditor.Animations.AnimatorController());
            AddSkinned(animated, "Mesh");
            AddSkinned(animated, "Disabled").enabled = false;
            AddSkinned(avatar, "Plain");
            AddSkinned(avatar, "Off").enabled = false;

            var capture = Capture(avatar);

            Assert.That(FactsOf(capture, "Animated/Mesh").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Animated/Mesh").ExcludedBySubAnimatorOnly, Is.True);
            Assert.That(FactsOf(capture, "Animated/Disabled").Excluded, Is.True);
            Assert.That(
                FactsOf(capture, "Animated/Disabled").ExcludedBySubAnimatorOnly, Is.False,
                "d4rk deletes a disabled renderer whatever animates it");
            Assert.That(FactsOf(capture, "Plain").ExcludedBySubAnimatorOnly, Is.False);
            Assert.That(FactsOf(capture, "Off").ExcludedBySubAnimatorOnly, Is.False);
        }

        private AnimationClip TrackedClip(string name)
        {
            return _scope.Track(new AnimationClip { name = name });
        }

        private static void SetReferencePose(AnimationClip clip, AnimationClip reference)
        {
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.hasAdditiveReferencePose = true;
            settings.additiveReferencePoseClip = reference;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
        }

        private UnityEditor.Animations.AnimatorController ControllerOf(params AnimationClip[] clips)
        {
            var controller = _scope.Track(new UnityEditor.Animations.AnimatorController());
            controller.AddLayer("Base");
            var machine = controller.layers[0].stateMachine;
            for (var index = 0; index < clips.Length; index++)
            {
                machine.AddState("State " + index).motion = clips[index];
            }

            return controller;
        }

        // --- Falsifier 4: used clips without the additive reference pose clips, or without the reference pose of a reference pose (:3456-3471). d4rk reads those clips too, so their toggles and curves would be missing from the prediction. ---
        [Test]
        public void UsedClipsAreEveryControllerClipAndItsReferencePosesTransitivelyEachOnce()
        {
            var walk = TrackedClip("walk");
            var wave = TrackedClip("wave");
            var pose = TrackedClip("pose");
            var basePose = TrackedClip("base pose");
            SetReferencePose(wave, pose);
            SetReferencePose(pose, basePose);
            SetReferencePose(walk, pose);

            var clips = D4rkSettingsCapture.UsedAnimationClips(new RuntimeAnimatorController[]
            {
                ControllerOf(walk, wave),
                null,
                ControllerOf(wave),
            });

            Assert.That(clips, Is.EquivalentTo(new[] { walk, wave, pose, basePose }));
        }

        // Catches a capture without the Virtual Lens exclusion (:4281).
        [Test]
        public void VirtualLensRootIsExcludedWithItsChildren()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(Child(avatar, "_VirtualLens_Root"), "Mesh");
            AddSkinned(Child(avatar, "Lens"), "Mesh");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "_VirtualLens_Root/Mesh").Excluded, Is.True);
            Assert.That(FactsOf(capture, "Lens/Mesh").Excluded, Is.False);
        }

        // Catches a particle port that ignores the material index flag or
        // the static-renderer case (:1235-1257, :1368).
        [Test]
        public void ParticleSystemUsesFollowTheShapeAndMaterialIndex()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var whole = AddSkinned(avatar, "Whole");
            var indexed = AddSkinned(avatar, "Indexed");
            var staticIndexed = AddStatic(avatar, "Static");
            void Emit(string name, Action<ParticleSystem.ShapeModule> set)
            {
                var shape = Child(avatar, name).AddComponent<ParticleSystem>().shape;
                shape.enabled = true;
                set(shape);
            }

            Emit("PsWhole", s =>
            {
                s.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
                s.skinnedMeshRenderer = whole;
                s.useMeshMaterialIndex = false;
            });
            Emit("PsIndexed", s =>
            {
                s.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
                s.skinnedMeshRenderer = indexed;
                s.useMeshMaterialIndex = true;
            });
            Emit("PsStatic", s =>
            {
                s.shapeType = ParticleSystemShapeType.MeshRenderer;
                s.meshRenderer = staticIndexed;
                s.useMeshMaterialIndex = true;
            });
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Whole").ParticleSystemUses, Is.True);
            Assert.That(FactsOf(capture, "Indexed").ParticleSystemUses, Is.False);
            Assert.That(FactsOf(capture, "Static").ParticleSystemUses, Is.True);
        }

        // Catches a DisableBatching port that reads only the slot
        // materials, not the swap targets (:1370-1381, :3731-3756).
        [Test]
        public void DisableBatchingOnASwapMaterialIsCaptured()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "Swapped");
            AddSkinned(avatar, "Plain");
            var noBatching = ProbeMaterial("no batching", string.Empty, "\"DisableBatching\" = \"True\"");
            var swap = new AnimationClip();
            AnimationUtility.SetObjectReferenceCurve(
                swap,
                EditorCurveBinding.PPtrCurve("Swapped", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = noBatching } });
            var capture = Capture(avatar, new[] { swap });
            Assert.That(FactsOf(capture, "Swapped").DisableBatchingMaterial, Is.True);
            Assert.That(FactsOf(capture, "Plain").DisableBatchingMaterial, Is.False);
        }

        // Catches a face tracking port that ignores the enable flag or the
        // 16-entry limit (:971-994).
        [Test]
        public void FaceTrackingMeshesAreTheFirst16EntriesOfAnEnabledDescriptor()
        {
            var avatar = NewAvatar();
            FixtureAvatarIdentity.AttachVrcDescriptor(avatar);
            AddD4rk(avatar);
            var first = AddSkinned(avatar, "First");
            var late = AddSkinned(avatar, "Late");
            var descriptor = new SerializedObject(
                avatar.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "VRCAvatarDescriptor"));
            var enabled = descriptor.FindProperty("enableFaceTracking");
            var meshes = descriptor.FindProperty("faceTrackingMeshes");
            if (enabled == null || meshes == null)
            {
                Assert.Ignore("This VRChat SDK has no face tracking descriptor fields.");
            }

            meshes.arraySize = 17;
            meshes.GetArrayElementAtIndex(0).objectReferenceValue = first;
            meshes.GetArrayElementAtIndex(16).objectReferenceValue = late;
            enabled.boolValue = false;
            descriptor.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(FactsOf(Capture(avatar), "First").IsFaceTrackingMesh, Is.False);

            enabled.boolValue = true;
            descriptor.ApplyModifiedPropertiesWithoutUndo();
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "First").IsFaceTrackingMesh, Is.True);
            Assert.That(FactsOf(capture, "Late").IsFaceTrackingMesh, Is.False);
        }

        // Catches a capture that never marks the viseme mesh (:1997).
        [Test]
        public void TheVisemeMeshIsCaptured()
        {
            var avatar = NewAvatar();
            FixtureAvatarIdentity.AttachVrcDescriptor(avatar);
            AddD4rk(avatar);
            var face = AddSkinned(avatar, "Face");
            AddSkinned(avatar, "Body");
            var descriptor = new SerializedObject(
                avatar.GetComponents<MonoBehaviour>().First(c => c.GetType().Name == "VRCAvatarDescriptor"));
            descriptor.FindProperty("VisemeSkinnedMesh").objectReferenceValue = face;
            descriptor.ApplyModifiedPropertiesWithoutUndo();
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Face").IsVisemeMesh, Is.True);
            Assert.That(FactsOf(capture, "Body").IsVisemeMesh, Is.False);
        }

        private Component AddReceiver(
            GameObject holder,
            Renderer[] targets,
            float radius = 0.5f,
            bool writeToMaterials = true,
            string parameter = "",
            string[] collisionTags = null,
            Vector3? position = null)
        {
            var receiver = holder.AddComponent(
                VrcType("VRC.SDK3.Dynamics.Contact.Components.VRCContactReceiver"));
            var serialized = new SerializedObject(receiver);
            var property = serialized.FindProperty("shaderTargetRenderers");
            var write = serialized.FindProperty("writeToMaterials");
            if (property == null || write == null)
            {
                Assert.Ignore("This VRChat SDK has no material contact receivers.");
            }

            write.boolValue = writeToMaterials;
            serialized.FindProperty("radius").floatValue = radius;
            serialized.FindProperty("parameter").stringValue = parameter;
            var tags = serialized.FindProperty("collisionTags");
            tags.arraySize = collisionTags?.Length ?? 0;
            for (var i = 0; i < tags.arraySize; i++)
            {
                tags.GetArrayElementAtIndex(i).stringValue = collisionTags[i];
            }

            if (position.HasValue)
            {
                serialized.FindProperty("position").vector3Value = position.Value;
            }
            property.arraySize = targets.Length;
            for (var i = 0; i < targets.Length; i++)
            {
                property.GetArrayElementAtIndex(i).objectReferenceValue = targets[i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            return receiver;
        }

        // Catches receivers keyed per component: d4rk merges receivers of
        // one GameObject whose settings match into one wrapper
        // (MaterialContactWrapper.cs:48-71, :103-115), so A and B may merge.
        [Test]
        public void ReceiversWithTheSameSettingsOnOneGameObjectShareAKey()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            AddReceiver(holder, new Renderer[] { a, b });
            AddReceiver(holder, new Renderer[] { a });
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "A").MaterialContactReceivers, Is.Not.Empty);
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // Catches a fingerprint walk that enters strings: a string is an
        // array of chars in SerializedObject, which the walk cannot read,
        // so tagged receivers fell back to one key each. Real material
        // contact receivers nearly always carry tags and a parameter.
        [Test]
        public void TaggedReceiversWithTheSameSettingsOnOneGameObjectShareAKey()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            var tags = new[] { "Hand", "Finger" };
            AddReceiver(holder, new Renderer[] { a, b }, parameter: "Touch", collisionTags: tags);
            AddReceiver(holder, new Renderer[] { a }, parameter: "Touch", collisionTags: tags);
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "A").MaterialContactReceivers, Is.Not.Empty);
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // Catches a tag difference lost in the fingerprint.
        [Test]
        public void ReceiversWithDifferentTagsOnOneGameObjectSplit()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            AddReceiver(holder, new Renderer[] { a, b }, collisionTags: new[] { "Hand" });
            AddReceiver(holder, new Renderer[] { a }, collisionTags: new[] { "Foot" });
            var capture = Capture(avatar);
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.Not.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // G11.2: catches a fingerprint that writes NaN as equal text. d4rk
        // compares vectors with ==, so NaN components never match.
        [Test]
        public void ReceiversWithNaNSettingsNeverShareAKey()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            var nan = new Vector3(float.NaN, 0, 0);
            AddReceiver(holder, new Renderer[] { a, b }, position: nan);
            AddReceiver(holder, new Renderer[] { a }, position: nan);
            var capture = Capture(avatar);
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.Not.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // Catches receivers keyed by transform path only: receivers whose
        // settings differ are separate wrappers (:57, :103-115).
        [Test]
        public void ReceiversWithDifferentSettingsOnOneGameObjectSplit()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            AddReceiver(holder, new Renderer[] { a, b });
            AddReceiver(holder, new Renderer[] { a }, radius: 2f);
            var capture = Capture(avatar);
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.Not.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // Catches a settings key applied to animated receivers: each
        // receiver on an animated transform is its own raw wrapper
        // (d4rkAvatarOptimizer.cs:1266-1276).
        [Test]
        public void ReceiversOnAnAnimatedTransformKeepOneKeyEach()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            var b = AddSkinned(avatar, "B");
            var holder = Child(avatar, "Receivers");
            var receiver = AddReceiver(holder, new Renderer[] { a, b });
            AddReceiver(holder, new Renderer[] { a });
            var clip = new AnimationClip();
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve("Receivers", receiver.GetType(), "radius"),
                AnimationCurve.Constant(0, 0, 1));
            var capture = Capture(avatar, new[] { clip });
            Assert.That(
                FactsOf(capture, "A").MaterialContactReceivers,
                Is.Not.EqualTo(FactsOf(capture, "B").MaterialContactReceivers));
        }

        // Catches a capture that counts receivers which do not write to
        // materials (MaterialContactWrapper.cs:124-129).
        [Test]
        public void ReceiversThatDoNotWriteToMaterialsAreIgnored()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var a = AddSkinned(avatar, "A");
            AddReceiver(Child(avatar, "Receivers"), new Renderer[] { a }, writeToMaterials: false);
            Assert.That(FactsOf(Capture(avatar), "A").MaterialContactReceivers, Is.Empty);
        }

        // Catches a UV0 port that reads the channel count wrongly (:1386-1402).
        [Test]
        public void Uv0ZwUsageFollowsTheUv0Dimension()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var wide = NewMesh();
            wide.SetUVs(0, new List<Vector4> { Vector4.zero, Vector4.zero, Vector4.zero });
            var flat = NewMesh();
            flat.SetUVs(0, new List<Vector2> { Vector2.zero, Vector2.zero, Vector2.zero });
            AddSkinned(avatar, "Wide", wide);
            AddSkinned(avatar, "Flat", flat);
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Wide").UsesUv0Zw, Is.True);
            Assert.That(FactsOf(capture, "Flat").UsesUv0Zw, Is.False);
        }

        // Catches extra slots counted against the slot count instead of the
        // submesh count (:1208-1214).
        [Test]
        public void ExtraMaterialSlotsAndSubMeshCountAreCaptured()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var extra = AddSkinned(avatar, "Extra");
            extra.sharedMaterials = new[] { extra.sharedMaterial, extra.sharedMaterial };
            AddSkinned(avatar, "Plain");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Extra").HasExtraMaterialSlots, Is.True);
            Assert.That(FactsOf(capture, "Extra").SubMeshCount, Is.EqualTo(1));
            Assert.That(FactsOf(capture, "Plain").HasExtraMaterialSlots, Is.False);
        }

        // Catches a capture that never reads Cloth (:1358) or the root (:1360).
        [Test]
        public void ClothAndRootRenderersAreCaptured()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "Cloth").gameObject.AddComponent<Cloth>();
            AddSkinned(avatar, "Plain");
            var rootRenderer = avatar.AddComponent<SkinnedMeshRenderer>();
            rootRenderer.sharedMesh = NewMesh();
            rootRenderer.sharedMaterials = new[] { _scope.Track(new Material(Shader.Find("Standard"))) };
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "Cloth").HasCloth, Is.True);
            Assert.That(FactsOf(capture, "Plain").HasCloth, Is.False);
            Assert.That(FactsOf(capture, string.Empty).OnRoot, Is.True);
            Assert.That(FactsOf(capture, "Plain").OnRoot, Is.False);
        }

        // Catches a HasRenderersAsChildren port that counts static children
        // without Merge Static Meshes as Skinned (:1458-1472).
        [Test]
        public void RendererChildrenCountStaticMeshesOnlyWhenMergedAsSkinned()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            var skinnedParent = AddSkinned(avatar, "SkinnedParent");
            AddSkinned(Child(skinnedParent.gameObject, "Deep"), "Mesh");
            var staticParent = AddSkinned(avatar, "StaticParent");
            AddStatic(staticParent.gameObject, "Mesh");
            var capture = Capture(avatar);
            Assert.That(FactsOf(capture, "SkinnedParent").HasRendererChildren, Is.True);
            Assert.That(FactsOf(capture, "StaticParent").HasRendererChildren, Is.False);
        }

        // G11.1: catches a signature that writes NaN keys as equal text.
        // d4rk compares keys with != (:1651), so NaN never matches.
        [Test]
        public void NaNKeysNeverGiveEqualSignatures()
        {
            var avatar = NewAvatar();
            AddD4rk(avatar);
            AddSkinned(avatar, "A");
            AddSkinned(avatar, "B");
            var clip = new AnimationClip();
            foreach (var path in new[] { "A", "B" })
            {
                // SetEditorCurve drops NaN keys, AnimationClip.SetCurve keeps them.
                var curve = new AnimationCurve(new Keyframe(0, 0));
                var key = curve.keys[0];
                key.value = float.NaN;
                curve.MoveKey(0, key);
                clip.SetCurve(path, typeof(SkinnedMeshRenderer), "m_Enabled", curve);
            }

            var capture = Capture(avatar, new[] { clip });
            Assert.That(FactsOf(capture, "A").AnimationCurveSignature, Does.Contain("NaN"));
            Assert.That(
                FactsOf(capture, "A").AnimationCurveSignature,
                Is.Not.EqualTo(FactsOf(capture, "B").AnimationCurveSignature));
        }
    }
}
