using System.Collections.Generic;
using Alrauna.Amuse.Editor.Host;
using NUnit.Framework;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Host
{
    public sealed class AvatarFootprintTests
    {
        private readonly List<Object> _created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var created in _created)
            {
                if (created != null)
                {
                    Object.DestroyImmediate(created);
                }
            }

            _created.Clear();
        }

        /// <summary>
        /// --- Falsifier 1: a capture that counts a texture once per
        /// slot, skips empty slots, or reads only the base level. One
        /// 4 by 4 RGBA32 texture with its full mip chain is 64 + 16 + 4
        /// bytes, and three slots share it. ---
        /// </summary>
        [Test]
        public void CountsEverySlotAndEachTextureOnce()
        {
            var root = NewMeshRoot();

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
        }

        /// <summary>
        /// --- Falsifier 2: a capture that reads every renderer type.
        /// A particle renderer with its own 8 by 8 texture must add no
        /// slot and no byte. ---
        /// </summary>
        [Test]
        public void IgnoresRenderersThatAmuseNeverChanges()
        {
            var root = NewMeshRoot();
            var particleTexture = Track(
                new Texture2D(8, 8, TextureFormat.RGBA32, true));
            var particleMaterial = Track(
                new Material(Shader.Find("Unlit/Texture")));
            particleMaterial.mainTexture = particleTexture;
            var particles = new GameObject("Particles");
            particles.transform.SetParent(root.transform, false);
            particles.AddComponent<ParticleSystem>();
            particles.GetComponent<ParticleSystemRenderer>()
                .sharedMaterial = particleMaterial;

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(3));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84));
        }

        /// <summary>
        /// --- Falsifier 3: a capture that counts 2D textures only. A
        /// merge can replace 2D sources with a texture array, and the
        /// line would then show texture memory going down. A 4 by 4
        /// RGBA32 array of 3 layers with its full mip chain is 3 times
        /// 84 bytes. ---
        /// </summary>
        [Test]
        public void CountsEveryLayerOfATextureArray()
        {
            var root = NewMeshRoot();
            var shader = Track(UnityEditor.ShaderUtil.CreateShaderAsset(
                "Shader \"Hidden/AMUSE footprint array probe\" { Properties" +
                " { _Layers (\"Layers\", 2DArray) = \"\" {} } SubShader" +
                " { Pass { } } }"));
            var array = Track(new Texture2DArray(4, 4, 3, TextureFormat.RGBA32, true));
            var material = Track(new Material(shader));
            material.SetTexture("_Layers", array);
            var holder = new GameObject("Array holder");
            holder.transform.SetParent(root.transform, false);
            holder.AddComponent<MeshRenderer>().sharedMaterial = material;

            var footprint = AvatarFootprint.Capture(root);

            Assert.That(footprint.MaterialSlotCount, Is.EqualTo(4));
            Assert.That(footprint.TextureBytes, Is.EqualTo(84 + 3 * 84));
        }

        private GameObject NewMeshRoot()
        {
            var texture = Track(
                new Texture2D(4, 4, TextureFormat.RGBA32, true));
            Assert.That(texture.mipmapCount, Is.EqualTo(3),
                "fixture precondition: a 4 by 4 texture has 3 mip levels");
            var material = Track(new Material(Shader.Find("Unlit/Texture")));
            material.mainTexture = texture;

            var root = Track(new GameObject("Footprint root"));
            var mesh = new GameObject("Mesh");
            mesh.transform.SetParent(root.transform, false);
            mesh.AddComponent<MeshRenderer>().sharedMaterials =
                new[] { material, null };
            var skinned = new GameObject("Skinned");
            skinned.transform.SetParent(root.transform, false);
            skinned.AddComponent<SkinnedMeshRenderer>().sharedMaterials =
                new[] { material };
            return root;
        }

        private T Track<T>(T created) where T : Object
        {
            _created.Add(created);
            return created;
        }
    }
}
