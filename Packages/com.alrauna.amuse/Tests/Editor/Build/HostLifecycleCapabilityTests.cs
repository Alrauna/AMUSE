using System;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class HostLifecycleCapabilityTests
    {
        private static HostLifecycleFacts SupportedFacts(
            string unityVersion = "2022.3.22f1",
            string ndmfVersion = "1.14.4",
            string vrchatSdkBaseVersion = "3.10.4",
            string vrchatSdkAvatarsVersion = "3.10.4",
            string platformQualifiedName = "nadena.dev.ndmf.vrchat.avatar3",
            AmuseBuildPath buildPath = AmuseBuildPath.NonPlayNdmfBuild,
            bool hasAssetSaver = true,
            bool hasAssetContainer = true,
            bool hasObjectRegistry = true,
            bool hasErrorReport = true)
        {
            return new HostLifecycleFacts(
                unityVersion,
                ndmfVersion,
                vrchatSdkBaseVersion,
                vrchatSdkAvatarsVersion,
                platformQualifiedName,
                buildPath,
                hasAssetSaver,
                hasAssetContainer,
                hasObjectRegistry,
                hasErrorReport);
        }

        [Test]
        public void ExactNonPlayNdmfContractPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(SupportedFacts());

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        [Test]
        public void DifferentUnityVersionRefusesWithUnityReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2022.3.21f1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        [Test]
        public void UnityAtPatchFloorPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2022.3.22f1"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// The policy admits any 2022.3 f-release at or above patch 22, and
        /// the D8 consent layer marks patches above the attested maximum as
        /// consent-required. A leftover exact-equality branch beside the
        /// range check refuses this input instead.
        /// </summary>
        [Test]
        public void UnityAbovePatchFloorPermitsPositiveMutationWithConsent()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2022.3.23f1"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.True);
        }

        [Test]
        public void DifferentUnityStreamRefusesWithUnityReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2023.1.0f1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        /// <summary>
        /// The digits after the release-type letter are part of the admitted
        /// grammar, so 2022.3.22f2 admits like 2022.3.22f1. A residual
        /// full-string equality refuses it.
        /// </summary>
        [Test]
        public void UnitySamePatchNewerRevisionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2022.3.22f2"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        [Test]
        public void UnityNonFReleaseTypeRefusesWithUnityReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "2022.3.22b"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        [Test]
        public void UnparseableUnityVersionRefusesWithUnityReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "not-a-version"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        [Test]
        public void NullUnityVersionRefusesWithUnityReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: null));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        /// <summary>
        /// Owner decision 2026-12-05: the 6000.0 stream joins at patch 67.
        /// A gate that knows only the 2022.3 stream refuses this input.
        /// </summary>
        [Test]
        public void UnitySixThousandZeroAtFloorPermitsWithoutConsent()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "6000.0.67f1"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.False);
        }

        [Test]
        public void UnitySixThousandZeroBelowFloorRefuses()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "6000.0.66f1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        /// <summary>
        /// A patch above the verified 6000.0 patch needs consent. The
        /// subject names the verified version of the same stream, not the
        /// 2022.3 version.
        /// </summary>
        [Test]
        public void UnitySixThousandZeroAboveFloorRequiresConsent()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "6000.0.68f1"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.ConsentRequired, Is.True);
            Assert.That(result.ConsentSubjects.Count, Is.EqualTo(1));
            Assert.That(result.ConsentSubjects[0], Does.Contain("6000.0.67f1"));
        }

        [Test]
        public void UnitySixThousandOneRefuses()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "6000.1.0f1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        [Test]
        public void UnitySixThousandZeroBetaRefuses()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: "6000.0.67b1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedUnityVersion));
        }

        [Test]
        public void DifferentNdmfVersionRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.14.3"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        [Test]
        public void NdmfAtFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.14.4"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        [Test]
        public void NdmfBelowMinorFloorRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.13.9"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        [Test]
        public void NdmfPrereleaseSuffixRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.15.0-beta.1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        /// <summary>
        /// REVERSED by decision V8 (2026-09-05): the declared major bound
        /// was a hard refusal under the original D2 falsifier table; it is
        /// now a consent subject. The refusal survives only for prerelease
        /// and below-floor inputs. See
        /// NdmfPrereleaseAtUpperBoundRefusesWithNdmfReason, which keeps the
        /// original refusal semantics.
        /// </summary>
        [Test]
        public void NdmfAtExclusiveUpperBoundRequiresConsentWithNdmfSubject()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "2.0.0"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.True);
            Assert.That(result.ConsentSubjects.Count, Is.EqualTo(1));
        }

        [Test]
        public void NdmfPrereleaseAtUpperBoundRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "2.0.0-a"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        /// <summary>
        /// 1.9.0 refuses only under numeric per-component comparison; an
        /// ordinal text sort places "1.9.0" above "1.14.4" and would admit it.
        /// </summary>
        [Test]
        public void NdmfNumericPerComponentCompareRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.9.0"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        /// <summary>
        /// A two-component input is unparseable: Unity requires the
        /// MAJOR.MINOR.PATCH form for package versions, so 1.14 refuses
        /// with the NDMF cause instead of naming the 1.14 series.
        /// </summary>
        [Test]
        public void NdmfTwoComponentVersionRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.14"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        /// <summary>
        /// A version above the floor admits without any residual exact
        /// equality at the floor value.
        /// </summary>
        [Test]
        public void NdmfAboveFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.15.0"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// The version lookup returns null when the package is not registered at
        /// all, which is how a missing NDMF install reaches evaluation: Unity
        /// 2022.3.22f1 has no PackageInfo.FindForPackageName, so the capture
        /// selects by exact ordinal name over GetAllRegisteredPackages() and
        /// yields null on a miss. An absent package is not a supported host.
        /// </summary>
        [Test]
        public void MissingNdmfPackageRefusesWithNdmfReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: null));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        [Test]
        public void MissingFactsAreRejected()
        {
            Assert.Throws<ArgumentNullException>(
                () => HostLifecycleCapability.Evaluate(null));
        }

        [Test]
        public void DifferentVrchatSdkBaseVersionRefusesWithBaseReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.10.3"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        [Test]
        public void VrchatSdkBaseAtFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.10.4"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// The SDK range admits every version at or above the 3.10.4 floor
        /// and below 4.0.0. A residual exact equality at the floor refuses
        /// this input.
        /// </summary>
        [Test]
        public void VrchatSdkBaseAboveFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.10.5"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// A two-component input is unparseable: Unity requires the
        /// MAJOR.MINOR.PATCH form for package versions, so 3.10 refuses
        /// with the Base cause instead of naming the 3.10 series.
        /// </summary>
        [Test]
        public void VrchatSdkBaseTwoComponentVersionRefusesWithBaseReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.10"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        /// <summary>
        /// REVERSED by decision V8 (2026-09-05): the declared major bound
        /// was a hard refusal under the original D3 falsifier table; it is
        /// now a consent subject. See NdmfAtExclusiveUpperBound for the
        /// documented reversal.
        /// </summary>
        [Test]
        public void VrchatSdkBaseAtExclusiveUpperBoundRequiresConsentWithBaseSubject()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "4.0.0"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.True);
        }

        [Test]
        public void VrchatSdkBasePrereleaseSuffixRefusesWithBaseReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.11.0-beta"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        [Test]
        public void NullVrchatSdkBaseVersionRefusesWithBaseReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: null));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        /// <summary>
        /// Owner decision 2026-12-05: an SDK of the form <c>M.m.p-beta.N</c>
        /// compares by its core version. VRChat SDK 3.11 for Unity 6 ships
        /// only as such a beta.
        /// </summary>
        [Test]
        public void VrchatSdkBaseBetaNumberedPrereleasePermits()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.11.0-beta.2"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.False);
        }

        [Test]
        public void VrchatSdkAvatarsBetaNumberedPrereleasePermits()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.11.0-beta.2"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.False);
        }

        [Test]
        public void VrchatSdkBaseRcPrereleaseRefusesWithBaseReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.11.0-rc.1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        /// <summary>
        /// The beta rule is for the SDK only. NDMF keeps the strict grammar.
        /// A shared parser that admits the beta form fails this test.
        /// </summary>
        [Test]
        public void NdmfBetaNumberedPrereleaseStillRefuses()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: "1.15.2-beta.1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
        }

        [Test]
        public void VrchatSdkBetaBelowFloorRefuses()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkBaseVersion: "3.10.3-beta.1"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion));
        }

        [Test]
        public void DifferentVrchatSdkAvatarsVersionRefusesWithAvatarsReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.10.3"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkAvatarsVersion));
        }

        [Test]
        public void VrchatSdkAvatarsAtFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.10.4"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// The SDK range admits every version at or above the 3.10.4 floor
        /// and below 4.0.0. A residual exact equality at the floor refuses
        /// this input.
        /// </summary>
        [Test]
        public void VrchatSdkAvatarsAboveFloorVersionPermitsPositiveMutation()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.10.5"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        /// <summary>
        /// A two-component input is unparseable: Unity requires the
        /// MAJOR.MINOR.PATCH form for package versions, so 3.10 refuses
        /// with the Avatars cause instead of naming the 3.10 series.
        /// </summary>
        [Test]
        public void VrchatSdkAvatarsTwoComponentVersionRefusesWithAvatarsReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.10"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkAvatarsVersion));
        }

        /// <summary>
        /// REVERSED by decision V8 (2026-09-05): see the NDMF reversal note.
        /// </summary>
        [Test]
        public void VrchatSdkAvatarsAtExclusiveUpperBoundRequiresConsentWithAvatarsSubject()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "4.0.0"));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
            Assert.That(result.ConsentRequired, Is.True);
        }

        [Test]
        public void VrchatSdkAvatarsPrereleaseSuffixRefusesWithAvatarsReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: "3.11.0-beta"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkAvatarsVersion));
        }

        [Test]
        public void NullVrchatSdkAvatarsVersionRefusesWithAvatarsReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(vrchatSdkAvatarsVersion: null));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(
                result.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedVrchatSdkAvatarsVersion));
        }

        /// <summary>
        /// Grammar edges, pinned against the answers recorded from the
        /// production parser on the branch under test: each string runs
        /// through both version slots. The Unity grammar is
        /// <c>M.m.p&lt;type&gt;&lt;n&gt;</c> with nothing after the
        /// revision digits; the package grammar is exactly three
        /// dot-separated digit runs with nothing after, so a prerelease or
        /// build-metadata suffix parses as unparseable input and refuses.
        /// Any grammar change must fail loudly here.
        /// </summary>
        // The refusal member is internal, so a public NUnit test method
        // cannot take it as a parameter; the recorded answer travels as an
        // admission flag and the body asserts the exact member.
        // Recorded answers, Unity slot first, NDMF slot second:
        // "2022.3.22f1": admitted; unparseable on the package grammar
        // (the release-type suffix is a foreign character there).
        [TestCase("2022.3.22f1", true)]
        // "6000.0.67f1": admitted since 2026-12-05 (the 6000.0 floor).
        [TestCase("6000.0.67f1", true)]
        // "6000.0.66f1": below the 6000.0 floor.
        [TestCase("6000.0.66f1", false)]
        // "2022.3.22f1 junk": nothing may follow the revision digits.
        [TestCase("2022.3.22f1 junk", false)]
        // "1.14.4-pre.2+build.meta": '-' and '+' are foreign characters
        // to the package grammar; a prerelease suffix refuses the same
        // way as any other unparseable input.
        [TestCase("1.14.4-pre.2+build.meta", false)]
        // "2022.3": the Unity grammar requires a third digit run; the
        // package grammar requires exactly three components.
        [TestCase("2022.3", false)]
        // "1.14.4.1": a fourth component is a foreign character to the
        // package grammar.
        [TestCase("1.14.4.1", false)]
        // "1..4": an empty component fails the digit run.
        [TestCase("1..4", false)]
        public void VersionGrammarEdge_ResolvesToTheRecordedAnswers(
            string version, bool unityAdmits)
        {
            var asUnity = HostLifecycleCapability.Evaluate(
                SupportedFacts(unityVersion: version));
            var asNdmf = HostLifecycleCapability.Evaluate(
                SupportedFacts(ndmfVersion: version));

            Assert.That(
                asUnity.Refusal,
                Is.EqualTo(unityAdmits
                    ? HostLifecycleRefusal.None
                    : HostLifecycleRefusal.UnsupportedUnityVersion));
            Assert.That(
                asUnity.MayUsePositiveMutation, Is.EqualTo(unityAdmits));
            Assert.That(
                asNdmf.Refusal,
                Is.EqualTo(HostLifecycleRefusal.UnsupportedNdmfVersion));
            Assert.That(asNdmf.MayUsePositiveMutation, Is.False);
        }

        [Test]
        public void GenericPlatformRefusesWithPlatformReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(platformQualifiedName: "nadena.dev.ndmf.generic"));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedPlatform));
        }

        [Test]
        public void ApplyOnPlayAdmitsWithFullPermission()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(buildPath: AmuseBuildPath.ApplyOnPlay));

            Assert.That(result.MayUsePositiveMutation, Is.True);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.None));
        }

        [Test]
        public void UnknownBuildPathRefusesWithLifecycleReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(buildPath: AmuseBuildPath.Unknown));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.UnsupportedBuildPath));
        }

        [Test]
        public void MissingAssetSaverRefusesWithServicesReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(hasAssetSaver: false));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.MissingBuildContextServices));
        }

        [Test]
        public void MissingAssetContainerRefusesWithServicesReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(hasAssetContainer: false));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.MissingBuildContextServices));
        }

        [Test]
        public void MissingObjectRegistryRefusesWithServicesReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(hasObjectRegistry: false));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.MissingBuildContextServices));
        }

        [Test]
        public void MissingErrorReportRefusesWithServicesReason()
        {
            var result = HostLifecycleCapability.Evaluate(
                SupportedFacts(hasErrorReport: false));

            Assert.That(result.MayUsePositiveMutation, Is.False);
            Assert.That(result.Refusal, Is.EqualTo(HostLifecycleRefusal.MissingBuildContextServices));
        }
    }
}
