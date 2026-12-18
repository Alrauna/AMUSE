using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Finds the swap groups inside each renderer and plans each run of
    /// one as a merge group, spec section 6.9, tuple route.
    /// <para>
    /// A swap group is the census unit: uses of one renderer that the
    /// same clips swap at the same key times. Uses that share a clip
    /// are candidates for one group. When a clip swaps only part of
    /// them, or swaps one slot twice at one time, every use of the
    /// candidate refuses with <see cref="MergeUseRefusal.SwapGroupNotClosed"/>,
    /// because the merged slot could show only all of them swapped or
    /// none. Tuple 0 holds the defaults, and each distinct set of swap
    /// targets is one more tuple. Two clips that swap to equal targets
    /// select one tuple, and a key back to the defaults selects tuple 0.
    /// Every use in a tuple switches at the same time from the same
    /// clip, so Unity's selection of object references yields the same
    /// tuple before and after the merge.
    /// </para>
    /// <para>
    /// A run of a swap group merges into one slot that swaps between
    /// one material per tuple. Every material of every tuple must share
    /// the header of the first use, because every tuple material draws
    /// on the group's one shader in the one merged slot. When every
    /// tuple is live-equal, each tuple draws with the existing material
    /// of its first use (a canonical group). Otherwise every tuple
    /// passes the stage 2 rules on its own (spec sections 6.4 to 6.8),
    /// and the group is generated: one table layout and one shader for
    /// every tuple, with the union of the tuples' table entries, and
    /// one generated material and table texture per tuple. A use keeps
    /// one ID across tuples. The tables count against Extra Memory. A
    /// texture that would need an atlas page or a texture array refuses
    /// with <see cref="MergeUseRefusal.TextureNotMergeable"/>, because
    /// one atlas map in UV0 cannot serve every tuple.
    /// </para>
    /// </summary>
    internal static class SwapTupleGroups
    {
        /// <summary>
        /// The swap groups of <paramref name="uses"/>: renderer by
        /// renderer in use order, each group in submesh order. A use
        /// that no clip swaps with another use joins none.
        /// </summary>
        internal static IReadOnlyList<SwapTupleGroup> Plan(IReadOnlyList<CapturedMergeUse> uses)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            var renderers = new List<List<int>>();
            var rendererOf = new Dictionary<int, List<int>>();
            for (var index = 0; index < uses.Count; index++)
            {
                if (uses[index].SwapKeys.Count == 0)
                {
                    continue;
                }

                if (!rendererOf.TryGetValue(uses[index].RendererIndex, out var list))
                {
                    list = new List<int>();
                    rendererOf.Add(uses[index].RendererIndex, list);
                    renderers.Add(list);
                }

                list.Add(index);
            }

            var groups = new List<SwapTupleGroup>();
            foreach (var swapped in renderers)
            {
                swapped.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                foreach (var candidate in CandidatesOf(uses, swapped))
                {
                    if (candidate.Count < 2)
                    {
                        continue;
                    }

                    var group = GroupOf(uses, candidate);
                    if (group != null)
                    {
                        groups.Add(group);
                    }
                }
            }

            return groups;
        }

        /// <summary>
        /// The uses of one renderer joined by the clips they share, each
        /// candidate in submesh order, ordered by its first use.
        /// </summary>
        private static List<List<int>> CandidatesOf(
            IReadOnlyList<CapturedMergeUse> uses, List<int> swapped)
        {
            var candidates = new List<List<int>>();
            var placed = new HashSet<int>();
            foreach (var start in swapped)
            {
                if (!placed.Add(start))
                {
                    continue;
                }

                var candidate = new List<int> { start };
                var clips = ClipsOf(uses[start]);
                var grew = true;
                while (grew)
                {
                    grew = false;
                    foreach (var other in swapped)
                    {
                        if (placed.Contains(other) || !clips.Overlaps(ClipsOf(uses[other])))
                        {
                            continue;
                        }

                        placed.Add(other);
                        candidate.Add(other);
                        clips.UnionWith(ClipsOf(uses[other]));
                        grew = true;
                    }
                }

                candidate.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                candidates.Add(candidate);
            }

            return candidates;
        }

        private static HashSet<string> ClipsOf(CapturedMergeUse use)
        {
            var clips = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in use.SwapKeys)
            {
                clips.Add(key.ClipName);
            }

            return clips;
        }

        /// <summary>
        /// The group of one candidate, its refusal when a clip swaps it
        /// only in part, or null when every key selects the defaults.
        /// </summary>
        private static SwapTupleGroup GroupOf(IReadOnlyList<CapturedMergeUse> uses, List<int> members)
        {
            var keyed = new List<Dictionary<(string Clip, float Time), int>>(members.Count);
            foreach (var index in members)
            {
                var use = uses[index];
                var map = new Dictionary<(string Clip, float Time), int>();
                foreach (var key in use.SwapKeys)
                {
                    if (map.ContainsKey((key.ClipName, key.Time)))
                    {
                        return new SwapTupleGroup(
                            members,
                            new IReadOnlyList<int>[0],
                            MergeUseRefusal.SwapGroupNotClosed,
                            "The clip '" + key.ClipName + "' swaps slot " +
                            MergeGroupPlanner.Text(use.SlotIndex) + " twice at one time.");
                    }

                    map.Add((key.ClipName, key.Time), key.MaterialInstanceId);
                }

                keyed.Add(map);
            }

            for (var m = 0; m < members.Count; m++)
            {
                for (var n = 0; n < members.Count; n++)
                {
                    foreach (var key in uses[members[m]].SwapKeys)
                    {
                        if (keyed[n].ContainsKey((key.ClipName, key.Time)))
                        {
                            continue;
                        }

                        return new SwapTupleGroup(
                            members,
                            new IReadOnlyList<int>[0],
                            MergeUseRefusal.SwapGroupNotClosed,
                            "The clip '" + key.ClipName + "' swaps slot " +
                            MergeGroupPlanner.Text(uses[members[m]].SlotIndex) + " at " +
                            key.Time.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                            " seconds, but not slot " + MergeGroupPlanner.Text(uses[members[n]].SlotIndex) +
                            ". A merged slot cannot swap only some of its slots.");
                    }
                }
            }

            var byUse = new List<List<int>>(members.Count);
            foreach (var index in members)
            {
                byUse.Add(new List<int> { uses[index].MaterialInstanceId });
            }

            foreach (var key in uses[members[0]].SwapKeys)
            {
                var known = false;
                for (var tuple = 0; tuple < byUse[0].Count && !known; tuple++)
                {
                    var same = true;
                    for (var u = 0; u < members.Count; u++)
                    {
                        same &= byUse[u][tuple] == keyed[u][(key.ClipName, key.Time)];
                    }

                    known = same;
                }

                if (known)
                {
                    continue;
                }

                for (var u = 0; u < members.Count; u++)
                {
                    byUse[u].Add(keyed[u][(key.ClipName, key.Time)]);
                }
            }

            if (byUse[0].Count < 2)
            {
                return null;
            }

            var tuples = new List<IReadOnlyList<int>>(byUse.Count);
            foreach (var list in byUse)
            {
                tuples.Add(list);
            }

            return new SwapTupleGroup(members, tuples);
        }

        /// <summary>
        /// The evidence of a use in one tuple: the use itself in tuple 0,
        /// otherwise the captured swap target, or null when the merge
        /// model does not admit that target.
        /// </summary>
        internal static CapturedMergeUse EvidenceOf(
            CapturedMergeUse use, SwapTupleGroup group, int position, int tuple)
        {
            if (tuple == 0)
            {
                return use;
            }

            use.SwapTargets.TryGetValue(group.TupleMaterialIdsByUse[position][tuple], out var target);
            return target;
        }

        /// <summary>
        /// Plans one run of a swap group, a subset of its uses that draw
        /// order allows, in submesh order. Returns the candidate, or no
        /// candidate with the refusal of every use of the run. A run
        /// whose tuples all fold into the defaults returns neither.
        /// </summary>
        internal static (MergeGroupPlanner.Candidate Candidate, MergeUseRefusal Refusal, string Detail) PlanRun(
            MergeGroupPlanner.Context context, SwapTupleGroup group, List<int> run)
        {
            var uses = context.Uses;
            var tuples = run.Count == group.UseIndices.Count ? group : group.Restrict(run);
            if (tuples == null)
            {
                return (null, MergeUseRefusal.None, string.Empty);
            }

            var tupleCount = tuples.TupleCount;
            var evidence = new CapturedMergeUse[tupleCount][];
            var first = uses[run[0]];
            var liveEqual = new bool[tupleCount];
            for (var tuple = 0; tuple < tupleCount; tuple++)
            {
                evidence[tuple] = new CapturedMergeUse[run.Count];
                liveEqual[tuple] = true;
                for (var position = 0; position < run.Count; position++)
                {
                    var use = uses[run[position]];
                    var seen = EvidenceOf(use, tuples, position, tuple);
                    if (seen == null)
                    {
                        return (null, MergeUseRefusal.NoMergeModel,
                            "An animation swaps slot " + MergeGroupPlanner.Text(use.SlotIndex) +
                            " to a material that the merge model does not admit.");
                    }

                    if (!string.Equals(seen.HeaderKey, first.HeaderKey, StringComparison.Ordinal))
                    {
                        var (_, refusal, detail) = MergeHeaderDifference.HeaderRefusal(run[0], first, seen);
                        return (null, refusal, tuple == 0 ? detail : detail + " An animation swaps it in.");
                    }

                    evidence[tuple][position] = seen;
                    liveEqual[tuple] &= string.Equals(
                        seen.LiveValueKey, evidence[tuple][0].LiveValueKey, StringComparison.Ordinal);
                }
            }

            if (Array.TrueForAll(liveEqual, equal => equal))
            {
                return (new MergeGroupPlanner.Candidate(run, null, null) { Tuples = tuples },
                    MergeUseRefusal.None, string.Empty);
            }

            var verdicts = new MergeStageTwoRules.Stage2Verdict[tupleCount];
            var needsGeneration = false;
            for (var tuple = 0; tuple < tupleCount; tuple++)
            {
                var verdict = MergeStageTwoRules.Stage2(TupleContext(context, run, evidence[tuple]), run, liveEqual[tuple]);
                if (verdict.Refusal != MergeUseRefusal.None)
                {
                    return (null, verdict.Refusal, verdict.Detail);
                }

                if (verdict.Routes.Count > 0)
                {
                    return (null, MergeUseRefusal.TextureNotMergeable,
                        "The texture '" + verdict.Routes[0].Property + "' differs between" +
                        " slots that an animation swaps. A swapped merge holds per slot values" +
                        " in its tables only, so each texture must be equal or differ only in" +
                        " tiling.");
                }

                verdicts[tuple] = verdict;
                needsGeneration |= verdict.NeedsGeneration;
            }

            if (!needsGeneration)
            {
                // Every differing property is ignored, so each tuple's
                // first material renders every use of the tuple.
                return (new MergeGroupPlanner.Candidate(run, null, null) { Tuples = tuples },
                    MergeUseRefusal.None, string.Empty);
            }

            var idRefusal = MergeGroupPlanner.CanonicalOnlyRefusal(context, run) ??
                            MergeGroupPlanner.IdChannelRefusal(context, run);
            if (idRefusal != null)
            {
                return (null, idRefusal.Value.Refusal, idRefusal.Value.Detail);
            }

            var entries = new SortedDictionary<string, MergeTableEntry>(StringComparer.Ordinal);
            var perId = new SortedSet<string>(StringComparer.Ordinal);
            var shared = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var verdict in verdicts)
            {
                foreach (var entry in verdict.Entries)
                {
                    entries[entry.Property] = entry;
                }

                perId.UnionWith(verdict.PerIdAnimated);
                shared.UnionWith(verdict.SharedAnimated);
            }

            shared.ExceptWith(perId);
            if (run.Count > MergeTableLayout.MaximumIdCount ||
                (long)entries.Count * run.Count * 16 > MergeTableLayout.MaximumTableBytes)
            {
                return (null, MergeUseRefusal.TableLimit,
                    MergeStageTwoRules.TableLimitDetail(
                        entries.Count == 0
                            ? MergeTableLayout.MaximumIdCount
                            : Math.Min(
                                MergeTableLayout.MaximumIdCount,
                                MergeTableLayout.MaximumTableBytes / (entries.Count * 16)),
                        entries.Count));
            }

            var combined = new MergeStageTwoRules.Stage2Verdict();
            combined.Entries.AddRange(entries.Values);
            combined.PerIdAnimated.AddRange(perId);
            combined.SharedAnimated.AddRange(shared);

            // Each tuple material has its own table texture.
            combined.TextureBytes = (long)tupleCount * entries.Count * run.Count * 16;
            var layout = new MergeTableLayout(
                run.Count, combined.Entries, new string[0], combined.PerIdAnimated, combined.SharedAnimated);
            return (new MergeGroupPlanner.Candidate(run, layout, combined) { Tuples = tuples },
                MergeUseRefusal.None, string.Empty);
        }

        /// <summary>
        /// The planner context of one tuple: every use of the run stands
        /// for its material in that tuple. Swap targets carry no atlas
        /// evidence, and every tuple must take the same texture routes,
        /// so no use of the run has any.
        /// </summary>
        private static MergeGroupPlanner.Context TupleContext(
            MergeGroupPlanner.Context context, List<int> run, CapturedMergeUse[] evidence)
        {
            var uses = new List<CapturedMergeUse>(context.Uses);
            var atlasUses = new List<CapturedAtlasUse>(context.AtlasUses);
            for (var position = 0; position < run.Count; position++)
            {
                uses[run[position]] = evidence[position];
                atlasUses[run[position]] = null;
            }

            return context.WithUses(uses, atlasUses);
        }
    }
}
