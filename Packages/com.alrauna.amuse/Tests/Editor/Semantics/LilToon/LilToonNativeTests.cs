using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.LilToon
{
    public sealed class LilToonNativeTests
    {
        private readonly TestTransientScope _scope = new TestTransientScope();
        private Material _material;

        [SetUp]
        public void SetUp()
        {
            var path = AssetDatabase.GUIDToAssetPath(LilToonSourceAttestation.SupportedShaderGuid);
            _material = _scope.Track(new Material(AssetDatabase.LoadAssetAtPath<Shader>(path)));
        }

        [TearDown]
        public void TearDown() => _scope.TearDown();

        [Test]
        public void NeitherANameMatchNorAnUnreviewedFormatStampAuthorizesTheRow()
        {
            var shader = _scope.Track(ShaderUtil.CreateShaderAsset(
                "Shader \"lilToon\" { Properties { _lilToonVersion (\"v\", Float) = 45 } SubShader { Pass { } } }"));
            Assert.That(LilToonNative.Admits(_scope.Track(new Material(shader))), Is.False);
            _material.SetFloat("_lilToonVersion", 44);
            Assert.That(LilToonNative.Admits(_material), Is.False);
        }

        [TestCase("_StencilZFail", 2f)]
        [TestCase("_DstBlend", 1f)]
        [TestCase("_ZWrite", 0f)]
        public void NonStockPassStateRefuses(string property, float value)
        {
            _material.SetFloat(property, value);
            Assert.That(LilToonNative.Admits(_material), Is.False);
        }

        [Test]
        public void DefaultGrayscaleWeightHasNoAuthorityOverAlphaOrUnknownFallbacks()
        {
            Assert.That(LilToonNative.Admits(_material), Is.True);
            Assert.That(LilToonNative.Scalars(_material), Is.EquivalentTo(new[] { "_MonochromeLighting" }));
            _material.SetFloat("_MonochromeLighting", -0.01f);
            Assert.That(LilToonNative.Scalars(_material), Is.Empty);
            _material.SetOverrideTag("VRCFallback", "Unreviewed");
            Assert.That(LilToonNative.Admits(_material), Is.False);
        }

        [Test]
        public void DefaultMaskIgnoresOnlyUnusedFlatParametersAndUnboundLod()
        {
            _material.SetFloat("_ShadowFlatBorder", -1f);
            _material.SetFloat("_ShadowFlatBlur", 0.5f);
            _material.SetFloat("_ShadowStrengthMaskLOD", 0.25f);
            Assert.That(LilToonNative.Irrelevant(_material), Is.EquivalentTo(
                new[] { "_ShadowFlatBorder", "_ShadowFlatBlur", "_ShadowStrengthMaskLOD" }));
            _material.SetFloat("_UseShadow", 1);
            _material.SetTexture("_ShadowStrengthMask", Texture2D.whiteTexture);
            Assert.That(LilToonNative.Irrelevant(_material), Does.Not.Contain("_ShadowStrengthMaskLOD"));
            _material.SetFloat("_ShadowMaskType", 1);
            Assert.That(LilToonNative.Irrelevant(_material), Is.Empty);
            _material.SetFloat("_ShadowMaskType", 2);
            Assert.That(LilToonNative.Irrelevant(_material), Does.Not.Contain("_ShadowFlatBlur"));
        }

        [Test]
        public void HiddenFallbackDoesNotAuthorizeMainTintOrAlphaChanges()
        {
            _material.SetOverrideTag("VRCFallback", "Hidden");
            _material.SetTexture("_MainTex", Texture2D.whiteTexture);
            _material.SetColor("_Color", Color.red);
            _material.SetTexture("_BacklightColorTex", Texture2D.whiteTexture);
            _material.SetColor("_BacklightColor", new Color(1, 0, 1, 0.25f));
            Assert.That(LilToonNative.Admits(_material), Is.True);
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
            _material.SetFloat("_UseBacklight", 1);
            Assert.That(LilToonNative.Bakes(_material), Is.EquivalentTo(
                new[] { ("_BacklightColor", "_BacklightColorTex", false) }));
            _material.SetColor("_BacklightColor", new Color(1, 0.000001f, 1, 0.25f));
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
        }

        [Test]
        public void OnlyTheStrengthRouteMultipliesTheExistingRedMask()
        {
            _material.SetFloat("_UseShadow", 1);
            _material.SetFloat("_ShadowStrength", 0);
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
            _material.SetTexture("_ShadowStrengthMask", Texture2D.whiteTexture);
            Assert.That(LilToonNative.Bakes(_material), Is.EquivalentTo(
                new[] { ("_ShadowStrength", "_ShadowStrengthMask", true) }));
            _material.SetFloat("_ShadowStrength", 0.5f);
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
            _material.SetFloat("_ShadowStrength", 1);
            _material.SetFloat("_ShadowMaskType", 1);
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
            _material.SetFloat("_ShadowMaskType", 2);
            Assert.That(LilToonNative.Bakes(_material), Is.Empty);
        }
    }
}
