using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Tests.Editor.Build;

namespace Alrauna.Amuse.Tests.Editor.Semantics
{
    [TestFixture]
    // Falsifier header, dated 2026-11-10. The refusal tests of this
    // class stay synthetic. No producer delivers a loose texture, an
    // uncharacterized name, a foreign or derived container, an
    // unadmitted version, or an unregistered bake output. Those tests
    // keep the version seam and the per-test reset. The two
    // persisted-copy happy paths drop the version seam. They read the
    // installed producer version through production admission and
    // skip by name when the package is absent.
    public class GeneratedTextureAttestationTests
    {
        private const string TestContainerPath = "Assets/AmuseTests_AttestationContainer.asset";
        private const string ArbitraryContainerPath = "Assets/AmuseTests_ArbitraryContainer.asset";
        private ScriptableObject _container;
        private Texture2D _subTexture;

        [SetUp]
        public void SetUp()
        {
            _container = ScriptableObject.CreateInstance<nadena.dev.ndmf.runtime.SubAssetContainer>();
            AssetDatabase.CreateAsset(_container, TestContainerPath);

            _subTexture = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            _subTexture.name = "MainTex (AAO UV Packed)";
            AssetDatabase.AddObjectToAsset(_subTexture, TestContainerPath);
            AssetDatabase.SaveAssets();
        }

        [TearDown]
        public void TearDown()
        {
            ReplacementTextureAttestation.Versions.ResetForTests();
            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(TestContainerPath) != null)
            {
                AssetDatabase.DeleteAsset(TestContainerPath);
            }

            if (AssetDatabase.LoadAssetAtPath<ScriptableObject>(ArbitraryContainerPath) != null)
            {
                AssetDatabase.DeleteAsset(ArbitraryContainerPath);
            }
        }

        private static void InstallAdmittedCompressorVersion()
        {
            ReplacementTextureAttestation.Versions.ResetForTests();
            ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                _ => "0.9.0";
        }

        [Test]
        public void SubAssetInNdmfContainer_IsIdentifiedAsCharacterizedProducer()
        {
            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(_subTexture);

            Assert.That(isCharacterized, Is.True);
        }

        [Test]
        public void MonotoneSubAssetInNdmfContainer_IsIdentifiedAsCharacterizedProducer()
        {
            var monotoneTexture = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            monotoneTexture.name = "AAO Monotone Color";
            AssetDatabase.AddObjectToAsset(monotoneTexture, TestContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(monotoneTexture);

            Assert.That(isCharacterized, Is.True);
        }

        [Test]
        public void LooseInMemoryTexture_IsRefused()
        {
            var loose = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            loose.name = "MainTex (AAO UV Packed)";
            try
            {
                var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(loose);

                Assert.That(isCharacterized, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(loose);
            }
        }

        [Test]
        public void UncharacterizedNameInNdmfContainer_IsRefused()
        {
            var uncharacterized = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            uncharacterized.name = "RandomSubAsset";
            AssetDatabase.AddObjectToAsset(uncharacterized, TestContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(uncharacterized);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void SubAssetInArbitraryScriptableObjectContainer_IsRefused()
        {
            var arbitraryContainer = ScriptableObject.CreateInstance<ScriptableObject>();
            AssetDatabase.CreateAsset(arbitraryContainer, ArbitraryContainerPath);

            var textureInArbitrary = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            textureInArbitrary.name = "MainTex (AAO UV Packed)";
            AssetDatabase.AddObjectToAsset(textureInArbitrary, ArbitraryContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(textureInArbitrary);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void SubAssetInForeignSubAssetContainer_IsRefused()
        {
            var foreignContainer = ScriptableObject.CreateInstance<ForeignNamespace.SubAssetContainer>();
            AssetDatabase.CreateAsset(foreignContainer, ArbitraryContainerPath);

            var textureInForeign = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            textureInForeign.name = "MainTex (AAO UV Packed)";
            AssetDatabase.AddObjectToAsset(textureInForeign, ArbitraryContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(textureInForeign);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void SubAssetInDerivedSubAssetContainer_IsRefused()
        {
            var derivedContainer = ScriptableObject.CreateInstance<ForeignNamespace.DerivedSubAssetContainer>();
            AssetDatabase.CreateAsset(derivedContainer, ArbitraryContainerPath);

            var textureInDerived = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            textureInDerived.name = "MainTex (AAO UV Packed)";
            AssetDatabase.AddObjectToAsset(textureInDerived, ArbitraryContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(textureInDerived);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void CharacterizedSubAsset_ResolvesSourceIdentityAndColorInterpretation()
        {
            Assert.That(
                UnityTextureEvidence.TryGetSourceId(_subTexture, out var sourceId),
                Is.True);
            Assert.That(sourceId.Value, Does.StartWith("unity-asset:"));

            Assert.That(
                UnityTextureEvidence.TryGetColorInterpretation(_subTexture, out var colorInterp),
                Is.True);
            Assert.That(colorInterp, Is.EqualTo(TextureColorInterpretation.Srgb));
        }

        [Test]
        public void PersistedCopyWithUnadmittedProducerVersion_IsRefused()
        {
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            copy.name = "MainTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, TestContainerPath);
            AssetDatabase.SaveAssets();
            ReplacementTextureAttestation.Versions.ResetForTests();
            ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull =
                _ => "0.9.0";
            ReplacementTextureAttestation.Versions.SetAdmittedVersionsForTests();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(copy);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void PersistedCopyWithUninstalledProducer_IsRefused()
        {
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            copy.name = "MainTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, TestContainerPath);
            AssetDatabase.SaveAssets();
            ReplacementTextureAttestation.Versions.ResetForTests();
            ReplacementTextureAttestation.Versions.ReadInstalledPackageVersionOrNull = _ => null;

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(copy);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void PersistedCompressedCopyInNdmfContainer_IsIdentifiedAsCharacterizedProducer()
        {
            // The version conjunct reads the installed producer
            // version. No provider injection remains.
            RealLacPass.SkipWhenComponentAbsent(
                "the persisted-copy route reads the installed"
                + " producer version.");
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            copy.name = "MainTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, TestContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(copy);

            Assert.That(isCharacterized, Is.True);
        }

        [Test]
        public void PersistedBakedCopyInNdmfContainer_IsIdentifiedAsCharacterizedProducer()
        {
            // The version conjunct reads the installed producer
            // version. No provider injection remains.
            RealLacPass.SkipWhenComponentAbsent(
                "the persisted-copy route reads the installed"
                + " producer version.");
            var baked = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            baked.name = "MainTex_baked";
            AssetDatabase.AddObjectToAsset(baked, TestContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(baked);

            Assert.That(isCharacterized, Is.True);
        }

        [Test]
        public void PersistedCompressedCopyInDerivedContainer_IsRefused()
        {
            InstallAdmittedCompressorVersion();
            var derived = ScriptableObject.CreateInstance<ForeignNamespace.DerivedSubAssetContainer>();
            AssetDatabase.CreateAsset(derived, ArbitraryContainerPath);
            var copy = new Texture2D(8, 8, TextureFormat.RGBA32, true);
            copy.name = "MainTex_compressed";
            AssetDatabase.AddObjectToAsset(copy, ArbitraryContainerPath);
            AssetDatabase.SaveAssets();

            var isCharacterized = GeneratedTextureAttestation.TryIdentifyProducer(copy);

            Assert.That(isCharacterized, Is.False);
        }

        [Test]
        public void InBuildBakedOutputWithoutRegistration_StaysRefused()
        {
            InstallAdmittedCompressorVersion();
            var baked = new Texture2D(8, 8, TextureFormat.RGBA32, false);
            baked.name = "MainTex_baked";

            var isReplacement = ReplacementTextureAttestation.TryIdentifyReplacement(
                baked, out var source);

            Assert.That(isReplacement, Is.False);
            Assert.That(source, Is.Null);
        }

        [Test]
        public void LooseAtlasWithPinnedMarkers_TakesTheGeneratedRoute()
        {
            var loose = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            loose.name = "MainTex (AAO UV Packed)";
            try
            {
                var routed = GeneratedTextureAttestation.TryIdentifyRouteTexture(loose);

                Assert.That(routed, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(loose);
            }
        }
    }
}

namespace Alrauna.Amuse.Tests.Editor.Semantics.ForeignNamespace
{
    public class SubAssetContainer : ScriptableObject
    {
    }

    public class DerivedSubAssetContainer : nadena.dev.ndmf.runtime.SubAssetContainer
    {
    }
}
