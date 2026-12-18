using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// The material slot count and the texture bytes of the mesh
    /// renderers under one avatar root. The texture bytes cover 2D
    /// textures and texture arrays, because a merge can replace 2D
    /// sources with an array. The build captures it once before AMUSE
    /// changes the avatar and once after the last AMUSE pass, so the
    /// report can state what AMUSE added or removed. Only mesh and
    /// skinned mesh renderers count, because AMUSE changes no other
    /// renderer type. A texture that only an animation assigns does
    /// not count.
    /// </summary>
    internal sealed class AvatarFootprint
    {
        private AvatarFootprint(int materialSlotCount, long textureBytes)
        {
            MaterialSlotCount = materialSlotCount;
            TextureBytes = textureBytes;
        }

        /// <summary>
        /// The sum of the material slots of every mesh and skinned mesh
        /// renderer. An empty slot counts as a slot.
        /// </summary>
        internal int MaterialSlotCount { get; }

        /// <summary>
        /// The bytes of each distinct 2D texture and texture array that
        /// an assigned material holds, with its full mip chain and every
        /// layer, each texture once.
        /// </summary>
        internal long TextureBytes { get; }

        internal static AvatarFootprint Capture(GameObject avatarRoot)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            var slotCount = 0;
            var materials = new HashSet<Material>(
                ReferenceEqualityComparer<Material>.Instance);
            foreach (var renderer in
                     avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) &&
                    !(renderer is SkinnedMeshRenderer))
                {
                    continue;
                }

                var slots = renderer.sharedMaterials;
                slotCount += slots.Length;
                foreach (var material in slots)
                {
                    if (material != null)
                    {
                        materials.Add(material);
                    }
                }
            }

            long bytes = 0;
            var textures = new HashSet<Texture>(
                ReferenceEqualityComparer<Texture>.Instance);
            var propertyIds = new List<int>();
            foreach (var material in materials)
            {
                material.GetTexturePropertyNameIDs(propertyIds);
                foreach (var propertyId in propertyIds)
                {
                    var texture = material.GetTexture(propertyId);
                    if (texture == null || !textures.Add(texture))
                    {
                        continue;
                    }

                    if (texture is Texture2D plain)
                    {
                        bytes = checked(bytes + AtlasBudget.TextureBytes(
                            plain.width,
                            plain.height,
                            plain.graphicsFormat,
                            plain.mipmapCount));
                    }
                    else if (texture is Texture2DArray array)
                    {
                        bytes = checked(bytes + array.depth * AtlasBudget.TextureBytes(
                            array.width,
                            array.height,
                            array.graphicsFormat,
                            array.mipmapCount));
                    }
                }
            }

            return new AvatarFootprint(slotCount, bytes);
        }
    }
}
