using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    // Retain only the two processed fabric draws. SDK arms own and dispose
    // their entire avatar, including controllers, outside the timed region.
    internal sealed class CompilerFabricViews : IDisposable
    {
        private readonly Scene scene = EditorSceneManager.NewPreviewScene();
        private readonly List<Object> copies = new List<Object>();
        private readonly List<SkinnedMeshRenderer> arms = new List<SkinnedMeshRenderer>();
        private readonly Camera camera;
        private readonly Light light;
        private readonly Vector3 center = new Vector3(0.5f, 0.5f, 0);

        internal CompilerFabricViews()
        {
            camera = Add<Camera>();
            camera.enabled = false;
            camera.scene = scene;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.allowMSAA = camera.allowHDR = false;
            camera.renderingPath = RenderingPath.Forward;
            camera.orthographic = true;
            light = Add<Light>();
            light.type = LightType.Directional;
        }

        private T Add<T>() where T : Component
        {
            var go = new GameObject(typeof(T).Name);
            SceneManager.MoveGameObjectToScene(go, scene);
            return go.AddComponent<T>();
        }
        internal void Keep(SkinnedMeshRenderer source)
        {
            var arm = Add<SkinnedMeshRenderer>();
            arm.sharedMesh = Object.Instantiate(source.sharedMesh);
            copies.Add(arm.sharedMesh);
            arm.sharedMaterials = source.sharedMaterials.Select(m =>
            {
                var copy = new Material(m);
                copies.Add(copy);
                return copy;
            }).ToArray();
            arm.bones = new[] { arm.transform };
            arm.rootBone = arm.transform;
            arm.localBounds = source.localBounds;
            arm.updateWhenOffscreen = true;
            arm.enabled = false;
            arms.Add(arm);
        }
        private void View(float size, float angle)
        {
            camera.orthographicSize = size;
            camera.transform.rotation = Quaternion.Euler(0, angle, 0);
            camera.transform.position = center - camera.transform.forward * 4;
        }
        private Color32[] Render(int arm, int count, int side)
        {
            arms[0].enabled = arm == 0;
            arms[1].enabled = arm == 1;
            for (int i = 0; i < count; i++) camera.Render();
            var request = AsyncGPUReadback.Request(camera.targetTexture, 0, 0, side, 0, side, 0, 1, TextureFormat.RGBA32);
            request.WaitForCompletion();
            Assert.That(request.hasError, Is.False);
            return request.GetData<Color32>().ToArray();
        }
        internal void Compare()
        {
            Assert.That(arms[0].sharedMaterials.Length, Is.EqualTo(2));
            Assert.That(arms[1].sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(arms[1].sharedMesh.vertexCount, Is.EqualTo(arms[0].sharedMesh.vertexCount));
            Assert.That(arms[1].sharedMaterial.passCount, Is.EqualTo(arms[0].sharedMaterial.passCount));
            camera.targetTexture = RenderTexture.GetTemporary(256, 256, 24, RenderTextureFormat.ARGB32);
            try
            {
                foreach (float yaw in new[] { 20f, -50f })
                foreach (var view in new[] { (0.5f, 0f), (1f, 0f), (0.7f, 53f), (4f, 0f) })
                {
                    light.transform.rotation = Quaternion.Euler(25, yaw, 0);
                    View(view.Item1, view.Item2);
                    var baseline = Render(0, 1, 256);
                    Assert.That(baseline.Any(p => p.r > p.b + 10) && baseline.Any(p => p.b > p.r + 10), Is.True, "Visible pattern");
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(baseline, Render(1, 1, 256)),
                        Is.LessThanOrEqualTo(1), $"View {view}, light {yaw}");
                }
            }
            finally { Release(); }
        }
        internal void CheckTextureSets()
        {
            camera.targetTexture = RenderTexture.GetTemporary(256,256,24,RenderTextureFormat.ARGB32);
            try
            {
                var material = arms[1].sharedMaterial;
                var roles = new[] { "_AmuseInput0_1", "_AmuseInput1_1", "_AmuseInput6_1" };
                var sources = new[] { "_MainTex", "_BumpMap", "_MatCapBlendMask" };
                var detected = new int[roles.Length];
                foreach (float yaw in new[] { 20f,-50f })
                foreach (var view in new[] { (.5f,0f),(.7f,53f),(4f,0f) })
                {
                    light.transform.rotation = Quaternion.Euler(25,yaw,0);
                    View(view.Item1,view.Item2);
                    var expected = Render(0,1,256);
                    Assert.That(expected.Any(p => p.a > 0), Is.True);
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected,Render(1,1,256)),Is.LessThanOrEqualTo(1),$"View {view}, light {yaw}");
                    for (int i = 0; i < roles.Length; ++i)
                    {
                        var actual = material.GetTexture(roles[i]);
                        material.SetTexture(roles[i],arms[0].sharedMaterials[0].GetTexture(sources[i]));
                        detected[i] = Math.Max(detected[i],AtlasEndToEndTests.LargestChannelDifference(expected,Render(1,1,256)));
                        material.SetTexture(roles[i],actual);
                    }
                }
                // Keep the top level identical. A bad tail must be visible in the distant view.
                var source = (Texture2D)material.GetTexture(roles[0]);
                Assert.That(source.mipmapCount,Is.GreaterThan(1));
                var wrongTail = new Texture2D(source.width,source.height,TextureFormat.RGBA32,true);
                try
                {
                    wrongTail.SetPixels32(source.GetPixels32(0),0);
                    for (int mip = 1; mip < wrongTail.mipmapCount; ++mip)
                    {
                        var pixels = wrongTail.GetPixelData<Color32>(mip);
                        for (int i = 0; i < pixels.Length; ++i) pixels[i] = new Color32(0,255,0,255);
                    }
                    wrongTail.Apply(false,false);
                    View(4,0);
                    var expected = Render(0,1,256);
                    material.SetTexture(roles[0],wrongTail);
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected,Render(1,1,256)),Is.GreaterThan(3));
                }
                finally { material.SetTexture(roles[0],source); Object.DestroyImmediate(wrongTail); }
                for (int i = 0; i < roles.Length; ++i) Assert.That(detected[i],Is.GreaterThan(3),sources[i]);
            }
            finally { Release(); }
        }

        internal void Time(int size)
        {
            camera.targetTexture = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGB32);
            try
            {
                View(size == 512 ? 1f : 0.5f, 0);
                light.transform.rotation = Quaternion.Euler(25, 20, 0);
                bool Slower(int reverse)
                {
                    Render(reverse, 20, 1);
                    Render(1 - reverse, 20, 1);
                    var rounds = new[] { new double[5], new double[5] };
                    for (int i = 0; i < 5; i++)
                    for (int j = 0; j < 2; j++)
                    {
                        int arm = (i + j + reverse) % 2;
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        Render(arm, 200, 1);
                        watch.Stop();
                        rounds[arm][i] = watch.Elapsed.TotalMilliseconds / 200;
                    }
                    foreach (var row in rounds) Array.Sort(row);
                    Debug.Log($"Compiler fixture: {size}px reversed={reverse} controlMedianMs={rounds[0][2]:F4} controlMaxMs={rounds[0][4]:F4} candidateMedianMs={rounds[1][2]:F4}");
                    return rounds[1][2] > rounds[0][4];
                }
                Assert.That(Slower(0) && Slower(1), Is.False, "Repeated render regression disqualifies the automatic strategy.");
            }
            finally { Release(); }
        }
        private void Release()
        {
            var target = camera.targetTexture;
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
        }
        public void Dispose()
        {
            EditorSceneManager.ClosePreviewScene(scene);
            foreach (var copy in copies) Object.DestroyImmediate(copy);
        }
    }
}
