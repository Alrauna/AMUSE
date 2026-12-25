using System;

namespace Alrauna.Amuse.Research.Build
{
    /// <summary>Positive savings mean the AMUSE copy ended smaller. Never add conditional predictions.</summary>
    public sealed class BuildComparison
    {
        internal BuildComparison(BuildObservation control, BuildObservation treatment)
        {
            Control = control;
            Treatment = treatment;
        }

        public BuildObservation Control { get; }
        public BuildObservation Treatment { get; }
        public int IncrementalSlots => Control.Final.Slots - Treatment.Final.Slots;
        public int IncrementalActiveSlots => Control.Final.ActiveSlots - Treatment.Final.ActiveSlots;
        public int IncrementalSubmeshes => Control.Final.Submeshes - Treatment.Final.Submeshes;
        public int IncrementalMaterials => Control.Final.Materials - Treatment.Final.Materials;
        public long AddedMeshBytes => Treatment.Final.MeshBytes - Control.Final.MeshBytes;
        public long? AddedTextureBytes => Control.Final.UnknownTextures + Treatment.Final.UnknownTextures == 0
            ? Treatment.Final.TextureBytes - Control.Final.TextureBytes : (long?)null;
        public TimeSpan AddedDuration => Treatment.Duration - Control.Duration;
    }
}
