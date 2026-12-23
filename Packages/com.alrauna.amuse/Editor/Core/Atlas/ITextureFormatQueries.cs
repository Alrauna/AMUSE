using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    /// <summary>Format facts for planning, independent of any live texture.</summary>
    internal interface ITextureFormatQueries
    {
        bool IsCompressed(GraphicsFormat format);

        bool IsSrgb(GraphicsFormat format);

        long TextureBytes(int width, int height, GraphicsFormat format, int mipCount);
    }
}
