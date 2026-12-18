using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The texture array of a generated merge material: one layer per
    /// material ID, each an exact copy of its source through the atlas
    /// source read path. Spec section 6.6.
    /// </summary>
    public sealed class MergeTextureArrayBuilderTests
    {
        private const string TempFolder = "Assets/AmuseTests_MergeTextureArray";

        private readonly TestTransientScope _scope =
            new TestTransientScope(TempFolder);

        private AtlasPass.AtlasSourceAcquisition _originalAcquire;

        [SetUp]
        public void SetUp()
        {
            _originalAcquire = AtlasPass.AcquireSource;
            _scope.EnsureTempFolder();
        }

        [TearDown]
        public void TearDown()
        {
            AtlasPass.AcquireSource = _originalAcquire;
            _scope.TearDown();
            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
                AssetDatabase.Refresh();
            }
        }

        /// <summary>
        /// One 32 by 32 source with Unity-made Kaiser mips, readable so
        /// the test can read each level of the source itself.
        /// </summary>
        private static Texture2D ImportSource(string name, Color32 even, Color32 odd)
        {
            const int size = 32;
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    pixels[y * size + x] = ((x / 3 + y / 5) % 2 == 0)
                        ? even
                        : new Color32(odd.r, odd.g, odd.b, 128);
                }
            }

            return TestTextureImport.WritePng(
                TempFolder + "/" + name + ".png",
                size,
                size,
                pixels,
                importer =>
                {
                    importer.mipmapEnabled = true;
                    importer.mipmapFilter = TextureImporterMipFilter.KaiserFilter;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.isReadable = true;
                    importer.filterMode = FilterMode.Point;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.anisoLevel = 0;
                });
        }

        private static byte[] ReadLayer(Texture2DArray array, int layer, int level)
        {
            var width = Math.Max(1, array.width >> level);
            var height = Math.Max(1, array.height >> level);
            var request = AsyncGPUReadback.Request(
                array, level, 0, width, 0, height, layer, 1,
                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB);
            request.WaitForCompletion();
            Assert.That(request.hasError, Is.False,
                "fixture precondition: the GPU readback must succeed");
            return request.GetData<byte>().ToArray();
        }

        /// <summary>
        /// Catches a builder that lets Unity make its own mips from level
        /// 0, which loses the source's Kaiser chain, one that swaps the
        /// layer order, and one that changes the format, the sampler or
        /// leaves a readable CPU copy in the build.
        /// </summary>
        [Test]
        public void EachLayerHoldsAnExactCopyOfEveryMipOfItsSourceInIdOrder()
        {
            var first = ImportSource("array red", new Color32(230, 20, 20, 255), new Color32(20, 20, 230, 255));
            var second = ImportSource("array green", new Color32(20, 210, 40, 255), new Color32(250, 250, 250, 255));

            var array = _scope.Track(
                MergeTextureArrayBuilder.Build(new[] { first, second }, 1));

            Assert.That(array.depth, Is.EqualTo(2));
            Assert.That(array.width, Is.EqualTo(first.width));
            Assert.That(array.height, Is.EqualTo(first.height));
            Assert.That(array.mipmapCount, Is.EqualTo(first.mipmapCount));
            Assert.That(array.graphicsFormat, Is.EqualTo(first.graphicsFormat));
            Assert.That(array.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(array.wrapModeU, Is.EqualTo(UnityEngine.TextureWrapMode.Clamp));
            Assert.That(array.wrapModeV, Is.EqualTo(UnityEngine.TextureWrapMode.Clamp));
            Assert.That(array.anisoLevel, Is.EqualTo(0));
            Assert.That(array.isReadable, Is.False,
                "the array keeps no CPU copy, as an atlas page does");
            for (var level = 0; level < first.mipmapCount; level++)
            {
                Assert.That(ReadLayer(array, 0, level),
                    Is.EqualTo(first.GetPixelData<byte>(level).ToArray()),
                    "layer 0, level " + level);
                Assert.That(ReadLayer(array, 1, level),
                    Is.EqualTo(second.GetPixelData<byte>(level).ToArray()),
                    "layer 1, level " + level);
            }
        }

        /// <summary>
        /// --- Falsifier 1: a builder that leaves a layer empty, or
        /// fills it from another source, when the read path cannot read
        /// one source. It throws, so the caller refuses the whole group
        /// with SourceAcquisitionFailed, and nothing leaks. ---
        /// </summary>
        [Test]
        public void ALayerTheSourceReadPathCannotReadThrows()
        {
            var first = ImportSource("array ok", new Color32(230, 20, 20, 255), new Color32(20, 20, 230, 255));
            var second = ImportSource("array unreadable", new Color32(20, 210, 40, 255), new Color32(0, 0, 0, 255));
            AtlasPass.AcquireSource =
                (Texture2D source, int count, out AtlasSourceImage image) =>
                {
                    if (source == second)
                    {
                        image = null;
                        return false;
                    }

                    return _originalAcquire(source, count, out image);
                };
            var before = Resources.FindObjectsOfTypeAll<Texture2DArray>().Length;

            var thrown = Assert.Throws<MergeTextureArrayBuilder.SourceUnreadableException>(
                () => MergeTextureArrayBuilder.Build(new[] { first, second }, 1));

            Assert.That(thrown.Texture, Is.SameAs(second));
            Assert.That(
                Resources.FindObjectsOfTypeAll<Texture2DArray>().Length,
                Is.EqualTo(before),
                "no half-built array survives");
        }

        /// <summary>
        /// --- Falsifier 2: an array without a CPU copy that NDMF's asset
        /// save writes empty. The array is saved, unloaded and loaded
        /// from disk. The GPU then holds every level of every layer
        /// exactly. ---
        /// </summary>
        [Test]
        public void AnArrayWithoutACpuCopyHoldsEveryLayerAfterASaveAndAReload()
        {
            var first = ImportSource("array saved red", new Color32(230, 20, 20, 255), new Color32(20, 20, 230, 255));
            var second = ImportSource("array saved green", new Color32(20, 210, 40, 255), new Color32(250, 250, 250, 255));
            // The folder deletion owns the saved texture, so the scope never
            // destroys an asset.
            var array = MergeTextureArrayBuilder.Build(new[] { first, second }, 1);
            Assert.That(array.isReadable, Is.False,
                "fixture precondition: the builder keeps no CPU copy");
            var path = TempFolder + "/MergeArray.asset";
            AssetDatabase.CreateAsset(array, path);
            AssetDatabase.SaveAssets();
            // The positive control: a change after the save that only the
            // object in memory holds.
            array.anisoLevel = 5;
            Resources.UnloadAsset(array);

            var reloadedArray = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);

            Assert.That(reloadedArray, Is.Not.Null);
            Assert.That(reloadedArray.anisoLevel, Is.EqualTo(0),
                "fixture precondition: the reload came from disk");
            Assert.That(reloadedArray.isReadable, Is.False,
                "the array keeps no CPU copy");
            for (var level = 0; level < first.mipmapCount; level++)
            {
                Assert.That(ReadLayer(reloadedArray, 0, level),
                    Is.EqualTo(first.GetPixelData<byte>(level).ToArray()),
                    "layer 0, level " + level);
                Assert.That(ReadLayer(reloadedArray, 1, level),
                    Is.EqualTo(second.GetPixelData<byte>(level).ToArray()),
                    "layer 1, level " + level);
            }
        }

        /// <summary>
        /// Catches a builder that stretches or reinterprets layers of
        /// another size, mip count or sampler. The planner never sends
        /// such layers, so they are a programming error.
        /// </summary>
        [Test]
        public void LayersOfDifferentShapesOrSamplersThrow()
        {
            var first = ImportSource("array shape a", new Color32(230, 20, 20, 255), new Color32(20, 20, 230, 255));
            var bilinear = ImportSource("array shape b", new Color32(20, 210, 40, 255), new Color32(0, 0, 0, 255));
            var importer = (TextureImporter)AssetImporter.GetAtPath(
                AssetDatabase.GetAssetPath(bilinear));
            importer.filterMode = FilterMode.Bilinear;
            importer.SaveAndReimport();
            bilinear = AssetDatabase.LoadAssetAtPath<Texture2D>(
                AssetDatabase.GetAssetPath(bilinear));
            var small = _scope.Track(new Texture2D(16, 16, TextureFormat.RGBA32, true));

            Assert.Throws<ArgumentException>(
                () => MergeTextureArrayBuilder.Build(new[] { first, bilinear }, 1));
            Assert.Throws<ArgumentException>(
                () => MergeTextureArrayBuilder.Build(new[] { first, small }, 1));
            Assert.Throws<ArgumentException>(
                () => MergeTextureArrayBuilder.Build(Array.Empty<Texture2D>(), 1));
            Assert.Throws<ArgumentOutOfRangeException>(
                () => MergeTextureArrayBuilder.Build(new[] { first, first }, first.mipmapCount + 1));
        }
    }
}
