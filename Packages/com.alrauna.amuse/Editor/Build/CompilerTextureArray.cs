using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Editor.Host;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class CompilerTextureArray
    {
        internal static Texture2D[] Sources(ParameterOffer offer, SurfaceImageRole role, IReadOnlyList<MergeUseOutcome> slots)
        {
            if (!SystemInfo.supports2DArrayTextures || offer.PageIndex >= 0 || offer.Animation != null ||
                role is not (SurfaceImageRole.MatCapBlend or SurfaceImageRole.MatcapMask or
                    SurfaceImageRole.EmissionBlend or SurfaceImageRole.EmissionMask)) return null;
            var samples = offer.Program.Samples[role];
            if (samples.Count < 2 || samples.Count > SystemInfo.maxTextureArraySlices) return null;
            var result = new Texture2D[samples.Count];
            SurfaceImageBinding first = null;
            for (int i = 0; i < result.Length; i++)
            {
                int part = samples[i];
                int order = offer.Orders[part];
                var b = offer.Images.Bindings.Single(x => x.Order == order && x.Role == role);
                first ??= b;
                if (!b.CanRoute || !first.Sampler.Equals(b.Sampler) || first.Format != b.Format || first.Mips != b.Mips ||
                    first.Owner != b.Owner || first.Width != b.Width || first.Height != b.Height || first.Streaming != b.Streaming ||
                    !first.Transform.Equals(b.Transform) || !offer.Program.Inverses[part].Equals(offer.Program.Inverses[0])) return null;
                var source = slots[order].Material.GetTexture(b.Property) as Texture2D;
                if (!source || source.GetInstanceID() != b.SourceId || source.activeMipmapLimit != 0 ||
                    source.ignoreMipmapLimit || !string.IsNullOrEmpty(source.mipmapLimitGroup)) return null;
                result[i] = source;
            }
            return result;
        }

        internal static StreamingImpact Impact(IReadOnlyList<Texture2D> sources, bool array)
        {
            if (sources.Any(t => !t || t.activeMipmapLimit != 0)) return StreamingImpact.Unknown;
            if (!sources.Any(t => t.streamingMipmaps)) return StreamingImpact.Preserved;
            if (array) return StreamingImpact.Lost;
            if (sources.Any(t => !t.streamingMipmaps || t.streamingMipmapsPriority != 0)) return StreamingImpact.Unknown;
            return sources.Distinct().Skip(1).Any() ? StreamingImpact.Coupled : StreamingImpact.Preserved;
        }

        internal static Texture2DArray Build(Texture2D[] sources)
        {
            var first = sources[0];
            long bytes = checked(AvatarFootprint.FullChainBytes(first) * sources.Length);
            if (bytes <= 0 || bytes > AtlasBudgetLimits.Provider().AvatarRetainedBytes ||
                bytes * 3 > AtlasBudgetLimits.Provider().PeakTemporaryBytes) return null;
            Texture2DArray array = null;
            try
            {
                array = new Texture2DArray(first.width,first.height,sources.Length,first.format,first.mipmapCount,!first.isDataSRGB)
                {
                    filterMode = first.filterMode, wrapModeU = first.wrapModeU, wrapModeV = first.wrapModeV,
                    anisoLevel = first.anisoLevel, mipMapBias = first.mipMapBias
                };
                if (array.graphicsFormat != first.graphicsFormat || array.mipmapCount != first.mipmapCount) return null;
                for (int layer = 0; layer < sources.Length; layer++)
                {
                    var source = sources[layer];
                    if (source.width != first.width || source.height != first.height || source.mipmapCount != first.mipmapCount ||
                        source.graphicsFormat != first.graphicsFormat || source.filterMode != first.filterMode ||
                        source.wrapModeU != first.wrapModeU || source.wrapModeV != first.wrapModeV ||
                        source.anisoLevel != first.anisoLevel || source.mipMapBias != first.mipMapBias ||
                        !AtlasPass.AcquireThroughStreamingEvidence(source,first.mipmapCount,out var image)) return null;
                    for (int m = 0; m < first.mipmapCount; m++)
                    {
                        array.SetPixelData(image.RawLevels[m],m,layer,0);
                        if (!array.GetPixelData<byte>(m,layer).AsReadOnlySpan().SequenceEqual(image.RawLevels[m]))
                            throw new InvalidOperationException("A texture array slice changed during upload.");
                    }
                }
                array.Apply(false,false);
                var result = array;
                array = null;
                return result;
            }
            finally { if (array) UnityEngine.Object.DestroyImmediate(array); }
        }
    }
}
