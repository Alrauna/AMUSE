using System.Linq;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class SurfaceImageMergeTests : SurfaceFixture
    {
        // --- Falsifier 1: copying the first normal ratio loses the other part's detail. ---
        [TestCase(false, true, false, false), TestCase(true, true, false, false), TestCase(false, false, false, false), TestCase(true, false, false, false)]
        [TestCase(false, false, true, false), TestCase(true, true, true, false), TestCase(false, true, false, true)]
        public void DifferentNormalRatiosShareOneCompleteSurface(bool poi, bool sliders, bool tiled, bool separate)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi, pages: true);
            Lighting(poi, 1, true);
            if (tiled) Lighting(poi, 2);
            for (int i = 0; i < 2; i++)
            {
                var m = originals[i];
                int edge = 128 << i;
                var normal = TestTextureImport.WritePng("Assets/AmuseTests_SurfaceMerge/n" + i + ".png", edge, edge,
                    Enumerable.Repeat(new Color32((byte)(120 + 16 * i), 128, 255, 255), edge * edge).ToArray(), t =>
                    {
                        t.textureType = TextureImporterType.NormalMap;
                        t.mipmapEnabled = t.isReadable = true;
                        t.filterMode = FilterMode.Bilinear;
                        t.anisoLevel = 0;
                        t.textureCompression = TextureImporterCompression.Compressed;
                    });
                Assert.That(normal.format, Is.EqualTo(TextureFormat.BC5).Or.EqualTo(TextureFormat.DXT5));
                m.SetTexture("_BumpMap", normal);
                m.SetTexture("_EmissionMap", Image("light" + i));
                m.SetFloat(poi ? "_EnableEmission" : "_UseEmission", 1);
                m.SetColor("_EmissionColor", Color.white);
                if (poi) m.EnableKeyword("_EMISSION");
                else m.SetFloat("_UseBumpMap", 1);
                if (sliders) m.SetFloat("_ShadowStrength", i == 0 ? .2f : .8f);
            }
            Consent("\"_allowResampling\":true,\"_bakeNativeTextures\":true,\"_normalToleranceDegrees\":2");
            var parts = separate ? SeparateParts(false) : null;
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            Consent("\"_consolidateTextureInputs\":true");
            var preview = MergePreview.Compute(settings, target);
            Assert.That(preview.DirectSlots, Is.EqualTo(separate ? 0 : 1));
            var state = Build();
            if (separate)
            {
                Assert.That(parts[0].sharedMaterial, Is.SameAs(parts[1].sharedMaterial));
                Assert.That(parts[0].sharedMaterial.GetTexture("_BumpMap"), Is.Not.Null);
                Assert.That(originals.Select(m => m.GetTexture("_BumpMap")), Has.No.Member(parts[0].sharedMaterial.GetTexture("_BumpMap")));
                Assert.That(state.AtlasPageCount, Is.EqualTo(1));
                Assert.That(state.MappedParameterBytes, Is.EqualTo(8));
                return;
            }
            Debug.Log($"AMUSE image example poi={poi} settings={sliders}: atlas={state.AtlasAddedBytes} settings={state.MappedParameterBytes} slots=2->1");
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0), Is.EqualTo(6));
            Assert.That(state.AtlasPageCount, Is.EqualTo(1));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(sliders ? 8 : 0));
            if (tiled)
            {
                Assert.That(renderer.sharedMaterial.GetTexture("_AmuseBacklightB"), Is.SameAs(originals[1].GetTexture("_BacklightColorTex")));
                Assert.That(renderer.sharedMaterial.GetTextureScale("_AmuseBacklightB"), Is.EqualTo(new Vector2(2, 1)));
            }
            foreach (var property in new[] { "_MainTex", "_BumpMap", "_EmissionMap", "_ShadowStrengthMask" })
            {
                var page = renderer.sharedMaterial.GetTexture(property);
                Assert.That(page, Is.Not.Null);
                Assert.That(page.width * page.height, Is.GreaterThanOrEqualTo(2 * 128 * 128), property);
                Assert.That(page.width, Is.EqualTo(renderer.sharedMaterial.GetTexture("_MainTex").width), property);
                Assert.That(originals.Select(m => m.GetTexture(property)), Has.No.Member(page));
            }
        }

        // --- Falsifier 4: an unchanged main does not make the first part's emission correct everywhere. ---
        [TestCase(false), TestCase(true)]
        public void OriginalEmissionCanUseAnIndependentAddressWithoutASettingsBudget(bool poi)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi);
            Consent("\"_atlasingEnabled\":true,\"_consolidateTextureInputs\":true,\"_mapShaderSettings\":false,\"_parameterMemoryMegabytes\":0");
            for (int i = 0; i < 2; ++i)
            {
                var m = originals[i];
                m.SetFloat("_ShadowStrength", 1);
                m.SetTexture("_EmissionMap", Image("light" + i));
                m.SetFloat(poi ? "_EnableEmission" : "_UseEmission", 1);
                if (poi) m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", Color.white);
            }
            originals[1].SetTextureScale("_EmissionMap", new Vector2(2, 1));
            originals[1].SetTextureOffset("_EmissionMap", new Vector2(.25f, 0));
            Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).DirectSlots, Is.Zero);
            Consent("\"_allowSimplerFallbackImages\":true");
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.EqualTo(1));
            Assert.That(preview.ParameterLines.Single(), Does.Contain("_EmissionMap"));
            var state = Build();
            Assert.That(state.MappedParameterBytes, Is.Zero);
            Assert.That(state.AtlasPageCount, Is.Zero);
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var result = renderer.sharedMaterial;
            Assert.That(result.mainTexture, Is.SameAs(originals[0].mainTexture));
            Assert.That(((Texture2D)result.GetTexture("_EmissionMap")).GetPixel(0, 0), Is.EqualTo(Color.black));
            for (int i = 0; i < 2; ++i)
            {
                string property = "_AmuseInput2_" + i;
                Assert.That(result.GetTexture(property), Is.SameAs(originals[i].GetTexture("_EmissionMap")));
                Assert.That(result.GetTextureScale(property), Is.EqualTo(originals[i].GetTextureScale("_EmissionMap")));
                Assert.That(result.GetTextureOffset(property), Is.EqualTo(originals[i].GetTextureOffset("_EmissionMap")));
            }
        }
    }
}
