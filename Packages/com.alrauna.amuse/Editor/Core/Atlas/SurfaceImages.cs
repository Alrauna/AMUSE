using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Core.Atlas
{
    internal enum SurfaceImageMode { Original, Page, PreparedPage, Routed }
    internal enum SurfaceImageRefusal { None, Source, Sampler, Coordinates, Feature, MissingBinding, Format, Grid, Fallback, ReadLimit, Precision, Memory, Program }
    internal enum SurfaceImageRole { Main, Normal, Emission, Shadow, Backlight, EmissionBlend, MatCapBlend, EmissionMask, MatcapMask, Other }
    internal enum SurfaceSampler { Main, Own, Inline }

    internal readonly struct SurfaceImageLimits
    {
        internal readonly int Quality;
        internal readonly float Mask, Display, Intensity, Chroma, Degrees;
        internal readonly bool Bake, Resample, Downscale, Recompress, LoseStreaming;

        internal SurfaceImageLimits(int quality, bool bake, bool resample, bool downscale, bool recompress,
            bool loseStreaming, float mask, float display, float intensity, float chroma, float degrees)
        {
            Quality = quality;
            Bake = bake;
            Resample = resample;
            Downscale = downscale;
            Recompress = recompress;
            LoseStreaming = loseStreaming;
            Mask = mask;
            Display = display;
            Intensity = intensity;
            Chroma = chroma;
            Degrees = degrees;
        }
    }

    // Physical evidence is never replaced by a destination descriptor. Several recipes may read one source.
    internal sealed class SurfaceImageBinding
    {
        internal readonly int Order, MainWidth, MainHeight, SourceId, Width, Height, Mips;
        internal readonly string Property;
        internal readonly SurfaceImageRole Role;
        internal readonly SurfaceSampler Owner;
        internal readonly AtlasSamplerFacts Sampler;
        internal readonly GraphicsFormat Format;
        internal readonly Vector4 Transform;
        internal readonly bool Streaming, NormalMap, CanRoute;
        internal readonly float Strength;
        internal readonly SurfaceImageLimits Limits;
        internal int PreparedId { get; private set; }
        internal int TargetWidth { get; private set; }
        internal int TargetHeight { get; private set; }
        internal GraphicsFormat TargetFormat { get; private set; }
        internal int Shift { get; private set; }
        internal int MipOffset { get; private set; }
        internal SurfaceImageMode Mode { get; private set; }
        internal bool Srgb => GraphicsFormatUtility.IsSRGBFormat(Format);
        internal bool Identity => Transform.Equals(new Vector4(1, 1, 0, 0));
        internal bool Protected => Role == SurfaceImageRole.Normal || Role == SurfaceImageRole.Emission;

        internal SurfaceImageBinding(int order, int mainWidth, int mainHeight, CapturedAtlasCompanion source,
            SurfaceImageRole role, SurfaceSampler owner, Vector4 transform, bool streaming, bool normalMap,
            float strength, bool canRoute, SurfaceImageLimits limits)
        {
            Order = order;
            MainWidth = mainWidth;
            MainHeight = mainHeight;
            SourceId = PreparedId = source.SourceTextureInstanceId;
            Width = TargetWidth = source.SourceWidth;
            Height = TargetHeight = source.SourceHeight;
            Mips = source.SourceMipCount;
            Property = source.Property;
            Role = role;
            Owner = owner;
            Sampler = source.Sampler;
            Format = TargetFormat = source.SourceFormat;
            Shift = source.ScaleShift;
            Transform = transform;
            Streaming = streaming;
            NormalMap = normalMap;
            Strength = strength;
            CanRoute = canRoute;
            Limits = limits;
            Mode = SurfaceImageMode.Page;
        }

        internal SurfaceImageBinding Destination(SurfaceImageMode mode, int id, int shift, GraphicsFormat format, int offset = 0)
        {
            var copy = (SurfaceImageBinding)MemberwiseClone();
            copy.Mode = mode;
            copy.PreparedId = id;
            copy.Shift = shift;
            copy.TargetFormat = format;
            copy.MipOffset = offset;
            if (mode == SurfaceImageMode.PreparedPage)
            {
                copy.TargetWidth = MainWidth >> shift;
                copy.TargetHeight = MainHeight >> shift;
            }
            return copy;
        }
    }

    internal sealed class SurfaceImages
    {
        internal readonly IReadOnlyList<SurfaceImageBinding> Bindings;
        internal readonly IReadOnlyList<string> Simplified;
        internal readonly int ExtraReads;
        internal SurfaceImages(IEnumerable<SurfaceImageBinding> bindings, int extraReads = 0)
        {
            Bindings = Array.AsReadOnly(bindings.OrderBy(b => b.Order).ThenBy(b => b.Property, StringComparer.Ordinal).ToArray());
            ExtraReads = extraReads;
            Simplified = Array.AsReadOnly(Bindings.Where(b => b.Mode == SurfaceImageMode.Routed && b.Protected)
                .Select(b => b.Property).Distinct().ToArray());
        }

        internal SurfaceImageBinding Find(int order, string name) => Bindings.FirstOrDefault(b => b.Order == order && b.Property == name);
    }
}
