using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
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

        private readonly MergeDaoIntegrationTests.GatedObjects _built =
            new MergeDaoIntegrationTests.GatedObjects();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
            _built.Release();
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

        /// <summary>
        /// AMUSE merges only A's slots. d4rk's search compares UV0.zw use,
        /// so both renderers must retain their original two-component UV0.
        /// </summary>
        [Test]
        public void D4rkStillMergesTwoRenderersAfterAmuseMergesTheSlotsOfOne()
        {
            MergeDaoIntegrationTests.RequireDaoIntegration();
            var d4rkType = Type.GetType(D4rkComponentTypeName);
            if (d4rkType == null)
            {
                Assert.Ignore("Vendor package absent: d4rkpl4y3r.d4rkavataroptimizer.");
            }

            var originalTarget = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            AmusePlatformFinishPass.PresenterForTests = subjects => false;
            var savedPrefs = D4rkTestFixture.SaveAndClearPrefs();
            GameObject root = null;
            try
            {
                root = MergeDaoIntegrationTests.NewAvatar(_built, "AMUSE d4rk stock pair");
                var first = MergeDaoIntegrationTests.NewHiddenFallbackLilToon(
                    _built, "stock first", Color.red);
                var second = MergeDaoIntegrationTests.NewHiddenFallbackLilToon(
                    _built, "stock second", Color.red);
                second.SetFloat("_Main2ndTexAngle", 0.5f);
                var unlit = _built.Track(new Material(Shader.Find("Unlit/Color")));
                var a = MergeDaoIntegrationTests.AddSkinnedHalf(_built, root, "A", false, 2, first, second);
                var b = MergeDaoIntegrationTests.AddSkinnedHalf(_built, root, "B", true, 1, unlit);
                var sources = new MergeDaoIntegrationTests.Sources { A = a, B = b };
                sources.Meshes.Add(a.sharedMesh);
                sources.Meshes.Add(b.sharedMesh);
                sources.Materials.Add(first);
                sources.Materials.Add(second);
                sources.Materials.Add(unlit);
                // NDMF recalculates UV metrics on temporary meshes at build end.
                // Give both originals the same ownership as imported source assets.
                foreach (var mesh in sources.Meshes)
                {
                    AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(
                        "Assets/AmuseParity" + mesh.name + ".asset"));
                    Assert.That(EditorUtility.IsPersistent(mesh), Is.True);
                }

                var digests = sources.Digests();

                var context = AvatarProcessor.ProcessAvatar(root, AmbientPlatform.DefaultPlatform);

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the NDMF build must complete");
                Assert.That(a.sharedMaterials, Has.Length.EqualTo(1),
                    "fixture precondition: AMUSE merges the slots of A");
                Assert.That(a.sharedMaterial.shader, Is.SameAs(first.shader));
                Assert.That(a.sharedMesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(2));
                Assert.That(b.sharedMesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(2));

                // NDMF may strip editor-only components. d4rk's merge
                // search reads only its own settings, so a new component
                // with the same settings asks the same question.
                var d4rk = root.GetComponent(d4rkType);
                if (d4rk == null)
                {
                    d4rk = D4rkTestFixture.AddStandard(
                        root, settings => settings.FindProperty("DoAutoSettings").boolValue = false);
                }

                var find = d4rkType.GetMethod(
                    "FindPossibleSkinnedMeshMerges",
                    BindingFlags.Public | BindingFlags.Instance);
                Assert.That(find, Is.Not.Null);
                var vendorGroups = (IEnumerable<List<Renderer>>)find.Invoke(d4rk, new object[] { false });
                Assert.That(
                    vendorGroups.Any(group => group.Contains(a) && group.Contains(b)), Is.True,
                    "d4rk still merges A and B");
                Assert.That(sources.Digests(), Is.EqualTo(digests),
                    "every source mesh and material stays unchanged");
            }
            finally
            {
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests = originalTarget;
                AmusePlatformFinishPass.PresenterForTests = null;
                D4rkTestFixture.RestorePrefs(savedPrefs);
                if (root != null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }
            }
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
