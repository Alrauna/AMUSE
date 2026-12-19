using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// The gated real lock round trip for both measured Poiyomi 10.0 releases
    /// (2026-12-18 Poiyomi 10.0 lock review, docs/decisions.md
    /// "Attestation"). Each case locks a real 10.0 material with the
    /// installed Thry lock, rebuilds an unlocked clone through the
    /// production restore, and compares the clone with the values the
    /// locked material renders. Empty keyword sets must refuse. The
    /// 10.0.32 qualification checks G2 and EarlyZ against real locks
    /// (2026-12-19 Poiyomi 10.0.32 lock review, P10-LK-022 to 024).
    /// <para>
    /// Gate. The lock writes vendor-owned cache data under
    /// <c>Assets/_LockedShaderCache</c> and calls the vendor usage
    /// counter over the network. Set the gate only in a disposable
    /// project, never in the Census Lab or in a project whose state
    /// matters. An unset gate reports a named skip.
    /// </para>
    /// </summary>
    public sealed class Poiyomi100RealLockTests
    {
        private const string FixtureFolderName = "AmuseTests_RealLock100";
        private const string FixtureFolder = "Assets/" + FixtureFolderName;

        private const string GateDisclosure =
            "Set " + VendorOptInGate.RealThryLock + "=1 in a disposable"
            + " project to run these tests. The tests lock real Poiyomi"
            + " 10.0 materials with the installed vendor lock tool. The"
            + " lock writes vendor-owned cache data under "
            + RealVendorLockTestSupport.CacheRoot + " and calls the vendor"
            + " usage counter over the network. Never run them in the"
            + " Census Lab or in a project whose state matters.";

        // The renamed shape: tag 2 renames the base color with the
        // cleaned material name as suffix.
        private const string RenamedProperty = "_Color";
        private const string LightVolumesProperty =
            "_LightingEnableLightVolumes";
        private const string MainTextureProperty = "_MainTex";

        private static readonly Color RenamedValue =
            new Color(0.25f, 0.5f, 0.75f, 1f);

        private static readonly Vector2 MainTextureScale =
            new Vector2(2f, 0.5f);

        private static readonly Vector2 MainTextureOffset =
            new Vector2(0.25f, 0.125f);

        // A Two Pass walk of the 10.0 file runs for minutes, so the
        // default test timeout would cut it.
        private const int RoundTripTimeoutMs = 3600000;

        // The P10-LK-020 shape: the rim lighting toggle and its style set.
        private const string RimToggleProperty = "_EnableRimLighting";
        private const string RimToggleKeyword = "_GLOSSYREFLECTIONS_OFF";
        private const string RimStyleProperty = "_RimStyle";

        private static readonly string[] RimStyleSet =
        {
            "_RIMSTYLE_POIYOMI",
            "_RIMSTYLE_UTS2",
            "_RIMSTYLE_LILTOON",
        };

        private const string KeywordSetEmptyDetail =
            "A removed keyword block belongs to a keyword set that the material leaves empty.";

        [TestCase(false, TestName = "RealThryLockOfATenZeroMaterialRoundTrips(Main)")]
        [TestCase(true, TestName = "RealThryLockOfATenZeroMaterialRoundTrips(TwoPass)")]
        [Timeout(RoundTripTimeoutMs)]
        public void RealThryLockOfATenZeroMaterialRoundTrips(bool twoPass)
        {
            Run(twoPass, Shape.Color);
        }

        // P10-LK-020: FixKeywords clears the set for style 9. Thry compiles
        // no rim, but the unlocked shader draws the first style (INV1).
        [Test]
        [Timeout(RoundTripTimeoutMs)]
        public void RealThryLockOfATenZeroMaterialWithAnEmptyRimSetRefuses()
        {
            Run(false, Shape.EmptyRim);
        }

        public enum Shape
        {
            Color, ColorLive, Fresh, Zero, One, EarlyZ, Audio, Texture, EmptyRim
        }

        [TestCase(false, Shape.Fresh)]
        [TestCase(true, Shape.Fresh)]
        [TestCase(false, Shape.Zero)]
        [TestCase(true, Shape.Zero)]
        [TestCase(false, Shape.One)]
        [TestCase(true, Shape.One)]
        [TestCase(false, Shape.EarlyZ)]
        [TestCase(true, Shape.EarlyZ)]
        [TestCase(false, Shape.Audio)]
        [TestCase(true, Shape.Audio)]
        [TestCase(false, Shape.Texture)]
        [TestCase(true, Shape.Texture)]
        [TestCase(true, Shape.EmptyRim)]
        [TestCase(false, Shape.ColorLive)]
        [TestCase(true, Shape.ColorLive)]
        [Timeout(RoundTripTimeoutMs)]
        public void PatchLockChecksTheInstalledBlocksAndRestoresOnlyProvenPairs(bool twoPass, Shape shape)
        {
            VendorOptInGate.Require(VendorOptInGate.Poiyomi10032,
                "Install Poiyomi Toon 10.0.32 in a disposable clone to qualify it.");
            Run(twoPass, shape);
        }

        private const string Specular = "_LightingLightVolumesSpecular";
        private const string EarlyZ = "_RenderingEarlyZEnabled";

        private static Material Prepare(Shader original, bool twoPass, Shape shape)
        {
            var material = new Material(original)
            {
                name = (twoPass ? "RealLock100TwoPass" : "RealLock100Main") + shape,
            };
            switch (shape)
            {
                case Shape.Fresh:
                    break;
                case Shape.Zero:
                case Shape.One:
                    material.SetFloat(Specular, shape == Shape.One ? 1f : 0f);
                    break;
                case Shape.EarlyZ:
                    material.SetFloat(EarlyZ, 1f);
                    break;
                case Shape.Color:
                case Shape.ColorLive:
                case Shape.Audio:
                    material.SetOverrideTag(RenamedProperty + "Animated", "2");
                    material.SetColor(RenamedProperty, RenamedValue);
                    material.SetFloat(LightVolumesProperty, 0f);
                    material.SetTextureScale(MainTextureProperty, MainTextureScale);
                    material.SetTextureOffset(MainTextureProperty, MainTextureOffset);
                    if (shape != Shape.Color) material.SetOverrideTag("_EmissionColorAnimated", "1");
                    if (shape == Shape.Audio)
                    {
                        material.SetFloat("_EnableAudioLink", 1f);
                        material.EnableKeyword("POI_AUDIOLINK");
                    }
                    break;
                case Shape.Texture:
                    material.SetOverrideTag("_MainTexAnimated", "2");
                    material.SetOverrideTag("_AlphaModAnimated", "1");
                    material.SetFloat("_AlphaMod", -0.5f);
                    material.SetFloat("_MainHueShift", -0.25f);
                    material.SetFloat("_Saturation", -0.75f);
                    break;
                case Shape.EmptyRim:
                    material.SetFloat(LightVolumesProperty, 0f);
                    material.SetFloat(RimToggleProperty, 1f);
                    material.EnableKeyword(RimToggleKeyword);
                    material.SetFloat(RimStyleProperty, 9f);
                    foreach (var keyword in RimStyleSet) material.DisableKeyword(keyword);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(shape));
            }
            return material;
        }

        private static void Run(bool twoPass, Shape shape)
        {
            VendorOptInGate.Require(VendorOptInGate.RealThryLock, GateDisclosure);
            var tool = RealVendorLockTestSupport.VendorToolOrNull();
            if (tool == null)
            {
                Assert.Ignore(
                    "the thryeditor package is not installed in this"
                    + " project. Install thryeditor to run these tests");
            }

            RealVendorLockTestSupport.ResolveRealTool(
                tool, out var lockMethod, out _, out var progressBarNone);
            var original = LoadTenZeroShader(twoPass);
            var originalPath = AssetDatabase.GetAssetPath(original);
            var originalText = File.ReadAllText(originalPath);
            Assert.That(
                PoiyomiSourceAttestation.TryMatchAdmittedSource(
                    original.name,
                    twoPass
                        ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                        : PoiyomiSourceAttestation.TenZeroMainShaderGuid,
                    PoiyomiSourceAttestation.ComputeNormalizedSourceHash(
                        originalText),
                    out var row) &&
                    row.Generation == PoiyomiShaderGeneration.V100,
                Is.True,
                "the installed 10.0 shader must match a measured 10.0 row");

            Assert.That(
                AssetDatabase.IsValidFolder(FixtureFolder), Is.False,
                "the fixture folder already exists");
            RealVendorLockTestSupport.EnsureFolder("Assets", FixtureFolderName);
            var material = Prepare(original, twoPass, shape);
            AssetDatabase.CreateAsset(
                material, FixtureFolder + "/" + material.name + ".mat");
            var before = Snapshot(material, original);

            Material clone = null;
            string generatedPath = null;
            try
            {
                var locked = (bool)lockMethod.Invoke(null, new object[]
                {
                    new List<Material> { material },
                    progressBarNone,
                });
                Assert.That(locked, Is.True, "the vendor lock call returned false");
                Assert.That(
                    LockedMaterialIdentity.RecognizedLockedIdentity(material),
                    Is.True,
                    "the locked identity of the real lock is not recognized");
                generatedPath = AssetDatabase.GetAssetPath(material.shader);

                LockedSourceAlignmentMemo.Clear();
                var properties = LockedSourceAlignmentMemo.PropertiesOf(
                    original, originalText);
                var aligned = LockedSourceAlignmentMemo.GetOrAlign(
                    material.shader, original, properties);
                Assert.That(
                    aligned.Succeeded, Is.True,
                    "the real 10.0 lock output refused the production"
                    + " aligner at original line " + aligned.OriginalLine
                    + " with text "
                    + RealVendorLockTestSupport.OriginalLineText(
                        originalText.Replace("\r", string.Empty),
                        aligned.OriginalLine)
                    + ": " + aligned.RefusalDetail);
                Assert.That(
                    aligned.Source.Generation,
                    Is.EqualTo(PoiyomiShaderGeneration.V100));
                Assert.That(
                    aligned.Source.Era,
                    Is.EqualTo(PoiyomiLockEra.Thry2743));
                clone = UnityEngine.Object.Instantiate(material);
                clone.name = material.name;
                var restored = TransientUnlockAvailability
                    .CreateProductionRestore()(clone, material);
                if (shape == Shape.EmptyRim)
                {
                    Assert.That(material.shaderKeywords, Does.Contain(RimToggleKeyword));
                    Assert.That(material.shaderKeywords.Intersect(RimStyleSet), Is.Empty);
                    Assert.That(aligned.Source.Blocks, Has.Some.Matches<LockedBlockRecord>(block =>
                        block.Kind == LockedBlockKind.Ifdef &&
                        block.Outcome == LockedBlockOutcome.Removed && block.ConditionOrKeyword == RimStyleSet[0]));
                    Assert.That(restored.Outcome, Is.EqualTo(TransientUnlockRestoreOutcome.Failed));
                    Assert.That(restored.Detail, Is.EqualTo(KeywordSetEmptyDetail));
                }
                else
                {
                    Assert.That(restored.Outcome, Is.EqualTo(TransientUnlockRestoreOutcome.Succeeded), restored.Detail);
                    Assert.That(clone.shader, Is.EqualTo(original));
                    AssertReproduces(before, material, clone, aligned.Source);
                    if (shape == Shape.Color || shape == Shape.ColorLive || shape == Shape.Audio)
                    {
                        Assert.That(aligned.Source.States[RenamedProperty], Is.EqualTo(LockedPropertyState.Renamed));
                        Assert.That(Vector4.Distance(clone.GetColor(RenamedProperty), RenamedValue),
                            Is.LessThan(1e-6f), "the renamed base color must come back");
                        if (shape == Shape.Audio) Assert.That(clone.shaderKeywords, Does.Contain("POI_AUDIOLINK"));
                    }
                    else if (shape == Shape.Texture)
                    {
                        Assert.That(aligned.Source.RenamedNames.Keys,
                            Is.SupersetOf(new[] { "_MainTex", "_MainTex_ST", "_MainTex_TexelSize" }));
                        Assert.That(clone.GetFloat("_AlphaMod"), Is.EqualTo(-0.5f));
                    }
                    else
                    {
                        AssertPatchBlocks(aligned.Source, twoPass, shape, before, clone);
                    }
                }

                // Check admission last so the qualification can exercise the
                // real alignment and direct restore before changing the rows.
                Assert.That(LockedMaterialIdentity.OriginalShaderAttested(material), Is.True);
            }
            finally
            {
                if (clone != null)
                {
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                LockedSourceAlignmentMemo.Clear();

                // The material goes before its cache entry, because a
                // deleted cache entry breaks a material that holds it.
                AssetDatabase.DeleteAsset(FixtureFolder);
                DeleteCacheEntry(generatedPath);
            }
        }

        private static void AssertPatchBlocks(AlignedLockedSource source, bool twoPass,
            Shape shape, Dictionary<string, PropertyValue> before, Material clone)
        {
            // --- Falsifier 10: reuse the .29 G2 default on .32 (P10-LK-022). ---
            // Fresh and explicit zero must remove the same sites. With
            // volumes on, setting specular to one must keep those sites.
            var specular = shape == Shape.One ? 1f : 0f;
            Assert.That(before[LightVolumesProperty].Number, Is.EqualTo(1f));
            Assert.That(before[Specular].Number, Is.EqualTo(specular));
            Assert.That(clone.GetFloat(LightVolumesProperty), Is.EqualTo(1f));
            Assert.That(clone.GetFloat(Specular), Is.EqualTo(specular));
            var ifex = source.Blocks.Where(block => block.Kind == LockedBlockKind.Ifex).ToArray();
            var conditions = ifex.Where(block => block.ConditionOrKeyword.Contains(Specular)).ToArray();
            Assert.That(conditions.Length, Is.EqualTo(twoPass ? 30 : 16));
            // The BRDF wrappers are off. No disjunction is evaluated in
            // these real pairs. Falsifier 13 exercises each arm separately.
            var nested = conditions.Where(block => block.ConditionOrKeyword.Contains("||")).ToArray();
            Assert.That(nested.Length, Is.EqualTo(twoPass ? 20 : 10));
            Assert.That(nested.All(block => block.Outcome == LockedBlockOutcome.NotEvaluated), Is.True);
            var evaluated = conditions.Where(block => block.Outcome != LockedBlockOutcome.NotEvaluated).ToArray();
            Assert.That(evaluated.Length, Is.EqualTo(twoPass ? 8 : 4));
            var outcome = specular == 0f ? LockedBlockOutcome.Removed : LockedBlockOutcome.Kept;
            Assert.That(evaluated.All(block => block.Outcome == outcome), Is.True);

            // --- Falsifier 11: drop the new EarlyZ descendants (P10-LK-023). ---
            // Both files have 351 ifex starts before the 79 new sites
            // (Main :13264-16255, Two Pass :13396-16387). Use source order
            // because the aligner counts CR and LF separately.
            var enabled = shape == Shape.EarlyZ;
            Assert.That(clone.GetFloat(EarlyZ), Is.EqualTo(enabled ? 1f : 0f));
            var wrapper = ifex.Single(block => block.ConditionOrKeyword.Contains(EarlyZ));
            Assert.That(wrapper.Outcome, Is.EqualTo(enabled ? LockedBlockOutcome.Kept : LockedBlockOutcome.Removed));
            // Two Pass :61985 is a comment (////ifex), not a directive.
            Assert.That(ifex.Length, Is.EqualTo(twoPass ? 3999 : 2598));
            var added = ifex.Skip(351).Take(79).ToArray();
            Assert.That(added.First().ConditionOrKeyword, Does.Contain("_StochasticMode"));
            Assert.That(added.Last().ConditionOrKeyword, Does.Contain("_FXProximityColor"));
            Assert.That(added.Count(block => block.Outcome == LockedBlockOutcome.Removed), Is.EqualTo(enabled ? 53 : 0));
            Assert.That(added.Count(block => block.Outcome == LockedBlockOutcome.Kept), Is.EqualTo(enabled ? 3 : 0));
            Assert.That(added.Count(block => block.Outcome == LockedBlockOutcome.NotEvaluated), Is.EqualTo(enabled ? 23 : 79));
            Assert.That(added[6].ConditionOrKeyword, Does.Contain("_AlphaDistanceFade"));
            Assert.That(added[6].Outcome,
                Is.EqualTo(enabled ? LockedBlockOutcome.Removed : LockedBlockOutcome.NotEvaluated));
        }

        // Deletes the cache entry of one lock, and its shader folder when
        // the entry was its last content, so the cache holds only what it
        // held before the case. The real-lock suites of the 9.3 rows
        // refuse to start on any other cache content.
        private static void DeleteCacheEntry(string generatedPath)
        {
            if (string.IsNullOrEmpty(generatedPath))
            {
                return;
            }

            var entry = Path.GetDirectoryName(generatedPath).Replace('\\', '/');
            AssetDatabase.DeleteAsset(entry);
            var shaderFolder = Path.GetDirectoryName(entry).Replace('\\', '/');
            if (shaderFolder.StartsWith(
                    RealVendorLockTestSupport.CacheRoot + "/", StringComparison.Ordinal) &&
                Directory.Exists(shaderFolder) &&
                !Directory.EnumerateFileSystemEntries(shaderFolder).Any())
            {
                AssetDatabase.DeleteAsset(shaderFolder);
            }
        }

        private static Shader LoadTenZeroShader(bool twoPass)
        {
            var path = AssetDatabase.GUIDToAssetPath(twoPass
                ? PoiyomiSourceAttestation.TenZeroTwoPassShaderGuid
                : PoiyomiSourceAttestation.TenZeroMainShaderGuid);
            var shader = string.IsNullOrEmpty(path)
                ? null
                : AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null)
            {
                Assert.Ignore(
                    "the Poiyomi 10.0 shader does not resolve from its"
                    + " pinned row GUID. Install the pinned release to run"
                    + " these tests");
            }

            return shader;
        }

        private sealed class PropertyValue
        {
            internal ShaderPropertyType Type;
            internal float Number;
            internal Vector4 Vector;
            internal Texture Texture;
            internal Vector4 ScaleOffset;
        }

        private static Dictionary<string, PropertyValue> Snapshot(
            Material material, Shader shader)
        {
            var values = new Dictionary<string, PropertyValue>(
                StringComparer.Ordinal);
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                values[name] = ValueOf(material, name, shader.GetPropertyType(i));
            }

            return values;
        }

        // Every property the locked program reads must come back with
        // the value the locked material renders. A live or baked
        // property renders its value from before the lock. A renamed
        // property renders the value of its renamed slot, which the
        // vendor copies within float precision of the plain value. An
        // unused property reaches no program, so the reproduction may
        // write the value its removed block fixes.
        private static void AssertReproduces(
            Dictionary<string, PropertyValue> before,
            Material locked,
            Material clone,
            AlignedLockedSource source)
        {
            var after = Snapshot(clone, clone.shader);
            var compared = 0;
            foreach (var entry in before)
            {
                var state = source.States[entry.Key];
                if (entry.Key == LockedMaterialIdentity.OptimizerEnabledPropertyName ||
                    state == LockedPropertyState.Unused)
                {
                    continue;
                }

                compared++;
                var expected = state == LockedPropertyState.Renamed
                    ? ValueOf(locked, source.RenamedNames[entry.Key], entry.Value.Type)
                    : entry.Value;
                var actual = after[entry.Key];
                switch (expected.Type)
                {
                    case ShaderPropertyType.Color:
                    case ShaderPropertyType.Vector:
                        Assert.That(actual.Vector, Is.EqualTo(expected.Vector), entry.Key);
                        break;
                    case ShaderPropertyType.Texture:
                        Assert.That(actual.Texture, Is.EqualTo(expected.Texture), entry.Key);
                        Assert.That(actual.ScaleOffset, Is.EqualTo(expected.ScaleOffset), entry.Key + " scale and offset");
                        break;
                    default:
                        Assert.That(actual.Number, Is.EqualTo(expected.Number), entry.Key);
                        break;
                }
            }

            Assert.That(compared, Is.GreaterThan(1), "the round trip compared no read property");
        }

        private static PropertyValue ValueOf(
            Material material, string name, ShaderPropertyType type)
        {
            var value = new PropertyValue { Type = type };
            switch (type)
            {
                case ShaderPropertyType.Color:
                    value.Vector = material.GetColor(name);
                    break;
                case ShaderPropertyType.Vector:
                    value.Vector = material.GetVector(name);
                    break;
                case ShaderPropertyType.Texture:
                    value.Texture = material.GetTexture(name);
                    var scale = material.GetTextureScale(name);
                    var offset = material.GetTextureOffset(name);
                    value.ScaleOffset = new Vector4(
                        scale.x, scale.y, offset.x, offset.y);
                    break;
                default:
                    value.Number = material.GetFloat(name);
                    break;
            }

            return value;
        }
    }
}
