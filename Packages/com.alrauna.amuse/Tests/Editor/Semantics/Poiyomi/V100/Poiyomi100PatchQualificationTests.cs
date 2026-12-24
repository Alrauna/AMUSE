using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    public sealed class Poiyomi100PatchQualificationTests : PoiyomiFixtureTestBase
    {
        // --- Falsifier 1: a .29-only route despite matching .32 bytes. ---
        // The suite preflight verifies both files before this runs. Check
        // the real feature entry points, not just the row flags.
        [TestCase(false)]
        [TestCase(true)]
        public void TheMeasuredPatchUsesTenZeroAlphaAndLiveAtlasValues(bool twoPass)
        {
            var shader = Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(twoPass);
            var material = Track(new Material(shader));
            var captured = UnityMaterialSemantics.CaptureAlphaMaterials(new[] { material })[0];
            var analysis = UnityMaterialSemantics.AnalyzeAlphaMaterial(captured);
            Assert.That(analysis.Semantics.Alpha.IsComplete, Is.True);
            Assert.That(analysis.AlphaUnknownReason, Is.Null);
            Assert.That(AtlasUseCapture.AttestRow(material, out _, out var table),
                Is.EqualTo(AtlasUseRefusal.None));
            Assert.That(table, Is.SameAs(Poiyomi100AtlasTables.ReviewedMainColor));
            Assert.That(table.LiveValues, Is.SameAs(Poiyomi100LiveValues.Model));

            // P10-LV-212: G2 changes the fresh default, not liveness.
            const string specular = "_LightingLightVolumesSpecular";
            Assert.That(material.HasProperty(specular), Is.True);
            Assert.That(material.GetFloat(specular), Is.Zero);
            var dead = table.LiveValues.DeadProperties(material, shader.name, _ => false);
            Assert.That(dead, Does.Not.Contain(specular));
            Assert.That(dead, Does.Not.Contain("_RenderingEarlyZEnabled"));
        }
    }
}
