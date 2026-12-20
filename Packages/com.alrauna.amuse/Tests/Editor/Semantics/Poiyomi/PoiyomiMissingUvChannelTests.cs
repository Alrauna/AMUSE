using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    /// <summary>
    /// Unity feeds UV0 to a shader input whose mesh channel is
    /// missing. On a mesh without UV1, UV2, or UV3, a reviewed 9.3
    /// read on selector 1, 2, or 3 therefore reads UV0, and the atlas
    /// rewrites UV0. The capture must refuse such a use with
    /// <see cref="AtlasUseRefusal.CoordinateChannelMissing"/>. A
    /// present channel, a selector that names no mesh channel, and a
    /// read that never runs keep today's outcome. Every case runs on
    /// the installed bundled shader.
    /// </summary>
    public sealed class PoiyomiMissingUvChannelTests
    {
        private static readonly string[] LightingSet =
        {
            "_LIGHTINGMODE_TEXTURERAMP",
            "_LIGHTINGMODE_MULTILAYER_MATH",
            "_LIGHTINGMODE_SHADEMAP",
            "_LIGHTINGMODE_REALISTIC",
            "_LIGHTINGMODE_WRAPPED",
            "_LIGHTINGMODE_SKIN",
            "_LIGHTINGMODE_FLAT",
            "_LIGHTINGMODE_CLOTH",
            "_LIGHTINGMODE_SDF",
        };

        private readonly List<Mesh> _meshes = new List<Mesh>();

        private PoiyomiReviewedFixture _fixture;

        [SetUp]
        public void SetUp()
        {
            _fixture = new PoiyomiReviewedFixture();
        }

        [TearDown]
        public void TearDown()
        {
            _fixture.Dispose();
            foreach (var mesh in _meshes)
            {
                Object.DestroyImmediate(mesh);
            }

            _meshes.Clear();
        }

        /// <summary>
        /// A unit square quad with UV0 and the listed extra channels.
        /// Each extra channel differs from UV0, so it is a real channel.
        /// </summary>
        private Mesh NewQuad(params int[] extraChannels)
        {
            var uv0 = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            var mesh = new Mesh
            {
                name = "quad with " + extraChannels.Length + " extra channels",
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    Vector3.right + Vector3.up,
                },
            };
            mesh.SetUVs(0, uv0);
            foreach (var channel in extraChannels)
            {
                var mirrored = new List<Vector2>();
                foreach (var uv in uv0)
                {
                    mirrored.Add(new Vector2(1f - uv.x, uv.y));
                }

                mesh.SetUVs(channel, mirrored);
            }

            mesh.SetTriangles(new[] { 0, 2, 1, 2, 3, 1 }, 0);
            _meshes.Add(mesh);
            return mesh;
        }

        private Material NewEmissionMaterial(float selector, bool assignMap)
        {
            var material = _fixture.NewMaterial(false);
            material.SetTexture("_MainTex", _fixture.NewRouteTexture(64));
            if (assignMap)
            {
                material.SetTexture(
                    "_EmissionMap", _fixture.NewRouteTexture(64));
            }

            // Keywords after the last import.
            material.SetFloat("_EnableEmission", 1f);
            material.SetFloat("_EmissionMapUV", selector);
            material.EnableKeyword("_EMISSION");
            return material;
        }

        private Material NewTextureRampMaterial(float count)
        {
            var material = _fixture.NewMaterial(false);
            material.SetTexture("_MainTex", _fixture.NewRouteTexture(64));
            foreach (var keyword in LightingSet)
            {
                material.DisableKeyword(keyword);
            }

            material.SetFloat("_LightingMode", 0f);
            material.EnableKeyword("_LIGHTINGMODE_TEXTURERAMP");
            material.SetFloat("_ToonRampCount", count);
            material.SetFloat("_ToonRampUVSelector", 1f);
            return material;
        }

        // --- Falsifier 1: a bound texture on a missing channel -------------

        [TestCase(1f, "UV1")]
        [TestCase(2f, "UV2")]
        [TestCase(3f, "UV3")]
        public void BoundMapOnAMissingChannelRefuses(
            float selector, string channel)
        {
            var material = NewEmissionMaterial(selector, true);

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.CoordinateChannelMissing,
                "'_EmissionMapUV'");
            Assert.That(outcome.Detail, Does.Contain(channel));
        }

        /// <summary>
        /// A mesh with UV1 but no UV2 still refuses selector 2. The
        /// check reads the channel the selector names, not any extra
        /// channel.
        /// </summary>
        [Test]
        public void SelectorTwoOnAMeshWithOnlyUv1Refuses()
        {
            var material = NewEmissionMaterial(2f, true);

            var outcome = _fixture.CaptureSingle(material, NewQuad(1));

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.CoordinateChannelMissing,
                "UV2");
        }

        // No-op guard: the named channel is present.
        [TestCase(1f)]
        [TestCase(2f)]
        [TestCase(3f)]
        public void BoundMapOnAPresentChannelStaysBound(float selector)
        {
            var material = NewEmissionMaterial(selector, true);

            var outcome = _fixture.CaptureSingle(
                material, NewQuad((int)selector));

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty,
                "a map on another channel stays bound");
        }

        // No-op guard: selectors 4, 5, 8, and 9 name no mesh channel.
        [TestCase(4f)]
        [TestCase(5f)]
        [TestCase(8f)]
        [TestCase(9f)]
        public void SelectorWithoutAMeshChannelStaysBound(float selector)
        {
            var material = NewEmissionMaterial(selector, true);

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
            Assert.That(outcome.Use.Companions, Is.Empty);
        }

        // No-op guard: Unity binds a uniform default texture to an
        // empty slot, so the coordinate of the read does not matter.
        [Test]
        public void EmptyMapOnAMissingChannelAdmits()
        {
            var material = NewEmissionMaterial(1f, false);

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
        }

        // --- Falsifier 2: a data read on a missing channel -----------------

        /// <summary>
        /// The texture ramp row pick reads the selected mesh UV as data
        /// when the ramp count sits above 1.
        /// </summary>
        [Test]
        public void RampRowPickOnAMissingUv1Refuses()
        {
            var material = NewTextureRampMaterial(2f);

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.CoordinateChannelMissing,
                "'_ToonRampUVSelector'");
            Assert.That(outcome.Detail, Does.Contain("UV1"));
        }

        // No-op guard: the named channel is present.
        [Test]
        public void RampRowPickOnAPresentUv1Admits()
        {
            var material = NewTextureRampMaterial(2f);

            var outcome = _fixture.CaptureSingle(material, NewQuad(1));

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
        }

        // No-op guard: one ramp row never reads the selector.
        [Test]
        public void SingleRampRowOnAMissingUv1Admits()
        {
            var material = NewTextureRampMaterial(1f);

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
        }

        private Material NewMatcapMaterial(Vector4 blend)
        {
            var material = _fixture.NewMaterial(false);
            material.SetTexture("_MainTex", _fixture.NewRouteTexture(64));
            material.SetFloat("_MatcapEnable", 1f);
            material.SetVector("_MatCapBlendUV1", blend);
            material.EnableKeyword("POI_MATCAP0");
            return material;
        }

        // No-op guard: the vendor default matcap blends toward selector 1
        // with a blend of (0, 0), so it reads no mesh UV.
        [Test]
        public void DefaultMatcapOnAMissingUv1Admits()
        {
            var material = NewMatcapMaterial(Vector4.zero);
            Assert.That(
                material.GetFloat("_MatcapUVToBlend"), Is.EqualTo(1f),
                "fixture precondition: the vendor default blend selector");

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertAdmitted(outcome);
        }

        // The partner of the guard: a blend that is not 0 reads UV1.
        [Test]
        public void BlendedMatcapOnAMissingUv1Refuses()
        {
            var material = NewMatcapMaterial(new Vector4(0.5f, 0.5f, 0f, 0f));

            var outcome = _fixture.CaptureSingle(material, NewQuad());

            PoiyomiReviewedFixture.AssertRefused(
                outcome,
                AtlasUseRefusal.CoordinateChannelMissing,
                "'_MatcapUVToBlend'");
        }

        private Material NewCase(bool twoPass)
        {
            var material = _fixture.NewMaterial(twoPass);
            material.SetTexture("_MainTex", _fixture.NewRouteTexture(64));
            return material;
        }

        // --- Falsifier 3: pathing uses the gradient for every nonzero source.
        [Test]
        public void NonzeroPathSourceReadsTheSelectedChannel(
            [Values(false, true)] bool twoPass,
            [Values(2f, float.NaN)] float source)
        {
            var material = NewCase(twoPass);
            material.EnableKeyword("POI_PATHING");
            material.SetFloat("_PathingUVSelect", 1f);
            material.SetFloat("_PathSource", 0f);
            var mesh = NewQuad();
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, mesh));

            material.SetFloat("_PathSource", source);
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, NewQuad(1)));
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, mesh),
                AtlasUseRefusal.CoordinateChannelMissing, "'_PathingUVSelect'");

            material.SetFloat("_PathingUVSelect", 0f);
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, mesh),
                AtlasUseRefusal.RequiredValueNotHeld, "'_PathSource'");
        }

        // --- Falsifier 4: the direction indexes a component, not another UV.
        [Test]
        public void AudioLinkReadsYOfUv2WithoutUv1(
            [Values(false, true)] bool twoPass)
        {
            var material = NewCase(twoPass);
            material.SetFloat("_ALVolumeColorUV", 2f);
            material.SetFloat("_ALVolumeColorDirection", 1f);
            material.EnableKeyword("POI_AUDIOLINK");
            material.EnableKeyword("POI_AL_VOLUMECOLOR");
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, NewQuad(1)),
                AtlasUseRefusal.CoordinateChannelMissing, "'_ALVolumeColorUV'");
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, NewQuad(2)));
        }

        // --- Falsifier 5: split PBR coordinates are independent of the plain read.
        [Test]
        public void PackedMapNeedsOnlyTheChannelsSampled(
            [Values(false, true)] bool twoPass,
            [Values("_RGBAMetallicMaps", "_RGBASmoothnessMaps")] string map)
        {
            var material = NewCase(twoPass);
            material.SetTexture(map, _fixture.NewRouteTexture(64));
            material.SetFloat(map + "UV", 3f);
            material.EnableKeyword("VIGNETTE");
            material.EnableKeyword("PROP_" + map.Substring(1).ToUpperInvariant());
            var mesh = NewQuad(2);
            var channels = new[] { "Red", "Green", "Blue", "Alpha" };
            foreach (var channel in channels)
            {
                material.SetFloat("_RGBAPBR" + channel + "Enabled", 0f);
                material.SetFloat("_RGBA" + channel + "PBRSplitMaskSample", 0f);
            }

            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, mesh));
            material.SetFloat("_RGBAPBRRedEnabled", 1f);
            material.SetFloat("_RGBARedEnable", 1f);
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, mesh),
                AtlasUseRefusal.CoordinateChannelMissing, map + "UV");

            foreach (var channel in channels)
            {
                material.SetFloat("_RGBA" + channel + "PBRSplitMaskSample", 1f);
            }

            material.SetFloat("_RGBARedPBRUV", 2f);
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, mesh));
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, NewQuad(3)),
                AtlasUseRefusal.CoordinateChannelMissing, "'_RGBARedPBRUV'");
        }

        // --- Falsifier 6: the center-out sample uses the view, not the map UV.
        [Test]
        public void CenterOutMapNeedsNoMeshChannel(
            [Values(false, true)] bool twoPass,
            [Values("", "1", "2", "3")] string slot)
        {
            var material = NewCase(twoPass);
            var map = "_EmissionMap" + slot;
            material.SetTexture(map, _fixture.NewRouteTexture(64));
            material.SetFloat(map + "UV", 1f);
            material.SetFloat("_EnableEmission" + slot, 1f);
            material.SetFloat("_ScrollingEmission" + slot, 0f);
            material.EnableKeyword(slot == "" ? "_EMISSION" : "POI_EMISSION_" + slot);
            var mesh = NewQuad();
            material.SetFloat("_EmissionCenterOutEnabled" + slot, 0f);
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, mesh),
                AtlasUseRefusal.CoordinateChannelMissing, map + "UV");
            material.SetFloat("_EmissionCenterOutEnabled" + slot, 1f);
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, mesh));
        }

        private Material NewRgbMask(bool twoPass)
        {
            var material = NewCase(twoPass);
            material.SetTexture("_RGBMask", _fixture.NewRouteTexture(64));
            material.SetFloat("_RGBMaskUV", 1f);
            material.EnableKeyword("VIGNETTE");
            material.EnableKeyword("PROP_RGBMASK");
            return material;
        }

        // --- Falsifier 7: vertex color replaces the RGB mask sample.
        [Test]
        public void VertexColorMaskNeedsNoMeshChannel(
            [Values(false, true)] bool twoPass)
        {
            var material = NewRgbMask(twoPass);
            var mesh = NewQuad();
            material.SetFloat("_RGBMaskType", 0f);
            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, mesh),
                AtlasUseRefusal.CoordinateChannelMissing, "'_RGBMaskUV'");
            material.SetFloat("_RGBMaskType", 1f);
            PoiyomiReviewedFixture.AssertAdmitted(
                _fixture.CaptureSingle(material, mesh));
        }

        [Test]
        public void DynamicViewOrVertexModeCannotHideAMissingChannel(
            [Values("_RGBMaskType", "_EmissionCenterOutEnabled")] string mode,
            [Values(false, true)] bool animated)
        {
            var material = mode == "_RGBMaskType"
                ? NewRgbMask(false)
                : NewEmissionMaterial(1f, true);
            material.SetFloat(mode, 1f);
            if (animated)
            {
                _fixture.AnimateScalar(_fixture.Root, mode);
            }
            else
            {
                var block = new MaterialPropertyBlock();
                block.SetFloat(mode, 0f);
                _fixture.Root.GetComponentInChildren<SkinnedMeshRenderer>()
                    .SetPropertyBlock(block);
            }

            PoiyomiReviewedFixture.AssertRefused(
                _fixture.CaptureSingle(material, NewQuad()),
                animated ? AtlasUseRefusal.AnimatedRouteProperty
                    : AtlasUseRefusal.PropertyBlockOnRouteProperty,
                mode);
        }
    }
}
