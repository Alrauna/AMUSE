using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Build;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class ParameterCaptureTests : SurfaceFixture
    {
        private MergeUseOutcome[] Slots()
        {
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            return MergeUseCapture.Capture(root, CommittedControllerGraph.Enumerate(root, bindings), bindings).ToArray();
        }

        private ParameterCapture Capture(int index = 0, bool fallback = false, ParameterGain gains = ParameterGain.None)
        {
            var slot = Slots()[index];
            Assert.That(slot.Use, Is.Not.Null, slot.Detail);
            Assert.That(ParameterCapture.TryCapture(slot, new MaterialPolicy(Exclusion.None, 2), fallback,
                out var capture, out var refusal, gains), Is.True, refusal.ToString());
            return capture;
        }

        private static void Enable(Material m, string name, string keyword)
        {
            m.SetFloat(name, 1);
            if (keyword != null) m.EnableKeyword(keyword);
        }

        [TestCase(false), TestCase(true)]
        public void DormantBacklightRequiresAnExactGainAndNoTextureOrKeywordMismatch(bool poi)
        {
            Pair(poi, true);
            string toggle = poi ? "_BacklightEnabled" : "_UseBacklight";
            foreach (var m in originals)
            {
                m.SetColor("_Color", Color.white);
                m.SetFloat("_BacklightReceiveShadow", 0);
            }
            Enable(originals[1], toggle, poi ? "POI_BACKLIGHT" : null);
            Assert.That(Capture(0).ProjectedKey, Is.Not.EqualTo(Capture(1).ProjectedKey));
            var a = Capture(0, false, ParameterGain.Backlight);
            var b = Capture(1, false, ParameterGain.Backlight);
            Assert.That(a.ProjectedHeader, Is.EqualTo(b.ProjectedHeader));
            Assert.That(a.ProjectedKey, Is.EqualTo(b.ProjectedKey));
            Assert.That(a.Values.Single(v => v.Field.Kind == ParameterKind.Gain).Value.x, Is.Zero);
            Assert.That(b.Values.Single(v => v.Field.Kind == ParameterKind.Gain).Value.x, Is.EqualTo(1));
            originals[0].SetTexture("_BacklightColorTex", originals[0].GetTexture("_MainTex"));
            Assert.That(ParameterCapture.TryCapture(Slots()[0], new MaterialPolicy(Exclusion.None, 2), true,
                out _, out _, ParameterGain.Backlight), Is.False);
        }

        [TestCase(false), TestCase(true)]
        public void ProtectedInputsRequirePermissionAndOriginalBitsRemainFrozen(bool poi)
        {
            Pair(poi, true);
            var a = Capture();
            Assert.That(a.ProjectedKey, Is.Not.EqualTo(Capture(1).ProjectedKey));
            Assert.That(Capture(0, true).ProjectedKey, Is.EqualTo(Capture(1, true).ProjectedKey));
            originals[0].SetColor("_Color", Color.white);
            Assert.That(a.StockKey, Is.Not.EqualTo(Capture().StockKey));
            originals[0].SetFloat("_StencilRef", 5);
            Assert.That(Capture(0, true).ProjectedKey, Is.Not.EqualTo(Capture(1, true).ProjectedKey));
            var block = new MaterialPropertyBlock();
            block.SetColor("_Color", Color.red);
            renderer.SetPropertyBlock(block);
            Assert.That(ParameterCapture.TryCapture(Slots()[0], new MaterialPolicy(Exclusion.None, 2), true,
                out _, out _), Is.False);
        }

        [TestCase("_RimApplyAlpha"), TestCase("_Rim2ApplyAlpha"), TestCase("_RimApplyGlobalMaskIndex"),
         TestCase("_Rim2ApplyGlobalMaskIndex"), TestCase("_RimMaskOnlyMask")]
        public void RimCannotRewriteAlphaOrVisibilityMasks(string property)
        {
            Pair(true);
            var m = originals[0];
            Enable(m, "_EnableRimLighting", "_GLOSSYREFLECTIONS_OFF");
            m.EnableKeyword("_RIMSTYLE_POIYOMI");
            Assert.That(Capture().Values.Any(v => v.Field.Name == "_RimStrength"), Is.True);
            m.SetFloat(property, 1);
            Assert.That(Capture().Values.Any(v => v.Field.Name == "_RimStrength"), Is.False);
        }

        [TestCase(false), TestCase(true)]
        public void OnlyActiveControllersExposeTheirReviewedInputs(bool poi)
        {
            Pair(poi, true);
            var m = originals[0];
            var before = Capture().Values.Select(v => v.Field.Name).ToArray();
            Lighting(poi, 3);
            m.SetTexture("_BumpMap", m.GetTexture("_MainTex"));
            if (!poi) Enable(m, "_UseBumpMap", null);
            Enable(m, "_UseBump2ndMap", poi ? "POI_BUMP2NDMAP" : null);
            m.SetTexture("_Bump2ndMap", m.GetTexture("_MainTex"));
            Enable(m, poi ? "_EnableEmission" : "_UseEmission", poi ? "_EMISSION" : null);
            Enable(m, poi ? "_EnableRimLighting" : "_UseRim", poi ? "_GLOSSYREFLECTIONS_OFF" : null);
            if (poi)
            {
                m.EnableKeyword("_RIMSTYLE_POIYOMI");
                Enable(m, "_MochieBRDF", "MOCHIE_PBR");
            }
            else
            {
                Enable(m, "_UseRimShade", null);
                Enable(m, "_UseReflection", null);
            }
            var bindings = VRChatPlatformAnimatorBindings.Instance;
            var route = AtlasUseCapture.Capture(root, CommittedControllerGraph.Enumerate(root, bindings), bindings, 2)[0];
            if (poi) Assert.That(route.Detail, Does.Contain("POI_BUMP2NDMAP"));
            Assert.That(AtlasUseCapture.SupportsParameters(m), Is.True, route.Detail);
            Assert.That(MergeUseCapture.StaticSurface(Slots()[0]), Is.True);
            var active = Capture().Values.Select(v => v.Field.Name).ToArray();
            void Check(string prefix, string suffixes)
            {
                foreach (var suffix in suffixes.Split(' '))
                {
                    var name = prefix + suffix;
                    Assert.That(before, Does.Not.Contain(name));
                    Assert.That(active, Does.Contain(name));
                }
            }
            Check("_", "BumpScale Bump2ndScale EmissionColor");
            Check("_Shadow", "Strength MainStrength EnvStrength BorderRange BorderColor");
            foreach (string layer in new[] { "_Shadow", "_Shadow2nd", "_Shadow3rd" })
                Check(layer, "Color Border Blur NormalStrength Receive");
            Check("_Backlight", "Color MainStrength NormalStrength Border Blur ViewStrength Directivity");
            if (poi)
            {
                Check("_Rim", "LightColor BlendStrength BaseColorMix Brightness Strength Width Blur Power");
                Check("_", "MochieMetallicMultiplier MochieRoughnessMultiplier EmissionStrength");
                m.DisableKeyword("_RIMSTYLE_POIYOMI");
                m.EnableKeyword("_RIMSTYLE_LILTOON");
                m.SetFloat("_RimStyle", 2);
                active = Capture().Values.Select(v => v.Field.Name).ToArray();
                Assert.That(active, Does.Not.Contain("_RimStrength"));
            }
            else
            {
                Check("_", "Smoothness Metallic Reflectance ReflectionColor EmissionBlend EmissionMainStrength");
                Check("_RimShade", "Color NormalStrength Border Blur FresnelPower");
            }
            Check("_Rim", "Color MainStrength NormalStrength Border Blur FresnelPower EnableLighting ShadowMask");
        }

        [Test]
        public void DuplicateEntriesDoNotBecomeAGenericPropertyException()
        {
            Pair(false, true);
            var m = originals[0];
            var fields = Capture().Values.Select(v => v.Field).ToArray();
            Assert.That(fields.Any(f => f.Name == "_Color"), Is.True);
            using var serialized = new SerializedObject(m);
            var colors = serialized.FindProperty("m_SavedProperties.m_Colors");
            int i = Enumerable.Range(0, colors.arraySize).Single(n =>
                colors.GetArrayElementAtIndex(n).FindPropertyRelative("first").stringValue == "_Color");
            Assert.That(MaterialKeyWalker.TryParameters(serialized, fields, out _), Is.True);
            colors.InsertArrayElementAtIndex(i);
            Assert.That(MaterialKeyWalker.TryParameters(serialized, fields, out _), Is.False);
        }

        // --- Falsifier 1: a live slider must not split the projected key or erase color alpha. ---
        [TestCase(false), TestCase(true)]
        public void OnlyEligibleInputsDisappearFromTheGroupKey(bool poi)
        {
            Pair(poi, true);
            Lighting(poi, 1);
            foreach (var m in originals)
            {
                m.SetTexture("_ShadowStrengthMask", null);
                m.SetColor("_Color", Color.white);
            }
            originals[0].SetFloat("_ShadowStrength", .125f);
            originals[1].SetFloat("_ShadowStrength", .875f);
            var slots = Slots();
            Assert.That(slots.All(s => s.Use != null), Is.True);
            Assert.That(slots[0].Use.LiveValueKey, Is.Not.EqualTo(slots[1].Use.LiveValueKey));
            string Key(int i) => Capture(i).ProjectedKey;
            Assert.That(Key(0), Is.EqualTo(Key(1)));
            originals[1].SetColor("_ShadowColor", new Color(1, 0, 0, .25f));
            Assert.That(Key(0), Is.Not.EqualTo(Key(1)));
        }

        // Read actual Unity uploads, independent of the saved-property decoder.
        [TestCase(false), TestCase(true)]
        public void FloatOutputMeasuresShaderSpaceIncludingAlpha(bool poi)
        {
            Pair(poi, true);
            var m = originals[0];
            Enable(m, poi ? "_BacklightEnabled" : "_UseBacklight", poi ? "POI_BACKLIGHT" : null);
            Enable(m, poi ? "_EnableEmission" : "_UseEmission", poi ? "_EMISSION" : null);
            Enable(m, "_UseReflection", null);
            if (poi)
            {
                Enable(m, "_StylizedSpecular", "POI_STYLIZED_StylizedSpecular");
                m.DisableKeyword("_STYLIZEDREFLECTIONMODE_UNITYCHAN");
                Enable(m, "_StylizedReflectionMode", "_STYLIZEDREFLECTIONMODE_LILTOON");
            }
            var names = new[] { "_Color", "_EmissionColor", "_BacklightColor", "_Metallic", "_Reflectance" };
            var source = File.ReadAllLines(AssetDatabase.GetAssetPath(m.shader));
            var properties = string.Join("\n", names.Select(n => source.First(s => Regex.IsMatch(s, @"\b" + n + @"\s*\("))));
            var probe = scope.Track(ShaderUtil.CreateShaderAsset("Shader \"Hidden/AMUSE/UniformProbe\" { Properties {\n" + properties + @"
} SubShader { Pass { ZTest Always Cull Off ZWrite Off
CGPROGRAM
#pragma vertex vert_img
#pragma fragment frag
#include ""UnityCG.cginc""
float4 _Color, _EmissionColor, _BacklightColor;
float _Metallic, _Reflectance;
float4 frag(v2f_img i) : SV_Target {
    return i.uv.x < .25 ? _Color : i.uv.x < .5 ? _EmissionColor : i.uv.x < .75 ? _BacklightColor : float4(_Metallic, _Reflectance, 0, 1);
}
ENDCG
} } }"));
            var draw = scope.Track(new Material(probe));
            Assert.That(ShaderUtil.ShaderHasError(probe), Is.False);
            foreach (string n in names.Take(3)) m.SetColor(n, new Color(.45f, .23f, .77f, .36f));
            m.SetFloat("_Metallic", .47f);
            m.SetFloat("_Reflectance", .61f);
            draw.CopyPropertiesFromMaterial(m);
            var pixels = scope.Track(new Texture2D(4, 1, TextureFormat.RGBAFloat, false, true));
            var old = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(4, 1, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                Graphics.Blit(Texture2D.whiteTexture, rt, draw, 0);
                RenderTexture.active = rt;
                pixels.ReadPixels(new Rect(0, 0, 4, 1), 0, 0);
            }
            finally { RenderTexture.active = old; RenderTexture.ReleaseTemporary(rt); }
            var values = pixels.GetPixels();
            Debug.Log("Settings probe " + poi + ": " + string.Join(" ", values.Select(c => c.ToString("F8"))));
            Assert.That(values[0].a, Is.EqualTo(.36f).Within(1e-6f));
            Assert.That(values[0].r, Is.EqualTo(Mathf.GammaToLinearSpace(.45f)).Within(1e-6f));
            Assert.That(values[1].r, Is.EqualTo(.45f).Within(1e-6f));
            Assert.That(values[2].r, Is.EqualTo(Mathf.GammaToLinearSpace(.45f)).Within(1e-6f));
            Assert.That(values[3].r, Is.EqualTo(poi ? .47f : Mathf.GammaToLinearSpace(.47f)).Within(1e-6f));
            Assert.That(MergeUseCapture.StaticSurface(Slots()[0]), Is.True);
            Assert.That(AtlasUseCapture.SupportsParameters(m), Is.True);
            var captured = Capture(0, true).Values.ToDictionary(v => v.Field.Name);
            for (int i = 0; i < 3; i++)
                for (int channel = 0; channel < 4; channel++)
                    Assert.That(captured[names[i]].Value[channel], Is.EqualTo(values[i][channel]).Within(1e-6f), names[i]);
            Assert.That(captured["_Metallic"].Value.x, Is.EqualTo(values[3].r).Within(1e-6f));
            Assert.That(captured["_Reflectance"].Value.x, Is.EqualTo(values[3].g).Within(1e-6f));
        }
    }
}
