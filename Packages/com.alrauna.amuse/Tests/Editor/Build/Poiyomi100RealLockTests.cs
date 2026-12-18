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
    /// The gated real lock round trip for the two Poiyomi 10.0.29 rows
    /// (2026-12-18 Poiyomi 10.0 lock review, docs/decisions.md
    /// "Attestation"). Each case locks a real 10.0 material with the
    /// installed Thry lock, rebuilds an unlocked clone through the
    /// production restore, and compares the clone with the values the
    /// locked material renders. The case pins that the production
    /// attestation admits the 10.0.29 rows, and drives the restore
    /// directly, as the swap-in does after its own gate. A third case
    /// pins the refusal of the P10-LK-020 pair.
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
            var material = new Material(original)
            {
                name = twoPass ? "RealLock100TwoPass" : "RealLock100Main",
            };
            material.SetOverrideTag(RenamedProperty + "Animated", "2");
            material.SetColor(RenamedProperty, RenamedValue);
            material.SetFloat(LightVolumesProperty, 0f);
            material.SetTextureScale(MainTextureProperty, MainTextureScale);
            material.SetTextureOffset(MainTextureProperty, MainTextureOffset);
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

                Assert.That(
                    LockedMaterialIdentity.OriginalShaderAttested(material),
                    Is.True,
                    "the 10.0.29 rows admit locked originals");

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
                Assert.That(
                    aligned.Source.States[RenamedProperty],
                    Is.EqualTo(LockedPropertyState.Renamed),
                    "the animated tag 2 must rename the base color");

                clone = UnityEngine.Object.Instantiate(material);
                clone.name = material.name;
                var restored = TransientUnlockAvailability
                    .CreateProductionRestore()(clone, material);
                Assert.That(
                    restored.Outcome,
                    Is.EqualTo(TransientUnlockRestoreOutcome.Succeeded),
                    "the production restore refused the clone: "
                    + restored.Detail);
                Assert.That(clone.shader, Is.EqualTo(original));

                AssertReproduces(before, material, clone, aligned.Source);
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

        // P10-LK-020, the A6.1 case on 10.0.29. With rim lighting on and
        // the out-of-range style 9, Thry's FixKeywords clears the whole
        // rim style set before the lock. The lock compiles the no-keyword
        // branch and removes the `_RIMSTYLE_POIYOMI` blocks, while an
        // unlocked clone with no keyword of that set draws
        // `_RIMSTYLE_POIYOMI` (INV1). On 2026-12-18 the reproduction
        // accepted this pair and the renders differed by up to 23/255
        // on 5710 of 16384 pixels. The keyword-set check of the 10.0
        // generation must refuse it.
        [Test]
        [Timeout(RoundTripTimeoutMs)]
        public void RealThryLockOfATenZeroMaterialWithAnEmptyRimSetRefuses()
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
            var original = LoadTenZeroShader(false);
            var originalText = File.ReadAllText(AssetDatabase.GetAssetPath(original));

            Assert.That(
                AssetDatabase.IsValidFolder(FixtureFolder), Is.False,
                "the fixture folder already exists");
            RealVendorLockTestSupport.EnsureFolder("Assets", FixtureFolderName);
            var material = new Material(original) { name = "RealLock100EmptyRimSet" };
            material.SetFloat(LightVolumesProperty, 0f);
            material.SetFloat(RimToggleProperty, 1f);
            material.EnableKeyword(RimToggleKeyword);
            material.SetFloat(RimStyleProperty, 9f);
            foreach (var keyword in RimStyleSet)
            {
                material.DisableKeyword(keyword);
            }

            AssetDatabase.CreateAsset(
                material, FixtureFolder + "/" + material.name + ".mat");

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
                Assert.That(
                    material.shaderKeywords, Does.Contain(RimToggleKeyword),
                    "fixture precondition: rim lighting stays on");
                Assert.That(
                    material.shaderKeywords.Intersect(RimStyleSet), Is.Empty,
                    "fixture precondition: the lock left the rim style set empty");
                Assert.That(
                    LockedMaterialIdentity.OriginalShaderAttested(material),
                    Is.True,
                    "the 10.0.29 rows admit locked originals, so the"
                    + " reproduction alone must refuse the pair");

                LockedSourceAlignmentMemo.Clear();
                var properties = LockedSourceAlignmentMemo.PropertiesOf(
                    original, originalText);
                var aligned = LockedSourceAlignmentMemo.GetOrAlign(
                    material.shader, original, properties);
                Assert.That(aligned.Succeeded, Is.True, aligned.RefusalDetail);
                Assert.That(
                    aligned.Source.Generation,
                    Is.EqualTo(PoiyomiShaderGeneration.V100));
                Assert.That(
                    aligned.Source.Blocks,
                    Has.Some.Matches<LockedBlockRecord>(block =>
                        block.Kind == LockedBlockKind.Ifdef &&
                        block.Outcome == LockedBlockOutcome.Removed &&
                        block.ConditionOrKeyword == RimStyleSet[0]),
                    "fixture precondition: the lock removed the first rim style blocks");

                clone = UnityEngine.Object.Instantiate(material);
                clone.name = material.name;
                var restored = TransientUnlockAvailability
                    .CreateProductionRestore()(clone, material);
                Assert.That(
                    restored.Outcome,
                    Is.EqualTo(TransientUnlockRestoreOutcome.Failed),
                    "the reproduction must refuse the empty rim style set");
                Assert.That(restored.Detail, Is.EqualTo(KeywordSetEmptyDetail));
            }
            finally
            {
                if (clone != null)
                {
                    UnityEngine.Object.DestroyImmediate(clone);
                }

                LockedSourceAlignmentMemo.Clear();
                AssetDatabase.DeleteAsset(FixtureFolder);
                DeleteCacheEntry(generatedPath);
            }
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
                    + " pinned row GUID. Install Poiyomi 10.0.29 to run"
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
            var renamed = after[RenamedProperty].Vector;
            Assert.That(
                Vector4.Distance(renamed, (Vector4)RenamedValue),
                Is.LessThan(1e-6f),
                "the renamed base color must come back");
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
