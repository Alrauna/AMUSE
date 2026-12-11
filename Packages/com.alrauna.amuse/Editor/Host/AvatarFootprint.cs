using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// The material slot count and the 2D texture bytes of the mesh
    /// renderers under one avatar root. The build captures it once
    /// before AMUSE changes the avatar and once after the last AMUSE
    /// pass, so the report can state what AMUSE added or removed. Only
    /// mesh and skinned mesh renderers count, because AMUSE changes no
    /// other renderer type. A texture that only an animation assigns
    /// does not count.
    /// </summary>
    internal sealed class AvatarFootprint
    {
        private AvatarFootprint(int materialSlotCount, long texture2DBytes)
        {
            MaterialSlotCount = materialSlotCount;
            Texture2DBytes = texture2DBytes;
        }

        /// <summary>
        /// The sum of the material slots of every mesh and skinned mesh
        /// renderer. An empty slot counts as a slot.
        /// </summary>
        internal int MaterialSlotCount { get; }

        /// <summary>
        /// The bytes of each distinct 2D texture that an assigned
        /// material holds, with its full mip chain, each texture once.
        /// </summary>
        internal long Texture2DBytes { get; }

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
            var textures = new HashSet<Texture2D>(
                ReferenceEqualityComparer<Texture2D>.Instance);
            var propertyIds = new List<int>();
            foreach (var material in materials)
            {
                material.GetTexturePropertyNameIDs(propertyIds);
                foreach (var propertyId in propertyIds)
                {
                    if (material.GetTexture(propertyId) is Texture2D texture &&
                        texture != null &&
                        textures.Add(texture))
                    {
                        bytes = checked(bytes + AtlasBudget.TextureBytes(
                            texture.width,
                            texture.height,
                            texture.graphicsFormat,
                            texture.mipmapCount));
                    }
                }
            }

            return new AvatarFootprint(slotCount, bytes);
        }
    }
}
