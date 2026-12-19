// TRANSIENT HOST OBSERVATION ONLY. These types intentionally may hold live
// UnityEngine.Object references while host evidence is being captured. Analysis
// and immutable captured-evidence types must never reference them; Task 10 is the
// one-way boundary that replaces every live reference with immutable evidence.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class LiveFloatObservation
    {
        internal LiveFloatObservation(
            string path,
            string typeName,
            string propertyName,
            bool isFiniteExact,
            IList<float> values)
        {
            Path = path;
            TypeName = typeName;
            PropertyName = propertyName;
            IsFiniteExact = isFiniteExact;
            Values = new ReadOnlyCollection<float>(new List<float>(values));
        }

        internal string Path { get; }
        internal string TypeName { get; }
        internal string PropertyName { get; }
        internal bool IsFiniteExact { get; }
        internal IReadOnlyList<float> Values { get; }
    }

    internal sealed class LiveObjectObservation
    {
        internal LiveObjectObservation(
            string path,
            string typeName,
            string propertyName,
            IList<UnityEngine.Object> values)
        {
            Path = path;
            TypeName = typeName;
            PropertyName = propertyName;
            Values = new ReadOnlyCollection<UnityEngine.Object>(
                new List<UnityEngine.Object>(values));
        }

        internal string Path { get; }
        internal string TypeName { get; }
        internal string PropertyName { get; }
        internal IReadOnlyList<UnityEngine.Object> Values { get; }
    }

    internal sealed class LiveClipObservation
    {
        internal LiveClipObservation(
            string name,
            bool isSpecialMotion,
            bool isFromAdditiveLayer,
            IList<LiveFloatObservation> floats,
            IList<LiveObjectObservation> objects)
        {
            Name = name;
            IsSpecialMotion = isSpecialMotion;
            IsFromAdditiveLayer = isFromAdditiveLayer;
            Floats = new ReadOnlyCollection<LiveFloatObservation>(
                new List<LiveFloatObservation>(floats));
            Objects = new ReadOnlyCollection<LiveObjectObservation>(
                new List<LiveObjectObservation>(objects));
        }

        internal string Name { get; }
        internal bool IsSpecialMotion { get; }

        /// <summary>
        /// True when this clip occurrence was observed on a layer whose
        /// blending mode is additive. Layer weight is not modeled.
        /// </summary>
        internal bool IsFromAdditiveLayer { get; }
        internal IReadOnlyList<LiveFloatObservation> Floats { get; }
        internal IReadOnlyList<LiveObjectObservation> Objects { get; }
    }

    internal static class LiveAnimationObservation
    {
        private const string MaterialSlotPrefix = "m_Materials.Array.data[";

        internal static LiveClipObservation ObserveClip(
            AnimationClip clip,
            bool isSpecialMotion,
            bool isFromAdditiveLayer)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));

            return ObserveBindings(
                clip.name,
                isSpecialMotion,
                isFromAdditiveLayer,
                AnimationUtility.GetCurveBindings(clip),
                binding => AnimationUtility.GetEditorCurve(clip, binding).keys,
                AnimationUtility.GetObjectReferenceCurveBindings(clip),
                binding => AnimationUtility.GetObjectReferenceCurve(clip, binding));
        }

        /// <summary>
        /// The virtual-clip counterpart of <see cref="ObserveClip"/>. NDMF's
        /// committed controllers carry virtual clips whose curves live in
        /// memory, so the same facts must be observable without an
        /// <see cref="AnimationClip"/> asset. The binding order matches
        /// the real-clip observation through the virtual clip's own
        /// accessors.
        /// </summary>
        internal static LiveClipObservation ObserveVirtualClip(
            nadena.dev.ndmf.animator.VirtualClip clip,
            bool isSpecialMotion,
            bool isFromAdditiveLayer)
        {
            if (clip == null) throw new ArgumentNullException(nameof(clip));

            return ObserveBindings(
                clip.Name,
                isSpecialMotion,
                isFromAdditiveLayer,
                clip.GetFloatCurveBindings(),
                binding => clip.GetFloatCurve(binding).keys,
                clip.GetObjectCurveBindings(),
                binding => clip.GetObjectCurve(binding));
        }

        /// <summary>
        /// The one observation core both clip kinds share: it walks the
        /// float and object-reference binding sets and reads each curve's
        /// keys through the caller's accessors, so real assets and
        /// in-memory virtual clips produce identically ordered facts.
        /// </summary>
        private static LiveClipObservation ObserveBindings(
            string clipName,
            bool isSpecialMotion,
            bool isFromAdditiveLayer,
            IEnumerable<EditorCurveBinding> floatBindings,
            Func<EditorCurveBinding, Keyframe[]> readFloatKeys,
            IEnumerable<EditorCurveBinding> objectBindings,
            Func<EditorCurveBinding, ObjectReferenceKeyframe[]> readObjectKeys)
        {
            var floats = new List<LiveFloatObservation>();
            foreach (var binding in floatBindings)
            {
                var keys = readFloatKeys(binding);
                var values = new float[keys.Length];
                for (var index = 0; index < keys.Length; index++)
                {
                    values[index] = keys[index].value;
                }

                floats.Add(new LiveFloatObservation(
                    binding.path,
                    binding.type.FullName,
                    binding.propertyName,
                    IsFiniteExact(keys),
                    values));
            }

            var objects = new List<LiveObjectObservation>();
            foreach (var binding in objectBindings)
            {
                var keys = readObjectKeys(binding);
                var values = new UnityEngine.Object[keys.Length];
                for (var index = 0; index < keys.Length; index++)
                {
                    values[index] = keys[index].value;
                }

                objects.Add(new LiveObjectObservation(
                    binding.path,
                    binding.type.FullName,
                    binding.propertyName,
                    values));
            }

            return new LiveClipObservation(
                clipName, isSpecialMotion, isFromAdditiveLayer,
                floats, objects);
        }

        internal static bool TryParseMaterialSlotBinding(
            string propertyName,
            out int slotIndex)
        {
            slotIndex = default;
            if (propertyName == null ||
                !propertyName.StartsWith(
                    MaterialSlotPrefix, StringComparison.Ordinal) ||
                !propertyName.EndsWith("]", StringComparison.Ordinal))
            {
                return false;
            }

            var indexLength = propertyName.Length - MaterialSlotPrefix.Length - 1;
            return indexLength > 0 && int.TryParse(
                propertyName.Substring(MaterialSlotPrefix.Length, indexLength),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out slotIndex);
        }

        internal static bool IsFiniteExact(IReadOnlyList<Keyframe> keys)
        {
            if (keys.Count == 0) return false;

            foreach (var key in keys)
            {
                if (key.weightedMode != WeightedMode.None) return false;
                if (float.IsNaN(key.value) || float.IsInfinity(key.value))
                {
                    // A non-finite key value never animates a proof-relevant
                    // property exactly. Answer false before the adjacency
                    // loop, so a degenerate run of equal non-finite keys
                    // cannot pass as a flat run.
                    return false;
                }
            }

            for (var index = 0; index + 1 < keys.Count; index++)
            {
                var left = keys[index];
                var right = keys[index + 1];
                var stepped =
                    left.outTangent == float.PositiveInfinity &&
                    right.inTangent == float.PositiveInfinity;
                var exactlyFlat =
                    left.value == right.value &&
                    left.outTangent == 0f &&
                    right.inTangent == 0f;
                if (!stepped && !exactlyFlat) return false;
            }

            return true;
        }
    }
}
