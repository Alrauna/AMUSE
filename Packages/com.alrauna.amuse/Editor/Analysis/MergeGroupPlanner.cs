using System;
using System.Collections.Generic;
using System.Globalization;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Analysis
{
    /// <summary>
    /// Plans the merge groups of one avatar from its captured uses.
    /// The planner reads immutable evidence and the attested lilToon
    /// sources, and returns a plan. Spec sections 6.3, 6.4, 6.6 and
    /// 6.8.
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
    /// 2) when the ID channel is free, every texture has a route, every
    /// use holds the same <see cref="CapturedMergeUse.RemainderKey"/>
    /// (the merged material copies everything outside the table and
    /// the textures from its ID 0 use), and every differing table
    /// property has a table route or is ignored. Each use gets its own
    /// ID, in submesh order. A run that cannot become a generated group
    /// refuses its uses with the first failing rule, and its
    /// live-equal uses still form canonical groups where draw order
    /// allows. A run beyond <see cref="MergeTableLayout.MaximumIdCount"/>
    /// IDs or <see cref="MergeTableLayout.MaximumTableBytes"/> splits
    /// into groups in submesh order, and a use left alone refuses with
    /// <see cref="MergeUseRefusal.TableLimit"/>.
    /// </para>
    /// <para>
    /// Each texture property of a generated group takes one route
    /// (spec section 6.6), and a texture without one refuses the run
    /// with <see cref="MergeUseRefusal.TextureNotMergeable"/>:
    /// </para>
    /// <list type="bullet">
    /// <item>Equal textures stay one shared binding. A tiling and
    /// offset that differs becomes the table entry
    /// <c>&lt;texture&gt;_ST</c>.</item>
    /// <item>A texture of the lilToon 2.4.1 reviewed atlas route moves,
    /// with every other route texture, onto one atlas page when the
    /// atlas capture admits every use. The pages come from
    /// <see cref="AtlasPlacementPlanner"/>, whether or not Atlasing is
    /// on, and UV0 is rewritten per use.</item>
    /// <item>Any other texture becomes a texture array with one layer
    /// per ID when it is not fallback-visible, every ID binds a 2D
    /// texture of equal size, mip count, format (with its color space)
    /// and sampler state, and lilToon samples it so that an array can
    /// follow (<see cref="LilToonMergeShaderGenerator.SupportsArrayTexture"/>).
    /// A fallback-visible texture may only take the atlas route,
    /// because the VRChat fallback cannot sample an array.</item>
    /// </list>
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
    /// submesh grouping, their IDs or their atlas regions differ, every
    /// group on that mesh refuses with
    /// <see cref="MergeUseRefusal.SharedMeshAssignmentDiffers"/>, so
    /// the mesh is never duplicated. The vertex bytes of a clone count
    /// once, on the generated groups of the first renderer of the mesh.
    /// The planner applies no budget: the analysis subtracts the
    /// sources that lose every user and admits the groups against
    /// Extra Memory with <see cref="MergeBudget"/>.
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

        /// <summary>The suffix of a texture's tiling and offset vector.</summary>
        private const string TilingSuffix = "_ST";

        /// <summary>
        /// The material key every atlas use of one merge group shares.
        /// The merged material holds each ID's values itself, so the
        /// pages of the group need equal page facts only.
        /// </summary>
        private const string MergeAtlasMaterialKey = "AMUSE merge group";

        private static readonly HashSet<string> FallbackNames =
            new HashSet<string>(VRChatFallbackProperties.Names, StringComparer.Ordinal);

        /// <summary>
        /// Every texture property of the lilToon 2.4.1 reviewed atlas
        /// route: the member, its copies and the companion routes.
        /// </summary>
        private static readonly HashSet<string> AtlasRouteProperties =
            RoutePropertiesOf(AtlasRouteTable.LilToonReviewedMainColor);

        /// <summary>
        /// The formats a texture array layer may take: the 0.2.0 atlas
        /// page formats in their sRGB and linear forms, without the
        /// three-channel one. GPUs sample a three-channel 2D texture
        /// after Unity widens it on upload, but they cannot hold a
        /// three-channel array (measured on 6000.0.67f1: creating an
        /// <c>R8G8B8_SRGB</c> <c>Texture2DArray</c> fails). The list is
        /// fixed, so every machine plans alike.
        /// </summary>
        private static readonly HashSet<GraphicsFormat> ArrayFormats =
            new HashSet<GraphicsFormat>
            {
                GraphicsFormat.R8G8B8A8_SRGB,
                GraphicsFormat.R8G8B8A8_UNorm,
                GraphicsFormat.RGBA_DXT1_SRGB,
                GraphicsFormat.RGBA_DXT1_UNorm,
                GraphicsFormat.RGBA_DXT5_SRGB,
                GraphicsFormat.RGBA_DXT5_UNorm,
                GraphicsFormat.R_BC4_UNorm,
                GraphicsFormat.RG_BC5_UNorm,
                GraphicsFormat.RGBA_BC7_SRGB,
                GraphicsFormat.RGBA_BC7_UNorm,
            };

        /// <summary>The planner input and the caches of one plan.</summary>
        private sealed class Context
        {
            internal Context(
                IReadOnlyList<CapturedMergeUse> uses,
                IReadOnlyList<CapturedAtlasUse> atlasUses,
                MergePlanSettings settings)
            {
                Uses = uses;
                AtlasUses = atlasUses;
                Settings = settings;
            }

            internal IReadOnlyList<CapturedMergeUse> Uses { get; }

            /// <summary>The admitted atlas evidence of each use, or null.</summary>
            internal IReadOnlyList<CapturedAtlasUse> AtlasUses { get; }

            internal MergePlanSettings Settings { get; }

            /// <summary>The attested uniform facts of each row, read once per plan.</summary>
            internal readonly Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>
                UniformFacts =
                    new Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>(
                        StringComparer.Ordinal);

            /// <summary>
            /// Whether each row and texture can become an array, read
            /// once per plan, because every answer reads and attests the
            /// sources again.
            /// </summary>
            internal readonly Dictionary<(string Row, string Property), bool> ArraySupport =
                new Dictionary<(string Row, string Property), bool>();
        }

        /// <summary>One planned group before it becomes a <see cref="MergeGroupPlan"/>.</summary>
        private sealed class Candidate
        {
            internal Candidate(
                List<int> members, MergeTableLayout layout, Stage2Verdict verdict)
            {
                Members = members;
                Layout = layout;
                Verdict = layout == null ? null : verdict;
            }

            /// <summary>The use indices in submesh order. A use's position is its ID.</summary>
            internal List<int> Members { get; }

            /// <summary>The table layout, or null for a canonical group.</summary>
            internal MergeTableLayout Layout { get; }

            /// <summary>The stage 2 verdict of a generated group, or null.</summary>
            internal Stage2Verdict Verdict { get; }

            internal long OwnBytes { get; set; }

            internal long CloneBytes { get; set; }

            internal bool ChargesClone { get; set; }
        }

        /// <summary>The outcome of the stage 2 rules on a set of uses.</summary>
        private sealed class Stage2Verdict
        {
            /// <summary>The first failing rule, or None.</summary>
            internal MergeUseRefusal Refusal { get; set; } = MergeUseRefusal.None;

            internal string Detail { get; set; } = string.Empty;

            /// <summary>The table entries, sorted ordinal.</summary>
            internal List<MergeTableEntry> Entries { get; } = new List<MergeTableEntry>();

            /// <summary>The textures that become arrays, sorted ordinal.</summary>
            internal List<string> ArrayTextures { get; } = new List<string>();

            /// <summary>
            /// The textures whose tiling and offset differ and that stay
            /// off the atlas, sorted ordinal.
            /// </summary>
            internal List<string> TilingDiffers { get; } = new List<string>();

            /// <summary>The atlas plan of one main page, or null.</summary>
            internal AtlasGroupPlan Atlas { get; set; }

            /// <summary>The atlas uses in capture order, as the atlas plan reads them.</summary>
            internal List<CapturedAtlasUse> AtlasUses { get; } = new List<CapturedAtlasUse>();

            /// <summary>
            /// The placement on the main page of each member, by member
            /// position, or null without an atlas plan.
            /// </summary>
            internal int[] PlacementOfMember { get; set; }

            internal List<(string Property, MergeTextureRoute Route)> Routes { get; } =
                new List<(string Property, MergeTextureRoute Route)>();

            /// <summary>The bytes of the pages and arrays.</summary>
            internal long TextureBytes { get; set; }

            /// <summary>
            /// Whether one material cannot render every use: a table
            /// entry, an array or an atlas page.
            /// </summary>
            internal bool NeedsGeneration =>
                Entries.Count > 0 || ArrayTextures.Count > 0 || Atlas != null;

            internal static Stage2Verdict Refused(MergeUseRefusal refusal, string detail)
            {
                return new Stage2Verdict { Refusal = refusal, Detail = detail };
            }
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

        /// <summary>
        /// The plan of <paramref name="uses"/>. <paramref name="atlasUses"/>
        /// holds, for each use at the same index, the atlas evidence of
        /// its slot when the atlas capture admitted it, or null.
        /// </summary>
        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<CapturedAtlasUse> atlasUses,
            IReadOnlyList<D4rkPredictedGroup> d4rkGroups,
            MergePlanSettings settings)
        {
            if (uses == null)
            {
                throw new ArgumentNullException(nameof(uses));
            }

            if (atlasUses == null)
            {
                throw new ArgumentNullException(nameof(atlasUses));
            }

            if (atlasUses.Count != uses.Count)
            {
                throw new ArgumentException(
                    "The atlas evidence needs one entry per use.",
                    nameof(atlasUses));
            }

            if (d4rkGroups == null)
            {
                throw new ArgumentNullException(nameof(d4rkGroups));
            }

            var context = new Context(uses, atlasUses, settings);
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

            var groupsOfRenderer = new List<List<Candidate>>();
            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
                groupsOfRenderer.Add(GroupsOf(context, rendererUses, refusals));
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

        /// <summary>
        /// The value of one table entry for a use: a table property of
        /// the row, or the tiling and offset vector of a texture of the
        /// row under its <c>_ST</c> name. The write fills the table with
        /// it.
        /// </summary>
        internal static MergeValue EntryValueOf(CapturedMergeUse use, string property)
        {
            if (use == null)
            {
                throw new ArgumentNullException(nameof(use));
            }

            if (property == null)
            {
                throw new ArgumentNullException(nameof(property));
            }

            if (use.TableValues.TryGetValue(property, out var value))
            {
                return value;
            }

            if (property.EndsWith(TilingSuffix, StringComparison.Ordinal) &&
                use.Textures.TryGetValue(
                    property.Substring(0, property.Length - TilingSuffix.Length),
                    out var binding))
            {
                return binding.ScaleOffset;
            }

            throw new InvalidOperationException(
                "Two uses with one header capture different table" +
                " properties.");
        }

        private static HashSet<string> RoutePropertiesOf(AtlasRouteTable table)
        {
            var properties = new HashSet<string>(StringComparer.Ordinal)
            {
                table.MemberProperty,
            };
            properties.UnionWith(table.MemberCopyProperties);
            foreach (var route in table.CompanionRoutes)
            {
                properties.Add(route.Property);
            }

            return properties;
        }

        // --- one renderer ------------------------------------------------

        /// <summary>
        /// The groups of one renderer, ordered by their first submesh.
        /// Every use of the renderer that joins no group gets at most
        /// one refusal in <paramref name="refusals"/>.
        /// </summary>
        private static List<Candidate> GroupsOf(
            Context context,
            List<int> rendererUses,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals)
        {
            var uses = context.Uses;
            var settings = context.Settings;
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
                        plan.Groups.Add(new Candidate(run, null, null));
                        continue;
                    }

                    PlanStage2Run(context, useOfSubmesh, run, plan);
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
            Context context,
            Dictionary<int, int> useOfSubmesh,
            List<int> run,
            RendererPlan plan)
        {
            var uses = context.Uses;
            var settings = context.Settings;
            var verdict = Stage2(context, run);
            if (verdict.Refusal != MergeUseRefusal.None)
            {
                foreach (var index in run)
                {
                    plan.Stage2[index] = (verdict.Refusal, verdict.Detail);
                }

                AddCanonicalFallback(uses, useOfSubmesh, run, settings, plan);
                return;
            }

            if (!verdict.NeedsGeneration)
            {
                // Every differing property is ignored, so the first
                // material renders every use as it did.
                plan.Groups.Add(new Candidate(run, null, null));
                return;
            }

            var largestIdCount = verdict.Entries.Count == 0
                ? MergeTableLayout.MaximumIdCount
                : Math.Min(
                    MergeTableLayout.MaximumIdCount,
                    MergeTableLayout.MaximumTableBytes /
                    (verdict.Entries.Count * 16));
            if (run.Count <= largestIdCount)
            {
                plan.Groups.Add(new Candidate(run, LayoutOf(run, verdict), verdict));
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
                    plan.Groups.Add(new Candidate(piece, null, null));
                    continue;
                }

                // A piece is a subset of the run, so the rules that held
                // for the run hold for it. Its table and its textures
                // hold only what differs inside the piece.
                var pieceVerdict = Stage2(context, piece);
                if (pieceVerdict.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (pieceVerdict.Refusal, pieceVerdict.Detail);
                    }

                    AddCanonicalFallback(uses, useOfSubmesh, piece, settings, plan);
                    continue;
                }

                plan.Groups.Add(
                    new Candidate(piece, LayoutOf(piece, pieceVerdict), pieceVerdict));
            }
        }

        /// <summary>
        /// The table layout of the members, or null when one material
        /// renders every member: no table entry, no array and no atlas
        /// page.
        /// </summary>
        private static MergeTableLayout LayoutOf(
            List<int> members, Stage2Verdict verdict)
        {
            return !verdict.NeedsGeneration
                ? null
                : new MergeTableLayout(
                    members.Count,
                    verdict.Entries,
                    verdict.ArrayTextures,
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
                    plan.Groups.Add(new Candidate(canonical, null, null));
                }
            }
        }

        // --- stage 2 rules -------------------------------------------------

        /// <summary>
        /// The stage 2 rules on uses of one renderer with one header, in
        /// order: the ID channel (swaps, unadmitted materials, UV0),
        /// the texture routes, the values outside the table, then each
        /// differing property: fallback visibility, animation, property
        /// blocks and the table route. Spec sections 6.4 to 6.6 and 6.8.
        /// </summary>
        private static Stage2Verdict Stage2(Context context, List<int> members)
        {
            var uses = context.Uses;
            var first = uses[members[0]];
            if (first.SwappedSlots.Count > 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + Text(first.SwappedSlots[0]) + " has an animated" +
                    " material swap. Its swap targets are not captured, so" +
                    " they could read UV0.zw.");
            }

            if (first.UnadmittedSlots.Count > 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelReadByMaterial,
                    "Slot " + Text(first.UnadmittedSlots[0]) + " has a" +
                    " material that the merge model does not admit. It could" +
                    " read UV0.zw.");
            }

            if (first.Uv0Dimension == 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    "The mesh has no UV0.");
            }

            if (first.Uv0Dimension != 2)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.IdChannelInUse,
                    "UV0 of the mesh has " + Text(first.Uv0Dimension) +
                    " components. Only a mesh with two can hold the ID.");
            }

            var verdict = new Stage2Verdict();
            if (!RouteTextures(context, members, verdict))
            {
                return verdict;
            }

            // The merged material copies everything outside the table
            // and the textures from its ID 0 use, so it must be equal
            // for every use.
            foreach (var index in members)
            {
                var other = uses[index];
                if (!string.Equals(
                        other.NonFallbackRemainderKey,
                        first.NonFallbackRemainderKey,
                        StringComparison.Ordinal))
                {
                    return Stage2Verdict.Refused(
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
                    return Stage2Verdict.Refused(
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
                    if (EntryValueOf(uses[index], pair.Key) != pair.Value)
                    {
                        differing.Add(pair.Key);
                        break;
                    }
                }
            }

            foreach (var texture in verdict.TilingDiffers)
            {
                differing.Add(texture + TilingSuffix);
            }

            differing.Sort(StringComparer.Ordinal);
            if (differing.Count == 0 && verdict.Routes.Count == 0)
            {
                return Stage2Verdict.Refused(
                    MergeUseRefusal.NoMergeModel,
                    "The slots differ in a value that the merge model does" +
                    " not capture.");
            }

            if (!IsHiddenFallback(first))
            {
                foreach (var property in differing)
                {
                    if (IsFallbackVisible(property))
                    {
                        return Stage2Verdict.Refused(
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
                    return Stage2Verdict.Refused(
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
                        return Stage2Verdict.Refused(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty,
                            "A property block sets '" + property + "', and" +
                            " it differs between the slots.");
                    }
                }
            }

            // A block that sets a routed texture would bind its own 2D
            // texture where the merged material holds a page or an
            // array, so every ID would render the block's texture in a
            // way the shader no longer reads it.
            foreach (var (property, _) in verdict.Routes)
            {
                foreach (var index in members)
                {
                    if (Contains(uses[index].PropertyBlockNames, property))
                    {
                        return Stage2Verdict.Refused(
                            MergeUseRefusal.PropertyBlockOnDifferingProperty,
                            "A property block sets the texture '" + property +
                            "', which the merge moves to " +
                            (verdict.ArrayTextures.Contains(property)
                                ? "a texture array."
                                : "an atlas page."));
                    }
                }
            }

            if (differing.Count == 0)
            {
                return verdict;
            }

            var facts = FactsOf(context, first.ShaderRowName, out var unattested);
            if (facts == null)
            {
                return unattested;
            }

            foreach (var property in differing)
            {
                var entry = new MergeTableEntry(
                    property, EntryValueOf(first, property).Kind);
                if (facts.HasTableRoute(entry))
                {
                    verdict.Entries.Add(entry);
                    continue;
                }

                if (facts.IsNamed(property))
                {
                    return Stage2Verdict.Refused(
                        MergeUseRefusal.NoMergeModel,
                        "lilToon reads '" + property + "', and the merge" +
                        " shader cannot read it per slot.");
                }

                // No attested text names the property outside the
                // Properties block, so it has no render effect.
            }

            return verdict;
        }

        /// <summary>
        /// The attested uniform facts of the row, read once per plan, or
        /// null with the refusal of a changed install in
        /// <paramref name="refused"/>. A changed install is environment
        /// input, so it refuses instead of throwing.
        /// </summary>
        private static LilToonMergeShaderGenerator.UniformFacts FactsOf(
            Context context, string row, out Stage2Verdict refused)
        {
            if (!context.UniformFacts.TryGetValue(row, out var known))
            {
                LilToonMergeShaderGenerator.TryUniformFactsOf(
                    row, out var read, out var unattested);
                known = (read, unattested);
                context.UniformFacts.Add(row, known);
            }

            refused = known.Facts != null
                ? null
                : Stage2Verdict.Refused(
                    MergeUseRefusal.NoMergeModel,
                    "The installed lilToon sources do not match the" +
                    " attested 2.4.1 bytes at " + known.Unattested + ".");
            return known.Facts;
        }

        // --- texture routes ------------------------------------------------

        /// <summary>
        /// Gives every texture that differs between the members a route,
        /// in property order, and fills the routes and the
        /// bytes of <paramref name="verdict"/>. Returns false with the
        /// refusal in <paramref name="verdict"/> when a texture has no
        /// route. Spec section 6.6.
        /// </summary>
        private static bool RouteTextures(
            Context context, List<int> members, Stage2Verdict verdict)
        {
            var uses = context.Uses;
            var first = uses[members[0]];
            var properties = new List<string>(first.Textures.Keys);
            properties.Sort(StringComparer.Ordinal);
            var differing = new List<string>();
            var tilingDiffers = new List<string>();
            foreach (var property in properties)
            {
                var binding = first.Textures[property];
                var textureDiffers = false;
                var tilingDiffer = false;
                foreach (var index in members)
                {
                    var other = BindingOf(uses[index], property);
                    textureDiffers |= other.TextureInstanceId != binding.TextureInstanceId;
                    tilingDiffer |= other.ScaleOffset != binding.ScaleOffset;
                }

                if (textureDiffers)
                {
                    differing.Add(property);
                }

                if (tilingDiffer)
                {
                    tilingDiffers.Add(property);
                }
            }

            var unadmitted = AtlasRefusalOf(context, members);
            var placed = unadmitted == null
                ? PlacedProperties(context, members)
                : new HashSet<string>(StringComparer.Ordinal);
            var fallbackHidden = IsHiddenFallback(first);
            var atlas = false;
            foreach (var property in differing)
            {
                if (placed.Contains(property))
                {
                    atlas = true;
                    continue;
                }

                if (!fallbackHidden && FallbackNames.Contains(property))
                {
                    return Refuse(
                        verdict,
                        "The VRChat fallback shader reads the texture '" +
                        property + "', which differs between the slots. It" +
                        " may only move to an atlas page, and " +
                        (!AtlasRouteProperties.Contains(property)
                            ? "'" + property + "' is not on the atlas route."
                            : unadmitted ??
                              "the atlas capture does not place it on a" +
                              " page for every slot."));
                }

                var arrayRefusal = ArrayRefusal(context, members, property, out var refused);
                if (refused != null)
                {
                    verdict.Refusal = refused.Refusal;
                    verdict.Detail = refused.Detail;
                    return false;
                }

                if (arrayRefusal != null)
                {
                    return Refuse(verdict, arrayRefusal);
                }

                verdict.ArrayTextures.Add(property);
            }

            if (atlas)
            {
                foreach (var property in tilingDiffers)
                {
                    if (placed.Contains(property))
                    {
                        return Refuse(
                            verdict,
                            "The tiling and offset of '" + property + "'" +
                            " differ between the slots. An atlas page needs" +
                            " them equal.");
                    }
                }

                var atlasRefusal = PlanAtlas(context, members, placed, verdict);
                if (atlasRefusal != null)
                {
                    return Refuse(verdict, atlasRefusal);
                }
            }

            foreach (var property in tilingDiffers)
            {
                if (!atlas || !placed.Contains(property))
                {
                    verdict.TilingDiffers.Add(property);
                }
            }

            AddArrayFacts(uses, members, verdict);
            verdict.Routes.Sort((left, right) =>
                string.CompareOrdinal(left.Property, right.Property));
            return true;
        }

        private static bool Refuse(Stage2Verdict verdict, string detail)
        {
            verdict.Refusal = MergeUseRefusal.TextureNotMergeable;
            verdict.Detail = detail;
            return false;
        }

        /// <summary>
        /// Null when the atlas capture admitted every member under the
        /// row's reviewed route, or the end of a sentence that names why
        /// not.
        /// </summary>
        private static string AtlasRefusalOf(Context context, List<int> members)
        {
            if (!context.Settings.AtlasSettingsInRange)
            {
                return "the atlas page settings are out of range.";
            }

            foreach (var index in members)
            {
                var atlasUse = context.AtlasUses[index];
                var use = context.Uses[index];
                if (atlasUse == null ||
                    !string.Equals(
                        atlasUse.ShaderRowName, use.ShaderRowName,
                        StringComparison.Ordinal))
                {
                    return "the atlas capture does not admit slot " +
                           Text(use.SlotIndex) + ".";
                }
            }

            return null;
        }

        /// <summary>
        /// Null when the members' textures on <paramref name="property"/>
        /// can share an array, or the sentence that names why not. A
        /// changed lilToon install comes back in
        /// <paramref name="refused"/>.
        /// </summary>
        private static string ArrayRefusal(
            Context context,
            List<int> members,
            string property,
            out Stage2Verdict refused)
        {
            refused = null;
            var uses = context.Uses;
            var first = BindingOf(uses[members[0]], property);
            foreach (var index in members)
            {
                var binding = BindingOf(uses[index], property);
                if (binding.TextureInstanceId == 0)
                {
                    return "Slot " + Text(uses[index].SlotIndex) + " has no" +
                           " texture on '" + property + "', so the slots" +
                           " cannot share a texture array.";
                }

                if (binding.Dimension != TextureDimension.Tex2D)
                {
                    return "The texture on '" + property + "' of slot " +
                           Text(uses[index].SlotIndex) + " is not a 2D" +
                           " texture, so it cannot become an array layer.";
                }

                if (binding.Width != first.Width ||
                    binding.Height != first.Height ||
                    binding.MipCount != first.MipCount ||
                    binding.Format != first.Format ||
                    !binding.Sampler.Equals(first.Sampler))
                {
                    return "The textures on '" + property + "' differ in" +
                           " size, mip count, format or sampler state" +
                           " between the slots, so they cannot share a" +
                           " texture array.";
                }
            }

            if (!ArrayFormats.Contains(first.Format))
            {
                return "The textures on '" + property + "' use the format " +
                       first.Format + ", which a texture array cannot hold.";
            }

            var row = uses[members[0]].ShaderRowName;
            if (FactsOf(context, row, out refused) == null)
            {
                return null;
            }

            if (!context.ArraySupport.TryGetValue((row, property), out var supported))
            {
                supported = LilToonMergeShaderGenerator.SupportsArrayTexture(row, property);
                context.ArraySupport.Add((row, property), supported);
            }

            return supported
                ? null
                : "lilToon reads '" + property + "' in a way a texture" +
                  " array cannot follow, and it differs between the slots.";
        }

        /// <summary>
        /// The routes and bytes of every array: one layer per ID, so the
        /// array holds the ID count of layers.
        /// </summary>
        private static void AddArrayFacts(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            Stage2Verdict verdict)
        {
            foreach (var property in verdict.ArrayTextures)
            {
                verdict.Routes.Add((property, MergeTextureRoute.ArrayLayer));
                foreach (var index in members)
                {
                    var binding = BindingOf(uses[index], property);
                    verdict.TextureBytes += AtlasBudget.TextureBytes(
                        binding.Width, binding.Height, binding.Format, binding.MipCount);
                }
            }
        }

        /// <summary>
        /// The texture properties an atlas plan of the members would put
        /// on pages: the member texture, plus each alias and companion
        /// that the atlas evidence of every member places. The atlas
        /// capture admits a use while it leaves some route textures off
        /// the page, for example a companion its switch turns off or one
        /// read through another UV. Such a texture is not placed, so a
        /// difference in it must take another route or refuse.
        /// </summary>
        private static HashSet<string> PlacedProperties(
            Context context, List<int> members)
        {
            HashSet<string> placed = null;
            foreach (var index in members)
            {
                var atlasUse = context.AtlasUses[index];
                var own = new HashSet<string>(
                    atlasUse.PageAliasProperties, StringComparer.Ordinal);
                foreach (var companion in atlasUse.Companions)
                {
                    own.Add(companion.Property);
                }

                if (placed == null)
                {
                    placed = own;
                }
                else
                {
                    placed.IntersectWith(own);
                }
            }

            placed = placed ?? new HashSet<string>(StringComparer.Ordinal);
            placed.Add(AtlasRouteTable.LilToonReviewedMainColor.MemberProperty);
            return placed;
        }

        /// <summary>
        /// Places the route textures of the members on one atlas page
        /// with the atlas placement planner, and routes each property of
        /// <paramref name="placed"/> to it. Null when one page holds
        /// them, or the sentence that names why not.
        /// </summary>
        private static string PlanAtlas(
            Context context,
            List<int> members,
            HashSet<string> placed,
            Stage2Verdict verdict)
        {
            var uses = context.Uses;
            var ordered = new List<int>(members);
            ordered.Sort((left, right) =>
                uses[left].CaptureOrder.CompareTo(uses[right].CaptureOrder));
            var atlasUses = new List<CapturedAtlasUse>(ordered.Count);
            foreach (var index in ordered)
            {
                var source = context.AtlasUses[index];
                atlasUses.Add(new CapturedAtlasUse(
                    source.RendererIndex,
                    source.SlotIndex,
                    source.SubmeshIndex,
                    source.ShaderRowName,
                    source.SourceTextureInstanceId,
                    source.SourceFormat,
                    source.SourceWidth,
                    source.SourceHeight,
                    source.SourceMipCount,
                    source.Sampler,
                    source.UvRect,
                    MergeAtlasMaterialKey,
                    source.AnimatedPropertyNames,
                    source.CaptureOrder,
                    source.Companions,
                    source.PageAliasProperties));
            }

            var plans = AtlasPlacementPlanner.Plan(
                atlasUses,
                context.Settings.MaximumAtlasPageSize,
                context.Settings.ProtectedMipLevelCount);
            if (plans.Count != 1)
            {
                return "The main textures of the slots differ in format," +
                       " sampler state or atlas companions, so they cannot" +
                       " share one atlas page.";
            }

            var plan = plans[0];
            if (plan.RefusedUses.Count > 0)
            {
                var refusedUse = plan.RefusedUses[0];
                var slot = Text(atlasUses[refusedUse.UseIndex].SlotIndex);
                return refusedUse.Refusal == AtlasPlacementRefusal.PlacementTooLarge
                    ? "The texture region of slot " + slot + " needs " +
                      Text(refusedUse.RegionWidth) + " by " +
                      Text(refusedUse.RegionHeight) + " texels, more than the" +
                      " maximum atlas page size of " +
                      Text(context.Settings.MaximumAtlasPageSize) + "."
                    : "A texture of slot " + slot + " is BC7, uses Clamp" +
                      " wrap, and its UV region reaches the texture edge," +
                      " so it cannot move to an atlas page.";
            }

            if (plan.Pages.Count != 1)
            {
                return "The textures need " + Text(plan.Pages.Count) +
                       " atlas pages at the maximum page size of " +
                       Text(context.Settings.MaximumAtlasPageSize) +
                       ". A merged material holds one page.";
            }

            var placementOf = new int[members.Count];
            var placements = plan.Pages[0].Placements;
            for (var p = 0; p < placements.Count; p++)
            {
                foreach (var rank in placements[p].UseIndices)
                {
                    placementOf[members.IndexOf(ordered[rank])] = p;
                }
            }

            verdict.Atlas = plan;
            verdict.AtlasUses.AddRange(atlasUses);
            verdict.PlacementOfMember = placementOf;
            verdict.TextureBytes += AtlasBudget.GroupRetainedBytes(plan);
            foreach (var property in placed)
            {
                verdict.Routes.Add((property, MergeTextureRoute.AtlasPage));
            }

            return null;
        }

        private static bool IsHiddenFallback(CapturedMergeUse use)
        {
            return string.Equals(
                HeaderValue(use.HeaderKey, "fallback"), HiddenFallback,
                StringComparison.Ordinal);
        }

        /// <summary>
        /// Whether the VRChat fallback reads the property: a fallback
        /// name, or the tiling and offset of a fallback texture.
        /// </summary>
        private static bool IsFallbackVisible(string property)
        {
            return FallbackNames.Contains(property) ||
                   (property.EndsWith(TilingSuffix, StringComparison.Ordinal) &&
                    FallbackNames.Contains(
                        property.Substring(0, property.Length - TilingSuffix.Length)));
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
        /// The submesh grouping, the IDs and the atlas regions of one
        /// renderer as text, for example "C0,1;G3:0,4:1". Two renderers
        /// can share a clone only when the texts are equal, because the
        /// clone holds the IDs and the rewritten UV0.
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
                    if (group.Layout != null)
                    {
                        submesh += ":" + Text(id);
                    }

                    if (group.Verdict?.Atlas != null)
                    {
                        submesh += "@" + RegionText(group.Verdict, id);
                    }

                    submeshes.Add(submesh);
                }

                parts.Add(
                    (group.Layout == null ? "C" : "G") + string.Join(",", submeshes));
            }

            return string.Join(";", parts);
        }

        /// <summary>The UV0 map of one member onto its atlas page, as text.</summary>
        private static string RegionText(Stage2Verdict verdict, int member)
        {
            var page = verdict.Atlas.Pages[0];
            var placement = page.Placements[verdict.PlacementOfMember[member]];
            var source = verdict.AtlasUses[placement.UseIndices[0]];
            return string.Join(
                "/",
                Text(source.SourceWidth),
                Text(source.SourceHeight),
                Text(placement.SourceX),
                Text(placement.SourceY),
                Text(placement.PageX),
                Text(placement.PageY),
                Text(page.Width),
                Text(page.Height));
        }

        /// <summary>
        /// Counts the bytes each group adds. Every group starts with the
        /// bytes of its pages and arrays. On the first renderer of each
        /// mesh, each generated group then adds the vertices its split
        /// copies: each copy carries the widened vertex streams, the
        /// bone weights and the blend shape deltas of the original, as
        /// upper bounds the capture states.
        /// <para>
        /// A vertex is copied once per extra atlas region, then once per
        /// extra ID inside each region (the atlas mesh is built first,
        /// then the ID split runs on it). Submeshes outside atlas groups
        /// share one region, where a vertex that submeshes with k
        /// different IDs share gets k - 1 copies, each counted on the
        /// group whose ID added it. An atlas group counts every region
        /// of its own on a vertex that any other submesh also draws, or
        /// every region but one on a vertex only it draws. When the
        /// renderer's uses do not name every submesh of the mesh, every
        /// vertex counts as also drawn elsewhere. The counts stay upper
        /// bounds for any subset of groups the budget keeps.
        /// </para>
        /// <para>
        /// The fixed cost of the clone goes on every generated group of
        /// the mesh, and the first holds it in its added bytes: UV0
        /// grows to four floats on every vertex, and when the copies
        /// push a mesh with 16-bit indices past 65535 vertices, every
        /// index of the mesh grows by 2 bytes. A clone that several
        /// renderers share counts once. Spec sections 6.4 and 6.8.
        /// </para>
        /// </summary>
        private static void CountAddedBytes(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> renderers,
            List<List<Candidate>> groupsOfRenderer,
            HashSet<int> refusedRenderers)
        {
            for (var r = 0; r < renderers.Count; r++)
            {
                foreach (var group in groupsOfRenderer[r])
                {
                    group.OwnBytes = group.Verdict?.TextureBytes ?? 0;
                }
            }

            var counted = new HashSet<int>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r) ||
                    !counted.Add(uses[renderers[r][0]].MeshInstanceId))
                {
                    continue;
                }

                var copies = CountSplits(uses, renderers[r], groupsOfRenderer[r]);
                Candidate firstGenerated = null;
                var facts = uses[renderers[r][0]];
                var cloneBytes =
                    (long)facts.VertexCount * (WideUv0Bytes - facts.Uv0Bytes);
                if (facts.IndexBytes == 2 &&
                    facts.VertexCount + copies >
                        MergeMeshBuilder.MaximumSixteenBitVertexCount)
                {
                    cloneBytes += facts.IndexCount * 2;
                }

                foreach (var group in groupsOfRenderer[r])
                {
                    if (group.Layout == null)
                    {
                        continue;
                    }

                    group.CloneBytes = cloneBytes;
                    if (firstGenerated == null)
                    {
                        group.ChargesClone = true;
                        firstGenerated = group;
                    }
                }
            }
        }

        /// <summary>
        /// Adds the split vertex bytes of each generated group of one
        /// renderer to its own bytes, and returns the copy count.
        /// </summary>
        private static long CountSplits(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            List<Candidate> groups)
        {
            var facts = uses[rendererUses[0]];
            var copyBytes = (long)facts.VertexBytes - facts.Uv0Bytes + WideUv0Bytes +
                            facts.BoneWeightBytes + facts.BlendShapeBytes;

            // The submeshes that draw each vertex, for the atlas rule.
            var submeshesOfVertex = new Dictionary<int, List<int>>();
            var named = new HashSet<int>();
            foreach (var index in rendererUses)
            {
                named.Add(uses[index].SubmeshIndex);
                foreach (var vertex in uses[index].SubmeshVertices)
                {
                    if (!submeshesOfVertex.TryGetValue(vertex, out var list))
                    {
                        list = new List<int>();
                        submeshesOfVertex.Add(vertex, list);
                    }

                    list.Add(uses[index].SubmeshIndex);
                }
            }

            var everySubmeshNamed = named.Count == facts.SubmeshCount;
            var idsOutsideAtlas = new Dictionary<int, HashSet<int>>();
            var copies = 0L;
            foreach (var group in groups)
            {
                if (group.Layout == null)
                {
                    continue;
                }

                if (group.Verdict.Atlas == null)
                {
                    for (var id = 0; id < group.Members.Count; id++)
                    {
                        foreach (var vertex in uses[group.Members[id]].SubmeshVertices)
                        {
                            if (!idsOutsideAtlas.TryGetValue(vertex, out var ids))
                            {
                                ids = new HashSet<int>();
                                idsOutsideAtlas.Add(vertex, ids);
                            }

                            if (ids.Add(id) && ids.Count > 1)
                            {
                                group.OwnBytes += copyBytes;
                                copies++;
                            }
                        }
                    }

                    continue;
                }

                var ownSubmeshes = new HashSet<int>();
                var idsOfRegion = new Dictionary<int, Dictionary<int, HashSet<int>>>();
                for (var id = 0; id < group.Members.Count; id++)
                {
                    var use = uses[group.Members[id]];
                    ownSubmeshes.Add(use.SubmeshIndex);
                    var region = group.Verdict.PlacementOfMember[id];
                    foreach (var vertex in use.SubmeshVertices)
                    {
                        if (!idsOfRegion.TryGetValue(vertex, out var regions))
                        {
                            regions = new Dictionary<int, HashSet<int>>();
                            idsOfRegion.Add(vertex, regions);
                        }

                        if (!regions.TryGetValue(region, out var ids))
                        {
                            ids = new HashSet<int>();
                            regions.Add(region, ids);
                        }

                        ids.Add(id);
                    }
                }

                foreach (var pair in idsOfRegion)
                {
                    var drawnElsewhere = !everySubmeshNamed;
                    foreach (var submesh in submeshesOfVertex[pair.Key])
                    {
                        drawnElsewhere |= !ownSubmeshes.Contains(submesh);
                    }

                    var vertexCopies = (long)pair.Value.Count - (drawnElsewhere ? 0 : 1);
                    foreach (var ids in pair.Value.Values)
                    {
                        vertexCopies += ids.Count - 1;
                    }

                    group.OwnBytes += vertexCopies * copyBytes;
                    copies += vertexCopies;
                }
            }

            return copies;
        }

        private static MergeGroupPlan PlanOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Candidate candidate)
        {
            var idOfUse = new Dictionary<int, int>();
            var firstCaptureOrder = int.MaxValue;
            for (var id = 0; id < candidate.Members.Count; id++)
            {
                idOfUse.Add(
                    candidate.Members[id], candidate.Layout == null ? 0 : id);
                firstCaptureOrder = Math.Min(
                    firstCaptureOrder, uses[candidate.Members[id]].CaptureOrder);
            }

            var verdict = candidate.Verdict;
            return new MergeGroupPlan(
                MergeGroupMode.WithinRenderer,
                candidate.Layout == null
                    ? MergeStage.Canonical
                    : MergeStage.Generated,
                uses[candidate.Members[0]].ShaderRowName,
                candidate.Members,
                idOfUse,
                candidate.Layout,
                verdict == null
                    ? new List<(string Property, MergeTextureRoute Route)>()
                    : verdict.Routes,
                verdict?.Atlas,
                verdict == null ? new List<CapturedAtlasUse>() : verdict.AtlasUses,
                verdict?.TextureBytes ?? 0,
                candidate.OwnBytes,
                candidate.CloneBytes,
                candidate.ChargesClone,
                uses[candidate.Members[0]].MeshInstanceId,
                firstCaptureOrder);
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
