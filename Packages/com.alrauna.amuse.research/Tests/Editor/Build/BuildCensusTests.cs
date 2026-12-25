using System;
using Alrauna.Amuse.Research.Build;
using Alrauna.Amuse.Research.Tests.Editor.Collection;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace Alrauna.Amuse.Research.Tests.Editor.Build
{
    public sealed class BuildCensusTests
    {
        private CollectorTestScene scene;
        private GameObject control, treatment;

        [SetUp]
        public void SetUp()
        {
            scene = new CollectorTestScene();
            control = scene.NewRoot("Control");
            treatment = scene.NewRoot("Treatment");
            var shared = scene.NewStandardMaterial();
            var mesh = scene.NewTriangleMesh(3);
            foreach (var root in new[] { control, treatment })
            {
                root.AddComponent<VRCAvatarDescriptor>();
                scene.NewMeshRenderer(root, "Private fixture", mesh, shared, shared, null);
            }
            // Exercise the real pass sequence without a version consent prompt.
            using var settings = new SerializedObject(treatment.AddComponent<AmuseAvatarOptimizer>());
            settings.FindProperty("_alphaSeparatorEnabled").boolValue = false;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        [TearDown]
        public void TearDown() => scene.Destroy();

        [Test]
        public void CountsEmptySlotsAndSharedIdentitiesEvenOnInactiveMeshes()
        {
            control.transform.GetChild(0).gameObject.SetActive(false);
            var snapshot = BuildCensus.Capture(control);
            Assert.That(snapshot.Slots, Is.EqualTo(3));
            Assert.That(snapshot.ActiveSlots, Is.Zero);
            Assert.That(snapshot.Materials, Is.EqualTo(1));
            Assert.That(snapshot.Submeshes, Is.EqualTo(3));
            Assert.That(snapshot.MeshBytes, Is.Positive);
        }

        [Test]
        public void RejectsDifferentMaterialsEvenWithTheSameCounts()
        {
            var other = scene.NewStandardMaterial();
            treatment.GetComponentInChildren<MeshRenderer>().sharedMaterials = new[] { other, other, null };
            Assert.Throws<ArgumentException>(() => BuildCensus.Compare(control, treatment,
                _ => throw new AssertionException("Mismatched pair reached the builder")));
        }

        [Test]
        public void FailedAndIncompleteBuildsLeaveNoArmedObserver()
        {
            Assert.Throws<InvalidOperationException>(() => BuildCensus.Compare(control, treatment, _ => false));
            Assert.Throws<InvalidOperationException>(() => BuildCensus.Compare(control, treatment, _ => true));
            Assert.That(BuildCensus.Armed, Is.False);
        }

        [Test]
        public void ObservationsExposeOnlyMeasurementsAndClosedRefusalLabels()
        {
            foreach (var type in new[] { typeof(BuildComparison), typeof(BuildObservation), typeof(BuildSnapshot) })
            {
                Assert.That(type.GetFields(), Is.Empty);
                foreach (var property in type.GetProperties())
                {
                    if (property.Name == "GraphRefusal" || property.Name == "MergeRefusal") continue;
                    Assert.That(new[] { typeof(int), typeof(long), typeof(long?), typeof(bool),
                        typeof(TimeSpan), typeof(BuildObservation), typeof(BuildSnapshot) },
                        Does.Contain(property.PropertyType), property.Name);
                }
            }
        }

        [TestCase(1, 1)]
        [TestCase(2, 0)]
        [TestCase(3, -1)]
        public void CreditsOnlyTheSignedFinalDifferenceAfterDownstreamProcessing(int remaining, int savings)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var pair = BuildCensus.Compare(control, treatment, root =>
            {
                var context = AvatarProcessor.ProcessAvatar(root, AmbientPlatform.DefaultPlatform);
                new BeforeD4rkCensus().OnPreprocessAvatar(root);
                var renderer = root.GetComponentInChildren<MeshRenderer>();
                var slots = renderer.sharedMaterials;
                Array.Resize(ref slots, root == control ? 2 : remaining);
                renderer.sharedMaterials = slots;
                new AfterD4rkCensus().OnPreprocessAvatar(root);
                return context.Successful;
            });
            Assert.That(pair.Control.BeforeAao.Slots, Is.EqualTo(3));
            Assert.That(pair.Treatment.AfterAao.Slots, Is.EqualTo(3));
            Assert.That(pair.Treatment.AfterAlpha.Slots, Is.EqualTo(3));
            Assert.That(pair.Treatment.AfterAtlas.Slots, Is.EqualTo(3));
            Assert.That(pair.Treatment.AfterNative, Is.Null);
            Assert.That(pair.Treatment.AfterMerge.Slots, Is.EqualTo(3));
            Assert.That(pair.Control.AfterD4rk.Slots, Is.EqualTo(2));
            Assert.That(pair.IncrementalSlots, Is.EqualTo(savings));
            Assert.That(pair.Treatment.SharedGatesPassed, Is.False);
            Assert.That(BuildCensus.Armed, Is.False);
        }
    }
}
