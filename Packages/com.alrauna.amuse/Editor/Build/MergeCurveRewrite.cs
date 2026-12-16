using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// Rewrites the material property curves and the material slot
    /// curves of a merge group. It edits the clips of the committed
    /// controller graph only, which are the build's copies inside
    /// NDMF's virtual animator, so a source clip never changes. The
    /// merge write calls it before it sets any mesh or material
    /// reference. Spec sections 6.7 and 6.9.
    /// </summary>
    internal static class MergeCurveRewrite
    {
        private const string MaterialPrefix = "material.";
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";

        /// <summary>
        /// For every clip with a <c>material.&lt;property&gt;[.c]</c>
        /// float curve on any of <paramref name="rendererPaths"/>, adds
        /// an identical curve for
        /// <c>material.&lt;property&gt;_AmuseId&lt;k&gt;[.c]</c>, for k
        /// from 0 to <paramref name="idCount"/> − 1, on every listed
        /// path. The original curve stays, because other slots of the
        /// renderers may still read the property. Every listed path
        /// gets every copy, so the renderers of one group keep identical
        /// bindings. It throws before any change when two listed paths
        /// of one clip hold different curves for one component, because
        /// one copy cannot stand for both.
        /// </summary>
        internal static void DuplicatePerId(
            CommittedControllerGraphResult graph,
            IReadOnlyList<string> rendererPaths,
            string property,
            int idCount)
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

            if (rendererPaths == null || rendererPaths.Count == 0)
            {
                throw new ArgumentException(
                    "A merge group has at least one renderer path.",
                    nameof(rendererPaths));
            }

            if (string.IsNullOrEmpty(property))
            {
                throw new ArgumentException(
                    "An animated property needs a name.", nameof(property));
            }

            if (idCount < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(idCount), idCount, "A merge group has at least one ID.");
            }

            var listed = new HashSet<string>(rendererPaths, StringComparer.Ordinal);
            var writes = new List<(AnimationClip Clip, EditorCurveBinding Binding, AnimationCurve Curve)>();
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.Layers)
            {
                foreach (var clip in layer.Clips)
                {
                    if (clip == null || !seen.Add(clip))
                    {
                        continue;
                    }

                    foreach (var (component, binding, curve) in SourcesOf(clip, listed, property))
                    {
                        foreach (var path in rendererPaths)
                        {
                            for (var id = 0; id < idCount; id++)
                            {
                                writes.Add((
                                    clip,
                                    EditorCurveBinding.FloatCurve(
                                        path,
                                        binding.type,
                                        MaterialPrefix +
                                        LilToonMergeShaderGenerator.PerIdName(property, id) +
                                        component),
                                    curve));
                            }
                        }
                    }
                }
            }

            foreach (var (clip, binding, curve) in writes)
            {
                AnimationUtility.SetEditorCurve(clip, binding, curve);
            }
        }

        /// <summary>
        /// Rewrites the material slot curves of one swap group on
        /// <paramref name="rendererPath"/> (spec section 6.9, tuple
        /// route). In every clip that swaps the group, the curves of
        /// <paramref name="oldSlots"/> become one curve on
        /// <paramref name="newSlot"/> with the same key times. Each key
        /// selects the material of the tuple that the old curves'
        /// materials at that key form, by the tuple identity of
        /// <paramref name="tupleMaterialIdsByUse"/> (one list per old
        /// slot, in the order of <paramref name="oldSlots"/>, one
        /// material id per tuple). A key back to the defaults selects
        /// tuple 0. Only bindings whose type
        /// <paramref name="rendererType"/> is drive the renderer, so
        /// only those change. It edits the clips of the committed graph
        /// only, as <see cref="AlphaSeparationApply"/> does with
        /// <see cref="EditorCurveBinding.PPtrCurve"/>. It throws before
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
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse,
            IReadOnlyDictionary<int, Material> tupleMaterialByTupleIndex)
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

            if (tupleMaterialByTupleIndex == null)
            {
                throw new ArgumentNullException(nameof(tupleMaterialByTupleIndex));
            }

            if (oldSlots.Count < 2 || tupleMaterialIdsByUse.Count != oldSlots.Count)
            {
                throw new ArgumentException(
                    "A swap group has two or more slots and the tuples of each.",
                    nameof(oldSlots));
            }

            var tupleCount = tupleMaterialIdsByUse[0].Count;
            for (var tuple = 0; tuple < tupleCount; tuple++)
            {
                if (!tupleMaterialByTupleIndex.TryGetValue(tuple, out var material) || material == null)
                {
                    throw new ArgumentException(
                        "Every tuple has a material.", nameof(tupleMaterialByTupleIndex));
                }
            }

            var writes = new List<(AnimationClip Clip, EditorCurveBinding[] Old, EditorCurveBinding New,
                ObjectReferenceKeyframe[] Curve)>();
            var seen = new HashSet<AnimationClip>();
            foreach (var layer in graph.Layers)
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
                        TupleCurve(clip, old, tupleMaterialIdsByUse, tupleMaterialByTupleIndex)));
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
            IReadOnlyList<IReadOnlyList<int>> tupleMaterialIdsByUse,
            IReadOnlyDictionary<int, Material> tupleMaterialByTupleIndex)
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

            var keys = new ObjectReferenceKeyframe[curves[0].Length];
            for (var key = 0; key < keys.Length; key++)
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

                        same &= (value == null ? 0 : value.GetInstanceID()) ==
                                tupleMaterialIdsByUse[position][tuple];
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

                keys[key] = new ObjectReferenceKeyframe
                {
                    time = time,
                    value = tupleMaterialByTupleIndex[selected],
                };
            }

            return keys;
        }

        /// <summary>
        /// The curve of each component of the property on the listed
        /// paths of one clip, by component suffix (empty for a float,
        /// for example ".r" for a color). It throws when two paths hold
        /// different curves or renderer types for one component.
        /// </summary>
        private static List<(string Component, EditorCurveBinding Binding, AnimationCurve Curve)>
            SourcesOf(AnimationClip clip, HashSet<string> listed, string property)
        {
            var sources = new SortedDictionary<string, (EditorCurveBinding Binding, AnimationCurve Curve)>(
                StringComparer.Ordinal);
            foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            {
                if (!listed.Contains(binding.path) ||
                    !RendererAnimationFacts.TryStripMaterialProperty(
                        binding.propertyName, out var stripped) ||
                    !string.Equals(stripped, property, StringComparison.Ordinal))
                {
                    continue;
                }

                var component = binding.propertyName.Substring(
                    MaterialPrefix.Length + property.Length);
                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (!sources.TryGetValue(component, out var known))
                {
                    sources.Add(component, (binding, curve));
                    continue;
                }

                if (known.Binding.type != binding.type || !SameCurve(known.Curve, curve))
                {
                    throw new InvalidOperationException(
                        "Two renderers of one merge group animate '" + property +
                        "' differently in one clip.");
                }
            }

            var result = new List<(string, EditorCurveBinding, AnimationCurve)>(sources.Count);
            foreach (var pair in sources)
            {
                result.Add((pair.Key, pair.Value.Binding, pair.Value.Curve));
            }

            return result;
        }

        /// <summary>
        /// Whether two curves are equal in exactly the fields the
        /// capture's curve signature encodes: the wrap modes, and the
        /// bits of each key's time, value, tangents and weights with its
        /// weighted mode. The tangent mode is editor data that the curve
        /// evaluation never reads, and the signature leaves it out, so a
        /// planner that admitted two renderers by their signatures never
        /// reaches the throw of <see cref="SourcesOf"/>.
        /// </summary>
        private static bool SameCurve(AnimationCurve left, AnimationCurve right)
        {
            if (left.preWrapMode != right.preWrapMode ||
                left.postWrapMode != right.postWrapMode ||
                left.length != right.length)
            {
                return false;
            }

            var leftKeys = left.keys;
            var rightKeys = right.keys;
            for (var index = 0; index < leftKeys.Length; index++)
            {
                var a = leftKeys[index];
                var b = rightKeys[index];
                if (!SameBits(a.time, b.time) ||
                    !SameBits(a.value, b.value) ||
                    !SameBits(a.inTangent, b.inTangent) ||
                    !SameBits(a.outTangent, b.outTangent) ||
                    !SameBits(a.inWeight, b.inWeight) ||
                    !SameBits(a.outWeight, b.outWeight) ||
                    a.weightedMode != b.weightedMode)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameBits(float left, float right)
        {
            return BitConverter.SingleToInt32Bits(left) == BitConverter.SingleToInt32Bits(right);
        }
    }
}
