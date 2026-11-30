using System;
using System.Collections.Generic;
using nadena.dev.ndmf;
using UnityEditor;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// How NDMF invoked this build. Both known paths admit: uploads and
    /// other edit-mode builds are <see cref="NonPlayNdmfBuild"/>, and
    /// entering Play mode is <see cref="ApplyOnPlay"/> (the Play mode part
    /// of V11, reversed on 2026-09-06). <see cref="Unknown"/> means no
    /// caller classified the build, and it refuses. Production code
    /// never constructs <see cref="Unknown"/>. Tests construct it to
    /// drive the <see
    /// cref="HostLifecycleRefusal.UnsupportedBuildPath"/> refusal path.
    /// </summary>
    internal enum AmuseBuildPath
    {
        NonPlayNdmfBuild,
        ApplyOnPlay,
        Unknown,
    }

    internal enum HostLifecycleRefusal
    {
        None,
        UnsupportedUnityVersion,
        UnsupportedNdmfVersion,
        UnsupportedVrchatSdkBaseVersion,
        UnsupportedVrchatSdkAvatarsVersion,
        UnsupportedPlatform,
        UnsupportedBuildPath,
        MissingBuildContextServices,
    }

    internal sealed class HostLifecycleFacts
    {
        internal string UnityVersion { get; }
        internal string NdmfVersion { get; }
        internal string VrchatSdkBaseVersion { get; }
        internal string VrchatSdkAvatarsVersion { get; }
        internal string PlatformQualifiedName { get; }
        internal AmuseBuildPath BuildPath { get; }
        internal bool HasAssetSaver { get; }
        internal bool HasAssetContainer { get; }
        internal bool HasObjectRegistry { get; }
        internal bool HasErrorReport { get; }

        internal HostLifecycleFacts(
            string unityVersion,
            string ndmfVersion,
            string vrchatSdkBaseVersion,
            string vrchatSdkAvatarsVersion,
            string platformQualifiedName,
            AmuseBuildPath buildPath,
            bool hasAssetSaver,
            bool hasAssetContainer,
            bool hasObjectRegistry,
            bool hasErrorReport)
        {
            UnityVersion = unityVersion;
            NdmfVersion = ndmfVersion;
            VrchatSdkBaseVersion = vrchatSdkBaseVersion;
            VrchatSdkAvatarsVersion = vrchatSdkAvatarsVersion;
            PlatformQualifiedName = platformQualifiedName;
            BuildPath = buildPath;
            HasAssetSaver = hasAssetSaver;
            HasAssetContainer = hasAssetContainer;
            HasObjectRegistry = hasObjectRegistry;
            HasErrorReport = hasErrorReport;
        }
    }

    internal sealed class HostLifecycleCapability
    {
        /// <summary>The admitted Unity stream major (design D1).</summary>
        private const int SupportedUnityMajor = 2022;

        /// <summary>The admitted Unity stream minor (design D1).</summary>
        private const int SupportedUnityMinor = 3;

        /// <summary>The lowest admitted Unity 2022.3 patch (design D1).</summary>
        private const int SupportedUnityPatchFloor = 22;

        /// <summary>The only admitted Unity release type: final releases.</summary>
        private const char UnityFReleaseType = 'f';

        /// <summary>NDMF admitted range floor 1.14.4 (design D2).</summary>
        private static readonly int[] NdmfFloor = { 1, 14, 4 };

        /// <summary>NDMF admitted range exclusive upper bound 2.0.0 (design D2).</summary>
        private static readonly int[] NdmfUpperBound = { 2, 0, 0 };

        /// <summary>VRChat SDK Base and Avatars admitted range floor 3.10.4 (design D3).</summary>
        private static readonly int[] VrchatSdkFloor = { 3, 10, 4 };

        /// <summary>VRChat SDK Base and Avatars exclusive upper bound 4.0.0 (design D3).</summary>
        private static readonly int[] VrchatSdkUpperBound = { 4, 0, 0 };

        /// <summary>
        /// The highest re-attested versions (D8 consent layer). The
        /// 2026-11-29 source re-attestation verified NDMF 1.15.1
        /// (docs/superpowers/investigations/2026-11-29-ndmf-1.15-reattestation.md).
        /// The task-6 re-attestation verified NDMF 1.14.8. The last Unity
        /// characterization ran on patch 22. Each per-release
        /// re-attestation moves these forward and retires consent
        /// subjects. The SDK row retired on 2026-11-06. Owner decision:
        /// SDK consent uses the fixed ceiling 3.11.0 instead of a
        /// verified maximum, so this list no longer tracks the SDK.
        /// </summary>
        private const int AttestedUnityPatchMax = 22;
        private static readonly int[] AttestedNdmfMax = { 1, 15, 1 };

        /// <summary>
        /// Owner decision 2026-11-06: every SDK release below 3.11.0 runs
        /// without a consent subject, so minor and patch updates inside
        /// the 3.10 stream stay silent. The subject returns at 3.11.0 and
        /// newer. The declared 3.10.4 floor and the 4.0.0 range bound
        /// keep their shared handling, so range refusals and the range
        /// consent subjects never change.
        /// </summary>
        private static readonly int[] VrchatSdkConsentFloor = { 3, 11, 0 };

        private const string SupportedPlatform = "nadena.dev.ndmf.vrchat.avatar3";

        private HostLifecycleCapability(
            bool mayUsePositiveMutation,
            HostLifecycleRefusal refusal,
            AmuseBuildPath buildPath,
            bool consentRequired = false,
            IReadOnlyList<string> consentSubjects = null)
        {
            MayUsePositiveMutation = mayUsePositiveMutation;
            Refusal = refusal;
            BuildPath = buildPath;
            ConsentRequired = consentRequired;
            ConsentSubjects = consentSubjects
                ?? (IReadOnlyList<string>)Array.Empty<string>();
        }

        internal bool MayUsePositiveMutation { get; }
        internal HostLifecycleRefusal Refusal { get; }

        /// <summary>The build path this verdict decided on, carried so the
        /// inspector status can name the run kind.</summary>
        internal AmuseBuildPath BuildPath { get; }

        /// <summary>
        /// True when the version is range-admitted but newer than the last
        /// re-attested maximum, or is a major at or beyond the declared
        /// upper bound. The build must obtain explicit user consent before
        /// any work; declining is a total no-op. Never true alongside a
        /// refusal.
        /// </summary>
        internal bool ConsentRequired { get; }

        /// <summary>Plain English consent subjects, one per unattested
        /// integration. Empty unless <see cref="ConsentRequired"/>.</summary>
        internal IReadOnlyList<string> ConsentSubjects { get; }

        internal static HostLifecycleCapability Evaluate(HostLifecycleFacts facts)
        {
            if (facts == null)
            {
                throw new ArgumentNullException(nameof(facts));
            }

            if (!UnityVersionAdmitted(facts.UnityVersion))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedUnityVersion,
                    facts.BuildPath);
            }

            // D8 + V8: a major at or beyond the declared bound does not
            // refuse; it becomes a consent subject below. Everything else
            // the range rules reject still refuses here: below-floor,
            // prerelease, unparseable, null.
            if (!PackageVersionAdmitted(facts.NdmfVersion, NdmfFloor, NdmfUpperBound)
                && !PackageVersionBeyondMajorBound(
                    facts.NdmfVersion, NdmfFloor, NdmfUpperBound))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedNdmfVersion,
                    facts.BuildPath);
            }

            if (!PackageVersionAdmitted(
                    facts.VrchatSdkBaseVersion, VrchatSdkFloor, VrchatSdkUpperBound)
                && !PackageVersionBeyondMajorBound(
                    facts.VrchatSdkBaseVersion, VrchatSdkFloor, VrchatSdkUpperBound))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion,
                    facts.BuildPath);
            }

            if (!PackageVersionAdmitted(
                    facts.VrchatSdkAvatarsVersion, VrchatSdkFloor, VrchatSdkUpperBound)
                && !PackageVersionBeyondMajorBound(
                    facts.VrchatSdkAvatarsVersion, VrchatSdkFloor, VrchatSdkUpperBound))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedVrchatSdkAvatarsVersion,
                    facts.BuildPath);
            }

            if (!string.Equals(
                    facts.PlatformQualifiedName,
                    SupportedPlatform,
                    StringComparison.Ordinal))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedPlatform,
                    facts.BuildPath);
            }

            // The Play mode part of V11 reversed on 2026-09-06: Apply on
            // Play admits like an upload. Only an unclassified path
            // refuses, because no caller told the gate what build this is.
            if (facts.BuildPath == AmuseBuildPath.Unknown)
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedBuildPath,
                    facts.BuildPath);
            }

            if (!facts.HasAssetSaver || !facts.HasAssetContainer ||
                !facts.HasObjectRegistry || !facts.HasErrorReport)
            {
                return Refused(
                    HostLifecycleRefusal.MissingBuildContextServices,
                    facts.BuildPath);
            }

            var subjects = new List<string>();
            CollectConsentSubject(subjects, facts.UnityVersion, UnityConsentSubject);
            CollectConsentSubject(subjects, facts.NdmfVersion, NdmfConsentSubject);
            CollectConsentSubject(
                subjects, facts.VrchatSdkBaseVersion, SdkConsentSubject);
            CollectConsentSubject(
                subjects, facts.VrchatSdkAvatarsVersion, SdkConsentSubject);

            return new HostLifecycleCapability(
                true,
                HostLifecycleRefusal.None,
                facts.BuildPath,
                subjects.Count > 0,
                subjects);
        }

        internal static HostLifecycleCapability CaptureAndEvaluate(BuildContext context)
        {
            var path = EditorApplication.isPlayingOrWillChangePlaymode
                ? AmuseBuildPath.ApplyOnPlay
                : AmuseBuildPath.NonPlayNdmfBuild;
            var assetSaver = context.AssetSaver;

            var versions = PackageVersions();

            return Evaluate(new HostLifecycleFacts(
                UnityEngine.Application.unityVersion,
                versions.Ndmf,
                versions.SdkBase,
                versions.SdkAvatars,
                context.PlatformProvider?.QualifiedName,
                path,
                assetSaver != null,
                assetSaver?.CurrentContainer != null,
                context.ObjectRegistry != null,
                context.ErrorReport != null));
        }

        /// <summary>
        /// The registered versions of the three packages the gate reads.
        /// One scan of the package registry serves the whole build. Each
        /// name keeps its first registry match. A registry read error
        /// answers null for every name, as one missing package did.
        /// </summary>
        private static (string Ndmf, string SdkBase, string SdkAvatars)
            PackageVersions()
        {
            string ndmf = null;
            string sdkBase = null;
            string sdkAvatars = null;
            try
            {
                foreach (var package in UnityEditor.PackageManager.PackageInfo
                             .GetAllRegisteredPackages())
                {
                    switch (package.name)
                    {
                        case "nadena.dev.ndmf":
                            ndmf ??= package.version;
                            break;
                        case "com.vrchat.base":
                            sdkBase ??= package.version;
                            break;
                        case "com.vrchat.avatars":
                            sdkAvatars ??= package.version;
                            break;
                    }
                }
            }
            catch (ArgumentException)
            {
                return (null, null, null);
            }

            return (ndmf, sdkBase, sdkAvatars);
        }

        private static HostLifecycleCapability Refused(
            HostLifecycleRefusal refusal,
            AmuseBuildPath buildPath)
        {
            return new HostLifecycleCapability(false, refusal, buildPath);
        }

        /// <summary>
        /// Unity admission policy: admits the 2022.3 stream at or above patch
        /// 22 with release type f. Another stream, patch, or release type
        /// refuses, as does input the grammar cannot parse or a null input.
        /// The Windows StandaloneWindows64 default-format tables and the GPU
        /// blit and readback route were characterized on this stream; the
        /// per-domain latch re-measures the readback half on the live host.
        /// </summary>
        private static bool UnityVersionAdmitted(string version)
        {
            return TryParseUnityVersion(
                version, out var major, out var minor, out var patch, out var releaseType)
                && major == SupportedUnityMajor
                && minor == SupportedUnityMinor
                && patch >= SupportedUnityPatchFloor
                && releaseType == UnityFReleaseType;
        }

        /// <summary>
        /// Parses Unity's <c>M.m.p&lt;type&gt;&lt;n&gt;</c> grammar: three
        /// digit runs, one release-type letter from f, c, a, b, p, then a
        /// digit run. A missing type suffix, a type letter with no digits
        /// after it, a foreign character, and any component count other than
        /// three are unparseable.
        /// </summary>
        private static bool TryParseUnityVersion(
            string version,
            out int major,
            out int minor,
            out int patch,
            out char releaseType)
        {
            major = 0;
            minor = 0;
            patch = 0;
            releaseType = default;
            if (string.IsNullOrEmpty(version))
            {
                return false;
            }

            var pos = 0;
            if (!TryReadDigitRun(version, ref pos, out major)
                || !TryReadExpected(version, ref pos, '.')
                || !TryReadDigitRun(version, ref pos, out minor)
                || !TryReadExpected(version, ref pos, '.')
                || !TryReadDigitRun(version, ref pos, out patch))
            {
                return false;
            }

            if (pos == version.Length)
            {
                return false; // the release-type suffix is mandatory
            }

            releaseType = version[pos];
            if (!IsUnityReleaseType(releaseType))
            {
                return false;
            }

            pos++;
            return TryReadDigitRun(version, ref pos, out _)
                && pos == version.Length; // nothing may follow the revision digits
        }

        /// <summary>Consumes one expected separator character.</summary>
        private static bool TryReadExpected(string version, ref int pos, char expected)
        {
            if (pos >= version.Length || version[pos] != expected)
            {
                return false;
            }

            pos++;
            return true;
        }

        /// <summary>
        /// The Unity release-type letters. Every member parses; only f
        /// admits, so the other release types refuse as parsed versions
        /// rather than as unparseable input.
        /// </summary>
        private static bool IsUnityReleaseType(char candidate)
        {
            return candidate == 'f' || candidate == 'c' || candidate == 'a'
                || candidate == 'b' || candidate == 'p';
        }

        /// <summary>
        /// NDMF and VRChat SDK admission policy, one rule applied twice:
        /// admits when the parsed version sits in
        /// <c>[floor, exclusiveUpperBound)</c>. Unparseable input and null
        /// refuse with the caller's named cause; a prerelease suffix
        /// parses as unparseable input and refuses the same way.
        /// </summary>
        private static bool PackageVersionAdmitted(
            string version, int[] floor, int[] exclusiveUpperBound)
        {
            return TryParsePackageVersion(version, out var components)
                && PackageVersionInRange(components, floor, exclusiveUpperBound);
        }

        /// <summary>
        /// Parses the package grammar <c>M.m.p</c>. Exactly three
        /// dot-separated digit runs are valid; one component, a fourth
        /// component, a missing separator, an empty part, a prerelease
        /// suffix, and any foreign character (including <c>+</c>) are
        /// unparseable, and a prerelease suffix refuses with that same
        /// named cause as any other unparseable input.
        /// </summary>
        private static bool TryParsePackageVersion(
            string version, out int[] components)
        {
            components = null;
            if (string.IsNullOrEmpty(version))
            {
                return false;
            }

            var parsed = new int[3];
            var pos = 0;
            for (var index = 0; index < parsed.Length; index++)
            {
                if (index > 0 && !TryReadExpected(version, ref pos, '.'))
                {
                    return false;
                }

                if (!TryReadDigitRun(version, ref pos, out parsed[index]))
                {
                    return false;
                }
            }

            if (pos == version.Length)
            {
                components = parsed;
                return true;
            }

            return false; // a fourth component or a foreign character, including '+' and '-'
        }

        /// <summary>
        /// The parsed version sits in <c>[floor, exclusiveUpperBound)</c>:
        /// at or above the floor and strictly below the exclusive bound.
        /// </summary>
        private static bool PackageVersionInRange(
            int[] components, int[] floor, int[] exclusiveUpperBound)
        {
            return CompareComponents(components, floor) >= 0
                && CompareComponents(components, exclusiveUpperBound) < 0;
        }

        /// <summary>
        /// Lexicographic integer comparison over the full arrays: the first
        /// differing component decides, and inputs that agree throughout
        /// compare equal. Numeric parts never compare as strings.
        /// </summary>
        private static int CompareComponents(int[] left, int[] right)
        {
            for (var i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return left[i] < right[i] ? -1 : 1;
                }
            }

            return 0;
        }

        /// <summary>
        /// True when the version parses cleanly and has reached or passed
        /// the declared exclusive upper bound: the untested-major
        /// territory that V8 routes through user consent instead of a
        /// hard refusal. A prerelease suffix parses as unparseable input
        /// and never reaches consent.
        /// </summary>
        private static bool PackageVersionBeyondMajorBound(
            string version, int[] floor, int[] exclusiveUpperBound)
        {
            return TryParsePackageVersion(version, out var components)
                && CompareComponents(components, floor) >= 0
                && CompareComponents(components, exclusiveUpperBound) >= 0;
        }

        private static void CollectConsentSubject(
            List<string> subjects,
            string version,
            Func<string, string> subjectFor)
        {
            var subject = subjectFor(version);
            if (subject != null)
            {
                subjects.Add(subject);
            }
        }

        private static string UnityConsentSubject(string version)
        {
            if (!TryParseUnityVersion(
                version, out var major, out var minor,
                out var patch, out var releaseType))
            {
                return null;
            }

            if (major == SupportedUnityMajor && minor == SupportedUnityMinor
                && releaseType == UnityFReleaseType
                && patch > AttestedUnityPatchMax)
            {
                return "Unity " + version + " is newer than the last " +
                    "verified 2022.3." + AttestedUnityPatchMax + "f1. " +
                    "Its texture import behavior is unverified.";
            }

            return null;
        }

        private static string NdmfConsentSubject(string version)
        {
            return PackageConsentSubject(
                version, NdmfFloor, NdmfUpperBound, AttestedNdmfMax,
                "NDMF");
        }

        private static string SdkConsentSubject(string version)
        {
            if (!TryParsePackageVersion(version, out var components))
            {
                return null;
            }

            if (CompareComponents(components, VrchatSdkConsentFloor) >= 0 &&
                CompareComponents(components, VrchatSdkUpperBound) < 0)
            {
                return "VRChat SDK " + version + " is at or above the " +
                    "consent ceiling 3.11.0. Its behavior is unverified.";
            }

            return PackageConsentSubject(
                version, VrchatSdkFloor, VrchatSdkUpperBound,
                VrchatSdkConsentFloor, "VRChat SDK");
        }

        /// <summary>
        /// The consent subject for one in-range package version, or null
        /// when the last re-attestation covers it. Versions at or above the
        /// declared upper bound produce the beyond-range subject; versions
        /// above the attested maximum but inside the range produce the
        /// newer-version subject; everything else inside the range is
        /// attested and silent. Range refusals never reach here: consent
        /// never overrides a refusal (D2, D3, D8).
        /// </summary>
        private static string PackageConsentSubject(
            string version,
            int[] floor,
            int[] exclusiveUpperBound,
            int[] attestedMax,
            string displayName)
        {
            if (!TryParsePackageVersion(version, out var components))
            {
                return null;
            }

            if (CompareComponents(components, floor) < 0)
            {
                return null;
            }

            if (CompareComponents(components, exclusiveUpperBound) == 0)
            {
                return displayName + " " + version + " is the major the " +
                    "declared range stops at. Its behavior is unverified.";
            }

            if (CompareComponents(components, exclusiveUpperBound) > 0)
            {
                return displayName + " " + version + " is beyond the " +
                    "declared " + floor[0] + ".x range this package " +
                    "supports. Its behavior is unverified.";
            }

            if (CompareComponents(components, attestedMax) > 0)
            {
                return displayName + " " + version + " is newer than the " +
                    "last verified " + attestedMax[0] + "." + attestedMax[1]
                    + "." + attestedMax[2] + ". Its behavior is unverified.";
            }

            return null;
        }

        /// <summary>
        /// Reads one run of ASCII digits at <paramref name="pos"/> as an
        /// integer and advances past it. Returns false without moving when
        /// the run is empty. An absurdly long run saturates at
        /// <see cref="int.MaxValue"/> instead of wrapping, so it reads above
        /// every bound.
        /// </summary>
        private static bool TryReadDigitRun(string version, ref int pos, out int value)
        {
            value = 0;
            var digits = 0;
            while (pos < version.Length)
            {
                var digit = version[pos] - '0';
                if (digit < 0 || digit > 9)
                {
                    break;
                }

                value = value <= (int.MaxValue - digit) / 10 ? value * 10 + digit : int.MaxValue;
                pos++;
                digits++;
            }

            return digits > 0;
        }
    }
}