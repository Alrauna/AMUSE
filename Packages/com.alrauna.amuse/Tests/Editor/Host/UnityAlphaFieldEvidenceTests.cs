using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Tests.Editor.Shared;
using System;
using System.Collections.Generic;
using System.IO;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using NUnit.Framework;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Alrauna.Amuse.Tests.Editor.Build;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    /// <summary>
    /// Coverage of the one Unity implementation of <c>AlphaFieldProvider</c>. Every
    /// negative case is a refusal predicate: unprovable texture state must return
    /// false with a null field, never a field that fabricates opacity.
    /// </summary>
    // Falsifier header, dated 2026-11-10. The BC5 refusal tests of this
    // class stay synthetic. The capture policy, not the producer, owns
    // the BC5 refusal, so the replacement-copy BC5 test pins it with a
    // version injection and restores the production state after the
    // test. The admitted capture tests drop the version seam. They
    // read the installed producer version through production admission
    // and skip by name when the package is absent.
    public sealed class UnityAlphaFieldEvidenceTests
    {
        private const string TempFolder = "Assets/AmuseTests_AlphaField";
        private const string CaptureContainerPath = "Assets/AmuseTests_PersistedCapture.asset";
        private const int Size = 4;
        private const int RedMaskSize = 8;

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_AlphaField");
            }
        }

        [TearDown]
        public void TearDown()
        {
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(CaptureContainerPath) != null)
            {
                AssetDatabase.DeleteAsset(CaptureContainerPath);
            }

            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        /// <summary>
        /// Bottom-left texel 128, top-right texel 254, every other texel opaque. The
        /// asymmetry is deliberate: a uniform field cannot detect a row flip or an
        /// axis swap, and <see cref="AlphaTextureData"/> short-circuits on a fully
        /// opaque field before any geometry is examined.
        /// </summary>
        private static Color32[] AsymmetricPixels()
        {
            var pixels = new Color32[Size * Size];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(64, 32, 16, 255);
            }

            pixels[0] = new Color32(64, 32, 16, 128);
            pixels[pixels.Length - 1] = new Color32(64, 32, 16, 254);
            return pixels;
        }

        private static Color32[] UniformPixels(int width, int height, byte alpha)
        {
            var pixels = new Color32[width * height];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(64, 32, 16, alpha);
            }

            return pixels;
        }

        private static Texture2D Import(
            string name,
            Color32[] pixels,
            int width,
            int height,
            Action<TextureImporter> configure = null)
        {
            var path = TempFolder + "/" + name + ".png";
            return TestTextureImport.WritePng(
                path, width, height, pixels, importer =>
                {
                    importer.mipmapEnabled = false;
                    importer.isReadable = true;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    configure?.Invoke(importer);
                });
        }

        private static Texture2D ImportAsymmetric(
            string name,
            Action<TextureImporter> configure = null)
        {
            return Import(name, AsymmetricPixels(), Size, Size, configure);
        }

        /// <summary>
        /// Builds a texture asset directly in a chosen format, for formats the
        /// importer will not produce cleanly. The result is a real project asset with
        /// a resolvable identity, which is all the producer's contract requires.
        /// </summary>
        private static Texture2D CreateTextureAsset(string name, TextureFormat format)
        {
            var texture = new Texture2D(Size, Size, format, false);
            texture.SetPixels32(AsymmetricPixels());
            texture.Apply();
            AssetDatabase.CreateAsset(texture, TempFolder + "/" + name + ".asset");

            var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(TempFolder + "/" + name + ".asset");
            Assert.That(loaded, Is.Not.Null, $"Texture asset '{name}' must load.");
            return loaded;
        }

        /// <summary>
        /// Requests a specific <see cref="TextureFormat"/> through a real platform
        /// override. The "DefaultTexturePlatform" pseudo-entry rejects several valid
        /// formats with a console error, so the active standalone platform is used.
        /// </summary>
        private static Action<TextureImporter> Format(TextureImporterFormat format)
        {
            return importer =>
            {
                var settings = importer.GetPlatformTextureSettings("Standalone");
                settings.overridden = true;
                settings.format = format;
                importer.SetPlatformTextureSettings(settings);
            };
        }

        /// <summary>
        /// Level 0 of the captured chain, for the cases that are only about mip 0.
        /// Those cases deliberately unwrap here; full-chain cases use
        /// <see cref="TryChain(Texture, out AlphaMipChain)"/> instead.
        /// <para>
        /// Unwrapping preserves each case's <em>subject</em>, not its literal
        /// expectations: the GPU route stores the predicate rather than the alpha
        /// magnitude, so assertions that formerly read 128 or 254 were correctly
        /// changed to assert 0, against a 255 anchor.
        /// </para>
        /// </summary>
        private static bool TryField(Texture texture, out AlphaTextureData field)
        {
            return TryField(texture, TextureChannel.Alpha, out field);
        }

        private static bool TryField(
            Texture texture,
            TextureChannel channel,
            out AlphaTextureData field)
        {
            field = null;
            if (!TryChain(texture, channel, out var chain))
            {
                return false;
            }

            field = chain[0];
            return true;
        }

        private static bool TryChain(Texture texture, out AlphaMipChain chain)
        {
            return TryChain(texture, TextureChannel.Alpha, out chain);
        }

        private static bool TryChain(
            Texture texture,
            TextureChannel channel,
            out AlphaMipChain chain)
        {
            var evidence = new CapturedAlphaFieldBag(new[] { texture });
            Assert.That(
                UnityTextureEvidence.TryGetSourceId(texture, out var sourceId),
                Is.True,
                "The fixture texture must have a resolvable source identity.");
            return evidence.TryGetAlphaField(sourceId, channel, out chain);
        }

        // --- Positive evidence -------------------------------------------------

        [Test]
        public void SupportedImport_ReportsImportedDimensions()
        {
            var texture = ImportAsymmetric("dimensions");

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.Width, Is.EqualTo(texture.width));
            Assert.That(field.Height, Is.EqualTo(texture.height));
            Assert.That(field.Width, Is.EqualTo(Size));
            Assert.That(field.Height, Is.EqualTo(Size));
        }

        /// <summary>
        /// The highest-risk defect in this producer. The R8 readback is row-major
        /// bottom-to-top and so is <see cref="AlphaTextureData"/>, so a correct
        /// implementation copies straight across. A flip or transpose would still
        /// pass a uniform fixture.
        /// <para>
        /// The stored bytes are the <em>predicate</em>, not the alpha magnitude:
        /// sampled alpha exactly one stores 255, and every finite value below one
        /// stores 0. The fixture's 128 and 254 texels are both strictly below one,
        /// so both read 0 while their opaque neighbours read 255 - which is what
        /// makes the asymmetry detectable at all.
        /// </para>
        /// </summary>
        [Test]
        public void SupportedImport_PreservesBottomToTopRowOrder()
        {
            var texture = ImportAsymmetric("roworder");

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(
                field.GetAlpha(0, 0),
                Is.EqualTo(0),
                "Texel (0,0) is the bottom-left texel; its alpha 128 is below one.");
            Assert.That(
                field.GetAlpha(Size - 1, Size - 1),
                Is.EqualTo(0),
                "Texel (3,3) is the top-right texel; its alpha 254 is below one.");
            Assert.That(
                field.GetAlpha(1, 1),
                Is.EqualTo(255),
                "An interior opaque texel must be exactly 255, so the two zeroes "
                + "above are a real asymmetry and not a blank field.");
        }

        [Test]
        public void SupportedImport_MarksEveryOtherTexelExactlyOpaque()
        {
            var texture = ImportAsymmetric("exactbytes");

            Assert.That(TryField(texture, out var field), Is.True);
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    if ((x == 0 && y == 0) || (x == Size - 1 && y == Size - 1))
                    {
                        continue;
                    }

                    Assert.That(
                        field.GetAlpha(x, y),
                        Is.EqualTo(255),
                        $"Texel ({x},{y}) is opaque in the fixture.");
                }
            }

            Assert.That(field.IsFullyOpaque, Is.False);
            Assert.That(field.IsFullyNonOpaque, Is.False);
        }

        // --- Format policy -----------------------------------------------------
        //
        // The formats still refused below are refused by the closed allowlist,
        // which is checked before any GPU call. The formats now admitted were
        // refused historically because Unity's CPU decoder reported 255 for a texel
        // whose source alpha was strictly below one; the GPU route does not.

        /// <summary>
        /// The ordinary avatar import: non-readable and block-compressed. Both were
        /// refusals before this milestone.
        /// <para>
        /// The fixture is 8x8 rather than 4x4 because a 4x4 block-compressed texture
        /// is a single compression block, in which the encoder legitimately snaps
        /// 254 to 255 - the imported field really is opaque there, and the predicate
        /// correctly reports it.
        /// </para>
        /// </summary>
        [Test]
        public void DefaultImport_IsNotReadableAndCompressed_AndIsStillCaptured()
        {
            var texture = Import("default", QuadrantPixels(), 8, 8, importer =>
            {
                importer.isReadable = false;
                importer.textureCompression = TextureImporterCompression.Compressed;
            });

            Assert.That(texture.isReadable, Is.False, "The Unity default is non-readable.");
            Assert.That(
                TryField(texture, out var field), Is.True,
                "isReadable governs the CPU copy; GPU readback reads the GPU "
                + "resource, so a non-readable texture is now captured.");
            Assert.That(field.GetAlpha(1, 1), Is.EqualTo(255), "alpha 255");
            Assert.That(field.GetAlpha(5, 1), Is.EqualTo(0), "alpha 254");
        }

        /// <summary>
        /// 8x8 quadrants: alpha 255 for x &lt; 4, 254 otherwise. Block-compressed
        /// formats encode 4x4 blocks, so a 4x4 fixture is a single block in which
        /// the encoder legitimately snaps 254 to 255 - the imported field really is
        /// opaque there. Separating maximum from submaximum therefore needs the
        /// submaximum in a <em>different</em> block, which is the arrangement the
        /// merged research characterization uses.
        /// </summary>
        private static Color32[] QuadrantPixels()
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] =
                        new Color32(64, 32, 16, x < 4 ? (byte)255 : (byte)254);
                }
            }

            return pixels;
        }

        /// <summary>
        /// Asserts a block-compressed format is admitted and still separates a
        /// source alpha of 254 from 255. Through the GPU the decode is exact; it was
        /// Unity's CPU decoder, not the format, that fabricated opacity.
        /// </summary>
        private static void AssertAdmittedCompressedFormat(
            Texture2D texture, TextureFormat expected)
        {
            Assert.That(
                texture.format, Is.EqualTo(expected),
                "The fixture must import in the format under test.");

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(
                field.GetAlpha(1, 1), Is.EqualTo(255),
                "Maximum alpha must satisfy the predicate exactly.");
            Assert.That(
                field.GetAlpha(5, 1), Is.EqualTo(0),
                "A representable submaximum in a different compression block must "
                + "read exactly 0. This is the case Unity's CPU decode fails.");
        }

        /// <summary>
        /// Asserts the refusal comes from the format specifically: the fixture really
        /// imported in the format under test, and it is readable, so neither a failed
        /// override nor a readability gate can make the test pass for another reason.
        /// </summary>
        private static void AssertRefusedForFormat(Texture2D texture, TextureFormat expected)
        {
            Assert.That(
                texture.format,
                Is.EqualTo(expected),
                "The fixture must import in the format under test.");
            Assert.That(
                texture.isReadable,
                Is.True,
                "The refusal must come from the format, not from readability.");
            Assert.That(texture.mipmapCount, Is.EqualTo(1));

            Assert.That(TryField(texture, out var field), Is.False);
            Assert.That(field, Is.Null);
        }

        // Through the GPU, DXT5 decodes a source alpha of 254 exactly.
        [Test]
        public void Dxt5_IsAdmittedAndSeparatesMaximumFromSubmaximum()
        {
            var texture = Import(
                "dxt5", QuadrantPixels(), 8, 8, Format(TextureImporterFormat.DXT5));

            AssertAdmittedCompressedFormat(texture, TextureFormat.DXT5);
        }

        // BC7 decompression is specified bit-accurate.
        [Test]
        public void Bc7_IsAdmittedAndSeparatesMaximumFromSubmaximum()
        {
            var texture = Import(
                "bc7", QuadrantPixels(), 8, 8, Format(TextureImporterFormat.BC7));

            AssertAdmittedCompressedFormat(texture, TextureFormat.BC7);
        }

        // Through the GPU the crunch transcode decodes exactly like its plain
        // shape: the resident texture is ordinary DXT5 block data, which is
        // the representation both capture and playback sample.
        [Test]
        public void CrunchedDxt5_IsAdmittedAndSeparatesMaximumFromSubmaximum()
        {
            var texture = Import(
                "crunch_dxt5", QuadrantPixels(), 8, 8,
                Format(TextureImporterFormat.DXT5Crunched));

            AssertAdmittedCompressedFormat(
                texture, TextureFormat.DXT5Crunched);
        }

        // DXT1 carries no alpha channel in its storage encoding, and the crunch
        // transcode targets plain DXT1 blocks, so every sampled texel is
        // exactly one. The quadrant alpha variation must leave the verdict
        // untouched.
        [Test]
        public void CrunchedDxt1_IsAdmittedAndAlphaSamplesExactlyOne()
        {
            var texture = Import(
                "crunch_dxt1", QuadrantPixels(), 8, 8,
                Format(TextureImporterFormat.DXT1Crunched));

            Assert.That(
                texture.format,
                Is.EqualTo(TextureFormat.DXT1Crunched),
                "The fixture must import in the format under test.");
            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.GetAlpha(1, 1), Is.EqualTo(255));
            Assert.That(
                field.GetAlpha(5, 1), Is.EqualTo(255),
                "DXT1 has no alpha channel, so every sampled texel is " +
                "exactly one.");
        }

        // The machine fact the admission grounds stand on: a crunched import's
        // reported graphics format and its exact Sample support. This test
        // fails loudly if an editor upgrade changes either, which is exactly
        // when the sampling-capability gate would need a measured, named
        // exemption instead of a silent behavior change.
        [Test]
        public void CrunchedImportsPinGraphicsFormatAndExactSampleSupport()
        {
            foreach (var (importerFormat, storageFormat) in new[]
            {
                (TextureImporterFormat.DXT1Crunched, TextureFormat.DXT1Crunched),
                (TextureImporterFormat.DXT5Crunched, TextureFormat.DXT5Crunched),
            })
            {
                var texture = Import(
                    "crunch_pin_" + importerFormat, QuadrantPixels(), 8, 8,
                    Format(importerFormat));

                Assert.That(
                    texture.format, Is.EqualTo(storageFormat),
                    importerFormat + " must import in its storage format.");
                Assert.That(
                    SystemInfo.IsFormatSupported(
                        texture.graphicsFormat, FormatUsage.Sample),
                    Is.True,
                    importerFormat + " reports graphicsFormat " +
                    texture.graphicsFormat + "; if exact Sample support is " +
                    "lost, the source-sampling gate needs a measured, named " +
                    "exemption like the RGB24 precedent.");
            }
        }

        // The whole crunch-encoded chain captures: crunch encodes every declared
        // level, and the route judges each resident level, so the admitted
        // format must produce the full chain, not just mip 0.
        [Test]
        public void CrunchedDxt5_MipmappedChainCapturesEveryDeclaredLevel()
        {
            var texture = ImportMipmapped(
                "crunch_dxt5_mips", QuadrantPixels(), 8, 8,
                TextureImporterFormat.DXT5Crunched);

            Assert.That(
                texture.format,
                Is.EqualTo(TextureFormat.DXT5Crunched),
                "The fixture must import in the format under test.");
            Assert.That(texture.mipmapCount, Is.GreaterThan(1));
            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(
                chain.Count,
                Is.EqualTo(texture.mipmapCount),
                "the captured chain must cover every declared level");
            for (var level = 0; level < chain.Count; level++)
            {
                Assert.That(
                    chain.IsLevelWithoutEvidence(level), Is.False,
                    "level " + level + " must capture with evidence");
            }

            Assert.That(
                chain[0].GetAlpha(1, 1), Is.EqualTo(255),
                "level 0 maximum must satisfy the predicate exactly");
            Assert.That(
                chain[0].GetAlpha(5, 1), Is.EqualTo(0),
                "level 0 must separate the representable submaximum");
        }

        // The pinned CPU-decode characterization for the streaming clone arm:
        // on this editor the CPU crunch decoder decodes a representable
        // submaximum exactly, matching the GPU route, so the clone arm
        // fabricates no exactly-one verdict on crunched data. This test
        // fails loudly if an editor upgrade changes that, which is exactly
        // when the clone arm needs a named guard instead of a silent
        // behavior change. An earlier measurement on a retired route
        // reported 254 rounding up to 255; it does not reproduce here and
        // the 2026-08-27 record had already moved the hazard off the
        // formats.
        [Test]
        public void CrunchedCpuDecodeMatchesTheGpuRouteOnSubmaximumQuadrants()
        {
            var texture = Import(
                "crunch_cpu_equivalence",
                QuadrantPixels(),
                8, 8,
                Format(TextureImporterFormat.DXT5Crunched));

            Assert.That(texture.format, Is.EqualTo(TextureFormat.DXT5Crunched));
            Assert.That(
                texture.isReadable, Is.True,
                "the CPU decoder fact needs the readable import");

            // The CPU decode of the import keeps the 254 quadrant at 254:
            // no exactly-one fabrication on the route the streaming clone
            // arm decodes through.
            var cpu = texture.GetPixels32();
            Assert.That(
                cpu[5].a, Is.EqualTo(254),
                "the CPU decoder must decode the submaximum quadrant " +
                "exactly");
            Assert.That(
                cpu[0].a, Is.EqualTo(255),
                "the CPU decoder must decode the maximum quadrant exactly");

            // The production GPU route on the same asset answers the same
            // predicate: 255 exactly one, 0 below one.
            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.GetAlpha(0, 0), Is.EqualTo(255));
            Assert.That(field.GetAlpha(4, 0), Is.EqualTo(0));
        }

        // Crunched is compressed, so the format gate sends the import away
        // from the source-image route: the route cannot answer for a texel
        // representation it never sees. The CPU clone decode cannot decode
        // crunched textures either, so the capture must fail closed with a
        // named refusal instead of answering from the authoring bytes or
        // throwing from the decode.
        [Test]
        public void StreamingCrunchedTextureRefusesCaptureWithUnsupportedFormat()
        {
            var texture = ImportStreamingMipmapped(
                "streaming_crunch", UniformPixels(8, 8, 255), 8, 8,
                TextureImporterFormat.DXT5Crunched);

            Assert.That(texture.format, Is.EqualTo(TextureFormat.DXT5Crunched));
            Assert.That(texture.streamingMipmaps, Is.True);
            var captured = UnityAlphaFieldEvidence.TryCapture(
                texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                out _, out var chain, out var refusal);
            Assert.That(
                captured, Is.False,
                "a crunched streaming import must refuse fail closed");
            Assert.That(
                refusal,
                Is.EqualTo(TextureCaptureRefusalReason.UnsupportedFormat),
                "a crunched streaming import must refuse with the " +
                "unsupported-format family");
            Assert.That(
                chain, Is.Null,
                "a refused capture must return no evidence");
        }

        // Measured: GetPixels32 rounds a half-precision alpha of 0.999 up to 255.
        [Test]
        public void ReadableRgbaHalf_Refuses()
        {
            var texture = ImportAsymmetric("half", Format(TextureImporterFormat.RGBAHalf));

            AssertRefusedForFormat(texture, TextureFormat.RGBAHalf);
        }

        // Four-bit alpha expands to 255 from 15; the predicate probably survives, but
        // the expansion rule was never verified, so it is not admitted.
        [Test]
        public void ReadableArgb4444_Refuses()
        {
            var texture = ImportAsymmetric("argb16", Format(TextureImporterFormat.ARGB16));

            AssertRefusedForFormat(texture, TextureFormat.ARGB4444);
        }

        /// <summary>
        /// The two remaining admitted formats, so the allow-list is covered by test
        /// and not only by the positive RGBA32 path. Maximum alpha must be exactly
        /// 255 and a representable submaximum exactly 0.
        /// </summary>
        [Test]
        public void ReadableAlpha8_IsAdmittedAndSeparatesMaximumFromSubmaximum()
        {
            var texture = ImportAsymmetric("alpha8", Format(TextureImporterFormat.Alpha8));

            Assert.That(texture.format, Is.EqualTo(TextureFormat.Alpha8));
            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.GetAlpha(1, 1), Is.EqualTo(255), "alpha 255");
            Assert.That(field.GetAlpha(0, 0), Is.EqualTo(0), "alpha 128");
            Assert.That(field.GetAlpha(Size - 1, Size - 1), Is.EqualTo(0), "alpha 254");
        }

        /// <summary>
        /// ARGB32 is created as a texture asset rather than requested from the
        /// importer, which rejects it for the Default texture type with a console
        /// error and then produces it anyway. The producer opens no importer, so how
        /// the asset came to be in this format is outside its contract: what it must
        /// handle is an ARGB32 <see cref="Texture2D"/> with a project identity, which
        /// is exactly what this builds.
        /// <para>
        /// Exact Sample support for the fixture's own graphics format selects the
        /// branch. On a host that samples the format exactly, the capture admits it
        /// and the shader reads alpha from ARGB32's channel order correctly. Input
        /// alpha 255 passes the opaque predicate, and inputs 128 and 254 do not. On
        /// a host without that support, the real capture entry refuses with
        /// <see cref="TextureCaptureRefusalReason.UnavailableCapture"/> and returns
        /// no chain, so an unsampleable format never yields fabricated evidence.
        /// </para>
        /// </summary>
        [Test]
        public void ReadableArgb32RequiresExactSamplingSupport()
        {
            var texture = CreateTextureAsset("argb32", TextureFormat.ARGB32);

            Assert.That(texture.format, Is.EqualTo(TextureFormat.ARGB32));
            Assert.That(texture.mipmapCount, Is.EqualTo(1));

            if (SystemInfo.IsFormatSupported(texture.graphicsFormat, FormatUsage.Sample))
            {
                Assert.That(TryField(texture, out var field), Is.True);
                Assert.That(field.GetAlpha(1, 1), Is.EqualTo(255), "alpha 255");
                Assert.That(field.GetAlpha(0, 0), Is.EqualTo(0), "alpha 128");
                Assert.That(field.GetAlpha(Size - 1, Size - 1), Is.EqualTo(0), "alpha 254");
            }
            else
            {
                var captured = UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var refusedChain, out var refusal);

                Assert.That(captured, Is.False);
                Assert.That(
                    refusal,
                    Is.EqualTo(TextureCaptureRefusalReason.UnavailableCapture));
                Assert.That(
                    refusedChain, Is.Null,
                    "A refused capture must return no evidence.");
            }
        }

        [Test]
        public void ReadableRgb24_IsAdmittedAndFullyOpaque()
        {
            var texture = ImportAsymmetric("rgb24", Format(TextureImporterFormat.RGB24));

            Assert.That(texture.format, Is.EqualTo(TextureFormat.RGB24));
            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(
                field.IsFullyOpaque,
                Is.True,
                "With no alpha channel the sampler returns exactly one everywhere.");
        }

        // --- Structural and identity refusals ----------------------------------

        [Test]
        public void MipmappedTexture_IsCapturedAsAFullChain()
        {
            var texture = ImportAsymmetric("mips", importer => importer.mipmapEnabled = true);

            Assert.That(texture.mipmapCount, Is.GreaterThan(1));
            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(
                chain.Count, Is.EqualTo(texture.mipmapCount),
                "Every declared mip must be captured, or none.");
            Assert.That(chain[0].GetAlpha(0, 0), Is.EqualTo(0), "alpha 128");
            Assert.That(chain[0].GetAlpha(1, 1), Is.EqualTo(255), "alpha 255");
        }

        [Test]
        public void RenderTextureAsset_Refuses()
        {
            var renderTexture = new RenderTexture(Size, Size, 0);
            AssetDatabase.CreateAsset(renderTexture, TempFolder + "/rendertexture.renderTexture");

            Assert.That(
                UnityTextureEvidence.TryGetSourceId(renderTexture, out var source),
                Is.True,
                "A RenderTexture asset still has a project identity; the refusal must "
                + "come from it not being a Texture2D.");

            var evidence = new CapturedAlphaFieldBag(new Texture[] { renderTexture });

            Assert.That(
                evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var field),
                Is.False);
            Assert.That(field, Is.Null);
        }

        [Test]
        public void SourceNotSuppliedToTheProducer_Refuses()
        {
            var supplied = ImportAsymmetric("supplied");
            var absent = ImportAsymmetric("absent");

            Assert.That(UnityTextureEvidence.TryGetSourceId(absent, out var absentSource), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { supplied });

            Assert.That(
                evidence.TryGetAlphaField(absentSource, TextureChannel.Alpha, out var field),
                Is.False,
                "Identity is never guessed; an unsupplied texture is not resolved.");
            Assert.That(field, Is.Null);
        }

        [Test]
        public void ColourChannels_Refuse()
        {
            var texture = ImportAsymmetric("channels");
            var channels = new[]
            {
                TextureChannel.Red,
                TextureChannel.Green,
                TextureChannel.Blue,
            };

            foreach (var channel in channels)
            {
                Assert.That(TryField(texture, channel, out var field), Is.False, channel.ToString());
                Assert.That(field, Is.Null, channel.ToString());
            }
        }

        [Test]
        public void NullElementInTheSuppliedSet_IsSkippedNotThrown()
        {
            var texture = ImportAsymmetric("withnull");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);

            var evidence = new CapturedAlphaFieldBag(new Texture[] { null, texture, null });

            Assert.That(
                evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var field),
                Is.True,
                "An unassigned material slot is an ordinary input, not a caller error.");
            Assert.That(field, Is.Not.Null);
        }

        [Test]
        public void SameTextureSuppliedTwice_ResolvesWithoutThrowing()
        {
            var texture = ImportAsymmetric("duplicate");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);

            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture, texture });

            Assert.That(
                evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var field),
                Is.True);
            Assert.That(field, Is.Not.Null);
        }

        [Test]
        public void TextureDestroyedAfterConstruction_DoesNotChangeCapturedField()
        {
            var texture = ImportAsymmetric("destroyed-after-capture");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture });
            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var before), Is.True);

            AssetDatabase.DeleteAsset(TempFolder + "/destroyed-after-capture.png");

            Assert.That(texture == null, Is.True, "Unity's overloaded equality sees the destruction.");
            Assert.That(
                ReferenceEquals(texture, null),
                Is.False,
                "ReferenceEquals does not, which is why the producer must not use it.");

            Assert.That(
                evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var after),
                Is.True);
            AssertSameField(before[0], after[0], "Captured alpha must not re-read Texture2D.");
        }

        [Test]
        public void TexturePixelsMutatedAfterConstruction_DoNotChangeCapturedField()
        {
            var texture = ImportAsymmetric("mutated-after-capture");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture });
            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var before), Is.True);

            texture.SetPixels32(UniformPixels(texture.width, texture.height, 17));
            texture.Apply();

            Assert.That(
                evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var after),
                Is.True);
            AssertSameField(before[0], after[0], "Captured alpha must not re-read mutated Texture2D.");
        }

        // --- Malformed input ---------------------------------------------------

        [Test]
        public void NullTextureCollection_Throws()
        {
            Assert.That(
                () => new CapturedAlphaFieldBag(
                    (System.Collections.Generic.IEnumerable<Texture>)null),
                Throws.TypeOf<ArgumentNullException>());
        }

        [Test]
        public void UninitializedSourceIdentity_Throws()
        {
            var evidence = new CapturedAlphaFieldBag(Array.Empty<Texture>());

            Assert.That(
                () => evidence.TryGetAlphaField(default, TextureChannel.Alpha, out _),
                Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void UndefinedChannel_Throws()
        {
            var texture = ImportAsymmetric("badchannel");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture });

            Assert.That(
                () => evidence.TryGetAlphaField(source, (TextureChannel)99, out _),
                Throws.TypeOf<ArgumentOutOfRangeException>());
        }

        // --- Importer-setting characterization ---------------------------------
        //
        // Class 2 settings are predicate-invariant. Class 1 settings change the
        // imported field, and the producer must report the changed field without
        // inspecting the setting.

        [Test]
        public void AlphaIsTransparency_LeavesTheFieldUnchanged()
        {
            var baseline = ImportAsymmetric("ait_off");
            Assert.That(TryField(baseline, out var expected), Is.True);

            var texture = ImportAsymmetric("ait_on", importer => importer.alphaIsTransparency = true);
            Assert.That(TryField(texture, out var actual), Is.True);

            AssertSameField(expected, actual, "alphaIsTransparency only dilates RGB");
        }

        [Test]
        public void SrgbFlag_LeavesTheFieldUnchanged()
        {
            var baseline = ImportAsymmetric("srgb_on");
            Assert.That(TryField(baseline, out var expected), Is.True);

            var texture = ImportAsymmetric("srgb_off", importer => importer.sRGBTexture = false);
            Assert.That(TryField(texture, out var actual), Is.True);

            AssertSameField(expected, actual, "alpha is never sRGB-encoded");
        }

        [Test]
        public void AlphaSourceFromInput_ReportsTheInputAlpha()
        {
            var texture = ImportAsymmetric("as_input", importer =>
                importer.alphaSource = TextureImporterAlphaSource.FromInput);

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.GetAlpha(1, 1), Is.EqualTo(255), "alpha 255");
            Assert.That(field.GetAlpha(0, 0), Is.EqualTo(0), "alpha 128 is below one");
            Assert.That(
                field.GetAlpha(Size - 1, Size - 1), Is.EqualTo(0),
                "alpha 254 is below one");
        }

        /// <summary>
        /// alphaSource is a setting that <em>changes</em> the imported field, so the
        /// obligation is that the producer follows the import rather than the source
        /// file. The fixture's RGB is uniform, so a generated alpha is uniform too —
        /// which the input-alpha result provably is not.
        /// </summary>
        [Test]
        public void AlphaSourceFromGrayScale_ReportsTheGeneratedAlphaNotTheInputAlpha()
        {
            var texture = ImportAsymmetric("as_gray", importer =>
                importer.alphaSource = TextureImporterAlphaSource.FromGrayScale);

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(
                field.GetAlpha(0, 0),
                Is.EqualTo(field.GetAlpha(Size - 1, Size - 1)),
                "Uniform RGB yields a uniform generated alpha, so the corner that "
                + "carried source alpha 128 and the corner that carried 254 now "
                + "agree - which the input-alpha field provably does not.");
        }

        [Test]
        public void AlphaSourceNone_ReportsAFullyOpaqueField()
        {
            var texture = ImportAsymmetric("as_none", importer =>
                importer.alphaSource = TextureImporterAlphaSource.None);

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(
                field.IsFullyOpaque,
                Is.True,
                "With no imported alpha the sampler returns exactly one everywhere.");
        }

        [Test]
        public void MaxTextureSize_ReportsTheResizedDimensions()
        {
            var texture = ImportAsymmetric("resize", importer => importer.maxTextureSize = 2);

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.Width, Is.EqualTo(2));
            Assert.That(field.Height, Is.EqualTo(2));
            Assert.That(field.Width, Is.EqualTo(texture.width));
        }

        [Test]
        public void NonPowerOfTwoWithoutScaling_PreservesOddDimensions()
        {
            var texture = Import(
                "npot",
                UniformPixels(3, 3, 200),
                3,
                3,
                importer => importer.npotScale = TextureImporterNPOTScale.None);

            Assert.That(TryField(texture, out var field), Is.True);
            Assert.That(field.Width, Is.EqualTo(3));
            Assert.That(field.Height, Is.EqualTo(3));
        }

        // --- Determinism and immutability --------------------------------------

        [Test]
        public void RepeatedCalls_ReturnEqualContents()
        {
            var texture = ImportAsymmetric("determinism");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture });

            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var first), Is.True);
            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var second), Is.True);

            AssertSameField(first[0], second[0], "the producer is deterministic");
        }

        [Test]
        public void SeparateCalls_ReturnTheCapturedImmutableField()
        {
            var texture = ImportAsymmetric("independence");
            Assert.That(UnityTextureEvidence.TryGetSourceId(texture, out var source), Is.True);
            var evidence = new CapturedAlphaFieldBag(new Texture[] { texture });

            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var first), Is.True);
            Assert.That(evidence.TryGetAlphaField(source, TextureChannel.Alpha, out var second), Is.True);

            Assert.That(
                ReferenceEquals(first, second),
                Is.True,
                "The immutable captured field is safe to share between lookups.");
            AssertSameField(first[0], second[0], "captured fields still agree");
        }


        // --- Gate predicates: production calls each of these ------------------

        /// <summary>
        /// Genuinely exhaustive: every value the TextureFormat enum currently
        /// declares is compared against the exact admitted set, so a format added
        /// to the enum by a Unity upgrade, or silently added to the allowlist,
        /// fails here rather than passing a hand-picked sample.
        /// </summary>
        [Test]
        public void TheFormatAllowlistIsExactlyTheNineAdmittedFormats()
        {
            var admitted = new HashSet<TextureFormat>
            {
                TextureFormat.RGBA32,
                TextureFormat.ARGB32,
                TextureFormat.Alpha8,
                TextureFormat.RGB24,
                TextureFormat.DXT1,
                TextureFormat.DXT5,
                TextureFormat.BC7,
                TextureFormat.DXT1Crunched,
                TextureFormat.DXT5Crunched
            };

            var unexpectedlyAdmitted = new List<TextureFormat>();
            var unexpectedlyRefused = new List<TextureFormat>();
            foreach (TextureFormat format in Enum.GetValues(typeof(TextureFormat)))
            {
                var actual = UnityAlphaFieldEvidence.IsAdmittedFormat(format);
                if (actual && !admitted.Contains(format))
                {
                    unexpectedlyAdmitted.Add(format);
                }
                if (!actual && admitted.Contains(format))
                {
                    unexpectedlyRefused.Add(format);
                }
            }

            Assert.That(
                unexpectedlyAdmitted, Is.Empty,
                "Formats admitted without characterization.");
            Assert.That(
                unexpectedlyRefused, Is.Empty,
                "Admitted formats the predicate refuses.");
            Assert.That(admitted.Count, Is.EqualTo(9));
        }

        [TestCase(BuildTarget.StandaloneWindows64, true)]
        [TestCase(BuildTarget.StandaloneWindows, false)]
        [TestCase(BuildTarget.StandaloneOSX, false)]
        [TestCase(BuildTarget.StandaloneLinux64, false)]
        [TestCase(BuildTarget.Android, false)]
        [TestCase(BuildTarget.iOS, false)]
        public void OnlyStandaloneWindows64IsAdmitted(BuildTarget target, bool admitted)
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsAdmittedBuildTarget(target), Is.EqualTo(admitted));
        }

        [TestCase(0, 4, true)]
        [TestCase(1, 4, true)]
        [TestCase(3, 4, true)]
        [TestCase(4, 4, false)]
        [TestCase(5, 4, false)]
        [TestCase(0, 1, true)]
        [TestCase(1, 1, false)]
        public void TheMipLimitGatePassesWhileAnyLevelRemainsResident(
            int activeMipmapLimit, int mipmapCount, bool admitted)
        {
            Assert.That(
                UnityAlphaFieldEvidence.MipLimitGatesPass(
                    activeMipmapLimit, mipmapCount),
                Is.EqualTo(admitted));
        }

        [TestCase(0, 0, true)]
        [TestCase(0, 1, false)]
        [TestCase(1, 1, true)]
        [TestCase(1, 2, false)]
        [TestCase(2, 2, true)]
        [TestCase(3, 2, true)]
        public void ThePerLevelResidencyGateAdmitsOnlyLevelsAtOrAboveTheLimit(
            int mipLevel, int activeMipmapLimit, bool resident)
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsLevelResident(
                    mipLevel, activeMipmapLimit),
                Is.EqualTo(resident));
        }

        [TestCase(4, 4, 3, true)]
        [TestCase(1, 1, 1, true)]
        [TestCase(0, 4, 3, false)]
        [TestCase(4, 0, 3, false)]
        [TestCase(4, 4, 0, false)]
        [TestCase(-1, 4, 3, false)]
        public void DimensionsMustBePositive(int w, int h, int mips, bool usable)
        {
            Assert.That(
                UnityAlphaFieldEvidence.AreDimensionsUsable(w, h, mips), Is.EqualTo(usable));
        }

        [TestCase(true, true, true, true, true)]
        [TestCase(false, true, true, true, false)]
        [TestCase(true, false, true, true, false)]
        [TestCase(true, true, false, true, false)]
        [TestCase(true, true, true, false, false)]
        public void EveryHostCapabilityIsRequired(
            bool async, bool render, bool read, bool sample, bool pass)
        {
            Assert.That(
                UnityAlphaFieldEvidence.HostCapabilitiesPass(async, render, read, sample),
                Is.EqualTo(pass));
        }

        /// <summary>
        /// The source-sampling gate. Every admitted alpha-bearing format must have
        /// exact reported-format Sample support. RGB24 alone is exempt.
        /// <para>
        /// This test injects both capability facts, so it proves only the gate
        /// predicate. The shader-route tests prove the live RGB24 capture:
        /// <see cref="ReadableRgb24_IsAdmittedAndFullyOpaque"/> covers 4x4
        /// single-mip, and
        /// <see cref="AnRgbOnlyFormatSamplesAlphaExactlyOneAtEveryLevel"/> covers
        /// 8x8 mipmapped. In both, the production shader route samples RGB24 with
        /// alpha exactly one. Unity 2022.3 converts RGB24 to RGBA32 at
        /// texture load because native RGB24 support is rare, so the reported
        /// storage format is not the sampled one.
        /// </para>
        /// <para>
        /// The exemption is deliberately format-specific rather than a general
        /// GetCompatibleFormat fallback: a compatible format promises a supported
        /// similar format, not the exact alpha preservation AMUSE needs from an
        /// uncharacterized alpha-bearing substitution.
        /// </para>
        /// </summary>
        [TestCase(TextureFormat.RGBA32, true, true)]
        [TestCase(TextureFormat.RGBA32, false, false)]
        [TestCase(TextureFormat.ARGB32, true, true)]
        [TestCase(TextureFormat.ARGB32, false, false)]
        [TestCase(TextureFormat.Alpha8, true, true)]
        [TestCase(TextureFormat.Alpha8, false, false)]
        [TestCase(TextureFormat.DXT5, true, true)]
        [TestCase(TextureFormat.DXT5, false, false)]
        [TestCase(TextureFormat.BC7, true, true)]
        [TestCase(TextureFormat.BC7, false, false)]
        [TestCase(TextureFormat.RGB24, true, true)]
        [TestCase(TextureFormat.RGB24, false, true)]
        [TestCase(TextureFormat.DXT1Crunched, true, true)]
        [TestCase(TextureFormat.DXT1Crunched, false, false)]
        [TestCase(TextureFormat.DXT5Crunched, true, true)]
        [TestCase(TextureFormat.DXT5Crunched, false, false)]
        public void OnlyRgb24IsExemptFromExactSourceFormatSampleSupport(
            TextureFormat format, bool exactSampleable, bool passes)
        {
            Assert.That(
                UnityAlphaFieldEvidence.SourceSamplingGatePasses(
                    format, exactSampleable),
                Is.EqualTo(passes));
        }

        /// <summary>
        /// The exemption must not become an admission route. A refused format that
        /// happens to be exactly sampleable still fails the closed allowlist, which
        /// is an independent gate evaluated before this one.
        /// </summary>
        [Test]
        public void TheSourceSamplingGateNeverAdmitsARefusedFormat()
        {
            foreach (var refused in new[]
            {
                TextureFormat.ETC2_RGBA8Crunched,
                TextureFormat.ARGB4444,
                TextureFormat.RGBAHalf,
                TextureFormat.BC6H
            })
            {
                Assert.That(
                    UnityAlphaFieldEvidence.IsAdmittedFormat(refused), Is.False,
                    refused + " must stay outside the allowlist.");
            }

            // Even where the sampling gate answers true, the allowlist has already
            // refused these formats, so no combination admits them.
            Assert.That(
                UnityAlphaFieldEvidence.SourceSamplingGatePasses(
                    TextureFormat.ARGB4444, true),
                Is.True,
                "The sampling gate answers only the sampling question.");
            Assert.That(
                UnityAlphaFieldEvidence.IsAdmittedFormat(TextureFormat.ARGB4444),
                Is.False,
                "The closed allowlist is what refuses it, independently.");
        }

        [TestCase(true, true, true)]
        [TestCase(true, false, false)]
        [TestCase(false, true, false)]
        [TestCase(false, false, false)]
        public void TheShaderMustBeBothLoadedAndSupported(
            bool loaded, bool supported, bool usable)
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsShaderUsable(loaded, supported), Is.EqualTo(usable));
        }

        // --- Output validators: production calls each of these ----------------

        [TestCase(8, 4, 8, 4, true)]
        [TestCase(8, 4, 4, 8, false)]
        [TestCase(8, 4, 8, 2, false)]
        [TestCase(8, 4, 16, 4, false)]
        public void ALevelMustMatchTheRequestedSize(
            int w, int h, int expectedW, int expectedH, bool ok)
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedLevelSize(w, h, expectedW, expectedH),
                Is.EqualTo(ok));
        }

        /// <summary>
        /// Unity may substitute a format it prefers for a temporary target. A
        /// substituted target silently changes what the readback means, so an
        /// inexact match is a refusal.
        /// </summary>
        [Test]
        public void TheTargetFormatMustMatchExactly()
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedTargetFormat(
                    GraphicsFormat.R8_UNorm, GraphicsFormat.R8_UNorm),
                Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedTargetFormat(
                    GraphicsFormat.R8G8B8A8_UNorm, GraphicsFormat.R8_UNorm),
                Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedTargetFormat(
                    GraphicsFormat.R8_SRGB, GraphicsFormat.R8_UNorm),
                Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedTargetFormat(
                    GraphicsFormat.None, GraphicsFormat.R8_UNorm),
                Is.False);
        }

        /// <summary>
        /// Takes the length Unity actually returned, so the mismatch branch is
        /// reachable in production. The product is computed in long so the
        /// comparison stays correct for the largest textures Unity imports.
        /// </summary>
        [Test]
        public void TheReturnedBufferLengthMustEqualWidthTimesHeight()
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(32L, 8, 4), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(31L, 8, 4), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(33L, 8, 4), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(0L, 8, 4), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(1L, 1, 1), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsExpectedBufferLength(
                    268435456L, 16384, 16384),
                Is.True,
                "Overflow-safe: 16384 * 16384 must be computed in long.");
        }

        /// <summary>
        /// One responsibility only: every byte is one of the three flag states
        /// the predicate shaders emit: 0, AlphaTextureData.ErasedFlag, or 255.
        /// Length is IsExpectedBufferLength's job, checked earlier and against
        /// the length Unity returned.
        /// </summary>
        [Test]
        public void OnlyTheThreeFlagStatesAreAcceptedFromThePredicateTarget()
        {
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 0, 255, 255, 0 }), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 0, 1, 255, 0 }), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 1, 1, 1, 1 }), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 0, 2, 255, 0 }), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 0, 254, 255, 0 }), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(
                    new byte[] { 0, 128, 255, 0 }), Is.False);
            Assert.That(
                UnityAlphaFieldEvidence.IsPredicateFlagBuffer(null), Is.False);
        }

        /// <summary>
        /// The orientation validator that decides gate 12. The expected pattern is
        /// a 4x2 grid, bottom-to-top row-major, asymmetric on both axes and not
        /// symmetric under transpose, so a vertical flip, a horizontal mirror and a
        /// transpose each produce a different eight-byte buffer.
        /// <para>
        /// Every case here is a real eight-byte rearrangement. A width/height swap
        /// is not tested here: it is a dimension fault, and IsExpectedLevelSize
        /// owns it.
        /// </para>
        /// </summary>
        [Test]
        public void TheOrientationValidatorRejectsEveryReorientation()
        {
            // grid, x fastest, y = 0 is the bottom row:
            //   y=1:  255   0   0   0
            //   y=0:  255 255   0   0
            var expected = new byte[] { 255, 255, 0, 0, 255, 0, 0, 0 };

            // Rows exchanged.
            var verticalFlip = new byte[] { 255, 0, 0, 0, 255, 255, 0, 0 };

            // Each row reversed.
            var horizontalMirror = new byte[] { 0, 0, 255, 255, 0, 0, 0, 255 };

            // True transpose to a 2-wide, 4-tall arrangement: t(x, y) = e(y, x).
            var transposed = new byte[] { 255, 255, 255, 0, 0, 0, 0, 0 };

            Assert.That(
                UnityAlphaFieldEvidence.MatchesExpectedPattern(
                    (byte[])expected.Clone(), expected), Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.MatchesExpectedPattern(verticalFlip, expected),
                Is.False, "A vertical flip must be rejected.");
            Assert.That(
                UnityAlphaFieldEvidence.MatchesExpectedPattern(horizontalMirror, expected),
                Is.False, "A horizontal mirror must be rejected.");
            Assert.That(
                UnityAlphaFieldEvidence.MatchesExpectedPattern(transposed, expected),
                Is.False, "A transpose must be rejected.");
            Assert.That(
                UnityAlphaFieldEvidence.MatchesExpectedPattern(null, expected), Is.False);
        }


        // --- GPU acquisition: real Unity integration --------------------------

        /// <summary>
        /// Imports a mipmapped, non-readable fixture in a requested format. This is
        /// the shape of a real avatar texture, and every one of these properties was
        /// a refusal before this milestone. A newly created synthetic asset in this
        /// suite's own TempFolder, which TearDown deletes regardless of outcome.
        /// </summary>
        private static Texture2D ImportMipmapped(
            string name,
            Color32[] pixels,
            int width,
            int height,
            TextureImporterFormat format)
        {
            return Import(name, pixels, width, height, importer =>
            {
                importer.mipmapEnabled = true;
                importer.isReadable = false;
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                Format(format)(importer);
            });
        }

        /// <summary>
        /// Avatar-shaped streaming import: mips on, non-readable, streaming on.
        /// Uniform pixels keep the exact expectation independent of the
        /// importer's mip filter.
        /// </summary>
        private static Texture2D ImportStreamingMipmapped(
            string name,
            Color32[] pixels,
            int width,
            int height,
            TextureImporterFormat format)
        {
            return Import(name, pixels, width, height, importer =>
            {
                importer.mipmapEnabled = true;
                importer.isReadable = false;
                importer.filterMode = FilterMode.Point;
                importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                importer.streamingMipmaps = true;
                Format(format)(importer);
            });
        }

        [Test]
        public void StreamingMipmapChain_CapturesThroughTheReadableClone()
        {
            var opaque = ImportStreamingMipmapped(
                "streaming_opaque", UniformPixels(8, 8, 255), 8, 8,
                TextureImporterFormat.RGBA32);
            Assert.That(opaque.streamingMipmaps, Is.True,
                "fixture precondition: the import must retain streaming");
            Assert.That(opaque.isReadable, Is.False,
                "fixture precondition: an avatar-like import is non-readable");
            Assert.That(opaque.mipmapCount, Is.EqualTo(4));

            Assert.That(TryChain(opaque, out var chain), Is.True,
                "a streaming texture must capture through the readable clone");
            Assert.That(chain.Count, Is.EqualTo(4));
            for (var mip = 0; mip < chain.Count; mip++)
            {
                Assert.That(chain[mip].IsFullyOpaque, Is.True, "mip " + mip);
            }
        }

        /// <summary>
        /// DXT1 through the real production shader route, mirroring the RGB24
        /// characterization: the format stores no alpha channel, so every
        /// returned byte must be exactly 255 at every level. Falsifier: an
        /// implementation that refuses every compressed format it has not
        /// enumerated would reject real all-opaque content.
        /// </summary>
        [Test]
        public void ADxt1OnlyFormatSamplesAlphaExactlyOneAtEveryLevel()
        {
            var texture = ImportMipmapped(
                "dxt1_mipped", QuadrantPixels(), 8, 8,
                TextureImporterFormat.DXT1);

            Assert.That(texture.format, Is.EqualTo(TextureFormat.DXT1));

            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain.Count, Is.EqualTo(texture.mipmapCount));
            for (var level = 0; level < chain.Count; level++)
            {
                var grid = chain[level];
                Assert.That(grid.IsFullyOpaque, Is.True, "level " + level);
                for (var y = 0; y < grid.Height; y++)
                {
                    for (var x = 0; x < grid.Width; x++)
                    {
                        Assert.That(
                            grid.GetAlpha(x, y), Is.EqualTo(255),
                            $"level {level} texel ({x},{y}) must be exactly 255.");
                    }
                }
            }
        }

        [Test]
        public void StreamingMipmapChain_StillRefusesBelowOne()
        {
            var blended = ImportStreamingMipmapped(
                "streaming_blended", UniformPixels(8, 8, 200), 8, 8,
                TextureImporterFormat.RGBA32);

            // 200/255 is below one at every texel of every level, so the
            // exact-one predicate stays zero everywhere.
            Assert.That(TryChain(blended, out var chain), Is.True);
            for (var mip = 0; mip < chain.Count; mip++)
            {
                Assert.That(
                    chain[mip].IsFullyNonOpaque, Is.True, "mip " + mip);
            }
        }

        /// <summary>
        /// Characterization, recorded as passing on first run: on a
        /// non-streaming texture the readable-clone route and the
        /// characterized GPU route produce identical chains at every level.
        /// This is the pin that the clone route is the same evidence the GPU
        /// route is trusted for, and it subsumes the importer-determinism
        /// assumption behind admitting streaming textures through the clone.
        /// </summary>
        [Test]
        public void ReadableCloneRoute_MatchesTheGpuRouteOnNonStreamingTextures()
        {
            var texture = ImportMipmapped(
                "clone_equivalence", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);
            Assert.That(texture.streamingMipmaps, Is.False,
                "fixture precondition");

            Assert.That(TryChain(texture, out var gpu), Is.True);
            Assert.That(
                UnityStreamingTextureEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f,
                    AlphaPolicyBounds.Inert, out var clone),
                Is.True);
            Assert.That(clone.Count, Is.EqualTo(gpu.Count));
            for (var mip = 0; mip < gpu.Count; mip++)
            {
                Assert.That(
                    clone[mip].Width, Is.EqualTo(gpu[mip].Width), "mip " + mip);
                Assert.That(
                    clone[mip].Height, Is.EqualTo(gpu[mip].Height), "mip " + mip);
                for (var y = 0; y < gpu[mip].Height; y++)
                {
                    for (var x = 0; x < gpu[mip].Width; x++)
                    {
                        Assert.That(
                            clone[mip].GetAlpha(x, y),
                            Is.EqualTo(gpu[mip].GetAlpha(x, y)),
                            "mip " + mip + " texel " + x + "," + y);
                    }
                }
            }
        }

        /// <summary>
        /// Inert equivalence on the direct GPU route: the bounds-aware capture
        /// under AlphaPolicyBounds.Inert must equal the legacy instance path
        /// byte for byte. The fixture carries bytes strictly inside the inert
        /// bands, 128 and 254, so the capture also proves the inert noise
        /// bound erases nothing: no texel may read ErasedFlag.
        /// </summary>
        [Test]
        public void InertBounds_MatchTheLegacyChainByteForByte()
        {
            var texture = Import("bounds_inert", AsymmetricPixels(), Size, Size);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var gated, out _),
                Is.True);
            Assert.That(TryChain(texture, out var legacy), Is.True);

            Assert.That(gated.Count, Is.EqualTo(legacy.Count));
            for (var mip = 0; mip < legacy.Count; mip++)
            {
                Assert.That(
                    gated[mip].Width, Is.EqualTo(legacy[mip].Width), "mip " + mip);
                Assert.That(
                    gated[mip].Height, Is.EqualTo(legacy[mip].Height), "mip " + mip);
                for (var y = 0; y < legacy[mip].Height; y++)
                {
                    for (var x = 0; x < legacy[mip].Width; x++)
                    {
                        Assert.That(
                            gated[mip].GetAlpha(x, y),
                            Is.EqualTo(legacy[mip].GetAlpha(x, y)),
                            "mip " + mip + " texel " + x + "," + y);
                        Assert.That(
                            gated[mip].GetAlpha(x, y),
                            Is.Not.EqualTo(AlphaTextureData.ErasedFlag),
                            "Inert bounds never erase: mip " + mip
                            + " texel " + x + "," + y);
                    }
                }
            }
        }

        // --- Mip residency degradation ------------------------------------------

        /// <summary>
        /// The residency composition over a real captured chain. The live
        /// global mipmap limit cannot be induced on this editor - in EditMode
        /// the texture's effective limit reads zero after the global limit is
        /// set - so the composition is exercised at the seam with a simulated
        /// limit, exactly like the gate predicates whose Unity state cannot
        /// safely be induced on a conforming host. The wrap shares the
        /// captured grids, so the pin is copy integrity - the same
        /// <see cref="AlphaTextureData"/> references come out - plus the
        /// flagged prefix; the acquisition path's byte identity is pinned by
        /// the route and equivalence tests.
        /// </summary>
        [Test]
        public void ResidencyProvenanceFlagsTheLimitedPrefixAndKeepsResidentLevelsIntact()
        {
            var texture = ImportMipmapped(
                "residency_degrade", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);
            Assert.That(
                texture.mipmapCount, Is.GreaterThan(1),
                "fixture precondition: the fixture must declare a mip chain");
            Assert.That(
                TryChain(texture, out var unlimited), Is.True,
                "fixture precondition: the texture captures with no limit");

            var degraded = UnityAlphaFieldEvidence.WithResidencyProvenance(
                unlimited, 1);

            Assert.That(degraded.Count, Is.EqualTo(texture.mipmapCount));
            Assert.That(
                degraded.IsLevelWithoutEvidence(0), Is.True,
                "the limit removes the highest-resolution mip first");
            for (var level = 1; level < degraded.Count; level++)
            {
                Assert.That(
                    degraded.IsLevelWithoutEvidence(level), Is.False,
                    "level " + level);
                Assert.That(
                    degraded[level], Is.SameAs(unlimited[level]),
                    "resident level " + level + " is the same captured grid");
            }
        }

        [Test]
        public void ResidencyProvenanceReturnsTheIdenticalChainWhenTheLimitIsZero()
        {
            var texture = ImportMipmapped(
                "residency_unlimited_wrap", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);

            Assert.That(TryChain(texture, out var unlimited), Is.True);

            Assert.That(
                UnityAlphaFieldEvidence.WithResidencyProvenance(unlimited, 0),
                Is.SameAs(unlimited),
                "An unlimited texture must not churn the captured chain.");
        }

        /// <summary>
        /// Characterization guard for the provenance default: an unlimited
        /// capture must flag no level, so every existing byte-identity pin
        /// keeps describing a chain with full evidence.
        /// </summary>
        [Test]
        public void AnUnlimitedCaptureFlagsNoLevelWithoutEvidence()
        {
            var texture = ImportMipmapped(
                "residency_unlimited", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);

            Assert.That(TryChain(texture, out var chain), Is.True);
            for (var level = 0; level < chain.Count; level++)
            {
                Assert.That(
                    chain.IsLevelWithoutEvidence(level),
                    Is.False,
                    "level " + level);
            }
        }

        /// <summary>
        /// The raw policy mip cap truncates the captured chain at the
        /// capture seam. Levels above the cap leave the proof's scope, so
        /// the route never reads them back and the stored chain keeps only
        /// the levels at or below the cap. The gather side already truncates
        /// with <c>LimitedTo</c>, so a stored prefix composes idempotently.
        /// </summary>
        [Test]
        public void LevelsAboveTheRawCapArriveAsPlaceholdersNotEvidence()
        {
            var texture = ImportMipmapped(
                "raw_cap_truncation", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);
            Assert.That(
                texture.mipmapCount, Is.GreaterThan(2),
                "fixture precondition: the fixture must declare more levels "
                + "than the cap covers");

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var chain, out _, rawMipCap: 1),
                Is.True);

            Assert.That(
                chain.Count, Is.EqualTo(2),
                "cap 1 keeps levels 0 and 1");
            for (var level = 0; level < chain.Count; level++)
            {
                Assert.That(
                    chain[level].Width,
                    Is.EqualTo(Mathf.Max(1, texture.width >> level)),
                    "kept level " + level + " keeps its declared dimensions");
            }
        }

        /// <summary>
        /// The GPU route's session cache serves the stored chain instance
        /// for a repeated capture of the same texture under the same
        /// predicate, residency state, and cap. The routes' immutable
        /// chains make the shared instance safe: a consumer cannot mutate
        /// a served chain into another capture's field.
        /// </summary>
        [Test]
        public void ASecondCaptureOfTheSameTextureServesTheCachedChainInstance()
        {
            var texture = ImportMipmapped(
                "raw_cap_cache", OddBoundaryPixels(), 8, 8,
                TextureImporterFormat.RGBA32);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var first, out _, rawMipCap: 2),
                Is.True);
            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var second, out _, rawMipCap: 2),
                Is.True);

            Assert.That(
                second, Is.SameAs(first),
                "the cache must serve the stored instance");
        }

        /// <summary>
        /// The cache's correctness mechanism: Unity bumps the update counter
        /// when capture-visible pixels change, so a texture mutated in place
        /// re-keys instead of serving stale evidence. The update-count
        /// element carries that correctness alone, because this route
        /// cannot hash content without a readback (amended spec decision
        /// 14). The fixture is a runtime-created texture asset: an in-place
        /// mutation uploads to the GPU in the same editor step, which an
        /// imported asset's upload pipeline does not guarantee.
        /// </summary>
        [Test]
        public void AMutatedTextureBypassesTheCaptureCache()
        {
            var texture = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            texture.SetPixels32(UniformPixels(8, 8, 255));
            texture.Apply(true);
            AssetDatabase.CreateAsset(
                texture, TempFolder + "/raw_cap_mutation.asset");
            var asset = AssetDatabase.LoadAssetAtPath<Texture2D>(
                TempFolder + "/raw_cap_mutation.asset");
            Assert.That(
                asset, Is.Not.Null,
                "fixture precondition: the texture asset must load");

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    asset, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var cached, out _, rawMipCap: 2),
                Is.True);
            Assert.That(
                cached[0].GetAlpha(0, 0), Is.EqualTo(255),
                "fixture precondition: the cached chain is fully opaque");

            var mutated = UniformPixels(8, 8, 255);
            mutated[0] = new Color32(64, 32, 16, 128);
            asset.SetPixels32(mutated);
            asset.Apply(true);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    asset, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                    out _, out var fresh, out _, rawMipCap: 2),
                Is.True);

            Assert.That(
                fresh, Is.Not.SameAs(cached),
                "the mutated texture must re-key, not serve the stale chain");
            Assert.That(
                fresh[0].GetAlpha(0, 0), Is.EqualTo(0),
                "the fresh chain carries the mutated below-one texel");
        }

        /// <summary>
        /// The three-state verdict through the real R8 predicate route, with
        /// the opaque bound pinned. Under the gate-on bounds From(80, 2) the
        /// noise bound is byte 6 and the opaque bound is byte 204. The stray
        /// byte 3 is strictly below the noise bound, so exactly that texel
        /// reads ErasedFlag; the mid-band byte 200 stays a witness; the byte
        /// 205 texel meets the opaque bound 204 and reads 255, which fails a
        /// hardcoded exact-one test or a dropped opaque bound. The fixture
        /// is readable and single-mip, so each stored byte maps to exactly
        /// one texel at level 0.
        /// </summary>
        [Test]
        public void AStrayNoiseByteIsErasedUnderGateOnBounds()
        {
            var pixels = UniformPixels(Size, Size, 255);
            pixels[0] = new Color32(64, 32, 16, 3);
            pixels[5] = new Color32(64, 32, 16, 205);
            pixels[7] = new Color32(64, 32, 16, 200);
            var texture = Import("bounds_threestate", pixels, Size, Size);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.From(80, 2),
                    out _, out var chain, out _),
                Is.True);
            var field = chain[0];

            // Unity pixel arrays run bottom-to-top, and so does
            // AlphaTextureData: pixel 0 lands at (0, 0), pixel 5 at (1, 1),
            // and pixel 7 at (3, 1).
            Assert.That(
                field.GetAlpha(0, 0), Is.EqualTo(AlphaTextureData.ErasedFlag),
                "The stray byte 3 is strictly below the noise bound 6.");
            Assert.That(
                field.GetAlpha(3, 1), Is.EqualTo(0),
                "The mid-band byte 200 stays a witness.");
            Assert.That(
                field.GetAlpha(1, 1), Is.EqualTo(255),
                "The byte 205 texel meets the opaque bound 204. A hardcoded "
                + "exact-one test or a dropped opaque bound reads witness "
                + "here.");

            var erased = 0;
            var witness = 0;
            var opaque = 0;
            for (var y = 0; y < field.Height; y++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var flag = field.GetAlpha(x, y);
                    if (flag == AlphaTextureData.ErasedFlag)
                    {
                        erased++;
                    }
                    else if (flag == 0)
                    {
                        witness++;
                    }
                    else if (flag == byte.MaxValue)
                    {
                        opaque++;
                    }
                    else
                    {
                        Assert.Fail(
                            "Texel (" + x + "," + y + ") read " + flag
                            + ", which is not a flag state.");
                    }
                }
            }

            Assert.That(
                erased, Is.EqualTo(1), "only the stray byte is erased");
            Assert.That(
                witness, Is.EqualTo(1), "only the mid-band byte is a witness");
            Assert.That(
                opaque, Is.EqualTo(Size * Size - 2),
                "every texel at or above the opaque bound stays opaque");
        }

        /// <summary>
        /// The witness band: byte 200 sits at or above the noise bound 6 and
        /// strictly below the opaque bound 255, so every texel stays a witness
        /// under the gate-on bounds From(100, 2). A route that leaked the
        /// source byte, or erased the whole band, fails here.
        /// </summary>
        [Test]
        public void AMidBandByteStaysAWitnessUnderGateOnBounds()
        {
            var texture = Import(
                "bounds_witness", UniformPixels(Size, Size, 200), Size, Size);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.From(100, 2),
                    out _, out var chain, out _),
                Is.True);
            var field = chain[0];

            Assert.That(field.IsFullyNonOpaque, Is.True);
            for (var y = 0; y < field.Height; y++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    Assert.That(
                        field.GetAlpha(x, y), Is.EqualTo(0),
                        "Texel (" + x + "," + y + ") must stay a witness.");
                }
            }
        }

        /// <summary>
        /// The red-channel mirror of the stray-byte test: the three-state
        /// verdict under active bounds on the mask predicate. The fixture
        /// imports linear, with sRGB off, because an sRGB fetch decodes the
        /// red channel and moves the band edges. With the UNorm decode a
        /// stored byte b samples exactly b/255, as on the alpha channel.
        /// Under the gate-on bounds From(80, 2) the noise bound is byte 6
        /// and the opaque bound is byte 204, so red 3 reads ErasedFlag, red
        /// 205 reads opaque, and red 200 stays a witness.
        /// </summary>
        [Test]
        public void ARedChannelStrayNoiseByteIsErasedUnderGateOnBounds()
        {
            var pixels = UniformPixels(Size, Size, 255);
            pixels[0] = new Color32(3, 32, 16, 255);
            pixels[5] = new Color32(205, 32, 16, 255);
            pixels[7] = new Color32(200, 32, 16, 255);
            var texture = Import(
                "bounds_threestate_red", pixels, Size, Size,
                importer => importer.sRGBTexture = false);

            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    texture, TextureChannel.Red, 1.0f,
                    AlphaPolicyBounds.From(80, 2),
                    out _, out var chain, out _),
                Is.True);
            var field = chain[0];

            // Unity pixel arrays run bottom-to-top, and so does
            // AlphaTextureData: pixel 0 lands at (0, 0), pixel 5 at (1, 1),
            // and pixel 7 at (3, 1).
            Assert.That(
                field.GetAlpha(0, 0), Is.EqualTo(AlphaTextureData.ErasedFlag),
                "Red 3 is strictly below the noise bound 6.");
            Assert.That(
                field.GetAlpha(1, 1), Is.EqualTo(255),
                "Red 205 meets the opaque bound 204, which pins the red "
                + "shader's opaque bound threading.");
            Assert.That(
                field.GetAlpha(3, 1), Is.EqualTo(0),
                "Red 200 sits between the bounds and stays a witness.");
        }

        /// <summary>
        /// 8x8, alpha 255 for x &lt; 5 and 200 otherwise. The boundary is
        /// deliberately odd-aligned so it does not survive halving: source texel
        /// x = 4 is exactly one at mip 0, while the mip-1 texel covering it is not.
        /// </summary>
        internal static Color32[] OddBoundaryPixels()
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] =
                        new Color32(64, 32, 16, x < 5 ? (byte)255 : (byte)200);
                }
            }

            return pixels;
        }

        [Test]
        public void ANonReadableMipmappedTextureIsCaptured()
        {
            var texture = ImportMipmapped(
                "nonreadable_mipped", AsymmetricPixels(), Size, Size,
                TextureImporterFormat.RGBA32);

            Assert.That(texture.isReadable, Is.False, "The fixture must be non-readable.");
            Assert.That(texture.mipmapCount, Is.GreaterThan(1));
            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain.Count, Is.EqualTo(texture.mipmapCount));
            Assert.That(chain[0].Width, Is.EqualTo(Size));
        }

        /// <summary>
        /// Every alpha-bearing admitted format that a Standalone importer override
        /// can produce, mipmapped and non-readable, through the real R8 predicate
        /// route. The 8x8 quadrant fixture puts the submaximum in a different
        /// compression block so the block-compressed cases are meaningful.
        /// <para>
        /// ARGB32 is absent deliberately: the importer rejects it for the Default
        /// texture type on Standalone with a console error. It is covered by
        /// <see cref="ReadableArgb32RequiresExactSamplingSupport"/>,
        /// which builds the asset directly, and by the exhaustive allowlist
        /// predicate.
        /// </para>
        /// </summary>
        [TestCase(TextureImporterFormat.RGBA32)]
        [TestCase(TextureImporterFormat.Alpha8)]
        [TestCase(TextureImporterFormat.DXT5)]
        [TestCase(TextureImporterFormat.BC7)]
        public void EachAdmittedAlphaFormatSeparatesMaximumFromSubmaximum(
            TextureImporterFormat format)
        {
            var texture = ImportMipmapped(
                "fmt_" + format, QuadrantPixels(), 8, 8, format);

            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain[0].GetAlpha(1, 1), Is.EqualTo(255),
                "Maximum alpha must satisfy the predicate exactly.");
            Assert.That(chain[0].GetAlpha(5, 1), Is.EqualTo(0),
                "A representable submaximum must read exactly 0.");
        }

        /// <summary>
        /// RGB24 through the real production shader route, over the full mip
        /// chain. It is the one admitted format exempt from exact source-format
        /// Sample support. Other capture gates still apply. Every returned byte
        /// must be exactly 255 at every level.
        /// </summary>
        [Test]
        public void AnRgbOnlyFormatSamplesAlphaExactlyOneAtEveryLevel()
        {
            var texture = ImportMipmapped(
                "rgb24_mipped", QuadrantPixels(), 8, 8,
                TextureImporterFormat.RGB24);

            Assert.That(texture.format, Is.EqualTo(TextureFormat.RGB24));

            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain.Count, Is.EqualTo(texture.mipmapCount));
            for (var level = 0; level < chain.Count; level++)
            {
                var grid = chain[level];
                Assert.That(grid.IsFullyOpaque, Is.True, "level " + level);
                for (var y = 0; y < grid.Height; y++)
                {
                    for (var x = 0; x < grid.Width; x++)
                    {
                        Assert.That(
                            grid.GetAlpha(x, y), Is.EqualTo(255),
                            $"level {level} texel ({x},{y}) must be exactly 255.");
                    }
                }
            }
        }

        /// <summary>
        /// The premise of the whole milestone, on the format that dominates real
        /// avatars: mip 0 proves an opacity that mip 1 refutes.
        /// </summary>
        [TestCase(TextureImporterFormat.RGBA32)]
        [TestCase(TextureImporterFormat.DXT5)]
        public void ALowerMipContradictsAMipZeroOpaqueTexel(TextureImporterFormat format)
        {
            var texture = ImportMipmapped(
                "oddboundary_" + format, OddBoundaryPixels(), 8, 8, format);

            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain.Count, Is.GreaterThan(1));
            Assert.That(chain[0].GetAlpha(4, 0), Is.EqualTo(255),
                "Source texel x=4 is exactly one at mip 0.");
            Assert.That(chain[1].GetAlpha(2, 0), Is.Not.EqualTo(255),
                "The mip-1 texel covering it is not.");
        }

        [Test]
        public void ANonSquareChainPreservesBottomToTopRowOrder()
        {
            var pixels = new Color32[16 * 4];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(64, 32, 16, 255);
            }
            for (var y = 0; y < 4; y++)
            {
                pixels[y * 16] = new Color32(64, 32, 16, 0);
            }

            var texture = ImportMipmapped(
                "nonsquare", pixels, 16, 4, TextureImporterFormat.RGBA32);

            Assert.That(TryChain(texture, out var chain), Is.True);
            Assert.That(chain[0].Width, Is.EqualTo(16));
            Assert.That(chain[0].Height, Is.EqualTo(4));
            for (var y = 0; y < 4; y++)
            {
                Assert.That(chain[0].GetAlpha(0, y), Is.EqualTo(0),
                    "The zero column must stay a column; a transpose would move it.");
            }
            Assert.That(chain[2].Width, Is.EqualTo(4));
            Assert.That(chain[2].Height, Is.EqualTo(1),
                "Each axis halves independently and clamps at one.");
        }

        [Test]
        public void TheProductionShaderAssetLoadsAndIsSupported()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                UnityAlphaFieldEvidence.ShaderAssetPath);

            Assert.That(shader, Is.Not.Null, UnityAlphaFieldEvidence.ShaderAssetPath);
            Assert.That(shader.isSupported, Is.True);
        }

        /// <summary>
        /// Gate 12. A cached true can only have been written by a real passing run
        /// earlier in this AppDomain, so this claim is sound whether or not this
        /// call is the one that executed the check.
        /// </summary>
        [Test]
        public void TheHostCapabilityCheckPassesOnThisHost()
        {
            Assert.That(UnityAlphaFieldEvidence.HostCapabilityCheckPasses(
                TextureChannel.Alpha), Is.True);
        }

        [Test]
        public void TheActiveRenderTargetIsRestoredAcrossACapture()
        {
            var texture = ImportMipmapped(
                "restore", AsymmetricPixels(), Size, Size, TextureImporterFormat.RGBA32);
            var previous = RenderTexture.active;

            Assert.That(TryChain(texture, out _), Is.True);

            Assert.That(RenderTexture.active, Is.SameAs(previous));
        }

        [Test]
        public void AnInMemoryTextureWithoutAssetIdentityIsRefused()
        {
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
            try
            {
                texture.SetPixels32(AsymmetricPixels());
                texture.Apply();

                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(texture, out _), Is.False);
                Assert.That(
                    UnityAlphaFieldEvidence.TryCapture(
                        texture, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                        out _, out var chain, out _),
                    Is.False);
                Assert.That(chain, Is.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        // --- Architecture boundary ---------------------------------------------



        private static string PackageDirectory(string relative)
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, "Packages", "com.alrauna.amuse", relative);
        }

        /// <summary>
        /// Matches the <c>UnityEditor</c> identifier rather than a using directive,
        /// so a fully-qualified reference or a namespace alias is caught too.
        /// </summary>
        private static int CountFilesDependingOnUnityEditor(string directory, out int fileCount)
        {
            var files = Directory.GetFiles(directory, "*.cs", SearchOption.AllDirectories);
            fileCount = files.Length;

            var pattern = new System.Text.RegularExpressions.Regex(@"\bUnityEditor\b");
            var hits = 0;
            foreach (var file in files)
            {
                if (pattern.IsMatch(File.ReadAllText(file)))
                {
                    hits++;
                }
            }

            return hits;
        }

        /// <summary>
        /// The proof core must stay host-neutral. This is the placement boundary that
        /// forced the producer into its own namespace, and a boundary nobody can
        /// verify is a boundary that erodes.
        /// </summary>
        [TestCase("Analysis")]
        [TestCase("Core/Analysis")]
        public void AnalysisNamespace_HasNoDependencyOnTheUnityEditorNamespace(string folder)
        {
            var directory = PackageDirectory(Path.Combine("Editor", folder));
            Assert.That(Directory.Exists(directory), Is.True, directory);

            var hits = CountFilesDependingOnUnityEditor(directory, out var fileCount);

            Assert.That(fileCount, Is.GreaterThan(0), "The guard must not pass vacuously.");
            Assert.That(hits, Is.Zero, folder + " must not depend on UnityEditor.");
        }

        /// <summary>
        /// Permanent negative control: the same detector, pointed at a namespace that
        /// genuinely uses <c>UnityEditor</c>, must report it. Without this the guard
        /// above could pass because the detector is broken.
        /// </summary>
        [Test]
        public void UnityEditorDetector_ReportsADirectoryThatDoesDependOnIt()
        {
            var directory = PackageDirectory(Path.Combine("Editor", "Semantics"));
            Assert.That(Directory.Exists(directory), Is.True, directory);

            var hits = CountFilesDependingOnUnityEditor(directory, out var fileCount);

            Assert.That(fileCount, Is.GreaterThan(0));
            Assert.That(hits, Is.GreaterThan(0), "Editor/Semantics is known to use UnityEditor.");
        }

        private static Texture2D ImportSourceAsset(string name)
        {
            return Import(
                name, UniformPixels(16, 16, 255), 16, 16,
                importer => importer.mipmapEnabled = true);
        }

        private static void DeleteTempFolder()
        {
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        [Test]
        public void AdmittedReplacementCopyCapturesThroughTheGeneratedRoute()
        {
            // The version conjunct reads the installed producer
            // version. No provider injection remains.
            RealLacPass.SkipWhenComponentAbsent(
                "the capture route reads the installed producer"
                + " version.");
            var registryGuard = new ObjectRegistryGuard();
            var source = ImportSourceAsset("route");
            var copy = new Texture2D(16, 16, TextureFormat.RGBA32, true);
            copy.name = source.name + "_compressed";
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, copy);
                // Fill so the chain is nontrivial, then let production
                // admission admit the copy through the identity path
                // TryCapture consults.
                var colors = new Color32[16 * 16];
                for (var i = 0; i < colors.Length; i++)
                {
                    colors[i] = new Color32(255, 255, 255, 255);
                }
                copy.SetPixels32(colors);
                copy.Apply(true);

                var captured = UnityAlphaFieldEvidence.TryCapture(
                    copy, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out _, out var chain, out var refusal);
                Assert.That(
                    captured, Is.True,
                    "an admitted copy captures through the generated route, " +
                    "refusal was " + refusal);
                Assert.That(chain, Is.Not.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
                // The class has no per-test SetUp reset. The cache
                // entry this test filled must go, so the injecting
                // falsifier behind it keeps its own isolation.
                ReplacementTextureAttestation.Versions.ResetForTests();
                registryGuard.Dispose();
                DeleteTempFolder();
            }
        }

        [Test]
        public void AdmittedAtlasCapturesWithCorroboratedOriginMaterial()
        {
            var registryGuard = new ObjectRegistryGuard();
            var originSource = new Material(
                Shader.Find("Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest"));
            AssetDatabase.CreateAsset(
                originSource, TempFolder + "/atlas-origin.mat");
            var clone = new Material(originSource.shader)
            {
                name = originSource.name + " build copy",
            };
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, true);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                ObjectRegistry.RegisterReplacedObject(originSource, clone);
                var colors = new Color32[16 * 16];
                for (var i = 0; i < colors.Length; i++)
                {
                    colors[i] = new Color32(255, 255, 255, 255);
                }
                atlas.SetPixels32(colors);
                atlas.Apply(true);

                var captured = UnityAlphaFieldEvidence.TryCapture(
                    atlas, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out var source, out var chain, out var refusal,
                    originMaterial: clone);

                Assert.That(
                    captured, Is.True,
                    "an admitted atlas captures through the generated route, " +
                    "refusal was " + refusal);
                Assert.That(chain, Is.Not.Null);
                Assert.That(
                    source.Value.StartsWith(
                        "unity-aao-atlas:", StringComparison.Ordinal),
                    Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(clone);
                registryGuard.Dispose();
                DeleteTempFolder();
            }
        }

        [Test]
        public void AdmittedAtlasWithoutOriginMaterial_RefusesAtTheGate()
        {
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                var captured = UnityAlphaFieldEvidence.TryCapture(
                    atlas, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out _, out _, out var refusal);

                Assert.That(captured, Is.False);
                Assert.That(
                    refusal,
                    Is.EqualTo(TextureCaptureRefusalReason.UnavailableCapture));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void StreamingFlagOnAdmittedAtlasStillTakesTheGeneratedRoute()
        {
            var registryGuard = new ObjectRegistryGuard();
            var originSource = new Material(
                Shader.Find("Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest"));
            AssetDatabase.CreateAsset(
                originSource, TempFolder + "/atlas-streaming.mat");
            var clone = new Material(originSource.shader);
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, true);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                ObjectRegistry.RegisterReplacedObject(originSource, clone);
                // AAO mirrors the source streaming flag onto the atlas
                // through the serialized property; do the same here.
                var serialized = new SerializedObject(atlas);
                serialized.FindProperty("m_StreamingMipmaps").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var colors = new Color32[16 * 16];
                for (var i = 0; i < colors.Length; i++)
                {
                    colors[i] = new Color32(255, 255, 255, 255);
                }
                atlas.SetPixels32(colors);
                atlas.Apply(true);

                var captured = UnityAlphaFieldEvidence.TryCapture(
                    atlas, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out _, out var chain, out var refusal,
                    originMaterial: clone);

                Assert.That(
                    captured, Is.True,
                    "the generated route precedes the streaming route, so a " +
                    "mirrored streaming flag never blocks an admitted atlas; " +
                    "refusal was " + refusal);
                Assert.That(chain, Is.Not.Null);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(clone);
                registryGuard.Dispose();
                DeleteTempFolder();
            }
        }

        [Test]
        public void Bc5AdmittedAtlasRefusesWithUnsupportedFormat()
        {
            // --- Falsifier 7 (spec 2026-10-04, section 6): BC5 refuses
            // with UnsupportedFormat even when every admission conjunct
            // holds. ---
            var registryGuard = new ObjectRegistryGuard();
            var originSource = new Material(
                Shader.Find("Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest"));
            AssetDatabase.CreateAsset(
                originSource, TempFolder + "/atlas-bc5.mat");
            var clone = new Material(originSource.shader);
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                ObjectRegistry.RegisterReplacedObject(originSource, clone);
                EditorUtility.CompressTexture(
                    atlas, TextureFormat.BC5, TextureCompressionQuality.Normal);
                var captured = UnityAlphaFieldEvidence.TryCapture(
                    atlas, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out _, out _, out var refusal,
                    originMaterial: clone);

                Assert.That(captured, Is.False);
                Assert.That(
                    refusal,
                    Is.EqualTo(TextureCaptureRefusalReason.UnsupportedFormat));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(clone);
                registryGuard.Dispose();
                DeleteTempFolder();
            }
        }

        [Test]
        public void Bc5ReplacementCopyRefusesCaptureWithUnsupportedFormat()
        {
            // --- Falsifier 5: BC5 refuses with UnsupportedFormat even when every
            // other conjunct holds. ---
            var registryGuard = new ObjectRegistryGuard();
            var source = ImportSourceAsset("bc5");
            var copy = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            copy.name = source.name + "_compressed";
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, copy);
                EditorUtility.CompressTexture(
                    copy, TextureFormat.BC5, TextureCompressionQuality.Normal);
                ReplacementTextureAttestation.Versions.SetAdmittedVersionsForTests("0.9.0");
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                    _ => "0.9.0";
                var captured = UnityAlphaFieldEvidence.TryCapture(
                    copy, TextureChannel.Alpha, 1f, AlphaPolicyBounds.Inert,
                    out _, out _, out var refusal);
                Assert.That(captured, Is.False);
                Assert.That(
                    refusal, Is.EqualTo(TextureCaptureRefusalReason.UnsupportedFormat));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
                ReplacementTextureAttestation.Versions.ResetForTests();
                registryGuard.Dispose();
                DeleteTempFolder();
            }
        }

        [Test]
        public void StreamingResidencyRuleCharacterization()
        {
            // Characterization: pins the existing pure predicate, passes on
            // first run, and guards the route against reading a non-resident
            // level.
            // --- Falsifier 6: a copy whose residency cannot be proven never
            // blits a non-resident level. ---
            Assert.That(
                UnityGeneratedTextureEvidence.IsStreamingMipmapResident(
                    true, true, 0), Is.True);
            Assert.That(
                UnityGeneratedTextureEvidence.IsStreamingMipmapResident(
                    true, false, 0), Is.False);
            Assert.That(
                UnityGeneratedTextureEvidence.IsStreamingMipmapResident(
                    true, true, 2), Is.False);
            Assert.That(
                UnityGeneratedTextureEvidence.IsStreamingMipmapResident(
                    false, false, 0), Is.True);
        }

        [Test]
        public void PersistedStreamingCompressedCopy_CapturesThroughGeneratedRoute()
        {
            // The persisted-copy route reads the installed producer
            // version. No provider injection remains. The reset at the
            // start keeps the cache entry of an earlier test out of
            // this read.
            ReplacementTextureAttestation.Versions.ResetForTests();
            RealLacPass.SkipWhenComponentAbsent(
                "the capture route reads the installed producer"
                + " version.");
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, CaptureContainerPath);
            var copy = new Texture2D(64, 64, TextureFormat.RGBA32, true, true);
            var colors = new Color32[64 * 64];
            for (var i = 0; i < colors.Length; i++)
            {
                colors[i] = new Color32(255, 255, 255, 255);
            }
            copy.SetPixels32(colors);
            copy.Apply(false, false);
            EditorUtility.CompressTexture(copy, TextureFormat.DXT5, TextureCompressionQuality.Normal);
            copy.name = "BodyTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, CaptureContainerPath);
            AssetDatabase.SaveAssets();
            var serialized = new SerializedObject(copy);
            serialized.FindProperty("m_StreamingMipmaps").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            copy.requestedMipmapLevel = 0;

            var captured = UnityAlphaFieldEvidence.TryCapture(
                copy, TextureChannel.Alpha, 1.0f, AlphaPolicyBounds.Inert,
                out _, out var chain, out _);
            var levelZeroHasEvidence = captured && chain != null &&
                !chain.IsLevelWithoutEvidence(0);
            var levelCount = chain?.Count ?? 0;
            var mipCount = copy.mipmapCount;
            AssetDatabase.DeleteAsset(CaptureContainerPath);

            Assert.That(captured, Is.True);
            Assert.That(levelZeroHasEvidence, Is.True);
            Assert.That(levelCount, Is.EqualTo(mipCount));
        }

        /// <summary>
        /// Characterization of the red capture on an sRGB-imported mask with
        /// middle red bytes (recorded 2026-11-28). The two CPU streaming arms
        /// read raw bytes: the source-image arm decodes the authoring PNG, and
        /// the readable-clone arm reads the imported representation through
        /// <c>GetPixels</c>. The GPU predicate route reads the sRGB-decoded red
        /// through the sampler. On a linear project a stored byte 200 samples
        /// about 147, so the routes read different numbers for the same texel.
        /// The verdicts still agree at every captured level, and they agree for
        /// exactly one reason: production captures red only under a cutoff of
        /// 1.0 with inert bounds, and the sRGB transfer is monotone and fixes
        /// 1.0, so raw and decoded readings split at the same texels.
        /// <para>
        /// The guarded wrong change is a red capture under a cutoff below 1.
        /// Such a capture binarizes the raw CPU bytes while the shader answers
        /// from the decoded red. A texel whose raw byte passes that cutoff
        /// while its decoded red fails it would prove a transparent mask
        /// opaque. Production keeps red at cutoff 1.0 in two ways.
        /// <c>UnityMaterialEvidenceCapture.CaptureTexture</c> passes the
        /// constant 1.0 and inert bounds for red. Also, no family request
        /// declares a cutoff scalar on a red-channel texture, so the
        /// threshold of a red assignment is 1.0 too. The inert-bounds half
        /// is pinned by the existing
        /// <see cref="UnityMaterialEvidenceCaptureTests.RedFieldUnderAnActivePolicyMatchesTheInertRedField"/>.
        /// <c>AssertRedFieldContract</c> checks only that each byte is 255
        /// or 0, so it does not catch a sub-one cutoff. This test pins the
        /// other half: under those parameters, the raw CPU arms and the
        /// decoded GPU route store the same verdicts.
        /// </para>
        /// </summary>
        [Test]
        public void SrgbMaskMiddleRedAgreesAcrossRoutesAsExactOneVerdict()
        {
            // No-op guard: the pinned decode behavior exists only in a
            // linear project. On a gamma project the sampler returns the
            // raw byte and the 200 probe below would read 200.
            Assert.That(
                PlayerSettings.colorSpace, Is.EqualTo(ColorSpace.Linear),
                "fixture premise: the project color space must be Linear "
                + "because the sRGB decode this test pins happens in the "
                + "GPU sampler of a linear project");

            var gpuTexture = ImportSrgbRedMask(
                "srgb_red_mask_gpu", streaming: false, compressed: false);
            var diskTexture = ImportSrgbRedMask(
                "srgb_red_mask_disk", streaming: true, compressed: false);
            var cloneTexture = ImportSrgbRedMask(
                "srgb_red_mask_clone", streaming: true, compressed: true);

            // No-op guards: the route each capture must take. The direct
            // source-image arm admits the uncompressed RGBA32 import, and
            // its capture disallows the clone fallback, so a success there
            // can only be the direct arm's chain. The compressed import
            // leaves the direct arm at its format gate, so its capture can
            // only be the readable-clone arm.
            Assert.That(
                SourceImageAlphaReader.AdmitsImportedFormat(diskTexture.format),
                Is.True,
                "route premise: the direct source-image arm must admit the "
                + "uncompressed import");
            Assert.That(
                SourceImageAlphaReader.AdmitsImportedFormat(cloneTexture.format),
                Is.False,
                "route premise: the direct arm must refuse the compressed "
                + "import, so the readable clone is the only route left");

            // No-op guard: the GPU route really decodes. A plain blit
            // samples the sRGB import through the linear project's sampler,
            // so the stored byte 200 reads about 147 and the fixed points
            // 255 and 0 read unchanged. A sampler that returned the raw
            // byte would read 200 here and fail this probe.
            var blitRed = PlainBlitRedBytes(gpuTexture);
            Assert.That(
                blitRed[MaskTexelIndex(1, 5)], Is.EqualTo(255),
                "decode probe: the opaque quadrant must sample exactly one");
            Assert.That(
                blitRed[MaskTexelIndex(6, 5)],
                Is.LessThan(200).And.GreaterThan(0),
                "decode probe: stored red 200 must sample decoded, about "
                + "147 on a linear project, not the raw byte 200");
            Assert.That(
                blitRed[MaskTexelIndex(1, 2)],
                Is.LessThan(128).And.GreaterThan(0),
                "decode probe: stored red 128 must sample decoded, about "
                + "55 on a linear project");
            Assert.That(
                blitRed[MaskTexelIndex(6, 2)], Is.EqualTo(0),
                "decode probe: stored red 0 must sample zero");

            // No-op guard: the CPU arms read raw bytes. The two uncompressed
            // imports store the authoring bytes exactly. The DXT5 import
            // quantizes them, so its middle bytes are only pinned strictly
            // between the fixed points the exact-one verdict splits at.
            var gpuRaw = gpuTexture.GetPixels(0);
            var diskRaw = diskTexture.GetPixels(0);
            var cloneRaw = cloneTexture.GetPixels(0);
            AssertRawMaskBytes(gpuRaw, "gpu fixture");
            AssertRawMaskBytes(diskRaw, "source-image fixture");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    cloneRaw[MaskTexelIndex(1, 5)].r),
                Is.EqualTo(255),
                "clone fixture: the DXT5 endpoint pins the opaque quadrant");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    cloneRaw[MaskTexelIndex(6, 5)].r),
                Is.GreaterThan(0).And.LessThan(255),
                "clone fixture: DXT5 quantizes the stored byte, but the "
                + "middle red 200 must survive strictly between the fixed "
                + "points");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    cloneRaw[MaskTexelIndex(1, 2)].r),
                Is.GreaterThan(0).And.LessThan(255),
                "clone fixture: DXT5 quantizes the stored byte, but the "
                + "middle red 128 must survive strictly between the fixed "
                + "points");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    cloneRaw[MaskTexelIndex(6, 2)].r),
                Is.EqualTo(0),
                "clone fixture: the DXT5 endpoint pins the empty quadrant");

            // The three captures run the real production routing under the
            // production red parameters: cutoff 1.0, inert bounds, full mip
            // chain. The GPU texture is not streaming resident, so its
            // capture takes the GPU predicate route.
            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    gpuTexture, TextureChannel.Red, 1.0f,
                    AlphaPolicyBounds.Inert, out _, out var gpuChain, out _),
                Is.True,
                "the GPU predicate route must capture the sRGB mask");
            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    diskTexture, TextureChannel.Red, 1.0f,
                    AlphaPolicyBounds.Inert, out _, out var diskChain, out _,
                    allowDiskFallback: false),
                Is.True,
                "the capture succeeded with the clone fallback disallowed, "
                + "so the direct source-image arm built this chain");
            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    cloneTexture, TextureChannel.Red, 1.0f,
                    AlphaPolicyBounds.Inert, out _, out var cloneChain, out _),
                Is.True,
                "the readable-clone arm must capture what the direct arm "
                + "refuses");

            // No-op guards: every route must carry the full declared chain,
            // and every level must be resident, or the verdict comparison
            // below would run over placeholders.
            Assert.That(
                gpuChain.Count, Is.EqualTo(gpuTexture.mipmapCount),
                "the GPU chain must hold every declared level");
            Assert.That(
                diskChain.Count, Is.EqualTo(gpuChain.Count),
                "the source-image chain must hold every declared level");
            Assert.That(
                cloneChain.Count, Is.EqualTo(gpuChain.Count),
                "the clone chain must hold every declared level");
            for (var level = 0; level < gpuChain.Count; level++)
            {
                Assert.That(
                    gpuChain.IsLevelWithoutEvidence(level), Is.False,
                    $"fixture premise: GPU level {level} must be resident");
                Assert.That(
                    diskChain.IsLevelWithoutEvidence(level), Is.False,
                    $"fixture premise: source-image level {level} must be "
                    + "resident");
                Assert.That(
                    cloneChain.IsLevelWithoutEvidence(level), Is.False,
                    $"fixture premise: clone level {level} must be resident");
            }

            // The characterization itself: at every captured level all three
            // routes store the same verdict byte, and it is 255 exactly where
            // every source texel the level texel covers holds red 255.
            var source = SrgbRedMaskPixels();
            for (var level = 0; level < gpuChain.Count; level++)
            {
                var width = Mathf.Max(1, RedMaskSize >> level);
                for (var y = 0; y < width; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        var expected = ExpectedRedVerdict(source, level, x, y);
                        var gpu = gpuChain[level].GetAlpha(x, y);
                        Assert.That(
                            gpu, Is.EqualTo(expected),
                            $"level {level} texel ({x},{y}): the GPU "
                            + "predicate route must store the exact-one "
                            + "verdict");
                        Assert.That(
                            diskChain[level].GetAlpha(x, y), Is.EqualTo(gpu),
                            $"level {level} texel ({x},{y}): the raw "
                            + "source-image read must agree with the decoded "
                            + "GPU verdict byte");
                        Assert.That(
                            cloneChain[level].GetAlpha(x, y), Is.EqualTo(gpu),
                            $"level {level} texel ({x},{y}): the raw clone "
                            + "read must agree with the decoded GPU verdict "
                            + "byte");
                    }
                }
            }
        }

        /// <summary>
        /// 8x8, alpha 255 everywhere, red split one value per quadrant in
        /// texture space (y up): top left 255, top right 200, bottom left
        /// 128, bottom right 0. The quadrants are uniform and mip aligned,
        /// so every imported and averaged level texel either carries a
        /// uniform quadrant byte or an average strictly below 255, and the
        /// exact-one verdict cannot flip on rounding.
        /// </summary>
        private static Color32[] SrgbRedMaskPixels()
        {
            var pixels = new Color32[RedMaskSize * RedMaskSize];
            for (var y = 0; y < RedMaskSize; y++)
            {
                for (var x = 0; x < RedMaskSize; x++)
                {
                    var red = y >= RedMaskSize / 2
                        ? (x >= RedMaskSize / 2 ? (byte)200 : (byte)255)
                        : (x >= RedMaskSize / 2 ? (byte)0 : (byte)128);
                    pixels[y * RedMaskSize + x] =
                        new Color32(red, 32, 16, 255);
                }
            }

            return pixels;
        }

        /// <summary>
        /// Imports the mask as a real PNG asset under the test folder. The
        /// three route fixtures differ only in the two flags that route the
        /// capture: streaming residency, and compression.
        /// </summary>
        private static Texture2D ImportSrgbRedMask(
            string name, bool streaming, bool compressed)
        {
            var path = TempFolder + "/" + name + ".png";
            var texture = TestTextureImport.WritePng(
                path, RedMaskSize, RedMaskSize, SrgbRedMaskPixels(),
                importer =>
                {
                    importer.mipmapEnabled = true;
                    importer.isReadable = true;
                    if (compressed)
                    {
                        // The override pins the DXT5 storage the route
                        // premise below names, mirroring the compressed
                        // format cases of this class.
                        Format(TextureImporterFormat.DXT5)(importer);
                    }
                    else
                    {
                        // A fully opaque alpha channel with the default
                        // import lands on RGB24, because the importer drops
                        // the unused alpha. The override pins the RGBA32
                        // storage the route premise below names.
                        Format(TextureImporterFormat.RGBA32)(importer);
                    }
                    importer.streamingMipmaps = streaming;
                });

            // No-op guards: the fixture must be the sRGB import this test
            // characterizes, at full size, carrying the flags that route
            // the capture.
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            Assert.That(
                importer.sRGBTexture, Is.True,
                "fixture premise: the mask must import with sRGBTexture on, "
                + "because the characterization is about the decode of that "
                + "import");
            Assert.That(
                texture.width, Is.EqualTo(RedMaskSize),
                "fixture premise: the import must keep the mask grid");
            Assert.That(
                texture.streamingMipmaps, Is.EqualTo(streaming),
                "fixture premise: the streaming flag routes the capture");
            Assert.That(
                texture.format,
                Is.EqualTo(compressed
                    ? TextureFormat.DXT5
                    : TextureFormat.RGBA32),
                "fixture premise: the import format names the route each "
                + "capture must take");
            return texture;
        }

        /// <summary>
        /// The exact-one verdict the authored bytes demand at one mip level:
        /// 255 exactly where every source texel the level texel covers holds
        /// red 255, and 0 anywhere a sub-255 texel contributes.
        /// </summary>
        private static byte ExpectedRedVerdict(
            Color32[] source, int level, int x, int y)
        {
            var step = 1 << level;
            var x0 = x * step;
            var y0 = y * step;
            for (var dy = 0; dy < step; dy++)
            {
                for (var dx = 0; dx < step; dx++)
                {
                    if (source[(y0 + dy) * RedMaskSize + x0 + dx].r != 255)
                    {
                        return 0;
                    }
                }
            }

            return byte.MaxValue;
        }

        /// <summary>
        /// Pins the authored red bytes at the four quadrant centers of a
        /// readable uncompressed import, bottom-to-top row order.
        /// </summary>
        private static void AssertRawMaskBytes(Color[] raw, string label)
        {
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    raw[MaskTexelIndex(1, 5)].r),
                Is.EqualTo(255),
                label + ": the opaque quadrant must store red 255");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    raw[MaskTexelIndex(6, 5)].r),
                Is.EqualTo(200),
                label + ": the upper right quadrant must store red 200");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    raw[MaskTexelIndex(1, 2)].r),
                Is.EqualTo(128),
                label + ": the lower left quadrant must store red 128");
            Assert.That(
                SourceImageMaskedChain.DecodeByte(
                    raw[MaskTexelIndex(6, 2)].r),
                Is.EqualTo(0),
                label + ": the lower right quadrant must store red 0");
        }

        /// <summary>
        /// Samples the texture through a plain blit into a linear R8_UNorm
        /// target and reads the target bytes back, mirroring the production
        /// readback mechanics without the predicate shader. The bytes are the
        /// red channel the GPU sampler answers for the texture, which a
        /// linear project decodes for an sRGB import.
        /// </summary>
        private static byte[] PlainBlitRedBytes(Texture2D texture)
        {
            var descriptor = new RenderTextureDescriptor(
                texture.width, texture.height, GraphicsFormat.R8_UNorm, 0)
            {
                sRGB = false,
                useMipMap = false,
                autoGenerateMips = false
            };
            var target = RenderTexture.GetTemporary(descriptor);
            var previous = RenderTexture.active;
            try
            {
                RenderTexture.active = target;
                Graphics.Blit(texture, target);
                var request = AsyncGPUReadback.Request(
                    target, 0, GraphicsFormat.R8_UNorm);
                request.WaitForCompletion();
                Assert.That(
                    request.hasError, Is.False,
                    "decode probe: the plain blit readback must succeed");
                var data = request.GetData<byte>();
                Assert.That(
                    data.Length, Is.EqualTo(RedMaskSize * RedMaskSize),
                    "decode probe: the readback must cover the mask grid");
                var bytes = new byte[data.Length];
                data.CopyTo(bytes);
                return bytes;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private static int MaskTexelIndex(int x, int y)
        {
            return y * RedMaskSize + x;
        }

        private static void AssertSameField(
            AlphaTextureData expected,
            AlphaTextureData actual,
            string because)
        {
            Assert.That(actual.Width, Is.EqualTo(expected.Width), because);
            Assert.That(actual.Height, Is.EqualTo(expected.Height), because);
            for (var y = 0; y < expected.Height; y++)
            {
                for (var x = 0; x < expected.Width; x++)
                {
                    Assert.That(
                        actual.GetAlpha(x, y),
                        Is.EqualTo(expected.GetAlpha(x, y)),
                        $"{because} — texel ({x},{y})");
                }
            }
        }
    }
}
