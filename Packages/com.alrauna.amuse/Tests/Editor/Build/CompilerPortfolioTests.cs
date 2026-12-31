using System.Linq;
using Alrauna.Amuse.Runtime;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerPortfolioTests : JoinFixture
    {
        private AmuseAvatarCompiler Compiler(string budget = "{}")
        {
            Object.DestroyImmediate(settings);
            var compiler = root.AddComponent<AmuseAvatarCompiler>();
            JsonUtility.FromJsonOverwrite(budget, compiler);
            return compiler;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ShaderIndependentStorageSharingPreservesEverySurface(bool differentShape)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(false);
            var parts = SeparateParts(false);
            var first = parts[0].GetComponent<MeshFilter>().sharedMesh;
            var second = parts[1].GetComponent<MeshFilter>().sharedMesh;
            Assert.That(first, Is.Not.SameAs(second));
            if (differentShape) second.AddBlendShapeFrame("Shape",100,new Vector3[4],null,null);
            Compiler();
            Build();
            Assert.That(parts[1].GetComponent<MeshFilter>().sharedMesh == first, Is.EqualTo(!differentShape));
            Assert.That(parts[0].sharedMaterial, Is.SameAs(originals[0]));
            Assert.That(parts[1].sharedMaterial, Is.SameAs(originals[1]));
        }
        [TestCase(true)]
        [TestCase(false)]
        public void OnlyDisjointOpaqueDrawsMayCrossAnInterveningSlot(bool separated)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(false);
            // The base lilToon row also has a ForwardAdd pass. Only compare single-color-pass draws here.
            foreach (var material in originals) material.SetShaderPassEnabled("ForwardAdd",false);
            originals[0].SetColor("_Color",Color.white);
            renderer.sharedMaterials = new[] { originals[0],originals[1],originals[0] };
            mesh.vertices = Enumerable.Range(0,9).Select(i => new Vector3((separated ? i/3*3 : 0) + (i%3 == 2 ? 1 : 0), i%3 == 1 ? 1 : 0, 0)).ToArray();
            mesh.uv = mesh.vertices.Select(v => new Vector2(v.x,v.y)).ToArray();
            mesh.subMeshCount = 3;
            for (int i = 0; i < 3; i++) mesh.SetTriangles(new[]{ i*3,i*3+1,i*3+2 },i);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            Compiler();
            Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(separated ? 2 : 3));
            Assert.That(mesh.subMeshCount, Is.EqualTo(3));
        }

        [TestCase(false, true)]
        [TestCase(true, true)]
        [TestCase(false, false)]
        public void GeneratedSettingsNeedAnExplicitResourceAllowance(bool poi, bool allow)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi);
            var source = originals[0].shader;
            Compiler(allow ? "{\"_extraMeshKiB\":64,\"_extraTextureKiB\":64,\"_extraShaderReads\":16,\"_extraPassVertices\":100,\"_useSlotTarget\":true,\"_maximumSlots\":1}" : "{}");
            var output = Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(allow ? 1 : 2));
            if (!allow) return;
            Assert.That(renderer.sharedMaterial.shader, Is.Not.EqualTo(source));
            Assert.That(renderer.sharedMaterial.GetTexture(ParameterProgram.Table), Is.Not.Null);
            Assert.That(renderer.sharedMaterial.passCount, Is.EqualTo(originals[0].passCount));
            Assert.That(renderer.sharedMaterial.GetTag("VRCFallback",false), Is.EqualTo("Standard"));
            Assert.That(output.GeneratedPages, Is.Not.Null);
        }

        [Test]
        public void FewerRenderersCanWinWithoutReducingSlots()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            originals[1].SetColor("_Color", Color.green);
            Compiler("{\"_priority\":1,\"_extraMeshKiB\":1}");
            Build();
            Assert.That(root.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(1));
            Assert.That(parts[0].sharedMaterials, Is.EqualTo(originals));
            Assert.That(root.transform.Find("Part1"), Is.Not.Null);
        }

        [TestCase(false), TestCase(true)]
        public void IndependentSliderCurvesSurviveACompilerJoin(bool packed)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            if (packed)
            {
                originals[1].mainTexture = Image("separate");
                for (int i = 0; i < 2; i++)
                {
                    originals[i].SetFloat("_UseBacklight",1);
                    originals[i].SetColor("_BacklightColor",new Color(i == 0 ? .1f : .8f,.5f,.2f,1));
                }
            }
            var clip = scope.Track(new AnimationClip { name = "Cycle" });
            for (int i = 0; i < 2; i++)
            {
                originals[i].SetFloat("_UseShadow",1);
                originals[i].SetFloat("_ShadowMaskType",0);
                originals[i].SetFloat("_ShadowStrength", i == 0 ? .3f : .6f);
                clip.SetCurve(parts[i].name,typeof(MeshRenderer),"material._ShadowStrength",
                    i == 0 ? AnimationCurve.Linear(0,.1f,1,.9f) : AnimationCurve.Linear(0,.8f,1,.2f));
            }
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root,"Moving",clip));
            try
            {
                Compiler("{\"_extraMeshKiB\":256,\"_extraTextureKiB\":4096,\"_extraShaderReads\":8,\"_useSlotTarget\":true,\"_maximumSlots\":1}");
                var state = Build();
                if (packed)
                {
                    Assert.That(state.AtlasPageCount, Is.Positive);
                    Assert.That(state.MappedParameterBytes, Is.Positive);
                }
                Assert.That(root.GetComponentsInChildren<MeshRenderer>(), Has.Length.EqualTo(1));
                var changed = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                Assert.That(changed, Is.Not.SameAs(clip));
                var bindings = AnimationUtility.GetCurveBindings(changed);
                for (int i = 0; i < 2; i++)
                {
                    var binding = bindings.Single(b => b.propertyName == "material._AmuseDrive" + i);
                    var curve = AnimationUtility.GetEditorCurve(changed,binding);
                    foreach (float t in new[] { 0f,.25f,.5f,.75f,1f })
                        Assert.That(curve.Evaluate(t), Is.EqualTo(i == 0 ? .1f + .8f*t : .8f - .6f*t).Within(.0001f));
                }
                Assert.That(AnimationUtility.GetCurveBindings(clip).Select(b => b.path).Distinct().Count(), Is.EqualTo(2));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root,controller); }
        }

        [Test]
        public void CompilerSwapsReturnToTheFirstCompositeWithoutEditingTheSource()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false);
            var other = scope.Track(new Material(originals[1]));
            other.SetFloat("_ShadowStrength", .4f);
            var clip = scope.Track(new AnimationClip { name = "Tuple" });
            for (int i = 0; i < 2; i++) AnimationUtility.SetObjectReferenceCurve(clip,
                EditorCurveBinding.PPtrCurve("body", typeof(MeshRenderer), "m_Materials.Array.data[" + i + "]"),
                new[] { new ObjectReferenceKeyframe { time = 0, value = originals[i] },
                    new ObjectReferenceKeyframe { time = .5f, value = i == 0 ? originals[0] : other },
                    new ObjectReferenceKeyframe { time = 1, value = originals[i] } });
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Swap", clip));
            try
            {
                Compiler("{\"_extraMeshKiB\":128,\"_extraTextureKiB\":128,\"_extraShaderReads\":8,\"_useSlotTarget\":true,\"_maximumSlots\":1}");
                var state = Build();
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
                var changed = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                var destination = AnimationUtility.GetObjectReferenceCurveBindings(changed).Single();
                var keys = AnimationUtility.GetObjectReferenceCurve(changed, destination);
                Assert.That(keys.Select(k => k.time), Is.EqualTo(new[] { 0f, .5f, 1f }));
                Assert.That(keys[0].value, Is.SameAs(renderer.sharedMaterial));
                Assert.That(keys[1].value, Is.Not.SameAs(keys[0].value));
                Assert.That(keys[2].value, Is.SameAs(keys[0].value));
                // Three exact float4 rows: the middle value cannot be represented by normalized bytes.
                Assert.That(state.MappedParameterBytes, Is.EqualTo(48));
                Assert.That(renderer.sharedMaterial.GetTexture(ParameterProgram.Table).graphicsFormat,
                    Is.EqualTo(UnityEngine.Experimental.Rendering.GraphicsFormat.R32G32B32A32_SFloat));
                Assert.That(AnimationUtility.GetObjectReferenceCurveBindings(clip).Length, Is.EqualTo(2));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NeutralLayerRemovalRetainsUnrelatedControlsAndHasToSaveActualWork(bool driven)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Pair(false);
            var material = originals[0];
            var neutral = scope.Track(new Texture2D(4,4,TextureFormat.RGBA32,true,true));
            neutral.SetPixels(Enumerable.Repeat(Color.clear,16).ToArray());
            neutral.Apply(true);
            material.SetFloat("_UseMain2ndTex",1);
            material.SetTexture("_Main2ndTex",neutral);
            var clip = scope.Track(new AnimationClip());
            clip.SetCurve(renderer.name,typeof(MeshRenderer), driven ? "material._UseMain2ndTex" : "material._BacklightColor.r", AnimationCurve.Linear(0,0,1,1));
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root,"Static",clip));
            try
            {
                Compiler("{\"_priority\":2}");
                Build();
                Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(2));
                Assert.That(renderer.sharedMaterials[0].GetFloat("_UseMain2ndTex"),Is.EqualTo(driven ? 1 : 0));
                Assert.That(material.GetFloat("_UseMain2ndTex"),Is.EqualTo(1));
                Assert.That(AnimationUtility.GetCurveBindings(clip),Has.Length.EqualTo(1));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root,controller); }
        }

    }
}
