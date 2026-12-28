using System.Linq;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class PoiyomiOutlineMergeTests : SurfaceFixture
    {
        private void Shells(int active)
        {
            Pair(true, true);
            Consent("\"_atlasingEnabled\":false,\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var shape = sphere.GetComponent<MeshFilter>().sharedMesh;
            var points = shape.vertices;
            var indices = shape.triangles;
            Object.DestroyImmediate(sphere);
            mesh.Clear();
            mesh.vertices = new[] { .245f, .755f }.SelectMany(x => points.Select(p => p * .39f + new Vector3(x, .5f, 0))).ToArray();
            mesh.normals = shape.normals.Concat(shape.normals).ToArray();
            mesh.tangents = shape.tangents.Concat(shape.tangents).ToArray();
            mesh.uv = shape.uv.Concat(shape.uv).ToArray();
            mesh.subMeshCount = 2;
            mesh.SetTriangles(indices, 0);
            mesh.SetTriangles(indices.Select(i => i + points.Length).ToArray(), 1);
            for (int i = 0; i < 2; ++i)
            {
                var m = originals[i];
                m.SetColor("_Color", Color.white);
                m.SetFloat("_EnableOutlines", i == active ? 1 : 0);
                m.SetFloat("_LineWidth", 8);
                m.SetColor("_LineColor", Color.red);
                m.SetFloat("_OutlineEmission", 1);
            }
        }

        private static void SetAlternateHull(Material material)
        {
            material.SetFloat("_OutlineZTest", 2);
            material.SetFloat("_OutlineBlendOpAlpha", 0);
            material.SetFloat("_OutlineDstBlendAlpha", 10);
        }

        private void AssertHull(Material output, bool alternate)
        {
            foreach (var m in originals.Append(output))
            {
                Assert.That(m.GetFloat("_OutlineZTest"), Is.EqualTo(alternate ? 2 : 4));
                Assert.That(m.GetFloat("_OutlineBlendOpAlpha"), Is.EqualTo(alternate ? 0 : 4));
                Assert.That(m.GetFloat("_OutlineDstBlendAlpha"), Is.EqualTo(alternate ? 10 : 0));
            }
        }

        [TestCase("fallback", "fallback"), TestCase("disabled", "pass is disabled")]
        [TestCase("stencil", "_OutlineStencilPassOp"), TestCase("opaque", "forced opacity")]
        [TestCase("mode", "opaque mode"), TestCase("coverage", "alpha to coverage"), TestCase("bss", "BSS")]
        [TestCase("block", "dynamic inputs")]
        [TestCase("fallback", "fallback", true), TestCase("disabled", "pass is disabled", true)]
        [TestCase("stencil", "_OutlineStencilPassOp", true), TestCase("block", "dynamic inputs", true)]
        [TestCase("animated", "dynamic inputs", true)]
        public void OutlineRefusalsIdentifyTheActualFailedCheckInPreviewAndBuild(string change, string reason,
            bool alternate = false)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(1);
            if (alternate) foreach (var source in originals) SetAlternateHull(source);
            Consent("\"_mergePoiyomiOutlines\":true");
            var m = originals[1];
            Assert.That(PoiyomiOutline.Admits(m), Is.True);
            switch (change)
            {
                case "fallback": m.SetOverrideTag("VRCFallback", "toonstandard"); break;
                case "disabled": m.SetShaderPassEnabled("Outline", false); break;
                case "stencil": m.SetFloat("_OutlineStencilPassOp", 2); break;
                case "opaque": m.SetFloat("_AlphaForceOpaque", 0); break;
                case "mode": m.SetFloat("_Mode", 1); break;
                case "coverage": m.SetFloat(PoiyomiProperties.AlphaToCoverage, 1); break;
                case "bss": m.SetFloat("_BSSEnabled", 1); break;
                case "animated":
                    var clip = scope.Track(new AnimationClip());
                    AnimationUtility.SetEditorCurve(clip,
                        EditorCurveBinding.FloatCurve("body", typeof(MeshRenderer), "material._LineWidth"),
                        AnimationCurve.Constant(0, 1, 9));
                    var controller = scope.Track(new UnityEditor.Animations.AnimatorController());
                    controller.AddLayer("Base");
                    scope.Track(controller.layers[0].stateMachine).AddState("Outline").motion = clip;
                    root.AddComponent<Animator>().runtimeAnimatorController = controller;
                    break;
                case "block":
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_LineWidth", 9);
                    renderer.SetPropertyBlock(block, 1);
                    break;
            }
            AssertRejected(m, reason);
        }

        private void AssertRejected(Material m, string reason)
        {
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.Zero);
            var refusal = preview.Refusals.Single(r => r.Material == m);
            Assert.That(refusal.Refusal, Is.EqualTo(Alrauna.Amuse.Editor.Core.Merge.MergeUseRefusal.NoMergeModel));
            Assert.That(refusal.Detail, Does.Contain(reason));
            var state = Build();
            Assert.That(state.MergeUseRefusals.Single(r => r.Material == m).Detail, Is.EqualTo(refusal.Detail));
            Assert.That(state.MergeGroups, Is.Empty);
            Assert.That(renderer.GetComponent<MeshFilter>().sharedMesh, Is.SameAs(mesh));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
        }

        [Test]
        public void InvalidUnusedHullControlsDoNotBlockThePlainStockPair()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(0);
            Consent("\"_mergePoiyomiOutlines\":true");
            originals[1].SetFloat("_OutlineCull", 2);
            Assert.That(PoiyomiOutline.Admits(originals[1]), Is.False);
            mesh.subMeshCount = 3;
            mesh.SetTriangles(mesh.GetTriangles(1), 2);
            renderer.sharedMaterials = new[] { originals[0], originals[1], scope.Track(new Material(originals[1])) };
            Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).DirectSlots, Is.EqualTo(1));
            Assert.That(Build().MergeGroups.Single().DirectSlotReduction, Is.EqualTo(1));
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
        }

        // --- Falsifier 1: enabling the outline on the representative must not draw the plain hull. ---
        [TestCase(0), TestCase(1)]
        public void OnlyTheAuthoredPartDrawsAnOutline(int active) => CheckPart(active, false);

        // --- Falsifier 2: the generated hull must preserve Less and the separate alpha blend. ---
        [TestCase(0), TestCase(1)]
        public void AlternateHullPreservesTheAuthoredPartAndDepth(int active) => CheckPart(active, true);

        private void CheckPart(int active, bool alternate)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(active);
            if (alternate) foreach (var m in originals) SetAlternateHull(m);
            var plain = originals[1 - active];
            CompareViews(originals, mesh, new[] { plain, plain }, false, swapped: true);
            Assert.That(PoiyomiStockMerge.Admits(originals[active], System.Array.Empty<string>(), System.Array.Empty<string>()), Is.False);
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            Consent("\"_mergePoiyomiOutlines\":true");
            var preview = MergePreview.Compute(settings, target);
            Assert.That(PoiyomiOutline.Refusal(originals[active], System.Array.Empty<string>(), System.Array.Empty<string>()), Is.Null);
            Assert.That(MappedOffers(false).ParameterOffers.Values.Any(o => o.Program.MixedOutline), Is.True);
            Assert.That(preview.DirectSlots, Is.EqualTo(1));
            Assert.That(preview.ParameterLines.Single(), Does.Contain("outline"));
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(state.MappedParameterBytes, Is.Zero);
            var result = renderer.sharedMaterial;
            AssertHull(result, alternate);
            Assert.That(result.GetFloat("_EnableOutlines"), Is.EqualTo(1));
            Assert.That(result.GetFloat("_AmuseOutline" + active), Is.EqualTo(1));
            Assert.That(result.GetFloat("_AmuseOutline" + (1 - active)), Is.Zero);
            CompareShells(result);
        }

        private UnityEngine.Rendering.CommandBuffer Sentinel()
        {
            var shader = scope.Track(ShaderUtil.CreateShaderAsset(@"Shader ""Hidden/AMUSE/Test/HullProbe"" {
                SubShader {
                    Cull Off ZWrite Off
                    CGINCLUDE
                    #include ""UnityCG.cginc""
                    float4 probe(float4 v : POSITION) : SV_POSITION { return UnityObjectToClipPos(v); }
                    float4 depth() : SV_Target { return float4(0,1,0,1); }
                    float4 stencil() : SV_Target { return float4(0,0,1,1); }
                    ENDCG
                    Pass {
                        ZTest LEqual
                        CGPROGRAM
                        #pragma vertex probe
                        #pragma fragment depth
                        ENDCG
                    }
                    Pass {
                        ZTest Always
                        Stencil { Ref 0 Comp NotEqual Pass Keep }
                        CGPROGRAM
                        #pragma vertex probe
                        #pragma fragment stencil
                        ENDCG
                    }
                }
            }", false));
            var probe = scope.Track(new Material(shader));
            var quad = scope.Track(new Mesh { vertices = new[] { new Vector3(-4,-4,1), new Vector3(-4,4,1),
                new Vector3(4,4,1), new Vector3(4,-4,1) }, triangles = new[] { 0,1,2,0,2,3 } });
            var commands = new UnityEngine.Rendering.CommandBuffer();
            commands.DrawMesh(quad, Matrix4x4.identity, probe, 0, 0);
            commands.DrawMesh(quad, Matrix4x4.identity, probe, 0, 1);
            return commands;
        }

        // --- Falsifier 3: the three differences are a tuple, not independent allowances. ---
        [TestCase(2, 4, 0, "_OutlineBlendOpAlpha"), TestCase(4, 0, 0, "_OutlineBlendOpAlpha")]
        [TestCase(4, 4, 10, "_OutlineDstBlendAlpha"), TestCase(2, 0, 0, "_OutlineDstBlendAlpha")]
        [TestCase(2, 4, 10, "_OutlineBlendOpAlpha"), TestCase(4, 0, 10, "_OutlineBlendOpAlpha")]
        [TestCase(3, 0, 10, "_OutlineZTest"), TestCase(2, 1, 10, "_OutlineBlendOpAlpha")]
        [TestCase(2, 0, 1, "_OutlineDstBlendAlpha"), TestCase(2, 0, float.NaN, "_OutlineDstBlendAlpha")]
        public void PartialOrUnknownHullStatesStayRefused(float depth, float op, float dst, string failed)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(1);
            Consent("\"_mergePoiyomiOutlines\":true");
            foreach (var source in originals) SetAlternateHull(source);
            var m = originals[1];
            Assert.That(PoiyomiOutline.Admits(m), Is.True);
            m.SetFloat("_OutlineZTest", depth);
            m.SetFloat("_OutlineBlendOpAlpha", op);
            m.SetFloat("_OutlineDstBlendAlpha", dst);
            AssertRejected(m, "Unsupported outline state: " + failed);
        }

        // --- Falsifier 4: two valid render states cannot share one stock or generated pass. ---
        [TestCase(0, true), TestCase(1, true), TestCase(0, false), TestCase(1, false)]
        public void DifferentHullStatesNeverShareAnOffer(int alternate, bool bothEnabled)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(alternate);
            SetAlternateHull(originals[alternate]);
            if (bothEnabled) originals[1 - alternate].SetFloat("_EnableOutlines", 1);
            Consent("\"_mergePoiyomiOutlines\":true");
            foreach (var source in originals) Assert.That(PoiyomiOutline.Admits(source), Is.True);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
            Assert.That(MergePreview.Compute(settings, BuildTarget.StandaloneWindows64).DirectSlots, Is.Zero);
            Assert.That(Build().MergeGroups, Is.Empty);
            Assert.That(renderer.sharedMaterials, Is.EqualTo(originals));
        }

        [TestCase(true, false), TestCase(false, false), TestCase(true, true)]
        public void MatchingShellsKeepTheStockShaderWithoutGeneratedWork(bool enabled, bool alternate)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(0);
            if (alternate) foreach (var source in originals) SetAlternateHull(source);
            foreach (var m in originals) m.SetFloat("_EnableOutlines", enabled ? 1 : 0);
            Consent("\"_mergePoiyomiOutlines\":true,\"_generateMergeShaders\":false");
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(renderer.sharedMaterial.shader, Is.SameAs(originals[0].shader));
            Assert.That(renderer.sharedMaterial.GetFloat("_EnableOutlines"), Is.EqualTo(enabled ? 1 : 0));
            Assert.That(state.MappedParameterBytes, Is.Zero);
            if (enabled) Assert.That(state.MergeGroups.Single().OrderReview, Does.Contain("outline"));
            AssertHull(renderer.sharedMaterial, alternate);
            if (alternate) CompareShells(renderer.sharedMaterial);
        }

        [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
        public void AnExactMaskPagePreservesTheSilhouetteWithAndWithoutATable(bool settingsTable, bool alternate)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Shells(1);
            if (alternate) foreach (var source in originals) SetAlternateHull(source);
            // The built-in UV seam extends outside the unit square. Keep a 64-texel border and
            // protect through mip 6, where the checker reaches a constant tail at grazing angles.
            mesh.uv = mesh.uv.Select(uv => uv * .46f + new Vector2(.27f, .27f)).ToArray();
            originals[1].SetTexture("_MainTex", Image("other"));
            for (int i = 0; i < 2; ++i) originals[i].SetTexture("_OutlineMask", Image("mask" + i, linear: true));
            Consent("\"_protectedMipLevelCount\":7,\"_atlasingEnabled\":true,\"_mergePoiyomiOutlines\":true");
            if (settingsTable)
            {
                Lighting(true, 1, true);
                originals[1].SetFloat("_ShadowStrength", .25f);
                Consent("\"_parameterMemoryMegabytes\":1,\"_mapShaderSettings\":true");
            }
            var stock = Analyze();
            foreach (var slot in stock.Outcomes)
                Assert.That(slot.Use, Is.Not.Null, slot.Refusal + ": " + slot.Detail);
            var result = MappedOffers(true);
            Assert.That(result.ParameterOffers.Values.Any(o => o.Program.MixedOutline && !o.Widen), Is.True, string.Join(",", result.Parameters.Refusals.Values));
            var state = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            Assert.That(state.AtlasPageCount, Is.EqualTo(1));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(settingsTable ? 8 : 0));
            Assert.That(renderer.sharedMaterial.GetTexture("_OutlineMask"), Is.Not.SameAs(originals[0].GetTexture("_OutlineMask")));
            AssertHull(renderer.sharedMaterial, alternate);
            CompareShells(renderer.sharedMaterial);
        }

        private void CompareShells(Material material)
        {
            var after = renderer.GetComponent<MeshFilter>().sharedMesh;
            renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
            CompareViews(originals, after, new[] { material }, false);
            // Draw behind the shells. Green exposes unexpected depth and blue exposes nonzero stencil.
            using var sentinel = Sentinel();
            renderer.GetComponent<MeshFilter>().sharedMesh = mesh;
            CompareViews(originals, after, new[] { material }, false, sentinel: sentinel);
        }

        [Test]
        public void RenderAndPolicyChangesCannotBeHiddenByThePartBit()
        {
            Shells(1);
            Consent("\"_mergePoiyomiOutlines\":true");
            Assert.That(MappedOffers(false).ParameterOffers, Is.Not.Empty);
            Assert.That(MappedOffers(false, true).ParameterOffers, Is.Empty);
            var m = originals[1];
            foreach (string name in new[] { "_RenderingEarlyZEnabled", "_OutlineStencilPassOp", "_OutlineStencilFrontFailOp",
                "_OutlineStencilBackZFailOp", "_OutlineCull", "_OutlineZWrite", "_OutlineZTest", "_OutlineBlendOp",
                "_EnableOutlinesRenderFeature", "_ShaderOptimizerEnabled", "_LineWidth" })
            {
                var value = m.GetFloat(name);
                m.SetFloat(name, value + 1);
                Assert.That(MappedOffers(false).ParameterOffers, Is.Empty, name);
                m.SetFloat(name, value);
            }
            m.SetShaderPassEnabled("ForwardBase", false);
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
            m.SetShaderPassEnabled("ForwardBase", true);
            Consent("\"_normalizationQuality\":0");
            Assert.That(MappedOffers(false).ParameterOffers, Is.Empty);
        }
    }
}
