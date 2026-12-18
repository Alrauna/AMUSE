using System;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEditor.PackageManager;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class BehaviourIdentityTests
    {
        [Test]
        public void IdentityIncludesPackageVersionAssemblyAndFullTypeName()
        {
            var type = typeof(CommittedControllerGraph);
            var package = PackageInfo.FindForAssembly(type.Assembly);
            Assert.That(package, Is.Not.Null,
                "the AMUSE Editor assembly must resolve to its package");

            Assert.That(BehaviourIdentity.Of(type), Is.EqualTo(
                package.name + "@" + package.version + "|" +
                type.Assembly.GetName().Name + "|" + type.FullName));
        }

        [Test]
        public void AssemblyWithoutPackageUsesExactNoPackageRepresentation()
        {
            var type = RuntimeProbeType();
            Assert.That(PackageInfo.FindForAssembly(type.Assembly), Is.Null,
                "fixture precondition: Assembly-CSharp must not be package-owned");

            Assert.That(BehaviourIdentity.Of(type), Is.EqualTo(
                "<no-package>|" + type.Assembly.GetName().Name + "|" +
                type.FullName));
        }


        [Test]
        public void UnknownIdentityIsNotAllowed()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "some.package@1.0.0|SomeAsm|SomeVendor.MysteryBehaviour"),
                Is.False);
        }

        [TestCase(null)]
        [TestCase("")]
        public void NullOrEmptyIdentityIsNotAllowed(string identity)
        {
            Assert.That(BehaviourIdentity.IsAllowed(identity), Is.False);
        }

        [Test]
        public void VrchatMaterialNeutralBehaviourIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorLayerControl"),
                Is.True);
        }
        [Test]
        public void VrchatPlayableLayerControlIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCPlayableLayerControl"),
                Is.True);
        }


        [Test]
        public void VrchatParameterDriverIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAvatarParameterDriver"),
                Is.True);
        }

        [Test]
        public void VrchatMaterialNeutralBehaviourSurvivesAnSdkPatchBump()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.11.7|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorTrackingControl"),
                Is.True);
        }

        // The four rows below copy the exact allowlist entries from the
        // production table in Editor/Host/BehaviourIdentity.cs; a renamed
        // or dropped entry must fail its row loudly.
        [Test]
        public void VrchatLocomotionControlIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorLocomotionControl"),
                Is.True);
        }

        [Test]
        public void VrchatTemporaryPoseSpaceIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorTemporaryPoseSpace"),
                Is.True);
        }

        [Test]
        public void VrchatJumpAndGravityIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorJumpAndGravity"),
                Is.True);
        }

        [Test]
        public void VrchatPlayAudioIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorPlayAudio"),
                Is.True);
        }

        [Test]
        public void VrchatFaceTrackingBlendshapesSetIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.11.0-beta.2|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components." +
                "VRCAnimatorFaceTrackingBlendshapesSet"),
                Is.True);
        }

        /// <summary>
        /// The prefix arm admits either VRChat SDK package, never only the
        /// avatars package: a base-package-owned behaviour passes the same
        /// allowlist on its full type name, with the version ignored.
        /// </summary>
        [Test]
        public void VrchatBasePackageBehaviourIsAllowlisted()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.base@3.10.4|VRCSDK3B|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorTrackingControl"),
                Is.True);
        }

        [Test]
        public void MimicTypeOutsideTheVrchatPackageIsNotAllowed()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "some.package@1.0.0|SomeAsm|" +
                "VRC.SDK3.Avatars.Components.VRCAnimatorLayerControl"),
                Is.False,
                "a third-party type must not ride on the VRChat allowlist");
        }

        // --- Falsifier 1: an allowlist that matches the face tracking
        // full name without checking the owning package lets a
        // third-party mimic of the SDK type through. ---
        [Test]
        public void FaceTrackingMimicOutsideTheVrchatPackageIsNotAllowed()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "some.package@1.0.0|SomeAsm|" +
                "VRC.SDK3.Avatars.Components." +
                "VRCAnimatorFaceTrackingBlendshapesSet"),
                Is.False,
                "a third-party type must not ride on the VRChat allowlist");
        }

        [Test]
        public void VrchatPackageWithAnUnknownBehaviourIsNotAllowed()
        {
            Assert.That(BehaviourIdentity.IsAllowed(
                "com.vrchat.avatars@3.10.4|VRCSDK3A|" +
                "VRC.SDK3.Avatars.Components.SomeMysteryBehaviour"),
                Is.False);
        }

        [TestCase("com.vrchat.avatars@3.10.4")]
        [TestCase("a|b|c|d")]
        public void MalformedIdentityIsNotAllowed(string identity)
        {
            Assert.That(BehaviourIdentity.IsAllowed(identity), Is.False);
        }

        [Test]
        public void NullTypeIsProgrammerMisuse()
        {
            Assert.Throws<ArgumentNullException>(() => BehaviourIdentity.Of(null));
        }

        [Test]
        public void IdenticallyNamedTypeFromAnotherAssemblyCannotBeSpoofed()
        {
            var first = typeof(
                Alrauna.Amuse.TestFixtures.UnrecognizedBehaviourProbe);
            var second = RuntimeProbeType();

            Assert.That(first.FullName, Is.EqualTo(second.FullName),
                "fixture precondition: the names must collide");
            Assert.That(first.Assembly.GetName().Name,
                Is.Not.EqualTo(second.Assembly.GetName().Name),
                "fixture precondition: the defining assemblies must differ");
            Assert.That(BehaviourIdentity.Of(first),
                Is.Not.EqualTo(BehaviourIdentity.Of(second)));
        }

        private static Type RuntimeProbeType()
        {
            return Type.GetType(
                "Alrauna.Amuse.TestFixtures." +
                "UnrecognizedBehaviourProbe, Assembly-CSharp",
                true);
        }
    }
}

namespace Alrauna.Amuse.TestFixtures
{
    internal sealed class UnrecognizedBehaviourProbe
    {
    }
}
