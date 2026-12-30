using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The end to end atlas path of the reviewed Poiyomi 10.0
    /// route. It mirrors <see cref="PoiyomiReviewedAtlasEndToEndTests"/>
    /// on the installed 10.0 shaders. Two materials of one row
    /// share one page set, and each built slot must render as its
    /// source did, within one of 255 per channel. Each companion must
    /// change the source frame when its texture changes, so a wrong
    /// page mapping cannot pass unseen.
    /// </summary>
    public sealed class Poiyomi100AtlasEndToEndTests
    {
        private const int EndToEndFrameSize = 512;
        private const string TempFolder =
            "Assets/AmuseTests_Poiyomi100AtlasEndToEnd";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private Func<BuildTarget> _originalTarget;
        private Color _originalAmbient;

        [SetUp]
        public void SetUp()
        {
            _originalTarget =
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneWindows64;
            AtlasEndToEndTests.AtlasEndToEndPlugin.PreAtlasHook = null;
            _originalAmbient = RenderSettings.ambientLight;
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                _originalTarget;
            AtlasPass.PageCheck = AtlasPageCheck.Verify;
            AtlasPass.AcquireSource =
                AtlasPass.AcquireThroughStreamingEvidence;
            AtlasEndToEndTests.AtlasEndToEndPlugin.PreAtlasHook = null;
            RenderSettings.ambientLight = _originalAmbient;
            _scope.TearDown();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
                AssetDatabase.Refresh();
            }
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            return _scope.Track(obj);
        }

        private static Shader LoadInstalledTenZeroShader(bool twoPass)
        {
            var guid = twoPass
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TenZeroMainShaderGuid;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the 10.0 shader must resolve by" +
                " its GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the 10.0 shader must load");
            return shader;
        }

        /// <summary>
        /// One mipmapped RGBA32 source with a linear ramp between two
        /// colors, as in the 9.3 end to end tests.
        /// </summary>
        private static Texture2D ImportPatternTexture(
            string name, Color32 first, Color32 last, int size = 64, bool holes = false)
        {
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var t = (x + y) / (2f * (size - 1));
                    pixels[y * size + x] = new Color32(
                        (byte)Mathf.Round(Mathf.Lerp(first.r, last.r, t)),
                        (byte)Mathf.Round(Mathf.Lerp(first.g, last.g, t)),
                        (byte)Mathf.Round(Mathf.Lerp(first.b, last.b, t)),
                        (byte)(holes && x < size / 2 ? 0 : 255));
                }
            }

            // Not tracked: an imported asset leaves through the folder
            // deletion, never through DestroyImmediate.
            return TestTextureImport.WritePng(
                TempFolder + "/" + name + ".png",
                size,
                size,
                pixels,
                importer =>
                {
                    importer.mipmapEnabled = true;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.anisoLevel = 0;
                });
        }

        /// <summary>
        /// The subject dome of the 9.3 end to end tests: a 35 degree
        /// cap of a sphere that faces the camera, with UVs that fill
        /// the unit square. With <paramref name="backFaces"/> the
        /// triangles wind the other way, so a material that culls
        /// nothing draws the cap as back faces.
        /// </summary>
        private Mesh NewSubjectMesh(bool backFaces)
        {
            const float capAngle = 35f * Mathf.Deg2Rad;
            const int rings = 24;
            const int segments = 64;
            const float radius = 0.5f;
            var capRadius = Mathf.Sin(capAngle);
            var vertices = new Vector3[(rings + 1) * (segments + 1)];
            var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length];
            for (var r = 0; r <= rings; r++)
            {
                var theta = capAngle * r / rings;
                for (var s = 0; s <= segments; s++)
                {
                    var phi = 2f * Mathf.PI * s / segments;
                    var planar = new Vector2(
                        Mathf.Cos(phi), Mathf.Sin(phi)) * Mathf.Sin(theta);
                    var normal = new Vector3(
                        planar.x, planar.y, -Mathf.Cos(theta));
                    var index = r * (segments + 1) + s;
                    normals[index] = normal;
                    vertices[index] = radius * normal;
                    uv[index] = new Vector2(
                        Mathf.Clamp01(0.5f + 0.5f * planar.x / capRadius),
                        Mathf.Clamp01(0.5f + 0.5f * planar.y / capRadius));
                }
            }

            var triangles = new List<int>();
            for (var r = 0; r < rings; r++)
            {
                for (var s = 0; s < segments; s++)
                {
                    var a = r * (segments + 1) + s;
                    var b = a + segments + 1;
                    AddFrontFacing(triangles, vertices, normals, a, b, a + 1);
                    AddFrontFacing(triangles, vertices, normals, b, b + 1, a + 1);
                }
            }

            if (backFaces)
            {
                for (var index = 0; index < triangles.Count; index += 3)
                {
                    (triangles[index + 1], triangles[index + 2]) =
                        (triangles[index + 2], triangles[index + 1]);
                }
            }

            var mesh = Track(new Mesh());
            mesh.name = "AMUSE poiyomi 10 subject dome";
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddFrontFacing(
            List<int> triangles,
            Vector3[] vertices,
            Vector3[] normals,
            int a,
            int b,
            int c)
        {
            var facing = Vector3.Cross(
                vertices[b] - vertices[a], vertices[c] - vertices[a]);
            var outward = normals[a] + normals[b] + normals[c];
            if (Vector3.Dot(facing, outward) < 0f)
            {
                triangles.Add(a);
                triangles.Add(c);
                triangles.Add(b);
                return;
            }

            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }

        /// <summary>
        /// One avatar root with alpha separation off and atlasing on,
        /// so the only moving part is the atlas path.
        /// </summary>
        private static GameObject NewAtlasOnlyRoot(string name)
        {
            var root = new GameObject(name);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(
                root.GetComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>());
            var alphaSwitch = serialized.FindProperty("_alphaSeparatorEnabled");
            Assert.That(alphaSwitch, Is.Not.Null,
                "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
            alphaSwitch.boolValue = false;
            var mipLevels = serialized.FindProperty("_protectedMipLevelCount");
            Assert.That(mipLevels, Is.Not.Null,
                "AmuseAvatarOptimizer._protectedMipLevelCount field pin");
            mipLevels.intValue = 2;
            serialized.ApplyModifiedProperties();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.EnableAtlasing(root);
            return root;
        }

        private static MeshRenderer NewDomeRenderer(
            GameObject root, string name, Mesh mesh, Material material)
        {
            var child = new GameObject(name);
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<MeshRenderer>();
            child.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer.sharedMaterial = material;
            return renderer;
        }

        private static int LargestChannelDifference(
            Color32[] before, Color32[] after)
        {
            Assert.That(
                before.Length, Is.EqualTo(after.Length),
                "fixture precondition: the two frames must match");
            var largest = 0;
            for (var index = 0; index < before.Length; index++)
            {
                largest = Math.Max(largest, Math.Abs(before[index].r - after[index].r));
                largest = Math.Max(largest, Math.Abs(before[index].g - after[index].g));
                largest = Math.Max(largest, Math.Abs(before[index].b - after[index].b));
                largest = Math.Max(largest, Math.Abs(before[index].a - after[index].a));
            }

            return largest;
        }

        /// <summary>
        /// The frame must show the colored subject. The background and
        /// a grey wash have equal channels, so they do not count.
        /// </summary>
        private static void AssertFrameShowsTheSubject(
            Color32[] frame, string context)
        {
            var visible = frame.Count(pixel =>
                Math.Abs(pixel.r - pixel.g) > 30 ||
                Math.Abs(pixel.r - pixel.b) > 30);
            Assert.That(
                visible, Is.GreaterThanOrEqualTo(8),
                "the frame must show the colored subject. The case '" +
                context + "' rendered a blind frame");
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
                    UnityEngine.Object.DestroyImmediate(owned);
                }
            }
        }

        private static readonly Color32 CompanionFirst =
            new Color32(30, 160, 90, 255);
        private static readonly Color32 CompanionLast =
            new Color32(200, 170, 30, 255);

        private static Color32 Inverse(Color32 color)
        {
            return new Color32(
                (byte)(255 - color.r), (byte)(255 - color.g),
                (byte)(255 - color.b), 255);
        }

        /// <summary>
        /// One material of a case with its own 64 texel member source
        /// and its own companion sources.
        /// </summary>
        private Material NewCaseMaterial(
            bool twoPass, string prefix, string[] companions, bool holes = false)
        {
            var material = Track(new Material(LoadInstalledTenZeroShader(twoPass)));
            material.SetTexture(
                "_MainTex",
                ImportPatternTexture(
                    prefix + " main",
                    new Color32(210, 45, 45, 255),
                    new Color32(45, 45, 210, 255), holes: holes));
            foreach (var companion in companions)
            {
                material.SetTexture(
                    companion,
                    ImportPatternTexture(
                        prefix + " " + companion, CompanionFirst, CompanionLast));
            }

            return material;
        }

        /// <summary>
        /// The shared body of one case. Both materials take the setup,
        /// the capture must admit both with one key and one route
        /// signature, the build must put both slots on one page set
        /// with one page per companion, and each built slot must render
        /// as its source did.
        /// </summary>
        private void RunCase(
            bool twoPass,
            string caseName,
            Action<Material> setup,
            params string[] companions)
        {
            RunCase(twoPass, caseName, setup, companions, Array.Empty<string>(), false);
        }

        /// <summary>
        /// The case body with bound textures: each bound texture is one
        /// shared source on both materials, its route keeps it bound at
        /// another coordinate, and it must change the source frame too,
        /// so a page that moved it would show.
        /// </summary>
        private void RunCase(
            bool twoPass,
            string caseName,
            Action<Material> setup,
            string[] companions,
            string[] bound,
            bool backFaces,
            bool withUvOne = false,
            string missingSelector = null, bool depthHoles = false)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot("AMUSE poiyomi 10 atlas " + caseName);
            AmusePlatformFinishState state = null;
            try
            {
                using var capture = new PoiyomiReviewedFixture();
                var first = NewCaseMaterial(twoPass, caseName + " first", companions, depthHoles);
                var second = NewCaseMaterial(twoPass, caseName + " second", companions, depthHoles);
                foreach (var texture in bound)
                {
                    var shared = ImportPatternTexture(
                        caseName + " " + texture, CompanionFirst, CompanionLast);
                    first.SetTexture(texture, shared);
                    second.SetTexture(texture, shared);
                }

                var alternates = companions.Concat(bound).ToDictionary(
                    texture => texture,
                    texture => ImportPatternTexture(
                        caseName + " " + texture + " alternate",
                        Inverse(CompanionFirst),
                        Inverse(CompanionLast)));
                // Asset imports can reset material keywords, so the
                // setup runs after the last import.
                setup(first);
                setup(second);

                foreach (var companion in companions)
                {
                    var route = Poiyomi100AtlasTables.ReviewedMainColor
                        .CompanionRoutes.Single(entry => entry.Property == companion);
                    Assert.That(
                        route.UseOf(first, false), Is.EqualTo(AtlasRouteUse.Uv0),
                        "the first material must move " + companion);
                }

                foreach (var texture in bound)
                {
                    var route = Poiyomi100AtlasTables.ReviewedMainColor
                        .CompanionRoutes.Single(entry => entry.Property == texture);
                    Assert.That(
                        route.UseOf(first, false),
                        Is.EqualTo(AtlasRouteUse.OtherCoordinates),
                        "the first material must keep " + texture + " bound");
                }

                var firstUse = capture.CaptureSingle(first);
                var secondUse = capture.CaptureSingle(second);
                PoiyomiReviewedFixture.AssertAdmitted(firstUse);
                PoiyomiReviewedFixture.AssertAdmitted(secondUse);
                Assert.That(
                    firstUse.Use.MaterialKey,
                    Is.EqualTo(secondUse.Use.MaterialKey),
                    "the two material keys must match");
                Assert.That(
                    firstUse.Use.RouteSignature,
                    Is.EqualTo(secondUse.Use.RouteSignature));

                var firstMesh = NewSubjectMesh(backFaces);
                var secondMesh = NewSubjectMesh(backFaces);
                if (withUvOne)
                {
                    firstMesh.uv2 = firstMesh.uv.Select(uv => Vector2.one - uv).ToArray();
                    secondMesh.uv2 = firstMesh.uv2;
                }

                Assert.That(firstMesh.HasVertexAttribute(
                    UnityEngine.Rendering.VertexAttribute.TexCoord1), Is.EqualTo(withUvOne));
                var firstRenderer = NewDomeRenderer(
                    root, caseName + " first", firstMesh, first);
                var secondRenderer = NewDomeRenderer(
                    root, caseName + " second", secondMesh, second);

                using var harness = new PoiyomiRenderHarness(EndToEndFrameSize);
                if (companions.Contains("_RimEnviroMask")) harness.AddReflectionProbe();
                RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.35f);
                // The first render of each row compiles the variants.
                harness.Render(first, firstMesh);
                harness.Render(second, secondMesh);
                var firstBefore = harness.Render(first, firstMesh);
                var secondBefore = harness.Render(second, secondMesh);
                AssertFrameShowsTheSubject(firstBefore, caseName + " first source");
                AssertFrameShowsTheSubject(secondBefore, caseName + " second source");

                if (depthHoles)
                {
                    var probe = Track(new Material(first));
                    probe.SetFloat("_AlphaForceOpaque", 1f);
                    Assert.That(LargestChannelDifference(firstBefore, harness.Render(probe, firstMesh)),
                        Is.GreaterThan(12), "the cutout must leave a visible hole");
                    probe.SetFloat("_RenderingEarlyZEnabled", 0f);
                    Assert.That(LargestChannelDifference(firstBefore, harness.Render(probe, firstMesh)),
                        Is.GreaterThan(12), "the Equal test must need depth from EarlyZ");
                }

                var insensitive = new List<string>();
                foreach (var texture in companions.Concat(bound))
                {
                    var probe = Track(new Material(first));
                    probe.SetTexture(texture, alternates[texture]);
                    var change = LargestChannelDifference(
                        firstBefore, harness.Render(probe, firstMesh));
                    if (change <= 1)
                    {
                        insensitive.Add(texture + " changed by " + change);
                    }
                }

                Assert.That(
                    insensitive, Is.Empty,
                    "each companion and bound texture must change the" +
                    " source frame");

                var context = AvatarProcessor.ProcessAvatar(
                    root, AtlasEndToEndTests.AtlasEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                if (missingSelector != null && state.AtlasPageSets.Count == 0)
                {
                    Assert.That(state.AtlasUseRefusals, Has.Count.EqualTo(2));
                    foreach (var record in state.AtlasUseRefusals)
                    {
                        Assert.That(record.Cause, Is.EqualTo(AtlasUseRefusal.CoordinateChannelMissing));
                        Assert.That(record.Detail, Does.Contain(missingSelector).And.Contain("UV1"));
                    }

                    Assert.That(firstRenderer.sharedMaterial, Is.SameAs(first));
                    Assert.That(secondRenderer.sharedMaterial, Is.SameAs(second));
                    Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(firstRenderer), Is.SameAs(firstMesh));
                    Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(secondRenderer), Is.SameAs(secondMesh));
                    return;
                }

                Assert.That(
                    state.AtlasUseRefusals.Select(record =>
                        record.Cause + ": " + record.Detail),
                    Is.Empty,
                    "the two uses must admit");

                var pageSets = state.AtlasPageSets;
                Assert.That(pageSets, Has.Count.EqualTo(1),
                    "both slots must share one page set");
                Assert.That(pageSets[0].UseCount, Is.EqualTo(2));
                Assert.That(
                    pageSets[0].Pages.Count, Is.EqualTo(1 + companions.Length),
                    "the set must carry the main page and one page per" +
                    " companion");
                Assert.That(
                    pageSets[0].Pages.Select(page => page.RouteProperty),
                    Is.SupersetOf(companions));

                var pageMaterial = firstRenderer.sharedMaterial;
                Assert.That(
                    secondRenderer.sharedMaterial, Is.SameAs(pageMaterial),
                    "both slots must carry the one shared page material");
                var firstOutput =
                    UnityRendererGeometryExtractor.SharedMeshOf(firstRenderer);
                var secondOutput =
                    UnityRendererGeometryExtractor.SharedMeshOf(secondRenderer);

                harness.Render(pageMaterial, firstOutput);
                harness.Render(pageMaterial, secondOutput);
                var firstAfter = harness.Render(pageMaterial, firstOutput);
                var secondAfter = harness.Render(pageMaterial, secondOutput);
                AssertFrameShowsTheSubject(firstAfter, caseName + " first build");
                AssertFrameShowsTheSubject(secondAfter, caseName + " second build");
                var firstDifference = LargestChannelDifference(firstBefore, firstAfter);
                var secondDifference = LargestChannelDifference(secondBefore, secondAfter);
                TestContext.WriteLine(
                    caseName + ": largest channel difference " +
                    firstDifference + " and " + secondDifference + " of 255");
                Assert.That(missingSelector, Is.Null,
                    caseName + " moved despite missing UV1. Frame differences: " +
                    firstDifference + " and " + secondDifference + " of 255.");
                Assert.That(
                    firstDifference, Is.LessThanOrEqualTo(1),
                    "the built first slot must render as its source did");
                Assert.That(
                    secondDifference, Is.LessThanOrEqualTo(1),
                    "the built second slot must render as its source did");
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 55: the page loses the two back-face textures on upload. ---
        [Test]
        public void UploadRepairSeesEachOriginalBackFaceTexture()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot("AMUSE upload repair");
            AmusePlatformFinishState state = null;
            try
            {
                var companions = new[] { "_BackFaceTexture" };
                var first = NewCaseMaterial(false, "first", companions);
                var second = NewCaseMaterial(false, "second", companions);
                second.SetTexture("_BackFaceTexture", ImportPatternTexture(
                    "other", Inverse(CompanionFirst), Inverse(CompanionLast)));
                var mesh = NewSubjectMesh(true);
                var renderers = new[]
                {
                    NewDomeRenderer(root, "first", mesh, first),
                    NewDomeRenderer(root, "second", mesh, second),
                };
                foreach (var material in new[] { first, second })
                {
                    material.SetFloat("_Cull", 0f);
                    material.SetFloat("_BackFaceEnabled", 1f);
                    material.DisableKeyword("POI_BACKFACE");
                }

                using var harness = new PoiyomiRenderHarness(EndToEndFrameSize);
                // Reproduce just the toggle decision on copies. Never run Thry.
                Color32[] Repaired(Material material, Mesh subject)
                {
                    var repaired = Track(new Material(material));
                    if (material.GetFloat("_BackFaceEnabled") == 1f) repaired.EnableKeyword("POI_BACKFACE");
                    else repaired.DisableKeyword("POI_BACKFACE");
                    return harness.Render(repaired, subject);
                }

                Repaired(first, mesh);
                var expected = new[] { Repaired(first, mesh), Repaired(second, mesh) };
                Assert.That(LargestChannelDifference(expected[0], expected[1]), Is.GreaterThan(10));
                Assert.That(first.IsKeywordEnabled("POI_BACKFACE"), Is.False);
                var context = AvatarProcessor.ProcessAvatar(
                    root, AtlasEndToEndTests.AtlasEndToEndPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                for (var i = 0; i < renderers.Length; i++)
                {
                    var actual = Repaired(renderers[i].sharedMaterial,
                        UnityRendererGeometryExtractor.SharedMeshOf(renderers[i]));
                    Assert.That(LargestChannelDifference(expected[i], actual), Is.LessThanOrEqualTo(1));
                }
            }
            finally
            {
                DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MainTextureOnlySharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "main only", material => { });
        }

        // P10-AT-300: .32 also samples the main page in EarlyZ.
        [Test]
        public void EarlyZSharesOnePageSet([Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "EarlyZ", material =>
            {
                material.SetFloat("_RenderingEarlyZEnabled", 1f);
                material.SetFloat("_Mode", 1f);
                material.SetFloat("_AlphaForceOpaque", 0f);
                material.SetFloat("_Cutoff", 0.5f);
                material.SetFloat("_ZTest", (float)UnityEngine.Rendering.CompareFunction.Equal);
                // The second pass has its own depth test and otherwise
                // fills the first pass holes even when EarlyZ is off.
                if (twoPass) material.SetFloat("_ZTest2", (float)UnityEngine.Rendering.CompareFunction.Never);
            }, Array.Empty<string>(), Array.Empty<string>(), false, depthHoles: true);
        }

        /// <summary>
        /// The bump map moves at its default selector 0 with no
        /// keyword, because its texture assignment is the gate. The
        /// fresh flat lighting ignores the normal, so the case uses
        /// wrapped lighting, where the bump map changes the frame.
        /// </summary>
        [Test]
        public void TheBumpMapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "bump", WrappedLighting, "_BumpMap");
        }

        private static void WrappedLighting(Material material)
        {
            material.SetFloat("_LightingMode", 2f);
            material.DisableKeyword("_LIGHTINGMODE_FLAT");
            material.EnableKeyword("_LIGHTINGMODE_WRAPPED");
        }

        /// <summary>
        /// Admitted feature keywords that add no coordinate read keep
        /// the build exact: wrapped lighting, the mirror options, the
        /// post process colors and the black light masking, with the
        /// bump map moving beside the main page.
        /// </summary>
        [Test]
        public void AdmittedFeatureKeywordsShareOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "admitted features",
                material =>
                {
                    WrappedLighting(material);
                    material.SetFloat("_EnableMirrorOptions", 1f);
                    material.EnableKeyword("POI_MIRROR");
                    material.SetFloat("_PostProcess", 1f);
                    material.EnableKeyword("POSTPROCESS");
                    material.SetFloat("_BlackLightMaskingEnabled", 1f);
                    material.EnableKeyword("POI_BLACKLIGHTMASKING");
                },
                "_BumpMap");
        }

        /// <summary>
        /// Q4 emission (P10-AT-110, P10-AT-112): the emission map and
        /// mask of the first slot move at selector 0 with the sampler
        /// of the main texture, with center out and the curve off.
        /// </summary>
        [Test]
        public void EmissionSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "emission",
                material =>
                {
                    material.SetFloat("_EnableEmission", 1f);
                    material.EnableKeyword("_EMISSION");
                    material.SetFloat("_EmissionStrength", 0.5f);
                    material.SetColor("_EmissionColor", Color.white);
                },
                "_EmissionMap",
                "_EmissionMask");
        }

        /// <summary>
        /// Q8 hextile (P10-AT-120, P10-AT-121): with every stochastic
        /// flag at 0, hextile mode samples plainly, so the main page and
        /// the bump page render as the source did.
        /// </summary>
        [Test]
        public void HextileModeSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "hextile",
                material =>
                {
                    WrappedLighting(material);
                    material.SetFloat("_StochasticMode", 1f);
                    material.DisableKeyword("_STOCHASTICMODE_DELIOT_HEITZ");
                    material.EnableKeyword("_STOCHASTICMODE_HEXTILE");
                },
                "_BumpMap");
        }

        /// <summary>
        /// Q3 matcap (P10-AT-134, P10-AT-136): the mask moves at
        /// selector 0, and the matcap texture stays bound at its view
        /// coordinate, one shared source on both materials.
        /// </summary>
        [Test]
        public void MatcapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "matcap",
                material =>
                {
                    material.SetFloat("_MatcapEnable", 1f);
                    material.EnableKeyword("POI_MATCAP0");
                },
                new[] { "_MatcapMask" },
                new[] { "_Matcap" },
                false);
        }

        /// <summary>
        /// Q3 rim lighting (P10-AT-143): the mask and the color texture
        /// of the Poiyomi rim style move at selector 0.
        /// </summary>
        [Test]
        public void RimLightingSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "rim",
                material =>
                {
                    material.SetFloat("_EnableRimLighting", 1f);
                    material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                    material.SetFloat("_RimStrength", 1f);
                    material.SetFloat("_RimBrightness", 0.4f);
                },
                "_RimMask",
                "_RimTex");
        }

        private static void LightingMode(Material material, string keyword) =>
            Poiyomi100LightingRoutesTests.LightingMode(material, keyword);

        /// <summary>
        /// Q1 shade map lighting (P10-AT-164): the first shade map moves
        /// at selector 0 with the sampler of the main texture. Under the
        /// default shade color step 0 the second shade map never reaches
        /// the frame; <see cref="SecondShadeMapSharesOnePageSet"/> renders
        /// it.
        /// </summary>
        [Test]
        public void ShadeMapLightingSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "shade map",
                material => LightingMode(material, "_LIGHTINGMODE_SHADEMAP"),
                "_1st_ShadeMap");
        }

        /// <summary>
        /// Q1 shade map lighting, second shade (P10-AT-164, H18): with the
        /// shade color step at 1 the second shade map replaces the first
        /// in every shaded texel, so it reaches the frame. It moves at
        /// selector 0 with the sampler of the main texture.
        /// </summary>
        [Test]
        public void SecondShadeMapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "second shade map",
                material =>
                {
                    LightingMode(material, "_LIGHTINGMODE_SHADEMAP");
                    material.SetFloat("_ShadeColor_Step", 1f);
                },
                "_2nd_ShadeMap");
        }

        /// <summary>
        /// Q1 texture ramp lighting (P10-AT-161): the ramp is read at the
        /// light coordinate, so it stays bound, one shared source on
        /// both materials. One ramp row reads no mesh coordinate.
        /// </summary>
        [Test]
        public void TextureRampLightingSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "texture ramp",
                material => LightingMode(material, "_LIGHTINGMODE_TEXTURERAMP"),
                Array.Empty<string>(),
                new[] { "_ToonRamp" },
                false);
        }

        /// <summary>
        /// Q1 light data (P10-AT-170): the AO map moves at selector 0
        /// under its texture keyword, with wrapped lighting. The detail
        /// shadow map and the shadow mask use the same pattern. Under
        /// wrapped lighting the detail shadow map did not reach the frame;
        /// <see cref="DetailShadowMapSharesOnePageSet"/> renders it under
        /// shade map lighting.
        /// </summary>
        [Test]
        public void LightDataMapsShareOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "light data",
                material =>
                {
                    WrappedLighting(material);
                    material.EnableKeyword("PROP_LIGHTINGAOMAPS");
                },
                "_LightingAOMaps");
        }

        /// <summary>
        /// Q1 light data, detail shadow map (P10-AT-170, H18): under shade
        /// map lighting the light map is multiplied by the detail shadow
        /// before the shade step (Poiyomi Toon.shader:24623-24624), so the map
        /// moves the border between the lit and the shaded texels. It
        /// moves at selector 0 under its texture keyword. The base color
        /// step sits at 0.1, so the border runs across the subject, and
        /// the first shade map moves too and colors the shaded side,
        /// which the default shade color leaves grey.
        /// </summary>
        [Test]
        public void DetailShadowMapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "detail shadow map",
                material =>
                {
                    LightingMode(material, "_LIGHTINGMODE_SHADEMAP");
                    material.EnableKeyword("PROP_LIGHTINGDETAILSHADOWMAPS");
                    material.SetFloat("_BaseColor_Step", 0.1f);
                },
                "_1st_ShadeMap",
                "_LightingDetailShadowMaps");
        }

        /// <summary>
        /// Q5 color adjust (P10-AT-187): the adjust mask and the tint
        /// texture move at selector 0, with a hue shift and a tint.
        /// </summary>
        [Test]
        public void ColorAdjustSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "color adjust",
                material =>
                {
                    material.SetFloat("_MainColorAdjustToggle", 1f);
                    material.EnableKeyword("COLOR_GRADING_HDR");
                    material.SetFloat("_MainHueShiftToggle", 1f);
                    material.SetFloat("_MainHueShift", 0.3f);
                    material.SetColor("_MainTintColor", new Color(1f, 1f, 1f, 1f));
                },
                "_MainColorAdjustTexture",
                "_MainTintTexture");
        }

        /// <summary>
        /// Q5 detail (P10-AT-189): the detail texture and mask move at
        /// selector 0 with their stochastic flags at 0.
        /// </summary>
        [Test]
        public void DetailSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "detail",
                material =>
                {
                    material.SetFloat("_DetailEnabled", 1f);
                    material.EnableKeyword("FINALPASS");
                },
                "_DetailTex",
                "_DetailMask");
        }

        /// <summary>
        /// Q5 RGB mask (P10-AT-190, P10-AT-191): the mask and the red
        /// texture move at selector 0, the red texture through the
        /// identity channel transform.
        /// </summary>
        [Test]
        public void RgbMaskSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "rgb mask",
                material =>
                {
                    material.SetFloat("_RGBMaskEnabled", 1f);
                    material.EnableKeyword("VIGNETTE");
                    material.EnableKeyword("PROP_RGBMASK");
                    material.EnableKeyword("PROP_REDTEXTURE");
                    material.SetFloat("_RGBARedEnable", 1f);
                },
                "_RGBMask",
                "_RedTexture");
        }

        /// <summary>
        /// Q5 global masks (P10-AT-192): the first global mask moves at
        /// selector 0, with split sampling off, and drives the hue
        /// shift of color adjust.
        /// </summary>
        [Test]
        public void GlobalMaskSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "global mask",
                material =>
                {
                    material.SetFloat("_GlobalMaskTexturesEnable", 1f);
                    material.EnableKeyword("POI_GLOBALMASK_TEXTURES");
                    material.SetFloat("_MainColorAdjustToggle", 1f);
                    material.EnableKeyword("COLOR_GRADING_HDR");
                    material.SetFloat("_MainHueShiftToggle", 1f);
                    material.SetFloat("_MainHueShift", 0.3f);
                    material.SetFloat("_MainHueGlobalMask", 1f);
                },
                "_GlobalMaskTexture0");
        }

        /// <summary>
        /// Q5 back face (P10-AT-193): the back face texture and mask
        /// move at selector 0. The subject winds the other way and the
        /// material culls nothing, so the cap draws as back faces.
        /// </summary>
        [Test]
        public void BackFaceSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "back face",
                material =>
                {
                    material.SetFloat("_Cull", 0f);
                    material.SetFloat("_BackFaceEnabled", 1f);
                    material.EnableKeyword("POI_BACKFACE");
                },
                new[] { "_BackFaceTexture", "_BackFaceMask" },
                Array.Empty<string>(),
                true);
        }

        /// <summary>
        /// Q5 mirror texture (P10-AT-194): the mirror texture moves at
        /// selector 0, forced on outside a mirror.
        /// </summary>
        [Test]
        public void MirrorTextureSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "mirror texture",
                material =>
                {
                    material.SetFloat("_EnableMirrorOptions", 1f);
                    material.EnableKeyword("POI_MIRROR");
                    material.SetFloat("_MirrorTextureEnabled", 1f);
                    material.EnableKeyword("POI_MIRROR_TEXTURE");
                    material.SetFloat("_MirrorTextureForceEnabled", 1f);
                },
                "_MirrorTexture");
        }

        /// <summary>
        /// Q5 post process mask (P10-AT-195): the mask moves at selector
        /// 0 and limits a brightness change.
        /// </summary>
        [Test]
        public void PostProcessMaskSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "post process mask",
                material =>
                {
                    material.SetFloat("_PostProcess", 1f);
                    material.EnableKeyword("POSTPROCESS");
                    material.EnableKeyword("PROP_PPMASK");
                    material.SetFloat("_PPBrightness", 0.5f);
                },
                "_PPMask");
        }

        private static void Toggle(Material material, string property, string keyword)
        {
            material.SetFloat(property, 1f);
            material.EnableKeyword(keyword);
        }

        /// <summary>
        /// Q2 Mochie PBR (P10-AT-210): the metallic maps move at selector
        /// 0 with split sampling off, under full metallic.
        /// </summary>
        [Test]
        public void MochiePbrSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "mochie pbr",
                material =>
                {
                    Poiyomi100SpecularRoutesTests.MochiePbr(material);
                    material.SetFloat("_MochieMetallicMultiplier", 1f);
                },
                "_MochieMetallicMaps");
        }

        /// <summary>
        /// Q2 clear coat (P10-AT-215): the clear coat maps move at
        /// selector 0.
        /// </summary>
        [Test]
        public void ClearCoatSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "clear coat",
                material => Toggle(material, "_ClearCoatBRDF", "POI_CLEARCOAT"),
                "_ClearCoatMaps");
        }

        /// <summary>
        /// Q2 anisotropics (P10-AT-217): the color map moves at selector
        /// 0.
        /// </summary>
        [Test]
        public void AnisotropicsSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "anisotropics",
                material => Toggle(material, "_EnableAniso", "POI_ANISOTROPICS"),
                "_AnisoColorMap");
        }

        /// <summary>
        /// Q2 stylized specular, Unity-chan mode (P10-AT-218): the
        /// specular texture and mask move at selector 0.
        /// </summary>
        [Test]
        public void StylizedUnityChanSpecularSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "stylized unity-chan",
                material => Toggle(
                    material, "_StylizedSpecular", "POI_STYLIZED_StylizedSpecular"),
                "_HighColor_Tex",
                "_Set_HighColorMask");
        }

        /// <summary>
        /// Q2 stylized specular, lilToon mode (P10-AT-219): the
        /// smoothness and reflection color textures move at selector 0
        /// with the inline linear repeat sampler.
        /// </summary>
        [Test]
        public void StylizedLilToonSpecularSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "stylized liltoon",
                Poiyomi100SpecularRoutesTests.StylizedLilToon,
                "_SmoothnessTex",
                "_ReflectionColorTex");
        }

        /// <summary>
        /// Q2 cubemap (P10-AT-223): the mask moves at selector 0 and
        /// limits the default cube.
        /// </summary>
        [Test]
        public void CubeMapMaskSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "cubemap",
                material => Toggle(material, "_CubeMapEnabled", "_CUBEMAP"),
                "_CubeMapMask");
        }

        /// <summary>
        /// Q2 backlight (P10-AT-225): the color texture moves at
        /// selector 0. The harness lights the subject from the front, so
        /// the case turns the directivity, the border, the view strength
        /// and the shadow off, which leaves the backlight on the lit side.
        /// </summary>
        [Test]
        public void BacklightSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "backlight",
                material =>
                {
                    Toggle(material, "_BacklightEnabled", "POI_BACKLIGHT");
                    material.SetFloat("_BacklightDirectivity", 0f);
                    material.SetFloat("_BacklightBorder", 0f);
                    material.SetFloat("_BacklightViewStrength", 0f);
                    material.SetFloat("_BacklightReceiveShadow", 0f);
                },
                "_BacklightColorTex");
        }

        /// <summary>
        /// Q7 vertex basics (P10-AT-240, P10-AT-242): the basics mask and
        /// the height mask move at selector 0. The vertex stage samples
        /// both at the rewritten UV0, so the moved vertices land where the
        /// source put them. The offsets stay small: a large offset folds
        /// the rim, where the fragment stage then reads mip levels past
        /// the two protected ones, which may blend across the page border
        /// by design (with three protected levels a large offset also
        /// rendered within 1).
        /// </summary>
        [Test]
        public void VertexBasicsSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "vertex basics",
                material =>
                {
                    Poiyomi100VertexAudioRoutesTests.VertexBasics(material);
                    material.SetVector(
                        "_VertexManipulationLocalTranslation",
                        new Vector4(0.02f, 0.01f, 0f, 1f));
                    material.SetFloat("_VertexManipulationHeight", 0.02f);
                },
                "_VertexBasicsMask",
                "_VertexManipulationHeightMask");
        }

        // --- Falsifier 38: a bound read follows rewritten UV0 when UV1 is absent ---
        // Exercise the real build and both renders, not just material classification.
        [Test]
        public void BoundMasksNeedTheirOwnUvOne(
            [Values(false, true)] bool twoPass,
            [Values(false, true)] bool vertex,
            [Values(false, true)] bool present)
        {
            var masks = vertex
                ? new[] { "_VertexBasicsMask", "_VertexManipulationHeightMask" }
                : new[] { "_BacklightColorTex" };
            var selector = vertex ? "VertexBasicsMaskUV" : "_BacklightColorTexUV";
            RunCase(
                twoPass,
                vertex ? "bound vertex masks" : "bound backlight",
                material =>
                {
                    if (vertex)
                    {
                        Poiyomi100VertexAudioRoutesTests.VertexBasics(material);
                        material.SetVector(
                            "_VertexManipulationLocalTranslation",
                            new Vector4(0.02f, 0.01f, 0f, 1f));
                        material.SetFloat("_VertexManipulationHeight", 0.02f);
                        material.SetFloat("_VertexManipulationHeightMaskUV", 1f);
                    }
                    else
                    {
                        Toggle(material, "_BacklightEnabled", "POI_BACKLIGHT");
                        material.SetFloat("_BacklightDirectivity", 0f);
                        material.SetFloat("_BacklightBorder", 0f);
                        material.SetFloat("_BacklightViewStrength", 0f);
                        material.SetFloat("_BacklightReceiveShadow", 0f);
                    }

                    material.SetFloat(selector, 1f);
                },
                Array.Empty<string>(), masks, false,
                withUvOne: present, missingSelector: present ? null : selector);
        }

        /// <summary>
        /// Q7 look-at (P10-AT-244): the look-at mask moves at selector 0.
        /// The forward direction sits close to the camera, so the turn
        /// stays small, for the reason given at the vertex basics case.
        /// </summary>
        [Test]
        public void LookAtSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "look at",
                material =>
                {
                    Toggle(material, "_VertexLookAtEnabled", "POI_VERTEX_LOOKAT");
                    material.SetVector(
                        "_LookAtRedForwardDirection", new Vector4(0.1f, 0.05f, -1f, 0f));
                },
                "_LookAtMask");
        }

        /// <summary>
        /// Q2 environment rim (P10-AT-221, H19): the mask moves at selector
        /// 0. Use a known reflection instead of the open scene skybox.
        /// Keep the rim below saturation so the mask changes the frame.
        /// </summary>
        [Test]
        public void EnvironmentRimSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "environment rim",
                material =>
                {
                    Toggle(material, "_EnableEnvironmentalRim", "POI_ENVIRORIM");
                    material.SetFloat("_RimEnviroWidth", 1f);
                },
                "_RimEnviroMask");
        }

        /// <summary>
        /// Q2 anisotropy map (P10-AT-211, H19): the map moves at selector 0
        /// under Mochie PBR with GGX anisotropics, full metallic and a mid
        /// smoothness.
        /// </summary>
        [Test]
        public void AnisotropyMapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "anisotropy map",
                material =>
                {
                    Poiyomi100SpecularRoutesTests.MochiePbr(material);
                    Toggle(material, "_GGXAnisotropics", "GGX_ANISOTROPICS");
                    material.SetFloat("_Anisotropy", 1f);
                    material.SetFloat("_MochieMetallicMultiplier", 1f);
                    material.SetFloat("_MochieRoughnessMultiplier", 0.3f);
                },
                "_AnisotropyMap");
        }

        /// <summary>
        /// Q2 stylized specular, lilToon mode, metallic map (P10-AT-219,
        /// H19): the metallic map moves at selector 0 with the inline linear
        /// repeat sampler, under full metallic and smoothness.
        /// </summary>
        [Test]
        public void StylizedLilToonMetallicMapSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "stylized liltoon metallic",
                material =>
                {
                    Poiyomi100SpecularRoutesTests.StylizedLilToon(material);
                    material.SetFloat("_Metallic", 1f);
                    material.SetFloat("_Smoothness", 1f);
                },
                "_MetallicGlossMap");
        }

        /// <summary>
        /// Q7 vertex glitching (P10-AT-245, P10-AT-246, H19): the glitch
        /// mask moves at selector 0 and the glitch map stays bound at its
        /// world height coordinate. The map pan speed and the glitch
        /// interval sit at 0, so the glitch does not follow the clock, and
        /// the threshold at 0 keeps it on. The strength stays small, for the
        /// reason given at the vertex basics case.
        /// </summary>
        [Test]
        public void VertexGlitchingSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "vertex glitching",
                material =>
                {
                    Toggle(material, "_VertexGlitchingEnabled", "POI_VERTEX_GLITCHING");
                    material.SetFloat("_VertexGlitchUseMap", 1f);
                    material.SetFloat("_VertexGlitchMapPanSpeed", 0f);
                    material.SetFloat("_VertexGlitchFrequency", 0f);
                    material.SetFloat("_VertexGlitchThreshold", 0f);
                    material.SetFloat("_VertexGlitchStrength", 0.5f);
                },
                new[] { "_VertexGlitchingMask" },
                new[] { "_VertexGlitchMap" },
                false);
        }

        /// <summary>
        /// Q7 AudioLink (P10-AT-234, H19): the harness has no AudioLink
        /// data, so the decal draws nothing and its color mask cannot
        /// change the frame. The keyword with the decal and the volume
        /// color on other coordinates shares one page set.
        /// </summary>
        [Test]
        public void AudioLinkSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "audiolink",
                material =>
                {
                    Poiyomi100VertexAudioRoutesTests.AudioLink(material);
                    Toggle(material, "_EnableALDecal", "POI_AL_DECAL");
                    material.SetFloat("_ALDecalUV", 1f);
                    Toggle(material, "_EnableVolumeColor", "POI_AL_VOLUMECOLOR");
                    material.SetFloat("_ALVolumeColorUV", 1f);
                },
                Array.Empty<string>(), Array.Empty<string>(), false, withUvOne: true);
        }

        /// <summary>
        /// Q6 distortion (P10-AT-270, P10-AT-271): the distortion writes
        /// only the coordinate slot 7, which no admitted read uses, so a
        /// strong distortion of UV0 leaves the page set as the source. The
        /// fresh flow textures stay bound.
        /// </summary>
        [Test]
        public void DistortionLeavesThePageSetAlone(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "distortion",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Distortion(material);
                    material.SetFloat("_DistortionUvToDistort", 0f);
                    material.SetFloat("_DistortionStrength", 1f);
                    material.SetFloat("_DistortionStrength1", 1f);
                });
        }

        /// <summary>
        /// Q6 parallax (P10-AT-272): a strong parallax on the world
        /// coordinate leaves UV0 and the main texture read alone. The
        /// subject mesh has no tangents, so the height textures cannot
        /// change the frame; their routes have capture tests only.
        /// </summary>
        [Test]
        public void ParallaxOffUvZeroLeavesThePageSetAlone(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "parallax",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Parallax(material);
                    material.SetFloat("_ParallaxUV", 5f);
                    material.SetFloat("_HeightStrength", 1f);
                });
        }

        /// <summary>
        /// Q6 tile discard (P10-AT-275): with no row flag set the discard
        /// reads the tile of UV0 but discards nothing, so the page set
        /// renders as the source.
        /// </summary>
        [Test]
        public void UvTileDiscardWithoutFlagsSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "tile discard", Poiyomi100UvEffectsRoutesTests.UdimDiscard);
        }

        /// <summary>
        /// Q6 dissolve (P10-AT-277 to P10-AT-279): the noise texture sets
        /// the dissolve gradient, the inverted mask scales the amount, the
        /// detail noise moves the soft border, and the dissolved texels
        /// take the dissolve texture. All four move at selector 0. The
        /// cases share one ramp, so the inverted mask keeps the border on
        /// the subject.
        /// </summary>
        [Test]
        public void DissolveSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "dissolve",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Dissolve(material);
                    material.SetFloat("_DissolveType", 1f);
                    material.SetFloat("_DissolveAlpha", 0.4f);
                    material.SetFloat("_DissolveMaskInvert", 1f);
                    material.SetFloat("_DissolveSoftness", 0.1f);
                    material.SetFloat("_DissolveDetailEdgeMask", 1f);
                    material.SetFloat("_DissolveDetailNoiseEnabled", 1f);
                    material.SetFloat("_DissolveDetailStrength", 0.5f);
                },
                "_DissolveNoiseTexture",
                "_DissolveMask",
                "_DissolveToTexture",
                "_DissolveDetailNoise");
        }

        /// <summary>
        /// Q6 pathing (P10-AT-282, P10-AT-284): the path map and the color
        /// map move at selector 0, with point sampling on. The fill time
        /// is pinned, so the frame does not follow the clock, and only the
        /// red path fills.
        /// </summary>
        [Test]
        public void PathingSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "pathing",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Pathing(material);
                    material.SetFloat("_PathPointSampling", 1f);
                    material.SetVector("_PathTime", new Vector4(0.4f, 0.4f, 0.4f, 0.4f));
                    material.SetFloat("_PathTypeR", 0f);
                    material.SetFloat("_PathTypeG", 4f);
                    material.SetFloat("_PathTypeB", 4f);
                    material.SetFloat("_PathTypeA", 4f);
                    material.SetColor("_PathColorR", new Color(1f, 1f, 1f, 0.6f));
                },
                "_PathingMap",
                "_PathingColorMap");
        }

        /// <summary>
        /// Q6 truchet (P10-AT-285 to P10-AT-287): the pattern runs on the
        /// world coordinate, the mask moves at selector 0, and the truchet
        /// texture stays bound at the cell coordinate.
        /// </summary>
        [Test]
        public void TruchetSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "truchet",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Truchet(material);
                    material.SetFloat("_TruchetUV", 5f);
                    material.SetFloat("_TruchetThiccness", 0.25f);
                },
                new[] { "_TruchetMask" },
                new[] { "_TruchetTex" },
                false);
        }

        /// <summary>
        /// Q6 voronoi (P10-AT-288, P10-AT-289): the cells run in local
        /// space, and the mask and the edge noise move at selector 0.
        /// </summary>
        [Test]
        public void VoronoiSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "voronoi",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.Voronoi(material);
                    material.SetFloat("_VoronoiSpace", 0f);
                    material.SetFloat("_VoronoiBlend", 1f);
                    material.SetFloat("_VoronoiOuterEmissionStrength", 1f);
                    material.SetFloat("_VoronoiInnerEmissionStrength", 1f);
                    material.SetFloat("_VoronoiNoiseIntensity", 1f);
                },
                "_VoronoiMask",
                "_VoronoiNoise");
        }

        /// <summary>
        /// Q6 video effects (P10-AT-294): the OLED screen turns the color
        /// grey, and the screen mask moves at selector 0 and limits it.
        /// </summary>
        [Test]
        public void VideoEffectsSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "video effects",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.VideoEffects(material);
                    material.SetFloat("_VideoType", 3f);
                    material.SetFloat("_VideoSaturation", -1f);
                },
                "_VideoMaskTexture");
        }

        /// <summary>
        /// Q6 text (P10-AT-295, P10-AT-296): with every text layer off,
        /// the keyword adds no read of UV0, and the fresh glyphs stay
        /// bound.
        /// </summary>
        [Test]
        public void TextWithItsLayersOffSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "text", Poiyomi100UvEffectsRoutesTests.Text);
        }

        /// <summary>
        /// Q6 depth FX (P10-AT-297, P10-AT-298): the harness camera
        /// renders no depth texture, so the effect returns before its
        /// reads (Poiyomi Toon.shader:35890) and its textures have capture
        /// tests only. The keyword alone shares one page set.
        /// </summary>
        [Test]
        public void DepthFxSharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(
                twoPass,
                "depth fx",
                material =>
                {
                    Poiyomi100UvEffectsRoutesTests.DepthFx(material);
                    material.SetFloat("_DepthColorToggle", 1f);
                });
        }
    }
}
