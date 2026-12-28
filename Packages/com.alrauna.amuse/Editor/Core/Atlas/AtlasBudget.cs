using System;
using System.Collections.Generic;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    /// <summary>
    /// The byte counts of the atlas budget. Every function is a pure
    /// function of the sizes, the formats, and the mip counts of a
    /// plan. All arithmetic runs in checked 64-bit integers, so an
    /// impossible size throws instead of wrapping around.
    /// <para>
    /// Design section 10 fixes the unit and the size function. The
    /// byte numbers feed the three budget checks of the build pass.
    /// </para>
    /// </summary>
    internal static class AtlasBudget
    {
        /// <summary>
        /// The retained bytes of one group: the sum of the texture
        /// bytes of all its main and companion pages.
        /// </summary>
        internal static long GroupRetainedBytes(
            ITextureFormatQueries formats,
            AtlasGroupPlan plan)
        {
            checked
            {
                long sum = 0;
                foreach (AtlasPagePlanEntry page in plan.Pages)
                {
                    sum += EntryBytes(formats, page);
                }

                foreach (AtlasCompanionPage page in plan.CompanionPages)
                {
                    sum += EntryBytes(formats, page.Entry);
                }

                return sum;
            }
        }

        private static long EntryBytes(
            ITextureFormatQueries formats,
            AtlasPagePlanEntry page)
        {
            return formats.TextureBytes(
                page.Width,
                page.Height,
                page.Format,
                page.MipCount);
        }

        /// <summary>
        /// The source bytes of one group: the texture bytes of every
        /// distinct main and companion source its admitted uses
        /// reference. A source that several uses reference counts once
        /// per group. Sources count as retained, because proof that a
        /// source has no other reference is not available.
        /// </summary>
        internal static long SourceBytes(
            ITextureFormatQueries formats,
            AtlasGroupPlan plan,
            IReadOnlyList<CapturedAtlasUse> uses)
        {
            checked
            {
                var seenSources = new HashSet<int>();
                long sum = 0;
                foreach (int useIndex in plan.AdmittedUseIndices)
                {
                    CapturedAtlasUse use = uses[useIndex];
                    if (seenSources.Add(use.SourceTextureInstanceId))
                    {
                        sum += formats.TextureBytes(
                            use.SourceWidth,
                            use.SourceHeight,
                            use.SourceFormat,
                            use.SourceMipCount);
                    }

                    foreach (var companion in use.Companions)
                    {
                        if (seenSources.Add(companion.SourceTextureInstanceId))
                        {
                            sum += formats.TextureBytes(
                                companion.SourceWidth,
                                companion.SourceHeight,
                                companion.SourceFormat,
                                companion.SourceMipCount);
                        }
                    }
                }

                return sum;
            }
        }

        /// <summary>
        /// The predicted peak bytes of one group. The pass builds one
        /// page at a time in <see cref="BuildOrder"/> and releases the
        /// temporaries of a page before the next page starts. It keeps a
        /// source image between pages only while a later page reuses it.
        /// So the peak of the group is the largest page peak plus the
        /// bytes of the sources carried past that page.
        /// </summary>
        internal static long PredictPeakBytes(
            ITextureFormatQueries formats,
            AtlasGroupPlan plan,
            IReadOnlyList<CapturedAtlasUse> uses,
            int protectedMipLevelCount)
        {
            checked
            {
                var order = BuildOrder(plan);
                long peak = 0;
                for (var index = 0; index < order.Count; index++)
                {
                    peak = Math.Max(peak, PredictOrderedPagePeakBytes(
                        formats,
                        order,
                        index,
                        uses,
                        protectedMipLevelCount));
                }

                return peak;
            }
        }

        /// <summary>
        /// The order in which the pass builds the pages of one group:
        /// each main page, then the companion pages of that main page in
        /// plan order.
        /// </summary>
        internal static IReadOnlyList<AtlasPagePlanEntry> BuildOrder(
            AtlasGroupPlan plan)
        {
            var order = new List<AtlasPagePlanEntry>();
            for (var pageIndex = 0; pageIndex < plan.Pages.Count; pageIndex++)
            {
                order.Add(plan.Pages[pageIndex]);
                foreach (AtlasCompanionPage companion in plan.CompanionPages)
                {
                    if (companion.MainPageIndex == pageIndex)
                    {
                        order.Add(companion.Entry);
                    }
                }
            }

            return order;
        }

        /// <summary>
        /// The predicted peak bytes of the page at <paramref name="index"/>
        /// of the build order: its own page peak plus the held bytes of
        /// every source that an earlier page acquired, a later page
        /// reuses, and this page does not hold. The page ledger uses
        /// this number as its limit.
        /// </summary>
        internal static long PredictOrderedPagePeakBytes(
            ITextureFormatQueries formats,
            IReadOnlyList<AtlasPagePlanEntry> order,
            int index,
            IReadOnlyList<CapturedAtlasUse> uses,
            int protectedMipLevelCount)
        {
            checked
            {
                var total = PredictPagePeakBytes(
                    formats,
                    order[index], uses, protectedMipLevelCount);
                var onPage = SourceIdsOf(order, index, index + 1);
                var earlier = SourceIdsOf(order, 0, index);
                foreach (var id in SourceIdsOf(order, index + 1, order.Count))
                {
                    if (earlier.Contains(id) && !onPage.Contains(id))
                    {
                        var source = FindSource(uses, id);
                        total += formats.TextureBytes(
                            source.Width,
                            source.Height,
                            source.Format,
                            protectedMipLevelCount);
                        total += 4L * source.Width * source.Height;
                    }
                }

                return total;
            }
        }

        /// <summary>
        /// The distinct source ids of the build order pages from
        /// <paramref name="start"/> up to but not including
        /// <paramref name="end"/>.
        /// </summary>
        internal static HashSet<int> SourceIdsOf(
            IReadOnlyList<AtlasPagePlanEntry> order,
            int start,
            int end)
        {
            var ids = new HashSet<int>();
            for (var index = start; index < end; index++)
            {
                foreach (AtlasPlacement placement in order[index].Placements)
                {
                    ids.Add(placement.SourceTextureInstanceId);
                }
            }

            return ids;
        }

        /// <summary>
        /// The predicted peak bytes of one page. The terms follow the
        /// acquisition order of one page build: the RGBA32 compose
        /// buffer with its full mip chain, the page texture bytes, the
        /// raw protected levels and the level 0 Color32 array of every
        /// distinct source on the page, the largest import clone, and
        /// the check decode.
        /// </summary>
        internal static long PredictPagePeakBytes(
            ITextureFormatQueries formats,
            AtlasPagePlanEntry page,
            IReadOnlyList<CapturedAtlasUse> uses,
            int protectedMipLevelCount)
        {
            checked
            {
                GraphicsFormat composeFormat =
                    formats.IsSrgb(page.Format)
                        ? GraphicsFormat.R8G8B8A8_SRGB
                        : GraphicsFormat.R8G8B8A8_UNorm;
                long total = formats.TextureBytes(
                    page.Width,
                    page.Height,
                    composeFormat,
                    page.MipCount);
                total += formats.TextureBytes(
                    page.Width,
                    page.Height,
                    page.Format,
                    page.MipCount);

                var seenSources = new HashSet<int>();
                long largestCloneBytes = 0;
                long largestDecodeBytes = 0;
                long largestPreparation = 0;
                foreach (AtlasPlacement placement in page.Placements)
                {
                    if (!seenSources.Add(placement.SourceTextureInstanceId))
                    {
                        continue;
                    }

                    AtlasSourceShape source =
                        FindSource(uses, placement.SourceTextureInstanceId);
                    var member = uses[placement.UseIndices[0]];
                    if (member.BakedTint && placement.SourceTextureInstanceId == member.PreparedSourceId)
                        largestPreparation = Math.Max(largestPreparation, TintScratch(member, formats, protectedMipLevelCount));
                    foreach (var companion in member.Companions)
                    {
                        if (companion.PreparedSourceId != placement.SourceTextureInstanceId || companion.Image == null) continue;
                        total += ImageScratch(companion.Image, formats, protectedMipLevelCount);
                    }

                    total += formats.TextureBytes(
                        source.Width,
                        source.Height,
                        source.Format,
                        protectedMipLevelCount);
                    total += 4L * source.Width * source.Height;

                    long cloneBytes = formats.TextureBytes(
                        source.Width,
                        source.Height,
                        source.Format,
                        source.MipCount);
                    if (cloneBytes > largestCloneBytes)
                    {
                        largestCloneBytes = cloneBytes;
                    }

                    long decodeBytes = 0;
                    for (int level = 0; level < protectedMipLevelCount; level++)
                    {
                        decodeBytes += 4L
                            * LevelSize(source.Width, level)
                            * LevelSize(source.Height, level);
                    }

                    if (decodeBytes > largestDecodeBytes)
                    {
                        largestDecodeBytes = decodeBytes;
                    }
                }

                total += largestCloneBytes;
                total += 4L * page.Width * page.Height;
                total += largestDecodeBytes;
                total += largestPreparation;

                return total;
            }
        }

        /// <summary>
        /// The shape of one page source. A source can be the member of
        /// one use and a companion of another, and both report the same
        /// texture facts.
        /// </summary>
        // One preparation at a time: input held alongside the prepared image,
        // decoded neighbors, encode/decode scratch and texture upload copies.
        internal static long TintScratch(CapturedAtlasUse use, ITextureFormatQueries formats, int levels) =>
            checked(formats.TextureBytes(use.SourceWidth, use.SourceHeight, use.SourceFormat, levels) +
                32L * use.SourceWidth * use.SourceHeight);

        internal static long ImageScratch(SurfaceImageBinding image, ITextureFormatQueries formats, int levels)
        {
            checked
            {
                long area = Math.Max((long)image.Width * image.Height, (long)image.TargetWidth * image.TargetHeight);
                return formats.TextureBytes(image.Width, image.Height, image.Format, levels + image.MipOffset) +
                    formats.TextureBytes(image.Width, image.Height, image.Format, image.Mips) + 80L * area;
            }
        }

        private static AtlasSourceShape FindSource(
            IReadOnlyList<CapturedAtlasUse> uses,
            int sourceTextureInstanceId)
        {
            foreach (CapturedAtlasUse use in uses)
            {
                if (use.PreparedSourceId == sourceTextureInstanceId)
                {
                    return new AtlasSourceShape(
                        use.SourceWidth,
                        use.SourceHeight,
                        use.SourceFormat,
                        use.SourceMipCount);
                }

                foreach (var companion in use.Companions)
                {
                    if (companion.PreparedSourceId ==
                        sourceTextureInstanceId)
                    {
                        return new AtlasSourceShape(
                            companion.PreparedWidth,
                            companion.PreparedHeight,
                            companion.PreparedFormat,
                            companion.SourceMipCount);
                    }
                }
            }

            throw new InvalidOperationException(
                "No captured use references source texture instance "
                + sourceTextureInstanceId
                + ", so the page plan holds a source the capture"
                + " never saw.");
        }

        private static int LevelSize(int size, int level)
        {
            return Math.Max(1, size >> level);
        }
    }
}
