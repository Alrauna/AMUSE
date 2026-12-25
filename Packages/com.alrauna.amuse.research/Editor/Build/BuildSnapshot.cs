using System;

namespace Alrauna.Amuse.Research.Build
{
    /// <summary>Assigned mesh footprint only. No clip-only assets or residency estimates.</summary>
    public sealed class BuildSnapshot
    {
        public int Renderers { get; internal set; }
        public int ActiveRenderers { get; internal set; }
        public int Slots { get; internal set; }
        public int ActiveSlots { get; internal set; }
        public int Submeshes { get; internal set; }
        public int Materials { get; internal set; }
        public long MeshBytes { get; internal set; }
        public long TextureBytes { get; internal set; }
        public int UnknownTextures { get; internal set; }
        public TimeSpan ElapsedSincePrevious { get; internal set; }
    }
}
