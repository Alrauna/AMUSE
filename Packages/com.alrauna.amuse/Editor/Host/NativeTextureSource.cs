using System;
using System.Buffers.Binary;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Editor.Host
{
    internal enum NativeTextureRefusal
    {
        None, UnsupportedTexture, StreamingLossNotAllowed, MissingMip, UnsupportedFormat,
        UnverifiedMip, CaptureLimit, RequiresRecompression, RequiresResampling, UnsupportedGrid,
        EncodeFailed, ChangedAlpha, UnverifiedFiltering, CumulativeLimit
    }

    // No Unity reference survives acquisition. A disk file is only an intermediate:
    // even custom lower levels must reproduce the effective post-optimizer input.
    internal sealed class NativeTextureSource
    {
        internal readonly NativePixels.Settings Layout;
        internal readonly NativePixels Blocks;
        internal readonly bool Streaming;
        internal readonly string Origin;
        private readonly byte[] rgba;
        internal ReadOnlySpan<byte> Rgba => rgba;
        internal readonly Hash128 Fingerprint;

        internal NativePixels LinearRgbaPixels() => Layout.Image.Format == GraphicsFormat.R8G8B8A8_UNorm
            ? new NativePixels(Layout, rgba)
            : throw new InvalidOperationException("A decoded texture cannot reuse a different storage format.");

        private NativeTextureSource(Texture2D texture, byte[] decoded, NativePixels blocks, string origin)
        {
            Layout = new NativePixels.Settings(texture);
            Streaming = texture.streamingMipmaps;
            Origin = origin;
            Blocks = blocks;
            rgba = decoded;
            Fingerprint = Hash128.Compute(decoded);
        }

        internal static NativeTextureRefusal Availability(Texture2D texture, bool allowStreamingLoss)
        {
            if (texture == null || texture.dimension != TextureDimension.Tex2D || texture.vtOnly ||
                !SystemInfo.supportsAsyncGPUReadback || float.IsNaN(texture.mipMapBias) || float.IsInfinity(texture.mipMapBias))
                return NativeTextureRefusal.UnsupportedTexture;
            if (texture.streamingMipmaps && !allowStreamingLoss) return NativeTextureRefusal.StreamingLossNotAllowed;
            if (texture.activeMipmapLimit != 0 || texture.streamingMipmaps && texture.loadedMipmapLevel != 0)
                return NativeTextureRefusal.MissingMip;
            if (texture.width > 4096 || texture.height > 4096) return NativeTextureRefusal.CaptureLimit;
            return NativeTextureRefusal.None;
        }

        internal static NativeTextureRefusal Read(Texture2D texture, bool allowStreamingLoss, out NativeTextureSource result)
        {
            result = null;
            var availability = Availability(texture, allowStreamingLoss);
            if (availability != NativeTextureRefusal.None) return availability;
            var path = AssetDatabase.GetAssetPath(texture);
            var importer = string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path) as TextureImporter;
            if ((!texture.isReadable && importer == null) || importer != null && importer.textureType != TextureImporterType.Default)
                return NativeTextureRefusal.UnsupportedTexture;
            var uncompressed = NativePixels.ReadableRgba(texture);
            var rgb = importer != null && !texture.isReadable && texture.format == TextureFormat.RGB24 && !texture.isDataSRGB;
            if (!uncompressed && !rgb && !IsBlockFormat(texture)) return NativeTextureRefusal.UnsupportedFormat;
            if (texture.isDataSRGB != GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat))
                return NativeTextureRefusal.UnsupportedFormat;
            var bytes = checked((int)UnityTextureFormats.Instance.TextureBytes(texture.width, texture.height,
                GraphicsFormat.R8G8B8A8_UNorm, texture.mipmapCount));
            var disk = importer == null ? null : ReadDisk(path, texture, bytes);
            var origin = "effective";
            NativePixels blocks = null;
            byte[] decoded;
            if (uncompressed)
            {
                if (texture.isReadable)
                {
                    var view = texture.GetRawTextureData<byte>().AsReadOnlySpan();
                    if (view.Length != bytes) return NativeTextureRefusal.UnverifiedMip;
                    if (disk != null && !view.SequenceEqual(disk)) disk = null;
                    decoded = disk ?? view.ToArray();
                    if (!NativePixels.MatchesGpu(texture, decoded)) return NativeTextureRefusal.UnverifiedMip;
                }
                else
                {
                    decoded = new byte[bytes];
                    if (!NativePixels.MatchesGpu(texture, decoded, true)) return NativeTextureRefusal.UnverifiedMip;
                    if (disk != null && !decoded.AsSpan().SequenceEqual(disk)) disk = null;
                }
            }
            else
            {
                decoded = new byte[bytes];
                if (!DecodeLinear(texture, decoded)) return NativeTextureRefusal.UnverifiedMip;
                if (disk != null && !decoded.AsSpan().SequenceEqual(disk)) disk = null;
                if (texture.isReadable)
                {
                    var data = texture.GetRawTextureData();
                    if (data.LongLength != UnityTextureFormats.Instance.TextureBytes(texture.width, texture.height,
                        texture.graphicsFormat, texture.mipmapCount)) return NativeTextureRefusal.UnverifiedMip;
                    blocks = new NativePixels(new NativePixels.Settings(texture), data);
                    // GetPixels32 pads small BC levels to 4x4 and its interpolation
                    // can differ from the hardware by a code. Upload the actual CPU
                    // blocks on a transient and compare the two hardware decodes.
                    var copy = new Texture2D(texture.width, texture.height, texture.format, texture.mipmapCount, true);
                    try
                    {
                        copy.LoadRawTextureData(data);
                        copy.Apply(false);
                        if (copy.graphicsFormat != texture.graphicsFormat || !DecodeLinear(copy, null, decoded))
                            return NativeTextureRefusal.UnverifiedMip;
                    }
                    finally { Object.DestroyImmediate(copy); }
                }
            }
            if (disk != null) origin = Path.GetExtension(path).Substring(1).ToUpperInvariant();
            result = new NativeTextureSource(texture, disk ?? decoded, blocks, origin);
            return NativeTextureRefusal.None;
        }

        private static byte[] ReadDisk(string path, Texture2D texture, int length)
        {
            bool png = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
            if (!png && !path.EndsWith(".tga", StringComparison.OrdinalIgnoreCase)) return null;
            byte[] file;
            try
            {
                // Reject large or resized sources before involving an image decoder.
                using var stream = File.OpenRead(path);
                if (stream.Length < 33 || stream.Length > length * 2L + 65536) return null;
                file = new byte[(int)stream.Length];
                int offset = 0;
                while (offset < file.Length)
                {
                    int count = stream.Read(file, offset, file.Length - offset);
                    if (count == 0) return null;
                    offset += count;
                }
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            if (!png)
            {
                // Uncompressed, bottom-left BGRA with eight attribute bits.
                if (file[1] != 0 || file[2] != 2 || file[16] != 32 || file[17] != 8 || texture.mipmapCount != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(12)) != texture.width ||
                    BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(14)) != texture.height ||
                    file.Length < 18 + file[0] + length) return null;
                var rgba = file.AsSpan(18 + file[0], length).ToArray();
                for (int i = 0; i < length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
                return rgba;
            }
            if (BinaryPrimitives.ReadUInt64BigEndian(file) != 0x89504e470d0a1a0aUL ||
                BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(12)) != 0x49484452 ||
                BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)) != texture.width ||
                BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20)) != texture.height || file[24] != 8 || file[25] != 6)
                return null;
            var image = new Texture2D(2, 2, TextureFormat.RGBA32, texture.mipmapCount > 1, !texture.isDataSRGB);
            try
            {
                if (!ImageConversion.LoadImage(image, file, false) ||
                    (image.format != TextureFormat.RGBA32 && image.format != TextureFormat.ARGB32) ||
                    image.width != texture.width || image.height != texture.height || image.mipmapCount != texture.mipmapCount ||
                    image.isDataSRGB != texture.isDataSRGB || image.GetRawTextureData<byte>().Length != length) return null;
                var data = image.GetRawTextureData();
                if (image.format == TextureFormat.ARGB32)
                {
                    for (int i = 0; i < data.Length; i += 4)
                    {
                        byte a = data[i];
                        data[i] = data[i + 1];
                        data[i + 1] = data[i + 2];
                        data[i + 2] = data[i + 3];
                        data[i + 3] = a;
                    }
                }
                return data;
            }
            finally { Object.DestroyImmediate(image); }
        }

        private static bool IsBlockFormat(Texture2D texture) => !texture.isDataSRGB &&
            (texture.format == TextureFormat.DXT1 || texture.format == TextureFormat.DXT5) &&
            (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D11 ||
             SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12);

        // BC1/3 cannot be read back as raw blocks on D3D. Verify the decoded
        // UNorm texels at every mip, including sub-block levels, against any CPU copy.
        internal static bool DecodeLinear(Texture2D texture, byte[] destination, byte[] expected = null)
        {
            const GraphicsFormat format = GraphicsFormat.R8G8B8A8_UNorm;
            if ((!IsBlockFormat(texture) && texture.format != TextureFormat.RGB24) || texture.isDataSRGB ||
                texture.activeMipmapLimit != 0 || !SystemInfo.supportsAsyncGPUReadback ||
#if UNITY_6000_0_OR_NEWER
                !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.Render) ||
                !SystemInfo.IsFormatSupported(format, GraphicsFormatUsage.ReadPixels)) return false;
#else
                !SystemInfo.IsFormatSupported(format, FormatUsage.Render) ||
                !SystemInfo.IsFormatSupported(format, FormatUsage.ReadPixels)) return false;
#endif
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Packages/com.alrauna.amuse/Editor/Host/Shaders/AmuseNativeDecode.shader");
            if (shader == null || !shader.isSupported || ShaderUtil.ShaderHasError(shader)) return false;
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var previous = RenderTexture.active;
            int offset = 0;
            try
            {
                for (int mip = 0; mip < texture.mipmapCount; mip++)
                {
                    int width = Math.Max(1, texture.width >> mip), height = Math.Max(1, texture.height >> mip);
                    var target = RenderTexture.GetTemporary(new RenderTextureDescriptor(width, height, format, 0));
                    try
                    {
                        if (target.graphicsFormat != format) return false;
                        material.SetInt("_Mip", mip);
                        Graphics.Blit(texture, target, material);
                        var request = AsyncGPUReadback.Request(target, 0);
                        request.WaitForCompletion();
                        if (!request.done || request.hasError || request.width != width || request.height != height ||
                            request.layerCount != 1) return false;
                        var data = request.GetData<byte>().AsReadOnlySpan();
                        if (data.Length != width * height * 4 || expected != null &&
                            !data.SequenceEqual(expected.AsSpan(offset, data.Length))) return false;
                        if (destination != null) data.CopyTo(destination.AsSpan(offset));
                        offset += data.Length;
                    }
                    finally
                    {
                        RenderTexture.active = previous;
                        RenderTexture.ReleaseTemporary(target);
                    }
                }
                return destination == null || destination.Length == offset;
            }
            finally { Object.DestroyImmediate(material); }
        }
    }
}
