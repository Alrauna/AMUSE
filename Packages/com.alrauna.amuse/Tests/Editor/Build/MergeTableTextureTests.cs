using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The table texture of a generated merge material: one exact
    /// float texel per table entry and ID, holding the value the shader
    /// would have seen as a plain uniform. Spec section 6.5.
    /// </summary>
    public sealed class MergeTableTextureTests
    {
        private readonly TestTransientScope _scope = new TestTransientScope();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        /// <summary>
        /// Catches: a lossy, filtered, wrapped or mipmapped table, which
        /// would blend the values of neighboring IDs or entries.
        /// </summary>
        [Test]
        public void TheTableHoldsOneExactUnfilteredTexelPerEntryAndId()
        {
            var layout = Layout(
                new MergeTableEntry("_AsUnlit", MergeValueKind.Float),
                new MergeTableEntry("_Color2nd", MergeValueKind.Vector));
            var values = new[]
            {
                Values(("_AsUnlit", MergeValue.Float(0.1f)),
                    ("_Color2nd", MergeValue.Vector(new Vector4(0f, 0f, 0f, 0.3f)))),
                Values(("_AsUnlit", MergeValue.Float(0.7f)),
                    ("_Color2nd", MergeValue.Vector(new Vector4(0f, 0f, 0f, -2.5f)))),
            };

            var table = _scope.Track(
                MergeTableTexture.Build(RowShader(), layout, values));

            Assert.That(table.format, Is.EqualTo(TextureFormat.RGBAFloat));
            Assert.That(table.width, Is.EqualTo(2));
            Assert.That(table.height, Is.EqualTo(2));
            Assert.That(table.mipmapCount, Is.EqualTo(1));
            Assert.That(table.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(table.wrapModeU, Is.EqualTo(UnityEngine.TextureWrapMode.Clamp));
            Assert.That(table.wrapModeV, Is.EqualTo(UnityEngine.TextureWrapMode.Clamp));
            Assert.That(table.isDataSRGB, Is.False);
            using (var serialized = new SerializedObject(table))
            {
                Assert.That(
                    serialized.FindProperty("m_StreamingMipmaps").boolValue,
                    Is.True);
            }

            var texels = table.GetPixelData<float>(0);
            // Row 1 (ID 1), column 1 (_Color2nd), alpha.
            Assert.That(texels[(1 * 2 + 1) * 4 + 3], Is.EqualTo(-2.5f));
            // Row 1 (ID 1), column 0 (_AsUnlit), red.
            Assert.That(texels[(1 * 2 + 0) * 4 + 0], Is.EqualTo(0.7f));
            // Row 0 (ID 0), column 0 (_AsUnlit), red.
            Assert.That(texels[0], Is.EqualTo(0.1f));
        }

        /// <summary>
        /// --- Falsifier 1: a table that stores every value as the
        /// material holds it. In linear color space Unity converts a
        /// plain color and a gamma float to linear before the shader
        /// reads them, and leaves an HDR color and a vector alone. The
        /// table must hold what the shader would have read. ---
        /// </summary>
        [Test]
        public void EachValueIsStoredAsTheShaderWouldHaveReadIt()
        {
            Assume.That(
                QualitySettings.activeColorSpace, Is.EqualTo(ColorSpace.Linear),
                "fixture precondition: the project renders in linear space");
            var layout = Layout(
                new MergeTableEntry("_Color", MergeValueKind.Vector),
                new MergeTableEntry("_EmissionColor", MergeValueKind.Vector),
                new MergeTableEntry("_Metallic", MergeValueKind.Float),
                new MergeTableEntry("_AsUnlit", MergeValueKind.Float));
            var half = new Vector4(0.5f, 0.5f, 0.5f, 0.5f);
            var values = new[]
            {
                Values(("_Color", MergeValue.Vector(half)),
                    ("_EmissionColor", MergeValue.Vector(half)),
                    ("_Metallic", MergeValue.Float(0.5f)),
                    ("_AsUnlit", MergeValue.Float(0.5f))),
                Values(("_Color", MergeValue.Vector(half)),
                    ("_EmissionColor", MergeValue.Vector(half)),
                    ("_Metallic", MergeValue.Float(0.5f)),
                    ("_AsUnlit", MergeValue.Float(0.5f))),
            };

            var table = _scope.Track(
                MergeTableTexture.Build(RowShader(), layout, values));

            // Columns are sorted: _AsUnlit, _Color, _EmissionColor, _Metallic.
            var linear = Mathf.GammaToLinearSpace(0.5f);
            var texels = table.GetPixelData<float>(0);
            Assert.That(texels[0 * 4 + 0], Is.EqualTo(0.5f), "_AsUnlit");
            Assert.That(texels[1 * 4 + 0], Is.EqualTo(linear), "_Color red");
            Assert.That(texels[1 * 4 + 3], Is.EqualTo(0.5f), "_Color alpha");
            Assert.That(texels[2 * 4 + 0], Is.EqualTo(0.5f), "_EmissionColor");
            Assert.That(texels[3 * 4 + 0], Is.EqualTo(linear), "_Metallic");
        }

        /// <summary>
        /// Catches: a table built from values that do not match the
        /// layout, which would leave a texel at zero for some ID.
        /// </summary>
        [Test]
        public void ValuesThatDoNotMatchTheLayoutThrow()
        {
            var layout = Layout(
                new MergeTableEntry("_Color", MergeValueKind.Vector));
            var color = MergeValue.Vector(Vector4.one);

            Assert.Throws<ArgumentException>(() => MergeTableTexture.Build(
                RowShader(), layout, new[] { Values(("_Color", color)) }));
            Assert.Throws<ArgumentException>(() => MergeTableTexture.Build(
                RowShader(), layout, new[]
                {
                    Values(("_Color", color)),
                    Values(("_Color2nd", color)),
                }));
            Assert.Throws<ArgumentException>(() => MergeTableTexture.Build(
                RowShader(), layout, new[]
                {
                    Values(("_Color", color)),
                    Values(("_Color", MergeValue.Float(1f))),
                }));
            Assert.Throws<ArgumentException>(() => MergeTableTexture.Build(
                RowShader(),
                Layout(new MergeTableEntry(
                    "_AmuseNoSuchProperty", MergeValueKind.Float)),
                new[]
                {
                    Values(("_AmuseNoSuchProperty", MergeValue.Float(1f))),
                    Values(("_AmuseNoSuchProperty", MergeValue.Float(1f))),
                }));
        }

        /// <summary>
        /// Catches: a table that refuses the tiling and offset entry of
        /// a texture, because the shader declares no property under the
        /// <c>_ST</c> name, or one that converts it like a color. Unity
        /// hands the shader the tiling and offset exactly as the
        /// material holds them, so each ID's texel holds the raw
        /// vector.
        /// </summary>
        [Test]
        public void ATextureTilingAndOffsetEntryIsStoredAsTheRawVector()
        {
            var layout = Layout(
                new MergeTableEntry("_MatCapTex_ST", MergeValueKind.Vector));
            var values = new[]
            {
                Values(("_MatCapTex_ST",
                    MergeValue.Vector(new Vector4(0.5f, 0.5f, 0.25f, 0.75f)))),
                Values(("_MatCapTex_ST",
                    MergeValue.Vector(new Vector4(2f, 3f, -0.5f, 0.125f)))),
            };

            var table = _scope.Track(
                MergeTableTexture.Build(RowShader(), layout, values));

            var texels = table.GetPixelData<float>(0);
            Assert.That(
                new[] { texels[0], texels[1], texels[2], texels[3] },
                Is.EqualTo(new[] { 0.5f, 0.5f, 0.25f, 0.75f }));
            Assert.That(
                new[] { texels[4], texels[5], texels[6], texels[7] },
                Is.EqualTo(new[] { 2f, 3f, -0.5f, 0.125f }));
        }

        /// <summary>
        /// Catches: a table that takes any name ending in <c>_ST</c>,
        /// although no texture of the shader carries it.
        /// </summary>
        [Test]
        public void ATilingEntryOfATextureTheShaderLacksThrows()
        {
            Assert.Throws<ArgumentException>(() => MergeTableTexture.Build(
                RowShader(),
                Layout(new MergeTableEntry(
                    "_AmuseNoSuchTexture_ST", MergeValueKind.Vector)),
                new[]
                {
                    Values(("_AmuseNoSuchTexture_ST", MergeValue.Vector(Vector4.one))),
                    Values(("_AmuseNoSuchTexture_ST", MergeValue.Vector(Vector4.one))),
                }));
        }

        private static Shader RowShader()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                AssetDatabase.GUIDToAssetPath(
                    LilToonSourceAttestation.SupportedShaderGuid));
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            return shader;
        }

        private static MergeTableLayout Layout(params MergeTableEntry[] entries)
        {
            return new MergeTableLayout(
                2,
                entries,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>());
        }

        private static IReadOnlyDictionary<string, MergeValue> Values(
            params (string Property, MergeValue Value)[] values)
        {
            var result = new Dictionary<string, MergeValue>(StringComparer.Ordinal);
            foreach (var (property, value) in values)
            {
                result.Add(property, value);
            }

            return result;
        }
    }
}
