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
        /// <summary>
        /// The admitted Unity streams (design D1). Each row names the stream
        /// major and minor, the lowest admitted patch, and the last patch
        /// that a characterization verified. Owner decision 2026-12-05:
        /// Unity 6000.0 joins at patch 67, the version of VRChat SDK 3.11.
        /// The 2022.3 stream stays admitted. CI tests only 6000.0.67f1 from
        /// the move on.
        /// </summary>
        private static readonly (int Major, int Minor, int PatchFloor, int AttestedPatchMax)[]
            AdmittedUnityStreams = { (2022, 3, 22, 22), (6000, 0, 67, 67) };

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
        /// The task-6 re-attestation verified NDMF 1.14.8. The verified Unity
        /// patch of each stream is in <see cref="AdmittedUnityStreams"/>.
        /// Each per-release re-attestation moves these forward and retires
        /// consent subjects. The SDK row retired on 2026-11-06. Owner
        /// decision: SDK consent uses a fixed ceiling instead of a verified
        /// maximum, so this list does not track the SDK.
        /// </summary>
        private static readonly int[] AttestedNdmfMax = { 1, 15, 1 };

        /// <summary>
        /// Owner decision 2026-12-05: CI tests the 3.11 line, so the ceiling
        /// moves to 3.12.0. A <c>-beta.N</c> SDK compares by its core
        /// version. Every SDK release below the ceiling runs without a
        /// consent subject. The subject returns at 3.12.0 and newer. The
        /// declared 3.10.4 floor and the 4.0.0 range bound keep their shared
        /// handling, so range refusals and the range consent subjects never
        /// change.
        /// </summary>
        private static readonly int[] VrchatSdkConsentFloor = { 3, 12, 0 };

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

            if (!SdkVersionAdmitted(facts.VrchatSdkBaseVersion)
                && !SdkVersionBeyondMajorBound(facts.VrchatSdkBaseVersion))
            {
                return Refused(
                    HostLifecycleRefusal.UnsupportedVrchatSdkBaseVersion,
                    facts.BuildPath);
            }

            if (!SdkVersionAdmitted(facts.VrchatSdkAvatarsVersion)
                && !SdkVersionBeyondMajorBound(facts.VrchatSdkAvatarsVersion))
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
        /// Unity admission policy: admits release type f on each stream of
        /// <see cref="AdmittedUnityStreams"/> at or above its patch floor.
        /// Since 2026-12-05 these are 2022.3 from patch 22 and 6000.0 from
        /// patch 67. Another stream, patch, or release type refuses, as does
        /// input the grammar cannot parse or a null input. The Windows
        /// StandaloneWindows64 default-format tables and the GPU blit and
        /// readback route were characterized on 2022.3; the per-domain latch
        /// re-measures the readback half on the live host.
        /// </summary>
        private static bool UnityVersionAdmitted(string version)
        {
            if (!TryParseUnityVersion(
                    version, out var major, out var minor, out var patch, out var releaseType)
                || releaseType != UnityFReleaseType)
            {
                return false;
            }

            foreach (var stream in AdmittedUnityStreams)
            {
                if (stream.Major == major && stream.Minor == minor)
                {
                    return patch >= stream.PatchFloor;
                }
            }

            return false;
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
        /// NDMF admission policy: admits when the parsed version sits in
        /// <c>[floor, exclusiveUpperBound)</c>. Unparseable input and null
        /// refuse with the caller's named cause; for NDMF a prerelease
        /// suffix parses as unparseable input and refuses the same way. The
        /// VRChat SDK takes <c>-beta.N</c> through
        /// <see cref="SdkVersionAdmitted"/>.
        /// </summary>
        private static bool PackageVersionAdmitted(
            string version, int[] floor, int[] exclusiveUpperBound)
        {
            return TryParsePackageVersion(version, out var components)
                && PackageVersionInRange(components, floor, exclusiveUpperBound);
        }

        /// <summary>
        /// VRChat SDK Base and Avatars admission policy: the core version of
        /// <see cref="TryParseSdkVersion"/> sits in
        /// <c>[VrchatSdkFloor, VrchatSdkUpperBound)</c>.
        /// </summary>
        private static bool SdkVersionAdmitted(string version)
        {
            return TryParseSdkVersion(version, out var components)
                && PackageVersionInRange(components, VrchatSdkFloor, VrchatSdkUpperBound);
        }

        /// <summary>
        /// Parses the package grammar <c>M.m.p</c>. Exactly three
        /// dot-separated digit runs are valid; one component, a fourth
        /// component, a missing separator, an empty part, a prerelease
        /// suffix, and any foreign character (including <c>+</c>) are
        /// unparseable. For NDMF a prerelease suffix refuses with that same
        /// named cause as any other unparseable input. The VRChat SDK takes
        /// <c>-beta.N</c> through <see cref="TryParseSdkVersion"/>.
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
        /// Parses a VRChat SDK version: the package grammar <c>M.m.p</c>,
        /// optionally followed by exactly <c>-beta.N</c> with one or more
        /// ASCII digits as N. The out value is the core components, so a
        /// beta compares by its core version (owner decision 2026-12-05).
        /// Every other suffix, such as <c>-beta</c> or <c>-rc.1</c>, is
        /// unparseable.
        /// </summary>
        private static bool TryParseSdkVersion(string version, out int[] components)
        {
            components = null;
            var dash = version?.IndexOf('-') ?? -1;
            if (dash < 0)
            {
                return TryParsePackageVersion(version, out components);
            }

            const string BetaPrefix = "-beta.";
            if (string.CompareOrdinal(version, dash, BetaPrefix, 0, BetaPrefix.Length) != 0)
            {
                return false;
            }

            var pos = dash + BetaPrefix.Length;
            if (!TryReadDigitRun(version, ref pos, out _) || pos != version.Length)
            {
                return false;
            }

            return TryParsePackageVersion(version.Substring(0, dash), out components);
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
        /// hard refusal. For NDMF a prerelease suffix parses as unparseable
        /// input and never reaches consent.
        /// </summary>
        private static bool PackageVersionBeyondMajorBound(
            string version, int[] floor, int[] exclusiveUpperBound)
        {
            return TryParsePackageVersion(version, out var components)
                && ComponentsBeyondMajorBound(components, floor, exclusiveUpperBound);
        }

        /// <summary>
        /// The SDK form of <see cref="PackageVersionBeyondMajorBound"/>. A
        /// <c>-beta.N</c> version compares by its core version.
        /// </summary>
        private static bool SdkVersionBeyondMajorBound(string version)
        {
            return TryParseSdkVersion(version, out var components)
                && ComponentsBeyondMajorBound(components, VrchatSdkFloor, VrchatSdkUpperBound);
        }

        private static bool ComponentsBeyondMajorBound(
            int[] components, int[] floor, int[] exclusiveUpperBound)
        {
            return CompareComponents(components, floor) >= 0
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
                out var patch, out var releaseType)
                || releaseType != UnityFReleaseType)
            {
                return null;
            }

            foreach (var stream in AdmittedUnityStreams)
            {
                if (stream.Major == major && stream.Minor == minor
                    && patch > stream.AttestedPatchMax)
                {
                    return "Unity " + version + " is newer than the last " +
                        "verified " + stream.Major + "." + stream.Minor + "." +
                        stream.AttestedPatchMax + "f1. " +
                        "Its texture import behavior is unverified.";
                }
            }

            return null;
        }

        private static string NdmfConsentSubject(string version)
        {
            if (!TryParsePackageVersion(version, out var components))
            {
                return null;
            }

            return PackageConsentSubject(
                version, components, NdmfFloor, NdmfUpperBound, AttestedNdmfMax,
                "NDMF");
        }

        private static string SdkConsentSubject(string version)
        {
            if (!TryParseSdkVersion(version, out var components))
            {
                return null;
            }

            if (CompareComponents(components, VrchatSdkConsentFloor) >= 0 &&
                CompareComponents(components, VrchatSdkUpperBound) < 0)
            {
                return "VRChat SDK " + version + " is at or above the " +
                    "consent ceiling 3.12.0. Its behavior is unverified.";
            }

            return PackageConsentSubject(
                version, components, VrchatSdkFloor, VrchatSdkUpperBound,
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
            int[] components,
            int[] floor,
            int[] exclusiveUpperBound,
            int[] attestedMax,
            string displayName)
        {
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