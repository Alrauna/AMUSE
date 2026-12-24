using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Semantics;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Alrauna.Amuse.Tests.Editor.Build;
using Alrauna.Amuse.Tests.Editor.Shared;

namespace Alrauna.Amuse.Tests.Editor.Semantics
{
    /// <summary>
    /// Direct coverage of the five shader-independent Unity texture facts that
    /// both the Poiyomi and lilToon frontends consume. Each fact is a refusal
    /// predicate: unprovable import state must fail, never pass.
    /// </summary>
    // Falsifier header, dated 2026-11-10. The form-crossing guard and
    // the pathless refusal of this class stay synthetic. No producer
    // delivers those states. Two oracle tests, the replacement-form
    // identity and the copy color interpretation, inject an admitted
    // version and restore the production state in their scope guards,
    // because their real-output proofs run gated in
    // RealLacPassGroundCheckTests. The remaining admitted-copy tests
    // read the installed producer version through production admission
    // and skip by name when the package is absent. The SetUp reset
    // restores the production state before every test.
    public sealed class UnityTextureEvidenceTests
    {
        private const string TempFolder = "Assets/AmuseTests_TexEvidence";
        private const string TestContainerPath = "Assets/AmuseTests_PersistedIdentity.asset";

        private ScriptableObject _container;
        private ObjectRegistryGuard registryGuard;

        [SetUp]
        public void SetUp()
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", "AmuseTests_TexEvidence");
            }

            _container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(_container, TestContainerPath);

            // The reset restores the production provider and the
            // production admitted set. The class injects no provider,
            // so the admitted-copy tests read the installed producer
            // version, and nothing leaks between tests.
            ReplacementTextureAttestation.Versions.ResetForTests();
            registryGuard = new ObjectRegistryGuard();
        }

        [TearDown]
        public void TearDown()
        {
            ReplacementTextureAttestation.Versions.ResetForTests();
            registryGuard.Dispose();
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(TestContainerPath) != null)
            {
                AssetDatabase.DeleteAsset(TestContainerPath);
            }

            if (AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.DeleteAsset(TempFolder);
            }
        }

        private static Texture2D Import(
            string name,
            bool sourceHasAlpha,
            Action<TextureImporter> configure = null)
        {
            var pixels = new Color32[16];
            for (var i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(128, 64, 32, 200);
            }

            return TestTextureImport.WritePng(
                TempFolder + "/" + name + ".png",
                4,
                4,
                pixels,
                importer =>
                {
                    importer.mipmapEnabled = false;
                    configure?.Invoke(importer);
                },
                alpha: sourceHasAlpha);
        }

        private static Material ImportFixtureMaterialAsset(string marker)
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder(
                    "Assets", Path.GetFileName(TempFolder));
            }
            var material = new Material(
                Shader.Find("Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest"));
            AssetDatabase.CreateAsset(
                material, $"{TempFolder}/{marker}.mat");
            return material;
        }

        // --- TryGetSourceId ---

        [Test]
        public void TryGetSourceId_ImportedTexture_ReturnsUnityAssetIdentity()
        {
            var texture = Import("identity", sourceHasAlpha: true);

            Assert.That(
                UnityTextureEvidence.TryGetSourceId(texture, out var sourceId),
                Is.True);

            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                texture, out var guid, out long localId);
            Assert.That(
                sourceId,
                Is.EqualTo(new TextureSourceId(
                    "unity-asset:" + guid.ToLowerInvariant() + ":" + localId)));
        }

        [Test]
        public void TryGetSourceId_SceneOnlyTexture_IsRefused()
        {
            var texture = new Texture2D(2, 2);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(texture, out _),
                    Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void AssetBackedTextureNeverCarriesTheReplacementForm()
        {
            // --- Falsifier 7, first half: the shipped forms never cross. ---
            var texture = Import("forms", sourceHasAlpha: true);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(texture, out var id),
                    Is.True);
                Assert.That(
                    id.Value.StartsWith("unity-asset:", StringComparison.Ordinal),
                    Is.True);
            }
            finally
            {
                // Existing fixture teardown handles the imported asset.
            }
        }

        [Test]
        public void AdmittedCopyCarriesTheReplacementFormThroughTryGetSourceId()
        {
            // Oracle test, reclassified on 2026-11-10. The real-output
            // identity proof runs gated in
            // RealLacPassGroundCheckTests. This test pins the mint
            // logic on a controlled pair with an injected admitted
            // version, so it runs in every environment without the
            // vendor.
            var registryGuard = new ObjectRegistryGuard();
            var previousVersion =
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull;
            var source = Import("replacement-source", sourceHasAlpha: true);
            var copy = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            copy.name = source.name + "_compressed";
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, copy);
                ReplacementTextureAttestation.Versions.SetAdmittedVersionsForTests("0.9.0");
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                    _ => "0.9.0";
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(copy, out var id),
                    Is.True);
                Assert.That(
                    id.Value.StartsWith(
                        "unity-replacement:", StringComparison.Ordinal),
                    Is.True);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
                ReplacementTextureAttestation.Versions.ResetForTests();
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                    previousVersion;
                registryGuard.Dispose();
            }
        }

        [Test]
        public void AdmittedAtlasWithCorroboratedOrigin_MintsTheAtlasIdentity()
        {
            var registryGuard = new ObjectRegistryGuard();
            var source = ImportFixtureMaterialAsset("atlas-origin");
            var clone = new Material(source.shader)
            {
                name = source.name + " build copy",
            };
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                ObjectRegistry.RegisterReplacedObject(source, clone);

                var resolved = UnityTextureEvidence.TryGetSourceId(
                    atlas, out var id, originMaterial: clone);

                Assert.That(resolved, Is.True);
                Assert.That(
                    id.Value,
                    Is.EqualTo(
                        "unity-aao-atlas:" + atlas.GetInstanceID().ToString(
                            System.Globalization.CultureInfo.InvariantCulture)),
                    "an admitted atlas mints the per-build atlas identity");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(clone);
                registryGuard.Dispose();
            }
        }

        [Test]
        public void AdmittedAtlasWithoutOriginMaterial_IsRefused()
        {
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(
                        atlas, out _, originMaterial: null),
                    Is.False,
                    "the shape alone never mints an identity");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void AdmittedAtlasWithUnregisteredOrigin_IsRefused()
        {
            var clone = new Material(
                Shader.Find("Hidden/Alrauna/AmuseTests/LilToonCutoutConversionTest"));
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetSourceId(
                        atlas, out _, originMaterial: clone),
                    Is.False,
                    "an unregistered slot material corroborates nothing");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
                UnityEngine.Object.DestroyImmediate(clone);
            }
        }

        [Test]
        public void TryGetSourceId_Null_IsRefused()
        {
            Assert.That(UnityTextureEvidence.TryGetSourceId(null, out _), Is.False);
        }

        [Test]
        public void TryGetSourceId_UncharacterizedSubAsset_IsRefused()
        {
            var containerPath = TempFolder + "/SubAssetContainer.asset";
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, containerPath);

            var uncharacterized = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            uncharacterized.name = "UncharacterizedSubTexture";
            AssetDatabase.AddObjectToAsset(uncharacterized, containerPath);
            AssetDatabase.SaveAssets();

            Assert.That(AssetDatabase.IsSubAsset(uncharacterized), Is.True);
            Assert.That(
                UnityTextureEvidence.TryGetSourceId(uncharacterized, out _),
                Is.False);
        }

        [Test]
        public void TryGetSourceId_CharacterizedSubAsset_Succeeds()
        {
            var containerPath = TempFolder + "/SubAssetContainer2.asset";
            var container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(container, containerPath);

            var characterized = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            characterized.name = "MainTex (AAO UV Packed)";
            AssetDatabase.AddObjectToAsset(characterized, containerPath);
            AssetDatabase.SaveAssets();

            Assert.That(AssetDatabase.IsSubAsset(characterized), Is.True);
            Assert.That(
                UnityTextureEvidence.TryGetSourceId(characterized, out var sourceId),
                Is.True);
            Assert.That(sourceId.Value, Does.StartWith("unity-asset:"));
        }

        [Test]
        public void PersistedCompressedCopyResolvesOrdinaryAssetIdentityForm()
        {
            // The persisted-copy route reads the installed producer
            // version. No provider injection remains.
            RealLacPass.SkipWhenComponentAbsent(
                "the persisted-copy route reads the installed"
                + " producer version.");
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            copy.name = "MainTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, TestContainerPath);
            AssetDatabase.SaveAssets();

            var resolved = UnityTextureEvidence.TryGetSourceId(copy, out var sourceId);

            Assert.That(resolved, Is.True);
            Assert.That(sourceId.Value, Does.StartWith("unity-asset:"));
            Assert.That(sourceId.Value.Contains("unity-replacement"), Is.False);
        }

        [Test]
        public void TryGetSourceId_VrcFuryBuildContainerSubAsset_Succeeds()
        {
            // The play-mode build path of the VRCFury host clones every
            // avatar texture into one persisted binary container before any
            // NDMF plugin runs. The clones keep their original names, so a
            // name marker cannot characterize them. The characterization
            // pins the container object instead: its full type name and its
            // object name, exactly as VRCFury writes them.
            var containerPath = TempFolder + "/VRCFury Other.asset";
            var container = ScriptableObject.CreateInstance<VF.Utils.BinaryContainer>();
            AssetDatabase.CreateAsset(container, containerPath);

            var mask = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            mask.name = "SomeAvatar_Mask_1";
            AssetDatabase.AddObjectToAsset(mask, containerPath);
            AssetDatabase.SaveAssets();

            Assert.That(AssetDatabase.IsSubAsset(mask), Is.True);
            Assert.That(
                UnityTextureEvidence.TryGetSourceId(mask, out var sourceId),
                Is.True);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                mask, out var guid, out long localId);
            Assert.That(
                sourceId,
                Is.EqualTo(new TextureSourceId(
                    "unity-asset:" + guid.ToLowerInvariant() + ":" + localId)));
        }

        [Test]
        public void TryGetColorInterpretation_VrcFurySubAsset_ReadsGraphicsFormat()
        {
            var containerPath = TempFolder + "/VrcFuryColorContainer.asset";
            var container = ScriptableObject.CreateInstance<VF.Utils.BinaryContainer>();
            container.name = "VRCFury Other";
            AssetDatabase.CreateAsset(container, containerPath);
            container.name = "VRCFury Other";

            var mask = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            mask.name = "SomeAvatar_Mask_2";
            AssetDatabase.AddObjectToAsset(mask, containerPath);
            AssetDatabase.SaveAssets();

            Assert.That(
                UnityTextureEvidence.TryGetColorInterpretation(
                    mask, out var interpretation),
                Is.True);
            Assert.That(
                interpretation,
                Is.EqualTo(TextureColorInterpretation.Srgb));
        }

        // --- TryGetSampling ---

        [Test]
        public void TryGetSampling_DefaultImport_IsBilinearRepeat()
        {
            // The default import carries aniso level 1. Capture records
            // the authored facts: no anisotropic footprint yet, but
            // eligibility for forced anisotropy. The quality mode plays
            // no part in the captured answer.
            var texture = Import("sampler", sourceHasAlpha: true);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = UnityEngine.TextureWrapMode.Repeat;

            Assert.That(
                UnityTextureEvidence.TryGetSampling(texture, out var sampling),
                Is.True);
            Assert.That(
                sampling,
                Is.EqualTo(new TextureSampling(
                    TextureFilterMode.Bilinear,
                    Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode.Repeat)));
            Assert.That(sampling.Aniso, Is.EqualTo(TextureAnisoMode.None));
            Assert.That(sampling.ForceAnisotropyEligible, Is.True);
        }

        /// <summary>
        /// The blanket mipmap refusal is gone: AlphaResolution now classifies every
        /// level of the captured chain, so "some level, bilinear within it" is
        /// exactly the model the conjunction covers. Unity's Bilinear filters within
        /// the selected level and selects a level without blending.
        /// </summary>
        [Test]
        public void TryGetSampling_MipmappedTexture_IsAdmitted()
        {
            var texture = Import(
                "mipped",
                sourceHasAlpha: true,
                importer => importer.mipmapEnabled = true);
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = UnityEngine.TextureWrapMode.Repeat;

            Assert.That(texture.mipmapCount, Is.GreaterThan(1));
            Assert.That(
                UnityTextureEvidence.TryGetSampling(texture, out var sampling), Is.True);
            Assert.That(
                sampling,
                Is.EqualTo(new TextureSampling(
                    TextureFilterMode.Bilinear,
                    Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode.Repeat)));
        }

        /// <summary>
        /// A7 widening. A nonzero mip bias only shifts which chain level the
        /// hardware selects, and the resolution classifies every level, so the
        /// bias changes which proofs run, never whether the conjunction holds.
        /// </summary>
        [Test]
        public void TryGetSampling_MipmappedWithBias_IsAdmitted()
        {
            var negative = Import(
                "mipped_biased_negative", sourceHasAlpha: true,
                importer => importer.mipmapEnabled = true);
            negative.mipMapBias = -1f;
            Assert.That(
                UnityTextureEvidence.TryGetSampling(negative, out var first),
                Is.True);
            Assert.That(
                first,
                Is.EqualTo(new TextureSampling(
                    TextureFilterMode.Bilinear,
                    Alrauna.Amuse.Editor.Core.Evidence.TextureWrapMode.Repeat)));

            var positive = Import(
                "mipped_biased_positive", sourceHasAlpha: true,
                importer => importer.mipmapEnabled = true);
            positive.mipMapBias = 2f;
            Assert.That(
                UnityTextureEvidence.TryGetSampling(positive, out _), Is.True);
        }

        /// <summary>
        /// A7 widening. Trilinear interpolates the two adjacent levels the
        /// hardware selects; within a level its footprint is the bilinear one,
        /// and a monotone blend of two proven samples stays proven.
        /// </summary>
        [Test]
        public void TryGetSampling_TrilinearFilter_IsAdmitted()
        {
            var texture = Import("trilinear", sourceHasAlpha: true);
            texture.filterMode = FilterMode.Trilinear;

            Assert.That(
                UnityTextureEvidence.TryGetSampling(texture, out var sampling),
                Is.True);
            Assert.That(
                sampling.Filter, Is.EqualTo(TextureFilterMode.Trilinear));
        }

        /// <summary>
        /// A7 widening. Anisotropy averages an elongated footprint the
        /// classifier does not model, so it is admitted only where the proof
        /// no longer needs the footprint: the classifier's fully-opaque
        /// fast path answers every possible footprint at once. Admission here
        /// carries the state; the classifier refuses anisotropy on a level
        /// that is not fully opaque.
        /// </summary>
        [Test]
        public void TryGetSampling_Anisotropic_IsAdmitted()
        {
            var moderate = Import("aniso_moderate", sourceHasAlpha: true);
            moderate.anisoLevel = 2;
            Assert.That(
                UnityTextureEvidence.TryGetSampling(
                    moderate, out var sampling),
                Is.True);
            Assert.That(
                sampling.Aniso,
                Is.EqualTo(TextureAnisoMode.Anisotropic));
            Assert.That(sampling.Filter, Is.EqualTo(TextureFilterMode.Bilinear));
            Assert.That(sampling.ForceAnisotropyEligible, Is.True);

            var maximum = Import(
                "aniso_maximum", sourceHasAlpha: true,
                importer => importer.mipmapEnabled = true);
            maximum.anisoLevel = 16;
            Assert.That(
                UnityTextureEvidence.TryGetSampling(maximum, out var maxSampling),
                Is.True);
            Assert.That(
                maxSampling.Aniso,
                Is.EqualTo(TextureAnisoMode.Anisotropic));
            Assert.That(maxSampling.ForceAnisotropyEligible, Is.True);

            // Effective proof outcomes. An authored level above one owns
            // its anisotropic footprint, so both conservative policies
            // keep it, and the accepted policy drops even this footprint.
            Assert.That(
                AlphaSamplingPolicy.ConservativeDesktop.ForProof(sampling).Aniso,
                Is.EqualTo(TextureAnisoMode.Anisotropic));
            Assert.That(
                AlphaSamplingPolicy.ConservativeMobile.ForProof(sampling).Aniso,
                Is.EqualTo(TextureAnisoMode.Anisotropic));
            Assert.That(
                AlphaSamplingPolicy.AcceptedNonAnisotropic.ForProof(sampling).Aniso,
                Is.EqualTo(TextureAnisoMode.None));
        }

        // Finding 31. The probe of 2026-10-09 confirmed the hardware
        // behavior: Forced On samples a level 1 texture anisotropically.
        // Per Texture keeps level 1 off. The plan names a fourth quality
        // mode, Enable On Build, but this Unity version defines only
        // Disable, Enable, and ForceEnable. Enable On Build has no live
        // enum member, so its test is not writable. Build-time forcing
        // stays covered by the spec's editor versus player inference
        // note. Member mapping: Forced On is ForceEnable. Per Texture is
        // Enable.

        /// <summary>
        /// Authored level zero is forced off. Capture records no
        /// anisotropic footprint and no eligibility. Even the trusting
        /// desktop policy then keeps the level out of anisotropic
        /// proofs, while mobile conservatism still assumes the
        /// footprint for every texture.
        /// </summary>
        [Test]
        public void TryGetSampling_LevelZeroCapture_IsIneligible()
        {
            var texture = Import(
                "sampling_authored_level0", sourceHasAlpha: true);
            texture.anisoLevel = 0;

            Assert.That(
                UnityTextureEvidence.TryGetSampling(texture, out var sampling),
                Is.True);
            Assert.That(sampling.Aniso, Is.EqualTo(TextureAnisoMode.None));
            Assert.That(sampling.ForceAnisotropyEligible, Is.False);

            Assert.That(
                AlphaSamplingPolicy.ConservativeDesktop.ForProof(sampling).Aniso,
                Is.EqualTo(TextureAnisoMode.None));
            Assert.That(
                AlphaSamplingPolicy.ConservativeMobile.ForProof(sampling).Aniso,
                Is.EqualTo(TextureAnisoMode.Anisotropic));
        }

        // Authored-fact contract. Capture records authored import facts
        // only. The global quality mode must never change the captured
        // sampling of the same texture. Finding 31 above records the
        // hardware behavior that motivates this pin.
        [Test]
        public void TryGetSampling_LevelOneCapture_IsStableAcrossQualityModes()
        {
            var original = QualitySettings.anisotropicFiltering;
            try
            {
                var texture = Import("sampling_authored", sourceHasAlpha: true);
                texture.anisoLevel = 1;

                QualitySettings.anisotropicFiltering =
                    AnisotropicFiltering.Disable;
                Assert.That(
                    UnityTextureEvidence.TryGetSampling(texture, out var disabled),
                    Is.True);
                QualitySettings.anisotropicFiltering =
                    AnisotropicFiltering.Enable;
                Assert.That(
                    UnityTextureEvidence.TryGetSampling(texture, out var perTexture),
                    Is.True);
                QualitySettings.anisotropicFiltering =
                    AnisotropicFiltering.ForceEnable;
                Assert.That(
                    UnityTextureEvidence.TryGetSampling(texture, out var forced),
                    Is.True);

                Assert.That(forced, Is.EqualTo(disabled));
                Assert.That(forced, Is.EqualTo(perTexture));

                // The authored facts themselves: level one owns no
                // anisotropic footprint, but it is eligible for forced
                // anisotropy under every quality mode.
                Assert.That(forced.Aniso, Is.EqualTo(TextureAnisoMode.None));
                Assert.That(forced.ForceAnisotropyEligible, Is.True);

                // Effective proof outcomes, not field copies. The
                // desktop policy trusts the documented level-one
                // exception under every quality mode. The accepted
                // policy drops the footprint under every quality mode.
                Assert.That(
                    AlphaSamplingPolicy.ConservativeDesktop.ForProof(forced).Aniso,
                    Is.EqualTo(TextureAnisoMode.Anisotropic));
                Assert.That(
                    AlphaSamplingPolicy.AcceptedNonAnisotropic.ForProof(forced).Aniso,
                    Is.EqualTo(TextureAnisoMode.None));
            }
            finally
            {
                QualitySettings.anisotropicFiltering = original;
            }
        }

        [Test]
        public void TryGetSampling_MismatchedWrap_IsRefused()
        {
            var texture = Import("wrapmix", sourceHasAlpha: true);
            texture.wrapModeU = UnityEngine.TextureWrapMode.Clamp;
            texture.wrapModeV = UnityEngine.TextureWrapMode.Repeat;

            Assert.That(UnityTextureEvidence.TryGetSampling(texture, out _), Is.False);
        }

        [Test]
        public void TryGetSampling_Null_IsRefused()
        {
            Assert.That(UnityTextureEvidence.TryGetSampling(null, out _), Is.False);
        }

        [Test]
        public void TryGetSampling_Non2DTexture_ReturnsFalse()
        {
            var cubemap = new Cubemap(16, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(UnityTextureEvidence.TryGetSampling(cubemap, out _), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cubemap);
            }

            var texture3D = new Texture3D(16, 16, 16, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(UnityTextureEvidence.TryGetSampling(texture3D, out _), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture3D);
            }
        }

        // --- TryGetColorInterpretation ---

        [Test]
        public void TryGetColorInterpretation_SrgbImport_IsSrgb()
        {
            var texture = Import(
                "srgb",
                sourceHasAlpha: true,
                importer => importer.sRGBTexture = true);

            Assert.That(
                UnityTextureEvidence.TryGetColorInterpretation(texture, out var value),
                Is.True);
            Assert.That(value, Is.EqualTo(TextureColorInterpretation.Srgb));
        }

        [Test]
        public void TryGetColorInterpretation_LinearImport_IsLinear()
        {
            var texture = Import(
                "linear",
                sourceHasAlpha: true,
                importer => importer.sRGBTexture = false);

            Assert.That(
                UnityTextureEvidence.TryGetColorInterpretation(texture, out var value),
                Is.True);
            Assert.That(value, Is.EqualTo(TextureColorInterpretation.Linear));
        }

        [Test]
        public void TryGetColorInterpretation_NoImporter_IsRefused()
        {
            var texture = new Texture2D(2, 2);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetColorInterpretation(texture, out _),
                    Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Test]
        public void AdmittedCopyReadsColorInterpretationFromItsGraphicsFormat()
        {
            // Oracle test, reclassified on 2026-11-10. The real-output
            // color proof runs gated in RealLacPassGroundCheckTests.
            // This test pins the graphics-format route on a controlled
            // pair with an injected admitted version, so it runs in
            // every environment without the vendor. The copy keeps the
            // source's sRGB flag because LAC re-encodes with the
            // source color space.
            var registryGuard = new ObjectRegistryGuard();
            var previousVersion =
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull;
            try
            {
                ReplacementTextureAttestation.Versions.SetAdmittedVersionsForTests("0.9.0");
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                    _ => "0.9.0";
                var copy = MakeRegisteredAdmittedCopy("colorspace");
                try
                {
                    Assert.That(
                        UnityTextureEvidence.TryGetColorInterpretation(
                            copy, out var interpretation),
                        Is.True);
                    Assert.That(
                        interpretation,
                        Is.EqualTo(TextureColorInterpretation.Srgb));
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(copy);
                }
            }
            finally
            {
                ReplacementTextureAttestation.Versions.ResetForTests();
                ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                    previousVersion;
                registryGuard.Dispose();
            }
        }

        [Test]
        public void PersistedCompressedCopyColorInterpretation_ReadsTheGraphicsFormat()
        {
            // The persisted-copy route reads the installed producer
            // version. No provider injection remains.
            RealLacPass.SkipWhenComponentAbsent(
                "the persisted-copy route reads the installed"
                + " producer version.");
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true, true);
            copy.name = "MainTex_compressed";
            EditorUtility.CompressTexture(copy, TextureFormat.DXT5, TextureCompressionQuality.Normal);
            AssetDatabase.AddObjectToAsset(copy, TestContainerPath);
            AssetDatabase.SaveAssets();

            var proven = UnityTextureEvidence.TryGetColorInterpretation(
                copy, out var interpretation);

            Assert.That(proven, Is.True);
            Assert.That(interpretation, Is.EqualTo(TextureColorInterpretation.Linear));
        }

        // --- TryProveSampledAlphaIsOne ---

        [Test]
        public void TryProveSampledAlphaIsOne_SourceWithoutAlpha_IsProven()
        {
            var texture = Import(
                "noalpha",
                sourceHasAlpha: false,
                importer => importer.alphaSource = TextureImporterAlphaSource.None);

            Assert.That(UnityTextureEvidence.TryProveSampledAlphaIsOne(texture), Is.True);
        }

        [Test]
        public void TryProveSampledAlphaIsOne_SourceWithAlpha_IsNotProven()
        {
            var texture = Import(
                "hasalpha",
                sourceHasAlpha: true,
                importer => importer.alphaSource = TextureImporterAlphaSource.FromInput);

            Assert.That(UnityTextureEvidence.TryProveSampledAlphaIsOne(texture), Is.False);
        }

        [Test]
        public void TryProveSampledAlphaIsOne_NormalMapImport_IsNotProven()
        {
            var texture = Import(
                "noalpha_normalmap",
                sourceHasAlpha: false,
                configure: importer =>
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.flipGreenChannel = false;
                    importer.alphaSource = TextureImporterAlphaSource.None;
                });

            Assert.That(
                UnityTextureEvidence.TryProveSampledAlphaIsOne(texture),
                Is.False);
        }

        [Test]
        public void TryProveSampledAlphaIsOne_FlippedGreenNormalMapImport_IsNotProven()
        {
            var texture = Import(
                "noalpha_normalflip",
                sourceHasAlpha: false,
                configure: importer =>
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.flipGreenChannel = true;
                    importer.alphaSource = TextureImporterAlphaSource.None;
                });

            Assert.That(
                UnityTextureEvidence.TryProveSampledAlphaIsOne(texture),
                Is.False);
        }

        [Test]
        public void NoAlphaCopyProvesSampledAlphaExactlyOne()
        {
            // The version conjunct reads the installed producer
            // version. The synthetic copy stays, because the proof
            // needs exact format control. The real pass chooses the
            // output format itself.
            RealLacPass.SkipWhenComponentAbsent(
                "the identity route reads the installed producer"
                + " version.");
            var copy = MakeRegisteredAdmittedCopy("noalpha", TextureFormat.DXT1);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryProveSampledAlphaIsOne(copy), Is.True,
                    "a DXT1 copy carries no alpha channel, so the sampler " +
                    "answers exactly one");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void AdmittedDxt1AtlasProvesSampledAlphaExactlyOne()
        {
            var atlas = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            atlas.name = "MainTex (AAO UV Packed)";
            atlas.Apply(false, false);
            try
            {
                EditorUtility.CompressTexture(
                    atlas, TextureFormat.DXT1,
                    TextureCompressionQuality.Normal);
                Assert.That(
                    UnityTextureEvidence.TryProveSampledAlphaIsOne(atlas),
                    Is.True,
                    "a DXT1 atlas the route admits carries no alpha " +
                    "channel, so the sampler answers exactly one");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(atlas);
            }
        }

        [Test]
        public void AlphaBearingCopyStaysUnprovenForSampledAlphaOne()
        {
            // The version conjunct reads the installed producer
            // version. The synthetic copy stays, because the proof
            // needs exact format control. The real pass chooses the
            // output format itself.
            RealLacPass.SkipWhenComponentAbsent(
                "the identity route reads the installed producer"
                + " version.");
            var copy = MakeRegisteredAdmittedCopy("withalpha", TextureFormat.BC7);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryProveSampledAlphaIsOne(copy), Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(copy);
            }
        }

        [Test]
        public void UnadmittedPathlessTextureProvesNothing()
        {
            var bare = new Texture2D(4, 4, TextureFormat.DXT1, false);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryProveSampledAlphaIsOne(bare), Is.False);
                Assert.That(
                    UnityTextureEvidence.TryGetColorInterpretation(
                        bare, out _),
                    Is.False);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(bare);
            }
        }

        // --- IsCanonicalNormalMapImport ---

        [Test]
        public void IsCanonicalNormalMapImport_NormalMapWithoutFlip_IsCanonical()
        {
            var texture = Import(
                "normal",
                sourceHasAlpha: false,
                importer =>
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.flipGreenChannel = false;
                });

            Assert.That(UnityTextureEvidence.IsCanonicalNormalMapImport(texture), Is.True);
        }

        [Test]
        public void IsCanonicalNormalMapImport_FlippedGreen_IsNotCanonical()
        {
            var texture = Import(
                "normalflip",
                sourceHasAlpha: false,
                importer =>
                {
                    importer.textureType = TextureImporterType.NormalMap;
                    importer.flipGreenChannel = true;
                });

            Assert.That(UnityTextureEvidence.IsCanonicalNormalMapImport(texture), Is.False);
        }

        [Test]
        public void IsCanonicalNormalMapImport_DefaultTextureType_IsNotCanonical()
        {
            var texture = Import("notanormal", sourceHasAlpha: false);

            Assert.That(UnityTextureEvidence.IsCanonicalNormalMapImport(texture), Is.False);
        }

        private static Texture2D ImportSourceAsset(string name)
        {
            return Import(
                name, sourceHasAlpha: false,
                importer => importer.mipmapEnabled = true);
        }

        // --- TryGetAtlasSampler ---

        /// <summary>
        /// A native texture asset with the sampler state written on the
        /// object. The atlas sampler capture reads authored object state,
        /// so the asset isolates the method from import conversion.
        /// </summary>
        private static Texture2D ImportNativeSamplerAsset(
            string name,
            FilterMode filter,
            UnityEngine.TextureWrapMode wrapU,
            UnityEngine.TextureWrapMode wrapV,
            int anisoLevel,
            float mipBias)
        {
            var texture = new Texture2D(
                4, 4, TextureFormat.RGBA32, true)
            {
                filterMode = filter,
                wrapModeU = wrapU,
                wrapModeV = wrapV,
                anisoLevel = anisoLevel,
                mipMapBias = mipBias,
            };
            var path = TempFolder + "/" + name + ".asset";
            AssetDatabase.CreateAsset(texture, path);
            AssetDatabase.ImportAsset(
                path, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            Assert.That(
                loaded, Is.Not.Null,
                "fixture precondition: the sampler asset must load");
            return loaded;
        }

        [Test]
        public void TryGetAtlasSampler_CapturesAllFiveFacts()
        {
            var texture = ImportNativeSamplerAsset(
                "sampler facts", FilterMode.Trilinear,
                UnityEngine.TextureWrapMode.Clamp, UnityEngine.TextureWrapMode.Repeat, 4, 0.25f);

            var captured = UnityTextureEvidence.TryGetAtlasSampler(
                texture, out var facts);

            Assert.That(captured, Is.True);
            Assert.That(
                facts,
                Is.EqualTo(new AtlasSamplerFacts(
                    FilterMode.Trilinear,
                    UnityEngine.TextureWrapMode.Clamp,
                    UnityEngine.TextureWrapMode.Repeat,
                    4,
                    0.25f)));
        }

        [Test]
        public void TryGetAtlasSampler_EachFilterPasses(
            [Values] FilterMode filter)
        {
            var texture = ImportNativeSamplerAsset(
                "filter " + filter, filter,
                UnityEngine.TextureWrapMode.Repeat, UnityEngine.TextureWrapMode.Repeat, 1, 0f);

            var captured = UnityTextureEvidence.TryGetAtlasSampler(
                texture, out var facts);

            Assert.That(captured, Is.True);
            Assert.That(facts.Filter, Is.EqualTo(filter));
        }

        [Test]
        public void TryGetAtlasSampler_WrapPassesPerAxis(
            [Values(
                UnityEngine.TextureWrapMode.Clamp,
                UnityEngine.TextureWrapMode.Repeat)] UnityEngine.TextureWrapMode wrapU,
            [Values(
                UnityEngine.TextureWrapMode.Clamp,
                UnityEngine.TextureWrapMode.Repeat)] UnityEngine.TextureWrapMode wrapV)
        {
            var texture = ImportNativeSamplerAsset(
                "wrap " + wrapU + wrapV, FilterMode.Bilinear,
                wrapU, wrapV, 1, 0f);

            var captured = UnityTextureEvidence.TryGetAtlasSampler(
                texture, out var facts);

            Assert.That(captured, Is.True);
            Assert.That(facts.WrapU, Is.EqualTo(wrapU));
            Assert.That(facts.WrapV, Is.EqualTo(wrapV));
        }

        [Test]
        public void TryGetAtlasSampler_MirrorWrapFails(
            [Values(
                UnityEngine.TextureWrapMode.Mirror,
                UnityEngine.TextureWrapMode.MirrorOnce)] UnityEngine.TextureWrapMode mirror)
        {
            var texture = ImportNativeSamplerAsset(
                "mirror " + mirror, FilterMode.Bilinear,
                mirror, UnityEngine.TextureWrapMode.Repeat, 1, 0f);

            var captured = UnityTextureEvidence.TryGetAtlasSampler(
                texture, out _);

            Assert.That(captured, Is.False);
        }

        [Test]
        public void TryGetAtlasSampler_NonTex2DFails()
        {
            var volume = new Texture3D(
                4, 4, 4, TextureFormat.RGBA32, false);
            var renderTexture = new RenderTexture(
                4, 4, 0, RenderTextureFormat.ARGB32);
            try
            {
                Assert.That(
                    UnityTextureEvidence.TryGetAtlasSampler(
                        volume, out _),
                    Is.False,
                    "a 3D texture has no 2D route");
                Assert.That(
                    UnityTextureEvidence.TryGetAtlasSampler(
                        renderTexture, out _),
                    Is.False,
                    "a render texture is not a Texture2D");
                Assert.That(
                    UnityTextureEvidence.TryGetAtlasSampler(
                        null, out _),
                    Is.False,
                    "a missing texture cannot prove a sampler");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(volume);
                renderTexture.Release();
                UnityEngine.Object.DestroyImmediate(renderTexture);
            }
        }

        [Test]
        public void AtlasSamplerFacts_HoldValueEquality()
        {
            var facts = new AtlasSamplerFacts(
                FilterMode.Bilinear,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                2,
                0f);
            var same = new AtlasSamplerFacts(
                FilterMode.Bilinear,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                2,
                0f);
            var differentAniso = new AtlasSamplerFacts(
                FilterMode.Bilinear,
                UnityEngine.TextureWrapMode.Repeat,
                UnityEngine.TextureWrapMode.Repeat,
                4,
                0f);

            Assert.That(facts == same, Is.True);
            Assert.That(facts.Equals(same), Is.True);
            Assert.That(
                facts.GetHashCode(), Is.EqualTo(same.GetHashCode()));
            Assert.That(facts != differentAniso, Is.True);
            Assert.That(facts.Equals(differentAniso), Is.False);
        }

        private static Texture2D MakeRegisteredAdmittedCopy(
            string sourceName, TextureFormat format = TextureFormat.RGBA32)
        {
            var source = ImportSourceAsset(sourceName);
            // Always create uncompressed, then compress: CompressTexture expects an
            // uncompressed input, and a native-DXT1 construction skips SetPixels.
            var copy = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            copy.name = source.name + "_compressed";
            if (format != TextureFormat.RGBA32)
            {
                EditorUtility.CompressTexture(
                    copy, format, TextureCompressionQuality.Normal);
            }
            ObjectRegistry.RegisterReplacedObject(source, copy);
            return copy;
        }

        // --- shared-class boundary guard ---

        [Test]
        public void SharedClass_ExposesExactlySixSemanticFacts()
        {
            var methods = typeof(UnityTextureEvidence).GetMethods(
                BindingFlags.Static |
                BindingFlags.NonPublic |
                BindingFlags.Public |
                BindingFlags.DeclaredOnly);

            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var method in methods)
            {
                if (!method.IsPrivate)
                {
                    names.Add(method.Name);
                }
            }

            Assert.That(
                names,
                Is.EquivalentTo(new[]
                {
                    "TryGetSourceId",
                    "TryGetSampling",
                    "TryGetAtlasSampler",
                    "TryGetColorInterpretation",
                    "TryProveSampledAlphaIsOne",
                    "IsCanonicalNormalMapImport",
                    "TryProveColorValuesInUnitRange",
                }));
        }
    }
}

/// <summary>
/// Stand-in for the pinned vendor container type of the VRCFury play-mode
/// build path. It carries the same full type name as the vendor container
/// and no vendor code, in the same spirit as the stand-in test shaders.
/// </summary>
namespace VF.Utils
{
    internal sealed class BinaryContainer : ScriptableObject
    {
    }
}
