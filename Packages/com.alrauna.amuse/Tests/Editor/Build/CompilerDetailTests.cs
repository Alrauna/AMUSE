using Alrauna.Amuse.Editor.Build;
using Alrauna.Amuse.Editor.Core.Merge;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerDetailTests : SurfaceFixture
    {
        [Test]
        public void LosingStreamingRequiresDisclosureEvenWhenTheFullChainShrinks()
        {
            Pair(false);
            var full = scope.Track(new Texture2D(512,512,TextureFormat.RGBA32,true));
            using var so = new SerializedObject(full);
            so.FindProperty("m_StreamingMipmaps").boolValue = true;
            so.ApplyModifiedPropertiesWithoutUndo();
            originals[0].mainTexture = full;
            var before = CompilerInventory.Capture(root);
            var smaller = scope.Track(new Texture2D(256,256,TextureFormat.RGBA32,true));
            originals[0].mainTexture = smaller;
            var delta = CompilerInventory.Difference(before, CompilerInventory.Capture(root));
            Assert.That(delta[Metric.Textures], Is.Negative);
            Assert.That(delta[Metric.Exposure], Is.EqualTo(349524));
            Assert.That(delta.Known & CompilerCost.Bit(Metric.Exposure), Is.Zero, "No stable origin.");
        }
        [TestCase(1)]
        [TestCase(2)]
        public void ReviewUsesTheRealCustomMipSuffixAndChecksEveryAlphaLevel(int drop)
        {
            var source = scope.Track(new Texture2D(512,512,TextureFormat.RGBA32,true));
            for (int mip = 0; mip < source.mipmapCount; mip++)
            {
                var data = source.GetPixelData<Color32>(mip);
                for (int p = 0; p < data.Length; p++) data[p] = new Color32((byte)(p%255),(byte)(mip*11),110,255);
            }
            source.Apply(false);
            var reduced = CompilerDetail.Reduce(source,drop);
            Assert.That(reduced, Is.Not.Null);
            scope.Track(reduced);
            Assert.That(reduced.width, Is.EqualTo(512 >> drop));
            for (int m = 0; m < reduced.mipmapCount; m++)
                Assert.That(reduced.GetPixelData<byte>(m).ToArray(),Is.EqualTo(source.GetPixelData<byte>(m+drop).ToArray()));
            source.SetPixel(0,0,Color.clear,source.mipmapCount - 1);
            source.Apply(false);
            Assert.That(CompilerDetail.Reduce(source,drop), Is.Null);
        }

        [Test]
        public void ApprovalScopeIncludesContentAndConsumerNotJustTextureName()
        {
            var texture = Image("color");
            string Key(string role) => CompilerDetail.Scope("test",role,new[]{texture});
            var key = Key("first");
            Assert.That(key, Is.Not.Null);
            Assert.That(Key("second"), Is.Not.EqualTo(key));
            texture.filterMode = FilterMode.Point;
            Assert.That(Key("first"), Is.Not.EqualTo(key));
        }

    }
}
