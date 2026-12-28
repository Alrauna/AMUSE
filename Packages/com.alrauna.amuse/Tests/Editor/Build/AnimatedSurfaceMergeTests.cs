using System.Linq;
using Alrauna.Amuse.Editor.DryRun;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class AnimatedSurfaceMergeTests : JoinFixture
    {
        // --- Falsifier 1: redirecting both shadow curves to the survivor erases an independent control. ---
        [TestCase(false), TestCase(true)]
        public void ACommittedClipRetainsTheActualIndependentOrSharedCurves(bool common)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true,\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            var source = scope.Track(new AnimationClip { name = "Moving" });
            for (int i = 0; i < 2; ++i)
            {
                originals[i].SetFloat("_UseShadow", 1);
                originals[i].SetFloat("_ShadowMaskType", 0);
                originals[i].SetFloat("_ShadowStrength", i == 0 || common ? .3f : .6f);
                source.SetCurve(parts[i].name, typeof(MeshRenderer), "material._ShadowStrength",
                    i == 0 || common ? AnimationCurve.Linear(0, .1f, 1, .9f) : AnimationCurve.Linear(0, .8f, 1, .2f));
            }
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Controls", source));
            try
            {
                const BuildTarget target = BuildTarget.StandaloneWindows64;
                Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
                Consent("\"_mergeAnimatedInputs\":true");
                var preview = MergePreview.Compute(settings, target);
                Assert.That(preview.DirectSlots, Is.EqualTo(1));
                var state = Build();
                Assert.That(state.MappedParameterBytes, Is.Zero);
                Assert.That(root.GetComponentsInChildren<Renderer>().Length, Is.EqualTo(1));
                var clip = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                Assert.That(clip, Is.Not.SameAs(source));
                var curves = AnimationUtility.GetCurveBindings(clip);
                Assert.That(curves.Select(b => b.path), Is.All.EqualTo("body"));
                Assert.That(curves.Length, Is.EqualTo(common ? 1 : 2));
                for (int i = 0; i < curves.Length; ++i)
                {
                    string name = common ? "_ShadowStrength" : "_AmuseDrive" + i;
                    Assert.That(parts[0].sharedMaterial.GetFloat(name), Is.EqualTo(i == 0 ? .3f : .6f));
                    var binding = curves.Single(b => b.propertyName == "material." + name);
                    var curve = AnimationUtility.GetEditorCurve(clip, binding);
                    Assert.That(curve.Evaluate(.25f), Is.EqualTo(i == 0 ? .3f : .65f).Within(.00001f));
                }
                Assert.That(AnimationUtility.GetCurveBindings(source).Length, Is.EqualTo(2));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        // --- Falsifier 2: indexing swaps by the first target loses a changing second member. ---
        [Test]
        public void SynchronizedSwapsReturnToTheFirstCompositeWithoutEditingTheSource()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false);
            var other = scope.Track(new Material(originals[1]));
            other.SetFloat("_ShadowStrength", .4f);
            var clip = scope.Track(new AnimationClip { name = "Tuple" });
            for (int i = 0; i < 2; i++) AnimationUtility.SetObjectReferenceCurve(clip,
                EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[" + i + "]"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = originals[i] },
                    new ObjectReferenceKeyframe { time = .5f, value = i == 0 ? originals[0] : other },
                    new ObjectReferenceKeyframe { time = 1, value = originals[i] } });
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Swap", clip));
            try
            {
                Consent("\"_mergeAnimatedInputs\":true");
                var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
                Assert.That(preview.DirectSlots, Is.EqualTo(1));
                var state = Build();
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var changed = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                var destination = AnimationUtility.GetObjectReferenceCurveBindings(changed).Single();
                var keys = AnimationUtility.GetObjectReferenceCurve(changed, destination);
                Assert.That(keys.Select(k => k.time), Is.EqualTo(new[] { 0f, .5f, 1f }));
                Assert.That(keys[0].value, Is.SameAs(renderer.sharedMaterial));
                Assert.That(keys[1].value, Is.Not.SameAs(keys[0].value));
                Assert.That(keys[2].value, Is.SameAs(keys[0].value));
                Assert.That(state.MappedParameterBytes, Is.EqualTo(12));
                Assert.That(AnimationUtility.GetObjectReferenceCurveBindings(clip).Length, Is.EqualTo(2));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        // --- Falsifier 3: real Animator defaults and state exits need not equal the first authored key. ---
        [TestCase(true), TestCase(false)]
        public void TheAnimatorKeepsBothTrajectoriesAndPartialColorAcrossTransitions(bool writeDefaults)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true,\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true,\"_mergeAnimatedInputs\":true");
            var offClip = scope.Track(new AnimationClip { name = "Quiet" });
            var clip = scope.Track(new AnimationClip { name = "Moving" });
            for (int i = 0; i < 2; i++)
            {
                originals[i].SetFloat("_UseShadow", 1);
                originals[i].SetFloat("_ShadowMaskType", 0);
                originals[i].SetFloat("_ShadowStrength", .3f);
                originals[i].SetColor("_ShadowColor", new Color(.25f, .5f, .75f, .8f));
                clip.SetCurve(parts[i].name, typeof(MeshRenderer), "material._ShadowStrength",
                    i == 0 ? AnimationCurve.Linear(0, .1f, 1, .9f) : AnimationCurve.Linear(0, .8f, 1, .2f));
            }
            clip.SetCurve(parts[0].name, typeof(MeshRenderer), "material._ShadowColor.r", AnimationCurve.Linear(0, .2f, 1, .7f));
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Motion", offClip, clip));
            var machine = controller.layers[0].stateMachine;
            foreach (var child in machine.states) child.state.writeDefaultValues = writeDefaults;
            var animator = root.GetComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            try
            {
                var before = Evaluate(false);
                Assert.That(before.Any(v => Mathf.Abs(v.x - v.y) > .1f), Is.True);
                animator.runtimeAnimatorController = null;
                foreach (var part in parts) part.SetPropertyBlock(null);
                animator.runtimeAnimatorController = controller;
                Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).DirectSlots, Is.EqualTo(1));
                var state = Build();
                Assert.That(state.MergeGroups.Count, Is.EqualTo(1));
                Assert.That(parts[0].sharedMaterial.GetColor("_AmuseDrive0"), Is.EqualTo(originals[0].GetColor("_ShadowColor")));
                var after = Evaluate(true);
                for (int i = 0; i < before.Length; ++i)
                    Assert.That(Vector4.Distance(before[i], after[i]), Is.LessThan(.00001f), $"stage {i}: {before[i]} vs {after[i]}");
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }

            Vector4[] Evaluate(bool merged)
            {
                var values = new System.Collections.Generic.List<Vector4>();
                var block = new MaterialPropertyBlock();
                void Sample()
                {
                    parts[0].GetPropertyBlock(block);
                    var color = block.GetColor(merged ? "_AmuseDrive0" : "_ShadowColor");
                    float x = block.GetFloat(merged ? "_AmuseDrive1" : "_ShadowStrength");
                    if (!merged) parts[1].GetPropertyBlock(block);
                    float y = block.GetFloat(merged ? "_AmuseDrive3" : "_ShadowStrength");
                    values.Add(new Vector4(x, y, color.r, color.g));
                }
                animator.Rebind();
                animator.Update(0);
                Assert.That(animator.isInitialized, Is.True);
                Sample();
                animator.CrossFadeInFixedTime("S1", .2f, 0, 0);
                animator.Update(.1f);
                Sample();
                animator.Update(.4f);
                Sample();
                animator.Play("S0", 0, 0);
                animator.Update(.02f);
                Sample();
                animator.enabled = false;
                animator.enabled = true;
                animator.Rebind();
                animator.Update(0);
                Sample();
                return values.ToArray();
            }
        }

        [Test]
        public void OneRendererCannotReplaceTwoAuthoredDefaultsWithOneDrivenValue()
        {
            SettingsGroup(false);
            Consent("\"_mergeAnimatedInputs\":true");
            var clip = scope.Track(new AnimationClip());
            clip.SetCurve("body", typeof(MeshRenderer), "material._ShadowStrength", AnimationCurve.Linear(0, 0, 1, 1));
            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Different defaults", clip));
            Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).DirectSlots, Is.Zero);
            Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).ParameterLines,
                Has.Some.Contains("slot-zero default"));
        }

        [TestCase(false), TestCase(true)]
        public void EverySwappedImagePageUsesTheSameLogicalPartsAndOnlySynchronizedClocks(bool shifted)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false, pages: true);
            Consent("\"_mergeAnimatedInputs\":true,\"_consolidateTextureInputs\":true");
            var clip = scope.Track(new AnimationClip { name = "Images" });
            for (int i = 0; i < 2; i++)
            {
                originals[i].SetTexture("_MainTex", Image("lightBefore" + (1 - i)));
                var next = scope.Track(new Material(originals[i]));
                next.SetTexture("_MainTex", Image("light" + i));
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer),
                    "m_Materials.Array.data[" + i + "]"), new[] { new ObjectReferenceKeyframe { time = 0, value = originals[i] },
                    new ObjectReferenceKeyframe { time = shifted && i == 1 ? .6f : .5f, value = next },
                    new ObjectReferenceKeyframe { time = 1, value = originals[i] } });
            }
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Images", clip));
            try
            {
                var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
                Assert.That(preview.DirectSlots, Is.EqualTo(shifted ? 0 : 1));
                var state = Build();
                Assert.That(state.AtlasPageCount, Is.EqualTo(shifted ? 0 : 2));
                var committed = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                var curves = AnimationUtility.GetObjectReferenceCurveBindings(committed);
                Assert.That(curves.Length, Is.EqualTo(shifted ? 2 : 1));
                if (shifted) return;
                var keys = AnimationUtility.GetObjectReferenceCurve(committed, curves.Single());
                var first = (Material)keys[0].value;
                var next = (Material)keys[1].value;
                Assert.That(first.mainTexture, Is.Not.SameAs(next.mainTexture));
                Assert.That(first.shader, Is.SameAs(next.shader));
                Assert.That(next.GetVector("_AmuseParamRect1"), Is.EqualTo(first.GetVector("_AmuseParamRect1")));
                Assert.That(keys[2].value, Is.SameAs(first));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        [Test]
        public void AnUnrelatedLaterSwapMovesOnceWithoutJoiningTheTupleClock()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false, 3);
            Consent("\"_mergeAnimatedInputs\":true");
            var clip = scope.Track(new AnimationClip { name = "Separate tracks" });
            var late = scope.Track(new Material(originals[2]));
            for (int i = 0; i < 3; ++i)
            {
                var target = i == 2 ? late : scope.Track(new Material(originals[i]));
                target.SetFloat("_ShadowStrength", .3f + .3f * i);
                AnimationUtility.SetObjectReferenceCurve(clip, EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer),
                    "m_Materials.Array.data[" + i + "]"), new[] { new ObjectReferenceKeyframe { time = i == 2 ? .25f : .5f, value = target } });
            }
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Independent", clip));
            try
            {
                var state = Build();
                Assert.That(state.MergeGroups.Single().DirectSlotReduction, Is.EqualTo(1));
                Assert.That(renderer.sharedMaterials[1], Is.SameAs(originals[2]));
                var result = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                var curves = AnimationUtility.GetObjectReferenceCurveBindings(result);
                Assert.That(curves.Length, Is.EqualTo(2));
                var key = AnimationUtility.GetObjectReferenceCurve(result, curves.Single(b => b.propertyName.EndsWith("[1]"))).Single();
                Assert.That(key.time, Is.EqualTo(.25f));
                Assert.That(key.value, Is.SameAs(late));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        [Test]
        public void ASharedSliderKeepsItsUniformWhileDifferentStaticInputsUseRows()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false);
            Consent("\"_mergeAnimatedInputs\":true");
            var clip = scope.Track(new AnimationClip { name = "Common" });
            clip.SetCurve("body", typeof(MeshRenderer), "material._ShadowBorder", AnimationCurve.Linear(0, .1f, 1, .7f));
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Common", clip));
            try
            {
                var state = Build();
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                Assert.That(state.MappedParameterBytes, Is.EqualTo(8));
                var result = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                Assert.That(AnimationUtility.GetCurveBindings(result).Single().propertyName, Is.EqualTo("material._ShadowBorder"));
                Assert.That(renderer.sharedMaterial.HasProperty("_AmuseDrive0"), Is.False);
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }
    }
}
