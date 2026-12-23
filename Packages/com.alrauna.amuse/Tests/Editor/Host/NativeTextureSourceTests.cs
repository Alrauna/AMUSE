using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class NativeTextureSourceTests
    {
        private readonly TestTransientScope scope = new TestTransientScope("Assets/AmuseTests_NativeTextureSource");

        [TearDown]
        public void TearDown() => scope.TearDown();

        private Texture2D Texture(bool mips)
        {
            var texture = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, mips, true));
            texture.SetPixels32(Enumerable.Repeat(new Color32(255, 0, 0, 255), 64).ToArray());
            texture.Apply();
            return texture;
        }

        // --- Falsifier 1: never read past a normal conversion or pretend discarded alpha is still live. ---
        [TestCase(TextureImporterType.NormalMap, false)]
        [TestCase(TextureImporterType.Default, false)]
        [TestCase(TextureImporterType.Default, true)]
        public void VerifiedPixelsUseUncompressedDiskOnlyWhenItReproducesImport(TextureImporterType kind, bool dropAlpha)
        {
            scope.EnsureTempFolder();
            var path = scope.TempFolder + "/Source.tga";
            var bytes = new byte[18 + 4 * 64];
            bytes[2] = 2;
            bytes[12] = bytes[14] = 8;
            bytes[16] = 32;
            bytes[17] = 8;
            for (int i = 18; i < bytes.Length; i += 4)
            {
                bytes[i] = 10;
                bytes[i + 1] = 20;
                bytes[i + 2] = 30;
                bytes[i + 3] = 121;
            }
            File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = kind;
            importer.sRGBTexture = false;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.isReadable = false;
            if (dropAlpha) importer.alphaSource = TextureImporterAlphaSource.None;
            importer.SaveAndReimport();
            var original = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(original, Is.Not.Null);
            var dependency = AssetDatabase.GetAssetDependencyHash(path);
            var status = NativeTextureSource.Read(original, true, out var image);
            Assert.That(AssetDatabase.GetAssetDependencyHash(path), Is.EqualTo(dependency));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(bytes));
            Assert.That(original.isReadable, Is.False);
            if (kind == TextureImporterType.NormalMap)
            {
                Assert.That(status, Is.EqualTo(NativeTextureRefusal.UnsupportedTexture));
                Assert.That(image, Is.Null);
                return;
            }
            Assert.That(status, Is.EqualTo(NativeTextureRefusal.None));
            Assert.That(image.Origin, Is.EqualTo(dropAlpha ? "effective" : "TGA"));
            Assert.That(image.Rgba.Slice(0, 4).ToArray(), Is.EqualTo(new byte[] { 30, 20, 10, (byte)(dropAlpha ? 255 : 121) }));
        }

        // --- Falsifier 2: an unapplied change in a sub-block level is not live GPU evidence. ---
        [TestCase(true)]
        [TestCase(false)]
        public void VerifiedPixelsRejectUnappliedTailWithoutRetainingIt(bool compressed)
        {
            var texture = Texture(true);
            if (compressed)
            {
                EditorUtility.CompressTexture(texture, TextureFormat.DXT1, TextureCompressionQuality.Best);
                texture.Apply(false);
            }
            Assert.That(NativeTextureSource.Read(texture, false, out var first), Is.EqualTo(NativeTextureRefusal.None));
            Assert.That(first.Rgba[first.Rgba.Length - 4], Is.EqualTo(255));
            texture.SetPixelData(new byte[compressed ? 8 : 4], 3);
            Assert.That(NativeTextureSource.Read(texture, false, out var failed), Is.EqualTo(NativeTextureRefusal.UnverifiedMip));
            Assert.That(failed, Is.Null);
            texture.Apply(false);
            Assert.That(NativeTextureSource.Read(texture, false, out var current), Is.EqualTo(NativeTextureRefusal.None));
            Assert.That(current.Rgba[current.Rgba.Length - 4], Is.Zero);
            Assert.That(first.Rgba[first.Rgba.Length - 4], Is.EqualTo(255));
        }

        // --- Falsifier 4: alternating references must not trigger one
        // complete CPU/GPU acquisition and allocation per slot. ---
        [Test]
        public void VerifiedPixelsReviewAlternatingUnreadableSourcesValidateOncePerProof()
        {
            scope.EnsureTempFolder();
            var textures = new Texture2D[2];
            var proofs = new NativeTextureBake[2];
            NativePixels output = null;
            const int size = 128;
            for (int i = 0; i < textures.Length; i++)
            {
                var pixels = scope.Track(new Texture2D(size, size, TextureFormat.RGBA32, false, true));
                pixels.SetPixels32(Enumerable.Repeat(new Color32(255, (byte)(40 + i), 0, 121), size * size).ToArray());
                pixels.Apply();
                var path = scope.TempFolder + "/Alternating" + i + ".png";
                File.WriteAllBytes(path, pixels.EncodeToPNG());
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.sRGBTexture = false;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
                textures[i] = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                Assert.That(textures[i].isReadable, Is.False);
                Assert.That(NativeTextureSource.Read(textures[i], false, out var input), Is.EqualTo(NativeTextureRefusal.None));
                Assert.That(NativeTextureBake.TryBuild(input, Color.red, false, NativeTransform.Fold,
                    0, out proofs[i], out output), Is.EqualTo(NativeTextureRefusal.None));
            }
            var prepared = scope.Track(output.Create());
            int reads = 0;
            NativeTextureRefusal Read(Texture2D texture, bool allowLoss, out NativeTextureSource source)
            {
                if (texture != prepared) reads++;
                return NativeTextureSource.Read(texture, allowLoss, out source);
            }
            var fresh = new NativeTextureValidation(Read);
            fresh.CheckOutput(prepared, output);
            bool allMatch = true;
            for (int i = 0; i < 64; i++)
                allMatch &= fresh.Matches(textures[i % 2], proofs[i % 2], false);
            Assert.That(allMatch, Is.True);
            Assert.That(reads, Is.EqualTo(2), "only the two originals need acquisition");
            Assert.That(fresh.Matches(textures[0], proofs[1], false), Is.False,
                "a successful slot cannot authorize a different proof");
            var another = new NativeTextureValidation(Read);
            another.CheckOutput(prepared, output);
            reads = 0;
            Assert.That(another.Matches(textures[0], proofs[0], false), Is.True);
            Assert.That(reads, Is.EqualTo(1), "another validation must independently reacquire its inputs");
        }

        // --- Falsifier 3: dropping a mip must not re-encode the retained compressed blocks. ---
        [Test]
        public void VerifiedPixelsCopyBlocksIncludingTheSmallestLevels()
        {
            var texture = Texture(true);
            EditorUtility.CompressTexture(texture, TextureFormat.DXT5, TextureCompressionQuality.Best);
            texture.Apply(false);
            var before = texture.GetRawTextureData();
            Assert.That(NativeTextureSource.Read(texture, false, out var image), Is.EqualTo(NativeTextureRefusal.None));
            Assert.That(NativeTextureBake.TryBuild(image, Color.white, false, NativeTransform.Downscale,
                0, out var evidence, out var pixels), Is.EqualTo(NativeTextureRefusal.None));
            Assert.That(evidence.Charge.Spent, Is.Zero);
            var output = scope.Track(pixels.Create());
            Assert.That(output.width, Is.EqualTo(4));
            Assert.That(output.format, Is.EqualTo(TextureFormat.DXT5));
            Assert.That(output.mipmapCount, Is.EqualTo(3));
            Assert.That(output.GetRawTextureData(), Is.EqualTo(before.Skip(64).ToArray()));
            Assert.That(texture.GetRawTextureData(), Is.EqualTo(before));
        }
    }
}
