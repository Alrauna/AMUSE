using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed partial class AtlasEndToEndTests
    {
        private Texture2D IslandTexture(string name, int size, int phase, bool badTail)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int value = ((x / 2 + y / 2 + phase) & 1) == 0 ? 20 : 180;
                if (badTail && x >= size / 2) value += 10;
                pixels[y * size + x] = new Color32((byte)value, (byte)(200 - value), 40, 254);
            }
            return TestTextureImport.WritePng(TempFolder + "/" + name + ".png", size, size, pixels, importer =>
            {
                importer.mipmapEnabled = true;
                importer.sRGBTexture = false;
                importer.isReadable = true;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = size == 512 ? 4 : 0;
            });
        }

        private MeshRenderer IslandFixture(GameObject root, string failure, int limit)
        {
            var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
            using var settings = new SerializedObject(optimizer);
            settings.FindProperty("_protectedMipLevelCount").intValue = 2;
            settings.FindProperty("_maximumAtlasPageSize").intValue = limit;
            settings.FindProperty("_materialMergingEnabled").boolValue = true;
            settings.FindProperty("_allowDrawOrderChange").boolValue = true;
            settings.ApplyModifiedPropertiesWithoutUndo();
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.SupportedShaderGuid));
            var materials = new Material[2];
            for (var i = 0; i < 2; i++)
            {
                var material = materials[i] = Track(new Material(shader));
                material.SetTexture("_MainTex", IslandTexture("island" + i, 512, i, failure == "main mip" && i == 1));
                material.SetFloat("_UseEmission", 1f);
                material.SetColor("_EmissionColor", Color.white);
                material.SetTexture("_EmissionMap", IslandTexture("companion" + i,
                    failure == "companion scale" && i == 1 ? 128 : 256, 1 - i, failure == "companion mip" && i == 1));
            }
            if (failure == "fallback")
                foreach (var material in materials)
                {
                    material.SetFloat("_UseBumpMap", 0);
                    material.SetTexture("_BumpMap", materials[0].GetTexture("_MainTex"));
                }
            var mesh = Track(new Mesh());
            var uv = new List<Vector2>();
            foreach (int start in failure == "overlap" ? new[] { 64, 68, 440 } : new[] { 64, 440 })
            {
                uv.Add(new Vector2(start, start) / 512);
                uv.Add(new Vector2(start, start + 8) / 512);
                uv.Add(new Vector2(start + 8, start) / 512);
            }
            mesh.vertices = uv.Select(v => (Vector3)v).ToArray();
            mesh.uv = uv.ToArray();
            mesh.subMeshCount = 2;
            for (var s = 0; s < 2; s++) mesh.SetTriangles(Enumerable.Range(0, uv.Count).ToArray(), s);
            var renderer = NewQuadRenderer(root, "islands", mesh, materials[0]);
            renderer.sharedMaterials = materials;
            return renderer;
        }

        [TestCase(256)]
        [TestCase(2048)]
        public void IslandLayoutPreservesCompanionFootprintsAndReducesStockSlots(int limit)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = IslandFixture(root, null, limit);
                var sourceMesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var uv = sourceMesh.uv;
                var original = renderer.sharedMaterials;
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var preview = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(2), string.Join(",", preview.Refusals.Select(r => r.Cause + r.Detail)));
                Assert.That(preview.PageSets.Single().PageBytes, Is.LessThan(500000));
                Assert.That(preview.PageSets.Single().IslandLayout, Is.True);
                var pageLine = AmuseReports.AtlasPageLine(0, preview.PageSets.Single().Pages[0]);
                Assert.That(pageLine, Does.Contain("UV islands").And.Contain("exact lower mips"));
                Assert.That(MergePreview.Compute(optimizer, target).MergedSlotCount, Is.EqualTo(2));
                using (var appearance = MaterialAppearance.Capture(optimizer, target, (renderer, 0, original[0])))
                {
                    Assert.That(appearance.Refusal, Is.Null);
                    Assert.That(appearance.After, Is.Not.Null);
                    Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                    Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sourceMesh));
                    Assert.That(sourceMesh.uv, Is.EqualTo(uv));
                }
                var pages = new Dictionary<string, Color32[][]>();
                AtlasPass.PageCheck = (page, plan, sources, count, ledger) =>
                {
                    AtlasPageCheck.Verify(page, plan, sources, count, ledger);
                    pages.Add(page.name, Enumerable.Range(0, page.mipmapCount).Select(m => page.GetPixels32(m)).ToArray());
                };
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(state.AtlasPageSets.Single().PageBytes, Is.EqualTo(preview.PageSets.Single().PageBytes));
                var result = renderer.GetComponent<MeshFilter>().sharedMesh;
                Assert.That(result.vertexCount, Is.EqualTo(12), "two maps of each vertex must split");
                Assert.That(sourceMesh.uv, Is.EqualTo(uv));
                var indices = result.GetTriangles(0);
                var moved = result.uv;
                foreach (var property in new[] { "_MainTex", "_EmissionMap" })
                {
                    var page = (Texture2D)renderer.sharedMaterial.GetTexture(property);
                    var levels = pages[page.name];
                    for (int s = 0; s < 2; s++)
                    {
                        var source = (Texture2D)original[s].GetTexture(property);
                        Assert.That(source, Is.Not.SameAs(page));
                        for (int m = 0; m < source.mipmapCount; m++)
                        {
                            var from = source.GetPixels32(m);
                            int level = Math.Min(m, levels.Length - 1);
                            int w = Math.Max(1, page.width >> level), h = Math.Max(1, page.height >> level);
                            int n = Math.Max(1, source.width >> m);
                            for (int i = 0; i < uv.Length; i++)
                            {
                                var p = moved[indices[s * uv.Length + i]];
                                if (m == 0 && i % 3 != 0)
                                {
                                    var a = moved[indices[s * uv.Length + i - i % 3]];
                                    Assert.That(Vector2.Scale(p - a, new Vector2(w, h)), Is.EqualTo((uv[i] - uv[i - i % 3]) * n));
                                }
                                int radius = m < 2 ? (property == "_MainTex" ? 16 : 1) : 0;
                                for (int j = -radius; j <= radius; j++)
                                {
                                    int x = (int)(p.x * w) + j, y = (int)(p.y * h) + j / 2;
                                    int u = (int)(uv[i].x * n) + j, v = (int)(uv[i].y * n) + j / 2;
                                    Assert.That(levels[level][y * w + x], Is.EqualTo(from[v * n + u]), property + " at mip " + m);
                                }
                            }
                        }
                    }
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandLayoutKeepsStockWhenPagesOnlyReproduceExistingSharing()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_materialMergingEnabled\":true,\"_maximumAtlasPageSize\":80}", optimizer);
                var a = NewAdmittedLilToonMaterial("stock a", Color.red, Color.white);
                var b = NewAdmittedLilToonMaterial("stock b", Color.blue, Color.white);
                var mesh = Track(NewQuadMesh());
                mesh.subMeshCount = 4;
                for (int i = 1; i < 4; i++) mesh.SetTriangles(mesh.GetTriangles(0), i);
                var renderer = NewQuadRenderer(root, "stock", mesh, a);
                renderer.sharedMaterials = new[] { a, a, b, b };
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                Assert.That(AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider()).AtlasedSlotCount, Is.Zero);
                Assert.That(MergePreview.Compute(optimizer, target).MergedSlotCount, Is.EqualTo(4));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAddedBytes, Is.Zero);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(new[] { a, b }));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandLayoutProjectsThePrivateAtlasMeshAcrossAProtectedAlias()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = IslandFixture(root, null, 256);
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var alias = NewQuadRenderer(root, "alias", mesh, renderer.sharedMaterial);
                alias.sharedMaterials = renderer.sharedMaterials;
                JsonUtility.FromJsonOverwrite("{\"_protect\":true}", alias.gameObject.AddComponent<AmuseMaterialPolicy>());
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var preview = MergePreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget);
                Assert.That(preview.MergedSlotCount, Is.EqualTo(2));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(alias.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(alias.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(state.MergeAddedBytes, Is.Zero);
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IslandLayoutKeepsUnrelatedVisibilityOrStreamingApart(bool streaming)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                AddPartnerQuad(root, "visible");
                var second = AddPartnerQuad(root, "second");
                if (streaming)
                {
                    var texture = (Texture2D)second.sharedMaterial.GetTexture("_MainTex");
                    var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
                    importer.streamingMipmaps = true;
                    importer.SaveAndReimport();
                    Assert.That(texture.streamingMipmaps, Is.True);
                }
                else second.enabled = false;
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                Assert.That(AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget,
                    AtlasBudgetLimits.Provider()).AtlasedSlotCount, Is.Zero);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAddedBytes, Is.Zero);
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandLayoutRejectsAChangedUvInsideTheCapturedBounds()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = IslandFixture(root, null, 256);
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var original = renderer.sharedMaterials;
                AtlasPass.PageCheck = (page, plan, sources, count, ledger) =>
                {
                    AtlasPageCheck.Verify(page, plan, sources, count, ledger);
                    var uv = mesh.uv;
                    uv[1] = uv[4];
                    mesh.uv = uv;
                };
                var changed = new System.Text.RegularExpressions.Regex("Atlas inputs changed");
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, changed);
                UnityEngine.TestTools.LogAssert.Expect(LogType.Exception, changed);
                BuildContext context = null;
                // CaptureErrors intercepts NDMF errors instead of failing the context.
                var reports = ErrorReport.CaptureErrors(() => context = Build(root));
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(reports, Is.Not.Empty);
                Assert.That(state.AtlasPageCount, Is.Zero);
                Assert.That(state.AtlasPageSets, Is.Empty);
                Assert.That(state.AmuseOwnedObjects, Is.Empty);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IslandLayoutCompetingRectangleValidatesItsWholeTailAfterSplitRefusal(bool corrupt)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = IslandFixture(root, "overlap", 2048);
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(2));
                Assert.That(preview.PageSets.Single().IslandLayout, Is.False);
                Assert.That(AmuseReports.AtlasPageLine(0, preview.PageSets.Single().Pages[0]),
                    Does.Contain("Rectangles").And.Contain("exact lower mips"));
                AtlasPass.PageCheck = (page, plan, sources, count, ledger) =>
                {
                    AtlasPageCheck.Verify(page, plan, sources, count, ledger);
                    if (corrupt && page.name.Contains("_EmissionMap"))
                    {
                        page.SetPixel(0, 0, Color.red, page.mipmapCount - 1);
                        page.Apply(false);
                    }
                };
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(corrupt ? 0 : 2));
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(corrupt ? 2 : 1));
                if (corrupt) Assert.That(state.AtlasUseRefusals.First().Cause, Is.EqualTo(AtlasUseRefusal.Layout));
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase(true, true)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        [TestCase(true, false)]
        public void IslandLayoutRequiresTheFallbackToReadTheRelocatedEmissionUv(bool disconnected, bool overrideUv)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                // The legacy one-component contract only protects the
                // configured mips; a differing tail is legal there.
                var renderer = IslandFixture(root, disconnected ? null : "main mip", 2048);
                var original = renderer.sharedMaterials;
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                if (!disconnected)
                    for (int i = 0; i < 2; i++) mesh.SetTriangles(new[] { 0, 1, 2 }, i);
                mesh.uv2 = mesh.uv.Select(v => Vector2.one - v).ToArray();
                foreach (var material in original) material.SetOverrideTag("VRCFallback", "toonstandard");
                if (overrideUv)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_EmissionUV", 1);
                    renderer.SetPropertyBlock(block);
                }
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(overrideUv ? 0 : 2));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(preview.AtlasedSlotCount));
                if (overrideUv)
                {
                    Assert.That(state.AtlasUseRefusals.First().Detail, Does.Contain("_EmissionUV"));
                    Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                    Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase("main mip", 100000)]
        [TestCase("companion mip", 100000)]
        [TestCase("main mip", 250000)]
        [TestCase("companion mip", 250000)]
        [TestCase("fallback", 250000)]
        public void IslandLayoutOverflowCannotDowngradeTheSurvivorsProof(string failure, int allowance)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = OverflowFixture(root, failure, allowance);
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var original = renderer.sharedMaterials;
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var preview = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.Zero);
                Assert.That(MergePreview.Compute(optimizer, target).MergedSlotCount, Is.Zero);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAddedBytes, Is.Zero);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                foreach (var refusals in new[] { preview.Refusals, state.AtlasUseRefusals })
                {
                    Assert.That(refusals.Count, Is.EqualTo(3));
                    foreach (var refusal in refusals.Where(r => r.Slot < 2))
                    {
                        Assert.That(refusal.Cause, Is.EqualTo(AtlasUseRefusal.Layout));
                        Assert.That(refusal.Detail, Does.Contain(failure == "fallback" ? "_BumpMap" : "mip"));
                    }
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        private MeshRenderer OverflowFixture(GameObject root, string failure, int allowance)
        {
            var renderer = IslandFixture(root, failure, 256);
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            mesh.subMeshCount = 3;
            mesh.SetTriangles(mesh.GetTriangles(0), 2);
            for (int i = 0; i < 2; i++) mesh.SetTriangles(new[] { 0, 1, 2 }, i);
            var overflow = Track(new Material(renderer.sharedMaterial));
            overflow.SetTexture("_MainTex", IslandTexture("overflow", 512, 0, false));
            renderer.sharedMaterials = renderer.sharedMaterials.Concat(new[] { overflow }).ToArray();
            AtlasBudgetLimits.Provider = () => new AtlasBudgetLimits(5, 4, allowance, 4294967296L);
            return renderer;
        }

        [Test]
        public void IslandLayoutOverflowSurvivorsStillPayForTheExactRectangularProof()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = OverflowFixture(root, null, 100000);
                var original = renderer.sharedMaterials;
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.Zero);
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                Assert.That(state.AtlasAddedBytes, Is.Zero);
                foreach (var refusals in new[] { preview.Refusals, state.AtlasUseRefusals })
                {
                    Assert.That(refusals.Count, Is.EqualTo(3));
                    foreach (var refusal in refusals)
                    {
                        Assert.That(refusal.Cause, Is.EqualTo(AtlasUseRefusal.AvatarBudget));
                        Assert.That(refusal.ValueBytes, Is.EqualTo(refusal.Slot == 2 ? 436904 : 218456));
                        Assert.That(refusal.LimitBytes, Is.EqualTo(100000));
                    }
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandLayoutKeepsAnAffordableOneComponentSubsetAndPricesTheOverflowSeparately()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = OverflowFixture(root, null, 250000);
                var overflow = renderer.sharedMaterials.Last();
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(2));
                Assert.That(preview.PageSets.Single().PageBytes, Is.EqualTo(218456));
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(2));
                Assert.That(state.AtlasPageSets.Single().PageBytes, Is.EqualTo(218456));
                Assert.That(renderer.sharedMaterials.Last(), Is.SameAs(overflow));
                foreach (var refusal in new[] { preview.Refusals.Single(), state.AtlasUseRefusals.Single() })
                {
                    Assert.That(refusal.Slot, Is.EqualTo(2));
                    Assert.That(refusal.Cause, Is.EqualTo(AtlasUseRefusal.AvatarBudget));
                    Assert.That(refusal.ValueBytes, Is.EqualTo(436904), "Do not add the mutually exclusive smaller page.");
                    Assert.That(refusal.LimitBytes, Is.EqualTo(250000));
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void IslandLayoutReportsTheBudgetForTheLayoutThatFits()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                IslandFixture(root, null, 256);
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                JsonUtility.FromJsonOverwrite("{\"_extraMemoryMegabytes\":0}", optimizer);
                var preview = AtlasPreview.Compute(optimizer, PlatformAlphaSamplingPolicy.DesktopTarget, AtlasBudgetLimits.Provider());
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.AtlasAddedBytes, Is.Zero);
                foreach (var refusals in new[] { preview.Refusals, state.AtlasUseRefusals })
                {
                    Assert.That(refusals.Count, Is.EqualTo(2));
                    foreach (var refusal in refusals)
                    {
                        Assert.That(refusal.Cause, Is.EqualTo(AtlasUseRefusal.AvatarBudget));
                        Assert.That(refusal.ValueBytes, Is.GreaterThan(0).And.LessThan(500000));
                        Assert.That(refusal.LimitBytes, Is.Zero);
                    }
                }
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }

        [TestCase("overlap")]
        [TestCase("fallback")]
        [TestCase("companion scale")]
        [TestCase("companion mip")]
        [TestCase("main mip")]
        [TestCase("corrupt tail")]
        [TestCase("corrupt transition")]
        [TestCase("corrupt oblique")]
        [TestCase("off")]
        [TestCase("fallback", 2048)]
        [TestCase("main mip", 2048)]
        [TestCase("companion mip", 2048)]
        public void IslandLayoutWithdrawsUnsafeGroupsWithoutSpendingOrMerging(string failure, int limit = 256)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = NewAtlasOnlyRoot();
            AmusePlatformFinishState state = null;
            try
            {
                var renderer = IslandFixture(root, failure, limit);
                var original = renderer.sharedMaterials;
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var optimizer = root.GetComponent<AmuseAvatarOptimizer>();
                if (failure == "off") JsonUtility.FromJsonOverwrite("{\"_atlasingEnabled\":false}", optimizer);
                var target = PlatformAlphaSamplingPolicy.DesktopTarget;
                var preview = AtlasPreview.Compute(optimizer, target, AtlasBudgetLimits.Provider());
                var corrupt = failure.StartsWith("corrupt", StringComparison.Ordinal);
                Assert.That(preview.AtlasedSlotCount, Is.EqualTo(corrupt ? 2 : 0));
                Assert.That(MergePreview.Compute(optimizer, target).MergedSlotCount, Is.EqualTo(corrupt ? 2 : 0));
                var touched = false;
                AtlasPass.PageCheck = (page, plan, sources, count, ledger) =>
                {
                    AtlasPageCheck.Verify(page, plan, sources, count, ledger);
                    if (page.name.Contains("_EmissionMap") == (failure == "corrupt oblique")) return;
                    touched = true;
                    if (failure == "corrupt transition")
                    {
                        page.filterMode = FilterMode.Point;
                        return;
                    }
                    if (failure == "corrupt oblique")
                    {
                        page.anisoLevel = 0;
                        return;
                    }
                    page.SetPixels32(new[] { new Color32(255, 0, 0, 0) }, page.mipmapCount - 1);
                    page.Apply(false);
                };
                var context = Build(root);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(touched, Is.EqualTo(corrupt));
                Assert.That(state.AtlasPageSets, Is.Empty);
                Assert.That(state.AtlasAddedBytes, Is.Zero);
                Assert.That(state.MergedUseCount, Is.Zero);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(original));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                if (failure == "fallback")
                    Assert.That(state.AtlasUseRefusals.First().Detail, Does.Contain("_BumpMap"));
                if (failure.Contains("mip") || corrupt || failure == "overlap")
                    Assert.That(state.AtlasUseRefusals.Any(r => r.Detail.IndexOf(failure == "overlap" ? "overlap" : "mip",
                        StringComparison.OrdinalIgnoreCase) >= 0), Is.True);
            }
            finally { DestroyGenerated(state); UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
