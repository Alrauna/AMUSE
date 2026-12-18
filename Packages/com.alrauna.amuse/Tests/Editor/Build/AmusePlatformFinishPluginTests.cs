using Alrauna.Amuse.Tests.Editor.Shared;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Tests.Editor.Semantics.LilToon;
using Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.fluent;
using nadena.dev.ndmf.platform;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Tests.Editor.Build.AmusePlatformFinishPluginTests.ZzzAnonymousOptimizingProducerPlugin))]
[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Tests.Editor.Build.AmusePlatformFinishPluginTests.AfterAmusePlatformFinishObserverPlugin))]
[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Tests.Editor.Build.AmusePlatformFinishPluginTests.BarrierUnderActiveExtensionProbePlugin))]
[assembly: ExportsPlugin(typeof(Alrauna.Amuse.Tests.Editor.Build.AmusePlatformFinishPluginTests.PlatformFinishTestPlugin))]

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The platform finish pass: lifecycle, consent, renderer analysis,
    /// and the unlock window on the production entry.
    /// </summary>
    /// <remarks>
    /// The one stand-in locked pair row stays by design (2026-11-10). It
    /// proves unlock window mechanics, not the identity of the original.
    /// That row sets
    /// <see cref="TransientUnlockTestKnobs.OriginalAttestation"/> to an
    /// explicit always-true stub and passes the knob to the pass. The rows
    /// that pin production attestation refusals keep the production
    /// attestation. The gated real-lock tests prove identity.
    /// </remarks>
    public sealed class AmusePlatformFinishPluginTests
    {
        private AnisotropicFilteringPin _filteringPin;

        [SetUp]
        public void PinPerTextureAnisotropicFiltering()
        {
            TransientUnlockTestKnobs.Reset();
            _filteringPin = new AnisotropicFilteringPin();
        }

        [TearDown]
        public void RestoreAnisotropicFiltering()
        {
            TransientUnlockTestKnobs.Reset();
            _filteringPin.Dispose();

            // The locked source fixture folder must not outlive the
            // suite. The next suite setup deletes it too, but this
            // class owns the folder shape that its tests write.
            LockedSourceFixture.DeleteFolder();
        }

        [Test]
        public void TheMergePassRunsLastInPlatformFinish()
        {
            var names = ResolvedPlatformFinishPassNames();

            Assert.That(names, Has.Count.GreaterThanOrEqualTo(2),
                "fixture precondition: the resolver must list the" +
                " AMUSE passes");
            Assert.That(names[names.Count - 2],
                Is.EqualTo(AtlasPass.PassName));
            Assert.That(names[names.Count - 1],
                Is.EqualTo(MergePass.PassName),
                "the merge pass must be the last AMUSE pass, after the" +
                " atlas pass");
        }

        /// <summary>
        /// The display names of the AMUSE plugin's PlatformFinish
        /// passes, in the order the NDMF resolver orders them. The
        /// resolver is internal to NDMF, so the test reaches it by
        /// reflection and resolves the production AMUSE plugin alone.
        /// The resolver needs a platform. The test gives it a dedicated
        /// platform, because a test platform must never claim the
        /// VRChat avatar name (<see cref="PlatformProviderAuditTests"/>),
        /// and the real VRChat platform needs the VRChat SDK. The
        /// production plugin runs on the VRChat avatar platform only,
        /// so on the dedicated platform the resolver keeps each AMUSE
        /// pass in its resolved slot as a stub whose display name is
        /// the original one behind an "Incompatible: " prefix. NDMF
        /// orders the passes before it replaces the incompatible ones,
        /// so the stub order is the production order.
        /// </summary>
        private static List<string> ResolvedPlatformFinishPassNames()
        {
            const string incompatiblePrefix = "Incompatible: ";
            var ndmf = typeof(BuildContext).Assembly;
            var resolverType = ndmf.GetType(
                "nadena.dev.ndmf.PluginResolver", throwOnError: true);
            var resolver = System.Activator.CreateInstance(
                resolverType,
                BindingFlags.Instance | BindingFlags.Public |
                    BindingFlags.NonPublic,
                null,
                new object[]
                {
                    new[] { typeof(AmusePlatformFinishPlugin) },
                    PassOrderTestPlatform.Instance,
                    false,
                },
                null);
            var phases = (System.Collections.IEnumerable)resolverType
                .GetProperty(
                    "Passes",
                    BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(resolver);

            var names = new List<string>();
            foreach (var entry in phases)
            {
                var tuple = (System.Runtime.CompilerServices.ITuple)entry;
                if (!Equals(tuple[0], BuildPhase.PlatformFinish))
                {
                    continue;
                }

                foreach (var pass in (System.Collections.IEnumerable)tuple[1])
                {
                    var description = (string)pass.GetType()
                        .GetProperty(
                            "Description",
                            BindingFlags.Instance |
                                BindingFlags.NonPublic)
                        .GetValue(pass);
                    if (description.StartsWith(incompatiblePrefix))
                    {
                        description = description.Substring(
                            incompatiblePrefix.Length);
                    }

                    if (description.StartsWith("AMUSE "))
                    {
                        names.Add(description);
                    }
                }
            }

            return names;
        }

        private sealed class PassOrderTestPlatform : INDMFPlatformProvider
        {
            internal static readonly PassOrderTestPlatform Instance =
                new PassOrderTestPlatform();

            public string QualifiedName =>
                "com.alrauna.amuse.tests.pass-order";

            public string DisplayName => "AMUSE pass order test";
        }

        [Test]
        public void PlatformFinishBarrierRunsAfterAnonymousOptimizingProducer()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE NDMF phase fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);

                Assert.That(context.GetState<ProducerProbe>().Produced, Is.True);
                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True);
                Assert.That(amuse.Lifecycle, Is.Not.Null);
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
                Assert.That(amuse.HasAtlasExecuted, Is.True,
                    "the atlas pass must run inside the platform finish" +
                    " phase");
                Assert.That(context.GetState<ObserverProbe>().SawProducerAndAmuse, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void InjectedExactLifecycleAnalyzesAnonymousOptimizingOutput()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE produced-state fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            var sourceMesh = new Mesh();
            sourceMesh.vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
            };
            sourceMesh.SetIndices(new[] { 0, 1 }, MeshTopology.Lines, 0);
            renderer.sharedMesh = sourceMesh;
            var sourceMaterial = new Material(Shader.Find("Unlit/Color"));
            renderer.sharedMaterials = new[] { sourceMaterial };
            BuildContext context = null;

            try
            {
                context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                Assert.That(context.GetState<ProducerProbe>().Produced, Is.True);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.Lifecycle.MayUsePositiveMutation, Is.True);
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1));
            }
            finally
            {
                if (context != null)
                {
                    var probe = context.GetState<ProducerProbe>();
                    Object.DestroyImmediate(probe.ProducedMesh);
                    Object.DestroyImmediate(probe.ProducedMaterial);
                }

                Object.DestroyImmediate(root);
                Object.DestroyImmediate(sourceMesh);
                Object.DestroyImmediate(sourceMaterial);
            }
        }

        [Test]
        public void ExactLifecyclePermitCountsAnUnsupportedRendererAsRefused()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE semantic refusal fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UnsupportedLifecycleDoesNotInspectAnyRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE lifecycle refusal fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(unityVersion: "2022.3.21f1"));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.Lifecycle.MayUsePositiveMutation, Is.False);
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MissingComponentMeansThePipelineNeverObservesRenderers()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unopted avatar fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);

                // No retained bindings here on purpose: an unopted avatar
                // returns before the bindings invariant can apply, because
                // it does no work at all.
                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True);
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                    "an avatar without the opt-in component must observe " +
                    "no renderer");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "an unopted avatar must stay silent, not refuse");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ComponentOnChildDoesNotActivateThePipeline()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE child-opted avatar fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var child = new GameObject("opt-in child");
            child.transform.SetParent(root.transform);
            child.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(child);
            root.AddComponent<LineRenderer>();

            try
            {
                Assert.That(
                    root.GetComponent<
                        Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>(),
                    Is.Null,
                    "fixture precondition: the root carries no component");

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                    "a component on a child must not activate the pipeline");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "a child component must not turn the loop into refusals");
            }
            finally
            {
                Object.DestroyImmediate(child);
                Object.DestroyImmediate(root);
            }
        }


        private static IEnumerable<TestCaseData> GateSwitchRows()
        {
            yield return new TestCaseData(
                "_amuseDisabled", true, null, "a disabled component",
                false)
                .SetName("DisabledComponentDoesNotActivateThePipeline");
            // The row switches atlasing off explicitly, so it holds
            // under either default. The row contract is that both
            // switches off keep the whole pipeline idle.
            yield return new TestCaseData(
                "_alphaSeparatorEnabled", false, "_atlasingEnabled",
                "a switched-off alpha separator with atlasing off",
                true)
                .SetName(
                    "AlphaSeparatorAndAtlasingOffDoNotActivateThePipeline");
        }

        [TestCaseSource(nameof(GateSwitchRows))]
        public void SwitchedGateKeepsThePipelineIdle(
            string propertyName, bool flippedValue,
            string secondPropertyName, string subject,
            bool expectRendererLoopStop)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE gated-switch fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var serialized = new UnityEditor.SerializedObject(component);
                var switchProperty = serialized.FindProperty(propertyName);
                Assert.That(switchProperty, Is.Not.Null,
                    "AmuseAvatarOptimizer." + propertyName + " field pin");
                switchProperty.boolValue = flippedValue;
                if (secondPropertyName != null)
                {
                    var secondSwitch =
                        serialized.FindProperty(secondPropertyName);
                    Assert.That(secondSwitch, Is.Not.Null,
                        "AmuseAvatarOptimizer." + secondPropertyName +
                        " field pin");
                    secondSwitch.boolValue = false;
                }

                serialized.ApplyModifiedProperties();

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                    subject + " must not activate the pipeline");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    subject + " must not turn the loop into refusals");
                if (expectRendererLoopStop)
                {
                    Assert.That(amuse.ReachedRendererAnalysis, Is.False,
                        subject + " must stop before the renderer loop");
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DeclinedConsentStopsThePipelineWithoutAnalysis()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE consent declined fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(unityVersion: "2022.3.23f1"),
                    subjects => false);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                    "a declined consent must analyze nothing");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DeclinedConsentReportsTheDeclinedEntryExactlyOnce()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE consent declined report fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                IReadOnlyList<string> offeredSubjects = null;
                var reports = ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(unityVersion: "2022.3.23f1"),
                        subjects =>
                        {
                            offeredSubjects = subjects;
                            return false;
                        }));

                var declinedEntries = 0;
                var subjectEntries = new List<string>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple)
                    {
                        if (simple.TitleKey == "amuse.consent.Declined")
                        {
                            declinedEntries++;
                        }
                        else if (simple.TitleKey ==
                                 "amuse.consent.Subject")
                        {
                            subjectEntries.Add(
                                entry.TheError.ToMessage());
                        }
                    }
                }

                Assert.That(declinedEntries, Is.EqualTo(1),
                    "one consent decline is one console entry, never two");

                // Characterization: the per-subject entries already
                // exist. The decline report carries one
                // amuse.consent.Subject entry per offered subject, and
                // each entry's text names that subject, so the reader
                // can tell which versions the decline covered.
                Assert.That(
                    offeredSubjects, Is.Not.Null,
                    "the declined build must have been offered subjects");
                Assert.That(
                    subjectEntries,
                    Has.Count.EqualTo(offeredSubjects.Count),
                    "one amuse.consent.Subject entry per offered subject");
                foreach (var subject in offeredSubjects)
                {
                    Assert.That(
                        subjectEntries.Any(entryText =>
                            entryText.Contains(subject)),
                        Is.True,
                        "each subject's text must ride its own entry: "
                        + subject);
                }
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void GrantedConsentLetsThePipelineRun()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE consent granted fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(unityVersion: "2022.3.23f1"),
                    subjects => true);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1),
                    "granted consent reaches the renderer loop, where the " +
                    "unfamilyed LineRenderer refuses semantically");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Decision V8 behavioral pin: a granted consent is never stored,
        /// so the very next build must ask again. Two back-to-back builds
        /// share one recording granting presenter; a consent memory
        /// anywhere under the gate would answer the second build without
        /// calling the presenter and collapse the ask count to one. Each
        /// ask must also carry the subject, so a memory keyed to a bare
        /// yes with no subject list cannot slip through.
        /// </summary>
        [Test]
        public void GrantedConsentIsNeverStored_TheNextBuildAsksAgain()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var asks = new List<IReadOnlyList<string>>();
            bool GrantAndRecord(IReadOnlyList<string> subjects)
            {
                asks.Add(subjects);
                return true;
            }

            RunGrantedConsentBuild(
                GrantAndRecord, "AMUSE consent re-ask first fixture");
            RunGrantedConsentBuild(
                GrantAndRecord, "AMUSE consent re-ask second fixture");

            Assert.That(asks, Has.Count.EqualTo(2),
                "a granted consent must never be remembered: the second " +
                "build must ask again (decision V8)");
            Assert.That(asks[0], Is.Not.Empty,
                "the first build must have carried a consent subject");
            foreach (var subject in asks[0])
            {
                Assert.That(asks[1], Does.Contain(subject),
                    "the second ask must carry the same subject: "
                    + subject);
            }
        }

        /// <summary>
        /// One granted-run build on the public Execute path, shaped like
        /// GrantedConsentLetsThePipelineRun, with the caller's presenter.
        /// </summary>
        private static void RunGrantedConsentBuild(
            VersionConsentPresenter consentPresenter, string fixtureName)
        {
            var root = new GameObject(fixtureName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(unityVersion: "2022.3.23f1"),
                    consentPresenter);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A build target with no proof policy must name the fact before
        /// analysis runs. Arming the test-only target override keeps the
        /// editor's own build target untouched while the barrier runs on
        /// StandaloneLinux64, a target no admission table carries. The
        /// run records the unsupported-target entry exactly once and
        /// holds the conservative fallback: no admitted policy, so the
        /// run records no positive-mutation outcome.
        /// </summary>
        [Test]
        public void UnsupportedBuildTarget_ReportsTheUnsupportedSamplingGate()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE unsupported target disclosure fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            var original = AmusePlatformFinishPlugin.ActiveBuildTargetForTests;
            AmusePlatformFinishPlugin.ActiveBuildTargetForTests =
                () => BuildTarget.StandaloneLinux64;
            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(unityVersion: "2022.3.23f1"),
                        subjects => true));

                var unsupportedEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey ==
                            "amuse.sampling.UnsupportedBuildTarget")
                    {
                        unsupportedEntries++;
                    }
                }

                Assert.That(unsupportedEntries, Is.EqualTo(1),
                    "an unsupported build target is one named console " +
                    "entry before analysis, never two and never silent");

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.SamplingTarget,
                    Is.EqualTo(BuildTarget.StandaloneLinux64));
                Assert.That(amuse.HasSamplingPolicy, Is.False,
                    "a target with no proof policy admits no sampling " +
                    "policy, so the run records no positive-mutation " +
                    "outcome");
                Assert.That(amuse.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.ConservativeMobile),
                    "the refused selection keeps the conservative " +
                    "mobile value");
            }
            finally
            {
                AmusePlatformFinishPlugin.ActiveBuildTargetForTests = original;
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 3: an implementation that grants by material reference
        // instead of shader name must fail the distinct-materials-same-shader
        // case: two materials, one shader, one grant covers both. ---

        /// <summary>
        /// The granted swap-only name admits the swap-only material through
        /// the transferred capture. Two assigned materials share one
        /// unverified shader, so one shader-name grant covers both
        /// instances; a second shader exists only inside the swap curve,
        /// so only the widened pre-scan can offer and grant it. The unmoved
        /// gates stay: every refusal remains per slot.
        /// </summary>
        // Kept stand-in on 2026-11-10: the consent rows pin grant and refusal
        // mechanics over unverified vendor-named sources. A real attested
        // material raises no consent subject, so the name-mimic stand-in is
        // the exact-control the subject needs.
        [Test]
        public void AGrantedSwapOnlyShaderNameAdmitsTheSwapMaterialThroughTheTransferredCapture()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var shaderScope = new TestTransientScope(
                SwapConsentShaderFolder);
            shaderScope.EnsureTempFolder();
            var cutoutShader = WriteSwapConsentStandIn(
                "granted-swap-cutout.shader",
                LilToonSourceAttestation.CutoutShaderName,
                LilToonStandInProperties());
            var transparentShader = WriteSwapConsentStandIn(
                "granted-swap-transparent.shader",
                LilToonSourceAttestation.TransparentShaderName,
                LilToonStandInProperties());
            var assignedFirst = new Material(cutoutShader);
            var assignedSecond = new Material(cutoutShader);
            var swapOnly = new Material(transparentShader);
            var mesh = TwoSubmeshTriangleMesh();
            var root = new GameObject("AMUSE granted swap consent fixture");
            var clip = new AnimationClip { name = "granted swap clip" };
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(
                    "",
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"),
                new[]
                {
                    new ObjectReferenceKeyframe
                    {
                        time = 0f,
                        value = swapOnly,
                    },
                });
            var consentSubjects = new List<string>();

            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials =
                    new[] { assignedFirst, assignedSecond };

                var context = AvatarProcessor.ProcessAvatar(
                    root, ConsentTestGenericPlatform.Instance);
                var state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings =
                    GenericPlatformAnimatorBindings.Instance;
                state.StructuralGraph = StoredGraphWithSwapClip(clip);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    subjects =>
                    {
                        consentSubjects.AddRange(subjects);
                        return true;
                    });

                var after = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    consentSubjects,
                    Has.Count.EqualTo(2),
                    "one subject per distinct unverified shader: the " +
                    "assigned shader and the swap-only shader");
                Assert.That(
                    consentSubjects.Any(subject => subject.Contains(
                        LilToonSourceAttestation
                            .CutoutShaderName)),
                    Is.True,
                    "the assigned shader's subject must be offered");
                Assert.That(
                    consentSubjects.Any(subject => subject.Contains(
                        LilToonSourceAttestation
                            .TransparentShaderName)),
                    Is.True,
                    "the swap-only shader's subject must be offered");
                Assert.That(
                    after.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    after.SemanticallyRefusedRendererCount,
                    Is.Zero,
                    "the granted build must not refuse the renderer");
                Assert.That(
                    after.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.Zero,
                    "both assigned instances share one granted shader " +
                    "name, and the swap-only material rides the same " +
                    "grant, so no slot may refuse");
                Assert.That(after.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(
                    after.OpaqueCandidateTriangleCount,
                    Is.EqualTo(2),
                    "exactly the two assigned triangles may be opaque " +
                    "candidates: fewer means a slot still refused, and " +
                    "more means the swap-only material was treated as a " +
                    "proven slot");
            }
            finally
            {
                shaderScope.TearDown();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(assignedFirst);
                Object.DestroyImmediate(assignedSecond);
                Object.DestroyImmediate(swapOnly);
                Object.DestroyImmediate(clip);
            }
        }

        /// <summary>
        /// The declined path: with the presenter declining, nothing is
        /// granted. The build itself stops as a declined no-op, and the
        /// Part A contract shows what the ungranted swap-only material
        /// would do in any build that reaches capture: it fails
        /// attestation and reports its own ordinal, never a batch-wide
        /// silence.
        /// </summary>
        // Kept stand-in on 2026-11-10: the consent rows pin grant and refusal
        // mechanics over unverified vendor-named sources. A real attested
        // material raises no consent subject, so the name-mimic stand-in is
        // the exact-control the subject needs.
        [Test]
        public void ADeclinedBuildGrantsNothingAndTheSwapOnlyMaterialRefusesWithTheNamedCause()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var shaderScope = new TestTransientScope(
                SwapConsentShaderFolder);
            shaderScope.EnsureTempFolder();
            var cutoutShader = WriteSwapConsentStandIn(
                "declined-swap-cutout.shader",
                LilToonSourceAttestation.CutoutShaderName,
                LilToonStandInProperties());
            var transparentShader = WriteSwapConsentStandIn(
                "declined-swap-transparent.shader",
                LilToonSourceAttestation.TransparentShaderName,
                LilToonStandInProperties());
            var assignedMaterial = new Material(cutoutShader);
            var swapOnly = new Material(transparentShader);
            var mesh = TwoSubmeshTriangleMesh();
            var root = new GameObject("AMUSE declined swap consent fixture");
            var clip = new AnimationClip { name = "declined swap clip" };
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(
                    "",
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"),
                new[]
                {
                    new ObjectReferenceKeyframe
                    {
                        time = 0f,
                        value = swapOnly,
                    },
                });

            try
            {
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(root);
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { assignedMaterial };

                var context = AvatarProcessor.ProcessAvatar(
                    root, ConsentTestGenericPlatform.Instance);
                var state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings =
                    GenericPlatformAnimatorBindings.Instance;
                state.StructuralGraph = StoredGraphWithSwapClip(clip);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    subjects => false);

                var after = context.GetState<AmusePlatformFinishState>();
                Assert.That(after.AnalyzedRendererCount, Is.Zero);
                Assert.That(
                    context.GetState<TransientUnlockWindowState>()
                        .ConsentGranted,
                    Is.False,
                    "a declined build grants nothing, including the " +
                    "unlock window");

                // The ungranted swap-only material's own contract level
                // refusal, per Part A: the transferred capturer reports
                // the failing ordinal instead of failing the batch or
                // staying silent.
                var success = UnityMaterialSemantics
                    .TryCaptureClosedAlphaMaterialsTransferred(
                        new[] { swapOnly },
                        new[]
                        {
                            CapturedAlphaMaterialFamily.LilToonTransparent,
                        },
                        LilToonTransparentMaterialSemantics.AlphaEvidenceRequest,
                        AlphaPolicyBounds.Inert,
                        System.Array.Empty<string>(),
                        out var outcome,
                        null);

                Assert.That(success, Is.True,
                    "the capturer survives an ungranted member");
                Assert.That(
                    outcome.UnattestedOrdinals,
                    Is.EqualTo(new[] { 0 }),
                    "the ungranted swap-only material refuses with its " +
                    "own named ordinal");
            }
            finally
            {
                shaderScope.TearDown();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(assignedMaterial);
                Object.DestroyImmediate(swapOnly);
                Object.DestroyImmediate(clip);
            }
        }

        // Kept stand-in on 2026-11-10: the legacy 9.0 name is a refusal shape
        // no installed shader asset carries. The stand-in pins the zero-subject
        // consent answer for an unverified Poiyomi source.
        [Test]
        public void PoiyomiMaterials_NeverProduceTransferConsentSubjects()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var shaderScope = new TestTransientScope(
                SwapConsentShaderFolder);
            shaderScope.EnsureTempFolder();
            var legacyShader = WriteSwapConsentStandIn(
                "swap-unsupported-poi.shader",
                ".poiyomi/Old Versions/9.0/Poiyomi Toon",
                PoiyomiStandInProperties());
            var assigned = new Material(legacyShader);
            var mesh = AlphaSeparationTestLifecycle.SingleTriangleMesh();
            var root = new GameObject("AMUSE unverified poi consent fixture");
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { assigned };

            try
            {
                var consent = UnityMaterialSemantics.CollectTransferConsent(
                    new[] { assigned });

                Assert.That(consent.Subjects.Count, Is.EqualTo(0));
                Assert.That(consent.GrantedShaderNames.Count, Is.EqualTo(0));
            }
            finally
            {
                shaderScope.TearDown();
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(mesh);
                UnityEngine.Object.DestroyImmediate(assigned);
            }
        }

        private const string SwapConsentShaderFolder =
            "Assets/AmuseTests_SwapConsent";

        private static Shader WriteSwapConsentStandIn(
            string fileName,
            string shaderName,
            string properties)
        {
            return TestShaderWriter.WriteStandInShader(
                SwapConsentShaderFolder + "/" + fileName,
                shaderName,
                properties);
        }

        private static Mesh TwoSubmeshTriangleMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(2f, 0f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(2f, 1f, 0f),
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            return mesh;
        }

        private static CommittedControllerGraphResult StoredGraphWithSwapClip(
            AnimationClip clip)
        {
            return new CommittedControllerGraphResult(
                AvatarAnimationRefusal.None,
                new[]
                {
                    new CommittedLayer(
                        "swap-consent",
                        0,
                        AnimatorLayerBlendingMode.Override,
                        new[] { clip },
                        System.Array.Empty<StateMachineBehaviour>(),
                        false),
                });
        }

        private sealed class ConsentTestGenericPlatform : INDMFPlatformProvider
        {
            internal static readonly ConsentTestGenericPlatform Instance =
                new ConsentTestGenericPlatform();

            public string QualifiedName =>
                "com.alrauna.amuse.tests.swap-consent-generic";
            public string DisplayName => "AMUSE swap consent test generic";
        }

        /// <summary>
        /// The Poiyomi stand-in property block: the scalars the plain alpha
        /// request and the verified interpretation read, at the wholly
        /// opaque corpus state.
        /// </summary>
        private static string PoiyomiStandInProperties()
        {
            return @"
        shader_master_label (""Master"", Float) = 0
        _ShaderOptimizerEnabled (""Locked"", Float) = 0
        _MainTex (""Main"", 2D) = ""white"" {}
        _Color (""Color"", Color) = (1,1,1,1)
        _BumpMap (""Bump"", 2D) = ""bump"" {}
        _EmissionMap (""Emission"", 2D) = ""white"" {}
        _EnableEmission (""Emission 0"", Float) = 0
        _EnableEmission1 (""Emission 1"", Float) = 0
        _EnableEmission2 (""Emission 2"", Float) = 0
        _EnableEmission3 (""Emission 3"", Float) = 0
        _BlendOp (""Blend Op"", Int) = 0
        _SrcBlend (""Src Blend"", Float) = 1
        _DstBlend (""Dst Blend"", Float) = 0
        _BlendOpAlpha (""Alpha Blend Op"", Int) = 4
        _SrcBlendAlpha (""Alpha Src"", Float) = 1
        _DstBlendAlpha (""Alpha Dst"", Float) = 10
        _SrcBlend2 (""Src Blend 2"", Float) = 1
        _DstBlend2 (""Dst Blend 2"", Float) = 0
        _BlendOp2 (""Blend Op 2"", Int) = 0
        _BlendOpAlpha2 (""Alpha Blend Op 2"", Int) = 4
        _AlphaForceOpaque (""Force Opaque"", Float) = 1
        _MainIgnoreTexAlpha (""Ignore Alpha"", Float) = 0
        _AlphaToCoverage (""Coverage"", Float) = 0
        _AlphaSharpenedA2C (""Sharpened"", Float) = 0
        _AlphaDithering (""Dither"", Float) = 0
        _EnableDissolve (""Dissolve"", Float) = 0
        _EnableUDIMDiscardOptions (""UDIM"", Float) = 0
        _AlphaMod (""Alpha Mod"", Float) = 0
        _MainAlphaMaskMode (""Mask Mode"", Float) = 0
        _AlphaDistanceFade (""Distance"", Float) = 0
        _AlphaFresnel (""Fresnel"", Float) = 0
        _AlphaAngular (""Angular"", Float) = 0
        _AlphaAudioLinkEnabled (""Audio Alpha"", Float) = 0
        _EnableAudioLink (""Audio"", Float) = 0
        _AlphaGlobalMask (""Global Mask"", Float) = 0
        _AlphaPremultiply (""Premultiply"", Float) = 0
        _BSSEnabled (""Beat Saber"", Float) = 0
        _BackFaceEnabled (""Backface"", Float) = 0
        _RGBMaskEnabled (""RGB Mask"", Float) = 0
        _DecalEnabled (""Decal 0"", Float) = 0
        _DecalEnabled1 (""Decal 1"", Float) = 0
        _DecalEnabled2 (""Decal 2"", Float) = 0
        _DecalEnabled3 (""Decal 3"", Float) = 0
        _EnableFlipbook (""Flipbook"", Float) = 0
        _EnableRimLighting (""Rim"", Float) = 0
        _EnableRim2Lighting (""Rim 2"", Float) = 0
        _EnableDepthRimLighting (""Depth Rim"", Float) = 0
        _EnableEnvironmentalRim (""Env Rim"", Float) = 0
        _VideoEffectsEnable (""Video"", Float) = 0
        _EnableTouchGlow (""Touch"", Float) = 0
        _MatcapAlphaOverride (""MatcapAlphaOverride"", Float) = 0
        _MatcapApplyToAlphaEnabled (""MatcapApplyToAlphaEnabled"", Float) = 0
        _Matcap2AlphaOverride (""Matcap2AlphaOverride"", Float) = 0
        _Matcap2ApplyToAlphaEnabled (""Matcap2ApplyToAlphaEnabled"", Float) = 0
        _Matcap3AlphaOverride (""Matcap3AlphaOverride"", Float) = 0
        _Matcap3ApplyToAlphaEnabled (""Matcap3ApplyToAlphaEnabled"", Float) = 0
        _Matcap4AlphaOverride (""Matcap4AlphaOverride"", Float) = 0
        _Matcap4ApplyToAlphaEnabled (""Matcap4ApplyToAlphaEnabled"", Float) = 0
        _TruchetOverrideAlpha (""TruchetOverrideAlpha"", Float) = 0
        _VoronoiAffectsMaterialAlpha (""VoronoiAffectsMaterialAlpha"", Float) = 0
        _MainVertexColoringEnabled (""Vertex"", Float) = 0
        _MainTexUV (""UV"", Float) = 0
        _MainTexPan (""Pan"", Vector) = (0,0,0,0)
        _MainPixelMode (""Pixel"", Float) = 0
        _MainTexStochastic (""Stochastic"", Float) = 0";
        }

        /// <summary>
        /// A stand-in property block declaring every property needed by
        /// lilToon cutout and transparent alpha interpretation.
        /// </summary>
        private static string LilToonStandInProperties()
        {
            return @"
        [HideInInspector] _lilToonVersion (""Version"", Int) = 45
        _Invisible (""Invisible"", Int) = 0
        _UDIMDiscardCompile (""UDIMDiscardCompile"", Int) = 0
        _UDIMDiscardMode (""UDIMDiscardMode"", Int) = 0
        _ShiftBackfaceUV (""ShiftBackfaceUV"", Int) = 0
        _UseParallax (""UseParallax"", Int) = 0
        _UseMain2ndTex (""UseMain2ndTex"", Int) = 0
        _UseMain3rdTex (""UseMain3rdTex"", Int) = 0
        _AlphaMaskMode (""AlphaMaskMode"", Int) = 0
        _UseDither (""UseDither"", Int) = 0
        _IDMask1 (""IDMask1"", Int) = 0
        _IDMask2 (""IDMask2"", Int) = 0
        _IDMask3 (""IDMask3"", Int) = 0
        _IDMask4 (""IDMask4"", Int) = 0
        _IDMask5 (""IDMask5"", Int) = 0
        _IDMask6 (""IDMask6"", Int) = 0
        _IDMask7 (""IDMask7"", Int) = 0
        _IDMask8 (""IDMask8"", Int) = 0
        _IDMaskControlsDissolve (""IDMaskControlsDissolve"", Int) = 0
        _Cutoff (""Cutoff"", Range(0,1)) = 0.5
        _SubpassCutoff (""SubpassCutoff"", Range(0,1)) = 0.5
        _AlphaBoostFA (""AlphaBoostFA"", Float) = 10
        _Color (""Color"", Color) = (1,1,1,1)
        _MainTex (""Texture"", 2D) = ""white"" {}
        _DissolveParams (""DissolveParams"", Vector) = (0,0,0.5,0.1)
        _MainTex_ScrollRotate (""ScrollRotate"", Vector) = (0,0,0,0)
        _DistanceFade (""DistanceFade"", Vector) = (0.1,0.01,0,0)
        _SrcBlend (""SrcBlend"", Float) = 1
        _DstBlend (""DstBlend"", Float) = 0
        _AlphaToMask (""AlphaToMask"", Float) = 0
        _ZWrite (""ZWrite"", Float) = 1
        _ZTest (""ZTest"", Float) = 4
        _OffsetFactor (""OffsetFactor"", Float) = 0
        _OffsetUnits (""OffsetUnits"", Float) = 0
        _ColorMask (""ColorMask"", Float) = 15
        _SrcBlendAlpha (""SrcBlendAlpha"", Float) = 1
        _DstBlendAlpha (""DstBlendAlpha"", Float) = 10
        _BlendOp (""BlendOp"", Float) = 0
        _BlendOpAlpha (""BlendOpAlpha"", Float) = 0
        _SrcBlendFA (""SrcBlendFA"", Float) = 1
        _DstBlendFA (""DstBlendFA"", Float) = 1
        _SrcBlendAlphaFA (""SrcBlendAlphaFA"", Float) = 0
        _DstBlendAlphaFA (""DstBlendAlphaFA"", Float) = 1
        _BlendOpFA (""BlendOpFA"", Float) = 4
        _BlendOpAlphaFA (""BlendOpAlphaFA"", Float) = 4
        _Main2ndTexAlphaMode (""Main2ndTexAlphaMode"", Int) = 0
        _Main3rdTexAlphaMode (""Main3rdTexAlphaMode"", Int) = 0";
        }

        [Test]
        public void ApplyOnPlayPathRunsThePipeline()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE play-path fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(buildPath: AmuseBuildPath.ApplyOnPlay));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True);
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1),
                    "the play path reaches the renderer loop, where the " +
                    "unfamiliar LineRenderer refuses semantically");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LifecycleRefusalReportsPlainEnglishEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE lifecycle refusal fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            var reported = new List<string>();
            void Capture(string condition, string stackTrace, LogType type)
            {
                if (condition.Contains("[NDMF] Error Reported: "))
                {
                    reported.Add(condition);
                }
            }

            Application.logMessageReceived += Capture;
            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);

                AmusePlatformFinishPass.Execute(
                    context, SupportedFacts(unityVersion: "2019.4.40f1"));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True);
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(
                    reported,
                    Has.Some.Contains("This Unity version is not supported"));
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RefusalNoneWithDeniedPermissionThrows()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE none-refusal guard fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                Assert.That(
                    () => AmuseReports.LifecycleRefusal(
                        root, HostLifecycleRefusal.None),
                    Throws.InvalidOperationException);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AvatarRefusalThrowsOnNoneCause()
        {
            // Characterization: the None guard already exists. The test
            // pins the throw, so a later edit cannot emit the dead key
            // "amuse.avatar.None" as a console entry.
            Assert.That(
                () => AmuseReports.AvatarRefusal(
                    null, AvatarAnimationRefusal.None),
                Throws.InvalidOperationException);
        }

        [Test]
        public void LatestBuildRecord_ReplacesThePreviousBuildStatus()
        {
            var root = new GameObject("AMUSE latest build fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 2, 3, AmuseBuildPath.ApplyOnPlay, false, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);
                AmuseReports.AvatarSummary(
                    root, 4, 5, 6, AmuseBuildPath.NonPlayNdmfBuild, false, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                // Falsifier: a keyed-per-path leftover would still return
                // the play text. The store describes the session's most
                // recent AMUSE build.
                Assert.That(AmuseBuildStatusStore.TryGet(out var status), Is.True);
                Assert.That(status, Does.Contain("Last upload"));
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void Forget_ClearsTheStatusSlot()
        {
            var root = new GameObject("AMUSE forget status fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseReports.AvatarSummary(
                    root, 1, 2, 3, AmuseBuildPath.NonPlayNdmfBuild, false, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);
                AmuseBuildStatusStore.Forget();

                Assert.That(AmuseBuildStatusStore.TryGet(out _), Is.False);
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UntouchableCensusNamesSlotAndTriangleCounts()
        {
            var root = new GameObject("AMUSE census fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                var errors = ErrorReport.CaptureErrors(() =>
                    AmuseReports.UntouchableCensus(root, 3, 100));

                Assert.That(errors, Has.Count.EqualTo(1));
                var message = errors[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(
                    "kept 3 material slots with 100 triangles"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UntouchableCensusStaysSilentWithoutKeptSlots()
        {
            var root = new GameObject("AMUSE silent census fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                var errors = ErrorReport.CaptureErrors(() =>
                    AmuseReports.UntouchableCensus(root, 0, 0));

                Assert.That(errors, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LatestPlayRecord_StartsWithThePlayModePrefix()
        {
            var root = new GameObject("AMUSE play prefix fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 2, 3, AmuseBuildPath.ApplyOnPlay, false, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                StringAssert.StartsWith(
                    "Last play mode run: ", status);
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void PolicySentence_RidesInTheStatusOnlyWhileAlphaPolicyIsActive()
        {
            var root = new GameObject("AMUSE status policy fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 2, 3, AmuseBuildPath.NonPlayNdmfBuild, true, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var activeStatus),
                    Is.True);
                StringAssert.StartsWith(
                    "Last upload: ", activeStatus);
                StringAssert.Contains(
                    "alpha policy", activeStatus);

                AmuseReports.AvatarSummary(
                    root, 1, 2, 3, AmuseBuildPath.NonPlayNdmfBuild, false, false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var inertStatus),
                    Is.True);
                StringAssert.StartsWith(
                    "Last upload: ", inertStatus);
                Assert.That(
                    inertStatus.Contains("alpha policy"),
                    Is.False);
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Task 6 disclosure regression. An accepted non-anisotropic
        /// build that moved zero triangles must still disclose the
        /// selected proof category in both the status line and the NDMF
        /// summary report. The tolerance flag stays off here, so the
        /// category disclosure cannot ride it: the observed RED on
        /// 2026-10-11 was the missing category word while the old
        /// tolerance sentence was the only policy text. The assertions
        /// check the policy key and the category word only, never the
        /// full disclosure wording.
        /// </summary>
        [Test]
        public void
            AcceptedZeroMoveSummaryDisclosesTheSelectedProofCategory()
        {
            var root = new GameObject(
                "AMUSE accepted zero-move summary fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff: false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.AcceptedNonAnisotropic);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                StringAssert.Contains(
                    "accepted",
                    status,
                    "a zero-move accepted build must still disclose the " +
                    "selected proof category in the status line");
                Assert.That(
                    status.Contains("alpha policy"),
                    Is.False,
                    "the sampling disclosure must stay separate from " +
                    "the tolerance flag");

                var reports = ErrorReport.CaptureErrors(
                    () => AmuseReports.AvatarSummary(
                        root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                        alphaPolicyActive: false,
                        anySeparatorSwitchOff: false,
                        BuildTarget.StandaloneWindows64,
                        AlphaSamplingPolicy.AcceptedNonAnisotropic));
                var summaryEntries = new List<string>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey == "amuse.summary.Title")
                    {
                        summaryEntries.Add(entry.TheError.ToMessage());
                    }
                }

                Assert.That(summaryEntries, Has.Count.EqualTo(1),
                    "one analyzed build reports exactly one summary entry");
                StringAssert.Contains(
                    "accepted",
                    summaryEntries[0],
                    "the NDMF summary report must disclose the accepted " +
                    "proof category even when zero triangles moved");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The conservative counterpart: without acceptance the summary
        /// discloses the conservative category, and no accepted claim
        /// appears beside it. Zero moved triangles change nothing, so the
        /// disclosure does not depend on the applied counts.
        /// </summary>
        [Test]
        public void
            ConservativeZeroMoveSummaryDisclosesTheConservativeCategory()
        {
            var root = new GameObject(
                "AMUSE conservative zero-move summary fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff: false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                StringAssert.Contains(
                    "conservative",
                    status,
                    "a zero-move conservative build must disclose the " +
                    "selected proof category in the status line");
                Assert.That(
                    status.Contains("accepted"),
                    Is.False,
                    "a conservative build must not claim the accepted " +
                    "category");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// A target without a proof policy keeps the conservative mobile
        /// fallback in its captured policy slot, so the summary still
        /// discloses a conservative category for it. The target name
        /// stays plain, because the selection refused it before the
        /// analysis ran.
        /// </summary>
        [Test]
        public void
            UnsupportedTargetSummaryDisclosesTheConservativeFallback()
        {
            var root = new GameObject(
                "AMUSE unsupported target summary fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff: false,
                    BuildTarget.StandaloneLinux64,
                    AlphaSamplingPolicy.ConservativeMobile);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                StringAssert.Contains(
                    "conservative",
                    status,
                    "an unsupported target keeps the conservative " +
                    "fallback, so its summary discloses that category");
                Assert.That(
                    status.Contains("accepted"),
                    Is.False,
                    "no acceptance claim may appear for an unsupported " +
                    "target");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Task 6 disclosure. A build the barrier analyzed while a
        /// separator switch was off names the reason in its summary.
        /// The sentence rides its own fact alone: with the tolerance
        /// flag inert, the alpha policy sentence must not appear.
        /// </summary>
        [Test]
        public void
            SummaryNamesDisabledSeparatorSwitchesWhenAnalysisWasReached()
        {
            var root = new GameObject(
                "AMUSE separator switch off fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                // A reached build with a separator switch off. The
                // reach flag is true, so the apply pass reported the
                // summary at all.
                AmuseReports.AvatarSummary(
                    root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff: true,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                StringAssert.Contains(
                    "separator switch",
                    status,
                    "a reached build with a separator switch off must " +
                    "name the reason");
                Assert.That(
                    status.Contains("alpha policy"),
                    Is.False,
                    "the separator switch fact alone must not raise " +
                    "the tolerance sentence");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Both separator switches on means the summary stays silent
        /// about them. No separator sentence may appear when the
        /// captured switch facts are inert.
        /// </summary>
        [Test]
        public void
            SummaryStaysSilentAboutSeparatorSwitchesWhenBothAreOn()
        {
            var root = new GameObject(
                "AMUSE separator switches on fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);

            try
            {
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 1, 0, 1, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff: false,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                Assert.That(
                    status.Contains("separator switch"),
                    Is.False,
                    "a build with both separator switches on must not " +
                    "name them");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The barrier captures the separator switch facts only after
        /// the reach gate. A build that stopped before analysis keeps
        /// the defaults, so its state cannot claim a disabled switch.
        /// The summary stays silent even though the cutout separator
        /// switch was off. Atlasing is also off, because
        /// this contract needs a run that stops with no feature on.
        /// </summary>
        [Test]
        public void
            SummaryOmitsSeparatorSentenceWhenAnalysisWasNotReached()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE separator switch unreached fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var serialized = new UnityEditor.SerializedObject(component);
                serialized.FindProperty("_alphaSeparatorEnabled")
                    .boolValue = false;
                serialized.FindProperty("_atlasingEnabled")
                    .boolValue = false;
                serialized.FindProperty("_cutoutSeparatorEnabled")
                    .boolValue = false;
                serialized.ApplyModifiedProperties();

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.ReachedRendererAnalysis, Is.False,
                    "fixture precondition: the barrier stopped before " +
                    "the capture");
                Assert.That(amuse.CutoutSeparatorOff, Is.False,
                    "an unreached capture must not claim the cutout " +
                    "switch fact");
                Assert.That(amuse.TransparentSeparatorOff, Is.False,
                    "an unreached capture must not claim the " +
                    "transparent switch fact");

                // The apply pass summarizes only reached builds. Its
                // caller expression on this state is false, so no
                // summary line it could print names a separator switch.
                AmuseBuildStatusStore.Forget();
                AmuseReports.AvatarSummary(
                    root, 0, 0, 0, AmuseBuildPath.NonPlayNdmfBuild,
                    alphaPolicyActive: false,
                    anySeparatorSwitchOff:
                        amuse.CutoutSeparatorOff ||
                        amuse.TransparentSeparatorOff,
                    BuildTarget.StandaloneWindows64,
                    AlphaSamplingPolicy.ConservativeDesktop);

                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var status), Is.True);
                Assert.That(
                    status.Contains("separator switch"),
                    Is.False,
                    "an unreached build must not name a separator " +
                    "switch");
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// The mappers are the component boundary of the alpha policy, so a
        /// missing component must read as the inert defaults: opaque
        /// percent 100, noise percent 0, density 0.
        /// </summary>
        [Test]
        public void PolicyMappersAreInertWithoutAnOptimizerComponent()
        {
            Assert.That(
                InvokePolicyMapper("OpaquePercentFrom", null),
                Is.EqualTo(100));
            Assert.That(
                InvokePolicyMapper("PolygonClampPercentFrom", null),
                Is.EqualTo(0));
            Assert.That(
                InvokePolicyMapper("DensityCapFromCoveragePercent", null),
                Is.EqualTo(0));
        }

        /// <summary>
        /// A stored value outside the Range attribute is a defect against
        /// the component contract. The mappers clamp it defensively
        /// instead of classifying with a policy no inspector could have
        /// saved. The parser enforces the clamp pair invariant for
        /// preset files, and the inspector enforces it for live edits,
        /// so the per-polygon clamp keeps only the 0 to 100 banding.
        /// </summary>
        [Test]
        public void PolicyMappersClampOutOfRangeStoredValuesDefensively()
        {
            // A stored opaque clamp at or below zero admits fully
            // transparent texels as opaque evidence, so the mapper
            // reads it as the inert exact-255 contract instead.
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(0, 0, 0, "OpaquePercentFrom"),
                Is.EqualTo(100));
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(-5, -5, -5, "OpaquePercentFrom"),
                Is.EqualTo(100));
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(-5, -5, -5, "PolygonClampPercentFrom"),
                Is.EqualTo(0));
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(-5, -5, -5, "DensityCapFromCoveragePercent"),
                Is.EqualTo(0));

            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(150, 150, 150, "OpaquePercentFrom"),
                Is.EqualTo(100));

            // The parser enforces the pair invariant for preset files,
            // and the inspector enforces it for live edits. A serialized
            // out-of-band pair is tampering, so the mapper maps the
            // stored clamp through the 0 to 100 banding unchanged.
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(50, 80, 2, "PolygonClampPercentFrom"),
                Is.EqualTo(80));

            // A clamp of 100 admits nothing, so it maps to the inert 0
            // regardless of the coverage slider.
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(100, 100, 2, "PolygonClampPercentFrom"),
                Is.EqualTo(0));

            // The coverage share and the tolerated stray share are
            // complements: a coverage of 60 maps to a density bound
            // of 40, and a coverage of 100 maps to the inert 0.
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(100, 2, 60, "DensityCapFromCoveragePercent"),
                Is.EqualTo(40));
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(100, 2, 100, "DensityCapFromCoveragePercent"),
                Is.EqualTo(0));
        }

        /// <summary>
        /// Characterization: a valid in-band pair maps to the stored
        /// clamp unchanged. The parser enforces the pair invariant for
        /// preset files, so the mapper adds no compensation of its own.
        /// This assertion holds before and after the invariant lands.
        /// </summary>
        [Test]
        public void InBandClampPairMapsToStoredClampUnchanged()
        {
            Assert.That(
                InvokePolicyMapperWithSerializedPolicy(60, 59, 2, "PolygonClampPercentFrom"),
                Is.EqualTo(59));
        }

        /// <summary>
        /// The classifier throws outside the density range, so an
        /// above-range density must fail at the component boundary when
        /// the plugin wires the policy, not at the first classification
        /// deep inside a build.
        /// </summary>
        [Test]
        public void DensityMapperRejectsAboveRangePolicyAtWiringTime()
        {
            Assert.That(
                () => InvokePolicyMapperWithSerializedPolicy(
                    100, 0, 150, "DensityCapFromCoveragePercent"),
                Throws.InvalidOperationException);
        }

        /// <summary>
        /// The four alpha mappers fan out to the transparent arm. A
        /// missing component maps as the inert contract, an
        /// out-of-band stored value clamps defensively, and an
        /// in-band stored value maps unchanged.
        /// </summary>
        [Test]
        public void TransparentArmStoredValuesMapThroughTheSharedMappers()
        {
            // Inert without a component: the mapping block falls back
            // to the uncapped proof contract when the avatar carries
            // no optimizer.
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer missing = null;
            Assert.That(
                RuntimeStateResolution.ProofMipCapFrom(
                    missing?.PreserveTransparencyMaxMipLevel ?? -1),
                Is.EqualTo(int.MaxValue));
            Assert.That(
                RuntimeStateResolution.MinTextureSizeFrom(
                    missing?.PreserveTransparencyMinTextureSize ?? -1),
                Is.EqualTo(1));
            Assert.That(
                RuntimeStateResolution.MinimumCoverageFrom(
                    missing?.MinimumOpaqueCoveragePercent ?? 0),
                Is.EqualTo(0));
            Assert.That(
                RuntimeStateResolution.MinimumPreserveCoverageFrom(
                    missing?.MinimumOpaqueCoverageToPreservePercent ?? 0),
                Is.EqualTo(0));

            // A stored value outside the component contract is
            // tampering. The mappers clamp it instead of classifying
            // with a policy no inspector could have saved.
            var clamped = MapSerializedTransparentPolicy(-5, 0, -5, -5);
            Assert.That(clamped.mipCap, Is.EqualTo(int.MaxValue));
            Assert.That(clamped.minTextureSize, Is.EqualTo(1));
            Assert.That(clamped.coverage, Is.EqualTo(0));
            Assert.That(clamped.preserve, Is.EqualTo(0));

            // An in-band stored value maps unchanged.
            var exact = MapSerializedTransparentPolicy(5, 256, 40, 15);
            Assert.That(exact.mipCap, Is.EqualTo(5));
            Assert.That(exact.minTextureSize, Is.EqualTo(256));
            Assert.That(exact.coverage, Is.EqualTo(40));
            Assert.That(exact.preserve, Is.EqualTo(15));
        }

        /// <summary>
        /// The same four alpha mappers fan out to the cutout arm. The
        /// cutout stored values ride the identical inert, defensive,
        /// and in-band contract as the transparent stored values.
        /// </summary>
        [Test]
        public void CutoutArmStoredValuesMapThroughTheSharedMappers()
        {
            // Inert without a component: the cutout reads use the same
            // null-component fallbacks as the transparent reads.
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer missing = null;
            Assert.That(
                RuntimeStateResolution.ProofMipCapFrom(
                    missing?.CutoutPreserveTransparencyMaxMipLevel ?? -1),
                Is.EqualTo(int.MaxValue));
            Assert.That(
                RuntimeStateResolution.MinTextureSizeFrom(
                    missing?.CutoutPreserveTransparencyMinTextureSize ?? -1),
                Is.EqualTo(1));
            Assert.That(
                RuntimeStateResolution.MinimumCoverageFrom(
                    missing?.CutoutMinimumOpaqueCoveragePercent ?? 0),
                Is.EqualTo(0));
            Assert.That(
                RuntimeStateResolution.MinimumPreserveCoverageFrom(
                    missing?.CutoutMinimumOpaqueCoverageToPreservePercent ?? 0),
                Is.EqualTo(0));

            // An out-of-band cutout stored value clamps through the
            // same banding as the transparent arm.
            var clamped = MapSerializedCutoutPolicy(-5, 0, -5, -5);
            Assert.That(clamped.mipCap, Is.EqualTo(int.MaxValue));
            Assert.That(clamped.minTextureSize, Is.EqualTo(1));
            Assert.That(clamped.coverage, Is.EqualTo(0));
            Assert.That(clamped.preserve, Is.EqualTo(0));

            // An in-band cutout stored value maps unchanged.
            var exact = MapSerializedCutoutPolicy(6, 320, 55, 45);
            Assert.That(exact.mipCap, Is.EqualTo(6));
            Assert.That(exact.minTextureSize, Is.EqualTo(320));
            Assert.That(exact.coverage, Is.EqualTo(55));
            Assert.That(exact.preserve, Is.EqualTo(45));
        }

        private static int InvokePolicyMapper(
            string mapperName,
            Alrauna.Amuse.Runtime.AmuseAvatarOptimizer optimizer)
        {
            var method = typeof(AmusePlatformFinishPass).GetMethod(
                mapperName,
                BindingFlags.Static | BindingFlags.NonPublic,
                null,
                new[] { typeof(Alrauna.Amuse.Runtime.AmuseAvatarOptimizer) },
                null);
            Assert.That(method, Is.Not.Null, mapperName + " must exist");

            try
            {
                return (int)method.Invoke(null, new object[] { optimizer });
            }
            catch (TargetInvocationException exception)
            {
                // Reflection wraps the mapper's own failure. Rethrow the
                // original, so a wiring-time rejection is observable as
                // the exception the plugin actually throws.
                ExceptionDispatchInfo.Capture(exception.InnerException)
                    .Throw();
                throw;
            }
        }

        private static int InvokePolicyMapperWithSerializedPolicy(
            int opaquePercent,
            int polygonClampPercent,
            int polygonCoveragePercent,
            string mapperName)
        {
            var root = new GameObject("AMUSE policy mapper " + mapperName);
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            try
            {
                var component =
                    root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var serialized = new SerializedObject(component);
                serialized.FindProperty("_minimumOpaqueAlphaPercent")
                    .intValue = opaquePercent;
                serialized.FindProperty("_polygonAlphaUpperClampPercent")
                    .intValue = polygonClampPercent;
                serialized.FindProperty("_polygonMinimumOpaqueCoveragePercent")
                    .intValue = polygonCoveragePercent;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                return InvokePolicyMapper(mapperName, component);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Sets the four transparent policy fields to the given stored
        /// values and maps each one through the shared mappers exactly
        /// as the barrier's mapping block does.
        /// </summary>
        private static (
            int mipCap,
            int minTextureSize,
            int coverage,
            int preserve) MapSerializedTransparentPolicy(
                int mipCap,
                int minTextureSize,
                int coverage,
                int preserve)
        {
            var root = new GameObject("AMUSE transparent policy fan-out");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            try
            {
                var component =
                    root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                var serialized = new SerializedObject(component);
                serialized.FindProperty("_preserveTransparencyMaxMipLevel")
                    .intValue = mipCap;
                serialized.FindProperty("_preserveTransparencyMinTextureSize")
                    .intValue = minTextureSize;
                serialized.FindProperty("_minimumOpaqueCoveragePercent")
                    .intValue = coverage;
                serialized.FindProperty("_minimumOpaqueCoverageToPreservePercent")
                    .intValue = preserve;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                return (
                    RuntimeStateResolution.ProofMipCapFrom(
                        component.PreserveTransparencyMaxMipLevel),
                    RuntimeStateResolution.MinTextureSizeFrom(
                        component.PreserveTransparencyMinTextureSize),
                    RuntimeStateResolution.MinimumCoverageFrom(
                        component.MinimumOpaqueCoveragePercent),
                    RuntimeStateResolution.MinimumPreserveCoverageFrom(
                        component.MinimumOpaqueCoverageToPreservePercent));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// Sets the four cutout policy fields to the given stored
        /// values and maps each one through the same shared mappers,
        /// so the cutout arm cannot drift from the transparent
        /// contract.
        /// </summary>
        private static (
            int mipCap,
            int minTextureSize,
            int coverage,
            int preserve) MapSerializedCutoutPolicy(
                int mipCap,
                int minTextureSize,
                int coverage,
                int preserve)
        {
            var root = new GameObject("AMUSE cutout policy fan-out");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            try
            {
                var component =
                    root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();

                // A first serialization round trip runs the one-time
                // upgrade backfill. The marker is then set, so the
                // cutout edits below keep their stored values.
                var primed = EditorJsonUtility.ToJson(component);
                EditorJsonUtility.FromJsonOverwrite(primed, component);

                var serialized = new SerializedObject(component);
                serialized.FindProperty("_cutoutPreserveTransparencyMaxMipLevel")
                    .intValue = mipCap;
                serialized.FindProperty("_cutoutPreserveTransparencyMinTextureSize")
                    .intValue = minTextureSize;
                serialized.FindProperty("_cutoutMinimumOpaqueCoveragePercent")
                    .intValue = coverage;
                serialized.FindProperty(
                        "_cutoutMinimumOpaqueCoverageToPreservePercent")
                    .intValue = preserve;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                return (
                    RuntimeStateResolution.ProofMipCapFrom(
                        component.CutoutPreserveTransparencyMaxMipLevel),
                    RuntimeStateResolution.MinTextureSizeFrom(
                        component.CutoutPreserveTransparencyMinTextureSize),
                    RuntimeStateResolution.MinimumCoverageFrom(
                        component.CutoutMinimumOpaqueCoveragePercent),
                    RuntimeStateResolution.MinimumPreserveCoverageFrom(
                        component.CutoutMinimumOpaqueCoverageToPreservePercent));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AvatarSummaryReflectsAppliedOpaqueTriangleCountAfterApply()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE summary applied count fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            Mesh slotRefusedMesh = null;
            Material slotRefusedMaterial = null;

            try
            {
                AmuseBuildStatusStore.Forget();
                fixture = AddAnalyzableRenderer(root);
                Object.DestroyImmediate(fixture.Material);
                fixture.Material = Alrauna.Amuse.Tests.Editor.Semantics
                    .LilToon.LilToonFixtureTestBase.CreateVerifiedMaterial();
                fixture.Renderer.sharedMaterials = new[] { fixture.Material };
                // Two renderers stay untouched beside the applied one: one
                // the barrier refuses at renderer scope, one whose slots
                // refuse as semantics-unknown. The recorded summary text
                // must count both, so a call-site revert to a narrower
                // counter cannot pass unnoticed.
                root.AddComponent<LineRenderer>();
                slotRefusedMesh = new Mesh();
                slotRefusedMesh.vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                };
                slotRefusedMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                slotRefusedMaterial =
                    new Material(Shader.Find("Unlit/Color"));
                var refusedFilter = root.AddComponent<MeshFilter>();
                refusedFilter.sharedMesh = slotRefusedMesh;
                var refusedRenderer = root.AddComponent<MeshRenderer>();
                refusedRenderer.sharedMaterials =
                    new[] { slotRefusedMaterial };
                var context = AvatarProcessor.ProcessAvatar(
                    root, AlphaSeparationApplyTests.ApplyTestPlatform.Instance);
                var state = context.GetState<AmusePlatformFinishState>();

                Assert.That(state.AppliedOpaqueTriangleCount, Is.Zero,
                    "applied triangles");
                Assert.That(state.AnalyzedRendererCount, Is.EqualTo(1),
                    "analyzed renderers");
                Assert.That(
                    state.SemanticallyRefusedRendererCount, Is.EqualTo(2),
                    "renderer-scope refusals");
                Assert.That(state.AppliedRendererCount, Is.EqualTo(0),
                    "applied renderers");
                Assert.That(
                    AmuseBuildStatusStore.TryGet(out var summary),
                    Is.True);
                StringAssert.Contains("moved 0 triangles", summary);
                StringAssert.Contains(
                    "3 renderers kept everything original", summary);
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                DisposeAnalyzableRenderer(fixture);
                if (slotRefusedMesh != null)
                {
                    Object.DestroyImmediate(slotRefusedMesh);
                }

                if (slotRefusedMaterial != null)
                {
                    Object.DestroyImmediate(slotRefusedMaterial);
                }

                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void LockedRegisteredBuildCopy_NamesTheAuthoringAssetInItsSentinelReport()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE locked sentinel fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);

            const string fixtureFolder = "Assets/AmuseTests_LockedSource";
            var registryGuard = new ObjectRegistryGuard();
            try
            {
                AmuseBuildStatusStore.Forget();
                if (!AssetDatabase.IsValidFolder(fixtureFolder))
                {
                    AssetDatabase.CreateFolder(
                        "Assets", "AmuseTests_LockedSource");
                }

                var shaderPath = fixtureFolder + "/locked.shader";
                var lockedShader = TestShaderWriter.WriteStandInShader(
                    shaderPath,
                    "Hidden/Locked/AmuseTestLocked",
                    "\n        _ShaderOptimizerEnabled (\"\", Float) = 0");

                // The authoring asset carries the project path. The live
                // build copy stays in memory, so its own project path is
                // empty, and the registry is the only witness that names
                // the authoring asset. The lock flag and tags make the
                // production pre-check refuse the material, which is the
                // locked-identity route that constructs the sentinel.
                var source = new Material(lockedShader);
                var sourcePath =
                    fixtureFolder + "/registered-lock-source.asset";
                AssetDatabase.CreateAsset(source, sourcePath);
                var clone = new Material(lockedShader)
                {
                    name = source.name + " build copy",
                };
                clone.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName,
                    1f);
                clone.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderTagName,
                    "Amuse/Unattested/Original");
                clone.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName,
                    "deadbeefdeadbeefdeadbeefdeadbeef");
                ObjectRegistry.RegisterReplacedObject(source, clone);

                fixture = AddAnalyzableRenderer(root);
                Object.DestroyImmediate(fixture.Material);
                fixture.Material = clone;
                fixture.Renderer.sharedMaterials = new[] { clone };

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = AvatarProcessor.ProcessAvatar(
                        root,
                        AlphaSeparationApplyTests.ApplyTestPlatform.Instance));
                Assert.That(context, Is.Not.Null,
                    "fixture precondition: the build must run");
                Assert.That(reports, Is.Not.Empty,
                    "fixture precondition: the locked slot must emit its " +
                    "own refusal line");

                var joined = string.Join(
                    "\n",
                    reports.Select(report => report.TheError.ToMessage()));
                StringAssert.Contains(sourcePath, joined);
                StringAssert.DoesNotContain(clone.name, joined);
            }
            finally
            {
                AmuseBuildStatusStore.Forget();
                DisposeAnalyzableRenderer(fixture);
                registryGuard.Dispose();
                if (AssetDatabase.IsValidFolder(fixtureFolder))
                {
                    AssetDatabase.DeleteAsset(fixtureFolder);
                }

                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UntouchedRendererCount_CountsFullySlotRefusedRenderersAsOriginal()
        {
            var state = new AmusePlatformFinishState();
            state.AnalyzedRendererCount = 2;
            state.AppliedRendererCount = 1;

            // The second analyzed renderer kept everything original
            // through slot-level refusals, which never reach
            // RecordRendererRefusal. The summary must still count it.
            Assert.That(state.UntouchedRendererCount, Is.EqualTo(1));
        }

        [Test]
        public void UntouchedRendererCount_IncludesRendererScopeRefusals()
        {
            var state = new AmusePlatformFinishState();
            state.AnalyzedRendererCount = 2;
            state.AppliedRendererCount = 1;
            state.RecordRendererRefusal(
                RendererAnalysisRefusal.AnimatedMaterialPropertyNotSingleton);

            // Falsifier: an implementation that computes only
            // analyzed minus applied reads 1 here and hides the
            // renderer-scoped refusal from the summary.
            Assert.That(state.UntouchedRendererCount, Is.EqualTo(2));
        }

        [Test]
        public void CapturePassRetainsTheHostsExactAnimatorBindings()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE bindings capture fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);

                var captured = context
                    .GetState<AmusePlatformFinishState>().AnimatorBindings;

                Assert.That(captured, Is.Not.Null,
                    "the capture pass did not retain the host's animator bindings");

                // The capture must retain the exact host binding
                // reference, never a copy. Which singleton the host
                // resolves depends on the environment: with com.vrchat.avatars
                // installed, a root carrying a VRCAvatarDescriptor under
                // the VRChat platform resolves the platform's own
                // VRChatPlatformAnimatorBindings; on a fresh clone
                // without the SDK, every reachable branch yields the
                // GenericPlatformAnimatorBindings singleton. Reference
                // identity still cannot alone distinguish a context read
                // from hard-coding;
                // CaptureRequiresTheActiveAnimatorServicesContext
                // remains the acquisition-route proof.
#if AMUSE_VRCSDK3_AVATARS
                Assert.That(captured,
                    Is.SameAs(VRChatPlatformAnimatorBindings.Instance),
                    "AMUSE did not retain the exact host binding reference");
#else
                Assert.That(captured,
                    Is.SameAs(GenericPlatformAnimatorBindings.Instance),
                    "AMUSE did not retain the exact host binding reference");
#endif
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void CaptureRequiresTheActiveAnimatorServicesContext()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE capture acquisition-route fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                // The generic platform skips the AMUSE plugin entirely, so no
                // capture has run and no animator extension is active here.
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);

                // BuildContext.Extension<T> raises a plain System.Exception, so
                // this pins the exact type NDMF actually throws rather than a
                // looser matcher that any incidental NullReferenceException would
                // also satisfy.
                var failure = Assert.Throws<System.Exception>(
                    () => AmuseAnimatorBindingsCapture.Execute(context),
                    "the capture did not acquire its bindings through the active " +
                    "AnimatorServicesContext, so it would silently produce a " +
                    "binding NDMF never handed it");

                Assert.That(failure.Message,
                    Does.Contain("AnimatorServicesContext"),
                    "the capture failed for some reason other than the animator " +
                    "extension being inactive");
                Assert.That(
                    context.GetState<AmusePlatformFinishState>().AnimatorBindings,
                    Is.Null,
                    "a failed acquisition must leave no binding behind");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheBarrierStillExecutesAlongsideTheNewCapturePass()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE two-pass fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnimatorBindings, Is.Not.Null,
                    "the capture pass did not run");
                Assert.That(amuse.HasExecuted, Is.True,
                    "adding the capture pass suppressed the existing barrier pass");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnimatorServicesContextIsInactiveOnceTheAmusePassesHaveRun()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE post-barrier lifecycle fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);
                var observer = context.GetState<ObserverProbe>();

                Assert.That(observer.Ran, Is.True, "the observer pass did not run");
                Assert.That(observer.ContextWasInactive, Is.True,
                    "AnimatorServicesContext was still active after the AMUSE " +
                    "PlatformFinish passes, so AMUSE left the extension scope open " +
                    "and NDMF has not committed the animator graph");
                Assert.That(observer.RetainedBindings, Is.Not.Null,
                    "the retained bindings did not survive extension deactivation");

                // NOT PINNED HERE: that the BARRIER specifically is declared
                // outside the extension scope. This observer runs after the whole
                // AMUSE plugin, by which point the scope has closed either way, and
                // nothing the Task 23A barrier does depends on the extension. A
                // mutation moving the barrier inside WithRequiredExtension is
                // therefore invisible to every test in this file. It becomes
                // behaviourally load-bearing in Task 23, where the barrier
                // enumerates the COMMITTED graph and NDMF commits on deactivation:
                // inside the scope it would read uncommitted controllers. Task 23
                // must pin barrier placement there.
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RetainedAnimatorBindingsRemainOperationalAfterDeactivation()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE retained bindings operability fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);
                var observer = context.GetState<ObserverProbe>();

                Assert.That(observer.Ran, Is.True, "the observer pass did not run");
                Assert.That(observer.RetainedBindingsFailure, Is.Null,
                    "the retained bindings threw after deactivation: " +
                    observer.RetainedBindingsFailure);
                Assert.That(observer.RetainedBindingsOperable, Is.True,
                    "the retained bindings did not answer the narrowest " +
                    "non-mutating read after deactivation");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void BarrierRunsInsideTheAnimatorServicesScope()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE active-extension barrier fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                // Re-pinned 2026-09-15 by the single-source design: the
                // barrier now runs inside the animator scope on purpose. It
                // admits swap values through the same AnimationIndex the
                // apply pass validates against, so the index must be active
                // here, not absent. The probe plugin invokes the real
                // barrier from inside its own WithRequiredExtension scope,
                // which is exactly the production shape.
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestActiveExtensionPlatform.Instance);
                var probe = context.GetState<ActiveExtensionBarrierProbe>();

                Assert.That(probe.Ran, Is.True, "the probe pass did not run");
                Assert.That(probe.Failure, Is.Null,
                    "the barrier must run to completion inside the animator " +
                    "scope: admission and validation share one index there");

                // The barrier must still have marked itself executed and
                // must not have converted the shared scope into an avatar
                // refusal.
                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True,
                    "the barrier did not mark itself executed inside the " +
                    "shared scope");
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the shared animator scope must not be recorded as an " +
                    "avatar animation refusal");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RealBuildReachesTheLifecycleGateWithoutTrippingTheInactivityInvariant()
        {
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE correct-placement control fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                // Correct-placement control. A real build must reach the lifecycle
                // gate and stand down there for the missing VRChat SDK, WITHOUT the
                // inactivity invariant firing. ProcessAvatar rethrows a pass
                // failure, so an invariant that fired here would surface as a build
                // failure rather than a quiet assertion miss.
                var context = AvatarProcessor.ProcessAvatar(
                    root, PlatformFinishTestPlatform.Instance);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.HasExecuted, Is.True,
                    "the barrier did not run to completion under correct placement");
                Assert.That(amuse.Lifecycle, Is.Not.Null);

                // Stated as the limitation it is, not as a claim about AMUSE: this
                // public project ships no VRChat SDK, so the only platform the
                // plugin runs on can never satisfy HostLifecycleCapability here.
                Assert.That(amuse.Lifecycle.MayUsePositiveMutation, Is.False,
                    "unexpected: the public project appears to satisfy " +
                    "HostLifecycleCapability, which would change what every " +
                    "injected-facts fixture in this file is standing in for");
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "a lifecycle stand-down must not be recorded as an avatar " +
                    "animation refusal");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void UnallowlistedBehaviourRefusesTheWholeAvatarWithoutAnalysis()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unallowlisted behaviour fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var controller = new AnimatorController { name = "unallowlisted" };
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");
                Assert.That(state.behaviours.Length, Is.EqualTo(1),
                    "fixture precondition: the behaviour is not on the state");

                root.AddComponent<Animator>().runtimeAnimatorController = controller;

                // An otherwise analyzable renderer, so a zero analyzed count means
                // the avatar refusal stopped analysis rather than there being
                // nothing to analyze. BehaviourFreeCommittedGraphIsNotRefused
                // proves this same renderer does analyze when nothing refuses.
                fixture = AddAnalyzableRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the exact avatar-scoped refusal from the real committed " +
                    "controller graph was not preserved");
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero,
                    "an avatar-scoped refusal must analyze no renderer");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "an avatar-scoped refusal must not be counted as a " +
                    "renderer-scoped refusal");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
                foreach (RendererAnalysisRefusal reason in
                         System.Enum.GetValues(typeof(RendererAnalysisRefusal)))
                {
                    Assert.That(amuse.RendererRefusalCount(reason), Is.Zero,
                        "an avatar-scoped refusal left per-renderer accounting " +
                        "for " + reason);
                }
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void AvatarAnimationRefusalReportsPlainEnglishEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE avatar refusal report fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var controller = new AnimatorController { name = "unallowlisted" };

            var reported = new List<string>();
            void Capture(string condition, string stackTrace, LogType type)
            {
                if (condition.Contains("[NDMF] Error Reported: "))
                {
                    reported.Add(condition);
                }
            }

            Application.logMessageReceived += Capture;
            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                    AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "fixture precondition: the unallowlisted behaviour must " +
                    "refuse the avatar");
                Assert.That(
                    reported,
                    Has.Some.Contains(
                        "This avatar has a state behavior that AMUSE does not know. " +
                        "Run a Play mode build for accurate information."),
                    "an avatar-scoped animation refusal is a user-facing stop " +
                    "and must never be silent");
            }
            finally
            {
                Application.logMessageReceived -= Capture;
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void AvatarAnimationRefusalReportsExactlyOneEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE avatar refusal count fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var controller = new AnimatorController { name = "unallowlisted" };
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;
                fixture = AddAnalyzableRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context, SupportedFacts()));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "fixture precondition: the unallowlisted behaviour must " +
                    "refuse the avatar");

                var avatarEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey.StartsWith("amuse.avatar."))
                    {
                        avatarEntries++;
                    }
                }

                Assert.That(avatarEntries, Is.EqualTo(1),
                    "one avatar refusal is one console entry, never two");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// The direct-drive test above stops after the barrier, so the
        /// atlas pass never runs in it. The mirror plugin cannot fill
        /// that gap: its real lifecycle refuses the tier B platform
        /// by design, so the barrier stops at the lifecycle gate.
        /// This twin keeps the direct-drive shape and runs the atlas
        /// pass after the barrier. One structural refusal stays
        /// exactly one console entry with both features on, and the
        /// atlas pass adds none.
        /// </summary>
        [Test]
        public void AvatarAnimationRefusalWithBothFeaturesReportsOnceWithTheAtlasPassRunning()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root =
                new GameObject("AMUSE avatar refusal atlas fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.EnableAtlasing(root);
            var controller = new AnimatorController { name = "unallowlisted" };
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;
                fixture = AddAnalyzableRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmuseStructuralGraphCheck.Execute(context);

                var reports = new List<ErrorContext>();
                reports.AddRange(ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context, SupportedFacts())));
                reports.AddRange(ErrorReport.CaptureErrors(
                    () => AtlasPass.Execute(context)));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "fixture precondition: the unallowlisted behaviour must " +
                    "refuse the avatar");
                Assert.That(amuse.HasAtlasExecuted, Is.True,
                    "the atlas pass runs behind the barrier");
                Assert.That(CountAvatarEntries(reports), Is.EqualTo(1),
                    "one avatar refusal is one console entry with both " +
                    "features on, never two");
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey.StartsWith("amuse.atlas."))
                    {
                        Assert.Fail(
                            "the atlas pass must stay silent behind the " +
                            "barrier report. It reported " +
                            simple.TitleKey + ".");
                    }
                }
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        private static int CountAvatarEntries(List<ErrorContext> reports)
        {
            var avatarEntries = 0;
            foreach (var entry in reports)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey.StartsWith("amuse.avatar."))
                {
                    avatarEntries++;
                }
            }

            return avatarEntries;
        }

        [Test]
        public void AnUnoptedAvatarWithARefusingGraphStaysSilentButStoresTheRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unopted refusing graph fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<LineRenderer>();
            var controller = new AnimatorController { name = "unallowlisted" };

            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = AvatarProcessor.ProcessAvatar(
                        root, PlatformFinishTestPlatform.Instance));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the structural pass must keep storing the refusal for " +
                    "the gated path");
                Assert.That(CountAvatarEntries(reports), Is.Zero,
                    "an avatar without the opt-in component gets no " +
                    "structural console entry");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Both feature switches are off. The structural pass still
        /// stores its refusal, but the barrier never runs a shared
        /// gate, so the refusal never reaches the console.
        /// </summary>
        [Test]
        public void ASwitchedOffAvatarWithARefusingGraphStaysSilentButStoresTheRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root =
                new GameObject("AMUSE switched-off refusing graph fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();
            var controller = new AnimatorController { name = "unallowlisted" };

            try
            {
                var serialized = new UnityEditor.SerializedObject(component);
                var switchProperty =
                    serialized.FindProperty("_alphaSeparatorEnabled");
                Assert.That(switchProperty, Is.Not.Null,
                    "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
                switchProperty.boolValue = false;
                var atlasSwitch =
                    serialized.FindProperty("_atlasingEnabled");
                Assert.That(atlasSwitch, Is.Not.Null,
                    "AmuseAvatarOptimizer._atlasingEnabled field pin");
                atlasSwitch.boolValue = false;
                serialized.ApplyModifiedProperties();

                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = AvatarProcessor.ProcessAvatar(
                        root, PlatformFinishTestPlatform.Instance));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the structural pass must keep storing the refusal for " +
                    "the gated path");
                Assert.That(CountAvatarEntries(reports), Is.Zero,
                    "an avatar with both feature switches off gets no " +
                    "structural console entry");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Only alpha separation is off, so atlasing keeps the shared
        /// gates open. The barrier reports the stored structural
        /// refusal once. The atlas pass runs behind the barrier and
        /// stays silent, because the shared gates did not pass. The
        /// mirror plugin cannot drive this: its real lifecycle
        /// refuses the tier B platform, so the direct drive injects
        /// supported facts instead.
        /// </summary>
        [Test]
        public void AnAtlasOnlyAvatarWithARefusingGraphReportsTheRefusalOnce()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root =
                new GameObject("AMUSE atlas-only refusing graph fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.EnableAtlasing(root);
            root.AddComponent<LineRenderer>();
            var controller = new AnimatorController { name = "unallowlisted" };

            try
            {
                var serialized = new UnityEditor.SerializedObject(component);
                var switchProperty =
                    serialized.FindProperty("_alphaSeparatorEnabled");
                Assert.That(switchProperty, Is.Not.Null,
                    "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
                switchProperty.boolValue = false;
                serialized.ApplyModifiedProperties();

                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmuseStructuralGraphCheck.Execute(context);

                var reports = new List<ErrorContext>();
                reports.AddRange(ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context, SupportedFacts())));
                reports.AddRange(ErrorReport.CaptureErrors(
                    () => AtlasPass.Execute(context)));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the structural pass must keep storing the refusal for " +
                    "the gated path");
                Assert.That(amuse.SharedGatesPassed, Is.False,
                    "a refusing graph must not pass the shared gates");
                Assert.That(amuse.HasAtlasExecuted, Is.True,
                    "the atlas pass runs behind the barrier");
                Assert.That(CountAvatarEntries(reports), Is.EqualTo(1),
                    "an atlas-only avatar with a refusing graph gets " +
                    "exactly one structural console entry");
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey.StartsWith("amuse.atlas."))
                    {
                        Assert.Fail(
                            "the atlas pass must stay silent behind the " +
                            "barrier report. It reported " +
                            simple.TitleKey + ".");
                    }
                }
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        // --- The vendor VRChat tier A twins ---------------------------
        //
        // One twin per tier B platform test above. Each twin runs the
        // same fixture body through AmbientPlatform.DefaultPlatform,
        // the real VRChat platform in this environment, so the vendor
        // VRChat passes of installed plugins execute against the
        // fixture. Each twin carries the VendorVRChatPlatform category
        // and pairs with its tier B base through the VendorVRChat
        // suffix rule. The descriptor carries all five VRChat base
        // layer entries, because Modular Avatar reads the FX layer
        // without a presence check on real VRChat builds. No AMUSE
        // behavior assertion lives only in this tier.

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void PlatformFinishBarrierRunsAfterAnonymousOptimizingProducerVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE NDMF phase fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                Assert.That(
                    context.GetState<ProducerProbe>().Produced,
                    Is.True,
                    "the anonymous optimizing producer did not run");
                Assert.That(
                    context.GetState<AmusePlatformFinishState>()
                        .HasExecuted,
                    Is.True,
                    "the AMUSE barrier did not run after the producer");
                Assert.That(
                    context.GetState<AmusePlatformFinishState>()
                        .HasAtlasExecuted,
                    Is.True,
                    "the production plugin registers the atlas pass, so" +
                    " it must run on the vendor VRChat platform");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void CapturePassRetainsTheHostsExactAnimatorBindingsVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE bindings capture fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var captured = context
                    .GetState<AmusePlatformFinishState>().AnimatorBindings;
                Assert.That(captured, Is.Not.Null,
                    "the capture pass did not retain the host bindings");
#if AMUSE_VRCSDK3_AVATARS
                Assert.That(captured,
                    Is.SameAs(VRChatPlatformAnimatorBindings.Instance),
                    "AMUSE did not retain the exact VRChat host binding"
                    + " reference through the vendor passes");
#endif
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void TheBarrierStillExecutesAlongsideTheNewCapturePassVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE two-pass fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True,
                    "adding the capture pass suppressed the existing"
                    + " barrier pass under the vendor passes");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void AnimatorServicesContextIsInactiveOnceTheAmusePassesHaveRunVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE post-barrier lifecycle fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var observer = context.GetState<ObserverProbe>();
                Assert.That(observer.ContextWasInactive, Is.True,
                    "AnimatorServicesContext was still active after the"
                    + " AMUSE PlatformFinish passes, so AMUSE left the"
                    + " extension scope open under the vendor passes");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void RetainedAnimatorBindingsRemainOperationalAfterDeactivationVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE retained bindings operability fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var observer = context.GetState<ObserverProbe>();
                Assert.That(observer.RetainedBindingsOperable, Is.True,
                    "the retained bindings did not answer the narrowest"
                    + " non-mutating read after deactivation under the"
                    + " vendor passes");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void RealBuildReachesTheLifecycleGateWithoutTrippingTheInactivityInvariantVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var armed = SyntheticPluginScope.Arm();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE correct-placement control fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            AttachVendorVrChatBaseLayers(root, null);

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, AmbientPlatform.DefaultPlatform);
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.HasExecuted, Is.True,
                    "the barrier did not run to completion under the"
                    + " vendor passes");
                Assert.That(amuse.Lifecycle, Is.Not.Null);
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "the vendor passes must not be recorded as an"
                    + " avatar animation refusal");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void AnUnoptedAvatarWithARefusingGraphStaysSilentButStoresTheRefusalVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE unopted refusing graph fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<LineRenderer>();
            var controller = new AnimatorController
                { name = "unallowlisted vendor VRChat" };

            try
            {
                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;
                AttachVendorVrChatBaseLayers(root, controller);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = AvatarProcessor.ProcessAvatar(
                        root, AmbientPlatform.DefaultPlatform));
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the structural pass must keep storing the refusal"
                    + " under the vendor passes");
                Assert.That(CountAvatarEntries(reports), Is.Zero,
                    "an avatar without the opt-in component gets no"
                    + " structural console entry under the vendor"
                    + " passes");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        [Test]
        [Category(VendorVrChatTierGate.TierACategory)]
        public void ASwitchedOffAvatarWithARefusingGraphStaysSilentButStoresTheRefusalVendorVRChat()
        {
            VendorVrChatTierGate.RequireInstalledVrcSdkPackages();
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE switched-off refusing graph fixture vendor VRChat");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var component =
                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();
            var controller = new AnimatorController
                { name = "unallowlisted vendor VRChat" };

            try
            {
                var serialized = new UnityEditor.SerializedObject(component);
                var switchProperty =
                    serialized.FindProperty("_alphaSeparatorEnabled");
                Assert.That(switchProperty, Is.Not.Null,
                    "AmuseAvatarOptimizer._alphaSeparatorEnabled field pin");
                switchProperty.boolValue = false;
                var atlasSwitch =
                    serialized.FindProperty("_atlasingEnabled");
                Assert.That(atlasSwitch, Is.Not.Null,
                    "AmuseAvatarOptimizer._atlasingEnabled field pin");
                atlasSwitch.boolValue = false;
                serialized.ApplyModifiedProperties();

                controller.AddLayer("L0");
                var state = controller.layers[0].stateMachine.AddState("S0");
                var behaviour = AttachProbeBehaviour(state);
                Assert.That(behaviour, Is.Not.Null,
                    "fixture precondition: Unity did not attach the probe behaviour");

                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;
                AttachVendorVrChatBaseLayers(root, controller);

                BuildContext context = null;
                var reports = ErrorReport.CaptureErrors(
                    () => context = AvatarProcessor.ProcessAvatar(
                        root, AmbientPlatform.DefaultPlatform));
                Assert.That(context, Is.Not.Null,
                    "the vendor VRChat build did not complete");

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal, Is.EqualTo(
                        AvatarAnimationRefusal.UnrecognizedStateMachineBehaviour),
                    "the structural pass must keep storing the refusal"
                    + " under the vendor passes");
                Assert.That(CountAvatarEntries(reports), Is.Zero,
                    "an avatar with both feature switches off gets no"
                    + " structural console entry under the vendor"
                    + " passes");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Fills the fixture descriptor with the VRChat shape: all
        /// five base layer entries, Base through FX, exactly as the
        /// VRChat SDK default fills a real descriptor, and the three
        /// special layer entries when the descriptor carries none.
        /// The Base entry keeps the given controller when the fixture
        /// owns one. Modular Avatar reads the FX layer without a
        /// presence check on real VRChat builds, so a fixture without
        /// every entry fails for the fixture shape and not for the
        /// product.
        /// </summary>
        private static void AttachVendorVrChatBaseLayers(
            GameObject root, RuntimeAnimatorController baseController)
        {
#if AMUSE_VRCSDK3_AVATARS
            var descriptor = root.GetComponent<
                VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
            descriptor.customizeAnimationLayers = true;
            descriptor.baseAnimationLayers = new[]
            {
                new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor
                    .CustomAnimLayer
                {
                    type = VRC.SDK3.Avatars.Components
                        .VRCAvatarDescriptor.AnimLayerType.Base,
                    animatorController = baseController,
                    isDefault = baseController == null,
                    isEnabled = baseController != null,
                },
                VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                    .VRCAvatarDescriptor.AnimLayerType.Additive),
                VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                    .VRCAvatarDescriptor.AnimLayerType.Gesture),
                VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                    .VRCAvatarDescriptor.AnimLayerType.Action),
                VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                    .VRCAvatarDescriptor.AnimLayerType.FX),
            };
            if (descriptor.specialAnimationLayers == null)
            {
                descriptor.specialAnimationLayers = new[]
                {
                    VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                        .VRCAvatarDescriptor.AnimLayerType.Sitting),
                    VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                        .VRCAvatarDescriptor.AnimLayerType.TPose),
                    VendorVrChatDefaultLayer(VRC.SDK3.Avatars.Components
                        .VRCAvatarDescriptor.AnimLayerType.IKPose),
                };
            }
#endif
        }

#if AMUSE_VRCSDK3_AVATARS
        private static VRC.SDK3.Avatars.Components.VRCAvatarDescriptor
            .CustomAnimLayer VendorVrChatDefaultLayer(
                VRC.SDK3.Avatars.Components.VRCAvatarDescriptor
                    .AnimLayerType type)
        {
            return new VRC.SDK3.Avatars.Components.VRCAvatarDescriptor
                .CustomAnimLayer
                {
                    type = type,
                    isDefault = true,
                    isEnabled = false,
                };
        }
#endif

        [Test]
        public void BehaviourFreeCommittedGraphIsNotRefused()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE clean committed graph fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var controller = new AnimatorController { name = "clean" };
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0");
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                fixture = AddVerifiedOpaqueRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "a behaviour-free committed graph must not be refused");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "renderer analysis must continue past an admitted graph");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void AnimatedRendererWithUnattestedMaterialsRefusesAsSemanticsUnknown()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unattested materials fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material swap = null;

            try
            {
                fixture = AddAnalyzableRenderer(root);
                swap = VerifiedOpaqueMaterial();
                controller = AddAnimatedMaterialAssignment(root, swap, out clip);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                // The stand-in current material and the stand-in swap both
                // fail real selection, so both become Unsupported sentinels
                // and the renderer's one slot refuses as semantics-unknown.
                // Per-slot narrowing must not convert that into proof.
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(0),
                    "a renderer whose every slot refused keeps the " +
                    "refused accounting, not the analyzed one");
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "an unattested material must refuse as unknown " +
                    "semantics, not as a closure failure");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .MaterialDependencyClosureFailed),
                    Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (swap != null) Object.DestroyImmediate(swap);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void LockedMaterialWithUnresolvableOriginalRefusesByName()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE locked unresolvable fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            Material locked = null;

            try
            {
                controller = new AnimatorController { name = "locked-fake-guid" };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0");
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                fixture = AddAnalyzableRenderer(root);
                locked = LockedMaterial();
                locked.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderTagName,
                    ".poiyomi/Poiyomi Toon");
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName,
                    "ffffffffffffffffffffffffffffffff");
                fixture.Renderer.sharedMaterials = new[] { locked };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.EqualTo(1),
                    "a recognized locked material whose original shader " +
                    "GUID resolves to nothing must refuse by name");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.Zero,
                    "the named refusal replaces the generic destination, " +
                    "it does not stack on it");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (locked != null) Object.DestroyImmediate(locked);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void LockedMaterialWithUnattestedOriginalRefusesByName()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE locked unattested fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            Material locked = null;

            try
            {
                // The named original resolves to a real stand-in shader
                // asset, so this case exercises the attestation pins, not
                // the resolution step. No stand-in passes the pinned
                // Poiyomi identity, which is exactly the unattested
                // direction.
                var original = Shader.Find(LockedOriginalStandInShaderName);
                Assert.That(original, Is.Not.Null,
                    $"'{LockedOriginalStandInShaderName}' must import.");
                Assert.That(
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        original, out var originalGuid, out long _),
                    Is.True);

                controller = new AnimatorController { name = "locked-unattested" };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0");
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                fixture = AddAnalyzableRenderer(root);
                locked = LockedMaterial();
                locked.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderTagName,
                    ".poiyomi/Poiyomi Toon");
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName,
                    originalGuid);
                fixture.Renderer.sharedMaterials = new[] { locked };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.EqualTo(1),
                    "a recognized locked material whose original shader " +
                    "fails the pinned identity must refuse by name");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (locked != null) Object.DestroyImmediate(locked);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void
            APlayPathBuildAdmitsALockedMaterialAndOpensTheWindowWithoutAnyVendor()
        {
            // The fixture disables asset saving like every sibling
            // fixture here: nothing the build persists becomes asset
            // content, so NDMF's own cleanup destroys no asset-backed
            // content. The window's in-memory clone survives to the
            // drive's close inside the build, which is the production
            // shape. AAO is disabled for the fixture like every
            // full-window build: its Optimizing passes rewrite
            // serialized state on this test platform and would poison
            // the fixtures after this one.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE play admission fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            Material locked = null;
            var consentSubjects = new List<string>();

            // Mid-window facts, recorded inside the drive before the
            // close: the close destroys the clone, so the open-window
            // shape cannot be read from the post-build state.
            var midWindowConsentGranted = false;
            var midWindowOpenPairCount = 0;
            var midWindowPairHeldClone = false;
            var midWindowSlotHeldClone = false;
            var midWindowRestoreMismatchCount = -1;

            try
            {
                TransientUnlockTestKnobs.DisableAaoForFixture();
                // Stand-in pair. Proves window mechanics, not original identity. (2026-11-10)
                TransientUnlockTestKnobs.OriginalAttestation = _ => true;
                fixture = AddAnalyzableRenderer(root);
                locked = TransientUnlockTestLifecycle
                    .LockedMaterialWithOriginal(
                        "PlayAdmissionCape",
                        "Hidden/Alrauna/AmuseTests/PoiyomiSemanticTest");
                fixture.Renderer.sharedMaterials = new[] { locked };

                // The drive runs inside the probe plugin's active animator
                // scope, which is the production shape the swap-in's
                // animation index requires, and it completes that shape:
                // after the barrier it runs the window close on the same
                // context, the way the production close pass runs inside
                // the same build. The injected original-shader
                // attestation stands in for a machine whose original
                // resolves and passes; no vendor readiness answer exists
                // anywhere. The recording presenter proves the admitted
                // window never asks for consent.
                BarrierUnderActiveExtensionProbePlugin.Drive = context =>
                {
                    SeedRetainedHostBindings(context);
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(
                            buildPath: AmuseBuildPath.ApplyOnPlay),
                        VerifiedLilToonTestSeams
                            .SelectVerifiedFixtureRequest,
                        VerifiedLilToonTestSeams
                            .CaptureVerifiedFixtureMaterials,
                        VerifiedLilToonTestSeams.VerifiedAlphaOnly,
                        consentPresenter: subjects =>
                        {
                            consentSubjects.AddRange(subjects);
                            return true;
                        },
                        lockedOriginalAttestation: TransientUnlockTestKnobs
                            .OriginalAttestation);

                    // The production shape: the close runs on the same
                    // build, after the barrier, so the clone never
                    // survives ProcessAvatar into NDMF's cleanup.
                    // The close destroys the clone, so the drive records
                    // the open-window facts first.
                    var window =
                        context.GetState<TransientUnlockWindowState>();
                    midWindowConsentGranted = window.ConsentGranted;
                    midWindowOpenPairCount = window.OpenPairs.Count;
                    midWindowPairHeldClone =
                        midWindowOpenPairCount > 0 &&
                        window.OpenPairs[0].UnlockedClone != null;
                    midWindowSlotHeldClone =
                        midWindowPairHeldClone &&
                        fixture.Renderer != null &&
                        fixture.Renderer.sharedMaterials.Length > 0 &&
                        fixture.Renderer.sharedMaterials[0] ==
                            window.OpenPairs[0].UnlockedClone;
                    midWindowRestoreMismatchCount = context
                        .GetState<AmusePlatformFinishState>()
                        .SlotRefusalCount(
                            AlphaSeparationSlotRefusal
                                .TransientUnlockRestoreMismatch);

                    TransientUnlockWindowClose.Execute(context);
                };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestActiveExtensionPlatform.Instance);
                var probe = context.GetState<ActiveExtensionBarrierProbe>();
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(probe.Ran, Is.True, "the probe pass did not run");
                Assert.That(probe.Failure, Is.Null,
                    "the barrier threw: " + probe.Failure);
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));

                // The play path admits the locked material: no vendor
                // readiness is consulted anywhere, so the renderer
                // analyzes on the swapped world.
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.Zero,
                    "the injected attestation stands in for a ready " +
                    "original");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "the admitted renderer must analyze");

                // The window opened and the locked material took its
                // in-memory restore: one open pair whose clone held the
                // slot, with no vendor call and no restore mismatch. The
                // drive recorded these facts before the close, because
                // the close destroys the clone.
                var window =
                    context.GetState<TransientUnlockWindowState>();
                Assert.That(midWindowConsentGranted, Is.True,
                    "the play path must grant the window without a " +
                    "vendor");
                Assert.That(midWindowOpenPairCount, Is.EqualTo(1),
                    "the locked material must be admitted into the " +
                    "window");
                Assert.That(midWindowPairHeldClone, Is.True,
                    "the admitted pair must hold its restored clone");
                Assert.That(midWindowSlotHeldClone, Is.True,
                    "the swapped slot must hold the restored clone");
                Assert.That(midWindowRestoreMismatchCount, Is.Zero,
                    "the in-memory restore must verify with no vendor");
                Assert.That(
                    consentSubjects,
                    Is.Empty,
                    "an admitted play build adds no consent subject of " +
                    "any kind");

                // The post-close shape: the close reverted the pair on
                // the same build, so the window holds zero open pairs
                // and the slot is back on the locked original.
                Assert.That(window.OpenPairs, Is.Empty,
                    "the drained window holds zero open pairs");
                Assert.That(fixture.Renderer.sharedMaterials[0],
                    Is.EqualTo(locked),
                    "the close must return the slot to the locked " +
                    "original");
            }
            finally
            {
                BarrierUnderActiveExtensionProbePlugin.Drive = null;
                TransientUnlockTestKnobs.RestoreAaoAfterFixture();
                if (fixture.Renderer != null)
                {
                    // Detach the slot array first: the teardown destroys
                    // scene and runtime objects only.
                    fixture.Renderer.sharedMaterials =
                        System.Array.Empty<Material>();
                }

                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (locked != null) Object.DestroyImmediate(locked);
            }
        }

        [Test]
        public void LockedMaterialMissingOriginalKeepsOrphanRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE locked no original fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            Material locked = null;

            try
            {
                controller = new AnimatorController { name = "locked-orphan" };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0");
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                fixture = AddAnalyzableRenderer(root);
                locked = LockedMaterial();
                locked.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName, 1f);
                fixture.Renderer.sharedMaterials = new[] { locked };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "a locked serialization that names no original shader " +
                    "stays on the 2026-09-19 orphan refusal");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (locked != null) Object.DestroyImmediate(locked);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void UnlockedMaterialWithStaleTagsKeepsOrphanRefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE stale tags fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            Material stale = null;

            try
            {
                controller = new AnimatorController { name = "stale-tags" };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0");
                root.AddComponent<Animator>().runtimeAnimatorController = controller;
                fixture = AddAnalyzableRenderer(root);
                stale = LockedMaterial();
                stale.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName, 0f);
                stale.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderTagName,
                    ".poiyomi/Poiyomi Toon");
                stale.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName,
                    "ffffffffffffffffffffffffffffffff");
                fixture.Renderer.sharedMaterials = new[] { stale };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "the optimizer flag is off, so the stale tags are " +
                    "never lock evidence and the orphan refusal stands");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (stale != null) Object.DestroyImmediate(stale);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void VerifiedFixture_AnimatedSwapToTransparentMaterialRemovesOpacity()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var control = new GameObject("AMUSE admitted opaque reassertion");
            var swapped = new GameObject("AMUSE admitted transparent swap");
            var controlFixture = default(AnalyzableRendererFixture);
            var swappedFixture = default(AnalyzableRendererFixture);
            AnimatorController controlController = null;
            AnimatorController swappedController = null;
            AnimationClip controlClip = null;
            AnimationClip swappedClip = null;
            Material transparent = null;

            try
            {
                // The public project cannot publish vendor shader source assets.
                // This uses the already-accepted schema-complete Poiyomi fixture
                // and substitutes only source attestation/verified interpretation;
                // graph enumeration, clip observation, closure, slot admission,
                // resolution, classification, and intersection remain real.
                controlFixture = AddVerifiedOpaqueRenderer(control);
                controlController = AddAnimatedMaterialAssignment(
                    control, controlFixture.Material, out controlClip);

                swappedFixture = AddVerifiedOpaqueRenderer(swapped);
                transparent = VerifiedTransparentMaterial();
                swappedController = AddAnimatedMaterialAssignment(
                    swapped, transparent, out swappedClip);

                var controlState = ExecuteVerifiedPlatformFinish(control);
                var swappedState = ExecuteVerifiedPlatformFinish(swapped);

                Assert.That(controlState.AnimatorBindings,
                    Is.SameAs(GenericPlatformAnimatorBindings.Instance));
                Assert.That(controlState.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(controlState.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(controlState.OpaqueCandidateTriangleCount,
                    Is.GreaterThan(0),
                    "the same orchestration route proved no opaque control");

                Assert.That(swappedState.AnimatorBindings,
                    Is.SameAs(GenericPlatformAnimatorBindings.Instance));
                Assert.That(swappedState.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(swappedState.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(swappedState.OpaqueCandidateTriangleCount, Is.Zero,
                    "a face opaque only in the current state must not be counted");

                Assert.That(
                    AnimationUtility.GetObjectReferenceCurveBindings(controlClip),
                    Has.Length.EqualTo(1));
                Assert.That(
                    AnimationUtility.GetObjectReferenceCurveBindings(swappedClip)[0]
                        .propertyName,
                    Is.EqualTo("m_Materials.Array.data[0]"),
                    "the production-entry theorem lost the real material binding");
            }
            finally
            {
                DisposeAnalyzableRenderer(controlFixture);
                DisposeAnalyzableRenderer(swappedFixture);
                if (transparent != null) Object.DestroyImmediate(transparent);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(control, controlController);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(swapped, swappedController);
                Object.DestroyImmediate(control);
                Object.DestroyImmediate(swapped);
                if (controlClip != null) Object.DestroyImmediate(controlClip);
                if (swappedClip != null) Object.DestroyImmediate(swappedClip);
                if (controlController != null)
                    DestroyControllerGraph(controlController);
                if (swappedController != null)
                    DestroyControllerGraph(swappedController);
            }
        }

        /// <summary>
        /// F-1. An object-reference curve on this renderer whose property name
        /// could address a proof-relevant material property is unsupported
        /// syntax and must refuse. The approved design's fail-closed rule is
        /// deliberately broader than what Unity's own binding generator emits:
        /// clips are authored and rewritten by many tools, and AMUSE reads
        /// whatever the committed graph holds.
        /// <para>
        /// This asserts nothing about whether Unity applies such a curve at
        /// runtime. That is exactly the point: it is unproven, so the binding
        /// must not be silently classified irrelevant while a texture the proof
        /// depends on could be reassigned underneath it.
        /// </para>
        /// </summary>
        [Test]
        public void RuntimeStateIntegration_ObjectCurveNamingProofRelevantTextureRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE object-curve material property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Texture2D swapped = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                swapped = new Texture2D(1, 1);
                controller = AddAnimatedObjectReference(
                    root, "material._MainTex", swapped, out clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                // Preconditions. Without these the refusal below could hold for
                // a reason unrelated to the rule under test.
                Assert.That(evidence.Clips, Has.Count.EqualTo(1));
                var objects = evidence.Clips[0].ObjectBindings;
                Assert.That(objects, Has.Count.EqualTo(1),
                    "the authored curve was not captured as an object binding");
                Assert.That(objects[0].PropertyName,
                    Is.EqualTo("material._MainTex"));
                Assert.That(objects[0].Path, Is.Empty,
                    "the binding must target the analyzed renderer's own path");
                Assert.That(
                    LiveAnimationObservation.TryParseMaterialSlotBinding(
                        objects[0].PropertyName, out _),
                    Is.False,
                    "the fixture must not be a material-slot swap binding");
                Assert.That(
                    RequestedTextureProperties(evidence.AlphaRelevanceRequest),
                    Contains.Item("_MainTex"),
                    "_MainTex is not proof-relevant in the alpha relevance " +
                    "request, so this fixture proves nothing about relevant syntax");

                Assert.That(
                    result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal
                        .UnrecognizedAnimatedMaterialBinding),
                    "an object-reference curve naming a proof-relevant texture " +
                    "property was silently treated as irrelevant");
                Assert.That(result.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (swapped != null) Object.DestroyImmediate(swapped);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// The mip conjunction reaching the production build handoff. Slot 0's
        /// single triangle lies wholly inside a texel that is exactly one at mip 0
        /// and below one at mip 1, so a mip-0-only build implementation would report
        /// TWO opaque candidates. Slot 1 is uniformly opaque at every level and must
        /// still prove, so the expected answer is exactly ONE - which distinguishes
        /// the conjunction from both a mip-0-only implementation and a blanket
        /// failure of texture-backed build analysis.
        /// </summary>
        [Test]
        public void RuntimeStateIntegration_ALowerMipPreventsAMipZeroOnlyOpaqueProof()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE build lower mip");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Mesh mesh = null;
            Material blockedMaterial = null;
            Material controlMaterial = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                // Inside the try: if folder creation or the first import throws, the
                // root GameObject and any partially created folder are still
                // released by the finally below.
                if (!AssetDatabase.IsValidFolder(LowerMipTempFolder))
                {
                    AssetDatabase.CreateFolder("Assets", "AmuseTests_BuildLowerMip");
                }

                var blocked = ImportLowerMipTexture(
                    "odd_boundary", OddBoundaryAlphaPixels());
                var control = ImportLowerMipTexture(
                    "uniform_opaque", UniformOpaqueAlphaPixels());

                // Causal preconditions. Without these the final count could be right
                // for the wrong reason.
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(blocked, out _), Is.True,
                    "The blocked texture must have a resolvable source identity.");
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(control, out _), Is.True,
                    "The control texture must have a resolvable source identity.");

                Assert.That(
                    UnityAlphaFieldEvidence.TryCapture(
                        blocked, TextureChannel.Alpha, 1.0f,
                        AlphaPolicyBounds.Inert, out _, out var blockedChain, out _),
                    Is.True);
                Assert.That(
                    blockedChain.Count, Is.EqualTo(blocked.mipmapCount),
                    "Every declared mip must be captured.");
                Assert.That(
                    blockedChain[0].GetAlpha(4, 0), Is.EqualTo(255),
                    "Precondition: mip 0 alone would prove slot 0's triangle opaque.");
                Assert.That(
                    blockedChain[1].GetAlpha(2, 0), Is.Not.EqualTo(255),
                    "Precondition: the mip-1 texel covering it is not opaque.");

                Assert.That(
                    UnityAlphaFieldEvidence.TryCapture(
                        control, TextureChannel.Alpha, 1.0f,
                        AlphaPolicyBounds.Inert, out _, out var controlChain, out _),
                    Is.True);
                for (var level = 0; level < controlChain.Count; level++)
                {
                    Assert.That(
                        controlChain[level].IsFullyOpaque, Is.True,
                        "Control level " + level + " must be opaque at every level.");
                }

                mesh = BuildLowerMipBuildMesh();
                blockedMaterial = SampledAlphaMaterial(blocked);
                controlMaterial = SampledAlphaMaterial(control);

                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { blockedMaterial, controlMaterial };

                // One layer, one clip, animating something unrelated to alpha, as
                // CaptureVerifiedRuntimeStateEvidence requires.
                controller = AddAnimatedObjectReference(
                    root, "m_ProbeAnchor", root.transform, out clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, renderer, out var evidence);

                Assert.That(
                    evidence.AdmittedMaterials, Has.Count.EqualTo(2),
                    "Evidence closure must have admitted both slots.");
                Assert.That(
                    result.Refusal, Is.EqualTo(RendererAnalysisRefusal.None),
                    "The analysis must not refuse; the proof must fail on evidence.");

                Assert.That(
                    result.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "Exactly one: the uniformly opaque control proves, and the "
                    + "odd-boundary triangle does not. A mip-0-only implementation "
                    + "would report two.");
            }
            finally
            {
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (blockedMaterial != null) Object.DestroyImmediate(blockedMaterial);
                if (controlMaterial != null) Object.DestroyImmediate(controlMaterial);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
                if (AssetDatabase.IsValidFolder(LowerMipTempFolder))
                {
                    AssetDatabase.DeleteAsset(LowerMipTempFolder);
                }
            }
        }

        /// <summary>
        /// Task 3 build regression. The fixture stores desktop acceptance
        /// on the optimizer through its serialized field and runs the
        /// real barrier under Forced On quality. The authored capture
        /// records level one as eligible but not anisotropic, so the
        /// proof's anisotropy can come only from the captured sampling
        /// policy. Before the policy integration the barrier resolved
        /// with the conservative desktop policy and no opaque candidate
        /// appeared; that RED was observed on 2026-10-11. The build now
        /// captures the stored desktop acceptance, the opaque-half
        /// triangle proves, and the transparent half stays unproven.
        /// </summary>
        [Test]
        public void DesktopAcceptanceProvesTheMixedFieldOpaqueHalfUnderForcedOnQuality()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var savedFiltering = UnityEngine.QualitySettings.anisotropicFiltering;
            var root = new GameObject("AMUSE desktop acceptance mixed field");
            Mesh mesh = null;
            Material material = null;

            try
            {
                // The selector admits desktop acceptance only for the
                // Windows target. The dev editor builds for Windows, and
                // this fixture must say so instead of guessing.
                Assert.That(
                    EditorUserBuildSettings.activeBuildTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64),
                    "the dev editor must hold the Windows build target for " +
                    "this desktop acceptance fixture to prove anything");

                var optimizer = root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var serialized = new SerializedObject(optimizer);
                serialized.FindProperty("_acceptDesktopAnisotropyDifferences")
                    .boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                EnsureSamplingPolicyFolder();

                var mixed = ImportMixedHalfTexture(
                    "mixed_halves", MixedHalfAlphaPixels());

                // Causal preconditions. The texture must be a mixed field
                // with one opaque half and one nonopaque half, captured as
                // authored level one: eligible, but not anisotropic.
                AssertMixedHalfTexturePreconditions(mixed);

                mesh = MixedHalfMesh();
                material = SampledAlphaMaterial(mixed);
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                // Forced On quality: the proof must ride the captured
                // policy, never the editor's quality mode.
                UnityEngine.QualitySettings.anisotropicFiltering =
                    UnityEngine.AnisotropicFiltering.ForceEnable;

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.HasSamplingPolicy, Is.True,
                    "the barrier must capture a sampling policy for the " +
                    "desktop target");
                Assert.That(amuse.SamplingTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64));
                Assert.That(amuse.SamplingPolicy,
                    Is.EqualTo(AlphaSamplingPolicy.AcceptedNonAnisotropic),
                    "stored desktop acceptance must select the accepted " +
                    "policy");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "exactly the opaque-half triangle may become an " +
                    "opaque candidate: zero means the stored desktop " +
                    "acceptance did not reach the proof, and two means " +
                    "the transparent half converted");
            }
            finally
            {
                UnityEngine.QualitySettings.anisotropicFiltering =
                    savedFiltering;
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (material != null) Object.DestroyImmediate(material);
                if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
                {
                    AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
                }
            }
        }

        /// <summary>
        /// Task 4 end-to-end regression. The fixture leaves desktop
        /// acceptance false and runs the real barrier under Forced On
        /// quality. The mixed-half slot cannot prove its transparent
        /// half, so the build refuses the slot with the designed
        /// AnisotropyDifferences cause. The NDMF console must carry
        /// exactly one report. The report names the renderer, the slot
        /// index, and the acceptance toggle, so a user can act on it.
        /// </summary>
        [Test]
        public void AnisotropyDifferencesRefusalReportsToNdmfConsole()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var savedFiltering = UnityEngine.QualitySettings.anisotropicFiltering;
            var root = new GameObject("AMUSE anisotropy reporting test");
            Mesh mesh = null;
            Material material = null;

            try
            {
                Assert.That(
                    EditorUserBuildSettings.activeBuildTarget,
                    Is.EqualTo(BuildTarget.StandaloneWindows64));

                var optimizer = root.AddComponent<
                    Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);

                // Acceptance stays false (the default):
                var serialized = new SerializedObject(optimizer);
                serialized.FindProperty("_acceptDesktopAnisotropyDifferences")
                    .boolValue = false;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                EnsureSamplingPolicyFolder();
                var mixed = ImportMixedHalfTexture(
                    "aniso_console_report", MixedHalfAlphaPixels());
                mesh = MixedHalfMesh();
                material = SampledAlphaMaterial(mixed);

                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                UnityEngine.QualitySettings.anisotropicFiltering =
                    UnityEngine.AnisotropicFiltering.ForceEnable;

                var errors = ErrorReport.CaptureErrors(() =>
                {
                    var context = AvatarProcessor.ProcessAvatar(
                        root, TestGenericPlatform.Instance);
                    SeedRetainedHostBindings(context);
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly);
                });

                var anisoReports = new List<ErrorContext>();
                foreach (var entry in errors)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey == "amuse.slotSeparation.AnisotropyDifferences")
                    {
                        anisoReports.Add(entry);
                    }
                }

                Assert.That(
                    anisoReports, Has.Count.EqualTo(1),
                    "NDMF console must receive exactly one AnisotropyDifferences report");
                var message = anisoReports[0].TheError.ToMessage();
                Assert.That(message, Does.Contain(renderer.gameObject.name));
                Assert.That(message, Does.Contain("slot 0"));
                Assert.That(message, Does.Contain("anisotropic sampling"),
                    "the console description must name the anisotropic " +
                    "sampling cause");
                // NDMF renders the hint outside ToMessage, so the
                // actionable toggle guidance is checked through the
                // formatted hint of the same report entry.
                var hint = ((SimpleError)anisoReports[0].TheError)
                    .FormatHint();
                Assert.That(hint, Is.Not.Null);
                Assert.That(hint, Does.Contain(
                    "Accept Desktop Anisotropy Differences"));
            }
            finally
            {
                UnityEngine.QualitySettings.anisotropicFiltering = savedFiltering;
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (material != null) Object.DestroyImmediate(material);
                if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
                {
                    AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
                }
            }
        }

        /// <summary>
        /// The folder the mixed-half fixtures import their textures into.
        /// The importing test creates it and deletes it in its finally.
        /// </summary>
        internal const string SamplingPolicyTempFolder =
            "Assets/AmuseTests_BuildSamplingPolicy";

        /// <summary>Creates the mixed-half fixture folder on demand, so
        /// every consumer owns one import call instead of one folder
        /// recipe.</summary>
        internal static void EnsureSamplingPolicyFolder()
        {
            if (!AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_BuildSamplingPolicy");
            }
        }

        /// <summary>Deletes the mixed-half fixture folder and every
        /// imported asset inside it.</summary>
        internal static void DeleteSamplingPolicyFolder()
        {
            if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
            {
                AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
            }
        }

        /// <summary>
        /// 8x8 with a fully opaque left half and a fully nonopaque right
        /// half, split at the exact midline. Both fixture triangles sit
        /// well inside one half, away from the bilinear boundary.
        /// </summary>
        internal static Color32[] MixedHalfAlphaPixels()
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] = new Color32(
                        64, 32, 16, (byte)(x < 4 ? 255 : 0));
                }
            }

            return pixels;
        }

        /// <summary>
        /// Imports an 8x8 non-readable RGBA32 asset with Bilinear/Clamp
        /// sampling and authored anisotropy level one - the mixed-field
        /// shape the proof must tell apart by policy alone. The default
        /// import carries no mip chain, so the authored level one is the
        /// only level; the mipmap-enabled variant keeps the same base
        /// level and lets the importer derive every later mip. The folder
        /// is created by the caller and deleted in its finally.
        /// </summary>
        internal static Texture2D ImportMixedHalfTexture(
            string name, Color32[] pixels, bool withMipmaps = false)
        {
            var path = SamplingPolicyTempFolder + "/" + name + ".png";
            return TestTextureImport.WritePng(
                path, 8, 8, pixels, importer =>
                {
                    importer.mipmapEnabled = withMipmaps;
                    importer.isReadable = false;
                    importer.textureCompression =
                        TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Bilinear;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.mipMapBias = 0f;
                    importer.anisoLevel = 1;
                    importer.streamingMipmaps = false;
                });
        }

        /// <summary>
        /// The mixed-half texture's causal preconditions: authored level
        /// one stays eligible and non-anisotropic, so only the captured
        /// policy can widen or keep the proof footprint, and the field
        /// holds an exactly opaque left half against an exactly
        /// nonopaque right half.
        /// </summary>
        internal static void AssertMixedHalfTexturePreconditions(
            Texture2D mixed)
        {
            Assert.That(
                UnityTextureEvidence.TryGetSampling(mixed, out var authored),
                Is.True);
            Assert.That(
                authored.ForceAnisotropyEligible, Is.True,
                "authored level one must stay eligible so only the " +
                "captured policy can widen or keep the footprint");
            Assert.That(
                authored.Aniso, Is.EqualTo(TextureAnisoMode.None),
                "authored level one must capture as non-anisotropic, " +
                "or the quality mode would decide the proof");
            Assert.That(
                UnityAlphaFieldEvidence.TryCapture(
                    mixed, TextureChannel.Alpha, 1.0f,
                    AlphaPolicyBounds.Inert, out _, out var chain, out _),
                Is.True);
            Assert.That(
                chain.Count, Is.EqualTo(mixed.mipmapCount),
                "every declared mip must be captured.");
            Assert.That(
                chain[0].GetAlpha(0, 0), Is.EqualTo(255),
                "Precondition: the left half is fully opaque.");
            Assert.That(
                chain[0].GetAlpha(7, 0), Is.EqualTo(0),
                "Precondition: the right half is fully nonopaque.");
        }

        /// <summary>
        /// One submesh, two triangles. Submesh 0: the opaque-half triangle
        /// spans u in [0.125, 0.25] and v in [0.25, 0.5]. The transparent-
        /// half triangle spans u in [0.75, 0.875] and v in [0.25, 0.5].
        /// </summary>
        internal static Mesh MixedHalfMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(2f, 0f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(2f, 1f, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0.125f, 0.25f),
                new Vector2(0.25f, 0.25f),
                new Vector2(0.125f, 0.5f),
                new Vector2(0.75f, 0.25f),
                new Vector2(0.875f, 0.25f),
                new Vector2(0.75f, 0.5f)
            };
            mesh.subMeshCount = 1;
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            return mesh;
        }

        /// <summary>
        /// F-1 negative control. Being an object-reference binding is not by
        /// itself a refusal; only one whose property name could address a
        /// proof-relevant material property is. Without this control the fix
        /// could degenerate into refusing every renderer carrying any object
        /// curve, which would be a large silent coverage loss rather than a
        /// proof.
        /// </summary>
        [Test]
        public void RuntimeStateIntegration_UnrelatedObjectCurveRemainsAnalyzable()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unrelated object curve");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedObjectReference(
                    root, "m_ProbeAnchor", root.transform, out clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].ObjectBindings,
                    Has.Count.EqualTo(1),
                    "the control curve was not captured, so it controls nothing");
                Assert.That(
                    evidence.Clips[0].ObjectBindings[0].PropertyName,
                    Is.EqualTo("m_ProbeAnchor"));

                Assert.That(
                    result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None),
                    "an object binding that cannot name a proof-relevant " +
                    "material property was refused anyway");
                Assert.That(
                    result.OpaqueCandidateTriangleCount, Is.GreaterThan(0),
                    "the control proved no opacity, so it cannot show the " +
                    "refusal above was caused by the property name");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// F-2. Indexed material-property syntax exposes a genuinely
        /// proof-relevant property but cannot be mapped to a slot, so the
        /// pipeline must refuse. Task 11 pins the classifier's answer; this pins
        /// the production barrier actually consuming it, which nothing did.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_IndexedMaterialPropertySyntaxRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE indexed material property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedFloatProperty(
                    root, "material[0]._AlphaForceOpaque", 1f, out clip);

                // Preconditions, read before the build commits the graph.
                var evidence = CaptureVerifiedRuntimeStateEvidence(
                    root, fixture.Renderer);

                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Count.EqualTo(1));
                var binding = evidence.Clips[0].FloatBindings[0];
                Assert.That(binding.PropertyName,
                    Is.EqualTo("material[0]._AlphaForceOpaque"));
                Assert.That(
                    evidence.AlphaRelevanceRequest.ScalarProperties,
                    Contains.Item("_AlphaForceOpaque"),
                    "the fixture property is not proof-relevant, so the " +
                    "refusal would prove nothing about relevant syntax");
                Assert.That(
                    UnityAnimationEvidenceCapture.ResolveProofRelevant(
                        binding,
                        string.Empty,
                        evidence.AlphaRelevanceRequest,
                        out _),
                    Is.EqualTo(ProofRelevantBindingResolution
                        .UnrecognizedMaterialBinding),
                    "the fixture no longer produces the classifier result this " +
                    "test exists to carry into the pipeline");

                var amuse = ExecuteVerifiedPlatformFinish(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .UnrecognizedAnimatedMaterialBinding),
                    Is.EqualTo(1),
                    "the production barrier did not refuse unmappable " +
                    "material-property syntax");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// F-3, mirrored direction. Admitted resolutions are ordered
        /// current-first, so a renderer whose current material is transparent and
        /// whose animated swap is opaque presents the opaque state <em>last</em>.
        /// An implementation consulting only the final resolution would prove
        /// opacity here; the theorem requires consensus across every admitted
        /// state, so this must contribute nothing.
        /// </summary>
        [Test]
        public void VerifiedFixture_AnimatedSwapToOpaqueMaterialStillProvesNothing()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE transparent current opaque swap");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material opaque = null;

            try
            {
                fixture = AddVerifiedTransparentRenderer(root);
                opaque = VerifiedOpaqueMaterial();
                controller = AddAnimatedMaterialAssignment(
                    root, opaque, out clip);

                var evidence = CaptureVerifiedRuntimeStateEvidence(
                    root, fixture.Renderer);
                Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2),
                    "the fixture collapsed to one admitted state, so it cannot " +
                    "constrain multi-state composition");

                var amuse = ExecuteVerifiedPlatformFinish(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero,
                    "a face opaque only in the last admitted state was counted");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (opaque != null) Object.DestroyImmediate(opaque);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// F-3 control. Two genuinely distinct admitted materials that each prove
        /// opaque must still prove opaque, so the two zero results above are
        /// caused by disagreement rather than by multiplicity refusing outright.
        /// The swap target is deliberately a separate instance: reusing the
        /// current material collapses to one admitted state under reference
        /// dedup, which is exactly the weak control this replaces.
        /// </summary>
        [Test]
        public void VerifiedFixture_TwoDistinctOpaqueAdmittedStatesStillProveOpacity()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE two distinct opaque states");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material opaque = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                opaque = VerifiedOpaqueMaterial();
                Assert.That(opaque, Is.Not.SameAs(fixture.Material),
                    "the swap target must be a distinct admitted material");
                controller = AddAnimatedMaterialAssignment(
                    root, opaque, out clip);

                var evidence = CaptureVerifiedRuntimeStateEvidence(
                    root, fixture.Renderer);
                Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2),
                    "the control collapsed to one admitted state and no longer " +
                    "shows that multiplicity itself preserves opacity");

                var amuse = ExecuteVerifiedPlatformFinish(root);

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.GreaterThan(0),
                    "two admitted states that both prove opaque proved nothing");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (opaque != null) Object.DestroyImmediate(opaque);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateProductionEntry_RefusalCountsOnceAndContinuesLaterRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE runtime-state accounting");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var refusedObject = new GameObject("refused");
            refusedObject.transform.SetParent(root.transform);
            var laterObject = new GameObject("later");
            laterObject.transform.SetParent(root.transform);
            var refused = default(AnalyzableRendererFixture);
            var later = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                refused = AddVerifiedOpaqueRenderer(refusedObject);
                later = AddVerifiedOpaqueRenderer(laterObject);
                clip = new AnimationClip { name = "AMUSE one refused renderer" };
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(
                        "refused",
                        typeof(SkinnedMeshRenderer),
                        "material._AlphaForceOpaque"),
                    AnimationCurve.Constant(0f, 1f, 0f));
                controller = new AnimatorController { name = "AMUSE accounting graph" };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                root.AddComponent<Animator>().runtimeAnimatorController = controller;

                var order = root.GetComponentsInChildren<Renderer>(true);
                Assert.That(order, Has.Length.EqualTo(2));
                Assert.That(order[0], Is.SameAs(refused.Renderer),
                    "fixture precondition: the refusing renderer must run first");
                Assert.That(order[1], Is.SameAs(later.Renderer),
                    "fixture precondition: the successful renderer must run later");

                var amuse = ExecuteVerifiedPlatformFinish(root);

                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton),
                    Is.EqualTo(1));
                foreach (RendererAnalysisRefusal reason in
                         System.Enum.GetValues(typeof(RendererAnalysisRefusal)))
                {
                    if (reason == RendererAnalysisRefusal.None ||
                        reason == RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton)
                    {
                        continue;
                    }

                    Assert.That(amuse.RendererRefusalCount(reason), Is.Zero,
                        "unexpected refusal bucket " + reason);
                }

                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "the Task-24 refusal stopped the later renderer");
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the refused renderer contributed opacity or the later " +
                    "renderer failed to contribute its one opaque triangle");
            }
            finally
            {
                DisposeAnalyzableRenderer(refused);
                DisposeAnalyzableRenderer(later);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AllUnknownCurrentMaterialRefusesExactlyWithOrWithoutUnrelatedClip(
            bool addUnrelatedClip)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE all-Unknown envelope");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                if (addUnrelatedClip)
                {
                    clip = new AnimationClip { name = "unrelated transform" };
                    AnimationUtility.SetEditorCurve(
                        clip,
                        EditorCurveBinding.FloatCurve(
                            "missing",
                            typeof(Transform),
                            "m_LocalPosition.x"),
                        AnimationCurve.Constant(0f, 1f, 2f));
                    controller = new AnimatorController { name = "unrelated graph" };
                    controller.AddLayer("L0");
                    controller.layers[0].stateMachine.AddState("S0").motion = clip;
                    root.AddComponent<Animator>().runtimeAnimatorController = controller;
                }

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    _ => CapturedAlphaSemantics.AllUnknown());
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.EqualTo(1));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1));
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AnimatedMeshReplacementWinsBeforeAdmission()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE structural mesh replacement");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddDifferingAnimatedProperty(clip);
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        string.Empty,
                        typeof(SkinnedMeshRenderer),
                        "m_Mesh"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f,
                            value = fixture.Mesh,
                        },
                    });

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].ObjectBindings,
                    Has.Some.Property("PropertyName").EqualTo("m_Mesh"),
                    "fixture precondition: the structural binding was not captured");
                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._AlphaForceOpaque"),
                    "fixture precondition: the downstream disagreement is absent");
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.AnimatedMeshReplacement),
                    "structural refusal did not win before property admission");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AnimatedMaterialSlotCountRefusesExactly()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE structural slot count");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(
                        string.Empty,
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.size"),
                    AnimationCurve.Constant(0f, 1f, 1f));

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("m_Materials.Array.size"),
                    "fixture precondition: the slot-count binding was not captured");
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.AnimatedMaterialSlotCount));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// Regression for the removed renderer-wide admitted-state budget.
        /// Runtime-state analysis resolves each material slot independently and
        /// classifies each submesh against only its own slot's resolutions, so
        /// the Cartesian product across slots is never constructed and costs
        /// nothing. The removed bound refused a renderer purely on the size of
        /// that product, which was a false negative about work that does not
        /// exist.
        /// <para>
        /// Non-vacuity. The fixture pins three independently admitted materials
        /// on each of eight slots, so the product the old gate computed is
        /// 3^8 = 6561, above its cap of 4096; every assertion below is checked
        /// against the captured evidence rather than assumed. Geometry is
        /// deliberately supported here — the fixture this replaced used Lines
        /// topology precisely because the budget refused before geometry was
        /// inspected — and the analysis result is asserted to be
        /// <c>None</c> with the exact opaque-candidate count, so no other
        /// refusal can make this test pass.
        /// </para>
        /// </summary>
        [Test]
        public void RuntimeStateIntegration_LargeCrossSlotProductIsNotRefused()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE independent material slots");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var materials = new List<Material>();
            AnimatorController controller = null;
            AnimationClip clip = null;
            Mesh mesh = null;

            try
            {
                const int slotCount = 8;
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                var vertices = new Vector3[slotCount * 3];
                for (var slot = 0; slot < slotCount; slot++)
                {
                    vertices[slot * 3] = new Vector3(slot, 0f, 0f);
                    vertices[slot * 3 + 1] = new Vector3(slot + 1f, 0f, 0f);
                    vertices[slot * 3 + 2] = new Vector3(slot, 1f, 0f);
                }

                mesh = new Mesh
                {
                    vertices = vertices,
                    subMeshCount = slotCount,
                };
                for (var slot = 0; slot < slotCount; slot++)
                {
                    mesh.SetTriangles(
                        new[] { slot * 3, slot * 3 + 1, slot * 3 + 2 }, slot);
                }

                renderer.sharedMesh = mesh;
                var current = VerifiedOpaqueMaterial();
                materials.Add(current);
                var currentSlots = new Material[slotCount];
                for (var slot = 0; slot < currentSlots.Length; slot++)
                    currentSlots[slot] = current;
                renderer.sharedMaterials = currentSlots;

                controller = AddIndependentMaterialAssignments(
                    root, slotCount, materials, out clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, renderer, out var evidence);


                Assert.That(evidence.CurrentMaterialIndices,
                    Has.Count.EqualTo(slotCount));

                // The intended admitted count per slot, read off the captured
                // evidence rather than assumed: the current material plus the
                // two the slot's own object curve assigns, and neither of those
                // is already a current material.
                var bindings = evidence.Clips[0].ObjectBindings;
                Assert.That(bindings, Has.Count.EqualTo(slotCount));
                var currentIndices = new HashSet<int>(
                    evidence.CurrentMaterialIndices);
                var boundSlots = new HashSet<string>();
                foreach (var binding in bindings)
                {
                    boundSlots.Add(binding.PropertyName);
                    Assert.That(binding.AdmittedMaterialIndices,
                        Has.Count.EqualTo(2),
                        "fixture precondition: a slot curve did not admit two materials");
                    foreach (var index in binding.AdmittedMaterialIndices)
                    {
                        Assert.That(currentIndices.Contains(index), Is.False,
                            "fixture precondition: an assigned material is already current");
                    }
                }

                Assert.That(boundSlots, Has.Count.EqualTo(slotCount),
                    "fixture precondition: the curves did not cover distinct slots");

                var product = 1L;
                for (var slot = 0; slot < slotCount; slot++)
                    product *= 3;
                Assert.That(product, Is.GreaterThan(4096),
                    "fixture precondition: the cross-slot product no longer exceeds the removed cap");

                // The correct per-slot result, not merely the absence of the old
                // refusal. Every admitted material forces opacity, so each of the
                // eight submeshes classifies as an opaque candidate.
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None));
                Assert.That(result.OpaqueCandidateTriangleCount,
                    Is.EqualTo(slotCount));
            }
            finally
            {
                foreach (var material in materials)
                {
                    if (material != null) Object.DestroyImmediate(material);
                }

                if (mesh != null) Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AdditiveLayerWithRelevantPropertyRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE additive material property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].IsFromAdditiveLayer, Is.True,
                    "fixture precondition: the clip was not captured from " +
                    "the additive layer");
                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._AlphaForceOpaque"),
                    "fixture precondition: no relevant material property was captured");
                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        // --- Per-slot evidence facts for renderer-refused renderers (D2) ----

        private const string RendererRefusalFactsTempFolder =
            "Assets/AmuseTests_RendererRefusalFacts";

        private static void EnsureRendererRefusalFactsFolder()
        {
            if (!AssetDatabase.IsValidFolder(RendererRefusalFactsTempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", "AmuseTests_RendererRefusalFacts");
            }
        }

        private static void DeleteRendererRefusalFactsFolder()
        {
            if (AssetDatabase.IsValidFolder(RendererRefusalFactsTempFolder))
            {
                AssetDatabase.DeleteAsset(RendererRefusalFactsTempFolder);
            }
        }

        /// <summary>
        /// Imports a real asset texture whose source PNG carries no alpha
        /// channel and whose import writes none, so the capture proves the
        /// sampled alpha exactly one through the importer theorem. The
        /// established no-alpha lever: RGB24 source pixels, alpha source
        /// None, and a Standalone DXT1 override, the shape the outline
        /// alpha semantics fixtures import.
        /// </summary>
        private static Texture2D ImportNoAlphaChannelTexture(string name)
        {
            EnsureRendererRefusalFactsFolder();
            var pixels = new Color32[4 * 4];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(255, 255, 255, 255);
            }

            var path = RendererRefusalFactsTempFolder + "/" + name + ".png";
            var texture = TestTextureImport.WritePng(
                path, 4, 4, pixels, importer =>
                {
                    importer.alphaSource = TextureImporterAlphaSource.None;
                    var settings = importer.GetPlatformTextureSettings(
                        "Standalone");
                    settings.overridden = true;
                    settings.format = TextureImporterFormat.DXT1;
                    importer.SetPlatformTextureSettings(settings);
                }, alpha: false);
            Assert.That(
                texture.format,
                Is.EqualTo(UnityEngine.TextureFormat.DXT1),
                "fixture precondition: the import must land on DXT1");
            return texture;
        }

        /// <summary>
        /// The verified fixture seam with production's real locked-identity
        /// outcome: a material the locked pre-check names (a recognized
        /// locked material whose original shader fails the pinned identity)
        /// selects nothing, exactly as the production selector attests no
        /// locked stand-in. The sentinel path records the locked fact, and
        /// every other material selects through the shared verified seam.
        /// </summary>
        private static bool SelectExceptUnattestedLocked(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            if (LockedMaterialIdentity.PreCheckRefusal(material) !=
                RendererAnalysisRefusal.None)
            {
                family = CapturedAlphaMaterialFamily.Unsupported;
                alphaRelevance = null;
                captureSchema = null;
                return false;
            }

            return SelectVerifiedFixtureRequest(
                material, out family, out alphaRelevance,
                out captureSchema);
        }

        /// <summary>
        /// The additive-layer renderer refusal suppresses the per-slot
        /// loops, so the slot's texture capture refusal would die
        /// unreported. The renderer-refused path must emit the slot's own
        /// capture entry exactly once, naming the refusing slot.
        /// </summary>
        [Test]
        public void RendererRefusalCarriesTheRefusedSlotsCaptureFacts()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE refused renderer capture facts");
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Texture2D refusedTexture = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                // The unavailable-capture lever from the folded-entry
                // fixture: an in-memory texture has no source identity, so
                // the capture's identity gate refuses it and the slot
                // carries the refusal as a captured fact.
                refusedTexture = new Texture2D(
                    8, 8, TextureFormat.RGBA32, false);
                fixture.Material.SetTexture("_MainTex", refusedTexture);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdditiveLayerWithProofRelevantMaterialProperty),
                    Is.EqualTo(1),
                    "fixture precondition: the renderer must refuse at " +
                    "renderer scope");

                var rendererEntries = 0;
                var textureEntryMessages = new List<string>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple)
                    {
                        if (simple.TitleKey ==
                            "amuse.renderer." +
                            "AdditiveLayerWithProofRelevantMaterialProperty")
                        {
                            rendererEntries++;
                        }

                        if (simple.TitleKey != null &&
                            simple.TitleKey.StartsWith(
                                "amuse.texture.",
                                System.StringComparison.Ordinal))
                        {
                            textureEntryMessages.Add(simple.ToMessage());
                        }
                    }
                }

                Assert.That(rendererEntries, Is.EqualTo(1),
                    "the renderer refusal entry is the refused scope's " +
                    "own report");
                Assert.That(textureEntryMessages, Has.Count.EqualTo(1),
                    "the refused renderer's slot capture fact is exactly " +
                    "one texture entry");
                Assert.That(textureEntryMessages[0],
                    Does.Contain("slot 0"),
                    "the entry names the refusing slot");
                Assert.That(textureEntryMessages[0],
                    Does.Contain("_MainTex"),
                    "the entry names the refused texture property");
                Assert.That(textureEntryMessages[0],
                    Does.Contain("UnavailableCapture"),
                    "the entry names the capture reason family");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (refusedTexture != null)
                {
                    Object.DestroyImmediate(refusedTexture);
                }

                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// The additive-layer renderer refusal fires before slot
        /// resolution, so no fold loop runs to carry a captured locked
        /// identity. The renderer-refused path must emit exactly one slot
        /// analysis entry naming the unattested-original fact, and the
        /// locked fact must stay report-only: the renderer's census
        /// refusal keeps the additive reason.
        /// </summary>
        [Test]
        public void RendererRefusalNamesTheLockedIdentityFact()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE refused renderer locked fact");
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material locked = null;
            Material swap = null;

            try
            {
                // The named original resolves to the locked original
                // stand-in, which passes no pinned identity, so the locked
                // pre-check names the unattested direction.
                var original = Shader.Find(LockedOriginalStandInShaderName);
                Assert.That(original, Is.Not.Null,
                    $"'{LockedOriginalStandInShaderName}' must import.");
                Assert.That(
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                        original, out var originalGuid, out long _),
                    Is.True);

                fixture = AddVerifiedOpaqueRenderer(root);
                swap = fixture.Material;
                locked = LockedMaterial();
                locked.SetFloat(
                    LockedMaterialIdentity.OptimizerEnabledPropertyName,
                    1f);
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderTagName,
                    ".poiyomi/Poiyomi Toon");
                locked.SetOverrideTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName,
                    originalGuid);
                fixture.Material = locked;
                fixture.Renderer.sharedMaterials = new[] { locked };
                // The verified swap keeps the alpha request alive, so the
                // agreeing float curve stays proof-relevant and the
                // additive refusal fires at renderer scope with empty slot
                // results, while the locked current material rides the
                // capture as the sentinel fact.
                controller = AddAnimatedMaterialAssignment(
                    root, swap, out clip);
                AddAgreeingAnimatedProperty(clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectExceptUnattestedLocked,
                        CaptureVerifiedFixtureMaterials,
                        ResolvingVerifiedAlphaOnly));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdditiveLayerWithProofRelevantMaterialProperty),
                    Is.EqualTo(1),
                    "fixture precondition: the renderer must refuse at " +
                    "renderer scope");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .LockedPoiyomiOriginalShaderUnattested),
                    Is.Zero,
                    "the locked fact is report-only: the census refusal " +
                    "keeps the renderer-scope reason");

                var slotEntryMessages = new List<string>();
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey == "amuse.slotAnalysis.Refusal")
                    {
                        slotEntryMessages.Add(simple.ToMessage());
                    }
                }

                Assert.That(slotEntryMessages, Has.Count.EqualTo(1),
                    "the captured locked identity is exactly one slot " +
                    "entry on the renderer-refused path");
                Assert.That(slotEntryMessages[0],
                    Does.Contain("LockedPoiyomiOriginalShaderUnattested"),
                    "the entry names the unattested-original fact");
                Assert.That(slotEntryMessages[0],
                    Does.Contain("slot 0"),
                    "the entry names the carrying slot");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (swap != null) Object.DestroyImmediate(swap);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// The additive-layer renderer refusal suppresses the per-slot
        /// loops, so the slot's no-alpha-channel diagnostic would die
        /// unreported. The renderer-refused path must emit the
        /// amuse.texture.NoAlphaChannel entry for the carrying slot. The
        /// outline texture is the request surface whose captured evidence
        /// proves the sampled alpha exactly one, so the no-alpha texture
        /// rides _OutlineTexture.
        /// </summary>
        [Test]
        public void RendererRefusalCarriesTheNoAlphaDiagnostics()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject(
                "AMUSE refused renderer no-alpha facts");
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Texture2D noAlphaTexture = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                noAlphaTexture = ImportNoAlphaChannelTexture(
                    "refused_renderer_noalpha_slot");
                fixture.Material.SetTexture("_OutlineTexture", noAlphaTexture);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdditiveLayerWithProofRelevantMaterialProperty),
                    Is.EqualTo(1),
                    "fixture precondition: the renderer must refuse at " +
                    "renderer scope");

                var noAlphaMessages = new List<string>();
                var textureEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple)
                    {
                        if (simple.TitleKey != null &&
                            simple.TitleKey.StartsWith(
                                "amuse.texture.",
                                System.StringComparison.Ordinal))
                        {
                            textureEntries++;
                            if (simple.TitleKey ==
                                "amuse.texture.NoAlphaChannel")
                            {
                                noAlphaMessages.Add(simple.ToMessage());
                            }
                        }
                    }
                }

                Assert.That(textureEntries, Is.EqualTo(1),
                    "the no-alpha texture captured cleanly, so the " +
                    "diagnostic is the only texture entry");
                Assert.That(noAlphaMessages, Has.Count.EqualTo(1),
                    "the refused renderer's no-alpha fact is exactly one " +
                    "diagnostic entry");
                Assert.That(noAlphaMessages[0],
                    Does.Contain("slot 0"),
                    "the entry names the carrying slot");
                Assert.That(noAlphaMessages[0],
                    Does.Contain("_OutlineTexture"),
                    "the entry names the no-alpha texture property");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
                // The no-alpha texture is an imported asset, so the folder
                // delete below is its only teardown.
                DeleteRendererRefusalFactsFolder();
            }
        }

        /// <summary>
        /// Runs one fully resolving renderer through the production pass
        /// under the verified seams and captures the reported entries. The
        /// material must be the slot's only assignment and carry no
        /// animation, so nothing refuses the renderer.
        /// </summary>
        private static List<ErrorContext> ExecuteResolvingFixture(
            GameObject root,
            Material material,
            out AmusePlatformFinishState amuse)
        {
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            FixtureProofScope.PinAllSizes(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, TestGenericPlatform.Instance);
            SeedRetainedHostBindings(context);

            var reports = ErrorReport.CaptureErrors(() =>
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly));
            amuse = context.GetState<AmusePlatformFinishState>();
            return reports;
        }

        /// <summary>
        /// Asserts the entry set of a fully resolving renderer with one
        /// texture fact: no renderer refusal entry, no slot analysis
        /// entry, and exactly one baseline texture entry of the named key.
        /// A wrong implementation that emits the slot facts outside the
        /// renderer-refused path doubles the texture entry or adds a
        /// refusal entry, and fails here.
        /// </summary>
        private static void AssertResolvingEntrySetsExactlyBaseline(
            List<ErrorContext> reports,
            string textureKey)
        {
            var rendererEntries = 0;
            var slotEntries = 0;
            var textureKeys = new List<string>();
            foreach (var entry in reports)
            {
                if (entry.TheError is SimpleError simple)
                {
                    if (simple.TitleKey != null &&
                        simple.TitleKey.StartsWith(
                            "amuse.renderer.",
                            System.StringComparison.Ordinal))
                    {
                        rendererEntries++;
                    }

                    if (simple.TitleKey == "amuse.slotAnalysis.Refusal")
                    {
                        slotEntries++;
                    }

                    if (simple.TitleKey != null &&
                        simple.TitleKey.StartsWith(
                            "amuse.texture.",
                            System.StringComparison.Ordinal))
                    {
                        textureKeys.Add(simple.TitleKey);
                    }
                }
            }

            Assert.That(rendererEntries, Is.Zero,
                "a resolving renderer reports no renderer refusal entry");
            Assert.That(slotEntries, Is.Zero,
                "a resolving renderer reports no slot analysis entry");
            Assert.That(
                textureKeys,
                Is.EqualTo(new[] { textureKey }),
                "a resolving renderer keeps exactly the baseline texture " +
                "entry set");
        }

        // --- Falsifier 3: emitting on a resolving renderer ---

        /// <summary>
        /// Runs the capture-refusal and no-alpha fixtures through a fully
        /// resolving renderer and asserts the entry sets are exactly the
        /// baseline set: the standalone capture refusal for the resolved slot,
        /// the unconditional no-alpha diagnostic, and nothing new. A wrong
        /// implementation emitting the slot facts unconditionally fails
        /// this.
        /// </summary>
        [Test]
        public void RendererRefusalFactsStaySilentOnResolvingRenderers()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var resolvingRoot = new GameObject(
                "AMUSE resolving capture facts");
            var noAlphaRoot = new GameObject(
                "AMUSE resolving no-alpha facts");
            var resolvingFixture = default(AnalyzableRendererFixture);
            var noAlphaFixture = default(AnalyzableRendererFixture);
            Texture2D refusedTexture = null;
            Texture2D noAlphaTexture = null;

            try
            {
                // The Test 1 lever on a resolving renderer: the forced
                // opaque material keeps the slot resolved, and the
                // standalone loop is the only reporter.
                resolvingFixture = AddVerifiedOpaqueRenderer(resolvingRoot);
                refusedTexture = new Texture2D(
                    8, 8, TextureFormat.RGBA32, false);
                resolvingFixture.Material.SetTexture(
                    "_MainTex", refusedTexture);
                var resolvingReports = ExecuteResolvingFixture(
                    resolvingRoot,
                    resolvingFixture.Material,
                    out var resolvingState);
                Assert.That(resolvingState.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(resolvingState.AnalyzedRendererCount,
                    Is.EqualTo(1),
                    "fixture precondition: the renderer must fully resolve");
                AssertResolvingEntrySetsExactlyBaseline(
                    resolvingReports,
                    "amuse.texture.UnavailableCapture");

                // The Test 3 lever on a resolving renderer: the no-alpha
                // outline texture captured cleanly, so the unconditional
                // diagnostic is the only texture entry.
                noAlphaFixture = AddVerifiedOpaqueRenderer(noAlphaRoot);
                noAlphaTexture = ImportNoAlphaChannelTexture(
                    "resolving_noalpha_slot");
                noAlphaFixture.Material.SetTexture(
                    "_OutlineTexture", noAlphaTexture);
                var noAlphaReports = ExecuteResolvingFixture(
                    noAlphaRoot,
                    noAlphaFixture.Material,
                    out var noAlphaState);
                Assert.That(noAlphaState.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(noAlphaState.AnalyzedRendererCount,
                    Is.EqualTo(1),
                    "fixture precondition: the renderer must fully resolve");
                AssertResolvingEntrySetsExactlyBaseline(
                    noAlphaReports,
                    "amuse.texture.NoAlphaChannel");
            }
            finally
            {
                DisposeAnalyzableRenderer(resolvingFixture);
                DisposeAnalyzableRenderer(noAlphaFixture);
                Object.DestroyImmediate(resolvingRoot);
                Object.DestroyImmediate(noAlphaRoot);
                if (refusedTexture != null)
                {
                    Object.DestroyImmediate(refusedTexture);
                }

                // The no-alpha texture is an imported asset, so the folder
                // delete below is its only teardown.
                DeleteRendererRefusalFactsFolder();
            }
        }

        [Test]
        public void RuntimeStateIntegration_UnnormalizedDirectWithRelevantPropertyRefuses()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE direct material property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            BlendTree tree = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);
                tree = ReplaceFirstStateWithUnnormalizedDirectTree(
                    controller, clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.HasUnnormalizedDirectBlendTree, Is.True,
                    "fixture precondition: graph capture missed the Direct tree");
                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._AlphaForceOpaque"),
                    "fixture precondition: no relevant material property was captured");
                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal
                        .UnnormalizedDirectBlendTreeWithProofRelevantMaterialProperty));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (tree != null) Object.DestroyImmediate(tree);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AdditiveLayerMaterialSwapRefuses()
        {
            // --- Falsifier 2: an implementation that narrows the renderer predicate but forgets the object-binding pass leaves the additive material swap admitted. This test must fail it. ---
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE additive material swap");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].IsFromAdditiveLayer, Is.True,
                    "fixture precondition: the clip was not captured from " +
                    "the additive layer");
                Assert.That(evidence.Clips[0].FloatBindings, Is.Empty,
                    "fixture precondition: the control unexpectedly has a material " +
                    "property binding");
                Assert.That(evidence.Clips[0].ObjectBindings,
                    Has.Count.EqualTo(1),
                    "no-op guard: the material swap was not captured as an " +
                    "object binding, so the refusal below proves nothing");
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty),
                    "the additive material swap refuses under per-clip " +
                    "provenance");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AdditivePoseLayerDoesNotRefuseOverrideAnimatedRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var rootA = new GameObject("AMUSE additive pose layer");
            var rootB = new GameObject("AMUSE pose layer control");
            var fixtureA = default(AnalyzableRendererFixture);
            var fixtureB = default(AnalyzableRendererFixture);
            AnimatorController controllerA = null;
            AnimatorController controllerB = null;
            AnimationClip floatClipA = null;
            AnimationClip floatClipB = null;
            AnimationClip poseClip = null;

            try
            {
                // Root A: the Override first layer animates a proof-relevant
                // float of the fixture renderer. A second, additive layer
                // animates only a transform.
                FixtureAvatarIdentity.AttachVrcDescriptor(rootA);
                rootA.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(rootA);
                fixtureA = AddVerifiedOpaqueRenderer(rootA);
                floatClipA = new AnimationClip { name = "AMUSE override float" };
                AddAgreeingAnimatedProperty(floatClipA);
                poseClip = new AnimationClip { name = "AMUSE additive pose" };
                AnimationUtility.SetEditorCurve(
                    poseClip,
                    EditorCurveBinding.FloatCurve(
                        string.Empty,
                        typeof(Transform),
                        "m_LocalPosition.x"),
                    AnimationCurve.Constant(0f, 1f, 0f));
                controllerA = new AnimatorController
                {
                    name = "AMUSE pose layer graph",
                };
                controllerA.AddLayer("L0");
                controllerA.layers[0].stateMachine.AddState("S0").motion =
                    floatClipA;
                controllerA.AddLayer("L1");
                var layers = controllerA.layers;
                layers[1].blendingMode = AnimatorLayerBlendingMode.Additive;
                controllerA.layers = layers;
                controllerA.layers[1].stateMachine.AddState("S0").motion =
                    poseClip;
                rootA.AddComponent<Animator>().runtimeAnimatorController =
                    controllerA;

                // Root B: the identical fixture without the additive layer.
                FixtureAvatarIdentity.AttachVrcDescriptor(rootB);
                rootB.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureProofScope.PinAllSizes(rootB);
                fixtureB = AddVerifiedOpaqueRenderer(rootB);
                floatClipB = new AnimationClip { name = "AMUSE override float" };
                AddAgreeingAnimatedProperty(floatClipB);
                controllerB = new AnimatorController
                {
                    name = "AMUSE float graph",
                };
                controllerB.AddLayer("L0");
                controllerB.layers[0].stateMachine.AddState("S0").motion =
                    floatClipB;
                rootB.AddComponent<Animator>().runtimeAnimatorController =
                    controllerB;

                var resultA = AnalyzeVerifiedRuntimeStates(
                    rootA, fixtureA.Renderer, out var evidenceA, 2);
                var resultB = AnalyzeVerifiedRuntimeStates(
                    rootB, fixtureB.Renderer, out _);

                Assert.That(evidenceA.Clips, Has.Count.EqualTo(2),
                    "fixture precondition: the additive pose clip was not " +
                    "captured beside the override float clip");
                Assert.That(
                    evidenceA.Clips.Count(clip => clip.IsFromAdditiveLayer),
                    Is.EqualTo(1),
                    "fixture precondition: the additive layer's clip did " +
                    "not carry additive provenance");
                Assert.That(resultA.Refusal,
                    Is.Not.EqualTo(RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty),
                    "a transform-only additive layer must not refuse the " +
                    "override-animated renderer");
                Assert.That(resultB.Refusal,
                    Is.Not.EqualTo(RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty),
                    "fixture precondition: the control renderer refused");
                Assert.That(resultA.Refusal, Is.EqualTo(resultB.Refusal),
                    "the additive pose layer changed the renderer's own " +
                    "refusal");
                Assert.That(resultA.OpaqueCandidateTriangleCount,
                    Is.EqualTo(resultB.OpaqueCandidateTriangleCount),
                    "the additive pose layer changed the proven opacity");
                Assert.That(resultA.OpaqueCandidateTriangleCount,
                    Is.GreaterThan(0),
                    "the override float did not reach a proven opaque " +
                    "outcome");
                Assert.That(resultA.SlotResults,
                    Has.Length.EqualTo(resultB.SlotResults.Length));
                for (var slot = 0; slot < resultA.SlotResults.Length; slot++)
                {
                    Assert.That(resultA.SlotResults[slot].IsResolved,
                        Is.EqualTo(resultB.SlotResults[slot].IsResolved),
                        "the additive pose layer changed slot " + slot +
                        "'s resolved-or-refused outcome");
                    Assert.That(resultA.SlotResults[slot].Refusal,
                        Is.EqualTo(resultB.SlotResults[slot].Refusal),
                        "the additive pose layer changed slot " + slot +
                        "'s refusal reason");
                }
            }
            finally
            {
                DisposeAnalyzableRenderer(fixtureA);
                DisposeAnalyzableRenderer(fixtureB);
                Object.DestroyImmediate(rootA);
                Object.DestroyImmediate(rootB);
                if (floatClipA != null) Object.DestroyImmediate(floatClipA);
                if (floatClipB != null) Object.DestroyImmediate(floatClipB);
                if (poseClip != null) Object.DestroyImmediate(poseClip);
                if (controllerA != null) DestroyControllerGraph(controllerA);
                if (controllerB != null) DestroyControllerGraph(controllerB);
            }
        }

        [Test]
        public void RuntimeStateIntegration_SharedClipOnAdditiveAndOverrideLayersStillRefuses()
        {
            // --- Falsifier 1: an implementation that marks provenance from the first observation only, or that drops additive occurrences when the same clip also appears on an Override layer, lets the additive contribution through. This test must fail it. ---
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE shared additive clip");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                clip = new AnimationClip { name = "AMUSE shared float clip" };
                AddAgreeingAnimatedProperty(clip);
                controller = new AnimatorController
                {
                    name = "AMUSE shared clip graph",
                };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                controller.AddLayer("L1");
                var layers = controller.layers;
                layers[1].blendingMode = AnimatorLayerBlendingMode.Additive;
                controller.layers = layers;
                controller.layers[1].stateMachine.AddState("S0").motion = clip;
                root.AddComponent<Animator>().runtimeAnimatorController =
                    controller;

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence, 2);

                Assert.That(evidence.Clips, Has.Count.EqualTo(2),
                    "fixture precondition: the shared clip was not captured " +
                    "once per referencing layer");
                Assert.That(evidence.Clips[0].Name,
                    Is.EqualTo(evidence.Clips[1].Name),
                    "fixture precondition: the two occurrences are not the " +
                    "same clip");
                Assert.That(evidence.Clips[0].IsFromAdditiveLayer, Is.False,
                    "fixture precondition: the Override layer was not " +
                    "enumerated first");
                Assert.That(evidence.Clips[1].IsFromAdditiveLayer, Is.True,
                    "no-op guard: the additive occurrence lost its " +
                    "provenance, so the refusal below proves nothing");
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty),
                    "a clip shared with an Override layer keeps the " +
                    "refusal on its additive occurrence");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AdditiveLayerFloatAnimationStillRefuses()
        {
            // Characterization guard: this passes on the implementation as
            // of 2026-10-16 as well. It is regression protection against
            // overshoot, not RED evidence.
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE additive float guard");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);
                SetFirstLayerBlendingMode(
                    controller, AnimatorLayerBlendingMode.Additive);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].IsFromAdditiveLayer, Is.True,
                    "fixture precondition: the clip was not captured from " +
                    "the additive layer");
                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._AlphaForceOpaque"),
                    "fixture precondition: no relevant material property " +
                    "was captured");
                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal
                        .AdditiveLayerWithProofRelevantMaterialProperty));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AgreeingPropertyRemainsOpaque()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE agreeing property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddAgreeingAnimatedProperty(clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("PropertyName")
                        .EqualTo("material._AlphaForceOpaque"));
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None));
                Assert.That(result.OpaqueCandidateTriangleCount, Is.GreaterThan(0),
                    "an exact singleton reassertion invalidated proven opacity");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_DifferingPropertyRefusesExactly()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE differing property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AddDifferingAnimatedProperty(clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out _);

                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal
                        .AnimatedMaterialPropertyNotSingleton));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_NonFiniteExactCurveRefusesExactly()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE non-finite-exact property");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(
                        string.Empty,
                        typeof(SkinnedMeshRenderer),
                        "material._AlphaForceOpaque"),
                    new AnimationCurve(
                        new Keyframe(0f, 1f) { outTangent = 5f },
                        new Keyframe(1f, 1f) { inTangent = -5f }));

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Some.Property("IsFiniteExact").False,
                    "fixture precondition: the curve was not captured as unsupported");
                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal.UnsupportedAnimationCurveForm));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_AbsentPropertyInSwapRefusesExactly()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE absent property in swap");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material withoutProperty = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                withoutProperty = new Material(Shader.Find("Unlit/Color"));
                controller = AddAnimatedMaterialAssignment(
                    root, withoutProperty, out clip);
                AddAgreeingAnimatedProperty(clip);

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(evidence.AdmittedMaterials, Has.Count.EqualTo(2));
                Assert.That(result.Refusal, Is.EqualTo(
                    RendererAnalysisRefusal
                        .AdmittedMaterialSemanticsUnknown));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                if (withoutProperty != null)
                    Object.DestroyImmediate(withoutProperty);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_TextureScaleUsesCapturedClosedRequest()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE closed texture request");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                AnimationUtility.SetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(
                        string.Empty,
                        typeof(SkinnedMeshRenderer),
                        "material._MainTex_ST.x"),
                    AnimationCurve.Constant(0f, 1f, 1f));

                var result = AnalyzeVerifiedRuntimeStates(
                    root, fixture.Renderer, out var evidence);

                Assert.That(
                    UnityAnimationEvidenceCapture
                        .DeriveTextureScaleOffsetProperties(
                            evidence.AlphaRelevanceRequest),
                    Contains.Item("_MainTex_ST"),
                    "fixture precondition: only the alpha relevance request can own _MainTex_ST");
                Assert.That(evidence.Clips[0].FloatBindings,
                    Has.Count.EqualTo(1),
                    "fixture precondition: the real _ST curve was not captured");
                Assert.That(
                    UnityAnimationEvidenceCapture.ResolveProofRelevant(
                        evidence.Clips[0].FloatBindings[0],
                        string.Empty,
                        evidence.AlphaRelevanceRequest,
                        out var reference),
                    Is.EqualTo(ProofRelevantBindingResolution.RendererWide),
                    "fixture precondition: the alpha relevance request did not resolve " +
                    "the captured _ST owner");
                Assert.That(reference.Kind,
                    Is.EqualTo(AnimatedPropertyKind.TextureScaleOffsetComponent));
                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None));
                Assert.That(result.OpaqueCandidateTriangleCount, Is.GreaterThan(0));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RuntimeStateIntegration_ClosedEvidenceDoesNotRecaptureLiveMaterials()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE immutable material evidence");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip);
                var evidence = CaptureVerifiedRuntimeStateEvidence(
                    root, fixture.Renderer);


                Assert.That(evidence.CurrentMaterialIndices, Has.Count.EqualTo(1));
                var path = AnimationUtility.CalculateTransformPath(
                    fixture.Renderer.transform, root.transform);
                var snapshot = CaptureRuntimeStateGeometry(
                    fixture.Renderer, evidence);

                // Once capture has closed, the live material array is outside the
                // runtime-state proof boundary. Clearing it makes any later
                // renderer.sharedMaterials read observable without changing the
                // captured slot facts or the geometry under proof.
                fixture.Renderer.sharedMaterials = System.Array.Empty<Material>();

                var resolved = RuntimeStateResolution.ResolveRuntimeStates(
                    path,
                    evidence,
                    AlphaSamplingPolicy.ConservativeDesktop,
                    UnityRendererAlphaAnalysis.GatherAlphaFields(
                        evidence.AdmittedMaterials,
                        int.MaxValue, int.MaxValue, 1, 1),
                    UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix,
                    UnityRendererAlphaAnalysis.StructuralRefusal,
                    UnityAnimationEvidenceCapture.ProofRelevantResolver,
                    UnityAnimationEvidenceCapture.UnrecognizedObjectBinding,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser,
                    VerifiedAlphaOnly);
                (RendererAnalysisRefusal Refusal, int OpaqueCandidateTriangleCount) result =
                    resolved.Refusal == RendererAnalysisRefusal.None
                        ? (RendererAnalysisRefusal.None,
                            RuntimeStateResolution.ClassifyRuntimeStates(
                                snapshot, resolved.SlotResults,
                                UnityRendererAlphaAnalysis.TriangleClassifier,
                                UnityRendererAlphaAnalysis.OutcomeIntersector)
                                .OpaqueTriangleCount)
                        : (resolved.Refusal, 0);

                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None),
                    "closed evidence was replaced by a second live material snapshot");
                Assert.That(result.OpaqueCandidateTriangleCount, Is.GreaterThan(0));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void ClosedPathAndGeometryIgnoreLaterRendererRenameAndMeshReplacement()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE immutable runtime-state host");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var child = new GameObject("Body");
            child.transform.SetParent(root.transform, false);
            var fixture = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Mesh replacement = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(child);
                controller = AddAnimatedMaterialAssignment(
                    root, fixture.Material, out clip, "Body");
                var rendererPath = AnimationUtility.CalculateTransformPath(
                    fixture.Renderer.transform, root.transform);
                var evidence = CaptureVerifiedRuntimeStateEvidence(
                    root, fixture.Renderer);
                var current = new[]
                {
                    evidence.AdmittedMaterials[
                        evidence.CurrentMaterialIndices[0]],
                };
                var extraction = UnityRendererAlphaAnalysis.CaptureGeometry(
                    fixture.Renderer, current);
                Assert.That(extraction.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None));

                child.name = "RenamedAfterClosure";
                child.transform.SetParent(null, false);
                replacement = new Mesh();
                replacement.vertices = new[] { Vector3.zero, Vector3.right };
                replacement.SetIndices(
                    new[] { 0, 1 }, MeshTopology.Lines, 0);
                fixture.Renderer.sharedMesh = replacement;

                var resolved = RuntimeStateResolution.ResolveRuntimeStates(
                    rendererPath,
                    evidence,
                    AlphaSamplingPolicy.ConservativeDesktop,
                    UnityRendererAlphaAnalysis.GatherAlphaFields(
                        evidence.AdmittedMaterials,
                        int.MaxValue, int.MaxValue, 1, 1),
                    UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix,
                    UnityRendererAlphaAnalysis.StructuralRefusal,
                    UnityAnimationEvidenceCapture.ProofRelevantResolver,
                    UnityAnimationEvidenceCapture.UnrecognizedObjectBinding,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser,
                    VerifiedAlphaOnly);
                (RendererAnalysisRefusal Refusal, int OpaqueCandidateTriangleCount) result =
                    resolved.Refusal == RendererAnalysisRefusal.None
                        ? (RendererAnalysisRefusal.None,
                            RuntimeStateResolution.ClassifyRuntimeStates(
                                extraction.Snapshot, resolved.SlotResults,
                                UnityRendererAlphaAnalysis.TriangleClassifier,
                                UnityRendererAlphaAnalysis.OutcomeIntersector)
                                .OpaqueTriangleCount)
                        : (resolved.Refusal, 0);

                Assert.That(result.Refusal,
                    Is.EqualTo(RendererAnalysisRefusal.None));
                Assert.That(result.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                if (replacement != null) Object.DestroyImmediate(replacement);
                Object.DestroyImmediate(root);
                if (child != null) Object.DestroyImmediate(child);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void PositiveLifecycleWithoutRetainedBindingsIsAnImplementationDefect()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE missing bindings fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            try
            {
                // Deliberately NOT seeded. Supported lifecycle facts assert the
                // premise that Task 23A's capture already ran, so their absence is
                // an integration defect in the caller, never a domain refusal.
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);

                var failure = Assert.Throws<System.InvalidOperationException>(
                    () => AmusePlatformFinishPass.Execute(context, SupportedFacts()),
                    "a positive lifecycle permission with no retained animator " +
                    "bindings was tolerated");
                Assert.That(failure.Message, Does.Contain("animator bindings"));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "a missing capability was converted into an avatar refusal");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "a missing capability was counted as a renderer refusal");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ExactRendererRefusalReasonIsCounted()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE exact renderer refusal fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.UnsupportedRendererType),
                    Is.EqualTo(1),
                    "the exact renderer refusal reason was not counted");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(1),
                    "the total refused count drifted from the per-reason buckets");
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "a renderer-scoped refusal escalated to avatar scope");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void DifferentRendererRefusalReasonsRemainDistinct()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE distinct refusal reasons fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            root.AddComponent<LineRenderer>();
            var missingMesh = new GameObject("no mesh");
            missingMesh.transform.SetParent(root.transform);
            missingMesh.AddComponent<SkinnedMeshRenderer>();

            try
            {
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(context, SupportedFacts());

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.UnsupportedRendererType),
                    Is.EqualTo(1),
                    "the LineRenderer's reason was not counted in its own bucket");
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MissingMesh),
                    Is.EqualTo(1),
                    "the meshless renderer's reason was not counted in its own " +
                    "bucket, so the two reasons have been collapsed");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(2));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void MappingRefusalReportNamesBothSlotCounts()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mapping report fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(2f, 0f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(2f, 1f, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0.1f, 0.1f),
                new Vector2(0.9f, 0.1f),
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 0.2f),
                new Vector2(0.8f, 0.2f),
                new Vector2(0.2f, 0.8f)
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            var slot = new GameObject("two parts one slot");
            slot.transform.SetParent(root.transform, false);
            var skinned = slot.AddComponent<SkinnedMeshRenderer>();
            skinned.sharedMesh = mesh;
            skinned.sharedMaterials = new[]
            {
                new Material(Shader.Find("Unlit/Color"))
            };
            var context = (BuildContext)null;

            try
            {
                context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(
                    () => AmusePlatformFinishPass.Execute(
                        context, SupportedFacts()));

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.UnprovenMaterialSlotMapping),
                    Is.EqualTo(1),
                    "the two-part mesh with one slot must refuse by name");

                string message = null;
                foreach (var report in reports)
                {
                    var candidate = report.TheError.ToMessage();
                    if (candidate.Contains("do not match"))
                    {
                        message = candidate;
                    }
                }

                Assert.That(message, Is.Not.Null,
                    "the mapping refusal report must be emitted");
                // Falsifier: an emission site that drops the counts, or
                // passes them in swapped order, leaves the report without
                // one side of the mismatch or names the wrong side.
                Assert.That(
                    message,
                    Does.Contain("mesh supports 2 material slots"));
                Assert.That(
                    message,
                    Does.Contain("renderer has 1 material slot"));
                Assert.That(message, Does.Not.Contain("unknown number"));
            }
            finally
            {
                Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RendererRefusalDoesNotStopLaterRenderers()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE refusal continuation fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);

            // The analyzable renderer is surrounded by refusing ones, so it is
            // counted only if analysis continued past a refusal — whatever order
            // GetComponentsInChildren happens to use.
            root.AddComponent<LineRenderer>();
            var analyzable = new GameObject("analyzable");
            analyzable.transform.SetParent(root.transform);
            var trailingRefusal = new GameObject("trailing refusal");
            trailingRefusal.transform.SetParent(root.transform);
            trailingRefusal.AddComponent<LineRenderer>();
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                fixture = AddVerifiedOpaqueRenderer(analyzable);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.EqualTo(2));
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "a renderer-scoped refusal stopped the whole avatar instead of " +
                    "only that renderer");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void NoneIsNeverCountedAsARefusal()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE none-is-not-a-refusal fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "control: this renderer must actually analyze");
                Assert.That(
                    amuse.RendererRefusalCount(RendererAnalysisRefusal.None),
                    Is.Zero,
                    "None was exposed as a refusal bucket");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);

                // The accounting API refuses to record None at all, so no future
                // call site can quietly turn a success into a refusal.
                Assert.Throws<System.ArgumentException>(
                    () => amuse.RecordRendererRefusal(
                        RendererAnalysisRefusal.None),
                    "None was accepted as a recordable refusal reason");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void RendererAnalysisRaisesDefectsInsteadOfNamingThemRefusals()
        {
            var root = new GameObject("AMUSE renderer defect fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var renderer = root.AddComponent<SkinnedMeshRenderer>();

            try
            {
                // A destroyed renderer is a programming defect in the caller, not
                // an unsupported avatar construct. Renderer analysis is otherwise
                // deliberately fail-closed — every malformed mesh, slot-count, and
                // topology case returns a named RendererAnalysisRefusal — so this
                // is the one defect its own contract raises, and it must stay an
                // exception rather than joining the refusal vocabulary.
                Object.DestroyImmediate(renderer);

                var failure = Assert.Throws<System.ArgumentException>(
                    () => UnityRendererAlphaAnalysis.Analyze(renderer),
                    "renderer analysis absorbed a destroyed renderer instead of " +
                    "raising it");
                Assert.That(failure.Message, Does.Contain("destroyed"));
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void BarrierPreconditionDefectsPropagateOutOfThePublicEntrypoint()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE defect propagation fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixture = default(AnalyzableRendererFixture);

            try
            {
                // Scope, stated exactly: this pins that a defect raised in the
                // barrier's own precondition path leaves the public entrypoint as
                // an exception, rather than becoming a refusal, a counter, or a
                // silent return. It does NOT pin catch-freedom inside the renderer
                // loop — the once-guard throws from PendingState, before the loop
                // is entered. That remains unpinned by construction: renderer
                // analysis is deliberately fail-closed, so no avatar content
                // reaches it with a defect (probed: a destroyed shader, a
                // destroyed texture, and a null material slot all refuse or
                // analyze cleanly). The two defects analysis does raise —
                // Capture(destroyed renderer) and Analyze(null) — are unreachable
                // from the loop, which is why the sibling test pins the analysis
                // contract directly instead.
                fixture = AddVerifiedOpaqueRenderer(root);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1),
                    "precondition: the renderer loop must have been reached");

                var failure = Assert.Throws<System.InvalidOperationException>(
                    () => AmusePlatformFinishPass.Execute(
                        context, SupportedFacts()),
                    "an invariant defect raised inside the barrier was swallowed");
                Assert.That(failure.Message, Does.Contain("more than once"));

                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None),
                    "a defect was converted into an avatar refusal");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "a defect was counted as a renderer refusal");
                foreach (RendererAnalysisRefusal reason in
                         System.Enum.GetValues(typeof(RendererAnalysisRefusal)))
                {
                    Assert.That(amuse.RendererRefusalCount(reason), Is.Zero,
                        "a defect was counted in the " + reason + " bucket");
                }
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// NDMF's own generic-platform bindings, seeded where a fixture supplies
        /// exact <em>supported</em> lifecycle facts. Supported facts assert the
        /// premise that Task 23A's capture pass already ran, and this is not a test
        /// double: it is the exact <see cref="IPlatformAnimatorBindings"/>
        /// implementation that capture empirically obtains in this SDK-free public
        /// project. Production never falls back to it.
        /// </summary>
        private static void SeedRetainedHostBindings(BuildContext context)
        {
            context.GetState<AmusePlatformFinishState>().AnimatorBindings =
                GenericPlatformAnimatorBindings.Instance;
        }

        private static AmusePlatformFinishState ExecuteVerifiedPlatformFinish(
            GameObject root)
        {
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            // The accounting fixtures must build under the same platform
            // resolution production uses; installed optimizer packages
            // process a descriptor-less fixture as a Generic avatar and
            // destroy the animation state these tests count.
            FixtureAvatarIdentity.RequireVrcDescriptorSupport();
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            FixtureProofScope.PinAllSizes(root);
            var context = AvatarProcessor.ProcessAvatar(
                root, TestGenericPlatform.Instance);
            SeedRetainedHostBindings(context);
            AmusePlatformFinishPass.Execute(
                context,
                SupportedFacts(),
                SelectVerifiedFixtureRequest,
                CaptureVerifiedFixtureMaterials,
                VerifiedAlphaOnly);
            return context.GetState<AmusePlatformFinishState>();
        }

        private static StateMachineBehaviour AttachProbeBehaviour(
            AnimatorState state)
        {
            // Task 7 established that an Editor-assembly StateMachineBehaviour is
            // not reliably attachable on Unity 2022.3.22f1, hence the existing
            // runtime-compatible Assembly-CSharp probe, attached through Unity's
            // real AddStateMachineBehaviour(Type). BehaviourIdentity's allowlist is
            // empty, so any behaviour type refuses. The settle loop is the same
            // hardening the renderer fixtures carry: a native AddComponent can
            // return null once while the AssetDatabase settles, and the probe
            // must attach or the fixture precondition proves nothing.
            var probeType = System.Type.GetType(
                "Alrauna.Amuse.TestFixtures.UnrecognizedBehaviourProbe, " +
                "Assembly-CSharp",
                true);
            StateMachineBehaviour behaviour = null;
            for (var attempt = 0; attempt < 25 && behaviour == null; attempt++)
            {
                behaviour = state.AddStateMachineBehaviour(probeType);
                if (behaviour == null)
                {
                    System.Threading.Thread.Sleep(100);
                }
            }

            return behaviour;
        }

        private struct AnalyzableRendererFixture
        {
            internal SkinnedMeshRenderer Renderer;
            internal Mesh Mesh;
            internal Material Material;
        }

        private const string LowerMipTempFolder = "Assets/AmuseTests_BuildLowerMip";

        /// <summary>
        /// 8x8, alpha 255 where x &lt; 5 and 200 otherwise. Odd-aligned so the
        /// boundary does not survive halving: source texel x = 4 is exactly one at
        /// mip 0, and the mip-1 texel covering it is not.
        /// </summary>
        private static Color32[] OddBoundaryAlphaPixels()
        {
            var pixels = new Color32[64];
            for (var y = 0; y < 8; y++)
            {
                for (var x = 0; x < 8; x++)
                {
                    pixels[y * 8 + x] =
                        new Color32(64, 32, 16, x < 5 ? (byte)255 : (byte)200);
                }
            }

            return pixels;
        }

        private static Color32[] UniformOpaqueAlphaPixels()
        {
            var pixels = new Color32[64];
            for (var index = 0; index < pixels.Length; index++)
            {
                pixels[index] = new Color32(64, 32, 16, 255);
            }

            return pixels;
        }

        /// <summary>
        /// Imports an 8x8 mipmapped, non-readable RGBA32 asset with Point/Clamp
        /// sampling, zero mip bias, anisotropy 1 and no streaming - the exact state
        /// every acquisition gate admits. The folder is created by the caller and
        /// deleted in its finally.
        /// </summary>
        private static Texture2D ImportLowerMipTexture(string name, Color32[] pixels)
        {
            var path = LowerMipTempFolder + "/" + name + ".png";
            return TestTextureImport.WritePng(
                path, 8, 8, pixels, importer =>
                {
                    importer.mipmapEnabled = true;
                    importer.isReadable = false;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Point;
                    importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
                    importer.mipMapBias = 0f;
                    importer.anisoLevel = 1;
                    importer.streamingMipmaps = false;
                });
        }

        /// <summary>
        /// A verified Poiyomi fixture material whose alpha comes from _MainTex. Only
        /// the two gates the stand-in shader declares non-zero are changed; _Color
        /// already defaults to opaque white.
        /// </summary>
        private static Material SampledAlphaMaterial(Texture2D mainTex)
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetTexture("_MainTex", mainTex);
            material.SetTextureScale("_MainTex", Vector2.one);
            material.SetTextureOffset("_MainTex", Vector2.zero);
            return material;
        }

        /// <summary>
        /// Submesh 0: one triangle whose UV support lies wholly inside source texel
        /// (4, 0) of an 8x8 texture - that texel spans u in [0.5, 0.625) and v in
        /// [0, 0.125). Submesh 1: one triangle on the uniformly opaque control.
        /// </summary>
        private static Mesh BuildLowerMipBuildMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(2f, 0f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(2f, 1f, 0f)
            };
            mesh.uv = new[]
            {
                new Vector2(0.51f, 0.01f),
                new Vector2(0.61f, 0.01f),
                new Vector2(0.51f, 0.11f),
                new Vector2(0.2f, 0.2f),
                new Vector2(0.4f, 0.2f),
                new Vector2(0.2f, 0.4f)
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);
            return mesh;
        }

        /// <summary>
        /// The declared name of the locked stand-in shader starts with the
        /// real locked prefix. That is a deliberate, documented exception to
        /// the stand-in naming rule: the production pre-check reads the live
        /// shader name, so the wiring test cannot exercise it on a stand-in
        /// name. The asset itself lives under the stand-in folder, carries no
        /// vendor source, and its tags arrive per material through override
        /// tags.
        /// </summary>
        private const string LockedStandInShaderName =
            "Hidden/Locked/Alrauna/AmuseTests/LockedStandIn";

        private const string LockedOriginalStandInShaderName =
            "Hidden/Alrauna/AmuseTests/LockedStandInOriginal";

        private static Material LockedMaterial()
        {
            var shader = Shader.Find(LockedStandInShaderName);
            Assert.That(
                shader,
                Is.Not.Null,
                $"'{LockedStandInShaderName}' must import.");
            return new Material(shader);
        }

        private static AnalyzableRendererFixture AddAnalyzableRenderer(
            GameObject root)
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                Vector3.zero,
                Vector3.right,
                Vector3.up,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            var material = new Material(Shader.Find("Unlit/Color"));
            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { material };
            return new AnalyzableRendererFixture
            {
                Renderer = renderer,
                Mesh = mesh,
                Material = material,
            };
        }

        private static AnalyzableRendererFixture AddVerifiedOpaqueRenderer(
            GameObject root)
        {
            var fixture = AddAnalyzableRenderer(root);
            Object.DestroyImmediate(fixture.Material);
            fixture.Material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            fixture.Material.SetFloat("_AlphaForceOpaque", 1f);
            fixture.Renderer.sharedMaterials = new[] { fixture.Material };
            return fixture;
        }

        private static Material VerifiedTransparentMaterial()
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", new Color(1f, 1f, 1f, 0.5f));
            return material;
        }

        private static AnimatorController AddAnimatedFloatProperty(
            GameObject root,
            string propertyName,
            float value,
            out AnimationClip clip)
        {
            clip = new AnimationClip { name = "AMUSE float property" };
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(
                    string.Empty,
                    typeof(SkinnedMeshRenderer),
                    propertyName),
                AnimationCurve.Constant(0f, 1f, value));

            var controller = new AnimatorController { name = "AMUSE float graph" };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        private static AnalyzableRendererFixture AddVerifiedTransparentRenderer(
            GameObject root)
        {
            var fixture = AddAnalyzableRenderer(root);
            Object.DestroyImmediate(fixture.Material);
            fixture.Material = VerifiedTransparentMaterial();
            fixture.Renderer.sharedMaterials = new[] { fixture.Material };
            return fixture;
        }

        private static Material VerifiedOpaqueMaterial()
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 1f);
            return material;
        }

        private static void AddDifferingAnimatedProperty(AnimationClip clip)
        {
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(
                    string.Empty,
                    typeof(SkinnedMeshRenderer),
                    "material._AlphaForceOpaque"),
                AnimationCurve.Constant(0f, 1f, 0f));
        }

        private static void AddAgreeingAnimatedProperty(AnimationClip clip)
        {
            AnimationUtility.SetEditorCurve(
                clip,
                EditorCurveBinding.FloatCurve(
                    string.Empty,
                    typeof(SkinnedMeshRenderer),
                    "material._AlphaForceOpaque"),
                AnimationCurve.Constant(0f, 1f, 1f));
        }

        private static void SetFirstLayerBlendingMode(
            AnimatorController controller,
            AnimatorLayerBlendingMode blendingMode)
        {
            var layers = controller.layers;
            layers[0].blendingMode = blendingMode;
            controller.layers = layers;
        }

        private static BlendTree ReplaceFirstStateWithUnnormalizedDirectTree(
            AnimatorController controller,
            AnimationClip clip)
        {
            var tree = new BlendTree
            {
                name = "AMUSE unnormalized Direct",
                blendType = BlendTreeType.Direct,
            };
            tree.AddChild(clip);

            var serialized = new SerializedObject(tree);
            serialized.Update();
            var normalized = serialized.FindProperty("m_NormalizedBlendValues");
            Assert.That(normalized, Is.Not.Null,
                "fixture precondition: Unity did not expose Direct normalization");
            normalized.boolValue = false;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            controller.layers[0].stateMachine.states[0].state.motion = tree;
            return tree;
        }

        private static AnimatorController AddIndependentMaterialAssignments(
            GameObject root,
            int slotCount,
            ICollection<Material> ownedMaterials,
            out AnimationClip clip)
        {
            clip = new AnimationClip { name = "AMUSE independent slot assignments" };
            for (var slot = 0; slot < slotCount; slot++)
            {
                var first = VerifiedOpaqueMaterial();
                var second = VerifiedOpaqueMaterial();
                ownedMaterials.Add(first);
                ownedMaterials.Add(second);
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        string.Empty,
                        typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[" + slot + "]"),
                    new[]
                    {
                        new ObjectReferenceKeyframe
                        {
                            time = 0f,
                            value = first,
                        },
                        new ObjectReferenceKeyframe
                        {
                            time = 1f,
                            value = second,
                        },
                    });
            }

            var controller = new AnimatorController { name = "AMUSE slot assignment graph" };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        private static AnimatorController AddAnimatedMaterialAssignment(
            GameObject root,
            Material material,
            out AnimationClip clip,
            string path = "")
        {
            clip = new AnimationClip { name = "AMUSE material assignment" };
            AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        path,
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"),
                new[]
                {
                    new ObjectReferenceKeyframe
                    {
                        time = 0f,
                        value = material,
                    },
                });

            var controller = new AnimatorController { name = "AMUSE material graph" };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        /// <summary>
        /// Renderer-scoped material-swap closure driven through the production
        /// renderer loop. Two renderers share one committed graph in which only
        /// renderer B's material slot is animated; the injected closed capturer
        /// records the batch each renderer capture receives.
        /// <para>
        /// This enters <see cref="AmusePlatformFinishPass"/>'s own Execute — the
        /// existing selector/capturer/resolver seam — rather than calling capture
        /// directly, so it falsifies a production loop that failed to thread each
        /// renderer's path: graph-wide closure would hand BOTH captures the same
        /// two materials.
        /// </para>
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_MaterialSwapClosureIsScopedToTheAnalyzedRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE renderer-scoped swap closure");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            var fixtureA = default(AnalyzableRendererFixture);
            var fixtureB = default(AnalyzableRendererFixture);
            AnimatorController controller = null;
            AnimationClip clip = null;
            Material swapped = null;

            try
            {
                var childA = new GameObject("RendererA");
                childA.transform.SetParent(root.transform, false);
                fixtureA = AddVerifiedOpaqueRenderer(childA);

                var childB = new GameObject("RendererB");
                childB.transform.SetParent(root.transform, false);
                fixtureB = AddVerifiedOpaqueRenderer(childB);

                swapped = VerifiedOpaqueMaterial();

                // Only renderer B's slot 0 is animated. Renderer A is untouched
                // by animation, so every material it ever holds is its current
                // one.
                controller = AddAnimatedObjectReference(
                    root,
                    "RendererB",
                    "m_Materials.Array.data[0]",
                    swapped,
                    out clip);

                var batches = new List<Material[]>();

                bool RecordingCapturer(
                    IReadOnlyList<Material> materials,
                    IReadOnlyList<CapturedAlphaMaterialFamily> families,
                    MaterialEvidenceRequest request,
                    AlphaPolicyBounds bounds,
                    int cutoutRawMipCap,
                    int exactRawMipCap,
                    out ClosedAlphaCaptureOutcome captured)
                {
                    batches.Add(materials.ToArray());
                    return CaptureVerifiedFixtureMaterials(
                        materials, families, request, bounds,
                        cutoutRawMipCap, exactRawMipCap, out captured);
                }

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                // The production renderer loop, including the path it derives
                // per renderer and threads into capture.
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    RecordingCapturer,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    batches, Has.Count.EqualTo(2),
                    "the production loop must capture exactly once per renderer");

                // Order-independent: NDMF/Unity does not promise renderer
                // enumeration order, and the claim does not depend on it.
                var batchSizes = batches
                    .Select(batch => batch.Length)
                    .OrderBy(size => size)
                    .ToArray();

                CollectionAssert.AreEqual(
                    new[] { 1, 2 },
                    batchSizes,
                    "graph-wide closure hands every renderer the same admitted " +
                    "set, which would be {2, 2} here; {1, 2} is only reachable " +
                    "when each capture is scoped to its own renderer path");

                var isolated = batches.Single(batch => batch.Length == 1);
                var owning = batches.Single(batch => batch.Length == 2);

                CollectionAssert.AreEqual(
                    new[] { fixtureA.Material },
                    isolated,
                    "the unanimated renderer's batch must hold only its own " +
                    "current material");
                CollectionAssert.AreEquivalent(
                    new[] { fixtureB.Material, swapped },
                    owning,
                    "the owning renderer must still close over its current and " +
                    "swapped materials");

                Assert.That(
                    amuse.AnalyzedRendererCount, Is.EqualTo(2),
                    "both renderers are supported and opaque, so neither may be " +
                    "refused");
                Assert.That(amuse.SemanticallyRefusedRendererCount, Is.Zero);
            }
            finally
            {
                DisposeAnalyzableRenderer(fixtureA);
                DisposeAnalyzableRenderer(fixtureB);
                if (swapped != null) Object.DestroyImmediate(swapped);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// A verified Poiyomi fixture material whose alpha equation
        /// multiplies the sampled alpha by a constant above one. The
        /// resolver refuses an above-one multiplier before every other
        /// gate, including the texture-evidence lookup, so the material
        /// needs no texture asset. Distinct RGB tints keep two such
        /// materials distinct.
        /// </summary>
        private static Material VerifiedRefusedMultiplierMaterial(
            string name,
            float red,
            float green,
            float blue)
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", 0f);
            material.SetFloat("_MainAlphaMaskMode", 0f);
            material.SetColor("_Color", new Color(red, green, blue, 1.5f));
            material.name = name;
            return material;
        }

        private static AnimatorController AddAnimatedMaterialSwap(
            GameObject root,
            Material first,
            Material second,
            out AnimationClip clip)
        {
            clip = new AnimationClip { name = "AMUSE material swap" };
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(
                    string.Empty,
                    typeof(SkinnedMeshRenderer),
                    "m_Materials.Array.data[0]"),
                new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = first },
                    new ObjectReferenceKeyframe { time = 1f, value = second },
                });

            var controller =
                new AnimatorController { name = "AMUSE material swap graph" };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        private static List<string> SlotResolutionEntryMessages(
            List<ErrorContext> reports)
        {
            var messages = new List<string>();
            foreach (var entry in reports)
            {
                if (entry.TheError is SimpleError simple &&
                    simple.TitleKey != null &&
                    simple.TitleKey.StartsWith(
                        "amuse.slotResolution.", System.StringComparison.Ordinal))
                {
                    messages.Add(simple.ToMessage());
                }
            }

            return messages;
        }

        /// <summary>
        /// A resolved slot whose admitted material's alpha proof refused
        /// with UnsupportedMultiplier stays resolved: no
        /// amuse.slotAnalysis.Refusal entry appears, and exactly one
        /// amuse.slotResolution.UnsupportedMultiplier entry names the
        /// lost proof reason. The summary is a census record, so its
        /// analyzed-renderer count equals the unmodified fixture
        /// baseline.
        /// </summary>
        [Test]
        public void ResolutionRefusedSlotReportsOneDiagnosticEntry()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE slot resolution refused");
            var fixture = default(AnalyzableRendererFixture);
            Material refused = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                refused = VerifiedRefusedMultiplierMaterial(
                    "AMUSE refused multiplier", 1f, 1f, 1f);
                Object.DestroyImmediate(fixture.Material);
                fixture.Material = refused;
                fixture.Renderer.sharedMaterials = new[] { refused };

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly));

                var refusedEntries = SlotResolutionEntryMessages(reports);
                var slotRefusalEntries = 0;
                foreach (var entry in reports)
                {
                    if (entry.TheError is SimpleError simple &&
                        simple.TitleKey == "amuse.slotAnalysis.Refusal")
                    {
                        slotRefusalEntries++;
                    }
                }

                Assert.That(refusedEntries, Has.Count.EqualTo(1),
                    "one refused material resolution is exactly one " +
                    "diagnostic entry");
                Assert.That(refusedEntries[0],
                    Does.Contain("AMUSE refused multiplier"),
                    "the entry must name the offender material");

                Assert.That(slotRefusalEntries, Is.Zero,
                    "the slot stays resolved, so no slot-refusal entry " +
                    "may appear for it");

                // The summary line is the apply pass's census record,
                // built from the counts the finish pass recorded. Report
                // it from those recorded counts, exactly as the apply
                // pass does, so the assertion reads the same line a
                // build prints.
                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.ReachedRendererAnalysis, Is.True,
                    "fixture precondition: the run reached renderer " +
                    "analysis, so a build would print a summary");
                var summaryReports = ErrorReport.CaptureErrors(() =>
                    AmuseReports.AvatarSummary(
                        root,
                        amuse.AnalyzedRendererCount,
                        amuse.AppliedOpaqueTriangleCount,
                        amuse.UntouchedRendererCount,
                        amuse.Lifecycle.BuildPath,
                        amuse.AlphaPolicyActive,
                        amuse.CutoutSeparatorOff ||
                            amuse.TransparentSeparatorOff,
                        amuse.SamplingTarget,
                        amuse.SamplingPolicy));
                AmuseBuildStatusStore.Forget();

                Assert.That(summaryReports, Has.Count.EqualTo(1),
                    "the analyzed build reports exactly one summary entry");

                // The unmodified verified fixture baseline analyzes one
                // renderer. The diagnostic is report-only, so the census
                // summary must carry the same count.
                Assert.That(summaryReports[0].TheError.ToMessage(),
                    Does.Contain("analyzed 1 renderers"),
                    "the diagnostic must not change the analyzed-renderer " +
                    "count from the unmodified fixture baseline");
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
            }
        }

        // --- Falsifier 1: reading the deduped Resolutions list ---
        // Two admitted materials refusing with the same failure merge
        // into one entry in the stored deduped list. The emission must
        // walk the raw pre-dedup per-material list, so two entries with
        // two distinct material names appear.
        [Test]
        public void ResolutionRefusedSlotReportsOneEntryPerAdmittedMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE two refused materials");
            var fixture = default(AnalyzableRendererFixture);
            Material first = null;
            Material second = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                fixture = AddVerifiedOpaqueRenderer(root);
                first = VerifiedRefusedMultiplierMaterial(
                    "AMUSE refuser one", 1f, 0f, 0f);
                second = VerifiedRefusedMultiplierMaterial(
                    "AMUSE refuser two", 0f, 1f, 0f);
                Object.DestroyImmediate(fixture.Material);
                fixture.Material = first;
                fixture.Renderer.sharedMaterials = new[] { first };
                controller = AddAnimatedMaterialSwap(
                    root, first, second, out clip);

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly));

                var refusedEntries = SlotResolutionEntryMessages(reports);

                Assert.That(refusedEntries, Has.Count.EqualTo(2),
                    "two refusing materials are two entries, never one " +
                    "deduped entry");
                // Admission is current-first, then clip value order, so
                // the raw list order is pinned here too.
                Assert.That(refusedEntries[0],
                    Does.Contain("AMUSE refuser one"));
                Assert.That(refusedEntries[1],
                    Does.Contain("AMUSE refuser two"));
            }
            finally
            {
                DisposeAnalyzableRenderer(fixture);
                if (second != null) Object.DestroyImmediate(second);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        // --- Falsifier 2: indexing AdmittedMaterials directly ---
        // Slot 0 swaps between its current material and a third
        // material, while slot 1 holds the second admitted material.
        // Admission lists currents first, so slot 0 admits indices
        // [0, 2]: the offender at admitted index 2 is not the material
        // at loop index 1.
        [Test]
        public void ResolutionRefusedEntryNamesTheAdmittedIndexMaterial()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE noncontiguous admission");
            Material slotZeroCurrent = null;
            Material slotOneCurrent = null;
            Material offender = null;
            Mesh mesh = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                slotZeroCurrent = VerifiedForceOpaqueMaterial(1f);
                slotZeroCurrent.name = "AMUSE slot zero current";
                slotOneCurrent = VerifiedForceOpaqueMaterial(1f);
                slotOneCurrent.name = "AMUSE slot one current";
                offender = VerifiedRefusedMultiplierMaterial(
                    "AMUSE noncontiguous offender", 1f, 0f, 0f);
                AddTwoSlotRenderer(
                    root, slotZeroCurrent, slotOneCurrent, out mesh);
                controller = AddAnimatedMaterialSwap(
                    root, slotZeroCurrent, offender, out clip);

                root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
                FixtureAvatarIdentity.RequireVrcDescriptorSupport();
                FixtureAvatarIdentity.AttachVrcDescriptor(root);
                FixtureProofScope.PinAllSizes(root);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);

                var reports = ErrorReport.CaptureErrors(() =>
                    AmusePlatformFinishPass.Execute(
                        context,
                        SupportedFacts(),
                        SelectVerifiedFixtureRequest,
                        CaptureVerifiedFixtureMaterials,
                        VerifiedAlphaOnly));

                var refusedEntries = SlotResolutionEntryMessages(reports);

                Assert.That(refusedEntries, Has.Count.EqualTo(1),
                    "only slot 0's second admitted material refused");
                Assert.That(refusedEntries[0],
                    Does.Contain("AMUSE noncontiguous offender"),
                    "the entry must name the material at the admitted " +
                    "index, not the material at the loop index");
                Assert.That(refusedEntries[0],
                    Does.Not.Contain("AMUSE slot one current"),
                    "AdmittedMaterials[i] is the loop-index material; the " +
                    "entry must go through AdmittedMaterialIndices");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (slotZeroCurrent != null)
                    Object.DestroyImmediate(slotZeroCurrent);
                if (slotOneCurrent != null)
                    Object.DestroyImmediate(slotOneCurrent);
                if (offender != null) Object.DestroyImmediate(offender);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// One renderer-wide proof-relevant curve; two slots whose admitted
        /// materials disagree about it. Slot 0's captured serialized default
        /// differs from the animated singleton, so its admission returns
        /// SourcesDisagree; slot 1's default is exactly that singleton, so it
        /// admits and proves its triangle opaque.
        /// <para>
        /// The failure is post-closure and genuinely slot-scoped, so it must not
        /// refuse the renderer. The per-slot loop previously returned on slot 0,
        /// which discarded slot 1's provable triangle and counted a renderer
        /// refusal for a fact slot 1 does not depend on.
        /// </para>
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_PostClosureSlotRefusalKeepsTheValidSibling()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE post-closure slot refusal");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material refusing = null;
            Material resolving = null;
            Mesh mesh = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                refusing = VerifiedForceOpaqueMaterial(0f);
                var renderer = AddTwoSlotRenderer(
                    root, resolving, refusing, out mesh);
                controller = AddRendererWideForceOpaqueGraph(root, out clip);

                AssertTwoSlotTriangleFixture(mesh);
                Assert.That(
                    resolving.GetFloat("_AlphaForceOpaque"), Is.EqualTo(1f),
                    "fixture precondition: slot 0's default must equal the " +
                    "animated singleton");
                Assert.That(
                    refusing.GetFloat("_AlphaForceOpaque"), Is.EqualTo(0f),
                    "fixture precondition: slot 1's default must differ from the " +
                    "animated singleton");

                var evidence = CaptureVerifiedRuntimeStateEvidence(root, renderer);
                AssertRendererWideForceOpaqueFixture(evidence);

                // Each slot's outcome under that one shared binding, pinned on
                // its own single-slot renderer so the claim stays true whatever
                // the multi-slot loop does.
                Assert.That(
                    AnalyzeSingleSlotUnderRendererWideForceOpaque(
                        resolving, out var resolvedCandidates),
                    Is.EqualTo(RendererAnalysisRefusal.None),
                    "fixture precondition: slot 0's material must admit and resolve");
                Assert.That(
                    resolvedCandidates, Is.EqualTo(1),
                    "fixture precondition: slot 0 must prove exactly one opaque " +
                    "triangle on its own");
                Assert.That(
                    AnalyzeSingleSlotUnderRendererWideForceOpaque(
                        refusing, out var refusedCandidates),
                    Is.EqualTo(RendererAnalysisRefusal
                        .AnimatedMaterialPropertyNotSingleton),
                    "fixture precondition: slot 1's material must refuse admission");
                Assert.That(refusedCandidates, Is.Zero);
                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.AvatarRefusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "one slot's post-closure admission failure refused the whole " +
                    "renderer");
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton),
                    Is.Zero);
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "exactly the resolving slot's triangle may be an opaque " +
                    "candidate: zero means the slot refusal still escalated, and " +
                    "two means the refused slot was treated as proven");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (refusing != null) Object.DestroyImmediate(refusing);
                if (resolving != null) Object.DestroyImmediate(resolving);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// The jewelry-renderer shape: slot 0's material attests and proves
        /// its triangle opaque, while sibling slot 1's material fails family
        /// selection outright. The unattested material must poison only slot
        /// 1; slot 0's proof does not depend on it. Before per-slot
        /// narrowing, one unattested slot material failed the renderer's
        /// whole material closure.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_UnattestedSiblingSlotKeepsTheProvenSlotConvertible()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE unattested sibling slot");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material resolving = null;
            Material unattested = null;
            Mesh mesh = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                unattested = new Material(Shader.Find("Unlit/Color"));
                AddTwoSlotRenderer(root, resolving, unattested, out mesh);
                AssertTwoSlotTriangleFixture(mesh);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectExceptUnlit,
                    CaptureVerifiedFixtureMaterials,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "the unattested sibling slot refused the whole renderer");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.Zero);
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "exactly the attested slot's triangle may be an opaque " +
                    "candidate: zero means the sibling still refused the " +
                    "renderer, and two means the unattested slot was " +
                    "treated as proven");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (resolving != null) Object.DestroyImmediate(resolving);
                if (unattested != null) Object.DestroyImmediate(unattested);
            }
        }

        /// <summary>
        /// Multi-avatar animation clip tolerance:
        /// 1. An inert curve targeting MeshRenderer on a SkinnedMeshRenderer with null value.
        /// 2. An out-of-range slot curve targeting slot 3 on a 2-slot renderer.
        /// Both curves must be safely ignored: the MeshRenderer curve because its
        /// component type does not match the renderer, and slot 3 because out-of-range
        /// slots are tolerated by default.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_MismatchedComponentAndOutOfRangeCurvesAreIgnored()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE cross-avatar tolerance");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material resolving = null;
            Material refusing = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                refusing = VerifiedForceOpaqueMaterial(0f);
                // The multiply mask slice admits the declared mask mode 2, so
                // a fresh material no longer refuses on the mask. The refusing
                // slot pins the saturating mode 3 instead, which keeps the
                // mixed-slot fixture: one slot proves, one slot refuses.
                refusing.SetFloat("_MainAlphaMaskMode", 3f);
                var renderer = AddTwoSlotRenderer(
                    root, resolving, refusing, out mesh);
                AssertTwoSlotTriangleFixture(mesh);

                clip = new AnimationClip { name = "cross_avatar_clip" };
                // 1. Inert curve targeting MeshRenderer with null value
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "", typeof(MeshRenderer),
                        "m_Materials.Array.data[0]"),
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = null } });
                // 2. Out-of-range slot curve targeting slot 3 on a 2-slot SkinnedMeshRenderer
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "", typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[3]"),
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = resolving } });

                controller = new AnimatorController
                {
                    name = "cross_avatar_controller",
                };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                root.AddComponent<Animator>().runtimeAnimatorController = controller;

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "incompatible and out-of-range curves must not refuse the renderer");
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.Zero);
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1));
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (refusing != null) Object.DestroyImmediate(refusing);
                if (resolving != null) Object.DestroyImmediate(resolving);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// A null keyframe on one slot's swap curve is a fact about that
        /// slot. The renderer must stay analyzed, the healthy sibling slot
        /// must keep its proven triangles, and no renderer-wide closure
        /// refusal may appear.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_InvalidSwapOnOneSlotKeepsTheSiblingConvertible()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE invalid swap sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material resolving = null;
            Material failed = null;
            Mesh mesh = null;
            AnimationClip clip = null;
            AnimatorController controller = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                failed = VerifiedForceOpaqueMaterial(1f);
                var renderer = AddTwoSlotRenderer(
                    root, resolving, failed, out mesh);
                AssertTwoSlotTriangleFixture(mesh);

                clip = new AnimationClip { name = "invalid_swap_clip" };
                AnimationUtility.SetObjectReferenceCurve(
                    clip,
                    EditorCurveBinding.PPtrCurve(
                        "", typeof(SkinnedMeshRenderer),
                        "m_Materials.Array.data[1]"),
                    new[] { new ObjectReferenceKeyframe { time = 0f, value = null } });
                controller = new AnimatorController
                {
                    name = "invalid_swap_controller",
                };
                controller.AddLayer("L0");
                controller.layers[0].stateMachine.AddState("S0").motion = clip;
                root.AddComponent<Animator>().runtimeAnimatorController = controller;

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.Zero,
                    "a slot-scoped swap failure must not refuse the renderer");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the healthy sibling slot must keep its proven triangle");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (failed != null) Object.DestroyImmediate(failed);
                if (resolving != null) Object.DestroyImmediate(resolving);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        /// <summary>
        /// An unassigned current material on one slot is a fact about that
        /// slot. The renderer must stay analyzed and the assigned sibling
        /// slot must keep its proven triangles.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_MissingCurrentSlotKeepsTheSiblingConvertible()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE missing current sibling");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material resolving = null;
            Mesh mesh = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                var renderer = AddTwoSlotRenderer(
                    root, resolving, null, out mesh);
                AssertTwoSlotTriangleFixture(mesh);
                renderer.sharedMaterials = new[] { resolving, null };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.Zero,
                    "an unassigned slot must not refuse the renderer");
                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.EqualTo(1),
                    "the assigned sibling slot must keep its proven triangle");
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (resolving != null) Object.DestroyImmediate(resolving);
            }
        }

        /// <summary>
        /// When every slot fails closure there is nothing to resolve, so the
        /// renderer refuses exactly as before, with the closure reason.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_AllSlotsClosureFailedStillRefuseTheRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE all slots failed");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Mesh mesh = null;

            try
            {
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new Material[] { null };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal.MaterialDependencyClosureFailed),
                    Is.EqualTo(1),
                    "a renderer whose every slot failed closure refuses");
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>
        /// --- Falsifier 1 companion at the production entry: a batch whose
        /// every member fails attestation refuses its slots through the
        /// unsupported sentinel, and a renderer with nothing left resolvable
        /// keeps its renderer-level refusal through the all-slots-failed
        /// mirror. A capturer bool that names no material is a defect the
        /// capture throws on; it never refuses a renderer.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_AllSlotsFailedBatchStillRefusesTheRenderer()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE closed capture refusal");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material resolving = null;
            Mesh mesh = null;

            try
            {
                resolving = VerifiedForceOpaqueMaterial(1f);
                AddTwoSlotRenderer(root, resolving, resolving, out mesh);

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CapturerFailsAllOrdinals,
                    ResolvingVerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(amuse.AvatarRefusal,
                    Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AdmittedMaterialSemanticsUnknown),
                    Is.EqualTo(1),
                    "a batch whose every member failed attestation refuses " +
                    "the renderer on its unresolvable slots");
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (resolving != null) Object.DestroyImmediate(resolving);
            }
        }

        private static bool CapturerFailsAllOrdinals(
            IReadOnlyList<Material> materials,
            IReadOnlyList<CapturedAlphaMaterialFamily> families,
            MaterialEvidenceRequest request,
            AlphaPolicyBounds bounds,
            int cutoutRawMipCap,
            int exactRawMipCap,
            out ClosedAlphaCaptureOutcome captured)
        {
            var ordinals = System.Linq.Enumerable.Range(0, materials.Count).ToArray();
            captured = new ClosedAlphaCaptureOutcome(
                System.Array.Empty<CapturedAlphaMaterial>(), ordinals);
            return true;
        }


        /// <summary>
        /// Delegates to the shared verified seam but refuses family
        /// selection for the Unlit/Color stand-in, so the per-slot narrowing
        /// is driven through production's real selection-contract: false
        /// means unattested, never renderer-wide failure.
        /// </summary>
        private static bool SelectExceptUnlit(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            if (material != null &&
                material.shader == Shader.Find("Unlit/Color"))
            {
                family = CapturedAlphaMaterialFamily.Unsupported;
                alphaRelevance = null;
                captureSchema = null;
                return false;
            }

            return SelectVerifiedFixtureRequest(
                material, out family, out alphaRelevance, out captureSchema);
        }

        /// <summary>
        /// The shared verified resolver is family-blind and reads Poiyomi
        /// properties off any material it receives. The sentinel carries
        /// empty evidence, so this wrapper routes it the way production's
        /// own AnalyzeAlphaMaterial does: family first, all-Unknown for
        /// Unsupported.
        /// </summary>
        private static CapturedAlphaSemantics ResolvingVerifiedAlphaOnly(
            CapturedAlphaMaterial material)
        {
            if (material.Family ==
                    CapturedAlphaMaterialFamily.Unsupported)
            {
                return CapturedAlphaSemantics.AllUnknown();
            }

            return VerifiedAlphaOnly(material);
        }

        /// <summary>
        /// The same fixture with no slot able to admit the animated value. With
        /// nothing resolved there is no partial result to preserve, so the
        /// renderer keeps its existing refusal, reason and accounting exactly.
        /// </summary>
        [Test]
        public void RuntimeStateProductionEntry_EverySlotFailingRefusesTheRendererOnce()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE every slot refuses");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Material first = null;
            Material second = null;
            Mesh mesh = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                first = VerifiedForceOpaqueMaterial(0f);
                second = VerifiedForceOpaqueMaterial(0f);
                var renderer = AddTwoSlotRenderer(root, first, second, out mesh);
                controller = AddRendererWideForceOpaqueGraph(root, out clip);

                AssertTwoSlotTriangleFixture(mesh);
                var evidence = CaptureVerifiedRuntimeStateEvidence(root, renderer);
                AssertRendererWideForceOpaqueFixture(evidence);

                Assert.That(
                    AnalyzeSingleSlotUnderRendererWideForceOpaque(
                        first, out _),
                    Is.EqualTo(RendererAnalysisRefusal
                        .AnimatedMaterialPropertyNotSingleton),
                    "fixture precondition: slot 0's material must refuse admission");
                Assert.That(
                    AnalyzeSingleSlotUnderRendererWideForceOpaque(
                        second, out _),
                    Is.EqualTo(RendererAnalysisRefusal
                        .AnimatedMaterialPropertyNotSingleton),
                    "fixture precondition: slot 1's material must refuse admission");

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly);

                var amuse = context.GetState<AmusePlatformFinishState>();
                Assert.That(
                    amuse.AvatarRefusal, Is.EqualTo(AvatarAnimationRefusal.None));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.EqualTo(1),
                    "the renderer must still be refused exactly once when no slot " +
                    "resolves");
                Assert.That(
                    amuse.RendererRefusalCount(
                        RendererAnalysisRefusal
                            .AnimatedMaterialPropertyNotSingleton),
                    Is.EqualTo(1),
                    "the existing refusal reason must be preserved unchanged");
                Assert.That(amuse.AnalyzedRendererCount, Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount, Is.Zero);
            }
            finally
            {
                if (mesh != null) Object.DestroyImmediate(mesh);
                AlphaSeparationTestLifecycle.DestroyCommittedCloneRecursive(root, controller);
                Object.DestroyImmediate(root);
                if (first != null) Object.DestroyImmediate(first);
                if (second != null) Object.DestroyImmediate(second);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        [Test]
        public void RecordPlayModeRendererRefusalUsesScenePathAndResolvesMaterial()
        {
            var state = new AmusePlatformFinishState();
            var sceneRoot = new GameObject("SceneRoot");
            const string testMatPath = "Assets/AmuseTests_RefusalTestMat.mat";

            try
            {
                var sceneChild = new GameObject("MyRenderer");
                sceneChild.transform.SetParent(sceneRoot.transform, false);
                var sourceMat = new Material(Shader.Find("Standard"));
                AssetDatabase.CreateAsset(sourceMat, testMatPath);

                var registry = new nadena.dev.ndmf.ObjectRegistry(sceneRoot.transform);
                using (new nadena.dev.ndmf.ObjectRegistryScope(registry))
                {
                    var mr = sceneChild.AddComponent<MeshRenderer>();
                    var cloneMat = new Material(sourceMat);
                    mr.sharedMaterials = new[] { cloneMat };

                    ((nadena.dev.ndmf.IObjectRegistry)registry).GetReference(mr, true);
                    ((nadena.dev.ndmf.IObjectRegistry)registry).RegisterReplacedObject(sourceMat, cloneMat);

                    AmusePlatformFinishPass.RecordPlayModeRendererRefusal(
                        state, mr, "Armature/Hips/MyRenderer", typeof(MeshRenderer).FullName,
                        RendererAnalysisRefusal.UnsupportedRendererType, 1, 1, null);

                    Assert.That(state.PlayModeRendererRows.Count, Is.EqualTo(2));
                    Assert.That(state.PlayModeRendererRows[0].rendererPath, Is.EqualTo("MyRenderer"));
                    Assert.That(state.PlayModeRendererRows[1].rendererPath, Is.EqualTo("MyRenderer"));
                    Assert.That(state.PlayModeRendererRows[1].sourceMaterialPath, Is.EqualTo(testMatPath));
                }
            }
            finally
            {
                AssetDatabase.DeleteAsset(testMatPath);
                UnityEngine.Object.DestroyImmediate(sceneRoot);
            }
        }

        /// <summary>
        /// A play-mode slot refusal row must name the renderer's refusal
        /// cause through the shared report string table. The generic
        /// unsupported-material sentence survives only behind the
        /// corrupt-key guard.
        /// </summary>
        [Test]
        public void ARefusedSlotRowCarriesTheNamedCause()
        {
            var state = new AmusePlatformFinishState();
            AmusePlatformFinishPass.RecordPlayModeRendererRefusal(
                state, null, "Armature/Hips/MyRenderer", typeof(MeshRenderer).FullName,
                RendererAnalysisRefusal.MissingMesh, 1, 2, null);

            var slotRows = state.PlayModeRendererRows
                .Where(row => row.kind == MaterialTransformationRowKind.Slot).ToList();
            Assert.That(slotRows.Count, Is.EqualTo(2));
            Assert.That(
                slotRows.All(row => row.sentence.Contains("mesh")),
                "the row names the cause; it is not the generic " +
                "unsupported-material sentence");
        }

        /// <summary>
        /// The slot resolution path must name the refusal cause the same
        /// way: the unresolved slot's row reads the per-cause table
        /// entry, not the fixed generic sentence.
        /// </summary>
        [Test]
        public void ARefusedSlotResolutionRowCarriesTheNamedCause()
        {
            var state = new AmusePlatformFinishState();
            var plan = new MeshSeparationPlan(
                new MeshSeparationInput(0, new SubmeshSeparationInput[0]),
                new SubmeshSeparationPlan[0],
                false, false, 0, 0);
            var slotResults = new[]
            {
                SlotResolutionResult.Refused(RendererAnalysisRefusal.MissingMesh)
            };

            AmusePlatformFinishPass.RecordPlayModeSlots(
                state, null, "Armature/Hips/MyRenderer", typeof(MeshRenderer).FullName,
                plan, slotResults, null, new[] { 0 }, new[] { 0 }, new[] { false });

            var slotRows = state.PlayModeRendererRows
                .Where(row => row.kind == MaterialTransformationRowKind.Slot).ToList();
            Assert.That(slotRows.Count, Is.EqualTo(1));
            Assert.That(
                slotRows.All(row => row.sentence.Contains("mesh")),
                "the row names the cause; it is not the generic " +
                "unsupported-material sentence");
        }

        /// <summary>
        /// The play record and the preview read one verdict ladder. A slot
        /// whose separator switch is off shows "Skipped" in the preview.
        /// The play record must show the same sentence, and a not-applied
        /// update must keep it. Before, it said "Splittable" and then
        /// "Untouchable".
        /// </summary>
        [Test]
        public void ASeparatorOffSlotRecordsTheSkippedSentenceOfThePreview()
        {
            var state = new AmusePlatformFinishState();
            var plan = new MeshSeparationPlan(
                null,
                new[]
                {
                    new SubmeshSeparationPlan(
                        0, 0, new int[3], new int[1],
                        SubmeshSeparationDisposition.Split),
                },
                false, false, 0, 0);
            var slotResults = new[]
            {
                SlotResolutionResult.Resolved(System.Array.Empty<AlphaResolution>()),
            };

            AmusePlatformFinishPass.RecordPlayModeSlots(
                state, null, "Armature/Hips/MyRenderer", typeof(MeshRenderer).FullName,
                plan, slotResults, null, new[] { 0 }, new[] { 0 }, new[] { true });

            var skipped = Alrauna.Amuse.Editor.DryRun.RowText.SeparatorOffSlotSentence();
            Assert.That(state.PlayModeRendererRows, Has.Count.EqualTo(1));
            Assert.That(state.PlayModeRendererRows[0].sentence, Is.EqualTo(skipped));

            AlphaSeparationApply.UpdateAppliedMovedTriangles(
                state, new HashSet<(string path, int slot)>());
            Assert.That(state.PlayModeRendererRows[0].sentence, Is.EqualTo(skipped));
            Assert.That(state.PlayModeRendererRows[0].movedTriangles, Is.EqualTo(0));
        }

        /// <summary>
        /// The preserve gate folds the mixed-half slot: one proven opaque
        /// triangle and one unproven triangle, with the stored preserve
        /// value at 100. Preparation re-cuts the plan, and the apply pass
        /// executes the re-cut plan. The play record must describe that
        /// same re-cut plan: the folded slot reads as converted, not as
        /// an unconverted splittable slot.
        /// </summary>
        [Test]
        public void AFoldedSlotRecordsTheConvertedOutcomeNotTheUnfoldedOne()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE folded play row fixture");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var optimizer = root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Mesh mesh = null;
            Material material = null;

            try
            {
                var serialized = new SerializedObject(optimizer);
                serialized.FindProperty(
                        "_minimumOpaqueCoverageToPreservePercent")
                    .intValue = 100;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                EnsureSamplingPolicyFolder();
                var mixed = ImportMixedHalfTexture(
                    "folded_play_row_halves", MixedHalfAlphaPixels());
                mesh = MixedHalfMesh();
                material = SampledAlphaMaterial(mixed);
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                SeedRetainedHostBindings(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(buildPath: AmuseBuildPath.ApplyOnPlay),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly,
                    VerifiedPoiyomiTestSeams.VerifiedConversion);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(amuse.SemanticallyRefusedRendererCount,
                    Is.Zero);
                Assert.That(amuse.OpaqueCandidateTriangleCount,
                    Is.EqualTo(1),
                    "fixture precondition: the unfolded plan must prove " +
                    "only the opaque-half triangle");
                Assert.That(amuse.Separation, Is.Not.Null,
                    "fixture precondition: the folded slot must survive " +
                    "preparation, so the apply holds a plan to execute");

                var rows = amuse.PlayModeRendererRows
                    .Where(r => r.kind == MaterialTransformationRowKind.Slot && r.slotIndex == 0)
                    .ToList();
                Assert.That(rows, Has.Count.EqualTo(1),
                    "the resolved folded slot must record one play row");
                var row = rows[0];
                Assert.That(row.sentence, Is.Not.Contains("Splittable:"),
                    "the folded slot must not read as an unconverted " +
                    "splittable slot");
                Assert.That(row.sentence, Does.Contain(
                        "Convertable: 2 out of 2"),
                    "the row must describe the converted outcome the " +
                    "apply executes");
                Assert.That(row.provenTriangles, Is.EqualTo(2),
                    "the folded plan proves both triangles");
                Assert.That(row.totalTriangles, Is.EqualTo(2));
            }
            finally
            {
                AlphaSeparationTestLifecycle
                    .DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (material != null) Object.DestroyImmediate(material);
                if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
                {
                    AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
                }
            }
        }

        /// <summary>
        /// A cutout slot and a transparent slot on one renderer, run
        /// through the full barrier with the arms' stored values set
        /// apart: the cutout coverage pair at 40 and 60 against the
        /// inert transparent pair, plus different stored cap and size
        /// values the proof arms scope by. The cutout slot folds only
        /// under the cutout pair's own preserve value. The transparent
        /// slot's opaque share sits below the cutout coverage minimum,
        /// so a renderer-wide cutout pair refuses it. Only the per-slot
        /// arm split passes the pin. The cap and size scoping itself is
        /// pinned at the gather by the arm-scoping suite.
        /// </summary>
        [Test]
        public void MixedRendererHonorsEachArmsValuesEndToEnd()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE mixed arms end to end");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var optimizer = root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);

            // A first serialization round trip runs the one-time upgrade
            // backfill. The marker is then set, so the cutout edits below
            // keep their stored values.
            var primed = EditorJsonUtility.ToJson(optimizer);
            EditorJsonUtility.FromJsonOverwrite(primed, optimizer);

            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = 0;
            serialized.FindProperty("_minimumOpaqueCoverageToPreservePercent")
                .intValue = 0;
            serialized.FindProperty("_preserveTransparencyMinTextureSize")
                .intValue = 2;
            serialized.FindProperty("_cutoutMinimumOpaqueCoveragePercent")
                .intValue = 40;
            serialized.FindProperty(
                    "_cutoutMinimumOpaqueCoverageToPreservePercent")
                .intValue = 60;
            serialized.FindProperty("_cutoutPreserveTransparencyMinTextureSize")
                .intValue = FixtureProofScope.AllSizes;
            serialized.FindProperty("_cutoutPreserveTransparencyMaxMipLevel")
                .intValue = 0;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Mesh mesh = null;
            Material cutoutMaterial = null;
            Material transparentMaterial = null;

            try
            {
                EnsureSamplingPolicyFolder();
                var cutoutTexture = ImportMixedHalfTexture(
                    "mixed_arms_cutout",
                    MixedHalfAlphaPixels());
                var transparentTexture = ImportMixedHalfTexture(
                    "mixed_arms_transparent",
                    MixedHalfAlphaPixels());
                cutoutMaterial =
                    AlphaSeparationSplitTests.SplitAlphaMaterial(
                        cutoutTexture);
                cutoutMaterial.SetFloat("_Mode", 1f);
                transparentMaterial =
                    AlphaSeparationSplitTests.SplitAlphaMaterial(
                        transparentTexture);
                mesh = MixedArmsMesh();
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[]
                {
                    cutoutMaterial, transparentMaterial,
                };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                var state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings =
                    GenericPlatformAnimatorBindings.Instance;
                AmuseStructuralGraphCheck.Execute(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly,
                    VerifiedPoiyomiTestSeams.VerifiedConversion,
                    VerifiedLilToonTestSeams.VerifiedConversion);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be " +
                    "analyzable");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal
                            .OpaqueCoverageBelowMinimum),
                    Is.Zero,
                    "the transparent slot splits under its own inert " +
                    "pair, not under the cutout pair's 40 percent");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.Zero,
                    "fixture precondition: every surviving candidate " +
                    "converts");
                Assert.That(
                    amuse.OpaqueCandidateTriangleCount, Is.EqualTo(2),
                    "fixture precondition: one proven opaque triangle " +
                    "per slot before the fold re-cut");
                Assert.That(amuse.Separation, Is.Not.Null);
                var plan = amuse.Separation.Renderers[0].Plan;
                Assert.That(plan.Submeshes, Has.Count.EqualTo(2));
                var cutoutSlot = plan.Submeshes.Single(
                    entry => entry.SourceMaterialBindingIndex == 0);
                var transparentSlot = plan.Submeshes.Single(
                    entry => entry.SourceMaterialBindingIndex == 1);
                Assert.That(
                    cutoutSlot.Disposition,
                    Is.EqualTo(
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    "the cutout slot folds under the cutout pair's own " +
                    "60 percent preserve value");
                Assert.That(
                    cutoutSlot.OpaqueTriangleOrdinals, Has.Count.EqualTo(2));
                Assert.That(cutoutSlot.TransparentTriangleOrdinals, Is.Empty);
                Assert.That(
                    transparentSlot.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.Split),
                    "the transparent slot splits under its own inert " +
                    "pair");
                Assert.That(
                    transparentSlot.OpaqueTriangleOrdinals,
                    Has.Count.EqualTo(1));
                Assert.That(
                    transparentSlot.TransparentTriangleOrdinals,
                    Has.Count.EqualTo(3));
            }
            finally
            {
                AlphaSeparationTestLifecycle
                    .DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (cutoutMaterial != null)
                {
                    Object.DestroyImmediate(cutoutMaterial);
                }

                if (transparentMaterial != null)
                {
                    Object.DestroyImmediate(transparentMaterial);
                }

                if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
                {
                    AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
                }
            }
        }

        /// <summary>
        /// One cutout-preset Poiyomi slot and one plain Poiyomi slot on
        /// one renderer share the stored family and differ only in the
        /// recorded membership. The cutout pair's 60 percent preserve
        /// value folds the preset slot while the inert transparent pair
        /// keeps the plain slot a split, so only the recorded proof arm
        /// can select the pairs.
        /// </summary>
        [Test]
        public void PoiyomiSiblingsProveUnderDifferentPairs()
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            var root = new GameObject("AMUSE poiyomi sibling pins");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            var optimizer = root.AddComponent<
                Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            FixtureProofScope.AcceptDesktopAnisotropyDifferences(root);

            // A first serialization round trip runs the one-time upgrade
            // backfill. The marker is then set, so the cutout edits below
            // keep their stored values.
            var primed = EditorJsonUtility.ToJson(optimizer);
            EditorJsonUtility.FromJsonOverwrite(primed, optimizer);

            var serialized = new SerializedObject(optimizer);
            serialized.FindProperty("_minimumOpaqueCoveragePercent")
                .intValue = 0;
            serialized.FindProperty("_minimumOpaqueCoverageToPreservePercent")
                .intValue = 0;
            serialized.FindProperty("_cutoutMinimumOpaqueCoveragePercent")
                .intValue = 0;
            serialized.FindProperty(
                    "_cutoutMinimumOpaqueCoverageToPreservePercent")
                .intValue = 60;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Mesh mesh = null;
            Material presetMaterial = null;
            Material plainMaterial = null;

            try
            {
                EnsureSamplingPolicyFolder();
                var texture = ImportMixedHalfTexture(
                    "sibling_pins_halves",
                    MixedHalfAlphaPixels());
                presetMaterial =
                    PoiyomiFixtureTestBase.CreateVerifiedMaterial();
                PoiyomiFixtureTestBase.ApplyConvertibleRenderState(
                    presetMaterial);
                presetMaterial.SetFloat("_AlphaForceOpaque", 0f);
                presetMaterial.SetFloat("_MainAlphaMaskMode", 0f);
                presetMaterial.SetColor("_Color", new Color(1f, 1f, 1f, 1f));
                presetMaterial.SetFloat("_Mode", 1f);
                presetMaterial.SetFloat("_Cutoff", 0.5f);
                presetMaterial.SetTexture("_MainTex", texture);
                presetMaterial.SetTextureScale("_MainTex", Vector2.one);
                presetMaterial.SetTextureOffset("_MainTex", Vector2.zero);
                plainMaterial =
                    AlphaSeparationSplitTests.SplitAlphaMaterial(texture);
                mesh = TwoSplitSlotMesh();
                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[]
                {
                    presetMaterial, plainMaterial,
                };

                var context = AvatarProcessor.ProcessAvatar(
                    root, TestGenericPlatform.Instance);
                var state = context.GetState<AmusePlatformFinishState>();
                state.AnimatorBindings =
                    GenericPlatformAnimatorBindings.Instance;
                AmuseStructuralGraphCheck.Execute(context);
                AmusePlatformFinishPass.Execute(
                    context,
                    SupportedFacts(),
                    SelectVerifiedFixtureRequest,
                    CaptureVerifiedFixtureMaterials,
                    VerifiedAlphaOnly,
                    VerifiedPoiyomiTestSeams.VerifiedConversion);
                var amuse = context.GetState<AmusePlatformFinishState>();

                Assert.That(amuse.AnalyzedRendererCount, Is.EqualTo(1));
                Assert.That(
                    amuse.SemanticallyRefusedRendererCount, Is.Zero,
                    "fixture precondition: the renderer must be " +
                    "analyzable");
                Assert.That(
                    amuse.SlotRefusalCount(
                        AlphaSeparationSlotRefusal.OpaqueConversionRefused),
                    Is.Zero,
                    "fixture precondition: the plain sibling converts");
                Assert.That(amuse.Separation, Is.Not.Null);
                var plan = amuse.Separation.Renderers[0].Plan;
                Assert.That(plan.Submeshes, Has.Count.EqualTo(2));
                var presetSlot = plan.Submeshes.Single(
                    entry => entry.SourceMaterialBindingIndex == 0);
                var plainSlot = plan.Submeshes.Single(
                    entry => entry.SourceMaterialBindingIndex == 1);
                Assert.That(
                    presetSlot.Disposition,
                    Is.EqualTo(
                        SubmeshSeparationDisposition.WhollyOpaqueCandidate),
                    "the cutout preset folds under the cutout pair's " +
                    "own preserve value");
                Assert.That(
                    presetSlot.OpaqueTriangleOrdinals, Has.Count.EqualTo(2));
                Assert.That(presetSlot.TransparentTriangleOrdinals, Is.Empty);
                Assert.That(
                    plainSlot.Disposition,
                    Is.EqualTo(SubmeshSeparationDisposition.Split),
                    "the plain sibling stays a split under the " +
                    "transparent pair's inert preserve value");
                Assert.That(
                    plainSlot.OpaqueTriangleOrdinals, Has.Count.EqualTo(1));
                Assert.That(
                    plainSlot.TransparentTriangleOrdinals,
                    Has.Count.EqualTo(1));
            }
            finally
            {
                AlphaSeparationTestLifecycle
                    .DestroyCommittedCloneRecursive(root, null);
                Object.DestroyImmediate(root);
                if (mesh != null) Object.DestroyImmediate(mesh);
                if (presetMaterial != null)
                {
                    Object.DestroyImmediate(presetMaterial);
                }

                if (plainMaterial != null)
                {
                    Object.DestroyImmediate(plainMaterial);
                }

                if (AssetDatabase.IsValidFolder(SamplingPolicyTempFolder))
                {
                    AssetDatabase.DeleteAsset(SamplingPolicyTempFolder);
                }
            }
        }

        /// <summary>
        /// Submesh 0 carries one left-half triangle plus one right-half
        /// triangle. Submesh 1 carries one left-half triangle, then
        /// three right-half triangles, so its opaque share is 25
        /// percent. Both run over the mixed halves recipe.
        /// </summary>
        private static Mesh MixedArmsMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(4f, 0f, 0f),
                new Vector3(3f, 1f, 0f),
                new Vector3(6f, 0f, 0f),
                new Vector3(7f, 0f, 0f),
                new Vector3(6f, 1f, 0f),
                new Vector3(9f, 0f, 0f),
                new Vector3(10f, 0f, 0f),
                new Vector3(9f, 1f, 0f),
                new Vector3(12f, 0f, 0f),
                new Vector3(13f, 0f, 0f),
                new Vector3(12f, 1f, 0f),
                new Vector3(15f, 0f, 0f),
                new Vector3(16f, 0f, 0f),
                new Vector3(15f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0.10f, 0.10f),
                new Vector2(0.40f, 0.10f),
                new Vector2(0.10f, 0.40f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
                new Vector2(0.10f, 0.10f),
                new Vector2(0.40f, 0.10f),
                new Vector2(0.10f, 0.40f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            mesh.SetTriangles(
                new[] { 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17 }, 1);
            return mesh;
        }

        /// <summary>
        /// Two submeshes, each one left-half triangle plus one
        /// right-half triangle over the mixed halves recipe.
        /// </summary>
        private static Mesh TwoSplitSlotMesh()
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(0f, 0f, 0f),
                new Vector3(1f, 0f, 0f),
                new Vector3(0f, 1f, 0f),
                new Vector3(3f, 0f, 0f),
                new Vector3(4f, 0f, 0f),
                new Vector3(3f, 1f, 0f),
                new Vector3(6f, 0f, 0f),
                new Vector3(7f, 0f, 0f),
                new Vector3(6f, 1f, 0f),
                new Vector3(9f, 0f, 0f),
                new Vector3(10f, 0f, 0f),
                new Vector3(9f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0.10f, 0.10f),
                new Vector2(0.40f, 0.10f),
                new Vector2(0.10f, 0.40f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
                new Vector2(0.10f, 0.10f),
                new Vector2(0.40f, 0.10f),
                new Vector2(0.10f, 0.40f),
                new Vector2(0.60f, 0.60f),
                new Vector2(0.90f, 0.60f),
                new Vector2(0.60f, 0.90f),
            };
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 3, 4, 5 }, 0);
            mesh.SetTriangles(new[] { 6, 7, 8, 9, 10, 11 }, 1);
            return mesh;
        }

        private static void AssertTwoSlotTriangleFixture(Mesh mesh)
        {
            Assert.That(
                mesh.subMeshCount, Is.EqualTo(2),
                "fixture precondition: the renderer must present two submeshes");
            Assert.That(
                mesh.GetTriangles(0), Has.Length.EqualTo(3),
                "fixture precondition: slot 0 has no triangle to classify");
            Assert.That(
                mesh.GetTriangles(1), Has.Length.EqualTo(3),
                "fixture precondition: slot 1 has no triangle to classify");
        }

        /// <summary>
        /// Pins that closure succeeded and that exactly one renderer-wide
        /// proof-relevant binding, carrying one finite exact value, reaches both
        /// slots — so the two slots differ only in their captured materials.
        /// </summary>
        private static void AssertRendererWideForceOpaqueFixture(
            CapturedAnimationEvidence evidence)
        {
            Assert.That(evidence.CurrentMaterialIndices, Has.Count.EqualTo(2));
            Assert.That(
                evidence.CurrentMaterialIndices[0],
                Is.Not.EqualTo(evidence.CurrentMaterialIndices[1]),
                "fixture precondition: the two slots must retain distinct " +
                "admitted materials and must not collapse to the same admitted " +
                "material index");

            var relevant = evidence.Clips[0].FloatBindings
                .Where(binding => binding.PropertyName ==
                    "material._AlphaForceOpaque")
                .ToArray();
            Assert.That(
                relevant, Has.Length.EqualTo(1),
                "fixture precondition: the proof-relevant curve is not a single " +
                "renderer-wide binding");
            Assert.That(
                relevant[0].Path, Is.Empty,
                "fixture precondition: the binding must address the analyzed " +
                "renderer");
            Assert.That(
                relevant[0].IsFiniteExact, Is.True,
                "fixture precondition: a non-finite-exact curve refuses every " +
                "slot before any material's default is consulted");
            Assert.That(
                relevant[0].Values, Is.All.EqualTo(1f),
                "fixture precondition: the binding must carry one exact singleton");
        }

        /// <summary>
        /// The same renderer-wide binding over a renderer holding exactly one
        /// material, so each admitted material's own admission outcome is pinned
        /// independently of the multi-slot loop.
        /// </summary>
        private static RendererAnalysisRefusal
            AnalyzeSingleSlotUnderRendererWideForceOpaque(
                Material material,
                out int opaqueCandidateTriangleCount)
        {
            var root = new GameObject("AMUSE single-slot control");
            FixtureAvatarIdentity.AttachVrcDescriptor(root);
            root.AddComponent<Alrauna.Amuse.Runtime.AmuseAvatarOptimizer>();
            FixtureProofScope.PinAllSizes(root);
            Mesh mesh = null;
            AnimatorController controller = null;
            AnimationClip clip = null;

            try
            {
                mesh = new Mesh
                {
                    vertices = new[]
                    {
                        Vector3.zero,
                        Vector3.right,
                        Vector3.up,
                    },
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);

                var renderer = root.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };
                controller = AddRendererWideForceOpaqueGraph(root, out clip);

                var result = AnalyzeVerifiedRuntimeStates(root, renderer, out _);
                opaqueCandidateTriangleCount = result.OpaqueCandidateTriangleCount;
                return result.Refusal;
            }
            finally
            {
                // The material belongs to the caller and is deliberately not
                // destroyed here.
                if (mesh != null) Object.DestroyImmediate(mesh);
                Object.DestroyImmediate(root);
                if (clip != null) Object.DestroyImmediate(clip);
                if (controller != null) DestroyControllerGraph(controller);
            }
        }

        private static Material VerifiedForceOpaqueMaterial(float forceOpaque)
        {
            var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
            material.SetFloat("_AlphaForceOpaque", forceOpaque);
            return material;
        }

        private static SkinnedMeshRenderer AddTwoSlotRenderer(
            GameObject root,
            Material slotZero,
            Material slotOne,
            out Mesh mesh)
        {
            mesh = new Mesh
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
                subMeshCount = 2,
            };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            mesh.SetTriangles(new[] { 3, 4, 5 }, 1);

            var renderer = root.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = mesh;
            renderer.sharedMaterials = new[] { slotZero, slotOne };
            return renderer;
        }

        /// <summary>
        /// One clip carrying only the renderer-wide proof-relevant property, so
        /// the admitted set is exactly the renderer's current materials and no
        /// material-swap closure participates.
        /// </summary>
        private static AnimatorController AddRendererWideForceOpaqueGraph(
            GameObject root,
            out AnimationClip clip)
        {
            clip = new AnimationClip { name = "AMUSE renderer-wide property" };
            AddAgreeingAnimatedProperty(clip);

            var controller = new AnimatorController
            {
                name = "AMUSE renderer-wide property graph",
            };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        /// <summary>
        /// Authors one object-reference curve on the root renderer under an
        /// arbitrary property name, so a fixture can present the committed graph
        /// with binding syntax Unity's own generator does not emit.
        /// </summary>
        private static AnimatorController AddAnimatedObjectReference(
            GameObject root,
            string propertyName,
            Object value,
            out AnimationClip clip)
        {
            return AddAnimatedObjectReference(
                root, string.Empty, propertyName, value, out clip);
        }

        /// <summary>
        /// The same fixture at an explicit renderer path, so a test can animate
        /// one renderer's material slot while analyzing another.
        /// </summary>
        private static AnimatorController AddAnimatedObjectReference(
            GameObject root,
            string rendererPath,
            string propertyName,
            Object value,
            out AnimationClip clip)
        {
            clip = new AnimationClip { name = "AMUSE object reference" };
            AnimationUtility.SetObjectReferenceCurve(
                clip,
                EditorCurveBinding.PPtrCurve(
                    rendererPath,
                    typeof(SkinnedMeshRenderer),
                    propertyName),
                new[]
                {
                    new ObjectReferenceKeyframe { time = 0f, value = value },
                });

            var controller = new AnimatorController { name = "AMUSE object graph" };
            controller.AddLayer("L0");
            controller.layers[0].stateMachine.AddState("S0").motion = clip;
            root.AddComponent<Animator>().runtimeAnimatorController = controller;
            return controller;
        }

        private static List<string> RequestedTextureProperties(
            MaterialEvidenceRequest request)
        {
            var names = new List<string>();
            foreach (var texture in request.TextureProperties)
            {
                names.Add(texture.PropertyName);
            }

            return names;
        }

        private static (RendererAnalysisRefusal Refusal,
                        int OpaqueCandidateTriangleCount,
                        SlotResolutionResult[] SlotResults)
            AnalyzeVerifiedRuntimeStates(
                GameObject root,
                Renderer renderer,
                out CapturedAnimationEvidence evidence,
                int expectedLayerCount = 1,
                int expectedClipCount = 1)
        {
            evidence = CaptureVerifiedRuntimeStateEvidence(
                root, renderer, expectedLayerCount, expectedClipCount);
            var path = AnimationUtility.CalculateTransformPath(
                renderer.transform, root.transform);
            var snapshot = CaptureRuntimeStateGeometry(renderer, evidence);
            // The runtime-state mechanics fixtures stay conservative:
            // acceptance reaches the proof only through the real pass,
            // which captures the policy from the build avatar.
            var resolved = RuntimeStateResolution.ResolveRuntimeStates(
                path,
                evidence,
                AlphaSamplingPolicy.ConservativeDesktop,
                UnityRendererAlphaAnalysis.GatherAlphaFields(
                    evidence.AdmittedMaterials,
                    int.MaxValue, int.MaxValue, 1, 1),
                UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix,
                UnityRendererAlphaAnalysis.StructuralRefusal,
                UnityAnimationEvidenceCapture.ProofRelevantResolver,
                UnityAnimationEvidenceCapture.UnrecognizedObjectBinding,
                UnityAnimationEvidenceCapture.MaterialSlotBindingParser,
                VerifiedAlphaOnly);
            return resolved.Refusal == RendererAnalysisRefusal.None
                ? (RendererAnalysisRefusal.None,
                    RuntimeStateResolution.ClassifyRuntimeStates(
                        snapshot, resolved.SlotResults,
                        UnityRendererAlphaAnalysis.TriangleClassifier,
                        UnityRendererAlphaAnalysis.OutcomeIntersector)
                        .OpaqueTriangleCount,
                    resolved.SlotResults)
                : (resolved.Refusal, 0, resolved.SlotResults);
        }

        private static UnityRendererAlphaSnapshot CaptureRuntimeStateGeometry(
            Renderer renderer,
            CapturedAnimationEvidence evidence)
        {
            var current = new CapturedAlphaMaterial[
                evidence.CurrentMaterialIndices.Count];
            for (var slot = 0; slot < current.Length; slot++)
            {
                // Same mapping as production: the -1 sentinel marks a
                // closure-failed slot and carries no material.
                var index = evidence.CurrentMaterialIndices[slot];
                current[slot] = index >= 0
                    ? evidence.AdmittedMaterials[index]
                    : null;
            }

            var extraction = UnityRendererAlphaAnalysis.CaptureGeometry(
                renderer, current);
            Assert.That(extraction.Refusal,
                Is.EqualTo(RendererAnalysisRefusal.None));
            return extraction.Snapshot;
        }

        private static CapturedAnimationEvidence
            CaptureVerifiedRuntimeStateEvidence(
                GameObject root,
                Renderer renderer,
                int expectedLayerCount = 1,
                int expectedClipCount = 1)
        {
            var graph = CommittedControllerGraph.Enumerate(
                root, GenericPlatformAnimatorBindings.Instance);
            Assert.That(graph.Refusal, Is.EqualTo(AvatarAnimationRefusal.None));
            Assert.That(graph.Layers, Has.Count.EqualTo(expectedLayerCount));
            Assert.That(graph.Layers[0].Clips,
                Has.Count.EqualTo(expectedClipCount));

            // The same path production derives, so this helper exercises the real
            // renderer-scoped capture rather than a stand-in path.
            return UnityAnimationEvidenceCapture.CaptureGraphThroughSeams(
                AnimationUtility.CalculateTransformPath(
                    renderer.transform, root.transform),
                renderer.sharedMaterials,
                null,
                graph,
                GenericPlatformAnimatorBindings.Instance,
                // The runtime-state mechanics seams stay policy-free, so
                // they capture under the inert bounds.
                AlphaPolicyBounds.Inert,
                SelectVerifiedFixtureRequest,
                CaptureVerifiedFixtureMaterials,
                out _);
        }

        // The three verified-frontend seams live in VerifiedPoiyomiTestSeams so
        // the alpha-separation test classes share one copy of production's own
        // Poiyomi mapping. These delegate rather than duplicate, and keep their
        // existing names so every call site in this file is unchanged.
        private static bool SelectVerifiedFixtureRequest(
            Material material,
            out CapturedAlphaMaterialFamily family,
            out MaterialEvidenceRequest alphaRelevance,
            out MaterialEvidenceRequest captureSchema)
        {
            return VerifiedPoiyomiTestSeams.SelectVerifiedFixtureRequest(
                material, out family, out alphaRelevance, out captureSchema);
        }

        private static bool CaptureVerifiedFixtureMaterials(
            IReadOnlyList<Material> materials,
            IReadOnlyList<CapturedAlphaMaterialFamily> families,
            MaterialEvidenceRequest request,
            AlphaPolicyBounds bounds,
            int cutoutRawMipCap,
            int exactRawMipCap,
            out ClosedAlphaCaptureOutcome captured)
        {
            return VerifiedPoiyomiTestSeams.CaptureVerifiedFixtureMaterials(
                materials, families, request, bounds,
                cutoutRawMipCap, exactRawMipCap, out captured);
        }

        private static CapturedAlphaSemantics VerifiedAlphaOnly(
            CapturedAlphaMaterial material)
        {
            return VerifiedPoiyomiTestSeams.VerifiedAlphaOnly(material);
        }

        private static void DisposeAnalyzableRenderer(
            AnalyzableRendererFixture fixture)
        {
            if (fixture.Mesh != null) Object.DestroyImmediate(fixture.Mesh);
            if (fixture.Material != null) Object.DestroyImmediate(fixture.Material);
        }

        private static void DestroyControllerGraph(AnimatorController controller)
        {
            foreach (var layer in controller.layers)
            {
                DestroyStateMachine(layer.stateMachine);
            }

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

        private static HostLifecycleFacts SupportedFacts(
            string unityVersion = "2022.3.22f1",
            AmuseBuildPath buildPath = AmuseBuildPath.NonPlayNdmfBuild)
        {
            return new HostLifecycleFacts(
                unityVersion,
                "1.14.4",
                "3.10.4",
                "3.10.4",
                WellKnownPlatforms.VRChatAvatar30,
                buildPath,
                hasAssetSaver: true,
                hasAssetContainer: true,
                hasObjectRegistry: true,
                hasErrorReport: true);
        }

        /// <summary>
        /// The tier B mirror of the production platform finish plugin.
        /// The production plugin runs on the VRChat platform name only,
        /// so on the dedicated platform of this suite it never selects.
        /// This plugin runs the six production pass bodies in the
        /// production order, mirroring
        /// <see cref="AmusePlatformFinishPlugin.Configure"/>: the
        /// structural graph check extension-free, one animator scope
        /// for the bindings capture, the barrier, and the apply, then
        /// the window close extension-free, then the atlas pass
        /// extension-free. Vendor VRChat passes never
        /// select on this platform, so tier B compiles and runs without
        /// the VRChat SDK.
        /// </summary>
        [RunsOnPlatforms(PlatformFinishTestPlatformName)]
        public sealed class PlatformFinishTestPlugin :
            Plugin<PlatformFinishTestPlugin>
        {
            internal const string PluginQualifiedName =
                "com.alrauna.amuse.tests.platform-finish-plugin";

            public override string QualifiedName => PluginQualifiedName;

            protected override void Configure()
            {
                var sequence = InPhase(BuildPhase.PlatformFinish);

                // Production pass one: the structural refusals read
                // the graph before any animator scope virtualizes it.
                sequence.Run(
                    AmusePlatformFinishPlugin.StructuralGraphCheckPassName,
                    AmuseStructuralGraphCheck.Execute);

                // Production passes two to four share one animator
                // scope, so the barrier proves exactly the values the
                // apply can ever see.
                sequence.WithRequiredExtension(
                    typeof(AnimatorServicesContext),
                    inner =>
                    {
                        inner.Run(
                            AmusePlatformFinishPlugin
                                .BindingsCapturePassName,
                            AmuseAnimatorBindingsCapture.Execute);
                        inner.Run(
                            AmusePlatformFinishPlugin.BarrierPassName,
                            AmusePlatformFinishPass.Execute);
                        inner.Run(
                            AlphaSeparationApply.PassName,
                            ctx => AlphaSeparationApply.Execute(ctx));
                    });

                // Production pass five: the window close runs after
                // the animator scope closed, so its reference writes
                // are the final word.
                sequence.Run(
                    TransientUnlockWindowClose.PassName,
                    ctx => TransientUnlockWindowClose.Execute(ctx));

                // Production pass six: the atlas pass reads the final
                // references the window close wrote.
                sequence.Run(
                    AtlasPass.PassName,
                    AtlasPass.Execute);

                // Production pass seven: the merge pass runs last and
                // reports the footprint.
                sequence.Run(
                    MergePass.PassName,
                    MergePass.Execute);
            }
        }

        [RunsOnAllPlatforms]
        public sealed class ZzzAnonymousOptimizingProducerPlugin : Plugin<ZzzAnonymousOptimizingProducerPlugin>
        {
            protected override void Configure()
            {
                InPhase(BuildPhase.Optimizing)
                    .Run("AMUSE test anonymous optimizing producer", Execute);
            }

            private static void Execute(BuildContext context)
            {
                if (!SyntheticPluginScope.IsArmed)
                {
                    return;
                }

                var probe = context.GetState<ProducerProbe>();
                probe.Produced = true;
                var renderer = context.AvatarRootObject
                    .GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (renderer == null)
                {
                    return;
                }

                var mesh = new Mesh();
                mesh.vertices = new[]
                {
                    Vector3.zero,
                    Vector3.right,
                    Vector3.up,
                };
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                var material = PoiyomiFixtureTestBase.CreateVerifiedMaterial();
                material.SetFloat("_AlphaForceOpaque", 1f);
                renderer.sharedMesh = mesh;
                renderer.sharedMaterials = new[] { material };

                probe.ProducedMesh = mesh;
                probe.ProducedMaterial = material;
            }
        }

        // RunsOnAllPlatforms: an NDMF plugin without a platform
        // attribute defaults to the VRChat platform name only, so this
        // observer would never run on the dedicated tier B platform.
        // The arming flag keeps it inert in every other build.
        [RunsOnAllPlatforms]
        public sealed class AfterAmusePlatformFinishObserverPlugin : Plugin<AfterAmusePlatformFinishObserverPlugin>
        {
            protected override void Configure()
            {
                // The constraints name both AMUSE plugins. Each
                // constraint applies only where its plugin selects:
                // the production plugin on the VRChat platform, the
                // mirrored plugin on the dedicated tier B platform.
                // NDMF treats a constraint on an absent plugin as
                // optional, so this observer stays after AMUSE on
                // both tiers.
                InPhase(BuildPhase.PlatformFinish)
                    .AfterPlugin("com.alrauna.amuse")
                    .AfterPlugin(PlatformFinishTestPlugin.PluginQualifiedName)
                    .Run("AMUSE test PlatformFinish observer", Execute);
            }

            private static void Execute(BuildContext context)
            {
                if (!SyntheticPluginScope.IsArmed)
                {
                    return;
                }

                var probe = context.GetState<ObserverProbe>();
                probe.Ran = true;
                probe.SawProducerAndAmuse =
                    context.GetState<ProducerProbe>().Produced &&
                    context.GetState<AmusePlatformFinishState>().HasExecuted;

                // Non-perturbing inactivity check, as established by the Task 1
                // lifetime gate: BuildContext.Extension<T> only reads the active
                // extension set and throws when absent, so catching that throw
                // observes the lifecycle without changing it.
                try
                {
                    context.Extension<AnimatorServicesContext>();
                    probe.ContextWasInactive = false;
                }
                catch (System.Exception)
                {
                    probe.ContextWasInactive = true;
                }

                probe.RetainedBindings = context
                    .GetState<AmusePlatformFinishState>().AnimatorBindings;
                if (probe.RetainedBindings == null)
                {
                    return;
                }

                // The narrowest non-mutating read approved by Tasks 1 and 6.
                var motion = new AnimationClip { name = "AMUSE observer probe clip" };
                try
                {
                    probe.RetainedBindingsOperable =
                        probe.RetainedBindings.IsSpecialMotion(motion) == false;
                }
                catch (System.Exception exception)
                {
                    probe.RetainedBindingsFailure = exception;
                }
                finally
                {
                    Object.DestroyImmediate(motion);
                }
            }
        }

        [RunsOnPlatforms(ActiveExtensionProbePlatformName)]
        public sealed class BarrierUnderActiveExtensionProbePlugin :
            Plugin<BarrierUnderActiveExtensionProbePlugin>
        {
            public override string QualifiedName =>
                "com.alrauna.amuse.tests.barrier-under-active-extension";

            protected override void Configure()
            {
                // Declaring an extension is evaluated in Configure, not in the
                // pass body, so an arming flag could not stop this plugin from
                // activating and committing AnimatorServicesContext on every
                // build in the session. It is confined to its own platform
                // instead, which no other fixture uses.
                InPhase(BuildPhase.PlatformFinish)
                    .WithRequiredExtension(
                        typeof(AnimatorServicesContext),
                        inner => inner.Run(
                            "AMUSE test barrier under active extension", Execute));
            }

            /// <summary>
            /// An optional per-test drive for fixtures that must run the
            /// barrier with injected facts and seams inside the active
            /// animator scope. Null runs the production entry, which is
            /// what the placement fixture exercises.
            /// </summary>
            internal static System.Action<BuildContext> Drive;

            private static void Execute(BuildContext context)
            {
                var probe = context.GetState<ActiveExtensionBarrierProbe>();
                probe.Ran = true;

                // Caught here only so the assertions can inspect the failure. The
                // barrier itself performs no such translation: NDMF would otherwise
                // abort the whole build, which is the intended production outcome.
                try
                {
                    if (Drive != null)
                    {
                        Drive(context);
                    }
                    else
                    {
                        AmusePlatformFinishPass.Execute(context);
                    }
                }
                catch (System.Exception exception)
                {
                    probe.Failure = exception;
                }
            }
        }

        public sealed class ActiveExtensionBarrierProbe
        {
            public bool Ran { get; set; }
            public System.Exception Failure { get; set; }
        }

        public sealed class ProducerProbe
        {
            public bool Produced { get; set; }
            public Mesh ProducedMesh { get; set; }
            public Material ProducedMaterial { get; set; }
        }

        public sealed class ObserverProbe
        {
            public bool Ran { get; set; }
            public bool SawProducerAndAmuse { get; set; }
            public bool ContextWasInactive { get; set; }
            public IPlatformAnimatorBindings RetainedBindings { get; set; }
            public bool RetainedBindingsOperable { get; set; }
            public System.Exception RetainedBindingsFailure { get; set; }
        }

        internal sealed class SyntheticPluginScope : System.IDisposable
        {
            private readonly bool previous;

            private SyntheticPluginScope()
            {
                previous = IsArmed;
                IsArmed = true;
            }

            internal static bool IsArmed { get; private set; }

            internal static SyntheticPluginScope Arm()
            {
                return new SyntheticPluginScope();
            }

            public void Dispose()
            {
                IsArmed = previous;
            }
        }

        internal const string PlatformFinishTestPlatformName =
            "com.alrauna.amuse.tests.platform-finish";

        /// <summary>
        /// The dedicated tier B platform of the platform finish tests.
        /// Its qualified name owns no built-in platform identity, so
        /// vendor VRChat passes never select on it and NDMF resolves
        /// the bindings from the avatar descriptor alone.
        /// </summary>
        internal sealed class PlatformFinishTestPlatform : INDMFPlatformProvider
        {
            internal static readonly PlatformFinishTestPlatform Instance =
                new PlatformFinishTestPlatform();

            public string QualifiedName => PlatformFinishTestPlatformName;
            public string DisplayName => "AMUSE test platform finish";
        }

        internal const string ActiveExtensionProbePlatformName =
            "com.alrauna.amuse.tests.active-extension";

        internal sealed class TestActiveExtensionPlatform : INDMFPlatformProvider
        {
            internal static readonly TestActiveExtensionPlatform Instance =
                new TestActiveExtensionPlatform();

            public string QualifiedName => ActiveExtensionProbePlatformName;
            public string DisplayName => "AMUSE test active-extension probe";
        }

        private sealed class TestGenericPlatform : INDMFPlatformProvider
        {
            internal static readonly TestGenericPlatform Instance =
                new TestGenericPlatform();

            public string QualifiedName =>
                "com.alrauna.amuse.tests.generic-probe";
            public string DisplayName => "AMUSE test generic";
        }
    }
}
