using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Collapses the material slot curves of a stock merge group. Only
    /// the first slot's curve survives. It edits the committed
    /// controller graph only, which are the build's copies inside
    /// NDMF's virtual animator, so a source clip never changes. The
    /// merge write calls it before it sets any mesh or material
    /// reference.
    /// </summary>
    internal static class MergeCurveRewrite
    {
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";

        internal static void CollectBatch(RendererBatch batch, List<CurveTransfer> transfers)
        {
            var animation = batch.Animation;
            if (!animation.RequiresPatch) return;
            string path = batch.Plan.Members[0].Path;
            var type = batch.Survivor.GetType();
            foreach (var member in batch.Plan.Members)
            foreach (var track in animation.Capture.Tracks(member.Path))
            {
                if (track.Slot >= 0)
                {
                    int order = member.Orders[track.Slot];
                    if (animation.Plan.Orders.Contains(order)) continue;
                    int index = Enumerable.Range(0, batch.Groups.Count).Single(i => batch.Groups[i].Contains(order));
                    if (track.Slot != index || path != member.Path)
                        transfers.Add(new CurveTransfer(track.Clip, track.Binding,
                            EditorCurveBinding.PPtrCurve(path, type, MaterialSlotPrefix + index + "]"), track.Keys));
                    continue;
                }
                var kind = animation.Plan.Writer(member.Index, track.Property);
                if (kind == SurfaceWriter.Static) throw new InvalidOperationException("An animated input lost its writer.");
                var driver = kind == SurfaceWriter.Uniform ? null : animation.Plan.Driver(member.Index, track.Property);
                var name = driver == null ? track.Property : driver.Name;
                var destination = EditorCurveBinding.FloatCurve(path, type, "material." + name + track.Suffix);
                transfers.Add(new CurveTransfer(track.Clip, track.Binding, destination, track.Curve));
            }
            if (animation.Tuples == null) return;
            var replacements = Enumerable.Range(0, animation.Plan.TupleCount).Select(i => animation.Prepared[i]).ToArray();
            var targets = animation.Sources[0];
            foreach (var clip in animation.Clips)
            {
                var ordered = new List<SurfaceTrack>();
                foreach (var slot in targets)
                {
                    var track = animation.Capture.Tracks(slot.Use.RendererPath).SingleOrDefault(t => t.Clip == clip && t.Slot == slot.SlotIndex);
                    if (track != null) ordered.Add(track);
                }
                if (ordered.Count == 0) continue;
                if (ordered.Count != targets.Length) throw new InvalidOperationException("A synchronized swap lost a member.");
                var bindings = ordered.Select(t => t.Binding).ToArray();
                var curve = TupleCurve(clip, bindings, animation.Tuples.TupleMaterialIdsByUse, replacements);
                int output = Enumerable.Range(0, batch.Groups.Count).Single(i => batch.Groups[i].Contains(animation.Plan.Orders[0]));
                var next = EditorCurveBinding.PPtrCurve(path, type, MaterialSlotPrefix + output + "]");
                for (int i = 0; i < ordered.Count; ++i)
                    transfers.Add(new CurveTransfer(clip, bindings[i], i == 0 ? next : (EditorCurveBinding?)null, ordered[i].Keys, curve));
            }
        }


        /// <summary>
        /// Rewrites the material slot curves of one swap group on
        /// <paramref name="rendererPath"/> (spec section 6.9, tuple
        /// route). In every clip that swaps the group, the curves of
        /// <paramref name="oldSlots"/> become one curve on
        /// <paramref name="newSlot"/> with the same key times and the first
        /// slot's original references. Validate every key against the entire
        /// planned tuple, not just that first slot. Throw before
        /// any change when a clip swaps only some of the old slots, at
        /// other times, or to materials that form no planned tuple,
        /// because the graph then differs from the one the plan read.
        /// </summary>
        internal static void CollectTupleSwaps(
            CommittedControllerGraphResult graph,
            string rendererPath,
            Type rendererType,
            int newSlot,
            IReadOnlyList<int> oldSlots,
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse,
            IReadOnlyList<Material> replacements, List<CurveTransfer> transfers)
        {
            if (graph == null)
            {
                throw new ArgumentNullException(nameof(graph));
            }

            if (graph.Refusal != AvatarAnimationRefusal.None)
            {
                throw new InvalidOperationException(
                    "The curve rewrite needs the animation graph that the" +
                    " capture read.");
            }

            if (rendererPath == null)
            {
                throw new ArgumentNullException(nameof(rendererPath));
            }

            if (rendererType == null)
            {
                throw new ArgumentNullException(nameof(rendererType));
            }

            if (oldSlots == null)
            {
                throw new ArgumentNullException(nameof(oldSlots));
            }

            if (tupleMaterialIdsByUse == null)
            {
                throw new ArgumentNullException(nameof(tupleMaterialIdsByUse));
            }

            if (oldSlots.Count < 2 || tupleMaterialIdsByUse.Count != oldSlots.Count)
            {
                throw new ArgumentException(
                    "A swap group has two or more slots and the tuples of each.",
                    nameof(oldSlots));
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

                    var old = new EditorCurveBinding[oldSlots.Count];
                    var found = 0;
                    foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                    {
                        if (!string.Equals(binding.path, rendererPath, StringComparison.Ordinal) ||
                            binding.type == null ||
                            !binding.type.IsAssignableFrom(rendererType) ||
                            !LiveAnimationObservation.TryParseMaterialSlotBinding(
                                binding.propertyName, out var slot))
                        {
                            continue;
                        }

                        for (var position = 0; position < oldSlots.Count; position++)
                        {
                            if (oldSlots[position] != slot)
                            {
                                continue;
                            }

                            if (old[position].propertyName != null)
                            {
                                throw new InvalidOperationException(
                                    "A clip swaps one slot of a swap group with two curves.");
                            }

                            old[position] = binding;
                            found++;
                        }
                    }

                    if (found == 0)
                    {
                        continue;
                    }

                    if (found != oldSlots.Count)
                    {
                        throw new InvalidOperationException(
                            "The clip '" + clip.name + "' swaps only some slots of a" +
                            " swap group.");
                    }

                    var next = EditorCurveBinding.PPtrCurve(rendererPath, old[0].type, MaterialSlotPrefix + newSlot + "]");
                    var tuple = TupleCurve(clip, old, tupleMaterialIdsByUse, replacements);
                    for (int i = 0; i < old.Length; ++i)
                        transfers.Add(new CurveTransfer(clip, old[i], i == 0 ? next : (EditorCurveBinding?)null,
                            AnimationUtility.GetObjectReferenceCurve(clip, old[i]), tuple));
                }
            }
        }

        /// <summary>
        /// The one curve that swaps the merged slot in a clip: the key
        /// times of the old curves, each with the material of its tuple.
        /// </summary>
        internal static ObjectReferenceKeyframe[] TupleCurve(
            AnimationClip clip,
            EditorCurveBinding[] old,
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse, IReadOnlyList<Material> replacements)
        {
            var curves = new ObjectReferenceKeyframe[old.Length][];
            for (var position = 0; position < old.Length; position++)
            {
                curves[position] = AnimationUtility.GetObjectReferenceCurve(clip, old[position]);
                if (curves[position].Length != curves[0].Length)
                {
                    throw new InvalidOperationException(
                        "The clip '" + clip.name + "' swaps the slots of a swap group" +
                        " at different times.");
                }
            }

            for (var key = 0; key < curves[0].Length; key++)
            {
                var time = curves[0][key].time;
                var selected = -1;
                for (var tuple = 0; tuple < tupleMaterialIdsByUse[0].Count && selected < 0; tuple++)
                {
                    var same = true;
                    for (var position = 0; position < old.Length; position++)
                    {
                        var value = curves[position][key].value;
                        if (!SameBits(curves[position][key].time, time))
                        {
                            throw new InvalidOperationException(
                                "The clip '" + clip.name + "' swaps the slots of a swap" +
                                " group at different times.");
                        }

                        same &= value != null && value.GetInstanceID() == tupleMaterialIdsByUse[position][tuple];
                    }

                    if (same)
                    {
                        selected = tuple;
                    }
                }

                if (selected < 0)
                {
                    throw new InvalidOperationException(
                        "The clip '" + clip.name + "' swaps a swap group to materials" +
                        " that form no planned tuple.");
                }
                if (replacements != null) curves[0][key].value = replacements[selected];
            }

            return curves[0];
        }

        private static bool SameBits(float left, float right)
        {
            return BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);
        }
    }
}
