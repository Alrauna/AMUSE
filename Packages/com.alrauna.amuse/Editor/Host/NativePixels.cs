using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal enum NativeSampleStatus { Unsupported, Nonuniform, Nonbinary, Verified }

    // Retain the sampled value and a fingerprint, never a mask-sized buffer.
    internal sealed class NativeSample
    {
        private readonly NativePixels.Settings settings;
        private readonly Hash128 content;
        internal readonly Color32 First;

        internal NativeSample(Texture2D texture, Color32 first, Hash128 content)
        {
            settings = new NativePixels.Settings(texture);
            First = first;
            this.content = content;
        }

        internal bool SameOutput(NativeSample other) => other != null && First.Equals(other.First) &&
            settings.Matches(other.settings) && content == other.content;
    }

    // Scoped to one stable capture. Cache failures too: another slot cannot
    // make an unsupported source readable. Validation owns a fresh cache.
    internal sealed class NativeSamples
    {
        private readonly Dictionary<Texture2D, (NativeSample Pixels, NativeSampleStatus Status)> samples = new();

        internal NativeSample Read(Texture2D texture, out NativeSampleStatus status)
        {
            if (!samples.TryGetValue(texture, out var sample))
            {
                var pixels = NativePixels.CaptureSample(texture, out status);
                sample = (pixels, status);
                samples.Add(texture, sample);
            }
            status = sample.Status;
            return sample.Pixels;
        }
    }

    /// <summary>Snapshot of a static, applied RGBA32 input after a native bake.</summary>
    internal sealed class NativePixels
    {
        internal readonly struct Settings
        {
            internal readonly (int Width, int Height, int Mips, GraphicsFormat Format, bool Srgb) Image;
            internal readonly (bool Ignore, string Group) Limit;
            internal readonly AtlasSamplerFacts Sampler;
            internal readonly UnityEngine.TextureWrapMode WrapW;

            internal Settings(Texture2D texture)
            {
                Image = (texture.width, texture.height, texture.mipmapCount,
                    texture.graphicsFormat, texture.isDataSRGB);
                Limit = (texture.ignoreMipmapLimit, texture.mipmapLimitGroup);
                Sampler = new AtlasSamplerFacts(texture.filterMode, texture.wrapModeU,
                    texture.wrapModeV, texture.anisoLevel, texture.mipMapBias);
                WrapW = texture.wrapModeW;
            }

            internal Settings(int width, int height)
            {
                Image = (width, height, 1, GraphicsFormat.R8_UNorm, false);
                Limit = (true, string.Empty);
                Sampler = new AtlasSamplerFacts(FilterMode.Bilinear, UnityEngine.TextureWrapMode.Repeat,
                    UnityEngine.TextureWrapMode.Repeat, 0, 0);
                WrapW = UnityEngine.TextureWrapMode.Repeat;
            }

            internal Settings(ParameterLayout layout)
            {
                Image = (layout.Width, layout.Height, 1, layout.Encoding == ParameterEncoding.Unorm8
                    ? GraphicsFormat.R8G8B8A8_UNorm : layout.Encoding == ParameterEncoding.Float
                        ? GraphicsFormat.R32G32B32A32_SFloat : GraphicsFormat.R16G16B16A16_SFloat, false);
                Limit = (true, string.Empty);
                Sampler = new AtlasSamplerFacts(FilterMode.Point, UnityEngine.TextureWrapMode.Clamp,
                    UnityEngine.TextureWrapMode.Clamp, 0, 0);
                WrapW = UnityEngine.TextureWrapMode.Clamp;
            }

            internal Settings(in Settings original, int width, int height, int mips, GraphicsFormat format)
            {
                Image = (width, height, mips, format, original.Image.Srgb);
                Limit = original.Limit;
                Sampler = original.Sampler;
                WrapW = original.WrapW;
            }

            internal bool Matches(in Settings other) =>
                Image == other.Image && Limit == other.Limit &&
                Sampler == other.Sampler && WrapW == other.WrapW;
        }

        private readonly Settings _settings;
        private readonly byte[] _data;

        internal NativePixels(in Settings settings, byte[] data)
        {
            _settings = settings;
            _data = data;
        }

        internal long Bytes => _data.LongLength;
        internal Settings Layout => _settings;
        internal ReadOnlySpan<byte> Data => _data;

        // Inspect borrowed data, verifying every level against the GPU.
        // One-texel inputs can also serve the normal route, which needs all
        // four channels and does not require binary red.
        internal static NativeSample CaptureSample(Texture2D texture, out NativeSampleStatus status)
        {
            status = NativeSampleStatus.Unsupported;
            if (!Ordinary(texture)) return null;
            var raw = texture.GetRawTextureData<byte>();
            var data = raw.AsReadOnlySpan();
            if (data.IsEmpty) return null;
            if (!TryConstantRed(data, out var red))
            {
                status = NativeSampleStatus.Nonuniform;
                return null;
            }
            if (data.Length > 4 && red != 0 && red != 255)
            {
                status = NativeSampleStatus.Nonbinary;
                return null;
            }
            if (!MatchesGpu(texture, raw.AsSpan())) return null;
            var content = new Hash128();
            content.Append(raw);
            status = NativeSampleStatus.Verified;
            return new NativeSample(texture, new Color32(data[0], data[1], data[2], data[3]), content);
        }

        private static bool TryConstantRed(ReadOnlySpan<byte> data, out byte red)
        {
            red = data[0];
            for (var i = 4; i < data.Length; i += 4)
                if (data[i] != red) return false;
            return true;
        }

        // A bucketing hint, never the equality test. SameOutput checks every byte.
        internal Hash128 Fingerprint => Hash128.Compute(_data);

        private static bool Binary(float value) => value == 0 || value == 1;

        private static bool Ordinary(Texture2D texture) =>
            texture != null && texture.dimension == TextureDimension.Tex2D &&
            texture.isReadable && !texture.streamingMipmaps && ReadableRgba(texture);

        internal static bool ReadableRgba(Texture2D texture) =>
            !texture.vtOnly &&
            texture.activeMipmapLimit == 0 && SystemInfo.supportsAsyncGPUReadback &&
            texture.format == TextureFormat.RGBA32 &&
            (texture.graphicsFormat == GraphicsFormat.R8G8B8A8_UNorm ||
             texture.graphicsFormat == GraphicsFormat.R8G8B8A8_SRGB) &&
            !float.IsNaN(texture.mipMapBias) && !float.IsInfinity(texture.mipMapBias) &&
#if UNITY_6000_0_OR_NEWER
            SystemInfo.IsFormatSupported(texture.graphicsFormat, GraphicsFormatUsage.ReadPixels);
#else
            SystemInfo.IsFormatSupported(texture.graphicsFormat, FormatUsage.ReadPixels);
#endif

        // Readability alone cannot exclude pending CPU edits or GPU-only writes.
        // Request the native format; a blit or format conversion would not prove byte identity.
        internal static bool MatchesGpu(Texture2D texture, Span<byte> data, bool copyFromGpu = false)
        {
            var width = texture.width;
            var height = texture.height;
            var levels = texture.mipmapCount;
            for (var mip = 0; mip < levels; mip++)
            {
                var request = AsyncGPUReadback.Request(texture, mip);
                request.WaitForCompletion();
                if (!request.done || request.hasError || request.layerCount != 1 ||
                    request.width != width || request.height != height) return false;

                var size = checked((int)UnityTextureFormats.Instance.TextureBytes(width, height, texture.graphicsFormat, 1));
                var actual = request.GetData<byte>().AsReadOnlySpan();
                if (size > data.Length || actual.Length != size) return false;
                if (copyFromGpu) actual.CopyTo(data);
                else if (!actual.SequenceEqual(data.Slice(0, size))) return false;
                data = data.Slice(size);
                width = Math.Max(1, width >> 1);
                height = Math.Max(1, height >> 1);
            }
            return data.IsEmpty;
        }

        internal static bool TryCapture(Texture2D source, Color multiplier, out NativePixels result)
        {
            result = null;
            if (multiplier.a != 1 || !Binary(multiplier.r) || !Binary(multiplier.g) ||
                !Binary(multiplier.b) || !Ordinary(source)) return false;

            var settings = new Settings(source);
            var image = settings.Image;
            // The non-generic overload copies the CPU chain, including custom mips.
            // Never modify a NativeArray view into the artist's texture.
            var data = source.GetRawTextureData();
            if (data.LongLength != UnityTextureFormats.Instance.TextureBytes(
                    image.Width, image.Height, image.Format, image.Mips) ||
                !MatchesGpu(source, data)) return false;

            if (multiplier.r == 0 || multiplier.g == 0 || multiplier.b == 0)
            {
                var pixels = MemoryMarshal.Cast<byte, Color32>(data.AsSpan());
                for (var i = 0; i < pixels.Length; i++)
                    if (!NativeMath.TryBake(pixels[i], multiplier, image.Srgb, out pixels[i]))
                        return false;
            }

            result = new NativePixels(settings, data);
            return true;
        }

        internal bool SameOutput(NativePixels other) =>
            other != null && _settings.Matches(other._settings) && _data.AsSpan().SequenceEqual(other._data);

        internal static NativePixels FromParameters(ParameterLayout layout) =>
            new NativePixels(new Settings(layout), layout.Payload.ToArray());

        internal static bool ParameterStorage(GraphicsFormat format) => SystemInfo.supportsAsyncGPUReadback &&
            SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 &&
            (format == GraphicsFormat.R8G8B8A8_UNorm || format == GraphicsFormat.R16G16B16A16_SFloat || format == GraphicsFormat.R32G32B32A32_SFloat) &&
#if UNITY_6000_0_OR_NEWER
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.ReadPixels) &&
            SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Sample);
#else
            SystemInfo.IsFormatSupported(format, FormatUsage.ReadPixels) && SystemInfo.IsFormatSupported(format, FormatUsage.Sample);
#endif

        internal bool TryCreateParameters(out Texture2D texture)
        {
            texture = null;
            if (!ParameterStorage(_settings.Image.Format)) return false;
            texture = Create(true);
            return texture != null;
        }

        internal bool MatchesParameters(Texture2D table) => table != null && !table.streamingMipmaps &&
            table.activeMipmapLimit == 0 && _settings.Matches(new Settings(table)) && MatchesGpu(table, _data);

        internal Texture2D Create() => Create(false);

        private Texture2D Create(bool parameters)
        {
            var image = _settings.Image;
            var limit = _settings.Limit;
            var format = GraphicsFormatUtility.GetTextureFormat(image.Format);
            var output = new Texture2D(image.Width, image.Height, format,
                image.Mips, linear: !image.Srgb, createUninitialized: true,
#if UNITY_6000_0_OR_NEWER
                new MipmapLimitDescriptor(!limit.Ignore, limit.Group));
#else
                ignoreMipmapLimit: limit.Ignore, mipmapLimitGroupName: limit.Group);
#endif
            try
            {
                output.LoadRawTextureData(_data);
                output.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                var sampler = _settings.Sampler;
                output.filterMode = sampler.Filter;
                output.wrapModeU = sampler.WrapU;
                output.wrapModeV = sampler.WrapV;
                output.wrapModeW = _settings.WrapW;
                output.anisoLevel = sampler.AnisoLevel;
                output.mipMapBias = sampler.MipBias;

                if (parameters)
                {
                    if (!_settings.Matches(new Settings(output)) || output.streamingMipmaps || output.activeMipmapLimit != 0 ||
                        !output.GetRawTextureData<byte>().AsReadOnlySpan().SequenceEqual(_data))
                        throw new InvalidOperationException("Settings texture storage changed during creation.");
                    if (!MatchesGpu(output, _data))
                    {
                        UnityEngine.Object.DestroyImmediate(output);
                        return null;
                    }
                    output.Apply(false, true);
                    if (!MatchesParameters(output)) throw new InvalidOperationException("Settings changed after upload.");
                    return output;
                }
                if (format == TextureFormat.R8)
                {
                    ValidateStrip(output);
                    return output;
                }
                if (output.streamingMipmaps || output.activeMipmapLimit != 0 || !_settings.Matches(new Settings(output)) ||
                    !output.GetRawTextureData<byte>().AsReadOnlySpan().SequenceEqual(_data) ||
                    !(format == TextureFormat.RGBA32 ? Ordinary(output) && MatchesGpu(output, _data) :
                        NativeTextureSource.DecodeLinear(output, null)))
                    throw new InvalidOperationException("Native texture bake changed sampling or mip data.");
                return output;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(output);
                throw;
            }
        }

        internal void ValidateStrip(Texture2D output)
        {
            if (output.streamingMipmaps || output.activeMipmapLimit != 0 || !_settings.Matches(new Settings(output)) ||
                !output.GetRawTextureData<byte>().AsReadOnlySpan().SequenceEqual(_data) || !MatchesGpu(output, _data))
                throw new InvalidOperationException("Native parameter map changed sampling or pixels.");
        }
    }
}
