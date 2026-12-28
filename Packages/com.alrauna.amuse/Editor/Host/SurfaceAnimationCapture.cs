using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf.animator;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal sealed class SurfaceTrack
    {
        internal readonly AnimationClip Clip;
        internal readonly EditorCurveBinding Binding;
        internal readonly string Property, Suffix, Signature;
        internal readonly int Slot, Channel;
        internal readonly AnimationCurve Curve;
        internal readonly ObjectReferenceKeyframe[] Keys;

        internal SurfaceTrack(AnimationClip clip, EditorCurveBinding binding, string property, string suffix, int slot)
        {
            Clip = clip;
            Binding = binding;
            Property = property;
            Suffix = suffix;
            Slot = slot;
            Channel = suffix.Length == 0 ? 0 : "rgb".IndexOf(suffix[1]);
            if (slot >= 0) Keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
            else Curve = AnimationUtility.GetEditorCurve(clip, binding);
            Signature = clip.GetInstanceID() + ":" + binding.type.AssemblyQualifiedName + ":" + binding.propertyName +
                ":" + SurfaceAnimationCapture.Bits(Curve, Keys);
        }
    }

    internal sealed class SurfaceAnimationCapture
    {
        private readonly Dictionary<string, List<SurfaceTrack>> tracks = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SurfaceAnimationRefusal> refused = new(StringComparer.Ordinal);
        private readonly Dictionary<AnimationClip, string> layers = new();
        internal readonly CommittedControllerGraphResult Graph;
        private SurfaceAnimationCapture(CommittedControllerGraphResult graph) => Graph = graph;
        internal IReadOnlyList<SurfaceTrack> Tracks(string path) => tracks.TryGetValue(path, out var list) ? list : Array.Empty<SurfaceTrack>();
        internal bool Active(string path) => tracks.ContainsKey(path) && !refused.ContainsKey(path);
        internal SurfaceAnimationRefusal Refusal(string path) => refused.TryGetValue(path, out var why) ? why : SurfaceAnimationRefusal.None;
        internal string Witness(string path) => Refusal(path) + ":" + string.Join("|", Tracks(path).Select(t => layers[t.Clip] + ":" + t.Signature));

        // NDMF's controller rebind installs a renderer-wide block of slot-zero defaults. Never
        // accept a per-slot block or a value that is not the exact default of a committed writer.
        internal bool AnimatorDefaults(MergeUseOutcome slot)
        {
            if (!slot.Renderer.HasPropertyBlock()) return true;
            if (slot.Use == null || slot.Use.PropertyBlockSlots.Count != 0 || slot.Use.PropertyBlockNames.Count == 0 ||
                !Active(slot.Use.RendererPath)) return false;
            var tracks = Tracks(slot.Use.RendererPath);
            var block = new MaterialPropertyBlock();
            slot.Renderer.GetPropertyBlock(block);
            var zero = slot.Renderer.sharedMaterial;
            foreach (var name in slot.Use.PropertyBlockNames)
            {
                if (!tracks.Any(t => t.Property == name && MaterialPolicyInputs.Original(t.Clip) != t.Clip) ||
                    zero == null || !zero.HasProperty(name)) return false;
                if (zero.HasColor(name))
                {
                    if (!block.HasColor(name)) return false;
                    // A partial color binding installs zeros for components with no binding. Compare
                    // only this exact rebind representation, not an arbitrary renderer override.
                    var expected = zero.GetColor(name);
                    var actual = block.GetColor(name);
                    for (int c = 0; c < 4; ++c)
                    {
                        float value = tracks.Any(t => t.Property == name && t.Channel == c) ? expected[c] : 0;
                        if (actual[c] != value && actual[c] != Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(value))) return false;
                    }
                }
                else if (!zero.HasFloat(name) || !block.HasFloat(name) ||
                    BitConverter.SingleToInt32Bits(block.GetFloat(name)) != BitConverter.SingleToInt32Bits(zero.GetFloat(name))) return false;
            }
            return true;
        }

        internal static SurfaceAnimationCapture Capture(GameObject root, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, IReadOnlyList<MergeUseOutcome> slots)
        {
            var result = new SurfaceAnimationCapture(graph);
            var paths = slots.Where(s => s.Use != null).ToLookup(s => s.Use.RendererPath, StringComparer.Ordinal);
            var owners = root.GetComponentsInChildren<Transform>(true).ToLookup(t => AnimationUtility.CalculateTransformPath(t, root.transform));
            foreach (var clip in graph.AvatarLayers.SelectMany(l => l.Clips).Where(c => c != null).Distinct())
            {
                var membership = graph.Layers.Select((l, i) => (Layer: l, Index: i)).Where(p => p.Layer.Clips.Contains(clip)).ToArray();
                result.layers.Add(clip, string.Join(",", membership.Select(p => p.Index + "/" + p.Layer.LayerIndex + "/" + p.Layer.ControllerName)));
                var blocked = bindings.IsSpecialMotion(clip) || graph.HasNestedUse(clip) ? SurfaceAnimationRefusal.SpecialMotion :
                    membership.Any(p => p.Layer.HasAvatarMask) ? SurfaceAnimationRefusal.MaskedLayer :
                    membership.Any(p => p.Layer.BlendingMode != AnimatorLayerBlendingMode.Override || p.Layer.HasUnnormalizedDirectBlendTree)
                        ? SurfaceAnimationRefusal.UnknownWriter : SurfaceAnimationRefusal.None;
                foreach (var binding in AnimationUtility.GetCurveBindings(clip)) Observe(binding, false);
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip)) Observe(binding, true);

                void Observe(EditorCurveBinding binding, bool objects)
                {
                    string path = binding.path;
                    if (!paths.Contains(path)) return;
                    var first = paths[path].First();
                    void Reject(SurfaceAnimationRefusal why) => result.refused.TryAdd(path, why);
                    if (blocked != SurfaceAnimationRefusal.None) { Reject(blocked); return; }
                    if (owners[path].Count() != 1 || binding.type != first.Renderer.GetType() ||
                        RendererAnimationFacts.HasNestedController(first.Renderer.transform, root.transform))
                    { Reject(SurfaceAnimationRefusal.UnknownWriter); return; }
                    int slot = -1;
                    string property = null, suffix = string.Empty;
                    if (objects)
                    {
                        if (!LiveAnimationObservation.TryParseMaterialSlotBinding(binding.propertyName, out slot) ||
                            !paths[path].Any(s => s.SlotIndex == slot)) { Reject(SurfaceAnimationRefusal.SlotClosure); return; }
                    }
                    else
                    {
                        if (!RendererAnimationFacts.TryStripMaterialProperty(binding.propertyName, out property))
                        { Reject(SurfaceAnimationRefusal.UnsupportedProperty); return; }
                        suffix = binding.propertyName.Substring("material.".Length + property.Length);
                        if (suffix != "" && suffix != ".r" && suffix != ".g" && suffix != ".b")
                        { Reject(SurfaceAnimationRefusal.UnsupportedProperty); return; }
                    }
                    var track = new SurfaceTrack(clip, binding, property, suffix, slot);
                    if (objects)
                    {
                        if (track.Keys.Length == 0) { Reject(SurfaceAnimationRefusal.SlotClosure); return; }
                        float prior = float.NegativeInfinity;
                        foreach (var key in track.Keys)
                        {
                            if (!(key.value is Material material) || material == null || !float.IsFinite(key.time) || !(key.time > prior))
                            { Reject(SurfaceAnimationRefusal.SlotClosure); return; }
                            prior = key.time;
                        }
                    }
                    else if (track.Curve == null || track.Curve.length == 0 || track.Curve.keys.Any(k => !float.IsFinite(k.time) || !float.IsFinite(k.value)))
                    { Reject(SurfaceAnimationRefusal.UnknownWriter); return; }
                    if (!result.tracks.TryGetValue(path, out var list)) result.tracks.Add(path, list = new List<SurfaceTrack>());
                    if (list.Any(t => t.Clip == clip && t.Binding.propertyName == binding.propertyName)) Reject(SurfaceAnimationRefusal.BindingCollision);
                    list.Add(track);
                }
            }
            return result;
        }

        internal static string Bits(AnimationCurve curve, ObjectReferenceKeyframe[] keys = null)
        {
            var b = new StringBuilder();
            void Float(float value) => b.Append(':').Append(BitConverter.SingleToInt32Bits(value));
            if (keys != null)
            {
                foreach (var key in keys)
                {
                    Float(key.time);
                    b.Append('@').Append(key.value == null ? 0 : key.value.GetInstanceID());
                }
            }
            else if (curve != null)
            {
                b.Append(curve.preWrapMode).Append('/').Append(curve.postWrapMode);
                for (int i = 0; i < curve.length; i++)
                {
                    var k = curve[i];
                    Float(k.time); Float(k.value); Float(k.inTangent); Float(k.outTangent); Float(k.inWeight); Float(k.outWeight);
                    b.Append(':').Append(k.weightedMode).Append(':').Append(AnimationUtility.GetKeyBroken(curve, i))
                        .Append(':').Append(AnimationUtility.GetKeyLeftTangentMode(curve, i)).Append(':').Append(AnimationUtility.GetKeyRightTangentMode(curve, i));
                }
            }
            return b.ToString();
        }
    }
}
