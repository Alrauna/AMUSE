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
    /// sources, and returns a plan. A group lies inside one renderer
    /// (<see cref="MergeGroupMode.WithinRenderer"/>), or spans the
    /// renderers that d4rk is predicted to merge
    /// (<see cref="MergeGroupMode.SharedForD4rk"/>). Spec sections 6.2,
    /// 6.3, 6.4, 6.6 and 6.8.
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
    /// <item>Members that blend or write no depth merge only in
    /// contiguous runs, only above queue 2500, and only when their row
    /// draws one color pass on every light path. Otherwise they refuse
    /// with <see cref="MergeUseRefusal.DrawOrderNotContiguous"/>.
    /// Opaque and cutout members that write depth merge across a break
    /// only with Allow Draw Order Change.</item>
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
    /// <see cref="MergeUseRefusal.TableLimit"/>. An animated table
    /// property never enters the table: it stays one shared uniform or
    /// becomes one uniform per ID, as <see cref="MergeAnimatedPropertyRule"/>
    /// decides (spec section 6.7).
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
    /// Swapped uses join no run. Uses that the same clips swap at the
    /// same key times form a swap group instead
    /// (<see cref="SwapTupleGroups"/>, spec section 6.9, tuple route):
    /// each run of it that draw order allows merges into one slot that
    /// swaps between one material per tuple.
    /// </para>
    /// <para>
    /// Shared groups are planned first, and only under the pending
    /// Standard d4rk presence, which predicts d4rk's merge groups:
    /// </para>
    /// <list type="bullet">
    /// <item>For each predicted group and header class on two or more
    /// renderers, the first run of each renderer that draw order
    /// allows is a candidate. A renderer with a slot property block or
    /// a mesh that another renderer shares takes no part.</item>
    /// <item>A class whose uses blend or write no depth refuses with
    /// <see cref="MergeUseRefusal.BlendedAcrossRenderers"/>, because
    /// d4rk draws its merged mesh in one fixed order.</item>
    /// <item>A live-equal candidate is one canonical group with one
    /// material on every renderer. Any other candidate becomes one
    /// generated group under the stage 2 rules, with IDs unique across
    /// its renderers. A shared group never splits at the table limits.
    /// Per-ID animated uniforms need a use on every renderer of the
    /// predicted group, because the write copies their curves onto
    /// each.</item>
    /// <item>A refused candidate keeps its live-equal uses on two or
    /// more renderers as canonical shared groups. Its other uses go
    /// back to the planning inside their renderer, with the cause as
    /// their refusal when they join no group.</item>
    /// </list>
    /// <para>
    /// d4rk also decides where a generated group may write the ID
    /// (spec section 6.8). A presence that writes UV0.zw, rewrites
    /// every shader, or cannot be predicted refuses every generated
    /// group of the avatar, and canonical groups still run. Under the
    /// Standard presence, d4rk merges only renderers whose UV0 uses zw
    /// alike. So an ID on a renderer d4rk might merge needs a
    /// two-component UV0 on every such renderer, and the write widens
    /// all of them. That widening is one fixed cost, which every
    /// generated group on such a renderer needs and the first one
    /// holds.
    /// </para>
    /// <para>
    /// A canonical-only use joins no generated group, in the same way.
    /// The analysis marks a use so when the Extra Memory budget drops
    /// its generated group, and plans again (spec section 6.3). Such a
    /// use still joins canonical groups under every rule here, and
    /// keeps the refusal that dropped its group when it joins none.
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
        /// The last queue in which Unity sorts the draws of one renderer
        /// like opaque draws, so not always in submesh order.
        /// </summary>
        private const int LastSortedQueue = 2500;

        /// <summary>The suffix of a texture's tiling and offset vector.</summary>
        internal const string TilingSuffix = "_ST";

        /// <summary>The planner input and the caches of one plan.</summary>
        internal sealed class Context
        {
            internal Context(
                IReadOnlyList<CapturedMergeUse> uses,
                IReadOnlyList<CapturedAtlasUse> atlasUses,
                MergePlanSettings settings,
                MergeD4rkSharing d4rk = null,
                IReadOnlyDictionary<int, (MergeUseRefusal Refusal, string Detail)> canonicalOnly = null)
                : this(
                    uses,
                    atlasUses,
                    settings,
                    d4rk,
                    canonicalOnly,
                    new Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>(
                        StringComparer.Ordinal),
                    new Dictionary<(string Row, string Property), bool>())
            {
            }

            private Context(
                IReadOnlyList<CapturedMergeUse> uses,
                IReadOnlyList<CapturedAtlasUse> atlasUses,
                MergePlanSettings settings,
                MergeD4rkSharing d4rk,
                IReadOnlyDictionary<int, (MergeUseRefusal Refusal, string Detail)> canonicalOnly,
                Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)> uniformFacts,
                Dictionary<(string Row, string Property), bool> arraySupport)
            {
                Uses = uses;
                AtlasUses = atlasUses;
                Settings = settings;
                D4rk = d4rk ?? MergeD4rkSharing.None;
                CanonicalOnly = canonicalOnly ??
                                new Dictionary<int, (MergeUseRefusal Refusal, string Detail)>();
                UniformFacts = uniformFacts;
                ArraySupport = arraySupport;
            }

            /// <summary>
            /// The same plan with other evidence per use, such as the
            /// swap targets of one tuple. It shares the caches, because
            /// they depend on the rows only.
            /// </summary>
            internal Context WithUses(
                IReadOnlyList<CapturedMergeUse> uses, IReadOnlyList<CapturedAtlasUse> atlasUses)
            {
                return new Context(
                    uses, atlasUses, Settings, D4rk, CanonicalOnly, UniformFacts, ArraySupport);
            }

            internal IReadOnlyList<CapturedMergeUse> Uses { get; }

            /// <summary>The admitted atlas evidence of each use, or null.</summary>
            internal IReadOnlyList<CapturedAtlasUse> AtlasUses { get; }

            internal MergePlanSettings Settings { get; }

            /// <summary>What the plan must respect about d4rk.</summary>
            internal MergeD4rkSharing D4rk { get; }

            /// <summary>
            /// The uses that join no generated group, each with the
            /// refusal that dropped its generated group in an earlier
            /// plan. They still join canonical groups.
            /// </summary>
            internal IReadOnlyDictionary<int, (MergeUseRefusal Refusal, string Detail)> CanonicalOnly { get; }

            /// <summary>The attested uniform facts of each row, read once per plan.</summary>
            internal readonly Dictionary<string, (LilToonMergeShaderGenerator.UniformFacts Facts, string Unattested)>
                UniformFacts;

            /// <summary>
            /// Whether each row and texture can become an array, read
            /// once per plan, because every answer reads and attests the
            /// sources again.
            /// </summary>
            internal readonly Dictionary<(string Row, string Property), bool> ArraySupport;
        }

        /// <summary>
        /// One planned group of one renderer before it becomes a
        /// <see cref="MergeGroupPlan"/>: a within-renderer group, or the
        /// part of a shared group on one renderer.
        /// </summary>
        internal sealed class Candidate
        {
            internal Candidate(
                List<int> members, MergeTableLayout layout, MergeStageTwoRules.Stage2Verdict verdict)
            {
                Members = members;
                Layout = layout;
                Verdict = layout == null ? null : verdict;
            }

            /// <summary>The use indices of this renderer, in submesh order.</summary>
            internal List<int> Members { get; }

            /// <summary>The table layout, or null for a canonical group.</summary>
            internal MergeTableLayout Layout { get; }

            /// <summary>The stage 2 verdict of a generated group, or null.</summary>
            internal MergeStageTwoRules.Stage2Verdict Verdict { get; }

            /// <summary>The shared group this candidate is a part of, or null.</summary>
            internal SharedGroup Shared { get; set; }

            /// <summary>The tuples of a swap group, or null.</summary>
            internal SwapTupleGroup Tuples { get; set; }

            /// <summary>
            /// The position of the first member in the members of its
            /// group. It is 0 in a within-renderer group.
            /// </summary>
            internal int MemberOffset { get; set; }

            /// <summary>
            /// The ID of the member at <paramref name="position"/>: its
            /// position in the members of its group, or 0 in a canonical
            /// group.
            /// </summary>
            internal int IdOf(int position)
            {
                return Layout == null ? 0 : MemberOffset + position;
            }

            internal long OwnBytes { get; set; }

            internal long CloneBytes { get; set; }

            internal bool ChargesClone { get; set; }
        }

        /// <summary>
        /// One shared-material group across the renderers of one
        /// predicted d4rk merge group, with one part per renderer.
        /// </summary>
        internal sealed class SharedGroup
        {
            internal SharedGroup(
                List<int> members, MergeTableLayout layout, MergeStageTwoRules.Stage2Verdict verdict)
            {
                Members = members;
                Layout = layout;
                Verdict = layout == null ? null : verdict;
            }

            /// <summary>
            /// The use indices renderer by renderer, in the d4rk merge
            /// order, each renderer in submesh order. A use's position
            /// is its ID.
            /// </summary>
            internal List<int> Members { get; }

            internal MergeTableLayout Layout { get; }

            internal MergeStageTwoRules.Stage2Verdict Verdict { get; }

            /// <summary>The part on each renderer, in the order of <see cref="Members"/>.</summary>
            internal List<Candidate> Parts { get; } = new List<Candidate>();

            /// <summary>
            /// The uses of other shared groups whose move keeps this
            /// group's draw order, each with the first use of its group.
            /// </summary>
            internal List<(int Use, int Head)> Dependencies { get; } =
                new List<(int Use, int Head)>();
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
        /// <paramref name="d4rk"/> holds what the plan must respect
        /// about d4rk, with renderer indices in capture order. Each use
        /// in <paramref name="canonicalOnly"/> joins no generated group,
        /// as where no ID can be written, and keeps its refusal there
        /// when it joins no canonical group. Spec section 6.3.
        /// </summary>
        internal static MergePlan Plan(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<CapturedAtlasUse> atlasUses,
            MergeD4rkSharing d4rk,
            MergePlanSettings settings,
            IReadOnlyDictionary<int, (MergeUseRefusal Refusal, string Detail)> canonicalOnly = null)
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

            if (d4rk == null)
            {
                throw new ArgumentNullException(nameof(d4rk));
            }

            var context = new Context(uses, atlasUses, settings, d4rk, canonicalOnly);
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

            foreach (var rendererUses in renderers)
            {
                rendererUses.Sort((left, right) =>
                    uses[left].SubmeshIndex.CompareTo(uses[right].SubmeshIndex));
            }

            var tupleGroups = SwapTupleGroups.Plan(uses);

            var cross = new Dictionary<int, (MergeUseRefusal, string)>();
            var shared = PlanSharedGroups(context, rendererOf, cross);
            var partsOf = new Dictionary<int, List<Candidate>>();
            var taken = new HashSet<int>();
            foreach (var group in shared)
            {
                taken.UnionWith(group.Members);
                foreach (var part in group.Parts)
                {
                    var rendererIndex = uses[part.Members[0]].RendererIndex;
                    if (!partsOf.TryGetValue(rendererIndex, out var parts))
                    {
                        parts = new List<Candidate>();
                        partsOf.Add(rendererIndex, parts);
                    }

                    parts.Add(part);
                }
            }

            var groupsOfRenderer = new List<List<Candidate>>();
            foreach (var rendererUses in renderers)
            {
                partsOf.TryGetValue(uses[rendererUses[0]].RendererIndex, out var parts);
                groupsOfRenderer.Add(GroupsOf(
                    context, rendererUses, refusals, parts, taken, cross, tupleGroups));
            }

            var refusedRenderers = RefuseDifferingSharedMeshes(
                uses, renderers, groupsOfRenderer, refusals);
            foreach (var r in refusedRenderers)
            {
                foreach (var candidate in groupsOfRenderer[r])
                {
                    if (candidate.Shared != null)
                    {
                        throw new InvalidOperationException(
                            "A shared group has a part on a renderer whose mesh" +
                            " another renderer shares.");
                    }
                }
            }

            var widenedMeshes = WidenedMeshes(d4rk);
            MergeAddedBytes.CountAddedBytes(
                uses, renderers, groupsOfRenderer, refusedRenderers, widenedMeshes);

            var widening = widenedMeshes.Count > 0 ? d4rk.WideningBytes : 0;
            var wideningCharged = false;
            var emitted = new HashSet<SharedGroup>();
            var groups = new List<MergeGroupPlan>();
            for (var r = 0; r < renderers.Count; r++)
            {
                if (refusedRenderers.Contains(r))
                {
                    continue;
                }

                foreach (var candidate in groupsOfRenderer[r])
                {
                    if (candidate.Shared != null && !emitted.Add(candidate.Shared))
                    {
                        continue;
                    }

                    var parts = candidate.Shared == null
                        ? new List<Candidate> { candidate }
                        : candidate.Shared.Parts;
                    var widens = widening > 0 && candidate.Layout != null &&
                                 WritesWidenedMesh(uses, widenedMeshes, parts);
                    groups.Add(PlanOf(
                        uses,
                        candidate.Shared?.Members ?? candidate.Members,
                        candidate.Layout,
                        candidate.Verdict,
                        parts,
                        candidate.Shared == null
                            ? MergeGroupMode.WithinRenderer
                            : MergeGroupMode.SharedForD4rk,
                        widens ? widening : 0,
                        widens && !wideningCharged,
                        candidate.Shared?.Dependencies,
                        candidate.Tuples));
                    wideningCharged |= widens;
                }
            }

            refusals.Sort((left, right) =>
                left.UseIndex.CompareTo(right.UseIndex));
            return new MergePlan(groups, refusals);
        }

        /// <summary>
        /// The meshes whose UV0 widening the d4rk fixed cost holds, so
        /// the clone of each counts only the rest of its growth. Empty
        /// unless that cost applies.
        /// </summary>
        private static HashSet<int> WidenedMeshes(MergeD4rkSharing d4rk)
        {
            var meshes = new HashSet<int>();
            if (d4rk.UvRefusalDetail != null)
            {
                return meshes;
            }

            foreach (var renderer in d4rk.IdChannelRenderers.Values)
            {
                meshes.Add(renderer.MeshInstanceId);
            }

            return meshes;
        }

        /// <summary>
        /// Whether a part writes a mesh whose UV0 widening the d4rk
        /// fixed cost holds, so the group needs that cost.
        /// </summary>
        private static bool WritesWidenedMesh(
            IReadOnlyList<CapturedMergeUse> uses,
            HashSet<int> widenedMeshes,
            List<Candidate> parts)
        {
            foreach (var part in parts)
            {
                if (widenedMeshes.Contains(uses[part.Members[0]].MeshInstanceId))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Null when a generated group of the members may write the
        /// material ID, otherwise the refusal and its detail: d4rk
        /// writes or rewrites what the ID needs, or its behavior is
        /// unknown, or a member renderer is one d4rk might merge while a
        /// renderer d4rk might merge cannot take a widened UV0. Spec
        /// sections 6.2 and 6.8.
        /// </summary>
        internal static (MergeUseRefusal Refusal, string Detail)? IdChannelRefusal(
            Context context, List<int> members)
        {
            var d4rk = context.D4rk;
            if (d4rk.GeneratedRefusal != MergeUseRefusal.None)
            {
                return (d4rk.GeneratedRefusal, d4rk.GeneratedDetail);
            }

            if (d4rk.UvRefusalDetail == null)
            {
                return null;
            }

            foreach (var index in members)
            {
                if (d4rk.IdChannelRenderers.ContainsKey(context.Uses[index].RendererIndex))
                {
                    return (MergeUseRefusal.IdChannelWouldChangeD4rkMerge, d4rk.UvRefusalDetail);
                }
            }

            return null;
        }

        /// <summary>
        /// Null when every member may join a generated group, otherwise
        /// the refusal of the first member that may join only canonical
        /// groups (<see cref="Context.CanonicalOnly"/>).
        /// </summary>
        internal static (MergeUseRefusal Refusal, string Detail)? CanonicalOnlyRefusal(
            Context context, List<int> members)
        {
            foreach (var index in members)
            {
                if (context.CanonicalOnly.TryGetValue(index, out var refusal))
                {
                    return refusal;
                }
            }

            return null;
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

        // --- one renderer ------------------------------------------------

        /// <summary>
        /// The groups of one renderer, ordered by their first submesh:
        /// its parts of shared groups, then the within-renderer groups
        /// of its other uses. Every use of the renderer that joins no
        /// group gets at most one refusal in <paramref name="refusals"/>.
        /// A refusal from shared planning in <paramref name="cross"/>
        /// names the cause only when the renderer itself has none.
        /// </summary>
        private static List<Candidate> GroupsOf(
            Context context,
            List<int> rendererUses,
            List<(int UseIndex, MergeUseRefusal Refusal, string Detail)> refusals,
            List<Candidate> sharedParts,
            HashSet<int> taken,
            Dictionary<int, (MergeUseRefusal, string)> cross,
            IReadOnlyList<SwapTupleGroup> tupleGroups)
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
                if (taken.Contains(index))
                {
                    continue;
                }

                if (!classOf.TryGetValue(use.HeaderKey, out var members))
                {
                    members = new List<int>();
                    classOf.Add(use.HeaderKey, members);
                    classes.Add(members);
                }

                members.Add(index);
            }

            var plan = new RendererPlan();
            if (sharedParts != null)
            {
                plan.Groups.AddRange(sharedParts);
            }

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

            PlanSwapGroups(context, rendererUses, useOfSubmesh, blockSlots, tupleGroups, plan);

            RefuseGroupsThatMoveASlotBlock(uses, plan, blockSlots);
            if (sharedParts != null && plan.Groups.Count < sharedParts.Count)
            {
                throw new InvalidOperationException(
                    "A shared group has a part on a renderer with its own" +
                    " property block on a slot.");
            }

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
                    plan.Ordinary.TryGetValue(index, out refusal) ||
                    cross.TryGetValue(index, out refusal))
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
                        refusals.Add(MergeHeaderDifference.HeaderRefusal(index, uses[index], uses[other]));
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
        /// Plans the swap groups of one renderer (spec section 6.9,
        /// tuple route). A group that a clip swaps only in part refuses
        /// every use. Otherwise each run that draw order allows, among
        /// the uses without their own property block, becomes one
        /// group, or refuses every use of the run with the cause from
        /// <see cref="SwapTupleGroups.PlanRun"/>.
        /// </summary>
        private static void PlanSwapGroups(
            Context context,
            List<int> rendererUses,
            Dictionary<int, int> useOfSubmesh,
            IReadOnlyList<int> blockSlots,
            IReadOnlyList<SwapTupleGroup> tupleGroups,
            RendererPlan plan)
        {
            var uses = context.Uses;
            foreach (var group in tupleGroups)
            {
                if (uses[group.UseIndices[0]].RendererIndex != uses[rendererUses[0]].RendererIndex)
                {
                    continue;
                }

                if (group.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in group.UseIndices)
                    {
                        plan.Stage2[index] = (group.Refusal, group.Detail);
                    }

                    continue;
                }

                var members = WithoutSlotBlocks(
                    uses, new List<int>(group.UseIndices), blockSlots, plan.Ordinary);
                if (members.Count < 2)
                {
                    continue;
                }

                foreach (var run in RunsOf(
                    uses, useOfSubmesh, members, context.Settings, plan.Ordinary))
                {
                    var (candidate, refusal, detail) = SwapTupleGroups.PlanRun(context, group, run);
                    if (candidate != null)
                    {
                        plan.Groups.Add(candidate);
                        continue;
                    }

                    if (refusal == MergeUseRefusal.None)
                    {
                        continue;
                    }

                    foreach (var index in run)
                    {
                        plan.Stage2[index] = (refusal, detail);
                    }
                }
            }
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
            var verdict = MergeStageTwoRules.Stage2(context, run);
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

            // Every piece lies on the same renderer, so the run decides.
            var idRefusal = IdChannelRefusal(context, run);
            if (idRefusal != null)
            {
                foreach (var index in run)
                {
                    plan.Stage2[index] = idRefusal.Value;
                }

                AddCanonicalFallback(uses, useOfSubmesh, run, settings, plan);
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
                if (!FallBackWhenCanonicalOnly(context, useOfSubmesh, run, plan))
                {
                    plan.Groups.Add(new Candidate(run, LayoutOf(run, verdict), verdict));
                }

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
                            MergeStageTwoRules.TableLimitDetail(largestIdCount, verdict.Entries.Count));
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
                var pieceVerdict = MergeStageTwoRules.Stage2(context, piece);
                if (pieceVerdict.Refusal != MergeUseRefusal.None)
                {
                    foreach (var index in piece)
                    {
                        plan.Stage2[index] = (pieceVerdict.Refusal, pieceVerdict.Detail);
                    }

                    AddCanonicalFallback(uses, useOfSubmesh, piece, settings, plan);
                    continue;
                }

                if (pieceVerdict.NeedsGeneration &&
                    FallBackWhenCanonicalOnly(context, useOfSubmesh, piece, plan))
                {
                    continue;
                }

                plan.Groups.Add(
                    new Candidate(piece, LayoutOf(piece, pieceVerdict), pieceVerdict));
            }
        }

        /// <summary>
        /// When a member may join no generated group, records its
        /// refusal for every member, keeps the live-equal members
        /// together as canonical groups where draw order allows, and
        /// returns true.
        /// </summary>
        private static bool FallBackWhenCanonicalOnly(
            Context context,
            Dictionary<int, int> useOfSubmesh,
            List<int> members,
            RendererPlan plan)
        {
            var refusal = CanonicalOnlyRefusal(context, members);
            if (refusal == null)
            {
                return false;
            }

            foreach (var index in members)
            {
                plan.Stage2[index] = refusal.Value;
            }

            AddCanonicalFallback(context.Uses, useOfSubmesh, members, context.Settings, plan);
            return true;
        }

        /// <summary>
        /// The table layout of the members, or null when one material
        /// renders every member: no table entry, no array and no atlas
        /// page.
        /// </summary>
        private static MergeTableLayout LayoutOf(
            List<int> members, MergeStageTwoRules.Stage2Verdict verdict)
        {
            return !verdict.NeedsGeneration
                ? null
                : new MergeTableLayout(
                    members.Count,
                    verdict.Entries,
                    verdict.ArrayTextures,
                    verdict.PerIdAnimated,
                    verdict.SharedAnimated);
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

        // --- shared groups for d4rk ------------------------------------------

        /// <summary>
        /// The shared-material groups of every predicted d4rk merge
        /// group (spec sections 6.2 and 6.4). Inside one predicted
        /// group, the unswapped uses of one header on two or more
        /// renderers form one candidate: on each renderer, its first run
        /// that draw order allows, so the part merges like a
        /// within-renderer group. A renderer with its own property block
        /// on a slot, or whose mesh another renderer shares, takes no
        /// part, because a refusal there would split the group. Only
        /// opaque and cutout uses that write depth share across
        /// renderers, because d4rk draws its merged mesh in a fixed
        /// order. A candidate whose uses are all live-equal is canonical.
        /// Any other becomes a generated group under the stage 2 rules,
        /// with one ID per use across its renderers. A candidate that
        /// cannot be generated keeps its live-equal uses together as
        /// canonical shared groups, and its other uses go back to the
        /// within-renderer planning, with the cause in
        /// <paramref name="cross"/>.
        /// </summary>
        private static List<SharedGroup> PlanSharedGroups(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            var uses = context.Uses;
            var result = new List<SharedGroup>();
            if (context.D4rk.Groups.Count == 0)
            {
                return result;
            }

            var renderersOfMesh = new Dictionary<int, int>();
            foreach (var rendererUses in rendererOf.Values)
            {
                var mesh = uses[rendererUses[0]].MeshInstanceId;
                renderersOfMesh.TryGetValue(mesh, out var count);
                renderersOfMesh[mesh] = count + 1;
            }

            foreach (var predicted in context.D4rk.Groups)
            {
                // The place of each renderer in d4rk merge order, and the
                // place where d4rk draws the slot of each use that an
                // earlier shared group of this predicted group holds.
                var order = new D4rkOrder(predicted);

                // Each header class holds, renderer by renderer in d4rk
                // merge order, the uses of that renderer in submesh order.
                var classes = new List<List<List<int>>>();
                var classOf = new Dictionary<string, List<List<int>>>(StringComparer.Ordinal);
                foreach (var rendererIndex in predicted.RendererIndices)
                {
                    if (!rendererOf.TryGetValue(rendererIndex, out var rendererUses))
                    {
                        continue;
                    }

                    var head = uses[rendererUses[0]];
                    if (head.PropertyBlockSlots.Count > 0 ||
                        renderersOfMesh[head.MeshInstanceId] > 1)
                    {
                        continue;
                    }

                    foreach (var index in rendererUses)
                    {
                        if (uses[index].Swapped)
                        {
                            continue;
                        }

                        if (!classOf.TryGetValue(uses[index].HeaderKey, out var perRenderer))
                        {
                            perRenderer = new List<List<int>>();
                            classOf.Add(uses[index].HeaderKey, perRenderer);
                            classes.Add(perRenderer);
                        }

                        if (perRenderer.Count == 0 ||
                            uses[perRenderer[perRenderer.Count - 1][0]].RendererIndex != rendererIndex)
                        {
                            perRenderer.Add(new List<int>());
                        }

                        perRenderer[perRenderer.Count - 1].Add(index);
                    }
                }

                foreach (var perRenderer in classes)
                {
                    if (perRenderer.Count < 2)
                    {
                        continue;
                    }

                    var any = uses[perRenderer[0][0]];
                    if (any.Blended || !any.ZWrite)
                    {
                        RefuseAcrossRenderers(uses, perRenderer, cross);
                        continue;
                    }

                    var members = new List<int>();
                    foreach (var onRenderer in perRenderer)
                    {
                        members.AddRange(FirstRun(
                            uses, rendererOf[uses[onRenderer[0]].RendererIndex],
                            onRenderer, context.Settings));
                    }

                    members = KeepD4rkDrawOrder(
                        context, rendererOf, order, members, false, cross, out var dependencies);
                    if (RendererCountOf(uses, members) < 2)
                    {
                        continue;
                    }

                    FormShared(context, rendererOf, order, members, dependencies, result, cross);
                }
            }

            return result;
        }

        /// <summary>
        /// Records <see cref="MergeUseRefusal.BlendedAcrossRenderers"/>
        /// for every use of a header class whose uses blend or write no
        /// depth, naming a use of the class on another renderer.
        /// </summary>
        private static void RefuseAcrossRenderers(
            IReadOnlyList<CapturedMergeUse> uses,
            List<List<int>> perRenderer,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            for (var r = 0; r < perRenderer.Count; r++)
            {
                var other = uses[perRenderer[r == 0 ? 1 : 0][0]];
                foreach (var index in perRenderer[r])
                {
                    var use = uses[index];
                    AddFirst(
                        cross,
                        index,
                        MergeUseRefusal.BlendedAcrossRenderers,
                        (use.Blended ? "The slot blends" : "The slot does not write depth") +
                        ", and slot " + Text(other.SlotIndex) + " of renderer '" +
                        other.RendererPath + "' has the same settings. d4rk merges" +
                        " both renderers and would draw such slots in a fixed order," +
                        " so they never share a material across renderers.");
                }
            }
        }

        /// <summary>
        /// The first run of <paramref name="members"/> on one renderer
        /// that draw order allows, of one member or more.
        /// </summary>
        private static List<int> FirstRun(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            List<int> members,
            MergePlanSettings settings)
        {
            if (settings.AllowDrawOrderChange)
            {
                return new List<int>(members);
            }

            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var run = new List<int> { members[0] };
            for (var m = 1; m < members.Count; m++)
            {
                if (BreakingSubmesh(uses, useOfSubmesh, members[m - 1], members[m]) >= 0)
                {
                    break;
                }

                run.Add(members[m]);
            }

            return run;
        }

        /// <summary>
        /// Where d4rk draws the slots of one predicted group: the rank of
        /// each renderer in d4rk merge order, and, for each use of a
        /// shared group formed so far, the place of its joined slot with
        /// the first use of its group.
        /// </summary>
        private sealed class D4rkOrder
        {
            internal D4rkOrder(D4rkPredictedGroup predicted)
            {
                Predicted = predicted;
                for (var rank = 0; rank < predicted.RendererIndices.Count; rank++)
                {
                    RankOf[predicted.RendererIndices[rank]] = rank;
                }
            }

            internal D4rkPredictedGroup Predicted { get; }

            internal Dictionary<int, int> RankOf { get; } = new Dictionary<int, int>();

            internal Dictionary<int, (int Rank, int Submesh, int Head)> Placed { get; } =
                new Dictionary<int, (int Rank, int Submesh, int Head)>();
        }

        /// <summary>
        /// Forms the shared group of <paramref name="members"/>, which
        /// lie on two or more renderers of the predicted group,
        /// renderer by renderer, whose draw order relies on
        /// <paramref name="dependencies"/>. On a refusal it keeps the
        /// live-equal uses on two or more renderers together as
        /// canonical shared groups where d4rk keeps the draw order, and
        /// records the cause for every member. Each group it forms
        /// enters the placements of <paramref name="order"/>.
        /// </summary>
        private static void FormShared(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            List<int> members,
            List<(int Use, int Head)> dependencies,
            List<SharedGroup> result,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            var uses = context.Uses;
            if (AllLiveEqual(uses, members))
            {
                AddCanonical(context, rendererOf, order, members, result, cross);
                return;
            }

            var verdict = MergeStageTwoRules.Stage2(context, members);
            (MergeUseRefusal Refusal, string Detail)? refusal = null;
            if (verdict.Refusal != MergeUseRefusal.None)
            {
                refusal = (verdict.Refusal, verdict.Detail);
            }
            else if (verdict.NeedsGeneration)
            {
                refusal = CanonicalOnlyRefusal(context, members) ??
                          IdChannelRefusal(context, members) ??
                          SharedTableRefusal(members, verdict) ??
                          PerIdRendererRefusal(context, order.Predicted, members, verdict);
            }

            if (refusal == null)
            {
                if (verdict.NeedsGeneration)
                {
                    AddShared(
                        uses, order, result,
                        SharedOf(uses, members, LayoutOf(members, verdict), verdict),
                        dependencies);
                }
                else
                {
                    AddCanonical(context, rendererOf, order, members, result, cross);
                }

                return;
            }

            foreach (var index in members)
            {
                AddFirst(cross, index, refusal.Value.Refusal, refusal.Value.Detail);
            }

            var liveClasses = new List<List<int>>();
            var liveClassOf = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (var index in members)
            {
                if (!liveClassOf.TryGetValue(uses[index].LiveValueKey, out var liveClass))
                {
                    liveClass = new List<int>();
                    liveClassOf.Add(uses[index].LiveValueKey, liveClass);
                    liveClasses.Add(liveClass);
                }

                liveClass.Add(index);
            }

            foreach (var liveClass in liveClasses)
            {
                var canonical = new List<int>();
                var start = 0;
                while (start < liveClass.Count)
                {
                    var rendererIndex = uses[liveClass[start]].RendererIndex;
                    var end = start;
                    while (end < liveClass.Count &&
                           uses[liveClass[end]].RendererIndex == rendererIndex)
                    {
                        end++;
                    }

                    canonical.AddRange(FirstRun(
                        uses, rendererOf[rendererIndex],
                        liveClass.GetRange(start, end - start), context.Settings));
                    start = end;
                }

                if (RendererCountOf(uses, canonical) >= 2)
                {
                    AddCanonical(context, rendererOf, order, canonical, result, cross);
                }
            }
        }

        /// <summary>
        /// Adds the canonical shared group of the members that keep
        /// their draw order, when they still lie on two or more
        /// renderers. The group draws the material of one of its uses,
        /// so d4rk may start its joined slot at an equal material
        /// ahead of the group.
        /// </summary>
        private static void AddCanonical(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            List<int> members,
            List<SharedGroup> result,
            Dictionary<int, (MergeUseRefusal, string)> cross)
        {
            var kept = KeepD4rkDrawOrder(
                context, rendererOf, order, members, true, cross, out var dependencies);
            if (RendererCountOf(context.Uses, kept) >= 2)
            {
                AddShared(context.Uses, order, result, SharedOf(context.Uses, kept, null, null), dependencies);
            }
        }

        /// <summary>
        /// Adds the group with the placements it relies on, and places
        /// each of its uses where d4rk draws the joined slot: at the
        /// first use of the group in d4rk merge order. d4rk may draw a
        /// canonical group earlier, which only moves it further ahead.
        /// </summary>
        private static void AddShared(
            IReadOnlyList<CapturedMergeUse> uses,
            D4rkOrder order,
            List<SharedGroup> result,
            SharedGroup group,
            List<(int Use, int Head)> dependencies)
        {
            group.Dependencies.AddRange(dependencies);
            var head = group.Members[0];
            var place = (order.RankOf[uses[head].RendererIndex], uses[head].SubmeshIndex, head);
            foreach (var index in group.Members)
            {
                order.Placed.Add(index, place);
            }

            result.Add(group);
        }

        private static int RendererCountOf(IReadOnlyList<CapturedMergeUse> uses, List<int> members)
        {
            var count = 0;
            for (var m = 0; m < members.Count; m++)
            {
                if (m == 0 || uses[members[m]].RendererIndex != uses[members[m - 1]].RendererIndex)
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// The members whose draw order d4rk keeps once it merges the
        /// renderers, renderer by renderer, and in
        /// <paramref name="dependencies"/> the uses of earlier shared
        /// groups whose move that relies on. d4rk joins equal slots by
        /// first match and draws each joined slot where its first slot
        /// sits in the merged mesh. The skinned merge appends the
        /// submeshes of each renderer in merge order
        /// (<c>d4rkAvatarOptimizer.cs:6468-6480</c>). Then
        /// <c>CombineAndOptimizeMaterials</c> (<c>:5656</c>) matches the
        /// slots by first match (<c>FindAllMergeAbleMaterials</c>,
        /// <c>:5526-5555</c>) and builds one submesh per match group in
        /// first-seen order (<c>:5721</c>).
        /// <para>
        /// So the part on every later renderer moves to the place of
        /// the first member, ahead of every slot before it on its own
        /// renderer. That keeps the draw order only when each such slot
        /// is a captured, unswapped use of another queue, or one that an
        /// earlier shared group already moves ahead of that place. The
        /// group then depends on that earlier group, and refuses
        /// whenever that group does not form. The order between
        /// renderers already changes with the camera.
        /// </para>
        /// <para>
        /// A <paramref name="canonical"/> group draws the material of
        /// one of its uses. When a slot ahead of the first member may
        /// hold an equal material (d4rk joins equal materials,
        /// <c>CanCombineMaterialsError</c>, <c>:5364-5398</c>), d4rk may
        /// start the joined slot there, so no place is known: every
        /// part, the first one too, must keep its order without relying
        /// on any placement.
        /// </para>
        /// <para>
        /// A part that fails refuses with
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> in
        /// <paramref name="cross"/>. With Allow Draw Order Change on,
        /// every member stays, because shared groups hold opaque and
        /// cutout uses only.
        /// </para>
        /// </summary>
        private static List<int> KeepD4rkDrawOrder(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            List<int> members,
            bool canonical,
            Dictionary<int, (MergeUseRefusal, string)> cross,
            out List<(int Use, int Head)> dependencies)
        {
            dependencies = new List<(int Use, int Head)>();
            if (context.Settings.AllowDrawOrderChange)
            {
                return members;
            }

            var uses = context.Uses;
            var head = uses[members[0]];
            var earlierStart = canonical
                ? EqualMaterialAhead(context, rendererOf, order, members[0])
                : null;
            var target = earlierStart == null
                ? (Rank: order.RankOf[head.RendererIndex], Submesh: head.SubmeshIndex)
                : (Rank: -1, Submesh: -1);
            var kept = new List<int>(members.Count);
            var start = 0;
            while (start < members.Count)
            {
                var rendererIndex = uses[members[start]].RendererIndex;
                var end = start;
                while (end < members.Count && uses[members[end]].RendererIndex == rendererIndex)
                {
                    end++;
                }

                var relied = new List<(int Use, int Head)>();
                var breaking = start == 0 && earlierStart == null
                    ? -1
                    : SubmeshDrawnAfterAMovedPart(
                        uses, rendererOf[rendererIndex], order.Placed, target, members[start], relied);
                if (breaking < 0)
                {
                    kept.AddRange(members.GetRange(start, end - start));
                    dependencies.AddRange(relied);
                }
                else
                {
                    var detail = earlierStart == null
                        ? "d4rk merges this renderer with renderer '" + head.RendererPath +
                          "' and would draw the shared slot where slot " + Text(head.SlotIndex) +
                          " of that renderer draws."
                        : "d4rk merges this renderer with renderer '" + earlierStart.Value.Path +
                          "', whose slot " + Text(earlierStart.Value.Slot) + " may hold a" +
                          " material equal to the shared one, so d4rk may draw the shared" +
                          " slot there.";
                    for (var m = start; m < end; m++)
                    {
                        AddFirst(
                            cross,
                            members[m],
                            MergeUseRefusal.DrawOrderNotContiguous,
                            detail + " Submesh " + Text(breaking) + " of this renderer would" +
                            " then draw after it, not before. Allow Draw Order Change is off.");
                    }
                }

                start = end;
            }

            return kept;
        }

        /// <summary>
        /// The first slot in d4rk merge order ahead of the use
        /// <paramref name="head"/> that may hold a material equal to its
        /// material, or null when none may. A captured unswapped use may
        /// when its shader and live values equal the head's, because
        /// equal content needs equal live values. A slot without a
        /// captured use may when its shader is the head's, or when
        /// AMUSE knows no shader for it.
        /// </summary>
        private static (string Path, int Slot)? EqualMaterialAhead(
            Context context,
            Dictionary<int, List<int>> rendererOf,
            D4rkOrder order,
            int head)
        {
            var uses = context.Uses;
            var headUse = uses[head];
            var headRank = order.RankOf[headUse.RendererIndex];
            for (var rank = 0; rank <= headRank; rank++)
            {
                var rendererIndex = order.Predicted.RendererIndices[rank];
                var useOfSlot = new Dictionary<int, int>();
                var slotCount = 0;
                string path = null;
                if (rendererOf.TryGetValue(rendererIndex, out var rendererUses))
                {
                    foreach (var index in rendererUses)
                    {
                        useOfSlot[uses[index].SlotIndex] = index;
                        slotCount = Math.Max(slotCount, uses[index].SubmeshCount);
                        path = uses[index].RendererPath;
                    }
                }

                var shaders = context.D4rk.SlotShadersOf(rendererIndex);
                if (shaders != null)
                {
                    slotCount = shaders.Count;
                }

                if (path == null)
                {
                    path = context.D4rk.IdChannelRenderers.TryGetValue(rendererIndex, out var facts)
                        ? facts.Path
                        : string.Empty;
                }

                var limit = rank == headRank ? headUse.SlotIndex : Math.Max(slotCount, 1);
                for (var slot = 0; slot < limit; slot++)
                {
                    bool mayEqual;
                    if (useOfSlot.TryGetValue(slot, out var other))
                    {
                        mayEqual = !uses[other].Swapped &&
                                   string.Equals(uses[other].ShaderRowName, headUse.ShaderRowName, StringComparison.Ordinal) &&
                                   string.Equals(uses[other].LiveValueKey, headUse.LiveValueKey, StringComparison.Ordinal);
                    }
                    else
                    {
                        mayEqual = shaders == null || slot >= shaders.Count ||
                                   string.Equals(shaders[slot], headUse.ShaderRowName, StringComparison.Ordinal);
                    }

                    if (mayEqual)
                    {
                        return (path, slot);
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// The first submesh before <paramref name="first"/> on its
        /// renderer whose draw d4rk would move after the part that
        /// moves to <paramref name="target"/>, or -1 when none would.
        /// Each earlier slot that a shared group moves ahead of the
        /// target enters <paramref name="relied"/>.
        /// </summary>
        private static int SubmeshDrawnAfterAMovedPart(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> rendererUses,
            Dictionary<int, (int Rank, int Submesh, int Head)> placed,
            (int Rank, int Submesh) target,
            int first,
            List<(int Use, int Head)> relied)
        {
            var useOfSubmesh = new Dictionary<int, int>();
            foreach (var index in rendererUses)
            {
                useOfSubmesh[uses[index].SubmeshIndex] = index;
            }

            var queue = uses[first].RenderQueue;
            for (var submesh = 0; submesh < uses[first].SubmeshIndex; submesh++)
            {
                if (!useOfSubmesh.TryGetValue(submesh, out var before))
                {
                    return submesh;
                }

                if (uses[before].Swapped || uses[before].RenderQueue == queue)
                {
                    if (placed.TryGetValue(before, out var place) &&
                        (place.Rank < target.Rank ||
                         (place.Rank == target.Rank && place.Submesh < target.Submesh)))
                    {
                        relied.Add((before, place.Head));
                        continue;
                    }

                    return submesh;
                }
            }

            return -1;
        }

        /// <summary>
        /// The shared group of the members with one part per renderer.
        /// </summary>
        private static SharedGroup SharedOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            MergeTableLayout layout,
            MergeStageTwoRules.Stage2Verdict verdict)
        {
            var group = new SharedGroup(members, layout, verdict);
            var start = 0;
            while (start < members.Count)
            {
                var rendererIndex = uses[members[start]].RendererIndex;
                var end = start;
                while (end < members.Count && uses[members[end]].RendererIndex == rendererIndex)
                {
                    end++;
                }

                group.Parts.Add(new Candidate(
                    members.GetRange(start, end - start), layout, verdict)
                {
                    Shared = group,
                    MemberOffset = start,
                });
                start = end;
            }

            return group;
        }

        /// <summary>
        /// The table limit of a shared group, or null when its IDs fit.
        /// A shared group never splits, because each part takes the
        /// place of one run of its renderer.
        /// </summary>
        private static (MergeUseRefusal Refusal, string Detail)? SharedTableRefusal(
            List<int> members, MergeStageTwoRules.Stage2Verdict verdict)
        {
            var largestIdCount = verdict.Entries.Count == 0
                ? MergeTableLayout.MaximumIdCount
                : Math.Min(
                    MergeTableLayout.MaximumIdCount,
                    MergeTableLayout.MaximumTableBytes / (verdict.Entries.Count * 16));
            if (members.Count <= largestIdCount)
            {
                return null;
            }

            return (MergeUseRefusal.TableLimit,
                "The slots that share a material across the renderers d4rk merges" +
                " need " + Text(members.Count) + " IDs. A merge group holds at most " +
                Text(largestIdCount) + " when " + Text(verdict.Entries.Count) +
                (verdict.Entries.Count == 1 ? " property differs." : " properties differ."));
        }

        /// <summary>
        /// Null unless the group has per-ID animated uniforms and either
        /// a renderer of the predicted group holds none of its uses, or
        /// a renderer that d4rk might merge outside the predicted group
        /// animates one of those properties. The write copies the curves
        /// of those uniforms onto every renderer of the predicted group,
        /// so that d4rk still finds the same curves on each (spec section
        /// 6.7). AMUSE proves the curves equal only on renderers that
        /// hold a use of the group. The prediction reads the clips of
        /// every controller, a superset of d4rk's clips, so d4rk may
        /// merge another renderer with the group. If that renderer
        /// animates the property, the new curves would differ there, and
        /// d4rk would stop merging it
        /// (<c>RenderersHaveSameAnimationCurves</c>,
        /// <c>d4rkAvatarOptimizer.cs:1804-1820</c>).
        /// </summary>
        private static (MergeUseRefusal Refusal, string Detail)? PerIdRendererRefusal(
            Context context,
            D4rkPredictedGroup predicted,
            List<int> members,
            MergeStageTwoRules.Stage2Verdict verdict)
        {
            if (verdict.PerIdAnimated.Count == 0)
            {
                return null;
            }

            var holding = new HashSet<int>();
            foreach (var index in members)
            {
                holding.Add(context.Uses[index].RendererIndex);
            }

            foreach (var rendererIndex in predicted.RendererIndices)
            {
                if (!holding.Contains(rendererIndex))
                {
                    return (MergeUseRefusal.AnimatedPropertyNotAdmitted,
                        "An animation drives '" + verdict.PerIdAnimated[0] + "', and it" +
                        " differs between the slots. d4rk merges another renderer" +
                        " with these, which holds none of the slots, so AMUSE cannot" +
                        " prove that its curves match.");
                }
            }

            var d4rk = context.D4rk;
            foreach (var pair in d4rk.IdChannelRenderers)
            {
                if (Contains(predicted.RendererIndices, pair.Key))
                {
                    continue;
                }

                foreach (var property in verdict.PerIdAnimated)
                {
                    if (d4rk.Animates(pair.Key, property))
                    {
                        return (MergeUseRefusal.AnimatedPropertyNotAdmitted,
                            "An animation drives '" + property + "', and it differs" +
                            " between the slots. d4rk might also merge renderer '" +
                            pair.Value.Path + "', which animates it too. Its curves" +
                            " would then differ from the curves AMUSE writes, so d4rk" +
                            " would stop merging it.");
                    }
                }
            }

            return null;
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
        /// <para>
        /// Members that blend or write no depth see what drew before
        /// them, so their draw order decides the pixels. They merge
        /// only in contiguous runs, and only under
        /// <see cref="OrderSensitiveRefusal"/>'s conditions. Otherwise
        /// every member refuses. Members share one header, so they
        /// share the row, the queue and the render state.
        /// </para>
        /// </summary>
        private static List<List<int>> RunsOf(
            IReadOnlyList<CapturedMergeUse> uses,
            Dictionary<int, int> useOfSubmesh,
            List<int> members,
            MergePlanSettings settings,
            Dictionary<int, (MergeUseRefusal, string)> refused)
        {
            var runs = new List<List<int>>();
            var head = uses[members[0]];
            if (head.Blended || !head.ZWrite)
            {
                var detail = OrderSensitiveRefusal(head);
                if (detail != null)
                {
                    foreach (var index in members)
                    {
                        AddFirst(
                            refused,
                            index,
                            MergeUseRefusal.DrawOrderNotContiguous,
                            detail);
                    }

                    return runs;
                }
            }
            else if (settings.AllowDrawOrderChange)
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
        /// Null when a use that blends or writes no depth may merge in
        /// a contiguous run, otherwise the detail of its refusal. Two
        /// conditions must hold (the 2026-12-17 entry "Blended merges"
        /// in the "Merging" section of <c>docs/decisions.md</c>):
        /// <list type="bullet">
        /// <item>The queue is above <see cref="LastSortedQueue"/>. In
        /// queue 2500 and below Unity can draw the submeshes of one
        /// renderer in another order than submesh order, so the order
        /// before the merge is unknown. Measured with the merge end to
        /// end fixtures on Unity 6000.0.67f1.</item>
        /// <item>The row draws exactly one color pass on every light
        /// path (<see cref="CapturedMergeUse.DrawsOneColorPass"/>).
        /// Unity draws every pass of one submesh before the next
        /// submesh, so a merged submesh would draw the first pass of
        /// every member before the second pass of any.</item>
        /// </list>
        /// </summary>
        private static string OrderSensitiveRefusal(CapturedMergeUse use)
        {
            var what = use.Blended
                ? "The slot blends."
                : "The slot does not write depth.";
            if (use.RenderQueue <= LastSortedQueue)
            {
                return what + " Its render queue is " + Text(use.RenderQueue) +
                       ". In queue 2500 and below, Unity can draw the" +
                       " mesh parts of one renderer out of their order." +
                       " Such a slot merges only above queue 2500.";
            }

            if (!use.DrawsOneColorPass)
            {
                return what + " Its shader draws more than one color pass." +
                       " A merge would draw the first pass of every slot" +
                       " before the second pass of any slot.";
            }

            return null;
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
                   (use.Blended || !use.ZWrite
                       ? " Slots that blend or write no depth merge only" +
                         " when no other draw can sit between them."
                       : " Allow Draw Order Change is off.");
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
                for (var position = 0; position < group.Members.Count; position++)
                {
                    var submesh = Text(uses[group.Members[position]].SubmeshIndex);
                    if (group.Layout != null)
                    {
                        submesh += ":" + Text(group.IdOf(position));
                    }

                    if (group.Verdict?.Atlas != null)
                    {
                        submesh += "@" + RegionText(group.Verdict, group.IdOf(position));
                    }

                    submeshes.Add(submesh);
                }

                parts.Add(
                    (group.Layout == null ? "C" : "G") + string.Join(",", submeshes));
            }

            return string.Join(";", parts);
        }

        /// <summary>The UV0 map of one member onto its atlas page, as text.</summary>
        private static string RegionText(MergeStageTwoRules.Stage2Verdict verdict, int member)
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
        /// The plan of one group from its parts. A within-renderer group
        /// has one part. Its own bytes are the bytes of its parts and of
        /// its pages and arrays, with its own table, or the table of
        /// each tuple in a swap group. It needs the clone of
        /// each mesh a generated part writes, and the UV0 widening of
        /// the renderers d4rk might merge when
        /// <paramref name="widening"/> is not 0.
        /// </summary>
        private static MergeGroupPlan PlanOf(
            IReadOnlyList<CapturedMergeUse> uses,
            List<int> members,
            MergeTableLayout layout,
            MergeStageTwoRules.Stage2Verdict verdict,
            List<Candidate> parts,
            MergeGroupMode mode,
            long widening,
            bool chargesWidening,
            List<(int Use, int Head)> dependencies,
            SwapTupleGroup tuples)
        {
            var idOfUse = new Dictionary<int, int>();
            var firstCaptureOrder = int.MaxValue;
            for (var id = 0; id < members.Count; id++)
            {
                idOfUse.Add(members[id], layout == null ? 0 : id);
                firstCaptureOrder = Math.Min(
                    firstCaptureOrder, uses[members[id]].CaptureOrder);
            }

            // A swap verdict already holds the table of every tuple.
            var textureBytes = (verdict?.TextureBytes ?? 0) +
                               (layout != null && tuples == null ? layout.TableBytes : 0);
            var ownBytes = textureBytes;
            var costs = new List<(string Key, long Bytes)>();
            var charged = new List<string>();
            var meshParts = new List<(int MeshInstanceId, int FirstSubmesh)>();
            foreach (var part in parts)
            {
                ownBytes += part.OwnBytes;
                var first = uses[part.Members[0]];
                meshParts.Add((first.MeshInstanceId, first.SubmeshIndex));
                if (part.CloneBytes > 0)
                {
                    var key = MergeGroupPlan.CloneCostKey(first.MeshInstanceId);
                    costs.Add((key, part.CloneBytes));
                    if (part.ChargesClone)
                    {
                        charged.Add(key);
                    }
                }
            }

            if (widening > 0)
            {
                costs.Add((MergeD4rkSharing.WideningCostKey, widening));
                if (chargesWidening)
                {
                    charged.Add(MergeD4rkSharing.WideningCostKey);
                }
            }

            return new MergeGroupPlan(
                mode,
                layout == null
                    ? MergeStage.Canonical
                    : MergeStage.Generated,
                uses[members[0]].ShaderRowName,
                members,
                idOfUse,
                layout,
                verdict == null
                    ? new List<(string Property, MergeTextureRoute Route)>()
                    : verdict.Routes,
                verdict?.Atlas,
                verdict == null ? new List<CapturedAtlasUse>() : verdict.AtlasUses,
                textureBytes,
                ownBytes,
                costs,
                charged,
                meshParts,
                firstCaptureOrder,
                dependencies,
                tuples);
        }

        /// <summary>
        /// The groups of <paramref name="groups"/> that are not in
        /// <paramref name="dropped"/> but rely on the d4rk draw place of
        /// a use that no kept group holds, directly or through another
        /// such group, each with the detail of its
        /// <see cref="MergeUseRefusal.DrawOrderNotContiguous"/> refusal.
        /// Whatever drops a group after planning, the budget or a write
        /// that cannot read a source, also drops these, so no kept group
        /// relies on a placement that does not happen (spec section 6.4).
        /// </summary>
        internal static Dictionary<int, string> PlacementOrphans(
            IReadOnlyList<CapturedMergeUse> uses,
            IReadOnlyList<MergeGroupPlan> groups,
            ICollection<int> dropped)
        {
            var orphans = new Dictionary<int, string>();
            bool changed;
            do
            {
                changed = false;
                var held = new HashSet<int>();
                for (var g = 0; g < groups.Count; g++)
                {
                    if (!dropped.Contains(g) && !orphans.ContainsKey(g))
                    {
                        held.UnionWith(groups[g].UseIndices);
                    }
                }

                for (var g = 0; g < groups.Count; g++)
                {
                    if (dropped.Contains(g) || orphans.ContainsKey(g))
                    {
                        continue;
                    }

                    foreach (var dependency in groups[g].PlacementDependencies)
                    {
                        if (held.Contains(dependency.Use))
                        {
                            continue;
                        }

                        var use = uses[dependency.Use];
                        var head = uses[dependency.Head];
                        orphans.Add(
                            g,
                            "d4rk keeps the draw order of these slots only while slot " +
                            Text(use.SlotIndex) + " of renderer '" + use.RendererPath +
                            "' joins the merge group of slot " + Text(head.SlotIndex) +
                            " of renderer '" + head.RendererPath + "'. That group does" +
                            " not form, so d4rk would draw slot " + Text(use.SlotIndex) +
                            " after these slots. Allow Draw Order Change is off.");
                        changed = true;
                        break;
                    }
                }
            }
            while (changed);

            return orphans;
        }

        // --- small helpers -------------------------------------------------

        internal static bool Contains<T>(IReadOnlyList<T> values, T value)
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

        internal static string Text(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
