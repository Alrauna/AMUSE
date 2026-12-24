using System;
using System.Collections.Generic;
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
        internal static void RewriteTupleSwaps(
            CommittedControllerGraphResult graph,
            string rendererPath,
            Type rendererType,
            int newSlot,
            IReadOnlyList<int> oldSlots,
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse)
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

            var writes = new List<(AnimationClip Clip, EditorCurveBinding[] Old, EditorCurveBinding New,
                ObjectReferenceKeyframe[] Curve)>();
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

                    writes.Add((
                        clip,
                        old,
                        EditorCurveBinding.PPtrCurve(
                            rendererPath, old[0].type, MaterialSlotPrefix + newSlot + "]"),
                        TupleCurve(clip, old, tupleMaterialIdsByUse)));
                }
            }

            foreach (var (clip, old, _, _) in writes)
            {
                foreach (var binding in old)
                {
                    AnimationUtility.SetObjectReferenceCurve(clip, binding, null);
                }
            }

            foreach (var (clip, _, binding, curve) in writes)
            {
                AnimationUtility.SetObjectReferenceCurve(clip, binding, curve);
            }
        }

        /// <summary>
        /// The one curve that swaps the merged slot in a clip: the key
        /// times of the old curves, each with the material of its tuple.
        /// </summary>
        private static ObjectReferenceKeyframe[] TupleCurve(
            AnimationClip clip,
            EditorCurveBinding[] old,
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse)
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
            }

            return curves[0];
        }

        private static bool SameBits(float left, float right)
        {
            return BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);
        }
    }
}
