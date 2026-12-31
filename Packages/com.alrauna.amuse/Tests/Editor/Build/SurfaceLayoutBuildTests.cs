using System;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using static Alrauna.Amuse.Tests.Editor.Build.MergeDaoIntegrationTests;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class SurfaceLayoutBuildTests
    {
        private GameObject root;
        private GatedObjects scope;
        private AmuseAvatarCompiler compiler;
        private MeshRenderer fabric;
        private Mesh source;
        private Material first, second;

        [SetUp]
        public void Setup()
        {
            scope = new GatedObjects();
            root = new GameObject("Fabric");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            compiler = root.AddComponent<AmuseAvatarCompiler>();
            first = NewHiddenFallbackLilToon(scope, "One", Color.white);
            first.mainTexture = scope.Track(new Texture2D(16, 16));
            second = scope.Track(new Material(first));
            second.mainTextureScale = new Vector2(2, 1);
            source = scope.Track(new Mesh());
            source.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.right, Vector3.up, Vector3.one };
            source.SetUVs(0, source.vertices.Select(v => new Vector4(v.x, v.y, 7, 9)).ToArray());
            source.subMeshCount = 2;
            source.SetTriangles(new[] { 0, 1, 2 }, 0);
            source.SetTriangles(new[] { 3, 4, 5 }, 1);
            fabric = new GameObject("Piece").AddComponent<MeshRenderer>();
            fabric.transform.SetParent(root.transform, false);
            fabric.gameObject.AddComponent<MeshFilter>().sharedMesh = source;
            fabric.sharedMaterials = new[] { first, second };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(root);
            scope.Release();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ChangedInputRejectsPreparedMeshBeforeAnyPublication(bool changeTexture)
        {
            var bindings = PreviewAnimatorBindings.Instance;
            var input = SurfaceLayoutBuild.Capture(compiler, bindings);
            var plan = SurfaceLayoutPlanner.Choose(input.Uses, null, 2);
            Assert.That(plan.Removed, Is.EqualTo(1));
            if (changeTexture) second.mainTexture = scope.Track(new Texture2D(16, 16));
            else source.vertices = source.vertices.Select(v => v * 2).ToArray();
            Assert.Throws<InvalidOperationException>(() => SurfaceLayoutBuild.Validate(compiler, bindings, input));
            Assert.That(fabric.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(source));
            Assert.That(fabric.sharedMaterials, Is.EqualTo(new[] { first, second }));
        }

        [Test]
        public void AffineWriterKeepsHigherComponentsAndOriginalVertexOrder()
        {
            var input = SurfaceLayoutBuild.Capture(compiler, PreviewAnimatorBindings.Instance);
            var plan = SurfaceLayoutPlanner.Choose(input.Uses, null, 2);
            var mesh = scope.Track(SurfaceLayoutBuild.PrepareMesh(source, plan.Groups));
            Assert.That(mesh.vertices, Is.EqualTo(source.vertices));
            Assert.That(mesh.subMeshCount, Is.EqualTo(1));
            Assert.That(mesh.GetIndices(0), Is.EqualTo(new[] { 0, 1, 2, 3, 4, 5 }));
            var uv = new System.Collections.Generic.List<Vector4>();
            mesh.GetUVs(0, uv);
            Assert.That(uv[2], Is.EqualTo(new Vector4(1, 0, 7, 9)));
            Assert.That(uv[3], Is.EqualTo(new Vector4(2, 0, 7, 9)));
            Assert.That(source.uv[3], Is.EqualTo(Vector2.right));
        }
    }
}
