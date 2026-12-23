using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi
{
    [TestFixture(PoiyomiSourceAttestation.CanonicalShaderGuid)]
    [TestFixture(PoiyomiSourceAttestation.TenZeroMainShaderGuid)]
    public sealed class PoiyomiNativeTests
    {
        private readonly string _guid;
        private readonly TestTransientScope _scope = new TestTransientScope();
        private Material _material;

        public PoiyomiNativeTests(string guid) => _guid = guid;

        [SetUp]
        public void SetUp()
        {
            var path = AssetDatabase.GUIDToAssetPath(_guid);
            _material = _scope.Track(new Material(AssetDatabase.LoadAssetAtPath<Shader>(path)));
        }

        [TearDown]
        public void TearDown() => _scope.TearDown();

        [TestCase("_ShaderOptimizerEnabled")]
        [TestCase("_EnableOutlines")]
        [TestCase("_RenderingEarlyZEnabled")]
        [TestCase("_StencilFrontPassOp")]
        public void LockOrAdditionalPassEffectsBlockNativeChanges(string property)
        {
            _material.SetFloat(property, 1);
            Assert.That(PoiyomiNative.Admits(_material), Is.False);
        }

        [Test]
        public void AnAttestedTwoPassShaderStillHasNoRecipe()
        {
            var guid = _guid == PoiyomiSourceAttestation.TenZeroMainShaderGuid
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TwoPassCanonicalShaderGuid;
            _material.shader = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            Assert.That(PoiyomiNative.Admits(_material), Is.False);
        }

        [Test]
        public void DefaultGrayscaleWeightIsBoundedAndNeverExtendsToCoverage()
        {
            Assert.That(PoiyomiNative.Admits(_material), Is.True);
            Assert.That(PoiyomiNative.Scalars(_material), Is.EquivalentTo(new[] { "_LightingMonochromatic" }));
            _material.SetFloat("_LightingMonochromatic", 1.01f);
            Assert.That(PoiyomiNative.Scalars(_material), Is.Empty);
            _material.SetOverrideTag("VRCFallback", "Unreviewed");
            Assert.That(PoiyomiNative.Admits(_material), Is.False);
        }

        [Test]
        public void GrayscaleCannotReachAnIntensityDrivenAlphaWriter()
        {
            _material.SetFloat("_LightingMonochromatic", 0.45f);
            _material.SetFloat("_AlphaForceOpaque", 0);
            Assert.That(PoiyomiNative.Scalars(_material), Is.Empty);
            _material.SetFloat("_AlphaForceOpaque", 1);
            _material.EnableKeyword("POIBS_ENABLE");
            Assert.That(PoiyomiNative.Scalars(_material), Is.Empty);
        }

        [Test]
        public void UnusedFlatControlsAndUnboundPanAreNotLiveMaskInputs()
        {
            _material.SetVector("_ShadowStrengthMaskPan", Vector4.one);
            _material.SetFloat("_ShadowFlatBlur", 0.2f);
            Assert.That(PoiyomiNative.Irrelevant(_material), Is.EquivalentTo(
                new[] { "_ShadowFlatBorder", "_ShadowFlatBlur", "_ShadowStrengthMaskPan" }));
            EnableShadowMap();
            Assert.That(PoiyomiNative.Irrelevant(_material), Does.Not.Contain("_ShadowStrengthMaskPan"));
            _material.SetFloat("_ShadowMaskType", 1);
            Assert.That(PoiyomiNative.Irrelevant(_material), Is.Empty);
        }

        [Test]
        public void BacklightNeedsMatchingKeywordAndSwitchEvenOnHiddenFallback()
        {
            _material.SetOverrideTag("VRCFallback", "Hidden");
            _material.SetTexture("_MainTex", Texture2D.whiteTexture);
            _material.SetColor("_Color", Color.green);
            _material.SetTexture("_BacklightColorTex", Texture2D.whiteTexture);
            _material.SetColor("_BacklightColor", new Color(0, 1, 1, 0.125f));
            _material.SetFloat("_BacklightEnabled", 1);
            Assert.That(PoiyomiNative.Admits(_material), Is.True);
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
            _material.EnableKeyword("POI_BACKLIGHT");
            Assert.That(PoiyomiNative.Bakes(_material), Is.EquivalentTo(
                new[] { ("_BacklightColor", "_BacklightColorTex", false) }));
            _material.SetColor("_BacklightColor", new Color(0.000001f, 1, 1, 1));
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
            _material.SetColor("_BacklightColor", Color.white);
            _material.SetFloat("_BacklightEnabled", 0);
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
        }

        private void EnableShadowMap()
        {
            foreach (var keyword in _material.shaderKeywords)
                if (keyword.StartsWith("_LIGHTINGMODE_", System.StringComparison.Ordinal))
                    _material.DisableKeyword(keyword);
            _material.SetFloat("_LightingMode", 1);
            _material.SetFloat("_ShadingEnabled", 1);
            _material.EnableKeyword("VIGNETTE_MASKED");
            _material.EnableKeyword("_LIGHTINGMODE_MULTILAYER_MATH");
            _material.SetTexture("_ShadowStrengthMask", Texture2D.whiteTexture);
            _material.SetFloat("_ShadowStrength", 0);
        }

        [Test]
        public void StrengthMaskCannotStandInForOtherShadowConsumers()
        {
            EnableShadowMap();
            Assert.That(PoiyomiNative.Bakes(_material), Is.EquivalentTo(
                new[] { ("_ShadowStrength", "_ShadowStrengthMask", true) }));
            _material.SetFloat("_ShadowMaskType", 1);
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
            _material.SetFloat("_ShadowMaskType", 0);
            _material.SetFloat("_ShadowStrength", 0.5f);
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
            _material.SetFloat("_ShadowStrength", 1);
            _material.EnableKeyword("_LIGHTINGMODE_SHADEMAP");
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
            _material.DisableKeyword("_LIGHTINGMODE_SHADEMAP");
            _material.DisableKeyword("VIGNETTE_MASKED");
            Assert.That(PoiyomiNative.Bakes(_material), Is.Empty);
        }
    }
}
