using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Builds one atlas page from its plan. The build composes level 0
    /// in an RGBA32 texture, lets Unity generate the mip chain,
    /// encodes the page in the plan format, and then overwrites every
    /// protected level with raw blocks copied from the source chains.
    /// A block copy at an aligned origin is exact, so the protected
    /// levels keep the source texels byte for byte.
    /// <para>
    /// The ledger receives every allocation the build holds. The
    /// source images and the page texture stay on the ledger when the
    /// build returns, because the caller holds them. The compose
    /// texture and the level 0 buffer leave the ledger when the build
    /// frees them.
    /// </para>
    /// </summary>
    internal static class AtlasPageBuilder
    {
        internal static Texture2D Build(
            AtlasPagePlanEntry page,
            AtlasSamplerFacts sampler,
            IReadOnlyDictionary<int, AtlasSourceImage> sources,
            int protectedMipLevelCount,
            AtlasByteLedger ledger, bool streaming = true, uint? islandTail = null)
        {
            if (page == null)
            {
                throw new ArgumentNullException(nameof(page));
            }

            if (sources == null)
            {
                throw new ArgumentNullException(nameof(sources));
            }

            if (ledger == null)
            {
                throw new ArgumentNullException(nameof(ledger));
            }

            if (protectedMipLevelCount < 1 ||
                protectedMipLevelCount > page.MipCount)
            {
                throw new InvalidOperationException(
                    "The atlas page build protects " +
                    protectedMipLevelCount + " levels of a page with " +
                    page.MipCount + " levels. The count must sit " +
                    "between one and the page chain length.");
            }

            // Every distinct source of the page stays held for the
            // whole build and the check that follows it.
            var seenSources = new HashSet<int>();
            foreach (AtlasPlacement placement in page.Placements)
            {
                if (seenSources.Add(placement.SourceTextureInstanceId))
                {
                    ledger.Add(
                        SourceOf(sources, placement)
                            .HeldBytes);
                }
            }

            var srgb = GraphicsFormatUtility.IsSRGBFormat(page.Format);
            var composeFormat = srgb
                ? GraphicsFormat.R8G8B8A8_SRGB
                : GraphicsFormat.R8G8B8A8_UNorm;
            var composeBytes = UnityTextureFormats.Instance.TextureBytes(
                page.Width, page.Height, composeFormat, page.MipCount);
            var pageBytes = UnityTextureFormats.Instance.TextureBytes(
                page.Width, page.Height, page.Format, page.MipCount);
            var bufferBytes = 4L * page.Width * page.Height;

            // The compose texture starts as RGBA32, so a linear source
            // stays linear and an sRGB source stays sRGB.
            var pageTexture = new Texture2D(
                page.Width,
                page.Height,
                TextureFormat.RGBA32,
                page.MipCount,
                !srgb);
            try
            {
                // The adds sit inside the try, so a ledger that
                // throws cannot leak the texture this method created.
                ledger.Add(composeBytes);
                ledger.Add(bufferBytes);
                Compose(pageTexture, page, sources);
                ledger.Release(bufferBytes);
                pageTexture.Apply(true, false);

                var format = GraphicsFormatUtility.GetTextureFormat(page.Format);
                if (GraphicsFormatUtility.IsCompressedFormat(page.Format) &&
                    (!Mathf.IsPowerOfTwo(page.Width) || !Mathf.IsPowerOfTwo(page.Height)))
                {
                    var rgba = pageTexture;
                    pageTexture = new Texture2D(page.Width, page.Height, format, page.MipCount, !srgb);
                    try
                    {
                        ledger.Add(pageBytes);
                        EncodeMipTail(rgba, pageTexture, protectedMipLevelCount, srgb, ledger);
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(rgba);
                    }
                }
                else
                {
                    EditorUtility.CompressTexture(pageTexture, format, TextureCompressionQuality.Normal);
                    ledger.Add(pageBytes);
                }
                ledger.Release(composeBytes);
                if (pageTexture.graphicsFormat != page.Format)
                {
                    throw new InvalidOperationException(
                        "The encoded page landed on format " +
                        pageTexture.graphicsFormat + " while the plan " +
                        "names " + page.Format + ". The encoder and the " +
                        "plan disagree.");
                }

                if (pageTexture.width != page.Width ||
                    pageTexture.height != page.Height ||
                    pageTexture.mipmapCount != page.MipCount)
                {
                    throw new InvalidOperationException(
                        "The encoded page landed on size " +
                        pageTexture.width + " by " + pageTexture.height +
                        " with " + pageTexture.mipmapCount + " levels " +
                        "while the plan names " + page.Width + " by " +
                        page.Height + " with " + page.MipCount +
                        " levels. The encoder and the plan disagree.");
                }

                // Protected levels always come from the original source blocks.
                OverwriteProtectedLevels(
                    pageTexture, page, sources, protectedMipLevelCount);
                if (islandTail.HasValue)
                    for (int m = protectedMipLevelCount; m < page.MipCount; m++)
                        pageTexture.GetPixelData<uint>(m).AsSpan().Fill(islandTail.Value);
                pageTexture.Apply(false, false);

                pageTexture.filterMode = sampler.Filter;
                pageTexture.wrapModeU = sampler.WrapU;
                pageTexture.wrapModeV = sampler.WrapV;
                pageTexture.anisoLevel = sampler.AnisoLevel;
                pageTexture.mipMapBias = sampler.MipBias;

                // A generated texture starts with streaming off. The
                // serialized flag is the only way on for a texture
                // without an importer.
                using (var serialized = new SerializedObject(pageTexture))
                {
                    serialized.FindProperty("m_StreamingMipmaps")
                        .boolValue = streaming;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }

                return pageTexture;
            }
            catch
            {
                // The pass ends the ledger on a throw, so the balance
                // it leaves behind does not matter here. The texture
                // this method created must still go away.
                UnityEngine.Object.DestroyImmediate(pageTexture);
                throw;
            }
        }

        // Unity's whole-chain encoder can shift rows at partial BC blocks on
        // non-power-of-two pages. Encode each generated level in isolation.
        // Only the scratch texture is padded. Its blocks fit the real mip exactly.
        private static void EncodeMipTail(Texture2D rgba, Texture2D page, int firstMip,
            bool srgb, AtlasByteLedger ledger)
        {
            for (int mip = firstMip; mip < page.mipmapCount; mip++)
            {
                int width = Math.Max(1, page.width >> mip);
                int height = Math.Max(1, page.height >> mip);
                int stride = (width + 3) & ~3;
                int rows = (height + 3) & ~3;
                // One scratch level fits the released level-zero buffer allowance.
                long bytes = 4L * stride * rows;
                ledger.Add(bytes);
                var scratch = new Texture2D(stride, rows, TextureFormat.RGBA32, false, !srgb);
                try
                {
                    var source = rgba.GetPixelData<Color32>(mip).AsSpan();
                    var target = scratch.GetPixelData<Color32>(0).AsSpan();
                    for (int y = 0; y < rows; y++)
                    {
                        var row = source.Slice(Math.Min(y, height - 1) * width, width);
                        var destination = target.Slice(y * stride, stride);
                        row.CopyTo(destination);
                        destination.Slice(width).Fill(row[width - 1]);
                    }
                    scratch.Apply(false);
                    EditorUtility.CompressTexture(scratch, page.format, TextureCompressionQuality.Normal);
                    if (scratch.graphicsFormat != page.graphicsFormat)
                        throw new InvalidOperationException("The atlas mip encoder changed the page format.");
                    scratch.GetPixelData<byte>(0).CopyTo(page.GetPixelData<byte>(mip));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(scratch);
                    ledger.Release(bytes);
                }
            }
        }

        /// <summary>
        /// Maps one coordinate onto the source under a wrap mode.
        /// Repeat uses the positive modulo of the source size. Clamp
        /// pins the coordinate to the edge texel.
        /// </summary>
        internal static int MapCoordinate(
            int value,
            int size,
            UnityEngine.TextureWrapMode wrap)
        {
            switch (wrap)
            {
                case UnityEngine.TextureWrapMode.Repeat:
                    return PositiveMod(value, size);
                case UnityEngine.TextureWrapMode.Clamp:
                    return Math.Min(Math.Max(value, 0), size - 1);
                default:
                    throw new InvalidOperationException(
                        "The atlas route admits only Repeat and Clamp " +
                        "wrap modes. The wrap mode " + wrap + " reached " +
                        "the page build.");
            }
        }

        /// <summary>The modulo that stays zero or positive.</summary>
        internal static int PositiveMod(int value, int modulus)
        {
            var result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private static AtlasSourceImage SourceOf(
            IReadOnlyDictionary<int, AtlasSourceImage> sources,
            AtlasPlacement placement)
        {
            if (!sources.TryGetValue(
                    placement.SourceTextureInstanceId, out var source))
            {
                throw new InvalidOperationException(
                    "The page plan names source texture instance " +
                    placement.SourceTextureInstanceId + ", but the " +
                    "acquired sources hold no image for it.");
            }

            return source;
        }

        /// <summary>
        /// Fills the page level 0 buffer from the acquired level 0
        /// texels. The border of a placement reads through the wrap
        /// rule of its sampler. Everything outside a placement stays
        /// black.
        /// </summary>
        private static void Compose(Texture2D target,
            AtlasPagePlanEntry page,
            IReadOnlyDictionary<int, AtlasSourceImage> sources)
        {
            var buffer = new Color32[page.Width * page.Height];
            foreach (AtlasPlacement placement in page.Placements)
            {
                AtlasSourceImage source = SourceOf(sources, placement);
                for (var y = 0; y < placement.Height; y++)
                {
                    var sourceY = MapCoordinate(
                        placement.SourceY + y,
                        source.Height,
                        placement.Sampler.WrapV);
                    var rowStart =
                        (placement.PageY + y) * page.Width +
                        placement.PageX;
                    CopyWrappedRow(
                        source.Level0,
                        source.Width,
                        sourceY,
                        placement.Sampler.WrapU,
                        buffer,
                        rowStart,
                        placement.SourceX,
                        placement.Width);
                }
            }
            target.SetPixels32(buffer, 0);
        }

        /// <summary>
        /// Copies one source row into the page buffer under the wrap
        /// rule. Clamp fills the outside zones with the edge texels and
        /// copies the inside in one run. Repeat walks the source period.
        /// </summary>
        private static void CopyWrappedRow(
            Color32[] level0,
            int sourceWidth,
            int sourceY,
            UnityEngine.TextureWrapMode wrapU,
            Color32[] buffer,
            int destination,
            int sourceX,
            int count)
        {
            var rowOffset = sourceY * sourceWidth;
            if (wrapU == UnityEngine.TextureWrapMode.Clamp)
            {
                var insideDestination = Math.Max(0, -sourceX);
                var insideSource = Math.Max(0, sourceX);
                var insideCount = Math.Min(
                    sourceWidth - insideSource,
                    count - insideDestination);
                if (insideCount > 0)
                {
                    Array.Copy(
                        level0,
                        rowOffset + insideSource,
                        buffer,
                        destination + insideDestination,
                        insideCount);
                }

                var leftEdge = level0[rowOffset];
                for (var i = 0; i < insideDestination; i++)
                {
                    buffer[destination + i] = leftEdge;
                }

                var rightEdge = level0[rowOffset + sourceWidth - 1];
                for (var i = insideDestination + insideCount;
                    i < count;
                    i++)
                {
                    buffer[destination + i] = rightEdge;
                }

                return;
            }

            if (wrapU != UnityEngine.TextureWrapMode.Repeat)
            {
                throw new InvalidOperationException(
                    "The atlas route admits only Repeat and Clamp wrap " +
                    "modes. The wrap mode " + wrapU + " reached the " +
                    "page compose.");
            }

            var x = sourceX;
            var written = 0;
            while (written < count)
            {
                var start = PositiveMod(x, sourceWidth);
                var take = Math.Min(
                    count - written, sourceWidth - start);
                Array.Copy(
                    level0,
                    rowOffset + start,
                    buffer,
                    destination + written,
                    take);
                x += take;
                written += take;
            }
        }

        /// <summary>
        /// Overwrites each protected level with the source blocks. A
        /// block wholly inside the source copies the source block
        /// bytes. A Repeat block maps to the wrapped source block. A
        /// Clamp block outside the image keeps the edge block endpoints
        /// and repeats the edge row or column indices, which stays
        /// exact on BC1, BC3, BC4, and BC5.
        /// </summary>
        private static void OverwriteProtectedLevels(
            Texture2D pageTexture,
            AtlasPagePlanEntry page,
            IReadOnlyDictionary<int, AtlasSourceImage> sources,
            int protectedMipLevelCount)
        {
            for (var level = 0; level < protectedMipLevelCount; level++)
            {
                var levelWidth = Math.Max(1, page.Width >> level);
                var levelHeight = Math.Max(1, page.Height >> level);
                var data = pageTexture.GetPixelData<byte>(level).ToArray();
                foreach (AtlasPlacement placement in page.Placements)
                {
                    CopyPlacementLevel(
                        data,
                        levelWidth,
                        SourceOf(sources, placement),
                        placement,
                        level);
                }

                pageTexture.SetPixelData(data, level);
            }
        }

        private static void CopyPlacementLevel(
            byte[] pageData,
            int pageWidth,
            AtlasSourceImage source,
            AtlasPlacement placement,
            int level)
        {
            if (source.RawLevels.Count <= level)
            {
                throw new InvalidOperationException(
                    "The page build protects level " + level + " of " +
                    "source texture instance " +
                    placement.SourceTextureInstanceId + ", but its " +
                    "acquired image holds " + source.RawLevels.Count +
                    " levels.");
            }

            var sourceWidth = source.LevelWidth(level);
            var sourceHeight = source.LevelHeight(level);
            var sourceX = placement.SourceX >> level;
            var sourceY = placement.SourceY >> level;
            var pageX = placement.PageX >> level;
            var pageY = placement.PageY >> level;
            var regionWidth = placement.Width >> level;
            var regionHeight = placement.Height >> level;
            byte[] sourceLevel = source.RawLevels[level];

            if (GraphicsFormatUtility.IsCompressedFormat(source.Format))
            {
                CopyCompressedLevel(
                    pageData,
                    pageWidth,
                    sourceLevel,
                    source,
                    placement,
                    sourceWidth,
                    sourceHeight,
                    sourceX,
                    sourceY,
                    pageX,
                    pageY,
                    regionWidth,
                    regionHeight);
                return;
            }

            var format = GraphicsFormatUtility.GetTextureFormat(
                source.Format);
            var bytesPerTexel = format == TextureFormat.RGB24 ? 3 : 4;
            for (var y = 0; y < regionHeight; y++)
            {
                var insideY = MapCoordinate(
                    sourceY + y, sourceHeight, placement.Sampler.WrapV);
                for (var x = 0; x < regionWidth; x++)
                {
                    var insideX = MapCoordinate(
                        sourceX + x, sourceWidth, placement.Sampler.WrapU);
                    Buffer.BlockCopy(
                        sourceLevel,
                        (insideY * sourceWidth + insideX) * bytesPerTexel,
                        pageData,
                        ((pageY + y) * pageWidth + pageX + x) *
                            bytesPerTexel,
                        bytesPerTexel);
                }
            }
        }

        /// <summary>
        /// The column or row plan of one block axis. Keep reads the
        /// block as it is. Zero reads column or row zero of the edge
        /// block. Three reads column or row three.
        /// </summary>
        private enum BlockAxisMap
        {
            Keep = 0,
            Zero = 1,
            Three = 2,
        }

        private static int MapIndex(
            BlockAxisMap map,
            int index)
        {
            switch (map)
            {
                case BlockAxisMap.Zero:
                    return 0;
                case BlockAxisMap.Three:
                    return 3;
                default:
                    return index;
            }
        }

        /// <summary>
        /// Resolves one block axis of a placement block. The result
        /// names the source block and how the indices inside the block
        /// repeat the edge.
        /// </summary>
        private static void ResolveBlockAxis(
            int baseCoordinate,
            int sourceSize,
            UnityEngine.TextureWrapMode wrap,
            out int blockIndex,
            out BlockAxisMap map)
        {
            if (wrap == UnityEngine.TextureWrapMode.Repeat)
            {
                blockIndex = PositiveMod(baseCoordinate / 4, sourceSize / 4);
                map = BlockAxisMap.Keep;
                return;
            }

            if (wrap != UnityEngine.TextureWrapMode.Clamp)
            {
                throw new InvalidOperationException(
                    "The atlas route admits only Repeat and Clamp wrap " +
                    "modes. The wrap mode " + wrap + " reached the " +
                    "protected level copy.");
            }

            // The grid keeps every block origin and the source size on
            // whole blocks, so a block is either wholly inside or
            // wholly outside on this axis.
            if (baseCoordinate < 0)
            {
                blockIndex = 0;
                map = BlockAxisMap.Zero;
                return;
            }

            if (baseCoordinate < sourceSize)
            {
                blockIndex = baseCoordinate / 4;
                map = BlockAxisMap.Keep;
                return;
            }

            blockIndex = sourceSize / 4 - 1;
            map = BlockAxisMap.Three;
        }

        private static void CopyCompressedLevel(
            byte[] pageData,
            int pageWidth,
            byte[] sourceLevel,
            AtlasSourceImage source,
            AtlasPlacement placement,
            int sourceWidth,
            int sourceHeight,
            int sourceX,
            int sourceY,
            int pageX,
            int pageY,
            int regionWidth,
            int regionHeight)
        {
            var bytesPerBlock =
                (int)GraphicsFormatUtility.GetBlockSize(source.Format);
            var pageBlocksX = (pageWidth + 3) / 4;
            var textureFormat = GraphicsFormatUtility.GetTextureFormat(
                source.Format);
            var layout = BlockLayoutOf(textureFormat);
            var blockIsBc7 = textureFormat == TextureFormat.BC7;
            var firstPageBlockX = pageX / 4;
            var firstPageBlockY = pageY / 4;

            for (var blockY = 0; blockY < regionHeight / 4; blockY++)
            {
                for (var blockX = 0; blockX < regionWidth / 4; blockX++)
                {
                    ResolveBlockAxis(
                        sourceX + 4 * blockX,
                        sourceWidth,
                        placement.Sampler.WrapU,
                        out var sourceBlockX,
                        out var mapX);
                    ResolveBlockAxis(
                        sourceY + 4 * blockY,
                        sourceHeight,
                        placement.Sampler.WrapV,
                        out var sourceBlockY,
                        out var mapY);

                    var pageOffset =
                        ((firstPageBlockY + blockY) * pageBlocksX +
                            firstPageBlockX + blockX) * bytesPerBlock;
                    var sourceBlockOffset =
                        (sourceBlockY * (sourceWidth / 4) + sourceBlockX) *
                        bytesPerBlock;
                    var inside = mapX == BlockAxisMap.Keep &&
                        mapY == BlockAxisMap.Keep;
                    if (inside)
                    {
                        Buffer.BlockCopy(
                            sourceLevel,
                            sourceBlockOffset,
                            pageData,
                            pageOffset,
                            bytesPerBlock);
                        continue;
                    }

                    if (blockIsBc7)
                    {
                        throw new InvalidOperationException(
                            "A BC7 placement asked for a Clamp border " +
                            "outside the source image. BC7 partitions make " +
                            "an index repeat inexact, so the planner " +
                            "refuses this case before the build.");
                    }

                    CopyRemappedBlock(
                        sourceLevel,
                        sourceBlockOffset,
                        pageData,
                        pageOffset,
                        bytesPerBlock,
                        layout,
                        mapX,
                        mapY);
                }
            }
        }

        /// <summary>
        /// The index planes of one remappable block format. BC1 holds
        /// one plane of 2-bit color indices. BC3 holds a plane of 3-bit
        /// alpha indices, then a BC1 color half. BC4 holds one plane of
        /// 3-bit indices. BC5 holds two BC4 halves.
        /// </summary>
        private enum BlockLayout
        {
            Bc1 = 0,
            Bc3 = 1,
            Bc4 = 2,
            Bc5 = 3,
        }

        private static BlockLayout BlockLayoutOf(TextureFormat format)
        {
            switch (format)
            {
                case TextureFormat.DXT5:
                    return BlockLayout.Bc3;
                case TextureFormat.BC4:
                    return BlockLayout.Bc4;
                case TextureFormat.BC5:
                    return BlockLayout.Bc5;
                default:
                    return BlockLayout.Bc1;
            }
        }

        /// <summary>
        /// Builds one border block from the edge source block. The
        /// endpoints stay. Every index reads the index of the edge row
        /// or column, so the block decodes to the edge texels.
        /// </summary>
        private static void CopyRemappedBlock(
            byte[] sourceLevel,
            int sourceBlockOffset,
            byte[] pageData,
            int pageOffset,
            int bytesPerBlock,
            BlockLayout layout,
            BlockAxisMap mapX,
            BlockAxisMap mapY)
        {
            // The endpoints ride over unchanged, and the index bits
            // are rebuilt below.
            Buffer.BlockCopy(
                sourceLevel,
                sourceBlockOffset,
                pageData,
                pageOffset,
                bytesPerBlock);

            switch (layout)
            {
                case BlockLayout.Bc1:
                    RemapTwoBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 0, mapX, mapY);
                    return;
                case BlockLayout.Bc3:
                    RemapThreeBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 0, mapX, mapY);
                    RemapTwoBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 8, mapX, mapY);
                    return;
                case BlockLayout.Bc4:
                    RemapThreeBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 0, mapX, mapY);
                    return;
                case BlockLayout.Bc5:
                    RemapThreeBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 0, mapX, mapY);
                    RemapThreeBitIndexPlane(
                        sourceLevel, sourceBlockOffset, pageData,
                        pageOffset, 8, mapX, mapY);
                    return;
                default:
                    throw new ArgumentOutOfRangeException(nameof(layout));
            }
        }

        /// <summary>
        /// Remaps the 2-bit indices of one BC1 color half. The half
        /// starts at <paramref name="halfOffset"/> and holds its
        /// indices in bytes four to seven.
        /// </summary>
        private static void RemapTwoBitIndexPlane(
            byte[] sourceLevel,
            int sourceBlockOffset,
            byte[] pageData,
            int pageOffset,
            int halfOffset,
            BlockAxisMap mapX,
            BlockAxisMap mapY)
        {
            ulong indices = ReadBits(
                sourceLevel, sourceBlockOffset + halfOffset + 4, 32);
            WriteBits(
                RemapIndices(indices, 2, mapX, mapY),
                pageData,
                pageOffset + halfOffset + 4,
                32);
        }

        /// <summary>
        /// Remaps the 3-bit indices of one BC4 style half: two endpoint
        /// bytes, then 48 index bits. BC3 alpha, BC4, and each BC5
        /// channel use this layout.
        /// </summary>
        private static void RemapThreeBitIndexPlane(
            byte[] sourceLevel,
            int sourceBlockOffset,
            byte[] pageData,
            int pageOffset,
            int halfOffset,
            BlockAxisMap mapX,
            BlockAxisMap mapY)
        {
            ulong indices = ReadBits(
                sourceLevel, sourceBlockOffset + halfOffset + 2, 48);
            WriteBits(
                RemapIndices(indices, 3, mapX, mapY),
                pageData,
                pageOffset + halfOffset + 2,
                48);
        }

        private static ulong RemapIndices(
            ulong indices,
            int bitsPerIndex,
            BlockAxisMap mapX,
            BlockAxisMap mapY)
        {
            var mask = (1UL << bitsPerIndex) - 1;
            ulong remapped = 0;
            for (var row = 0; row < 4; row++)
            {
                var sourceRow = MapIndex(mapY, row);
                for (var column = 0; column < 4; column++)
                {
                    var sourceColumn = MapIndex(mapX, column);
                    var oldPosition = 4 * sourceRow + sourceColumn;
                    var newPosition = 4 * row + column;
                    remapped |=
                        ((indices >> (bitsPerIndex * oldPosition)) & mask) <<
                        (bitsPerIndex * newPosition);
                }
            }

            return remapped;
        }

        /// <summary>
        /// Reads a run of bits from a byte array. The bit at position
        /// zero is the lowest bit of the first byte.
        /// </summary>
        private static ulong ReadBits(
            byte[] data,
            int offset,
            int count)
        {
            ulong value = 0;
            for (var i = 0; i < count; i++)
            {
                var bit = (data[offset + (i >> 3)] >> (i & 7)) & 1;
                value |= (ulong)bit << i;
            }

            return value;
        }

        private static void WriteBits(
            ulong value,
            byte[] data,
            int offset,
            int count)
        {
            for (var i = 0; i < count; i++)
            {
                var bit = (int)((value >> i) & 1);
                var index = offset + (i >> 3);
                data[index] = (byte)(
                    (data[index] & ~(1 << (i & 7))) | (bit << (i & 7)));
            }
        }
    }
}
