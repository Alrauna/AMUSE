using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The within-renderer mesh write: one cloned mesh whose submeshes
    /// concatenate the index ranges without modifying any vertex data.
    /// </summary>
    public sealed class MergeMeshBuilderTests
    {
        private readonly TestTransientScope _scope = new TestTransientScope();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        private T Track<T>(T obj) where T : Object
        {
            return _scope.Track(obj);
        }

        /// <summary>
        /// Four vertices per submesh, two triangles each. Submesh 2 is
        /// authored with a base vertex, so its stored indices are
        /// local.
        /// </summary>
        private static Mesh NewThreeSubmeshMesh()
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            for (var quad = 0; quad < 3; quad++)
            {
                vertices.Add(new Vector3(quad, 0f, 0f));
                vertices.Add(new Vector3(quad + 1f, 0f, 0f));
                vertices.Add(new Vector3(quad, 1f, 0f));
                vertices.Add(new Vector3(quad + 1f, 1f, 0f));
                uv.Add(new Vector2(0f, 0f));
                uv.Add(new Vector2(1f, 0f));
                uv.Add(new Vector2(0f, 1f));
                uv.Add(new Vector2(1f, 1f));
            }

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            mesh.SetTriangles(new[] { 4, 6, 5, 6, 7, 5 }, 1);
            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 2, true, 8);
            return mesh;
        }

        private static IReadOnlyList<IReadOnlyList<int>> Groups(
            params int[][] groups)
        {
            return groups.Select(group => (IReadOnlyList<int>)group).ToList();
        }

        /// <summary>
        /// Catches a builder that concatenates in group list order
        /// instead of submesh order, one that drops the base vertex of
        /// a submesh, one that widens UV0, and one that
        /// changes the source mesh.
        /// </summary>
        [Test]
        public void ConcatenationKeepsEveryTriangleInSubmeshOrder()
        {
            var source = Track(NewThreeSubmeshMesh());

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 2, 0 }, new[] { 1 })));

            Assert.That(built, Is.Not.SameAs(source));
            Assert.That(built.subMeshCount, Is.EqualTo(2));
            Assert.That(
                built.GetIndices(0),
                Is.EqualTo(new[] { 0, 2, 1, 2, 3, 1, 8, 10, 9, 10, 11, 9 }));
            Assert.That(
                built.GetIndices(1), Is.EqualTo(new[] { 4, 6, 5, 6, 7, 5 }));
            Assert.That(built.GetTopology(0), Is.EqualTo(MeshTopology.Triangles));
            Assert.That(
                built.GetVertexAttributeDimension(VertexAttribute.TexCoord0),
                Is.EqualTo(2),
                "the builder must not widen UV0");
            Assert.That(built.vertexCount, Is.EqualTo(source.vertexCount));

            Assert.That(source.subMeshCount, Is.EqualTo(3));
            Assert.That(
                source.GetIndices(2),
                Is.EqualTo(new[] { 8, 10, 9, 10, 11, 9 }),
                "the source mesh must stay unchanged");
        }

        /// <summary>
        /// Catches a builder that rebuilds the mesh from positions and
        /// triangles alone, and so drops the skinning and the blend
        /// shapes.
        /// </summary>
        [Test]
        public void BlendShapesBonesAndBindPosesSurviveTheClone()
        {
            var source = Track(NewThreeSubmeshMesh());
            var weights = new BoneWeight[source.vertexCount];
            for (var vertex = 0; vertex < weights.Length; vertex++)
            {
                weights[vertex] = new BoneWeight
                {
                    boneIndex0 = vertex % 2,
                    weight0 = 0.75f,
                    boneIndex1 = 1 - (vertex % 2),
                    weight1 = 0.25f,
                };
            }

            source.boneWeights = weights;
            source.bindposes = new[]
            {
                Matrix4x4.identity,
                Matrix4x4.Translate(new Vector3(0f, 2f, 0f)),
            };
            var deltas = Enumerable.Range(0, source.vertexCount)
                .Select(vertex => new Vector3(0f, 0f, vertex * 0.1f))
                .ToArray();
            source.AddBlendShapeFrame("Smile", 100f, deltas, null, null);

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0, 1 }, new[] { 2 })));

            Assert.That(built.bindposes, Is.EqualTo(source.bindposes));
            Assert.That(built.boneWeights, Is.EqualTo(source.boneWeights));
            Assert.That(built.blendShapeCount, Is.EqualTo(1));
            Assert.That(built.GetBlendShapeName(0), Is.EqualTo("Smile"));
            var builtDeltas = new Vector3[built.vertexCount];
            built.GetBlendShapeFrameVertices(0, 0, builtDeltas, null, null);
            Assert.That(builtDeltas, Is.EqualTo(deltas));
            Assert.That(built.vertices, Is.EqualTo(source.vertices));
            Assert.That(built.uv, Is.EqualTo(source.uv));
        }

        /// <summary>
        /// Catches a merged submesh that keeps the bounds of its first
        /// member only, which would cull the other members too early.
        /// </summary>
        [Test]
        public void AMergedSubmeshBoundsEnclosesEveryMember()
        {
            var source = Track(NewThreeSubmeshMesh());

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0, 2 }, new[] { 1 })));

            var bounds = built.GetSubMesh(0).bounds;
            Assert.That(bounds.min.x, Is.EqualTo(0f).Within(1e-5f));
            Assert.That(bounds.max.x, Is.EqualTo(3f).Within(1e-5f));
            Assert.That(built.bounds, Is.EqualTo(source.bounds));
        }

        // --- Falsifier 1: a builder that drops a submesh the groups do not name, or draws one twice. ---
        [Test]
        public void GroupsThatMissOrRepeatASubmeshThrow()
        {
            var source = Track(NewThreeSubmeshMesh());

            Assert.That(
                () => MergeMeshBuilder.Build(
                    source, Groups(new[] { 0, 1 })),
                Throws.ArgumentException);
            Assert.That(
                () => MergeMeshBuilder.Build(
                    source, Groups(new[] { 0, 1 }, new[] { 1, 2 })),
                Throws.ArgumentException);
        }

        /// <summary>
        /// Submeshes 0 and 1 draw triangles. Submesh 2 draws a line
        /// strip of four vertices.
        /// </summary>
        private static Mesh NewMeshWithALinesSubmesh()
        {
            var mesh = NewThreeSubmeshMesh();
            mesh.SetIndices(
                new[] { 8, 9, 10, 11 }, MeshTopology.LineStrip, 2);
            return mesh;
        }

        // --- Falsifier 2: a builder that requires triangles of every source submesh, so a lines submesh that no group joins throws and blocks the build. ---
        [Test]
        public void ASubmeshThatNoGroupJoinsKeepsItsTopologyAndItsIndices()
        {
            var source = Track(NewMeshWithALinesSubmesh());

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0, 1 }, new[] { 2 })));

            Assert.That(built.subMeshCount, Is.EqualTo(2));
            Assert.That(
                built.GetTopology(0), Is.EqualTo(MeshTopology.Triangles));
            Assert.That(
                built.GetIndices(0),
                Is.EqualTo(new[] { 0, 2, 1, 2, 3, 1, 4, 6, 5, 6, 7, 5 }));
            Assert.That(
                built.GetTopology(1), Is.EqualTo(MeshTopology.LineStrip));
            Assert.That(built.GetIndices(1), Is.EqualTo(new[] { 8, 9, 10, 11 }));
        }

        /// <summary>
        /// Catches a builder that concatenates a lines submesh into a
        /// triangle group, which would read its indices as triangles.
        /// The planner never forms such a group, so the builder throws.
        /// </summary>
        [Test]
        public void AGroupOfTwoThatHoldsALinesSubmeshThrows()
        {
            var source = Track(NewMeshWithALinesSubmesh());

            Assert.That(
                () => MergeMeshBuilder.Build(
                    source, Groups(new[] { 0 }, new[] { 1, 2 })),
                Throws.ArgumentException);
        }

        private static List<Vector4> Uv0Of(Mesh mesh)
        {
            var uvs = new List<Vector4>();
            mesh.GetUVs(0, uvs);
            return uvs;
        }

        /// <summary>
        /// The unit quad as two triangles in two submeshes. Vertices 1
        /// and 2 lie on the diagonal, so both submeshes draw them.
        /// Every vertex carries a bone weight and a blend shape delta of
        /// its own.
        /// </summary>
        private static Mesh NewSharedDiagonalQuad()
        {
            var mesh = new Mesh();
            mesh.SetVertices(new List<Vector3>
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
                Vector3.right + Vector3.up,
            });
            mesh.SetUVs(0, new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            });
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
            mesh.SetTriangles(new[] { 2, 3, 1 }, 1);
            mesh.boneWeights = Enumerable.Range(0, 4)
                .Select(vertex => new BoneWeight
                {
                    boneIndex0 = vertex,
                    weight0 = 1f,
                })
                .ToArray();
            mesh.bindposes = Enumerable.Repeat(Matrix4x4.identity, 4).ToArray();
            mesh.AddBlendShapeFrame(
                "Lift",
                100f,
                Enumerable.Range(0, 4)
                    .Select(vertex => new Vector3(0f, 0f, vertex + 1f))
                    .ToArray(),
                null,
                null);
            return mesh;
        }

        [Test]
        public void JoiningSubmeshesPreservesSharedVerticesAndAuthoredUvComponents()
        {
            var source = Track(NewSharedDiagonalQuad());
            var authored = new List<Vector4>
            {
                new Vector4(0f, 0f, 0.2f, -1f),
                new Vector4(1f, 0f, 0.3f, -2f),
                new Vector4(0f, 1f, 0.4f, -3f),
                new Vector4(1f, 1f, 0.5f, -4f),
            };
            source.SetUVs(0, authored);

            var built = Track(MergeMeshBuilder.Build(source, Groups(new[] { 0, 1 })));

            Assert.That(built.vertexCount, Is.EqualTo(4));
            Assert.That(built.GetIndices(0), Is.EqualTo(new[] { 0, 2, 1, 2, 3, 1 }));
            Assert.That(built.indexFormat, Is.EqualTo(IndexFormat.UInt16));
            Assert.That(Uv0Of(built), Is.EqualTo(authored));
            Assert.That(Uv0Of(source), Is.EqualTo(authored));
            Assert.That(source.GetIndices(1), Is.EqualTo(new[] { 2, 3, 1 }));
            Assert.That(built.boneWeights.Select(weight => weight.boneIndex0),
                Is.EqualTo(new[] { 0, 1, 2, 3 }));
            var deltas = new Vector3[built.vertexCount];
            built.GetBlendShapeFrameVertices(0, 0, deltas, null, null);
            Assert.That(deltas.Select(delta => delta.z), Is.EqualTo(new[] { 1f, 2f, 3f, 4f }));
        }
    }
}
