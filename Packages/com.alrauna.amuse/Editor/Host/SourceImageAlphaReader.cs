using System;
using System.IO;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Reads and decodes authoring texture images directly from disk (.png)
    /// at native uncompressed resolution, building pure area-averaged box mip chains
    /// clamped to the material's cutout or opacity threshold. When an alpha policy
    /// is active and no shader cutoff applies, the chain is the masked policy
    /// chain instead. The masked builder derives every level from the plain box
    /// averages of the decoded mip 0 bytes. The coarse levels describe the same
    /// effective content that the imported mip chain stores.
    /// Bypasses Unity's lossy BC7/DXT5 compression and texture downscaling.
    /// An alpha channel read of a FromGrayScale import refuses, because the
    /// import generates that channel from RGB grayscale.
    /// </summary>
    internal static class SourceImageAlphaReader
    {
        /// <summary>
        /// Attempts to decode the authoring image file from disk and build an
        /// uncompressed, threshold-clamped AlphaMipChain. Inert bounds and any
        /// shader cutoff keep the per-level float threshold route. An active
        /// alpha policy with no shader cutoff takes the masked route: mip 0 is
        /// decoded to exact bytes once and SourceImageMaskedChain derives
        /// every level from the plain box averages, because a policy
        /// verdict judges the average of every texel, not a float threshold.
        /// </summary>
        internal static bool TryReadSourceAlphaChain(
            Texture2D texture,
            TextureChannel channel,
            float cutoffThreshold,
            AlphaPolicyBounds bounds,
            out AlphaMipChain chain,
            int rawMipCap = int.MaxValue)
        {
            chain = null;
            if (texture == null)
            {
                return false;
            }

            var assetPath = AssetDatabase.GetAssetPath(texture);
            if (string.IsNullOrEmpty(assetPath) || !File.Exists(assetPath))
            {
                return false;
            }

            if (!AdmitsExtension(
                    Path.GetExtension(assetPath).ToLowerInvariant()))
            {
                return false;
            }

            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null &&
                channel == TextureChannel.Alpha &&
                importer.alphaSource == TextureImporterAlphaSource.FromGrayScale)
            {
                // Unity generates the alpha channel from RGB grayscale at
                // import. The raw file bytes carry the authoring alpha, so this
                // route cannot reproduce the imported representation. The clone
                // route reproduces the import and stays the fallback.
                return false;
            }

            try
            {
                var bytes = File.ReadAllBytes(assetPath);
                if (bytes == null || bytes.Length == 0)
                {
                    return false;
                }

                // Load uncompressed RGBA32, generating mipmaps only if the texture has mips
                var hasMips = texture.mipmapCount > 1;
                var uncompressed = new Texture2D(2, 2, TextureFormat.RGBA32, hasMips);
                if (!ImageConversion.LoadImage(uncompressed, bytes, false))
                {
                    UnityEngine.Object.DestroyImmediate(uncompressed);
                    return false;
                }

                // An import that stores no alpha samples alpha as exactly
                // one, whatever alpha the authoring PNG holds: alpha source
                // None, and the R8 and RGB24 formats.
                var isAlphaNone =
                    (importer != null && importer.alphaSource == TextureImporterAlphaSource.None) ||
                    texture.format == TextureFormat.R8 ||
                    texture.format == TextureFormat.RGB24;
                if (uncompressed.width != texture.width || uncompressed.height != texture.height)
                {
                    UnityEngine.Object.DestroyImmediate(uncompressed);
                    return false;
                }

                try
                {
                    // Levels above the raw cap leave the proof's scope, so
                    // they are never decoded.
                    var mipCount = UnityAlphaFieldEvidence.CapturedLevelCount(
                        hasMips ? uncompressed.mipmapCount : 1, rawMipCap);
                    AlphaTextureData[] levels;

                    // A cutoff below 1f says the material owns a shader
                    // cutoff, and inert bounds reproduce the base exact-255
                    // contract, so both keep the per-level float loop exactly
                    // as before. Only an active policy with a cutoff of 1f
                    // reaches the masked route.
                    var isBaseThresholdRoute = cutoffThreshold < 1f ||
                        (bounds.OpaqueBound == byte.MaxValue &&
                            bounds.NoiseBound == 0);
                    if (isBaseThresholdRoute)
                    {
                        var threshold = Mathf.Clamp01(cutoffThreshold);
                        levels = new AlphaTextureData[mipCount];

                        for (var m = 0; m < mipCount; m++)
                        {
                            var pixels = uncompressed.GetPixels(m);
                            var width = Mathf.Max(1, uncompressed.width >> m);
                            var height = Mathf.Max(1, uncompressed.height >> m);
                            var flags = new byte[pixels.Length];

                            for (var i = 0; i < pixels.Length; i++)
                            {
                                var sample = isAlphaNone && channel == TextureChannel.Alpha
                                    ? 1.0f
                                    : (channel == TextureChannel.Red ? pixels[i].r : pixels[i].a);

                                flags[i] = sample >= threshold ? byte.MaxValue : (byte)0;
                            }

                            levels[m] = new AlphaTextureData(width, height, flags);
                        }
                    }
                    else
                    {
                        // The masked route decodes mip 0 once and lets the
                        // builder derive every level from the plain box
                        // averages, so no Unity downscale touches the
                        // evidence the policy judges.
                        var pixels = uncompressed.GetPixels(0);
                        var decoded = new byte[pixels.Length];

                        for (var i = 0; i < decoded.Length; i++)
                        {
                            var sample = isAlphaNone && channel == TextureChannel.Alpha
                                ? 1.0f
                                : (channel == TextureChannel.Red ? pixels[i].r : pixels[i].a);

                            decoded[i] = SourceImageMaskedChain.DecodeByte(sample);
                        }

                        levels = SourceImageMaskedChain.Build(
                            decoded,
                            uncompressed.width,
                            uncompressed.height,
                            mipCount,
                            bounds);
                    }

                    chain = new AlphaMipChain(levels);
                    return true;
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(uncompressed);
                }
            }
            catch (Exception e) when (IsDecodeReadFailure(e))
            {
                chain = null;
                return false;
            }
        }

        /// <summary>
        /// True when this route decodes the authoring file bytes directly.
        /// ImageConversion.LoadImage decodes PNG and JPG bytes only, so a
        /// TGA source can never decode here; TGA rides the readable-clone
        /// route in UnityStreamingTextureEvidence instead.
        /// </summary>
        internal static bool AdmitsExtension(string extension)
        {
            return extension == ".png";
        }

        /// <summary>
        /// True for the uncompressed 8-bit imported formats whose stored
        /// channel bytes equal the authoring PNG bytes: Alpha8, R8, RGB24,
        /// RGBA32, and ARGB32. A channel that the format does not store
        /// is not read from the PNG: R8 and RGB24 alpha read as exactly
        /// one, and Alpha8 red refuses before this route. For these formats the direct route can
        /// binarize the authoring bytes and still describe the texels
        /// the imported texture stores. Any other format can quantize a
        /// texel across the material cutoff while the authoring byte
        /// stays on the other side, so those imports must ride the
        /// readable-clone route in UnityStreamingTextureEvidence
        /// instead, because that route reproduces the imported
        /// representation.
        /// </summary>
        internal static bool AdmitsImportedFormat(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.Alpha8:
                case TextureFormat.R8:
                case TextureFormat.RGB24:
                case TextureFormat.RGBA32:
                case TextureFormat.ARGB32:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// True for the failures that mean this route cannot read the
        /// authoring image today: the file vanished, shrank, or refuses
        /// access. Every other exception is a defect. A defect propagates
        /// instead of masquerading as unsupported input.
        /// </summary>
        internal static bool IsDecodeReadFailure(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException;
        }
    }
}
