using System.Linq;
using Alrauna.Amuse.Editor.DryRun;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class JoinedMeshBuilderTests : JoinFixture
    {
        // --- Falsifier 4: bind-pose vertices cannot prove remapped skin indices and independent shapes. ---
        [Test]
        public void APosedSkinKeepsEachFrameWeightAndAllNeighborDeltas()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(true);
            Consent("\"_joinCompatibleRenderers\":true");
            Vector3[] Bake(SkinnedMeshRenderer r)
            {
                var result = scope.Track(new Mesh());
                r.BakeMesh(result);
                return result.vertices;
            }
            for (int i = 0; i < 2; ++i)
            {
                var source = sources[i];
                source.uv8 = source.uv.Select(p => p * (i + 2)).ToArray();
                foreach (int weight in new[] { 50, 100 })
                {
                    var delta = Enumerable.Repeat(Vector3.forward * (.01f * weight), source.vertexCount).ToArray();
                    source.AddBlendShapeFrame("Shape" + i, weight, delta, null, null);
                }
                ((SkinnedMeshRenderer)parts[i]).SetBlendShapeWeight(0, 20 + i * 40);
                bones[i].localRotation = Quaternion.Euler(20 * i, 40, 0);
            }
            var expected = parts.Cast<SkinnedMeshRenderer>().SelectMany(Bake).ToArray();
            Assert.That(expected, Is.Not.EqualTo(sources.SelectMany(s => s.vertices)));
            Build();
            var survivor = (SkinnedMeshRenderer)parts[0];
            Assert.That(survivor.sharedMesh.vertexCount, Is.EqualTo(8));
            Assert.That(survivor.sharedMesh.uv8, Is.EqualTo(sources.SelectMany(m => m.uv8)));
            Assert.That(survivor.GetBlendShapeWeight(1), Is.EqualTo(60));
            Assert.That(survivor.sharedMesh.GetBlendShapeFrameCount(0), Is.EqualTo(2));
            var actual = Bake(survivor);
            for (int i = 0; i < expected.Length; ++i) Assert.That(Vector3.Distance(actual[i], expected[i]), Is.LessThan(.00001f));
        }

        [Test]
        public void BaseVertexOffsetsAreAppliedOnceAndUnchangedSlotsSurvive()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true");
            sources[0].SetIndices(new[] { 0, 1, 2 }, MeshTopology.Triangles, 0, true, 1);
            sources[1].subMeshCount = 2;
            sources[1].SetTriangles(new[] { 0, 2, 1 }, 1);
            var other = scope.Track(new Material(originals[1]));
            other.SetColor("_Color", Color.blue);
            parts[1].sharedMaterials = new[] { originals[1], other };
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.EqualTo(1));
            Build();
            var output = parts[0].GetComponent<MeshFilter>().sharedMesh;
            Assert.That(output.GetIndices(0), Is.EqualTo(new[] { 1, 2, 3, 4, 5, 6, 5, 7, 6 }));
            Assert.That(output.GetIndices(1), Is.EqualTo(new[] { 4, 6, 5 }));
            Assert.That(parts[0].sharedMaterials[1], Is.SameAs(other));
        }
    }
}
