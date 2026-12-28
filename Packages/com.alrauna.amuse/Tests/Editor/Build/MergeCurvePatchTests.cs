using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class MergeCurvePatchTests : SurfaceFixture
    {
        // --- Falsifier 5: a collision or stale later clip must not mutate the first one. ---
        [TestCase(false), TestCase(true)]
        public void AllClipsAreCheckedBeforeAnyOldBindingIsRemoved(bool collision)
        {
            var context = new BuildContext(root, null);
            var a = scope.Track(new AnimationClip { name = "same" });
            var b = scope.Track(new AnimationClip { name = "same" });
            var graph = new CommittedControllerGraphResult(AvatarAnimationRefusal.None, new[] { new CommittedLayer("layer", 0,
                AnimatorLayerBlendingMode.Override, new[] { a, b }, Array.Empty<StateMachineBehaviour>(), false) });
            var old = EditorCurveBinding.FloatCurve("old", typeof(MeshRenderer), "material._ShadowStrength");
            var next = EditorCurveBinding.FloatCurve("body", typeof(MeshRenderer), "material._AmuseDrive0");
            var curve = AnimationCurve.Linear(0, .2f, 1, .8f);
            AnimationUtility.SetEditorCurve(a, old, curve);
            AnimationUtility.SetEditorCurve(b, old, curve);
            var moves = new[] { new CurveTransfer(a, old, next, AnimationUtility.GetEditorCurve(a, old)),
                new CurveTransfer(b, old, next, AnimationUtility.GetEditorCurve(b, old)) };
            if (collision)
            {
                AnimationUtility.SetEditorCurve(b, next, AnimationCurve.Constant(0, 1, .5f));
                Assert.Throws<InvalidOperationException>(() => MergeCurvePatch.Prepare(context, graph, moves));
            }
            else
            {
                var patch = MergeCurvePatch.Prepare(context, graph, moves);
                AnimationUtility.SetEditorCurve(b, old, AnimationCurve.EaseInOut(0, .2f, 1, .8f));
                Assert.Throws<InvalidOperationException>(patch.Apply);
            }
            Assert.That(AnimationUtility.GetCurveBindings(a), Is.EqualTo(new[] { old }));
            Assert.That(AnimationUtility.GetEditorCurve(a, old).Evaluate(.5f), Is.EqualTo(.5f).Within(.0001f));
        }
    }
}
