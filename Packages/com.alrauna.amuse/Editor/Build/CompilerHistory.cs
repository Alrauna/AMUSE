using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal enum RenderCheck { NotRun, Partial, NoSlowdown, Slower }
    internal enum ArmStatus { Measured, Skipped }

    [Serializable]
    internal sealed class CompilerArm
    {
        public ArmStatus Status;
        public string Label, Benchmark;
        public bool Slower, RequiresBenchmark;
        [NonSerialized] internal RenderCheck Timing;
        [NonSerialized] internal CompilerOutputStamp Output;
        public CompilerTargetCheck.DiscoveryStats Discovery;
        [NonSerialized] internal CompilerTargetCheck.Replay Replay;
        public bool HasLocalCounts;
        public int LocalSlotsBefore, LocalSlotsAfter;
        public bool RequiresApproval, Approved;
        [NonSerialized] internal CompilerDetail[] Changes;
        public long[] Estimate, Change;
        public long ChangeKnown;
        public bool BoundedTextureChange;
        public CompilerSdkStats Stats;
        public string Layout, Reason, Decision;
        public int Changed;
        public long Milliseconds;
    }

    [Serializable]
    internal sealed class CompilerComparisonResult
    {
        public string Timestamp, Versions, Fingerprint, Verdict;
        public int Goal;
        public CompilerArm Control;
        public CompilerArm[] Options = Array.Empty<CompilerArm>();
        public int SelectedIndex = -1;
        public bool Truncated, LegacyMetrics;
        [NonSerialized] internal bool HistorySaveFailed;
        [NonSerialized] internal string PermissionRevision;
        internal CompilerArm Selected => SelectedIndex < 0 ? Control : Options[SelectedIndex];
        internal bool Missed => Goal > 0 && Selected.Stats.HasSlots && Selected.Stats.Slots > Goal;
        private bool AlreadyMet => Goal > 0 && Control.Stats.HasSlots && Control.Stats.Slots <= Goal;

        private static CompilerDelta Delta(CompilerSdkStats before, CompilerArm arm)
        {
            var delta = CompilerInventory.Difference(before,arm.Stats);
            if (!arm.Approved || arm.Changes == null || before.Inventory?.CoversChanges(arm.Stats.Inventory,arm.Changes) != true)
                return delta;
            var values = delta.Copy();
            values[(int)Metric.Exposure] = Math.Max(values[(int)Metric.Exposure],arm.Estimate[(int)Metric.Exposure]);
            return new CompilerDelta(values,delta.Known | CompilerCost.Bit(Metric.Exposure));
        }

        internal static string Exclusion(CompilerSdkStats before, CompilerArm arm, CompilerPolicy policy)

        {
            var option = arm.Stats;
            if (!before.HasSlots || !option.HasSlots) return "Cannot compare SDK slots.";
            if ((option.Gaps & (MeasurementGap.MissingLateCount | MeasurementGap.SlotCountChanged)) != 0)
                return "The final slot count was not verified at the build check.";
            if (option.Slots > before.Slots && policy.Goal == 0) return "More SDK slots.";
            if (!before.HasRank || !option.HasRank) return "Cannot rule out a worse rank.";
            if (Rank(option.Rank) > Rank(before.Rank)) return "The SDK rank is worse.";
            var delta = Delta(before,arm);
            var refusal = policy.Assess(delta, arm.Approved);
            if (refusal.Reason != null && (option.PartialTextures || before.PartialTextures) &&
                (refusal.Violations & CompilerCost.Bit(Metric.Textures)) != 0)
                return "Cannot rule out higher texture memory.";
            return refusal.Reason;
        }

        internal CompilerRecipe Recipe(CompilerArm arm) => arm == Control ?
            new CompilerRecipe("unchanged", CompilerDelta.Zero, Control.Stats.Slots) :
            new CompilerRecipe(arm.Layout ?? "option", Delta(Control.Stats,arm),
                arm.Stats.Slots, arm.Changed, arm.RequiresApproval);

        internal void Choose(CompilerPolicy? requested = null)
        {
            var policy = requested ?? new CompilerPolicy(Goal);
            SelectedIndex = -1;
            var before = Control.Stats;
            var best = Recipe(Control);
            bool allTiedOrWorse = before.HasSlots;
            for (int i = 0; i < Options.Length; i++)
            {
                var arm = Options[i];
                if (arm.Status == ArmStatus.Skipped) { arm.Decision = "Skipped."; allTiedOrWorse = false; continue; }
                var s = arm.Stats;
                var change = Delta(before,arm);
                arm.Change = change.Copy();
                arm.ChangeKnown = change.Known;
                arm.BoundedTextureChange = before.UnknownTextures?.Count > (s.UnknownTextures?.Count ?? 0);
                allTiedOrWorse &= s.HasSlots && s.Slots >= before.Slots;
                arm.Decision = arm.Slower ? "Repeated local rendering slowdown." : arm.RequiresApproval && !arm.Approved ? "Review the texture changes first." : Exclusion(before,arm,policy);
                if (arm.Decision == null && arm.RequiresBenchmark && arm.Timing != RenderCheck.NoSlowdown)
                    arm.Decision = arm.Timing == RenderCheck.Partial ? "The benchmark did not cover all affected draws." :
                        "This layout adds shader work. Benchmark this layout before selection.";
                if (arm.Decision != null) continue;
                var candidate = Recipe(arm);
                if (policy.Compare(candidate, best) >= 0) continue;
                best = candidate;
                SelectedIndex = i;
            }
            foreach (var arm in Options)
            {
                if (arm.Decision != null) continue;
                arm.Decision = arm == Selected ? "Selected." : "Another eligible layout was preferred.";
                if (before.PartialTextures || arm.Stats.PartialTextures)
                    arm.Decision += " Unmeasured textures are unchanged or removed.";
            }
            if (!before.HasSlots)
                Verdict = Goal > 0 ? "Target not verified. The original SDK slot count is unavailable." :
                    "No verified slot comparison. Keeping the original stack.";
            else if (AlreadyMet && Selected == Control) Verdict = "Already met without AMUSE";
            else if (Missed) Verdict = "Slot target missed. Closest verified result found.";
            else if (Selected != Control) Verdict = Goal > 0 ? "Slot target met" :
                Selected.Stats.Slots < before.Slots ? "Fewer final slots" : "Estimated resource improvement.";
            else Verdict = allTiedOrWorse ? "No improvement over the existing stack." :
                "Keeping the original stack. No verified improvement.";
        }

        private static int Rank(string rank) => rank switch
        {
            "Excellent" => 0, "Good" => 1, "Medium" => 2, "Poor" => 3, "VeryPoor" => 4,
            _ => throw new InvalidDataException("SDK result unavailable")
        };
    }

    internal static class CompilerHistory
    {
#pragma warning disable CS0649 // Deserialized only.
        [Serializable] private sealed class LegacyFile { public LegacyEntry[] Entries; }
        [Serializable] private sealed class LegacyEntry
        {
            public string Timestamp, Versions, Fingerprint, Choice, Verdict;
            public int Goal;
            public CompilerArm Control, Candidate, Reducing;
            public bool HasReducing;
        }
#pragma warning restore CS0649
        [Serializable] private sealed class FileData
        {
            public int Version;
            public CompilerComparisonResult[] Entries;
        }
        internal static string FileName(string key)
        {
            if (string.IsNullOrEmpty(key)) throw new ArgumentException("Save the avatar before comparing.");
            return Path.Combine("Library", "AMUSE", "Compiler", Hash128.Compute(key) + ".json");
        }
        internal static IReadOnlyList<CompilerComparisonResult> Load(string avatarKey)
        {
            var path = FileName(avatarKey);
            if (!File.Exists(path)) return Array.Empty<CompilerComparisonResult>();
            FileData data;
            var json = File.ReadAllText(path);
            try
            {
                data = JsonUtility.FromJson<FileData>(json);
                if (data?.Version is 1 or 2)
                {
                    var old = JsonUtility.FromJson<LegacyFile>(json);
                    data.Entries = old.Entries?.Select(ConvertEntry).ToArray();
                }
            }
            catch (ArgumentException error) { throw new InvalidDataException("Comparison history unavailable.", error); }
            if (data == null || data.Version is not (1 or 2 or 3 or 4) || data.Entries == null || data.Entries.Length > 5)
                throw new InvalidDataException("Comparison history unavailable.");
            foreach (var entry in data.Entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.Fingerprint) || entry.Control?.Status != ArmStatus.Measured ||
                    !Valid(entry.Control.Stats) || entry.Options == null || entry.Options.Length > 8 || entry.SelectedIndex < -1 ||
                    entry.SelectedIndex >= entry.Options.Length || entry.Goal < 0)
                    throw new InvalidDataException("Comparison history unavailable.");
                if (data.Version < 4) entry.LegacyMetrics = true;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var arm in entry.Options)
                {
                    if (arm == null || string.IsNullOrEmpty(arm.Layout) || !ids.Add(arm.Layout) ||
                        arm.Status is not (ArmStatus.Measured or ArmStatus.Skipped) || arm.Changed < 0 || arm.Milliseconds < 0 ||
                        (arm.Status == ArmStatus.Skipped ? arm == entry.Selected : !Valid(arm.Stats)))
                        throw new InvalidDataException("Comparison history unavailable.");
                    if (arm.Status == ArmStatus.Skipped) arm.Stats = null;
                }
            }
            return Array.AsReadOnly(data.Entries);

            CompilerComparisonResult ConvertEntry(LegacyEntry old)
            {
                if (old == null || old.Choice is not ("Target" or "Performance" or "Stack") || old.Candidate == null)
                    throw new InvalidDataException("Comparison history unavailable.");
                bool reducing = data.Version == 1 ? old.Reducing?.Stats?.HasRank == true : old.HasReducing;
                old.Candidate.Layout = "legacy-requested";
                if (reducing && old.Reducing != null) old.Reducing.Layout = "legacy-reducing";
                return new CompilerComparisonResult { Timestamp = old.Timestamp, Versions = old.Versions,
                    Fingerprint = old.Fingerprint, Goal = old.Goal, Control = old.Control, Verdict = old.Verdict,
                    Options = reducing ? new[] { old.Candidate,old.Reducing } : new[] { old.Candidate },
                    SelectedIndex = old.Choice == "Stack" ? -1 : old.Choice == "Target" ? 0 : 1 };
            }

            bool Valid(CompilerSdkStats s)
            {
                if (s == null || s.Slots < -1 || s.ActiveSlots < 0 || s.Materials < 0 ||
                    s.MeshBytes < 0 || s.TextureBytes < 0 || s.ShapeBytes < 0 || s.ChangedShapeEntries < 0 ||
                    s.SavedTextureAssignments < 0 || s.EmptySavedTextures < 0 || s.MissingTextureReferences < 0 ||
                    s.DeclaredTextureBindings < 0 || s.DenseShapeBound < 0 || s.SkinWeightBytes < 0 || s.ShapeBytes > s.MeshBytes) return false;
                if (data.Version < 3) { s.Totals = null; s.Known = 0; }
                if (s.StreamingBytes < 0 || s.StreamingBytes > s.TextureBytes || s.Totals?.Where((v,i) => i < (int)Metric.Reads || i > (int)Metric.AllReadSlots).Any(v => v < 0) == true) return false;
                if (data.Version == 1) return s.HasSlots && s.HasRank && s.Gaps == MeasurementGap.None;
                const int known = (int)MeasurementGap.SlotCountChanged * 2 - 1;
                return ((int)s.Gaps & ~known) == 0 &&
                    s.HasSlots != s.Gaps.HasFlag(MeasurementGap.MissingSlotCount) &&
                    (s.Gaps.HasFlag(MeasurementGap.MissingRank) ? string.IsNullOrEmpty(s.Rank) : s.HasRank);
            }
        }
        internal static void Save(string avatarKey, CompilerComparisonResult result, bool update = false)
        {
            var path = FileName(avatarKey);
            var previous = Load(avatarKey);
            bool replace = update && previous.Count > 0 && previous[0].Timestamp == result.Timestamp &&
                previous[0].Fingerprint == result.Fingerprint;
            var entries = new[] { result }.Concat(previous.Skip(replace ? 1 : 0)).Take(5).ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tmp, JsonUtility.ToJson(new FileData { Version = 4, Entries = entries }));
                if (File.Exists(path)) File.Replace(tmp, path, null);
                else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
