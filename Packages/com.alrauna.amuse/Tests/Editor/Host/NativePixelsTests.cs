using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class NativePixelsTests
    {
        private Texture2D _source;
        private Texture2D _other;

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_source);
            Object.DestroyImmediate(_other);
        }

        [Test]
        public void NativeResponseEvidenceIsSharedOnlyInsideOneCapture()
        {
            _source = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            _source.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            _source.Apply();
            var analysis = new NativeSamples();
            var first = analysis.Read(_source, out var status);
            Assert.That(status, Is.EqualTo(NativeSampleStatus.Verified));
            for (int slot = 1; slot < 24; slot++)
                Assert.That(analysis.Read(_source, out _), Is.SameAs(first));
            _source.SetPixel(0, 0, Color.black, 1);
            _source.Apply(false);
            var validation = new NativeSamples().Read(_source, out var changed);
            Assert.That(changed, Is.EqualTo(NativeSampleStatus.Nonuniform));
            Assert.That(validation, Is.Null);
            Assert.That(first.SameOutput(validation), Is.False);
            Assert.That(first.First.r, Is.EqualTo(255));
        }

        [Test]
        public void UniformMaskProofBorrowsTheMipChainAndRechecksAllChannels()
        {
            _source = new Texture2D(512, 512, TextureFormat.RGBA32, true, true);
            _source.SetPixels32(new Color32[512 * 512]);
            _source.Apply();
            var samples = new NativeSamples();
            var proof = samples.Read(_source, out var status);
            Assert.That(status, Is.EqualTo(NativeSampleStatus.Verified));
            // Unity Mono reports zero for GetAllocatedBytesForCurrentThread. Inspect
            // the retained payload instead of timing the capture or forcing a GC.
            var fields = proof.GetType().GetFields(System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            foreach (var field in fields)
                if (field.GetValue(proof) is System.Array payload)
                    Assert.That(payload.Length, Is.LessThan(512 * 512), "no retained image channel");
            _source.SetPixel(0, 0, Color.blue, 9);
            _source.Apply(false);
            var changed = new NativeSamples().Read(_source, out status);
            Assert.That(status, Is.EqualTo(NativeSampleStatus.Verified));
            Assert.That(proof.SameOutput(changed), Is.False);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void RejectedMasksCacheOnlyTheRefusalAndFreshCaptureSeesRepairs(bool nonuniform)
        {
            _source = new Texture2D(2, 2, TextureFormat.RGBA32, true, true);
            _source.SetPixels(new[] { Color.gray, Color.gray, Color.gray, Color.gray });
            _source.Apply();
            if (nonuniform)
            {
                _source.SetPixel(0, 0, Color.white, 1);
                _source.Apply(false);
            }
            var analysis = new NativeSamples();
            var rejected = analysis.Read(_source, out var initial);
            Assert.That(rejected, Is.Null, "a rejected mask must not carry a mip chain");
            Assert.That(initial, Is.EqualTo(nonuniform ? NativeSampleStatus.Nonuniform : NativeSampleStatus.Nonbinary));
            _source.SetPixels(new[] { Color.black, Color.black, Color.black, Color.black });
            _source.Apply();
            Assert.That(analysis.Read(_source, out var cached), Is.Null);
            Assert.That(cached, Is.EqualTo(initial));
            var repaired = new NativeSamples().Read(_source, out _);
            Assert.That(repaired.First.r, Is.Zero);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void BakesAuthoredMipsWithoutRegenerationOrSourceChanges(bool linear)
        {
            _source = new Texture2D(2, 2, TextureFormat.RGBA32, true, linear)
            {
                filterMode = FilterMode.Trilinear,
                wrapModeU = TextureWrapMode.Clamp,
                wrapModeV = TextureWrapMode.Mirror,
                anisoLevel = 3,
                mipMapBias = -0.5f
            };
            var original = new byte[]
            {
                11, 22, 33, 44, 55, 66, 77, 88, 99, 110, 121, 132, 143, 154, 165, 176,
                253, 254, 255, 0
            };
            _source.LoadRawTextureData(original);
            _source.Apply(false);
            var revision = _source.updateCount;

            Assert.That(NativePixels.TryCapture(_source, Color.green, out var capture), Is.True);
            Assert.That(capture.Bytes, Is.EqualTo(20));
            _other = capture.Create();
            Assert.That(_other, Is.Not.SameAs(_source));
            Assert.That(_other.GetRawTextureData(), Is.EqualTo(new byte[]
            {
                0, 22, 0, 44, 0, 66, 0, 88, 0, 110, 0, 132, 0, 154, 0, 176,
                0, 254, 0, 0
            }));
            Assert.That(_other.mipmapCount, Is.EqualTo(2));
            Assert.That(_other.isDataSRGB, Is.EqualTo(!linear));
            Assert.That(_other.graphicsFormat, Is.EqualTo(_source.graphicsFormat));
            Assert.That(_other.filterMode, Is.EqualTo(FilterMode.Trilinear));
            Assert.That(_other.wrapModeU, Is.EqualTo(TextureWrapMode.Clamp));
            Assert.That(_other.wrapModeV, Is.EqualTo(TextureWrapMode.Mirror));
            Assert.That(_other.anisoLevel, Is.EqualTo(3));
            Assert.That(_other.mipMapBias, Is.EqualTo(-0.5f));
            Assert.That(_other.ignoreMipmapLimit, Is.EqualTo(_source.ignoreMipmapLimit));
            Assert.That(_source.updateCount, Is.EqualTo(revision));
            Assert.That(_source.GetRawTextureData(), Is.EqualTo(original));
        }

        [Test]
        public void ComparesBakedBytesIncludingAlphaAtTheLastMip()
        {
            _source = new Texture2D(4, 2, TextureFormat.RGBA32, true);
            _source.SetPixels32(new[] { new Color32(70, 12, 30, 200) }, 2);
            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out var first), Is.True);
            Assert.That(first.Bytes, Is.EqualTo(44));

            _source.SetPixels32(new[] { new Color32(0, 12, 30, 200) }, 2);
            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out var equivalent), Is.True);
            Assert.That(first.SameOutput(equivalent), Is.True);

            _source.SetPixels32(new[] { new Color32(0, 12, 30, 201) }, 2);
            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out var changed), Is.True);
            Assert.That(first.SameOutput(changed), Is.False);
            _other = first.Create();
            Assert.That(_other.GetPixels32(2)[0].a, Is.EqualTo(200));
        }

        [Test]
        public void EqualBytesDoNotHideDifferentSamplingOrColorSpace()
        {
            _source = new Texture2D(4, 4, TextureFormat.RGBA32, true, true);
            _other = new Texture2D(4, 4, TextureFormat.RGBA32, true, false);
            _source.Apply(false);
            _other.LoadRawTextureData(_source.GetRawTextureData());
            _other.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.white, out var previous), Is.True);
            Assert.That(NativePixels.TryCapture(_other, Color.white, out var srgb), Is.True);
            Assert.That(previous.SameOutput(srgb), Is.False);

            void CheckChange()
            {
                Assert.That(NativePixels.TryCapture(_source, Color.white, out var next), Is.True);
                Assert.That(previous.SameOutput(next), Is.False);
                previous = next;
            }

            _source.filterMode = FilterMode.Trilinear;
            CheckChange();
            _source.wrapModeU = TextureWrapMode.Clamp;
            CheckChange();
            _source.wrapModeV = TextureWrapMode.Mirror;
            CheckChange();
            _source.anisoLevel = 4;
            CheckChange();
            _source.mipMapBias = 0.5f;
            CheckChange();
            _source.ignoreMipmapLimit = !_source.ignoreMipmapLimit;
            CheckChange();
            Object.DestroyImmediate(_other);
            _other = previous.Create();
            Assert.That(_other.ignoreMipmapLimit, Is.EqualTo(_source.ignoreMipmapLimit));
        }

        [Test]
        public void RejectsUnappliedCpuEditEvenWhenOnlyTheLastMipDiffers()
        {
            _source = new Texture2D(4, 2, TextureFormat.RGBA32, true, true);
            _source.SetPixels32(new[] { new Color32(2, 3, 4, 5) }, 2);
            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out var original), Is.True);

            _source.SetPixels32(new[] { new Color32(2, 3, 6, 5) }, 2);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out _), Is.False);
            Assert.That(NativePixels.TryCapture(_source, Color.white, out _), Is.False);

            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.cyan, out var changed), Is.True);
            Assert.That(original.SameOutput(changed), Is.False);
        }

        [Test]
        public void RejectsStreamingEvenWhenReadable()
        {
            _source = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            using (var serialized = new SerializedObject(_source))
            {
                serialized.FindProperty("m_StreamingMipmaps").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            Assert.That(_source.streamingMipmaps, Is.True);
            Assert.That(NativePixels.TryCapture(_source, Color.white, out _), Is.False);
            Assert.That(_source.streamingMipmaps, Is.True);
        }

        [Test]
        public void RefusesUnsupportedFormatsUnreadableDataAndNonBinaryFactors()
        {
            _other = new Texture2D(2, 2, TextureFormat.RGB24, false);
            Assert.That(NativePixels.TryCapture(_other, Color.white, out _), Is.False);
            _source = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            _source.LoadRawTextureData(new byte[16]);
            _source.Apply(false);
            Assert.That(NativePixels.TryCapture(_source, Color.gray, out _), Is.False);
            Assert.That(NativePixels.TryCapture(_source, Color.clear, out _), Is.False);
            Assert.That(NativePixels.TryCapture(_source, Color.white, out var noMips), Is.True);
            Assert.That(noMips.Bytes, Is.EqualTo(16));
            _source.Apply(false, true);
            Assert.That(NativePixels.TryCapture(_source, Color.white, out _), Is.False);
        }
    }
}
