using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using System.Linq;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerBenchmarkTests
    {
        [Test]
        public void ACurrentMeasuredLayoutOffersAnExplicitLocalBenchmark()
        {
            var option = new CompilerArm { Layout = "test", Stats = new CompilerSdkStats { Slots = 1, Rank = "Good" } };
            var comparison = new CompilerComparisonResult { Control = new CompilerArm { Stats = new CompilerSdkStats { Slots = 2, Rank = "Good" } }, Options = new[] { option }, Verdict = "No improvement over the existing stack." };
            comparison.Choose();
            Assert.That(comparison.Selected, Is.SameAs(option));
            option.Slower = true;
            comparison.Choose();
            Assert.That(comparison.Selected, Is.SameAs(comparison.Control));
            Assert.That(option.Decision, Does.Contain("slowdown"));
            Assert.That(AmuseAvatarCompilerEditor.DescribeResult(comparison), Does.Contain("Benchmark this layout"));
        }
        [Test]
        public void OnlyRepeatedSeparationBeyondControlNoiseIsDirectional()
        {
            var weak = new[] { .2,.1,.3 };
            var slower = new[] { .45,.8,.9 };
            var faster = slower.Select(n => -n).ToArray();
            var noise = new[] { .1,-.3,.05 };
            Assert.That(CompilerBenchmark.Direction(weak,slower,noise), Is.Zero);
            Assert.That(CompilerBenchmark.Direction(slower,faster,noise), Is.Zero);
            Assert.That(CompilerBenchmark.Direction(slower,slower,noise), Is.EqualTo(1));
            Assert.That(CompilerBenchmark.Direction(faster,faster,noise), Is.EqualTo(-1));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ClosingMidBlockOrAfterPairedRenderingReleasesBothScenes(bool cancel)
        {
            var original = SceneManager.GetActiveScene();
            int count = SceneManager.sceneCount;
            var pair = new CompilerBenchmark(new CompilerArm(),64,128,2,2);
            var material = new Material(Shader.Find("Unlit/Color")) { color = Color.red };
            try
            {
                foreach (var lease in pair.Builds)
                {
                    lease.Open(true);
                    lease.Root = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    lease.Root.GetComponent<Renderer>().sharedMaterial = material;
                }
                SceneManager.SetActiveScene(original);
                var previous = CompilerBuildCopy.Output(pair.Builds[0].Root);
                material.color = Color.green;
                Assert.That(previous.FirstDifference(CompilerBuildCopy.Output(pair.Builds[0].Root)), Is.EqualTo("materials"));
                Assert.That(pair.Advance(out _), Is.True);
                if (!cancel)
                {
                    int n = 0;
                    while (pair.Advance(out _)) Assert.That(++n, Is.LessThan(100));
                    Assert.That(pair.Summary, Does.Contain("64px").And.Contain("128px").And.Contain("Synchronized wall"));
                }
            }
            finally
            {
                SceneManager.SetActiveScene(original);
                pair.Dispose();
                Object.DestroyImmediate(material);
            }
            Assert.That(SceneManager.sceneCount, Is.EqualTo(count));
            Assert.That(SceneManager.GetActiveScene(), Is.EqualTo(original));
            Assert.That(pair.Builds.All(b => !b.Root && !b.Scene.IsValid() && !AssetDatabase.IsValidFolder(b.Folder)),Is.True);
        }

        [Test]
        public void IdenticalValuesDoNotHideChangedMaterialSharing()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var a = new Material(Shader.Find("Unlit/Color"));
            var b = new Material(a);
            try
            {
                var renderer = go.GetComponent<Renderer>();
                renderer.sharedMaterials = new[] { a,a };
                var before = CompilerBuildCopy.Output(go);
                renderer.sharedMaterials = new[] { a,b };
                Assert.That(CompilerBuildCopy.Output(go), Is.Not.EqualTo(before));
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(a); Object.DestroyImmediate(b); }
        }
        [Test]
        public void ExtraShaderWorkNeedsCurrentCompletePairedTimingEvenWithFewerSlots()
        {
            var candidate = new CompilerArm { Layout = "shader", RequiresBenchmark = true,
                Stats = new CompilerSdkStats { Slots = 1, Rank = "Good" } };
            var result = new CompilerComparisonResult { Control = new CompilerArm {
                Stats = new CompilerSdkStats { Slots = 2, Rank = "Good" } }, Options = new[] { candidate } };
            foreach (var timing in new[] { RenderCheck.NotRun, RenderCheck.Partial, RenderCheck.Slower, RenderCheck.NoSlowdown })
            {
                candidate.Timing = timing;
                result.Choose();
                Assert.That(result.Selected == candidate, Is.EqualTo(timing == RenderCheck.NoSlowdown));
            }
        }
        [Test]
        public void PartSelectorChangeInvalidatesTheFinalOutputEvenWithTheSameSlotTotal()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var renderer = go.GetComponent<MeshRenderer>();
            var mesh = Object.Instantiate(go.GetComponent<MeshFilter>().sharedMesh);
            try
            {
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var uv = mesh.uv.Select(v => new Vector3(v.x,v.y,1)).ToList();
                mesh.SetUVs(0,uv);
                var guard = new CompilerTargetCheck.PartMapping(renderer.sharedMaterial);
                guard.Record(mesh,0);
                Assert.That(guard.Matches(go),Is.True);
                mesh.SetUVs(0,uv.Select(v => new Vector3(v.x,v.y,2)).ToList());
                Assert.That(guard.Matches(go),Is.False);
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(mesh); }
        }
    }
}
