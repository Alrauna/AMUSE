using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Builds the texture array of a generated merge material: layer
    /// k holds the texture of material ID k. Every layer is an exact
    /// copy of its source, level by level, read through the atlas
    /// source read path (<see cref="AtlasPass.AcquireSource"/>), so the
    /// array holds the effective imported texels of every mip. Spec
    /// section 6.6.
    /// <para>
    /// The array copies the format, the size, the mip count and the
    /// sampler state of its layers, which the planner proved equal. It
    /// keeps no CPU copy, as an atlas page does, so the build carries
    /// the GPU texture only.
    /// </para>
    /// <para>
    /// VRChat SDK check (read on 2026-12-16 in
    /// <c>com.vrchat.avatars/Editor/VRCSDK/SDK3A/VRCSdkControlPanelAvatarBuilder.cs</c>):
    /// the avatar validation reads textures only through their
    /// <c>TextureImporter</c>. <c>VerifyAvatarMipMapStreaming</c>
    /// flags a mipmapped texture whose importer has streaming mip maps
    /// off, and the size and mip filter checks also go through
    /// importers. A runtime-created array has no importer, so every
    /// check skips it, as it skips an atlas page. No SDK source or
    /// assembly names <c>Texture2DArray</c>, so no rule refuses one.
    /// An atlas page turns its serialized <c>m_StreamingMipmaps</c> flag
    /// on. A <c>Texture2DArray</c> serializes no such flag (probed on
    /// 6000.0.67f1), because Unity streams the mips of 2D textures
    /// only, so the array has nothing to turn on.
    /// </para>
    /// </summary>
    internal static class MergeTextureArrayBuilder
    {
        /// <summary>
        /// The atlas source read path could not read a layer. The
        /// caller refuses the whole group with
        /// <c>SourceAcquisitionFailed</c>.
        /// </summary>
        internal sealed class SourceUnreadableException : Exception
        {
            internal SourceUnreadableException(Texture2D texture)
                : base("AMUSE could not read the source texture '" +
                       (texture == null ? "missing" : texture.name) +
                       "' of a merge texture array.")
            {
                Texture = texture;
            }

            /// <summary>The texture that could not be read.</summary>
            internal Texture2D Texture { get; }
        }

        /// <summary>
        /// The array of <paramref name="layers"/>, one layer each, in
        /// list order. Every level of every layer is copied, which
        /// covers the <paramref name="protectedMipLevelCount"/> levels
        /// the atlas route keeps exact. Layers of different shapes or
        /// samplers, or a protected count beyond the chain, are a
        /// programming error. A layer the read path cannot read throws
        /// <see cref="SourceUnreadableException"/>. The caller owns the
        /// array.
        /// </summary>
        internal static Texture2DArray Build(
            IReadOnlyList<Texture2D> layers,
            int protectedMipLevelCount)
        {
            if (layers == null)
            {
                throw new ArgumentNullException(nameof(layers));
            }

            if (layers.Count == 0)
            {
                throw new ArgumentException(
                    "A texture array needs at least one layer.",
                    nameof(layers));
            }

            var first = layers[0] ??
                throw new ArgumentNullException(nameof(layers));
            foreach (var layer in layers)
            {
                if (layer == null)
                {
                    throw new ArgumentNullException(nameof(layers));
                }

                if (layer.width != first.width ||
                    layer.height != first.height ||
                    layer.mipmapCount != first.mipmapCount ||
                    layer.graphicsFormat != first.graphicsFormat ||
                    layer.filterMode != first.filterMode ||
                    layer.wrapModeU != first.wrapModeU ||
                    layer.wrapModeV != first.wrapModeV ||
                    layer.anisoLevel != first.anisoLevel ||
                    !layer.mipMapBias.Equals(first.mipMapBias))
                {
                    throw new ArgumentException(
                        "Every layer of a merge texture array has the size," +
                        " mip count, format and sampler state of the first.",
                        nameof(layers));
                }
            }

            var mipCount = first.mipmapCount;
            if (protectedMipLevelCount < 1 || protectedMipLevelCount > mipCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(protectedMipLevelCount),
                    protectedMipLevelCount,
                    "The protected level count must sit between one and the" +
                    " mip count of the layers.");
            }

            // Each distinct source is read once, with every level.
            var images = new Dictionary<int, AtlasSourceImage>();
            foreach (var layer in layers)
            {
                var id = layer.GetInstanceID();
                if (images.ContainsKey(id))
                {
                    continue;
                }

                if (!AtlasPass.AcquireSource(layer, mipCount, out var image))
                {
                    throw new SourceUnreadableException(layer);
                }

                if (image.Format != first.graphicsFormat ||
                    image.Width != first.width ||
                    image.Height != first.height ||
                    image.RawLevels.Count != mipCount)
                {
                    throw new InvalidOperationException(
                        "The source read path returned another shape than" +
                        " the layer holds.");
                }

                images.Add(id, image);
            }

            var array = new Texture2DArray(
                first.width,
                first.height,
                layers.Count,
                first.graphicsFormat,
                mipCount > 1
                    ? TextureCreationFlags.MipChain
                    : TextureCreationFlags.None,
                mipCount)
            {
                name = "AMUSE merge array",
                filterMode = first.filterMode,
                wrapModeU = first.wrapModeU,
                wrapModeV = first.wrapModeV,
                anisoLevel = first.anisoLevel,
                mipMapBias = first.mipMapBias,
            };
            try
            {
                if (array.mipmapCount != mipCount)
                {
                    throw new InvalidOperationException(
                        "The texture array holds " + array.mipmapCount +
                        " levels while its layers hold " + mipCount + ".");
                }

                for (var element = 0; element < layers.Count; element++)
                {
                    var image = images[layers[element].GetInstanceID()];
                    for (var level = 0; level < mipCount; level++)
                    {
                        array.SetPixelData(image.RawLevels[level], level, element);
                    }
                }

                array.Apply(false, true);
                return array;
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(array);
                throw;
            }
        }
    }
}
