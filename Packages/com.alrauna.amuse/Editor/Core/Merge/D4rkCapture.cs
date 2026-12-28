using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Alrauna.Amuse.Editor.Core.Merge
{
    /// <summary>
    /// The captured d4rk state of one avatar: its presence, the settings
    /// the prediction reads, and the facts of each renderer. The record
    /// holds no live Unity reference. Spec section 6.2.
    /// </summary>
    internal sealed class D4rkCapture
    {
        /// <summary>The capture of an avatar without d4rk.</summary>
        internal static readonly D4rkCapture Absent =
            OfPresence(D4rkPresence.Absent);

        internal D4rkCapture(
            D4rkPresence presence,
            bool mergeStaticMeshesAsSkinned,
            bool mmdCompatibility,
            bool allowMeshDataDuplication,
            int sharedMeshVertexCountExclusionThreshold,
            IEnumerable<string> mergeBarrierPaths,
            IEnumerable<D4rkRendererFacts> renderers)
        {
            if (sharedMeshVertexCountExclusionThreshold < 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sharedMeshVertexCountExclusionThreshold));
            }

            Presence = presence;
            MergeStaticMeshesAsSkinned = mergeStaticMeshesAsSkinned;
            MMDCompatibility = mmdCompatibility;
            AllowMeshDataDuplication = allowMeshDataDuplication;
            SharedMeshVertexCountExclusionThreshold =
                sharedMeshVertexCountExclusionThreshold;
            MergeBarrierPaths = new ReadOnlyCollection<string>(
                new List<string>(
                    mergeBarrierPaths ??
                        throw new ArgumentNullException(
                            nameof(mergeBarrierPaths))));
            Renderers = new ReadOnlyCollection<D4rkRendererFacts>(
                new List<D4rkRendererFacts>(
                    renderers ??
                        throw new ArgumentNullException(nameof(renderers))));
            for (var i = 0; i < Renderers.Count; i++)
            {
                if (Renderers[i] == null || Renderers[i].RendererIndex != i)
                {
                    throw new ArgumentException(
                        "Renderer facts must be in capture order.",
                        nameof(renderers));
                }
            }
        }

        /// <summary>A capture that holds only a presence and no renderer.</summary>
        internal static D4rkCapture OfPresence(D4rkPresence presence)
        {
            return new D4rkCapture(
                presence, false, false, false, 0,
                new List<string>(), new List<D4rkRendererFacts>());
        }

        internal D4rkPresence Presence { get; }

        /// <summary>d4rk setting <c>MergeStaticMeshesAsSkinned</c>, effective value.</summary>
        internal bool MergeStaticMeshesAsSkinned { get; }

        /// <summary>d4rk setting <c>MMDCompatibility</c>.</summary>
        internal bool MMDCompatibility { get; }

        /// <summary>d4rk setting <c>AllowMeshDataDuplication</c>.</summary>
        internal bool AllowMeshDataDuplication { get; }

        /// <summary>d4rk global setting <c>SharedMeshVertexCountExclusionThreshold</c>.</summary>
        internal int SharedMeshVertexCountExclusionThreshold { get; }

        /// <summary>
        /// The paths d4rk treats as merge barriers before the shared-mesh
        /// exclusions: manual exclusions without children and every
        /// GameObject toggle path.
        /// </summary>
        internal IReadOnlyList<string> MergeBarrierPaths { get; }

        /// <summary>The facts of each renderer, in capture order.</summary>
        internal IReadOnlyList<D4rkRendererFacts> Renderers { get; }

        internal D4rkCapture WithPrivateUv0Z(ISet<int> rendererIndices)
        {
            var facts = new List<D4rkRendererFacts>(Renderers.Count);
            foreach (var renderer in Renderers)
                facts.Add(rendererIndices.Contains(renderer.RendererIndex) ? renderer.WithPrivateUv0Z() : renderer);
            return new D4rkCapture(Presence, MergeStaticMeshesAsSkinned, MMDCompatibility, AllowMeshDataDuplication,
                SharedMeshVertexCountExclusionThreshold, MergeBarrierPaths, facts);
        }
    }
}
