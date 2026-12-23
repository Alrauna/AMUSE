using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Semantics.Poiyomi.V100
{
    /// <summary>
    /// The opaque conversion of the Poiyomi Toon 10.0 main shader.
    /// The expected recipe is read from the installed source's own
    /// <c>_Mode</c> presets, never from the production tuple
    /// (2026-12-18 Poiyomi 10.0 alpha review, rows P10-AS-036 to
    /// P10-AS-039).
    /// </summary>
    public sealed class Poiyomi100OpaqueConversionTests : PoiyomiFixtureTestBase
    {
        private readonly List<Material> _clones = new List<Material>();

        [TearDown]
        public void DestroyClones()
        {
            foreach (var clone in _clones)
            {
                if (clone != null)
                {
                    UnityEngine.Object.DestroyImmediate(clone);
                }
            }

            _clones.Clear();
        }

        /// <summary>
        /// The SET_PROPERTY actions of one <c>_Mode</c> preset value in
        /// the installed file: the first <c>{value:N,actions:[...]}</c>
        /// entry, which follows the <c>_Mode</c> declaration (:47-56).
        /// </summary>
        internal static List<(string Name, string Value)> PresetActions(
            bool twoPass, int value)
        {
            var text = TenZeroSource.ReadVerified(twoPass, out _);
            var preset = Regex.Match(text,
                @"^[ \t]*\{value:" + value.ToString(CultureInfo.InvariantCulture) +
                @",actions:\[.*$", RegexOptions.Multiline);
            Assert.That(preset.Success, Is.True, "the installed _Mode preset " + value);
            var line = preset.Value;
            return Regex.Matches(line, @"data:([A-Za-z_0-9]+)=([^}\s]+)\}")
                .Cast<Match>()
                .Select(m => (m.Groups[1].Value, m.Groups[2].Value))
                .ToList();
        }

        internal static void ApplyPreset(Material material, int value)
        {
            foreach (var (name, raw) in PresetActions(false, value))
            {
                if (name == "render_queue")
                {
                    material.renderQueue = int.Parse(raw, CultureInfo.InvariantCulture);
                }
                else if (name == "render_type")
                {
                    material.SetOverrideTag("RenderType", raw);
                }
                else
                {
                    material.SetFloat(
                        name, float.Parse(raw, CultureInfo.InvariantCulture));
                }
            }

            material.SetFloat("_Mode", value);
        }

        private Material TenZeroMaterial()
        {
            return Track(new Material(
                Poiyomi100AlphaInterpreterTests.LoadTenZeroShader(false)));
        }

        private static CapturedMaterialEvidence CaptureConversion(Material material)
        {
            return UnityMaterialEvidenceCapture.Capture(new[]
            {
                new MaterialEvidenceCaptureInput(
                    material,
                    Poiyomi100OpaqueConversion.ConversionEvidenceRequest,
                    null),
            })[0];
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheRecipeIsTheInstalledOpaquePreset(bool twoPass)
        {
            var actions = PresetActions(twoPass, 0);
            var properties = actions
                .Where(a => a.Name != "render_queue" && a.Name != "render_type")
                .Select(a => (a.Name, float.Parse(a.Value, CultureInfo.InvariantCulture)))
                .ToList();
            properties.Insert(0, ("_Mode", 0f));

            CollectionAssert.AreEquivalent(
                properties,
                Poiyomi100OpaqueConversion.CanonicalOpaqueProperties);
            Assert.That(
                actions.Single(a => a.Name == "render_queue").Value,
                Is.EqualTo(PoiyomiOpaqueConversion.CanonicalOpaqueRenderQueue
                    .ToString(CultureInfo.InvariantCulture)));
            Assert.That(
                actions.Single(a => a.Name == "render_type").Value,
                Is.EqualTo(PoiyomiOpaqueConversion.CanonicalOpaqueRenderType));
        }

        // The installed preset is unchanged. V100 preserves the earlier
        // premultiply and also reads the ForwardAdd operation and boost.
        [Test]
        public void TheTenZeroRecipeEqualsTheNineThreeRecipe()
        {
            CollectionAssert.AreEqual(
                PoiyomiOpaqueConversion.CanonicalOpaqueProperties,
                Poiyomi100OpaqueConversion.CanonicalOpaqueProperties);
            CollectionAssert.AreEquivalent(
                PoiyomiOpaqueConversion.ConversionEvidenceRequest.ScalarProperties
                    .Concat(new[] { "_AddBlendOp", "_AlphaBoostFA" }),
                Poiyomi100OpaqueConversion.ConversionEvidenceRequest.ScalarProperties);
        }

        [Test]
        public void ADefaultTenZeroMaterialIsAlreadyOpaque()
        {
            var material = TenZeroMaterial();
            var evidence = CaptureConversion(material);
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);

            Assert.That(
                Poiyomi100OpaqueConversion.TryVerifyConversionIdentity(
                    Poiyomi100OpaqueConversion.GatherConversionSourceEvidence(
                        material.shader, evidence),
                    out _),
                Is.True);
            Assert.That(
                Poiyomi100OpaqueConversion.EvaluateVerifiedEligibility(
                        evidence, queue, renderType)
                    .Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.AlreadyOpaque));
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void AnAlphaPresetConvertsToTheCanonicalClone(int preset)
        {
            var material = TenZeroMaterial();
            ApplyPreset(material, preset);
            var evidence = CaptureConversion(material);
            EffectiveRenderState.ReadEffectiveRenderState(
                material, out var queue, out var renderType);
            var before = new Material(material);
            _clones.Add(before);

            var eligibility = Poiyomi100OpaqueConversion
                .EvaluateVerifiedEligibility(evidence, queue, renderType);
            Assert.That(
                eligibility.Outcome,
                Is.EqualTo(PoiyomiOpaqueConversionOutcome.Convertible));

            var clone = Poiyomi100OpaqueConversion
                .PrepareCanonicalOpaqueClone(material);
            _clones.Add(clone);

            Assert.That(clone.shader, Is.SameAs(material.shader));
            Assert.That(clone.GetFloat("_AlphaPremultiply"), Is.EqualTo(before.GetFloat("_AlphaPremultiply")));
            Assert.That(eligibility.PremultiplyNormalization, Is.False);
            Assert.That(
                Poiyomi100OpaqueConversion.TryFindNonCanonicalFact(
                    clone, out var fact),
                Is.False,
                "the clone carries every canonical fact, first miss: " + fact);
            Assert.That(
                Poiyomi100OpaqueConversion.TryFindNonCanonicalFact(
                    material, out _),
                Is.True,
                "the source is never written");
            Assert.That(material.renderQueue, Is.EqualTo(before.renderQueue));
        }

        // --- Falsifier 1: the 10.0 conversion gate admits a 9.3 source. --
        [Test]
        public void TheTenZeroConversionGateRefusesANineThreeSource()
        {
            var bundled = Track(RealPoiyomiMaterial.Main());
            var evidence = CaptureConversion(bundled);

            Assert.That(
                Poiyomi100OpaqueConversion.TryVerifyConversionIdentity(
                    Poiyomi100OpaqueConversion.GatherConversionSourceEvidence(
                        bundled.shader, evidence),
                    out var diagnostic),
                Is.False);
            Assert.That(
                diagnostic.Code,
                Is.EqualTo(PoiyomiSemanticDiagnosticCode.UnsupportedShader));
        }

        // --- Falsifier 2 (PF5): a locked 10.0 source converts. -----------
        [Test]
        public void TheTenZeroConversionGateRefusesALockedSource()
        {
            var material = TenZeroMaterial();
            ApplyPreset(material, 2);
            material.SetFloat("_ShaderOptimizerEnabled", 1f);
            var evidence = CaptureConversion(material);

            Assert.That(
                Poiyomi100OpaqueConversion.TryVerifyConversionIdentity(
                    Poiyomi100OpaqueConversion.GatherConversionSourceEvidence(
                        material.shader, evidence),
                    out _),
                Is.False);
        }

        // --- Falsifier 3: the converter sends a 10.0 record to the 9.3
        // conversion, which refuses its source identity. -----------------
        [Test]
        public void TheConverterRoutesATenZeroRecordToTheTenZeroConversion()
        {
            var material = TenZeroMaterial();
            ApplyPreset(material, 2);
            Assert.That(
                UnityMaterialSemantics.TryCaptureClosedAlphaMaterials(
                    new[] { material },
                    new[] { CapturedAlphaMaterialFamily.Poiyomi },
                    Poiyomi100MaterialSemantics.CaptureRequest,
                    AlphaPolicyBounds.Inert,
                    out var outcome,
                    RegisteredSourceIdentity.Resolve),
                Is.True);
            var captured = outcome.Captured.Single();

            var refusal = AlphaSeparationMaterialConverter.ConvertAdmittedMaterial(
                captured,
                material,
                Array.Empty<(CapturedFloatBinding, AnimatedPropertyRef)>(),
                Array.Empty<string>(),
                null,
                null,
                null,
                false,
                Array.Empty<string>(),
                out var opaque,
                out var divergence,
                out var premultiply,
                out var detail);
            if (opaque != null && !ReferenceEquals(opaque, material))
            {
                _clones.Add(opaque);
            }

            Assert.That(
                refusal, Is.EqualTo(AlphaSeparationSlotRefusal.None), detail);
            Assert.That(opaque, Is.Not.Null.And.Not.SameAs(material));
            Assert.That(
                Poiyomi100OpaqueConversion.TryFindNonCanonicalFact(
                    opaque, out _),
                Is.False);
            Assert.That(divergence, Is.False);
            Assert.That(premultiply, Is.False);
        }
    }
}
