using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The duplication of material property curves onto per-ID uniform
    /// names, and the rewrite of the swap curves of a swap group onto
    /// its tuple materials. Every fixture is a committed graph built by
    /// hand from in-memory clips, so each test changes one fact. Spec
    /// sections 6.7 and 6.9.
    /// </summary>
    public sealed class MergeCurveRewriteTests
    {
        private const string Body = "Body";
        private const string Hair = "Hair";
        private static readonly string[] Channels = { "r", "g", "b", "a" };

        private readonly List<UnityEngine.Object> _tracked =
            new List<UnityEngine.Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var tracked in _tracked)
            {
                if (tracked != null)
                {
                    UnityEngine.Object.DestroyImmediate(tracked);
                }
            }

            _tracked.Clear();
        }

        // --- Falsifier 1: duplication onto only the renderer that had the curve. Every listed path gets every per-ID curve. ---
        [Test]
        public void EveryListedPathReceivesEveryPerIdCurve()
        {
            var clip = NewClip("color");
            AnimateColor(clip, Body, 0.1f);

            MergeCurveRewrite.DuplicatePerId(
                GraphOf(clip), new[] { Body, Hair }, "_Color", 3);

            foreach (var path in new[] { Body, Hair })
            {
                for (var id = 0; id < 3; id++)
                {
                    for (var channel = 0; channel < Channels.Length; channel++)
                    {
                        Assert.That(
                            KeysOf(clip, path, "material._Color_AmuseId" + id + "." + Channels[channel]),
                            Is.EqualTo(KeysOf(clip, Body, "material._Color." + Channels[channel])),
                            "the curve of ID " + id + " on " + path + " copies channel " +
                            Channels[channel]);
                    }
                }
            }

            Assert.That(
                AnimationUtility.GetCurveBindings(clip),
                Has.Length.EqualTo(4 + 2 * 3 * 4),
                "the original curves stay, and nothing else is added");
            Assert.That(
                KeysOf(clip, Hair, "material._Color.r"), Is.Null,
                "the original curve is not copied to another path");
        }

        // --- Falsifier 2: a name match by prefix, which would also copy the curves of _Color2nd onto _Color uniforms. ---
        [Test]
        public void AnotherPropertyWhoseNameStartsWithThePropertyIsNotDuplicated()
        {
            var clip = NewClip("second color");
            Animate(clip, Body, "material._Color2nd.r", 0.4f);
            Animate(clip, Body, "material._Color.r", 0.6f);

            MergeCurveRewrite.DuplicatePerId(GraphOf(clip), new[] { Body }, "_Color", 2);

            Assert.That(
                AnimationUtility.GetCurveBindings(clip)
                    .Select(binding => binding.propertyName)
                    .OrderBy(name => name, StringComparer.Ordinal),
                Is.EqualTo(new[]
                {
                    "material._Color.r",
                    "material._Color2nd.r",
                    "material._Color_AmuseId0.r",
                    "material._Color_AmuseId1.r",
                }));
            Assert.That(
                KeysOf(clip, Body, "material._Color_AmuseId1.r"),
                Is.EqualTo(KeysOf(clip, Body, "material._Color.r")));
        }

        // --- Falsifier 3: a rewrite that copies curves of a path outside the group, or that reads only the first layer. ---
        [Test]
        public void OnlyClipsWithACurveOnAListedPathGainCurvesInEveryLayer()
        {
            var outside = NewClip("outside");
            Animate(outside, "Other", "material._Color.r", 0.3f);
            var second = NewClip("second layer");
            Animate(second, Hair, "material._Color.g", 0.7f);
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new List<CommittedLayer> { LayerOf(0, outside), LayerOf(1, second) });

            MergeCurveRewrite.DuplicatePerId(graph, new[] { Body, Hair }, "_Color", 2);

            Assert.That(AnimationUtility.GetCurveBindings(outside), Has.Length.EqualTo(1),
                "a clip that animates only another path gains nothing");
            Assert.That(
                KeysOf(second, Body, "material._Color_AmuseId1.g"),
                Is.EqualTo(KeysOf(second, Hair, "material._Color.g")),
                "a clip of the second layer is rewritten too");
        }

        /// <summary>
        /// Catches a rewrite that expects a component suffix, which a
        /// float property does not have.
        /// </summary>
        [Test]
        public void AFloatPropertyIsDuplicatedWithoutAComponent()
        {
            var clip = NewClip("cutoff");
            Animate(clip, Body, "material._Cutoff", 0.25f);

            MergeCurveRewrite.DuplicatePerId(GraphOf(clip), new[] { Body }, "_Cutoff", 2);

            Assert.That(
                KeysOf(clip, Body, "material._Cutoff_AmuseId0"),
                Is.EqualTo(KeysOf(clip, Body, "material._Cutoff")));
            Assert.That(
                KeysOf(clip, Body, "material._Cutoff_AmuseId1"),
                Is.EqualTo(KeysOf(clip, Body, "material._Cutoff")));
        }

        // --- Falsifier 4: a rewrite that copies the curve of one path over a different curve of another listed path. Those renderers would show another value, so it throws before any change. ---
        [Test]
        public void DifferentCurvesOnTwoListedPathsThrowBeforeAnyChange()
        {
            var clip = NewClip("different");
            Animate(clip, Body, "material._Color.r", 0.2f);
            Animate(clip, Hair, "material._Color.r", 0.8f);

            Assert.Throws<InvalidOperationException>(() =>
                MergeCurveRewrite.DuplicatePerId(
                    GraphOf(clip), new[] { Body, Hair }, "_Color", 2));
            Assert.That(AnimationUtility.GetCurveBindings(clip), Has.Length.EqualTo(2));
        }

        /// <summary>
        /// Catches a rewrite that edits the clip a committed clip was
        /// copied from. The graph holds the build's copies, and only
        /// those may change.
        /// </summary>
        [Test]
        public void ASourceClipIsNeverModified()
        {
            var source = NewClip("source");
            AnimateColor(source, Body, 0.5f);
            var sourceBefore = Digest(source);
            var committed = Track(UnityEngine.Object.Instantiate(source));

            MergeCurveRewrite.DuplicatePerId(GraphOf(committed), new[] { Body }, "_Color", 2);

            Assert.That(Digest(source), Is.EqualTo(sourceBefore));
            Assert.That(
                AnimationUtility.GetCurveBindings(committed),
                Has.Length.EqualTo(4 + 2 * 4),
                "the committed copy holds the per-ID curves");
        }

        /// <summary>
        /// Catches a rewrite that reads a refused graph, an empty path
        /// list or a group without IDs as a valid request.
        /// </summary>
        [Test]
        public void MissingInputIsAProgrammingError()
        {
            var graph = GraphOf(NewClip("empty"));
            var refused = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.AnimationEventPresent, new List<CommittedLayer>());

            Assert.Throws<ArgumentNullException>(() =>
                MergeCurveRewrite.DuplicatePerId(null, new[] { Body }, "_Color", 2));
            Assert.Throws<InvalidOperationException>(() =>
                MergeCurveRewrite.DuplicatePerId(refused, new[] { Body }, "_Color", 2));
            Assert.Throws<ArgumentException>(() =>
                MergeCurveRewrite.DuplicatePerId(graph, new string[0], "_Color", 2));
            Assert.Throws<ArgumentException>(() =>
                MergeCurveRewrite.DuplicatePerId(graph, new[] { Body }, "", 2));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                MergeCurveRewrite.DuplicatePerId(graph, new[] { Body }, "_Color", 0));
        }

        // --- Falsifier 5: a rewrite that compares curves with Keyframe.Equals, which also reads the tangent mode. The capture's curve signature leaves that editor-only field out, because the curve evaluation never reads it, so the planner admits two renderers whose curves differ only there, and such a rewrite would throw on avatar input. ---
        [Test]
        public void CurvesThatDifferOnlyInTheTangentModeAreDuplicatedAsOne()
        {
            var clip = NewClip("tangent mode");
            var curve = new AnimationCurve(
                new Keyframe(0f, 0.2f, 0.5f, 0.5f), new Keyframe(1f, 0.7f, 0.5f, 0.5f));
            var broken = new AnimationCurve(curve.keys);
            AnimationUtility.SetKeyBroken(broken, 0, true);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(Body, typeof(SkinnedMeshRenderer), "material._Cutoff"), curve);
            AnimationUtility.SetEditorCurve(
                clip, EditorCurveBinding.FloatCurve(Hair, typeof(SkinnedMeshRenderer), "material._Cutoff"), broken);
            var bodyKeys = KeysOf(clip, Body, "material._Cutoff");
            var hairKeys = KeysOf(clip, Hair, "material._Cutoff");
            Assert.That(bodyKeys[0].Equals(hairKeys[0]), Is.False,
                "fixture precondition: the clip keeps the different tangent mode");
            Assert.That(
                hairKeys.Select(key => (key.time, key.value, key.inTangent, key.outTangent)),
                Is.EqualTo(bodyKeys.Select(key => (key.time, key.value, key.inTangent, key.outTangent))),
                "fixture precondition: the curves evaluate alike");

            MergeCurveRewrite.DuplicatePerId(GraphOf(clip), new[] { Body, Hair }, "_Cutoff", 2);

            foreach (var path in new[] { Body, Hair })
            {
                Assert.That(
                    KeysOf(clip, path, "material._Cutoff_AmuseId1").Select(key => (key.time, key.value)),
                    Is.EqualTo(bodyKeys.Select(key => (key.time, key.value))));
            }
        }

        // --- Falsifier 6: tuple materials indexed by clip order instead of tuple identity, or a rewrite that leaves a curve on an old slot. Each key selects the material of its tuple, a key back to the defaults selects tuple 0, and one curve on the new slot replaces the old ones. ---
        [Test]
        public void EachSwapKeySelectsTheMaterialOfItsTuple()
        {
            var m = NewMaterials(6);
            var (red, darkRed, blue, darkBlue, tupleZero, tupleOne) = (m[0], m[1], m[2], m[3], m[4], m[5]);
            var dark = NewClip("dark");
            Swap(dark, 0, (0f, darkRed), (1f, red));
            Swap(dark, 1, (0f, darkBlue), (1f, blue));
            var again = NewClip("again");
            Swap(again, 0, (0.5f, darkRed));
            Swap(again, 1, (0.5f, darkBlue));

            MergeCurveRewrite.RewriteTupleSwaps(
                GraphOf(dark, again),
                Body,
                typeof(SkinnedMeshRenderer),
                1,
                new[] { 0, 1 },
                TuplesOf((red, darkRed), (blue, darkBlue)),
                new Dictionary<int, Material> { [0] = tupleZero, [1] = tupleOne });

            Assert.That(SwapsOf(dark), Is.EqualTo(new[] { "data[1]@0=" + tupleOne.name + ",1=" + tupleZero.name }));
            Assert.That(SwapsOf(again), Is.EqualTo(new[] { "data[1]@0.5=" + tupleOne.name }));
        }

        // --- Falsifier 7: a rewrite that maps an unknown mix of materials to some tuple, or that changes the clips it already read. The graph no longer matches the plan, so it throws before any change. ---
        [Test]
        public void AKeyOutsideThePlannedTuplesThrowsBeforeAnyChange()
        {
            var m = NewMaterials(6);
            var (red, darkRed, blue, darkBlue, tupleZero, tupleOne) = (m[0], m[1], m[2], m[3], m[4], m[5]);
            var good = NewClip("good");
            Swap(good, 0, (0f, darkRed));
            Swap(good, 1, (0f, darkBlue));
            var mixed = NewClip("mixed");
            Swap(mixed, 0, (0f, darkRed));
            Swap(mixed, 1, (0f, blue));
            var partial = NewClip("partial");
            Swap(partial, 0, (0f, darkRed));
            var goodBefore = SwapsOf(good);

            foreach (var bad in new[] { mixed, partial })
            {
                Assert.Throws<InvalidOperationException>(() =>
                    MergeCurveRewrite.RewriteTupleSwaps(
                        GraphOf(good, bad),
                        Body,
                        typeof(SkinnedMeshRenderer),
                        0,
                        new[] { 0, 1 },
                        TuplesOf((red, darkRed), (blue, darkBlue)),
                        new Dictionary<int, Material> { [0] = tupleZero, [1] = tupleOne }),
                    bad.name);
                Assert.That(SwapsOf(good), Is.EqualTo(goodBefore), "no clip changes before the throw");
            }
        }

        // --- fixtures ------------------------------------------------------

        private T Track<T>(T tracked) where T : UnityEngine.Object
        {
            _tracked.Add(tracked);
            return tracked;
        }

        private AnimationClip NewClip(string name)
        {
            return Track(new AnimationClip { name = name });
        }

        private static CommittedLayer LayerOf(int index, params AnimationClip[] clips)
        {
            return new CommittedLayer(
                "MergeCurveRewrite",
                index,
                AnimatorLayerBlendingMode.Override,
                clips,
                new List<StateMachineBehaviour>(),
                false);
        }

        private static CommittedControllerGraphResult GraphOf(params AnimationClip[] clips)
        {
            return new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None, new List<CommittedLayer> { LayerOf(0, clips) });
        }

        /// <summary>A two-key curve whose keys differ per channel.</summary>
        private static void Animate(AnimationClip clip, string path, string property, float value)
        {
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), property),
                AnimationCurve.Linear(0f, value, 1f, value + 0.1f));
        }

        private static void AnimateColor(AnimationClip clip, string path, float value)
        {
            for (var channel = 0; channel < Channels.Length; channel++)
            {
                Animate(clip, path, "material._Color." + Channels[channel], value + channel * 0.2f);
            }
        }

        private Material[] NewMaterials(int count)
        {
            var materials = new Material[count];
            for (var index = 0; index < count; index++)
            {
                materials[index] = Track(new Material(Shader.Find("Standard")) { name = "m" + index });
            }

            return materials;
        }

        private static void Swap(AnimationClip clip, int slot, params (float Time, Material Value)[] keys)
        {
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(Body, typeof(SkinnedMeshRenderer), "m_Materials.Array.data[" + slot + "]"),
                keys.Select(key => new ObjectReferenceKeyframe { time = key.Time, value = key.Value }).ToArray());
        }

        /// <summary>The tuples of two uses, each with its default and its one target.</summary>
        private static IReadOnlyList<IReadOnlyList<int>> TuplesOf(
            (Material Default, Material Target) first, (Material Default, Material Target) second)
        {
            return new IReadOnlyList<int>[]
            {
                new[] { first.Default.GetInstanceID(), first.Target.GetInstanceID() },
                new[] { second.Default.GetInstanceID(), second.Target.GetInstanceID() },
            };
        }

        /// <summary>Every material slot curve of the clip on the body, as "data[slot]@time=material,...".</summary>
        private static string[] SwapsOf(AnimationClip clip)
        {
            return AnimationUtility.GetObjectReferenceCurveBindings(clip)
                .Where(binding => binding.path == Body)
                .Select(binding =>
                    binding.propertyName.Substring("m_Materials.Array.".Length) + "@" +
                    string.Join(",", AnimationUtility.GetObjectReferenceCurve(clip, binding)
                        .Select(key => key.time.ToString("R") + "=" + key.value.name)))
                .OrderBy(text => text, StringComparer.Ordinal)
                .ToArray();
        }

        private static Keyframe[] KeysOf(AnimationClip clip, string path, string property)
        {
            return AnimationUtility.GetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(path, typeof(SkinnedMeshRenderer), property))?.keys;
        }

        private static string Digest(AnimationClip clip)
        {
            return string.Join(
                ";",
                AnimationUtility.GetCurveBindings(clip).Select(binding =>
                    binding.path + "/" + binding.type.Name + "/" + binding.propertyName + "=" +
                    string.Join(",", AnimationUtility.GetEditorCurve(clip, binding).keys
                        .Select(key => key.time.ToString("R") + ":" + key.value.ToString("R")))));
        }
    }
}
