using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Tests.Editor.Build;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    public sealed class Poiyomi100PatchQualificationTests : PoiyomiFixtureTestBase
    {
        // --- Falsifier 1: source qualification mistaken for admission. ---
        // The suite preflight verifies both files before this runs. Check
        // the real feature entry points, not just the row flags.
        [TestCase(false)]
        [TestCase(true)]
        public void TheMeasuredPatchStillRefusesUnreviewedFeatures(bool twoPass)
        {
            VendorOptInGate.Require(VendorOptInGate.Poiyomi10032,
                "Install Poiyomi Toon 10.0.32 in a disposable clone to qualify it.");
            var shader = Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(twoPass);
            var material = Track(new Material(shader));
            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(new[] { material })[0];
            var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(captured);
            Assert.That(analysis.Semantics.Alpha.IsComplete, Is.False);
            Assert.That(analysis.AlphaUnknownReason?.Kind,
                Is.EqualTo(AlphaUnknownKind.RowNotAdmittedForAlpha));
            Assert.That(AtlasUseCapture.AttestRow(material, out _, out var table),
                Is.EqualTo(AtlasUseRefusal.NoRouteTable));
            Assert.That(table, Is.Null);
        }
    }
}
