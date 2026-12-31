using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;
using VRC.SDKBase.Validation.Performance;
using VRC.SDKBase.Validation.Performance.Stats;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerSdkStatsTests
    {
        [Test]
        public void MissingSdkFieldsDoNotEraseIndependentMeasurements()
        {
            Assert.That(CompilerSdkStats.ReadValues(0, PerformanceRating.None, out var rank, out var gaps), Is.Zero);
            Assert.That(rank, Is.Null);
            Assert.That(gaps, Is.EqualTo(MeasurementGap.MissingRank));
            Assert.That(CompilerSdkStats.ReadValues(null, PerformanceRating.Good, out rank, out gaps), Is.EqualTo(-1));
            Assert.That(rank, Is.EqualTo("Good"));
            Assert.That(gaps, Is.EqualTo(MeasurementGap.MissingSlotCount));
            Assert.That(CompilerSdkStats.ReadValues(-3, (PerformanceRating)123, out rank, out gaps), Is.EqualTo(-1));
            Assert.That(rank, Is.Null);
            Assert.That(gaps, Is.EqualTo(MeasurementGap.MissingSlotCount | MeasurementGap.MissingRank));
            Assert.That(CompilerSdkStats.Measure(null).HasSlots, Is.False);
        }

        [Test]
        public void MeshAndParticleReferencesShareOneInventoryWithoutHidingGaps()
        {
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Fabric");
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var material = scope.Track(new Material(Shader.Find("Unlit/Texture")));
                material.mainTexture = scope.Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));
                var cloth = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Cloth", false, 1, material);
                var before = CompilerSdkStats.Measure(root);
                var effect = new GameObject("Effect");
                effect.transform.SetParent(root.transform, false);
                effect.AddComponent<ParticleSystem>();
                var particles = effect.GetComponent<ParticleSystemRenderer>();
                particles.renderMode = ParticleSystemRenderMode.Mesh;
                particles.mesh = cloth.sharedMesh;
                var shared = scope.Track(new Material(material));
                particles.sharedMaterial = shared;
                var after = CompilerSdkStats.Measure(root);
                Assert.That(after.Gaps.HasFlag(MeasurementGap.OtherRenderer), Is.True);
                Assert.That(after.ActiveSlots, Is.EqualTo(1));
                Assert.That(after.Materials, Is.EqualTo(1));
                Assert.That(after.MeshBytes, Is.EqualTo(before.MeshBytes).And.Positive);
                Assert.That(after.TextureBytes, Is.EqualTo(64));
                shared.mainTexture = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, false));
                cloth.sharedMaterials = new[] { material, null };
                cloth.sharedMesh = null;
                var partial = CompilerSdkStats.Measure(root);
                Assert.That(partial.TextureBytes, Is.EqualTo(320));
                Assert.That(partial.ActiveSlots, Is.EqualTo(2));
                Assert.That(partial.MeshBytes, Is.EqualTo(before.MeshBytes));
                Assert.That(partial.Gaps.HasFlag(MeasurementGap.MissingMesh | MeasurementGap.EmptyMaterialSlot), Is.True);
                Assert.That(partial.PartialTextures, Is.False);
            }
            finally { Object.DestroyImmediate(root); scope.Release(); }
        }

        [Test]
        public void OnlyIdenticalOrRemovedUnknownTexturesCanCancelAcrossBuilds()
        {
            const string folder = "Assets/AmuseTests_CompilerTextures";
            var scene = new TestTransientScope(folder);
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Fabric");
            try
            {
                scene.EnsureTempFolder();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var original = scope.Track(new RenderTexture(16, 16, 0));
                var other = scope.Track(new RenderTexture(16, 16, 0));
                AssetDatabase.CreateAsset(original, folder + "/Original.renderTexture");
                AssetDatabase.CreateAsset(other, folder + "/Other.renderTexture");
                var unknown = scope.Track(new Material(Shader.Find("Unlit/Texture")));
                unknown.mainTexture = original;
                var known = scope.Track(new Material(unknown));
                known.mainTexture = scope.Track(new Texture2D(4, 4, TextureFormat.RGBA32, false));
                var cloth = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Cloth", false, 2, known, unknown);
                var before = CompilerSdkStats.Measure(root);
                Assert.That(before.TextureBytes, Is.EqualTo(64));
                Assert.That(before.UnknownTextures, Has.Count.EqualTo(1));
                cloth.sharedMaterials = new[] { unknown, known, unknown };
                var same = CompilerSdkStats.Measure(root);
                Assert.That(same.CanRuleOutTextureGrowthFrom(before), Is.True);
                Assert.That(same.PartialTextures, Is.True);
                Assert.That(same.UnknownTextures, Has.Count.EqualTo(1));
                before.Rank = same.Rank = "Good";
                before.Slots = 11;
                same.Slots = 8;
                var result = new CompilerComparisonResult { Goal = 8,
                    Control = new CompilerArm { Stats = before }, Options = new[] { new CompilerArm { Stats = same } } };
                result.Choose();
                Assert.That(result.Selected, Is.SameAs(result.Control), "The extra material redraws the final submesh.");
                cloth.sharedMaterials = new[] { unknown, known };
                same = CompilerSdkStats.Measure(root);
                same.Rank = "Good";
                same.Slots = 8;
                result.Options[0].Stats = same;
                result.Choose();
                Assert.That(result.Selected, Is.SameAs(result.Options[0]));
                Assert.That(result.Options[0].Decision, Does.Contain("unchanged or removed"));
                unknown.mainTexture = other;
                Assert.That(CompilerSdkStats.Measure(root).CanRuleOutTextureGrowthFrom(before), Is.False);
                unknown.mainTexture = null;
                Assert.That(CompilerSdkStats.Measure(root).CanRuleOutTextureGrowthFrom(before), Is.True);
                unknown.mainTexture = original;
                var extra = scope.Track(new Material(unknown) { mainTexture = other });
                cloth.sharedMaterials = new[] { unknown, known, extra };
                Assert.That(CompilerSdkStats.Measure(root).CanRuleOutTextureGrowthFrom(before), Is.False);
                cloth.sharedMaterials = new[] { unknown, known };
                var small = known.mainTexture;
                known.mainTexture = scope.Track(new Texture2D(8, 8, TextureFormat.RGBA32, false));
                Assert.That(CompilerSdkStats.Measure(root).CanRuleOutTextureGrowthFrom(before), Is.False);
                known.mainTexture = small;
                original.Release();
                original.width = 32;
                Assert.That(CompilerSdkStats.Measure(root).CanRuleOutTextureGrowthFrom(before), Is.False);
                unknown.mainTexture = scope.Track(new RenderTexture(16, 16, 0));
                var transient = CompilerSdkStats.Measure(root);
                Assert.That(transient.CanRuleOutTextureGrowthFrom(transient), Is.False);
                same.Gaps |= MeasurementGap.TextureBindingsChanged;
                Assert.That(same.CanRuleOutTextureGrowthFrom(before), Is.False);
            }
            finally { Object.DestroyImmediate(root); scope.Release(); scene.TearDown(); }
        }

        [Test]
        public void InactiveSlotsStillCountTowardTheSdkLimitButNotActiveSlots()
        {
            var scope = new MergeDaoIntegrationTests.GatedObjects();
            var root = new GameObject("Fabric inventory");
            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                var material = MergeDaoIntegrationTests.NewHiddenFallbackLilToon(scope, "Fabric", Color.white);
                var tex = scope.Track(new Texture2D(16, 16, TextureFormat.RGBA32, false));
                material.mainTexture = tex;
                MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Left", false, 1, material);
                var right = MergeDaoIntegrationTests.AddSkinnedHalf(scope, root, "Right", true, 1, material);
                right.gameObject.SetActive(false);
                var unrefreshed = new AvatarPerformanceStats(false);
                AvatarPerformance.CalculatePerformanceStats(root.name, root, unrefreshed, false);
                Assert.That(unrefreshed.materialCount, Is.EqualTo(2));
                var result = CompilerSdkStats.Measure(root);
                Assert.That(result.Slots, Is.EqualTo(2));
                Assert.That(result.ActiveSlots, Is.EqualTo(1));
                Assert.That(result.Materials, Is.EqualTo(1));
                Assert.That(result.MeshBytes, Is.Positive);
                Assert.That(result.TextureBytes, Is.EqualTo(1024));
                Assert.That(result.Rank, Is.Not.Empty);
                material.mainTexture = scope.Track(new RenderTexture(16, 16, 0));
                var partial = CompilerSdkStats.Measure(root);
                Assert.That(partial.Gaps.HasFlag(MeasurementGap.UnknownTextureSize), Is.True);
                Assert.That(partial.Gaps.HasFlag(MeasurementGap.UnidentifiedTexture), Is.True);
                Assert.That(partial.Slots, Is.EqualTo(2));
                Assert.That(partial.HasRank, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
                scope.Release();
            }
        }
    }
}
