using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Tests.Editor.Shared;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.DryRun;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

[assembly: ExportsPlugin(typeof(
    Alrauna.Amuse.Tests.Editor.Build
        .AlphaSeparationApplyTests.AlphaSeparationApplyTestPlugin))]

[assembly: ExportsPlugin(typeof(
    Alrauna.Amuse.Tests.Editor.Build
        .AlphaSeparationApplyTests.AlphaSeparationSeamPlugin))]

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The third pass's validation, finalization, sweep and apply behaviour,
    /// driven through real NDMF builds.
    /// <para>
    /// Most falsifiers run the production three-pass lifecycle on a
    /// test-local plugin whose barrier substitutes only the verified
    /// conversion seam. Falsifiers 4, 15 and 17 cannot call
    /// <c>PrepareSurvivingSet</c> outside a pass — it reads the reactivated
    /// <c>AnimationIndex</c> — so they drive it through a second test-local
    /// plugin whose third pass calls the production method exactly once and
    /// never applies, the same lifecycle route
    /// <c>AnimatorServicesReactivationCharacterizationTests</c> establishes.
    /// </para>
    /// </summary>
    /// <remarks>
    /// The one stand-in locked pair row stays by design (2026-11-10). It
    /// proves unlock window mechanics, not the identity of the original.
    /// That row sets
    /// <see cref="TransientUnlockTestKnobs.OriginalAttestation"/> to an
    /// explicit always-true stub. The gated real-lock tests prove identity.
    /// </remarks>
    public sealed class AlphaSeparationApplyTests
    {
        private readonly TestTransientScope _scope =
            new TestTransientScope(allowDestroyingAssets: true);

        private T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null)
            {
                _scope.Track(obj);
            }

            return obj;
        }

        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void PinPerTextureAnisotropicFiltering()
        {
            TransientUnlockTestKnobs.Reset();
            _filteringPin = new AnisotropicFilteringPin();
        }

        [TearDown]
        public void TearDown()
        {
            TransientUnlockTestKnobs.Reset();
            _filteringPin.Dispose();
            AlphaSeparationSplitTests.DeleteSplitFolder();
            AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            _scope.TearDown();
        }

        /// <summary>
        /// The refusal boundary is the closed <see cref="PreparationRefusal"/>
        /// enum: <c>None</c> is not a refusal, so the factory answers the
        /// prepared no-mutation decision, and a named refusal is never
        /// prepared.
        /// </summary>
        [Test]
        public void PreparationRefusalRequiresAReason()
        {
            var none = AmusePreparationDecision.Refused(
                PreparationRefusal.None);
            Assert.That(none.IsPrepared, Is.True);
            Assert.That(none.HasMutation, Is.False);

            var refused = AmusePreparationDecision.Refused(
                PreparationRefusal.StaleSamplingPolicy);
            Assert.That(refused.IsPrepared, Is.False);
            Assert.That(
                refused.Refusal,
                Is.EqualTo(PreparationRefusal.StaleSamplingPolicy));
        }

        [Test]
        public void PrepareSurvivingSetStoresSurvivingCandidatesOnState()
        {
            var state = new AmusePlatformFinishState();
            var list = new List<List<PreparedSlotSeparation>>();
            state.SeparationSurvivingCandidates = list;
            Assert.That(state.SeparationSurvivingCandidates, Is.SameAs(list));
        }

        /// <summary>
        /// A standing guard for the asset-ownership boundary: generated output
        /// belongs to the NDMF asset saver, so no AMUSE Editor source may reach
        /// past it into the asset database itself. This runs with every suite, so
        /// a future change that adds custom persistence fails here rather than
        /// waiting for someone to repeat a one-off scan by hand.
        /// </summary>
        [Test]
        public void ProductionEditorCodePersistsOnlyThroughTheNdmfAssetSaver()
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(AlphaSeparationApply).Assembly);
            Assert.That(
                package,
                Is.Not.Null,
                "could not resolve the AMUSE package from its Editor assembly, so " +
                "the production source could not be scanned");

            var editorRoot = Path.Combine(package.resolvedPath, "Editor");
            Assert.That(
                Directory.Exists(editorRoot),
                Is.True,
                "expected AMUSE Editor sources at " + editorRoot);

            var sources = Directory.GetFiles(
                editorRoot, "*.cs", SearchOption.AllDirectories);
            Assert.That(
                sources,
                Is.Not.Empty,
                "scanned no AMUSE Editor source files under " + editorRoot +
                ", so this test proved nothing");

            var offenders = sources
                .Where(path =>
                {
                    var text = File.ReadAllText(path);
                    return text.Contains("AssetDatabase.CreateAsset") ||
                           text.Contains("AssetDatabase.AddObjectToAsset");
                })
                .Select(path => path
                    .Substring(package.resolvedPath.Length)
                    .Replace('\\', '/')
                    .TrimStart('/'))
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToList();

            Assert.That(
                offenders,
                Is.Empty,
                "AMUSE production code must persist generated output only through " +
                "BuildContext.AssetSaver, but these files call the asset database " +
                "directly: " + string.Join(", ", offenders));
        }

        // --- Test-local plugins, platforms and the seam probe --------------

        internal const string ApplyTestPlatformName =
            "com.alrauna.amuse.tests.alpha-separation-apply";

        internal const string SeamTestPlatformName =
            "com.alrauna.amuse.tests.alpha-separation-seam";

        internal sealed class ApplyTestPlatform : INDMFPlatformProvider
        {
            internal static readonly ApplyTestPlatform Instance =
                new ApplyTestPlatform();

            public string QualifiedName => ApplyTestPlatformName;
            public string DisplayName => "AMUSE alpha separation apply";
        }

        internal sealed class SeamTestPlatform : INDMFPlatformProvider
        {
            internal static readonly SeamTestPlatform Instance =
                new SeamTestPlatform();

            public string QualifiedName => SeamTestPlatformName;
            public string DisplayName => "AMUSE alpha separation seam";
        }

        /// <summary>
        /// The production-like apply lifecycle: bindings capture under the
        /// active extension, the extension-free barrier, an inert probe pass
        /// between barrier and third pass, then the real
        /// <see cref="AlphaSeparationApply.Execute"/> under a reactivated
        /// extension. The production plugin runs on the VRChat platform only,
        /// so on this dedicated platform it never runs and this plugin is the
        /// whole lifecycle.
        /// </summary>
        [RunsOnPlatforms(ApplyTestPlatformName)]
        public sealed class AlphaSeparationApplyTestPlugin :
            Plugin<AlphaSeparationApplyTestPlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.alpha-separation-apply-plugin";

            protected override void Configure()
            {
                var sequence = InPhase(BuildPhase.PlatformFinish);

                // The structural graph check runs extension-free and
                // first, exactly as the production plugin and the seam
                // plugin run it. A vendor animator pass that already
                // virtualized the controllers leaves the live committed
                // controller with empty layers while an animator scope
                // is active. An in-scope enumeration then reads no clips
                // at all. Enumerating before the scope stores the
                // committed graph the barrier reads, the same stored
                // graph the production barrier reads.
                sequence.Run(
                    "AMUSE test structural graph check",
                    AmuseStructuralGraphCheck.Execute);

                // The production topology runs the bindings capture and
                // the barrier inside one animator scope, and the swap-in
                // inside the barrier reads the live AnimationIndex. The
                // probe between the scopes stays extension-free, so it
                // can only touch renderer components and committed
                // animator assets, exactly the foreign-pass interference
                // the late-validation design must survive.
                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner =>
                    {
                        inner.Run(
                            "AMUSE test bindings capture", CapturePass);
                        inner.Run("AMUSE test barrier", BarrierPass);
                    });

                sequence.Run("AMUSE test armed probe", ProbePass);

                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner => inner.Run(
                        AlphaSeparationApply.PassName,
                        ctx => AlphaSeparationApply.Execute(ctx)));
            }
        }

        /// <summary>
        /// The seam lifecycle for the falsifiers that must observe prepared
        /// state across <c>PrepareSurvivingSet</c>: the third pass calls the
        /// production method exactly once under the reactivated extension and
        /// returns without ever calling <c>ApplyFinalization</c>, so nothing
        /// writes to the build avatar after it.
        /// </summary>
        [RunsOnPlatforms(SeamTestPlatformName)]
        public sealed class AlphaSeparationSeamPlugin :
            Plugin<AlphaSeparationSeamPlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.alpha-separation-seam-plugin";

            protected override void Configure()
            {
                var sequence = InPhase(BuildPhase.PlatformFinish);

                sequence.Run(
                    "AMUSE test structural graph check",
                    AmuseStructuralGraphCheck.Execute);
                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner => inner.Run(
                        "AMUSE test bindings capture", CapturePass));

                sequence.Run("AMUSE test barrier", BarrierPass);

                sequence.Run("AMUSE test armed probe", ProbePass);

                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner => inner.Run(
                        "AMUSE test preparation seam", SeamPass));
            }

            private static void SeamPass(BuildContext context)
            {
                var state = context.GetState<AmusePlatformFinishState>();
                var probe = context.GetState<AlphaSeparationSeamProbe>();
                probe.State = state;

                probe.RendererDigestBefore = DigestRenderers(
                    context.AvatarRootObject);
                probe.CurveDigestBefore = DigestCurves(context, state);

                // Recorded before prepare: the sweep that prepare runs destroys
                // unreferenced transients, so the references must be taken
                // while they are still alive.
                if (state.Separation != null)
                {
                    probe.RecordedClones.AddRange(state.Separation.CreatedClones);
                    probe.RecordedMeshClones.AddRange(
                        state.Separation.Renderers.Select(
                            prepared => prepared.MeshClone));
                }

                probe.Decision = AlphaSeparationApply.PrepareSurvivingSet(
                    context, state, out var finalization);
                probe.Finalization = finalization;

                probe.RendererDigestAfter = DigestRenderers(
                    context.AvatarRootObject);
                probe.CurveDigestAfter = DigestCurves(context, state);
            }
        }

        public sealed class AlphaSeparationSeamProbe
        {
            internal AmusePlatformFinishState State { get; set; }
            internal AmusePreparationDecision Decision { get; set; }
            internal AlphaSeparationFinalization Finalization { get; set; }

            public readonly List<Material> RecordedClones =
                new List<Material>();

            public readonly List<Mesh> RecordedMeshClones =
                new List<Mesh>();

            public string RendererDigestBefore { get; set; }
            public string RendererDigestAfter { get; set; }
            public string CurveDigestBefore { get; set; }
            public string CurveDigestAfter { get; set; }

            internal int SlotRefusals(AlphaSeparationSlotRefusal reason)
            {
                return State.SlotRefusalCount(reason);
            }
        }

        // --- Test-local pass bodies and scopes ------------------------------

        /// <summary>
        /// The real bindings capture pass, followed by the marker-stub
        /// override: when a test arms special clip names, the barrier is
        /// handed a stub host bindings that reports those clips as special
        /// motions. The marker stub gives the suite exact control over
        /// which clips count as special motions. The live marker route is
        /// exercised by the survival audit of stage 1b.
        /// </summary>
        private static void CapturePass(BuildContext context)
        {
            AmuseAnimatorBindingsCapture.Execute(context);
            if (SpecialClipNames.Count > 0)
            {
                context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                    new MarkerStubBindings();
            }
        }

        /// <summary>
        /// The real extension-free barrier. A test that arms
        /// <see cref="ProductionCaptureScope"/> drives the production
        /// entry with no seam delegates over installed vendor materials;
        /// every other test runs through the public-fixture seams below.
        /// The conversion delegate defaults to the family-routing verified
        /// seam; a test that must substitute a different conversion
        /// boundary — e.g. an identity mapping — arms
        /// <see cref="ConversionOverride"/> for the duration of its build,
        /// the same way <see cref="SpecialClipNames"/> works.
        /// </summary>
        private static void BarrierPass(BuildContext context)
        {
            if (ProductionCapture)
            {
                // The production entry with no seam delegates: the
                // production selection, capture, resolution, and
                // conversion steps. The presenter fails on any consent
                // subject, because a build over installed lilToon 2.4.1
                // materials must raise none.
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    consentPresenter: subjects =>
                    {
                        Assert.That(
                            subjects, Is.Empty,
                            "a build over installed lilToon materials " +
                            "must raise no consent subjects. A subject " +
                            "names what the installed attestation " +
                            "refused");
                        return true;
                    });
                return;
            }

            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                VerifiedLilToonTestSeams.SelectVerifiedFixtureRequest,
                VerifiedLilToonTestSeams.CaptureVerifiedFixtureMaterials,
                VerifiedLilToonTestSeams.VerifiedAlphaOnly,
                ConversionOverride ??
                    VerifiedPoiyomiTestSeams.VerifiedConversion,
                VerifiedFamilyConversion,
                consentPresenter: subjects => true,
                lockedOriginalAttestation: TransientUnlockTestKnobs
                    .OriginalAttestation);
        }

        /// <summary>
        /// Routes the family-agnostic lilToon conversion seam parameter to
        /// the family-specific verified seam function by fixture shader
        /// reference: the transparent stand-in to
        /// <see cref="VerifiedLilToonTestSeams.VerifiedTransparentConversionStep"/>,
        /// everything else — the cutout stand-in first of all — to
        /// <see cref="VerifiedLilToonTestSeams.VerifiedConversion"/>, whose
        /// behavior for those materials is exactly what every pre-existing
        /// expectation here was written against.
        /// </summary>
        private static bool VerifiedFamilyConversion(
            Material live,
            CapturedMaterialEvidence derived,
            bool allowDepthTestChange,
            Material preparedOpaque,
            out Material opaque,
            out LilToonOpaqueConversionRefusal refusal,
            out bool depthTestDivergence)
        {
            if (live != null && live.shader == Shader.Find(
                    LilToonFixtureTestBase.TransparentConversionShaderName))
            {
                return VerifiedLilToonTestSeams
                    .VerifiedTransparentConversionStep(
                        live, derived, allowDepthTestChange, preparedOpaque,
                        out opaque, out refusal, out depthTestDivergence);
            }

            return VerifiedLilToonTestSeams.VerifiedConversion(
                live, derived, allowDepthTestChange, preparedOpaque,
                out opaque, out refusal, out depthTestDivergence);
        }

        private static VerifiedPoiyomiConversion ConversionOverride
        {
            get;
            set;
        }

        private sealed class ConversionOverrideScope : IDisposable
        {
            private readonly VerifiedPoiyomiConversion previous;

            internal ConversionOverrideScope(
                VerifiedPoiyomiConversion conversion)
            {
                previous = ConversionOverride;
                ConversionOverride = conversion;
            }

            public void Dispose()
            {
                ConversionOverride = previous;
            }
        }

        /// <summary>
        /// True while one test drives the barrier through the production
        /// entry with no seam delegates, so the production selection, the
        /// production closed capture with real source attestation, the
        /// production resolution, and the production conversion steps run
        /// over installed vendor materials. The scope restores the seam
        /// route even on failure.
        /// </summary>
        private static bool ProductionCapture { get; set; }

        // Internal, not private: the production-order vendor fixtures
        // of the same assembly run their tier B twins through this
        // scope, so the twins drive the production barrier entry over
        // real installed materials exactly as the twins in this suite
        // do.
        internal sealed class ProductionCaptureScope : IDisposable
        {
            private readonly bool previous;

            internal ProductionCaptureScope()
            {
                previous = ProductionCapture;
                ProductionCapture = true;
            }

            public void Dispose()
            {
                ProductionCapture = previous;
            }
        }

        /// <summary>
        /// The armed probe pass between the barrier and the third pass. The
        /// action runs extension-free, so it can only touch renderer
        /// components and committed animator assets — exactly the
        /// foreign-pass interference the late-validation design must survive.
        /// </summary>
        private static void ProbePass(BuildContext context)
        {
            ProbeAction?.Invoke(context);
        }

        private static HostLifecycleFacts SupportedFacts()
        {
            return new HostLifecycleFacts(
                "2022.3.22f1",
                "1.14.4",
                "3.10.4",
                "3.10.4",
                WellKnownPlatforms.VRChatAvatar30,
                AmuseBuildPath.NonPlayNdmfBuild,
                hasAssetSaver: true,
                hasAssetContainer: true,
                hasObjectRegistry: true,
                hasErrorReport: true);
        }

        private static IReadOnlyCollection<string> SpecialClipNames
        {
            get;
            set;
        } = Array.Empty<string>();

        private sealed class MarkerBindingsScope : IDisposable
        {
            private readonly IReadOnlyCollection<string> previous;

            internal MarkerBindingsScope(params string[] clipNames)
            {
                previous = SpecialClipNames;
                SpecialClipNames = clipNames;
            }

            public void Dispose()
            {
                SpecialClipNames = previous;
            }
        }

        // Kept stand-in reason (stage 5, 2026-11-10): the stub gives the
        // suite exact special-clip control. No vendor binding reports a
        // chosen clip as a special motion.
        private sealed class MarkerStubBindings : IPlatformAnimatorBindings
        {
            public bool IsSpecialMotion(Motion motion)
            {
                return motion is AnimationClip clip &&
                       SpecialClipNames.Contains(clip.name);
            }

            public IEnumerable<(object, RuntimeAnimatorController, bool)>
                GetInnateControllers(GameObject root)
            {
                return GenericPlatformAnimatorBindings.Instance
                    .GetInnateControllers(root);
            }

            public void CommitControllers(
                GameObject root,
                IDictionary<object, RuntimeAnimatorController> controllers)
            {
                GenericPlatformAnimatorBindings.Instance.CommitControllers(
                    root, controllers);
            }
        }

        private static Action<BuildContext> ProbeAction { get; set; }

        internal sealed class ProbeScope : IDisposable
        {
            private readonly Action<BuildContext> previous;

            internal ProbeScope(Action<BuildContext> action)
            {
                previous = ProbeAction;
                ProbeAction = action;
            }

            public void Dispose()
            {
                ProbeAction = previous;
            }
        }

        // --- Digests -------------------------------------------------------

        /// <summary>
        /// A structural digest of every renderer on the avatar: animation
        /// path, shared mesh identity, and the full shared-materials array by
        /// name and instance id. It is stable under no mutation and sensitive
        /// to any mesh or material-slot change.
        /// </summary>
        private static string DigestRenderers(GameObject avatarRoot)
        {
            var parts = new List<string>();
            foreach (var renderer in avatarRoot
                         .GetComponentsInChildren<Renderer>(true))
            {
                var path = AnimationUtility.CalculateTransformPath(
                    renderer.transform, avatarRoot.transform);
                var mesh = renderer is SkinnedMeshRenderer skinned
                    ? skinned.sharedMesh
                    : null;
                var materials = renderer.sharedMaterials
                    ?? Array.Empty<Material>();
                parts.Add(
                    path + "|mesh=" + DescribeObject(mesh) + "|materials=" +
                    string.Join(",", materials.Select(DescribeObject)));
            }

            return string.Join(";;", parts);
        }

        /// <summary>
        /// A digest of every live object-reference curve the reactivated
        /// index associates with the prepared renderers' paths.
        /// </summary>
        private static string DigestCurves(
            BuildContext context,
            AmusePlatformFinishState state)
        {
            if (state.Separation == null)
            {
                return string.Empty;
            }

            var index = context.Extension<AnimatorServicesContext>()
                .AnimationIndex;
            var parts = new List<string>();
            foreach (var prepared in state.Separation.Renderers)
            {
                foreach (var clip in index
                             .GetClipsForObjectPath(prepared.RendererPath)
                             .ToList())
                {
                    foreach (var binding in clip.GetObjectCurveBindings())
                    {
                        parts.Add(
                            prepared.RendererPath + "|" +
                            clip.Name + "|" +
                            binding.path + "|" +
                            binding.type.FullName + "|" +
                            binding.propertyName + "|" +
                            AlphaSeparationTestLifecycle.DescribeCurve(clip.GetObjectCurve(binding)));
                    }
                }
            }

            return string.Join(";;", parts);
        }

        private static string DescribeObject(UnityEngine.Object obj)
        {
            return obj == null
                ? "<null>"
                : obj.name + "#" + obj.GetInstanceID();
        }

        // --- Fixture helpers -----------------------------------------------

        private static string CommittedCurve(
            GameObject root,
            string rendererPath,
            string propertyName)
        {
            var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                root, rendererPath, propertyName);
            Assert.That(committed, Is.Not.Null,
                "no committed clip carried the binding under test");
            return CurveDescription.DescribeAuthoredCurve(committed, rendererPath,
                propertyName);
        }

        private static void AssertNoFeatureRefusals(
            AmusePlatformFinishState state,
            AlphaSeparationSlotRefusal admittedReason =
                AlphaSeparationSlotRefusal.None)
        {
            foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                         typeof(AlphaSeparationSlotRefusal)))
            {
                if (reason == AlphaSeparationSlotRefusal.None ||
                    reason == admittedReason)
                {
                    continue;
                }

                Assert.That(
                    state.SlotRefusalCount(reason), Is.Zero,
                    "unexpected feature refusal bucket " + reason);
            }

            if (admittedReason != AlphaSeparationSlotRefusal.None)
            {
                Assert.That(
                    state.SlotRefusalCount(admittedReason), Is.EqualTo(1),
                    "expected feature refusal bucket " + admittedReason);
            }
        }

        /// <summary>
        /// Writes the pinned Poiyomi 9.3.64 Fade preset's render state onto
        /// the stand-in, so the fixture converts instead of classifying
        /// AlreadyOpaque. See
        /// <see cref="PoiyomiFixtureTestBase.ApplyConvertibleRenderState"/>.
        /// </summary>
        private static void ApplyVendorFadeRenderState(Material material)
        {
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
        }

        /// <summary>
        /// A non-forced Poiyomi material whose alpha proof is genuinely
        /// texture-backed with a non-identity <c>_MainTex</c> ST, mirroring
        /// the preparation suite's helper of the same shape. The shader is
        /// the installed bundled Poiyomi Toon shader loaded by the
        /// production GUID pin, because a name lookup can answer with a
        /// stand-in or a foreign shader that shares the vendor name. Every
        /// gate the attested source requires proven zero is set explicitly.
        /// </summary>
        private static Material TextureBackedNonIdentityStMaterial(
            Texture texture, Vector2 scale, Vector2 offset)
        {
            var material = NewRealPoiyomiOpaqueMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", Color.white);
            material.SetTexture("_MainTex", texture);
            material.SetTextureScale("_MainTex", scale);
            material.SetTextureOffset("_MainTex", offset);
            material.SetVector("_MainTexPan", Vector4.zero);
            material.SetFloat("_MainTexUV", 0f);
            material.SetFloat("_MainPixelMode", 0f);
            material.SetFloat("_MainTexStochastic", 0f);
            material.SetFloat("_PoiParallax", 0f);
            material.SetFloat("_PoiInternalParallax", 0f);
            ApplyVendorFadeRenderState(material);
            return material;
        }

        /// <summary>
        /// A single triangle carrying one constant UV inside a texel, so a
        /// texture-backed proof can map the triangle into texel space.
        /// <see cref="AlphaSeparationTestLifecycle.SingleTriangleMesh"/>
        /// alone has no UV channel and can only back constant-material
        /// proofs.
        /// </summary>
        private static Mesh TexturedSingleTriangleMesh()
        {
            var mesh = AlphaSeparationTestLifecycle.SingleTriangleMesh();
            mesh.uv = new[]
            {
                new Vector2(0.25f, 0.25f),
                new Vector2(0.25f, 0.25f),
                new Vector2(0.25f, 0.25f),
            };
            return mesh;
        }

        private static Mesh TwoTriangleMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero, Vector3.right, Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            return mesh;
        }

        // --- Falsifier 1: wholly opaque slot -------------------------------

        /// <summary>
        /// Replaces WhollyOpaqueSlotReplacesOnlyItsMaterial (stage 4,
        /// V12, fix round 1). The same wholly-opaque apply contract over
        /// a material on the GUID-loaded bundled 9.3 shader, through a
        /// real build with the apply pass and the production capture
        /// delegates.
        /// </summary>
        [Test]
        public void WhollyOpaqueSlotReplacesOnlyItsMaterialWithRealPoiyomi()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE wholly opaque apply real");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var material = Track(NewRealPoiyomiOpaqueMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, material);

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the slot must be prepared");
                Assert.That(
                    state.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "fixture precondition: the material must convert, or " +
                    "the applied result proves nothing");

                var clone = state.Separation.OpaqueBySource[material];
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(clone),
                    "the wholly opaque slot must carry the opaque result");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "a wholly opaque slot must not touch the mesh");
                Assert.That(mesh.subMeshCount, Is.EqualTo(1),
                    "a wholly opaque slot must not change the submesh count");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));
                AssertNoFeatureRefusals(state);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DisabledRendererWithToggledOnAnimationIsAdmittedAndOptimized()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE disabled toggled apply");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var material = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, material);
                renderer.enabled = false;

                var clip = Track(new AnimationClip());
                clip.SetCurve("body", typeof(SkinnedMeshRenderer), "m_Enabled", AnimationCurve.Linear(0f, 0f, 1f, 1f));
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE toggled renderer graph", clip);

                var context = AvatarProcessor.ProcessAvatar(root, ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                // Assertions
                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the disabled renderer must analyze");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the disabled renderer must analyze");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the slot must be prepared");
                Assert.That(state.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "fixture precondition: the material must convert");

                var clone = state.Separation.OpaqueBySource[material];
                Assert.That(renderer.sharedMaterials[0], Is.SameAs(clone),
                    "the wholly opaque slot must carry the opaque result");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "a wholly opaque slot must not touch the mesh");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));
                AssertNoFeatureRefusals(state);

                // Falsifier: An erroneous disabled renderer filter in AmusePlatformFinishPlugin causes AppliedRendererCount == 0.
                Assert.That(state.AppliedRendererCount, Is.GreaterThan(0),
                    "an erroneously filtered disabled renderer would yield zero applied renderers");

                var committedClip = AlphaSeparationTestLifecycle.CommittedClips(root).First();
                var enabledCurve = AnimationUtility.GetEditorCurve(committedClip,
                    EditorCurveBinding.FloatCurve("body", typeof(SkinnedMeshRenderer), "m_Enabled"));
                Assert.That(enabledCurve, Is.Not.Null,
                    "the m_Enabled float curve must survive commit");
                Assert.That(enabledCurve.length, Is.EqualTo(2),
                    "the m_Enabled float curve keyframes must be preserved");

                var authoredCurve = AnimationUtility.GetEditorCurve(clip,
                    EditorCurveBinding.FloatCurve("body", typeof(SkinnedMeshRenderer), "m_Enabled"));
                Assert.That(authoredCurve, Is.Not.Null,
                    "authored clip must retain its curves");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        // --- Falsifier 59: the current shader hides a swap target's block inputs. ---
        [TestCase("none", true)]
        [TestCase("wide", false)]
        [TestCase("wideCutout", false)]
        [TestCase("indexed", false)]
        [TestCase("late", false)]
        [TestCase("otherSlot", true)]
        // --- Falsifier 61: a sibling's texture materializes its boost into shared evidence. ---
        [TestCase("siblingTexture", false)]
        [TestCase("siblingUnsafe", true)]
        [TestCase("lateSource", false)]
        // --- Falsifier 66: a late binding activates Max after preparation. ---
        [TestCase("lateCurve", false)]
        public void TenZeroSwapBoostIsCapturedAndRevalidated(string blockCase, bool converts)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mixed boost");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var cutout = blockCase == "wideCutout";
                var current = cutout ? Track(NewRealCutoutConversionMaterial(null)) :
                    Track(new Material(LoadInstalledLilToonShader(
                        LilToonSourceAttestation.SupportedShaderGuid, "lilToon main shader")));
                if (cutout) current.SetFloat("_Cutoff", 0.5f);
                var swap = Track(new Material(Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
                Poiyomi100OpaqueConversionTests.ApplyPreset(swap, 3);
                // lilToon also has the boost but calls the selector _BlendOpFA.
                // A block can turn on Max for the Poiyomi swap target alone.
                Assert.That(current.HasProperty("_AddBlendOp"), Is.False);
                swap.SetFloat("_AddBlendOp", 0f);
                swap.SetFloat("_AlphaBoostFA", 0f);
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                if (!cutout)
                {
                    mesh.subMeshCount = 2;
                    mesh.SetIndices(mesh.GetIndices(0), MeshTopology.Triangles, 1);
                }
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, current);
                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE mixed boost", "body", 0, (0f, current), (1f, swap)));
                controller = AlphaSeparationTestLifecycle.NewController(root, "mixed", clip);
                var block = new MaterialPropertyBlock();
                block.SetFloat("_AddBlendOp", 4f);
                if (blockCase == "wide" || cutout) renderer.SetPropertyBlock(block);
                if (blockCase == "siblingTexture" || blockCase == "siblingUnsafe")
                {
                    swap.SetFloat("_AddBlendOp", 4f);
                    swap.SetFloat("_AlphaBoostFA", converts ? 1f : 0f);
                    renderer.sharedMaterials = new[] { current, swap };
                    Assert.That(swap.HasProperty("_BumpMap"), Is.True);
                    block.SetTexture("_BumpMap", Texture2D.normalTexture);
                    block.SetFloat("_AlphaBoostFA", converts ? 0f : 1f);
                    renderer.SetPropertyBlock(block, 1);
                }
                if (blockCase == "indexed") renderer.SetPropertyBlock(block, 0);

                using var capture = new ProductionCaptureScope();
                using var probe = new ProbeScope(_ =>
                {
                    if (blockCase == "late") renderer.SetPropertyBlock(block, 0);
                    if (blockCase == "lateSource") swap.SetFloat("_AddBlendOp", 4f);
                    if (blockCase == "lateCurve")
                    {
                        var target = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                            root, "body", "m_Materials.Array.data[0]");
                        target.SetCurve("body", typeof(SkinnedMeshRenderer), "material._AddBlendOp",
                            AnimationCurve.Constant(0f, 1f, 4f));
                    }
                    if (blockCase == "otherSlot") renderer.SetPropertyBlock(block, 1);
                });
                var context = AvatarProcessor.ProcessAvatar(root, ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();
                Assert.That(context.Successful, Is.True);
                Assert.That(state.OpaqueCandidateTriangleCount, Is.EqualTo(cutout ? 1 : 2));
                var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                    root, "body", "m_Materials.Array.data[0]");
                var curve = AnimationUtility.GetObjectReferenceCurve(committed,
                    EditorCurveBinding.PPtrCurve("body", typeof(SkinnedMeshRenderer), "m_Materials.Array.data[0]"));
                if (cutout)
                {
                    Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1));
                    Assert.That(curve[0].value, Is.Not.SameAs(current));
                }
                else Assert.That(curve[0].value, Is.SameAs(current));
                if (converts)
                {
                    Assert.That(curve[1].value, Is.Not.SameAs(swap));
                    Assert.That(((Material)curve[1].value).GetFloat("_Mode"), Is.Zero);
                }
                else
                {
                    Assert.That(curve[1].value, Is.SameAs(swap));
                }
                if (blockCase == "siblingTexture")
                    Assert.That(renderer.sharedMaterials[1], Is.Not.SameAs(swap),
                        "the indexed sibling still has a safe boost and must convert independently");
                if (blockCase == "siblingUnsafe")
                    Assert.That(renderer.sharedMaterials[1], Is.SameAs(swap));
                Assert.That(state.SlotRefusalCount(AlphaSeparationSlotRefusal.RuntimeMaterialValueNotMapped),
                    Is.EqualTo(blockCase.StartsWith("late", StringComparison.Ordinal) ? 1 : 0),
                    "only the affected slot may lose its proof");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier: prepared under a block, block removed at apply ---

        /// <summary>
        /// The candidate the barrier prepared under a forced-opaque block is
        /// stale once that override is gone: the renderer then shows the
        /// serialized sampled equation, which this fixture's serialized
        /// state does not prove. Apply must refuse the slot instead of
        /// writing a proof the renderer no longer shows.
        /// </summary>
        [Test]
        public void
            CandidatePreparedUnderABlockingProofDoesNotApplyAfterTheBlockIsRemoved()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE removed block apply");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var material = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, material);

                var block = new MaterialPropertyBlock();
                block.SetFloat("_AlphaForceOpaque", 1f);
                renderer.SetPropertyBlock(block);

                BuildContext context;
                using (new ProbeScope(_ =>
                {
                    renderer.SetPropertyBlock(new MaterialPropertyBlock());
                }))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the blocked renderer must " +
                    "analyze through its materialized state at the barrier");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the candidate must survive " +
                    "preparation under the block");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.EqualTo(1),
                    "With the override gone the renderer shows the " +
                    "serialized state, which this candidate was never " +
                    "proven against.");
                Assert.That(
                    renderer.sharedMaterials[0], Is.SameAs(material),
                    "The stale candidate must not replace the original " +
                    "material.");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "No stale write may touch the mesh.");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier: a property block added after the swap-in and
        // before the preparation makes the matching block state hide the
        // block at apply ---

        /// <summary>
        /// A9 at apply. The window swapped the unlocked copy in, and a
        /// late pass added a property block before the barrier prepared.
        /// The block state at preparation then matches the live block
        /// state, so only the window-clone re-check in the candidate
        /// validation can refuse the slot. The named wrong
        /// implementation trusts the matching block state and converts a
        /// renderer whose locked original and unlocked copy would render
        /// different values.
        /// </summary>
        [Test]
        public void PropertyBlockAddedAfterSwapInRefusesAtApply()
        {
            // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
            TransientUnlockTestKnobs.OriginalAttestation = _ => true;
            using var assets = new OverrideTemporaryDirectoryScope(
                TransientUnlockTestLifecycle.TempFolder);
            var root = new GameObject("AMUSE late property block");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var locked = Track(
                    TransientUnlockTestLifecycle
                        .LockedConvertibleMaterialWithOriginal(
                            "LateBlockCape",
                            "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest"));

                // No-op guard before the build: the material must be a
                // recognized locked material, so the eligibility check
                // and the swap-in discovery see the same fact.
                Assert.That(
                    LockedMaterialIdentity.RecognizedLockedIdentity(locked),
                    Is.True,
                    "fixture guard: the material must be a recognized " +
                    "locked material");
                var mesh = Track(
                    AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, locked);

                var blockAdded = false;
                BuildContext context;
                using (new ConversionOverrideScope(
                    (Material live, CapturedMaterialEvidence derived,
                     bool allowDepthTestChange,
                     Material preparedOpaque,
                     out Material opaque,
                     out PoiyomiOpaqueConversionRefusal refusal,
                     out bool depthTestDivergence,
                     out bool premultiplyNormalization) =>
                    {
                        // The conversion runs inside the preparation, so
                        // the block lands after the swap-in gate saw none
                        // and before the preparation captures the block
                        // state. That is exactly the late-pass shape A9
                        // closes.
                        if (!blockAdded)
                        {
                            blockAdded = true;
                            var block = new MaterialPropertyBlock();
                            block.SetColor(
                                "_Color", new Color(1f, 0f, 0f, 1f));
                            renderer.SetPropertyBlock(block);
                        }

                        return VerifiedPoiyomiTestSeams.VerifiedConversion(
                            live, derived, allowDepthTestChange,
                            preparedOpaque, out opaque, out refusal,
                            out depthTestDivergence,
                            out premultiplyNormalization);
                    }))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();

                var window = context
                    .GetState<TransientUnlockWindowState>();
                var slotMaterial = renderer.sharedMaterials[0];
                Assert.That(
                    "pairs=" + window.OpenPairs.Count +
                    " slotIsLocked=" +
                    ReferenceEquals(slotMaterial, locked) +
                    " blocked=" + state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .LockedMaterialPropertyBlock) +
                    " applied=" + state.AppliedRendererCount,
                    Does.StartWith("pairs=1 slotIsLocked=False blocked=1 " +
                        "applied=0"),
                    "fixture guard: the window must hold the pair, the " +
                    "slot must not hold the locked original, and the A9 " +
                    "refusal must fire with no applied write. NDMF " +
                    "commits a serialized copy of the unlocked copy, so " +
                    "the slot material is not reference-identical to " +
                    "the pair's clone.");
                Assert.That(state.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "fixture precondition: the renderer must analyze " +
                    "through the unlocked copy");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .LockedMaterialPropertyBlock),
                    Is.EqualTo(1),
                    "The candidate slot of the unlocked copy must refuse " +
                    "with the A9 refusal.");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0));
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "No write may touch the mesh of a refused renderer.");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                TransientUnlockTestLifecycle.DeleteTempFolder();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier: renderer reparented between barrier and apply ------

        /// <summary>
        /// A reparent between the barrier and the apply pass moves the
        /// renderer off its prepared transform path. The prepared clips
        /// still name the old path, so apply must refuse every slot of
        /// the renderer instead of writing curves onto the old path.
        /// </summary>
        [Test]
        public void
            ARendererReparentedBetweenBarrierAndApplyRefusesEverySlotOfTheRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE reparented apply");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var material = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, material);

                BuildContext context;
                using (new ProbeScope(_ =>
                {
                    var mover = new GameObject("AMUSE moved between passes");
                    mover.transform.SetParent(root.transform, false);
                    renderer.transform.SetParent(mover.transform, true);
                }))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the candidate must survive " +
                    "preparation");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RendererChangedSincePreparation),
                    Is.EqualTo(1),
                    "The reparent moved the renderer off its prepared " +
                    "path, so the fixture's single candidate slot must " +
                    "refuse.");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0));
                Assert.That(
                    renderer.sharedMaterials[0], Is.SameAs(material),
                    "Nothing may be written to the moved renderer.");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier: stale target or acceptance between passes ----------

        /// <summary>
        /// The barrier captured the desktop acceptance the proof ran
        /// under. Revoking that acceptance between preparation and the
        /// apply pass makes the live selection no longer re-select the
        /// captured policy, so every prepared candidate is stale: the
        /// renderer state apply would write was never proven under the
        /// policy the build now selects. The apply pass must refuse the
        /// stale candidates, destroy the now-unreferenced clones, and
        /// leave the live mesh, the live materials and the committed
        /// curves exactly as the build copy received them.
        /// <para>
        /// The fixture is the proven animated cutout shape: one fully
        /// proven cutout slot whose swap set maps the cutout source to a
        /// clone and the attested opaque stand-in to itself, so the
        /// unguarded apply provably writes the material assignment and
        /// rewrites the committed curve.
        /// </para>
        /// </summary>
        // Kept stand-in on 2026-11-10: the stale-guard rows inject mid-build
        // state changes through the probe pass. The refusal shape, not the
        // material, is the exact-control.
        [Test]
        public void
            DesktopAcceptanceRevokedBetweenPrepareAndApplyRefusesEveryPreparedSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE revoked acceptance apply");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();

                // The selector admits desktop acceptance only for the
                // Windows target. The dev editor builds for Windows, and
                // this fixture must say so instead of guessing.
                Assert.That(
                    EditorUserBuildSettings.activeBuildTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64),
                    "the dev editor must hold the Windows build target " +
                    "for this desktop acceptance fixture to prove " +
                    "anything");

                // The fixture stores desktop acceptance on the optimizer
                // through its serialized field, in this test body alone,
                // so the barrier captures the accepted policy.
                var optimizer = root.GetComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var serialized = new SerializedObject(optimizer);
                serialized.FindProperty("_acceptDesktopAnisotropyDifferences")
                    .boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                var mipTexture = fixtures.ImportFullyOpaqueMipmap(
                    "revoked_acceptance");
                var cutout = Track(NewCutoutConversionMaterial(mipTexture));
                var swap = Track(
                    LilToonFixtureTestBase.CreateVerifiedMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, cutout);

                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE revoked acceptance swap", "body", 0,
                    (0f, cutout), (1f, swap)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE revoked acceptance graph", clip);

                BuildContext context;
                using (new ProbeScope(probeContext =>
                {
                    var buildOptimizer = probeContext.AvatarRootObject
                        .GetComponent<
                            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                    var buildSerialized = new SerializedObject(buildOptimizer);
                    buildSerialized
                        .FindProperty("_acceptDesktopAnisotropyDifferences")
                        .boolValue = false;
                    buildSerialized.ApplyModifiedPropertiesWithoutUndo();
                }))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must analyze");
                Assert.That(
                    state.HasSamplingPolicy, Is.True,
                    "fixture precondition: the barrier must capture a " +
                    "sampling policy for the desktop target");
                Assert.That(
                    state.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "fixture precondition: the stored desktop acceptance " +
                    "must capture the accepted policy");
                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: both admitted values must " +
                    "prove the triangle opaque");
                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RendererChangedSincePreparation),
                    Is.Zero,
                    "fixture precondition: the renderer must stay intact " +
                    "across the passes");
                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.Zero,
                    "fixture precondition: every admitted value must map " +
                    "at the barrier");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the candidate must survive " +
                    "preparation under the accepted policy");
                Assert.That(
                    state.Separation.Renderers[0].CandidateSlots,
                    Has.Count.EqualTo(1),
                    "fixture precondition: exactly one prepared candidate " +
                    "slot must exist");
                Assert.That(
                    state.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "fixture precondition: the cutout source must clone, " +
                    "or the stale-apply assertion proves nothing");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.SamplingPolicyChanged),
                    Is.EqualTo(1),
                    "The revoked acceptance must drop the fixture's " +
                    "single prepared candidate.");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .SamplingPolicyChanged)
                    {
                        continue;
                    }

                    Assert.That(
                        state.SlotRefusalCount(reason), Is.Zero,
                        "a stale policy must refuse through no other " +
                        "reason: " + reason);
                }

                Assert.That(
                    renderer.sharedMaterials[0], Is.SameAs(cutout),
                    "The revoked acceptance must not replace the " +
                    "original material.");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "No stale write may touch the mesh.");
                Assert.That(mesh.subMeshCount, Is.EqualTo(1),
                    "No stale write may change the submesh count.");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0),
                    "A stale policy must not produce an applied write.");

                var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                    root, "body", "m_Materials.Array.data[0]");
                Assert.That(committed, Is.Not.Null,
                    "the committed clip must still carry the slot binding");
                var committedCurve = AnimationUtility.GetObjectReferenceCurve(
                    committed,
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Has.Length.EqualTo(2));
                Assert.That(
                    new[]
                    {
                        committedCurve[0].time.ToString("R"),
                        committedCurve[1].time.ToString("R"),
                    },
                    Is.EqualTo(new[]
                    {
                        0f.ToString("R"),
                        1f.ToString("R"),
                    }),
                    "the keyframe times must be preserved exactly");
                Assert.That(committedCurve[0].value, Is.SameAs(cutout),
                    "The revoked acceptance must not rewrite the " +
                    "committed curve values.");
                Assert.That(committedCurve[1].value, Is.SameAs(swap),
                    "The revoked acceptance must not rewrite the " +
                    "committed curve values.");

                Assert.That(
                    state.Separation.CreatedClones[0] == null, Is.True,
                    "the clone no surviving slot references must be " +
                    "destroyed");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The apply pass must compare the live build target against the
        /// target the barrier captured, so a changed target refuses every
        /// prepared candidate before any write. This falsifier seeds a
        /// mismatched captured target into the build state inside the
        /// existing between-pass probe: no platform module is installed
        /// and the editor's global build target is never switched inside
        /// the unit test.
        /// <para>
        /// The fixture is the proven animated cutout shape: one fully
        /// proven cutout slot whose swap set maps the cutout source to a
        /// clone and the attested opaque stand-in to itself, so the
        /// unguarded apply provably writes the material assignment and
        /// rewrites the committed curve.
        /// </para>
        /// </summary>
        // Kept stand-in on 2026-11-10: the stale-guard rows inject mid-build
        // state changes through the probe pass. The refusal shape, not the
        // material, is the exact-control.
        [Test]
        public void
            ACapturedTargetMismatchBetweenPrepareAndApplyRefusesEveryPreparedSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mismatched captured target");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();

                // The dev editor's captured target must be a real value
                // the barrier itself writes, so the seeded mismatch is a
                // pure state edit and not a fixture assumption.
                Assert.That(
                    EditorUserBuildSettings.activeBuildTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64),
                    "the dev editor must hold the Windows build target " +
                    "for this captured-target fixture to prove anything");

                var mipTexture = fixtures.ImportFullyOpaqueMipmap(
                    "mismatched_target");
                var cutout = Track(NewCutoutConversionMaterial(mipTexture));
                var swap = Track(
                    LilToonFixtureTestBase.CreateVerifiedMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, cutout);

                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE mismatched target swap", "body", 0,
                    (0f, cutout), (1f, swap)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE mismatched target graph", clip);

                BuildContext context;
                using (new ProbeScope(probeContext =>
                {
                    var probeState =
                        probeContext.GetState<AmusePlatformFinishState>();
                    probeState.SamplingTarget = BuildTarget.Android;
                }))
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }

                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must analyze");
                Assert.That(
                    state.HasSamplingPolicy, Is.True,
                    "fixture precondition: the barrier must capture a " +
                    "sampling policy for the desktop target");
                Assert.That(
                    state.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "fixture precondition: the fixture's default " +
                    "acceptance must capture the accepted non-anisotropic " +
                    "desktop policy");
                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "fixture precondition: both admitted values must " +
                    "prove the triangle opaque");
                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RendererChangedSincePreparation),
                    Is.Zero,
                    "fixture precondition: the renderer must stay intact " +
                    "across the passes");
                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.Zero,
                    "fixture precondition: every admitted value must map " +
                    "at the barrier");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the candidate must survive " +
                    "preparation");
                Assert.That(
                    state.Separation.Renderers[0].CandidateSlots,
                    Has.Count.EqualTo(1),
                    "fixture precondition: exactly one prepared candidate " +
                    "slot must exist");
                Assert.That(
                    state.Separation.CreatedClones, Has.Count.EqualTo(1),
                    "fixture precondition: the cutout source must clone, " +
                    "or the stale-apply assertion proves nothing");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.SamplingPolicyChanged),
                    Is.EqualTo(1),
                    "The mismatched captured target must drop the " +
                    "fixture's single prepared candidate.");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .SamplingPolicyChanged)
                    {
                        continue;
                    }

                    Assert.That(
                        state.SlotRefusalCount(reason), Is.Zero,
                        "a mismatched captured target must refuse " +
                        "through no other reason: " + reason);
                }

                Assert.That(
                    renderer.sharedMaterials[0], Is.SameAs(cutout),
                    "A mismatched captured target must not replace the " +
                    "original material.");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "No stale write may touch the mesh.");
                Assert.That(mesh.subMeshCount, Is.EqualTo(1),
                    "No stale write may change the submesh count.");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0),
                    "A mismatched captured target must not produce an " +
                    "applied write.");

                var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                    root, "body", "m_Materials.Array.data[0]");
                Assert.That(committed, Is.Not.Null,
                    "the committed clip must still carry the slot binding");
                var committedCurve = AnimationUtility.GetObjectReferenceCurve(
                    committed,
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Has.Length.EqualTo(2));
                Assert.That(
                    new[]
                    {
                        committedCurve[0].time.ToString("R"),
                        committedCurve[1].time.ToString("R"),
                    },
                    Is.EqualTo(new[]
                    {
                        0f.ToString("R"),
                        1f.ToString("R"),
                    }),
                    "the keyframe times must be preserved exactly");
                Assert.That(committedCurve[0].value, Is.SameAs(cutout),
                    "A mismatched captured target must not rewrite the " +
                    "committed curve values.");
                Assert.That(committedCurve[1].value, Is.SameAs(swap),
                    "A mismatched captured target must not rewrite the " +
                    "committed curve values.");

                Assert.That(
                    state.Separation.CreatedClones[0] == null, Is.True,
                    "the clone no surviving slot references must be " +
                    "destroyed");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The apply pass must read the build target through the shared
        /// seam the barrier captures through, so a test-pinned target
        /// re-selects the captured policy without ever switching the
        /// editor's own build target. This falsifier pins the seam to
        /// Android while the dev editor stays on Windows: the barrier
        /// captures the pinned target, and the staleness guard must
        /// resolve the same pinned target instead of the live editor
        /// setting, or every prepared candidate refuses spuriously.
        /// <para>
        /// The fixture is the proven animated cutout shape: one fully
        /// proven cutout slot whose swap set maps the cutout source to a
        /// clone and the attested opaque stand-in to itself, so the
        /// ungated apply provably writes the material assignment and
        /// rewrites the committed curve.
        /// </para>
        /// </summary>
        // Kept stand-in on 2026-11-10: the stale-guard rows inject mid-build
        // state changes through the probe pass. The refusal shape, not the
        // material, is the exact-control.
        [Test]
        public void TheApplyStalePolicyGuardHonorsThePinnedBuildTarget()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE pinned build target");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            var original = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            try
            {
                fixtures.BaseSetUp();

                // The dev editor's live target must differ from the pin,
                // or this falsifier proves nothing: the whole point is
                // that the guard re-selects the pinned target, not the
                // live one.
                Assert.That(
                    EditorUserBuildSettings.activeBuildTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64),
                    "the dev editor must hold the Windows build target " +
                    "for this pinned-target fixture to prove anything");

                AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                    () => BuildTarget.Android;

                var mipTexture = fixtures.ImportFullyOpaqueMipmap(
                    "pinned_target");
                var cutout = Track(NewCutoutConversionMaterial(mipTexture));
                var swap = Track(
                    LilToonFixtureTestBase.CreateVerifiedMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, cutout);

                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE pinned target swap", "body", 0,
                    (0f, cutout), (1f, swap)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE pinned target graph", clip);

                var context = AvatarProcessor.ProcessAvatar(
                    root, ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must analyze");
                Assert.That(
                    state.HasSamplingPolicy, Is.True,
                    "fixture precondition: the barrier must capture a " +
                    "sampling policy for the pinned target");
                Assert.That(
                    state.SamplingTarget,
                    Is.EqualTo(BuildTarget.Android),
                    "fixture precondition: the barrier must capture the " +
                    "pinned target, not the editor's live target");
                Assert.That(
                    state.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "fixture precondition: the fixture's default " +
                    "acceptance must capture the accepted non-anisotropic " +
                    "mobile policy");
                Assert.That(
                    state.Separation, Is.Not.Null,
                    "fixture precondition: the candidate must survive " +
                    "preparation");
                var slot = state.Separation.Renderers[0].CandidateSlots[0];
                Assert.That(
                    slot.OpaqueOfAdmitted[cutout], Is.Not.SameAs(cutout),
                    "fixture precondition: the opaque result must be a " +
                    "clone, or the applied swap proves nothing");

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.SamplingPolicyChanged),
                    Is.Zero,
                    "The pinned captured target must not read as stale: " +
                    "the guard re-selects the captured policy through the " +
                    "shared seam, so the differing live editor target " +
                    "must not refuse the prepared candidate.");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None)
                    {
                        continue;
                    }

                    Assert.That(
                        state.SlotRefusalCount(reason), Is.Zero,
                        "a pinned captured target must refuse through no " +
                        "reason at all: " + reason);
                }
                AssertNoFeatureRefusals(state);

                Assert.That(
                    state.AppliedRendererCount, Is.EqualTo(1),
                    "The pinned captured target must apply the prepared " +
                    "candidate.");
                Assert.That(
                    renderer.sharedMaterials[0],
                    Is.SameAs(slot.OpaqueOfAdmitted[cutout]),
                    "The pinned captured target must replace the cutout " +
                    "source with its opaque result.");

                var committedCurve = AnimationUtility.GetObjectReferenceCurve(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[0]"),
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Has.Length.EqualTo(2));
                Assert.That(
                    new[]
                    {
                        committedCurve[0].time.ToString("R"),
                        committedCurve[1].time.ToString("R"),
                    },
                    Is.EqualTo(new[]
                    {
                        0f.ToString("R"),
                        1f.ToString("R"),
                    }),
                    "the keyframe times must be preserved exactly");
                Assert.That(committedCurve[0].value,
                    Is.SameAs(slot.OpaqueOfAdmitted[cutout]),
                    "The pinned captured target must rewrite the " +
                    "committed curve to the opaque result.");
                Assert.That(committedCurve[1].value, Is.SameAs(swap),
                    "The pinned captured target must keep the attested " +
                    "opaque stand-in unchanged.");
            }
            finally
            {
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests = original;
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        // --- Falsifier 6: every swap value maps at identical times ---------

        [Test]
        public void EveryMaterialSwapValueMapsAtIdenticalKeyframeTimes()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE swap mapping");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var first = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, first);

                var clip = new AnimationClip { name = "AMUSE swap" };
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f, value = first,
                        },
                        new ObjectReferenceKeyframe
                        {
                            time = 0.25f, value = second,
                        },
                        new ObjectReferenceKeyframe
                        {
                            time = 1.5f, value = first,
                        },
                    });
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE swap graph", clip);

                var context = AvatarProcessor.ProcessAvatar(
                    root, ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                var slot = state.Separation.Renderers[0].CandidateSlots[0];
                Assert.That(
                    slot.OpaqueOfAdmitted, Has.Count.EqualTo(2),
                    "fixture precondition: both swap values must map, or " +
                    "the rewritten curve proves nothing");

                var firstOpaque = slot.OpaqueOfAdmitted[first];
                var secondOpaque = slot.OpaqueOfAdmitted[second];
                Assert.That(firstOpaque, Is.Not.SameAs(secondOpaque),
                    "fixture precondition: the two opaque results must be " +
                    "distinct clones");

                var committedCurve = AnimationUtility.GetObjectReferenceCurve(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[0]"),
                    EditorCurveBinding.PPtrCurve(
                        "body",
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Has.Length.EqualTo(3));
                Assert.That(
                    new[]
                    {
                        committedCurve[0].time.ToString("R"),
                        committedCurve[1].time.ToString("R"),
                        committedCurve[2].time.ToString("R"),
                    },
                    Is.EqualTo(new[]
                    {
                        0f.ToString("R"),
                        0.25f.ToString("R"),
                        1.5f.ToString("R"),
                    }),
                    "the keyframe times must be preserved exactly");
                Assert.That(committedCurve[0].value, Is.SameAs(firstOpaque));
                Assert.That(committedCurve[1].value, Is.SameAs(secondOpaque));
                Assert.That(committedCurve[2].value, Is.SameAs(firstOpaque),
                    "the same source material must always map to the same " +
                    "opaque result");
                Assert.That(renderer.sharedMaterials[0],
                    Is.SameAs(firstOpaque),
                    "the current assignment maps through the same opaque " +
                    "result");
                AssertNoFeatureRefusals(state);
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 7: an unmapped live value invalidates only its slot --

        [Test]
        public void UnmappedLiveValueInvalidatesOnlyItsSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unmapped value");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var first = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var swapTarget = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(TwoTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, first, second);

                var clip = Track(new AnimationClip { name = "AMUSE swaps" });
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "body", typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[0]"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f, value = swapTarget,
                        },
                    });
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE swaps graph", clip);

                var foreign = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                using (new ProbeScope(_ =>
                {
                    renderer.sharedMaterials = new[] { first, foreign };
                }))
                {
                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();
                }

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.EqualTo(1),
                    "exactly the replaced slot may refuse");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped)
                    {
                        continue;
                    }

                    Assert.That(
                        state.SlotRefusalCount(reason), Is.Zero,
                        "the sibling must survive beside the refused slot: " +
                        reason);
                }

                var slotZero = state.Separation.Renderers[0]
                    .CandidateSlots.Single(slot =>
                        slot.Plan.SourceMaterialBindingIndex == 0);
                Assert.That(
                    renderer.sharedMaterials[0],
                    Is.SameAs(slotZero.OpaqueOfAdmitted[first]),
                    "the surviving slot must still apply its own current " +
                    "assignment");
                Assert.That(
                    renderer.sharedMaterials[1], Is.SameAs(foreign),
                    "the refused slot must keep exactly the foreign " +
                    "assignment");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "the renderer must keep its source mesh");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));

                var committedCurve = CommittedCurve(
                    root, "body", "m_Materials.Array.data[0]");
                Assert.That(committedCurve, Is.EqualTo(
                        "0=>" + slotZero.OpaqueOfAdmitted[swapTarget].name),
                    "the surviving slot's curve must be rewritten");
                Assert.That(
                    AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[1]"),
                    Is.Null,
                    "no curve edit may appear for the refused slot");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NullAndEmptyObjectCurvesAreSkippedBySlotValidation()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var plan = new SubmeshSeparationPlan(
                0,
                0,
                new[] { 0 },
                new[] { 1 },
                SubmeshSeparationDisposition.WhollyOpaqueCandidate);
            var candidate = new PreparedSlotSeparation(
                plan,
                new Dictionary<Material, Material> { [source] = source },
                false,
                false);
            var binding = EditorCurveBinding.PPtrCurve(
                "Body",
                typeof(SkinnedMeshRenderer),
                "m_Materials.Array.data[0]");
            var virtualClip = VirtualClip.Clone(
                new CloneContext(GenericPlatformAnimatorBindings.Instance),
                new AnimationClip());
            var method = typeof(AlphaSeparationApply).GetMethod(
                "ValidateCandidateSlot",
                BindingFlags.NonPublic | BindingFlags.Static);
            foreach (var curve in new ObjectReferenceKeyframe[][]
                     {
                         null,
                         Array.Empty<ObjectReferenceKeyframe>(),
                     })
            {
                var targets = new List<(VirtualClip, EditorCurveBinding,
                                        ObjectReferenceKeyframe[], int)>
                {
                    (virtualClip, binding, curve, 0),
                };
                var arguments = new object[]
                {
                    null,
                    candidate,
                    new Material[] { source },
                    new HashSet<(string, string, string)>(),
                    targets,
                    0,
                    new HashSet<Material>(),
                    false, // No stale Poiyomi color curve in this fixture.
                    null,
                };
                var refusal = default(object);
                Assert.DoesNotThrow(
                    () => refusal = method.Invoke(null, arguments),
                    "a null or empty curve must skip validation, not throw");
                Assert.That(
                    (AlphaSeparationSlotRefusal)refusal,
                    Is.EqualTo(AlphaSeparationSlotRefusal.None));
            }
        }

        // --- Falsifier 8: marker clip refusal -------------------------------

        [Test]
        public void MarkerClipRefusalIsSlotLocalAndWritesNothingForIt()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            using var marker = new MarkerBindingsScope("AMUSE marked swap");
            var root = new GameObject("AMUSE marker clip");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var markedCurrent = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var markedSwap = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var ordinaryCurrent = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var ordinarySwap = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(TwoTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "marked", mesh, markedCurrent, ordinaryCurrent);

                var markedClip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE marked swap", "marked", 0,
                    (0f, markedSwap)));
                var ordinaryClip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE ordinary swap", "marked", 1,
                    (0f, ordinarySwap)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE marker graph", markedClip, ordinaryClip);

                var authoredMarked = CurveDescription.DescribeAuthoredCurve(
                    markedClip, "marked", "m_Materials.Array.data[0]");

                var context = AvatarProcessor.ProcessAvatar(
                    root, ApplyTestPlatform.Instance);
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .MarkerClipCarriesSlotBinding),
                    Is.EqualTo(1),
                    "the slot whose binding the special motion carries must " +
                    "be refused");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .MarkerClipCarriesSlotBinding)
                    {
                        continue;
                    }

                    Assert.That(
                        state.SlotRefusalCount(reason), Is.Zero,
                        "no other slot may be invalidated: " + reason);
                }

                var survivingSlot = state.Separation.Renderers[0]
                    .CandidateSlots.Single();
                Assert.That(
                    survivingSlot.Plan.SourceMaterialBindingIndex,
                    Is.EqualTo(1),
                    "only the unaffected slot may survive");

                Assert.That(
                    renderer.sharedMaterials[0], Is.SameAs(markedCurrent),
                    "the refused slot's material must be untouched");
                Assert.That(
                    renderer.sharedMaterials[1],
                    Is.SameAs(survivingSlot.OpaqueOfAdmitted[ordinaryCurrent]),
                    "the unaffected slot must still apply its own current " +
                    "assignment");

                Assert.That(
                    CommittedCurve(root, "marked",
                        "m_Materials.Array.data[0]"),
                    Is.EqualTo(authoredMarked),
                    "the marker clip's own committed curve must be unchanged");
                Assert.That(
                    CurveDescription.DescribeAuthoredCurve(
                        markedClip, "marked", "m_Materials.Array.data[0]"),
                    Is.EqualTo(authoredMarked),
                    "the source clip asset must be unchanged");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 20: live current material, not barrier state ---------

        [Test]
        public void UnmappedReplacementBetweenPassesIsPreservedEntirely()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE foreign replacement");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            try
            {
                var first = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(TwoTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, first, second);

                var foreign = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                using (new ProbeScope(_ =>
                {
                    renderer.sharedMaterials = new[] { first, foreign };
                }))
                {
                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();
                }

                Assert.That(
                    state.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.EqualTo(1));

                var slotZero = state.Separation.Renderers[0]
                    .CandidateSlots.Single(slot =>
                        slot.Plan.SourceMaterialBindingIndex == 0);
                Assert.That(
                    renderer.sharedMaterials[0],
                    Is.SameAs(slotZero.OpaqueOfAdmitted[first]),
                    "the independent sibling must still apply");
                Assert.That(
                    renderer.sharedMaterials[1], Is.SameAs(foreign),
                    "a foreign pass's same-length replacement must be " +
                    "carried through untouched, not overwritten with a " +
                    "stale barrier-time opaque result");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MappedReplacementBetweenPassesAppliesThatValue()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mapped replacement");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                var first = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var other = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(TwoTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, first, second);

                var clip = Track(new AnimationClip { name = "AMUSE swap" });
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "body", typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[1]"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f, value = second,
                        },
                        new ObjectReferenceKeyframe
                        {
                            time = 1f, value = other,
                        },
                    });
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE swap graph", clip);

                using (new ProbeScope(_ =>
                {
                    renderer.sharedMaterials = new[] { first, other };
                }))
                {
                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();
                }

                AssertNoFeatureRefusals(state);
                var slotZero = state.Separation.Renderers[0]
                    .CandidateSlots.Single(slot =>
                        slot.Plan.SourceMaterialBindingIndex == 0);
                var slotOne = state.Separation.Renderers[0]
                    .CandidateSlots.Single(slot =>
                        slot.Plan.SourceMaterialBindingIndex == 1);
                Assert.That(
                    slotZero.OpaqueOfAdmitted.TryGetValue(first,
                        out var firstOpaque),
                    Is.True,
                    "fixture precondition: the surviving slot's prepared " +
                    "state must map its current material, or the applied " +
                    "result proves nothing");
                Assert.That(
                    slotOne.OpaqueOfAdmitted.TryGetValue(other,
                        out var otherOpaque),
                    Is.True,
                    "fixture precondition: the replaced current material " +
                    "must be one of the slot's admitted states, or the " +
                    "mapped-replacement claim proves nothing");
                Assert.That(
                    renderer.sharedMaterials[0],
                    Is.SameAs(firstOpaque),
                    "the independent sibling must still apply");
                Assert.That(
                    renderer.sharedMaterials[1],
                    Is.SameAs(otherOpaque),
                    "the replaced current material is one of the states the " +
                    "slot was proven against, so the slot must apply with " +
                    "that material's opaque result, named by reference");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 4: planned split invalidated late --------------------

        [Test]
        public void PlannedSplitInvalidatedLateSweepsItsCloneWithoutAnyWrite()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE late invalidated split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "late_invalidated"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);
                    Assert.That(
                        mesh.GetSubMesh(0).baseVertex, Is.EqualTo(4),
                        "fixture precondition: the split submesh must carry " +
                        "a nonzero base vertex");

                    var foreign = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                    using (new ProbeScope(_ =>
                    {
                        renderer.sharedMaterials = new[] { foreign,
                            transparent };
                    }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.False,
                        "nothing may be applied when every slot was " +
                        "invalidated");

                    Assert.That(probe.RecordedMeshClones, Has.Count.EqualTo(1));
                    Assert.That(probe.RecordedMeshClones[0], Is.Not.Null,
                        "the split slot survived preparation, so the clone " +
                        "existed after the barrier");
                    Assert.That(probe.RecordedClones, Has.Count.EqualTo(1));
                    Assert.That(probe.RecordedClones[0], Is.Not.Null);

                    Assert.That(probe.RendererDigestBefore,
                        Is.EqualTo(probe.RendererDigestAfter),
                        "prepare must not mutate the build avatar");
                    Assert.That(probe.CurveDigestBefore,
                        Is.EqualTo(probe.CurveDigestAfter));

                    Assert.That(
                        probe.RecordedMeshClones[0] == null, Is.True,
                        "the clone no surviving split references must be " +
                        "destroyed");
                    Assert.That(
                        probe.RecordedClones[0] == null, Is.True,
                        "the orphaned material clone must be destroyed");

                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .RuntimeMaterialValueNotMapped),
                        Is.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Finding 9: in-place mesh edit between barrier and apply -------

        [Test]
        public void AnInPlaceMeshEditBetweenBarrierAndApplyRefusesEverySlotOfTheRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE in-place edited split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "in_place_edit"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    using (new ProbeScope(_ =>
                    {
                        var indices = mesh.GetIndices(0);
                        var grown = new int[indices.Length + 3];
                        indices.CopyTo(grown, 0);
                        grown[indices.Length] = indices[0];
                        grown[indices.Length + 1] = indices[1];
                        grown[indices.Length + 2] = indices[2];
                        mesh.SetIndices(
                            grown,
                            MeshTopology.Triangles,
                            0,
                            calculateBounds: false);
                    }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.False,
                        "an in-place rewrite of the shared mesh must refuse " +
                        "the renderer, not apply the stale preparation");

                    Assert.That(probe.RecordedMeshClones, Has.Count.EqualTo(1));
                    Assert.That(
                        probe.RecordedMeshClones[0] == null, Is.True,
                        "the orphaned clone of a refused renderer must be " +
                        "destroyed");

                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .RendererChangedSincePreparation),
                        Is.EqualTo(1),
                        "the fixture has one candidate slot, so the refusal " +
                        "must be recorded exactly once");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 15: the sweep destroys exactly the unreferenced ------

        [Test]
        public void SweepDestroysExactlyTheUnreferencedClones()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE selective sweep");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "selective_sweep"));
                    var shared = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var alone = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    shared.name = "amuse sweep shared";
                    alone.name = "amuse sweep alone";

                    var firstMesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    var secondMesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    var survivingRenderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "surviving", firstMesh, shared, transparent);
                    var refusedRenderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "refused", secondMesh, alone, transparent);

                    var foreign = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                    using (new ProbeScope(_ =>
                    {
                        refusedRenderer.sharedMaterials =
                            new[] { foreign, transparent };
                    }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.True,
                        "fixture precondition: the surviving renderer must " +
                        "still produce a write, or the sweep proves nothing");
                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .RuntimeMaterialValueNotMapped),
                        Is.EqualTo(1),
                        "exactly the replaced slot may refuse");

                    Assert.That(probe.RecordedClones, Has.Count.EqualTo(2),
                        "two distinct sources produce exactly two clones, " +
                        "registered in the barrier's renderer order");
                    Assert.That(probe.RecordedMeshClones, Has.Count.EqualTo(2));

                    Assert.That(probe.RendererDigestBefore,
                        Is.EqualTo(probe.RendererDigestAfter),
                        "prepare must not mutate the build avatar");
                    Assert.That(probe.CurveDigestBefore,
                        Is.EqualTo(probe.CurveDigestAfter));

                    // Registration order follows the barrier's renderer loop:
                    // the surviving renderer's shared source first, the
                    // refused renderer's alone source second. Only the clone
                    // no surviving slot references reports destroyed.
                    Assert.That(
                        probe.RecordedClones[0] == null, Is.False,
                        "the clone the surviving slot references must " +
                        "survive the sweep");
                    Assert.That(
                        probe.RecordedClones[0].name, Does.StartWith(
                            "amuse sweep shared"),
                        "the surviving clone must be the one the surviving " +
                        "slot references");
                    Assert.That(
                        probe.RecordedClones[1] == null, Is.True,
                        "the abandoned clone must be destroyed");

                    Assert.That(
                        probe.RecordedMeshClones[0] == null, Is.False,
                        "the surviving split slot's mesh clone must survive " +
                        "the sweep");
                    Assert.That(
                        probe.RecordedMeshClones[1] == null, Is.True,
                        "the invalidated renderer's mesh clone must be " +
                        "destroyed");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 17: every slot validated before any mutation ---------

        // Kept stand-in on 2026-11-10: the stale-guard rows inject mid-build
        // state changes through the probe pass. The refusal shape, not the
        // material, is the exact-control.
        [Test]
        public void
            EverySlotIsValidatedBeforePrepareReturnsAndEveryDistinctReasonIsRecorded()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE validation coverage");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                var first = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var swap = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                var mesh = Track(TwoTriangleMesh());
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, first, second);

                var clip = Track(new AnimationClip { name = "AMUSE slot swap" });
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "body", typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[1]"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f, value = swap,
                        },
                    });
                controller = AlphaSeparationTestLifecycle.NewController(root, "AMUSE coverage graph", clip);

                var foreign = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                using (new ProbeScope(context =>
                {
                    // Slot 0: an unmapped current material, refusing with
                    // RuntimeMaterialValueNotMapped.
                    renderer.sharedMaterials = new[] { foreign, second };

                    // Slot 1: a binding of a different type at the same path
                    // and slot, absent from the captured evidence, refusing
                    // with SlotBindingAbsentFromEvidence.
                    var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[1]");
                    Assert.That(committed, Is.Not.Null,
                        "fixture precondition: a committed clip must carry " +
                        "the slot's binding");
                    AnimationUtility.SetObjectReferenceCurve(
                        committed,
                        EditorCurveBinding.PPtrCurve(
                            "body", typeof(Renderer),
                            "m_Materials.Array.data[1]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = swap,
                            },
                        });
                }))
                {
                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();
                }

                Assert.That(probe.Decision.IsPrepared, Is.True);
                Assert.That(probe.Decision.HasMutation, Is.False,
                    "no surviving slot may produce a write");

                Assert.That(probe.RendererDigestBefore,
                    Is.EqualTo(probe.RendererDigestAfter),
                    "prepare must not mutate any renderer");
                Assert.That(probe.CurveDigestBefore,
                    Is.EqualTo(probe.CurveDigestAfter),
                    "prepare must not mutate any clip curve");

                Assert.That(
                    probe.SlotRefusals(
                        AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped),
                    Is.EqualTo(1),
                    "the slot with the unmapped current material must be " +
                    "validated and recorded");
                Assert.That(
                    probe.SlotRefusals(
                        AlphaSeparationSlotRefusal
                            .SlotBindingAbsentFromEvidence),
                    Is.EqualTo(1),
                    "the slot with the unrecorded binding must also be " +
                    "validated and recorded; a validator that stops at the " +
                    "first refusal cannot produce both");
                foreach (AlphaSeparationSlotRefusal reason in Enum.GetValues(
                             typeof(AlphaSeparationSlotRefusal)))
                {
                    if (reason == AlphaSeparationSlotRefusal.None ||
                        reason == AlphaSeparationSlotRefusal
                            .RuntimeMaterialValueNotMapped ||
                        reason == AlphaSeparationSlotRefusal
                            .SlotBindingAbsentFromEvidence)
                    {
                        continue;
                    }

                    Assert.That(
                        probe.SlotRefusals(reason), Is.Zero,
                        "no other reason may be recorded: " + reason);
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Defect C regression: identity-mapped Split appended curve ------

        [Test]
        public void IdentityMappedSplitStillWritesItsAppendedCurve()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE identity split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "identity_split"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var other = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE identity swap",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        clip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                            new ObjectReferenceKeyframe
                            {
                                time = 1f, value = other,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE identity graph", clip);

                    using (new ConversionOverrideScope(
                        (Material live, CapturedMaterialEvidence derived,
                         bool allowDepthTestChange,
                         Material preparedOpaque,
                         out Material opaque,
                         out PoiyomiOpaqueConversionRefusal refusal,
                         out bool depthTestDivergence,
                         out bool premultiplyNormalization) =>
                        {
                            opaque = live;
                            refusal = PoiyomiOpaqueConversionRefusal.None;
                            depthTestDivergence = false;
                            premultiplyNormalization = false;
                            return true;
                        }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.True,
                        "fixture precondition: the appended slot must " +
                        "produce a write, or the appended curve proves " +
                        "nothing");

                    Assert.That(probe.Finalization.Writes,
                        Has.Count.EqualTo(1));
                    var write = probe.Finalization.Writes[0];
                    Assert.That(write.CurveEdits, Has.Count.EqualTo(1),
                        "only the appended binding may be written; the " +
                        "Split slot's own curve stays authored");
                    var appended = write.CurveEdits[0];
                    Assert.That(
                        appended.Binding.propertyName,
                        Is.EqualTo("m_Materials.Array.data[2]"),
                        "n = 2, so the first surviving Split slot's opaque " +
                        "result lands on appended slot 2");
                    Assert.That(appended.Curve, Has.Length.EqualTo(2));
                    Assert.That(
                        appended.Curve[0].time.ToString("R"),
                        Is.EqualTo(0f.ToString("R")));
                    Assert.That(
                        appended.Curve[1].time.ToString("R"),
                        Is.EqualTo(1f.ToString("R")),
                        "the appended curve must carry the authored " +
                        "keyframe times exactly");
                    Assert.That(
                        appended.Curve[0].value, Is.SameAs(split),
                        "an identity mapping must write the source material " +
                        "itself");
                    Assert.That(appended.Curve[1].value, Is.SameAs(other));

                    Assert.That(
                        probe.RendererDigestBefore,
                        Is.EqualTo(probe.RendererDigestAfter),
                        "prepare must not mutate the build avatar");
                    Assert.That(
                        probe.CurveDigestBefore,
                        Is.EqualTo(probe.CurveDigestAfter),
                        "prepare must not mutate any clip curve");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        [Test]
        public void AnimatedMaterialSwapWithPartialConversionSplitsAndRewritesAppendedCurve()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE partial swap split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "partial_conversion_split"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var other = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE partial swap",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        clip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                            new ObjectReferenceKeyframe
                            {
                                time = 1f, value = other,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE partial graph", clip);

                    Material generatedClone = null;
                    using (new ConversionOverrideScope(
                        (Material live, CapturedMaterialEvidence derived,
                         bool allowDepthTestChange,
                         Material preparedOpaque,
                         out Material opaque,
                         out PoiyomiOpaqueConversionRefusal refusal,
                         out bool depthTestDivergence,
                         out bool premultiplyNormalization) =>
                        {
                            if (ReferenceEquals(live, split))
                            {
                                generatedClone = PoiyomiOpaqueConversion
                                    .PrepareCanonicalOpaqueClone(live);
                                opaque = generatedClone;
                                refusal = PoiyomiOpaqueConversionRefusal.None;
                                depthTestDivergence = false;
                                premultiplyNormalization = false;
                                return true;
                            }

                            opaque = null;
                            refusal = PoiyomiOpaqueConversionRefusal.ConversionPropertyAbsent;
                            depthTestDivergence = false;
                            premultiplyNormalization = false;
                            return false;
                        }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.True,
                        "fixture precondition: the appended slot must produce a write");

                    Assert.That(probe.Finalization.Writes, Has.Count.EqualTo(1));
                    var write = probe.Finalization.Writes[0];
                    Assert.That(write.CurveEdits, Has.Count.EqualTo(1));
                    var appended = write.CurveEdits[0];
                    Assert.That(
                        appended.Binding.propertyName,
                        Is.EqualTo("m_Materials.Array.data[2]"),
                        "appended slot is index 2");
                    Assert.That(appended.Curve, Has.Length.EqualTo(2));
                    Assert.That(
                        appended.Curve[0].time.ToString("R"),
                        Is.EqualTo(0f.ToString("R")));
                    Assert.That(
                        appended.Curve[1].time.ToString("R"),
                        Is.EqualTo(1f.ToString("R")));
                    Assert.That(appended.Curve[0].value, Is.SameAs(generatedClone),
                        "keyframe 0 maps to the converted canonical opaque clone");
                    Assert.That(appended.Curve[0].value, Is.Not.SameAs(split));
                    Assert.That(appended.Curve[1].value, Is.SameAs(other),
                        "keyframe 1 maps to the unconverted sibling via identity fallback");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }


        [Test]
        public void IgnoredOutOfRangeBindingAtAppendedSlotRefusesSplitCandidate()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE ignored split collision");
            var optimizer = root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_ignoreOutOfRangeMaterialSlots").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "ignored_split"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE ignored swap",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        clip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[2]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE ignored graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .SlotBindingAbsentFromEvidence),
                        Is.EqualTo(1),
                        "the split slot must be refused because an ignored binding targets its appended slot index");
                    Assert.That(probe.Decision.HasMutation, Is.False,
                        "the refused candidate must produce no mesh or material write");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void OutOfRangeClosureFailedBindingAtAppendedSlotRefusesSplitCandidate()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE closure split collision");
            var optimizer = root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_ignoreOutOfRangeMaterialSlots")
                .boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "closure_split"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE closure phantom swap",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        clip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[2]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE closure phantom graph", clip);

                    // The live curve is deleted between capture and apply:
                    // the closure-failure record survives in the immutable
                    // evidence, but the apply pass's live targetBindings no
                    // longer contain index 2. The refusal must then come
                    // from the SlotClosureFailures conjunct alone — a
                    // validator without that conjunct lets the split apply
                    // and fails this test.
                    using (new ProbeScope(context =>
                    {
                        var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                            root, "split", "m_Materials.Array.data[2]");
                        Assert.That(committed, Is.Not.Null,
                            "fixture precondition: the committed clip " +
                            "must carry the phantom binding");
                        AnimationUtility.SetObjectReferenceCurve(
                            committed,
                            EditorCurveBinding.PPtrCurve(
                                "split", typeof(SkinnedMeshRenderer),
                                "m_Materials.Array.data[2]"),
                            null);
                    }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }

                    Assert.That(probe.Decision.IsPrepared, Is.True,
                        "the phantom-slot closure failure must not refuse " +
                        "the renderer's own slots");
                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .SlotBindingAbsentFromEvidence),
                        Is.EqualTo(1),
                        "the split slot must be refused because a closure " +
                        "failure targets its appended slot index");
                    Assert.That(probe.Decision.HasMutation, Is.False,
                        "the refused candidate must produce no mesh or " +
                        "material write");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ClosureFailedSiblingRendererDoesNotBlockOrLeakIntoTheSplitRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE closure sibling split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            Material failedCurrent = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "closure_sibling_split"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "splitA", mesh, split, transparent);

                    failedCurrent = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                    var second = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                    var failedMesh = Track(TwoTriangleMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "failed", failedMesh, failedCurrent, second);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE failed renderer swap",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        clip,
                        EditorCurveBinding.PPtrCurve(
                            "failed", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = null,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE closure sibling graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();

                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.True,
                        "the healthy split renderer must still apply beside " +
                        "the closure-failed sibling");

                    // The failed renderer's slot-scoped closure failure is a
                    // fact about the failed renderer. It must not fill the
                    // split renderer's appended-slot guard bucket.
                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .SlotBindingAbsentFromEvidence),
                        Is.Zero,
                        "a sibling renderer's closure failure must not " +
                        "refuse the split renderer's appended slot");

                    // The finalized write set is the observable: this
                    // platform finalizes but does not write, so the write
                    // records carry exactly what apply would write.
                    var writes = probe.Finalization.Writes
                        .ToDictionary(
                            write => write.Renderer.gameObject.name,
                            write => write);

                    var splitWrite = writes["splitA"];
                    Assert.That(
                        splitWrite.Materials.Length, Is.EqualTo(3),
                        "the split renderer must gain its appended slot");
                    Assert.That(
                        splitWrite.Mesh, Is.Not.Null,
                        "the split must carry its mesh clone");
                    Assert.That(
                        splitWrite.Materials[2],
                        Is.SameAs(probe.RecordedClones[0]),
                        "the appended slot must carry the mapped clone");

                    // The closure-failed slot keeps its original assignment;
                    // its healthy sibling slot still converts, because its
                    // own proof never depended on the failed slot.
                    var failedWrite = writes["failed"];
                    Assert.That(
                        failedWrite.Materials.Length, Is.EqualTo(2));
                    Assert.That(
                        failedWrite.Materials[0],
                        Is.SameAs(failedCurrent),
                        "the closure-failed slot must keep its original " +
                        "assignment");
                    Assert.That(
                        failedWrite.Materials[1],
                        Is.Not.SameAs(second),
                        "the healthy sibling slot must still convert");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ApplyPassDoesNotRewriteIncompatibleComponentBindings()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE incompatible binding ignore");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "incompatible_ignore"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var other = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var validClip = Track(new AnimationClip
                    {
                        name = "AMUSE valid clip",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        validClip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                            new ObjectReferenceKeyframe
                            {
                                time = 1f, value = other,
                            },
                        });

                    var inertClip = Track(new AnimationClip
                    {
                        name = "AMUSE inert clip",
                    });
                    AnimationUtility.SetObjectReferenceCurve(
                        inertClip,
                        EditorCurveBinding.PPtrCurve(
                            "split", typeof(MeshRenderer),
                            "m_Materials.Array.data[0]"),
                        new[]
                        {
                            new ObjectReferenceKeyframe
                            {
                                time = 0f, value = split,
                            },
                            new ObjectReferenceKeyframe
                            {
                                time = 1f, value = other,
                            },
                        });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE cross-avatar graph", validClip, inertClip);
                    using (new ConversionOverrideScope(
                        (Material live, CapturedMaterialEvidence derived,
                         bool allowDepthTestChange,
                         Material preparedOpaque,
                         out Material opaque,
                         out PoiyomiOpaqueConversionRefusal refusal,
                         out bool depthTestDivergence,
                         out bool premultiplyNormalization) =>
                        {
                            opaque = live;
                            refusal = PoiyomiOpaqueConversionRefusal.None;
                            depthTestDivergence = false;
                            premultiplyNormalization = false;
                            return true;
                        }))
                    {
                        var context = AvatarProcessor.ProcessAvatar(
                            root, SeamTestPlatform.Instance);
                        probe = context.GetState<AlphaSeparationSeamProbe>();
                    }
                    Assert.That(probe.Decision.IsPrepared, Is.True);
                    Assert.That(probe.Decision.HasMutation, Is.True,
                        "the split slot must apply successfully");
                    var allCurveEdits = probe.Finalization.Writes
                        .SelectMany(w => w.CurveEdits)
                        .ToList();
                    Assert.That(
                        allCurveEdits.Any(
                            edit => edit.Binding.type == typeof(MeshRenderer)),
                        Is.False,
                        "Apply must not write curves for incompatible component types");
                    Assert.That(
                        allCurveEdits.Any(
                            edit => edit.Binding.type == typeof(SkinnedMeshRenderer)),
                        Is.True,
                        "Apply must write curves for compatible component types");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void CoverageBelowMinimumRefusesTheSplitCandidate()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE coverage below minimum");
            var optimizer =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_preserveTransparencyMinTextureSize")
                .intValue = FixtureProofScope.AllSizes;
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = 60;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "coverage_low"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    // Mirror the ignored-slot test's controller setup.
                    // The gate is policy over the plan, not animation
                    // evidence, so an empty tracked clip suffices.
                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE coverage empty",
                    });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE coverage graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();

                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum),
                        Is.EqualTo(1),
                        "the 50 percent split must refuse below a 60 " +
                        "percent minimum");
                    Assert.That(
                        probe.Decision.HasMutation, Is.False,
                        "the coverage-refused candidate must produce " +
                        "no mesh or material write");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void CoverageAtTheMinimumPreparesTheSplitCandidate()
        {
            // The fixture's split candidate carries a 50 percent opaque
            // share, so the pin below makes the threshold exact, and
            // equality proceeds by the integer rule.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE coverage at minimum");
            var optimizer =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_preserveTransparencyMinTextureSize")
                .intValue = FixtureProofScope.AllSizes;
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = 50;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "coverage_at"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    var transparent = Track(PoiyomiFixtureTestBase.CreateVerifiedTransparentMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, split, transparent);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE coverage empty",
                    });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE coverage at graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();

                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum),
                        Is.Zero,
                        "the 50 percent split must prepare at the 50 " +
                        "percent minimum");
                    Assert.That(
                        probe.Decision.HasMutation, Is.True,
                        "the split at or above the minimum must apply");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void WhollyOpaqueCandidatesNeverRefuseForCoverage()
        {
            // A 100 percent minimum still admits the wholly opaque
            // submesh and refuses only the mixed one.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE coverage wholly opaque");
            var optimizer =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_preserveTransparencyMinTextureSize")
                .intValue = FixtureProofScope.AllSizes;
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = 100;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSeamProbe probe = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "coverage_wholly"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    // The fixture contract: submesh 0 is the uniformly
                    // opaque candidate on a constant opaque material,
                    // submesh 1 the mixed split over the split texture.
                    var opaque = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
                    var mesh = Track(
                        AlphaSeparationSplitTests
                            .CreateOpaqueAndSplitSourceMesh());
                    AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", mesh, opaque, split);

                    var clip = Track(new AnimationClip
                    {
                        name = "AMUSE coverage empty",
                    });
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE wholly opaque coverage graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, SeamTestPlatform.Instance);
                    probe = context.GetState<AlphaSeparationSeamProbe>();

                    Assert.That(
                        probe.SlotRefusals(
                            AlphaSeparationSlotRefusal
                                .OpaqueCoverageBelowMinimum),
                        Is.EqualTo(1),
                        "only the mixed submesh may refuse for " +
                        "coverage");
                    Assert.That(
                        probe.Decision.HasMutation, Is.True,
                        "the wholly opaque submesh must still convert " +
                        "at a 100 percent minimum");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(probe?.State);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- Preserve fold: forced opaque apply -----------------------------

        /// <summary>
        /// Stores the preserve coverage percent on this root's own optimizer
        /// through its serialized field, exactly as the preparation-side
        /// preserve suite writes it.
        /// </summary>
        private static void SetPreserveCoverage(
            GameObject root,
            int percent)
        {
            var optimizer = root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_minimumOpaqueCoverageToPreservePercent")
                .intValue = percent;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// One submesh of two triangles: ordinal 0 sits wholly inside the
        /// split texture's opaque half, and ordinal 1 sits wholly inside
        /// the translucent half, so the plan is a one-and-one split with a
        /// 50 percent unproven share. The same shape the preparation-side
        /// preserve suite folds.
        /// </summary>
        private static Mesh TwoTriangleSplitSourceMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.4f, 0.1f),
                    new Vector2(0.1f, 0.4f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                },
            };
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            return mesh;
        }

        /// <summary>
        /// Two submeshes: submesh 0 is the one-and-one split that folds at
        /// preserve 60, and submesh 1 is a one-and-two split whose 67
        /// percent unproven share stays a genuine split at preserve 60 and
        /// passes the stored 25 percent convert gate.
        /// </summary>
        private static Mesh FoldedAndSurvivingSplitTwoSubmeshMesh()
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                    new Vector3(2f, 0f, 0f),
                    new Vector3(3f, 0f, 0f),
                    new Vector3(2f, 1f, 0f),
                    new Vector3(4f, 0f, 0f),
                    new Vector3(5f, 0f, 0f),
                    new Vector3(4f, 1f, 0f),
                    new Vector3(6f, 0f, 0f),
                    new Vector3(7f, 0f, 0f),
                    new Vector3(6f, 1f, 0f),
                    new Vector3(8f, 0f, 0f),
                    new Vector3(9f, 0f, 0f),
                    new Vector3(8f, 1f, 0f),
                },
                uv = new[]
                {
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.4f, 0.1f),
                    new Vector2(0.1f, 0.4f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                    new Vector2(0.1f, 0.1f),
                    new Vector2(0.4f, 0.1f),
                    new Vector2(0.1f, 0.4f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                    new Vector2(0.6f, 0.6f),
                    new Vector2(0.9f, 0.6f),
                    new Vector2(0.6f, 0.9f),
                },
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            mesh.SetTriangles(
                new[] { 6, 7, 8, 9, 10, 11, 12, 13, 14 }, 1);
            return mesh;
        }

        /// <summary>
        /// One private static mesh with the asked submesh count, two
        /// triangles per submesh. The applied-write fixtures use it so a
        /// Split write can carry its appended submesh on the write mesh.
        /// </summary>
        private static Mesh TwoTriangleSubmeshesMesh(int submeshCount)
        {
            var vertices = new Vector3[submeshCount * 6];
            for (var submesh = 0; submesh < submeshCount; submesh++)
            {
                var first = submesh * 6;
                vertices[first] = new Vector3(submesh * 3f, 0f, 0f);
                vertices[first + 1] = new Vector3(submesh * 3f + 1f, 0f, 0f);
                vertices[first + 2] = new Vector3(submesh * 3f, 1f, 0f);
                vertices[first + 3] = new Vector3(submesh * 3f + 2f, 0f, 0f);
                vertices[first + 4] = new Vector3(submesh * 3f + 3f, 0f, 0f);
                vertices[first + 5] = new Vector3(submesh * 3f + 2f, 1f, 0f);
            }

            var mesh = new Mesh
            {
                vertices = vertices,
                subMeshCount = submeshCount,
            };
            for (var submesh = 0; submesh < submeshCount; submesh++)
            {
                var first = submesh * 6;
                mesh.SetTriangles(
                    new[]
                    {
                        first, first + 1, first + 2,
                        first + 3, first + 4, first + 5,
                    },
                    submesh);
            }

            return mesh;
        }

        /// <summary>
        /// A fully folded renderer swaps its material in place. The folded
        /// slot is an ordinary wholly-opaque candidate to the apply pass,
        /// so the write rewrites the swap curve onto the opaque result,
        /// adds no appended slot, and creates no mesh clone. Both folded
        /// triangles count as applied opaque.
        /// </summary>
        [Test]
        public void FullyFoldedRendererSwapsInPlaceWithoutAppendedSlotOrClone()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE folded apply in place");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "folded_apply_in_place"));
                    var split = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    var mesh = Track(TwoTriangleSplitSourceMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, split);

                    // The clip's key is the converting source itself, so
                    // the rewrite maps a real value and the committed
                    // curve names the opaque result.
                    var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE folded swap", "body", 0, (0f, split)));
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE folded apply graph", clip);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();

                    Assert.That(state.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        "fixture precondition: the renderer must analyze");
                    Assert.That(state.Separation, Is.Not.Null,
                        "fixture precondition: the folded slot must " +
                        "prepare");
                    Assert.That(
                        state.Separation.Renderers[0].Plan.Submeshes
                            .Single().Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "fixture precondition: the preserve value must " +
                        "fold the split");
                    Assert.That(
                        state.Separation.CreatedClones, Has.Count.EqualTo(1),
                        "fixture precondition: the material must convert");

                    var clone = state.Separation.OpaqueBySource[split];
                    Assert.That(renderer.sharedMaterials[0],
                        Is.SameAs(clone),
                        "the folded slot must carry the opaque result in " +
                        "place");
                    Assert.That(renderer.sharedMaterials,
                        Has.Length.EqualTo(1),
                        "a fully folded renderer adds no appended slot");
                    Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                        "a fully folded renderer must not touch the mesh");
                    Assert.That(mesh.subMeshCount, Is.EqualTo(1),
                        "a fully folded renderer adds no appended submesh");
                    Assert.That(
                        state.Separation.Renderers[0].MeshClone, Is.Null,
                        "a fully folded renderer creates no mesh clone");

                    var committedClip = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "body", "m_Materials.Array.data[0]");
                    Assert.That(committedClip, Is.Not.Null,
                        "fixture precondition: the committed clip must " +
                        "carry the folded slot's own binding");
                    var committedCurve = AnimationUtility
                        .GetObjectReferenceCurve(
                            committedClip,
                            EditorCurveBinding.PPtrCurve(
                                "body", typeof(SkinnedMeshRenderer),
                                "m_Materials.Array.data[0]"));
                    Assert.That(committedCurve, Has.Length.EqualTo(1));
                    Assert.That(committedCurve[0].value, Is.SameAs(clone),
                        "the folded slot's swap curve must map to the " +
                        "opaque result");

                    Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                    Assert.That(state.AppliedOpaqueTriangleCount,
                        Is.EqualTo(2),
                        "both folded triangles moved onto the opaque " +
                        "material");
                    AssertNoFeatureRefusals(state);
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// One folded slot beside one genuine split slot keeps both
        /// materials honest: the folded slot swaps in place with no
        /// appended slot, and the split slot keeps its original material
        /// while the appended slot carries its own opaque clone. The mesh
        /// clone exists for the split alone, and the summary counter
        /// counts both folded triangles and the moved split triangle.
        /// </summary>
        [Test]
        public void FoldedSlotBesideSplitSlotKeepsBothMaterialsHonest()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE folded beside split");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            SetPreserveCoverage(root, 60);
            AmusePlatformFinishState state = null;
            try
            {
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var texture = Track(
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "folded_beside_split"));
                    var folded = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    var surviving = Track(
                        AlphaSeparationSplitTests.SplitAlphaMaterial(
                            texture));
                    var mesh = Track(
                        FoldedAndSurvivingSplitTwoSubmeshMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "body", mesh, folded, surviving);

                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();

                    Assert.That(state.SemanticallyRefusedRendererCount,
                        Is.Zero,
                        "fixture precondition: the renderer must analyze");
                    Assert.That(state.Separation, Is.Not.Null,
                        "fixture precondition: both slots must prepare");
                    var plan = state.Separation.Renderers[0].Plan;
                    Assert.That(
                        plan.Submeshes.Single(
                                entry => entry.SourceMaterialBindingIndex
                                         == 0)
                            .Disposition,
                        Is.EqualTo(
                            SubmeshSeparationDisposition
                                .WhollyOpaqueCandidate),
                        "fixture precondition: the one-and-one split " +
                        "folds at preserve 60");
                    Assert.That(
                        plan.Submeshes.Single(
                                entry => entry.SourceMaterialBindingIndex
                                         == 1)
                            .Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "fixture precondition: the one-and-two split " +
                        "stays genuine");
                    Assert.That(
                        state.Separation.CreatedClones, Has.Count.EqualTo(2),
                        "fixture precondition: both materials must " +
                        "convert");

                    var foldedClone =
                        state.Separation.OpaqueBySource[folded];
                    var survivingClone =
                        state.Separation.OpaqueBySource[surviving];
                    Assert.That(renderer.sharedMaterials,
                        Has.Length.EqualTo(3),
                        "two original slots plus exactly one appended " +
                        "slot for the genuine split");
                    Assert.That(renderer.sharedMaterials[0],
                        Is.SameAs(foldedClone),
                        "the folded slot must carry its opaque result in " +
                        "place");
                    Assert.That(renderer.sharedMaterials[1],
                        Is.SameAs(surviving),
                        "the split slot keeps its original material on " +
                        "its own submesh");
                    Assert.That(renderer.sharedMaterials[2],
                        Is.SameAs(survivingClone),
                        "the split's appended slot must carry its own " +
                        "opaque clone");

                    Assert.That(renderer.sharedMesh,
                        Is.Not.EqualTo(mesh),
                        "the genuine split must clone the mesh");
                    Assert.That(renderer.sharedMesh.subMeshCount,
                        Is.EqualTo(3),
                        "the genuine split appends exactly one submesh");

                    Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                    Assert.That(state.AppliedOpaqueTriangleCount,
                        Is.EqualTo(3),
                        "both folded triangles and the split's moved " +
                        "triangle count as applied opaque");
                    AssertNoFeatureRefusals(state);
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Two folded submeshes of one changed slot both add to the
        /// summary count. The counter must accumulate over every candidate
        /// whose slot matches the changed material, so the folded pair
        /// counts five triangles. A counter that stops at the first
        /// matching candidate counts two and fails. The prepared record is
        /// built directly, because the capture binds one submesh per
        /// material slot end to end, and only the direct record can carry
        /// two candidates on one slot.
        /// </summary>
        [Test]
        public void
            AppliedOpaqueTriangleCountAccumulatesAcrossOneSlotsFoldedSubmeshes()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var rendererObj = Track(new GameObject(
                "AMUSE folded counter renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { source };

            var mapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        1, 0,
                        new[] { 0, 1, 2 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 5, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], mapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[1], mapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                string.Empty,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;

            // Both folded candidates survive preparation: the folded pair
            // on one slot counts all five of its triangles.
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    new List<PreparedSlotSeparation>
                    {
                        candidates[0],
                        candidates[1],
                    },
                };
            var write = new AlphaSeparationRendererWrite(
                renderer,
                null,
                new[] { clone },
                Array.Empty<AlphaSeparationCurveEdit>());

            Assert.DoesNotThrow(
                () => AlphaSeparationApply.ApplyFinalization(
                    new AlphaSeparationFinalization(
                        new[] { write }),
                    state),
                "the apply must write the folded pair without throwing");

            Assert.That(renderer.sharedMaterials[0], Is.SameAs(clone),
                "the write must swap the changed slot in place");
            Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
            Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(5),
                "both folded submeshes of the changed slot must add " +
                "their own triangles to the summary count");
        }

        /// <summary>
        /// The applied-slot collection reads the surviving-candidate list the
        /// preparation pass wrote before any finalization is applied. A
        /// missing list is a state invariant defect, so the collection
        /// throws instead of silently reading the prepared candidate slots,
        /// which would report refused slots as applied.
        /// </summary>
        [Test]
        public void AMissingSurvivingCandidateListIsAnInvariantFailureNotASilentApply()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var rendererObj = Track(new GameObject(
                "AMUSE missing survivors renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { source };

            var mapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 2, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], mapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                string.Empty,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;

            var write = new AlphaSeparationRendererWrite(
                renderer,
                null,
                new[] { clone },
                Array.Empty<AlphaSeparationCurveEdit>());
            state.AppliedFinalization =
                new AlphaSeparationFinalization(new[] { write });

            // A preparation that reaches an applied finalization always
            // writes one surviving-candidate entry per prepared renderer
            // first, so a null list here is an invariant defect and must
            // not fall back to the prepared candidate slots.
            var thrown = Assert.Throws<InvalidOperationException>(
                () => AlphaSeparationApply.CollectAppliedSlots(state));
            Assert.That(
                thrown.Message,
                Does.Contain("surviving-candidate"),
                "the throw must name the surviving-candidate invariant");
        }

        // --- Task 5 integration coverage: the cutout family end to end ------

        /// <summary>
        /// Full-artifact end to end (coverage 21): one real NDMF build over
        /// a renderer carrying a wholly-opaque cutout slot over a fully
        /// opaque mipmap chain and a splitting cutout slot over a mip-free
        /// split-alpha texture. The build result must carry the converted
        /// clones with the canonical recipe read back and retention naming,
        /// the split mesh with the appended submesh assigned the clone, the
        /// proven triangle moved, the remaining triangle on the source
        /// material, unchanged sources, persistent generated objects, and
        /// no orphaned clones.
        /// <para>
        /// Falsifies: an apply boundary that prepares but never writes the
        /// cutout family, a clone recipe that skips read-back or retention
        /// naming, an appended submesh assigned the source material, a sweep
        /// that destroys referenced clones or spares orphans, generated
        /// objects that never persist through serialization, and a
        /// conversion that mutates its source. The clone's pre-naming
        /// emptiness is the conversion unit tests' assertion; the retention
        /// name is the observable here.
        /// </para>
        /// </summary>
        [Test]
        public void CutoutBuildCarriesTheFullArtifactEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(
                ApplyCutoutPersistenceFolder);
            var root = new GameObject("AMUSE cutout full artifact");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var mipTexture = fixtures.ImportFullyOpaqueMipmap(
                        "cutout_full_artifact");
                    var splitTexture =
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "cutout_full_artifact_split");
                    var wholeMaterial = Track(
                        NewRealCutoutConversionMaterial(mipTexture));
                    var splitMaterial = Track(
                        NewRealCutoutSplitMaterial(splitTexture));
                    var sourceMesh = Track(
                        AlphaSeparationSplitTests
                            .CreateOpaqueAndSplitSourceMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "body", sourceMesh,
                        wholeMaterial, splitMaterial);

                    var wholeDigestBefore = DigestMaterial(wholeMaterial);
                    var splitDigestBefore = DigestMaterial(splitMaterial);
                    var meshDigestBefore = DigestMesh(sourceMesh);

                    BuildContext context;
                    using (new ProductionCaptureScope())
                    {
                        context = AvatarProcessor.ProcessAvatar(
                            root, ApplyTestPlatform.Instance);
                    }
                    state = context.GetState<AmusePlatformFinishState>();

                    Assert.That(context.Successful, Is.True,
                        "fixture precondition: the build must complete");
                    Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                        "fixture precondition: the renderer must analyze");
                    Assert.That(state.OpaqueCandidateTriangleCount,
                        Is.EqualTo(2),
                        "fixture precondition: one wholly opaque triangle " +
                        "and one split opaque triangle must be candidates");
                    AssertNoFeatureRefusals(state);
                    Assert.That(state.Separation, Is.Not.Null);

                    var prepared = state.Separation.Renderers.Single();
                    var wholeSlot = prepared.CandidateSlots.Single(
                        slot => slot.Plan.SourceMaterialBindingIndex == 0);
                    var splitSlot = prepared.CandidateSlots.Single(
                        slot => slot.Plan.SourceMaterialBindingIndex == 1);
                    Assert.That(wholeSlot.Plan.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition
                            .WhollyOpaqueCandidate),
                        "fixture precondition: the fully opaque slot must " +
                        "convert in place");
                    Assert.That(splitSlot.Plan.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "fixture precondition: the mixed slot must split, " +
                        "or the appended submesh proves nothing");

                    // The generated clones: canonical recipe read back and
                    // retention naming.
                    Assert.That(state.Separation.CreatedClones,
                        Has.Count.EqualTo(2));
                    var wholeClone =
                        state.Separation.OpaqueBySource[wholeMaterial];
                    var splitClone =
                        state.Separation.OpaqueBySource[splitMaterial];
                    Assert.That(wholeClone, Is.Not.SameAs(splitClone),
                        "two sources convert to two distinct clones");
                    AssertCanonicalOpaqueRecipe(
                        wholeClone, RealOpaqueCloneTarget());
                    AssertCanonicalOpaqueRecipe(
                        splitClone, RealOpaqueCloneTarget());
                    Assert.That(wholeClone.name,
                        Is.EqualTo(wholeMaterial.name + " (AMUSE Opaque 0)"),
                        "the first registered clone must carry the " +
                        "retention name");
                    Assert.That(splitClone.name,
                        Is.EqualTo(splitMaterial.name + " (AMUSE Opaque 1)"));

                    // The split mesh: proven triangle moved to the appended
                    // submesh, remaining triangle kept with the source.
                    var builtMesh = renderer.sharedMesh;
                    Assert.That(builtMesh, Is.EqualTo(prepared.MeshClone),
                        "fixture precondition: the renderer must carry the " +
                        "finalized mesh clone");
                    Assert.That(builtMesh, Is.Not.EqualTo(sourceMesh),
                        "fixture precondition: the assigned mesh must be " +
                        "generated, not the source");
                    Assert.That(builtMesh.name,
                        Is.EqualTo(sourceMesh.name + " (AMUSE Separated 0)"));
                    Assert.That(builtMesh.subMeshCount, Is.EqualTo(3));
                    CollectionAssert.AreEqual(
                        new[] { 0, 1, 2 }, builtMesh.GetIndices(0),
                        "the wholly opaque slot's submesh must stay " +
                        "untouched");
                    CollectionAssert.AreEqual(
                        AlphaSeparationSplitTests
                            .SplitTransparentEffectiveIndicesFor(4),
                        builtMesh.GetIndices(1),
                        "the split submesh must retain exactly the " +
                        "unproven triangle");
                    CollectionAssert.AreEqual(
                        AlphaSeparationSplitTests
                            .SplitOpaqueEffectiveIndicesFor(4),
                        builtMesh.GetIndices(2),
                        "the appended submesh must carry exactly the " +
                        "proven triangle");

                    // The material arrays.
                    Assert.That(renderer.sharedMaterials,
                        Has.Length.EqualTo(3));
                    Assert.That(renderer.sharedMaterials[0],
                        Is.EqualTo(wholeClone),
                        "the wholly opaque slot carries its opaque result " +
                        "in place");
                    Assert.That(renderer.sharedMaterials[1],
                        Is.EqualTo(splitMaterial),
                        "the split submesh's remaining triangle must stay " +
                        "on the source material");
                    Assert.That(renderer.sharedMaterials[2],
                        Is.EqualTo(splitClone),
                        "the appended submesh must be assigned the clone");

                    Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                    Assert.That(state.AppliedOpaqueTriangleCount,
                        Is.EqualTo(2),
                        "the wholly opaque slot's triangle and the moved " +
                        "split triangle must both count as applied opaque");

                    // The sources are evidence, never mutation targets.
                    Assert.That(DigestMaterial(wholeMaterial),
                        Is.EqualTo(wholeDigestBefore),
                        "the source material must be unchanged");
                    Assert.That(DigestMaterial(splitMaterial),
                        Is.EqualTo(splitDigestBefore),
                        "the source material must be unchanged");
                    Assert.That(DigestMesh(sourceMesh),
                        Is.EqualTo(meshDigestBefore),
                        "the source mesh must be unchanged");

                    // Persistence through serialization.
                    foreach (var generated in new UnityEngine.Object[]
                             {
                                 wholeClone,
                                 splitClone,
                                 builtMesh,
                             })
                    {
                        Assert.That(EditorUtility.IsPersistent(generated),
                            Is.True,
                            generated.name +
                            " must persist through serialization");
                        Assert.That(AssetDatabase.Contains(generated),
                            Is.True,
                            generated.name + " must live in the asset " +
                            "database after the build");
                        var path = AssetDatabase
                            .GetAssetPath(generated)
                            .Replace('\\', '/');
                        Assert.That(path,
                            Does.StartWith(ApplyCutoutPersistenceFolder +
                                           "/"),
                            generated.name + " must be saved inside the " +
                            "test-owned persistence directory, not " + path);
                        Assert.That(path, Does.EndWith(".asset"),
                            generated.name + " must be a serialized asset");
                    }

                    // The sweep leaves no orphans: every created clone is
                    // alive and referenced by the build copy.
                    foreach (var clone in state.Separation.CreatedClones)
                    {
                        Assert.That(clone, Is.Not.Null,
                            "the sweep must leave no orphan clones");
                    }

                    CollectionAssert.Contains(
                        renderer.sharedMaterials, wholeClone,
                        "the surviving clone must stay referenced");
                    CollectionAssert.Contains(
                        renderer.sharedMaterials, splitClone,
                        "the surviving clone must stay referenced");
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(ApplyCutoutPersistenceFolder);
                Assert.That(
                    AssetDatabase.IsValidFolder(ApplyCutoutPersistenceFolder),
                    Is.False,
                    "the test-owned persistence directory must be deleted " +
                    "even when an assertion fails");
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Curve rewrite and appended-slot indexing through a real build
        /// (coverage 21): a material-swap clip alternating the cutout source
        /// with a second admitted value over a Split slot. The slot's own
        /// curve stays authored; the appended binding carries identical
        /// times with every keyframe mapped, the clone for the cutout value
        /// and the value itself where conversion maps to itself.
        /// <para>
        /// Falsifies: an appended-curve writer that maps only the current
        /// value (every admitted keyframe must map), an appended index
        /// computed from the slot count instead of the live array length,
        /// and a rewrite that touches the Split slot's own authored curve.
        /// </para>
        /// </summary>
        [Test]
        public void CutoutSplitSlotRewritesCurvesOntoTheAppendedSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE cutout appended slot");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var splitTexture =
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "cutout_appended");
                    var cutout = Track(
                        NewRealCutoutSplitMaterial(splitTexture));
                    var swap = Track(new Material(
                        LoadInstalledLilToonShader(
                            LilToonSourceAttestation.SupportedShaderGuid,
                            "lilToon main shader")));
                    var transparent = Track(
                        NewRealPoiyomiTransparentRetainedMaterial());
                    var sourceMesh = Track(
                        AlphaSeparationSplitTests.CreateSplitSourceMesh());
                    var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "split", sourceMesh, cutout, transparent);

                    var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE cutout appended swap", "split", 0,
                        (0f, cutout), (1f, swap)));
                    controller = AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE cutout appended graph", clip);
                    var authoredOwn = CurveDescription.DescribeAuthoredCurve(
                        clip, "split", "m_Materials.Array.data[0]");

                    BuildContext context;
                    using (new ProductionCaptureScope())
                    {
                        context = AvatarProcessor.ProcessAvatar(
                            root, ApplyTestPlatform.Instance);
                    }
                    state = context.GetState<AmusePlatformFinishState>();

                    Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                        "fixture precondition: the renderer must analyze");
                    Assert.That(state.OpaqueCandidateTriangleCount,
                        Is.EqualTo(1),
                        "fixture precondition: exactly one opaque triangle " +
                        "must be a candidate");
                    AssertNoFeatureRefusals(state);
                    Assert.That(state.Separation, Is.Not.Null);

                    var slot = state.Separation.Renderers[0]
                        .CandidateSlots.Single();
                    Assert.That(slot.Plan.Disposition,
                        Is.EqualTo(SubmeshSeparationDisposition.Split),
                        "fixture precondition: the slot must split, or " +
                        "the appended binding proves nothing");
                    Assert.That(slot.OpaqueOfAdmitted, Has.Count.EqualTo(2),
                        "fixture precondition: both admitted values must " +
                        "map, or the rewritten curve proves nothing");
                    Assert.That(state.Separation.CreatedClones,
                        Has.Count.EqualTo(1),
                        "only the cutout source may clone; the attested " +
                        "opaque swap value maps to itself");

                    var clone = state.Separation.OpaqueBySource[cutout];

                    // The Split slot's own binding stays authored.
                    var committedOwn = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "split", "m_Materials.Array.data[0]");
                    Assert.That(committedOwn, Is.Not.Null,
                        "fixture precondition: the committed clip must " +
                        "carry the slot's own binding");
                    Assert.That(
                        CurveDescription.DescribeAuthoredCurve(
                            committedOwn, "split",
                            "m_Materials.Array.data[0]"),
                        Is.EqualTo(authoredOwn),
                        "a Split slot's own curve stays authored; only " +
                        "the appended opaque slot receives the mapped " +
                        "curve");

                    // The appended binding: identical times, every value
                    // mapped.
                    var appendedClip = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "split", "m_Materials.Array.data[2]");
                    Assert.That(appendedClip, Is.Not.Null,
                        "two live slots means the appended opaque slot is " +
                        "index 2");
                    var appendedCurve = AnimationUtility
                        .GetObjectReferenceCurve(
                            appendedClip,
                            EditorCurveBinding.PPtrCurve(
                                "split", typeof(SkinnedMeshRenderer),
                                "m_Materials.Array.data[2]"));
                    Assert.That(appendedCurve, Has.Length.EqualTo(2));
                    Assert.That(
                        new[]
                        {
                            appendedCurve[0].time.ToString("R"),
                            appendedCurve[1].time.ToString("R"),
                        },
                        Is.EqualTo(new[]
                        {
                            0f.ToString("R"),
                            1f.ToString("R"),
                        }),
                        "the appended curve must carry the authored " +
                        "keyframe times exactly");
                    Assert.That(appendedCurve[0].value, Is.SameAs(clone),
                        "the cutout value maps to the generated clone");
                    Assert.That(appendedCurve[1].value, Is.SameAs(swap),
                        "the attested opaque value maps to itself");

                    // The source clip asset is unchanged.
                    Assert.That(
                        CurveDescription.DescribeAuthoredCurve(
                            clip, "split", "m_Materials.Array.data[0]"),
                        Is.EqualTo(authoredOwn),
                        "the source clip must be unchanged");

                    // The build copy: mesh split, appended slot assigned
                    // the clone.
                    Assert.That(renderer.sharedMesh,
                        Is.Not.EqualTo(sourceMesh));
                    Assert.That(renderer.sharedMesh.subMeshCount,
                        Is.EqualTo(3));
                    CollectionAssert.AreEqual(
                        AlphaSeparationSplitTests
                            .SplitTransparentEffectiveIndicesFor(4),
                        renderer.sharedMesh.GetIndices(0),
                        "the split submesh must retain exactly the " +
                        "unproven triangle");
                    CollectionAssert.AreEqual(
                        AlphaSeparationSplitTests
                            .SplitOpaqueEffectiveIndicesFor(4),
                        renderer.sharedMesh.GetIndices(2),
                        "the appended submesh must carry exactly the " +
                        "proven triangle");
                    Assert.That(renderer.sharedMaterials,
                        Has.Length.EqualTo(3));
                    Assert.That(renderer.sharedMaterials[0],
                        Is.SameAs(cutout),
                        "the split slot's source material stays on its " +
                        "submesh");
                    Assert.That(renderer.sharedMaterials[1],
                        Is.SameAs(transparent));
                    Assert.That(renderer.sharedMaterials[2],
                        Is.SameAs(clone),
                        "the appended slot must carry the clone");

                    Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                    Assert.That(state.AppliedOpaqueTriangleCount,
                        Is.EqualTo(1));
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Replaces CutoutSwapToAttestedOpaqueMapsToItselfWithoutAClone
        /// (stage 3, V11). Attested-opaque map-to-self at pipeline level
        /// (coverage 2) over the installed assets: a cutout slot whose
        /// swap set reaches the installed plain lilToon material maps
        /// that value to itself with no clone, through a real build with
        /// the apply pass and the production capture delegates.
        /// <para>
        /// Falsifies a pipeline-level routing that clones the attested
        /// opaque admitted value instead of mapping it to itself, or that
        /// drops the self-mapped value from the rewritten curve.
        /// </para>
        /// </summary>
        [Test]
        public void
            CutoutSwapToAttestedOpaqueMapsToItselfWithoutACloneWithRealLilToon()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE cutout map to self real");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var mipTexture = fixtures.ImportFullyOpaqueMipmap(
                    "cutout_map_to_self_real");
                var cutout = Track(new Material(
                    LoadInstalledLilToonShader(
                        LilToonSourceAttestation.CutoutShaderGuid,
                        "lilToon cutout shader")));
                cutout.SetTexture("_MainTex", mipTexture);
                var swap = Track(new Material(
                    LoadInstalledLilToonShader(
                        LilToonSourceAttestation.SupportedShaderGuid,
                        "lilToon main shader")));
                var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.75f, 0.25f),
                    new Vector2(0.25f, 0.75f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(root, "body", mesh, cutout);

                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE cutout map to self real swap", "body", 0,
                    (0f, cutout), (1f, swap)));
                controller = AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE cutout map to self real graph", clip);

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(state.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: both admitted values prove the " +
                    "triangle opaque");
                AssertNoFeatureRefusals(state);
                Assert.That(state.Separation, Is.Not.Null);

                var slot = state.Separation.Renderers[0]
                    .CandidateSlots.Single();
                Assert.That(slot.Plan.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition
                        .WhollyOpaqueCandidate));
                Assert.That(slot.OpaqueOfAdmitted, Has.Count.EqualTo(2),
                    "fixture precondition: both swap values must map");
                Assert.That(state.Separation.CreatedClones,
                    Has.Count.EqualTo(1),
                    "the attested opaque admitted value must map to " +
                    "itself with no clone; only the cutout source clones");

                var clone = state.Separation.OpaqueBySource[cutout];
                Assert.That(state.Separation.OpaqueBySource[swap],
                    Is.SameAs(swap),
                    "the avatar-wide mapping must carry the identity for " +
                    "the attested opaque value");

                var committed = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                    root, "body", "m_Materials.Array.data[0]");
                Assert.That(committed, Is.Not.Null,
                    "fixture precondition: the committed clip must carry " +
                    "the rewritten binding");
                var committedCurve = AnimationUtility
                    .GetObjectReferenceCurve(
                        committed,
                        EditorCurveBinding.PPtrCurve(
                            "body", typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Has.Length.EqualTo(2));
                Assert.That(committedCurve[0].value, Is.SameAs(clone),
                    "the cutout value maps to the generated clone");
                Assert.That(committedCurve[1].value, Is.SameAs(swap),
                    "the self-mapped value must survive the rewrite " +
                    "unchanged");
                Assert.That(renderer.sharedMaterials[0],
                    Is.SameAs(clone),
                    "the current assignment maps through the same opaque " +
                    "result");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                Assert.That(state.AppliedOpaqueTriangleCount,
                    Is.EqualTo(1));
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// Row 21 — regression parity with a transparent sibling. Two real
        /// builds through the full lifecycle: a control avatar carrying
        /// exactly the pre-existing cutout-split and Poiyomi fixtures, and
        /// a sibling avatar carrying the same two fixtures plus one
        /// transparent conversion renderer. Every observable of the
        /// cutout and Poiyomi paths must be byte-identical across the two
        /// builds — clone facts (shader, queue, RenderType, every
        /// shader-declared float), retention names, the rewritten
        /// appended curve, the mesh indices, the applied counts — and the
        /// transparent sibling must convert onto the same canonical
        /// recipe beside them.
        /// <para>
        /// Falsifies a shared or widened request object: the transparent
        /// family's capture and conversion requests join the renderer
        /// unions in the sibling build, so any leakage into the cutout or
        /// Poiyomi evidence, gates, or results shows up as a digest
        /// difference here. Cross-build identity is asserted through
        /// observable facts only, never object references.
        /// </para>
        /// </summary>
        // Kept stand-in on 2026-11-10: the byte-parity digest pins
        // conversion determinism across paired builds on the fixture pair.
        // The digest control, not the material, is the exact-control.
        [Test]
        public void TransparentSiblingKeepsPoiyomiAndCutoutResultsByteIdentical()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                AlphaSeparationSplitTests.EnsureSplitFolder();
                try
                {
                    var control = new TransparentParityResult();
                    control.Build(
                        fixtures, withTransparentSibling: false);
                    TransparentParityResult sibling = null;
                    try
                    {
                        sibling = new TransparentParityResult();
                        sibling.Build(
                            fixtures, withTransparentSibling: true);

                        // The cutout path: byte-identical clone facts,
                        // retention name, curve rewrite, mesh split and
                        // applied accounting with the transparent sibling
                        // present.
                        Assert.That(sibling.CutoutCloneFacts,
                            Is.EqualTo(control.CutoutCloneFacts),
                            "the cutout clone must be byte-identical to " +
                            "its pre-existing expectation when a " +
                            "transparent sibling converts beside it");
                        Assert.That(sibling.CutoutCloneName,
                            Is.EqualTo(control.CutoutCloneName),
                            "the cutout clone's retention name must not " +
                            "shift when the transparent renderer registers " +
                            "after it");
                        Assert.That(sibling.CutoutAppendedCurve,
                            Is.EqualTo(control.CutoutAppendedCurve),
                            "the appended curve must carry identical " +
                            "keyframe times and mapping in both builds");
                        Assert.That(sibling.CutoutMeshIndices,
                            Is.EqualTo(control.CutoutMeshIndices),
                            "the split submesh and appended submesh must " +
                            "carry identical index buffers in both builds");
                        Assert.That(sibling.CutoutOwnCurve,
                            Is.EqualTo(control.CutoutOwnCurve),
                            "the split slot's authored curve must stay " +
                            "untouched in both builds");

                        // The Poiyomi path: byte-identical clone facts and
                        // in-place replacement.
                        Assert.That(sibling.PoiyomiCloneFacts,
                            Is.EqualTo(control.PoiyomiCloneFacts),
                            "the Poiyomi clone must be byte-identical to " +
                            "its pre-existing expectation when a " +
                            "transparent sibling converts beside it");
                        Assert.That(sibling.PoiyomiName,
                            Is.EqualTo(control.PoiyomiName));
                        Assert.That(sibling.AppliedRendererCount,
                            Is.EqualTo(control.AppliedRendererCount + 1),
                            "only the transparent renderer may add to the " +
                            "applied accounting");
                        Assert.That(sibling.AppliedOpaqueTriangleCount,
                            Is.EqualTo(control.AppliedOpaqueTriangleCount + 1),
                            "only the transparent triangle may add to the " +
                            "applied opaque accounting");

                        // The transparent sibling itself: converted onto
                        // the canonical opaque recipe beside the siblings.
                        Assert.That(
                            sibling.State.Separation.TryGetOpaque(
                                sibling.TransparentMaterial,
                                out var transparentClone),
                            Is.True,
                            "fixture precondition: the transparent " +
                            "sibling must convert, or the parity proof " +
                            "runs beside nothing");
                        AssertCanonicalOpaqueRecipe(transparentClone);
                        Assert.That(
                            sibling.State.Separation.CreatedClones,
                            Has.Count.EqualTo(3),
                            "the cutout source, the Poiyomi source and " +
                            "the transparent source must each clone once");
                    }
                    finally
                    {
                        if (sibling != null)
                        {
                            sibling.Dispose();
                        }
                    }

                    control.Dispose();
                }
                finally
                {
                    AlphaSeparationSplitTests.DeleteSplitFolder();
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        [Test]
        public void SharedMaterialAcrossMultipleRenderersRegistersReplacementWithoutDuplication()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = Track(FixtureAvatarIdentity.CreateOptedRoot("shared-material-avatar"));
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
            AlphaSeparationSplitTests.EnsureSplitFolder();
            var texture = Track(
                AlphaSeparationSplitTests.ImportSplitAlphaTexture("split"));
            var split = Track(
                AlphaSeparationSplitTests.SplitAlphaMaterial(texture));
            var meshA = Track(
                AlphaSeparationSplitTests.CreateSplitSourceMesh());
            var meshB = Track(
                AlphaSeparationSplitTests.CreateSplitSourceMesh());
            AlphaSeparationTestLifecycle.AddRendererPadded(root, "rendererA", meshA, split);
            AlphaSeparationTestLifecycle.AddRendererPadded(root, "rendererB", meshB, split);

            var context = AvatarProcessor.ProcessAvatar(
                root, SeamTestPlatform.Instance);
            var probe = context.GetState<AlphaSeparationSeamProbe>();

            Assert.That(probe.Decision.IsPrepared, Is.True);
            Assert.That(probe.Decision.HasMutation, Is.True);
            Assert.That(probe.Finalization.Writes, Has.Count.EqualTo(2));
        }

        // --- Task 6: mixed-half acceptance conversions -----------------------

        /// <summary>
        /// One built conversion fixture: the analyzed state beside the
        /// source and built facts the acceptance contract reads. Every
        /// build runs under Forced On quality, so the editor quality
        /// mode never decides the proof, and the desktop acceptance is
        /// stated per fixture body, never by a global setup. The caller
        /// disposes the run; the mixed-half folder deletion stays in the
        /// test's finally.
        /// </summary>
        private sealed class ConversionRun : IDisposable
        {
            internal GameObject Root { get; set; }
            internal AmusePlatformFinishState State { get; set; }
            internal SkinnedMeshRenderer Renderer { get; set; }
            internal Mesh SourceMesh { get; set; }
            internal Material SourceMaterial { get; set; }
            internal bool BuildSucceeded { get; set; }

            public void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(State);
                if (Root != null)
                {
                    UnityEngine.Object.DestroyImmediate(Root);
                }
            }
        }

        /// <summary>
        /// Runs one real apply lifecycle build with the production capture
        /// delegates over a caller-built source: the production selection,
        /// closed capture with real source attestation, resolution, and
        /// conversion steps over installed vendor materials, with the
        /// consent presenter asserting the installed attestation raises no
        /// subjects. The quality pin restores in the runner's finally, and
        /// the fixture folder import happens inside the same try, so a
        /// failed build cannot leak either. Both acceptance states keep
        /// every other optimizer policy at its default, so the two builds
        /// differ only in acceptance.
        /// </summary>
        private ConversionRun RunConversionBuild(
            string rootName,
            bool acceptDesktopDifferences,
            Func<Texture2D> importTexture,
            Func<Texture2D, Material> newSourceMaterial,
            Func<Mesh> newMesh,
            Action<Texture2D> assertTexturePreconditions = null)
        {
            var run = new ConversionRun();
            run.Root = Track(FixtureAvatarIdentity.CreateOptedRoot(rootName));
            var optimizer = run.Root.GetComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_acceptDesktopAnisotropyDifferences")
                .boolValue = acceptDesktopDifferences;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            var savedFiltering = UnityEngine.QualitySettings.anisotropicFiltering;
            try
            {
                UnityEngine.QualitySettings.anisotropicFiltering =
                    UnityEngine.AnisotropicFiltering.ForceEnable;
                var texture = Track(importTexture());
                assertTexturePreconditions?.Invoke(texture);
                run.SourceMaterial = Track(newSourceMaterial(texture));
                run.SourceMesh = Track(newMesh());
                run.Renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    run.Root, "body", run.SourceMesh, run.SourceMaterial);

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        run.Root, ApplyTestPlatform.Instance);
                }
                run.State = context.GetState<AmusePlatformFinishState>();
                run.BuildSucceeded = context.Successful;
            }
            finally
            {
                UnityEngine.QualitySettings.anisotropicFiltering =
                    savedFiltering;
            }

            return run;
        }

        /// <summary>
        /// Loads the installed plain lilToon shader by the production GUID
        /// pin. The production conversion targets this shader for the
        /// lilToon families, so the real-material asserters pass it as the
        /// expected clone shader.
        /// </summary>
        private static Shader RealOpaqueCloneTarget()
        {
            return LoadInstalledLilToonShader(
                LilToonSourceAttestation.SupportedShaderGuid,
                "lilToon main shader");
        }

        /// <summary>
        /// The shared build facts: the build completed, the renderer
        /// analyzed, and no feature refused. The policy and outcome
        /// assertions stay with each test.
        /// </summary>
        private static void AssertConversionBuildRan(
            ConversionRun run,
            AlphaSeparationSlotRefusal admittedReason =
                AlphaSeparationSlotRefusal.None)
        {
            Assert.That(run.BuildSucceeded, Is.True,
                "fixture precondition: the build must complete");
            Assert.That(
                run.State.AnalyzedRendererCount, Is.EqualTo(1),
                "fixture precondition: the renderer must analyze");
            AssertNoFeatureRefusals(run.State, admittedReason);
        }

        /// <summary>
        /// The accepted mixed-half outcome: the opaque-half triangle
        /// moved onto an actual appended opaque submesh behind an actual
        /// appended material slot, and the transparent-half triangle kept
        /// its original material and its place in the source submesh.
        /// </summary>
        private static void AssertMixedHalfSplitApplied(
            ConversionRun run,
            Shader expectedCloneShader)
        {
            Assert.That(run.State.Separation, Is.Not.Null,
                "the accepted policy must prepare the mixed-half " +
                "candidate");
            Assert.That(
                run.State.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                "exactly the opaque-half triangle may prove");
            Assert.That(
                run.State.Separation.TryGetOpaque(
                    run.SourceMaterial, out var clone),
                Is.True,
                "the source material must convert to the canonical " +
                "opaque clone");
            AssertCanonicalOpaqueRecipe(clone, expectedCloneShader);

            var builtMesh = run.Renderer.sharedMesh;
            Assert.That(builtMesh, Is.Not.SameAs(run.SourceMesh),
                "the renderer must carry the finalized clone");
            Assert.That(builtMesh.subMeshCount, Is.EqualTo(2),
                "the split must append exactly one opaque submesh");
            CollectionAssert.AreEqual(
                new[] { 3, 4, 5 },
                builtMesh.GetIndices(0),
                "the source submesh must keep exactly the " +
                "transparent-half triangle");
            CollectionAssert.AreEqual(
                new[] { 0, 1, 2 },
                builtMesh.GetIndices(1),
                "the appended submesh must carry exactly the " +
                "opaque-half triangle");

            var materials = run.Renderer.sharedMaterials;
            Assert.That(materials, Has.Length.EqualTo(2),
                "the split must append exactly one material slot");
            Assert.That(materials[0], Is.SameAs(run.SourceMaterial),
                "the transparent-half triangle must keep its original " +
                "material");
            Assert.That(materials[1], Is.SameAs(clone),
                "the appended slot must carry the opaque clone");

            Assert.That(run.State.AppliedRendererCount, Is.EqualTo(1));
            Assert.That(
                run.State.AppliedOpaqueTriangleCount, Is.EqualTo(1),
                "exactly the opaque-half triangle may move to proven " +
                "opaque rendering");
        }

        /// <summary>
        /// The conservative mixed-half outcome: no triangle proves, so
        /// nothing prepares and the source mesh, its single submesh, and
        /// its material survive untouched.
        /// </summary>
        private static void AssertNothingConverted(ConversionRun run)
        {
            Assert.That(
                run.State.OpaqueCandidateTriangleCount, Is.EqualTo(0),
                "the conservative policy must refuse the mixed bilinear " +
                "field");
            Assert.That(run.State.Separation, Is.Null,
                "no candidate may prepare without the accepted policy");
            Assert.That(run.Renderer.sharedMesh, Is.SameAs(run.SourceMesh),
                "the source mesh must survive untouched");
            Assert.That(run.SourceMesh.subMeshCount, Is.EqualTo(1),
                "the source mesh must keep its single submesh");
            Assert.That(
                run.Renderer.sharedMaterials,
                Is.EquivalentTo(new[] { run.SourceMaterial }),
                "the source material must survive untouched");
            Assert.That(run.State.AppliedOpaqueTriangleCount, Is.EqualTo(0),
                "no triangle may move without a conversion");
        }

        /// <summary>
        /// A mixed-half source family under the conservative desktop
        /// policy and Forced On quality: the conservative projection
        /// keeps the anisotropic footprint that refuses the mixed
        /// bilinear field, so the cutout slot keeps everything original.
        /// </summary>
        [Test]
        public void ConservativePolicyKeepsTheCutoutMixedHalfSlotOriginal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var run = RunConversionBuild(
                "AMUSE cutout mixed half conservative",
                acceptDesktopDifferences: false,
                importTexture: () => AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "cutout_mixed_conservative",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels()),
                newSourceMaterial: NewRealCutoutSplitMaterial,
                newMesh: AmusePlatformFinishPluginTests.MixedHalfMesh,
                assertTexturePreconditions:
                    AmusePlatformFinishPluginTests.AssertMixedHalfTexturePreconditions);
            try
            {
                AssertConversionBuildRan(
                    run, AlphaSeparationSlotRefusal.AnisotropyDifferences);
                Assert.That(
                    run.State.SamplingTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64),
                    "fixture precondition: the dev editor must hold the " +
                    "Windows build target for this desktop fixture");
                Assert.That(
                    run.State.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.ConservativeDesktop),
                    "without acceptance the desktop target must hold " +
                    "the conservative policy");
                AssertNothingConverted(run);
            }
            finally
            {
                run.Dispose();
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// A mixed-half cutout source under stored desktop acceptance and
        /// Forced On quality: the accepted policy projects the narrow
        /// authored footprint, the opaque-half triangle proves, and the
        /// apply appends a real opaque submesh and material slot while
        /// the transparent-half triangle keeps its original material.
        /// Every optimizer policy besides acceptance stays at its
        /// default, and the default material coverage policy of 25
        /// already admits the proven one-of-two split, so the accepted
        /// and conservative builds take identical inputs.
        /// </summary>
        [Test]
        public void
            AcceptedPolicyAppendsTheOpaqueSubmeshForACutoutMixedHalfSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var run = RunConversionBuild(
                "AMUSE cutout mixed half accepted",
                acceptDesktopDifferences: true,
                importTexture: () => AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "cutout_mixed_accepted",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels()),
                newSourceMaterial: NewRealCutoutSplitMaterial,
                newMesh: AmusePlatformFinishPluginTests.MixedHalfMesh,
                assertTexturePreconditions:
                    AmusePlatformFinishPluginTests.AssertMixedHalfTexturePreconditions);
            try
            {
                AssertConversionBuildRan(run);
                Assert.That(
                    run.State.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "stored desktop acceptance must select the accepted " +
                    "policy");
                AssertMixedHalfSplitApplied(run, RealOpaqueCloneTarget());
            }
            finally
            {
                run.Dispose();
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// The same conservative refusal for the transparent source
        /// family: the transparent material on the installed shader
        /// keeps its mesh, its submesh,
        /// and its material, so acceptance is what changes the proof
        /// scope, not the family.
        /// </summary>
        [Test]
        public void
            ConservativePolicyKeepsTheTransparentMixedHalfSlotOriginal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var run = RunConversionBuild(
                "AMUSE transparent mixed half conservative",
                acceptDesktopDifferences: false,
                importTexture: () => AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "transparent_mixed_conservative",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels()),
                newSourceMaterial: NewRealTransparentConversionMaterial,
                newMesh: AmusePlatformFinishPluginTests.MixedHalfMesh,
                assertTexturePreconditions:
                    AmusePlatformFinishPluginTests.AssertMixedHalfTexturePreconditions);
            try
            {
                AssertConversionBuildRan(
                    run, AlphaSeparationSlotRefusal.AnisotropyDifferences);
                Assert.That(
                    run.State.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.ConservativeDesktop),
                    "without acceptance the desktop target must hold " +
                    "the conservative policy");
                AssertNothingConverted(run);
            }
            finally
            {
                run.Dispose();
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// The same accepted split for the transparent source family: the
        /// appended opaque submesh and slot appear only under the
        /// accepted policy, and the transparent-half triangle keeps its
        /// original material beside them. Every optimizer policy besides
        /// acceptance stays at its default, identical to the
        /// conservative build.
        /// </summary>
        [Test]
        public void
            AcceptedPolicyAppendsTheOpaqueSubmeshForATransparentMixedHalfSlot()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var run = RunConversionBuild(
                "AMUSE transparent mixed half accepted",
                acceptDesktopDifferences: true,
                importTexture: () => AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "transparent_mixed_accepted",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels()),
                newSourceMaterial: NewRealTransparentConversionMaterial,
                newMesh: AmusePlatformFinishPluginTests.MixedHalfMesh,
                assertTexturePreconditions:
                    AmusePlatformFinishPluginTests.AssertMixedHalfTexturePreconditions);
            try
            {
                AssertConversionBuildRan(run);
                Assert.That(
                    run.State.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "stored desktop acceptance must select the accepted " +
                    "policy");
                AssertMixedHalfSplitApplied(run, RealOpaqueCloneTarget());
            }
            finally
            {
                run.Dispose();
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        // --- Coverage Task 4: non-skinned mesh mutation ---------------------

        /// <summary>
        /// The accepted mixed-half split through the non-skinned write
        /// path. The fixture is the file's proven mixed-half apply
        /// fixture with one change: the renderer is a MeshRenderer over
        /// a MeshFilter instead of a SkinnedMeshRenderer. A MeshRenderer
        /// carries no sharedMesh, so the split clone can only reach the
        /// build through the MeshFilter write, and the appended slot
        /// must carry the canonical opaque clone.
        /// </summary>
        [Test]
        public void MeshRendererCandidate_AppendsSubmeshAndSwapsFilterMesh()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var savedFiltering =
                UnityEngine.QualitySettings.anisotropicFiltering;
            GameObject root = null;
            AmusePlatformFinishState state = null;
            try
            {
                UnityEngine.QualitySettings.anisotropicFiltering =
                    UnityEngine.AnisotropicFiltering.ForceEnable;
                root = Track(FixtureAvatarIdentity.CreateOptedRoot("AMUSE mesh renderer split"));
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
                var texture = Track(AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "mesh_renderer_mixed_accepted",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels()));
                AmusePlatformFinishPluginTests
                    .AssertMixedHalfTexturePreconditions(texture);
                var sourceMaterial = Track(
                    NewRealTransparentConversionMaterial(texture));
                var originalMesh = Track(
                    AmusePlatformFinishPluginTests.MixedHalfMesh());
                var body = new GameObject("body");
                body.transform.SetParent(root.transform, false);
                var filter = body.AddComponent<MeshFilter>();
                filter.sharedMesh = originalMesh;
                var renderer = body.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = new[] { sourceMaterial };

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(
                    state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                AssertNoFeatureRefusals(state);
                Assert.That(
                    state.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "stored desktop acceptance must select the accepted " +
                    "policy");
                Assert.That(state.Separation, Is.Not.Null,
                    "the accepted policy must prepare the mixed-half " +
                    "candidate");
                Assert.That(
                    state.Separation.TryGetOpaque(
                        sourceMaterial, out var clone),
                    Is.True,
                    "the source material must convert to the canonical " +
                    "opaque clone");

                Assert.That(
                    filter.sharedMesh, Is.Not.SameAs(originalMesh),
                    "the filter's mesh must be the split clone");
                Assert.That(
                    filter.sharedMesh.subMeshCount,
                    Is.EqualTo(originalMesh.subMeshCount + 1),
                    "the split must append exactly one submesh");
                Assert.That(
                    renderer.sharedMaterials[^1],
                    Is.SameAs(clone),
                    "the appended slot must carry the canonical opaque " +
                    "clone");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                if (root != null)
                {
                    UnityEngine.Object.DestroyImmediate(root);
                }

                UnityEngine.QualitySettings.anisotropicFiltering =
                    savedFiltering;
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// Fully opaque cutout evidence under both desktop policies: the
        /// exact proof holds under the conservative projection and under
        /// the accepted projection alike, so the slot converts without
        /// any acceptance and acceptance changes nothing about it. This
        /// is the boundary the acceptance contract guards: acceptance
        /// widens the proof scope for the mixed field only.
        /// </summary>
        [Test]
        public void FullyOpaqueCutoutEvidenceConvertsWithoutAcceptance()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var conservative = RunConversionBuild(
                    "AMUSE fully opaque cutout conservative",
                    acceptDesktopDifferences: false,
                    importTexture: () => fixtures
                        .ImportFullyOpaqueMipmap(
                            "fully_opaque_cutout_conservative"),
                    newSourceMaterial: NewRealCutoutConversionMaterial,
                    newMesh: TexturedSingleTriangleMesh);
                try
                {
                    AssertConversionBuildRan(conservative);
                    Assert.That(
                        conservative.State.SamplingPolicy,
                        Is.EqualTo(AlphaSamplingPolicy.ConservativeDesktop),
                        "fixture precondition: the conservative policy " +
                        "must hold, or the conversion without acceptance " +
                        "proves nothing");
                    AssertWholeConversionApplied(conservative, RealOpaqueCloneTarget());
                }
                finally
                {
                    conservative.Dispose();
                }

                var accepted = RunConversionBuild(
                    "AMUSE fully opaque cutout accepted",
                    acceptDesktopDifferences: true,
                    importTexture: () => fixtures
                        .ImportFullyOpaqueMipmap(
                            "fully_opaque_cutout_accepted"),
                    newSourceMaterial: NewRealCutoutConversionMaterial,
                    newMesh: TexturedSingleTriangleMesh);
                try
                {
                    AssertConversionBuildRan(accepted);
                    Assert.That(
                        accepted.State.SamplingPolicy,
                        Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                        "fixture precondition: the accepted policy must " +
                        "hold, or the paired builds prove nothing about " +
                        "policy independence");
                    AssertWholeConversionApplied(accepted, RealOpaqueCloneTarget());
                }
                finally
                {
                    accepted.Dispose();
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The same fully opaque pair for the transparent source family:
        /// both policies convert the whole slot in place, so no
        /// acceptance is required and none is granted.
        /// </summary>
        [Test]
        public void FullyOpaqueTransparentEvidenceConvertsWithoutAcceptance()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var fixtures = new LilToonCutoutConversionFixtures();
            try
            {
                fixtures.BaseSetUp();
                var conservative = RunConversionBuild(
                    "AMUSE fully opaque transparent conservative",
                    acceptDesktopDifferences: false,
                    importTexture: () => fixtures
                        .ImportFullyOpaqueMipmap(
                            "fully_opaque_transparent_conservative"),
                    newSourceMaterial: NewRealTransparentConversionMaterial,
                    newMesh: TexturedSingleTriangleMesh);
                try
                {
                    AssertConversionBuildRan(conservative);
                    Assert.That(
                        conservative.State.SamplingPolicy,
                        Is.EqualTo(AlphaSamplingPolicy.ConservativeDesktop),
                        "fixture precondition: the conservative policy " +
                        "must hold, or the conversion without acceptance " +
                        "proves nothing");
                    AssertWholeConversionApplied(conservative, RealOpaqueCloneTarget());
                }
                finally
                {
                    conservative.Dispose();
                }

                var accepted = RunConversionBuild(
                    "AMUSE fully opaque transparent accepted",
                    acceptDesktopDifferences: true,
                    importTexture: () => fixtures
                        .ImportFullyOpaqueMipmap(
                            "fully_opaque_transparent_accepted"),
                    newSourceMaterial: NewRealTransparentConversionMaterial,
                    newMesh: TexturedSingleTriangleMesh);
                try
                {
                    AssertConversionBuildRan(accepted);
                    Assert.That(
                        accepted.State.SamplingPolicy,
                        Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                        "fixture precondition: the accepted policy must " +
                        "hold, or the paired builds prove nothing about " +
                        "policy independence");
                    AssertWholeConversionApplied(accepted, RealOpaqueCloneTarget());
                }
                finally
                {
                    accepted.Dispose();
                }
            }
            finally
            {
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// The accepted mixed-half case with a later transparent mip: the
        /// same base level gains an importer-derived mip chain whose last
        /// level averages the two halves below full opacity, so the
        /// accepted proof must refuse the triangle the mip-0 field alone
        /// would prove. Acceptance widens the anisotropic footprint
        /// only; it never waives the mip conjunction.
        /// </summary>
        [Test]
        public void LaterTransparentMipBlocksTheAcceptedMixedHalfProof()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            AmusePlatformFinishPluginTests.EnsureSamplingPolicyFolder();
            var run = RunConversionBuild(
                "AMUSE mixed half accepted later mip",
                acceptDesktopDifferences: true,
                importTexture: () => AmusePlatformFinishPluginTests
                    .ImportMixedHalfTexture(
                        "cutout_mixed_accepted_mips",
                        AmusePlatformFinishPluginTests
                            .MixedHalfAlphaPixels(),
                        withMipmaps: true),
                newSourceMaterial: NewRealCutoutSplitMaterial,
                newMesh: AmusePlatformFinishPluginTests.MixedHalfMesh,
                assertTexturePreconditions: mixed =>
                {
                    AmusePlatformFinishPluginTests.AssertMixedHalfTexturePreconditions(mixed);
                    Assert.That(
                        mixed.mipmapCount, Is.GreaterThan(1),
                        "fixture precondition: the mipmap variant must " +
                        "carry a real mip chain");
                });
            try
            {
                AssertConversionBuildRan(run);
                Assert.That(
                    run.State.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "fixture precondition: the accepted policy must be " +
                    "captured, so the block comes from the mip evidence");
                AssertNothingConverted(run);
            }
            finally
            {
                run.Dispose();
                AmusePlatformFinishPluginTests.DeleteSamplingPolicyFolder();
            }
        }

        /// <summary>
        /// A wholly opaque outcome: the single triangle proves opaque, so
        /// the slot converts in place behind the canonical clone and the
        /// mesh keeps its single submesh. No submesh is appended, which
        /// is exactly why the split assertions above read the appended
        /// indices instead.
        /// </summary>
        private static void AssertWholeConversionApplied(
            ConversionRun run,
            Shader expectedCloneShader)
        {
            Assert.That(run.State.Separation, Is.Not.Null,
                "the fully opaque evidence must prepare a candidate");
            Assert.That(
                run.State.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                "exactly the single triangle may prove");
            Assert.That(
                run.State.Separation.TryGetOpaque(
                    run.SourceMaterial, out var clone),
                Is.True,
                "the source material must convert to the canonical " +
                "opaque clone");
            AssertCanonicalOpaqueRecipe(clone, expectedCloneShader);
            Assert.That(
                run.Renderer.sharedMesh, Is.SameAs(run.SourceMesh),
                "a wholly opaque slot must not rewrite the mesh");
            Assert.That(run.SourceMesh.subMeshCount, Is.EqualTo(1),
                "a wholly opaque slot must not append a submesh");
            Assert.That(
                run.Renderer.sharedMaterials,
                Is.EquivalentTo(new[] { clone }),
                "the slot must carry the opaque clone in place");
            Assert.That(run.State.AppliedRendererCount, Is.EqualTo(1));
            Assert.That(
                run.State.AppliedOpaqueTriangleCount, Is.EqualTo(1),
                "exactly the single triangle may move to proven opaque " +
                "rendering");
        }

        // --- Named texture-capture refusal, end to end -----------------------

        /// <summary>
        /// One merged-style renderer with two slots goes through the real
        /// full build: bindings capture, the extension-free barrier, then
        /// the production apply pass. The slot whose texture the capture
        /// route refuses (the real format gate, not a stub) keeps its
        /// polygons on its original material on the built avatar, and no
        /// moved triangle is attributable to it. The healthy sibling slot
        /// still converts and supplies the one applied triangle, so the
        /// applied counter's exact value guards the zero claim: a
        /// regression that moves the refused slot's triangle drives it to
        /// two, and a regression that silently drops the renderer drives
        /// it to zero.
        /// <para>
        /// Falsifies: an apply pass that writes the refused slot, a barrier
        /// that drops the named refusal while still refusing the chain, a
        /// refusal record that poisons the sibling's conversion or the
        /// renderer's applied accounting, and a no-op build that passes by
        /// converting nothing.
        /// </para>
        /// </summary>
        [Test]
        public void
            RefusedCaptureSubmeshStaysOriginalWhileTheSiblingSlotAppliesItsConversion()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refused capture applied");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                var refusedMaterial = Track(
                    TextureBackedNonIdentityStMaterial(
                        fixtures.ImportRefusedFormatMipmap(
                            "applied_refused_slot"),
                        Vector2.one, Vector2.zero));
                var convertedMaterial = Track(
                    TextureBackedNonIdentityStMaterial(
                        fixtures.ImportFullyOpaqueMipmap(
                            "applied_converted_slot"),
                        Vector2.one, Vector2.zero));
                var mesh = Track(TwoTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, refusedMaterial, convertedMaterial);

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "the refused capture is slot-scoped evidence, never a " +
                    "renderer refusal");
                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "fixture precondition: the renderer must analyze");
                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "only the sibling slot may prove its triangle opaque");
                AssertNoFeatureRefusals(state);

                Assert.That(state.Separation, Is.Not.Null);
                Assert.That(state.Separation.Renderers, Has.Count.EqualTo(1));
                var prepared = state.Separation.Renderers[0];
                Assert.That(prepared.CandidateSlots, Has.Count.EqualTo(1),
                    "only the sibling slot may become a candidate");
                Assert.That(
                    prepared.CandidateSlots[0].Plan
                        .SourceMaterialBindingIndex,
                    Is.EqualTo(1));
                Assert.That(
                    prepared.CandidateSlots[0]
                        .OpaqueOfAdmitted[convertedMaterial],
                    Is.Not.SameAs(convertedMaterial),
                    "the sibling slot must still convert to a generated " +
                    "clone");
                Assert.That(
                    prepared.Plan.Submeshes.Single(
                        submesh =>
                            submesh.SourceMaterialBindingIndex == 0)
                        .Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.Unchanged),
                    "the refused slot's plan must keep its submesh");

                // The built avatar carries the proof: the refused slot's
                // material and submesh are exactly what the build received,
                // and the sibling slot carries the conversion's clone.
                Assert.That(renderer.sharedMaterials[0],
                    Is.SameAs(refusedMaterial),
                    "the refused slot's material must stay original on " +
                    "the built avatar");
                Assert.That(renderer.sharedMesh, Is.SameAs(mesh),
                    "no slot in this fixture may rewrite the mesh");
                Assert.That(mesh.subMeshCount, Is.EqualTo(2),
                    "the refused submesh must keep its place in the " +
                    "submesh list");
                Assert.That(mesh.GetTriangles(0), Has.Length.EqualTo(3),
                    "the refused submesh must keep its polygons");
                Assert.That(renderer.sharedMaterials[1],
                    Is.SameAs(state.Separation
                        .OpaqueBySource[convertedMaterial]),
                    "the sibling slot must carry its conversion's clone " +
                    "on the built avatar");

                // The moved-triangle no-op guard: exactly the sibling's one
                // triangle may count as applied. Two means the refused slot
                // moved; zero means the sibling did not.
                Assert.That(state.AppliedRendererCount, Is.EqualTo(1));
                Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(1),
                    "exactly the sibling's triangle may move to proven " +
                    "opaque rendering");

                // The named refusal surfaces on the refused slot's own slot
                // record through the production slot-record construction,
                // and its reason family resolves on the report surface.
                var slotRecords = RuntimeStateResolution.MaterialSlotsFor(
                    prepared.Evidence, prepared.RendererPath,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser);
                Assert.That(
                    slotRecords[0].CaptureRefusals, Has.Count.EqualTo(1));
                var refusal = slotRecords[0].CaptureRefusals[0];
                Assert.That(refusal.PropertyName, Is.EqualTo("_MainTex"));
                Assert.That(
                    refusal.Channel,
                    Is.EqualTo(
                        Alrauna.Amuse.Editor.Core.Evidence.TextureChannel
                            .Alpha));
                Assert.That(
                    refusal.Reason,
                    Is.EqualTo(TextureCaptureRefusalReason
                        .UnsupportedFormat));
                Assert.That(
                    refusal.HasSourceIdentity, Is.True,
                    "the imported asset resolves its identity before the " +
                    "format gate refuses");
                Assert.That(
                    AmuseReportStrings.Has(
                        AmuseReportStrings.TextureCaptureKey(
                            refusal.Reason)),
                    Is.True,
                    "the refusal's reason family must resolve to a " +
                    "report string");
                Assert.That(
                    slotRecords[1].CaptureRefusals, Is.Empty,
                    "the convertible sibling slot must carry no refusal");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// One refused texture serves both admitted materials of one slot:
        /// the live assignment and one swap value in a material-swap clip.
        /// The slot record names the refusal exactly once, because a
        /// refusal is a fact about the capture and the two records carry
        /// one property, one source identity, one channel and one reason.
        /// The refused slot's swap curve keeps its original keys on the
        /// built avatar, and the sibling slot still supplies the one
        /// applied triangle.
        /// <para>
        /// Falsifies: a duplicate refusal record per admitted material, a
        /// rewrite of the refused slot's swap curve, and an applied result
        /// that attributes the refused slot's triangle to the counter.
        /// </para>
        /// </summary>
        [Test]
        public void
            RefusedTextureSharedByTwoAdmittedSwapValuesYieldsOneSlotRefusalRecord()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refused capture dedup");
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AmusePlatformFinishState state = null;
            AnimatorController controller = null;
            var fixtures = new PoiyomiTextureBackedFixtures();

            try
            {
                fixtures.BaseSetUp();
                var refusedTexture = fixtures.ImportRefusedFormatMipmap(
                    "dedup_refused_texture");
                var liveRefused = Track(
                    TextureBackedNonIdentityStMaterial(
                        refusedTexture, Vector2.one, Vector2.zero));
                var swapRefused = Track(
                    TextureBackedNonIdentityStMaterial(
                        refusedTexture, Vector2.one, Vector2.zero));
                var convertedMaterial = Track(
                    TextureBackedNonIdentityStMaterial(
                        fixtures.ImportFullyOpaqueMipmap(
                            "dedup_converted_slot"),
                        Vector2.one, Vector2.zero));
                var mesh = Track(TwoTriangleMesh());
                mesh.uv = new[]
                {
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                    new Vector2(0.25f, 0.25f),
                };
                var renderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                    root, "body", mesh, liveRefused, convertedMaterial);
                var clip = Track(AlphaSeparationTestLifecycle.NewSwapClip(
                    "AMUSE refused swap", "body", 0,
                    (0f, liveRefused), (1f, swapRefused)));
                controller = Track(AlphaSeparationTestLifecycle.NewController(
                    root, "AMUSE refused swap graph", clip));

                BuildContext context;
                using (new ProductionCaptureScope())
                {
                    context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                }
                state = context.GetState<AmusePlatformFinishState>();

                Assert.That(context.Successful, Is.True,
                    "fixture precondition: the build must complete");
                Assert.That(state.SemanticallyRefusedRendererCount, Is.Zero,
                    "the refused capture is slot-scoped evidence, never a " +
                    "renderer refusal");
                Assert.That(
                    state.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "only the sibling slot may prove its triangle opaque");
                AssertNoFeatureRefusals(state);
                Assert.That(state.AppliedOpaqueTriangleCount,
                    Is.EqualTo(1),
                    "exactly the sibling's triangle may move to proven " +
                    "opaque rendering");
                Assert.That(state.Separation, Is.Not.Null,
                    "fixture precondition: the renderer must prepare a " +
                    "sibling candidate");
                // The built avatar keeps the refused slot on its original
                // live material, and the sibling slot on its conversion's
                // clone.
                Assert.That(renderer.sharedMaterials[0],
                    Is.SameAs(liveRefused),
                    "the refused slot's material must stay original on " +
                    "the built avatar");
                Assert.That(renderer.sharedMaterials[1],
                    Is.SameAs(state.Separation
                        .OpaqueBySource[convertedMaterial]),
                    "the sibling slot must carry its conversion's clone " +
                    "on the built avatar");

                var prepared = state.Separation.Renderers.Single();
                var slotRecords = RuntimeStateResolution.MaterialSlotsFor(
                    prepared.Evidence, prepared.RendererPath,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser);

                // Both admitted materials of slot 0 carry the same refused
                // texture, and the slot record collapses them to one named
                // refusal.
                Assert.That(
                    slotRecords[0].CaptureRefusals, Has.Count.EqualTo(1),
                    "one refused texture serving two admitted materials " +
                    "must be named once");
                Assert.That(
                    slotRecords[0].CaptureRefusals[0].Reason,
                    Is.EqualTo(TextureCaptureRefusalReason
                        .UnsupportedFormat));
                Assert.That(
                    slotRecords[1].CaptureRefusals, Is.Empty);

                // The refused slot has no opaque mapping, so its swap curve
                // keeps both original keys at their authored times.
                var committedCurve = AnimationUtility
                    .GetObjectReferenceCurve(
                        AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                            root, "body", "m_Materials.Array.data[0]"),
                        EditorCurveBinding.PPtrCurve(
                            "body",
                            typeof(SkinnedMeshRenderer),
                            "m_Materials.Array.data[0]"));
                Assert.That(committedCurve, Is.Not.Null,
                    "fixture precondition: the committed clip must carry " +
                    "the refused slot's swap curve");
                Assert.That(
                    committedCurve.Select(key => key.time).ToArray(),
                    Is.EqualTo(new[] { 0f, 1f }));
                Assert.That(
                    committedCurve.Select(key => key.value).ToArray(),
                    Is.EqualTo(new UnityEngine.Object[]
                    {
                        liveRefused, swapRefused,
                    }),
                    "the refused slot's swap values must stay original on " +
                    "the built avatar");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                _scope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                fixtures.BaseTearDown();
            }
        }

        /// <summary>
        /// One full-build parity fixture: a cutout split renderer with a
        /// swap clip (the appended-slot fixture), a Poiyomi verified-opaque
        /// renderer, and — in the sibling variant — a transparent
        /// conversion renderer last, so registration order keeps the
        /// control artifacts' retention names stable.
        /// </summary>
        private sealed class TransparentParityResult : IDisposable
        {
            private readonly TestTransientScope _scope =
                new TestTransientScope(allowDestroyingAssets: true);

            private GameObject root;
            private AnimationClip clip;
            private AnimatorController controller;
            private AmusePlatformFinishState state;

            internal AmusePlatformFinishState State => state;
            internal Material TransparentMaterial { get; private set; }
            internal string CutoutCloneFacts { get; private set; }
            internal string CutoutCloneName { get; private set; }
            internal string CutoutAppendedCurve { get; private set; }
            internal string CutoutMeshIndices { get; private set; }
            internal string CutoutOwnCurve { get; private set; }
            internal string PoiyomiCloneFacts { get; private set; }
            internal string PoiyomiName { get; private set; }
            internal int AppliedRendererCount { get; private set; }
            internal int AppliedOpaqueTriangleCount { get; private set; }

            private T Own<T>(T obj) where T : UnityEngine.Object
            {
                if (obj != null)
                {
                    _scope.Track(obj);
                }

                return obj;
            }

            internal void Build(
                LilToonCutoutConversionFixtures fixtures,
                bool withTransparentSibling)
            {
                root = new GameObject(
                    "AMUSE transparent parity " +
                    (withTransparentSibling ? "sibling" : "control"));
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                // Fixture precondition: the split alpha field proves only
                // against the narrow authored footprint, so each build in
                // this test stores desktop acceptance and both captures
                // the accepted policy.
                FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);
                try
                {
                    // The cutout + Poiyomi fixture: exactly the proven
                    // full-artifact shape — one renderer whose slot 0 is a
                    // Poiyomi verified-opaque whole slot and whose slot 1
                    // is a cutout split slot with a swap clip — so the
                    // control expectations are the pre-existing ones.
                    var splitTexture =
                        AlphaSeparationSplitTests.ImportSplitAlphaTexture(
                            "parity_split_" +
                            (withTransparentSibling ? "sibling" : "control"));
                    var cutout = Own(
                        NewCutoutSplitMaterial(splitTexture));
                    var swap = Own(
                        LilToonFixtureTestBase.CreateVerifiedMaterial());
                    var poiyomi = Own(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());

                    var sourceMesh = Own(
                        AlphaSeparationSplitTests
                            .CreateOpaqueAndSplitSourceMesh());
                    var cutoutRenderer = AlphaSeparationTestLifecycle.AddRendererPadded(
                        root, "cutoutBody", sourceMesh, poiyomi, cutout);

                    clip = Own(AlphaSeparationTestLifecycle.NewSwapClip(
                        "AMUSE parity swap", "cutoutBody", 1,
                        (0f, cutout), (1f, swap)));
                    controller = Own(AlphaSeparationTestLifecycle.NewController(
                        root, "AMUSE parity graph", clip));

                    if (withTransparentSibling)
                    {
                        var transparent = Own(
                            NewTransparentConversionMaterial(
                                fixtures.ImportFullyOpaqueMipmap(
                                    "parity_transparent")));
                        var transparentMesh = Own(AlphaSeparationTestLifecycle.SingleTriangleMesh());
                        transparentMesh.uv = new[]
                        {
                            new Vector2(0.25f, 0.25f),
                            new Vector2(0.75f, 0.25f),
                            new Vector2(0.25f, 0.75f),
                        };

                        // Added last, so registration order keeps the
                        // control artifacts' retention names stable.
                        AlphaSeparationTestLifecycle.AddRendererPadded(
                            root, "transparentBody",
                            transparentMesh, transparent);
                        TransparentMaterial = transparent;
                    }

                    var context = AvatarProcessor.ProcessAvatar(
                        root, ApplyTestPlatform.Instance);
                    state = context.GetState<AmusePlatformFinishState>();

                    Assert.That(context.Successful, Is.True,
                        "fixture precondition: the build must complete");
                    Assert.That(state.Separation, Is.Not.Null);
                    AssertNoFeatureRefusals(state);

                    var cutoutClone =
                        state.Separation.OpaqueBySource[cutout];
                    var poiClone =
                        state.Separation.OpaqueBySource[poiyomi];
                    CutoutCloneFacts =
                        DigestMaterialWithoutTextures(cutoutClone);
                    CutoutCloneName = cutoutClone.name;
                    PoiyomiCloneFacts =
                        DigestMaterialWithoutTextures(poiClone);
                    PoiyomiName = poiClone.name;
                    CutoutOwnCurve = CurveDescription.DescribeAuthoredCurve(
                        clip, "cutoutBody",
                        "m_Materials.Array.data[0]");
                    CutoutMeshIndices = DescribeSubmeshIndices(
                        cutoutRenderer.sharedMesh);
                    AppliedRendererCount =
                        state.AppliedRendererCount;
                    AppliedOpaqueTriangleCount =
                        state.AppliedOpaqueTriangleCount;

                    var appendedClip = AlphaSeparationTestLifecycle.CommittedClipWithObjectBinding(
                        root, "cutoutBody",
                        "m_Materials.Array.data[2]");
                    CutoutOwnCurve = CurveDescription.DescribeAuthoredCurve(
                        clip, "cutoutBody",
                        "m_Materials.Array.data[1]");
                    CutoutAppendedCurve = CurveDescription.DescribeAuthoredCurve(
                        appendedClip, "cutoutBody",
                        "m_Materials.Array.data[2]");
                }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            public void Dispose()
            {
                AlphaSeparationTestLifecycle.DestroyCommittedClone(root, controller);
                AlphaSeparationTestLifecycle.DestroyGenerated(state);
                UnityEngine.Object.DestroyImmediate(root);
                _scope.TearDown();
            }
        }

        /// <summary>
        /// A convertible transparent fixture material over a fully-opaque
        /// mip chain. The caller owns destruction through the tracker.
        /// </summary>
        private static Material NewTransparentConversionMaterial(
            Texture2D mipTexture)
        {
            var material =
                LilToonFixtureTestBase.CreateTransparentConversionMaterial();
            material.SetTexture("_MainTex", mipTexture);
            return material;
        }

        /// <summary>
        /// The characterized clone facts a cross-build digest may compare:
        /// shader identity by name, queue, RenderType, keywords and every
        /// shader-declared non-texture property value. Texture references
        /// are deliberately excluded — each parity build imports its own
        /// texture assets — so the digest compares conversion results, not
        /// fixture identities.
        /// </summary>
        private static string DigestMaterialWithoutTextures(Material material)
        {
            var shader = material.shader;
            var parts = new List<string>
            {
                material.name,
                shader.name,
                material.renderQueue.ToString(CultureInfo.InvariantCulture),
                material.GetTag("RenderType", false),
                "keywords=" + string.Join(
                    ",", material.shaderKeywords
                        .OrderBy(keyword => keyword, StringComparer.Ordinal)),
            };

            var count = shader.GetPropertyCount();
            for (var index = 0; index < count; index++)
            {
                var propertyName = shader.GetPropertyName(index);
                var type = shader.GetPropertyType(index);
                if (type ==
                    UnityEngine.Rendering.ShaderPropertyType.Texture)
                {
                    continue;
                }

                parts.Add(
                    propertyName + ":" + type + "=" +
                    DescribeNonTexturePropertyValue(
                        material, propertyName, type));
            }

            return string.Join("\n", parts);
        }

        /// <summary>
        /// Describes a shader property value of any non-texture type, in a
        /// culture-invariant round-trip form the cross-build digest can
        /// compare byte for byte.
        /// </summary>
        private static string DescribeNonTexturePropertyValue(
            Material material,
            string propertyName,
            UnityEngine.Rendering.ShaderPropertyType type)
        {
            switch (type)
            {
                case UnityEngine.Rendering.ShaderPropertyType.Color:
                    var color = material.GetColor(propertyName);
                    return "(" + color.r.ToString("R", CultureInfo.InvariantCulture) +
                           "," + color.g.ToString("R", CultureInfo.InvariantCulture) +
                           "," + color.b.ToString("R", CultureInfo.InvariantCulture) +
                           "," + color.a.ToString("R", CultureInfo.InvariantCulture) +
                           ")";
                case UnityEngine.Rendering.ShaderPropertyType.Vector:
                    var vector = material.GetVector(propertyName);
                    return "(" + vector.x.ToString("R", CultureInfo.InvariantCulture) +
                           "," + vector.y.ToString("R", CultureInfo.InvariantCulture) +
                           "," + vector.z.ToString("R", CultureInfo.InvariantCulture) +
                           "," + vector.w.ToString("R", CultureInfo.InvariantCulture) +
                           ")";
                case UnityEngine.Rendering.ShaderPropertyType.Float:
                case UnityEngine.Rendering.ShaderPropertyType.Range:
                    return material.GetFloat(propertyName)
                        .ToString("R", CultureInfo.InvariantCulture);
                case UnityEngine.Rendering.ShaderPropertyType.Int:
                    return material.GetInteger(propertyName)
                        .ToString(CultureInfo.InvariantCulture);
                default:
                    return "<unhandled " + type + ">";
            }
        }

        private static string DescribeSubmeshIndices(Mesh mesh)
        {
            var parts = new List<string>
            {
                mesh.subMeshCount.ToString(CultureInfo.InvariantCulture),
            };
            for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                parts.Add(string.Join(
                    ",",
                    mesh.GetIndices(submesh).Select(index =>
                        index.ToString(CultureInfo.InvariantCulture))));
            }

            return string.Join("|", parts);
        }

        // --- Cutout conversion fixture helpers -------------------------------

        /// <summary>
        /// The one test-owned directory NDMF's persistence scope is pointed
        /// at for the full-artifact scenario; deleted unconditionally in
        /// that test's finally.
        /// </summary>
        private const string ApplyCutoutPersistenceFolder =
            "Assets/AmuseTests_AlphaApplyCutout";

        /// <summary>
        /// Imports the fully-opaque mipmap texture the cutout conversion
        /// fixture assigns to <c>_MainTex</c>. The base's SetUp/TearDown are
        /// driven manually: NUnit never instantiates this helper.
        /// </summary>
        private sealed class LilToonCutoutConversionFixtures
            : LilToonFixtureTestBase
        {
            internal Texture2D ImportFullyOpaqueMipmap(string name)
            {
                var pixels = new Color32[4 * 4];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                return ImportMipmapTexture(name, 4, 4, pixels);
            }
        }

        /// <summary>
        /// Texture assets for the Poiyomi texture-backed scenarios: one
        /// fully-opaque mip chain the sibling slot converts from, and one
        /// asset whose storage format sits outside the capture route's
        /// closed allowlist, so the real format gate refuses it. The
        /// base's SetUp/TearDown are driven manually: NUnit never
        /// instantiates this helper.
        /// </summary>
        private sealed class PoiyomiTextureBackedFixtures
            : PoiyomiFixtureTestBase
        {
            internal Texture2D ImportFullyOpaqueMipmap(string name)
            {
                return ImportMipmapTexture(
                    name, 4, 4, FullyOpaquePixels());
            }

            /// <summary>
            /// Imports a real, mipmap-enabled asset texture whose Standalone
            /// platform override reaches RGBAHalf, a format outside the
            /// alpha-evidence allowlist. The capture refuses it at the
            /// format gate after the asset resolves its project identity.
            /// </summary>
            internal Texture2D ImportRefusedFormatMipmap(string name)
            {
                var path = TempFolder + "/" + name + ".png";
                return TestTextureImport.WritePng(
                    path, 4, 4, FullyOpaquePixels(), importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                        var settings = importer.GetPlatformTextureSettings(
                            "Standalone");
                        settings.overridden = true;
                        settings.format = TextureImporterFormat.RGBAHalf;
                        importer.SetPlatformTextureSettings(settings);
                    });
            }

            private Texture2D ImportMipmapTexture(
                string name,
                int width,
                int height,
                Color32[] baseLevelBottomToTop)
            {
                var path = TempFolder + "/" + name + ".png";
                return TestTextureImport.WritePng(
                    path, width, height, baseLevelBottomToTop, importer =>
                    {
                        importer.mipmapEnabled = true;
                        importer.filterMode = FilterMode.Bilinear;
                        importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
                        importer.streamingMipmaps = false;
                        // Uncompressed keeps the imported GPU format RGBA32, a
                        // format the alpha-evidence allowlist admits.
                        importer.textureCompression =
                            TextureImporterCompression.Uncompressed;
                    });
            }

            private static Color32[] FullyOpaquePixels()
            {
                var pixels = new Color32[4 * 4];
                for (var index = 0; index < pixels.Length; index++)
                {
                    pixels[index] = new Color32(255, 255, 255, 255);
                }

                return pixels;
            }
        }

        /// <summary>
        /// Loads an installed lilToon shader by its production GUID pin.
        /// The GUID load is the only reliable resolve, because a name
        /// lookup can answer with a committed stand-in or a foreign
        /// shader that shares the vendor name.
        /// </summary>
        private static Shader LoadInstalledLilToonShader(
            string assetGuid,
            string shaderLabel)
        {
            var path = AssetDatabase.GUIDToAssetPath(assetGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed " + shaderLabel +
                " asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed " + shaderLabel +
                " asset must load");
            return shader;
        }

        /// <summary>
        /// A material on the GUID-loaded bundled Poiyomi 9.3 shader at
        /// the same convertible state the stand-in fixture carried: the
        /// vendor force-opaque flag at one over the Fade preset render
        /// state. Every written fact is a vendor property a fresh
        /// installed material can carry. The caller owns destruction.
        /// </summary>
        private static Material NewRealPoiyomiOpaqueMaterial()
        {
            var path = AssetDatabase.GUIDToAssetPath(
                PoiyomiSourceAttestation.CanonicalShaderGuid);
            Assert.That(
                path, Is.Not.Empty,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must resolve by its pinned GUID");
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assert.That(
                shader, Is.Not.Null,
                "fixture precondition: the installed bundled Poiyomi " +
                "Toon shader asset must load");
            var material = new Material(shader);
            material.SetFloat("_AlphaForceOpaque", 1f);
            PoiyomiFixtureTestBase.ApplyConvertibleRenderState(material);
            return material;
        }

        /// <summary>
        /// A material on the GUID-loaded bundled Poiyomi 9.3 shader whose
        /// tint alpha is zero and whose force-opaque flag is off, so the
        /// whole material answers uniform must-remain-transparent and stays
        /// original. The caller owns destruction.
        /// </summary>
        private static Material NewRealPoiyomiTransparentRetainedMaterial()
        {
            var material = NewRealPoiyomiOpaqueMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            var tint = material.GetColor("_Color");
            tint.a = 0f;
            material.SetColor("_Color", tint);
            return material;
        }

        /// <summary>
        /// The convertible cutout fixture material over a fully-opaque
        /// mipmap chain: cutout schema plus the full canonical tuple at
        /// canonical defaults.
        /// </summary>
        private static Material NewCutoutConversionMaterial(
            Texture2D mipTexture)
        {
            var material =
                LilToonFixtureTestBase.CreateCutoutConversionMaterial();
            material.SetTexture("_MainTex", mipTexture);
            return material;
        }

        /// <summary>
        /// A material on the installed cutout shader loaded by the
        /// production GUID pin, over the caller's texture. The vendor
        /// defaults on the fresh material are the canonical conversion
        /// defaults the production eligibility reads. The caller owns
        /// destruction through the tracker.
        /// </summary>
        private static Material NewRealCutoutConversionMaterial(
            Texture2D mipTexture)
        {
            var material = new Material(LoadInstalledLilToonShader(
                LilToonSourceAttestation.CutoutShaderGuid,
                "lilToon cutout shader"));
            material.SetTexture("_MainTex", mipTexture);
            return material;
        }

        /// <summary>
        /// The real-cutout shape of the split source: the installed cutout
        /// shader over the mip-free split alpha texture, so one submesh can
        /// carry one proven-opaque and one unproven triangle. The caller
        /// owns destruction through the tracker.
        /// </summary>
        private static Material NewRealCutoutSplitMaterial(
            Texture2D splitTexture)
        {
            return NewRealCutoutConversionMaterial(splitTexture);
        }

        /// <summary>
        /// A material on the installed transparent shader loaded by the
        /// production GUID pin, over the caller's texture. The caller owns
        /// destruction through the tracker.
        /// </summary>
        private static Material NewRealTransparentConversionMaterial(
            Texture2D mipTexture)
        {
            var material = new Material(LoadInstalledLilToonShader(
                LilToonSourceAttestation.TransparentShaderGuid,
                "lilToon transparent shader"));
            material.SetTexture("_MainTex", mipTexture);
            return material;
        }

        /// <summary>
        /// The convertible cutout fixture material over the mip-free split
        /// alpha texture, so one submesh can carry one proven-opaque and one
        /// unproven triangle — a Split.
        /// </summary>
        private static Material NewCutoutSplitMaterial(
            Texture2D splitTexture)
        {
            var material =
                LilToonFixtureTestBase.CreateCutoutConversionMaterial();
            material.SetTexture("_MainTex", splitTexture);
            return material;
        }

        /// <summary>
        /// Reads back every canonical opaque fact on a generated cutout
        /// clone: the eighteen recipe scalars, the render queue, the
        /// RenderType tag, the whole-fact comparison, and the attested
        /// opaque stand-in target.
        /// </summary>
        private static void AssertCanonicalOpaqueRecipe(Material clone)
        {
            AssertCanonicalOpaqueRecipe(
                clone,
                Shader.Find(
                    LilToonFixtureTestBase.OpaqueConversionShaderName));
        }

        /// <summary>
        /// The overload the real-material rows use: the same canonical facts
        /// beside the expected clone shader the caller names, normally the
        /// installed plain lilToon shader the production conversion targets.
        /// </summary>
        private static void AssertCanonicalOpaqueRecipe(
            Material clone,
            Shader expectedCloneShader)
        {
            foreach (var (property, value) in
                         LilToonOpaqueTarget.CanonicalOpaqueProperties)
            {
                Assert.That(clone.GetFloat(property), Is.EqualTo(value),
                    "canonical recipe '" + property + "'");
            }

            Assert.That(clone.renderQueue,
                Is.EqualTo(
                    LilToonOpaqueTarget.CanonicalOpaqueRenderQueue));
            Assert.That(
                clone.GetTag(
                    LilToonOpaqueTarget.RenderTypeTagName, false),
                Is.EqualTo(
                    LilToonOpaqueTarget.CanonicalOpaqueRenderType));
            Assert.That(
                LilToonOpaqueTarget.TryFindNonCanonicalFact(
                    clone, out _),
                Is.False,
                "every canonical fact must read back on the clone");
            Assert.That(clone.shader,
                Is.SameAs(expectedCloneShader),
                "the clone must carry the expected opaque target");
        }

        /// <summary>
        /// The source-material facts a plausible conversion could falsify:
        /// name, shader, queue, RenderType tag, main texture, tint, cutoff
        /// and every canonical recipe scalar.
        /// </summary>
        private static string DigestMaterial(Material material)
        {
            var parts = new List<string>
            {
                material.name,
                material.shader.name,
                material.renderQueue
                    .ToString(CultureInfo.InvariantCulture),
                material.GetTag("RenderType", false),
                material.mainTexture == null
                    ? "<none>"
                    : material.mainTexture.GetInstanceID()
                        .ToString(CultureInfo.InvariantCulture),
                string.Join(
                    ",",
                    material.GetColor("_Color").r
                        .ToString("R", CultureInfo.InvariantCulture),
                    material.GetColor("_Color").g
                        .ToString("R", CultureInfo.InvariantCulture),
                    material.GetColor("_Color").b
                        .ToString("R", CultureInfo.InvariantCulture),
                    material.GetColor("_Color").a
                        .ToString("R", CultureInfo.InvariantCulture)),
                material.GetFloat("_Cutoff")
                    .ToString("R", CultureInfo.InvariantCulture),
            };
            foreach (var (property, _) in
                         LilToonOpaqueTarget.CanonicalOpaqueProperties)
            {
                parts.Add(
                    material.GetFloat(property)
                        .ToString("R", CultureInfo.InvariantCulture));
            }

            return string.Join("|", parts);
        }

        /// <summary>
        /// The source-mesh facts a plausible finalization could falsify:
        /// name, vertex count, submesh count, bounds and every submesh's
        /// index buffer.
        /// </summary>
        private static string DigestMesh(Mesh mesh)
        {
            var parts = new List<string>
            {
                mesh.name,
                mesh.vertexCount.ToString(CultureInfo.InvariantCulture),
                mesh.subMeshCount.ToString(CultureInfo.InvariantCulture),
                string.Join(
                    ",",
                    mesh.bounds.center.x
                        .ToString("R", CultureInfo.InvariantCulture),
                    mesh.bounds.center.y
                        .ToString("R", CultureInfo.InvariantCulture),
                    mesh.bounds.center.z
                        .ToString("R", CultureInfo.InvariantCulture)),
                string.Join(
                    ",",
                    mesh.bounds.extents.x
                        .ToString("R", CultureInfo.InvariantCulture),
                    mesh.bounds.extents.y
                        .ToString("R", CultureInfo.InvariantCulture),
                    mesh.bounds.extents.z
                        .ToString("R", CultureInfo.InvariantCulture)),
            };
            for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                parts.Add(string.Join(",", mesh.GetIndices(submesh)));
            }

            return string.Join("|", parts);
        }

        [Test]
        public void UpdateAppliedMovedTrianglesUpdatesOnlyMatchingSlots()
        {
            var state = new AmusePlatformFinishState();
            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = "SceneRoot/Renderer",
                slotIndex = 0,
                movedTriangles = 0,
                provenTriangles = 100,
                totalTriangles = 100
            });
            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = "SceneRoot/Renderer",
                slotIndex = 1,
                movedTriangles = 0,
                provenTriangles = 50,
                totalTriangles = 50,
                sentence = RowText.ConvertableSlotSentence(50)
            });

            var appliedSlots = new HashSet<(string path, int slot)>
            {
                ("SceneRoot/Renderer", 0)
            };

            AlphaSeparationApply.UpdateAppliedMovedTriangles(state, appliedSlots);

            Assert.That(state.PlayModeRendererRows[0].movedTriangles, Is.EqualTo(100));
            Assert.That(state.PlayModeRendererRows[1].movedTriangles, Is.EqualTo(0));
            Assert.That(
                state.PlayModeRendererRows[1].sentence,
                Is.EqualTo(RowText.UntouchableSlotSentence(50)));
        }

        /// <summary>
        /// A surviving slot whose already-opaque material maps to itself
        /// reports its proven triangles as moved, whatever the write
        /// holds. The count follows the surviving plan, so the marking
        /// covers this slot too. The 2026-11-01 bimodality investigation
        /// and its 2026-11-02 amendment set this rule.
        /// </summary>
        [Test]
        public void ASelfMappedSurvivingSlotReportsItsProvenMovedTriangles()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var selfMapped = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var rendererObj = Track(new GameObject(
                "AMUSE self-mapped slot renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { source, selfMapped };

            // Slot 0 converts: its opaque mapping is the clone. Slot 1 is
            // already opaque and maps to itself, exactly as the preparation
            // records an already-opaque source.
            var convertingMapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var selfMapping = new Dictionary<Material, Material>
            {
                [selfMapped] = selfMapped,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        1, 1,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 4, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], convertingMapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[1], selfMapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            const string rendererPath = "Avatar/SelfMappedSlotRenderer";
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                rendererPath,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    new List<PreparedSlotSeparation>
                    {
                        candidates[0],
                        candidates[1],
                    },
                };

            // The write swaps only the converting slot's material. The
            // self-mapped slot keeps its own material. This is what the
            // production finalization builds for this surviving plan.
            var finalization = new AlphaSeparationFinalization(new[]
            {
                new AlphaSeparationRendererWrite(
                    renderer,
                    null,
                    new[] { clone, selfMapped },
                    Array.Empty<AlphaSeparationCurveEdit>()),
            });
            AlphaSeparationApply.ApplyFinalization(finalization, state);
            state.AppliedFinalization = finalization;

            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = rendererPath,
                slotIndex = 0,
                movedTriangles = 0,
                provenTriangles = 2,
                totalTriangles = 2
            });
            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = rendererPath,
                slotIndex = 1,
                movedTriangles = 0,
                provenTriangles = 2,
                totalTriangles = 2
            });

            var appliedSlots = AlphaSeparationApply.CollectAppliedSlots(state);
            AlphaSeparationApply.UpdateAppliedMovedTriangles(state, appliedSlots);

            Assert.That(
                state.PlayModeRendererRows.Single(r => r.slotIndex == 1)
                    .movedTriangles,
                Is.EqualTo(2),
                "the surviving self-mapped slot counts its proven " +
                "triangles as moved, whatever the write holds");
            Assert.That(
                state.PlayModeRendererRows.Single(r => r.slotIndex == 0)
                    .movedTriangles,
                Is.EqualTo(2),
                "the surviving converting slot counts its proven " +
                "triangles as moved");
        }

        /// <summary>
        /// One applied write carries three surviving slots: one converts in
        /// place, one is already opaque and maps to itself, and one is a
        /// genuine Split. A Split keeps its source material on its own
        /// submesh and moves its opaque triangles to the appended submesh,
        /// so its row must report its proven count even though the write
        /// kept the slot's material.
        /// </summary>
        [Test]
        public void AnAppliedSplitSlotReportsItsProvenMovedTriangles()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var selfMapped = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var splitSource = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var splitOpaque = Track(new Material(splitSource.shader));
            var rendererObj = Track(new GameObject(
                "AMUSE applied split slot renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var sourceMesh = Track(TwoTriangleSubmeshesMesh(3));
            // The write mesh mirrors the finalization recipe: the three
            // source submeshes keep their layout, and the appended submesh
            // carries exactly the Split's proven opaque triangles.
            var writeMesh = Track(TwoTriangleSubmeshesMesh(3));
            var appendedVertex = writeMesh.vertexCount;
            var grown = new Vector3[appendedVertex + 3];
            writeMesh.vertices.CopyTo(grown, 0);
            grown[appendedVertex] = new Vector3(9f, 0f, 0f);
            grown[appendedVertex + 1] = new Vector3(10f, 0f, 0f);
            grown[appendedVertex + 2] = new Vector3(9f, 1f, 0f);
            writeMesh.vertices = grown;
            writeMesh.subMeshCount = 4;
            writeMesh.SetTriangles(
                new[]
                {
                    appendedVertex,
                    appendedVertex + 1,
                    appendedVertex + 2,
                },
                3);
            renderer.sharedMesh = sourceMesh;
            renderer.sharedMaterials = new[] { source, selfMapped, splitSource };

            // Slot 0 converts in place. Slot 1 is already opaque and maps
            // to itself. Slot 2 is a genuine Split: its source material
            // stays bound to its own submesh and its opaque result lands
            // on the appended submesh, exactly as the finalization builds
            // a Split write.
            var convertingMapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var selfMapping = new Dictionary<Material, Material>
            {
                [selfMapped] = selfMapped,
            };
            var splitMapping = new Dictionary<Material, Material>
            {
                [splitSource] = splitOpaque,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        1, 1,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        2, 2,
                        new[] { 0 }, new[] { 1 },
                        SubmeshSeparationDisposition.Split),
                },
                true, false, 5, 1);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], convertingMapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[1], selfMapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[2], splitMapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            const string rendererPath = "Avatar/AppliedSplitSlotRenderer";
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, sourceMesh, 1),
                rendererPath,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    new List<PreparedSlotSeparation>
                    {
                        candidates[0],
                        candidates[1],
                        candidates[2],
                    },
                };

            var finalization = new AlphaSeparationFinalization(new[]
            {
                new AlphaSeparationRendererWrite(
                    renderer,
                    writeMesh,
                    new[] { clone, selfMapped, splitSource, splitOpaque },
                    Array.Empty<AlphaSeparationCurveEdit>()),
            });
            AlphaSeparationApply.ApplyFinalization(finalization, state);
            state.AppliedFinalization = finalization;

            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = rendererPath,
                slotIndex = 0,
                movedTriangles = 0,
                provenTriangles = 2,
                totalTriangles = 2
            });
            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = rendererPath,
                slotIndex = 1,
                movedTriangles = 0,
                provenTriangles = 2,
                totalTriangles = 2
            });
            state.PlayModeRendererRows.Add(new SerializedTransformationRow
            {
                kind = MaterialTransformationRowKind.Slot,
                rendererPath = rendererPath,
                slotIndex = 2,
                movedTriangles = 0,
                provenTriangles = 1,
                totalTriangles = 2
            });

            var appliedSlots = AlphaSeparationApply.CollectAppliedSlots(state);
            AlphaSeparationApply.UpdateAppliedMovedTriangles(state, appliedSlots);

            Assert.That(
                state.PlayModeRendererRows.Single(r => r.slotIndex == 0)
                    .movedTriangles,
                Is.EqualTo(2),
                "the converting slot's proven triangles moved");
            Assert.That(
                state.PlayModeRendererRows.Single(r => r.slotIndex == 1)
                    .movedTriangles,
                Is.EqualTo(2),
                "the surviving self-mapped slot counts its proven " +
                "triangles as moved, whatever the write holds");
            Assert.That(
                state.PlayModeRendererRows.Single(r => r.slotIndex == 2)
                    .movedTriangles,
                Is.EqualTo(1),
                "the applied Split moved its opaque triangle to the " +
                "appended submesh, so its proven count moves even " +
                "though the write kept its material");
            Assert.That(state.AppliedOpaqueTriangleCount, Is.EqualTo(5),
                "the summary counts every surviving candidate's " +
                "proven ordinals: the converting slot, the self-mapped " +
                "slot, and the Split's appended triangle, so the rows " +
                "must agree");
        }

        /// <summary>
        /// A candidate slot that does not apply receives zero moved triangles.
        /// It also receives an untouchable sentence in the Play mode record.
        /// </summary>
        [Test]
        public void CaptureAndSavePlayModeBuildRecordAssignsUntouchableSentenceToUnappliedCandidate()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var selfMapped = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var rendererObj = Track(new GameObject(
                "AMUSE unapplied candidate renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { source, selfMapped };

            var convertingMapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var selfMapping = new Dictionary<Material, Material>
            {
                [selfMapped] = selfMapped,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        1, 1,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 4, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], convertingMapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[1], selfMapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            const string rendererPath = "Avatar/UnappliedCandidateRenderer";
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                rendererPath,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    // Slot 1 was refused by preparation: only slot 0
                    // survives, so slot 1's row reports the Untouchable
                    // sentence with its full proven count.
                    new List<PreparedSlotSeparation>
                    {
                        candidates[0],
                    },
                };
            var finalization = new AlphaSeparationFinalization(new[]
            {
                new AlphaSeparationRendererWrite(
                    renderer,
                    null,
                    new[] { clone, selfMapped },
                    Array.Empty<AlphaSeparationCurveEdit>()),
            });
            AlphaSeparationApply.ApplyFinalization(finalization, state);
            state.AppliedFinalization = finalization;

            var scope = new TestTransientScope("Assets/AmuseTests_UnappliedCandidate");
            var avatarKey = "";
            try
            {
                scope.EnsureTempFolder();
                var root = scope.CreateSavedSceneRoot("AMUSE unapplied candidate avatar");
                scope.SaveOwnedScene();
                var context = new BuildContext(root, null);
                avatarKey = PlayModeBuildStore.ComputeAvatarKey(root.transform);
                Assert.That(avatarKey, Is.Not.Empty, "a saved root has a proved key");

                AlphaSeparationApply.CaptureAndSavePlayModeBuildRecord(context, state);

                var unappliedRow = state.PlayModeRendererRows.Single(r => r.slotIndex == 1);
                Assert.That(unappliedRow.movedTriangles, Is.EqualTo(0));
                Assert.That(
                    unappliedRow.sentence,
                    Is.EqualTo(RowText.UntouchableSlotSentence(2)));
            }
            finally
            {
                if (avatarKey != "") PlayModeBuildStore.Clear(avatarKey);
                scope.TearDown();
            }
        }

        /// <summary>
        /// The capture reports the untouchable census. Two builds that
        /// differ only in silently kept slots print the same refusal
        /// set, so the console holds no trace of the difference. The
        /// census entry counts the final play rows and names the kept
        /// work. Design decision of the 2026-11-01 bimodality
        /// investigation.
        /// </summary>
        [Test]
        public void CaptureAndSavePlayModeBuildRecordReportsTheUntouchableCensus()
        {
            var source = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var clone = Track(new Material(source.shader));
            var selfMapped = Track(PoiyomiFixtureTestBase.CreateVerifiedOpaqueMaterial());
            var rendererObj = Track(new GameObject(
                "AMUSE census candidate renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { source, selfMapped };

            var convertingMapping = new Dictionary<Material, Material>
            {
                [source] = clone,
            };
            var selfMapping = new Dictionary<Material, Material>
            {
                [selfMapped] = selfMapped,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    new SubmeshSeparationPlan(
                        1, 1,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 4, 0);
            var candidates = new[]
            {
                new PreparedSlotSeparation(
                    plan.Submeshes[0], convertingMapping, false, false),
                new PreparedSlotSeparation(
                    plan.Submeshes[1], selfMapping, false, false),
            };
            var evidence = new CapturedAnimationEvidence(
                new MaterialEvidenceRequest(
                    false, false,
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<string>(),
                    Array.Empty<TexturePropertyEvidenceRequest>()),
                Array.Empty<CapturedClipEvidence>(),
                Array.Empty<Alrauna.Amuse.Editor.Semantics
                    .CapturedAlphaMaterial>(),
                new[] { 0 },
                false);
            const string rendererPath = "Avatar/CensusCandidateRenderer";
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                rendererPath,
                plan,
                evidence,
                candidates,
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var state = new AmusePlatformFinishState();
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            state.Separation = separation;
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    // Slot 1 was refused by preparation: only slot 0
                    // survives. Its row stays Untouchable with the full
                    // proven count, which is the census's input.
                    new List<PreparedSlotSeparation>
                    {
                        candidates[0],
                    },
                };
            var finalization = new AlphaSeparationFinalization(new[]
            {
                new AlphaSeparationRendererWrite(
                    renderer,
                    null,
                    new[] { clone, selfMapped },
                    Array.Empty<AlphaSeparationCurveEdit>()),
            });
            AlphaSeparationApply.ApplyFinalization(finalization, state);
            state.AppliedFinalization = finalization;

            var scope = new TestTransientScope("Assets/AmuseTests_Census");
            var avatarKey = "";
            try
            {
                scope.EnsureTempFolder();
                var root = scope.CreateSavedSceneRoot("AMUSE census avatar");
                scope.SaveOwnedScene();
                var context = new BuildContext(root, null);
                avatarKey = PlayModeBuildStore.ComputeAvatarKey(root.transform);

                var errors = ErrorReport.CaptureErrors(() =>
                    AlphaSeparationApply.CaptureAndSavePlayModeBuildRecord(
                        context, state));

                var census = errors.Where(error => error.TheError != null &&
                    error.TheError.ToMessage().Contains(
                        "material slots with")).ToList();
                Assert.That(census, Has.Count.EqualTo(1),
                    "the capture reports one untouchable census entry");
                Assert.That(
                    census.Single().TheError.ToMessage(),
                    Does.Contain("kept 1 material slots with 2 triangles"),
                    "the census counts the unapplied candidate row");
            }
            finally
            {
                if (avatarKey != "") PlayModeBuildStore.Clear(avatarKey);
                scope.TearDown();
            }
        }

        /// <summary>
        /// A write whose every observable fact equals the live state is a
        /// no-op: the material array holds the live material itself, the
        /// mesh is null and no curve edit exists. Assigning it back counts
        /// proven triangles as moved without moving anything, which is the
        /// report defect the 2026-11-03 bimodality closure identified in
        /// the scratch repro: the movable session's write carried the live
        /// clone back to itself. The apply skips such a write entirely, so
        /// the row reads kept in every session.
        /// </summary>
        [Test]
        public void ApplyFinalizationSkipsANoOpWrite()
        {
            var liveClone = Track(PoiyomiFixtureTestBase
                .CreateVerifiedOpaqueMaterial());
            liveClone.name = "PlainClone";
            var rendererObj = Track(new GameObject(
                "AMUSE no-op write renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { liveClone };

            var identityMapping = new Dictionary<Material, Material>
            {
                [liveClone] = liveClone,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 2, 0);
            var candidate = new PreparedSlotSeparation(
                plan.Submeshes[0], identityMapping, false, false);
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                "Avatar/NoOpWriteRenderer",
                plan,
                new CapturedAnimationEvidence(
                    new MaterialEvidenceRequest(
                        false, false,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<TexturePropertyEvidenceRequest>()),
                    Array.Empty<CapturedClipEvidence>(),
                    Array.Empty<Alrauna.Amuse.Editor.Semantics
                        .CapturedAlphaMaterial>(),
                    new[] { 0 },
                    false),
                new[] { candidate },
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            var state = new AmusePlatformFinishState();
            state.Separation = separation;
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    new List<PreparedSlotSeparation> { candidate },
                };

            var write = new AlphaSeparationRendererWrite(
                renderer,
                null,
                new[] { liveClone },
                Array.Empty<AlphaSeparationCurveEdit>());
            var finalization = new AlphaSeparationFinalization(
                new[] { write });

            AlphaSeparationApply.ApplyFinalization(finalization, state);

            Assert.That(
                state.AppliedOpaqueTriangleCount,
                Is.EqualTo(0),
                "a no-op write moves nothing, so it counts nothing");
            Assert.That(
                state.AppliedChangedMaterialSlots.Contains((renderer, 0)),
                Is.False,
                "a no-op write marks no slot changed, so the row " +
                "reads kept");
        }

        /// <summary>
        /// A slot that preparation refused stays out of the applied
        /// opaque triangle count even when its live material is one of
        /// the window's clones. The count follows the surviving plan,
        /// so refused candidates can never inflate the moved total.
        /// Regression guard for the 2026-11-01 adversarial review's
        /// refused-slot overcount finding.
        /// </summary>
        [Test]
        public void ApplyFinalizationExcludesRefusedSlotsFromTheMovedCount()
        {
            var live = Track(PoiyomiFixtureTestBase
                .CreateVerifiedOpaqueMaterial());
            live.name = "WindowClone";
            var rendererObj = Track(new GameObject(
                "AMUSE refused slot renderer"));
            var renderer = rendererObj.AddComponent<SkinnedMeshRenderer>();
            var mesh = Track(AlphaSeparationTestLifecycle.SingleTriangleMesh());
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { live };

            var identityMapping = new Dictionary<Material, Material>
            {
                [live] = live,
            };
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0,
                        new[] { 0, 1 }, Array.Empty<int>(),
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                },
                true, false, 2, 0);
            var candidate = new PreparedSlotSeparation(
                plan.Submeshes[0], identityMapping, false, false);
            var prepared = new PreparedRendererSeparation(
                new UnityRendererMutationTarget(renderer, mesh, 1),
                "Avatar/RefusedSlotRenderer",
                plan,
                new CapturedAnimationEvidence(
                    new MaterialEvidenceRequest(
                        false, false,
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<string>(),
                        Array.Empty<TexturePropertyEvidenceRequest>()),
                    Array.Empty<CapturedClipEvidence>(),
                    Array.Empty<Alrauna.Amuse.Editor.Semantics
                        .CapturedAlphaMaterial>(),
                    new[] { 0 },
                    false),
                new[] { candidate },
                Array.Empty<BlockStateEntry>(),
                Array.Empty<int>());
            var separation = new PreparedAlphaSeparation();
            separation.Add(prepared);
            var state = new AmusePlatformFinishState();
            state.Separation = separation;
            // The candidate was refused: the surviving list is empty.
            state.SeparationSurvivingCandidates =
                new List<List<PreparedSlotSeparation>>
                {
                    new List<PreparedSlotSeparation>(),
                };

            var write = new AlphaSeparationRendererWrite(
                renderer,
                null,
                new[] { live },
                Array.Empty<AlphaSeparationCurveEdit>());
            var finalization = new AlphaSeparationFinalization(
                new[] { write });

            AlphaSeparationApply.ApplyFinalization(finalization, state);

            Assert.That(
                state.AppliedOpaqueTriangleCount,
                Is.EqualTo(0),
                "a refused slot never enters the moved count");
            Assert.That(
                state.AppliedChangedMaterialSlots.Contains((renderer, 0)),
                Is.False,
                "a refused slot never enters the changed set");
        }
    }
}
