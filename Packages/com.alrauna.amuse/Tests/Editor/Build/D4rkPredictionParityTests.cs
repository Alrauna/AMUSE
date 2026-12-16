using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The pinned prediction against d4rk's own merge groups. The test
    /// alone calls d4rk's public <c>FindPossibleSkinnedMeshMerges</c>,
    /// on a transient avatar. Groups compare as sets of renderer paths,
    /// skinned renderers only, two or more per group. Spec section 6.2.
    /// <para>
    /// The test is gated by <see cref="VendorOptInGate.DaoIntegration"/>
    /// because d4rk may write project-level output. It runs only in a
    /// disposable project.
    /// </para>
    /// </summary>
    public sealed class D4rkPredictionParityTests
    {
        private const string D4rkComponentTypeName =
            "d4rkAvatarOptimizer, d4rkpl4y3r.d4rkavataroptimizer.Editor";

        private readonly TestTransientScope _scope = new TestTransientScope();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
            const string daoOutputFolder = "Assets/d4rkAvatarOptimizer";
            if (AssetDatabase.IsValidFolder(daoOutputFolder))
            {
                AssetDatabase.DeleteAsset(daoOutputFolder);
            }
        }

        [Test]
        public void ThePredictionEqualsD4rksOwnMergeGroupsOnTheParityFixtures()
        {
            VendorOptInGate.Require(
                VendorOptInGate.DaoIntegration,
                "Set " + VendorOptInGate.DaoIntegration + "=1 in a"
                + " disposable public integration project to run this"
                + " test. d4rk may write project-level output.");
            var d4rkType = Type.GetType(D4rkComponentTypeName);
            if (d4rkType == null)
            {
                Assert.Ignore("Vendor package absent: d4rkpl4y3r.d4rkavataroptimizer.");
            }

            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            var root = _scope.Track(new GameObject("AMUSE d4rk parity avatar"));
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var d4rk = root.AddComponent(d4rkType);
            var settings = new SerializedObject(d4rk);
            settings.FindProperty("settings.ApplyOnUpload").boolValue = true;
            settings.FindProperty("settings.WritePropertiesAsStaticValues").boolValue = false;
            settings.FindProperty("settings.MergeSkinnedMeshes").boolValue = true;
            settings.FindProperty("settings.MergeSkinnedMeshesWithShaderToggle").intValue = 0;
            settings.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 0;
            settings.FindProperty("settings.MergeStaticMeshesAsSkinned").boolValue = false;
            settings.FindProperty("settings.MergeDifferentPropertyMaterials").boolValue = false;
            settings.FindProperty("DoAutoSettings").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();

            // The clauses the fixture exercises: layers, shadow casting,
            // receive shadows, extra material slots and their ordering,
            // m_IsActive curves on the path, GameObject toggle barriers,
            // a manual exclusion and the path ordering.
            Add(root, "Body");
            Add(root, "Hair");
            Add(root, "Outfit/Top");
            Add(root, "Layered", layer: 9);
            Add(root, "LayeredTwo", layer: 9);
            Add(root, "Shadowless", shadows: ShadowCastingMode.Off);
            Add(root, "ShadowlessTwo", shadows: ShadowCastingMode.Off);
            Add(root, "NoReceive", receive: false);
            Add(root, "Extra", extraSlots: true);
            Add(root, "ExtraTwo", extraSlots: true);
            Add(root, "ToggleA");
            Add(root, "ToggleB");
            Add(root, "ToggleC");
            Add(root, "Toggled/Inner");
            Add(root, "Toggled/InnerTwo");

            var first = Toggle(new[] { "ToggleA", "ToggleC" }, 1);
            var second = Toggle(new[] { "ToggleB", "Toggled" }, 0);
            AttachClips(root, first, second);
            var clips = new[] { first, second };

            var capture = D4rkSettingsCapture.Capture(
                root, clips, false,
                D4rkSettingsCapture.InstalledVersion(), true);
            Assert.That(capture.Presence, Is.EqualTo(D4rkPresence.PendingStandard));
            var predicted = D4rkMergeRule.Predict(capture)
                .Select(g => g.RendererIndices
                    .Select(i => capture.Renderers[i].Path)
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToList())
                .Select(g => string.Join(",", g))
                .OrderBy(g => g, StringComparer.Ordinal)
                .ToList();

            var find = d4rkType.GetMethod(
                "FindPossibleSkinnedMeshMerges",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.That(find, Is.Not.Null);
            var vendorGroups = (IEnumerable<List<Renderer>>)find.Invoke(d4rk, new object[] { false });
            var actual = vendorGroups
                .Select(g => g
                    .Where(r => r is SkinnedMeshRenderer)
                    .Select(r => PathOf(root.transform, r.transform))
                    .OrderBy(p => p, StringComparer.Ordinal)
                    .ToList())
                .Where(g => g.Count >= 2)
                .Select(g => string.Join(",", g))
                .OrderBy(g => g, StringComparer.Ordinal)
                .ToList();

            Assert.That(actual, Is.Not.Empty, "the fixture must make d4rk merge something");
            Assert.That(predicted, Is.EqualTo(actual));
        }

        private void Add(
            GameObject root,
            string path,
            int layer = 0,
            ShadowCastingMode shadows = ShadowCastingMode.On,
            bool receive = true,
            bool extraSlots = false)
        {
            var parent = root.transform;
            var names = path.Split('/');
            for (var i = 0; i < names.Length - 1; i++)
            {
                var existing = parent.Find(names[i]);
                if (existing == null)
                {
                    existing = new GameObject(names[i]).transform;
                    existing.SetParent(parent, false);
                }

                parent = existing;
            }

            var go = new GameObject(names[names.Length - 1]);
            go.transform.SetParent(parent, false);
            go.layer = layer;
            var mesh = _scope.Track(new Mesh());
            mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
            mesh.triangles = new[] { 0, 1, 2 };
            var renderer = go.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.shadowCastingMode = shadows;
            renderer.receiveShadows = receive;
            var material = _scope.Track(new Material(Shader.Find("Standard")));
            renderer.sharedMaterials = extraSlots
                ? new[] { material, material }
                : new[] { material };
        }

        private static AnimationClip Toggle(string[] paths, float value)
        {
            var clip = new AnimationClip();
            foreach (var path in paths)
            {
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(path, typeof(GameObject), "m_IsActive"),
                    AnimationCurve.Constant(0, 1, value));
            }

            return clip;
        }

        private void AttachClips(GameObject root, params AnimationClip[] clips)
        {
            var controller = _scope.Track(new AnimatorController());
            controller.AddLayer("Base");
            var stateMachine = controller.layers[0].stateMachine;
            foreach (var clip in clips)
            {
                stateMachine.AddState(clip.GetInstanceID().ToString()).motion = clip;
            }

#if AMUSE_VRCSDK3_AVATARS
            var descriptor = root.GetComponent<
                VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = new[]
            {
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer
                {
                    type = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.AnimLayerType.Base,
                    animatorController = controller,
                    isDefault = false,
                    isEnabled = true,
                },
            };
            descriptor.specialAnimationLayers =
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor.CustomAnimLayer[0];
#endif
        }

        private static string PathOf(Transform root, Transform t)
        {
            var path = t.name;
            while ((t = t.parent) != root)
            {
                path = t.name + "/" + path;
            }

            return path;
        }
    }
}
