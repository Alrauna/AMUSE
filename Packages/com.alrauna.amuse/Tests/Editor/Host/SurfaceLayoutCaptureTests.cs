using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Build;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using static Alrauna.Amuse.Tests.Editor.Build.MergeDaoIntegrationTests;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class SurfaceLayoutCaptureTests
    {
        private GameObject root;
        private GatedObjects scope;
        private Material once, twice;
        private SkinnedMeshRenderer fabric;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Fabric");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            scope = new GatedObjects();
            once = NewHiddenFallbackLilToon(scope, "One", Color.white);
            once.mainTexture = scope.Track(new Texture2D(4, 4));
            twice = scope.Track(new Material(once));
            twice.mainTextureScale = new Vector2(2, 1);
            fabric = AddSkinnedHalf(scope, root, "Pattern", false, 2, once, twice);
            var mesh = fabric.sharedMesh;
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.right, Vector3.up, Vector3.one };
            mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.right, Vector2.right, Vector2.up, Vector2.one };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            scope.Release();
        }

        private SurfaceLayout Plan(params Object[] protect)
        {
            var bindings = PreviewAnimatorBindings.Instance;
            var captured = SurfaceLayoutCapture.Read(root, CommittedControllerGraph.Enumerate(root, bindings), bindings, protect);
            return SurfaceLayoutPlanner.Choose(captured.Uses, null, captured.Uses.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnimatedTransformAndClipSwapPinOnlyTheWrittenRenderer(bool swap)
        {
            var temp = new Alrauna.Amuse.Tests.Editor.Shared.TestTransientScope("Assets/AmuseTests_CompilerWriter");
            try
            {
                temp.EnsureTempFolder();
                var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(
                    "Assets/AmuseTests_CompilerWriter/Weave.controller");
                var clip = scope.Track(new AnimationClip());
                if (swap)
                    UnityEditor.AnimationUtility.SetObjectReferenceCurve(clip,
                        UnityEditor.EditorCurveBinding.PPtrCurve("Pattern", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[1]"),
                        new[] { new UnityEditor.ObjectReferenceKeyframe { value = once } });
                else clip.SetCurve("Pattern", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x", AnimationCurve.Linear(0, 1, 1, 2));
                controller.AddMotion(clip);
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                AddSkinnedHalf(scope, root, "Sibling", true, 2, once, once);
                var result = Plan();
                Assert.That(result.Removed, Is.EqualTo(1));
                Assert.That(result.Groups[0].Slots.Count, Is.EqualTo(1));
                Assert.That(result.Groups[2].Slots.Count, Is.EqualTo(2));
            }
            finally { temp.TearDown(); }
        }

        [Test]
        public void UnsupportedShaderAndSharedMeshCannotAuthorizeSiblingRewrites()
        {
            var sibling = AddSkinnedHalf(scope, root, "Other", true, 2, once, once);
            Assert.That(Plan().Removed, Is.EqualTo(2));
            sibling.sharedMesh = fabric.sharedMesh;
            Assert.That(Plan().Removed, Is.Zero);
            Object.DestroyImmediate(sibling.gameObject);
            var wrong = scope.Track(new Material(Shader.Find("Unlit/Texture")) { name = "lilToon" });
            AddSkinnedHalf(scope, root, "Other", true, 2, wrong, wrong);
            Assert.That(Plan().Removed, Is.EqualTo(1));
            Assert.That(Plan().Groups[0].Slots.Count, Is.EqualTo(2));
        }

        [Test]
        public void OnlyMainTransformMayDifferAndIdentityKeepsTheOriginalTexture()
        {
            Assert.That(Plan().Removed, Is.EqualTo(1));
            twice.mainTextureOffset = new Vector2(0.25f, 0);
            Assert.That(Plan().Groups[0].Mappings[1].Value.Offset.x, Is.EqualTo(0.25f));
            twice.mainTexture = scope.Track(new Texture2D(4, 4));
            Assert.That(Plan().Removed, Is.Zero);
            twice.mainTexture = once.mainTexture;
            once.SetFloat("_UseAudioLink", 1);
            twice.SetFloat("_UseAudioLink", 1);
            Assert.That(Plan().Removed, Is.Zero);
            fabric.sharedMaterials = new[] { once, once };
            Assert.That(Plan().Removed, Is.EqualTo(1), "exact reuse reads the original coordinates");
        }

        [Test]
        public void MissingCoordinatesSharedCornersAndIndexedBlocksPreventChanges()
        {
            var mesh = fabric.sharedMesh;
            Assert.That(Plan().Removed, Is.EqualTo(1));
            mesh.SetTriangles(new[] { 2, 1, 5 }, 1);
            Assert.That(Plan().Removed, Is.Zero);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", Color.red);
            fabric.SetPropertyBlock(block, 1);
            Assert.That(Plan().Removed, Is.Zero);
            fabric.SetPropertyBlock(null, 1);
            Assert.That(Plan().Removed, Is.EqualTo(1));
            mesh.uv = Array.Empty<Vector2>();
            Assert.That(Plan().Removed, Is.Zero);
        }

        [Test]
        public void ProtectedBranchReachesOtherTextureUsersButNotIndependentFabric()
        {
            var trim = AddSkinnedHalf(scope, root, "Trim", true, 1, scope.Track(new Material(once)));
            var independent = NewHiddenFallbackLilToon(scope, "Separate", Color.red);
            AddSkinnedHalf(scope, root, "Separate", true, 2, independent, independent);
            Assert.That(Plan().Removed, Is.EqualTo(2));
            Assert.That(Plan(trim.gameObject).Removed, Is.EqualTo(1));
            Assert.That(Plan(once.mainTexture).Removed, Is.EqualTo(1));
            Assert.That(Plan(new Object[] { null }).Removed, Is.Zero);
        }
        [TestCase(0,1)]
        [TestCase(2,0)]
        public void OnlyASwapWhoseIndexCouldMoveBlocksAnIndependentCollapse(int slot,int expected)
        {
            var temp = new Alrauna.Amuse.Tests.Editor.Shared.TestTransientScope("Assets/AmuseTests_UnmovedWriter");
            try
            {
                temp.EnsureTempFolder();
                var controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(
                    "Assets/AmuseTests_UnmovedWriter/Controller.controller");
                var clip = scope.Track(new AnimationClip());
                fabric.sharedMesh.subMeshCount = 3;
                fabric.sharedMesh.SetTriangles(new[] { 3,4,5 },2);
                fabric.sharedMaterials = new[] { once,once,once };
                Assert.That(Plan().Removed,Is.EqualTo(2));
                UnityEditor.AnimationUtility.SetObjectReferenceCurve(clip,
                    UnityEditor.EditorCurveBinding.PPtrCurve("Pattern",typeof(SkinnedMeshRenderer),$"m_Materials.Array.data[{slot}]"),
                    new[] { new UnityEditor.ObjectReferenceKeyframe { value = twice } });
                controller.AddMotion(clip);
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                var plan = Plan();
                Assert.That(plan.Removed,Is.EqualTo(expected));
                Assert.That(plan.Groups[slot].Slots,Is.EqualTo(new[] { slot }));
            }
            finally { temp.TearDown(); }
        }
    }
}
