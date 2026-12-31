using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Mesh and skinned mesh slots plus distinct retained textures. A committed
    /// graph adds references held by clips, not extra renderer slots.
    /// </summary>
    internal sealed class AvatarFootprint
    {
        /// <summary>
        /// The sum of the material slots of every mesh and skinned mesh
        /// renderer. An empty slot counts as a slot.
        /// </summary>
        internal int MaterialSlotCount { get; }
        internal int DistinctMaterialCount { get; }

        /// <summary>
        /// Known full-chain bytes, including all layers of existing arrays.
        /// </summary>
        internal long TextureBytes { get; }

        /// <summary>Distinct vertex/index payload and dense blend shape estimates.</summary>
        internal long MeshBytes { get; }

        /// <summary>Subset of TextureBytes held only through clip keys.</summary>
        internal long SwapOnlyBytes { get; }

        /// <summary>Subset flagged for streaming, not a measure of residency.</summary>
        internal long StreamingEligibleBytes { get; }

        /// <summary>Distinct textures excluded from the known byte totals.</summary>
        internal int UnknownTextureCount { get; }

        /// <summary>False for assigned-only captures and unresolved graphs.</summary>
        internal bool SwapCoverageKnown { get; }

        internal static AvatarFootprint Capture(GameObject avatarRoot) =>
            new AvatarFootprint(avatarRoot, null);

        internal static AvatarFootprint Capture(
            GameObject avatarRoot, CommittedControllerGraphResult graph) =>
            new AvatarFootprint(avatarRoot, graph ?? throw new ArgumentNullException(nameof(graph)));

        private AvatarFootprint(GameObject avatarRoot, CommittedControllerGraphResult graph)
        {
            if (avatarRoot == null)
            {
                throw new ArgumentNullException(nameof(avatarRoot));
            }

            long bytes = 0;
            long streamingBytes = 0;
            var unknownCount = 0;
            var meshes = new HashSet<Mesh>();
            long meshBytes = 0;
            var materials = new HashSet<Material>(
                ReferenceEqualityComparer<Material>.Instance);
            var textures = new HashSet<Texture>(
                ReferenceEqualityComparer<Texture>.Instance);
            var propertyIds = new List<int>();
            var slots = new List<Material>();
            foreach (var renderer in
                     avatarRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!(renderer is MeshRenderer) &&
                    !(renderer is SkinnedMeshRenderer))
                {
                    continue;
                }

                AddMesh(UnityRendererGeometryExtractor.SharedMeshOf(renderer));
                renderer.GetSharedMaterials(slots);
                MaterialSlotCount += slots.Count;
                foreach (var material in slots)
                {
                    AddMaterial(material);
                }
            }
            foreach (var collider in avatarRoot.GetComponentsInChildren<MeshCollider>(true))
                AddMesh(collider.sharedMesh);

            // Visit defaults first so an overlapping clip can never claim their bytes.
            DistinctMaterialCount = materials.Count;
            var assignedBytes = bytes;
            SwapCoverageKnown = graph != null && graph.Refusal == AvatarAnimationRefusal.None;
            if (SwapCoverageKnown && graph.Layers.Count != 0)
            {
                var seen = new HashSet<AnimationClip>();
                foreach (var layer in graph.Layers)
                {
                    foreach (var clip in layer.Clips)
                    {
                        if (clip == null)
                        {
                            SwapCoverageKnown = false;
                        }
                        else if (seen.Add(clip))
                        {
                            AddClip(clip);
                        }
                    }
                }
            }

            TextureBytes = bytes;
            MeshBytes = meshBytes;
            SwapOnlyBytes = bytes - assignedBytes;
            StreamingEligibleBytes = streamingBytes;
            UnknownTextureCount = unknownCount;

            void AddMesh(Mesh mesh)
            {
                if (mesh != null && meshes.Add(mesh)) meshBytes = checked(meshBytes + MeshStorage.Bytes(mesh));
            }

            void AddClip(AnimationClip clip)
            {
                foreach (var binding in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                {
                    foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, binding))
                    {
                        if (key.value is Material material) AddMaterial(material);
                        else if (key.value is Texture texture) AddTexture(texture);
                        else if (key.value is Mesh mesh) AddMesh(mesh);
                    }
                }
            }

            void AddMaterial(Material material)
            {
                if (material == null || !materials.Add(material)) return;
                material.GetTexturePropertyNameIDs(propertyIds);
                foreach (var propertyId in propertyIds)
                {
                    AddTexture(material.GetTexture(propertyId));
                }
            }

            void AddTexture(Texture texture)
            {
                if (texture == null || !textures.Add(texture)) return;
                var size = FullChainBytes(texture);
                if (size <= 0)
                {
                    unknownCount++;
                    return;
                }

                bytes = checked(bytes + size);
                if (texture is Texture2D plain && plain.streamingMipmaps)
                {
                    streamingBytes += size;
                }
            }
        }

        internal static long FullChainBytes(Texture texture)
        {
            var layers = texture is Texture2DArray array ? array.depth :
                texture is Texture2D ? 1 : 0;
            if (layers <= 0) return 0;

            var width = texture.width;
            var height = texture.height;
            var format = texture.graphicsFormat;
            var mips = texture.mipmapCount;
            if (width <= 0 || height <= 0 || format == GraphicsFormat.None || mips <= 0)
            {
                return 0;
            }

            return checked(layers * UnityTextureFormats.Instance.TextureBytes(
                width, height, format, mips));
        }
    }
}
