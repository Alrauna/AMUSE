using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Editor.Build.AmusePlatformFinishPlugin))]

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class AmusePlatformFinishState
    {
        // Per-build only. No observer or extra NDMF passes in the shipped package.
        internal enum Boundary { BeforeAmuse, AfterAlpha, AfterAtlas, AfterNative, AfterMerge }
        internal Action<Boundary> Observe { get; set; }

        internal bool HasExecuted { get; set; }
        internal HostLifecycleCapability Lifecycle { get; set; }
        internal ArtistPolicyCapture ArtistPolicy { get; } = new ArtistPolicyCapture();
        internal long AtlasAddedBytes { get; set; }
        internal long MappedParameterBytes { get; set; }
        internal IReadOnlyList<string> ParameterLines { get; set; } = Array.Empty<string>();
        internal GeneratedPageBindings GeneratedPages { get; set; }
        internal PreparedRendererBatches PreparedBatches { get; set; }
        internal CompilerPortfolio CompilerPortfolio { get; set; }
        internal long NativeAddedBytes { get; set; }
        internal long AtlasTemporaryPeak { get; set; }
        internal HashSet<int> AtlasedSlots { get; set; }
        internal int AnalyzedRendererCount { get; set; }
        internal int OpaqueCandidateTriangleCount { get; set; }

        /// <summary>True once the barrier passed every avatar-scope gate
        /// (lifecycle, V1 trigger, D8 consent, committed-graph) and reached
        /// per-renderer analysis. The apply pass consumes this to report the
        /// avatar summary exactly once, with applied counts, and only for
        /// builds the barrier actually analyzed.</summary>
        internal bool ReachedRendererAnalysis { get; set; }

        /// <summary>True once the atlas pass ran for this build. The
        /// pass throws on a second run, so the flag is the once-only
        /// guard of the sixth pass.</summary>
        internal bool HasAtlasExecuted { get; set; }
        internal bool AtlasFailed { get; set; }

        /// <summary>
        /// The avatar-scope atlas refusal, or
        /// <see cref="AtlasUseRefusal.None"/> while no atlas gate has
        /// refused. The use-scope refusals sit in
        /// <see cref="AtlasUseRefusals"/>.
        /// </summary>
        internal AtlasUseRefusal AtlasRefusal { get; set; }

        /// <summary>True when the atlas pass passed every avatar-scope
        /// gate and reached its analysis point. The atlas path runs
        /// from this flag.</summary>
        internal bool ReachedAtlasAnalysis { get; set; }

        /// <summary>How many atlas pages the atlas pass built and kept.
        /// A withdrawn group subtracts its pages again.</summary>
        internal int AtlasPageCount { get; set; }

        /// <summary>How many uses the atlas pass moved onto a page.
        /// A use is one admitted material slot of one renderer.</summary>
        internal int AtlasAdmittedUseCount { get; set; }

        /// <summary>
        /// Every use refusal the atlas pass recorded, in record order.
        /// Each entry names the renderer, the slot, the cause, the
        /// material, the texture, and the detail. A budget refusal
        /// also holds the value and the limit of its number in bytes.
        /// The atlas report emits one line per entry.
        /// </summary>
        internal IReadOnlyList<AtlasUseRefusalRecord> AtlasUseRefusals =>
            atlasUseRefusals;

        private readonly List<AtlasUseRefusalRecord> atlasUseRefusals =
            new List<AtlasUseRefusalRecord>();

        /// <summary>
        /// How many renderer slots the atlas capture saw. The summary
        /// line counts the atlased slots out of this number.
        /// </summary>
        internal int AtlasSlotCount { get; set; }

        /// <summary>
        /// Every page set the atlas pass built and kept, in plan
        /// order. The atlas report emits one line per entry.
        /// </summary>
        internal List<AtlasPageSet> AtlasPageSets { get; } =
            new List<AtlasPageSet>();

        /// <summary>
        /// Records one use-scope atlas refusal. The record itself
        /// rejects <see cref="AtlasUseRefusal.None"/>.
        /// </summary>
        internal void RecordAtlasUseRefusal(AtlasUseRefusalRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            atlasUseRefusals.Add(record);
        }

        /// <summary>
        /// Every object AMUSE created and owns in this build. Alpha
        /// apply adds its surviving mesh clones and canonical
        /// materials. The atlas pass adds its pages, page materials,
        /// and meshes. The atlas cleanup destroys a member only when
        /// no renderer references it.
        /// </summary>
        internal HashSet<UnityEngine.Object> AmuseOwnedObjects { get; } =
            new HashSet<UnityEngine.Object>();

        /// <summary>True once the merge pass ran for this build. The
        /// pass throws on a second run, so the flag is the once-only
        /// guard of the seventh pass.</summary>
        internal bool HasMergeExecuted { get; set; }

        /// <summary>True when the merge pass passed every avatar-scope
        /// gate and reached its analysis point.</summary>
        internal bool ReachedMergeAnalysis { get; set; }

        /// <summary>
        /// The avatar-scope merge refusal, or
        /// <see cref="Build.MergeAvatarRefusal.None"/> while no merge
        /// gate has refused. The use-scope refusals sit in
        /// <see cref="MergeUseRefusals"/>.
        /// </summary>
        internal MergeAvatarRefusal MergeAvatarRefusal { get; set; }

        /// <summary>
        /// Why the shared-material mode for d4rk is off, or
        /// <see cref="Build.D4rkSharingLimit.None"/> when no limit
        /// applies.
        /// </summary>
        internal D4rkSharingLimit D4rkSharingLimit { get; set; }

        /// <summary>
        /// Every use refusal the merge pass recorded, in record order.
        /// The merge report emits one line per entry.
        /// </summary>
        internal IReadOnlyList<MergeUseRefusalRecord> MergeUseRefusals =>
            mergeUseRefusals;

        private readonly List<MergeUseRefusalRecord> mergeUseRefusals =
            new List<MergeUseRefusalRecord>();

        /// <summary>
        /// Records one use-scope merge refusal. The record itself
        /// rejects <see cref="MergeUseRefusal.None"/>.
        /// </summary>
        internal void RecordMergeUseRefusal(MergeUseRefusalRecord r)
        {
            if (r == null)
            {
                throw new ArgumentNullException(nameof(r));
            }

            mergeUseRefusals.Add(r);
        }

        /// <summary>
        /// Every merge group the merge pass built and kept, in plan
        /// order. The merge report emits one line per entry.
        /// </summary>
        internal List<MergeGroupRecord> MergeGroups { get; } =
            new List<MergeGroupRecord>();

        /// <summary>How many renderer slots the merge capture saw.</summary>
        internal int MergeSlotCount { get; set; }

        /// <summary>How many uses the merge pass moved into a kept group.</summary>
        internal int MergedUseCount { get; set; }

        /// <summary>The bytes the kept groups add against the Extra Memory budget.</summary>
        internal long MergeAddedBytes { get; set; }

        /// <summary>Uses participating in shared groups, not a predicted draw count.</summary>
        internal int D4rkDependentUseCount { get; set; }

        /// <summary>
        /// True when the barrier passed every shared avatar-scope
        /// gate: the lifecycle verdict, the opt-in component on the
        /// avatar root, at least one feature switch on, the structural
        /// graph, and the consent decision. The atlas pass runs only
        /// behind this flag, so it never repeats those gates and never
        /// repeats their reports.
        /// </summary>
        internal bool SharedGatesPassed { get; set; }

        /// <summary>
        /// The material slots and texture bytes of the avatar as
        /// AMUSE found it. The barrier captures it once when the shared
        /// gates pass, before any AMUSE mutation. It stays null when
        /// the shared gates did not pass. The merge pass, the last
        /// AMUSE pass, compares it with the final state for the
        /// footprint report.
        /// </summary>
        internal AvatarFootprint FootprintBefore { get; set; }

        /// <summary>True when the avatar's alpha policy deviates from its
        /// inert defaults, so moved triangles may rest on policy-widened
        /// evidence rather than on exact proof. The apply pass consumes
        /// this beside <see cref="ReachedRendererAnalysis"/> to mark the
        /// avatar summary exactly once per analyzed build.</summary>
        internal bool AlphaPolicyActive { get; set; }

        /// <summary>True when the avatar's cutout separator switch was
        /// off at the barrier capture, so cutout-sourced slots never
        /// separated. The apply pass consumes this beside
        /// <see cref="ReachedRendererAnalysis"/> to mark the avatar
        /// summary exactly once per analyzed build.</summary>
        internal bool CutoutSeparatorOff { get; set; }

        /// <summary>True when the avatar's transparent separator switch
        /// was off at the barrier capture, so transparent-sourced slots
        /// never separated. The apply pass consumes this beside
        /// <see cref="ReachedRendererAnalysis"/> to mark the avatar
        /// summary exactly once per analyzed build.</summary>
        internal bool TransparentSeparatorOff { get; set; }

        /// <summary>
        /// The active build target the barrier captured once, before
        /// per-renderer analysis. The apply pass compares its live
        /// selection against this captured value to refuse stale
        /// candidates, so this field must never be recomputed after the
        /// capture. Default zero before the capture ran.
        /// </summary>
        internal BuildTarget SamplingTarget { get; set; }

        /// <summary>
        /// The proof policy the barrier selected from the captured
        /// target and the build avatar's own acceptance fields. Every
        /// runtime-state resolution in this build resolves under this
        /// captured policy; no pass may substitute a constant. Holds the
        /// conservative mobile value when selection refused.
        /// </summary>
        internal AlphaSamplingPolicy SamplingPolicy { get; set; }

        /// <summary>
        /// True when the policy selection admitted the captured target.
        /// False means the target has no proof policy: the build keeps
        /// the conservative output value and the named unsupported
        /// report fired before analysis. No acceptance applies to such a
        /// build.
        /// </summary>
        internal bool HasSamplingPolicy { get; set; }

        /// <summary>How many renderers received at least one applied
        /// alpha-separation write.</summary>
        internal int AppliedRendererCount { get; set; }

        /// <summary>How many triangles were moved to opaque rendering
        /// by applied writes.</summary>
        internal int AppliedOpaqueTriangleCount { get; set; }

        /// <summary>
        /// How many processed renderers kept everything original.
        /// Analyzed plus renderer-refused renderers split exactly into
        /// applied and untouched, so the summary's renderer numbers
        /// cannot hide a refused renderer. The assumption is that
        /// AppliedRendererCount counts only renderers that
        /// AnalyzedRendererCount also counts; the pass structure
        /// guarantees that today, and a future pass reorder must
        /// re-read this comment.
        /// </summary>
        internal int UntouchedRendererCount =>
            AnalyzedRendererCount + SemanticallyRefusedRendererCount
            - AppliedRendererCount;

        // Private setter, unlike the counters above: this total must stay in
        // lockstep with the per-reason buckets, so RecordRendererRefusal is its
        // only writer.
        internal int SemanticallyRefusedRendererCount { get; private set; }

        private readonly int[] rendererRefusals =
            new int[Enum.GetValues(typeof(RendererAnalysisRefusal)).Length];

        private readonly int[] slotRefusals =
            new int[Enum.GetValues(typeof(AlphaSeparationSlotRefusal)).Length];

        /// <summary>
        /// How many candidate slots were refused for this exact feature
        /// reason. <see cref="AlphaSeparationSlotRefusal.None"/> is not a
        /// refusal and never becomes a bucket, because
        /// <see cref="RecordSlotRefusal"/> is the only writer and rejects it
        /// outright.
        /// </summary>
        internal int SlotRefusalCount(AlphaSeparationSlotRefusal reason)
        {
            return slotRefusals[(int)reason];
        }

        /// <summary>
        /// Records one alpha-separation slot refusal. Slot-scoped members
        /// describe one failing slot; renderer-scoped members are recorded
        /// once per candidate slot they drop, so the buckets always count
        /// dropped slots.
        /// </summary>
        internal void RecordSlotRefusal(AlphaSeparationSlotRefusal reason)
        {
            if (reason == AlphaSeparationSlotRefusal.None)
            {
                throw new ArgumentException(
                    "AlphaSeparationSlotRefusal.None is not a refusal.",
                    nameof(reason));
            }

            slotRefusals[(int)reason]++;
        }

        /// <summary>
        /// How many renderers were refused for this exact reason.
        /// <see cref="RendererAnalysisRefusal.None"/> is not a refusal and never
        /// becomes a bucket, because <see cref="RecordRendererRefusal"/> is the
        /// only writer and rejects it outright.
        /// </summary>
        internal int RendererRefusalCount(RendererAnalysisRefusal reason)
        {
            return rendererRefusals[(int)reason];
        }

        /// <summary>
        /// Records one renderer-scoped refusal. The per-reason buckets and
        /// <see cref="SemanticallyRefusedRendererCount"/> are advanced together
        /// here so they cannot drift apart at a call site.
        /// </summary>
        internal void RecordRendererRefusal(RendererAnalysisRefusal reason)
        {
            if (reason == RendererAnalysisRefusal.None)
            {
                throw new ArgumentException(
                    "RendererAnalysisRefusal.None is not a refusal.",
                    nameof(reason));
            }

            rendererRefusals[(int)reason]++;
            SemanticallyRefusedRendererCount++;
        }

        /// <summary>
        /// The avatar-scoped animation refusal, or
        /// <see cref="AvatarAnimationRefusal.None"/> when the committed controller
        /// graph was enumerated and admitted. An avatar-scoped refusal stops the
        /// whole avatar: no renderer is analyzed and no partial count survives.
        /// </summary>
        internal AvatarAnimationRefusal AvatarRefusal { get; set; }

        /// <summary>
        /// The host's own animator bindings, retained by
        /// <see cref="AmuseAnimatorBindingsCapture"/> while
        /// <see cref="AnimatorServicesContext"/> was active so that the
        /// extension-free barrier can still reach them.
        ///
        /// This is a live, transient host capability, NOT proof evidence: it is not
        /// part of the immutable captured-evidence graph and is deliberately outside
        /// that graph's no-live-Unity-object guarantee.
        /// </summary>
        internal IPlatformAnimatorBindings AnimatorBindings { get; set; }

        /// <summary>
        /// What the barrier prepared for alpha separation, or null when no
        /// renderer produced a candidate slot.
        ///
        /// Like <see cref="AnimatorBindings"/> this is a live, transient host
        /// capability rather than proof evidence, and is deliberately outside
        /// the captured-evidence graph's no-live-Unity-object guarantee.
        /// </summary>
        internal PreparedAlphaSeparation Separation { get; set; }

        /// <summary>
        /// The enumerated committed graph from the structural check
        /// pass. The graph is committed state, and the structural
        /// reads resolve authored originals through the NDMF object
        /// registry when a fact must survive a plugin copy (V3, owner
        /// decision of 2026-10-25), so no pre-virtualization snapshot
        /// is kept. The barrier reads this stored result instead of
        /// enumerating again.
        /// </summary>
        internal CommittedControllerGraphResult StructuralGraph { get; set; }

        /// <summary>
        /// The finalization the apply pass last mutated the build avatar
        /// with, or null when apply performed no mutation. The window
        /// close reads the recorded slot writes from here, because the
        /// phase-end animator rebind re-applies stale t=0 curve values
        /// over the live slot arrays: the recorded write, not the live
        /// array, is what apply intended the slot to hold. Live transient
        /// host capability, deliberately outside the evidence graph.
        /// </summary>
        internal AlphaSeparationFinalization AppliedFinalization
        {
            get;
            set;
        }

        internal List<List<PreparedSlotSeparation>> SeparationSurvivingCandidates { get; set; }

        /// <summary>
        /// The material slots the applied writes mark, keyed by renderer
        /// and slot index. Apply marks every surviving candidate slot of
        /// each write it applies, and the summary count sums the proven
        /// ordinals of every surviving candidate. A slot is not excluded
        /// because its mapping sends the material to itself: a surviving
        /// self-mapped slot is marked and its proven triangles report as
        /// moved. The 2026-11-01 bimodality investigation and its
        /// 2026-11-02 amendment set this rule, because material instance
        /// inequality undercounted window clone slots and overcounted
        /// refused slots. A no-op write is skipped before any marking, so
        /// none of its slots enters the set. The play-mode record keys its
        /// moved-triangle rows on this set. Live transient host
        /// capability, deliberately outside the evidence graph.
        /// </summary>
        internal HashSet<(Renderer renderer, int slot)>
            AppliedChangedMaterialSlots { get; } =
            new HashSet<(Renderer renderer, int slot)>();

        internal List<SerializedTransformationRow> PlayModeAvatarRows { get; } =
            new List<SerializedTransformationRow>();

        internal List<SerializedTransformationRow> PlayModeRendererRows { get; } =
            new List<SerializedTransformationRow>();
    }

    [RunsOnPlatforms(WellKnownPlatforms.VRChatAvatar30)]
    internal sealed class AmusePlatformFinishPlugin : Plugin<AmusePlatformFinishPlugin>
    {
        internal const string PluginQualifiedName = "com.alrauna.amuse";
        internal const string BindingsCapturePassName =
            "AMUSE animator bindings capture";
        internal const string StructuralGraphCheckPassName =
            "AMUSE structural graph check";
        internal const string BarrierPassName = "AMUSE semantic barrier";

        internal static void ExecuteFinalPass(BuildContext context)
        {
            if (context.AvatarRootObject.TryGetComponent<Runtime.AmuseAvatarCompiler>(out var compiler))
                SurfaceLayoutBuild.Execute(context, compiler);
            else MergePass.Execute(context);
        }

        public override string QualifiedName => PluginQualifiedName;
        public override string DisplayName => "AMUSE";

        protected override void Configure()
        {
            var sequence = InPhase(BuildPhase.PlatformFinish);

            // The structural refusals read the committed graph, and the
            // event scan resolves authored originals through the NDMF
            // object registry, so an event a plugin copy dropped still
            // refuses the build (V3, owner decision of 2026-10-25):
            // this pass runs extension-free and first, stores the
            // enumerated graph and its refusal, and reports nothing.
            // The barrier reports the stored refusal behind the consent
            // gates. The passes after it read the same graph from state.
            sequence.Run(
                StructuralGraphCheckPassName,
                ctx =>
                {
                    ctx.GetState<AmusePlatformFinishState>().Observe?.Invoke(
                        AmusePlatformFinishState.Boundary.BeforeAmuse);
                    AmuseStructuralGraphCheck.Execute(ctx);
                });

            // One animator scope for everything else: the bindings
            // capture, the barrier's swap admission, and the apply's
            // validation all read the same AnimationIndex, so the barrier
            // proves exactly the values the apply can ever see.
            sequence.WithRequiredExtension(
                typeof(AnimatorServicesContext),
                inner =>
                {
                    inner.Run(
                        BindingsCapturePassName,
                        AmuseAnimatorBindingsCapture.Execute);
                    inner.Run(
                        BarrierPassName, AmusePlatformFinishPass.Execute);
                    inner.Run(
                        AlphaSeparationApply.PassName,
                        ctx => AlphaSeparationApply.Execute(ctx));
                });

            // The window close is the fifth pass, extension-free
            // and after the animator scope has closed. NDMF commits the
            // virtual animator graph when the scope deactivates, and that
            // commit's controller assignment makes the editor animator
            // rebind, which applies the pre-commit animation state over
            // the renderer material arrays. Running the close here makes
            // its reference writes the final word: it reverts every open
            // pair to its locked original, re-asserts apply's recorded
            // write for the slots apply transformed, and destroys the
            // clone only after every reference is back on L. No build
            // path calls the vendor.
            sequence.Run(
                TransientUnlockWindowClose.PassName,
                ctx =>
                {
                    TransientUnlockWindowClose.Execute(ctx);
                    ctx.GetState<AmusePlatformFinishState>().Observe?.Invoke(
                        AmusePlatformFinishState.Boundary.AfterAlpha);
                });

            // The atlas pass is the sixth pass, extension-free and
            // after the window close: the window close writes the
            // final references of alpha separation, and the atlas
            // pass reads them. It runs behind the shared gate verdict
            // the barrier recorded, so it repeats no shared gate.
            sequence.Run(AtlasPass.PassName, ctx =>
            {
                AtlasPass.Execute(ctx);
                ctx.GetState<AmusePlatformFinishState>().Observe?.Invoke(
                    AmusePlatformFinishState.Boundary.AfterAtlas);
            });

            // The merge pass is the seventh and last pass,
            // extension-free and after the atlas pass (spec 6.1): it
            // reads the final references of alpha separation and
            // atlasing, so it can merge the opaque slots that alpha
            // separation added and win back their draw call. It runs
            // behind the shared gate verdict the barrier recorded, so
            // it repeats no shared gate. As the last pass it reports
            // the footprint of the whole AMUSE run.
            sequence.Run(MergePass.PassName, ctx =>
            {
                ExecuteFinalPass(ctx);
                ctx.GetState<AmusePlatformFinishState>().Observe?.Invoke(
                    AmusePlatformFinishState.Boundary.AfterMerge);
            });
        }

        /// <summary>
        /// Test-only override for the shared build-target read. Null in
        /// production. The barrier pass, the atlas pass, the merge
        /// pass, and the apply staleness guard are the consumers;
        /// every other editor read site keeps the real setting.
        /// </summary>
        internal static Func<BuildTarget> ActiveBuildTargetForTests = null;

        /// <summary>
        /// Resolves the build target the sampling policy captures and
        /// re-selects against: the armed test override when present,
        /// otherwise the real active build target. Tests set and
        /// restore the override so EditMode runs never switch the
        /// editor's own build target. Internal because the barrier
        /// pass, the atlas pass, and the merge pass capture through it
        /// and the apply staleness guard re-selects through it, all
        /// across the class boundary.
        /// </summary>
        internal static BuildTarget ActiveBuildTarget()
        {
            return ActiveBuildTargetForTests != null
                ? ActiveBuildTargetForTests()
                : EditorUserBuildSettings.activeBuildTarget;
        }
    }

}
