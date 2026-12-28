using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Canonical material slot swaps on committed clips. Property curves
    /// and the source clips must remain untouched.
    /// </summary>
    public sealed class MergeCurveRewriteTests
    {
        private const string Body = "Body";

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

        [Test]
        public void OnlyTheCommittedSwapCurvesChangeEvenWhenAClipIsSharedAcrossLayers()
        {
            var m = NewMaterials(4);
            var source = NewClip("source");
            Animate(source, Body, "material._Color.r", 0.5f);
            Animate(source, "Hair", "material._Color.r", 0.2f);
            Swap(source, 0, (0f, m[1]));
            Swap(source, 1, (0f, m[3]));
            var sourceBefore = SwapsOf(source);
            var properties = Digest(source);
            var committed = Track(UnityEngine.Object.Instantiate(source));
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new List<CommittedLayer> { LayerOf(0, committed), LayerOf(1, committed) });

            var transfers = new List<CurveTransfer>();
            MergeCurveRewrite.CollectTupleSwaps(
                graph, Body, typeof(SkinnedMeshRenderer), 0,
                new[] { 0, 1 }, TuplesOf((m[0], m[1]), (m[2], m[3])), null, transfers);
            MergeCurvePatch.Prepare(new BuildContext(Track(new GameObject()), null), graph, transfers).Apply();

            Assert.That(SwapsOf(source), Is.EqualTo(sourceBefore));
            Assert.That(Digest(source), Is.EqualTo(properties));
            Assert.That(Digest(committed), Is.EqualTo(properties));
            Assert.That(SwapsOf(committed), Is.EqualTo(new[] { "data[0]@0=m1" }));
        }

        [Test]
        public void EachSwapKeySelectsTheMaterialOfItsTuple()
        {
            var m = NewMaterials(4);
            var (red, darkRed, blue, darkBlue) = (m[0], m[1], m[2], m[3]);
            var dark = NewClip("dark");
            Swap(dark, 0, (0f, darkRed), (1f, red));
            Swap(dark, 1, (0f, darkBlue), (1f, blue));
            var again = NewClip("again");
            Swap(again, 0, (0.5f, darkRed));
            Swap(again, 1, (0.5f, darkBlue));

            var graph = GraphOf(dark, again);
            var transfers = new List<CurveTransfer>();
            MergeCurveRewrite.CollectTupleSwaps(graph,
                Body,
                typeof(SkinnedMeshRenderer),
                1,
                new[] { 0, 1 },
                TuplesOf((red, darkRed), (blue, darkBlue)), null, transfers);
            MergeCurvePatch.Prepare(new BuildContext(Track(new GameObject()), null), graph, transfers).Apply();

            Assert.That(SwapsOf(dark), Is.EqualTo(new[] { "data[1]@0=" + darkRed.name + ",1=" + red.name }));
            Assert.That(SwapsOf(again), Is.EqualTo(new[] { "data[1]@0.5=" + darkRed.name }));
        }

        // --- Falsifier 7: a rewrite that maps an unknown mix of materials to some tuple, or that changes the clips it already read. The graph no longer matches the plan, so it throws before any change. ---
        [Test]
        public void AKeyOutsideThePlannedTuplesThrowsBeforeAnyChange()
        {
            var m = NewMaterials(4);
            var (red, darkRed, blue, darkBlue) = (m[0], m[1], m[2], m[3]);
            var good = NewClip("good");
            Swap(good, 0, (0f, darkRed));
            Swap(good, 1, (0f, darkBlue));
            var mixed = NewClip("mixed");
            Swap(mixed, 0, (0f, darkRed));
            Swap(mixed, 1, (0f, blue));
            var partial = NewClip("partial");
            Swap(partial, 0, (0f, darkRed));
            var shifted = NewClip("shifted");
            Swap(shifted, 0, (0f, darkRed));
            Swap(shifted, 1, (0.25f, darkBlue));
            var goodBefore = SwapsOf(good);

            foreach (var bad in new[] { mixed, partial, shifted })
            {
                Assert.Throws<InvalidOperationException>(() =>
                    MergeCurveRewrite.CollectTupleSwaps(
                        GraphOf(good, bad),
                        Body,
                        typeof(SkinnedMeshRenderer),
                        0,
                        new[] { 0, 1 },
                        TuplesOf((red, darkRed), (blue, darkBlue)), null, new List<CurveTransfer>()),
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
