using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal sealed class CurveTransfer
    {
        internal readonly AnimationClip Clip;
        internal readonly EditorCurveBinding Old;
        internal readonly EditorCurveBinding? Destination;
        internal readonly AnimationCurve Float;
        internal readonly ObjectReferenceKeyframe[] Objects;
        internal readonly string Expected;
        internal string Result => SurfaceAnimationCapture.Bits(Float, Objects);

        internal CurveTransfer(AnimationClip clip, EditorCurveBinding old, EditorCurveBinding? destination,
            ObjectReferenceKeyframe[] original, ObjectReferenceKeyframe[] next = null)
        {
            Clip = clip;
            Old = old;
            Destination = destination;
            Objects = next ?? original;
            Expected = SurfaceAnimationCapture.Bits(null, original);
        }

        internal CurveTransfer(AnimationClip clip, EditorCurveBinding old, EditorCurveBinding? destination, AnimationCurve original)
        {
            Clip = clip;
            Old = old;
            Destination = destination;
            Float = original;
            Expected = SurfaceAnimationCapture.Bits(original);
        }
    }

    // One destination map per clip, including untouched bindings. Validate every input before removing any curve.
    internal sealed class MergeCurvePatch
    {
        private sealed class Edits
        {
            internal AnimationClip Clip;
            internal Dictionary<EditorCurveBinding, string> Before, After;
            internal readonly HashSet<EditorCurveBinding> Remove = new();
            internal readonly Dictionary<EditorCurveBinding, CurveTransfer> Add = new();
        }
        private readonly List<Edits> edits = new();

        internal static bool Owned(BuildContext context, CommittedControllerGraphResult graph, AnimationClip clip)
        {
            if (clip == null || graph.HasNestedUse(clip) || !context.IsTemporaryAsset(clip) ||
                !graph.AvatarLayers.Any(l => l.Clips.Contains(clip))) return false;
            var state = context.GetState<AmusePlatformFinishState>();
            return state.AnimatorBindings?.IsSpecialMotion(clip) != true &&
                (state.StructuralGraph == null || MaterialPolicyInputs.Original(clip) != clip);
        }

        internal static MergeCurvePatch Prepare(BuildContext context, CommittedControllerGraphResult graph,
            IReadOnlyList<CurveTransfer> transfers)
        {
            var patch = new MergeCurvePatch();
            if (graph == null || graph.Refusal != AvatarAnimationRefusal.None) throw Changed();
            foreach (var group in transfers.GroupBy(t => t.Clip))
            {
                if (!Owned(context, graph, group.Key)) throw new InvalidOperationException("A curve target is not a committed build-owned clip.");
                var change = new Edits { Clip = group.Key, Before = Snapshot(group.Key) };
                change.After = new Dictionary<EditorCurveBinding, string>(change.Before);
                foreach (var transfer in group)
                {
                    if (!change.Before.TryGetValue(transfer.Old, out string bits) || bits != transfer.Expected ||
                        !change.Remove.Add(transfer.Old)) throw Changed();
                    change.After.Remove(transfer.Old);
                }
                foreach (var transfer in group)
                {
                    if (!transfer.Destination.HasValue) continue;
                    var to = transfer.Destination.Value;
                    if (change.After.TryGetValue(to, out string occupied))
                    {
                        if (!change.Add.ContainsKey(to) || occupied != transfer.Result) throw Changed();
                        continue;
                    }
                    change.Add.Add(to, transfer);
                    change.After.Add(to, transfer.Result);
                }
                patch.edits.Add(change);
            }
            return patch;
        }

        internal void VerifyResult()
        {
            foreach (var edit in edits) Check(edit.Clip, edit.After);
        }

        internal void Apply()
        {
            foreach (var edit in edits) Check(edit.Clip, edit.Before);
            foreach (var edit in edits)
            {
                foreach (var binding in edit.Remove)
                    if (binding.isPPtrCurve) AnimationUtility.SetObjectReferenceCurve(edit.Clip, binding, null);
                    else AnimationUtility.SetEditorCurve(edit.Clip, binding, null);
                foreach (var pair in edit.Add)
                    if (pair.Key.isPPtrCurve) AnimationUtility.SetObjectReferenceCurve(edit.Clip, pair.Key, pair.Value.Objects);
                    else AnimationUtility.SetEditorCurve(edit.Clip, pair.Key, pair.Value.Float);
                Check(edit.Clip, edit.After);
            }
        }

        internal static Dictionary<EditorCurveBinding, string> Snapshot(AnimationClip clip)
        {
            var result = new Dictionary<EditorCurveBinding, string>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
                result.Add(b, SurfaceAnimationCapture.Bits(AnimationUtility.GetEditorCurve(clip, b)));
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                result.Add(b, SurfaceAnimationCapture.Bits(null, AnimationUtility.GetObjectReferenceCurve(clip, b)));
            return result;
        }

        internal static void Check(AnimationClip clip, Dictionary<EditorCurveBinding, string> expected)
        {
            var actual = Snapshot(clip);
            if (actual.Count != expected.Count || expected.Any(p => !actual.TryGetValue(p.Key, out var value) || p.Value != value))
                throw Changed();
        }

        private static InvalidOperationException Changed() => new InvalidOperationException("A material curve changed or its destination is occupied.");
    }
}
