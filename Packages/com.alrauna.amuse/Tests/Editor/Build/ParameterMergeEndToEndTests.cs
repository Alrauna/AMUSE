using System.Linq;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Editor.DryRun;
using UnityEditor;
using NUnit.Framework;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEngine.Rendering;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class ParameterMergeEndToEndTests : SurfaceFixture
    {
        [TestCase(false, false, 1), TestCase(false, true, 2), TestCase(true, false, 2), TestCase(true, true, 1)]
        public void SeparatePartsShareAnOutputButKeepTheirOwnLookAndSlots(bool skin, bool pages, int quality)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false, 2, pages, quality);
            var parts = SeparateParts(skin);
            var inputs = parts.Select(UnityRendererGeometryExtractor.SharedMeshOf).ToArray();
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            var preview = MergePreview.Compute(settings, target);
            Assert.That(preview.DirectSlots, Is.Zero);
            Assert.That(preview.ConditionalSlots, Is.Zero);
            Assert.That(preview.MappedParameterBytes, Is.EqualTo(8));
            Assert.That(preview.ParameterLines.Single(), Does.Contain("Sharing alone saves no slots."));
            for (int i = 0; i < 2; i++)
            {
                using var pictures = MaterialAppearance.Capture(settings, target, (parts[i], 0, originals[i]));
                Assert.That(pictures.Refusal, Is.Null);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(pictures.Before.GetPixels32(), pictures.After.GetPixels32()),
                    Is.LessThanOrEqualTo(1));
            }
            var state = Build();
            Assert.That(state.MappedParameterBytes, Is.EqualTo(preview.MappedParameterBytes));
            Assert.That(state.MergeGroups, Is.Empty);
            Assert.That(parts[0].sharedMaterial, Is.SameAs(parts[1].sharedMaterial));
            for (int i = 0; i < 2; i++)
            {
                Assert.That(parts[i].sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(UnityRendererGeometryExtractor.SharedMeshOf(parts[i]), Is.Not.SameAs(inputs[i]));
                Assert.That(inputs[i].uv, Is.EqualTo(mesh.uv));
                Assert.That(originals[i].GetFloat("_ShadowStrength"), Is.EqualTo(i == 0 ? .1f : .9f).Within(.00001));
            }
        }

        [Test]
        public void ChangingOnePageMemberDuringAcquisitionLeavesBothRenderersAlone()
        {
            SettingsGroup(false, 2, true);
            var parts = SeparateParts(false);
            var inputs = parts.Select(UnityRendererGeometryExtractor.SharedMeshOf).ToArray();
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new List<Object>();
            bool changed = false;
            try
            {
                Assert.Throws<System.InvalidOperationException>(() => AtlasPass.Prepare(root, state, settings, pending, Acquire, out _));
                Assert.That(changed, Is.True);
                Assert.That(parts.Select(r => r.sharedMaterial), Is.EqualTo(originals));
                Assert.That(parts.Select(UnityRendererGeometryExtractor.SharedMeshOf), Is.EqualTo(inputs));
            }
            finally { foreach (var item in pending) if (item != null) Object.DestroyImmediate(item); }

            bool Acquire(Texture2D texture, int levels, out AtlasSourceImage image)
            {
                changed = true;
                originals[1].SetFloat("_ShadowStrength", .5f);
                return AtlasSourceImage.ReadResident(texture, levels, out image);
            }
        }

        // --- Falsifier 3: preview must not require atlas pages or show an unmodified after view. ---
        [TestCase(false), TestCase(true)]
        public void InspectionShowsTheActualStandaloneGroupAndDoesNotAlterSources(bool poi)
        {
            SettingsGroup(poi, 3);
            ThreeTriangles();
            Consent("\"_allowSimplerFallback\":true");
            originals[0].SetColor("_Color", Color.red);
            originals[1].SetColor("_Color", Color.green);
            originals[2].SetColor("_Color", Color.blue);
            var target = BuildTarget.StandaloneWindows64;
            var key = MergePreview.InputKey(settings, target);
            Assert.That(AtlasPreview.Compute(settings, target, AtlasBudgetLimits.Production).BannerSentence, Is.Not.Null);
            int Count<T>() where T : Object => Resources.FindObjectsOfTypeAll<T>().Length;
            var before = (Count<Material>(), Count<Mesh>(), Count<Texture2D>(), Count<Shader>());
            var first = MergePreview.Compute(settings, target);
            Assert.That(first.DirectSlots, Is.EqualTo(2));
            Assert.That(first.Groups.Single().Uses.Count, Is.EqualTo(3));
            Assert.That(first.ParameterSlots.Count, Is.EqualTo(3));
            Assert.That(first.NativeSlots, Is.Empty);
            Assert.That(first.MappedParameterBytes, Is.EqualTo(12));
            var summary = first.ParameterLines.Single();
            Assert.That(summary, Does.Contain("_Color").And.Contain("_ShadowStrength").And.Contain("UV0.z"));
            Assert.That(summary, Does.Contain("1 x 3 UNorm8").And.Contain("12 bytes").And.Contain("Pending build verification."));
            Assert.That(summary, Does.Contain("Simpler fallback: slot 0 supplies _Color"));
            Assert.That(MergePreview.Compute(settings, target).ParameterLines, Is.EqualTo(first.ParameterLines));
            Assert.That((Count<Material>(), Count<Mesh>(), Count<Texture2D>(), Count<Shader>()), Is.EqualTo(before));
            Assert.That(MergePreview.InputKey(settings, target), Is.EqualTo(key));
            var use = first.ParameterSlots.Single(s => s.Slot == 1);
            var originalShaders = Resources.FindObjectsOfTypeAll<Shader>().Where(s => s.name.StartsWith(MergeShaderSource.ShaderNamePrefix)).ToArray();
            using (var pictures = MaterialAppearance.Capture(settings, target, use))
            {
                Assert.That(pictures.Refusal, Is.Null);
                var pixels = pictures.Before.GetPixels32();
                Assert.That(pixels.Any(c => c.g > c.r + 30), Is.True);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(pixels, pictures.After.GetPixels32()), Is.LessThanOrEqualTo(1));
            }
            Assert.That(Resources.FindObjectsOfTypeAll<Shader>().Where(s => s.name.StartsWith(MergeShaderSource.ShaderNamePrefix)),
                Is.EquivalentTo(originalShaders));
            Consent("\"_mapShaderSettings\":false");
            using var stale = MaterialAppearance.Capture(settings, target, use);
            Assert.That(stale.After, Is.Null);
            Assert.That(stale.Refusal, Is.Not.Null);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
        }

        // --- Falsifier 2: a proved mapping must reach the real merge pass, not just its preview. ---
        [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
        public void ThreeDistinctMaterialsPublishOneSettingsTableAndOneDraw(bool poi, bool pages)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi, 3, pages);
            ThreeTriangles();
            Assert.That(originals.Distinct().Count(), Is.EqualTo(3));
            Assert.That(MappedOffers(pages).ParameterOffers.Values.Single().Direct, Is.EqualTo(2));
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.EqualTo(2));
            if (pages)
            {
                var page = AtlasPreview.Compute(settings, BuildTarget.StandaloneWindows64, AtlasBudgetLimits.Production);
                Assert.That(page.PageSets.Single().SurfaceSummary, Does.Contain("Mapped shader settings").And.Contain("Pending build verification."));
            }
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var output = renderer.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(output.subMeshCount, Is.EqualTo(1));
            Assert.That(output.GetIndexCount(0), Is.EqualTo(9));
            Assert.That(output.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(pages ? 2 : 3));
            var table = renderer.sharedMaterial.GetTexture(ParameterProgram.Table) as Texture2D;
            Assert.That(table, Is.Not.Null);
            Assert.That(table.width, Is.EqualTo(1));
            Assert.That(table.height, Is.EqualTo(3));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(12));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(preview.MappedParameterBytes));
            if (pages) Assert.That(state.AtlasPageSets.Single().SurfaceSummary, Does.Contain("Atlas regions").And.Not.Contain("Pending"));
            Assert.That(state.ParameterLines.Single(), Does.Contain("Mapped shader settings").And.Not.Contain("Pending"));
            Debug.Log($"Mapped example poi={poi} pages={pages}: table={state.MappedParameterBytes} mesh={MeshStorage.Bytes(output)} slots=3->1");
            Assert.That(state.AtlasPageCount, Is.EqualTo(pages ? 1 : 0));
            Assert.That(state.AtlasAdmittedUseCount, Is.EqualTo(pages ? 3 : 0));
            Assert.That(state.ReachedAtlasAnalysis, Is.EqualTo(pages));
            Assert.That(state.MergeGroups.Single().DirectSlotReduction, Is.EqualTo(2));
            Assert.That(state.NativeAddedBytes, Is.Zero);
            Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(2));
            Assert.That(mesh.subMeshCount, Is.EqualTo(3));
            Assert.That(originals.All(m => !m.HasProperty(ParameterProgram.Table)), Is.True);
        }

        [TestCase(false), TestCase(true)]
        public void AnAuthorizedTintBakeBeatsASimplerFallbackForTheSameSaving(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi, 2, true);
            originals[0].SetColor("_Color", new Color(1, .5f, .5f, 1));
            originals[1].SetColor("_Color", new Color(.5f, 1, .5f, 1));
            Consent("\"_allowSimplerFallback\":true,\"_bakeNativeTextures\":true,\"_baseFallbackRgbSteps\":8");
            var analysis = Analyze();
            Assert.That(analysis.ParameterOffers.Values.Any(o => (o.Changes & SurfaceChanges.Tint) != 0), Is.True);
            Assert.That(analysis.Parameters.Winners.Single().Layout.Fallback, Is.Empty);
            var expected = Fallback();
            var state = Build();
            Assert.That(state.MappedParameterBytes, Is.EqualTo(8));
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.GetColor("_Color"), Is.EqualTo(Color.white));
            Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected, Fallback()), Is.LessThanOrEqualTo(4));

            Color32[] Fallback()
            {
                var current = renderer.sharedMaterials;
                try
                {
                    renderer.sharedMaterials = current.Select(m =>
                    {
                        var fallback = scope.Track(new Material(Shader.Find("Standard")));
                        fallback.SetTexture("_MainTex", m.GetTexture("_MainTex"));
                        fallback.SetColor("_Color", m.GetColor("_Color"));
                        return fallback;
                    }).ToArray();
                    return AtlasEndToEndTests.RenderQuad(renderer);
                }
                finally { renderer.sharedMaterials = current; }
            }
        }

        [TestCase(false), TestCase(true)]
        public void AStockAlternativeKeepsTheOriginalShaderWhenItSavesTheSameSlots(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi, 2, true);
            foreach (var m in originals) m.SetFloat("_ShadowStrength", 1);
            originals[1].SetColor("_Color", new Color(.5f, 1, .5f, 1));
            Consent("\"_allowSimplerFallback\":true,\"_bakeNativeTextures\":true,\"_baseFallbackRgbSteps\":8");
            Assert.That(Analyze().ParameterOffers, Is.Not.Empty);
            var state = Build();
            Assert.That(state.MappedParameterBytes, Is.Zero);
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.shader, Is.SameAs(originals[0].shader));
        }

        [TestCase(false), TestCase(true)]
        public void RemovingMappingOrOnlyItsFallbackPermissionInvalidatesTheRightPart(bool fallback)
        {
            SettingsGroup(false, 2, false);
            Consent("\"_allowSimplerFallback\":true");
            if (fallback) originals[0].SetColor("_Color", Color.red);
            var target = BuildTarget.StandaloneWindows64;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.EqualTo(1));
            Consent("\"_allowSimplerFallback\":false");
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.EqualTo(fallback ? 0 : 1));
            Consent("\"_mapShaderSettings\":false");
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
        }

        [TestCase(false), TestCase(true)]
        public void FallbackUsesTheFirstSourceOnlyWithSeparatePermission(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi);
            var normal = Image("normal", linear: true);
            for (int i = 0; i < 2; i++)
            {
                var m = originals[i];
                m.SetTexture("_BumpMap", normal);
                if (!poi) m.SetFloat("_UseBumpMap", 1);
                m.SetFloat("_BumpScale", i == 0 ? 1.5f : .5f);
                if (poi)
                {
                    m.SetFloat("_MochieBRDF", 1);
                    m.EnableKeyword("MOCHIE_PBR");
                    m.SetFloat("_MochieRoughnessMultiplier", i == 0 ? .8f : .2f);
                    m.SetFloat("_MochieMetallicMultiplier", i == 0 ? .3f : 0);
                    m.SetFloat("_EnableRimLighting", 1);
                    m.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
                    m.SetFloat("_RimStrength", i == 0 ? .7f : .1f);
                }
                else
                {
                    m.SetFloat("_UseReflection", 1);
                    m.SetFloat("_Smoothness", i == 0 ? .8f : .2f);
                    m.SetFloat("_Metallic", i == 0 ? .3f : 0);
                }
            }
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
            var refused = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(refused.ParameterSlots, Is.Empty);
            Assert.That(refused.ParameterLines.All(l => l.Contains("Allow Simpler Fallback")), Is.True);
            Assert.That(refused.ParameterLines.Count, Is.EqualTo(2));
            Consent("\"_allowSimplerFallback\":true");
            var offer = MappedOffers(false).ParameterOffers.Values.Single();
            Assert.That(offer.Layout.Fallback, Does.Contain("_BumpScale"));
            if (!poi) Assert.That(offer.Layout.Fallback, Does.Contain("_Metallic"));
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var result = renderer.sharedMaterial;
            Assert.That(result.GetFloat("_BumpScale"), Is.EqualTo(1.5f));
            Assert.That(result.GetTag("VRCFallback", false), Is.EqualTo("Standard"));
            Assert.That(result.GetTexture("_BumpMap"), Is.SameAs(normal));
            Assert.That(result.GetColor("_Color").a, Is.EqualTo(originals[0].GetColor("_Color").a));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(offer.Layout.Payload.Count));
            Assert.That(originals[1].GetFloat("_BumpScale"), Is.EqualTo(.5f));
        }

        [TestCase(false), TestCase(true)]
        public void SettingsAndBothRoutedTexturesSurviveTheSamePage(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi, 2, true);
            Lighting(poi, 3);
            originals[1].SetFloat("_ShadowStrength", .25f);
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var m = renderer.sharedMaterial;
            Assert.That(m.GetTexture(ParameterProgram.Table), Is.Not.Null);
            Assert.That(m.GetTexture(SurfaceProgram.MaskB), Is.SameAs(originals[1].GetTexture(SurfaceRecipe.Shadow)));
            Assert.That(m.GetTextureScale(SurfaceProgram.LightB), Is.EqualTo(new Vector2(2, 1)));
            Assert.That(m.GetTextureOffset(SurfaceProgram.LightB), Is.EqualTo(new Vector2(.25f, 0)));
            Assert.That(state.AtlasPageCount, Is.EqualTo(1));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(8));
        }

        [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
        public void DifferentHeadersShareOnlyTheTableWhileEqualHeadersShareTheMaterial(bool poi, bool differentHeader)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi);
            var part = new GameObject("other");
            part.transform.SetParent(root.transform);
            var other = part.AddComponent<MeshRenderer>();
            part.AddComponent<MeshFilter>().sharedMesh = scope.Track(Object.Instantiate(mesh));
            var copies = originals.Select(m => scope.Track(new Material(m))).ToArray();
            copies[0].SetFloat("_ShadowStrength", .25f);
            copies[1].SetFloat("_ShadowStrength", .75f);
            if (differentHeader) foreach (var copy in copies) copy.SetFloat("_StencilRef", 9);
            other.sharedMaterials = copies;
            var state = Build();
            Assert.That(state.MappedParameterBytes, Is.EqualTo(differentHeader ? 8 : 16));
            Assert.That(state.AtlasedSlots, Is.EquivalentTo(new[] { 0, 1, 2, 3 }));
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(other.sharedMaterials.Length, Is.EqualTo(1));
            var a = renderer.sharedMaterial;
            var b = other.sharedMaterial;
            if (!differentHeader)
            {
                Assert.That(a, Is.SameAs(b));
                Assert.That(a.GetTexture(ParameterProgram.Table).height, Is.EqualTo(4));
                return;
            }
            Assert.That(a, Is.Not.SameAs(b));
            Assert.That(a.shader, Is.SameAs(b.shader));
            Assert.That(a.GetTexture(ParameterProgram.Table), Is.SameAs(b.GetTexture(ParameterProgram.Table)));
            Assert.That(a.GetVector(ParameterProgram.Min + 0), Is.Not.EqualTo(b.GetVector(ParameterProgram.Min + 0)));
        }

        [TestCase("controller"), TestCase("color"), TestCase("policy"), TestCase("mesh"), TestCase("optimizer"), TestCase("animation")]
        public void ChangesDuringReadbackAbortBeforeAnyRendererAssignment(string change)
        {
            SettingsGroup(false, 2, true);
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new List<Object>();
            bool changed = false;
            try
            {
                Assert.Throws<System.InvalidOperationException>(() =>
                    AtlasPass.Prepare(root, state, settings, pending, Acquire, out _));
                Assert.That(changed, Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
                Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
                Assert.That(state.GeneratedPages, Is.Null);
            }
            finally { foreach (var item in pending) if (item != null) Object.DestroyImmediate(item); }

            bool Acquire(Texture2D texture, int levels, out AtlasSourceImage image)
            {
                if (!changed)
                {
                    changed = true;
                    switch (change)
                    {
                        case "controller": originals[0].SetFloat("_UseShadow", 0); break;
                        case "color": originals[0].SetColor("_ShadowColor", Color.cyan); break;
                        case "policy":
                            var policy = renderer.gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
                            JsonUtility.FromJsonOverwrite("{\"_quality\":1}", policy);
                            break;
                        case "mesh": mesh.vertices = mesh.vertices.Select(v => v * 2).ToArray(); break;
                        case "optimizer": D4rkTestFixture.AddStandard(root); break;
                        case "animation":
                            var clip = scope.Track(new AnimationClip());
                            clip.SetCurve("body", typeof(MeshRenderer), "material._ShadowStrength", AnimationCurve.Linear(0, 0, 1, 1));
                            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "graph", clip));
                            break;
                    }
                }
                return AtlasSourceImage.ReadResident(texture, levels, out image);
            }
        }

        [TestCase("controller"), TestCase("sampler")]
        [TestCase("row"), TestCase("table"), TestCase("range"), TestCase("material"), TestCase("permission"), TestCase("region")]
        public void RegisteredSlotsRejectStaleGeometryAndSameObjectDataChanges(string change)
        {
            SettingsGroup(false, 2, change == "region");
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new List<Object>();
            try
            {
                var output = AtlasPass.Prepare(root, state, settings, pending, AtlasSourceImage.ReadResident, out _,
                    context: new BuildContext(root, null)).Single();
                renderer.GetComponent<MeshFilter>().sharedMesh = output.NewMesh;
                renderer.sharedMaterials = output.NewSlots;
                var material = output.NewSlots[0];
                state.GeneratedPages.Validate();
                switch (change)
                {
                    case "row":
                        var uv = new List<Vector3>();
                        output.NewMesh.GetUVs(0, uv);
                        uv[0] += Vector3.forward;
                        output.NewMesh.SetUVs(0, uv);
                        break;
                    case "table":
                        var table = material.GetTexture(ParameterProgram.Table);
                        var bad = scope.Track(new Texture2D(1, 2, TextureFormat.RGBA32, false, true));
                        bad.SetPixels(new[] { Color.red, Color.clear });
                        bad.Apply(false, true);
                        Graphics.CopyTexture(bad, table);
                        break;
                    case "controller": material.SetFloat("_UseShadow", 0); break;
                    case "sampler": material.GetTexture(ParameterProgram.Table).wrapMode = TextureWrapMode.Repeat; break;
                    case "range": material.SetVector(ParameterProgram.Min + 0, Vector4.one); break;
                    case "material": renderer.sharedMaterials = new[] { material, scope.Track(new Material(material)) }; break;
                    case "permission": Consent("\"_mapShaderSettings\":false"); break;
                    case "region": material.SetVector(ParameterProgram.Rect + 0, Vector4.zero); break;
                }
                Assert.Throws<System.InvalidOperationException>(state.GeneratedPages.Validate);
            }
            finally
            {
                renderer.sharedMaterials = originals;
                renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
                foreach (var item in pending) if (item != null) Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void FrozenWithdrawalRestoresTheSmallerAlternativeAndKeepsIdsStable()
        {
            SettingsGroup(false, 3, true);
            originals[2].SetTexture("_MainTex", originals[0].GetTexture("_MainTex"));
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            var select = AtlasAnalysis.Capture(root, graph, bindings, settings.MaximumAtlasPageSize,
                settings.ProtectedMipLevelCount, AtlasBudgetLimits.Production);
            var baseline = select(null);
            Assert.That(baseline.Parameters.Winners.Single().Orders.Count, Is.EqualTo(3));
            var removed = new HashSet<int>(baseline.ParameterOffers.Values.Where(o => o.PageIndex >= 0).Select(o => o.Group));
            var reduced = select(removed);
            var item = reduced.Parameters.Winners.Single();
            Assert.That(item.Orders, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(item.PageIndex, Is.EqualTo(-1));
            Assert.That(item, Is.SameAs(baseline.ParameterOffers[item.Group]));
            removed.Add(item.Group);
            Assert.That(select(removed).AddedBytes, Is.Zero);
            Assert.That(baseline.Parameters.Winners.Single().Orders.Count, Is.EqualTo(3));
        }

        [Test]
        public void TableOnlyPeakAndNativeRerunHaveSeparateExactLimits()
        {
            SettingsGroup(false);
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            AtlasAnalysisResult Select(int peak) => AtlasAnalysis.Capture(root, graph, bindings, 0, 0,
                new AtlasBudgetLimits(0, 1, 0, peak), pagesEnabled: false)(null);
            var result = Select(24);
            Assert.That(result.ParameterBytes, Is.EqualTo(8));
            Assert.That(result.EditorPeak, Is.EqualTo(24));
            Assert.That(Select(23).AddedBytes, Is.Zero);
            var budget = MaterialSelection.Budget(settings, graph, 100, parameterSpent: result.ParameterBytes);
            Assert.That(budget.Extra, Is.EqualTo(100));
            Assert.That(budget.Parameter, Is.EqualTo(1048576 - 8));
        }

        // --- Falsifier 1: a static slider requires no texture route but must still compile and draw. ---
        [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
        public void MappedInputsDrawWithoutASecondaryRoute(bool poi, bool pages)
        {
            SettingsGroup(poi, 2, pages);
            Consent("\"_allowSimplerFallback\":true");
            originals[0].SetColor("_Color", new Color(1, .3f, .2f, 1));
            originals[1].SetColor("_Color", new Color(.2f, .3f, 1, 1));
            var result = MappedOffers(pages);
            var offer = result.ParameterOffers.Values.Single();
            Assert.That(offer.Direct, Is.EqualTo(1));
            Assert.That(offer.Changes, Is.EqualTo(SurfaceChanges.None));
            var copy = PrepareDirect(result, offer, out var built);
            // Isolate parameter addressing from page filtering. The build test uses real images.
            var reference = originals.Select(m => scope.Track(new Material(m))).ToArray();
            foreach (var m in reference) m.SetTexture("_MainTex", Texture2D.whiteTexture);
            copy.SetTexture("_MainTex", Texture2D.whiteTexture);
            CompareViews(reference, built, new[] { copy, copy }, true);
            var swapped = scope.Track(new Texture2D(1, 2, TextureFormat.RGBA32, false, true));
            var data = offer.Layout.Payload.Skip(4).Concat(offer.Layout.Payload.Take(4)).ToArray();
            swapped.LoadRawTextureData(data);
            swapped.Apply(false, true);
            copy.SetTexture(ParameterProgram.Table, swapped);
            CompareViews(reference, built, new[] { copy, copy }, false, swapped: true);
        }

        [TestCase(false, false, 4, 1), TestCase(false, true, 5, 2)]
        [TestCase(true, false, 5, 2), TestCase(true, true, 4, 1)]
        [TestCase(false, true, 1, 1), TestCase(true, false, 1, 1)]
        public void ThreeRowsMatchIndependentlyDecodedSettings(bool poi, bool pages, int columns, int quality)
        {
            SettingsGroup(poi, 3, pages, quality);
            Consent("\"_allowSimplerFallback\":true");
            ThreeTriangles();
            string[] extra = { "_ShadowBorder", "_ShadowBlur", "_Shadow2ndBorder", "_Shadow2ndBlur", "_Shadow3rdBorder",
                "_Shadow3rdBlur", "_ShadowMainStrength", "_ShadowEnvStrength", "_ShadowBorderRange", "_ShadowReceive",
                "_Shadow2ndReceive", "_Shadow3rdReceive", "_ShadowNormalStrength", "_Shadow2ndNormalStrength",
                "_Shadow3rdNormalStrength", "_BacklightMainStrength", "_BacklightBlur" };
            for (int i = 0; i < 3; i++)
            {
                var m = originals[i];
                m.SetColor("_Color", i == 1 ? new Color(.25f, .3f, 1, 1) : new Color(1, .3f, .25f, 1));
                m.SetFloat("_ShadowStrength", i * .5f);
                if (columns == 1) continue;
                m.SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
                if (poi) m.EnableKeyword("POI_BACKLIGHT");
                foreach (var name in extra.Take(columns * 4 - 3)) m.SetFloat(name, i == 1 ? .3f : .7f);
            }
            var analysis = MappedOffers(pages);
            var offer = analysis.ParameterOffers.Values.Single();
            Assert.That(offer.Layout.Width, Is.EqualTo(columns));
            Assert.That(offer.Layout.Encoding, Is.EqualTo(quality == 1 ? ParameterEncoding.Half : ParameterEncoding.Unorm8));
            var reference = originals.Select(m => scope.Track(new Material(m))).ToArray();
            foreach (var m in reference)
            {
                m.SetTexture("_MainTex", Texture2D.whiteTexture);
                if (quality == 1 && columns > 1)
                    foreach (var name in extra.Take(columns * 4 - 3))
                        m.SetFloat(name, Mathf.HalfToFloat(Mathf.FloatToHalf(m.GetFloat(name))));
            }
            if (quality == 2) reference[1].SetFloat("_ShadowStrength", 128f / 255);
            var copy = PrepareDirect(analysis, offer, out var built);
            copy.SetTexture("_MainTex", Texture2D.whiteTexture);
            CompareViews(reference, built, Enumerable.Repeat(copy, 3).ToArray(), true);
        }

        private void ThreeTriangles()
        {
            mesh.vertices = new[] { Vector3.zero, Vector3.up, Vector3.right, Vector3.up + Vector3.right, new Vector3(.5f, .5f, 0) };
            mesh.uv = mesh.vertices.Select(v => new Vector2(.25f + v.x * .5f, .25f + v.y * .5f)).ToArray();
            mesh.SetTriangles(new[] { 0, 1, 4 }, 0);
            mesh.SetTriangles(new[] { 0, 4, 2 }, 1);
            mesh.SetTriangles(new[] { 1, 3, 2 }, 2);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
        }

        [TestCase(false, false), TestCase(true, false), TestCase(true, true)]
        public void EveryReviewedActivePathCompilesEvenWithPartialColorLanes(bool poi, bool lilStyle)
        {
            SettingsGroup(poi);
            Consent("\"_allowSimplerFallback\":true");
            foreach (var m in originals)
            {
                m.SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
                if (poi) m.EnableKeyword("POI_BACKLIGHT");
                void Enable(string name, string keyword)
                {
                    m.SetFloat(name, 1);
                    if (keyword != null) m.EnableKeyword(keyword);
                }
                m.SetTexture("_BumpMap", m.GetTexture("_MainTex"));
                if (!poi) Enable("_UseBumpMap", null);
                Enable("_UseBump2ndMap", poi ? "POI_BUMP2NDMAP" : null);
                m.SetTexture("_Bump2ndMap", m.GetTexture("_MainTex"));
                Enable(poi ? "_EnableEmission" : "_UseEmission", poi ? "_EMISSION" : null);
                Enable(poi ? "_EnableRimLighting" : "_UseRim", poi ? "_GLOSSYREFLECTIONS_OFF" : null);
                if (poi)
                {
                    m.EnableKeyword("_RIMSTYLE_POIYOMI");
                    Enable("_MochieBRDF", "MOCHIE_PBR");
                }
                else
                {
                    Enable("_UseRimShade", null);
                    Enable("_UseReflection", null);
                }
                if (lilStyle)
                {
                    m.DisableKeyword("_RIMSTYLE_POIYOMI");
                    m.SetFloat("_RimStyle", 2);
                    m.EnableKeyword("_RIMSTYLE_LILTOON");
                    m.DisableKeyword("_STYLIZEDREFLECTIONMODE_UNITYCHAN");
                    Enable("_StylizedSpecular", "POI_STYLIZED_StylizedSpecular");
                    Enable("_StylizedReflectionMode", "_STYLIZEDREFLECTIONMODE_LILTOON");
                }
            }
            var example = MappedOffers(false).ParameterOffers.Values.Single();
            foreach (var v in example.Captures[0].Values)
            {
                if (v.Field.Kind == ParameterKind.Color)
                {
                    var raw = v.Raw;
                    raw.x = .375f;
                    originals[1].SetColor(v.Field.Name, raw);
                }
                else originals[1].SetFloat(v.Field.Name, .375f);
            }
            var result = MappedOffers(false);
            var offer = result.ParameterOffers.Values.Single();
            Assert.That(offer.Layout.Width, Is.GreaterThan(8));
            var copy = PrepareDirect(result, offer, out var built);
            CompareViews(originals, built, new[] { copy, copy }, true);
        }

        [TestCase(false, true), TestCase(true, true), TestCase(false, false), TestCase(true, false)]
        public void DisabledPartsKeepTheirOriginalLightingInEitherOrder(bool poi, bool enabledFirst)
        {
            SettingsGroup(poi);
            foreach (var m in originals)
            {
                m.SetFloat("_BacklightReceiveShadow", 0);
                m.SetFloat("_BacklightDirectivity", .25f);
                m.SetFloat("_BacklightBorder", .05f);
                m.SetColor("_BacklightColor", Color.cyan);
            }
            var active = originals[enabledFirst ? 0 : 1];
            active.SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
            if (poi) active.EnableKeyword("POI_BACKLIGHT");
            else active.SetFloat("_UseRimShade", 1);
            var result = MappedOffers(false);
            var offer = result.ParameterOffers.Values.Single();
            var copy = PrepareDirect(result, offer, out var built);
            CompareViews(originals, built, new[] { copy, copy }, false);
        }

        private Material PrepareDirect(AtlasAnalysisResult result, ParameterOffer offer, out Mesh built)
        {
            Assert.That(new SurfacePage().TryProgram(result, offer.Group, out var program), Is.True);
            var shader = scope.Track(MergeShaderStore.Persist(null, program));
            var copy = scope.Track(new Material(originals[0]));
            Assert.That(offer.Pixels.TryCreateParameters(out var table), Is.True);
            scope.Track(table);
            SurfacePage.BindParameters(copy, originals[0], shader, program, offer, table);
            var maps = new List<AtlasSubmeshRemap>();
            if (offer.PageIndex >= 0)
            {
                var page = result.Plans[offer.PageIndex].Pages.Single();
                foreach (var placement in page.Placements)
                foreach (int index in placement.UseIndices)
                {
                    var use = result.Uses[index];
                    maps.Add(new AtlasSubmeshRemap(use.SubmeshIndex, use.SourceWidth, use.SourceHeight,
                        placement.SourceX, placement.SourceY, placement.PageX, placement.PageY, page.Width, page.Height));
                }
            }
            else foreach (int i in offer.Orders) maps.Add(new AtlasSubmeshRemap(i, offer.Layout.RowByOrder[i]));
            built = scope.Track(AtlasMeshBuilder.Build(mesh, maps));
            return copy;
        }

    }
}
