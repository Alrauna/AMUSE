using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Editor.DryRun;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class RendererJoinEndToEndTests : JoinFixture
    {
        // --- Falsifier: a consumed prediction must not appear as an additional conditional saving. ---
        [TestCase(false), TestCase(true)]
        public void ACompletePredictionCanBeReplacedByOneDirectDraw(bool interleaved)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(true);
            if (interleaved)
            {
                var child = new GameObject("Line");
                child.transform.SetParent(root.transform);
                child.transform.SetSiblingIndex(1);
                child.AddComponent<LineRenderer>();
            }
            D4rkTestFixture.AddStandard(root);
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            var before = MergePreview.Compute(settings, target);
            Assert.That(before.DirectSlots, Is.Zero);
            Assert.That(before.ConditionalSlots, Is.EqualTo(1));
            Consent("\"_joinCompatibleRenderers\":true");
            var preview = MergePreview.Compute(settings, target);
            Assert.That(preview.DirectSlots, Is.EqualTo(1));
            Assert.That(preview.ConditionalSlots, Is.Zero);
            var state = Build();
            Assert.That(state.MergeGroups.Single().DirectSlotReduction, Is.EqualTo(1));
            Assert.That(state.MergeGroups.Single().ConditionalSlotReduction, Is.Zero);
            Assert.That(root.GetComponentsInChildren<SkinnedMeshRenderer>().Single().sharedMaterials.Length, Is.EqualTo(1));
        }

        [Test]
        public void PartialGroupsAndNewSurvivorPartnersCannotChangeThePrediction()
        {
            Siblings(true, 4);
            var facts = Evidence();
            var plan = new RendererJoinPlan(facts.Take(2));
            var capture = new D4rkCapture(D4rkPresence.PendingStandard, false, false, false, 0, new string[0],
                facts.Select(f => new D4rkRendererFacts(f.Index, f.Path, true, usesUv0Zw: f.Index >= 2)));
            Assert.That(D4rkMergeRule.Predict(capture).Count, Is.EqualTo(2));
            var empty = new System.Collections.Generic.HashSet<Renderer>();
            bool Preserved(D4rkCapture input, bool wide, bool split = false)
            {
                var groups = split ? new System.Collections.Generic.List<int[]> { new[] { 0 }, new[] { 1 } } :
                    new System.Collections.Generic.List<int[]> { new[] { 0, 1 } };
                var batch = new RendererBatch(0, plan, null, groups, new int[0], wide);
                return RendererJoinOffers.SamePrediction(input, new[] { batch }, parts, empty);
            }
            Assert.That(Preserved(capture, false), Is.True);
            Assert.That(Preserved(capture, true), Is.False);
            Assert.That(Preserved(capture, false, true), Is.False);
            Assert.That(ParameterOffers.SamePrediction(capture, parts,
                new System.Collections.Generic.HashSet<Renderer> { parts[0] }), Is.False);
            var partial = new D4rkCapture(D4rkPresence.PendingStandard, false, false, false, 0, new string[0],
                facts.Select(f => new D4rkRendererFacts(f.Index, f.Path, true, usesUv0Zw: f.Index == 3)));
            Assert.That(Preserved(partial, false), Is.False);
        }

        [Test]
        public void LateDownstreamChangesStopPublicationBeforeEitherSkinChanges()
        {
            Siblings(true);
            var optimizer = D4rkTestFixture.AddStandard(root);
            Consent("\"_joinCompatibleRenderers\":true");
            var state = new AmusePlatformFinishState { AnimatorBindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance };
            try
            {
                AtlasPass.Prepare(root, state, settings, new System.Collections.Generic.List<Object>(),
                    Alrauna.Amuse.Editor.Host.AtlasSourceImage.ReadResident, out _);
                Assert.That(state.PreparedBatches, Is.Not.Null);
                state.PreparedBatches.Validate(root, state);
                using var serialized = new SerializedObject(optimizer);
                serialized.FindProperty("settings.MergeStaticMeshesAsSkinned").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.Throws<System.InvalidOperationException>(() => state.PreparedBatches.Validate(root, state));
                Assert.That(parts.Select(r => r.sharedMaterial), Is.EqualTo(originals));
                Assert.That(parts.Cast<SkinnedMeshRenderer>().Select(r => r.sharedMesh), Is.EqualTo(sources));
            }
            finally { foreach (var item in state.AmuseOwnedObjects) if (item != null) Object.DestroyImmediate(item); }
        }

        [TestCase(false, false), TestCase(true, false), TestCase(false, true), TestCase(true, true)]
        public void ResidentImagesCanShareWhileTwoRealVisibilityCurvesStayIndependent(bool skin, bool table)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(skin);
            // Each part spans 128 texels in 43 pixels. The wide view samples mip 2.
            Consent("\"_protectedMipLevelCount\":3");
            Consent("\"_joinCompatibleRenderers\":true,\"_atlasingEnabled\":true,\"_consolidateTextureInputs\":true");
            originals[1].SetTexture("_MainTex", Image("other"));
            if (table) EnableRows();
            var parent = new GameObject("Accessory");
            parent.transform.SetParent(root.transform);
            parts[1].transform.SetParent(parent.transform);
            parts[0].enabled = false;
            parent.SetActive(false);
            var paths = parts.Select(r => AnimationUtility.CalculateTransformPath(r.transform, root.transform)).ToArray();
            var source = scope.Track(new AnimationClip { name = "Visibility" });
            source.SetCurve(paths[0], parts[0].GetType(), "m_Enabled", new AnimationCurve(
                new Keyframe(0, 0), new Keyframe(1, 1), new Keyframe(2, 0), new Keyframe(3, 1)));
            source.SetCurve(parent.name, typeof(GameObject), "m_IsActive", new AnimationCurve(
                new Keyframe(0, 0), new Keyframe(1, 0), new Keyframe(2, 1), new Keyframe(3, 1)));
            var expected = new Color32[4][];
            for (int t = 3; t >= 0; --t)
            {
                source.SampleAnimation(root, t);
                expected[t] = AtlasEndToEndTests.RenderQuad(parts[0], 1.5f);
                if (t > 0) Assert.That(expected[t].Any(pixel => pixel.a > 0), Is.True);
            }
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Switches", source));
            try
            {
                var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
                Assert.That(preview.DirectSlots, Is.Zero);
                var state = Build();
                Assert.That(state.AtlasPageCount, Is.EqualTo(1));
                Assert.That(state.MappedParameterBytes, Is.EqualTo(table ? 8 : 0));
                Assert.That(parts[0].sharedMaterial, Is.SameAs(parts[1].sharedMaterial));
                Assert.That(parts.Select(r => r.sharedMaterials.Length), Is.EqualTo(new[] { 1, 1 }));
                Assert.That(parts.Select(r => AnimationUtility.CalculateTransformPath(r.transform, root.transform)), Is.EqualTo(paths));
                Assert.That(parts[0].enabled || parent.activeSelf, Is.False);
                var clip = AlphaSeparationTestLifecycle.CommittedClips(root).Single();
                var output = parts[0].sharedMaterial;
                Assert.That(AnimationUtility.GetCurveBindings(clip), Is.EquivalentTo(AnimationUtility.GetCurveBindings(source)));
                for (int t = 0; t < 4; ++t)
                {
                    clip.SampleAnimation(root, t);
                    Assert.That(AtlasEndToEndTests.LargestChannelDifference(expected[t],
                        AtlasEndToEndTests.RenderQuad(parts[0], 1.5f)), Is.LessThanOrEqualTo(1), "visibility state " + t);
                    Assert.That(parts[0].enabled, Is.EqualTo((t & 1) != 0));
                    Assert.That(parts[1].gameObject.activeInHierarchy, Is.EqualTo((t & 2) != 0));
                    Assert.That(parts.Select(r => r.sharedMaterial), Is.All.SameAs(output));
                    foreach (var binding in AnimationUtility.GetCurveBindings(source))
                        Assert.That(AnimationUtility.GetEditorCurve(source, binding).Evaluate(t),
                            Is.EqualTo((t & (binding.propertyName == "m_Enabled" ? 1 : 2)) == 0 ? 0 : 1));
                }
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        [TestCase(false), TestCase(true)]
        public void ARealWriterOrSwapKeepsItsSlotWithoutBlockingAnIndependentPair(bool swap)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(false, 3);
            var split = SeparateParts(false);
            var clip = scope.Track(new AnimationClip());
            if (swap)
                AnimationUtility.SetObjectReferenceCurve(clip,
                    EditorCurveBinding.PPtrCurve("part0", typeof(MeshRenderer), "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0, value = scope.Track(new Material(originals[0])) } });
            else clip.SetCurve("part0", typeof(MeshRenderer), "material._ShadowStrength", AnimationCurve.Linear(0, 0, 1, 1));
            var controller = scope.Track(AlphaSeparationTestLifecycle.NewController(root, "Control", clip));
            try
            {
                Assert.That(Build().MappedParameterBytes, Is.EqualTo(8));
                Assert.That(split[0].sharedMaterial, Is.SameAs(originals[0]));
                Assert.That(split[1].sharedMaterial, Is.SameAs(split[2].sharedMaterial));
            }
            finally { AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller); }
        }

        private void EnableRows()
        {
            Consent("\"_mapShaderSettings\":true,\"_parameterMemoryMegabytes\":1,\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            for (int i = 0; i < 2; ++i)
            {
                originals[i].SetFloat("_UseShadow", 1);
                originals[i].SetFloat("_ShadowMaskType", 0);
                originals[i].SetFloat("_ShadowStrength", i == 0 ? .2f : .8f);
            }
        }

        [Test]
        public void ForcedOffRemainsIsolatedEvenWhenDisabledRowsCanShare()
        {
            Siblings(false);
            EnableRows();
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            parts[1].enabled = false;
            var key = MergePreview.InputKey(settings, target);
            Assert.That(MergePreview.Compute(settings, target).MappedParameterBytes, Is.EqualTo(8));
            parts[1].forceRenderingOff = true;
            Assert.That(MergePreview.InputKey(settings, target), Is.Not.EqualTo(key));
            Assert.That(MergePreview.Compute(settings, target).MappedParameterBytes, Is.Zero);
        }

        [TestCase(false), TestCase(true)]
        public void AHiddenPartCannotCoupleStreamingLifetimesEvenWithConversionPermission(bool stream)
        {
            Siblings(false);
            Consent("\"_atlasingEnabled\":true,\"_consolidateTextureInputs\":true,\"_allowStreamingLoss\":true");
            originals[1].SetTexture("_MainTex", Image("stream"));
            parts[1].enabled = false;
            if (stream) foreach (var material in originals)
            {
                var texture = (Texture2D)material.GetTexture("_MainTex");
                var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
                importer.streamingMipmaps = true;
                importer.SaveAndReimport();
                Assert.That(texture.streamingMipmaps, Is.True);
            }
            Assert.That(Analyze().AddedBytes > 0, Is.EqualTo(!stream));
        }

        // --- Falsifier 1: material sharing alone has not removed a single renderer draw. ---
        [TestCase(true, 2, false), TestCase(false, 2, false), TestCase(true, 3, true), TestCase(false, 3, true)]
        public void IndependentSiblingsReallyBecomeOneDraw(bool skin, int count, bool shared)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(skin, count, shared);
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            var objects = parts.Select(r => r.gameObject).ToArray();
            Consent("\"_joinCompatibleRenderers\":true");
            var preview = MergePreview.Compute(settings, target);
            Assert.That(Evidence().Select(f => f.Refusal), Is.All.EqualTo(Alrauna.Amuse.Editor.Core.Merge.RendererJoinRefusal.None));
            Assert.That(preview.DirectSlots, Is.EqualTo(count - 1));
            Assert.That(preview.ConditionalSlots, Is.Zero);
            Assert.That(root.GetComponentsInChildren<Renderer>(true), Is.EqualTo(parts));
            var state = Build();
            Assert.That(root.GetComponentsInChildren<Renderer>(true).Single(), Is.SameAs(parts[0]));
            Assert.That(objects.All(go => go != null && go.transform.parent == root.transform), Is.True);
            Assert.That(parts[0].sharedMaterials.Length, Is.EqualTo(1));
            var joined = skin ? ((SkinnedMeshRenderer)parts[0]).sharedMesh : parts[0].GetComponent<MeshFilter>().sharedMesh;
            Assert.That(joined.vertexCount, Is.EqualTo(4 * count));
            Assert.That(joined.subMeshCount, Is.EqualTo(1));
            Assert.That(joined.GetIndexCount(0), Is.EqualTo(6 * count));
            Assert.That(joined.vertices, Is.EqualTo(sources.SelectMany(m => m.vertices)));
            Assert.That(state.MergeGroups.Single().DirectSlotReduction, Is.EqualTo(count - 1));
            Assert.That(state.MergeGroups.Single().ConditionalSlotReduction, Is.Zero);
            Assert.That(state.MergeAddedBytes, Is.Positive.And.LessThanOrEqualTo(preview.MeshBytes));
            Assert.That(state.AtlasAddedBytes, Is.Zero);
            if (skin) Assert.That(((SkinnedMeshRenderer)parts[0]).bones, Is.EqualTo(bones));
            Debug.Log($"AMUSE join skin={skin} renderers={count}->1 slots={count}->1 bytes={state.MergeAddedBytes}");
        }

        [TestCase(false), TestCase(true)]
        public void DifferentImagesAndSettingsPublishOneDirectJoinedSurface(bool pages)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(true);
            Consent("\"_joinCompatibleRenderers\":true,\"_mapShaderSettings\":true,\"_parameterMemoryMegabytes\":1," +
                "\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            if (pages)
            {
                Consent("\"_atlasingEnabled\":true");
                originals[1].SetTexture("_MainTex", Image("different"));
            }
            for (int i = 0; i < 2; i++)
            {
                originals[i].SetFloat("_UseShadow", 1);
                originals[i].SetFloat("_ShadowMaskType", 0);
                originals[i].SetFloat("_ShadowStrength", i == 0 ? .2f : .8f);
            }
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.EqualTo(1));
            Assert.That(preview.MappedParameterBytes, Is.EqualTo(8));
            var input = (parts[1], 0, originals[1]);
            using (var pictures = MaterialAppearance.Capture(settings, BuildTarget.StandaloneWindows64, input))
            {
                Assert.That(pictures.Refusal, Is.Null);
                Assert.That(AtlasEndToEndTests.LargestChannelDifference(pictures.Before.GetPixels32(), pictures.After.GetPixels32()),
                    Is.LessThanOrEqualTo(1));
            }
            Assert.That(((SkinnedMeshRenderer)parts[1]).sharedMesh, Is.SameAs(sources[1]));
            var state = Build();
            Assert.That(root.GetComponentsInChildren<Renderer>().Length, Is.EqualTo(1));
            Assert.That(state.MergeGroups.Single().RemovedRenderers, Is.EqualTo(1));
            Assert.That(state.AtlasPageCount, Is.EqualTo(pages ? 1 : 0));
            Assert.That(state.MappedParameterBytes, Is.EqualTo(8));
            var mesh = ((SkinnedMeshRenderer)parts[0]).sharedMesh;
            Assert.That(mesh.GetIndexCount(0), Is.EqualTo(12));
            Assert.That(mesh.GetVertexAttributeDimension(UnityEngine.Rendering.VertexAttribute.TexCoord0), Is.EqualTo(pages ? 2 : 3));
            Assert.That(parts[0].sharedMaterial.GetTexture("_AmuseParameters"), Is.Not.Null);
        }

        [Test]
        public void AnIncompatibleTransformDoesNotPreventMaterialSharing()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true,\"_mapShaderSettings\":true,\"_parameterMemoryMegabytes\":1," +
                "\"_generateMergeShaders\":true,\"_allowNativeShaderWork\":true");
            parts[1].transform.localPosition = Vector3.forward;
            for (int i = 0; i < 2; ++i)
            {
                originals[i].SetFloat("_UseShadow", 1);
                originals[i].SetFloat("_ShadowMaskType", 0);
                originals[i].SetFloat("_ShadowStrength", i == 0 ? .2f : .8f);
            }
            var preview = MergePreview.Compute(settings, BuildTarget.StandaloneWindows64);
            Assert.That(preview.DirectSlots, Is.Zero);
            Assert.That(preview.MappedParameterBytes, Is.EqualTo(8));
            Assert.That(Build().MergeGroups, Is.Empty);
            Assert.That(parts[1].sharedMaterial, Is.SameAs(parts[0].sharedMaterial));
            Assert.That(parts[1].transform.localPosition, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void ADisabledOrIndependentlyControlledSiblingStaysOnItsOwnRenderer()
        {
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true");
            const BuildTarget target = BuildTarget.StandaloneWindows64;
            var key = MergePreview.InputKey(settings, target);
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.EqualTo(1));
            parts[1].enabled = false;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            parts[1].enabled = true;
            parts[1].transform.localPosition = Vector3.forward;
            Assert.That(MergePreview.InputKey(settings, target), Is.Not.EqualTo(key));
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            parts[1].transform.localPosition = Vector3.zero;
            parts[1].sortingOrder = 2;
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            parts[1].sortingOrder = 0;
            var block = new MaterialPropertyBlock();
            block.SetFloat("_ShadowStrength", .8f);
            parts[1].SetPropertyBlock(block);
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
            parts[1].SetPropertyBlock(null);
            Consent("\"_normalizationQuality\":0");
            Assert.That(MergePreview.Compute(settings, target).DirectSlots, Is.Zero);
        }

        [Test]
        public void ALateReferenceStopsTheDeferredWriteBeforeAnyComponentIsRemoved()
        {
            Siblings(false);
            Consent("\"_joinCompatibleRenderers\":true");
            var state = new Alrauna.Amuse.Editor.Build.AmusePlatformFinishState
                { AnimatorBindings = nadena.dev.ndmf.animator.VRChatPlatformAnimatorBindings.Instance };
            try
            {
                Alrauna.Amuse.Editor.Build.AtlasPass.Prepare(root, state, settings, new System.Collections.Generic.List<Object>(),
                    Alrauna.Amuse.Editor.Host.AtlasSourceImage.ReadResident, out _);
                Assert.That(state.PreparedBatches, Is.Not.Null);
                state.PreparedBatches.Validate(root, state);
                root.AddComponent<LODGroup>().SetLODs(new[] { new LOD(.1f, new[] { parts[1] }) });
                Assert.Throws<System.InvalidOperationException>(() => state.PreparedBatches.Validate(root, state));
                Assert.That(root.GetComponentsInChildren<Renderer>(), Is.EqualTo(parts));
                Assert.That(parts[0].GetComponent<MeshFilter>().sharedMesh, Is.SameAs(sources[0]));
            }
            finally { foreach (var item in state.AmuseOwnedObjects) if (item != null) Object.DestroyImmediate(item); }
        }
    }
}
