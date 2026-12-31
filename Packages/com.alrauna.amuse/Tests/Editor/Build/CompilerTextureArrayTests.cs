using System.Linq;
using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerTextureArrayTests : SurfaceFixture
    {
        [TestCase(true,2048)]
        [TestCase(false,2048)]
        [TestCase(true,1)]
        [TestCase(false,1)]
        public void CompatibleAuxiliaryMasksCanUseOneLookupWithoutChangingFallback(bool poi,int textureBudget)
        {
            using var assets = new OverrideTemporaryDirectoryScope(null);
            SettingsGroup(poi);
            string mask = poi ? "_EmissionMask" : "_EmissionBlendMask";
            var main = originals[0].mainTexture;
            for (int i = 0; i < 2; i++)
            {
                var m = originals[i];
                m.SetFloat(poi ? "_EnableEmission" : "_UseEmission",1);
                m.SetColor("_EmissionColor",Color.white);
                if (poi) m.EnableKeyword("_EMISSION");
                m.SetTexture(mask,Image("maskArray" + i,128,128,true));
            }
            Object.DestroyImmediate(settings);
            var compiler = root.AddComponent<AmuseAvatarCompiler>();
            JsonUtility.FromJsonOverwrite("{\"_priority\":2,\"_extraMeshKiB\":256,\"_extraTextureKiB\":" + textureBudget + ",\"_extraShaderReads\":16,\"_useSlotTarget\":true,\"_maximumSlots\":1}", compiler);
            Build();
            Assert.That(renderer.sharedMaterials.Length, Is.EqualTo(1));
            var output = renderer.sharedMaterial;
            Assert.That(output.mainTexture, Is.SameAs(main));
            var array = output.GetTexturePropertyNameIDs().Select(id => output.GetTexture(id)).OfType<Texture2DArray>().Single();
            Assert.That(array.depth, Is.EqualTo(2));
            const string file = "Assets/AmuseTests_SurfaceMerge/Slices.asset";
            var saved = Object.Instantiate(array);
            AssetDatabase.CreateAsset(saved,file);
            AssetDatabase.SaveAssetIfDirty(saved);
            Resources.UnloadAsset(saved);
            array = AssetDatabase.LoadAssetAtPath<Texture2DArray>(file);
            Assert.That(array, Is.Not.Null);
            Assert.That(array.GetPixelData<byte>(0,0).ToArray(), Is.Not.EqualTo(array.GetPixelData<byte>(0,1).ToArray()));
            for (int i = 0; i < 2; i++)
            {
                var source = (Texture2D)originals[i].GetTexture(mask);
                for (int level = 0; level < source.mipmapCount; level++)
                    Assert.That(array.GetPixelData<byte>(level,i).ToArray(),Is.EqualTo(source.GetPixelData<byte>(level).ToArray()));
            }
        }
        [Test]
        public void ASharedStreamingFlagDoesNotMeanIndependentMipDemand()
        {
            var a = scope.Track(new Texture2D(16,16,TextureFormat.RGBA32,true));
            var b = scope.Track(new Texture2D(16,16,TextureFormat.RGBA32,true));
            void Stream(Texture2D t, int priority)
            {
                using var so = new SerializedObject(t);
                so.FindProperty("m_StreamingMipmaps").boolValue = true;
                so.FindProperty("m_StreamingMipmapsPriority").intValue = priority;
                so.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(t.streamingMipmaps, Is.True);
            }
            Assert.That(CompilerTextureArray.Impact(new[]{a,b},true),Is.EqualTo(StreamingImpact.Preserved));
            Stream(a,0);
            Assert.That(CompilerTextureArray.Impact(new[]{a,b},false),Is.EqualTo(StreamingImpact.Unknown));
            Stream(b,0);
            Assert.That(CompilerTextureArray.Impact(new[]{a,b},true),Is.EqualTo(StreamingImpact.Lost));
            Assert.That(CompilerTextureArray.Impact(new[]{a,b},false),Is.EqualTo(StreamingImpact.Coupled));
            Stream(b,2);
            Assert.That(CompilerTextureArray.Impact(new[]{a,b},false),Is.EqualTo(StreamingImpact.Unknown));
        }

        [Test]
        public void SamplerMismatchCannotBecomeOneArray()
        {
            var a = Image("maskA",32,32,true);
            var b = Image("maskB",32,32,true);
            b.filterMode = FilterMode.Point;
            Assert.That(CompilerTextureArray.Build(new[] { a,b }),Is.Null);
        }

    }
}
