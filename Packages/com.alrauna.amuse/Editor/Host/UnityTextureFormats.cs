using Alrauna.Amuse.Editor.Core.Atlas;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class UnityTextureFormats : ITextureFormatQueries
    {
        internal static readonly ITextureFormatQueries Instance = new UnityTextureFormats();

        private UnityTextureFormats() { }

        public bool IsCompressed(GraphicsFormat format) =>
            GraphicsFormatUtility.IsCompressedFormat(format);

        public bool IsSrgb(GraphicsFormat format) =>
            GraphicsFormatUtility.IsSRGBFormat(format);

        public long TextureBytes(int width, int height, GraphicsFormat format, int mipCount) =>
            GraphicsFormatUtility.ComputeMipChainSize(width, height, format, mipCount);
    }
}
