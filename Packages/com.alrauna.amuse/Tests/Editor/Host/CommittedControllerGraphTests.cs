using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Tests.Editor.Shared;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class CommittedControllerGraphTests
    {
        // The real arm drives the enumeration through the real NDMF
        // generic bindings singleton. The real bindings read innate
        // controllers from Animator components, so the real arm
        // attaches the controller to a root Animator. The stub arm
        // keeps the original fixture shape with no Animator.
        private static IPlatformAnimatorBindings Bindings(
            GameObject root,
            bool realBindings,
            RuntimeAnimatorController controller)
        {
            if (!realBindings) return new StubBindings(controller);

            var animator = root.GetComponent<Animator>();
            if (animator == null) animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            return GenericPlatformAnimatorBindings.Instance;
        }

        [Test]
        public void OverrideControllerIsRefusedByForm(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("override form");
            var baseController = new AnimatorController();
            var over = new AnimatorOverrideController(baseController);
            try
            {
                baseController.AddLayer("base");
                root.AddComponent<Animator>().runtimeAnimatorController = over;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, over));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnsupportedAnimatorControllerForm));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(over);
                DestroyController(baseController);
            }
        }

        [Test]
        public void PlainControllerLayersAndClipsAreEnumerated(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("plain controller");
            var controller = new AnimatorController { name = "plain" };
            var clip = new AnimationClip { name = "enumerated" };
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                var layers = controller.layers;
                layers[0].blendingMode = AnimatorLayerBlendingMode.Additive;
                controller.layers = layers;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers.Count, Is.EqualTo(1));
                Assert.That(result.Layers[0].ControllerName, Is.EqualTo("plain"));
                Assert.That(result.Layers[0].LayerIndex, Is.Zero);
                Assert.That(result.Layers[0].BlendingMode,
                    Is.EqualTo(AnimatorLayerBlendingMode.Additive));
                Assert.That(result.Layers[0].Clips.Single(), Is.SameAs(clip));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(clip);
                DestroyController(controller);
            }
        }

        [Test]
        public void SyncedLayerReturnsNamedRefusalAndNoPartialGraph(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("synced layer");
            var controller = new AnimatorController();
            try
            {
                controller.AddLayer("source");
                controller.AddLayer("synced");
                var layers = controller.layers;
                layers[1].syncedLayerIndex = 0;
                controller.layers = layers;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal,
                    Is.EqualTo(AvatarAnimationRefusal.UnsupportedSyncedLayerOverrides));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                DestroyController(controller);
            }
        }

        [Test]
        public void AControllerLayerWithoutAStateMachineRefusesByName(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("layer without state machine");
            var controller = new AnimatorController();
            // The fixture carries a deliberately broken layer, so the
            // root Animator of the real arm logs the missing state
            // machine on every bind pass and repeats the message while
            // the animator is alive. The test expects that fixture
            // byproduct over its whole body and keeps its refusal
            // assertions unchanged.
            var previousIgnore = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try
            {
                controller.AddLayer("broken");
                var layers = controller.layers;
                layers[0].stateMachine = null;
                controller.layers = layers;

                RunMalformedLayerCase(root, realBindings, controller);
            }
            finally
            {
                // The broken layer has no state machine to destroy, so the
                // shared DestroyController helper does not apply here.
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(controller);
                LogAssert.ignoreFailingMessages = previousIgnore;
            }
        }

        [Test]
        public void NestedBehaviourFreeGraphEnumeratesClipsOnce(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("nested graph");
            var controller = new AnimatorController();
            var sharedClip = new AnimationClip { name = "shared" };
            var nestedClip = new AnimationClip { name = "nested" };
            var outerTree = new BlendTree { blendType = BlendTreeType.Simple1D };
            var innerTree = new BlendTree { blendType = BlendTreeType.Simple1D };
            try
            {
                controller.AddLayer("L0");
                controller.AddParameter(
                    "Blend", AnimatorControllerParameterType.Float);
                var machine = controller.layers[0].stateMachine;
                machine.AddState("duplicate").motion = sharedClip;
                var nestedMachine = machine.AddStateMachine("nested machine");
                var nestedState = nestedMachine.AddState("nested state");
                innerTree.AddChild(sharedClip);
                innerTree.AddChild(nestedClip);
                outerTree.AddChild(innerTree);
                nestedState.motion = outerTree;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers.Single().Clips,
                    Is.EquivalentTo(new[] { sharedClip, nestedClip }));
                Assert.That(result.Layers.Single().Clips.Count, Is.EqualTo(2),
                    "the same clip reference must be emitted only once per layer");
                Assert.That(result.Layers.Single().Behaviours, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(outerTree);
                Object.DestroyImmediate(innerTree);
                Object.DestroyImmediate(sharedClip);
                Object.DestroyImmediate(nestedClip);
                DestroyController(controller);
            }
        }

        [Test]
        public void StateBehaviourReturnsAvatarRefusalAndNoPartialGraph(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("state behaviour");
            var controller = new AnimatorController();
            try
            {
                controller.AddLayer("clean");
                controller.layers[0].stateMachine.AddState("clean state");
                controller.AddLayer("behaviour");
                var state = controller.layers[1].stateMachine.AddState("S0");
                Assert.That(AttachBehaviour(state), Is.Not.Null,
                    "fixture state behaviour must be attached");

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                DestroyController(controller);
            }
        }

        [Test]
        public void StateMachineBehaviourReturnsAvatarRefusalAndNoPartialGraph(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("state machine behaviour");
            var controller = new AnimatorController();
            try
            {
                controller.AddLayer("L0");
                var machine = controller.layers[0].stateMachine;
                Assert.That(AttachBehaviour(machine), Is.Not.Null,
                    "fixture state-machine behaviour must be attached");

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                DestroyController(controller);
            }
        }

        /// The VRChat SDK 3.10.6 face tracking blendshapes set behaviour
        /// writes only blendshape weights, which no AMUSE proof reads. A
        /// real SDK instance on a state must not refuse the avatar.
        [Test]
        public void FaceTrackingBlendshapesSetOnAStateEnumeratesWithoutRefusal(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("face tracking behaviour");
            var controller = new AnimatorController();
            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                Assert.That(state.AddStateMachineBehaviour<
                        VRC.SDK3.Avatars.Components
                            .VRCAnimatorFaceTrackingBlendshapesSet>(),
                    Is.Not.Null,
                    "fixture face tracking behaviour must be attached");

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers, Has.Count.EqualTo(1));
            }
            finally
            {
                Object.DestroyImmediate(root);
                DestroyController(controller);
            }
        }

        [Test]
        public void BehaviourOnNestedStateMachineCannotBypassAuthorization(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("nested state machine behaviour");
            var controller = new AnimatorController();
            try
            {
                controller.AddLayer("L0");
                var nested = controller.layers[0].stateMachine
                    .AddStateMachine("nested");
                Assert.That(AttachBehaviour(nested), Is.Not.Null,
                    "fixture nested state-machine behaviour must be attached");

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                DestroyController(controller);
            }
        }

        [Test]
        public void EventBearingClipReturnsAvatarRefusalAndNoPartialGraph(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("event bearing clip");
            var controller = new AnimatorController();
            var cleanClip = new AnimationClip { name = "clean" };
            var eventClip = new AnimationClip { name = "event bearing" };
            try
            {
                controller.AddLayer("clean");
                controller.layers[0].stateMachine.AddState("clean state").motion =
                    cleanClip;
                controller.AddLayer("events");
                controller.layers[1].stateMachine.AddState("event state").motion =
                    eventClip;
                AttachEvents(eventClip, 1);

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.AnimationEventPresent));
                Assert.That(result.Layers, Is.Empty,
                    "an avatar-scoped refusal must not expose the accumulated prefix");
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(cleanClip);
                Object.DestroyImmediate(eventClip);
                DestroyController(controller);
            }
        }

        [Test]
        public void MultipleEventsRefuseIdenticallyToOne(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("multiple events");
            var controller = new AnimatorController();
            var eventClip = new AnimationClip { name = "many events" };
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = eventClip;
                AttachEvents(eventClip, 3);

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.AnimationEventPresent));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(eventClip);
                DestroyController(controller);
            }
        }

        [Test]
        public void EventOnNestedBlendTreeClipCannotBypassDetection(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("nested event clip");
            var controller = new AnimatorController();
            var plainClip = new AnimationClip { name = "plain" };
            var eventClip = new AnimationClip { name = "nested event bearing" };
            var outerTree = new BlendTree { blendType = BlendTreeType.Simple1D };
            var innerTree = new BlendTree { blendType = BlendTreeType.Simple1D };
            try
            {
                controller.AddLayer("L0");
                controller.AddParameter(
                    "Blend", AnimatorControllerParameterType.Float);
                var machine = controller.layers[0].stateMachine;
                machine.AddState("plain state").motion = plainClip;
                var nestedMachine = machine.AddStateMachine("nested machine");
                innerTree.AddChild(eventClip);
                outerTree.AddChild(innerTree);
                nestedMachine.AddState("nested state").motion = outerTree;
                AttachEvents(eventClip, 1);

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.AnimationEventPresent));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(outerTree);
                Object.DestroyImmediate(innerTree);
                Object.DestroyImmediate(plainClip);
                Object.DestroyImmediate(eventClip);
                DestroyController(controller);
            }
        }

        // Stage 5 note, 2026-11-10: this test stays on the stub only.
        // The real generic bindings report no special motions, so the
        // special-clip arm of this rule has no real case. The plain
        // event refusals above run on both bindings shapes.
        [Test]
        public void SpecialMotionStateDoesNotAuthorizeEvents()
        {
            var root = new GameObject("special motion event clip");
            var controller = new AnimatorController();
            var eventClip = new AnimationClip { name = "special event bearing" };
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = eventClip;
                AttachEvents(eventClip, 1);
                var bindings = new StubBindings(controller, specialMotions: true);
                Assert.That(
                    ((IPlatformAnimatorBindings)bindings).IsSpecialMotion(eventClip),
                    Is.True,
                    "the fixture host must actually report the clip as special");

                var result = CommittedControllerGraph.Enumerate(root, bindings);

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.AnimationEventPresent),
                    "host special/marker motion state is diagnostic, not authorization");
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(eventClip);
                DestroyController(controller);
            }
        }

        // --- Falsifier 2: a provenance read that never consults the
        // registry misses the authored event behind two plugin clones.
        // The pinned registry collapses both registrations into one
        // resolved hop, so this fixture pins the provenance read
        // itself, not the hop count. ---
        [Test]
        public void EventRefusalSurvivesTwoHandRegisteredCloneHops(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("two hop clone chain");
            var controller = new AnimatorController();
            var authored = new AnimationClip { name = "authored source" };
            var cloneOne = new AnimationClip { name = "first clone" };
            var cloneTwo = new AnimationClip { name = "second clone" };
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion =
                    cloneTwo;
                AttachEvents(authored, 1);
                Assert.That(cloneOne.events, Is.Empty,
                    "the first clone must not carry the authored event");
                Assert.That(cloneTwo.events, Is.Empty,
                    "the committed clone must not carry the authored event");

                var registryGuard = new ObjectRegistryGuard();
                try
                {
                    // No-op guard: with no registration the enumeration
                    // reaches the committed clone and refuses nothing, so
                    // the refusal below can only come from the registry
                    // provenance.
                    var unregistered = CommittedControllerGraph.Enumerate(
                        root, Bindings(root, realBindings, controller));
                    Assert.That(unregistered.Refusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        unregistered.Layers.Single().Clips.Single(),
                        Is.SameAs(cloneTwo));

                    ObjectRegistry.RegisterReplacedObject(authored, cloneOne);
                    ObjectRegistry.RegisterReplacedObject(cloneOne, cloneTwo);

                    var result = CommittedControllerGraph.Enumerate(
                        root, Bindings(root, realBindings, controller));

                    Assert.That(result.Refusal, Is.EqualTo(
                        AvatarAnimationRefusal.AnimationEventPresent));
                    Assert.That(result.Layers, Is.Empty);
                }
                finally
                {
                    registryGuard.Dispose();
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(authored);
                Object.DestroyImmediate(cloneOne);
                Object.DestroyImmediate(cloneTwo);
                DestroyController(controller);
            }
        }

        // --- Falsifier 2, cap witness: a provenance walk that stops at
        // its depth cap without refusing hides an authored event deeper
        // in the chain. The pinned registry resolves the whole chain in
        // one hop, so the cap itself stays defense in depth and this
        // witness pins the deep registration chain. ---
        [Test]
        public void EventRefusalOnAChainDeeperThanTheCapStillRefuses(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("chain deeper than the cap");
            var controller = new AnimatorController();
            var authored = new AnimationClip { name = "authored source" };
            var hops = new AnimationClip[9];
            try
            {
                for (var index = 0; index < hops.Length; index++)
                    hops[index] = new AnimationClip
                    {
                        name = "clone hop " + (index + 1),
                    };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion =
                    hops[8];

                var registryGuard = new ObjectRegistryGuard();
                try
                {
                    // Nine registrations, the commit direction old object
                    // first, from the authored clip to the committed clone.
                    ObjectRegistry.RegisterReplacedObject(authored, hops[0]);
                    for (var index = 1; index < hops.Length; index++)
                        ObjectRegistry.RegisterReplacedObject(
                            hops[index - 1], hops[index]);

                    // No-op guard: the clean chain enumerates the
                    // committed clone and refuses nothing, so the refusal
                    // below can only come from the authored event in the
                    // provenance.
                    var clean = CommittedControllerGraph.Enumerate(
                        root, Bindings(root, realBindings, controller));
                    Assert.That(clean.Refusal,
                        Is.EqualTo(AvatarAnimationRefusal.None));
                    Assert.That(
                        clean.Layers.Single().Clips.Single(),
                        Is.SameAs(hops[8]));

                    AttachEvents(authored, 1);

                    var result = CommittedControllerGraph.Enumerate(
                        root, Bindings(root, realBindings, controller));

                    Assert.That(result.Refusal, Is.EqualTo(
                        AvatarAnimationRefusal.AnimationEventPresent));
                    Assert.That(result.Layers, Is.Empty);
                }
                finally
                {
                    registryGuard.Dispose();
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(authored);
                foreach (var hop in hops)
                    if (hop != null) Object.DestroyImmediate(hop);
                DestroyController(controller);
            }
        }

        [Test]
        public void EventFreeNestedGraphRemainsAccepted(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("event free graph");
            var controller = new AnimatorController();
            var plainClip = new AnimationClip { name = "plain" };
            var nestedClip = new AnimationClip { name = "nested" };
            var tree = new BlendTree { blendType = BlendTreeType.Simple1D };
            try
            {
                controller.AddLayer("L0");
                controller.AddParameter(
                    "Blend", AnimatorControllerParameterType.Float);
                var machine = controller.layers[0].stateMachine;
                machine.AddState("plain state").motion = plainClip;
                tree.AddChild(nestedClip);
                machine.AddStateMachine("nested machine")
                    .AddState("nested state").motion = tree;
                Assert.That(plainClip.events, Is.Empty);
                Assert.That(nestedClip.events, Is.Empty);

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers.Single().Clips,
                    Is.EquivalentTo(new[] { plainClip, nestedClip }));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(tree);
                Object.DestroyImmediate(plainClip);
                Object.DestroyImmediate(nestedClip);
                DestroyController(controller);
            }
        }

        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        public void DirectBlendTreeNormalizationIsReadFromCommittedSerialization(
            bool normalized, bool expectedUnnormalized, bool realBindings)
        {
            var root = new GameObject("direct blend tree");
            var controller = new AnimatorController();
            var clip = new AnimationClip();
            var direct = new BlendTree { blendType = BlendTreeType.Direct };
            try
            {
                direct.AddChild(clip);
                var serialized = new SerializedObject(direct);
                var property = serialized.FindProperty("m_NormalizedBlendValues");
                Assert.That(property, Is.Not.Null,
                    "Unity 2022.3.22f1 must expose the planned serialized field");
                property.boolValue = normalized;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                controller.AddLayer("L0");
                controller.AddParameter(
                    "Blend", AnimatorControllerParameterType.Float);
                controller.layers[0].stateMachine.AddState("direct").motion = direct;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers.Single().HasUnnormalizedDirectBlendTree,
                    Is.EqualTo(expectedUnnormalized));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(direct);
                Object.DestroyImmediate(clip);
                DestroyController(controller);
            }
        }

        [Test]
        public void NullVirtualizedControllerContributesNothing(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("null virtualized controller");
            try
            {
                root.AddComponent<VirtualizedControllerProbe>();

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, null));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ValidVirtualizedControllerIsEnumerated(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("valid virtualized controller");
            var controller = new AnimatorController();
            var clip = new AnimationClip();
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                root.AddComponent<VirtualizedControllerProbe>().AnimatorController =
                    controller;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, null));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers.Single().Clips.Single(), Is.SameAs(clip));
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(clip);
                DestroyController(controller);
            }
        }

        [Test]
        public void UnsupportedVirtualizedControllerReturnsNamedRefusal(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("unsupported virtualized controller");
            var baseController = new AnimatorController();
            var over = new AnimatorOverrideController(baseController);
            try
            {
                root.AddComponent<VirtualizedControllerProbe>().AnimatorController = over;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, null));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnsupportedAnimatorControllerForm));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(over);
                DestroyController(baseController);
            }
        }

        [Test]
        public void NullVirtualizedMotionContributesNothing(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("null virtualized motion");
            try
            {
                root.AddComponent<VirtualizedMotionProbe>();

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, null));

                Assert.That(result.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NonNullVirtualizedMotionRefusesWithoutPartialGraph(
            [Values(false, true)] bool realBindings)
        {
            var root = new GameObject("unresolved virtualized motion");
            var controller = new AnimatorController();
            var committedClip = new AnimationClip();
            var standaloneClip = new AnimationClip();
            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("committed").motion =
                    committedClip;
                root.AddComponent<VirtualizedMotionProbe>().Motion = standaloneClip;

                var result = CommittedControllerGraph.Enumerate(
                    root, Bindings(root, realBindings, controller));

                Assert.That(result.Refusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnresolvedVirtualizedMotionContext));
                Assert.That(result.Layers, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(committedClip);
                Object.DestroyImmediate(standaloneClip);
                DestroyController(controller);
            }
        }

        // The original assertions of the malformed layer rule, split
        // out so the fixture log scope above stays narrow.
        private static void RunMalformedLayerCase(
            GameObject root,
            bool realBindings,
            RuntimeAnimatorController controller)
        {
            var result = CommittedControllerGraph.Enumerate(
                root, Bindings(root, realBindings, controller));

            Assert.That(result.Refusal,
                Is.EqualTo(AvatarAnimationRefusal.MalformedControllerLayer));
            Assert.That(result.Layers, Is.Empty);
            Assert.That(
                AmuseReportStrings.Has(
                    AmuseReportStrings.AvatarKey(
                        AvatarAnimationRefusal.MalformedControllerLayer)),
                Is.True,
                "the named refusal must have its report table entry");
        }

        private static void DestroyController(AnimatorController controller)
        {
            foreach (var layer in controller.layers)
                DestroyStateMachine(layer.stateMachine);
            Object.DestroyImmediate(controller);
        }

        private static void DestroyStateMachine(AnimatorStateMachine machine)
        {
            foreach (var child in machine.stateMachines)
                DestroyStateMachine(child.stateMachine);
            foreach (var child in machine.states)
            {
                foreach (var behaviour in child.state.behaviours)
                    Object.DestroyImmediate(behaviour);
                Object.DestroyImmediate(child.state);
            }
            foreach (var behaviour in machine.behaviours)
                Object.DestroyImmediate(behaviour);
            Object.DestroyImmediate(machine);
        }

        private static void AttachEvents(AnimationClip clip, int count)
        {
            var events = new AnimationEvent[count];
            for (var index = 0; index < count; index++)
                events[index] = new AnimationEvent { functionName = "Probe" + index };
            AnimationUtility.SetAnimationEvents(clip, events);
            Assert.That(clip.events.Length, Is.EqualTo(count),
                "fixture clip must actually carry the animation events");
        }

        private static StateMachineBehaviour AttachBehaviour(Object owner)
        {
            var type = System.Type.GetType(
                "Alrauna.Amuse.TestFixtures.UnrecognizedBehaviourProbe, " +
                "Assembly-CSharp",
                true);

            if (owner is AnimatorState state)
                return state.AddStateMachineBehaviour(type);
            return ((AnimatorStateMachine)owner).AddStateMachineBehaviour(type);
        }

        private sealed class StubBindings : IPlatformAnimatorBindings
        {
            private readonly RuntimeAnimatorController controller;
            private readonly bool overridden;
            private readonly bool specialMotions;

            internal StubBindings(
                RuntimeAnimatorController controller = null,
                bool overridden = false,
                bool specialMotions = false)
            {
                this.controller = controller;
                this.overridden = overridden;
                this.specialMotions = specialMotions;
            }

            public bool IsSpecialMotion(Motion m)
            {
                return specialMotions;
            }

            public IEnumerable<(object, RuntimeAnimatorController, bool)>
                GetInnateControllers(GameObject root)
            {
                if (controller != null)
                    yield return (root, controller, overridden);
            }
        }
    }

    internal sealed class VirtualizedControllerProbe : MonoBehaviour,
        IVirtualizeAnimatorController
    {
        public RuntimeAnimatorController AnimatorController { get; set; }
        public object TargetControllerKey => null;

        public string GetMotionBasePath(object ndmfBuildContext, bool clearPath = true)
        {
            return string.Empty;
        }
    }

    internal sealed class VirtualizedMotionProbe : MonoBehaviour, IVirtualizeMotion
    {
        public Motion Motion { get; set; }

        public string GetMotionBasePath(object ndmfBuildContext, bool clearPath = true)
        {
            return string.Empty;
        }
    }
}
