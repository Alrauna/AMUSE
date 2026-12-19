using System;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    // 2026-12-19 Poiyomi 10.0 mesh channels, P10-AT-009 and P10-AT-226.
    public sealed class Poiyomi100MissingUvChannelTests
    {
        private PoiyomiReviewedFixture fixture;
        private Texture2D texture;
        private Mesh mesh;

        [SetUp]
        public void SetUp()
        {
            fixture = new PoiyomiReviewedFixture();
            texture = fixture.NewRouteTexture(64);
            mesh = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>().sharedMesh;
            for (var channel = 1; channel <= 3; channel++)
            {
                mesh.SetUVs(channel, Array.Empty<Vector2>());
            }

            Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord0), Is.True);
            Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord1), Is.False);
            Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord2), Is.False);
            Assert.That(mesh.HasVertexAttribute(VertexAttribute.TexCoord3), Is.False);
        }

        [TearDown]
        public void TearDown() => fixture.Dispose();

        private Material NewMaterial(bool twoPass = false)
        {
            var material = fixture.NewTenZeroMaterial(twoPass);
            material.SetTexture("_MainTex", texture);
            return material;
        }

        // Match the installed toggle drawer. A manually set keyword
        // alone would exercise the upload mismatch gate, not UV reads.
        private static void EnableToggle(Material material, string keyword)
        {
            var shader = material.shader;
            for (var index = 0; index < shader.GetPropertyCount(); index++)
            {
                if (!Array.Exists(shader.GetPropertyAttributes(index),
                    attribute => attribute == "ThryToggle(" + keyword + ")")) continue;
                material.SetFloat(shader.GetPropertyName(index), 1f);
                material.EnableKeyword(keyword);
                return;
            }
            Assert.Fail("Missing toggle for " + keyword);
        }

        private void NeedsChannel(Material material, string selector, int channel)
        {
            // Another real channel cannot stand in for the one read.
            mesh.SetUVs(channel == 1 ? 2 : 1, mesh.uv);
            var missing = fixture.CaptureSingle(material, mesh);
            mesh.SetUVs(channel, mesh.uv);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material, mesh));
            PoiyomiReviewedFixture.AssertRefused(
                missing, AtlasUseRefusal.CoordinateChannelMissing, "'" + selector + "'");
            Assert.That(missing.Detail, Does.Contain("no UV" + channel));
        }

        // --- Falsifier 49: EarlyZ reads a bound mask on a missing channel ---
        [Test]
        public void EarlyZMaskNeedsTheSelectedChannel(
            [Values(false, true)] bool twoPass, [Values(1, 2, 3)] int channel)
        {
            var material = NewMaterial(twoPass);
            material.SetFloat("_RenderingEarlyZEnabled", 1f);
            material.SetFloat("_MainAlphaMaskMode", 1f);
            material.SetFloat("_AlphaMaskUV", channel);
            material.SetTexture("_AlphaMask", texture);
            NeedsChannel(material, "_AlphaMaskUV", channel);
        }

        // --- Falsifier 39: the selector is lost by a wrapper or an irregular route ---
        [TestCase("_AlphaMask", null, "_MainAlphaMaskMode")]
        [TestCase("_EmissionMap", "_EMISSION")]
        [TestCase("_EmissionScrollingCurve", "_EMISSION", "_ScrollingEmission", "_EmissionMapUV")]
        [TestCase("_RedTexture", "VIGNETTE")]
        [TestCase("_GlobalMaskTexture0", "POI_GLOBALMASK_TEXTURES")]
        [TestCase("_RimEnviroMask", "POI_ENVIRORIM")]
        [TestCase("_VertexBasicsMask", "AUTO_EXPOSURE", null, "VertexBasicsMaskUV")]
        [TestCase("_VertexGlitchingMask", "POI_VERTEX_GLITCHING")]
        [TestCase("_ShadowBorderMask", "_LIGHTINGMODE_MULTILAYER_MATH")]
        [TestCase("_SDFShadingTexture", "_LIGHTINGMODE_SDF")]
        [TestCase("_HeightMap", "POI_PARALLAX")]
        [TestCase("_PathingMap", "POI_PATHING")]
        [TestCase("_VideoPixelTexture", "POI_VIDEO_EFFECTS")]
        public void BoundTextureNeedsTheSelectedChannel(
            string property, string keyword, string gate = null, string selector = null)
        {
            var material = NewMaterial();
            selector = selector ?? property + "UV";
            material.SetFloat(selector, 3f);
            if (keyword != null && keyword.StartsWith("_LIGHTINGMODE_", StringComparison.Ordinal))
            {
                Poiyomi100LightingRoutesTests.LightingMode(material, keyword);
            }
            else if (keyword != null)
            {
                EnableToggle(material, keyword);
            }

            if (gate != null) material.SetFloat(gate, 1f);
            if (property == "_EmissionScrollingCurve") material.SetFloat("_EmissionScrollingUseCurve", 1f);
            if (property == "_HeightMap") material.SetFloat("_ParallaxUV", 5f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetTexture(property, texture);
            if (property == "_RedTexture") material.EnableKeyword("PROP_REDTEXTURE");
            NeedsChannel(material, selector, 3);
        }

        // --- Falsifier 40: only the primary PBR selector was recorded ---
        [TestCase("_MochieMetallicMaps", "_MochieMetallicMasksUV", "_PBRSplitMaskSample")]
        [TestCase("_RGBASmoothnessMaps", "_RGBARedPBRUV", "_RGBARedPBRSplitMaskSample")]
        [TestCase("_RGBAMetallicMaps", "_RGBARedPBRUV", "_RGBARedPBRSplitMaskSample")]
        public void SplitReadsNeedTheirOwnChannelOnlyWhileActive(
            string property, string selector, string gate)
        {
            var material = NewMaterial(true);
            Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
            material.SetFloat(property + "UV", 5f);
            material.SetFloat(selector, 2f);
            material.SetFloat("_RGBAPBRRedEnabled", 1f);
            material.SetFloat("_RGBARedEnable", 1f);
            material.SetFloat(gate, 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetTexture(property, texture);
            Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
            material.SetFloat(gate, 0f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat(gate, 1f);
            NeedsChannel(material, selector, 2);
        }

        [TestCase("_RGBAMetallicMaps")]
        [TestCase("_RGBASmoothnessMaps")]
        public void FullySplitRgbDoesNotReadThePlainSelector(string map)
        {
            var material = NewMaterial();
            material.SetTexture(map, texture);
            Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
            material.SetFloat(map + "UV", 3f);
            foreach (var channel in new[] { "Red", "Green", "Blue", "Alpha" })
            {
                material.SetFloat("_RGBA" + channel + "PBRSplitMaskSample", 1f);
                material.SetFloat("_RGBA" + channel + "PBRUV", 4f);
            }

            material.SetFloat("_RGBAPBRRedEnabled", 1f);
            material.SetFloat("_RGBARedEnable", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_RGBARedPBRSplitMaskSample", 0f);
            NeedsChannel(material, map + "UV", 3);
        }

        [Test]
        public void AViewSampleDoesNotNeedTheUnusedMapSelector()
        {
            var material = NewMaterial();
            material.SetFloat("_EnableEmission", 1f);
            material.EnableKeyword("_EMISSION");
            material.SetTexture("_EmissionMap", texture);
            material.SetFloat("_EmissionMapUV", 2f);
            material.SetFloat("_EmissionCenterOutEnabled", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_EmissionCenterOutEnabled", 0f);
            NeedsChannel(material, "_EmissionMapUV", 2);
        }

        // --- Falsifier 41: data reads are live even with no assigned texture ---
        [TestCase("POI_AL_DECAL", "_ALDecalUV")]
        [TestCase("POI_AL_VOLUMECOLOR", "_ALVolumeColorUV")]
        [TestCase("AUTO_EXPOSURE", "_VertexSpectrumUV", "_VertexSpectrumMotion")]
        [TestCase("POI_PARALLAX", "_ParallaxUV")]
        [TestCase("POI_UDIMDISCARD", "_UDIMDiscardUV", "_UDIMDiscardRow0_0")]
        [TestCase("POI_UDIMDISCARD", "_UDIMFaceDiscardUV", "_UDIMFaceDiscardRow0_0")]
        [TestCase("DISTORT", "_UVTileDissolveUV", "_UVTileDissolveEnabled")]
        [TestCase("DISTORT", "_DissolveP2PUV", "_DissolveP2PWorldLocal", 3f)]
        [TestCase("POI_PATHING", "_PathingUVSelect", "_PathSource")]
        [TestCase("POI_TRUCHET", "_TruchetUV")]
        [TestCase("POI_VORONOI", "_VoronoiUV", "_VoronoiSpace", 2f)]
        [TestCase("EFFECT_BUMP", "_TextFPSUV", "_TextFPSEnabled")]
        [TestCase("EFFECT_BUMP", "_TextPositionUV", "_TextPositionEnabled")]
        [TestCase("EFFECT_BUMP", "_TextTimeUV", "_TextTimeEnabled")]
        [TestCase("EFFECT_BUMP", "_TextUTCTimeUV", "_TextUTCTimeEnabled")]
        [TestCase("EFFECT_BUMP", "_TextNumericUV", "_TextNumericEnabled")]
        public void ActiveDataReadNeedsItsChannel(
            string keyword, string selector, string gate = null, float enabled = 1f)
        {
            var material = NewMaterial(true);
            material.SetFloat(selector, 2f);
            if (selector == "_UDIMFaceDiscardUV") material.SetFloat("_EnableUDIMFaceDiscardOptions", 1f);
            if (selector == "_DissolveP2PUV") material.SetFloat("_DissolveType", 2f);
            EnableToggle(material, keyword);
            if (selector.StartsWith("_AL", StringComparison.Ordinal) || keyword == "AUTO_EXPOSURE")
            {
                PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
                Poiyomi100VertexAudioRoutesTests.AudioLink(material);
            }

            if (gate != null)
            {
                material.SetFloat(gate, 0f);
                PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
                material.SetFloat(gate, enabled);
            }

            material.SetFloat(selector, 5f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat(selector, 2f);
            NeedsChannel(material, selector, 2);
        }

        [Test]
        public void ASecondRampRowNeedsTheSelectedCoordinate()
        {
            var material = NewMaterial();
            Poiyomi100LightingRoutesTests.LightingMode(material, "_LIGHTINGMODE_TEXTURERAMP");
            material.SetFloat("_ToonRampUVSelector", 1f);
            material.SetFloat("_ToonRampCount", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_ToonRampCount", 2f);
            NeedsChannel(material, "_ToonRampUVSelector", 1);
        }

        [Test]
        public void OnlyANonzeroMatcapBlendNeedsTheCoordinate()
        {
            var material = NewMaterial();
            material.SetFloat("_MatcapEnable", 1f);
            material.EnableKeyword("POI_MATCAP0");
            material.SetFloat("_MatcapUVToBlend", 3f);
            material.SetVector("_MatCapBlendUV1", Vector4.zero);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetVector("_MatCapBlendUV1", new Vector4(0f, 1f, 0f, 0f));
            NeedsChannel(material, "_MatcapUVToBlend", 3);
        }

        // --- Falsifier 42: requiring UV1 for a constant LTCGI helper ---
        // The source proof is LtcgiAvatarModeMakesTheUvOneArgumentUnobservable.
        [Test]
        public void LtcgiAloneNeverNeedsUvOne([Values(false, true)] bool twoPass)
        {
            var material = NewMaterial(twoPass);
            material.SetFloat("_LTCGIEnabled", 1f);
            material.EnableKeyword("POI_LTCGI");
            material.SetFloat("_LTCGI_AnimToggle", 1f);
            Assert.That(material.IsKeywordEnabled("POI_LTCGI"), Is.True);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_LTCGI_AnimToggle", 0f);
            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetFloat("_LTCGI_AnimToggle", 1f);
            renderer.SetPropertyBlock(block);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            renderer.SetPropertyBlock(null);
            fixture.AnimateScalar(fixture.Root, "_LTCGI_AnimToggle");
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));

            // The same mesh still needs UV1 for an independent live read.
            material.SetTexture("_BumpMap", texture);
            material.SetFloat("_BumpMapUV", 1f);
            NeedsChannel(material, "_BumpMapUV", 1);
        }

        [TestCase("_PathingUVSelect", "POI_PATHING")]
        [TestCase("_TruchetUV", "POI_TRUCHET")]
        public void ABlockOrAnimationCannotActivateAMissingRead(string property, string keyword)
        {
            var material = NewMaterial();
            EnableToggle(material, keyword);
            if (keyword == "POI_PATHING") material.SetFloat("_PathSource", 1f);
            material.SetFloat(property, 5f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            AssertProtected(material, property, 1f);
        }

        private void AssertProtected(Material material, string property, float active)
        {
            var renderer = fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var block = new MaterialPropertyBlock();
            block.SetFloat(property, active);
            renderer.SetPropertyBlock(block);
            PoiyomiReviewedFixture.AssertRefused(fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty, property);
            renderer.SetPropertyBlock(null);
            renderer.SetPropertyBlock(block, 0);
            PoiyomiReviewedFixture.AssertRefused(fixture.CaptureSingle(material),
                AtlasUseRefusal.PropertyBlockOnRouteProperty, property);
            renderer.SetPropertyBlock(null, 0);
            fixture.AnimateScalar(fixture.Root, property);
            PoiyomiReviewedFixture.AssertRefused(fixture.CaptureSingle(material),
                AtlasUseRefusal.AnimatedRouteProperty, property);
        }

        // --- Falsifier 43: the old material's shader row hides the active read ---
        [Test]
        public void ShaderSwapChecksTheCurrentRow([Values(false, true)] bool twoPass)
        {
            var material = fixture.NewMaterial(twoPass);
            material.SetTexture("_MainTex", texture);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            var current = NewMaterial(twoPass);
            material.shader = current.shader;
            material.shaderKeywords = current.shaderKeywords;
            material.SetTexture("_BacklightColorTex", texture);
            material.SetFloat("_BacklightColorTexUV", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_BacklightEnabled", 1f);
            material.EnableKeyword("POI_BACKLIGHT");
            NeedsChannel(material, "_BacklightColorTexUV", 1);
        }

        // --- Falsifier 44: RGB PBR needs an enabled PBR channel, not just map keywords ---
        [Test]
        public void OnlyALivePlainRgbSampleNeedsTheMapChannel(
            [Values(false, true)] bool twoPass,
            [Values("_RGBAMetallicMaps", "_RGBASmoothnessMaps")] string map)
        {
            var material = NewMaterial(twoPass);
            material.SetTexture(map, texture);
            Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
            material.SetFloat(map + "UV", 3f);
            foreach (var channel in new[] { "Red", "Green", "Blue", "Alpha" })
            {
                material.SetFloat("_RGBAPBR" + channel + "Enabled", 0f);
                material.SetFloat("_RGBA" + channel + "PBRSplitMaskSample", 0f);
            }

            material.SetFloat("_RGBAAlphaEnable", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_RGBAPBRAlphaEnabled", 1f);
            NeedsChannel(material, map + "UV", 3);
        }

        // --- Falsifier 45: the basic, spherical and center-out gradients ignore P2P UV ---
        [TestCase(1f)]
        [TestCase(3f)]
        [TestCase(4f)]
        public void OnlyPointToPointUsesTheGradientCoordinate(float type)
        {
            var material = NewMaterial();
            Poiyomi100UvEffectsRoutesTests.Dissolve(material);
            material.SetFloat("_DissolveP2PWorldLocal", 3f);
            material.SetFloat("_DissolveP2PUV", 1f);
            material.SetFloat("_DissolveType", type);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_DissolveType", 2f);
            NeedsChannel(material, "_DissolveP2PUV", 1);
        }

        // --- Falsifier 46: disabled detail or 3D dot noise does not sample the map ---
        [TestCase(0f, 0f)]
        [TestCase(1f, 1f)]
        public void OnlyTextureDetailNeedsItsChannel(float enabled, float mode)
        {
            var material = NewMaterial(true);
            Poiyomi100UvEffectsRoutesTests.Dissolve(material);
            material.SetTexture("_DissolveDetailNoise", texture);
            material.SetFloat("_DissolveDetailNoiseUV", 2f);
            material.SetFloat("_DissolveVertexHeightEnabled", 1f);
            material.SetFloat("_DissolveDetailNoiseEnabled", enabled);
            material.SetFloat("_DissolveDetailNoiseMode", mode);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_DissolveDetailNoiseEnabled", 1f);
            material.SetFloat("_DissolveDetailNoiseMode", 0f);
            NeedsChannel(material, "_DissolveDetailNoiseUV", 2);
        }

        // --- Falsifier 47: vertex color replaces the RGB mask texture ---
        [Test]
        public void VertexColorDoesNotRequireTheMaskChannel([Values(false, true)] bool twoPass)
        {
            var material = NewMaterial(twoPass);
            EnableRgbMask(material);
            material.SetFloat("_RGBMaskType", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
            material.SetFloat("_RGBMaskType", 0f);
            NeedsChannel(material, "_RGBMaskUV", 1);
        }

        private void EnableRgbMask(Material material)
        {
            Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
            material.SetFloat("_RGBAPBRRedEnabled", 1f);
            material.SetTexture("_RGBMask", texture);
            material.EnableKeyword("PROP_RGBMASK");
            material.SetFloat("_RGBMaskUV", 1f);
        }

        // --- Falsifier 48: a block or animation can reactivate a skipped sample ---
        [TestCase("_RGBMaskType", 0f)]
        [TestCase("_RGBAPBRAlphaEnabled", 1f)]
        [TestCase("_DissolveType", 2f)]
        [TestCase("_DissolveDetailNoiseEnabled", 1f)]
        [TestCase("_DissolveDetailNoiseMode", 0f)]
        public void DynamicModesCannotHideAMissingChannel(string property, float active)
        {
            var material = NewMaterial();
            switch (property)
            {
                case "_RGBMaskType":
                    EnableRgbMask(material);
                    material.SetFloat(property, 1f);
                    break;
                case "_RGBAPBRAlphaEnabled":
                    material.SetTexture("_RGBAMetallicMaps", texture);
                    Poiyomi100SpecularRoutesTests.PbrRgbMaps(material);
                    material.SetFloat("_RGBAMetallicMapsUV", 1f);
                    material.SetFloat("_RGBAAlphaEnable", 1f);
                    material.SetFloat(property, 0f);
                    break;
                case "_DissolveType":
                    Poiyomi100UvEffectsRoutesTests.Dissolve(material);
                    material.SetFloat(property, 1f);
                    material.SetFloat("_DissolveP2PWorldLocal", 3f);
                    material.SetFloat("_DissolveP2PUV", 1f);
                    break;
                default:
                    Poiyomi100UvEffectsRoutesTests.Dissolve(material);
                    material.SetTexture("_DissolveDetailNoise", texture);
                    material.SetFloat("_DissolveDetailNoiseUV", 1f);
                    var dot = property == "_DissolveDetailNoiseMode";
                    material.SetFloat("_DissolveDetailNoiseEnabled", dot ? 1f : 0f);
                    material.SetFloat("_DissolveDetailNoiseMode", dot ? 1f : 0f);
                    break;
            }

            AssertProtected(material, property, active);
        }
    }
}
