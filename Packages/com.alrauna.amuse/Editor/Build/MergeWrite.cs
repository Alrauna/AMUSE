using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Applies stock material groups to the build copy. The first captured
    /// material is shared by every renderer in its group. Only the committed
    /// slot curves and the submesh index layout change; the materials,
    /// textures and vertex data are already in their final form.
    /// </summary>
    internal static class MergeWrite
    {
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";

        /// <summary>One renderer the write changes.</summary>
        private sealed class RendererWrite
        {
            internal RendererWrite(Renderer renderer, Mesh source)
            {
                Renderer = renderer;
                Source = source;
            }

            internal Renderer Renderer { get; }

            internal Mesh Source { get; }
            internal Mesh Clone { get; set; }

            /// <summary>The lowest capture order of the renderer's grouped uses.</summary>
            internal int FirstCaptureOrder { get; set; } = int.MaxValue;

            /// <summary>The captured slot materials, in slot order.</summary>
            internal List<Material> CapturedSlots { get; } = new List<Material>();

            /// <summary>The groups of the renderer.</summary>
            internal List<MergeGroupPlan> Groups { get; } =
                new List<MergeGroupPlan>();

            internal Material[] NewSlots { get; set; }

            /// <summary>The new slot index of each old slot.</summary>
            internal int[] NewSlotOf { get; set; }

            /// <summary>Grouped slots mapped to the first slot of their group on this renderer.</summary>
            internal Dictionary<int, int> FirstSlotOf { get; } = new Dictionary<int, int>();

            /// <summary>
            /// The old first slot of each swap group, which carries the
            /// rewritten swap curve of the merged slot.
            /// </summary>
            internal HashSet<int> TupleFirstSlots { get; } = new HashSet<int>();
        }

        internal static void PrepareCompiler(GameObject root, MergeAnalysisResult analysis,
            Action<Renderer,Mesh,Material[]> stage, List<CurveTransfer> transfers)
        {
            Revalidate(root, analysis);
            var writes = CollectWrites(analysis);
            var prepared = new Dictionary<Mesh,RendererWrite>();
            foreach (var write in writes)
            {
                PlanSlots(analysis,write);
                PrepareMesh(write,prepared);
                stage(write.Renderer,write.Clone,write.NewSlots);
            }
            analysis.Selection.Revalidate(root,analysis.Graph,new HashSet<Renderer>(writes.Select(w => w.Renderer)),
                prepared.Values.Select(w => (w.Source,w.Clone)));
            CollectTupleCurves(analysis,writes,transfers);
            RemapSlotCurves(root,analysis.Graph,writes,transfers);
        }

        internal static void Apply(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis,
            BuildContext context)
        {
            if (state == null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (analysis == null)
            {
                throw new ArgumentNullException(nameof(analysis));
            }

            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            if (analysis.Plan.Groups.Count == 0 && state.PreparedBatches == null)
            {
                return;
            }

            Revalidate(context.AvatarRootObject, analysis);
            state.PreparedBatches?.Validate(context.AvatarRootObject, state);
            var writes = CollectWrites(analysis);
            foreach (var write in writes)
            {
                PlanSlots(analysis, write);
            }

            var prepared = new Dictionary<Mesh, RendererWrite>();
            try
            {
                foreach (var write in writes)
                {
                    PrepareMesh(write, prepared);
                }

                if (prepared.Count != 0) analysis.Selection.Revalidate(context.AvatarRootObject, analysis.Graph,
                    new HashSet<Renderer>(writes.Select(write => write.Renderer)),
                    prepared.Values.Select(owner => (owner.Source, owner.Clone)));
                analysis.GeneratedPages?.Validate();
                state.PreparedBatches?.Validate(context.AvatarRootObject, state);
                var transfers = new List<CurveTransfer>();
                CollectTupleCurves(analysis, writes, transfers);
                RemapSlotCurves(context.AvatarRootObject, analysis.Graph, writes, transfers);
                state.PreparedBatches?.CollectTransfers(transfers);
                MergeCurvePatch.Prepare(context, analysis.Graph, transfers).Apply();
            }
            catch
            {
                foreach (var owner in prepared.Values)
                {
                    UnityEngine.Object.DestroyImmediate(owner.Clone);
                }

                throw;
            }

            var replaced = new List<UnityEngine.Object>();
            var keepAlive = new HashSet<UnityEngine.Object>();
            var registry = ObjectRegistry.ActiveRegistry;
            foreach (var owner in prepared.Values)
            {
                state.AmuseOwnedObjects.Add(owner.Clone);
                ReplacedObjectCleanup.Register(registry, owner.Source, owner.Clone, keepAlive);
                replaced.Add(owner.Source);
            }

            foreach (var write in writes)
            {
                SetMesh(write.Renderer, write.Clone);
                write.Renderer.sharedMaterials = write.NewSlots;
            }

            state.PreparedBatches?.Publish(state, replaced, keepAlive);
            ReplacedObjectCleanup.DestroyUnreferencedOwned(
                state,
                context.AvatarRootObject,
                replaced,
                keepAlive,
                ReplacedObjectCleanup.CurveReferencedObjects(analysis.Graph));
            Record(state, analysis);
        }

        /// <summary>
        /// One write per grouped renderer, in capture order, with the
        /// captured slot array of every outcome of that renderer.
        /// </summary>
        private static List<RendererWrite> CollectWrites(MergeAnalysisResult analysis)
        {
            var writes = new List<RendererWrite>();
            var writeOf = new Dictionary<Renderer, RendererWrite>();
            foreach (var group in analysis.Plan.Groups)
            {
                var renderers = new HashSet<Renderer>();
                foreach (var index in group.UseIndices)
                {
                    var renderer = analysis.AdmittedOutcomes[index].Renderer;
                    if (!writeOf.TryGetValue(renderer, out var write))
                    {
                        write = new RendererWrite(
                            renderer, analysis.Meshes[analysis.Uses[index].RendererIndex]);
                        writeOf.Add(renderer, write);
                        writes.Add(write);
                    }

                    write.FirstCaptureOrder = Math.Min(
                        write.FirstCaptureOrder, analysis.Uses[index].CaptureOrder);
                    if (renderers.Add(renderer))
                    {
                        write.Groups.Add(group);
                    }
                }

                if (group.Mode == MergeGroupMode.WithinRenderer && renderers.Count != 1)
                {
                    throw new InvalidOperationException(
                        "A within-renderer merge group spans two renderers.");
                }

                if (group.Mode == MergeGroupMode.SharedForD4rk && renderers.Count < 2)
                {
                    throw new InvalidOperationException(
                        "A shared merge group lies on one renderer.");
                }
            }

            foreach (var outcome in analysis.Outcomes)
            {
                if (writeOf.TryGetValue(outcome.Renderer, out var write))
                {
                    if (outcome.SlotIndex != write.CapturedSlots.Count)
                    {
                        throw new InvalidOperationException(
                            "The merge capture skipped a slot of a" +
                            " renderer.");
                    }

                    write.CapturedSlots.Add(outcome.Material);
                }
            }

            writes.Sort((left, right) =>
                left.FirstCaptureOrder.CompareTo(right.FirstCaptureOrder));
            return writes;
        }

        // Reobserve once for the whole plan. Unmerged draws constrain order,
        // and a new material curve can revive an otherwise dead property.
        private static void Revalidate(GameObject root, MergeAnalysisResult analysis)
        {
            var bindings = analysis.Bindings ?? throw new InvalidOperationException(
                "A projected merge preview cannot authorize a stock write.");
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            if (graph.Refusal != AvatarAnimationRefusal.None ||
                graph.Layers.Count != analysis.Graph.Layers.Count)
                throw new InvalidOperationException("The committed merge graph changed after capture.");

            for (var i = 0; i < graph.Layers.Count; i++)
            {
                var before = analysis.Graph.Layers[i];
                var live = graph.Layers[i];
                if (before.ControllerName != live.ControllerName || before.LayerIndex != live.LayerIndex ||
                    before.BlendingMode != live.BlendingMode || !ReferenceEquals(before.NestedRoot, live.NestedRoot) ||
                    before.HasAvatarMask != live.HasAvatarMask ||
                    before.HasUnnormalizedDirectBlendTree != live.HasUnnormalizedDirectBlendTree ||
                    !before.Clips.SequenceEqual(live.Clips) || !before.Behaviours.SequenceEqual(live.Behaviours))
                    throw new InvalidOperationException("A committed merge layer changed after capture.");
            }

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (!analysis.Renderers.SequenceEqual(renderers))
                throw new InvalidOperationException("The merge renderers changed after capture.");
            for (var i = 0; i < renderers.Length; i++)
            {
                if (!ReferenceEquals(analysis.Meshes[i], UnityRendererGeometryExtractor.SharedMeshOf(renderers[i])))
                    throw new InvalidOperationException("A merge renderer changed its mesh after capture.");
            }

            analysis.Policies.Revalidate(analysis.Artist.Capture(root, graph));
            MergeUseCapture.RefreshAttestation();
            var outcomes = MergeAnalysis.CaptureForMerge(root, graph, bindings, analysis.Policies, analysis.GeneratedPages);
            if (outcomes.Count != analysis.Outcomes.Count)
                throw new InvalidOperationException("The merge slot count changed after capture.");
            for (var i = 0; i < outcomes.Count; i++)
            {
                var before = analysis.Outcomes[i];
                var live = outcomes[i];
                if (before.Renderer != live.Renderer || before.SlotIndex != live.SlotIndex ||
                    !ReferenceEquals(before.Material, live.Material) || before.Refusal != live.Refusal ||
                    !SameUse(before.Use, live.Use) ||
                    (analysis.RefusedSlots.TryGetValue(i, out var refused) &&
                     (live.Material == null || live.Material.renderQueue != refused.Queue ||
                      live.Material.shader != refused.Shader)))
                    throw new InvalidOperationException("The stock merge evidence for slot " +
                        before.SlotIndex + " of '" + before.Renderer.name + "' changed after capture.");
            }

            if (MergeAnalysis.SpecialMotionConflicts(graph, bindings, renderers, analysis.Uses, analysis.Plan).Count != 0)
                throw new InvalidOperationException("The stock merge would rewrite a special motion.");
        }

        private static bool SameUse(CapturedMergeUse before, CapturedMergeUse live)
        {
            if (before == null || live == null) return before == live;
            if (before.RendererIndex != live.RendererIndex || before.RendererPath != live.RendererPath ||
                before.SlotIndex != live.SlotIndex || before.SubmeshIndex != live.SubmeshIndex ||
                before.MeshInstanceId != live.MeshInstanceId || before.SubmeshCount != live.SubmeshCount ||
                before.CaptureOrder != live.CaptureOrder || before.MaterialInstanceId != live.MaterialInstanceId ||
                before.ShaderRowName != live.ShaderRowName || before.HeaderKey != live.HeaderKey ||
                before.LiveValueKey != live.LiveValueKey || before.RenderQueue != live.RenderQueue ||
                before.Blended != live.Blended || before.ZWrite != live.ZWrite ||
                before.DrawsOneColorPass != live.DrawsOneColorPass || before.Swapped != live.Swapped ||
                !before.AnimatedPropertyNames.SequenceEqual(live.AnimatedPropertyNames) ||
                !before.PropertyBlockNames.SequenceEqual(live.PropertyBlockNames) ||
                !before.PropertyBlockSlots.SequenceEqual(live.PropertyBlockSlots) ||
                before.SwapKeys.Count != live.SwapKeys.Count || before.SwapTargets.Count != live.SwapTargets.Count)
                return false;

            for (var i = 0; i < before.SwapKeys.Count; i++)
            {
                var a = before.SwapKeys[i];
                var b = live.SwapKeys[i];
                if (a.ClipName != b.ClipName || a.MaterialInstanceId != b.MaterialInstanceId ||
                    BitConverter.SingleToInt32Bits(a.Time) != BitConverter.SingleToInt32Bits(b.Time))
                    return false;
            }

            foreach (var target in before.SwapTargets)
            {
                if (!live.SwapTargets.TryGetValue(target.Key, out var current) ||
                    !SameUse(target.Value, current)) return false;
            }

            return true;
        }

        /// <summary>
        /// Computes the new slot array and the new index of every old
        /// slot. A group takes the place of its first slot on the
        /// renderer. All renderers in the group share its first captured
        /// material. Other slots keep their materials and move up past the slots
        /// that groups absorbed. A slot index is its submesh index for
        /// every grouped use, because the capture refuses a slot that
        /// shares a submesh.
        /// </summary>
        private static void PlanSlots(MergeAnalysisResult analysis, RendererWrite write)
        {
            var canonicalOfFirstSlot = new Dictionary<int, Material>();
            foreach (var group in write.Groups)
            {
                var firstSlot = int.MaxValue;
                var canonicalUse = MergeGroupRecord.CanonicalUse(analysis, group);
                foreach (var index in group.UseIndices)
                {
                    if (analysis.AdmittedOutcomes[index].Renderer != write.Renderer)
                    {
                        continue;
                    }

                    var use = analysis.Uses[index];
                    if (use.SubmeshCount != write.Source.subMeshCount)
                    {
                        throw new InvalidOperationException(
                            "A renderer of the merge plan changed its submesh count after capture.");
                    }

                    if (use.SlotIndex != use.SubmeshIndex)
                    {
                        throw new InvalidOperationException(
                            "A grouped use draws a submesh other than its" +
                            " slot index.");
                    }

                    firstSlot = Math.Min(firstSlot, use.SlotIndex);
                }

                canonicalOfFirstSlot.Add(
                    firstSlot, analysis.AdmittedOutcomes[canonicalUse].Material);
                foreach (var index in group.UseIndices)
                {
                    if (analysis.AdmittedOutcomes[index].Renderer != write.Renderer)
                    {
                        continue;
                    }

                    var slot = analysis.Uses[index].SlotIndex;
                    write.FirstSlotOf.Add(slot, firstSlot);
                }

                if (group.Tuples != null)
                {
                    write.TupleFirstSlots.Add(firstSlot);
                }
            }

            var newSlotOf = new int[write.CapturedSlots.Count];
            var absorbed = write.FirstSlotOf.Count - canonicalOfFirstSlot.Count;
            var newSlots = new Material[write.CapturedSlots.Count - absorbed];
            var next = 0;
            for (var slot = 0; slot < write.CapturedSlots.Count; slot++)
            {
                if (write.FirstSlotOf.TryGetValue(slot, out var firstSlot) &&
                    firstSlot != slot)
                {
                    newSlotOf[slot] = newSlotOf[firstSlot];
                    continue;
                }

                newSlotOf[slot] = next;
                newSlots[next++] = canonicalOfFirstSlot.TryGetValue(slot, out var canonical)
                    ? canonical
                    : write.CapturedSlots[slot];
            }

            write.NewSlotOf = newSlotOf;
            write.NewSlots = newSlots;
        }

        /// <summary>
        /// Moves every material slot curve of a changed renderer to the
        /// new index of its slot. A slot curve on a grouped slot means
        /// the capture missed a swap, so it throws, except on the first
        /// slot of a swap group, which holds the rewritten curve of the
        /// merged slot. Two renderers on one transform path share their
        /// curves, so their new indices must agree, or it throws. All
        /// old bindings of a clip are removed before the new ones are
        /// set, so a moved curve never overwrites another one.
        /// </summary>
        private static void RemapSlotCurves(
            GameObject avatarRoot,
            CommittedControllerGraphResult graph,
            List<RendererWrite> writes, List<CurveTransfer> transfers)
        {
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None)
            {
                throw new InvalidOperationException(
                    "The merge write needs the animation graph the capture" +
                    " read.");
            }

            var writesOfPath = new Dictionary<string, List<RendererWrite>>(
                StringComparer.Ordinal);
            foreach (var write in writes)
            {
                var path = AnimationUtility.CalculateTransformPath(
                    write.Renderer.transform, avatarRoot.transform);
                if (!writesOfPath.TryGetValue(path, out var list))
                {
                    list = new List<RendererWrite>();
                    writesOfPath.Add(path, list);
                }

                list.Add(write);
            }

            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.AvatarLayers)
            {
                foreach (var clip in layer.Clips)
                {
                    if (clip == null || !seen.Add(clip))
                    {
                        continue;
                    }

                    RemapClip(clip, writesOfPath, transfers);
                }
            }
        }

        private static void RemapClip(
            AnimationClip clip,
            Dictionary<string, List<RendererWrite>> writesOfPath, List<CurveTransfer> transfers)
        {
            foreach (var binding in AnimationUtility
                .GetObjectReferenceCurveBindings(clip))
            {
                if (transfers.Any(t => t.Clip == clip && t.Old.Equals(binding))) continue;
                if (!writesOfPath.TryGetValue(binding.path, out var writes) ||
                    binding.type == null ||
                    !LiveAnimationObservation.TryParseMaterialSlotBinding(
                        binding.propertyName, out var slot))
                {
                    continue;
                }

                var newSlot = -1;
                foreach (var write in writes)
                {
                    if (!binding.type.IsInstanceOfType(write.Renderer) ||
                        slot >= write.NewSlotOf.Length)
                    {
                        continue;
                    }

                    if (write.FirstSlotOf.ContainsKey(slot) && !write.TupleFirstSlots.Contains(slot))
                    {
                        throw new InvalidOperationException(
                            "A material slot curve targets a slot of a" +
                            " merge group that the capture did not mark as" +
                            " swapped.");
                    }

                    if (newSlot >= 0 && newSlot != write.NewSlotOf[slot])
                    {
                        throw new InvalidOperationException(
                            "Two merged renderers on one transform path" +
                            " move the same material slot curve to" +
                            " different slots.");
                    }

                    newSlot = write.NewSlotOf[slot];
                }

                if (newSlot < 0 || newSlot == slot)
                {
                    continue;
                }

                var moved = EditorCurveBinding.PPtrCurve(
                    binding.path,
                    binding.type,
                    MaterialSlotPrefix + newSlot + "]");
                transfers.Add(new CurveTransfer(clip, binding, moved, AnimationUtility.GetObjectReferenceCurve(clip, binding)));
            }
        }

        /// <summary>
        /// Prepare one clone per source mesh. Compare the actual submesh
        /// assignments, including ungrouped submeshes, before sharing it.
        /// Material identities can legitimately differ across renderers.
        /// </summary>
        private static void PrepareMesh(RendererWrite write, Dictionary<Mesh, RendererWrite> prepared)
        {
            var count = write.Source.subMeshCount;
            if (prepared.TryGetValue(write.Source, out var owner))
            {
                for (var submesh = 0; submesh < count; submesh++)
                {
                    if (FirstSlot(owner, submesh) != FirstSlot(write, submesh))
                    {
                        throw new InvalidOperationException(
                            "Two renderers of the merge plan share a mesh and group it differently.");
                    }
                }

                write.Clone = owner.Clone;
                return;
            }

            var groups = new List<List<int>>(count);
            for (var submesh = 0; submesh < count; submesh++)
            {
                var first = FirstSlot(write, submesh);
                if (first == submesh)
                {
                    groups.Add(new List<int> { submesh });
                }
                else
                {
                    groups[write.NewSlotOf[first]].Add(submesh);
                }
            }

            write.Clone = MergeMeshBuilder.Build(write.Source, groups);
            prepared.Add(write.Source, write);
        }

        private static int FirstSlot(RendererWrite write, int submesh)
        {
            return write.FirstSlotOf.TryGetValue(submesh, out var first) ? first : submesh;
        }

        /// <summary>
        /// Collapse each swap group onto its first slot's existing curve. The
        /// slot remap that follows moves it to the new index with
        /// every other slot curve, so no moved curve lands on it.
        /// </summary>
        private static void CollectTupleCurves(
            MergeAnalysisResult analysis,
            List<RendererWrite> writes, List<CurveTransfer> transfers)
        {
            foreach (var write in writes)
            {
                foreach (var group in write.Groups)
                {
                    if (group.Tuples == null)
                    {
                        continue;
                    }

                    var oldSlots = new List<int>(group.UseIndices.Count);
                    foreach (var index in group.UseIndices)
                    {
                        oldSlots.Add(analysis.Uses[index].SlotIndex);
                    }

                    MergeCurveRewrite.CollectTupleSwaps(
                        analysis.Graph,
                        analysis.Uses[group.UseIndices[0]].RendererPath,
                        write.Renderer.GetType(),
                        write.NewSlotOf[oldSlots[0]],
                        oldSlots,
                        group.Tuples.TupleMaterialIdsByUse, null, transfers);
                }
            }
        }

        private static void SetMesh(Renderer renderer, Mesh mesh)
        {
            if (renderer is SkinnedMeshRenderer skinned)
            {
                skinned.sharedMesh = mesh;
                return;
            }

            renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
        }

        /// <summary>
        /// Records one group record per kept group and the merge totals
        /// of the avatar. <see cref="MergeGroupRecord.RecordsOf"/>
        /// builds the records, so the inspector view shows the same
        /// records.
        /// </summary>
        private static void Record(
            AmusePlatformFinishState state,
            MergeAnalysisResult analysis)
        {
            foreach (var record in MergeGroupRecord.RecordsOf(analysis, analysis.Plan.Groups))
            {
                state.MergeGroups.Add(record);
                state.MergedUseCount += record.Uses.Count;
                state.MergeAddedBytes += record.AddedBytes;
                if (record.D4rkDependent)
                {
                    state.D4rkDependentUseCount += record.Uses.Count;
                }
            }
        }
    }
}
