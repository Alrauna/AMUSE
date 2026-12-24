using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Alpha separation over the bundled 9.3 shaders when rim lighting 2
    /// or pathing writes the alpha. The 9.3 source lowers the alpha
    /// through <c>_Rim2ApplyAlpha</c> (Multiply, the rim 2 call of
    /// <c>ApplyPoiyomiRimLighting</c>) and through
    /// <c>_PathingOverrideAlpha</c> (<c>lerp</c> toward the path alpha).
    /// Both writers run before the force-opaque line, so the opaque clone
    /// erases them. A material that uses either writer must keep every
    /// triangle on its source material.
    /// </summary>
    public sealed class PoiyomiRim2PathingAlphaSeparationEndToEndTests
    {
        private const int CutoutPreset = 1;
        private const int FadePreset = 2;

        private readonly TestTransientScope _scope =
            new TestTransientScope(allowDestroyingAssets: true);

        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void PinPerTextureAnisotropicFiltering()
        {
            _filteringPin = new AnisotropicFilteringPin();
        }

        [TearDown]
        public void TearDown()
        {
            _filteringPin.Dispose();
            _scope.TearDown();
        }

        // --- Falsifier 1: rim 2 Multiply under the Fade preset ------------

        [Test]
        public void Rim2MultiplyFadeKeepsTheSourceMaterial()
        {
            // A wrong implementation ignores _Rim2ApplyAlpha, proves
            // alpha 1, and moves the triangle onto the opaque clone.
            AssertNothingMoves(Rim2Material(FadePreset, applyAlpha: 2f));
        }

        // --- Falsifier 2: rim 2 Multiply under the Cutout preset ----------

        [Test]
        public void Rim2MultiplyCutoutKeepsTheSourceMaterial()
        {
            // A wrong implementation gates only the blended presets. The
            // Cutout source clips the lowered alpha at _Cutoff.
            AssertNothingMoves(Rim2Material(CutoutPreset, applyAlpha: 2f));
        }

        // --- Falsifier 3: pathing override under the Fade preset ----------

        [Test]
        public void PathingOverrideFadeKeepsTheSourceMaterial()
        {
            // A wrong implementation gates rim 2 only and ignores
            // _PathingOverrideAlpha.
            AssertNothingMoves(PathingMaterial(FadePreset, overrideAlpha: 1f));
        }

        // --- Falsifier 4: pathing override under the Cutout preset --------

        [Test]
        public void PathingOverrideCutoutKeepsTheSourceMaterial()
        {
            AssertNothingMoves(
                PathingMaterial(CutoutPreset, overrideAlpha: 1f));
        }

        // --- Falsifier 5: rim 2 Add, gated like rim 1 ---------------------

        [Test]
        public void Rim2AddKeepsTheSourceMaterialLikeRim1()
        {
            // Rim 1's gate is exact zero, so its Add mode refuses too. A
            // wrong implementation special-cases rim 2 Add and drifts from
            // rim 1.
            AssertNothingMoves(Rim2Material(FadePreset, applyAlpha: 1f));
        }

        // --- No-op guards: the writer off moves as before -----------------

        [Test]
        public void Rim2EnabledWithApplyAlphaOffStillMoves()
        {
            AssertMovesToTheOpaqueClone(
                Rim2Material(FadePreset, applyAlpha: 0f));
        }

        [Test]
        public void PathingEnabledWithOverrideOffStillMoves()
        {
            AssertMovesToTheOpaqueClone(
                PathingMaterial(FadePreset, overrideAlpha: 0f));
        }

        // --- Falsifiers 6 and 7: the Two Pass row -------------------------

        [Test]
        public void TwoPassRim2MultiplyAnswersUnknownAlpha()
        {
            // The Two Pass source carries the same rim 2 call. The build
            // refuses the whole Two Pass family today, so this row pins
            // the alpha rule itself: a wrong implementation gates the
            // main row only.
            var material = Track(RealPoiyomiMaterial.TwoPass());
            ConfigureNonForced(material);
            EnableRim2(material, 2f);

            PoiyomiFixtureTestBase.AssertUnsupportedOutput(
                PoiyomiFixtureTestBase.InterpretTwoPass(material),
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                "_Rim2ApplyAlpha");
        }

        [Test]
        public void TwoPassPathingOverrideAnswersUnknownAlpha()
        {
            var material = Track(RealPoiyomiMaterial.TwoPass());
            ConfigureNonForced(material);
            EnablePathing(material, 1f);

            PoiyomiFixtureTestBase.AssertUnsupportedOutput(
                PoiyomiFixtureTestBase.InterpretTwoPass(material),
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                "_PathingOverrideAlpha");
        }

        // --- Falsifiers 8 to 11: keyword on, toggle float 0, writer set ---
        //
        // An in-memory material keeps a keyword its toggle float does not
        // match through capture and render; NDMF plugins make such copies
        // during builds. The 9.3 writer then runs under its keyword alone,
        // so the toggle float proves nothing. A wrong implementation reads
        // the toggle and moves the triangle.

        [Test]
        public void BackFaceReplaceAlphaUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(KeywordOnlyWriter(
                "POI_BACKFACE", "_BackFaceEnabled",
                "_BackFaceReplaceAlpha", 1f));
        }

        [Test]
        public void FlipbookAlphaUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(KeywordOnlyWriter(
                "_SUNDISK_HIGH_QUALITY", "_EnableFlipbook",
                "_FlipbookAlphaControlsFinalAlpha", 1f));
        }

        [Test]
        public void DecalOverrideAlphaUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(KeywordOnlyWriter(
                "GEOM_TYPE_BRANCH", "_DecalEnabled",
                "_DecalOverrideAlpha", 1f));
        }

        [Test]
        public void DepthAlphaUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(KeywordOnlyWriter(
                "GRAIN", "_EnableTouchGlow", "_DepthAlphaToggle", 1f));
        }

        private Material KeywordOnlyWriter(
            string keyword, string toggle, string writer, float value)
        {
            var material = MainMaterial(FadePreset);
            material.SetFloat(toggle, 0f);
            material.EnableKeyword(keyword);
            material.SetFloat(writer, value);
            Assert.That(
                material.IsKeywordEnabled(keyword), Is.True,
                "fixture precondition: the keyword must stay on");
            return material;
        }

        // --- Falsifiers 12 to 15: keyword-only writers with no exact
        // parameter -----------------------------------------------------------
        //
        // Dissolve (DISTORT, pinned 9.3 source: call near 29929, alpha write
        // near 23851) reads no enable float and has no single write
        // parameter. BeatSaber (POIBS_ENABLE, near 30416) multiplies alpha
        // by emission.z after the force-opaque line, with no float check.
        // So the keyword itself must refuse. A wrong implementation reads
        // only the toggle float and moves the triangle.

        [Test]
        public void DissolveUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("DISTORT", "_EnableDissolve", 0f));
        }

        [Test]
        public void BeatSaberUnderKeywordAloneKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("POIBS_ENABLE", "_BSSEnabled", 0f));
        }

        [Test]
        public void TwoPassDissolveUnderKeywordAloneAnswersUnknownAlpha()
        {
            AssertTwoPassKeywordRefuses("DISTORT", "_EnableDissolve");
        }

        [Test]
        public void TwoPassBeatSaberUnderKeywordAloneAnswersUnknownAlpha()
        {
            AssertTwoPassKeywordRefuses("POIBS_ENABLE", "_BSSEnabled");
        }

        // Toggle-on guards: the toggle gate already refuses, before and
        // after the keyword gate.

        [Test]
        public void DissolveWithToggleOnKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("DISTORT", "_EnableDissolve", 1f));
        }

        [Test]
        public void BeatSaberWithToggleOnKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("POIBS_ENABLE", "_BSSEnabled", 1f));
        }

        // Keyword-off guards: the same fixture with the keyword off and the
        // toggle at 0 still moves, so falsifiers 12, 13, 16 and 17 reach
        // the keyword gate rather than some other refusal.

        [Test]
        public void DissolveKeywordOffStillMoves()
        {
            AssertMovesToTheOpaqueClone(KeywordOnlyFeature(
                "DISTORT", "_EnableDissolve", 0f, keywordOn: false));
        }

        [Test]
        public void BeatSaberKeywordOffStillMoves()
        {
            AssertMovesToTheOpaqueClone(KeywordOnlyFeature(
                "POIBS_ENABLE", "_BSSEnabled", 0f, keywordOn: false));
        }

        // --- Falsifiers 16 and 17: the keyword under a property block -----
        //
        // A renderer property block that touches a texture entry makes the
        // capture read an Object.Instantiate clone. The clone's first
        // property read re-derives toggle keywords from their floats, so a
        // keyword whose toggle float is 0 turns off on the clone while the
        // source still draws with it. A wrong implementation reads the
        // clone's keywords and moves the triangle.

        [Test]
        public void DissolveUnderKeywordAloneWithAPropertyBlockKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("DISTORT", "_EnableDissolve", 0f),
                SetEmissionMapScaleOffsetBlock);
        }

        [Test]
        public void BeatSaberUnderKeywordAloneWithAPropertyBlockKeepsTheSource()
        {
            AssertNothingMoves(
                KeywordOnlyFeature("POIBS_ENABLE", "_BSSEnabled", 0f),
                SetEmissionMapScaleOffsetBlock);
        }

        // --- Falsifier 18: the keyword gates over a capture without
        // keywords (H11) ------------------------------------------------------
        //
        // A capture under a request that gathered no keywords holds an
        // empty keyword list, which proves no keyword off. A wrong
        // implementation reads the empty list as "DISTORT and
        // POIBS_ENABLE are off" and proves alpha 1 for a material that
        // draws with one of them. The guard capture with keywords shows
        // the same material reaches the keyword gate: it refuses with the
        // keyword on and proves with the keyword off.

        [TestCase("DISTORT", "_EnableDissolve", true)]
        [TestCase("POIBS_ENABLE", "_BSSEnabled", true)]
        [TestCase("DISTORT", "_EnableDissolve", false)]
        public void ACaptureWithoutKeywordFactsRefusesTheKeywordGates(
            string keyword, string toggle, bool keywordOn)
        {
            var material = KeywordOnlyFeature(
                keyword, toggle, 0f, keywordOn);
            var request = PoiyomiMaterialSemantics.AlphaEvidenceRequest;

            var withKeywords = CaptureAlphaEvidence(material, request);
            Assert.That(withKeywords.HasKeywords, Is.True);
            var guard = PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                withKeywords, out var guardReason);
            Assert.That(
                guard.IsComplete, Is.EqualTo(!keywordOn),
                "fixture precondition: only the keyword decides the guard");
            if (keywordOn)
            {
                Assert.That(guardReason.Property, Is.EqualTo(keyword));
            }

            var withoutKeywords = CaptureAlphaEvidence(
                material, WithoutKeywords(request));
            Assert.That(withoutKeywords.HasKeywords, Is.False);
            var alpha = PoiyomiMaterialSemantics.InterpretVerifiedAlpha(
                withoutKeywords, out var reason);
            Assert.That(
                alpha.IsComplete, Is.False,
                "an unread keyword set proves no keyword off");
            Assert.That(reason.Property, Is.EqualTo("DISTORT"));
        }

        private static CapturedMaterialEvidence CaptureAlphaEvidence(
            Material material, MaterialEvidenceRequest request)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material, request,
                    UnityAlphaMaterialCapture.PoiyomiPredicate(
                        material, false)),
            })[0];
        }

        private static MaterialEvidenceRequest WithoutKeywords(
            MaterialEvidenceRequest request)
        {
            return new MaterialEvidenceRequest(
                request.ShaderName,
                request.ActiveColorSpace,
                request.PresenceProperties,
                request.ScalarProperties,
                request.ColorProperties,
                request.VectorProperties,
                request.TextureProperties,
                captureKeywords: false);
        }

        private static void SetEmissionMapScaleOffsetBlock(Renderer renderer)
        {
            var block = new MaterialPropertyBlock();
            block.SetVector("_EmissionMap_ST", new Vector4(1f, 1f, 0f, 0f));
            renderer.SetPropertyBlock(block);
        }

        private Material KeywordOnlyFeature(
            string keyword, string toggle, float toggleValue,
            bool keywordOn = true)
        {
            var material = MainMaterial(FadePreset);
            material.SetFloat(toggle, toggleValue);
            if (!keywordOn)
            {
                material.DisableKeyword(keyword);
                return material;
            }

            material.EnableKeyword(keyword);
            Assert.That(
                material.IsKeywordEnabled(keyword), Is.True,
                "fixture precondition: the keyword must stay on");
            return material;
        }

        private void AssertTwoPassKeywordRefuses(string keyword, string toggle)
        {
            var material = Track(RealPoiyomiMaterial.TwoPass());
            ConfigureNonForced(material);
            material.SetFloat(toggle, 0f);
            material.EnableKeyword(keyword);

            PoiyomiFixtureTestBase.AssertUnsupportedOutput(
                PoiyomiFixtureTestBase.InterpretTwoPass(material),
                PoiyomiSemanticOutput.Alpha,
                PoiyomiSemanticDiagnosticCode.UnsupportedFeature,
                keyword);
        }

        // --- Fixture ------------------------------------------------------

        private Material Rim2Material(int preset, float applyAlpha)
        {
            var material = MainMaterial(preset);
            EnableRim2(material, applyAlpha);
            return material;
        }

        private Material PathingMaterial(int preset, float overrideAlpha)
        {
            var material = MainMaterial(preset);
            EnablePathing(material, overrideAlpha);
            return material;
        }

        /// <summary>
        /// A material on the GUID-loaded bundled 9.3 main shader with the
        /// vendor rendering preset applied from the shader's own preset
        /// actions, force opaque off, and an opaque base color, so the
        /// rules prove alpha 1 unless a writer gate refuses.
        /// </summary>
        private Material MainMaterial(int preset)
        {
            var material = Track(RealPoiyomiMaterial.Main());
            material.SetColor("_Color", new Color(0.9f, 0.5f, 0.3f, 1f));
            ApplyVendorPreset(material, preset);
            if (preset == CutoutPreset)
            {
                material.SetFloat("_Cutoff", 0.5f);
            }

            ConfigureNonForced(material);
            return material;
        }

        private static void ConfigureNonForced(Material material)
        {
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
        }

        private static void EnableRim2(Material material, float applyAlpha)
        {
            material.EnableKeyword("POI_RIM2");
            material.SetFloat("_EnableRim2Lighting", 1f);
            material.DisableKeyword("_RIM2STYLE_UTS2");
            material.DisableKeyword("_RIM2STYLE_LILTOON");
            material.EnableKeyword("_RIM2STYLE_POIYOMI");
            material.SetFloat("_Rim2Style", 0f);
            material.SetFloat("_Rim2ApplyAlpha", applyAlpha);
            material.SetFloat("_Rim2ApplyAlphaBlend", 1f);
        }

        private static void EnablePathing(
            Material material, float overrideAlpha)
        {
            material.EnableKeyword("POI_PATHING");
            material.SetFloat("_EnablePathing", 1f);
            material.SetFloat("_PathingOverrideAlpha", overrideAlpha);
        }

        /// <summary>
        /// Applies the <c>_Mode</c> preset's <c>SET_PROPERTY</c> actions
        /// as the vendor editor does, read from the installed shader file.
        /// </summary>
        private static void ApplyVendorPreset(Material material, int value)
        {
            var lines = File.ReadAllLines(
                AssetDatabase.GetAssetPath(material.shader));
            var start = Array.FindIndex(
                lines, line => Regex.IsMatch(
                    line, @"\]_Mode\s*\(""Rendering Preset"));
            Assert.That(
                start, Is.GreaterThanOrEqualTo(0),
                "fixture precondition: the _Mode preset block must exist");
            var marker = "{value:" + value + ",actions:";
            var actions = lines.Skip(start).Take(20)
                .FirstOrDefault(line => line.Contains(marker));
            Assert.That(
                actions, Is.Not.Null,
                "fixture precondition: preset " + value + " must exist");
            var tail = actions.Substring(actions.IndexOf(marker,
                StringComparison.Ordinal));
            tail = tail.Substring(0, tail.IndexOf("]}", StringComparison.Ordinal));
            foreach (Match match in Regex.Matches(
                         tail, @"data:(\w+)=([^}]+)}"))
            {
                var name = match.Groups[1].Value;
                var raw = match.Groups[2].Value.Trim();
                if (name == "render_queue")
                {
                    material.renderQueue =
                        int.Parse(raw, CultureInfo.InvariantCulture);
                }
                else if (name == "render_type")
                {
                    material.SetOverrideTag("RenderType", raw);
                }
                else
                {
                    material.SetFloat(
                        name, float.Parse(raw, CultureInfo.InvariantCulture));
                }
            }

            material.SetFloat("_Mode", value);
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            _scope.Track(obj);
            return obj;
        }

        private void AssertNothingMoves(
            Material material, Action<Renderer> prepare = null)
        {
            Build(material, prepare, (state, renderer, mesh) =>
            {
                Assert.That(
                    state.AppliedOpaqueTriangleCount, Is.Zero,
                    "a writer that can lower the alpha must keep every " +
                    "triangle on the source material");
                Assert.That(
                    renderer.sharedMaterials, Is.EqualTo(new[] { material }),
                    "the slot must keep its source material");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
            });
        }

        private void AssertMovesToTheOpaqueClone(Material material)
        {
            Build(material, null, (state, renderer, mesh) =>
            {
                Assert.That(
                    state.SemanticallyRefusedRendererCount, Is.Zero,
                    "the writer is off, so the renderer must analyze");
                Assert.That(
                    state.Separation, Is.Not.Null,
                    "the writer is off, so the slot must be prepared");
                var clone = state.Separation.OpaqueBySource[material];
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(clone));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));
            });
        }

        private void Build(
            Material material,
            Action<Renderer> prepare,
            Action<AmusePlatformFinishState, SkinnedMeshRenderer, Mesh> check)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE rim 2 and pathing alpha");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var mesh = Track(
                    AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, material);
                prepare?.Invoke(renderer);

                BuildContext context;
                using (new AlphaSeparationApplyTests.ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root,
                        AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();
                check(state, renderer, mesh);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
