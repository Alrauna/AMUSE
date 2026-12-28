using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class ParameterOffersTests : SurfaceFixture
    {
        // --- Falsifier 1: an overlapping UV pair does not require a main image or a page. ---
        [TestCase(false), TestCase(true)]
        public void SharedImagesNeedOnePrivateRowComponentAndNoAtlas(bool poi)
        {
            SettingsGroup(poi);
            var result = MappedOffers(false);
            var offer = result.ParameterOffers.Values.Single();
            Assert.That(result.Plans, Is.Empty);
            Assert.That(offer.PageIndex, Is.EqualTo(-1));
            Assert.That(offer.RowBytes, Is.EqualTo(28));
            Assert.That(offer.Layout.Payload.Count, Is.EqualTo(8));
            Assert.That(offer.Direct, Is.EqualTo(1));
            Assert.That(offer.Conditional, Is.Zero);
            Assert.That(offer.Layout.RowByOrder.Values, Is.EqualTo(new[] { 0, 1 }));
            foreach (var m in originals) m.SetTexture("_MainTex", null);
            Assert.That(MappedOffers(false).ParameterOffers.Count, Is.EqualTo(1));
            Assert.That(MappedOffers(false, true).ParameterOffers, Is.Empty);
            mesh.SetUVs(0, mesh.uv.Select(uv => new Vector3(uv.x, uv.y, 0)).ToList());
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
        }

        [TestCase(false), TestCase(true)]
        public void IndependentRenderersShareRowsWithoutClaimingADrawSaving(bool pages)
        {
            SettingsGroup(false, 2, pages);
            SeparateParts(true);
            var independent = MappedOffers(pages).ParameterOffers.Values.Single();
            Assert.That(independent.Direct, Is.Zero);
            Assert.That(independent.Conditional, Is.Zero);
            D4rkTestFixture.AddStandard(root);
            var offer = MappedOffers(pages).ParameterOffers.Values.Single();
            Assert.That(offer.Direct, Is.Zero);
            Assert.That(offer.Conditional, Is.EqualTo(1));
            var third = new GameObject("untouched");
            third.transform.SetParent(root.transform);
            var other = third.AddComponent<SkinnedMeshRenderer>();
            other.bones = new[] { root.transform };
            other.sharedMesh = scope.Track(Object.Instantiate(mesh));
            other.sharedMaterial = scope.Track(new Material(originals[0]));
            other.sharedMaterial.SetFloat("_StencilRef", 9);
            Assert.That(MappedOffers(pages).ParameterOffers.Any(), Is.EqualTo(pages));
        }

        [Test]
        public void AProtectedOutsideUseCannotFinanceANewTable()
        {
            SettingsGroup(false, 3);
            originals[2] = originals[0];
            var parts = SeparateParts(false);
            var policy = parts[2].gameObject.AddComponent<Alrauna.Amuse.Runtime.AmuseMaterialPolicy>();
            JsonUtility.FromJsonOverwrite("{\"_protect\":true}", policy);
            parts[2].gameObject.SetActive(false);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
            parts[2].sharedMaterial = null;
            Assert.That(MappedOffers(false).ParameterOffers.Values.Single().Orders, Is.EqualTo(new[] { 0, 1 }));
        }

        [TestCase(false), TestCase(true)]
        public void ASharedSourceCanUseRowsOrTwoRegionsButRoutedMapsStillNeedBothBindings(bool poi)
        {
            SettingsGroup(poi, 3, true);
            originals[2].SetTexture("_MainTex", originals[0].GetTexture("_MainTex"));
            var options = MappedOffers(true).ParameterOffers.Values.Where(o => o.Orders.Count == 3).ToList();
            Assert.That(options.Select(o => o.Widen), Is.EquivalentTo(new[] { false, true }));
            renderer.sharedMaterials = originals.Take(2).ToArray();
            mesh.subMeshCount = 2;
            Lighting(poi, 3);
            originals[1].SetFloat("_ShadowStrength", .25f);
            var route = MappedOffers(true).ParameterOffers.Values.Single();
            Assert.That((int)route.Changes, Is.EqualTo(6));
            Assert.That(route.Rects.Count, Is.EqualTo(2));
            originals[0].SetTexture("_BacklightColorTex", null);
            Assert.That(MappedOffers(true).ParameterOffers, Is.Empty);
        }

        [TestCase(2), TestCase(3), TestCase(4), TestCase(5), TestCase(6), TestCase(7), TestCase(8), TestCase(9)]
        public void DistinctImagesUseRegionsUntilTheAddressLimit(int count)
        {
            SettingsGroup(false, count, true);
            var result = MappedOffers(true);
            var offer = result.ParameterOffers.Values.Single();
            Assert.That(offer.PageIndex, Is.EqualTo(0));
            Assert.That(result.Plans[0].Pages.Single().Placements.Count, Is.EqualTo(count));
            Assert.That(offer.Direct, Is.EqualTo(count - 1));
            Assert.That(offer.Widen, Is.EqualTo(count > 8));
            Assert.That(offer.Layout.RegionRows.Count, Is.EqualTo(count > 8 ? 0 : count));
        }

        [TestCase(false), TestCase(true)]
        public void OnlyReviewedDifferencesContributeToASaving(bool poi)
        {
            SettingsGroup(poi, 3);
            originals[2] = originals[0];
            renderer.sharedMaterials = originals;
            var offer = MappedOffers(false).ParameterOffers.Values.Single();
            Assert.That(offer.Layout.Rows, Is.EqualTo(new[] { 0, 1, 0 }));
            Assert.That(offer.Direct, Is.EqualTo(1));
            originals[1].renderQueue++;
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
        }

        [Test]
        public void AVertexIdReaderAndAnIncompatibleOptimizerEachStopWidening()
        {
            SettingsGroup(false);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Not.Empty);
            foreach (var m in originals) m.SetFloat("_IDMask1", 1);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
            foreach (var m in originals) m.SetFloat("_IDMask1", 0);
            D4rkTestFixture.AddStandard(root, s => s.FindProperty("settings.MergeSkinnedMeshesWithNaNimation").intValue = 1);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
        }

        [TestCase(false), TestCase(true)]
        public void MixedBacklightUsesTheEnabledTemplateAndAnExactGain(bool poi)
        {
            SettingsGroup(poi);
            foreach (var m in originals) m.SetFloat("_BacklightReceiveShadow", 0);
            originals[1].SetFloat(poi ? "_BacklightEnabled" : "_UseBacklight", 1);
            if (poi) originals[1].EnableKeyword("POI_BACKLIGHT");
            var offer = MappedOffers(false).ParameterOffers.Values.Single();
            Assert.That(offer.Layout.Lanes.Count(l => l.Field.Kind == ParameterKind.Gain), Is.EqualTo(1));
            Assert.That(offer.EnabledIndex(ParameterGain.Backlight), Is.EqualTo(1));
            if (poi) Assert.That(offer.Template, Is.EqualTo(1));
        }
    }
}
