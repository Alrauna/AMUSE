using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerInventoryTests
    {
        [Test]
        public void HiddenDrawsAndLostStreamingAreNotFree()
        {
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Views");
            const string folder = "Assets/AmuseTests_CostStream";
            var scene = new Alrauna.Amuse.Tests.Editor.Shared.TestTransientScope(folder);
            try
            {
                scene.EnsureTempFolder();
                var map = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
                using var so = new SerializedObject(map);
                so.FindProperty("m_StreamingMipmaps").boolValue = true;
                so.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(map, folder + "/Map.asset");
                var a = scope.Track(new Material(Shader.Find("Unlit/Texture")) { mainTexture = map });
                var skin = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Cloth", false, 1, a, a);
                skin.gameObject.SetActive(false);
                var before = CompilerInventory.Capture(root);
                Assert.That(before.Totals[(int)Metric.Submissions], Is.Zero);
                Assert.That(before.Totals[(int)Metric.AllSubmissions], Is.EqualTo(2));
                Assert.That(before.Totals[(int)Metric.AllTriangles], Is.EqualTo(4));
                Assert.That(before.StreamingBytes, Is.EqualTo(340));
                var same = CompilerInventory.Difference(before, CompilerInventory.Capture(root));
                Assert.That(same.Known & CompilerCost.Bit(Metric.Exposure), Is.Not.Zero);
                var bounds = skin.localBounds;
                skin.localBounds = new Bounds(bounds.center,bounds.size + Vector3.one);
                var larger = CompilerInventory.Difference(before,CompilerInventory.Capture(root));
                Assert.That(larger.Known & CompilerCost.Bit(Metric.Exposure), Is.Zero, "Same image, different demand bounds.");
                skin.localBounds = bounds;
                a.mainTextureScale = Vector2.one * 3;
                var denser = CompilerInventory.Difference(before,CompilerInventory.Capture(root));
                Assert.That(denser.Known & CompilerCost.Bit(Metric.Exposure), Is.Zero, "Same image, different UV density.");
                a.mainTextureScale = Vector2.one;
                a.mainTexture = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, true));
                var changed = CompilerInventory.Difference(before, CompilerInventory.Capture(root));
                Assert.That(changed[Metric.Textures], Is.Zero);
                Assert.That(changed[Metric.Resident], Is.EqualTo(340));
                Assert.That(changed.Known & CompilerCost.Bit(Metric.Exposure), Is.Zero);
            }
            finally { Object.DestroyImmediate(root); scope.Release(); scene.TearDown(); }
        }

        [Test]
        public void AClipOnlyTextureAddsStorageButSharedKeysDoNot()
        {
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Cost");
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var a = scope.Track(new Material(Shader.Find("Unlit/Texture")));
                a.mainTexture = scope.Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));
                var b = scope.Track(new Material(a) { mainTexture = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, false)) });
                var skin = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Cloth", false, 1, a);
                var child = new GameObject("Effects");
                child.transform.SetParent(root.transform, false);
                child.AddComponent<ParticleSystem>();
                child.GetComponent<ParticleSystemRenderer>().sharedMaterial = a;
                var animator = child.AddComponent<Animator>();
                var controller = scope.Track(new AnimatorController());
                controller.AddLayer("Driver");
                var clip = scope.Track(new AnimationClip());
                var binding = EditorCurveBinding.PPtrCurve("", typeof(ParticleSystemRenderer), "m_Materials.Array.data[0]");
                void Swap(Material m) => AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] {
                    new ObjectReferenceKeyframe { time = 0, value = a }, new ObjectReferenceKeyframe { time = 1, value = m } });
                Swap(b);
                controller.AddMotion(clip);
                animator.runtimeAnimatorController = controller;
                Assert.That(controller.animationClips, Does.Contain(clip));
                var result = CompilerSdkStats.Measure(root);
                Assert.That(result.TextureBytes, Is.EqualTo(320));
                Assert.That(result.BindingCount, Is.Positive);
                var unchanged = CompilerInventory.Difference(result, CompilerSdkStats.Measure(root));
                Assert.That(unchanged[Metric.Mesh], Is.Zero);
                Swap(a);
                Assert.That(CompilerSdkStats.Measure(root).TextureBytes, Is.EqualTo(64));
            }
            finally { Object.DestroyImmediate(root); scope.Release(); }
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ShapePayloadCountsChangedVerticesOncePerFrameAndMesh(bool wide)
        {
            var root = new GameObject("Shape");
            var mesh = new Mesh { indexFormat = wide ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            try
            {
                mesh.vertices = new[] { Vector3.zero,Vector3.right,Vector3.up };
                mesh.normals = new[] { Vector3.forward,Vector3.forward,Vector3.forward };
                mesh.tangents = new[] { Vector4.one,Vector4.one,Vector4.one };
                mesh.triangles = new[] { 0,1,2 };
                root.AddComponent<SkinnedMeshRenderer>().sharedMesh = mesh;
                root.AddComponent<MeshCollider>().sharedMesh = mesh;
                var initial = CompilerInventory.Capture(root).MeshBytes;
                Assert.That(initial, Is.EqualTo(3 * (40 + (wide ? 4 : 2))));
                var zero = new Vector3[3];
                var one = new[] { Vector3.zero,Vector3.zero,Vector3.up };
                mesh.AddBlendShapeFrame("One",25,zero,zero,zero);
                mesh.AddBlendShapeFrame("One",50,zero,one,zero);
                mesh.AddBlendShapeFrame("One",75,zero,zero,one);
                mesh.AddBlendShapeFrame("One",100,one,one,one);
                mesh.AddBlendShapeFrame("Small",100,new[] { 1e-7f * Vector3.up,Vector3.zero,Vector3.zero },zero,zero);
                var stored = new Vector3[3];
                mesh.GetBlendShapeFrameVertices(1,0,stored,null,null);
                // Unity can discard tiny input deltas while adding a frame. Count exactly what survived.
                long expected = stored[0].y == 0 ? 120 : 160;
                var stats = CompilerInventory.Capture(root);
                Assert.That(stats.MeshBytes - initial, Is.EqualTo(expected));
                Assert.That(stats.DenseShapeBound, Is.EqualTo(5 * 3 * 36));
                mesh.UploadMeshData(true);
                var partial = CompilerInventory.Capture(root);
                Assert.That(partial.MeshBytes, Is.EqualTo(initial));
                Assert.That(partial.Known & CompilerCost.Bit(Metric.Mesh), Is.Zero);
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(mesh); }
        }
        [Test]
        public void SavedOnlyTexturesAreRetainedButNotBindingChanges()
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var material = new Material(Shader.Find("Unlit/Texture"));
            var image = new Texture2D(8,8,TextureFormat.RGBA32,false);
            try
            {
                root.GetComponent<Renderer>().sharedMaterial = material;
                using var so = new SerializedObject(material);
                var entries = so.FindProperty("m_SavedProperties.m_TexEnvs");
                entries.arraySize++;
                var extra = entries.GetArrayElementAtIndex(entries.arraySize - 1);
                extra.FindPropertyRelative("first").stringValue = "_OldImage";
                extra.FindPropertyRelative("second.m_Texture").objectReferenceValue = image;
                so.ApplyModifiedPropertiesWithoutUndo();
                var before = CompilerInventory.Capture(root);
                Assert.That(before.TextureBytes, Is.EqualTo(256));
                Assert.That(before.SavedTextureAssignments, Is.EqualTo(1));
                Assert.That(before.DeclaredTextureBindings, Is.Zero);
                Assert.That(before.Gaps.HasFlag(MeasurementGap.TextureBindingsChanged), Is.False);
                material.mainTexture = image;
                var after = CompilerInventory.Capture(root);
                Assert.That(after.TextureBytes, Is.EqualTo(256));
                Assert.That(CompilerInventory.Difference(before,after)[Metric.Textures], Is.Zero);
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(material); Object.DestroyImmediate(image); }
        }
        [Test]
        public void ForwardColorDoesNotAlwaysRenderShadowAddAndMetaPasses()
        {
            var root = GameObject.CreatePrimitive(PrimitiveType.Quad);
            var standard = new Material(Shader.Find("Standard"));
            try
            {
                var draw = root.GetComponent<MeshRenderer>();
                draw.sharedMaterials = new[] { standard,standard };
                Assert.That(standard.passCount, Is.GreaterThan(1));
                var before = CompilerInventory.Capture(root);
                Assert.That(before.GeometryTriangles, Is.EqualTo(2));
                Assert.That(before.AdditiveTriangles, Is.EqualTo(4));
                Assert.That(before.ShadowTriangles, Is.EqualTo(4));
                Assert.That(before.Totals[(int)Metric.Triangles], Is.EqualTo(4));
                Assert.That(before.Totals[(int)Metric.Vertices], Is.EqualTo(12));
                standard.SetShaderPassEnabled("ForwardBase",false);
                Assert.That(CompilerInventory.Capture(root).Totals[(int)Metric.Triangles], Is.Zero);
            }
            finally { Object.DestroyImmediate(root); Object.DestroyImmediate(standard); }
        }
    }
}
