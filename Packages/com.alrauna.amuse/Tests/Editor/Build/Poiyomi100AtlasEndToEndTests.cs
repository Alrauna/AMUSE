using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The end to end atlas path of the reviewed Poiyomi 10.0.29
    /// route. It mirrors <see cref="PoiyomiReviewedAtlasEndToEndTests"/>
    /// on the installed 10.0.29 shaders. Two materials of one row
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
            string name, Color32 first, Color32 last, int size = 64)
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
                        255);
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
        /// the unit square.
        /// </summary>
        private Mesh NewSubjectMesh()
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
            bool twoPass, string prefix, string[] companions)
        {
            var material = Track(new Material(LoadInstalledTenZeroShader(twoPass)));
            material.SetTexture(
                "_MainTex",
                ImportPatternTexture(
                    prefix + " main",
                    new Color32(210, 45, 45, 255),
                    new Color32(45, 45, 210, 255)));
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
            RunCase(twoPass, caseName, setup, companions, Array.Empty<string>());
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
            string[] bound)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot("AMUSE poiyomi 10 atlas " + caseName);
            AmusePlatformFinishState state = null;
            try
            {
                using var capture = new PoiyomiReviewedFixture();
                var first = NewCaseMaterial(twoPass, caseName + " first", companions);
                var second = NewCaseMaterial(twoPass, caseName + " second", companions);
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
                    var route = AtlasRouteTable.Poiyomi100ReviewedMainColor
                        .CompanionRoutes.Single(entry => entry.Property == companion);
                    Assert.That(
                        route.UseOf(first, false), Is.EqualTo(AtlasRouteUse.Uv0),
                        "the first material must move " + companion);
                }

                foreach (var texture in bound)
                {
                    var route = AtlasRouteTable.Poiyomi100ReviewedMainColor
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

                var firstMesh = NewSubjectMesh();
                var secondMesh = NewSubjectMesh();
                var firstRenderer = NewDomeRenderer(
                    root, caseName + " first", firstMesh, first);
                var secondRenderer = NewDomeRenderer(
                    root, caseName + " second", secondMesh, second);

                using var harness = new PoiyomiRenderHarness(EndToEndFrameSize);
                RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.35f);
                // The first render of each row compiles the variants.
                harness.Render(first, firstMesh);
                harness.Render(second, secondMesh);
                var firstBefore = harness.Render(first, firstMesh);
                var secondBefore = harness.Render(second, secondMesh);
                AssertFrameShowsTheSubject(firstBefore, caseName + " first source");
                AssertFrameShowsTheSubject(secondBefore, caseName + " second source");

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

        [Test]
        public void MainTextureOnlySharesOnePageSet(
            [Values(false, true)] bool twoPass)
        {
            RunCase(twoPass, "main only", material => { });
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
                new[] { "_Matcap" });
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
    }
}
