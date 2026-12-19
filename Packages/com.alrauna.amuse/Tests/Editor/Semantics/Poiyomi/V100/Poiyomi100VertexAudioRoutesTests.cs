using System;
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
    /// The feature group Q7 (vertex effects, AudioLink and BeatSaber) of
    /// the reviewed atlas route of the Poiyomi 10.0 rows (ledger rows
    /// P10-AT-230 to P10-AT-254, 2026-12-18 Poiyomi 10.0 atlas review,
    /// docs/decisions.md "Attestation"). The source and table tests over
    /// every group sit in <see cref="Poiyomi100AtlasRoutesTests"/>.
    /// </summary>
    public sealed class Poiyomi100VertexAudioRoutesTests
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
            ("P10-AT-248", "float waveform = AudioLinkLerpMultiline(ALPASS_WAVEFORM + float2(500. * poiMesh.uv[0].x, 0)).r;"),
            ("P10-AT-248", "poiFragData.emission += clamp(1 - 50 * abs(waveform - poiMesh.uv[0].y * 2. + 1), 0, 1);"),
            ("P10-AT-248", "poiFragData.emission += AudioLinkLerpMultiline(ALPASS_DFT + uint2(poiMesh.uv[0].x * AUDIOLINK_ETOTALBINS, 0)).rrr;"),
            ("P10-AT-248", "poiFragData.emission += AudioLinkLerp(ALPASS_CCSTRIP + float2(poiMesh.uv[0].x * AUDIOLINK_WIDTH, 0));"),
            ("P10-AT-248", "poiFragData.emission += AudioLinkData(ALPASS_CCLIGHTS + uint2(uint(poiMesh.uv[0].x * 8) + uint(poiMesh.uv[0].y * 16) * 8, 0));"),
            ("P10-AT-248", "poiFragData.emission += saturate(AudioLinkLerp(ALPASS_AUTOCORRELATOR + float2((abs(1. - poiMesh.uv[0].x * 2.)) * AUDIOLINK_WIDTH, 0)).rrr);"),
            ("P10-AT-248", "poiFragData.emission += AudioLinkLerp(ALPASS_CCSTRIP + float2(poiMesh.uv[0].y * AUDIOLINK_WIDTH, 0)).rgb * .5;"),
            ("P10-AT-243", "ALSpectrumLocalOffset.xyz = lerp(_VertexSpectrumOffsetMin.xyz, _VertexSpectrumOffsetMax.xyz, AudioLinkLerpMultiline(ALPASS_DFT + float2(vertexUV(v, _VertexSpectrumUV)[_VertexSpectrumUVDirection] * AUDIOLINK_ETOTALBINS, 0.)));"),
            ("P10-AT-240", "float4 vertexMaskTex = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_VertexBasicsMask, _linear_repeat, poiUV(vertexUV(v, VertexBasicsMaskUV), _VertexBasicsMask_ST) + _VertexBasicsMaskUVPan.xy * POI_TIME.x, 0);"),
            ("P10-AT-242", "heightOffset = (UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_VertexManipulationHeightMask, _linear_repeat, poiUV(vertexUV(v, _VertexManipulationHeightMaskUV), _VertexManipulationHeightMask_ST) + _VertexManipulationHeightMaskPan * POI_TIME.x, 0)[_VertexManipulationHeightMapChannel] - _VertexManipulationHeightBias) * (_VertexManipulationHeight + ALHeight) * o.normal.xyz;"),
            ("P10-AT-241", "float noise = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_VertexBasicsMask, _linear_repeat, poiUV(noiseUV, _VertexBasicsMask_ST), 0)[_VertexWindNoiseChannel] * 2 - 1;"),
            ("P10-AT-244", "lookAtMask = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_LookAtMask, _linear_repeat, poiUV(vertexUV(v, _LookAtMaskUV), _LookAtMask_ST) + POI_TIME.x * _LookAtMaskPan, 0);"),
            ("P10-AT-245", "float3 glitchTextureL = _VertexGlitchMap.SampleLevel(sampler_linear_repeat, float2(uvl, uvl), 0).rgb;"),
            ("P10-AT-245", "float3 glitchTextureR = _VertexGlitchMap.SampleLevel(sampler_linear_repeat, float2(uvr, uvr), 0).rgb;"),
            ("P10-AT-246", "half glitchMask = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_VertexGlitchingMask, _linear_repeat, poiUV(vertexUV(v, _VertexGlitchingMaskUV), _VertexGlitchingMask_ST), 0).r;"),
            ("P10-AT-247", "float depthBulgeMask = UNITY_SAMPLE_TEX2D_SAMPLER_LOD(_DepthBulgeMask, _linear_repeat, poiUV(vertexUV(o, _DepthBulgeMaskUV), _DepthBulgeMask_ST), 0)[_DepthBulgeMaskChannel];"),
            ("P10-AT-249", "colorAndMask = POI2D_SAMPLER_PAN(_ALDecalColorMask, _MainTex, poiUV(poiMesh.uv[_ALDecalColorMaskUV], _ALDecalColorMask_ST), _ALDecalColorMaskPan);"),
            ("P10-AT-250", "float2 uv = poiMesh.uv[_ALDecalUV];"),
            ("P10-AT-251", "float volume = AudioLinkLerpMultiline(ALPASS_DFT + float2(poiMesh.uv[_ALVolumeColorUV][_ALVolumeColorDirection] * AUDIOLINK_ETOTALBINS, 0.0)).b;"),
            ("P10-AT-252", "float4 fogCol = -float4(poiFragData.finalColor, 1) + POI2D_SAMPLER(_BloomPrePassTexture, _MainTex, i.bsFogScreenUV);"),
        };

        // --- the feature switches -----------------------------------------

        /// <summary>
        /// Turns one feature on the way its ThryToggle does: the toggle
        /// float at 1 and the keyword on.
        /// </summary>
        private static void Toggle(Material material, string property, string keyword)
        {
            material.SetFloat(property, 1f);
            material.EnableKeyword(keyword);
        }

        internal static void VertexBasics(Material material) =>
            Toggle(material, "_VertexManipulationsEnabled", "AUTO_EXPOSURE");

        internal static void AudioLink(Material material) =>
            Toggle(material, "_EnableAudioLink", "POI_AUDIOLINK");

        private static void AudioLinkDecal(Material material)
        {
            AudioLink(material);
            Toggle(material, "_EnableALDecal", "POI_AL_DECAL");
            material.SetFloat("_ALDecalUV", 1f);
        }

        // The selector of each texture. The vertex basics mask names its
        // selector without the leading underscore (P10-AT-240).
        private static string SelectorOf(string texture) =>
            texture == "_VertexBasicsMask" ? "VertexBasicsMaskUV" : texture + "UV";

        public sealed class FeatureCase
        {
            internal string Name;
            internal Action<Material> Setup;
            internal string[] Textures;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<FeatureCase> FeatureCases()
        {
            yield return new FeatureCase
            {
                Name = "vertex basics",
                Setup = VertexBasics,
                Textures = new[] { "_VertexBasicsMask", "_VertexManipulationHeightMask" },
            };
            yield return new FeatureCase
            {
                Name = "look at",
                Setup = material => Toggle(material, "_VertexLookAtEnabled", "POI_VERTEX_LOOKAT"),
                Textures = new[] { "_LookAtMask" },
            };
            yield return new FeatureCase
            {
                Name = "glitching",
                Setup = material => Toggle(
                    material, "_VertexGlitchingEnabled", "POI_VERTEX_GLITCHING"),
                Textures = new[] { "_VertexGlitchingMask" },
            };
            yield return new FeatureCase
            {
                Name = "depth bulge",
                Setup = material => Toggle(material, "_EnableDepthBulge", "POI_DEPTHBULGE"),
                Textures = new[] { "_DepthBulgeMask" },
            };
            yield return new FeatureCase
            {
                Name = "audiolink decal",
                Setup = AudioLinkDecal,
                Textures = new[] { "_ALDecalColorMask" },
            };
        }

        // --- Falsifier 20: the vertex masks move with UV0 -----------------
        // The vertex stage samples each mask at vertexUV(v, <T>UV), and a
        // page rewrites UV0 in the mesh (P10-AT-240 to P10-AT-247). Wrong
        // verdict W20 keeps the vertex masks bound, as reads outside the
        // fragment stage, so a mask on UV0 would read its old texture at
        // the moved coordinate. Here each must move into a page.
        [Test]
        public void AVertexOrAudioFeatureMovesItsTextures(
            [ValueSource(nameof(FeatureCases))] FeatureCase featureCase,
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            foreach (var texture in featureCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            featureCase.Setup(material);

            PoiyomiReviewedFixture.AssertCompanion(
                fixture.CaptureSingle(material), featureCase.Textures);
        }

        // On UV1 each mask stays bound and keyed.
        [Test]
        public void AVertexOrAudioTextureOnUvOneStaysBound(
            [ValueSource(nameof(FeatureCases))] FeatureCase featureCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            foreach (var texture in featureCase.Textures)
            {
                material.SetTexture(texture, fixture.NewRouteTexture(64));
            }

            featureCase.Setup(material);
            foreach (var texture in featureCase.Textures)
            {
                material.SetFloat(SelectorOf(texture), 1f);
            }

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // The vertex masks with no pan property still read their tiling
        // and offset, so a tiled mask on UV0 refuses.
        [TestCase("_VertexGlitchingMask")]
        [TestCase("_DepthBulgeMask")]
        public void ATiledVertexMaskOnUvZeroRefuses(string texture)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture(texture, fixture.NewRouteTexture(64));
            material.SetTextureScale(texture, new Vector2(2f, 2f));
            FeatureCases().Single(entry => entry.Textures.Contains(texture)).Setup(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.NonIdentityTransform,
                texture + "_ST");
        }

        // --- Falsifier 21: the wind reads the vertex basics mask ----------
        // The wind samples the vertex basics mask at a world position
        // (P10-AT-241). A page would swap the texture under that read.
        // Wrong verdict W21 routes the mask as a plain companion with no
        // wind rule and moves it.
        [TestCase(1f)]
        [TestCase(0.5f)]
        [TestCase(float.NaN)]
        public void AVertexBasicsMaskOnUvZeroWithWindRefuses(float wind)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_VertexBasicsMask", fixture.NewRouteTexture(64));
            VertexBasics(material);
            material.SetFloat("_VertexWindEnabled", wind);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_VertexWindEnabled'");
        }

        // The guard of Falsifier 21: on UV1 the mask stays bound, so the
        // wind reads its own texture.
        [Test]
        public void AVertexBasicsMaskOnUvOneWithWindStaysBound()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetTexture("_VertexBasicsMask", fixture.NewRouteTexture(64));
            VertexBasics(material);
            material.SetFloat("_VertexWindEnabled", 1f);
            material.SetFloat("VertexBasicsMaskUV", 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // --- Falsifier 22: AudioLink reads the mesh coordinate as data ----
        // The decal (P10-AT-250), the volume color (P10-AT-251) and the
        // vertex spectrum motion (P10-AT-243) read a selected mesh
        // coordinate as data, with no texture to move. On UV0 the page
        // changes that data. Wrong verdict W22 has no table rule for them
        // and admits each of these uses.

        public sealed class DataCase
        {
            internal string Name;
            internal Action<Material> Setup;
            internal string Named;

            public override string ToString()
            {
                return Name;
            }
        }

        private static IEnumerable<DataCase> DataCases()
        {
            foreach (var selector in new[] { 0f, 6f, 0.5f, float.NaN })
            {
                yield return new DataCase
                {
                    Name = "decal on " + selector,
                    Setup = material =>
                    {
                        AudioLinkDecal(material);
                        material.SetFloat("_ALDecalUV", selector);
                    },
                    Named = "'_ALDecalUV'",
                };
            }

            yield return new DataCase
            {
                Name = "volume color on 0",
                Setup = material =>
                {
                    AudioLink(material);
                    Toggle(material, "_EnableVolumeColor", "POI_AL_VOLUMECOLOR");
                    material.SetFloat("_ALVolumeColorUV", 0f);
                },
                Named = "'_ALVolumeColorUV'",
            };
            foreach (var motion in new[] { 1f, float.NaN })
            {
                yield return new DataCase
                {
                    Name = "spectrum motion " + motion + " on 0",
                    Setup = material =>
                    {
                        AudioLink(material);
                        VertexBasics(material);
                        material.SetFloat("_VertexSpectrumMotion", motion);
                        material.SetFloat("_VertexSpectrumUV", 0f);
                    },
                    Named = "'_VertexSpectrumUV'",
                };
            }
        }

        [Test]
        public void AnAudioLinkCoordinateReadOnUvZeroRefuses(
            [ValueSource(nameof(DataCases))] DataCase dataCase)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            dataCase.Setup(material);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                dataCase.Named);
        }

        // The guard of Falsifier 22: on another coordinate the data never
        // moves, and with the spectrum motion off its selector is unread.
        [Test]
        public void AudioLinkCoordinateReadsOffUvZeroAreAdmitted(
            [Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            AudioLinkDecal(material);
            Toggle(material, "_EnableVolumeColor", "POI_AL_VOLUMECOLOR");
            material.SetFloat("_ALVolumeColorUV", 2f);
            VertexBasics(material);
            material.SetFloat("_VertexSpectrumMotion", 0f);
            material.SetFloat("_VertexSpectrumUV", 0f);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        [Test]
        public void ASpectrumMotionOnUvOneIsAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            AudioLink(material);
            VertexBasics(material);
            material.SetFloat("_VertexSpectrumMotion", 1f);
            material.SetFloat("_VertexSpectrumUV", 1f);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        // --- Falsifier 23: the AudioLink debug display --------------------
        // The debug display reads poiMesh.uv[0] as data in six of its modes
        // (P10-AT-248). Wrong verdict W23 has no debug rule and admits it.
        [TestCase(1f)]
        [TestCase(float.NaN)]
        public void TheAudioLinkDebugDisplayRefuses(float debug)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            AudioLink(material);
            material.SetFloat("_AudioLinkDebugEnabled", debug);

            PoiyomiReviewedFixture.AssertRefused(
                fixture.CaptureSingle(material),
                AtlasUseRefusal.RequiredValueNotHeld,
                "'_AudioLinkDebugEnabled'");
        }

        // The guard of Falsifier 23: with AudioLink off, the debug value is
        // never read.
        [Test]
        public void TheDebugValueWithAudioLinkOffIsAdmitted()
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, false);
            material.SetFloat("_AudioLinkDebugEnabled", 1f);

            PoiyomiReviewedFixture.AssertAdmitted(fixture.CaptureSingle(material));
        }

        // --- Falsifier 24: the glitch map reads a world coordinate --------
        // The glitch map is sampled at a world height (P10-AT-245), so it
        // stays bound. Wrong verdict W24 routes it as a standard UV0
        // companion and moves it.
        [Test]
        public void TheGlitchMapStaysBound([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            material.SetTexture("_VertexGlitchMap", fixture.NewRouteTexture(64));
            Toggle(material, "_VertexGlitchingEnabled", "POI_VERTEX_GLITCHING");
            material.SetFloat("_VertexGlitchUseMap", 1f);

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
            var route = Table.CompanionRoutes.Single(entry => entry.Property == "_VertexGlitchMap");
            Assert.That(
                route.UseOf(material, false), Is.EqualTo(AtlasRouteUse.OtherCoordinates),
                "the glitch map reads a world coordinate, so it stays bound");
        }

        // --- BeatSaber (P10-AT-235, P10-AT-252) ---------------------------
        // The fog samples a global screen texture with the sampler of the
        // member, whose state the page keeps.
        [Test]
        public void TheBeatSaberKeywordsAreAdmitted([Values(false, true)] bool twoPass)
        {
            using var fixture = new PoiyomiReviewedFixture();
            var material = NewMainMaterial(fixture, twoPass);
            Toggle(material, "_BSSEnabled", "POIBS_ENABLE");
            Toggle(material, "_BSSBloomfog", "POIBS_BLOOMFOG");

            var outcome = fixture.CaptureSingle(material);

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }
    }
}
