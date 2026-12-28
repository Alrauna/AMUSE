using System;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Build;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class SurfaceAnimationCaptureTests : JoinFixture
    {
        [Test]
        public void AChangedTangentAndASecondClipWithTheSameNameAreDifferentWriters()
        {
            Siblings(false);
            var a = scope.Track(new AnimationClip { name = "Control" });
            var b = scope.Track(new AnimationClip { name = "Control" });
            var binding = EditorCurveBinding.FloatCurve("body", typeof(MeshRenderer), "material._ShadowStrength");
            var curve = AnimationCurve.Linear(0, .1f, 1, .9f);
            AnimationUtility.SetEditorCurve(a, binding, curve);
            AnimationUtility.SetEditorCurve(b, binding, curve);
            SurfaceAnimationCapture Capture(bool mask, AnimatorLayerBlendingMode mode)
            {
                var graph = new CommittedControllerGraphResult(AvatarAnimationRefusal.None, new[] {
                    new CommittedLayer("Layer", 0, mode, new[] { a, b }, Array.Empty<StateMachineBehaviour>(), false, hasAvatarMask: mask) });
                var bindings = GenericPlatformAnimatorBindings.Instance;
                return SurfaceAnimationCapture.Capture(root, graph, bindings, MergeUseCapture.Capture(root, graph, bindings));
            }
            var before = Capture(false, AnimatorLayerBlendingMode.Override);
            Assert.That(before.Tracks("body").Count, Is.EqualTo(2));
            Assert.That(before.Tracks("body")[0].Signature, Is.Not.EqualTo(before.Tracks("body")[1].Signature));
            var key = curve[0];
            key.weightedMode = WeightedMode.Out;
            key.outWeight = .55f;
            key.outTangent = 3;
            curve.MoveKey(0, key);
            AnimationUtility.SetEditorCurve(a, binding, curve);
            Assert.That(Capture(false, AnimatorLayerBlendingMode.Override).Witness("body"), Is.Not.EqualTo(before.Witness("body")));
            Assert.That(Capture(true, AnimatorLayerBlendingMode.Override).Refusal("body"), Is.EqualTo(SurfaceAnimationRefusal.MaskedLayer));
            Assert.That(Capture(false, AnimatorLayerBlendingMode.Additive).Active("body"), Is.False);
        }
    }
}
