using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// The facts the d4rk merge prediction reads from one skinned or
    /// static mesh renderer. The record holds no live Unity reference.
    /// Spec section 6.2.
    /// </summary>
    internal sealed class D4rkRendererFacts
    {
        internal D4rkRendererFacts(
            int rendererIndex,
            string path,
            bool isSkinned,
            bool excluded = false,
            bool hasCloth = false,
            bool onRoot = false,
            bool independentToggles = false,
            int layer = 0,
            ShadowCastingMode shadowCasting = ShadowCastingMode.On,
            bool receiveShadows = true,
            Vector3Int rootBoneScaleSign = default,
            bool hasExtraMaterialSlots = false,
            int subMeshCount = 1,
            bool particleSystemUses = false,
            bool disableBatchingMaterial = false,
            string animationCurveSignature = "",
            int sharedMeshVertexCount = 0,
            int sharedMeshUserCount = 1,
            bool hasRendererChildren = false,
            bool isVisemeMesh = false,
            bool isFaceTrackingMesh = false,
            bool usesUv0Zw = false,
            string materialContactReceivers = "",
            bool excludedBySubAnimatorOnly = false)
        {
            if (rendererIndex < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(rendererIndex));
            }

            RendererIndex = rendererIndex;
            Path = path ?? throw new ArgumentNullException(nameof(path));
            IsSkinned = isSkinned;
            Excluded = excluded;
            ExcludedBySubAnimatorOnly = excludedBySubAnimatorOnly;
            HasCloth = hasCloth;
            OnRoot = onRoot;
            IndependentToggles = independentToggles;
            Layer = layer;
            ShadowCasting = shadowCasting;
            ReceiveShadows = receiveShadows;
            RootBoneScaleSign = rootBoneScaleSign == default
                ? Vector3Int.one
                : rootBoneScaleSign;
            HasExtraMaterialSlots = hasExtraMaterialSlots;
            SubMeshCount = subMeshCount;
            ParticleSystemUses = particleSystemUses;
            DisableBatchingMaterial = disableBatchingMaterial;
            AnimationCurveSignature = animationCurveSignature ??
                throw new ArgumentNullException(
                    nameof(animationCurveSignature));
            SharedMeshVertexCount = sharedMeshVertexCount;
            SharedMeshUserCount = sharedMeshUserCount;
            HasRendererChildren = hasRendererChildren;
            IsVisemeMesh = isVisemeMesh;
            IsFaceTrackingMesh = isFaceTrackingMesh;
            UsesUv0Zw = usesUv0Zw;
            MaterialContactReceivers = materialContactReceivers ??
                throw new ArgumentNullException(
                    nameof(materialContactReceivers));
        }

        /// <summary>The index of the renderer in the capture order.</summary>
        internal int RendererIndex { get; }

        /// <summary>The path from the avatar root, as d4rk's <c>GetPathToRoot</c> writes it.</summary>
        internal string Path { get; }

        /// <summary>True for a skinned mesh renderer, false for a static mesh renderer.</summary>
        internal bool IsSkinned { get; }

        /// <summary>
        /// d4rk never merges the renderer: it is excluded, unused, in an
        /// EditorOnly subtree, a penetrator, or has no mesh or no slot.
        /// </summary>
        internal bool Excluded { get; }

        /// <summary>
        /// <see cref="Excluded"/> holds only because a sub animator sits
        /// above the renderer. d4rk excludes only the paths that sub
        /// animator animates (<c>d4rkAvatarOptimizer.cs:4373-4392</c>),
        /// so d4rk may still merge it.
        /// </summary>
        internal bool ExcludedBySubAnimatorOnly { get; }

        internal bool HasCloth { get; }

        /// <summary>The renderer sits on the avatar root transform.</summary>
        internal bool OnRoot { get; }

        /// <summary>Its renderer and GameObject toggles are animated independently.</summary>
        internal bool IndependentToggles { get; }

        internal int Layer { get; }

        internal ShadowCastingMode ShadowCasting { get; }

        internal bool ReceiveShadows { get; }

        /// <summary>The sign of each axis of the root bone lossy scale, as 1 or -1.</summary>
        internal Vector3Int RootBoneScaleSign { get; }

        /// <summary>The renderer has more material slots than submeshes.</summary>
        internal bool HasExtraMaterialSlots { get; }

        internal int SubMeshCount { get; }

        /// <summary>A particle system uses the renderer in a way that blocks merging.</summary>
        internal bool ParticleSystemUses { get; }

        /// <summary>A slot material or a swap target has the DisableBatching tag.</summary>
        internal bool DisableBatchingMaterial { get; }

        /// <summary>
        /// Per clip, the sorted bindings of renderer float curves (no
        /// blend shapes, <c>material.*</c> only for existing properties),
        /// plus the <c>m_IsActive</c> curves on the path, with the keys
        /// of each.
        /// </summary>
        internal string AnimationCurveSignature { get; }

        /// <summary>The vertex count of the shared mesh of a skinned renderer.</summary>
        internal int SharedMeshVertexCount { get; }

        /// <summary>How many skinned renderers of the avatar use the same mesh.</summary>
        internal int SharedMeshUserCount { get; }

        /// <summary>A descendant holds a renderer that d4rk could merge.</summary>
        internal bool HasRendererChildren { get; }

        /// <summary>The renderer is the descriptor's viseme mesh.</summary>
        internal bool IsVisemeMesh { get; }

        /// <summary>The renderer is a face tracking mesh of a face-tracking descriptor.</summary>
        internal bool IsFaceTrackingMesh { get; }

        /// <summary>The mesh carries three or four UV0 components.</summary>
        internal bool UsesUv0Zw { get; }

        /// <summary>The sorted paths of the material contact receivers that target the renderer.</summary>
        internal string MaterialContactReceivers { get; }

        internal D4rkRendererFacts AfterJoin(int index, int vertices, int slots, bool widened, bool joined) =>
            new D4rkRendererFacts(index, Path, IsSkinned, Excluded, HasCloth, OnRoot, IndependentToggles, Layer,
                ShadowCasting, ReceiveShadows, RootBoneScaleSign, HasExtraMaterialSlots, joined ? slots : SubMeshCount,
                ParticleSystemUses, DisableBatchingMaterial, AnimationCurveSignature, joined ? vertices : SharedMeshVertexCount,
                joined || widened ? 1 : SharedMeshUserCount, HasRendererChildren, IsVisemeMesh, IsFaceTrackingMesh,
                UsesUv0Zw || widened, MaterialContactReceivers, ExcludedBySubAnimatorOnly);

        internal D4rkRendererFacts WithPrivateUv0Z() => new D4rkRendererFacts(RendererIndex, Path, IsSkinned,
            Excluded, HasCloth, OnRoot, IndependentToggles, Layer, ShadowCasting, ReceiveShadows, RootBoneScaleSign,
            HasExtraMaterialSlots, SubMeshCount, ParticleSystemUses, DisableBatchingMaterial, AnimationCurveSignature,
            SharedMeshVertexCount, 1, HasRendererChildren, IsVisemeMesh, IsFaceTrackingMesh, true,
            MaterialContactReceivers, ExcludedBySubAnimatorOnly);
    }
}
