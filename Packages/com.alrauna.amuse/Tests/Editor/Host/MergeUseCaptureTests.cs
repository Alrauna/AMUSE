using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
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
    /// the capture. Every fixture uses the installed lilToon 2.4.1 rows
    /// through their pinned GUIDs. A fresh opaque material on a mesh of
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
            var controller =
                Track(new AnimatorController { name = "MergeUseGraph" });
            controller.AddLayer("Merge");
            Track(controller.layers[0].stateMachine);
            foreach (var clip in clips)
            {
                controller.layers[0].stateMachine
                    .AddState("State" + clip.name).motion = clip;
            }

            return CommittedControllerGraph.Enumerate(
                root, new StubBindings(controller));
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

        /// <summary>
        /// Catches a capture that keys the header on table values, which
        /// would never let two colors share a group, and a capture that
        /// drops the table value of a differing color.
        /// </summary>
        [Test]
        public void TwoSlotsWithDifferentColorsCaptureDifferentTableValuesAndEqualHeaders()
        {
            var (red, blue) = CaptureTwoSlots(
                NewOpaque(Color.red), NewOpaque(Color.blue));

            Assert.That(
                red.TableValues["_Color"],
                Is.EqualTo(MergeValue.Vector(Color.red)));
            Assert.That(
                blue.TableValues["_Color"],
                Is.EqualTo(MergeValue.Vector(Color.blue)));
            Assert.That(red.HeaderKey, Is.EqualTo(blue.HeaderKey));
            Assert.That(red.LiveValueKey, Is.Not.EqualTo(blue.LiveValueKey));
            Assert.That(red.ShaderRowName, Is.EqualTo(
                LilToonSourceAttestation.SupportedShaderName));
        }

        /// <summary>
        /// Catches a capture that numbers the uses per renderer, or that
        /// records the wrong submesh, mesh, path or UV0 width.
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
            Assert.That(last.Uv0Dimension, Is.EqualTo(2));
            var second = AssertCaptured(outcomes[1]);
            Assert.That(second.SubmeshIndex, Is.EqualTo(1));
            Assert.That(
                second.MeshInstanceId,
                Is.EqualTo(body.sharedMesh.GetInstanceID()));
        }

        /// <summary>
        /// Catches a texture binding that drops the tiling, or that keys
        /// the texture by name instead of its identity and size.
        /// </summary>
        [Test]
        public void ATextureBindingRecordsTheTextureItsSizeAndItsTiling()
        {
            var texture = Track(new Texture2D(8, 4, TextureFormat.RGBA32, true)
            {
                filterMode = FilterMode.Point,
                wrapMode = UnityEngine.TextureWrapMode.Clamp,
            });
            var material = NewOpaque();
            material.SetTexture("_MainTex", texture);
            material.SetTextureScale("_MainTex", new Vector2(2f, 3f));
            material.SetTextureOffset("_MainTex", new Vector2(0.25f, 0.5f));
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", material);

            var use = AssertCaptured(CaptureUses(root).Single());

            var binding = use.Textures["_MainTex"];
            Assert.That(binding.TextureInstanceId, Is.EqualTo(texture.GetInstanceID()));
            Assert.That(binding.Width, Is.EqualTo(8));
            Assert.That(binding.Height, Is.EqualTo(4));
            Assert.That(binding.MipCount, Is.EqualTo(texture.mipmapCount));
            Assert.That(binding.Format, Is.EqualTo(texture.graphicsFormat));
            Assert.That(binding.Sampler.Filter, Is.EqualTo(FilterMode.Point));
            Assert.That(binding.Sampler.WrapU, Is.EqualTo(UnityEngine.TextureWrapMode.Clamp));
            Assert.That(
                binding.ScaleOffset,
                Is.EqualTo(MergeValue.Vector(new Vector4(2f, 3f, 0.25f, 0.5f))));
            Assert.That(use.TableValues.ContainsKey("_MainTex"), Is.False);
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

        // --- Falsifier 5: a header that skips the render state values. Two materials differing only in _Cull have different headers, and _Cull is no table value. ---
        [Test]
        public void TheCullValueEntersTheHeaderAndNotTheTable()
        {
            var culled = NewOpaque();
            culled.SetFloat("_Cull", (float)CullMode.Off);

            var (plain, off) = CaptureTwoSlots(NewOpaque(), culled);

            Assert.That(plain.HeaderKey, Is.Not.EqualTo(off.HeaderKey));
            Assert.That(off.TableValues.ContainsKey("_Cull"), Is.False);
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

        // --- Falsifier 8: a record that keeps a live Unity reference or a mutable collection. ---
        [Test]
        public void TheCapturedRecordsHoldNoLiveReferenceAndNoMutableCollection()
        {
            foreach (var type in new[]
                {
                    typeof(CapturedMergeUse), typeof(CapturedTextureBinding),
                })
            {
                foreach (var field in type.GetFields(
                    BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic))
                {
                    Assert.That(
                        typeof(UnityEngine.Object).IsAssignableFrom(
                            field.FieldType),
                        Is.False,
                        type.Name + "." + field.Name);
                    foreach (var argument in field.FieldType.IsGenericType
                        ? field.FieldType.GetGenericArguments()
                        : Type.EmptyTypes)
                    {
                        Assert.That(
                            typeof(UnityEngine.Object).IsAssignableFrom(argument),
                            Is.False,
                            type.Name + "." + field.Name);
                    }
                }
            }

            var (use, _) = CaptureTwoSlots(NewOpaque(), NewOpaque());
            Assert.That(
                ((ICollection<KeyValuePair<string, MergeValue>>)use.TableValues)
                    .IsReadOnly,
                Is.True);
            Assert.That(
                ((ICollection<KeyValuePair<string, CapturedTextureBinding>>)
                    use.Textures).IsReadOnly,
                Is.True);
            Assert.That(
                ((ICollection<string>)use.AnimatedPropertyNames).IsReadOnly,
                Is.True);
            Assert.That(
                ((ICollection<string>)use.PropertyBlockNames).IsReadOnly,
                Is.True);
        }

        // --- animation -----------------------------------------------------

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
            Assert.That(
                AssertCaptured(outcomes[1]).SwappedSlots, Is.EqualTo(new[] { 0 }),
                "every use of the renderer names the swapped slot");
        }

        // --- Falsifier 15: a capture that keeps the swap keys but not the swap targets, or that admits a renderer whose slot swaps to a material the merge model does not admit. That material may read UV0.zw. ---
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
            Assert.That(
                evidence.TableValues["_Color"],
                Is.EqualTo(MergeValue.Vector(Color.green)),
                "the target evidence holds the target's own values");
            Assert.That(use.MaterialInstanceId, Is.Not.EqualTo(target.GetInstanceID()));
            Assert.That(AssertCaptured(outcomes[1]).SwapKeys, Is.Empty);
            Assert.That(AssertCaptured(outcomes[2]).SwapTargets, Is.Empty);
            Assert.That(
                AssertCaptured(outcomes[1]).UnadmittedSlots, Is.EqualTo(new[] { 2 }),
                "a slot that swaps to a material the model does not admit counts as unadmitted");
        }

        // --- Falsifier 12: a capture that names only the captured slots, so the planner writes an ID on a renderer whose other material may read UV0.zw. ---
        [Test]
        public void EveryUseListsTheSlotsWhoseMaterialTheModelDoesNotAdmit()
        {
            var root = NewRoot();
            AddSkinnedRenderer(
                root,
                "Body",
                NewOpaque(),
                Track(new Material(Shader.Find("Standard"))),
                null);

            var outcomes = CaptureUses(root);

            Assert.That(
                AssertCaptured(outcomes[0]).UnadmittedSlots,
                Is.EqualTo(new[] { 1, 2 }),
                "an unattested material and an empty slot both count");
        }

        // --- Falsifier 13: a capture that records the use's own value, or the first slot that has the property, as the default. The animator takes it from slot 0, zero when slot 0 lacks it, and nothing is known for an empty slot 0 or a tiling vector. ---
        [Test]
        public void EveryUseRecordsTheSlotZeroDefaultOfEachAnimatedProperty()
        {
            var root = NewRoot();
            var slotZero = NewOpaque(Color.blue);
            slotZero.SetFloat("_Cutoff", 0.3f);
            AddSkinnedRenderer(root, "Body", slotZero, NewOpaque(Color.red));
            AddSkinnedRenderer(
                root, "Plain", Track(new Material(Shader.Find("Unlit/Texture"))),
                NewOpaque(Color.red));
            AddSkinnedRenderer(root, "Empty", null, NewOpaque(Color.red));
            var clip = NewClip("Defaults");
            foreach (var path in new[] { "Body", "Plain", "Empty" })
            {
                AnimateFloat(clip, path, typeof(SkinnedMeshRenderer), "material._Color.r");
            }

            AnimateFloat(clip, "Body", typeof(SkinnedMeshRenderer), "material._Cutoff");
            AnimateFloat(clip, "Body", typeof(SkinnedMeshRenderer), "material._MainTex_ST.x");

            var outcomes = CaptureUses(root, GraphOf(root, clip));

            foreach (var index in new[] { 0, 1 })
            {
                var body = AssertCaptured(outcomes[index]);
                Assert.That(
                    body.SlotZeroValues,
                    Is.EquivalentTo(new Dictionary<string, MergeValue>
                    {
                        ["_Color"] = MergeValue.Vector(Color.blue),
                        ["_Cutoff"] = MergeValue.Float(0.3f),
                    }),
                    "the defaults come from slot 0, never from the use");
                Assert.That(body.SlotZeroLacks, Is.Empty);
            }

            var plain = AssertCaptured(outcomes[3]);
            Assert.That(plain.SlotZeroValues, Is.Empty);
            Assert.That(plain.SlotZeroLacks, Is.EqualTo(new[] { "_Color" }),
                "a slot 0 without the property gives zero");
            var empty = AssertCaptured(outcomes[5]);
            Assert.That(empty.SlotZeroValues, Is.Empty);
            Assert.That(empty.SlotZeroLacks, Is.Empty,
                "an empty slot 0 gives no known default");
        }

        // --- Falsifier 14: a capture that compares curves by property name only, or that names only the captured slots as readers. Per-ID uniforms need renderers with identical curves, clip by clip, and no other slot that reads the property. ---
        [Test]
        public void EveryUseRecordsItsCurvesAndTheSlotsThatReadEachAnimatedProperty()
        {
            var root = NewRoot();
            AddSkinnedRenderer(
                root, "Body", NewOpaque(Color.red),
                Track(new Material(Shader.Find("Unlit/Texture"))),
                Track(new Material(Shader.Find("Unlit/Color"))),
                null);
            AddSkinnedRenderer(root, "Hair", NewOpaque(Color.red));
            AddSkinnedRenderer(root, "Face", NewOpaque(Color.red));
            var first = NewClip("First");
            AnimateFloat(first, "Body", typeof(SkinnedMeshRenderer), "material._Color.r", 0.5f);
            AnimateFloat(first, "Hair", typeof(SkinnedMeshRenderer), "material._Color.r", 0.5f);
            AnimateFloat(first, "Face", typeof(SkinnedMeshRenderer), "material._Color.r", 0.7f);
            var second = NewClip("Second");
            AnimateFloat(second, "Body", typeof(SkinnedMeshRenderer), "material._Color.g", 0.2f);
            AnimateFloat(second, "Hair", typeof(SkinnedMeshRenderer), "material._Color.g", 0.2f);
            AnimateFloat(second, "Face", typeof(SkinnedMeshRenderer), "material._Color.g", 0.2f);

            var outcomes = CaptureUses(root, GraphOf(root, first, second));

            var body = AssertCaptured(outcomes[0]);
            var hair = AssertCaptured(outcomes[4]);
            var face = AssertCaptured(outcomes[5]);
            Assert.That(body.AnimatedCurveSignatures["_Color"], Is.Not.Empty);
            Assert.That(
                hair.AnimatedCurveSignatures["_Color"],
                Is.EqualTo(body.AnimatedCurveSignatures["_Color"]),
                "identical curves on two paths give one signature");
            Assert.That(
                face.AnimatedCurveSignatures["_Color"],
                Is.Not.EqualTo(body.AnimatedCurveSignatures["_Color"]),
                "another key value gives another signature");
            Assert.That(
                body.SlotsReadingAnimated["_Color"], Is.EqualTo(new[] { 0, 2 }),
                "a refused slot whose material declares the property reads it too");
            Assert.That(hair.SlotsReadingAnimated["_Color"], Is.EqualTo(new[] { 0 }));
        }

        /// <summary>
        /// Catches a capture that drops the base vertex of a submesh, or
        /// that counts the bytes of one vertex stream only. The planner
        /// counts split vertices and the widened UV0 from these facts.
        /// </summary>
        [Test]
        public void EachUseRecordsItsSubmeshVerticesAndTheVertexBytes()
        {
            var mesh = Track(new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up,
                    Vector3.zero, Vector3.right, Vector3.up,
                },
                uv = new Vector2[6],
            });
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 0, 2, 1 }, 1, true, 3);
            var root = NewRoot();
            var renderer = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            renderer.sharedMesh = mesh;

            var outcomes = CaptureUses(root);

            var second = AssertCaptured(outcomes[1]);
            Assert.That(second.SubmeshVertices, Is.EqualTo(new[] { 3, 4, 5 }));
            Assert.That(second.VertexCount, Is.EqualTo(6));
            Assert.That(second.Uv0Bytes, Is.EqualTo(8));
            Assert.That(
                second.VertexBytes,
                Is.EqualTo(Enumerable.Range(0, mesh.vertexBufferCount)
                    .Sum(mesh.GetVertexBufferStride)));
            Assert.That(second.VertexBytes, Is.EqualTo(20));
            Assert.That(second.IndexCount, Is.EqualTo(6),
                "the index count covers every submesh of the mesh");
            Assert.That(second.IndexBytes, Is.EqualTo(2));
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

        /// <summary>
        /// Catches a remainder key that leaves out undeclared saved
        /// values, so a stale fallback value could differ inside a
        /// generated group. A fallback name leaves only the non-fallback
        /// remainder equal.
        /// </summary>
        [Test]
        public void AStaleFallbackValueTheRowDoesNotDeclareEntersOnlyTheFullRemainderKey()
        {
            var (low, high) = CaptureTwoSlots(
                NewConvertedOpaque(0.2f), NewConvertedOpaque(0.9f));

            Assert.That(low.RemainderKey, Is.Not.EqualTo(high.RemainderKey));
            Assert.That(
                low.NonFallbackRemainderKey,
                Is.EqualTo(high.NonFallbackRemainderKey));
            Assert.That(low.TableValues.ContainsKey("_Glossiness"), Is.False,
                "fixture precondition: lilToon does not declare it");
        }

        /// <summary>
        /// Catches a remainder key that keeps table values, which would
        /// stop every generated group.
        /// </summary>
        [Test]
        public void ADifferentTableValueLeavesBothRemainderKeysEqual()
        {
            var (red, blue) = CaptureTwoSlots(
                NewOpaque(Color.red), NewOpaque(Color.blue));

            Assert.That(red.RemainderKey, Is.EqualTo(blue.RemainderKey));
            Assert.That(
                red.NonFallbackRemainderKey,
                Is.EqualTo(blue.NonFallbackRemainderKey));
        }

        /// <summary>
        /// Catches a remainder key that leaves out the override tags,
        /// which the merged material copies from its ID 0 use.
        /// </summary>
        [Test]
        public void ADifferentOverrideTagEntersBothRemainderKeys()
        {
            var tagged = NewOpaque();
            tagged.SetOverrideTag("AmuseProbeTag", "A");
            var (first, second) = CaptureTwoSlots(tagged, NewOpaque());

            Assert.That(first.RemainderKey, Is.Not.EqualTo(second.RemainderKey));
            Assert.That(
                first.NonFallbackRemainderKey,
                Is.Not.EqualTo(second.NonFallbackRemainderKey));
        }

        /// <summary>
        /// --- Falsifier 1: a remainder key that keeps the textures of the
        /// row. The planner routes every texture itself (spec 6.6), so a
        /// different main texture or tiling must leave both remainder
        /// keys equal, or no texture route could ever merge. ---
        /// </summary>
        [Test]
        public void ADifferentTextureOrTilingLeavesBothRemainderKeysEqual()
        {
            var first = NewOpaque();
            var second = NewOpaque();
            first.SetTexture("_MainTex", Track(new Texture2D(4, 4)));
            second.SetTexture("_MainTex", Track(new Texture2D(4, 4)));
            second.SetTextureScale("_MainTex", new Vector2(2f, 2f));

            var (one, two) = CaptureTwoSlots(first, second);

            Assert.That(
                one.Textures["_MainTex"].TextureInstanceId,
                Is.Not.EqualTo(two.Textures["_MainTex"].TextureInstanceId),
                "fixture precondition: the textures differ");
            Assert.That(one.RemainderKey, Is.EqualTo(two.RemainderKey));
            Assert.That(
                one.NonFallbackRemainderKey,
                Is.EqualTo(two.NonFallbackRemainderKey));
            Assert.That(one.Textures["_MainTex"].Dimension,
                Is.EqualTo(UnityEngine.Rendering.TextureDimension.Tex2D));
        }

        /// <summary>
        /// Catches a capture that bounds a split vertex by its vertex
        /// streams only (H8). A skinned mesh with blend shapes states the
        /// bone weight record, a count byte and 8 bytes per weight for
        /// the most bones of a vertex, and 40 bytes per blend shape
        /// frame. A mesh without either states 0.
        /// </summary>
        [Test]
        public void EachUseBoundsTheBoneWeightAndBlendShapeBytesOfAVertexCopy()
        {
            var root = NewRoot();
            var renderer = AddSkinnedRenderer(root, "Body", NewOpaque(), NewOpaque());
            var plain = AssertCaptured(CaptureUses(root)[0]);
            var mesh = renderer.sharedMesh;
            var weights = new byte[mesh.vertexCount];
            var weightList = new List<BoneWeight1>();
            for (var vertex = 0; vertex < weights.Length; vertex++)
            {
                weights[vertex] = (byte)(vertex == 0 ? 2 : 1);
                weightList.Add(new BoneWeight1 { boneIndex = 0, weight = vertex == 0 ? 0.5f : 1f });
                if (vertex == 0)
                {
                    weightList.Add(new BoneWeight1 { boneIndex = 0, weight = 0.5f });
                }
            }

            using (var bonesPerVertex = new Unity.Collections.NativeArray<byte>(
                weights, Unity.Collections.Allocator.Temp))
            using (var boneWeights = new Unity.Collections.NativeArray<BoneWeight1>(
                weightList.ToArray(), Unity.Collections.Allocator.Temp))
            {
                mesh.SetBoneWeights(bonesPerVertex, boneWeights);
            }

            mesh.bindposes = new[] { Matrix4x4.identity };
            var delta = new Vector3[mesh.vertexCount];
            mesh.AddBlendShapeFrame("first", 50f, delta, null, null);
            mesh.AddBlendShapeFrame("first", 100f, delta, null, null);
            mesh.AddBlendShapeFrame("second", 100f, delta, null, null);

            var skinned = AssertCaptured(CaptureUses(root)[0]);

            Assert.That(plain.BoneWeightBytes, Is.EqualTo(0));
            Assert.That(plain.BlendShapeBytes, Is.EqualTo(0));
            Assert.That(skinned.BoneWeightBytes, Is.EqualTo(32 + 1 + 8 * 2));
            Assert.That(skinned.BlendShapeBytes, Is.EqualTo(40 * 3));
            Assert.That(skinned.SubmeshCount, Is.EqualTo(2));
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

        /// <summary>
        /// Catches a row gate that names every refusal unattested. An
        /// attested row outside the lilToon 2.4.1 model has no merge
        /// model.
        /// </summary>
        [Test]
        public void AnAttestedRowWithoutAMergeModelRefusesWithNoMergeModel()
        {
            var poiyomi = Track(new Material(LoadShaderOfGuid(
                PoiyomiSourceAttestation.CanonicalShaderGuid)));
            var multi = Track(new Material(
                LoadLilToonPackageShader("ltsmulti.shader")));
            var root = NewRoot();
            AddSkinnedRenderer(root, "Body", poiyomi, multi);

            var outcomes = CaptureUses(root);

            AssertRefused(outcomes[0], MergeUseRefusal.NoMergeModel);
            AssertRefused(outcomes[1], MergeUseRefusal.NoMergeModel);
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
