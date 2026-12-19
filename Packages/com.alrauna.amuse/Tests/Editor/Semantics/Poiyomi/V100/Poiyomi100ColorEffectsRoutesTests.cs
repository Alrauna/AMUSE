using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The feature group Q5 (color, detail and masks) of the reviewed
    /// atlas route of the Poiyomi 10.0 rows (ledger rows P10-AT-180
    /// to P10-AT-197, 2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The source and table tests
    /// over every group sit in <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100ColorEffectsRoutesTests
    {
        private static AtlasRouteTable Table => Poiyomi100AtlasRoutesTests.Table;

        private static Material NewMainMaterial(
            PoiyomiReviewedFixture fixture, bool twoPass) =>
            Poiyomi100AtlasRoutesTests.NewMainMaterial(fixture, twoPass);

        /// <summary>
        /// The reviewed lines of the group. Each names its ledger row.
        /// Both installed 10.0 files hold the same lines. The line test of
        /// <see cref="Poiyomi100AtlasRoutesTests"/> reads them.
        /// </summary>
        internal static readonly (string Row, string Text)[] ReviewedLines =
        {
            ("P10-AT-187", "half4 hueShiftAlpha = POI2D_SAMPLER_PAN(_MainColorAdjustTexture, _MainTex, poiUV(poiMesh.uv[_MainColorAdjustTextureUV], _MainColorAdjustTexture_ST), _MainColorAdjustTexturePan);"),
            ("P10-AT-188", "tempColor.r = POI_SAMPLE_1D_X(_MainGradationTex, sampler_linear_clamp, tempColor.r).r;"),
            ("P10-AT-188", "tempColor.g = POI_SAMPLE_1D_X(_MainGradationTex, sampler_linear_clamp, tempColor.g).g;"),
            ("P10-AT-188", "tempColor.b = POI_SAMPLE_1D_X(_MainGradationTex, sampler_linear_clamp, tempColor.b).b;"),
            ("P10-AT-187", "half4 mainTintTexSample = POI2D_SAMPLER_PAN(_MainTintTexture, _MainTex, poiUV(poiMesh.uv[_MainTintTextureUV], _MainTintTexture_ST), _MainTintTexturePan);"),
            ("P10-AT-192", "float4 gmcol0 = POI2D_SAMPLER_PAN(_GlobalMaskTexture0, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture0UV], _GlobalMaskTexture0_ST), _GlobalMaskTexture0Pan);"),
            ("P10-AT-192", "poiMods.globalMask[1] = POI2D_SAMPLER_PAN(_GlobalMaskTexture0, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture0UV], _GlobalMaskTexture0SplitTilingOffset_G), _GlobalMaskTexture0SplitPan_G).g;"),
            ("P10-AT-192", "poiMods.globalMask[2] = POI2D_SAMPLER_PAN(_GlobalMaskTexture0, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture0UV], _GlobalMaskTexture0SplitTilingOffset_B), _GlobalMaskTexture0SplitPan_B).b;"),
            ("P10-AT-192", "poiMods.globalMask[3] = POI2D_SAMPLER_PAN(_GlobalMaskTexture0, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture0UV], _GlobalMaskTexture0SplitTilingOffset_A), _GlobalMaskTexture0SplitPan_A).a;"),
            ("P10-AT-192", "float4 gmcol1 = POI2D_SAMPLER_PAN(_GlobalMaskTexture1, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture1UV], _GlobalMaskTexture1_ST), _GlobalMaskTexture1Pan);"),
            ("P10-AT-192", "poiMods.globalMask[5] = POI2D_SAMPLER_PAN(_GlobalMaskTexture1, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture1UV], _GlobalMaskTexture1SplitTilingOffset_G), _GlobalMaskTexture1SplitPan_G).g;"),
            ("P10-AT-192", "poiMods.globalMask[6] = POI2D_SAMPLER_PAN(_GlobalMaskTexture1, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture1UV], _GlobalMaskTexture1SplitTilingOffset_B), _GlobalMaskTexture1SplitPan_B).b;"),
            ("P10-AT-192", "poiMods.globalMask[7] = POI2D_SAMPLER_PAN(_GlobalMaskTexture1, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture1UV], _GlobalMaskTexture1SplitTilingOffset_A), _GlobalMaskTexture1SplitPan_A).a;"),
            ("P10-AT-192", "float4 gmcol2 = POI2D_SAMPLER_PAN(_GlobalMaskTexture2, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture2UV], _GlobalMaskTexture2_ST), _GlobalMaskTexture2Pan);"),
            ("P10-AT-192", "poiMods.globalMask[9] = POI2D_SAMPLER_PAN(_GlobalMaskTexture2, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture2UV], _GlobalMaskTexture2SplitTilingOffset_G), _GlobalMaskTexture2SplitPan_G).g;"),
            ("P10-AT-192", "poiMods.globalMask[10] = POI2D_SAMPLER_PAN(_GlobalMaskTexture2, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture2UV], _GlobalMaskTexture2SplitTilingOffset_B), _GlobalMaskTexture2SplitPan_B).b;"),
            ("P10-AT-192", "poiMods.globalMask[11] = POI2D_SAMPLER_PAN(_GlobalMaskTexture2, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture2UV], _GlobalMaskTexture2SplitTilingOffset_A), _GlobalMaskTexture2SplitPan_A).a;"),
            ("P10-AT-192", "float4 gmcol3 = POI2D_SAMPLER_PAN(_GlobalMaskTexture3, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture3UV], _GlobalMaskTexture3_ST), _GlobalMaskTexture3Pan);"),
            ("P10-AT-192", "poiMods.globalMask[13] = POI2D_SAMPLER_PAN(_GlobalMaskTexture3, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture3UV], _GlobalMaskTexture3SplitTilingOffset_G), _GlobalMaskTexture3SplitPan_G).g;"),
            ("P10-AT-192", "poiMods.globalMask[14] = POI2D_SAMPLER_PAN(_GlobalMaskTexture3, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture3UV], _GlobalMaskTexture3SplitTilingOffset_B), _GlobalMaskTexture3SplitPan_B).b;"),
            ("P10-AT-192", "poiMods.globalMask[15] = POI2D_SAMPLER_PAN(_GlobalMaskTexture3, _MainTex, poiUV(poiMesh.uv[_GlobalMaskTexture3UV], _GlobalMaskTexture3SplitTilingOffset_A), _GlobalMaskTexture3SplitPan_A).a;"),
            ("P10-AT-189", "half3 detailTexture = POI2D_SAMPLER_PAN_STOCHASTIC(_DetailTex, _MainTex, poiUV(poiMesh.uv[_DetailTexUV], _DetailTex_ST), _DetailTexPan, _DetailTexStochastic).rgb * poiThemeColor(poiMods, _DetailTint.rgb, _DetailTintThemeIndex);"),
            ("P10-AT-189", "poiMods.detailMask = POI2D_SAMPLER_PAN_STOCHASTIC(_DetailMask, _MainTex, poiUV(poiMesh.uv[_DetailMaskUV], _DetailMask_ST), _DetailMaskPan, _DetailMaskStochastic).rg;"),
            ("P10-AT-189", "half3 detailNormal = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_DetailNormalMap, _MainTex, poiUV(poiMesh.uv[_DetailNormalMapUV], _DetailNormalMap_ST), _DetailNormalMapPan, _DetailNormalMapStochastic), _DetailNormalMapScale * poiMods.detailMask.g);"),
            ("P10-AT-193", "backFaceColor *= POI2D_SAMPLER_PAN(_BackFaceTexture, _MainTex, poiUV(poiMesh.uv[_BackFaceTextureUV], _BackFaceTexture_ST), _BackFaceTexturePan);"),
            ("P10-AT-193", "backFaceMask *= POI2D_SAMPLER_PAN(_BackFaceMask, _MainTex, poiUV(poiMesh.uv[_BackFaceMaskUV], _BackFaceMask_ST), _BackFaceMaskPan)[_BackFaceMaskChannel];"),
            ("P10-AT-190", "rgbMask = POI2D_SAMPLER_PAN(_RGBMask, _MainTex, poiUV(poiMesh.uv[_RGBMaskUV], _RGBMask_ST), _RGBMaskPan);"),
            ("P10-AT-191", "nR = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_RgbNormalR, _MainTex, poiUV(poiMesh.uv[_RgbNormalRUV], PoiUVMerge(_RgbNormalR_ST, _RGBARedScaleOffset )), _RgbNormalRPan, _RgbNormalRStochastic), _RgbNormalRScale);"),
            ("P10-AT-191", "nG = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_RgbNormalG, _MainTex, poiUV(poiMesh.uv[_RgbNormalGUV], PoiUVMerge(_RgbNormalG_ST, _RGBAGreenScaleOffset )), _RgbNormalGPan, _RgbNormalGStochastic), _RgbNormalGScale);"),
            ("P10-AT-191", "nB = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_RgbNormalB, _MainTex, poiUV(poiMesh.uv[_RgbNormalBUV], PoiUVMerge(_RgbNormalB_ST, _RGBABlueScaleOffset)), _RgbNormalBPan, _RgbNormalBStochastic), _RgbNormalBScale);"),
            ("P10-AT-191", "float3 normalToBlendWith = PoiUnpackNormalScale(POI2D_SAMPLER_PAN_STOCHASTIC(_RgbNormalA, _MainTex, poiUV(poiMesh.uv[_RgbNormalAUV], PoiUVMerge(_RgbNormalA_ST, _RGBAAlphaScaleOffset)), _RgbNormalAPan, _RgbNormalAStochastic), _RgbNormalAScale);"),
            ("P10-AT-191", "red *= POI2D_SAMPLER_PAN_STOCHASTIC(_RedTexture, _MainTex, poiUV(poiMesh.uv[_RedTextureUV], PoiUVMerge(_RedTexture_ST, _RGBARedScaleOffset)), _RedTexturePan.xy, _RedTextureStochastic);"),
            ("P10-AT-191", "green *= POI2D_SAMPLER_PAN_STOCHASTIC(_GreenTexture, _MainTex, poiUV(poiMesh.uv[_GreenTextureUV], PoiUVMerge(_GreenTexture_ST, _RGBAGreenScaleOffset)), _GreenTexturePan.xy, _GreenTextureStochastic);"),
            ("P10-AT-191", "blue *= POI2D_SAMPLER_PAN_STOCHASTIC(_BlueTexture, _MainTex, poiUV(poiMesh.uv[_BlueTextureUV], PoiUVMerge(_BlueTexture_ST, _RGBABlueScaleOffset)), _BlueTexturePan.xy, _BlueTextureStochastic);"),
            ("P10-AT-191", "alpha *= POI2D_SAMPLER_PAN_STOCHASTIC(_AlphaTexture, _MainTex, poiUV(poiMesh.uv[_AlphaTextureUV], PoiUVMerge(_AlphaTexture_ST, _RGBAAlphaScaleOffset)), _AlphaTexturePan.xy, _AlphaTextureStochastic);"),
            ("P10-AT-194", "float4 mirrorTexture = POI2D_SAMPLER_PAN(_MirrorTexture, _MainTex, poiUV(poiMesh.uv[_MirrorTextureUV], _MirrorTexture_ST), _MirrorTexturePan);"),
            ("P10-AT-195", "ppMask = POI2D_SAMPLER_PAN(_PPMask, _MainTex, poiUV(poiMesh.uv[_PPMaskUV], _PPMask_ST), _PPMaskPan);"),
        };

        /// <summary>
        /// One feature of the group: the keywords it needs on, with the
        /// toggle float that drives each, and the textures it moves.
        /// </summary>
        public sealed class EffectCase
        {
            internal string Name;
            internal (string Toggle, string Keyword)[] Switches;
            internal string[] Textures;

            public override string ToString()
            {
                return Name;
            }
        }

        private static readonly (string, string) ColorAdjust =
            ("_MainColorAdjustToggle", "COLOR_GRADING_HDR");

        private static readonly (string, string) Detail =
            ("_DetailEnabled", "FINALPASS");

        private static readonly (string, string) RgbMask =
            ("_RGBMaskEnabled", "VIGNETTE");

        private static readonly (string, string) GlobalMasks =
            ("_GlobalMaskTexturesEnable", "POI_GLOBALMASK_TEXTURES");

        private static readonly (string, string) BackFace =
            ("_BackFaceEnabled", "POI_BACKFACE");

        private static readonly (string, string) Mirror =
            ("_EnableMirrorOptions", "POI_MIRROR");

        private static readonly (string, string) MirrorTexture =
            ("_MirrorTextureEnabled", "POI_MIRROR_TEXTURE");

        private static readonly (string, string) PostProcess =
            ("_PostProcess", "POSTPROCESS");

        // A [TextureKeyword] keyword has no toggle float.
        private static (string, string) TextureKeyword(string keyword) =>
            (null, keyword);

        private static IEnumerable<EffectCase> EffectCases()
        {
            yield return new EffectCase
            {
                Name = "color adjust",
                Switches = new[] { ColorAdjust },
                Textures = new[] { "_MainColorAdjustTexture", "_MainTintTexture" },
            };
            yield return new EffectCase
            {
                Name = "detail",
                Switches = new[] { Detail },
                Textures = new[] { "_DetailTex", "_DetailMask", "_DetailNormalMap" },
            };
            yield return new EffectCase
            {
                Name = "rgb mask",
                Switches = new[]
                {
                    RgbMask,
                    TextureKeyword("PROP_RGBMASK"),
                    TextureKeyword("PROP_REDTEXTURE"),
                    TextureKeyword("PROP_GREENTEXTURE"),
                    TextureKeyword("PROP_BLUETEXTURE"),
                    TextureKeyword("PROP_ALPHATEXTURE"),
                    TextureKeyword("PROP_RGBNORMALR"),
                    TextureKeyword("PROP_RGBNORMALG"),
                    TextureKeyword("PROP_RGBNORMALB"),
                    TextureKeyword("PROP_RGBNORMALA"),
                },
                Textures = new[]
                {
                    "_RGBMask", "_RedTexture", "_GreenTexture", "_BlueTexture",
                    "_AlphaTexture", "_RgbNormalR", "_RgbNormalG", "_RgbNormalB",
                    "_RgbNormalA",
                },
            };
            yield return new EffectCase
            {
                Name = "global masks",
                Switches = new[] { GlobalMasks },
                Textures = new[]
                {
                    "_GlobalMaskTexture0", "_GlobalMaskTexture1",
                    "_GlobalMaskTexture2", "_GlobalMaskTexture3",
                },
            };
            yield return new EffectCase
            {
                Name = "back face",
                Switches = new[] { BackFace },
                Textures = new[] { "_BackFaceTexture", "_BackFaceMask" },
            };
            yield return new EffectCase
            {
                Name = "mirror texture",
                Switches = new[] { Mirror, MirrorTexture },
                Textures = new[] { "_MirrorTexture" },
            };
            yield return new EffectCase
            {
                Name = "post process mask",
                Switches = new[] { PostProcess, TextureKeyword("PROP_PPMASK") },
                Textures = new[] { "_PPMask" },
            };
        }

        private static void SwitchOn(Material material, (string Toggle, string Keyword)[] switches)
        {
            foreach (var (toggle, keyword) in switches)
            {
                if (toggle != null)
                {
                    material.SetFloat(toggle, 1f);
                }

                material.EnableKeyword(keyword);
            }
        }

        private static Material NewEffectMaterial(
            PoiyomiReviewedFixture fixture, EffectCase effect, bool twoPass)
        {
            var material = NewMainMaterial(fixture, twoPass);
            SwitchOn(material, effect.Switches);
            foreach (var texture in effect.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            return material;
        }

        [Test]
        public void AColorEffectMovesItsTextures(
            [ValueSource(nameof(EffectCases))] EffectCase effect,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewEffectMaterial(fixture, effect, twoPass);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), effect.Textures);
        }

        // P10-AT-190, P10-AT-191, P10-AT-194, P10-AT-195: the textures of
        // the RGB mask, the mirror texture and the post process mask sit
        // inside the block of an outer keyword too. Thry keeps a
        // [TextureKeyword] keyword on while its texture is assigned, so
        // with the outer keyword off a texture with that keyword on is
        // never read, whatever its transform.
        [TestCase("rgb mask")]
        [TestCase("mirror texture")]
        [TestCase("post process mask")]
        public void ATextureWithItsOuterKeywordOffIsInert(string name)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var effect = EffectCases().Single(entry => entry.Name == name);
            var material = NewEffectMaterial(fixture, effect, false);
            var outer = effect.Switches[0];
            material.SetFloat(outer.Toggle, 0f);
            material.DisableKeyword(outer.Keyword);
            foreach (var texture in effect.Textures)
            {
                material.SetTextureScale(texture, new Vector2(2f, 2f));
            }

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // P10-AT-188: the gradation texture is read at the color value,
        // never at a mesh coordinate, so it stays bound while color
        // adjust and its texture keyword are on.
        [Test]
        public void TheGradationTextureStaysBound([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            SwitchOn(material, new[] { ColorAdjust, TextureKeyword("PROP_MAINGRADATIONTEX") });
            material.SetTexture("_MainGradationTex", fixture.NewRouteTexture(64));

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
            Assert.That(
                Table.CompanionRoutes
                    .Single(route => route.Property == "_MainGradationTex")
                    .UseOf(material, false),
                Is.EqualTo(AtlasRouteUse.OtherCoordinates));
        }

        // --- Falsifier 13: the merged transform of the RGB textures -----
        // 10.0 reads each RGB color and normal texture through
        // PoiUVMerge(<T>_ST, _RGBA<Channel>ScaleOffset) (P10-AT-191), so
        // the channel transform scales and offsets the coordinate too.
        // Wrong verdict W13 routes the textures as standard companions,
        // which check only <T>_ST, and moves a tiled red channel.
        [TestCase("_RedTexture")]
        [TestCase("_RgbNormalR")]
        public void AnRgbTextureWithAChannelTransformOnUvZeroRefuses(string texture)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var effect = EffectCases().Single(entry => entry.Name == "rgb mask");
            var material = NewMainMaterial(fixture, false);
            SwitchOn(material, effect.Switches);
            material.SetTexture(texture, fixture.NewRouteTexture(64));
            material.SetVector("_RGBARedScaleOffset", new Vector4(2f, 2f, 0f, 0f));

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.NonIdentityTransform,
                "_RGBARedScaleOffset");
        }

        // The no-op guard of Falsifier 13: on UV1 the channel transform
        // never touches the page, so the texture stays bound.
        [Test]
        public void AnRgbTextureWithAChannelTransformOnUvOneStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var effect = EffectCases().Single(entry => entry.Name == "rgb mask");
            var material = NewMainMaterial(fixture, false);
            SwitchOn(material, effect.Switches);
            material.SetTexture("_RedTexture", fixture.NewRouteTexture(64));
            material.SetFloat("_RedTextureUV", 1f);
            material.SetVector("_RGBARedScaleOffset", new Vector4(2f, 2f, 0f, 0f));

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Falsifier 14: the split sampling of the global masks --------
        // With split sampling on, 10.0 reads the G, B and A channels of a
        // global mask again through their own tiling, offset and pan
        // (P10-AT-192). Wrong verdict W14 routes the masks as standard
        // companions, which check only <T>_ST and <T>Pan, and moves a
        // mask whose split channels tile or pan.
        private static IEnumerable<TestCaseData> SplitCases()
        {
            yield return new TestCaseData(
                1f, "_GlobalMaskTexture0SplitTilingOffset_G", new Vector4(2f, 1f, 0f, 0f))
                .SetName("SplitRefuses(TilingG)");
            yield return new TestCaseData(
                1f, "_GlobalMaskTexture0SplitTilingOffset_A", new Vector4(1f, 1f, 0f, 0.25f))
                .SetName("SplitRefuses(OffsetA)");
            yield return new TestCaseData(
                1f, "_GlobalMaskTexture0SplitPan_B", new Vector4(0.1f, 0f, 0f, 0f))
                .SetName("SplitRefuses(PanB)");
            yield return new TestCaseData(
                float.NaN, "_GlobalMaskTexture0SplitTilingOffset_G", new Vector4(2f, 1f, 0f, 0f))
                .SetName("SplitRefuses(NaNSwitch)");
        }

        [TestCaseSource(nameof(SplitCases))]
        public void ASplitGlobalMaskOnUvZeroRefuses(
            float split, string property, Vector4 value)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            SwitchOn(material, new[] { GlobalMasks });
            material.SetTexture("_GlobalMaskTexture0", fixture.NewRouteTexture(64));
            material.SetFloat("_GlobalMaskTexture0Split", split);
            material.SetVector(property, value);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + property + "'");
        }

        // The no-op guard of Falsifier 14: with split sampling off, the
        // split transforms are never read.
        [Test]
        public void ASplitTransformWithSplitSamplingOffIsAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            SwitchOn(material, new[] { GlobalMasks });
            material.SetTexture("_GlobalMaskTexture0", fixture.NewRouteTexture(64));
            material.SetVector(
                "_GlobalMaskTexture0SplitTilingOffset_G", new Vector4(2f, 1f, 0f, 0f));

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), "_GlobalMaskTexture0");
        }

        // --- Falsifier 15: the stochastic flags of the detail textures ---
        // The detail textures and the RGB textures sample through
        // POI2D_SAMPLER_PAN_STOCHASTIC with their own flag (P10-AT-189,
        // P10-AT-191). Wrong verdict W15 routes them without the flag,
        // so a detail texture that samples rotated cells moves.
        [TestCase("_DetailTex")]
        [TestCase("_DetailNormalMap")]
        public void AStochasticDetailTextureOnUvZeroRefuses(string texture)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var effect = EffectCases().Single(entry => entry.Name == "detail");
            var material = NewEffectMaterial(fixture, effect, false);
            material.SetFloat(texture + "Stochastic", 1f);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'" + texture + "Stochastic'");
        }
    }
}
