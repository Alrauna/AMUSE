using System.Linq;
using nadena.dev.ndmf.animator;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Atlas;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Editor.DryRun;
using UnityEditor;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class SurfaceOffersTests : SurfaceFixture
    {
        [Test]
        public void OnlyFullyReplacedDefaultsCountAndTheBudgetStillApplies()
        {
            SettingsGroup(false, 4);
            originals[3] = originals[0];
            var parts = SeparateParts(false);
            var policy = parts[3].gameObject.AddComponent<AmuseMaterialPolicy>();
            JsonUtility.FromJsonOverwrite("{\"_protect\":true}", policy);
            var offers = MappedOffers(false).ParameterOffers.Values;
            Assert.That(offers.Any(o => o.Orders.SequenceEqual(new[] { 1, 2 })), Is.True);
            Consent("\"_extraMemoryMegabytes\":0");
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
        }

        // --- Falsifier 1: source permissions cannot authorize an independent settings table. ---
        [Test]
        public void SettingsMappingNeedsEveryPermissionButNotAnAtlasOrNativeBake()
        {
            Consent("\"_allowNativeShaderWork\":true,\"_generateMergeShaders\":true,\"_allowSimplerFallback\":true," +
                "\"_parameterMemoryMegabytes\":1,\"_bakeNativeTextures\":false,\"_atlasingEnabled\":false,\"_maximumAtlasPageSize\":0");
            Assert.That(SurfaceOffers.MappingEnabled(settings), Is.False);
            Consent("\"_mapShaderSettings\":true");
            var local = new MaterialPolicy(Exclusion.Atlas | Exclusion.Approximate, 1);
            Assert.That(SurfaceOffers.AllowsMapping(settings, local, false, out int quality), Is.True);
            Assert.That(quality, Is.EqualTo(1));
            Assert.That(SurfaceOffers.AllowsMapping(settings, local, true, out _), Is.False);
            foreach (var deny in new[] { Exclusion.Protected, Exclusion.Bake, Exclusion.Merge })
                Assert.That(SurfaceOffers.AllowsMapping(settings, local.Restrict(deny), false, out _), Is.False);
            Assert.That(SurfaceOffers.AllowsMapping(settings, default, false, out _), Is.False);
            var original = EditorJsonUtility.ToJson(settings);
            foreach (var field in new[] { "\"_generateMergeShaders\":false", "\"_allowNativeShaderWork\":false",
                         "\"_parameterMemoryMegabytes\":0", "\"_extraMemoryMegabytes\":0", "\"_normalizationQuality\":0",
                         "\"_materialMergingEnabled\":false", "\"_allowDrawOrderChange\":false" })
            {
                Consent(field);
                Assert.That(SurfaceOffers.MappingEnabled(settings), Is.False, field);
                EditorJsonUtility.FromJsonOverwrite(original, settings);
            }
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests = () => BuildTarget.Android;
            Assert.That(SurfaceOffers.MappingEnabled(settings), Is.False);
        }

        [TestCase("material._Color.r")]
        [TestCase("material._MainTex")]
        [TestCase("m_Materials.Array.data[0]")]
        public void AnimatedMaterialInputsNeverEnterTheTintLayout(string property)
        {
            Pair(false);
            Assert.That(Analyze().AddedBytes, Is.Positive);
            var clip = scope.Track(new AnimationClip());
            if (property.EndsWith(".r"))
                clip.SetCurve("body", typeof(MeshRenderer), property, AnimationCurve.Linear(0, 0, 1, 1));
            else
            {
                var binding = EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), property);
                AnimationUtility.SetObjectReferenceCurve(clip, binding, new[] { new ObjectReferenceKeyframe
                {
                    time = 0, value = property.StartsWith("material") ? originals[1].GetTexture("_MainTex") : (Object)originals[1]
                } });
            }
            scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Graph", clip));
            Assert.That(Analyze().AddedBytes, Is.Zero);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
        }

        [Test]
        public void EachIndependentPermissionInvalidatesBothInspectionResults()
        {
            Pair(false);
            string Atlas() => AtlasPreview.InputKey(settings, BuildTarget.StandaloneWindows64);
            string Merge() => MergePreview.InputKey(settings, BuildTarget.StandaloneWindows64);
            foreach (var field in new[] { "\"_generateMergeShaders\":true", "\"_baseFallbackRgbSteps\":3",
                         "\"_mapShaderSettings\":true", "\"_allowSimplerFallback\":true",
                "\"_mergeAnimatedInputs\":true",
                "\"_joinCompatibleRenderers\":true",
                "\"_mergePoiyomiOutlines\":true",
                "\"_consolidateTextureInputs\":true", "\"_allowSimplerFallbackImages\":true" })
            {
                var atlas = Atlas();
                var merge = Merge();
                var live = MaterialSelection.Inputs(settings);
                Consent(field);
                Assert.That(Atlas(), Is.Not.EqualTo(atlas));
                Assert.That(Merge(), Is.Not.EqualTo(merge));
                Assert.That(MaterialSelection.Inputs(settings), Is.Not.EqualTo(live));
            }
        }

        [Test]
        public void ARefusedTintDoesNotDiscardAnUnrelatedStockPage()
        {
            Pair(false);
            var other = new GameObject("sibling");
            other.transform.SetParent(root.transform);
            other.AddComponent<MeshFilter>().sharedMesh = scope.Track(Object.Instantiate(mesh));
            var stock = other.AddComponent<MeshRenderer>();
            var a = scope.Track(new Material(originals[0]));
            var b = scope.Track(new Material(originals[1]));
            a.SetColor("_Color", Color.white);
            b.SetColor("_Color", Color.white);
            a.SetTexture("_MainTex", Image("stockA"));
            b.SetTexture("_MainTex", Image("stockB"));
            stock.sharedMaterials = new[] { a, b };
            foreach (var m in originals) m.SetOverrideTag("VRCFallback", "");
            Consent("\"_baseFallbackRgbSteps\":1");
            var analysis = Analyze();
            Assert.That(analysis.Recipes.Count, Is.Positive);
            var state = new AmusePlatformFinishState { AnimatorBindings = VRChatPlatformAnimatorBindings.Instance };
            var pending = new System.Collections.Generic.List<Object>();
            try
            {
                var outputs = AtlasPass.Prepare(root, state, settings, pending, AtlasSourceImage.ReadResident, out _);
                var survivor = outputs.Single(o => o.HasChange);
                Assert.That(survivor.Renderer, Is.SameAs(stock));
                Assert.That(survivor.NewSlots[0], Is.SameAs(survivor.NewSlots[1]));
                Assert.That(state.AtlasUseRefusals.Select(r => r.Slot), Is.EquivalentTo(new[] { 0, 1 }));
                Assert.That(state.AtlasUseRefusals.All(r => r.Renderer == renderer && r.Cause == AtlasUseRefusal.Layout &&
                    r.Detail.Contains("fallback color")), Is.True);
                Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
            }
            finally { foreach (var item in pending) if (item != null) Object.DestroyImmediate(item); }
        }

        [Test]
        public void PeakAndPageLimitsAdmitEqualityButRejectOneByteLessOncePerSlot()
        {
            Pair(false);
            var selected = Analyze();
            long peak = selected.EditorPeak;
            long bytes = AtlasAnalysis.PageSetOf(selected, selected.Recipes.Keys.Single()).PageBytes;
            Assert.That(peak, Is.GreaterThan(bytes));
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            AtlasAnalysisResult Limited(long retained, long editor) => AtlasAnalysis.Analyze(root, graph, bindings,
                settings.MaximumAtlasPageSize, settings.ProtectedMipLevelCount, new AtlasBudgetLimits(5, 4, retained, editor));
            Assert.That(Limited(bytes, peak).AddedBytes, Is.EqualTo(selected.AddedBytes));
            var over = Limited(bytes, peak - 1);
            Assert.That(over.AddedBytes, Is.Zero);
            Assert.That(over.Refusals.Select(r => r.Slot), Is.EquivalentTo(new[] { 0, 1 }));
            Assert.That(over.Refusals.Select(r => r.Cause), Is.All.EqualTo(AtlasUseRefusal.PeakBudget));
            over = Limited(bytes - 1, peak);
            Assert.That(over.AddedBytes, Is.Zero);
            Assert.That(over.Refusals.Select(r => r.Cause), Is.All.EqualTo(AtlasUseRefusal.AvatarBudget));
        }

        [Test]
        public void ACompanionAliasCannotConsumeTheTintedMainPage()
        {
            Pair(false);
            Assert.That(Analyze().AddedBytes, Is.Positive);
            foreach (var m in originals)
            {
                m.SetFloat("_UseBumpMap", 1);
                m.SetTexture("_BumpMap", m.GetTexture("_MainTex"));
            }
            Assert.That(Analyze().AddedBytes, Is.Zero);
        }

        [Test]
        public void EachRouteUsesTheStricterQualityAndOnlyItsOwnPermissions()
        {
            var normal = new MaterialPolicy(Exclusion.None, 1);
            var aggressive = new MaterialPolicy(Exclusion.None, 2);
            Assert.That(SurfaceOffers.Allows(settings, normal, SurfaceChanges.Tint, out var limit), Is.True);
            Assert.That(limit, Is.EqualTo(4f / 255));
            Assert.That(SurfaceOffers.Allows(settings, aggressive, SurfaceChanges.Tint, out limit), Is.True);
            Assert.That(limit, Is.EqualTo(8f / 255));
            Consent("\"_normalizationQuality\":1,\"_allowNativeShaderWork\":true");
            Assert.That(SurfaceOffers.Allows(settings, aggressive, SurfaceChanges.Tint, out limit), Is.True);
            Assert.That(limit, Is.EqualTo(4f / 255));
            Assert.That(SurfaceOffers.Allows(settings, aggressive, SurfaceChanges.ShadowInput, out _), Is.False);
            Consent("\"_generateMergeShaders\":true");
            foreach (var steps in new[] { -1, 0, 256 })
            {
                Consent("\"_baseFallbackRgbSteps\":" + steps);
                Assert.That(SurfaceOffers.Allows(settings, normal, SurfaceChanges.Tint, out _), Is.False);
                Assert.That(SurfaceOffers.Allows(settings, normal, SurfaceChanges.ShadowInput, out _), Is.True);
            }
            Assert.That(SurfaceOffers.Allows(settings, default, SurfaceChanges.ShadowInput, out _), Is.False);
            Consent("\"_allowNativeShaderWork\":false");
            Assert.That(SurfaceOffers.Allows(settings, normal, SurfaceChanges.ShadowInput, out _), Is.False);
        }

        // --- Falsifier 2: physical identity alone collapses two baked regions. ---
        [Test]
        public void OneSourceWithTwoTintsHasTwoPlacementsButOneSourceCharge()
        {
            Pair(false, true);
            mesh.uv = new[] { new Vector2(.25f,.25f), new Vector2(.25f,.375f),
                new Vector2(.375f,.25f), new Vector2(.375f,.375f) };
            var plan = Analyze();
            Assert.That(plan.AddedBytes, Is.Positive);
            var winner = Enumerable.Range(0, plan.Plans.Count).Single(i => plan.Verdicts[i].Refusal == AtlasUseRefusal.None);
            Assert.That(plan.Plans[winner].Pages.Single().Placements.Count, Is.EqualTo(2));
            var summary = AtlasAnalysis.PageSetOf(plan, winner);
            Assert.That(summary.SourceBytes, Is.EqualTo(349524));
            renderer.sharedMaterials = new[] { originals[0], originals[0] };
            Assert.That(Analyze().AddedBytes, Is.Zero);
        }

        // --- Falsifier 1: the planner only tests untouched material equality. ---
        [TestCase(false)]
        [TestCase(true)]
        public void ACompatibleTintPairNeedsBothRootAndLocalConsent(bool poi)
        {
            Pair(poi);
            var result = Analyze();
            Assert.That(result.AddedBytes, Is.Positive, string.Join("\n", result.Refusals.Select(r => r.Cause + " " + r.Detail)));
            Assert.That(result.Refusals, Is.Empty);
            var local = renderer.gameObject.AddComponent<AmuseMaterialPolicy>();
            foreach (string field in new[] { "_excludeBaking", "_excludeApproximation", "_excludeAtlasing", "_excludeMerging", "_protect" })
            {
                JsonUtility.FromJsonOverwrite("{\"" + field + "\":true}", local);
                Assert.That(Analyze().AddedBytes, Is.Zero, field);
                JsonUtility.FromJsonOverwrite("{\"" + field + "\":false}", local);
            }
            JsonUtility.FromJsonOverwrite("{\"_quality\":1}", local);
            Assert.That(Analyze().AddedBytes, Is.Zero, "Local Safe");
            JsonUtility.FromJsonOverwrite("{\"_quality\":3,\"_relaxQuality\":true}", local);
            Consent("\"_normalizationQuality\":0");
            Assert.That(Analyze().AddedBytes, Is.Zero, "Root Safe");
        }
    }
}
