using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Alrauna.Amuse.Tests.Editor.DryRun
{
    /// <summary>
    /// The inspector merge view. It runs the merge analysis on the
    /// avatar in the scene, so it must show the groups and refusals a
    /// build of the same avatar shows, and it must change nothing.
    /// Spec section 6.11.
    /// </summary>
    public sealed class MergePreviewTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergePreview";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private System.Func<BuildTarget> _originalTarget;

        private Dictionary<string, bool?> _savedD4rkPrefs;

        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            _savedD4rkPrefs = D4rkTestFixture.SaveAndClearPrefs();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            D4rkTestFixture.RestorePrefs(_savedD4rkPrefs);
            _savedD4rkPrefs = null;
            _scope.TearDown();
        }

        /// <summary>
        /// --- Falsifier 1: a view that groups or refuses differently
        /// from the build. Slots 0 and 2 are live-equal and merge.
        /// Slot 1 differs in a fallback-visible color and refuses. The
        /// view must show that one group with the same slots and that
        /// one refusal with the same cause as the build. ---
        /// </summary>
        [Test]
        public void ThePreviewShowsTheSameGroupsAsABuildOfTheSameAvatar()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewThreeSlotRoot(
                new GameObject("AMUSE merge preview build"));
            AmusePlatformFinishState state = null;
            try
            {
                var component = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var preview = MergePreview.Compute(
                    component, PlatformAlphaSamplingPolicy.DesktopTarget);

                Assert.That(preview.Errored, Is.False);
                Assert.That(preview.BannerSentence, Is.Null,
                    "the preview must run the analysis");
                Assert.That(preview.SlotCount, Is.EqualTo(3));
                Assert.That(preview.MergedSlotCount, Is.EqualTo(2));
                Assert.That(preview.Groups, Has.Count.EqualTo(1));
                Assert.That(
                    preview.Groups[0].Uses.Select(use => use.Slot),
                    Is.EqualTo(new[] { 0, 2 }));
                Assert.That(preview.Refusals, Has.Count.EqualTo(1));
                Assert.That(preview.Refusals[0].Refusal,
                    Is.EqualTo(MergeUseRefusal.FallbackValueDiffers));

                var context = AvatarProcessor.ProcessAvatar(
                    root,
                    MergeEndToEndTests.MergeEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.MergeSlotCount,
                    Is.EqualTo(preview.SlotCount));
                Assert.That(state.MergedUseCount,
                    Is.EqualTo(preview.MergedSlotCount));
                Assert.That(state.MergeGroups, Has.Count.EqualTo(1));
                Assert.That(state.MergeGroups[0].Mode,
                    Is.EqualTo(preview.Groups[0].Mode));
                Assert.That(state.MergeGroups[0].Stage,
                    Is.EqualTo(preview.Groups[0].Stage));
                Assert.That(
                    state.MergeGroups[0].Uses.Select(use => use.Slot),
                    Is.EqualTo(preview.Groups[0].Uses.Select(use => use.Slot)));
                Assert.That(state.MergeGroups[0].AddedBytes,
                    Is.EqualTo(preview.Groups[0].AddedBytes));
                Assert.That(state.MergeUseRefusals, Has.Count.EqualTo(1));
                Assert.That(state.MergeUseRefusals[0].SlotIndex,
                    Is.EqualTo(preview.Refusals[0].SlotIndex));
                Assert.That(state.MergeUseRefusals[0].Refusal,
                    Is.EqualTo(preview.Refusals[0].Refusal));
            }
            finally
            {
                DestroyGenerated(state);
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 2: a view that runs the merge write, or any
        /// step that builds a mesh, a material, a shader, a texture, a
        /// texture array or a clip, or that edits the scene avatar.
        /// The view must leave every count, every slot, the mesh and
        /// the saved scene clean. ---
        /// </summary>
        [Test]
        public void ThePreviewCreatesNoMaterialMeshOrShader()
        {
            var root = NewThreeSlotRoot(
                _scope.CreateSavedSceneRoot("AMUSE merge preview pure"));
            _scope.SaveOwnedScene();
            try
            {
                var component = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var slots = renderer.sharedMaterials;
                var dirtyCounts = DirtyCounts(component, renderer, mesh, slots);
                Assert.That(SceneManager.GetActiveScene().isDirty, Is.False,
                    "fixture precondition: the scene starts clean");
                var before = ObjectCounts();

                var preview = MergePreview.Compute(
                    component, PlatformAlphaSamplingPolicy.DesktopTarget);

                Assert.That(preview.Groups, Has.Count.EqualTo(1),
                    "fixture precondition: the preview must plan a group");
                Assert.That(ObjectCounts(), Is.EqualTo(before),
                    "the preview must create no object");
                Assert.That(renderer.sharedMaterials, Is.EqualTo(slots));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh,
                    Is.SameAs(mesh));
                Assert.That(mesh.subMeshCount, Is.EqualTo(3));
                Assert.That(
                    DirtyCounts(component, renderer, mesh, slots),
                    Is.EqualTo(dirtyCounts),
                    "the preview must mark no object dirty");
                Assert.That(SceneManager.GetActiveScene().isDirty,
                    Is.False,
                    "the preview must not mark the scene dirty");
            }
            finally
            {
                // The scope closes the owned scene without saving it,
                // which destroys the root. Destroying the root here
                // would only mark that scene dirty.
            }
        }

        // --- fixtures ------------------------------------------------------

        private static Dictionary<string, int> ObjectCounts()
        {
            return new Dictionary<string, int>
            {
                ["Mesh"] = Resources.FindObjectsOfTypeAll<Mesh>().Length,
                ["Material"] =
                    Resources.FindObjectsOfTypeAll<Material>().Length,
                ["Shader"] = Resources.FindObjectsOfTypeAll<Shader>().Length,
                ["Texture"] =
                    Resources.FindObjectsOfTypeAll<Texture>().Length,
                ["Texture2DArray"] =
                    Resources.FindObjectsOfTypeAll<Texture2DArray>().Length,
                ["AnimationClip"] =
                    Resources.FindObjectsOfTypeAll<AnimationClip>().Length,
            };
        }

        private static List<int> DirtyCounts(
            Object component, Object renderer, Object mesh, Material[] slots)
        {
            var counts = new List<int>
            {
                EditorUtility.GetDirtyCount(component),
                EditorUtility.GetDirtyCount(renderer),
                EditorUtility.GetDirtyCount(mesh),
            };
            counts.AddRange(slots.Select(EditorUtility.GetDirtyCount));
            return counts;
        }

        /// <summary>
        /// Makes <paramref name="root"/> an opted in root with merging
        /// on and one renderer of three lilToon 2.4.1 slots. Slots 0
        /// and 2 are live-equal. Slot 1 has another fallback-visible
        /// color.
        /// </summary>
        private GameObject NewThreeSlotRoot(GameObject root)
        {
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(component);
            serialized.FindProperty("_alphaSeparatorEnabled").boolValue = false;
            serialized.FindProperty("_materialMergingEnabled").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var child = new GameObject("body");
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh =
                _scope.Track(NewSplitQuadMesh());
            child.AddComponent<MeshRenderer>().sharedMaterials = new[]
            {
                NewLilToon("preview first", Color.white, 0f),
                NewLilToon("preview third", Color.red, 1f),
                NewLilToon("preview second", Color.white, 1f),
            };
            return root;
        }

        /// <summary>
        /// An opaque lilToon 2.4.1 material whose second main texture
        /// is off, so its angle is dead and two materials that differ
        /// only in it are live-equal.
        /// </summary>
        private Material NewLilToon(string name, Color color, float deadAngle)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            var material = _scope.Track(new Material(shader) { name = name });
            material.SetColor("_Color", color);
            material.SetFloat("_UseMain2ndTex", 0f);
            material.SetFloat("_Main2ndTexAngle", deadAngle);
            return material;
        }

        /// <summary>The unit quad as one triangle per submesh.</summary>
        private static Mesh NewSplitQuadMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.right + Vector3.up,
                },
                uv = new[]
                {
                    new Vector2(0f, 0f),
                    new Vector2(1f, 0f),
                    new Vector2(0f, 1f),
                    new Vector2(1f, 1f),
                },
            };
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
            mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            mesh.SetTriangles(new[] { 0, 3, 1 }, 2);
            return mesh;
        }

        private static void DestroyGenerated(AmusePlatformFinishState state)
        {
            if (state == null)
            {
                return;
            }

            foreach (var owned in state.AmuseOwnedObjects)
            {
                if (owned != null && !EditorUtility.IsPersistent(owned))
                {
                    Object.DestroyImmediate(owned);
                }
            }
        }
    }
}
