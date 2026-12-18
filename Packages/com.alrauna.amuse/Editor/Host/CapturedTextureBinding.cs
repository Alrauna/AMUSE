using Alrauna.Amuse.Editor.Semantics;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// One texture binding of a merge use as immutable evidence: the
    /// texture identity, its size, mip count, format and sampler
    /// state, and the tiling and offset of the material. An empty
    /// binding has instance id 0, zero sizes, no format and the
    /// default sampler facts. The record holds no live Unity
    /// reference. Spec section 6.6.
    /// </summary>
    internal sealed class CapturedTextureBinding
    {
        internal CapturedTextureBinding(
            int textureInstanceId,
            int width,
            int height,
            int mipCount,
            GraphicsFormat format,
            TextureDimension dimension,
            AtlasSamplerFacts sampler,
            MergeValue scaleOffset)
        {
            TextureInstanceId = textureInstanceId;
            Width = width;
            Height = height;
            MipCount = mipCount;
            Format = format;
            Dimension = dimension;
            Sampler = sampler;
            ScaleOffset = scaleOffset;
        }

        /// <summary>The texture instance id, or 0 when no texture is bound.</summary>
        internal int TextureInstanceId { get; }

        internal int Width { get; }

        internal int Height { get; }

        internal int MipCount { get; }

        internal GraphicsFormat Format { get; }

        /// <summary>The texture dimension, or <c>None</c> when no texture is bound.</summary>
        internal TextureDimension Dimension { get; }

        internal AtlasSamplerFacts Sampler { get; }

        /// <summary>
        /// The tiling in X and Y and the offset in Z and W, as a
        /// vector value.
        /// </summary>
        internal MergeValue ScaleOffset { get; }
    }
}
