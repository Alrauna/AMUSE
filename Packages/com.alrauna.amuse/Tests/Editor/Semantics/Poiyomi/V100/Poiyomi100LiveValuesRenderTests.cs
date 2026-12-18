using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The render oracle for the dead value families of the Poiyomi
    /// 10.0.29 rows (2026-12-18 Poiyomi 10.0 live-value review,
    /// docs/decisions.md "Attestation"). The model drops the values of
    /// a dead family from the material key. A wrong member would merge
    /// two materials that render differently. Each case renders a lit
    /// sphere with the family keyword off, changes every member that
    /// the model calls dead, and renders again. No channel of any
    /// pixel may move by more than one step. The row control then
    /// changes the main color and must move the render, so a case
    /// cannot pass on a frame that ignores the material.
    /// </summary>
    public sealed class Poiyomi100LiveValuesRenderTests
    {
        private const float PerturbStep = 0.37f;
        private const int PatternSize = 16;
        private const int NoiseSize = 4;
        private const int Tolerance = 1;

        private readonly List<UnityEngine.Object> tracked =
            new List<UnityEngine.Object>();

        private Texture2D patternTexture;
        private Texture2D noiseTexture;
        private Texture2DArray noiseArray;
        private Texture3D noiseVolume;
        private Cubemap noiseCube;

        [SetUp]
        public void SetUp()
        {
            patternTexture = Track(NewPatternTexture());
            noiseTexture = Track(NewNoiseTexture());
            noiseArray = Track(NewNoiseArray());
            noiseVolume = Track(NewNoiseVolume());
            noiseCube = Track(NewNoiseCube());
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in tracked)
            {
                if (obj != null)
                {
                    UnityEngine.Object.DestroyImmediate(obj);
                }
            }

            tracked.Clear();
        }

        private static IEnumerable<TestCaseData> DeadFamilyCases()
        {
            foreach (var family in Poiyomi100LiveValues.Model.Families)
            {
                yield return new TestCaseData(family.Name, false)
                    .SetName("Dead 10.0 family '" + family.Name +
                             "' holds on the main row");
                yield return new TestCaseData(family.Name, true)
                    .SetName("Dead 10.0 family '" + family.Name +
                             "' holds on the two pass row");
            }
        }

        /// <summary>
        /// One dead family on one 10.0.29 row. The no-op guards prove
        /// that every perturbed name is a family member that the dead
        /// set of the model holds, so the case never perturbs nothing.
        /// </summary>
        [Test]
        [TestCaseSource(nameof(DeadFamilyCases))]
        public void DeadFamilyValuesDoNotChangeTheRender(
            string familyName, bool twoPass)
        {
            var family = Poiyomi100LiveValues.Model.Families
                .Single(candidate => candidate.Name == familyName);
            var shader = LoadShader(twoPass);
            var material = Track(new Material(shader));
            material.SetTexture(Poiyomi100Properties.MainTex, patternTexture);
            material.DisableKeyword(familyName);

            Assert.That(
                family.IsOff(material, shader.name), Is.True,
                "no-op guard: the family must be off with its keyword" +
                " disabled");
            var dead = Poiyomi100LiveValues.Model.DeadProperties(
                material, shader.name, name => false);
            var perturbed = family.Properties
                .Where(dead.Contains)
                .Where(name => shader.FindPropertyIndex(name) >= 0)
                .ToList();
            Assert.That(
                perturbed, Is.Not.Empty,
                "no-op guard: the case must perturb at least one" +
                " property of the row that the model calls dead");

            using var harness = new PoiyomiRenderHarness();
            // The first render compiles the variant. It is discarded.
            harness.Render(material);
            var before = harness.Render(material);
            AssertFrameLooksRendered(before, familyName, twoPass);
            foreach (var name in perturbed)
            {
                PerturbOneValue(material, name);
            }

            var after = harness.Render(material);
            var largest = LargestChannelDifference(before, after);
            Assert.That(
                largest, Is.LessThanOrEqualTo(Tolerance),
                "the dead family '" + familyName + "' changed the render" +
                (twoPass ? " of the two pass row" : " of the main row") +
                ". The perturbed names are: " +
                string.Join(", ", perturbed));

            var color = material.GetColor(Poiyomi100Properties.Color);
            material.SetColor(
                Poiyomi100Properties.Color,
                new Color(
                    color.r + PerturbStep,
                    color.g - PerturbStep,
                    color.b + PerturbStep,
                    color.a));
            var control = harness.Render(material);
            Assert.That(
                LargestChannelDifference(after, control),
                Is.GreaterThan(Tolerance),
                "row control: the main color must move the render");
        }

        // --- P10-LV-160: a 9.3 family member that 10.0 reads elsewhere ---

        /// <summary>
        /// 9.3 reads <c>_RimBlur</c> only under the lilToon rim style,
        /// so its family drops the value when that style is off. 10.0.29
        /// also passes <c>_RimBlur</c> to the Poiyomi rim style. With
        /// the Poiyomi style on and the lilToon style off, the value
        /// moves the render, so the 10.0 model must keep it live.
        /// </summary>
        [Test]
        public void ARimBlurThatTheTenZeroPoiyomiRimReadsStaysLive(
            [Values(false, true)] bool twoPass)
        {
            var shader = LoadShader(twoPass);
            var material = Track(new Material(shader));
            material.SetTexture(Poiyomi100Properties.MainTex, patternTexture);
            material.EnableKeyword("_GLOSSYREFLECTIONS_OFF");
            material.EnableKeyword("_RIMSTYLE_POIYOMI");
            material.DisableKeyword("_RIMSTYLE_LILTOON");
            material.SetFloat("_RimStyle", 0f);
            material.SetFloat("_EnableRimLighting", 1f);

            using var harness = new PoiyomiRenderHarness();
            harness.Render(material);
            var before = harness.Render(material);
            AssertFrameLooksRendered(before, "_RIMSTYLE_LILTOON", twoPass);
            material.SetFloat("_RimBlur", material.GetFloat("_RimBlur") - PerturbStep);
            var after = harness.Render(material);
            Assert.That(
                LargestChannelDifference(before, after),
                Is.GreaterThan(Tolerance),
                "no-op guard: the Poiyomi rim must read _RimBlur");

            Assert.That(
                Poiyomi100LiveValues.Model.DeadProperties(
                    material, shader.name, name => false),
                Does.Not.Contain("_RimBlur"),
                "the 10.0 model must keep _RimBlur live while the" +
                " Poiyomi rim reads it");
        }

        // --- the perturbation ---------------------------------------

        /// <summary>
        /// A float gains 0.37. A color or vector gains 0.37 on every
        /// channel. A texture becomes the noise texture of its
        /// dimension, with a moved scale and offset.
        /// </summary>
        private void PerturbOneValue(Material material, string name)
        {
            var shader = material.shader;
            var index = shader.FindPropertyIndex(name);
            switch (shader.GetPropertyType(index))
            {
                case ShaderPropertyType.Color:
                    var color = material.GetColor(name);
                    material.SetColor(
                        name,
                        new Color(
                            color.r + PerturbStep,
                            color.g + PerturbStep,
                            color.b + PerturbStep,
                            color.a + PerturbStep));
                    return;
                case ShaderPropertyType.Vector:
                    var vector = material.GetVector(name);
                    material.SetVector(
                        name,
                        vector + Vector4.one * PerturbStep);
                    return;
                case ShaderPropertyType.Texture:
                    material.SetTexture(
                        name,
                        NoiseOf(shader.GetPropertyTextureDimension(index)));
                    material.SetTextureScale(name, new Vector2(1.5f, 0.75f));
                    material.SetTextureOffset(name, new Vector2(0.25f, 0.5f));
                    return;
                case ShaderPropertyType.Int:
                    material.SetInteger(name, material.GetInteger(name) + 1);
                    return;
                default:
                    material.SetFloat(
                        name, material.GetFloat(name) + PerturbStep);
                    return;
            }
        }

        private Texture NoiseOf(TextureDimension dimension)
        {
            switch (dimension)
            {
                case TextureDimension.Tex2D:
                    return noiseTexture;
                case TextureDimension.Tex2DArray:
                    return noiseArray;
                case TextureDimension.Tex3D:
                    return noiseVolume;
                case TextureDimension.Cube:
                    return noiseCube;
                default:
                    Assert.Fail("fixture gap: no noise texture of the" +
                                " dimension " + dimension);
                    return null;
            }
        }

        // --- the lookups and compares -------------------------------

        private static Shader LoadShader(bool twoPass)
        {
            var guid = twoPass
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TenZeroMainShaderGuid;
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed 10.0 shader resolves" +
                " by its GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(shader, Is.Not.Null);
            return shader;
        }

        /// <summary>
        /// The frame must hold more than one color and no magenta of
        /// the error shader, or the compare would pass on two equal
        /// broken frames.
        /// </summary>
        private static void AssertFrameLooksRendered(
            Color32[] render, string familyName, bool twoPass)
        {
            var distinct = new HashSet<int>();
            var magenta = 0;
            foreach (var pixel in render)
            {
                distinct.Add(pixel.r << 16 | pixel.g << 8 | pixel.b);
                if (pixel.r == 255 && pixel.g == 0 && pixel.b == 255)
                {
                    magenta++;
                }
            }

            var context = "family '" + familyName + "'" +
                          (twoPass ? " on the two pass row" : " on the main row");
            Assert.That(
                distinct.Count, Is.GreaterThan(1),
                context + ": the frame must not be uniform");
            Assert.That(
                magenta, Is.EqualTo(0),
                context + ": the frame must not hold the error shader");
        }

        private static int LargestChannelDifference(
            Color32[] first, Color32[] second)
        {
            Assert.That(second.Length, Is.EqualTo(first.Length));
            var largest = 0;
            for (var index = 0; index < first.Length; index++)
            {
                largest = Math.Max(largest, Math.Abs(first[index].r - second[index].r));
                largest = Math.Max(largest, Math.Abs(first[index].g - second[index].g));
                largest = Math.Max(largest, Math.Abs(first[index].b - second[index].b));
                largest = Math.Max(largest, Math.Abs(first[index].a - second[index].a));
            }

            return largest;
        }

        // --- the textures -------------------------------------------

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            tracked.Add(obj);
            return obj;
        }

        private static Texture2D NewPatternTexture()
        {
            var texture = new Texture2D(
                PatternSize, PatternSize, TextureFormat.RGBA32, false)
            {
                name = "AMUSE poiyomi 10 render oracle main texture",
            };
            var pixels = new Color32[PatternSize * PatternSize];
            for (var index = 0; index < pixels.Length; index++)
            {
                var x = index % PatternSize;
                var y = index / PatternSize;
                pixels[index] = new Color32(
                    (byte)(120 + x * 4),
                    (byte)(100 + y * 4),
                    (byte)(140 + ((x + y) & 7) * 8),
                    255);
            }

            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static Color32 Noise(int x, int y, int z)
        {
            return new Color32(
                (byte)(30 + x * 50 + z * 7),
                (byte)(200 + y * 10 - z * 9),
                (byte)(20 + ((x + y + z) & 3) * 60),
                255);
        }

        private static Color32[] NoisePixels(int z)
        {
            var pixels = new Color32[NoiseSize * NoiseSize];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = Noise(index % NoiseSize, index / NoiseSize, z);
            }

            return pixels;
        }

        private static Texture2D NewNoiseTexture()
        {
            var texture = new Texture2D(
                NoiseSize, NoiseSize, TextureFormat.RGBA32, false)
            {
                name = "AMUSE poiyomi 10 render oracle noise texture",
            };
            texture.SetPixels32(NoisePixels(0));
            texture.Apply(false, false);
            return texture;
        }

        private static Texture2DArray NewNoiseArray()
        {
            var texture = new Texture2DArray(
                NoiseSize, NoiseSize, 4, TextureFormat.RGBA32, false)
            {
                name = "AMUSE poiyomi 10 render oracle noise array",
            };
            for (var slice = 0; slice < 4; slice++)
            {
                texture.SetPixels32(NoisePixels(slice), slice);
            }

            texture.Apply(false, false);
            return texture;
        }

        private static Texture3D NewNoiseVolume()
        {
            var texture = new Texture3D(
                NoiseSize, NoiseSize, NoiseSize, TextureFormat.RGBA32, false)
            {
                name = "AMUSE poiyomi 10 render oracle noise volume",
            };
            var pixels = new List<Color32>();
            for (var z = 0; z < NoiseSize; z++)
            {
                pixels.AddRange(NoisePixels(z));
            }

            texture.SetPixels32(pixels.ToArray());
            texture.Apply(false, false);
            return texture;
        }

        private static Cubemap NewNoiseCube()
        {
            var texture = new Cubemap(NoiseSize, TextureFormat.RGBA32, false)
            {
                name = "AMUSE poiyomi 10 render oracle noise cube",
            };
            for (var face = 0; face < 6; face++)
            {
                var colors = NoisePixels(face)
                    .Select(pixel => (Color)pixel)
                    .ToArray();
                texture.SetPixels(colors, (CubemapFace)face);
            }

            texture.Apply(false, false);
            return texture;
        }
    }
}
