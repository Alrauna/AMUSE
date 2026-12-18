using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Characterization of what Unity shows when an
    /// <see cref="Animator"/> drives a material color on a renderer with
    /// several materials. The core facts run on a mesh renderer and on
    /// a skinned mesh renderer. Each test evaluates a real
    /// <see cref="AnimatorController"/> in edit mode with
    /// <see cref="Animator.Rebind"/> and <see cref="Animator.Update"/>,
    /// asserts the state the animator reached, renders the renderer,
    /// and compares every pixel with a reference render of static
    /// lilToon 2.4.1 materials that hold the expected colors. A
    /// precondition checks that the expected render differs from the
    /// render of the plausible wrong belief by far more than 1, so a
    /// pass tells the two apart. Measured on Unity 6000.0.67f1. The
    /// facts feed <see cref="PinnedSemantics.Measured"/>. Spec section
    /// 6.7.
    /// </summary>
    public sealed class MergeAnimatedPropertySemanticsTests
    {
        private const string Property = "_Color";
        private const string Parameter = "On";
        private const string OffState = "Off";
        private const string OnState = "On";
        private const string BodyPath = "body";

        private static readonly Color SlotZeroColor =
            new Color(0.8f, 0.25f, 0.2f, 1f);
        private static readonly Color SlotOneColor =
            new Color(0.2f, 0.75f, 0.3f, 1f);
        private static readonly Color SlotTwoColor =
            new Color(0.9f, 0.85f, 0.1f, 1f);
        private static readonly Color AnimatedColor =
            new Color(0.25f, 0.3f, 0.85f, 1f);

        private readonly List<Object> _tracked = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var tracked in _tracked)
            {
                if (tracked != null)
                {
                    Object.DestroyImmediate(tracked);
                }
            }

            _tracked.Clear();
        }

        // --- the facts -----------------------------------------------------

        /// <summary>
        /// Refutes the belief that a material curve reaches only the
        /// first material, which would leave the second slot on its own
        /// value while the state runs.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteDefaultsOnShowsTheAnimatedValueOnEverySlotWhileTheStateIsActive(
            bool skinned)
        {
            var expected = RenderStatic(
                NewLilToon(AnimatedColor), NewLilToon(AnimatedColor));
            var firstSlotOnly = RenderStatic(
                NewLilToon(AnimatedColor), NewLilToon(SlotOneColor));
            var rig = NewRig(true, skinned,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();
            rig.Enter(true);

            rig.AssertState(OnState);
            AssertRendersAs(rig, expected, firstSlotOnly,
                "the animated value reaches every slot");
            Assert.That(PinnedSemantics.Measured.AnimatedValueReachesEverySlot,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that each slot shows its own value until
        /// the animated state first runs. The animator writes the value
        /// of slot 0 to every slot on its first evaluation.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteDefaultsOnShowsTheSlotZeroValueOnEverySlotBeforeTheStateFirstRuns(
            bool skinned)
        {
            var expected = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotZeroColor));
            var ownValues = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));
            var rig = NewRig(true, skinned,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();

            rig.AssertState(OffState);
            AssertRendersAs(rig, expected, ownValues,
                "the slot 0 value shows on every slot before any curve runs");
            Assert.That(
                PinnedSemantics.Measured.WriteDefaultsOnShowsTheDefaultBeforeTheFirstWrite,
                Is.True);
            Assert.That(PinnedSemantics.Measured.DefaultComesFromSlotZero,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that write defaults restores each slot to
        /// its own value. Unity restores one captured default, the
        /// value of slot 0, to every slot.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteDefaultsOnRestoresTheSlotZeroValueToEverySlotAfterTheStateExits(
            bool skinned)
        {
            var expected = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotZeroColor));
            var ownValues = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));
            var rig = NewRig(true, skinned,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();
            rig.Enter(true);
            rig.AssertState(OnState);
            rig.Enter(false);

            rig.AssertState(OffState);
            AssertRendersAs(rig, expected, ownValues,
                "the restored default is the slot 0 value on every slot");
            Assert.That(PinnedSemantics.Measured.WriteDefaultsOnRestoresTheDefault,
                Is.True);
            Assert.That(PinnedSemantics.Measured.DefaultComesFromSlotZero,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that write defaults off leaves every slot
        /// on its own value until a curve writes. The first evaluation
        /// writes the value of slot 0 to every slot even here.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteDefaultsOffShowsTheSlotZeroValueOnEverySlotBeforeAnyWrite(
            bool skinned)
        {
            var expected = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotZeroColor));
            var ownValues = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));
            var rig = NewRig(false, skinned,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();

            rig.AssertState(OffState);
            AssertRendersAs(rig, expected, ownValues,
                "the slot 0 value shows on every slot before any write");
            Assert.That(
                PinnedSemantics.Measured.WriteDefaultsOffShowsTheDefaultBeforeTheFirstWrite,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that leaving the state restores anything
        /// under write defaults off. Every slot keeps the last
        /// animated value.
        /// </summary>
        [TestCase(false)]
        [TestCase(true)]
        public void WriteDefaultsOffKeepsTheAnimatedValueOnEverySlotAfterTheStateExits(
            bool skinned)
        {
            var expected = RenderStatic(
                NewLilToon(AnimatedColor), NewLilToon(AnimatedColor));
            var restored = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotZeroColor));
            var rig = NewRig(false, skinned,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();
            rig.Enter(true);
            rig.AssertState(OnState);
            rig.Enter(false);

            rig.AssertState(OffState);
            AssertRendersAs(rig, expected, restored,
                "every slot keeps the last animated value");
            Assert.That(
                PinnedSemantics.Measured.WriteDefaultsOffKeepsTheLastWrittenValue,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that a slot whose material lacks the
        /// property breaks the binding or receives a value. The slot
        /// with the property follows the animation, and the other slot
        /// keeps its own render in every state.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ASecondSlotWithoutThePropertyKeepsItsOwnRenderInEveryState(
            bool writeDefaults)
        {
            var atRest = RenderStatic(
                NewLilToon(SlotZeroColor), NewWithoutProperty());
            var animated = RenderStatic(
                NewLilToon(AnimatedColor), NewWithoutProperty());
            var rig = NewRig(writeDefaults, false,
                NewLilToon(SlotZeroColor), NewWithoutProperty());

            rig.Start();
            rig.AssertState(OffState);
            AssertRendersAs(rig, atRest, animated,
                "before any write the first slot shows its own value");

            rig.Enter(true);
            rig.AssertState(OnState);
            AssertRendersAs(rig, animated, atRest,
                "the curve reaches the slot that has the property");

            rig.Enter(false);
            rig.AssertState(OffState);
            AssertRendersAs(rig, writeDefaults ? atRest : animated,
                writeDefaults ? animated : atRest,
                "after the exit the slot without the property is unchanged");
            Assert.That(
                PinnedSemantics.Measured.SlotWithoutThePropertyIsUntouched,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that the captured slot 0 default reaches
        /// every renderer under the animator. A renderer that no curve
        /// of the property binds gets no write, so each of its slots
        /// shows its own value, before any write and while the other
        /// renderer's state is active.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ARendererThatNoCurveBindsShowsTheOwnValueOfEverySlot(
            bool writeDefaults)
        {
            var ownValues = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));
            var slotZeroDefault = RenderStatic(
                NewLilToon(SlotZeroColor), NewLilToon(SlotZeroColor));
            var animated = RenderStatic(
                NewLilToon(AnimatedColor), NewLilToon(AnimatedColor));
            var rig = NewRig(writeDefaults, false,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));
            var unbound = AddUnboundRenderer(rig,
                NewLilToon(SlotZeroColor), NewLilToon(SlotOneColor));

            rig.Start();
            rig.AssertState(OffState);
            AssertRendersAlone(unbound, rig.Renderer, ownValues,
                slotZeroDefault,
                "before any write the unbound slots show their own values");

            rig.Enter(true);
            rig.AssertState(OnState);
            AssertRendersAlone(rig.Renderer, unbound, animated, ownValues,
                "fixture precondition: the bound renderer is animated");
            AssertRendersAlone(unbound, rig.Renderer, ownValues,
                slotZeroDefault,
                "while the other renderer is animated the unbound slots" +
                " show their own values");
            Assert.That(unbound.HasPropertyBlock(), Is.False,
                "the animator writes no block to an unbound renderer");
            Assert.That(
                PinnedSemantics.Measured.RendererWithoutACurveShowsOwnValues,
                Is.True);
        }

        /// <summary>
        /// Refutes the belief that Unity captures the default from the
        /// first material that has the property. When slot 0 lacks it,
        /// the captured default is zero, and every slot that has the
        /// property shows zero whenever no curve writes it.
        /// </summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ASlotZeroWithoutThePropertyMakesZeroTheDefaultOfEverySlot(
            bool writeDefaults)
        {
            var zero = RenderStatic(
                NewWithoutProperty(),
                NewLilToon(Color.clear),
                NewLilToon(Color.clear));
            var firstWithTheProperty = RenderStatic(
                NewWithoutProperty(),
                NewLilToon(SlotOneColor),
                NewLilToon(SlotOneColor));
            var rig = NewRig(writeDefaults, false,
                NewWithoutProperty(),
                NewLilToon(SlotOneColor),
                NewLilToon(SlotTwoColor));

            rig.Start();

            rig.AssertState(OffState);
            AssertRendersAs(rig, zero, firstWithTheProperty,
                "the default is zero when slot 0 lacks the property");
            if (writeDefaults)
            {
                rig.Enter(true);
                rig.AssertState(OnState);
                rig.Enter(false);
                rig.AssertState(OffState);
                AssertRendersAs(rig, zero, firstWithTheProperty,
                    "the restored default is zero when slot 0 lacks the" +
                    " property");
            }

            Assert.That(
                PinnedSemantics.Measured.SlotZeroWithoutThePropertyGivesZero,
                Is.True);
        }

        // --- fixture -------------------------------------------------------

        /// <summary>
        /// One animated renderer. The controller has an off state with
        /// an empty clip, which is the default state, and an on state
        /// whose clip sets the color on every channel. A bool
        /// parameter moves between them with no exit time and no
        /// blend.
        /// </summary>
        private sealed class Rig
        {
            internal Animator Animator;
            internal Renderer Renderer;

            /// <summary>
            /// Binds the animator and runs its first evaluation. The
            /// fixture never sets a property block, so any block after
            /// this call is the animator's write.
            /// </summary>
            internal void Start()
            {
                Assert.That(Renderer.HasPropertyBlock(), Is.False,
                    "fixture precondition: no block before the animator" +
                    " binds");
                Animator.Rebind();
                Animator.Update(0f);
                Assert.That(Animator.isInitialized, Is.True,
                    "the animator must bind in edit mode");
            }

            /// <summary>
            /// Sets the parameter and evaluates twice: the first update
            /// takes the transition and the second one evaluates the
            /// new state alone.
            /// </summary>
            internal void Enter(bool on)
            {
                Animator.SetBool(Parameter, on);
                Animator.Update(1f / 60f);
                Animator.Update(1f / 60f);
            }

            internal void AssertState(string state)
            {
                Assert.That(
                    Animator.GetCurrentAnimatorStateInfo(0).IsName(state),
                    Is.True,
                    "the animator must have evaluated into " + state);
                Assert.That(Animator.IsInTransition(0), Is.False);
            }
        }

        /// <summary>
        /// Builds the rig on a mesh renderer, or on a skinned mesh
        /// renderer without bones, which avatars use most.
        /// </summary>
        private Rig NewRig(
            bool writeDefaults, bool skinned, params Material[] materials)
        {
            var root = Track(new GameObject("AMUSE animated property rig"));
            var animator = root.AddComponent<Animator>();
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var body = new GameObject(BodyPath);
            body.transform.SetParent(root.transform, false);
            var mesh = Track(NewStripMesh(materials.Length));
            Renderer renderer;
            if (skinned)
            {
                var skinnedRenderer = body.AddComponent<SkinnedMeshRenderer>();
                skinnedRenderer.sharedMesh = mesh;
                renderer = skinnedRenderer;
            }
            else
            {
                body.AddComponent<MeshFilter>().sharedMesh = mesh;
                renderer = body.AddComponent<MeshRenderer>();
            }

            renderer.sharedMaterials = materials;

            var controller = Track(new AnimatorController());
            controller.AddParameter(
                Parameter, AnimatorControllerParameterType.Bool);
            controller.AddLayer("Base");
            var machine = controller.layers[0].stateMachine;
            var off = machine.AddState(OffState);
            off.motion = Track(new AnimationClip { name = "off" });
            off.writeDefaultValues = writeDefaults;
            var on = machine.AddState(OnState);
            on.motion = Track(NewColorClip(renderer.GetType(), AnimatedColor));
            on.writeDefaultValues = writeDefaults;
            machine.defaultState = off;
            AddInstantTransition(off, on, AnimatorConditionMode.If);
            AddInstantTransition(on, off, AnimatorConditionMode.IfNot);
            animator.runtimeAnimatorController = controller;

            return new Rig { Animator = animator, Renderer = renderer };
        }

        /// <summary>
        /// Adds a second mesh renderer under the rig's animator, on its
        /// own path, that no clip of the controller names.
        /// </summary>
        private Renderer AddUnboundRenderer(Rig rig, params Material[] materials)
        {
            var other = new GameObject("other");
            other.transform.SetParent(rig.Animator.transform, false);
            other.AddComponent<MeshFilter>().sharedMesh =
                Track(NewStripMesh(materials.Length));
            var renderer = other.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            return renderer;
        }

        private static void AddInstantTransition(
            AnimatorState from,
            AnimatorState to,
            AnimatorConditionMode mode)
        {
            var transition = from.AddTransition(to);
            transition.AddCondition(mode, 0f, Parameter);
            transition.hasExitTime = false;
            transition.duration = 0f;
        }

        private static AnimationClip NewColorClip(
            System.Type rendererType, Color color)
        {
            var clip = new AnimationClip { name = "color" };
            var channels = new[] { "r", "g", "b", "a" };
            for (var channel = 0; channel < channels.Length; channel++)
            {
                clip.SetCurve(BodyPath, rendererType,
                    "material." + Property + "." + channels[channel],
                    AnimationCurve.Constant(0f, 1f, color[channel]));
            }

            return clip;
        }

        private Material NewLilToon(Color color)
        {
            var path = AssetDatabase.GUIDToAssetPath(
                LilToonSourceAttestation.SupportedShaderGuid);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the installed lilToon shader must" +
                " load by its pinned GUID");
            var material = Track(new Material(shader));
            material.SetColor(Property, color);
            return material;
        }

        /// <summary>
        /// A built-in unlit material. Every lilToon row declares the
        /// color, so a slot without it needs another shader.
        /// </summary>
        private Material NewWithoutProperty()
        {
            var shader = Shader.Find("Unlit/Texture");
            Assert.That(shader, Is.Not.Null,
                "fixture precondition: the built-in unlit shader loads");
            var material = Track(new Material(shader));
            Assert.That(material.HasProperty(Property), Is.False,
                "fixture precondition: this material lacks the property");
            return material;
        }

        /// <summary>
        /// Renders static materials on the same strip mesh. Call it
        /// before the rig exists, because the camera draws every
        /// renderer in the scene.
        /// </summary>
        private Color32[] RenderStatic(params Material[] materials)
        {
            var reference = new GameObject("AMUSE static reference");
            try
            {
                reference.AddComponent<MeshFilter>().sharedMesh =
                    Track(NewStripMesh(materials.Length));
                var renderer = reference.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = materials;
                return AtlasEndToEndTests.RenderQuad(renderer);
            }
            finally
            {
                Object.DestroyImmediate(reference);
            }
        }

        private static void AssertRendersAs(
            Rig rig,
            Color32[] expected,
            Color32[] wrongBelief,
            string message)
        {
            AssertRendersAs(rig.Renderer, expected, wrongBelief, message);
        }

        /// <summary>
        /// Renders <paramref name="visible"/> with
        /// <paramref name="hidden"/> disabled, then enables both again.
        /// No animator update runs in between.
        /// </summary>
        private static void AssertRendersAlone(
            Renderer visible,
            Renderer hidden,
            Color32[] expected,
            Color32[] wrongBelief,
            string message)
        {
            hidden.enabled = false;
            try
            {
                AssertRendersAs(visible, expected, wrongBelief, message);
            }
            finally
            {
                hidden.enabled = true;
            }
        }

        private static void AssertRendersAs(
            Renderer renderer,
            Color32[] expected,
            Color32[] wrongBelief,
            string message)
        {
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expected, wrongBelief),
                Is.GreaterThan(20),
                "fixture precondition: the expected render and the wrong" +
                " belief must differ clearly");
            Assert.That(
                AtlasEndToEndTests.LargestChannelDifference(
                    expected, AtlasEndToEndTests.RenderQuad(renderer)),
                Is.LessThanOrEqualTo(1),
                message);
        }

        /// <summary>
        /// The unit quad cut into one vertical strip per slot, two
        /// triangles each, so every slot covers its own strip.
        /// </summary>
        private static Mesh NewStripMesh(int slots)
        {
            var vertices = new List<Vector3>();
            for (var column = 0; column <= slots; column++)
            {
                var x = (float)column / slots;
                vertices.Add(new Vector3(x, 0f, 0f));
                vertices.Add(new Vector3(x, 1f, 0f));
            }

            var mesh = new Mesh
            {
                vertices = vertices.ToArray(),
                uv = vertices
                    .Select(vertex => new Vector2(vertex.x, vertex.y))
                    .ToArray(),
                subMeshCount = slots,
            };
            for (var slot = 0; slot < slots; slot++)
            {
                var bottomLeft = slot * 2;
                mesh.SetTriangles(new[]
                {
                    bottomLeft, bottomLeft + 1, bottomLeft + 2,
                    bottomLeft + 1, bottomLeft + 3, bottomLeft + 2,
                }, slot);
            }

            mesh.RecalculateNormals();
            return mesh;
        }

        private T Track<T>(T tracked) where T : Object
        {
            _tracked.Add(tracked);
            return tracked;
        }
    }
}
