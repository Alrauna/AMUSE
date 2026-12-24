using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Shared;
using Alrauna.Amuse.Tests.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class UnityAnimationEvidenceCaptureTests
    {
        private static readonly EditorCurveBinding FloatBinding =
            EditorCurveBinding.FloatCurve(
                "Body", typeof(SkinnedMeshRenderer), "material._Cutoff");

        private const string UnattestedShaderFolder =
            "Assets/AmuseTests_UnattestedShaders";

        /// <summary>
        /// The renderer path every fixture observation in this file is authored
        /// at. Capture is renderer-scoped, so each test must say which renderer
        /// it analyzes; passing this keeps the existing same-path closure cases
        /// non-vacuous.
        /// </summary>
        private const string AnalyzedRendererPath = "Body";

        /// <summary>
        /// A different renderer's path. Material-slot bindings here belong to
        /// that renderer and must never enter an <see cref="AnalyzedRendererPath"/>
        /// capture.
        /// </summary>
        private const string ForeignRendererPath = "OtherBody";

        private readonly TestTransientScope _scope =
            new TestTransientScope();
        private readonly Dictionary<Material, CapturedAlphaMaterialFamily>
            _fixtureFamilies =
                new Dictionary<Material, CapturedAlphaMaterialFamily>();

        [SetUp]
        public void SetUp()
        {
            if (TestContext.CurrentContext.Test.Name.StartsWith(
                    "OutOfRangeSlotBinding", StringComparison.Ordinal))
            {
                EnsureOpaqueTestShader();
            }
        }

        private static void EnsureOpaqueTestShader()
        {
            if (Shader.Find("Hidden/Alrauna/AmuseTests/Opaque") == null)
            {
                UnattestedShader(
                    "Opaque.shader", "Hidden/Alrauna/AmuseTests/Opaque");
            }
        }

        [TearDown]
        public void TearDown()
        {
            _scope.TearDown();
            _fixtureFamilies.Clear();
            if (AssetDatabase.IsValidFolder(UnattestedShaderFolder))
            {
                AssetDatabase.DeleteAsset(UnattestedShaderFolder);
            }
        }

        /// <summary>
        /// Imports a stand-in shader asset carrying a real supported shader
        /// name. Its source is not the pinned vendor source, so it can pass
        /// family selection and never source attestation.
        /// </summary>
        private static Shader UnattestedShader(string fileName, string shaderName)
        {
            if (!AssetDatabase.IsValidFolder(UnattestedShaderFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_UnattestedShaders");
            }

            var path = UnattestedShaderFolder + "/" + fileName;
            return TestShaderWriter.WriteStandInShader(path, shaderName, null);
        }

        [Test]
        public void FloatObservationCopiesValuesAndCollectionStructure()
        {
            var clip = new AnimationClip { name = "observed" };
            try
            {
                AnimationUtility.SetEditorCurve(
                    clip, FloatBinding, AnimationCurve.Constant(0f, 1f, 0.25f));

                var observed = LiveAnimationObservation.ObserveClip(clip, false, false);

                AnimationUtility.SetEditorCurve(
                    clip,
                    FloatBinding,
                    new AnimationCurve(
                        new Keyframe(0f, 0.75f),
                        new Keyframe(1f, 1f)));

                Assert.That(observed.Floats, Has.Count.EqualTo(1));
                CollectionAssert.AreEqual(
                    new[] { 0.25f, 0.25f }, observed.Floats.Single().Values);
            }
            finally
            {
                Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void InterpolatingCurveIsNotFiniteExact()
        {
            Assert.That(
                ObserveFiniteExact(AnimationCurve.Linear(0f, 0f, 1f, 1f)),
                Is.False);
        }

        [Test]
        public void EqualEndpointsWithNonZeroTangentsAreNotFiniteExact()
        {
            var overshooting = new AnimationCurve(
                new Keyframe(0f, 1f) { outTangent = 5f },
                new Keyframe(1f, 1f) { inTangent = -5f });

            Assert.That(
                overshooting.Evaluate(0.5f),
                Is.Not.EqualTo(1f),
                "fixture precondition: the segment must leave its endpoint value");
            Assert.That(ObserveFiniteExact(overshooting), Is.False);
        }

        [Test]
        public void EqualEndpointsWithZeroTangentsAreFiniteExact()
        {
            Assert.That(
                ObserveFiniteExact(new AnimationCurve(
                    new Keyframe(0f, 1f) { outTangent = 0f },
                    new Keyframe(1f, 1f) { inTangent = 0f })),
                Is.True);
        }

        [Test]
        public void SteppedSegmentIsFiniteExact()
        {
            Assert.That(
                ObserveFiniteExact(new AnimationCurve(
                    new Keyframe(0f, 0f)
                    {
                        outTangent = float.PositiveInfinity,
                    },
                    new Keyframe(1f, 1f)
                    {
                        inTangent = float.PositiveInfinity,
                    })),
                Is.True);
        }

        [Test]
        public void SingleKeyCurveIsFiniteExact()
        {
            Assert.That(
                ObserveFiniteExact(new AnimationCurve(new Keyframe(0f, 1f))),
                Is.True);
        }

        [Test]
        public void WeightedKeysAreNeverFiniteExact()
        {
            var weighted = new AnimationCurve(
                new Keyframe(0f, 1f)
                {
                    outTangent = 0f,
                    weightedMode = WeightedMode.Both,
                },
                new Keyframe(1f, 1f) { inTangent = 0f });

            Assert.That(ObserveFiniteExact(weighted), Is.False);
        }

        [Test]
        public void ObjectObservationCapturesIdentityAndNullValues()
        {
            AnimationClip clip = null;
            Material material = null;
            try
            {
                clip = new AnimationClip { name = "objects" };
                var shader = Shader.Find("Unlit/Color");
                Assert.That(shader, Is.Not.Null);
                material = new Material(shader);
                var binding = EditorCurveBinding.PPtrCurve(
                    "Body",
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]");
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    binding,
                    new[]
                    {
                        new ObjectReferenceKeyframe { time = 0f, value = material },
                        new ObjectReferenceKeyframe { time = 1f, value = null },
                    });

                var observed = LiveAnimationObservation.ObserveClip(clip, false, false);
                var values = observed.Objects.Single().Values;
                AnimationUtility.SetObjectReferenceCurve(clip, binding, null);

                Assert.That(values, Has.Count.EqualTo(2));
                Assert.That(values[0], Is.SameAs(material));
                Assert.That(values[1], Is.Null);
            }
            finally
            {
                if (material != null) Object.DestroyImmediate(material);
                if (clip != null) Object.DestroyImmediate(clip);
            }
        }

        [Test]
        public void CompatibleRendererTypesAreAdmitted()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(SkinnedMeshRenderer).FullName,
                    typeof(SkinnedMeshRenderer).FullName),
                Is.True);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(MeshRenderer).FullName,
                    typeof(MeshRenderer).FullName),
                Is.True);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(Renderer).FullName,
                    typeof(SkinnedMeshRenderer).FullName),
                Is.True);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    nameof(SkinnedMeshRenderer),
                    typeof(SkinnedMeshRenderer).FullName),
                Is.True);
        }

        [Test]
        public void IncompatibleRendererTypesAreRejected()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(MeshRenderer).FullName,
                    typeof(SkinnedMeshRenderer).FullName),
                Is.False);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(SkinnedMeshRenderer).FullName,
                    typeof(MeshRenderer).FullName),
                Is.False);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(Transform).FullName,
                    typeof(SkinnedMeshRenderer).FullName),
                Is.False);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    "UnityEngine.Cloth",
                    typeof(SkinnedMeshRenderer).FullName),
                Is.False);
        }

        [Test]
        public void NullOrEmptyRendererTypeAdmitsAllBindings()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    typeof(MeshRenderer).FullName, null),
                Is.True);
            Assert.That(
                UnityAnimationEvidenceCapture.IsCompatibleRendererType(
                    null, typeof(SkinnedMeshRenderer).FullName),
                Is.True);
        }

        [Test]
        public void MaterialSwapOnIncompatibleComponentTypeIsIgnored()
        {
            var current = NewLilToonMaterial();
            var swapObservation = new LiveClipObservation(
                "cross_avatar_swap",
                false,
                false,
                Array.Empty<LiveFloatObservation>(),
                new[]
                {
                    new LiveObjectObservation(
                        AnalyzedRendererPath,
                        typeof(MeshRenderer).FullName,
                        "m_Materials.Array.data[0]",
                        new UnityEngine.Object[] { null }),
                });

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { current },
                new[] { swapObservation },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                null,
                null,
                out _,
                rendererTypeName: typeof(SkinnedMeshRenderer).FullName);

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
        }

        [Test]
        public void FloatBindingOnIncompatibleComponentTypeIsIrrelevant()
        {
            var binding = new CapturedFloatBinding(
                AnalyzedRendererPath,
                typeof(MeshRenderer).FullName,
                "material._Cutoff",
                true,
                new[] { 0.5f });

            var relevance = new MaterialEvidenceRequest(
                false, false,
                Array.Empty<string>(),
                new[] { "_Cutoff" },
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<TexturePropertyEvidenceRequest>());

            var resolution = UnityAnimationEvidenceCapture.ResolveProofRelevant(
                binding,
                AnalyzedRendererPath,
                relevance,
                out _,
                rendererTypeName: typeof(SkinnedMeshRenderer).FullName);

            Assert.That(
                resolution,
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        [Test]
        public void SpecialMotionIsDiagnosticOnlyAndDoesNotAlterBindings()
        {
            var clip = new AnimationClip { name = "special" };
            try
            {
                AnimationUtility.SetEditorCurve(
                    clip, FloatBinding, AnimationCurve.Constant(0f, 1f, 0.25f));

                var ordinary = LiveAnimationObservation.ObserveClip(clip, false, false);
                var special = LiveAnimationObservation.ObserveClip(clip, true, false);

                Assert.That(ordinary.IsSpecialMotion, Is.False);
                Assert.That(special.IsSpecialMotion, Is.True);
                Assert.That(special.Name, Is.EqualTo(ordinary.Name));
                Assert.That(special.Floats.Single().Path,
                    Is.EqualTo(ordinary.Floats.Single().Path));
                Assert.That(special.Floats.Single().TypeName,
                    Is.EqualTo(ordinary.Floats.Single().TypeName));
                Assert.That(special.Floats.Single().PropertyName,
                    Is.EqualTo(ordinary.Floats.Single().PropertyName));
                CollectionAssert.AreEqual(
                    ordinary.Floats.Single().Values,
                    special.Floats.Single().Values);
            }
            finally
            {
                Object.DestroyImmediate(clip);
            }
        }

        [TestCase("m_Materials.Array.data[0]", 0)]
        [TestCase("m_Materials.Array.data[3]", 3)]
        public void MaterialSlotBindingsAreParsed(string property, int expected)
        {
            Assert.That(
                LiveAnimationObservation.TryParseMaterialSlotBinding(
                    property, out var slot),
                Is.True);
            Assert.That(slot, Is.EqualTo(expected));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("m_Materials.Array.size")]
        [TestCase("m_Mesh")]
        [TestCase("material._Cutoff")]
        [TestCase("m_Materials.Array.data[]")]
        [TestCase("m_Materials.Array.data[-1]")]
        [TestCase("m_Materials.Array.data[1]trailing")]
        [TestCase("prefixm_Materials.Array.data[1]")]
        [TestCase("m_Materials.Array.data[2147483648]")]
        public void NonSlotBindingsAreNotParsedAsSlots(string property)
        {
            Assert.That(
                LiveAnimationObservation.TryParseMaterialSlotBinding(
                    property, out _),
                Is.False);
        }

        [Test]
        public void AlphaMaskScalarRequestsAreProofRelevant(
            [Values(
                "_MainAlphaMaskMode",
                "_AlphaMaskBlendStrength",
                "_AlphaMaskValue",
                "_AlphaMaskInvert",
                "_PoiParallax")] string property)
        {
            // The mask interpretation reads these, so animating any of them must
            // reach the existing admitted-state machinery rather than being
            // classified Irrelevant. Relevance comes from the request alone; no
            // new animation code is involved.
            var relevance = PoiyomiMaterialSemantics.AlphaEvidenceRequest;

            Assert.That(
                relevance.ScalarProperties, Contains.Item(property));
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material." + property),
                    "Body",
                    relevance,
                    out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(reference.PropertyName, Is.EqualTo(property));
        }

        [Test]
        public void ScaleOffsetRequestMakesTheDerivedStPropertyRelevant()
        {
            var relevance = PoiyomiMaterialSemantics.AlphaEvidenceRequest;

            Assert.That(
                relevance.VectorProperties,
                Does.Not.Contain("_MainTex_ST"),
                "fixture must prove texture-evidence derivation, not vector relevance");
            Assert.That(
                relevance.TextureProperties.Any(texture =>
                    texture.PropertyName == "_MainTex" &&
                    (texture.Evidence & TextureEvidenceKinds.ScaleOffset) != 0),
                Is.True,
                "the real frontend must request _MainTex ScaleOffset evidence");
            Assert.That(
                UnityAnimationEvidenceCapture.DeriveTextureScaleOffsetProperties(
                    relevance),
                Contains.Item("_MainTex_ST"));

            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._MainTex_ST.x"),
                    "Body",
                    relevance,
                    out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                reference.Kind,
                Is.EqualTo(AnimatedPropertyKind.TextureScaleOffsetComponent));
            Assert.That(reference.PropertyName, Is.EqualTo("_MainTex_ST"));
            Assert.That(reference.ComponentIndex, Is.Zero);
        }

        [Test]
        public void ScaleOffsetIsNotDerivedWhenTheEvidenceKindIsNotRequested()
        {
            var relevance = new MaterialEvidenceRequest(
                false,
                false,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>(),
                new[]
                {
                    new TexturePropertyEvidenceRequest(
                        "_MainTex", TextureEvidenceKinds.SourceIdentity),
                });

            Assert.That(
                UnityAnimationEvidenceCapture.DeriveTextureScaleOffsetProperties(
                    relevance),
                Is.Empty);
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._MainTex_ST.x"),
                    "Body",
                    relevance,
                    out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        [Test]
        public void ScalarBindingResolvesRendererWideWithoutASlot()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._Cutoff"),
                    "Body",
                    Relevance(),
                    out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(reference.Kind, Is.EqualTo(AnimatedPropertyKind.Scalar));
            Assert.That(reference.PropertyName, Is.EqualTo("_Cutoff"));
            Assert.That(reference.ComponentIndex, Is.EqualTo(-1));
        }

        [TestCase("material._Color.r", 0)]
        [TestCase("material._Color.a", 3)]
        public void ColorComponentResolvesToItsParent(
            string property,
            int component)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), "Body", Relevance(), out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                reference.Kind,
                Is.EqualTo(AnimatedPropertyKind.ColorComponent));
            Assert.That(reference.PropertyName, Is.EqualTo("_Color"));
            Assert.That(reference.ComponentIndex, Is.EqualTo(component));
        }

        [TestCase("material._MainTexPan.x", 0)]
        [TestCase("material._MainTexPan.w", 3)]
        public void VectorComponentResolvesToItsParent(
            string property,
            int component)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), "Body", Relevance(), out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                reference.Kind,
                Is.EqualTo(AnimatedPropertyKind.VectorComponent));
            Assert.That(reference.PropertyName, Is.EqualTo("_MainTexPan"));
            Assert.That(reference.ComponentIndex, Is.EqualTo(component));
        }

        [TestCase("material[2]._Cutoff")]
        [TestCase("material[-1]._Cutoff")]
        [TestCase("material[slot]._Color.a")]
        [TestCase("material[1]._Color.a")]
        [TestCase("material[0]._MainTexPan.w")]
        public void UnexpectedPotentiallyRelevantMaterialSyntaxFailsClosed(
            string property)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), "Body", Relevance(), out _),
                Is.EqualTo(
                    ProofRelevantBindingResolution.UnrecognizedMaterialBinding));
        }

        [TestCase("material._Unrelated")]
        [TestCase("material._Unrelated.a")]
        [TestCase("material[2]._Unrelated")]
        [TestCase("material[slot]._Unrelated")]
        [TestCase("notmaterial[2]._Unrelated.a")]
        public void UnrequestedPropertiesRemainIrrelevant(string property)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), "Body", Relevance(), out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        [Test]
        public void PresencePropertiesAreNotAnimatedScalarInputs()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._PresenceOnly"),
                    "Body",
                    Relevance(),
                    out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        // --- Falsifier 1: a classifier that treats a rename-suffixed
        // binding as Irrelevant ---
        [TestCase("material._Cutoff_Body")]
        [TestCase("material._Color_Body.a")]
        [TestCase("material._MainTexPan_Body.x")]
        [TestCase("material[0]._Cutoff_Body")]
        public void RenameSuffixedRequestedPropertyFailsClosed(string property)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), "Body", Relevance(), out _),
                Is.EqualTo(
                    ProofRelevantBindingResolution
                        .UnrecognizedMaterialBinding));
        }

        // --- Falsifier 2: a float check that leaves out scale-offset
        // texture names ---
        [Test]
        public void RenameSuffixedTextureScaleOffsetFailsClosed()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._MainTex_Body_ST.x"),
                    "Body",
                    RelevanceWithTexture(),
                    out _),
                Is.EqualTo(
                    ProofRelevantBindingResolution
                        .UnrecognizedMaterialBinding));
        }

        // --- Falsifier 3: an object-binding check that ignores rename
        // suffixes ---
        [Test]
        public void RenameSuffixedTextureObjectBindingIsUnrecognized()
        {
            var binding = new CapturedObjectBinding(
                "Body",
                typeof(SkinnedMeshRenderer).FullName,
                "material._MainTex_Body",
                Array.Empty<int>());

            Assert.That(
                UnityAnimationEvidenceCapture
                    .IsUnrecognizedObjectMaterialBinding(
                        binding, "Body", RelevanceWithTexture()),
                Is.True);
        }

        // Characterization: generated resolution runs first.
        [Test]
        public void TextureScaleOffsetComponentStillResolves()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._MainTex_ST.x"),
                    "Body",
                    RelevanceWithTexture(),
                    out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                reference.Kind,
                Is.EqualTo(AnimatedPropertyKind.TextureScaleOffsetComponent));
        }

        // Characterization: a requested name that extends another requested
        // name keeps its resolution.
        [Test]
        public void RequestedVectorThatExtendsATextureNameStillResolves()
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._MainTex_ScrollRotate.x"),
                    "Body",
                    RelevanceWithTexture(),
                    out var reference),
                Is.EqualTo(ProofRelevantBindingResolution.RendererWide));
            Assert.That(
                reference.Kind,
                Is.EqualTo(AnimatedPropertyKind.VectorComponent));
        }

        [TestCase("body", "material._Cutoff")]
        [TestCase("Body", "material._cutoff")]
        public void RendererPathAndPropertyComparisonsAreOrdinal(
            string rendererPath,
            string property)
        {
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound(property), rendererPath, Relevance(), out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant));
        }

        [Test]
        public void ClosureUnionsEveryAdmittedFamilyNotOnlyTheInitialOne()
        {
            var initial = NewPoiyomiMaterial();
            var swapped = NewLilToonMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithMaterialSwap(swapped) },
                new[] { initial },
                EmptyGraph());


            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));

            var onlyInSwapped = RequestedNames(
                    LilToonMaterialSemantics.AlphaEvidenceRequest)
                .Except(
                    RequestedNames(PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                    StringComparer.Ordinal)
                .ToArray();
            Assert.That(
                onlyInSwapped,
                Is.Not.Empty,
                "fixture precondition: the frontend requests must differ");
            foreach (var property in onlyInSwapped)
            {
                Assert.That(
                    RequestedNames(evidence.AlphaRelevanceRequest),
                    Contains.Item(property),
                    "missed a dependency contributed only by the swapped family: " +
                    property);
            }
        }

        [Test]
        public void InvalidSwapValueFailsOnlyItsOwnSlot()
        {
            var slot0 = NewPoiyomiMaterial();
            var slot1 = NewPoiyomiMaterial();
            var swap = NewLilToonMaterial();
            var texture = Own(new Texture2D(1, 1));

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[]
                {
                    ObservationWithMaterialSwap(swap),
                    ObservationWithObjectBinding(
                        "m_Materials.Array.data[1]", texture),
                },
                new[] { slot0, slot1 },
                EmptyGraph());

            Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().SlotIndex,
                Is.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().Failure,
                Is.EqualTo(MaterialDependencyClosureFailure.InvalidSwapValue));
            Assert.That(evidence.CurrentMaterialIndices,
                Is.EqualTo(new[] { 0, 1 }));

            // The healthy slot keeps its swap binding and its admitted
            // index; the failed slot's binding is dropped outright rather
            // than retained with values the evidence does not hold.
            var retainedBindings = evidence.Clips
                .SelectMany(clip => clip.ObjectBindings)
                .ToArray();
            Assert.That(
                retainedBindings.Select(binding => binding.PropertyName),
                Is.EquivalentTo(new[] { "m_Materials.Array.data[0]" }));
            CollectionAssert.AreEqual(
                new[] { 2 },
                retainedBindings.Single().AdmittedMaterialIndices);
            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(3));
        }

        [Test]
        public void FailedSlotBindingsNeverRetainUnadmittedValues()
        {
            var slot0 = NewPoiyomiMaterial();
            var slot1 = NewPoiyomiMaterial();
            var swap = NewLilToonMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[]
                {
                    ObservationWithMaterialSwap(swap),
                    ObservationWithObjectBinding(
                        "m_Materials.Array.data[1]", null),
                },
                new[] { slot0, slot1 },
                EmptyGraph());


            foreach (var clip in evidence.Clips)
            {
                foreach (var binding in clip.ObjectBindings)
                {
                    Assert.That(
                        binding.AdmittedMaterialIndices,
                        Is.All.InRange(0, evidence.AdmittedMaterials.Count - 1),
                        "a retained binding promised a value the evidence " +
                        "does not hold");
                    Assert.That(
                        binding.PropertyName,
                        Is.Not.EqualTo("m_Materials.Array.data[1]"),
                        "a closure-failed slot's binding must not be " +
                        "retained");
                }
            }
        }

        [Test]
        public void LiveMaterialReferencesBecomeStableDeterministicIndices()
        {
            var initial = NewPoiyomiMaterial();
            var swapped = NewLilToonMaterial();
            var observation = ObservationWithMaterialSwap(
                swapped, swapped, initial);

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { observation }, new[] { initial }, EmptyGraph());
            var indices = evidence.Clips.Single()
                .ObjectBindings.Single().AdmittedMaterialIndices;

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            CollectionAssert.AreEqual(new[] { 0 }, evidence.CurrentMaterialIndices);
            CollectionAssert.AreEqual(new[] { 1, 1, 0 }, indices);
            Assert.That(
                indices,
                Is.All.InRange(0, evidence.AdmittedMaterials.Count - 1));

            Object.DestroyImmediate(swapped);
            Assert.That(evidence.AdmittedMaterials[1], Is.Not.Null);
            CollectionAssert.AreEqual(new[] { 1, 1, 0 }, indices);
        }

        [Test]
        public void EveryCurrentAndSwapMaterialParticipatesInAdmission()
        {
            var initial = NewPoiyomiMaterial();
            var firstSwap = NewLilToonMaterial();
            var secondSwap = NewPoiyomiMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithMaterialSwap(firstSwap, secondSwap) },
                new[] { initial },
                EmptyGraph());

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(3));
            CollectionAssert.AreEqual(new[] { 0 }, evidence.CurrentMaterialIndices);
            CollectionAssert.AreEqual(
                new[] { 1, 2 },
                evidence.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices);
        }

        /// <summary>
        /// The live pairing returned beside a closed capture is positional: the
        /// returned list preserves the admitted order exactly, and index i of
        /// the live list pairs with index i of the stored captured evidence.
        /// This is the regression for an implementation that returns the live
        /// materials in a different order from the captured batch.
        /// <para>
        /// Evidence distinguishing is a real captured scalar: the Poiyomi
        /// capture schema gathers <c>_ZWrite</c>, and each transient test-owned
        /// material carries a distinct value, so a live/captured misalignment
        /// cannot pass. Material identity, not just name or value equality, is
        /// asserted by reference.
        /// </para>
        /// </summary>
        [Test]
        public void SuccessCapturePairsLiveMaterialsPositionallyWithCapturedEvidence()
        {
            var current = NewPoiyomiMaterial();
            var firstSwap = NewPoiyomiMaterial();
            var secondSwap = NewPoiyomiMaterial();
            current.SetFloat("_ZWrite", 0.25f);
            firstSwap.SetFloat("_ZWrite", 0.5f);
            secondSwap.SetFloat("_ZWrite", 0.75f);

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { current },
                new[] { ObservationWithMaterialSwap(firstSwap, secondSwap) },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                CaptureFixtureMaterials,
                out var admittedLiveMaterials);


            Assert.That(
                admittedLiveMaterials,
                Has.Count.EqualTo(3),
                "the live pairing must carry every admitted material");
            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(3));

            // The pairing itself: captured evidence at index i must belong to
            // the live material at index i. A reordered live list fails here
            // even though every entry and every captured value is present.
            for (var i = 0; i < admittedLiveMaterials.Count; i++)
            {
                Assert.That(
                    evidence.AdmittedMaterials[i].Evidence.TryGetScalar(
                        "_ZWrite", out var capturedZWrite),
                    Is.True,
                    "fixture precondition: _ZWrite must be captured");
                Assert.That(
                    capturedZWrite,
                    Is.EqualTo(admittedLiveMaterials[i].GetFloat("_ZWrite")),
                    $"captured evidence {i} must pair with live material {i}");
            }

            // Admitted order: the current material first, then swap values in
            // observation order — each returned entry by reference.
            Assert.That(admittedLiveMaterials[0], Is.SameAs(current));
            Assert.That(admittedLiveMaterials[1], Is.SameAs(firstSwap));
            Assert.That(admittedLiveMaterials[2], Is.SameAs(secondSwap));
        }

        [Test]
        public void NullOrNonMaterialSlotAssignmentsFailOnlyTheirSlot()
        {
            var initial = NewPoiyomiMaterial();

            foreach (var value in new UnityEngine.Object[] { null, Own(new Texture2D(1, 1)) })
            {
                var evidence = CaptureVerified(
                    AnalyzedRendererPath,
                    new[] { ObservationWithSlotValue(value) },
                    new[] { initial },
                    EmptyGraph());

                Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
                Assert.That(
                    evidence.SlotClosureFailures.Single().SlotIndex,
                    Is.EqualTo(0));
                Assert.That(
                    evidence.SlotClosureFailures.Single().Failure,
                    Is.EqualTo(
                        MaterialDependencyClosureFailure.InvalidSwapValue));
                Assert.That(evidence.CurrentMaterialIndices,
                    Is.EqualTo(new[] { 0 }));
                Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
                Assert.That(
                    evidence.Clips.SelectMany(clip => clip.ObjectBindings),
                    Is.Empty);
            }
        }

        [Test]
        public void MissingCurrentSlotFailsOnlyItsOwnSlot()
        {
            var slot0 = NewPoiyomiMaterial();
            var swap = NewLilToonMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithMaterialSwap(swap) },
                new[] { slot0, null },
                EmptyGraph());

            Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().SlotIndex,
                Is.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().Failure,
                Is.EqualTo(
                    MaterialDependencyClosureFailure.MissingCurrentMaterial));

            // The sentinel marks the failed slot; the healthy slot keeps its
            // current index and its swap binding. The swap material admits
            // at index 1: the current material admitted first.
            CollectionAssert.AreEqual(
                new[] { 0, -1 }, evidence.CurrentMaterialIndices);
            CollectionAssert.AreEqual(
                new[] { 1 },
                evidence.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices);
            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
        }

        [Test]
        public void OutOfRangeSlotBindingRecordsPerSlotFailureWithoutTolerance()
        {
            var initial = NewPoiyomiMaterial();
            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[]
                {
                    ObservationWithObjectBinding(
                        "m_Materials.Array.data[1]", initial),
                },
                new[] { initial },
                EmptyGraph());

            Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().SlotIndex,
                Is.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().Failure,
                Is.EqualTo(MaterialDependencyClosureFailure.SlotOutOfRange));
            Assert.That(evidence.IgnoredOutOfRangeSlots, Is.Empty);

            // The phantom slot's binding is dropped; the renderer's own
            // evidence is untouched.
            Assert.That(
                evidence.Clips.SelectMany(clip => clip.ObjectBindings),
                Is.Empty);
            CollectionAssert.AreEqual(
                new[] { 0 }, evidence.CurrentMaterialIndices);
            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
        }

        [Test]
        public void NonSlotObjectBindingSurvivesWithoutLiveValues()
        {
            var initial = NewPoiyomiMaterial();
            var mesh = Own(new Mesh { name = "replacement" });
            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithObjectBinding("m_Mesh", mesh) },
                new[] { initial },
                EmptyGraph());

            var binding = evidence.Clips.Single().ObjectBindings.Single();
            Assert.That(binding.Path, Is.EqualTo("Body"));
            Assert.That(binding.TypeName,
                Is.EqualTo(typeof(SkinnedMeshRenderer).FullName));
            Assert.That(binding.PropertyName, Is.EqualTo("m_Mesh"));
            Assert.That(binding.AdmittedMaterialIndices, Is.Empty);

            Object.DestroyImmediate(mesh);
            Assert.That(binding.PropertyName, Is.EqualTo("m_Mesh"));
        }

        [Test]
        public void GraphBlendFactsSurviveIntoImmutableEvidence()
        {
            var material = NewPoiyomiMaterial();
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[]
                {
                    Layer(AnimatorLayerBlendingMode.Additive, false),
                    Layer(AnimatorLayerBlendingMode.Override, true),
                });

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                Array.Empty<LiveClipObservation>(),
                new[] { material },
                graph);

            Assert.That(evidence.HasUnnormalizedDirectBlendTree, Is.True);
        }

        [Test]
        public void ProductionGraphRouteObservesEveryClipAndHostSpecialFact()
        {
            var initial = NewPoiyomiMaterial();
            var swapped = NewLilToonMaterial();
            var specialClip = Own(new AnimationClip { name = "graph swap" });
            AnimationUtility.SetObjectReferenceCurve(
                specialClip,
                EditorCurveBinding.PPtrCurve(
                    "Body",
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"),
                new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = swapped },
                });
            var ordinaryClip = Own(new AnimationClip { name = "graph float" });
            AnimationUtility.SetEditorCurve(
                ordinaryClip,
                FloatBinding,
                AnimationCurve.Constant(0f, 1f, 0.25f));
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[]
                {
                    new CommittedLayer(
                        "controller",
                        0,
                        AnimatorLayerBlendingMode.Override,
                        new[] { specialClip },
                        Array.Empty<StateMachineBehaviour>(),
                        false),
                    new CommittedLayer(
                        "controller",
                        1,
                        AnimatorLayerBlendingMode.Additive,
                        new[] { ordinaryClip },
                        Array.Empty<StateMachineBehaviour>(),
                        false),
                });

            var evidence = UnityAnimationEvidenceCapture
                .CaptureGraphThroughSeams(
                    AnalyzedRendererPath,
                    new[] { initial },
                    null,
                    graph,
                    new StubBindings(specialClip),
                    AlphaPolicyBounds.Inert,
                    SelectFixtureRequest,
                    CaptureFixtureMaterials,
                    out _);

            Assert.That(evidence.Clips, Has.Count.EqualTo(2));
            Assert.That(evidence.Clips[0].Name, Is.EqualTo("graph swap"));
            Assert.That(evidence.Clips[0].IsSpecialMotion, Is.True);
            CollectionAssert.AreEqual(
                new[] { 1 },
                evidence.Clips[0].ObjectBindings.Single()
                    .AdmittedMaterialIndices);
            Assert.That(evidence.Clips[1].Name, Is.EqualTo("graph float"));
            Assert.That(evidence.Clips[1].IsSpecialMotion, Is.False);
            Assert.That(evidence.Clips[1].FloatBindings, Has.Count.EqualTo(1));
            Assert.That(evidence.Clips[1].IsFromAdditiveLayer, Is.True);
            Assert.That(evidence.Clips[0].IsFromAdditiveLayer, Is.False);
        }

        [Test]
        public void IndexRouteObservationsCarryNoAdditiveProvenance()
        {
            // --- Falsifier 4: an implementation that defaults index-sourced occurrences to true re-widens the refusal for every renderer whose clips the index observes twice. This test must fail it. ---
            var initial = NewPoiyomiMaterial();
            var graphClip = Own(new AnimationClip { name = "index twin" });
            AnimationUtility.SetEditorCurve(
                graphClip,
                FloatBinding,
                AnimationCurve.Constant(0f, 1f, 0.25f));
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[]
                {
                    new CommittedLayer(
                        "controller",
                        0,
                        AnimatorLayerBlendingMode.Override,
                        new[] { graphClip },
                        Array.Empty<StateMachineBehaviour>(),
                        false),
                });

            var cloneContext = new CloneContext(
                GenericPlatformAnimatorBindings.Instance);
            var indexClip = VirtualClip.Clone(cloneContext, graphClip);
            var animationIndex = new AnimationIndex(
                new VirtualNode[] { indexClip });

            var committed = UnityAnimationEvidenceCapture.ObserveGraph(graph, new StubBindings());
            var evidence = UnityAnimationEvidenceCapture
                .CaptureWithAnimationIndex(
                    AnalyzedRendererPath,
                    new[] { initial },
                    graph,
                    committed,
                    animationIndex,
                    AlphaPolicyBounds.Inert,
                    out _,
                    SelectFixtureRequest,
                    CaptureFixtureMaterials);
            Assert.That(committed, Has.Count.EqualTo(1),
                "A second renderer must not inherit the first path's virtual clip.");

            Assert.That(evidence.Clips, Has.Count.EqualTo(2));
            Assert.That(evidence.Clips[0].Name, Is.EqualTo("index twin"));
            Assert.That(
                evidence.Clips[0].IsFromAdditiveLayer, Is.False);
            Assert.That(evidence.Clips[1].Name, Is.EqualTo("index twin"));
            Assert.That(
                evidence.Clips[1].IsFromAdditiveLayer, Is.False);
        }

        /// <summary>
        /// Selection is a whole-batch pass, and the capture that follows it is
        /// the only one: every admitted material is selected before capture
        /// begins, and the capturer is invoked exactly once with the complete
        /// admitted batch rather than once per material.
        /// </summary>
        [Test]
        public void EverySelectionCompletesBeforeTheSingleClosedCapture()
        {
            var first = NewPoiyomiMaterial();
            var second = NewLilToonMaterial();
            var selected = 0;
            var captureCalls = 0;
            var capturedBatch = Array.Empty<Material>();

            bool Select(
                Material material,
                out CapturedAlphaMaterialFamily family,
                out MaterialEvidenceRequest alphaRelevance,
                out MaterialEvidenceRequest captureSchema)
            {
                Assert.That(
                    captureCalls,
                    Is.Zero,
                    "no evidence may be captured while selection is still running");
                selected++;
                return SelectFixtureRequest(
                    material, out family, out alphaRelevance, out captureSchema);
            }

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                Assert.That(selected, Is.EqualTo(2));
                captureCalls++;
                capturedBatch = materials.ToArray();
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { first },
                new[] { ObservationWithMaterialSwap(second) },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                Select,
                Capture,
                out _);


            Assert.That(
                captureCalls,
                Is.EqualTo(1),
                "the admitted batch must be captured exactly once");
            CollectionAssert.AreEqual(new[] { first, second }, capturedBatch);
        }

        [Test]
        public void ConversionEvidenceIsCapturedWithoutWideningAlphaRelevance()
        {
            var poiyomi = NewPoiyomiMaterial();

            // Off the shader's default of 1, so proving the captured value
            // equals the source material's is not 1 == 1. This is a transient
            // test-owned material, never a source asset.
            poiyomi.SetFloat("_ZWrite", 0f);
            MaterialEvidenceRequest capturerSaw = null;

            bool Select(
                Material material,
                out CapturedAlphaMaterialFamily family,
                out MaterialEvidenceRequest alphaRelevance,
                out MaterialEvidenceRequest captureSchema)
            {
                family = CapturedAlphaMaterialFamily.Poiyomi;
                alphaRelevance = PoiyomiMaterialSemantics.AlphaEvidenceRequest;
                captureSchema = MaterialEvidenceRequest.Combine(
                    alphaRelevance,
                    PoiyomiOpaqueConversion.ConversionEvidenceRequest);
                return true;
            }

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                capturerSaw = request;
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { poiyomi },
                Array.Empty<LiveClipObservation>(),
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                Select,
                Capture,
                out _);


            CollectionAssert.Contains(
                RequestedNames(capturerSaw),
                "_ZWrite",
                "fixture precondition: the capture schema must carry " +
                "conversion-only render state");
            CollectionAssert.DoesNotContain(
                RequestedNames(evidence.AlphaRelevanceRequest),
                "_ZWrite",
                "conversion-only render state became ordinary alpha relevance");

            // The request reaching the capturer proves only what was asked for.
            // This is the evidence the real capture actually returned, so it
            // proves conversion state survives the one capture rather than
            // being requested and dropped.
            var captured = evidence.AdmittedMaterials.Single().Evidence;
            Assert.That(
                captured.TryGetScalar("_ZWrite", out var capturedZWrite),
                Is.True,
                "conversion-only render state was requested but not captured");
            Assert.That(
                capturedZWrite,
                Is.EqualTo(poiyomi.GetFloat("_ZWrite")),
                "captured conversion state disagrees with the source material");

            // The same evidence, read through ordinary alpha proof, still does
            // not see it.
            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    Bound("material._ZWrite"),
                    AnalyzedRendererPath,
                    evidence.AlphaRelevanceRequest,
                    out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant),
                "captured conversion state became an alpha proof input");
        }

        /// <summary>
        /// Conversion evidence widens what the batch capture gathers, not what
        /// ordinary alpha proof considers. lilToon contributes no conversion
        /// request, so a mixed batch must still store exactly the union of the
        /// two families' alpha requests.
        /// </summary>
        [Test]
        public void MixedFamilyClosureKeepsCaptureSchemaApartFromAlphaRelevance()
        {
            var poiyomi = NewPoiyomiMaterial();
            var lilToon = NewLilToonMaterial();
            MaterialEvidenceRequest capturerSaw = null;
            var captureCalls = 0;

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                captureCalls++;
                capturerSaw = request;
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { poiyomi },
                new[] { ObservationWithMaterialSwap(lilToon) },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                Capture,
                out _);


            Assert.That(
                captureCalls,
                Is.EqualTo(1),
                "the admitted batch must still be captured exactly once");

            var expectedAlpha = RequestedNames(
                MaterialEvidenceRequest.Combine(
                    PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                    LilToonMaterialSemantics.AlphaEvidenceRequest));
            CollectionAssert.AreEqual(
                expectedAlpha,
                RequestedNames(evidence.AlphaRelevanceRequest),
                "stored alpha relevance must be exactly the union of the " +
                "admitted families' alpha requests");

            CollectionAssert.Contains(
                RequestedNames(capturerSaw),
                "_EnableOutlines",
                "the capture schema lost Poiyomi's outline evidence");
            foreach (var conversionOnly in ConversionOnlyProperties())
            {
                CollectionAssert.DoesNotContain(
                    RequestedNames(evidence.AlphaRelevanceRequest),
                    conversionOnly,
                    "conversion-only render state widened alpha relevance, " +
                    "including lilToon's: " + conversionOnly);
            }
        }

        /// <summary>
        /// A conversion-only property is still observed and captured like any
        /// other animated binding; it is the stored alpha request that decides
        /// it is not an ordinary alpha proof input. Storing the broader capture
        /// schema instead would resolve this binding as renderer-wide.
        /// </summary>
        [Test]
        public void ConversionOnlyAnimatedBindingIsCapturedYetIrrelevantToAlphaProof()
        {
            var poiyomi = NewPoiyomiMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithFloatBinding("material._ZWrite") },
                new[] { poiyomi },
                EmptyGraph());


            var binding = evidence.Clips.Single().FloatBindings.Single();
            Assert.That(
                binding.PropertyName,
                Is.EqualTo("material._ZWrite"),
                "the conversion-only binding was not captured at all");

            Assert.That(
                UnityAnimationEvidenceCapture.ResolveProofRelevant(
                    binding,
                    AnalyzedRendererPath,
                    evidence.AlphaRelevanceRequest,
                    out _),
                Is.EqualTo(ProofRelevantBindingResolution.Irrelevant),
                "a conversion-only animated property became an ordinary alpha " +
                "proof input");
        }

        [Test]
        public void SlotClosureFailureRetainsGraphFactsAndSiblingEvidence()
        {
            var graph = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[]
                {
                    Layer(AnimatorLayerBlendingMode.Additive, true),
                });

            var initial = NewPoiyomiMaterial();
            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                Array.Empty<LiveClipObservation>(),
                new Material[] { null, initial },
                graph);

            Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().SlotIndex,
                Is.EqualTo(0));
            Assert.That(
                evidence.SlotClosureFailures.Single().Failure,
                Is.EqualTo(
                    MaterialDependencyClosureFailure.MissingCurrentMaterial));

            // The renderer-wide graph facts ride the closed evidence, and
            // the healthy sibling keeps its own slot evidence. The assigned
            // slot's material admits at index 0: the failed slot admitted
            // nothing.
            Assert.That(evidence.HasUnnormalizedDirectBlendTree, Is.True);
            CollectionAssert.AreEqual(
                new[] { -1, 0 }, evidence.CurrentMaterialIndices);
            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
        }

        [Test]
        public void MultiSlotDuplicateCurrentMaterialMapsDeterministically()
        {
            var current = NewPoiyomiMaterial();
            var swapped = NewLilToonMaterial();
            var observation = ObservationWithObjectBinding(
                "m_Materials.Array.data[1]", swapped);

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[] { observation },
                new[] { current, current },
                EmptyGraph());

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            CollectionAssert.AreEqual(
                new[] { 0, 0 }, evidence.CurrentMaterialIndices);
            CollectionAssert.AreEqual(
                new[] { 1 },
                evidence.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices);
        }

        [Test]
        public void SpecialMotionDoesNotAlterClosureOrAdmission()
        {
            var initial = NewPoiyomiMaterial();
            var swapped = NewLilToonMaterial();
            var ordinary = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithMaterialSwap(swapped, false) },
                new[] { initial },
                EmptyGraph());
            var special = CaptureVerified(
                AnalyzedRendererPath,
                new[] { ObservationWithMaterialSwap(swapped, true) },
                new[] { initial },
                EmptyGraph());

            Assert.That(ordinary.Clips.Single().IsSpecialMotion, Is.False);
            Assert.That(special.Clips.Single().IsSpecialMotion, Is.True);
            CollectionAssert.AreEqual(
                RequestedNames(ordinary.AlphaRelevanceRequest),
                RequestedNames(special.AlphaRelevanceRequest));
            CollectionAssert.AreEqual(
                ordinary.CurrentMaterialIndices,
                special.CurrentMaterialIndices);
            CollectionAssert.AreEqual(
                ordinary.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices,
                special.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices);
        }

        [Test]
        public void UnattestedCurrentMaterialClosesAsTheUnsupportedSentinel()
        {
            var material = Own(new Material(Shader.Find("Unlit/Color")));

            var evidence = UnityAnimationEvidenceCapture.Capture(
                AnalyzedRendererPath,
                new[] { material },
                EmptyGraph(),
                new StubBindings(),
                AlphaPolicyBounds.Inert,
                out var admittedLiveMaterials);

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            CollectionAssert.AreEqual(
                evidence.CurrentMaterialIndices, new[] { 0 });
            Assert.That(admittedLiveMaterials, Has.Count.EqualTo(1));
            Assert.That(admittedLiveMaterials[0], Is.SameAs(material));
        }

        /// <summary>
        /// --- Falsifier 1: a capturer that reports no ordinals and fails the
        /// batch silently must throw the nameless-failure defect, never refuse
        /// the renderer. ---
        /// The capturer's bool is reserved for a failure that names no
        /// material; production capturers never produce one, so the capture
        /// treats it as an implementation defect and stops the build instead
        /// of closing the renderer.
        /// </summary>
        [Test]
        public void NamelessBatchFailureThrowsInsteadOfRefusingTheRenderer()
        {
            var first = NewPoiyomiMaterial();
            var second = NewLilToonMaterial();
            var refusedBatch = Array.Empty<Material>();

            bool RefuseCapture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                refusedBatch = materials.ToArray();
                captured = null;
                return false;
            }

            // Fixture precondition: the capturer fails a batch that admission
            // had already populated with multiple distinct materials.
            Assert.Throws<InvalidOperationException>(() =>
                UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                    AnalyzedRendererPath,
                    new[] { first },
                    new[] { ObservationWithMaterialSwap(second) },
                    EmptyGraph(),
                    null,
                    AlphaPolicyBounds.Inert,
                    SelectFixtureRequest,
                    RefuseCapture,
                    out _));
            Assert.That(refusedBatch, Has.Length.EqualTo(2));
            Assert.That(refusedBatch[0], Is.SameAs(first));
            Assert.That(refusedBatch[1], Is.SameAs(second));
        }

        /// <summary>
        /// A mixed batch closes the renderer with per-material outcomes: the
        /// healthy member's slot keeps its real captured evidence, the failed
        /// member arrives as the unsupported sentinel that names the shader
        /// the capture read, and no renderer-wide closure record exists.
        /// </summary>
        [Test]
        public void MixedBatchClosesWithHealthySlotAnalyzableAndPoisonSlotRefused()
        {
            var healthy = NewPoiyomiMaterial();
            var poison = Own(new Material(
                UnattestedShader(
                    "mixed-poison.shader",
                    PoiyomiMaterialSemantics.PoiyomiToonShaderName)));
            _fixtureFamilies.Add(poison, CapturedAlphaMaterialFamily.Poiyomi);

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { healthy, poison },
                Array.Empty<LiveClipObservation>(),
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                CapturerFailingOrdinals(new[] { 1 }),
                out var admittedLiveMaterials);

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(
                evidence.AdmittedMaterials[0].Evidence.TryGetScalar(
                    "_AlphaForceOpaque", out _),
                Is.True,
                "the healthy member's slot must keep real captured evidence");
            // --- Falsifier 2: a sentinel that drops the locked-identity
            // cause must fail the named-cause assertion. ---
            Assert.That(evidence.AdmittedMaterials[1].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(evidence.AdmittedMaterials[1].ShaderName,
                Is.EqualTo(PoiyomiMaterialSemantics.PoiyomiToonShaderName),
                "the failed member's sentinel must name the shader cause");
            Assert.That(evidence.SlotClosureFailures, Is.Empty,
                "a batch failure refuses its own slots through the " +
                "sentinel; it must not add a renderer-wide closure record");
            Assert.That(admittedLiveMaterials, Has.Count.EqualTo(2));
            Assert.That(admittedLiveMaterials[1], Is.SameAs(poison));
        }

        [Test]
        public void AllPoisonBatchProducesAllSlotsRefusedAndNoRendererWideEntry()
        {
            var first = NewPoiyomiMaterial();
            var second = NewLilToonMaterial();

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { first, second },
                Array.Empty<LiveClipObservation>(),
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                CapturerFailingOrdinals(new[] { 0, 1 }),
                out _);

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(evidence.AdmittedMaterials[1].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(evidence.SlotClosureFailures, Is.Empty,
                "a fully failed batch must leave no renderer-wide closure " +
                "record; the renderer-level mirror names the first failed " +
                "slot's way at resolution time");
            Assert.That(evidence.CurrentMaterialIndices,
                Is.EqualTo(new[] { 0, 1 }));
        }

        /// <summary>
        /// A swap value no family selects stays in the admitted index space —
        /// its slot must still reach it — but it joins no capture batch and
        /// arrives as the Unsupported sentinel. The supported current material
        /// is captured alone.
        /// </summary>
        [Test]
        public void UnselectableSwapIsSentinelAndSkipsTheCaptureBatch()
        {
            var supported = NewPoiyomiMaterial();
            var unselectable = Own(new Material(Shader.Find("Unlit/Color")));
            var capturedBatch = Array.Empty<Material>();

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                capturedBatch = materials.ToArray();
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { supported },
                new[] { ObservationWithMaterialSwap(unselectable) },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                Capture,
                out var admittedLiveMaterials);

            Assert.That(
                capturedBatch,
                Is.EqualTo(new[] { supported }),
                "the unselectable swap value must not reach the batch capture");

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(evidence.AdmittedMaterials[1].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(
                RequestedNames(evidence.AlphaRelevanceRequest),
                Is.Not.Empty,
                "the supported material's proof must still gather evidence");
            CollectionAssert.AreEqual(
                evidence.CurrentMaterialIndices, new[] { 0 });
            CollectionAssert.AreEqual(
                evidence.Clips.Single().ObjectBindings.Single()
                    .AdmittedMaterialIndices,
                new[] { 1 },
                "the swap binding must still address the sentinel's index");
            Assert.That(admittedLiveMaterials, Has.Count.EqualTo(2));
            Assert.That(admittedLiveMaterials[1],
                Is.SameAs(unselectable));
        }

        /// <summary>
        /// An unattested CURRENT slot material — the jewelry-renderer shape —
        /// keeps its index beside an attested sibling. The capture batch
        /// receives only the sibling, and both live materials stay paired to
        /// their indices.
        /// </summary>
        [Test]
        public void UnattestedCurrentSlotStaysAdmittedWhileSiblingCaptures()
        {
            var supported = NewPoiyomiMaterial();
            var unattested = Own(new Material(Shader.Find("Unlit/Color")));
            var capturedBatch = Array.Empty<Material>();

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                capturedBatch = materials.ToArray();
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { supported, unattested },
                Array.Empty<LiveClipObservation>(),
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                Capture,
                out var admittedLiveMaterials);

            Assert.That(
                capturedBatch,
                Is.EqualTo(new[] { supported }));

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Poiyomi));
            Assert.That(evidence.AdmittedMaterials[1].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            CollectionAssert.AreEqual(
                evidence.CurrentMaterialIndices, new[] { 0, 1 });
            Assert.That(admittedLiveMaterials[0], Is.SameAs(supported));
            Assert.That(admittedLiveMaterials[1], Is.SameAs(unattested));
        }

        /// <summary>
        /// The real closure path stays conservative from both directions: a
        /// shader no family claims, and a shader carrying a supported name over
        /// a source no attestation can verify. Only the closed batch capture
        /// decides the second case, and its failure refuses that material's
        /// own slots through the unsupported sentinel; the renderer closes
        /// with no renderer-wide refusal.
        /// </summary>
        [Test]
        public void SupportedShaderNameWithUnattestedSourceRefusesItsOwnSlot()
        {
            var material = Own(new Material(
                UnattestedShader(
                    "poiyomi-named.shader",
                    PoiyomiMaterialSemantics.PoiyomiToonShaderName)));

            var evidence = UnityAnimationEvidenceCapture.Capture(
                AnalyzedRendererPath,
                new[] { material },
                EmptyGraph(),
                new StubBindings(),
                AlphaPolicyBounds.Inert,
                out _);

            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(1));
            Assert.That(evidence.AdmittedMaterials[0].Family,
                Is.EqualTo(CapturedAlphaMaterialFamily.Unsupported));
            Assert.That(evidence.AdmittedMaterials[0].ShaderName,
                Is.EqualTo(PoiyomiMaterialSemantics.PoiyomiToonShaderName),
                "the sentinel must name the shader cause the capture read");
            Assert.That(evidence.Clips, Is.Empty);
        }

        [Test]
        public void AvatarGraphRefusalIsCallerMisuseNotClosureFailure()
        {
            var refused = new CommittedControllerGraphResult(
                AvatarAnimationRefusal.UnsupportedAnimatorControllerForm,
                Array.Empty<CommittedLayer>());

            Assert.Throws<InvalidOperationException>(() =>
                UnityAnimationEvidenceCapture.Capture(
                    AnalyzedRendererPath,
                    Array.Empty<Material>(),
                    refused,
                    new StubBindings(),
                    AlphaPolicyBounds.Inert,
                    out _));
        }

        // --- Renderer-scoped material-swap closure ------------------------
        //
        // A material-slot binding addresses exactly one renderer path. Capture
        // analyzes ONE renderer, so a binding on any other path describes a
        // different renderer's slots and is not this renderer's evidence.

        [Test]
        public void ForeignRendererMaterialSlotBindingIsNotRangeCheckedAgainstThisRenderer()
        {
            var current = NewPoiyomiMaterial();
            var foreignSwap = NewPoiyomiMaterial();

            // One slot here; the OTHER renderer animates its slot 1.
            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        ForeignRendererPath,
                        "m_Materials.Array.data[1]",
                        foreignSwap),
                },
                new[] { current },
                EmptyGraph());

            Assert.That(
                evidence.AdmittedMaterials,
                Has.Count.EqualTo(1),
                "only this renderer's current material may be admitted");
            CollectionAssert.AreEqual(new[] { 0 }, evidence.CurrentMaterialIndices);
            Assert.That(
                evidence.Clips.SelectMany(clip => clip.ObjectBindings),
                Is.Empty,
                "a foreign material-slot binding must be omitted entirely, not " +
                "retained with misleading empty material indices");
        }

        [Test]
        public void ForeignRendererSwapMaterialIsNeverSelectedCapturedOrRequestRelevant()
        {
            var current = NewPoiyomiMaterial();
            var foreignSwap = NewLilToonMaterial();

            var selected = new List<Material>();
            var capturedBatch = Array.Empty<Material>();
            var captureCalls = 0;

            bool Select(
                Material material,
                out CapturedAlphaMaterialFamily family,
                out MaterialEvidenceRequest alphaRelevance,
                out MaterialEvidenceRequest captureSchema)
            {
                selected.Add(material);
                return SelectFixtureRequest(
                    material, out family, out alphaRelevance, out captureSchema);
            }

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                captureCalls++;
                capturedBatch = materials.ToArray();
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { current },
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        ForeignRendererPath,
                        "m_Materials.Array.data[0]",
                        foreignSwap),
                },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                Select,
                Capture,
                out _);


            CollectionAssert.AreEqual(
                new[] { current },
                selected,
                "another renderer's swap material reached request selection");
            Assert.That(captureCalls, Is.EqualTo(1));
            CollectionAssert.AreEqual(
                new[] { current },
                capturedBatch,
                "another renderer's swap material reached material capture");

            // The lilToon family contributes request properties Poiyomi does not,
            // so a widened request is directly observable.
            CollectionAssert.AreEqual(
                RequestedNames(PoiyomiMaterialSemantics.AlphaEvidenceRequest),
                RequestedNames(evidence.AlphaRelevanceRequest),
                "another renderer's material widened this renderer's evidence " +
                "request, which also widens what counts as proof-relevant here");
        }

        [Test]
        public void ForeignRendererUnattestedMaterialCannotRefuseThisRenderer()
        {
            var current = NewPoiyomiMaterial();
            // Never registered in _fixtureFamilies, so selection cannot attest it.
            var foreignUnattested = Own(new Material(Shader.Find("Unlit/Color")));

            var capturedBatch = Array.Empty<Material>();
            var captureCalls = 0;

            bool Capture(
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome captured)
            {
                captureCalls++;
                capturedBatch = materials.ToArray();
                return CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out captured);
            }

            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnalyzedRendererPath,
                new[] { current },
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        ForeignRendererPath,
                        "m_Materials.Array.data[0]",
                        foreignUnattested),
                },
                EmptyGraph(),
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                Capture,
                out _);

            Assert.That(captureCalls, Is.EqualTo(1));
            CollectionAssert.AreEqual(
                new[] { current },
                capturedBatch,
                "the closed capturer must see only this renderer's batch");
        }

        [Test]
        public void OwningRendererStillCapturesItsOwnCurrentAndSwappedMaterials()
        {
            var owningCurrent = NewPoiyomiMaterial();
            var owningSwap = NewPoiyomiMaterial();

            // The SAME observation as the foreign cases, analyzed from the
            // renderer that actually owns it.
            var evidence = CaptureVerified(
                ForeignRendererPath,
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        ForeignRendererPath,
                        "m_Materials.Array.data[0]",
                        owningSwap),
                },
                new[] { owningCurrent },
                EmptyGraph());


            Assert.That(
                evidence.AdmittedMaterials,
                Has.Count.EqualTo(2),
                "the owning renderer must still close over its own swap");
            CollectionAssert.AreEqual(new[] { 0 }, evidence.CurrentMaterialIndices);

            var objectBindings = evidence.Clips
                .SelectMany(clip => clip.ObjectBindings)
                .ToArray();
            Assert.That(objectBindings, Has.Length.EqualTo(1));
            Assert.That(objectBindings[0].Path, Is.EqualTo(ForeignRendererPath));
            CollectionAssert.AreEqual(
                new[] { 1 },
                objectBindings[0].AdmittedMaterialIndices,
                "the owning renderer's swap must keep stable admitted indices");
        }

        [Test]
        public void SameSlotPropertyOnAnotherPathDoesNotDisplaceThisRenderersOwnSwap()
        {
            var current = NewPoiyomiMaterial();
            var ownSwap = NewPoiyomiMaterial();
            var foreignSwap = NewPoiyomiMaterial();

            var evidence = CaptureVerified(
                AnalyzedRendererPath,
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        ForeignRendererPath,
                        "m_Materials.Array.data[0]",
                        foreignSwap),
                    ObservationWithMaterialSwapAt(
                        AnalyzedRendererPath,
                        "m_Materials.Array.data[0]",
                        ownSwap),
                },
                new[] { current },
                EmptyGraph());


            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));

            var objectBindings = evidence.Clips
                .SelectMany(clip => clip.ObjectBindings)
                .ToArray();
            Assert.That(
                objectBindings, Has.Length.EqualTo(1),
                "only the analyzed renderer's own slot binding survives");
            Assert.That(objectBindings[0].Path, Is.EqualTo(AnalyzedRendererPath));
            CollectionAssert.AreEqual(
                new[] { 1 }, objectBindings[0].AdmittedMaterialIndices);
        }

        [Test]
        public void RendererOnTheAvatarRootUsesTheEmptyPath()
        {
            var current = NewPoiyomiMaterial();
            var rootSwap = NewPoiyomiMaterial();

            // A renderer on the avatar root has an empty Unity animation path,
            // so empty must be a valid analyzed path rather than a defect.
            var evidence = CaptureVerified(
                string.Empty,
                new[]
                {
                    ObservationWithMaterialSwapAt(
                        string.Empty, "m_Materials.Array.data[0]", rootSwap),
                },
                new[] { current },
                EmptyGraph());


            Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
            Assert.That(
                evidence.Clips.SelectMany(clip => clip.ObjectBindings).ToArray(),
                Has.Length.EqualTo(1));
        }

        [Test]
        public void NullRendererPathIsACallerDefect()
        {
            var current = NewPoiyomiMaterial();

            Assert.Throws<ArgumentNullException>(() =>
                UnityAnimationEvidenceCapture.Capture(
                    null,
                    new[] { current },
                    EmptyGraph(),
                    new StubBindings(),
                    AlphaPolicyBounds.Inert,
                    out _));
        }

        [Test]
        public void OutOfRangeSlotBindingRecordsPerSlotFailureByDefault()
        {
            var swapMat = Own(new Material(Shader.Find("Hidden/Alrauna/AmuseTests/Opaque")));
            var clip = new LiveClipObservation("Test", false, false, Array.Empty<LiveFloatObservation>(), new[]
            {
                new LiveObjectObservation("Renderer", typeof(MeshRenderer).FullName, "m_Materials.Array.data[1]", new Object[] { swapMat })
            });
            var slotMat = Own(new Material(Shader.Find("Hidden/Alrauna/AmuseTests/Opaque")));
            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                "Renderer",
                new[] { slotMat },
                new[] { clip },
                ValidGraph(),
                null,
                AlphaPolicyBounds.Inert,
                null,
                null,
                out _,
                ignoreOutOfRangeSlots: false);

            Assert.That(evidence.SlotClosureFailures, Has.Count.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().SlotIndex, Is.EqualTo(1));
            Assert.That(
                evidence.SlotClosureFailures.Single().Failure,
                Is.EqualTo(MaterialDependencyClosureFailure.SlotOutOfRange));
            Assert.That(evidence.IgnoredOutOfRangeSlots, Is.Empty);
        }

        [Test]
        public void OutOfRangeSlotBindingIsIgnoredWhenToleranceEnabled()
        {
            var swapMat = Own(new Material(Shader.Find("Hidden/Alrauna/AmuseTests/Opaque")));
            var clip = new LiveClipObservation("Test", false, false, Array.Empty<LiveFloatObservation>(), new[]
            {
                new LiveObjectObservation("Renderer", typeof(MeshRenderer).FullName, "m_Materials.Array.data[1]", new Object[] { swapMat })
            });
            var slotMat = Own(new Material(Shader.Find("Hidden/Alrauna/AmuseTests/Opaque")));
            var evidence = UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                "Renderer",
                new[] { slotMat },
                new[] { clip },
                ValidGraph(),
                null,
                AlphaPolicyBounds.Inert,
                null,
                null,
                out _,
                ignoreOutOfRangeSlots: true);


            Assert.That(evidence.IgnoredOutOfRangeSlots, Is.EquivalentTo(new[] { 1 }));
        }

        private static bool ObserveFiniteExact(AnimationCurve curve)
        {
            var clip = new AnimationClip { name = "finite exact probe" };
            try
            {
                AnimationUtility.SetEditorCurve(clip, FloatBinding, curve);
                return LiveAnimationObservation.ObserveClip(clip, false, false)
                    .Floats.Single().IsFiniteExact;
            }
            finally
            {
                Object.DestroyImmediate(clip);
            }
        }

        private static MaterialEvidenceRequest Relevance()
        {
            return new MaterialEvidenceRequest(
                false,
                false,
                new[] { "_PresenceOnly" },
                new[] { "_Cutoff" },
                new[] { "_Color" },
                new[] { "_MainTexPan" },
                Array.Empty<TexturePropertyEvidenceRequest>());
        }

        // Relevance() plus "_MainTex" requested with scale-offset and source
        // identity, and "_MainTex_ScrollRotate" as an extra requested vector.
        private static MaterialEvidenceRequest RelevanceWithTexture()
        {
            return new MaterialEvidenceRequest(
                false,
                false,
                new[] { "_PresenceOnly" },
                new[] { "_Cutoff" },
                new[] { "_Color" },
                new[] { "_MainTexPan", "_MainTex_ScrollRotate" },
                new[]
                {
                    new TexturePropertyEvidenceRequest(
                        "_MainTex",
                        TextureEvidenceKinds.ScaleOffset |
                        TextureEvidenceKinds.SourceIdentity),
                });
        }

        private static CapturedFloatBinding Bound(string property)
        {
            return new CapturedFloatBinding(
                "Body",
                typeof(SkinnedMeshRenderer).FullName,
                property,
                true,
                new[] { 1f });
        }

        private Material NewPoiyomiMaterial()
        {
            var material = Own(PoiyomiFixtureTestBase.CreateVerifiedMaterial());
            _fixtureFamilies.Add(material, CapturedAlphaMaterialFamily.Poiyomi);
            return material;
        }

        private Material NewLilToonMaterial()
        {
            var material = Own(LilToonFixtureTestBase.CreateVerifiedMaterial());
            _fixtureFamilies.Add(material, CapturedAlphaMaterialFamily.LilToon);
            return material;
        }

        private T Own<T>(T value) where T : UnityEngine.Object
        {
            return _scope.Track(value);
        }

        private CapturedAnimationEvidence CaptureVerified(
            string rendererPath,
            IReadOnlyList<LiveClipObservation> observations,
            IReadOnlyList<Material> currentSlots,
            CommittedControllerGraphResult graph)
        {
            return UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                rendererPath,
                currentSlots,
                observations,
                graph,
                null,
                AlphaPolicyBounds.Inert,
                SelectFixtureRequest,
                CaptureFixtureMaterials,
                out _);
        }

        /// <summary>
        /// Mirrors production's family mapping over the public stand-in
        /// fixtures: each family's existing alpha request is what ordinary
        /// alpha proof may consider, and Poiyomi's capture schema additionally
        /// carries conversion evidence.
        /// </summary>
        private bool SelectFixtureRequest(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            if (_fixtureFamilies.TryGetValue(material, out family))
            {
                if (family == CapturedAlphaMaterialFamily.Poiyomi)
                {
                    alphaRelevance =
                        PoiyomiMaterialSemantics.AlphaEvidenceRequest;
                    captureSchema = MaterialEvidenceRequest.Combine(
                        alphaRelevance,
                        PoiyomiOpaqueConversion.ConversionEvidenceRequest);
                }
                else
                {
                    alphaRelevance =
                        LilToonMaterialSemantics.AlphaEvidenceRequest;
                    captureSchema = alphaRelevance;
                }

                return true;
            }

            alphaRelevance = null;
            captureSchema = null;
            return false;
        }

        private static bool CaptureFixtureMaterials(
            IReadOnlyList<Material> materials,
            IReadOnlyList<CapturedAlphaMaterialFamily> families,
            MaterialEvidenceRequest request,
            AlphaPolicyBounds bounds,
            int cutoutRawMipCap,
            int exactRawMipCap,
            out ClosedAlphaCaptureOutcome captured)
        {
            var inputs = materials
                .Select((material, index) =>
                    new MaterialEvidenceCaptureInput(
                        material,
                        request,
                        UnityMaterialSemantics.AlphaPredicateRequestFor(
                            material, families[index])))
                .ToArray();
            var evidence = UnityMaterialEvidenceCapture.Capture(
                inputs, bounds);
            captured = new ClosedAlphaCaptureOutcome(
                evidence.Select((value, index) =>
                        families[index] == CapturedAlphaMaterialFamily.Poiyomi
                            ? (CapturedAlphaMaterial)new CapturedPoiyomiMaterial(
                                families[index], value, default)
                            : new CapturedLilToonMaterial(families[index], value, null))
                    .ToArray(),
                Array.Empty<int>());
            return true;
        }

        /// <summary>
        /// The mixed-batch fixture capturer: every member is really captured,
        /// then the named batch positions are replaced by the same unsupported
        /// sentinel production builds, so the capture mapping under test sees
        /// survivors and failing ordinals in one outcome.
        /// </summary>
        private static ClosedAlphaMaterialCapturer CapturerFailingOrdinals(
            IReadOnlyList<int> failedOrdinals)
        {
            return (
                IReadOnlyList<Material> materials,
                IReadOnlyList<CapturedAlphaMaterialFamily> families,
                MaterialEvidenceRequest request,
                AlphaPolicyBounds bounds,
                int cutoutRawMipCap,
                int exactRawMipCap,
                out ClosedAlphaCaptureOutcome outcome) =>
            {
                CaptureFixtureMaterials(
                    materials, families, request, bounds,
                    int.MaxValue, int.MaxValue, out var batch);
                var failedSet = new HashSet<int>(failedOrdinals);
                var survivors = batch.Captured
                    .Where((_, index) => !failedSet.Contains(index))
                    .ToList();
                outcome = new ClosedAlphaCaptureOutcome(
                    survivors, failedOrdinals);
                return true;
            };
        }

        private static LiveClipObservation ObservationWithMaterialSwap(
            params Material[] materials)
        {
            return ObservationWithMaterialSwap(materials, false);
        }

        private static LiveClipObservation ObservationWithMaterialSwap(
            Material material,
            bool isSpecialMotion)
        {
            return ObservationWithMaterialSwap(
                new[] { material }, isSpecialMotion);
        }

        private static LiveClipObservation ObservationWithMaterialSwap(
            Material[] materials,
            bool isSpecialMotion)
        {
            return ObservationWithMaterialSwapAt(
                AnalyzedRendererPath,
                "m_Materials.Array.data[0]",
                isSpecialMotion,
                materials);
        }

        /// <summary>
        /// A material-slot swap authored at an arbitrary renderer path, so a
        /// test can express another renderer's animation without pretending it
        /// belongs to the renderer under analysis.
        /// </summary>
        private static LiveClipObservation ObservationWithMaterialSwapAt(
            string path,
            string propertyName,
            params Material[] materials)
        {
            return ObservationWithMaterialSwapAt(
                path, propertyName, false, materials);
        }

        private static LiveClipObservation ObservationWithMaterialSwapAt(
            string path,
            string propertyName,
            bool isSpecialMotion,
            Material[] materials)
        {
            return new LiveClipObservation(
                "swap",
                isSpecialMotion,
                false,
                Array.Empty<LiveFloatObservation>(),
                new[]
                {
                    new LiveObjectObservation(
                        path,
                        typeof(SkinnedMeshRenderer).FullName,
                        propertyName,
                        materials.Cast<UnityEngine.Object>().ToArray()),
                });
        }

        /// <summary>
        /// Requested names carried by Poiyomi's conversion evidence but by
        /// neither family's alpha request, derived rather than retyped so the
        /// assertions cannot drift from the vendor recipe.
        /// </summary>
        private static string[] ConversionOnlyProperties()
        {
            var alpha = RequestedNames(
                MaterialEvidenceRequest.Combine(
                    PoiyomiMaterialSemantics.AlphaEvidenceRequest,
                    LilToonMaterialSemantics.AlphaEvidenceRequest));
            var conversionOnly = RequestedNames(
                    PoiyomiOpaqueConversion.ConversionEvidenceRequest)
                .Except(alpha, StringComparer.Ordinal)
                .ToArray();
            Assert.That(
                conversionOnly,
                Contains.Item("_ZWrite"),
                "fixture precondition: conversion evidence must carry render " +
                "state no alpha request asks for");
            return conversionOnly;
        }

        private static LiveClipObservation ObservationWithFloatBinding(
            string propertyName)
        {
            return new LiveClipObservation(
                "floats",
                false,
                false,
                new[]
                {
                    new LiveFloatObservation(
                        AnalyzedRendererPath,
                        typeof(SkinnedMeshRenderer).FullName,
                        propertyName,
                        true,
                        new[] { 1f }),
                },
                Array.Empty<LiveObjectObservation>());
        }

        private static LiveClipObservation ObservationWithSlotValue(
            UnityEngine.Object value)
        {
            return ObservationWithObjectBinding(
                "m_Materials.Array.data[0]", value);
        }

        private static LiveClipObservation ObservationWithObjectBinding(
            string propertyName,
            UnityEngine.Object value)
        {
            return new LiveClipObservation(
                "objects",
                false,
                false,
                Array.Empty<LiveFloatObservation>(),
                new[]
                {
                    new LiveObjectObservation(
                        "Body",
                        typeof(SkinnedMeshRenderer).FullName,
                        propertyName,
                        new[] { value }),
                });
        }

        private static CommittedControllerGraphResult EmptyGraph()
        {
            return new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                Array.Empty<CommittedLayer>());
        }

        private static CommittedControllerGraphResult ValidGraph()
        {
            return EmptyGraph();
        }

        private static CommittedLayer Layer(
            AnimatorLayerBlendingMode blendingMode,
            bool hasUnnormalizedDirectBlendTree)
        {
            return new CommittedLayer(
                "controller",
                0,
                blendingMode,
                Array.Empty<AnimationClip>(),
                Array.Empty<StateMachineBehaviour>(),
                hasUnnormalizedDirectBlendTree);
        }

        private static string[] RequestedNames(MaterialEvidenceRequest request)
        {
            return request.PresenceProperties
                .Concat(request.ScalarProperties)
                .Concat(request.ColorProperties)
                .Concat(request.VectorProperties)
                .Concat(request.TextureProperties.Select(value =>
                    value.PropertyName))
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
        }

        private sealed class StubBindings : IPlatformAnimatorBindings
        {
            private readonly Motion _special;

            internal StubBindings(Motion special = null)
            {
                _special = special;
            }

            public bool IsSpecialMotion(Motion motion)
            {
                return ReferenceEquals(motion, _special);
            }
        }
    }
}
