using System;

namespace Alrauna.Amuse.Research.Build
{
    public sealed class BuildObservation
    {
        public BuildSnapshot Input { get; internal set; }
        public BuildSnapshot BeforeAao { get; internal set; }
        public BuildSnapshot AfterAao { get; internal set; }
        public BuildSnapshot BeforeAmuse { get; internal set; }
        public BuildSnapshot AfterAlpha { get; internal set; }
        public BuildSnapshot AfterAtlas { get; internal set; }
        // Null means the native plan never ran, not that its cost was zero.
        public BuildSnapshot AfterNative { get; internal set; }
        public BuildSnapshot AfterMerge { get; internal set; }
        public BuildSnapshot BeforeD4rk { get; internal set; }
        public BuildSnapshot AfterD4rk { get; internal set; }
        public BuildSnapshot Final { get; internal set; }
        public TimeSpan Duration { get; internal set; }
        public bool SharedGatesPassed { get; internal set; }
        public string GraphRefusal { get; internal set; }
        public string MergeRefusal { get; internal set; }
        public bool ReachedMergeAnalysis { get; internal set; }
        public int AnalyzedRenderers { get; internal set; }
        public int AppliedRenderers { get; internal set; }
        public int AtlasedUses { get; internal set; }
        public int MergeSlots { get; internal set; }
        public int RefusedUses { get; internal set; }
        public int MergedUses { get; internal set; }
        public int DirectSlots { get; internal set; }
        public int ConditionalSlots { get; internal set; }
        public int ConditionalSlotsAlreadyShared { get; internal set; }
    }
}
