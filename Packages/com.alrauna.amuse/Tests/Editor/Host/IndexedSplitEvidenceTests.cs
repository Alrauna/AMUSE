using System;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Tests.Editor.Shared;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class IndexedSplitEvidenceTests
    {
        // An independent GPU oracle. Expose the uniforms directly, without
        // the lighting, tone mapping or half precision of a vendor pass.
        private const string Probe = @"Shader ""Hidden/AMUSE/IndexedReadProbe""
{
    Properties
    {
        [Gamma] _ClothMetallic (""Gamma range"", Range(0,1)) = 0
        _Color (""Plain color"", Color) = (1,1,1,1)
        [HDR] _EmissionColor (""HDR color"", Color) = (1,1,1,1)
        [HDR][Gamma] _RimColor (""HDR gamma color"", Color) = (1,1,1,1)
        _MainTex (""Texture"", 2D) = ""white"" {}
        _Probe (""Output"", Float) = 0
    }
    SubShader { Pass {
        ZTest Always Cull Off ZWrite Off
        CGPROGRAM
        #pragma vertex vert
        #pragma fragment frag
        float _ClothMetallic, _Probe;
        float4 _MainTex_ST;
        float4 _Color, _EmissionColor, _RimColor;
        float4 vert(float4 position : POSITION) : SV_POSITION { return float4(position.xy,0.5,1); }
        float4 frag() : SV_Target
        {
            if (_Probe == 1) return _MainTex_ST;
            if (_Probe == 2) return _EmissionColor;
            return float4(_ClothMetallic, _Color.r, _EmissionColor.r, _RimColor.r);
        }
        ENDCG
    } }
}";

        private readonly TestTransientScope scope = new TestTransientScope(null);
        private Material material;
        private Mesh mesh;
        private MeshRenderer renderer;
        private bool oldAsync;

        [SetUp]
        public void SetUp()
        {
            oldAsync = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            Assert.That(QualitySettings.activeColorSpace, Is.EqualTo(ColorSpace.Linear));
            material = scope.Track(new Material(scope.Track(ShaderUtil.CreateShaderAsset(Probe))));
            mesh = scope.Track(new Mesh());
            mesh.vertices = new[] { new Vector3(-1, -1), new Vector3(-1, 3), new Vector3(3, -1) };
            mesh.triangles = new[] { 0, 1, 2 };
            renderer = scope.Track(new GameObject()).AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        [TearDown]
        public void TearDown()
        {
            ShaderUtil.allowAsyncCompilation = oldAsync;
            scope.TearDown();
        }

        private Vector4 Render(MaterialPropertyBlock block)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(4, 4, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                using var cmd = new CommandBuffer();
                cmd.SetRenderTarget(target);
                cmd.ClearRenderTarget(false, true, Color.magenta);
                cmd.DrawMesh(mesh, Matrix4x4.identity, material, 0, 0, block);
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = target;
                var pixels = scope.Track(new Texture2D(1, 1, TextureFormat.RGBAFloat, false, true));
                pixels.ReadPixels(new Rect(0, 0, 1, 1), 0, 0);
                return pixels.GetPixel(0, 0);
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private bool Equivalent(MaterialPropertyBlock indexed, params AnimationClip[] clips)
        {
            renderer.SetPropertyBlock(indexed, 0);
            var observed = clips.Select(clip => LiveAnimationObservation.ObserveClip(clip, false, false));
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(false, false, Array.Empty<string>(), Array.Empty<string>(),
                    Array.Empty<string>(), Array.Empty<string>(), Array.Empty<TexturePropertyEvidenceRequest>()),
                observed.Select(item => new CapturedClipEvidence(item.Name, false, false,
                    item.Floats.Select(binding => new CapturedFloatBinding(binding.Path, binding.TypeName,
                        binding.PropertyName, binding.IsFiniteExact, binding.Values.ToArray())).ToArray(),
                    Array.Empty<CapturedObjectBinding>())).ToArray(),
                Array.Empty<CapturedAlphaMaterial>(), Array.Empty<int>(), false);
            return IndexedSplitEvidence.Capture(renderer, 0, new[] { material }, evidence,
                string.Empty, typeof(MeshRenderer).FullName, (_, _) => false).Equivalent;
        }

        private AnimationClip Clip(string name, string components, Vector4 values)
        {
            var clip = scope.Track(new AnimationClip());
            if (components.Length == 0)
                clip.SetCurve("", typeof(MeshRenderer), "material." + name, AnimationCurve.Constant(0f, 1f, values.x));
            foreach (var c in components)
            {
                var index = "xyzwrgba".IndexOf(c) % 4;
                clip.SetCurve("", typeof(MeshRenderer), "material." + name + "." + c,
                    AnimationCurve.Constant(0f, 1f, values[index]));
            }
            return clip;
        }

        private Vector4 Sample(AnimationClip clip)
        {
            clip.SampleAnimation(renderer.gameObject, 0f);
            var wide = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(wide);
            Assert.That(wide.isEmpty, Is.False);
            return Render(wide);
        }

        // --- Falsifier 71: equal API getters, different linear-space uniforms. ---
        [TestCase("_ClothMetallic", 0, "float", false)]
        [TestCase("_ClothMetallic", 0, "linear", true)]
        [TestCase("_Color", 1, "color", true)]
        [TestCase("_Color", 1, "vector", false)]
        [TestCase("_EmissionColor", 2, "color", false)]
        [TestCase("_EmissionColor", 2, "vector", true)]
        [TestCase("_RimColor", 3, "color", true)]
        [TestCase("_RimColor", 3, "vector", false)]
        [TestCase("_ClothMetallic", 0, "animation", false)]
        [TestCase("_Color", 1, "animation", true)]
        [TestCase("_EmissionColor", 2, "animation", false)]
        [TestCase("_RimColor", 3, "animation", true)]
        public void TheSplitDecisionMatchesShaderReads(string name, int channel, string store, bool same)
        {
            const float half = 0.5f;
            var value = Vector4.one * half;
            if (channel == 0) material.SetFloat(name, half);
            else material.SetColor(name, value);
            var indexed = new MaterialPropertyBlock();
            indexed.SetFloat("_Unrelated", 1f);
            if (store == "color") indexed.SetColor(name, value);
            if (store == "vector") indexed.SetVector(name, value);
            if (store == "float" || store == "linear")
                indexed.SetFloat(name, store == "float" ? half : Mathf.GammaToLinearSpace(half));
            var animated = store == "animation";
            var clip = animated ? Clip(name, channel == 0 ? "" : "rgba", value) : null;
            var decision = animated ? Equivalent(indexed, clip) : Equivalent(indexed);
            var before = Render(indexed)[channel];
            var after = (animated ? Sample(clip) : Render(null))[channel];
            Assert.That(Render(null)[channel], Is.EqualTo(channel == 2 ? half : Mathf.GammaToLinearSpace(half)));
            Assert.That(before == after, Is.EqualTo(same), $"GPU: {before:R} vs {after:R}");
            Assert.That(decision, Is.EqualTo(same), $"GPU: {before:R} vs {after:R}");
        }

        [Test]
        public void ClampedMaterialGettersDoNotHideNegativeGammaInputs()
        {
            material.SetFloat("_ClothMetallic", -0.1f);
            var indexed = new MaterialPropertyBlock();
            indexed.SetFloat("_ClothMetallic", 0f);
            Assert.That(Render(null).x, Is.LessThan(0f));
            Assert.That(Render(indexed).x, Is.Zero);
            Assert.That(Equivalent(indexed), Is.False);
        }

        // --- Falsifier 72: an exact texture companion is not a renamed texture.
        // A sparse curve populates an entire wide vector, not just one lane. ---
        [TestCase("x", false, false)]
        [TestCase("x", true, true)]
        [TestCase("xy", false, true)]
        [TestCase("xyzw", false, true)]
        public void OnlyActualIdentityTransformsSurviveTheSplit(string components, bool wide, bool same)
        {
            material.SetFloat("_Probe", 1f);
            var identity = new Vector4(1f, 1f, 0f, 0f);
            var indexed = new MaterialPropertyBlock();
            indexed.SetFloat("_Unrelated", 1f);
            if (wide)
            {
                var initial = new MaterialPropertyBlock();
                initial.SetVector("_MainTex_ST", identity);
                renderer.SetPropertyBlock(initial);
            }
            var clip = Clip("_MainTex_ST", components, identity);
            var decision = Equivalent(indexed, clip);
            Assert.That(Render(indexed), Is.EqualTo(identity));
            Assert.That(Sample(clip), Is.EqualTo(same ? identity : new Vector4(1f, 0f, 0f, 0f)));
            Assert.That(decision, Is.EqualTo(same));
        }

        [Test]
        public void SeparateClipsAndUnknownRenamesNeverProveOneCompleteTransform()
        {
            var indexed = new MaterialPropertyBlock();
            indexed.SetFloat("_Unrelated", 1f);
            var identity = new Vector4(1f, 1f, 0f, 0f);
            Assert.That(Equivalent(indexed, Clip("_MainTex_ST", "x", identity),
                Clip("_MainTex_ST", "y", identity)), Is.False);
            Assert.That(Equivalent(indexed, Clip("_MainTex_ST", "xy", identity * 2f)), Is.False);
            Assert.That(Equivalent(indexed, Clip("_MainTex_ST_Renamed", "xy", identity)), Is.False);
        }

        [Test]
        public void APartialColorCurveDoesNotRetainTheUnboundChannels()
        {
            material.SetFloat("_Probe", 2f);
            material.SetColor("_EmissionColor", Color.white);
            var indexed = new MaterialPropertyBlock();
            indexed.SetFloat("_Unrelated", 1f);
            var clip = Clip("_EmissionColor", "r", Vector4.one);
            var decision = Equivalent(indexed, clip);
            Assert.That(Render(indexed), Is.EqualTo(Vector4.one));
            Assert.That(Sample(clip), Is.EqualTo(new Vector4(1f, 0f, 0f, 0f)));
            Assert.That(decision, Is.False);
        }
    }
}
