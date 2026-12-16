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
    /// concatenate the index ranges of each group, and, for stage 2,
    /// the material ID in UV0.zw with a split of every vertex that two
    /// IDs share. Spec section 6.8.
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
        /// a submesh, one that writes UV0.zw without IDs, and one that
        /// changes the source mesh.
        /// </summary>
        [Test]
        public void ConcatenationKeepsEveryTriangleInSubmeshOrder()
        {
            var source = Track(NewThreeSubmeshMesh());

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 2, 0 }, new[] { 1 }), null));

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
                "without IDs the builder must write no UV0.zw");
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
                source, Groups(new[] { 0, 1 }, new[] { 2 }), null));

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
                source, Groups(new[] { 0, 2 }, new[] { 1 }), null));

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
                    source, Groups(new[] { 0, 1 }), null),
                Throws.ArgumentException);
            Assert.That(
                () => MergeMeshBuilder.Build(
                    source, Groups(new[] { 0, 1 }, new[] { 1, 2 }), null),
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
                source, Groups(new[] { 0, 1 }, new[] { 2 }), null));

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
                    source, Groups(new[] { 0 }, new[] { 1, 2 }), null),
                Throws.ArgumentException);
        }

        // --- the ID write ----------------------------------------------------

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

        // --- Falsifier 3: an ID write on the source mesh. The source mesh keeps two UV0 components. ---
        [Test]
        public void TheIdIsWrittenOnlyOnTheClone()
        {
            var source = Track(NewThreeSubmeshMesh());
            var sourceUv = source.uv;

            var built = Track(MergeMeshBuilder.Build(
                source,
                Groups(new[] { 0, 1 }, new[] { 2 }),
                new[] { 0, 1, -1 }));

            Assert.That(
                built.GetVertexAttributeDimension(VertexAttribute.TexCoord0),
                Is.EqualTo(4));
            var uvs = Uv0Of(built);
            Assert.That(
                uvs.Select(uv => uv.z),
                Is.EqualTo(new[] { 0f, 0f, 0f, 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f }),
                "each vertex holds the ID of its submesh, and a vertex of a" +
                " submesh without an ID holds 0");
            Assert.That(uvs.Select(uv => uv.w), Has.All.EqualTo(0f));
            Assert.That(
                uvs.Select(uv => new Vector2(uv.x, uv.y)),
                Is.EqualTo(sourceUv),
                "UV0.xy stays as it was");
            Assert.That(built.vertexCount, Is.EqualTo(source.vertexCount),
                "no vertex is shared, so none is split");

            Assert.That(
                source.GetVertexAttributeDimension(VertexAttribute.TexCoord0),
                Is.EqualTo(2),
                "the source mesh keeps two UV0 components");
            Assert.That(source.uv, Is.EqualTo(sourceUv));
        }

        // --- Falsifier 4: a vertex shared by two IDs keeps one ID. A shared vertex is split, and each copy keeps the vertex's data. ---
        [Test]
        public void AVertexSharedByTwoSubmeshesIsSplitAndCounted()
        {
            var source = Track(NewSharedDiagonalQuad());
            var sourceVertices = source.vertices;

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0, 1 }), new[] { 0, 1 }));

            Assert.That(built.vertexCount, Is.EqualTo(6),
                "vertices 1 and 2 split, one copy each");
            Assert.That(built.subMeshCount, Is.EqualTo(1));
            var indices = built.GetIndices(0);
            Assert.That(indices.Take(3), Is.EqualTo(new[] { 0, 2, 1 }),
                "submesh 0 keeps the original vertices");
            Assert.That(indices.Skip(3), Is.EqualTo(new[] { 4, 3, 5 }),
                "submesh 1 draws the copies of vertices 2 and 1");

            var uvs = Uv0Of(built);
            Assert.That(
                uvs.Select(uv => uv.z),
                Is.EqualTo(new[] { 0f, 0f, 0f, 1f, 1f, 1f }));
            Assert.That(
                built.vertices,
                Is.EqualTo(sourceVertices.Concat(new[]
                {
                    sourceVertices[2], sourceVertices[1],
                })));
            Assert.That(
                new Vector2(uvs[4].x, uvs[4].y), Is.EqualTo(new Vector2(0f, 1f)));
            Assert.That(
                built.boneWeights.Select(weight => weight.boneIndex0),
                Is.EqualTo(new[] { 0, 1, 2, 3, 2, 1 }),
                "each copy keeps the bone weight of its vertex");
            Assert.That(built.bindposes, Is.EqualTo(source.bindposes));
            var deltas = new Vector3[built.vertexCount];
            built.GetBlendShapeFrameVertices(0, 0, deltas, null, null);
            Assert.That(
                deltas.Select(delta => delta.z),
                Is.EqualTo(new[] { 1f, 2f, 3f, 4f, 3f, 2f }),
                "each copy keeps the blend shape delta of its vertex");

            Assert.That(source.vertexCount, Is.EqualTo(4));
            Assert.That(source.GetIndices(1), Is.EqualTo(new[] { 2, 3, 1 }));
        }

        /// <summary>
        /// Catches a builder that splits a vertex two submeshes of one
        /// ID share, which wastes memory and breaks the planner's count.
        /// </summary>
        [Test]
        public void AVertexThatSubmeshesOfOneIdShareIsNotSplit()
        {
            var source = Track(NewSharedDiagonalQuad());

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0 }, new[] { 1 }), new[] { 3, 3 }));

            Assert.That(built.vertexCount, Is.EqualTo(4));
            Assert.That(Uv0Of(built).Select(uv => uv.z), Has.All.EqualTo(3f));
            Assert.That(built.indexFormat, Is.EqualTo(IndexFormat.UInt16));
        }

        // --- Falsifier 6: a split that pushes a 16-bit index mesh past 65535 vertices and keeps 16-bit indices, so the copy's index cannot be stored. ---
        [Test]
        public void ASplitPastTheSixteenBitLimitSwitchesTheCloneToThirtyTwoBitIndices()
        {
            const int vertexCount = 65535;
            var source = Track(new Mesh());
            source.SetVertices(Enumerable.Range(0, vertexCount)
                .Select(vertex => new Vector3(vertex % 7, vertex / 7 % 7, 0f))
                .ToList());
            source.SetUVs(0, Enumerable.Range(0, vertexCount)
                .Select(vertex => new Vector2(0.5f, 0.5f))
                .ToList());
            source.subMeshCount = 2;
            source.SetTriangles(new[] { 0, 1, 2 }, 0);
            source.SetTriangles(new[] { 2, 3, 4 }, 1);
            Assume.That(
                source.indexFormat, Is.EqualTo(IndexFormat.UInt16),
                "fixture precondition: the source has 16-bit indices");

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0, 1 }), new[] { 0, 1 }));

            Assert.That(built.vertexCount, Is.EqualTo(vertexCount + 1));
            Assert.That(built.indexFormat, Is.EqualTo(IndexFormat.UInt32));
            Assert.That(
                built.GetIndices(0),
                Is.EqualTo(new[] { 0, 1, 2, vertexCount, 3, 4 }),
                "submesh 1 draws the copy of vertex 2 at index 65535");
            Assert.That(source.indexFormat, Is.EqualTo(IndexFormat.UInt16));
            Assert.That(source.vertexCount, Is.EqualTo(vertexCount));
        }

        // --- Falsifier 5: a builder that overwrites data the mesh already holds in UV0.zw. ---
        [Test]
        public void AnIdWriteOnAFourComponentUv0Throws()
        {
            var source = Track(NewThreeSubmeshMesh());
            source.SetUVs(0, Enumerable.Range(0, source.vertexCount)
                .Select(vertex => new Vector4(0f, 0f, 0.5f, 0.5f))
                .ToList());

            Assert.That(
                () => MergeMeshBuilder.Build(
                    source,
                    Groups(new[] { 0, 1 }, new[] { 2 }),
                    new[] { 0, 1, -1 }),
                Throws.ArgumentException);
        }

        // --- Falsifier 7: a padding that writes zw = (0, 0), or that changes UV0.xy, the submeshes or the source. A missing component reads as (0, 1), so only that padding keeps the look of a material that reads UV0.zw. ---
        [Test]
        public void PaddingWritesZeroAndOneInUv0ZwOnTheCloneOnly()
        {
            var source = Track(NewThreeSubmeshMesh());
            var sourceUv = source.uv;
            var sourceIndices = Enumerable.Range(0, 3).Select(s => source.GetIndices(s)).ToArray();

            var built = Track(MergeMeshBuilder.Build(
                source, Groups(new[] { 0 }, new[] { 1 }, new[] { 2 }), null, padUv0: true));

            Assert.That(
                built.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(4));
            var uvs = Uv0Of(built);
            Assert.That(uvs.Select(uv => new Vector2(uv.z, uv.w)), Has.All.EqualTo(new Vector2(0f, 1f)));
            Assert.That(uvs.Select(uv => new Vector2(uv.x, uv.y)), Is.EqualTo(sourceUv));
            Assert.That(
                Enumerable.Range(0, 3).Select(s => built.GetIndices(s)), Is.EqualTo(sourceIndices));
            Assert.That(
                source.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(2));
            Assert.That(
                () => MergeMeshBuilder.Build(
                    source, Groups(new[] { 0, 1 }, new[] { 2 }), new[] { 0, 1, -1 }, padUv0: true),
                Throws.ArgumentException,
                "a clone carries IDs or padding, never both");
        }
    }
}
