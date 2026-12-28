using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    /// <summary>
    /// One capture row per merge use fact and per use-scope refusal of
    /// the capture. Fixtures use installed shader rows through their
    /// pinned GUIDs. A fresh opaque material on a mesh of
    /// one triangle per submesh is captured, so each refusal test
    /// changes one fact.
    /// </summary>
    public sealed class MergeUseCaptureTests
    {
        private readonly TestTransientScope _scope = new TestTransientScope();

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
        }

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            return _scope.Track(obj);
        }

        // --- fixtures ------------------------------------------------------

        private static Shader LoadShaderOfGuid(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the pinned GUID must resolve");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the pinned shader must load");
            return shader;
        }

        private static Shader LoadLilToonPackageShader(string fileName)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(
                "Packages/jp.lilxyzw.liltoon/Shader/" + fileName);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed lilToon package " +
                "must hold " + fileName);
            return shader;
        }

        private Material NewOpaque()
        {
            return Track(new Material(LoadShaderOfGuid(
                LilToonSourceAttestation.SupportedShaderGuid)));
        }

        private Material NewOpaque(Color color)
        {
            var material = NewOpaque();
            material.SetColor("_Color", color);
            return material;
        }

        /// <summary>
        /// A mesh of one triangle per submesh, with a two component
        /// UV0 inside the unit square.
        /// </summary>
        private static Mesh NewTriangleMesh(int submeshCount)
        {
            var vertices = new Vector3[submeshCount * 3];
            var uv = new Vector2[submeshCount * 3];
            for (var index = 0; index < submeshCount; index++)
            {
                var corner = index * 3;
                vertices[corner] = new Vector3(index * 2f, 0f, 0f);
                vertices[corner + 1] = new Vector3(index * 2f + 1f, 0f, 0f);
                vertices[corner + 2] = new Vector3(index * 2f + 0.5f, 1f, 0f);
                uv[corner] = new Vector2(0.25f, 0.25f);
                uv[corner + 1] = new Vector2(0.75f, 0.25f);
                uv[corner + 2] = new Vector2(0.5f, 0.75f);
            }

            var mesh = new Mesh { vertices = vertices, uv = uv };
            mesh.subMeshCount = submeshCount;
            for (var index = 0; index < submeshCount; index++)
            {
                var corner = index * 3;
                mesh.SetTriangles(
                    new[] { corner, corner + 1, corner + 2 }, index);
            }

            return mesh;
        }

        private GameObject NewRoot()
        {
            return Track(new GameObject("merge capture root"));
        }

        private SkinnedMeshRenderer AddSkinnedRenderer(
            GameObject root,
            string childName,
            params Material[] materials)
        {
            var child = Track(new GameObject(childName));
            child.transform.SetParent(root.transform, false);
            var renderer = child.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = Track(NewTriangleMesh(materials.Length));
            renderer.sharedMaterials = materials;
            return renderer;
        }

        private MeshRenderer AddMeshRenderer(
            GameObject root,
            string childName,
            params Material[] materials)
        {
            var child = Track(new GameObject(childName));
            child.transform.SetParent(root.transform, false);
            child.AddComponent<MeshFilter>().sharedMesh =
                Track(NewTriangleMesh(materials.Length));
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            return renderer;
        }

        // --- the animation graph -------------------------------------------

        private sealed class StubBindings : IPlatformAnimatorBindings
        {
            private readonly RuntimeAnimatorController controller;

            internal StubBindings(RuntimeAnimatorController controller = null)
            {
                this.controller = controller;
            }

            public bool IsSpecialMotion(Motion motion)
            {
                return false;
            }

            public IEnumerable<(object, RuntimeAnimatorController, bool)>
                GetInnateControllers(GameObject root)
            {
                if (controller != null)
                {
                    yield return (root, controller, false);
                }
            }
        }

        private CommittedControllerGraphResult GraphOf(
            GameObject root,
            params AnimationClip[] clips)
        {
            return CommittedControllerGraph.Enumerate(
                root, new StubBindings(ControllerOf(clips)));
        }

        private AnimatorController ControllerOf(params AnimationClip[] clips)
        {
            var controller =
                Track(new AnimatorController { name = "MergeUseGraph" });
            controller.AddLayer("Merge");
            Track(controller.layers[0].stateMachine);
            foreach (var clip in clips)
            {
                controller.layers[0].stateMachine
                    .AddState("State" + clip.name).motion = clip;
            }

            return controller;
        }

        private AnimationClip NewClip(string name)
        {
            return Track(new AnimationClip { name = name });
        }

        private static void AnimateFloat(
            AnimationClip clip,
            string path,
            Type type,
            string property,
            float value = 1f)
        {
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(path, type, property),
                AnimationCurve.Constant(0f, 1f, value));
        }

        private static void AnimateSwap(
            AnimationClip clip,
            string path,
            int slot,
            UnityEngine.Object value)
        {
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(
                    path,
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[" + slot + "]"),
                new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = value },
                });
        }

        // --- capture and assertion helpers ---------------------------------

        private static IReadOnlyList<MergeUseOutcome> CaptureUses(
            GameObject root,
            CommittedControllerGraphResult graph = null)
        {
            return MergeUseCapture.Capture(
                root,
                graph ?? CommittedControllerGraph.Enumerate(
                    root, new StubBindings()),
                new StubBindings());
        }

        private static List<MergeUseOutcome> OutcomesOf(
            IReadOnlyList<MergeUseOutcome> outcomes,
            Renderer renderer)
        {
            return outcomes.Where(outcome => outcome.Renderer == renderer)
                .ToList();
        }

        private static CapturedMergeUse AssertCaptured(MergeUseOutcome outcome)
        {
            Assert.That(
                outcome.Refusal, Is.EqualTo(MergeUseRefusal.None),
                "the use must be captured: " + outcome.Detail);
            Assert.That(outcome.Use, Is.Not.Null);
            return outcome.Use;
        }

        private static void AssertRefused(
            MergeUseOutcome outcome,
            MergeUseRefusal expected)
        {
            Assert.That(
                outcome.Refusal, Is.EqualTo(expected),
                "the use must refuse with the named cause");
            Assert.That(outcome.Use, Is.Null);
        }

        /// <summary>Captures one renderer of two opaque slots and returns both uses.</summary>
        private (CapturedMergeUse First, CapturedMergeUse Second) CaptureTwoSlots(
            Material first,
            Material second)
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", first, second);
            var outcomes = CaptureUses(root);
            Assert.That(outcomes, Has.Count.EqualTo(2));
            return (AssertCaptured(outcomes[0]), AssertCaptured(outcomes[1]));
        }

        // --- captured facts ------------------------------------------------

        [Test]
        public void DifferentColorsChangeTheLiveKeyButNotTheRenderState()
        {
            var (red, blue) = CaptureTwoSlots(
                NewOpaque(Color.red), NewOpaque(Color.blue));

            Assert.That(red.HeaderKey, Is.EqualTo(blue.HeaderKey));
            Assert.That(red.LiveValueKey, Is.Not.EqualTo(blue.LiveValueKey));
            Assert.That(red.ShaderRowName, Is.EqualTo(
                LilToonSourceAttestation.SupportedShaderName));
        }

        [Test]
        public void AProjectedKeyLeavesTheOriginalEvidenceValidForTheLiveMaterial()
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", NewOpaque(Color.red), NewOpaque(Color.blue));
            var outcomes = CaptureUses(root);
            var red = AssertCaptured(outcomes[0]);
            var blue = AssertCaptured(outcomes[1]);

            var projected = red.WithLiveValueKey(blue.LiveValueKey);

            Assert.That(projected.LiveValueKey, Is.EqualTo(blue.LiveValueKey));
            Assert.That(projected.MaterialInstanceId, Is.EqualTo(red.MaterialInstanceId));
            Assert.That(red.LiveValueKey, Is.Not.EqualTo(projected.LiveValueKey));
            MergeUseCapture.RevalidateStockUse(outcomes[0]);
        }

        /// <summary>
        /// Catches a capture that numbers the uses per renderer, or that
        /// records the wrong submesh, mesh or path.
        /// </summary>
        [Test]
        public void EachUseRecordsItsRendererSlotSubmeshMeshAndCaptureOrder()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var hat = AddMeshRenderer(root, "Hat", NewOpaque());

            var outcomes = CaptureUses(root);

            Assert.That(outcomes, Has.Count.EqualTo(3));
            var last = AssertCaptured(outcomes[2]);
            Assert.That(outcomes[2].Renderer, Is.SameAs(hat));
            Assert.That(last.RendererIndex, Is.EqualTo(1));
            Assert.That(last.SlotIndex, Is.EqualTo(0));
            Assert.That(last.SubmeshIndex, Is.EqualTo(0));
            Assert.That(last.CaptureOrder, Is.EqualTo(2));
            Assert.That(last.RendererPath, Is.EqualTo("Hat"));
            Assert.That(
                last.MeshInstanceId,
                Is.EqualTo(hat.GetComponent<MeshFilter>().sharedMesh
                    .GetInstanceID()));
            Assert.That(last.SubmeshCount, Is.EqualTo(1));
            Assert.That(MergeUseCapture.Uv0BytesOf(body.sharedMesh), Is.EqualTo(8));
            var second = AssertCaptured(outcomes[1]);
            Assert.That(second.SubmeshIndex, Is.EqualTo(1));
            Assert.That(second.SubmeshCount, Is.EqualTo(2));
            Assert.That(
                second.MeshInstanceId,
                Is.EqualTo(body.sharedMesh.GetInstanceID()));
        }

        [TestCase("texture")]
        [TestCase("scale")]
        [TestCase("offset")]
        public void TheLiveKeyKeepsTextureIdentityAndTransforms(string difference)
        {
            var first = NewOpaque();
            first.SetTexture("_MainTex", Track(new Texture2D(4, 4)));
            var second = Track(new Material(first));
            switch (difference)
            {
                case "texture": second.SetTexture("_MainTex", Track(new Texture2D(4, 4))); break;
                case "scale": second.SetTextureScale("_MainTex", new Vector2(2f, 3f)); break;
                case "offset": second.SetTextureOffset("_MainTex", new Vector2(0.25f, 0.5f)); break;
            }

            var (one, two) = CaptureTwoSlots(first, second);
            Assert.That(one.LiveValueKey, Is.Not.EqualTo(two.LiveValueKey));
        }

        [Test]
        public void UnassignedMainTextureStillSuppliesLiveUvCoordinates(
            [Values] bool poiyomi, [Values] bool changeScale)
        {
            var root = NewRoot();
            var first = Track(new Material(LoadShaderOfGuid(poiyomi
                ? PoiyomiSourceAttestation.TenZeroMainShaderGuid
                : LilToonSourceAttestation.CutoutShaderGuid)));
            first.SetTexture("_MainTex", null);
            var second = Track(new Material(first));
            if (changeScale)
                second.SetTextureScale("_MainTex", new Vector2(2f, 3f));
            else
                second.SetTextureOffset("_MainTex", new Vector2(0.25f, 0.5f));

            AddSkinnedRenderer(root, "Body", first, second);
            var outcomes = CaptureUses(root);
            Assert.That(AssertCaptured(outcomes[0]).LiveValueKey,
                Is.Not.EqualTo(AssertCaptured(outcomes[1]).LiveValueKey));
            MergeUseCapture.RevalidateStockUse(outcomes[1]);
            second.SetTextureScale("_MainTex", first.GetTextureScale("_MainTex"));
            second.SetTextureOffset("_MainTex", first.GetTextureOffset("_MainTex"));
            Assert.Throws<InvalidOperationException>(
                () => MergeUseCapture.RevalidateStockUse(outcomes[1]));
        }

        [Test]
        public void SkippingTheMainTextureReferenceStillKeepsItsUnassignedTransform()
        {
            var material = NewOpaque();
            material.SetTexture("_MainTex", null);
            string Key() => new MaterialKeyWalker(
                new HashSet<string> { "_MainTex" }, new HashSet<string>(), null,
                skipStaleSavedNames: false, keepInvalidKeywords: true).Walk(material);

            var original = Key();
            material.SetTextureOffset("_MainTex", new Vector2(0.25f, 0f));
            var shifted = Key();
            Assert.That(shifted, Is.Not.EqualTo(original));
            material.SetTexture("_MainTex", Track(new Texture2D(4, 4)));
            Assert.That(Key(), Is.EqualTo(shifted));
        }

        /// <summary>
        /// Catches blend and depth flags read from the queue alone, or
        /// from the blend factors alone. An opaque queue with a source
        /// alpha blend still blends. A fresh lilToon transparent
        /// material sits at queue 2460, below the queues Unity sorts
        /// back to front, and still blends. An opaque blend in a queue
        /// above 2500 is sorted back to front, so it counts as blended.
        /// </summary>
        [Test]
        public void TheBlendAndDepthFlagsFollowTheQueueAndTheBlendFactors()
        {
            var opaque = NewOpaque();
            var blendedAtOpaqueQueue = NewOpaque();
            blendedAtOpaqueQueue.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            blendedAtOpaqueQueue.SetFloat(
                "_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            blendedAtOpaqueQueue.SetFloat("_ZWrite", 0f);
            var transparent = Track(new Material(LoadShaderOfGuid(
                LilToonSourceAttestation.TransparentShaderGuid)));
            var lateOpaque = NewOpaque();
            lateOpaque.renderQueue = 3000;
            var root = NewRoot();
            AddSkinnedRenderer(
                root,
                "Body",
                opaque,
                blendedAtOpaqueQueue,
                transparent,
                lateOpaque);

            var outcomes = CaptureUses(root);

            var plain = AssertCaptured(outcomes[0]);
            Assert.That(plain.Blended, Is.False);
            Assert.That(plain.ZWrite, Is.True);
            Assert.That(plain.RenderQueue, Is.EqualTo(opaque.renderQueue));
            var blended = AssertCaptured(outcomes[1]);
            Assert.That(blended.Blended, Is.True);
            Assert.That(blended.ZWrite, Is.False);
            var see = AssertCaptured(outcomes[2]);
            Assert.That(see.Blended, Is.True);
            Assert.That(see.RenderQueue, Is.EqualTo(transparent.renderQueue));
            var late = AssertCaptured(outcomes[3]);
            Assert.That(late.Blended, Is.True);
            Assert.That(late.RenderQueue, Is.EqualTo(3000));
        }

        // --- the header ----------------------------------------------------

        // --- Falsifier 2: a header that ignores the VRCFallback tag. Two materials differing only in the tag have different headers. ---
        [Test]
        public void TheFallbackTagEntersTheHeader()
        {
            var tagged = NewOpaque();
            tagged.SetOverrideTag("VRCFallback", "Unlit");

            var (plain, withTag) = CaptureTwoSlots(NewOpaque(), tagged);

            Assert.That(plain.HeaderKey, Is.Not.EqualTo(withTag.HeaderKey));
        }

        [Test]
        public void TheCullValueEntersTheHeader()
        {
            var culled = NewOpaque();
            culled.SetFloat("_Cull", (float)CullMode.Off);

            var (plain, off) = CaptureTwoSlots(NewOpaque(), culled);

            Assert.That(plain.HeaderKey, Is.Not.EqualTo(off.HeaderKey));
        }

        // --- Falsifier 6: a header that skips the queue, the pass states or the instancing flag. Each fact alone changes the header. ---
        [TestCase("queue")]
        [TestCase("pass")]
        [TestCase("instancing")]
        public void EachHeaderFactAloneChangesTheHeader(string fact)
        {
            var changed = NewOpaque();
            switch (fact)
            {
                case "queue":
                    changed.renderQueue = 2001;
                    break;
                case "pass":
                    changed.SetShaderPassEnabled("ShadowCaster", false);
                    break;
                case "instancing":
                    changed.enableInstancing = true;
                    break;
            }

            var (plain, other) = CaptureTwoSlots(NewOpaque(), changed);

            Assert.That(plain.HeaderKey, Is.Not.EqualTo(other.HeaderKey));
        }

        // --- Falsifier 7: a live value key that ignores the dead set of the row. A value of a family whose switch is off leaves the key, and the same value counts once the switch is on. ---
        [Test]
        public void TheLiveValueKeyDropsTheValuesOfAFamilyThatIsOff()
        {
            Material WithAngle(float angle, float useMain2nd)
            {
                var material = NewOpaque();
                material.SetFloat("_UseMain2ndTex", useMain2nd);
                material.SetFloat("_Main2ndTexAngle", angle);
                return material;
            }

            var (offA, offB) = CaptureTwoSlots(WithAngle(0f, 0f), WithAngle(1f, 0f));
            var (onA, onB) = CaptureTwoSlots(WithAngle(0f, 1f), WithAngle(1f, 1f));

            Assert.That(offA.LiveValueKey, Is.EqualTo(offB.LiveValueKey));
            Assert.That(onA.LiveValueKey, Is.Not.EqualTo(onB.LiveValueKey));
        }

        [Test]
        public void AnAnimatedOrOverriddenSwitchKeepsTheDisabledFamilyLive([Values] bool animate)
        {
            var root = NewRoot();
            var first = NewOpaque();
            first.SetFloat("_UseMain2ndTex", 0f);
            var second = Track(new Material(first));
            second.SetFloat("_Main2ndTexAngle", 1f);
            var renderer = AddSkinnedRenderer(root, "Body", first, second);
            var clip = NewClip("Layers");
            if (animate)
            {
                AnimateFloat(clip, "Body", typeof(SkinnedMeshRenderer), "material._UseMain2ndTex");
            }
            else
            {
                var block = new MaterialPropertyBlock();
                block.SetFloat("_UseMain2ndTex", 1f);
                renderer.SetPropertyBlock(block);
            }

            var outcomes = CaptureUses(root, GraphOf(root, clip));
            Assert.That(AssertCaptured(outcomes[0]).LiveValueKey,
                Is.Not.EqualTo(AssertCaptured(outcomes[1]).LiveValueKey));
            MergeUseCapture.RevalidateStockUse(outcomes[1]);
            second.SetFloat("_Main2ndTexAngle", 2f);
            Assert.Throws<InvalidOperationException>(() => MergeUseCapture.RevalidateStockUse(outcomes[1]));
        }

        [Test]
        public void AStrictKeyAndToonStandardFallbackKeepEvenDisabledValues()
        {
            var first = NewOpaque();
            first.SetFloat("_UseMain2ndTex", 0f);
            var second = Track(new Material(first));
            second.SetFloat("_Main2ndTexAngle", 1f);
            Assert.That(MergeUseCapture.StockKey(first), Is.Not.EqualTo(MergeUseCapture.StockKey(second)));

            first.SetOverrideTag("VRCFallback", "ToonStandard");
            second.SetOverrideTag("VRCFallback", "ToonStandard");
            var (one, two) = CaptureTwoSlots(first, second);
            Assert.That(one.LiveValueKey, Is.Not.EqualTo(two.LiveValueKey));
        }

        [Test]
        public void TheCapturedRecordsHoldNoLiveReferenceAndNoMutableCollection()
        {
            var type = typeof(CapturedMergeUse);
            foreach (var field in type.GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                Assert.That(typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType),
                    Is.False, field.Name);
                foreach (var argument in field.FieldType.GetGenericArguments())
                {
                    Assert.That(typeof(UnityEngine.Object).IsAssignableFrom(argument),
                        Is.False, field.Name);
                }
            }

            var (use, _) = CaptureTwoSlots(NewOpaque(), NewOpaque());
            Assert.That(((ICollection<KeyValuePair<int, CapturedMergeUse>>)use.SwapTargets).IsReadOnly, Is.True);
            Assert.That(((ICollection<(string, float, int)>)use.SwapKeys).IsReadOnly, Is.True);
            Assert.That(((ICollection<int>)use.PropertyBlockSlots).IsReadOnly, Is.True);
            Assert.That(
                ((ICollection<string>)use.AnimatedPropertyNames).IsReadOnly,
                Is.True);
            Assert.That(
                ((ICollection<string>)use.PropertyBlockNames).IsReadOnly,
                Is.True);
        }

        // --- animation -----------------------------------------------------

        [Test]
        public void NestedAnimatorRelativeWritesRefuseOnlyItsRendererSlots(
            [Values] bool swap, [Values] bool onRenderer)
        {
            var root = NewRoot();
            root.AddComponent<Animator>().runtimeAnimatorController = ControllerOf();
            var group = Track(new GameObject("Group"));
            group.transform.SetParent(root.transform, false);
            var body = AddSkinnedRenderer(group, "Body", NewOpaque(), NewOpaque());
            var other = AddSkinnedRenderer(root, "Other", NewOpaque());
            other.gameObject.AddComponent<Animator>();
            var nested = (onRenderer ? body.gameObject : group).AddComponent<Animator>();
            var path = onRenderer ? string.Empty : "Body";
            var clip = NewClip("Relative");
            if (swap)
                AnimateSwap(clip, path, 1, NewOpaque());
            else
                AnimateFloat(clip, path, typeof(SkinnedMeshRenderer), "material._Color.r");
            nested.runtimeAnimatorController = ControllerOf(clip);
            var graph = CommittedControllerGraph.Enumerate(
                root, new StubBindings(nested.runtimeAnimatorController));

            var outcomes = CaptureUses(root, graph);
            var bodySlots = OutcomesOf(outcomes, body);
            Assert.That(bodySlots, Has.Count.EqualTo(2));
            foreach (var outcome in bodySlots)
                AssertRefused(outcome, MergeUseRefusal.UnrecognizedRendererBinding);
            AssertCaptured(OutcomesOf(outcomes, other).Single());
        }

        /// <summary>
        /// Catches a capture that lets a renderer property it does not
        /// model through, or that refuses only the slot of the binding.
        /// </summary>
        [Test]
        public void ARendererBindingTheCaptureDoesNotRecognizeRefusesEveryUseOfThatRenderer()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var other = AddSkinnedRenderer(root, "Other", NewOpaque());
            var clip = NewClip("Offscreen");
            AnimateFloat(
                clip, "Body", typeof(SkinnedMeshRenderer), "m_UpdateWhenOffscreen");

            var outcomes = CaptureUses(root, GraphOf(root, clip));

            foreach (var outcome in OutcomesOf(outcomes, body))
            {
                AssertRefused(outcome, MergeUseRefusal.UnrecognizedRendererBinding);
            }

            AssertCaptured(OutcomesOf(outcomes, other).Single());
        }

        // --- Falsifier 10: a recognizer that refuses every binding on the renderer path. Material, blend shape and enabled curves, and curves on other components of the same object, are recognized. ---
        [Test]
        public void RecognizedBindingsOnTheRendererPathDoNotRefuse()
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", NewOpaque());
            var clip = NewClip("Recognized");
            AnimateFloat(
                clip, "Body", typeof(SkinnedMeshRenderer), "material._Color.r");
            AnimateFloat(
                clip, "Body", typeof(SkinnedMeshRenderer), "blendShape.Smile");
            AnimateFloat(clip, "Body", typeof(SkinnedMeshRenderer), "m_Enabled");
            AnimateFloat(clip, "Body", typeof(GameObject), "m_IsActive");
            AnimateFloat(clip, "Body", typeof(Transform), "m_LocalPosition.x");

            var use = AssertCaptured(
                CaptureUses(root, GraphOf(root, clip)).Single());

            Assert.That(use.AnimatedPropertyNames, Is.EqualTo(new[] { "_Color" }));
        }

        /// <summary>
        /// Catches a capture that refuses a swapped slot, or that marks
        /// every slot of a renderer with a swap as swapped.
        /// </summary>
        [Test]
        public void ASwappedSlotCapturesAsSwappedNotRefused()
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var clip = NewClip("Swap");
            AnimateSwap(clip, "Body", 0, NewOpaque(Color.green));

            var outcomes = CaptureUses(root, GraphOf(root, clip));

            var use = AssertCaptured(outcomes[0]);
            Assert.That(use.Swapped, Is.True);
            Assert.That(AssertCaptured(outcomes[1]).Swapped, Is.False);
        }

        [Test]
        public void ASwappedSlotCapturesItsKeysAndTheEvidenceOfEachAdmittedTarget()
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque(), NewOpaque());
            var target = NewOpaque(Color.green);
            var unadmitted = Track(new Material(Shader.Find("Standard")));
            var swap = NewClip("Swap");
            AnimateSwap(swap, "Body", 0, target);
            var other = NewClip("Other");
            AnimateSwap(other, "Body", 2, unadmitted);

            var outcomes = CaptureUses(root, GraphOf(root, swap, other));

            var use = AssertCaptured(outcomes[0]);
            Assert.That(
                use.SwapKeys,
                Is.EqualTo(new[] { ("Swap", 0f, target.GetInstanceID()) }));
            Assert.That(use.SwapTargets.Keys, Is.EqualTo(new[] { target.GetInstanceID() }));
            var evidence = use.SwapTargets[target.GetInstanceID()];
            Assert.That(evidence.SlotIndex, Is.EqualTo(0));
            Assert.That(evidence.MaterialInstanceId, Is.EqualTo(target.GetInstanceID()));
            Assert.That(evidence.LiveValueKey, Is.Not.EqualTo(use.LiveValueKey));
            Assert.That(use.MaterialInstanceId, Is.Not.EqualTo(target.GetInstanceID()));
            Assert.That(AssertCaptured(outcomes[1]).SwapKeys, Is.Empty);
            Assert.That(AssertCaptured(outcomes[2]).SwapTargets, Is.Empty);
            Assert.That(AssertCaptured(outcomes[2]).SwapKeys,
                Is.EqualTo(new[] { ("Other", 0f, unadmitted.GetInstanceID()) }));
        }

        [Test]
        public void AnUnattestedOrEmptySlotRefusesWithoutBlockingItsSibling()
        {
            var root = NewRoot();
            AddSkinnedRenderer(
                root,
                "Body",
                NewOpaque(),
                Track(new Material(Shader.Find("Standard"))),
                null);

            var outcomes = CaptureUses(root);

            AssertCaptured(outcomes[0]);
            AssertRefused(outcomes[1], MergeUseRefusal.UnattestedShader);
            AssertRefused(outcomes[2], MergeUseRefusal.MissingMaterial);
        }

        /// <summary>
        /// A lilToon material converted from Standard, so it keeps a
        /// saved <c>_Glossiness</c> that lilToon does not declare and the
        /// VRChat fallback reads.
        /// </summary>
        private Material NewConvertedOpaque(float glossiness)
        {
            var material = Track(new Material(Shader.Find("Standard")));
            material.SetFloat("_Glossiness", glossiness);
            material.shader = LoadShaderOfGuid(
                LilToonSourceAttestation.SupportedShaderGuid);
            return material;
        }

        [Test]
        public void AStaleFallbackValueTheRowDoesNotDeclareEntersTheLiveKey()
        {
            var first = NewConvertedOpaque(0.2f);
            Assert.That(first.HasProperty("_Glossiness"), Is.False);
            var (low, high) = CaptureTwoSlots(first, NewConvertedOpaque(0.9f));
            Assert.That(low.LiveValueKey, Is.Not.EqualTo(high.LiveValueKey));
        }

        [Test]
        public void ADifferentOverrideTagEntersTheLiveKey()
        {
            var tagged = NewOpaque();
            tagged.SetOverrideTag("AmuseProbeTag", "A");
            var (first, second) = CaptureTwoSlots(tagged, NewOpaque());

            Assert.That(first.LiveValueKey, Is.Not.EqualTo(second.LiveValueKey));
        }

        /// <summary>
        /// Catches a capture that proceeds without the animation graph.
        /// </summary>
        [Test]
        public void ARefusedGraphRefusesEveryUse()
        {
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.UnsupportedAnimatorControllerForm,
                new List<CommittedLayer>());

            var outcomes = CaptureUses(root, graph);

            Assert.That(outcomes, Has.Count.EqualTo(2));
            foreach (var outcome in outcomes)
            {
                AssertRefused(outcome, MergeUseRefusal.AnimationGraphUnavailable);
            }
        }

        // --- property blocks -----------------------------------------------

        /// <summary>
        /// Catches a capture that ignores property blocks, or that reads
        /// only the renderer-wide block.
        /// </summary>
        [Test]
        public void APropertyBlockIsCapturedWithTheNamesItSets()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            AddSkinnedRenderer(root, "Plain", NewOpaque());
            var wide = new MaterialPropertyBlock();
            wide.SetColor("_Color", Color.red);
            body.SetPropertyBlock(wide);
            var slot = new MaterialPropertyBlock();
            slot.SetFloat("_Cutoff", 0.25f);
            slot.SetVector("_MainTex_ST", new Vector4(2f, 2f, 0f, 0f));
            body.SetPropertyBlock(slot, 1);

            var outcomes = CaptureUses(root);

            Assert.That(
                AssertCaptured(outcomes[0]).PropertyBlockNames,
                Is.EqualTo(new[] { "_Color" }));
            Assert.That(
                AssertCaptured(outcomes[1]).PropertyBlockNames,
                Is.EqualTo(new[] { "_Color", "_Cutoff", "_MainTex_ST" }));
            Assert.That(AssertCaptured(outcomes[2]).PropertyBlockNames, Is.Empty);
        }

        // --- Falsifier 11: a capture that reads the renderer-wide block as a block of every slot, or that misses a block set for one material index. ---
        [Test]
        public void EveryUseListsTheSlotsThatCarryTheirOwnPropertyBlock()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(
                root, "Body", NewOpaque(), NewOpaque(), NewOpaque());
            AddSkinnedRenderer(root, "Plain", NewOpaque());
            var wide = new MaterialPropertyBlock();
            wide.SetColor("_Color", Color.red);
            body.SetPropertyBlock(wide);
            var slot = new MaterialPropertyBlock();
            slot.SetFloat("_Cutoff", 0.25f);
            body.SetPropertyBlock(slot, 1);

            var outcomes = CaptureUses(root);

            for (var index = 0; index < 3; index++)
            {
                Assert.That(
                    AssertCaptured(outcomes[index]).PropertyBlockSlots,
                    Is.EqualTo(new[] { 1 }));
            }

            Assert.That(
                AssertCaptured(outcomes[3]).PropertyBlockSlots, Is.Empty);
        }

        // --- slots and submeshes -------------------------------------------

        [TestCase(IndexFormat.UInt16, 65535, true)]
        [TestCase(IndexFormat.UInt16, 65536, false)]
        [TestCase(IndexFormat.UInt32, 65536, true)]
        public void AbsoluteIndicesOfJoinedSubmeshesMustFitTheMesh(
            IndexFormat format, int vertexCount, bool admitted)
        {
            var root = NewRoot();
            var renderer = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var mesh = Track(new Mesh
            {
                indexFormat = format,
                vertices = new Vector3[vertexCount],
                subMeshCount = 2,
            });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 0, 1, 2 }, 1, false, vertexCount - 3);
            renderer.sharedMesh = mesh;

            var outcomes = CaptureUses(root);
            Assert.That(outcomes, Has.Count.EqualTo(2));
            foreach (var outcome in outcomes)
            {
                if (admitted) AssertCaptured(outcome);
                else AssertRefused(outcome, MergeUseRefusal.IndexRangeUnsupported);
            }
        }

        /// <summary>
        /// Catches a capture that admits the slots that draw the last
        /// submesh again. A merge of one of them would drop the repeated
        /// draw.
        /// </summary>
        [Test]
        public void ASlotPastTheLastSubmeshRefusesWithSlotSharesSubmesh()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            body.sharedMaterials = new[] { NewOpaque(), NewOpaque(), NewOpaque() };

            var outcomes = CaptureUses(root);

            Assert.That(outcomes, Has.Count.EqualTo(3));
            AssertCaptured(outcomes[0]);
            AssertRefused(outcomes[1], MergeUseRefusal.SlotSharesSubmesh);
            AssertRefused(outcomes[2], MergeUseRefusal.SlotSharesSubmesh);
        }

        // --- rows ------------------------------------------------------------

        /// <summary>
        /// Catches a row gate that sends a shader no attestation knows,
        /// or a lilToon shader outside the attested rows, to the model,
        /// and a gate that throws on an in-memory shader that borrows a
        /// row name.
        /// </summary>
        [Test]
        public void AnUnattestedShaderRefusesWithUnattestedShader()
        {
            var borrowed = Track(ShaderUtil.CreateShaderAsset(
                "Shader \"lilToon\" { Properties { _lilToonVersion " +
                "(\"v\", Float) = 45 } SubShader { Pass { } } }"));
            var root = NewRoot();
            AddSkinnedRenderer(
                root,
                "Body",
                Track(new Material(Shader.Find("Standard"))),
                Track(new Material(LoadLilToonPackageShader("lts_fur.shader"))),
                Track(new Material(borrowed)));

            var outcomes = CaptureUses(root);

            AssertRefused(outcomes[0], MergeUseRefusal.UnattestedShader);
            AssertRefused(outcomes[1], MergeUseRefusal.UnattestedShader);
            AssertRefused(outcomes[2], MergeUseRefusal.UnattestedShader);
        }

        [TestCase("opaque"), TestCase("alpha"), TestCase("queue"), TestCase("fallback"), TestCase("keyword")]
        [TestCase("blend"), TestCase("depth"), TestCase("pass"), TestCase("writer"), TestCase("swap"), TestCase("block")]
        public void StandardIsOnlyAStaticOpaqueOptInRow(string scenario)
        {
            var root = NewRoot();
            var m = Track(new Material(Shader.Find("Standard")));
            var renderer = AddSkinnedRenderer(root, "Part", m);
            var clip = NewClip("Control");
            switch (scenario)
            {
                case "alpha": m.SetFloat("_Mode", 1); break;
                case "queue": m.renderQueue = 2001; break;
                case "fallback": m.SetOverrideTag("VRCFallback", "Hidden"); break;
                case "keyword": m.EnableKeyword("_ALPHATEST_ON"); break;
                case "blend": m.SetFloat("_DstBlend", 1); break;
                case "depth": m.SetFloat("_ZWrite", 0); break;
                case "pass": m.SetShaderPassEnabled("ForwardBase", false); break;
                case "writer": AnimateFloat(clip, "Part", typeof(SkinnedMeshRenderer), "material._Glossiness"); break;
                case "swap": AnimateSwap(clip, "Part", 0, Track(new Material(m))); break;
                case "block":
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_Glossiness", .25f);
                    renderer.SetPropertyBlock(block);
                    break;
            }
            var bindings = new StubBindings(ControllerOf(clip));
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            var policies = new MaterialPolicies(new MaterialPolicy(Exclusion.None, 1));
            var slot = MergeUseCapture.Capture(root, graph, bindings, standardPolicies: policies).Single();
            if (scenario == "opaque")
            {
                Assert.That(slot.Use.ShaderRowName, Is.EqualTo("Standard"));
                Assert.That(MergeUseCapture.IsStockMaterial(m), Is.False);
                Assert.That(MergeUseCapture.StaticSurface(slot), Is.False);
            }
            else AssertRefused(slot, MergeUseRefusal.NoMergeModel);
        }

        [Test]
        public void StandaloneAdmissionRejectsAChangedStampOrUnsafePass()
        {
            var lil = NewOpaque();
            var poi = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)));
            Assert.That(MergeUseCapture.IsStockMaterial(lil), Is.True);
            Assert.That(MergeUseCapture.IsStockMaterial(poi), Is.True);

            lil.SetFloat(LilToonSourceAttestation.ShaderFormatVersionProperty, -1f);
            poi.SetFloat("_ZWrite", 0f);
            Assert.That(MergeUseCapture.IsStockMaterial(lil), Is.False);
            Assert.That(MergeUseCapture.IsStockMaterial(poi), Is.False);
        }

        [Test]
        public void APoiyomiSwapTargetUsesItsOwnStockRowEvenOnALilToonSlot()
        {
            var root = NewRoot();
            var poi = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.CanonicalShaderGuid)));
            AddSkinnedRenderer(root, "Body", NewOpaque(), poi, NewOpaque());
            var clip = NewClip("Swap");
            AnimateSwap(clip, "Body", 2, poi);
            var outcomes = CaptureUses(root, GraphOf(root, clip));
            AssertCaptured(outcomes[0]);
            MergeUseCapture.RevalidateStockUse(outcomes[2]);
            Assert.That(AssertCaptured(outcomes[2]).SwapTargets[poi.GetInstanceID()].LiveValueKey,
                Is.EqualTo(AssertCaptured(outcomes[1]).LiveValueKey));
        }

        [Test]
        public void OnlyExplicitlyAuthorizedOrdersCanUseTheOpaqueOutlineProof()
        {
            var m = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)));
            m.SetFloat("_AlphaForceOpaque", 1);
            m.SetFloat("_EnableOutlines", 1);
            m.SetFloat("_OutlineZTest", 2);
            m.SetFloat("_OutlineBlendOpAlpha", 0);
            m.SetFloat("_OutlineDstBlendAlpha", 10);
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", m, m);
            var bindings = new StubBindings();
            var graph = CommittedControllerGraph.Enumerate(root, bindings);
            string AuthorizedHeader()
            {
                var slots = MergeUseCapture.Capture(root, graph, bindings, outlineOrders: new HashSet<int> { 1 });
                AssertRefused(slots[0], MergeUseRefusal.NoMergeModel);
                return AssertCaptured(slots[1]).HeaderKey;
            }
            var alternate = AuthorizedHeader();
            AssertRefused(CaptureUses(root)[1], MergeUseRefusal.NoMergeModel);
            m.SetFloat("_OutlineZTest", 4);
            m.SetFloat("_OutlineBlendOpAlpha", 4);
            m.SetFloat("_OutlineDstBlendAlpha", 0);
            Assert.That(AuthorizedHeader(), Is.Not.EqualTo(alternate));
            AssertRefused(CaptureUses(root)[1], MergeUseRefusal.NoMergeModel);
            Assert.That(PoiyomiOutline.Refusal(m, new[] { "_LineWidth" }, Array.Empty<string>()), Is.Not.Null);
            Assert.That(PoiyomiOutline.Refusal(m, Array.Empty<string>(), new[] { "_OutlineMaskUV" }), Is.Not.Null);
        }

        [TestCase("_ZWrite", 0f)]
        [TestCase("_DstBlend", 1f)]
        [TestCase("_EnableOutlines", 1f)]
        [TestCase("_RenderingEarlyZEnabled", 1f)]
        [TestCase("_StencilPassOp", 2f)]
        [TestCase("_ShaderOptimizerEnabled", 1f)]
        public void UnsafePoiyomiPassStateDoesNotAdmitEvenTheSameMaterial(string name, float value)
        {
            var material = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)));
            Assert.That(material.GetFloat(name), Is.Not.EqualTo(value));
            material.SetFloat(name, value);
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", material, material);
            foreach (var outcome in CaptureUses(root))
            {
                AssertRefused(outcome, MergeUseRefusal.NoMergeModel);
                Assert.That(outcome.Detail, Does.Contain(name));
            }
        }

        [Test]
        public void PoiyomiQueueRefusalPrecedesPassControls()
        {
            var material = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)));
            material.renderQueue = 3000;
            material.SetFloat("_EnableOutlines", 1);
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", material);
            var outcome = CaptureUses(root).Single();
            AssertRefused(outcome, MergeUseRefusal.NoMergeModel);
            Assert.That(outcome.Detail, Does.Contain("queue").And.Contain("3000"));
        }

        [Test]
        public void AnAnimatedPoiyomiDepthWriteCannotProveStaticDrawOrder()
        {
            var material = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)));
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", material, material);
            var clip = NewClip("Depth");
            AnimateFloat(clip, "Body", typeof(SkinnedMeshRenderer), "material._ZWrite", 0f);
            foreach (var outcome in CaptureUses(root, GraphOf(root, clip)))
            {
                AssertRefused(outcome, MergeUseRefusal.NoMergeModel);
                Assert.That(outcome.Detail, Does.Contain("animated").And.Contain("_ZWrite"));
            }
        }

        /// <summary>
        /// An attested Two Pass or Multi row is not a stock merge row.
        /// </summary>
        [Test]
        public void AnAttestedRowWithoutAMergeModelRefusesWithNoMergeModel()
        {
            var poiyomi = Track(new Material(LoadShaderOfGuid(
                PoiyomiSourceAttestation.TwoPassCanonicalShaderGuid)));
            var multi = Track(new Material(
                LoadLilToonPackageShader("ltsmulti.shader")));
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", poiyomi, multi);

            var outcomes = CaptureUses(root);

            AssertRefused(outcomes[0], MergeUseRefusal.NoMergeModel);
            AssertRefused(outcomes[1], MergeUseRefusal.NoMergeModel);
        }

        [Test]
        public void AStockMergeRechecksTheMaterialAndItsSwapTargetBeforeWriting(
            [Values] bool target, [Values] bool poiyomi)
        {
            var root = NewRoot();
            var first = poiyomi
                ? Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.TenZeroMainShaderGuid)))
                : NewOpaque();
            var swapped = Track(new Material(first));
            AddSkinnedRenderer(root, "Body", first, first);
            var clip = NewClip("Swap");
            AnimateSwap(clip, "Body", 0, swapped);
            AnimateSwap(clip, "Body", 1, swapped);
            var outcome = CaptureUses(root, GraphOf(root, clip))[0];
            AssertCaptured(outcome);
            MergeUseCapture.RevalidateStockUse(outcome);

            (target ? swapped : first).SetColor("_Color", Color.cyan);
            Assert.Throws<InvalidOperationException>(() => MergeUseCapture.RevalidateStockUse(outcome));
        }

        [Test]
        public void ANewRendererBlockInvalidatesTheProofOfAnInactiveLayer()
        {
            var root = NewRoot();
            var material = NewOpaque();
            material.SetFloat("_UseMain2ndTex", 0f);
            var renderer = AddSkinnedRenderer(root, "Body", material);
            var outcome = CaptureUses(root).Single();
            AssertCaptured(outcome);
            var block = new MaterialPropertyBlock();
            block.SetFloat("_UseMain2ndTex", 1f);
            renderer.SetPropertyBlock(block);

            Assert.Throws<InvalidOperationException>(() => MergeUseCapture.RevalidateStockUse(outcome));
        }

        [Test]
        public void ARendererBlockCannotTurnOnAnUnreviewedPoiyomiPass()
        {
            var root = NewRoot();
            var material = Track(new Material(LoadShaderOfGuid(PoiyomiSourceAttestation.CanonicalShaderGuid)));
            var renderer = AddSkinnedRenderer(root, "Body", material, material);
            var block = new MaterialPropertyBlock();
            block.SetFloat("_EnableOutlines", 1f);
            renderer.SetPropertyBlock(block);
            var outcomes = CaptureUses(root);
            Assert.That(outcomes, Has.Count.EqualTo(2));
            AssertRefused(outcomes[0], MergeUseRefusal.NoMergeModel);
            AssertRefused(outcomes[1], MergeUseRefusal.NoMergeModel);
            Assert.That(outcomes[0].Detail, Does.Contain("overridden").And.Contain("_EnableOutlines"));
        }

        // --- particle systems ------------------------------------------------

        private ParticleSystem AddParticleSystem(
            GameObject root,
            Renderer target,
            bool shapeEnabled = true)
        {
            var child = Track(new GameObject("Sparks"));
            child.transform.SetParent(root.transform, false);
            var particleSystem = child.AddComponent<ParticleSystem>();
            var shape = particleSystem.shape;
            shape.enabled = shapeEnabled;
            shape.shapeType = ParticleSystemShapeType.SkinnedMeshRenderer;
            shape.skinnedMeshRenderer = (SkinnedMeshRenderer)target;
            return particleSystem;
        }

        /// <summary>
        /// Catches a capture that ignores particle systems. The shape can
        /// pick a submesh by material index, and a merge renumbers them.
        /// </summary>
        [Test]
        public void AParticleSystemThatUsesTheSlotRefusesWithParticleSystemUsesSlot()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var other = AddSkinnedRenderer(root, "Other", NewOpaque());
            var particles = AddParticleSystem(root, body);

            var outcomes = CaptureUses(root);

            foreach (var outcome in OutcomesOf(outcomes, body))
            {
                AssertRefused(outcome, MergeUseRefusal.ParticleSystemUsesSlot);
            }

            AssertCaptured(OutcomesOf(outcomes, other).Single());
            foreach (var outcome in OutcomesOf(
                outcomes, particles.GetComponent<ParticleSystemRenderer>()))
            {
                AssertRefused(outcome, MergeUseRefusal.UnsupportedRenderer);
            }
        }

        // --- Falsifier 9: a particle check that ignores the shape module switch. A disabled shape module emits from its default shape, so it does not refuse. ---
        [Test]
        public void AParticleSystemWithItsShapeModuleOffDoesNotRefuse()
        {
            var root = NewRoot();
            var body = AddSkinnedRenderer(root, "Body", NewOpaque());
            AddParticleSystem(root, body, shapeEnabled: false);

            var outcomes = CaptureUses(root);

            AssertCaptured(OutcomesOf(outcomes, body).Single());
        }
    }
}
