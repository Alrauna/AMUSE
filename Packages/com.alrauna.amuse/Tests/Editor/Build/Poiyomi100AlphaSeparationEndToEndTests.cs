using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// A real build over an unlocked Poiyomi Toon 10.0 cutout
    /// material: the production selection, capture, 10.0 alpha frontend,
    /// separation, 10.0 opaque conversion, and apply. The quad renders
    /// the same before and after (2026-12-18 Poiyomi 10.0 alpha review,
    /// docs/decisions.md "Attestation").
    /// </summary>
    public sealed class Poiyomi100AlphaSeparationEndToEndTests
    {
        private const string TempFolder = "Assets/AmuseTests_Poiyomi100Alpha";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void SetUp()
        {
            _filteringPin = new AnisotropicFilteringPin();
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            _filteringPin.Dispose();
            _scope.TearDown();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        /// <summary>
        /// An 8 by 8 point-sampled texture: the left half is opaque, the
        /// right half has alpha zero, so the cutout discards it.
        /// </summary>
        private static Texture2D ImportCutoutTexture()
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] = new Color32(
                        (byte)(150 + 10 * x), (byte)(60 + 20 * y), 90,
                        (byte)(x < 4 ? 255 : 0));
                }
            }

            return TestTextureImport.WritePng(
                TempFolder + "/ten_zero_cutout.png", 8, 8, pixels,
                importer =>
                {
                    importer.mipmapEnabled = false;
                    importer.isReadable = false;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Point;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.mipMapBias = 0f;
                    importer.anisoLevel = 1;
                    importer.streamingMipmaps = false;
                });
        }

        /// <summary>
        /// A unit quad of two triangles facing the camera. Triangle 0
        /// samples only the opaque half; triangle 1 crosses into the
        /// discarded half.
        /// </summary>
        private static Mesh NewQuad()
        {
            var mesh = new Mesh { name = "amuse ten zero quad" };
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
            };
            mesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back,
            };
            mesh.tangents = new[]
            {
                new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f),
                new Vector4(1f, 0f, 0f, 1f), new Vector4(1f, 0f, 0f, 1f),
            };
            mesh.uv = new[]
            {
                new Vector2(0.05f, 0.05f),
                new Vector2(0.45f, 0.05f),
                new Vector2(0.05f, 0.95f),
                new Vector2(0.95f, 0.95f),
            };
            mesh.SetIndices(
                new[] { 0, 2, 1, 1, 2, 3 }, MeshTopology.Triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static int MaxChannelDifference(Color32[] a, Color32[] b)
        {
            Assert.That(b.Length, Is.EqualTo(a.Length));
            var max = 0;
            for (var i = 0; i < a.Length; i++)
            {
                max = Math.Max(max, Math.Abs(a[i].r - b[i].r));
                max = Math.Max(max, Math.Abs(a[i].g - b[i].g));
                max = Math.Max(max, Math.Abs(a[i].b - b[i].b));
                max = Math.Max(max, Math.Abs(a[i].a - b[i].a));
            }

            return max;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATenZeroCutoutQuadSeparatesAndRendersTheSame(bool earlyZ)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE ten zero cutout end to end");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            var harness = new PoiyomiRenderHarness(128);
            try
            {
                var material = _scope.Track(new Material(
                    Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
                Poiyomi100OpaqueConversionTests.ApplyPreset(material, 1);
                material.SetFloat("_RenderingEarlyZEnabled", earlyZ ? 1f : 0f);
                material.SetTexture("_MainTex", ImportCutoutTexture());
                material.SetColor("_Color", Color.white);
                var mesh = _scope.Track(NewQuad());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, material);

                harness.Render(new[] { material }, mesh);
                var before = harness.Render(new[] { material }, mesh);
                var background = harness.Render(
                    new[] { material }, _scope.Track(new Mesh()));

                if (earlyZ)
                {
                    // With Equal the color pass needs the depth prepass.
                    // This comparison fails if the fixture never draws EarlyZ.
                    var probe = _scope.Track(new Material(material));
                    probe.SetFloat("_ZTest", (float)CompareFunction.Equal);
                    var withDepth = harness.Render(new[] { probe }, mesh);
                    probe.SetFloat("_RenderingEarlyZEnabled", 0f);
                    var withoutDepth = harness.Render(new[] { probe }, mesh);
                    Assert.That(MaxChannelDifference(withDepth, withoutDepth), Is.GreaterThan(16));
                }

                BuildContext context;
                using (new AlphaSeparationApplyTests.ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root,
                        AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1));
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason != AlphaSeparationSlotRefusal.None)
                    {
                        Assert.That(
                            state.SlotRefusalCount(reason), Is.Zero,
                            "unexpected refusal " + reason);
                    }
                }

                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the opaque-half triangle is the one candidate");
                Assert.That(state.Separation, Is.Not.Null);
                Assert.That(state.Separation.CreatedClones, Has.Count.EqualTo(1));
                var clone = state.Separation.OpaqueBySource[material];
                Assert.That(material.GetFloat("_RenderingEarlyZEnabled"), Is.EqualTo(earlyZ ? 1f : 0f));
                Assert.That(clone.shader, Is.SameAs(material.shader));
                Assert.That(
                    Poiyomi100OpaqueConversion.TryFindNonCanonicalFact(
                        clone, out var fact),
                    Is.False,
                    "the clone carries the 10.0 recipe, first miss: " + fact);

                var built = renderer.sharedMesh;
                Assert.That(built, Is.Not.SameAs(mesh));
                Assert.That(built.subMeshCount, Is.EqualTo(2));
                Assert.That(
                    renderer.sharedMaterials,
                    Is.EqualTo(new[] { material, clone }));
                Assert.That(built.GetIndices(1).Length, Is.EqualTo(3),
                    "the moved submesh holds the one proven triangle");
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));

                harness.Render(renderer.sharedMaterials, built);
                var after = harness.Render(renderer.sharedMaterials, built);

                Assert.That(
                    MaxChannelDifference(before, background),
                    Is.GreaterThan(16),
                    "fixture precondition: the quad must be in the frame");
                Assert.That(
                    MaxChannelDifference(before, after),
                    Is.LessThanOrEqualTo(1),
                    "the separated quad must render as the source");
            }
            finally
            {
                harness.Dispose();
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
