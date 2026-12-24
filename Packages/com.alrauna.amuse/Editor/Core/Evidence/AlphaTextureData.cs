using System;
using System.Collections.Generic;

namespace Alrauna.Amuse.Editor.Core.Evidence
{
    internal sealed class AlphaTextureData
    {
        private readonly byte[] _alpha8;

        /// <summary>
        /// The stored value for an erased texel: noise under the user's
        /// gate. Capture writes only 255, 0, and this flag, so a fixture
        /// that stores 1 by hand must not expect erasure unless the
        /// classifier runs with an active density policy.
        /// </summary>
        internal const byte ErasedFlag = 1;

        internal int Width { get; }
        internal int Height { get; }
        internal bool IsFullyOpaque { get; private set; }
        internal bool IsFullyNonOpaque { get; private set; }

        internal AlphaTextureData(
            int width,
            int height,
            IReadOnlyList<byte> alpha8BottomToTop)
        {
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width));
            }
            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height));
            }
            if (alpha8BottomToTop == null)
            {
                throw new ArgumentNullException(nameof(alpha8BottomToTop));
            }
            if ((long)width * height != alpha8BottomToTop.Count)
            {
                throw new ArgumentException(
                    "Alpha data length must equal width times height.",
                    nameof(alpha8BottomToTop));
            }

            Width = width;
            Height = height;
            _alpha8 = new byte[alpha8BottomToTop.Count];
            IsFullyOpaque = true;
            IsFullyNonOpaque = true;
            for (var index = 0; index < _alpha8.Length; index++)
            {
                var alpha = alpha8BottomToTop[index];
                _alpha8[index] = alpha;
                if (alpha != byte.MaxValue)
                {
                    IsFullyOpaque = false;
                }
                else
                {
                    IsFullyNonOpaque = false;
                }
            }
        }

        internal byte GetAlpha(int x, int y)
        {
            if (x < 0 || x >= Width)
            {
                throw new ArgumentOutOfRangeException(nameof(x));
            }
            if (y < 0 || y >= Height)
            {
                throw new ArgumentOutOfRangeException(nameof(y));
            }

            return _alpha8[y * Width + x];
        }
    }
}
