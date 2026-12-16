using System;
using System.Collections.Generic;
using System.Globalization;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Plans the merge groups of one avatar from its captured uses.
    /// The planner reads immutable evidence and the attested lilToon
    /// sources, and returns a plan. Spec sections 6.3, 6.4 and 6.8.
    /// <para>
    /// Inside one renderer, the unswapped uses with equal
    /// <see cref="CapturedMergeUse.HeaderKey"/> form candidate runs.
    /// Draw order decides the runs:
    /// </para>
    /// <list type="bullet">
    /// <item>Members are contiguous when every submesh between two of
    /// them is a captured, unswapped use of another queue. A submesh
    /// the capture refused, a swapped use, or a use of the same queue
    /// breaks the run, because its draw could sit between them.</item>
    /// <item>Blended members merge only in contiguous runs. Opaque and
    /// cutout members merge across a break only with Allow Draw Order
    /// Change.</item>
    /// <item>A member cut off from every partner refuses with
    /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>.</item>
    /// <item>A slot with its own property block never joins, and no
    /// group forms that would give such a slot a new index. Both
    /// refuse with
    /// <see cref="MergeUseRefusal.PropertyBlockOnDifferingProperty"/>.</item>
    /// </list>
    /// <para>
    /// A run whose uses are all live-equal (equal
    /// <see cref="CapturedMergeUse.LiveValueKey"/>) is a canonical
    /// group (stage 1). Any other run becomes a generated group (stage
    /// 2) when the ID channel is free, every use holds the same
    /// <see cref="CapturedMergeUse.RemainderKey"/> (the merged material
    /// copies everything outside the table from its ID 0 use), and
    /// every differing table property has a table route or is
    /// ignored. Each use gets its own ID, in submesh order. A run
    /// that cannot become a generated group refuses its uses with the
    /// first failing rule, and its live-equal uses still form
    /// canonical groups where draw order allows. A run beyond
    /// <see cref="MergeTableLayout.MaximumIdCount"/> IDs or
    /// <see cref="MergeTableLayout.MaximumTableBytes"/> splits into
    /// groups in submesh order, and a use left alone refuses with
    /// <see cref="MergeUseRefusal.TableLimit"/>.
    /// </para>
    /// <para>
    /// A use that joins no group and has no other refusal refuses with
    /// the header difference to the first other unswapped use of its
    /// renderer: <see cref="MergeUseRefusal.KeywordsDiffer"/>,
    /// <see cref="MergeUseRefusal.PassStateDiffers"/>, or
    /// <see cref="MergeUseRefusal.RenderStateDiffers"/> for every other
    /// header fact. A use alone on its renderer is not a refusal.
    /// </para>
    /// <para>
    /// Renderers that share one mesh share one clone. When their
    /// submesh grouping or their IDs differ, every group on that mesh
    /// refuses with
    /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, so
    /// the mesh is never duplicated. The bytes of a clone count once,
    /// on the generated groups of the first renderer of the mesh.
    /// </para>
    /// </summary>
    internal static class MergeGroupPlanner
    {
        /// <summary>
        /// The VRChat fallback tag value that hides the mesh. A hidden
        /// fallback reads no property, so no value is fallback-visible.
        /// </summary>
        private const string HiddenFallback = "Hidden";

        /// <summary>The bytes of UV0 per vertex once it holds four floats.</summary>
        private const int WideUv0Bytes = 16;

        private static readonly HashSet<string> FallbackNames =
            new HashSet<string>(VRChatFallbackProperties.Names, StringComparer.Ordinal);

        /// <summary>One planned group before it becomes a <see cref="MergeGroupPlan"/>.</summary>
        private sealed class Candidate
        {
            internal Candidate(List<int> members, MergeTableLayout layout)
            {
                Members = members;
                Layout = layout;
            }

            /// <summary>The use indices in submesh order. A use's position is its ID.</summary>
            internal List<int> Members { get; }

            /// <summary>The table layout, or null for a canonical group.</summary>
            internal MergeTableLayout Layout { get; }

            internal long AddedBytes { get; set; }
        }

        /// <summary>The outcome of the stage 2 rules on a set of uses.</summary>
        private readonly struct Stage2Verdict
        {
            internal Stage2Verdict(
                MergeUseRefusal refusal,
                string detail,
                List<MergeTableEntry> entries)
            {
                Refusal = refusal;
                Detail = detail;
                Entries = entries;
            }

            /// <summary>The first failing rule, or None.</summary>
            internal MergeUseRefusal Refusal { get; }

            internal string Detail { get; }

            /// <summary>
            /// The table entries, sorted ordinal. Empty when every
            /// differing property is ignored, so one material renders
            /// every use.
            /// </summary>
            internal List<MergeTableEntry> Entries { get; }
        }

        /// <summary>The per-renderer planning state.</summary>
        private sealed class RendererPlan
        {
            internal readonly List<Candidate> Groups = new List<Candidate>();

            /// <summary>Draw order and slot block refusals. The first one per use wins.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Ordinary =
                new Dictionary<int, (MergeUseRefusal, string)>();

            /// <summary>Stage 2 refusals. They name the root cause, so they win over ordinary ones.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Stage2 =
                new Dictionary<int, (MergeUseRefusal, string)>();

            /// <summary>Refusals of grouped uses whose group was dropped. They win over all.</summary>
            internal readonly Dictionary<int, (MergeUseRefusal, string)> Forced =
                new Dictionary<int, (MergeUseRefusal, string)>();
        }

        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<D4rkPredictedGroup> d4rkGroups,
            MergePlanSettings settings)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            if (d4rkGroups == null)
            {
                throw new ArgumentNullException(nameof(d4rkGroups));
            }

            var refusals =
                new List<(int UseIndex, MergeUseRefusal Refusal, string Detail)>();

            // Renderers in capture order, each with its use indices in
            // submesh order.
            var renderers = new List<List<int>>();
            var rendererOf = new Dictionary<int, List<int>>();
            for (var index = 0; index < uses.Count; index++)
            {
                var rendererIndex = uses[index].RendererIndex;
                if (!rendererOf.TryGetValue(rendererIndex, out var list))
                {
                    list = new List<int>();
                    rendererOf.Add(rendererIndex, list);
                    renderers.Add(list);
                }

                list.Add(index);
            }

            var uniformFacts =
                new Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>(
                    StringComparer.Ordinal);
            var groupsOfRenderer = new List<List<Candidate>>();
            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                groupsOfRenderer.Add(
                    GroupsOf(uses, rendererUses, settings, uniformFacts, refusals));
            }

            var refusedRenderers = RefuseDifferingSharedMeshes(
                uses, renderers, groupsOfRenderer, refusals);
            CountAddedBytes(uses, renderers, groupsOfRenderer, refusedRenderers);

            var groups = new List<MergeGroupPlan>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r))
                {
                    continue;
                }

                foreach (var candidate in groupsOfRenderer[r])
                {
                    groups.Add(PlanOf(uses, candidate));
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }

        // --- one renderer ------------------------------------------------

        /// <summary>
        /// The groups of one renderer, ordered by their first submesh.
        /// Every use of the renderer that joins no group gets at most
        /// one refusal in <paramref name="refusals"/>.
        /// </summary>
        private static List<Candidate> GroupsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            MergePlanSettings settings,
            Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)> uniformFacts,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var eligible = new List<int>();
            var classes = new List<List<int>>();
            var classOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var index in rendererUses)
            {
                var use = uses[index];
                if (use.Swapped)
                {
                    continue;
                }

                eligible.Add(index);
                if (!classOf.TryGetValue(use.HeaderKey, out var members))
                {
                    members = new List<int>();
                    classOf.Add(use.HeaderKey, members);
                    classes.Add(members);
                }

                members.Add(index);
            }

            var plan = new RendererPlan();
            var blockSlots = uses[rendererUses[0]].PropertyBlockSlots;
            foreach (var headerClass in classes)
            {
                if (headerClass.Count < 2)
                {
                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, headerClass, blockSlots, plan.Ordinary);
                if (members.Count < 2)
                {
                    continue;
                }

                foreach (var run in RunsOf(
                    uses, useOfSubmesh, members, settings, plan.Ordinary))
                {
                    if (AllLiveEqual(uses, run))
                    {
                        plan.Groups.Add(new Candidate(run, null));
                        continue;
                    }

                    PlanStage2Run(uses, useOfSubmesh, run, settings, uniformFacts, plan);
                }
            }

            RefuseGroupsThatMoveASlotBlock(uses, plan, blockSlots);
            plan.Groups.Sort((left, right) =>
                uses[left.Members[0]].SubmeshIndex.CompareTo(
                    uses[right.Members[0]].SubmeshIndex));

            var grouped = new HashSet<int>();
            foreach (var group in plan.Groups)
            {
                grouped.UnionWith(group.Members);
            }

            foreach (var index in rendererUses)
            {
                if (grouped.Contains(index))
                {
                    continue;
                }

                if (plan.Forced.TryGetValue(index, out var refusal) ||
                    plan.Stage2.TryGetValue(index, out refusal) ||
                    plan.Ordinary.TryGetValue(index, out refusal))
                {
                    refusals.Add((index, refusal.Item1, refusal.Item2));
                    continue;
                }

                if (uses[index].Swapped)
                {
                    continue;
                }

                foreach (var other in eligible)
                {
                    if (!string.Equals(
                            uses[other].HeaderKey, uses[index].HeaderKey,
                            StringComparison.Ordinal))
                    {
                        refusals.Add(HeaderRefusal(index, uses[index], uses[other]));
                        break;
                    }
                }
            }

            return plan.Groups;
        }

        private static bool AllLiveEqual(
            IReadOnlyList<CapturedMergeUse> uses, List<int> members)
        {
            foreach (var index in members)
            {
                if (!string.Equals(
                        uses[index].LiveValueKey,
                        uses[members[0]].LiveValueKey,
                        StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Plans one run of two or more uses that are not all
        /// live-equal. The run, or each piece of it that the table
        /// limits allow, becomes a generated group. A refused run keeps
        /// its live-equal uses together as canonical groups where draw
        /// order allows.
        /// </summary>
        private static void PlanStage2Run(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            MergePlanSettings settings,
            Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)> uniformFacts,
            RendererPlan plan)
        {
            var verdict = Stage2(uses, run, uniformFacts);
            if (verdict.Refusal != MergeUseRefusal.None)
            {
                foreach (var index in run)
                {
                    plan.Stage2[index] = (verdict.Refusal, verdict.Detail);
                }

                AddCanonicalFallback(uses, useOfSubmesh, run, settings, plan);
                return;
            }

            if (verdict.Entries.Count == 0)
            {
                // Every differing property is ignored, so the first
                // material renders every use as it did.
                plan.Groups.Add(new Candidate(run, null));
                return;
            }

            var largestIdCount = Math.Min(
                MergeTableLayout.MaximumIdCount,
                MergeTableLayout.MaximumTableBytes /
                (verdict.Entries.Count * 16));
            if (run.Count <= largestIdCount)
            {
                plan.Groups.Add(new Candidate(run, LayoutOf(run, verdict)));
                return;
            }

            for (var start = 0; start < run.Count; start += largestIdCount)
            {
                var piece = run.GetRange(
                    start, Math.Min(largestIdCount, run.Count - start));
                if (piece.Count < 2)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (
                            MergeUseRefusal.TableLimit,
                            TableLimitDetail(largestIdCount, verdict.Entries.Count));
                    }

                    continue;
                }

                if (AllLiveEqual(uses, piece))
                {
                    plan.Groups.Add(new Candidate(piece, null));
                    continue;
                }

                // A piece is a subset of the run, so the rules that held
                // for the run hold for it. Its table holds only the
                // properties that differ inside the piece.
                var pieceVerdict = Stage2(uses, piece, uniformFacts);
                if (pieceVerdict.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (pieceVerdict.Refusal, pieceVerdict.Detail);
                    }

                    AddCanonicalFallback(uses, useOfSubmesh, piece, settings, plan);
                    continue;
                }

                plan.Groups.Add(new Candidate(piece, LayoutOf(piece, pieceVerdict)));
            }
        }

        /// <summary>
        /// The table layout of the members, or null when no entry
        /// differs, so the first material renders every member.
        /// </summary>
        private static MergeTableLayout LayoutOf(
            List<int> members, Stage2Verdict verdict)
        {
            return verdict.Entries.Count == 0
                ? null
                : new MergeTableLayout(
                    members.Count,
                    verdict.Entries,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>());
        }

        /// <summary>
        /// The canonical groups among the uses of a refused run: equal
        /// live keys, in runs that draw order allows. A use cut off here
        /// keeps its stage 2 refusal, which names the root cause.
        /// </summary>
        private static void AddCanonicalFallback(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            MergePlanSettings settings,
            RendererPlan plan)
        {
            var liveClasses = new List<List<int>>();
            var liveClassOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var index in run)
            {
                if (!liveClassOf.TryGetValue(uses[index].LiveValueKey, out var members))
                {
                    members = new List<int>();
                    liveClassOf.Add(uses[index].LiveValueKey, members);
                    liveClasses.Add(members);
                }

                members.Add(index);
            }

            var ignored = new Dictionary<int, (MergeUseRefusal, string)>();
            foreach (var liveClass in liveClasses)
            {
                if (liveClass.Count < 2)
                {
                    continue;
                }

                foreach (var canonical in RunsOf(
                    uses, useOfSubmesh, liveClass, settings, ignored))
                {
                    plan.Groups.Add(new Candidate(canonical, null));
                }
            }
        }

        // --- stage 2 rules -------------------------------------------------

        /// <summary>
        /// The stage 2 rules on uses of one renderer with one header, in
        /// order: the ID channel (swaps, unadmitted materials, UV0),
        /// the textures, then each differing property: fallback
        /// visibility, animation, property blocks and the table route.
        /// Spec sections 6.4, 6.5 and 6.8.
        /// </summary>
        private static Stage2Verdict Stage2(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)> uniformFacts)
        {
            var first = uses[members[0]];
            if (first.SwappedSlots.Count > 0)
            {
                return Refuse(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + Text(first.SwappedSlots[0]) + " has an animated" +
                    " material swap. Its swap targets are not captured, so" +
                    " they could read UV0.zw.");
            }

            if (first.UnadmittedSlots.Count > 0)
            {
                return Refuse(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + Text(first.UnadmittedSlots[0]) + " has a" +
                    " material that the merge model does not admit. It could" +
                    " read UV0.zw.");
            }

            if (first.Uv0Dimension == 0)
            {
                return Refuse(
                    MergeUseRefusal.IdChannelInUse,
                    "The mesh has no UV0.");
            }

            if (first.Uv0Dimension != 2)
            {
                return Refuse(
                    MergeUseRefusal.IdChannelInUse,
                    "UV0 of the mesh has " + Text(first.Uv0Dimension) +
                    " components. Only a mesh with two can hold the ID.");
            }

            var textures = new List<string>(first.Textures.Keys);
            textures.Sort(StringComparer.Ordinal);
            foreach (var property in textures)
            {
                foreach (var index in members)
                {
                    if (!SameBinding(first.Textures[property], BindingOf(uses[index], property)))
                    {
                        return Refuse(
                            MergeUseRefusal.TextureNotMergeable,
                            "The texture '" + property + "' or its tiling" +
                            " and offset differs between the slots. Only" +
                            " equal textures merge.");
                    }
                }
            }

            // The merged material copies everything outside the table
            // from its ID 0 use, so it must be equal for every use.
            foreach (var index in members)
            {
                var other = uses[index];
                if (!string.Equals(
                        other.NonFallbackRemainderKey,
                        first.NonFallbackRemainderKey,
                        StringComparison.Ordinal))
                {
                    return Refuse(
                        MergeUseRefusal.NoMergeModel,
                        "The slots differ in '" +
                        FirstKeyDifference(
                            first.NonFallbackRemainderKey,
                            other.NonFallbackRemainderKey) +
                        "', which the merge table cannot hold per slot.");
                }

                if (!string.Equals(
                        other.RemainderKey,
                        first.RemainderKey,
                        StringComparison.Ordinal))
                {
                    return Refuse(
                        MergeUseRefusal.FallbackValueDiffers,
                        "The slots differ in the saved value '" +
                        FirstKeyDifference(first.RemainderKey, other.RemainderKey) +
                        "', which the VRChat fallback shader reads and the" +
                        " merge table cannot hold per slot.");
                }
            }

            var differing = new List<string>();
            foreach (var pair in first.TableValues)
            {
                foreach (var index in members)
                {
                    if (ValueOf(uses[index], pair.Key) != pair.Value)
                    {
                        differing.Add(pair.Key);
                        break;
                    }
                }
            }

            differing.Sort(StringComparer.Ordinal);
            if (differing.Count == 0)
            {
                return Refuse(
                    MergeUseRefusal.NoMergeModel,
                    "The slots differ in a value that the merge model does" +
                    " not capture.");
            }

            if (!string.Equals(
                    HeaderValue(first.HeaderKey, "fallback"), HiddenFallback,
                    StringComparison.Ordinal))
            {
                foreach (var property in differing)
                {
                    if (FallbackNames.Contains(property))
                    {
                        return Refuse(
                            MergeUseRefusal.FallbackValueDiffers,
                            "The VRChat fallback shader reads '" + property +
                            "', and it differs between the slots.");
                    }
                }
            }

            foreach (var property in differing)
            {
                if (Contains(first.AnimatedPropertyNames, property))
                {
                    return Refuse(
                        MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + property + "', and it" +
                        " differs between the slots.");
                }
            }

            foreach (var property in differing)
            {
                foreach (var index in members)
                {
                    if (Contains(uses[index].PropertyBlockNames, property))
                    {
                        return Refuse(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty,
                            "A property block sets '" + property + "', and" +
                            " it differs between the slots.");
                    }
                }
            }

            if (!uniformFacts.TryGetValue(first.ShaderRowName, out var known))
            {
                LilToonMergeShaderGenerator.TryUniformFactsOf(
                    first.ShaderRowName, out var read, out var unattested);
                known = (read, unattested);
                uniformFacts.Add(first.ShaderRowName, known);
            }

            if (known.Facts == null)
            {
                // A changed install is environment input, so it refuses.
                return Refuse(
                    MergeUseRefusal.NoMergeModel,
                    "The installed lilToon sources do not match the" +
                    " attested 2.4.1 bytes at " + known.Unattested + ".");
            }

            var facts = known.Facts;

            var entries = new List<MergeTableEntry>();
            foreach (var property in differing)
            {
                var entry = new MergeTableEntry(
                    property, first.TableValues[property].Kind);
                if (facts.HasTableRoute(entry))
                {
                    entries.Add(entry);
                    continue;
                }

                if (facts.IsNamed(property))
                {
                    return Refuse(
                        MergeUseRefusal.NoMergeModel,
                        "lilToon reads '" + property + "', and the merge" +
                        " shader cannot read it per slot.");
                }

                // No attested text names the property outside the
                // Properties block, so it has no render effect.
            }

            return new Stage2Verdict(MergeUseRefusal.None, string.Empty, entries);
        }

        private static Stage2Verdict Refuse(MergeUseRefusal refusal, string detail)
        {
            return new Stage2Verdict(refusal, detail, null);
        }

        private static CapturedTextureBinding BindingOf(
            CapturedMergeUse use, string property)
        {
            if (!use.Textures.TryGetValue(property, out var binding))
            {
                throw new InvalidOperationException(
                    "Two uses with one header capture different texture" +
                    " properties.");
            }

            return binding;
        }

        private static MergeValue ValueOf(CapturedMergeUse use, string property)
        {
            if (!use.TableValues.TryGetValue(property, out var value))
            {
                throw new InvalidOperationException(
                    "Two uses with one header capture different table" +
                    " properties.");
            }

            return value;
        }

        /// <summary>
        /// Equal texture identity and equal tiling and offset. The
        /// sampler state belongs to the texture, so it is equal too.
        /// </summary>
        private static bool SameBinding(
            CapturedTextureBinding left, CapturedTextureBinding right)
        {
            return left.TextureInstanceId == right.TextureInstanceId &&
                   left.ScaleOffset == right.ScaleOffset;
        }

        /// <summary>
        /// The name part of the first ';'-separated token of one key that
        /// the other key lacks, for a detail sentence.
        /// </summary>
        private static string FirstKeyDifference(string key, string otherKey)
        {
            var token = FirstTokenDifference(key, otherKey, ';');
            var equals = token.IndexOf('=');
            return equals < 0 ? token : token.Substring(0, equals);
        }

        private static string TableLimitDetail(int largestIdCount, int entryCount)
        {
            return "A merge group holds at most " + Text(largestIdCount) +
                   " slots when " + Text(entryCount) +
                   (entryCount == 1 ? " property differs." : " properties differ.") +
                   " This slot is left over.";
        }

        // --- slot blocks and draw order ------------------------------------

        /// <summary>
        /// The members without their own property block. A member with
        /// one refuses, because its block stays on its material index
        /// while the merge moves its triangles.
        /// </summary>
        private static List<int> WithoutSlotBlocks(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            IReadOnlyList<int> blockSlots,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var free = new List<int>(members.Count);
            foreach (var index in members)
            {
                var slot = uses[index].SlotIndex;
                if (!Contains(blockSlots, slot))
                {
                    free.Add(index);
                    continue;
                }

                AddFirst(
                    refused,
                    index,
                    MergeUseRefusal.PropertyBlockOnDifferingProperty,
                    SlotBlockDetail(slot));
            }

            return free;
        }

        /// <summary>
        /// A merge removes every member slot but the first of each
        /// group, so every slot above the lowest removed slot gets a
        /// new index. A slot with its own property block there would
        /// keep its old index and color another mesh part. Then every
        /// group of the renderer refuses, which keeps every index.
        /// </summary>
        private static void RefuseGroupsThatMoveASlotBlock(
            IReadOnlyList<CapturedMergeUse> uses,
            RendererPlan plan,
            IReadOnlyList<int> blockSlots)
        {
            var lowestRemoved = int.MaxValue;
            foreach (var group in plan.Groups)
            {
                foreach (var index in group.Members)
                {
                    if (index != group.Members[0])
                    {
                        lowestRemoved = Math.Min(
                            lowestRemoved, uses[index].SlotIndex);
                    }
                }
            }

            var moved = -1;
            foreach (var slot in blockSlots)
            {
                if (slot > lowestRemoved)
                {
                    moved = slot;
                    break;
                }
            }

            if (moved < 0)
            {
                return;
            }

            foreach (var group in plan.Groups)
            {
                foreach (var index in group.Members)
                {
                    plan.Forced[index] = (
                        MergeUseRefusal.PropertyBlockOnDifferingProperty,
                        SlotBlockDetail(moved));
                }
            }

            plan.Groups.Clear();
        }

        private static string SlotBlockDetail(int slot)
        {
            return "Slot " + Text(slot) +
                   " has its own property block. A merge would move the" +
                   " block to another mesh part.";
        }

        /// <summary>
        /// The runs of two or more members that draw order allows, in
        /// submesh order. A member cut off from every partner refuses
        /// with <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> in
        /// <paramref name="refused"/>.
        /// </summary>
        private static List<List<int>> RunsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> members,
            MergePlanSettings settings,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var runs = new List<List<int>>();
            if (!uses[members[0]].Blended && settings.AllowDrawOrderChange)
            {
                runs.Add(new List<int>(members));
                return runs;
            }

            var run = new List<int> { members[0] };
            var lastBreak = -1;
            for (var m = 1; m < members.Count; m++)
            {
                var breaking = BreakingSubmesh(
                    uses, useOfSubmesh, members[m - 1], members[m]);
                if (breaking < 0)
                {
                    run.Add(members[m]);
                    continue;
                }

                CloseRun(uses, run, runs, refused, breaking);
                run = new List<int> { members[m] };
                lastBreak = breaking;
            }

            CloseRun(uses, run, runs, refused, lastBreak);
            return runs;
        }

        /// <summary>
        /// The first submesh strictly between two members whose draw
        /// can sit between them, or -1 when none can.
        /// </summary>
        private static int BreakingSubmesh(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            int earlier,
            int later)
        {
            var queue = uses[earlier].RenderQueue;
            for (var submesh = uses[earlier].SubmeshIndex + 1;
                submesh < uses[later].SubmeshIndex;
                submesh++)
            {
                if (!useOfSubmesh.TryGetValue(submesh, out var between) ||
                    uses[between].Swapped ||
                    uses[between].RenderQueue == queue)
                {
                    return submesh;
                }
            }

            return -1;
        }

        /// <summary>
        /// Keeps a run of two or more members. A run of one member
        /// refuses, because a draw cuts it off from its partners. A run
        /// of one only exists next to a break, so
        /// <paramref name="breaking"/> names a submesh that cuts it off.
        /// </summary>
        private static void CloseRun(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> run,
            List<List<int>> runs,
            Dictionary<int, (MergeUseRefusal, string)> refused,
            int breaking)
        {
            if (run.Count >= 2)
            {
                runs.Add(run);
                return;
            }

            AddFirst(
                refused,
                run[0],
                MergeUseRefusal.DrawOrderNotContiguous,
                DrawOrderDetail(uses[run[0]], breaking));
        }

        private static string DrawOrderDetail(
            CapturedMergeUse use, int breakingSubmesh)
        {
            return "Submesh " + Text(breakingSubmesh) +
                   " draws between submesh " + Text(use.SubmeshIndex) +
                   " and the other slots it could merge with." +
                   (use.Blended
                       ? " Blended slots merge only when no other draw" +
                         " can sit between them."
                       : " Allow Draw Order Change is off.");
        }

        // --- header differences --------------------------------------------

        /// <summary>
        /// The refusal of a use whose header differs from the header of
        /// <paramref name="other"/>: the first fact line that differs
        /// decides the cause, and the detail names the exact value.
        /// </summary>
        private static (int, MergeUseRefusal, string) HeaderRefusal(
            int index,
            CapturedMergeUse use,
            CapturedMergeUse other)
        {
            var mine = HeaderLines(use.HeaderKey);
            var theirs = HeaderLines(other.HeaderKey);
            var slot = " Slot " + Text(other.SlotIndex) + " differs.";
            foreach (var (name, value) in mine)
            {
                var otherValue = ValueOfLine(theirs, name);
                if (string.Equals(value, otherValue, StringComparison.Ordinal))
                {
                    continue;
                }

                switch (name)
                {
                    case "keywords":
                        return (index, MergeUseRefusal.KeywordsDiffer,
                            "The keyword '" + FirstTokenDifference(value, otherValue, ' ') +
                            "' is on in only one of the slots." + slot);
                    case "passes":
                        return (index, MergeUseRefusal.PassStateDiffers,
                            "The pass '" + TokenName(FirstTokenDifference(value, otherValue, ' ')) +
                            "' is on in only one of the slots." + slot);
                    case "state":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The render state property '" +
                            TokenName(FirstTokenDifference(value, otherValue, ' ')) +
                            "' differs." + slot);
                    case "queue":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The render queue " + value + " differs." + slot);
                    case "fallback":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The VRChat fallback tag '" + value + "' differs." + slot);
                    case "instancing":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "GPU instancing differs." + slot);
                    case "row":
                        return (index, MergeUseRefusal.RenderStateDiffers,
                            "The shader '" + value + "' differs." + slot);
                }
            }

            return (index, MergeUseRefusal.RenderStateDiffers,
                "The render state differs." + slot);
        }

        /// <summary>The "name=value" lines of a header, in order.</summary>
        private static List<(string Name, string Value)> HeaderLines(string header)
        {
            var lines = new List<(string Name, string Value)>();
            foreach (var line in header.Split('\n'))
            {
                var equals = line.IndexOf('=');
                if (equals > 0)
                {
                    lines.Add((line.Substring(0, equals), line.Substring(equals + 1)));
                }
            }

            return lines;
        }

        private static string ValueOfLine(
            List<(string Name, string Value)> lines, string name)
        {
            foreach (var line in lines)
            {
                if (string.Equals(line.Name, name, StringComparison.Ordinal))
                {
                    return line.Value;
                }
            }

            return null;
        }

        /// <summary>The value of one fact line of a header, or null.</summary>
        private static string HeaderValue(string header, string name)
        {
            return ValueOfLine(HeaderLines(header), name);
        }

        /// <summary>
        /// The first token of <paramref name="value"/> that the other
        /// value lacks, or else the first token the other value has
        /// alone.
        /// </summary>
        private static string FirstTokenDifference(
            string value, string otherValue, char separator)
        {
            var mine = value.Split(new[] { separator }, StringSplitOptions.RemoveEmptyEntries);
            var theirs = (otherValue ?? string.Empty).Split(
                new[] { separator }, StringSplitOptions.RemoveEmptyEntries);
            var theirSet = new HashSet<string>(theirs, StringComparer.Ordinal);
            foreach (var token in mine)
            {
                if (!theirSet.Contains(token))
                {
                    return token;
                }
            }

            var mySet = new HashSet<string>(mine, StringComparer.Ordinal);
            foreach (var token in theirs)
            {
                if (!mySet.Contains(token))
                {
                    return token;
                }
            }

            return string.Empty;
        }

        /// <summary>The name part of a "name:value" token.</summary>
        private static string TokenName(string token)
        {
            var colon = token.IndexOf(':');
            return colon < 0 ? token : token.Substring(0, colon);
        }

        // --- mesh sharing and bytes ----------------------------------------

        /// <summary>
        /// Refuses every group of the renderers on one mesh when those
        /// renderers group the mesh differently or write other IDs.
        /// Returns the refused renderer positions.
        /// </summary>
        private static HashSet<int> RefuseDifferingSharedMeshes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<Candidate>> groupsOfRenderer,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var renderersOfMesh = new Dictionary<int, List<int>>();
            for (var r = 0; r < renderers.Count; r++)
            {
                var mesh = uses[renderers[r][0]].MeshInstanceId;
                if (!renderersOfMesh.TryGetValue(mesh, out var list))
                {
                    list = new List<int>();
                    renderersOfMesh.Add(mesh, list);
                }

                list.Add(r);
            }

            var refused = new HashSet<int>();
            foreach (var sharing in renderersOfMesh.Values)
            {
                if (sharing.Count < 2)
                {
                    continue;
                }

                var first = GroupingOf(uses, groupsOfRenderer[sharing[0]]);
                var differing = -1;
                for (var s = 1; s < sharing.Count && differing < 0; s++)
                {
                    if (GroupingOf(uses, groupsOfRenderer[sharing[s]]) != first)
                    {
                        differing = sharing[s];
                    }
                }

                if (differing < 0)
                {
                    continue;
                }

                foreach (var r in sharing)
                {
                    var other = r == differing ? sharing[0] : differing;
                    var detail = "Renderer '" +
                                 uses[renderers[other][0]].RendererPath +
                                 "' uses the same mesh and " +
                                 (groupsOfRenderer[other].Count == 0
                                     ? "merges none of its slots."
                                     : "merges other slots.");
                    foreach (var group in groupsOfRenderer[r])
                    {
                        foreach (var index in group.Members)
                        {
                            refusals.Add((
                                index,
                                MergeUseRefusal.SharedMeshAssignmentDiffers,
                                detail));
                        }
                    }

                    refused.Add(r);
                }
            }

            return refused;
        }

        /// <summary>
        /// The submesh grouping and IDs of one renderer as text, for
        /// example "C0,1;G3:0,4:1". Two renderers can share a clone only
        /// when the texts are equal.
        /// </summary>
        private static string GroupingOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<Candidate> groups)
        {
            var parts = new List<string>(groups.Count);
            foreach (var group in groups)
            {
                var submeshes = new List<string>(group.Members.Count);
                for (var id = 0; id < group.Members.Count; id++)
                {
                    var submesh = Text(uses[group.Members[id]].SubmeshIndex);
                    submeshes.Add(group.Layout == null ? submesh : submesh + ":" + Text(id));
                }

                parts.Add(
                    (group.Layout == null ? "C" : "G") + string.Join(",", submeshes));
            }

            return string.Join(";", parts);
        }

        /// <summary>
        /// Counts the bytes each generated group adds to its clone: UV0
        /// grows to four floats on every vertex, counted on the first
        /// generated group of the mesh, and each split vertex adds one
        /// widened vertex. A vertex that submeshes with k different IDs
        /// share is split into k vertices. Each extra copy counts on the
        /// group of the first submesh, in group order, that needs it.
        /// When the splits push a mesh with 16-bit indices past 65535
        /// vertices, the clone switches to 32-bit indices, and every
        /// index of the mesh grows by 2 bytes, counted on the first
        /// generated group. A clone that several renderers share counts
        /// once. Blend shape deltas of a split vertex are not counted.
        /// Spec section 6.8.
        /// </summary>
        private static void CountAddedBytes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<Candidate>> groupsOfRenderer,
            HashSet<int> refusedRenderers)
        {
            var counted = new HashSet<int>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r) ||
                    !counted.Add(uses[renderers[r][0]].MeshInstanceId))
                {
                    continue;
                }

                var idsOfVertex = new Dictionary<int, HashSet<int>>();
                Candidate firstGenerated = null;
                var copies = 0L;
                foreach (var group in groupsOfRenderer[r])
                {
                    if (group.Layout == null)
                    {
                        continue;
                    }

                    var mesh = uses[group.Members[0]];
                    var wideVertexBytes =
                        (long)(mesh.VertexBytes - mesh.Uv0Bytes + WideUv0Bytes);
                    if (firstGenerated == null)
                    {
                        group.AddedBytes +=
                            (long)mesh.VertexCount * (WideUv0Bytes - mesh.Uv0Bytes);
                        firstGenerated = group;
                    }

                    for (var id = 0; id < group.Members.Count; id++)
                    {
                        foreach (var vertex in uses[group.Members[id]].SubmeshVertices)
                        {
                            if (!idsOfVertex.TryGetValue(vertex, out var ids))
                            {
                                ids = new HashSet<int>();
                                idsOfVertex.Add(vertex, ids);
                            }

                            if (ids.Add(id) && ids.Count > 1)
                            {
                                group.AddedBytes += wideVertexBytes;
                                copies++;
                            }
                        }
                    }
                }

                if (firstGenerated == null)
                {
                    continue;
                }

                var facts = uses[firstGenerated.Members[0]];
                if (facts.IndexBytes == 2 &&
                    facts.VertexCount + copies >
                        MergeMeshBuilder.MaximumSixteenBitVertexCount)
                {
                    firstGenerated.AddedBytes += facts.IndexCount * 2;
                }
            }
        }

        private static MergeGroupPlan PlanOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Candidate candidate)
        {
            var idOfUse = new Dictionary<int, int>();
            for (var id = 0; id < candidate.Members.Count; id++)
            {
                idOfUse.Add(
                    candidate.Members[id], candidate.Layout == null ? 0 : id);
            }

            return new MergeGroupPlan(
                MergeGroupMode.WithinRenderer,
                candidate.Layout == null
                    ? MergeStage.Canonical
                    : MergeStage.Generated,
                uses[candidate.Members[0]].ShaderRowName,
                candidate.Members,
                idOfUse,
                candidate.Layout,
                new List<(string Property, MergeTextureRoute Route)>(),
                candidate.AddedBytes);
        }

        // --- small helpers -------------------------------------------------

        private static bool Contains<T>(IReadOnlyList<T> values, T value)
        {
            foreach (var item in values)
            {
                if (EqualityComparer<T>.Default.Equals(item, value))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddFirst(
            Dictionary<int, (MergeUseRefusal, string)> refused,
            int index,
            MergeUseRefusal refusal,
            string detail)
        {
            if (!refused.ContainsKey(index))
            {
                refused.Add(index, (refusal, detail));
            }
        }

        private static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
