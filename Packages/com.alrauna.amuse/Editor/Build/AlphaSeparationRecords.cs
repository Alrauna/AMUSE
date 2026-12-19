using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Why a single alpha-separation candidate slot was not transformed.
    /// <para>
    /// Deliberately a separate vocabulary from
    /// <see cref="RendererAnalysisRefusal"/>, which belongs to renderer-scoped
    /// alpha analysis: merging them would put transformation conditions where
    /// analysis reads them, so unknown transformation state would start refusing
    /// analysis that does not depend on it. This is the same separation
    /// <c>PoiyomiOpaqueConversionRefusal</c> already makes.
    /// </para>
    /// </summary>
    internal enum AlphaSeparationSlotRefusal
    {
        None,

        // --- Slot-scoped members. A failing slot keeps its original submesh,
        // its original material assignment and its original material-swap
        // curve; independently valid slots on the same renderer continue.

        /// <summary>An admitted material of this slot belongs to a family
        /// with no opaque conversion — every non-`lilToon` lilToon identity
        /// (outline, transparent, Lite, Tessellation, Multi, Gem, Fur,
        /// Refraction, overlay, fake shadow, container) and every mixed
        /// admitted set containing one: not every admitted runtime value can
        /// be mapped to an opaque result, so the whole slot is refused. The
        /// attested opaque `lilToon` and the attested cutout identity are
        /// conversion families and never refuse here.</summary>
        OpaqueConversionUnsupportedFamily,

        /// <summary><c>PoiyomiOpaqueConversion</c> refused an admitted
        /// material of this slot, either at source attestation or at verified
        /// eligibility.</summary>
        OpaqueConversionRefused,

        /// <summary>A conversion-relevant animated property is not an exact
        /// singleton, is not finite-exact, or is absent from an admitted
        /// material of this slot.</summary>
        ConversionStateNotAdmitted,

        /// <summary>A canonical recipe property carrying an admitted
        /// conversion binding does not hold its canonical value, so the recipe
        /// AMUSE would write is provably overwritten at runtime and the tuple
        /// the proof reasons about would be fiction.</summary>
        ConversionPropertyOverwrittenAtRuntime,

        /// <summary>A special/marker motion carries this slot's
        /// material-swap binding. Marker clips cannot be edited —
        /// <c>VirtualClip.SetObjectCurve</c> silently no-ops on them — so the
        /// slot must be refused rather than edited.</summary>
        MarkerClipCarriesSlotBinding,

        /// <summary>A live runtime material value for this slot is absent
        /// from its mapping — whether it arrives from a curve keyframe, from
        /// the live current assignment, or because the renderer's effective
        /// block state changed since the proof, so the state the slot now
        /// shows was never proven. One member, because the condition is
        /// identical in kind: the live state no longer maps onto what was
        /// prepared.</summary>
        RuntimeMaterialValueNotMapped,

        /// <summary>A target binding exists live that the captured evidence
        /// did not record, so the slot's runtime material behavior is not
        /// fully described by what was proven.</summary>
        SlotBindingAbsentFromEvidence,

        /// <summary>The user's minimum opaque coverage policy gates
        /// this split: the slot's proven-opaque triangle share is
        /// below the configured percentage, so the extra draw call is
        /// not worth the GPU win. This is a policy refusal, not a
        /// proof fact: the classification is untouched, and a lower
        /// setting would let the same proof split.</summary>
        OpaqueCoverageBelowMinimum,

        /// <summary>The slot was left unchanged because its texture uses
        /// anisotropic sampling under the active conservative proof policy.
        /// The proof could not bound the elongated anisotropic footprint
        /// on mixed alpha texels. Enabling desktop or mobile anisotropy
        /// acceptance allows AMUSE to prove opacity without anisotropic
        /// footprints.</summary>
        AnisotropyDifferences,

        /// <summary>A policy refusal, not a proof fact. The slot's arm is
        /// disabled by a separator sub-switch, so it never prepared.</summary>
        SeparatorOffByPolicy,

        // --- Renderer-scoped members. Applied to all candidate slots of one
        // renderer and to nothing else: never to that renderer's alpha
        // analysis, never to another renderer.

        /// <summary>A material binding that could address a
        /// conversion-relevant property is not recognized by conversion's own
        /// relevance request. The binding is renderer-wide, so it invalidates
        /// every candidate slot on the renderer.</summary>
        ConversionBindingUnrecognized,

        /// <summary>The renderer has conversion-relevant animated material
        /// state while the committed graph contains an additive layer.</summary>
        ConversionStateUnderAdditiveLayer,

        /// <summary>The renderer has conversion-relevant animated material
        /// state while the committed graph contains an unnormalized direct
        /// blend tree.</summary>
        ConversionStateUnderUnnormalizedDirectBlendTree,

        /// <summary>The renderer, its mesh or its material-slot count changed
        /// between preparation and the apply pass. This is an ordinary
        /// refusal, not a defect: another pass in this phase may legitimately
        /// have replaced the mesh or the slot array.</summary>
        RendererChangedSincePreparation,

        // --- Avatar-scoped members. Applied to every prepared candidate
        // slot of the whole avatar and to nothing else. The bucket counts
        // dropped slots, exactly as the renderer-scoped members do.

        /// <summary>The live build target and acceptance settings no
        /// longer re-select the policy the barrier captured: the target
        /// changed, the acceptance changed, or the live target has no
        /// proof policy at all. Every prepared candidate is stale, so
        /// the whole prepared record refuses and nothing is written.
        /// This is an ordinary refusal, not a defect: the user or a
        /// foreign pass may legitimately have changed the target or the
        /// acceptance between the capture and the apply pass.</summary>
        SamplingPolicyChanged,

        // --- Transient-unlock window members, appended at the tail. The
        // window swap-in, the window close, and the apply pass are their
        // only writers. They name slot-scoped outcomes of the unlock
        // window. The swap-in writes the restore mismatch and the A9 and
        // A10 refusals. The apply pass re-runs the A9 check and writes
        // only the A9 property-block refusal. The census mirrors
        // renderer-scoped refusals only, so these members carry no
        // census surface. Their report strings carry them instead.

        /// <summary>The unlock window's restored clone failed one fact of
        /// the restore verification contract, so the clone never swapped
        /// in and the slot keeps its original locked material. One record
        /// per affected slot.</summary>
        TransientUnlockRestoreMismatch,

        /// <summary>The window close could not prove that every committed
        /// animation curve was inverted for this slot's pair, so the
        /// unlocked clone stays alive: a destroyed material that a
        /// committed curve still references would serialize as a missing
        /// reference. The slot holds its original locked material, and
        /// an animation may still apply the retained copy. One record
        /// per affected slot.</summary>
        TransientUnlockCloneRetained,

        /// <summary>A renderer of this locked material carries a property
        /// block, so the locked original and an unlocked copy would
        /// render different values (A9). The swap-in opened no pair for
        /// the locked material, or the apply pass dropped the candidate
        /// slot. One record per affected slot.</summary>
        LockedMaterialPropertyBlock,

        /// <summary>An animation curve binds a material property that the
        /// locked original bakes, renames, or ignores, so an unlocked
        /// copy would honor a curve the locked original never reads
        /// (A10). The swap-in opened no pair for the locked material.
        /// One record per affected slot.</summary>
        LockedMaterialAnimationMismatch,
    }

    /// <summary>
    /// What the extension-free barrier prepared for the whole avatar, carried to
    /// the later animator-services pass.
    /// <para>
    /// This is a live, transient host capability, NOT proof evidence: it holds
    /// live Unity objects and is deliberately outside the captured-evidence
    /// graph's no-live-Unity-object guarantee, exactly as
    /// <c>AmusePlatformFinishState.AnimatorBindings</c> is.
    /// </para>
    /// </summary>
    internal sealed class PreparedAlphaSeparation
    {
        private readonly List<PreparedRendererSeparation> renderers =
            new List<PreparedRendererSeparation>();

        // Default comparer, deliberately: the keys are live, non-destroyed
        // materials held for the duration of one synchronous build, so Unity's
        // overloaded Equals cannot collapse two distinct keys, and the sweep
        // that destroys them runs after every lookup.
        private readonly Dictionary<Material, Material> opaqueBySource =
            new Dictionary<Material, Material>();

        private readonly List<Material> createdClones = new List<Material>();

        /// <summary>Renderers with at least one candidate slot, in the order the
        /// barrier's renderer loop visited them.</summary>
        internal IReadOnlyList<PreparedRendererSeparation> Renderers => renderers;

        /// <summary>
        /// Avatar-scoped source material to opaque result. An
        /// <c>AlreadyOpaque</c> source maps to itself, so not every value here is
        /// a clone; <see cref="CreatedClones"/> is the set that is.
        /// </summary>
        internal IReadOnlyDictionary<Material, Material> OpaqueBySource =>
            opaqueBySource;

        /// <summary>
        /// Only the materials AMUSE itself instantiated. A source material can
        /// therefore never be swept, because it can never appear here.
        /// </summary>
        internal IReadOnlyList<Material> CreatedClones => createdClones;

        internal void Add(PreparedRendererSeparation renderer)
        {
            if (renderer == null) throw new ArgumentNullException(nameof(renderer));
            renderers.Add(renderer);
        }

        /// <summary>
        /// The already-prepared opaque result for this source material, or
        /// false when none exists yet. Clones are deduplicated avatar-wide by
        /// source material through this map, so two renderers referencing the
        /// same source material share one clone.
        /// </summary>
        internal bool TryGetOpaque(Material source, out Material opaque)
        {
            return opaqueBySource.TryGetValue(source, out opaque);
        }

        /// <summary>
        /// Registers one prepared opaque result. An <c>AlreadyOpaque</c>
        /// identity is recorded in the mapping but never enters
        /// <see cref="CreatedClones"/>, so the sweep can never destroy a
        /// source asset — a categorical guarantee, not a check. A clone is
        /// named <c>"&lt;source.name&gt; (AMUSE Opaque &lt;n&gt;)"</c> with
        /// <c>n</c> its zero-based position in <see cref="CreatedClones"/>,
        /// which is appended to in the barrier's deterministic order.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The source material already has a registered result. Callers
        /// consult <see cref="TryGetOpaque"/> first; a duplicate registration
        /// would silently fork the avatar-wide deduplication.
        /// </exception>
        internal void RegisterOpaque(Material source, Material opaque)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (opaque == null) throw new ArgumentNullException(nameof(opaque));

            opaqueBySource.Add(source, opaque);
            if (ReferenceEquals(opaque, source))
            {
                return;
            }

            opaque.name = source.name + " (AMUSE Opaque " +
                          createdClones.Count + ")";
            createdClones.Add(opaque);
        }
    }

    /// <summary>
    /// One renderer's prepared separation. The existing
    /// <see cref="UnityRendererMutationTarget"/> and
    /// <see cref="MeshSeparationPlan"/> are held whole rather than copied from,
    /// so nothing here duplicates a field of an existing type.
    /// </summary>
    internal sealed class PreparedRendererSeparation
    {
        internal PreparedRendererSeparation(
            UnityRendererMutationTarget target,
            string rendererPath,
            MeshSeparationPlan plan,
            CapturedAnimationEvidence evidence,
            IReadOnlyList<PreparedSlotSeparation> candidateSlots,
            IReadOnlyList<BlockStateEntry> blockStateAtPreparation,
            IReadOnlyList<int> expectedSubmeshIndexCounts,
            string rendererTypeName = null)
        {
            Target = target ?? throw new ArgumentNullException(nameof(target));
            // Empty is the avatar root's animation path and is valid; only an
            // absent path is a caller defect.
            RendererPath = rendererPath
                ?? throw new ArgumentNullException(nameof(rendererPath));
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            Evidence = evidence
                ?? throw new ArgumentNullException(nameof(evidence));
            if (candidateSlots == null)
                throw new ArgumentNullException(nameof(candidateSlots));
            if (blockStateAtPreparation == null)
                throw new ArgumentNullException(
                    nameof(blockStateAtPreparation));
            if (expectedSubmeshIndexCounts == null)
                throw new ArgumentNullException(
                    nameof(expectedSubmeshIndexCounts));

            var copy = new PreparedSlotSeparation[candidateSlots.Count];
            for (var index = 0; index < copy.Length; index++)
                copy[index] = candidateSlots[index];

            CandidateSlots = Array.AsReadOnly(copy);
            BlockStateAtPreparation = blockStateAtPreparation;
            ExpectedSubmeshIndexCounts = expectedSubmeshIndexCounts;
            RendererTypeName = rendererTypeName
                ?? target.Renderer?.GetType().FullName;
        }

        internal UnityRendererMutationTarget Target { get; }
        internal string RendererPath { get; }
        internal string RendererTypeName { get; }
        internal MeshSeparationPlan Plan { get; }
        internal CapturedAnimationEvidence Evidence { get; }
        /// <summary>
        /// The unassigned native clone this renderer's geometry mutation will be
        /// finalized on, or null when no surviving slot requires one.
        /// </summary>
        internal Mesh MeshClone { get; set; }

        /// <summary>
        /// The renderer's effective block state, captured when this
        /// separation was prepared. Revalidation proves the candidate stale
        /// whenever the renderer no longer shows this state.
        /// </summary>
        internal IReadOnlyList<BlockStateEntry> BlockStateAtPreparation
        { get; }

        /// <summary>
        /// The per-submesh index count of the expected mesh, captured when
        /// this separation was prepared. Revalidation proves the candidate
        /// stale when the live mesh no longer shows these counts.
        /// </summary>
        internal IReadOnlyList<int> ExpectedSubmeshIndexCounts { get; }

        /// <summary>Candidate slots in ascending material-slot order.</summary>
        internal IReadOnlyList<PreparedSlotSeparation> CandidateSlots { get; }
    }

    /// <summary>
    /// One candidate slot. The existing <see cref="SubmeshSeparationPlan"/> is
    /// held whole: it already carries the slot index
    /// (<c>SourceMaterialBindingIndex</c>), the disposition and both triangle
    /// ordinal lists, so none of them is copied out.
    /// </summary>
    internal sealed class PreparedSlotSeparation
    {
        internal PreparedSlotSeparation(
            SubmeshSeparationPlan plan,
            IReadOnlyDictionary<Material, Material> opaqueOfAdmitted,
            bool depthTestDivergence,
            bool premultiplyNormalization,
            IReadOnlyList<BlockStateEntry> colorBlockState = null)
        {
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            OpaqueOfAdmitted = opaqueOfAdmitted
                ?? throw new ArgumentNullException(nameof(opaqueOfAdmitted));
            DepthTestDivergence = depthTestDivergence;
            PremultiplyNormalization = premultiplyNormalization;
            ColorBlockState = colorBlockState;
        }

        internal SubmeshSeparationPlan Plan { get; }
        internal IReadOnlyList<BlockStateEntry> ColorBlockState { get; }

        /// <summary>
        /// True when this slot's conversion moved triangles of a source
        /// material that authored a special depth rule. The moved
        /// triangles draw under the opaque target's normal rule, so the
        /// slot's success report names the change.
        /// </summary>
        internal bool DepthTestDivergence { get; }

        /// <summary>
        /// True when this slot's conversion used the revised premultiply
        /// premise: the source scaled its color by alpha, and the moved
        /// triangles' alpha is exactly 1, so the canonical clone
        /// reproduces those colors exactly. The slot's success report
        /// names the normalization.
        /// </summary>
        internal bool PremultiplyNormalization { get; }

        /// <summary>
        /// This slot's admitted source materials mapped to their opaque results.
        /// The domain is exactly this slot's admitted set, never the renderer's
        /// whole admitted list. Uses the default comparer for the reason
        /// <see cref="PreparedAlphaSeparation"/> documents.
        /// </summary>
        internal IReadOnlyDictionary<Material, Material> OpaqueOfAdmitted { get; }
    }

    /// <summary>
    /// The finalized writes produced by validating the prepared record against
    /// live build state. A plain record of what will be written; not a mutation
    /// IR and not a transaction. Everything here is computed against the
    /// surviving set and the validated live <c>sharedMaterials</c> snapshot,
    /// never against barrier-time current state.
    /// </summary>
    internal sealed class AlphaSeparationFinalization
    {
        internal AlphaSeparationFinalization(
            IReadOnlyList<AlphaSeparationRendererWrite> writes)
        {
            if (writes == null) throw new ArgumentNullException(nameof(writes));

            var copy = new AlphaSeparationRendererWrite[writes.Count];
            for (var index = 0; index < copy.Length; index++)
            {
                if (writes[index] == null)
                {
                    throw new ArgumentException(
                        "The finalization writes cannot contain null.",
                        nameof(writes));
                }

                copy[index] = writes[index];
            }

            Writes = Array.AsReadOnly(copy);
        }

        internal IReadOnlyList<AlphaSeparationRendererWrite> Writes { get; }
    }

    /// <summary>
    /// One renderer's finalized write, in deterministic apply order: curve
    /// edits first, then <c>sharedMesh</c>, then <c>sharedMaterials</c>.
    /// </summary>
    internal sealed class AlphaSeparationRendererWrite
    {
        internal AlphaSeparationRendererWrite(
            Renderer renderer,
            Mesh mesh,
            Material[] materials,
            IReadOnlyList<AlphaSeparationCurveEdit> curveEdits)
        {
            Renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            Mesh = mesh;
            Materials = materials
                ?? throw new ArgumentNullException(nameof(materials));
            if (curveEdits == null)
            {
                throw new ArgumentNullException(nameof(curveEdits));
            }

            var copy = new AlphaSeparationCurveEdit[curveEdits.Count];
            for (var index = 0; index < copy.Length; index++)
            {
                copy[index] = curveEdits[index];
            }

            CurveEdits = Array.AsReadOnly(copy);
        }

        internal Renderer Renderer { get; }

        /// <summary>
        /// The finalized mesh clone to assign, or null when no surviving
        /// <c>Split</c> slot requires one — a wholly-opaque-only write leaves
        /// the mesh and the submesh layout untouched.
        /// </summary>
        internal Mesh Mesh { get; }

        /// <summary>
        /// The complete new <c>sharedMaterials</c> array, built from the
        /// validated live snapshot. Unrelated slots and foreign assignments are
        /// carried through untouched.
        /// </summary>
        internal Material[] Materials { get; }

        internal IReadOnlyList<AlphaSeparationCurveEdit> CurveEdits { get; }
    }

    /// <summary>
    /// One material-swap curve rewrite: the live clip, the exact binding
    /// identity to write, and the complete keyframe curve with every time
    /// preserved and every value mapped. Nothing is written until apply.
    /// </summary>
    internal readonly struct AlphaSeparationCurveEdit
    {
        internal AlphaSeparationCurveEdit(
            VirtualClip clip,
            EditorCurveBinding binding,
            ObjectReferenceKeyframe[] curve)
        {
            Clip = clip ?? throw new ArgumentNullException(nameof(clip));
            Binding = binding;
            Curve = curve ?? throw new ArgumentNullException(nameof(curve));
        }

        internal VirtualClip Clip { get; }
        internal EditorCurveBinding Binding { get; }
        internal ObjectReferenceKeyframe[] Curve { get; }
    }
}
