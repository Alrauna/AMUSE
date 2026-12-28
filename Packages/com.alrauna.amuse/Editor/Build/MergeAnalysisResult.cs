using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using nadena.dev.ndmf.animator;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    /// <summary>
    /// The merge analysis of one avatar: every capture outcome, the
    /// admitted uses, the plan and every refusal. The analysis creates
    /// no mesh, material or shader. The write builds them from this
    /// result.
    /// <para>
    /// TRANSIENT HOST DATA: the outcomes, the refusal records, the
    /// graph and the renderers keep live references, so the write can
    /// reach the exact slots, meshes and clips. No consumer stores the
    /// result past the build or the inspector view.
    /// </para>
    /// </summary>
    internal sealed class MergeAnalysisResult
    {
        internal MergeAnalysisResult(
            CommittedControllerGraphResult graph,
            IReadOnlyList<MergeUseOutcome> outcomes,
            IReadOnlyList<MergeUseOutcome> admittedOutcomes,
            IReadOnlyList<CapturedMergeUse> uses,
            MergePlan plan,
            IReadOnlyList<MergeUseRefusalRecord> refusals,
            MergePlanSettings settings,
            MergeD4rkSharing d4rk,
            IReadOnlyList<Renderer> renderers,
            MaterialPolicies policies,
            ArtistPolicyCapture artist,
            StockSelection selection,
            IPlatformAnimatorBindings bindings = null, GeneratedPageBindings generatedPages = null, bool hasBatches = false)
        {
            Graph = graph;
            Policies = policies;
            Artist = artist;
            Selection = selection;
            Outcomes = ReadOnly(outcomes);
            AdmittedOutcomes = ReadOnly(admittedOutcomes);
            Uses = ReadOnly(uses);
            Plan = plan ?? throw new ArgumentNullException(nameof(plan));
            Refusals = ReadOnly(refusals);
            Settings = settings;
            D4rk = d4rk ?? throw new ArgumentNullException(nameof(d4rk));
            Renderers = ReadOnly(renderers);
            Bindings = bindings;
            GeneratedPages = generatedPages;
            if (bindings == null || !hasBatches && plan.Groups.Count == 0) return;

            // Even a renderer with no admitted use can share a mesh or
            // occupy a draw position in a d4rk group.
            var meshes = new Mesh[renderers.Count];
            for (var i = 0; i < meshes.Length; i++)
                meshes[i] = UnityRendererGeometryExtractor.SharedMeshOf(renderers[i]);
            Meshes = meshes;
            var refused = new Dictionary<int, (int Queue, Shader Shader)>();
            for (var i = 0; i < outcomes.Count; i++)
            {
                var outcome = outcomes[i];
                if (outcome.Use == null && outcome.Material != null)
                    refused.Add(i, (outcome.Material.renderQueue, outcome.Material.shader));
            }
            RefusedSlots = refused;
        }

        internal StockSelection Selection { get; }

        /// <summary>The committed animation graph the capture read, or null without one.</summary>
        internal CommittedControllerGraphResult Graph { get; }
        internal MaterialPolicies Policies { get; }
        internal ArtistPolicyCapture Artist { get; }

        /// <summary>Absent for projected preview inputs, which never authorize writes.</summary>
        internal IPlatformAnimatorBindings Bindings { get; }
        internal GeneratedPageBindings GeneratedPages { get; }
        internal IReadOnlyList<Mesh> Meshes { get; }
        internal IReadOnlyDictionary<int, (int Queue, Shader Shader)> RefusedSlots { get; }

        /// <summary>One outcome per renderer slot, in capture order.</summary>
        internal IReadOnlyList<MergeUseOutcome> Outcomes { get; }

        /// <summary>
        /// The admitted outcomes. Index i matches <see cref="Uses"/>[i]
        /// and the use indices of the plan.
        /// </summary>
        internal IReadOnlyList<MergeUseOutcome> AdmittedOutcomes { get; }

        internal IReadOnlyList<CapturedMergeUse> Uses { get; }

        internal MergePlan Plan { get; }

        /// <summary>
        /// Capture refusals in outcome order, then planner refusals in
        /// use order.
        /// </summary>
        internal IReadOnlyList<MergeUseRefusalRecord> Refusals { get; }

        /// <summary>The settings the analysis planned with.</summary>
        internal MergePlanSettings Settings { get; }

        /// <summary>What the plan respected about d4rk.</summary>
        internal MergeD4rkSharing D4rk { get; }

        /// <summary>
        /// Every renderer of the avatar in capture order. A renderer
        /// index of a use or of <see cref="D4rk"/> points here.
        /// </summary>
        internal IReadOnlyList<Renderer> Renderers { get; }

        private static IReadOnlyList<T> ReadOnly<T>(IReadOnlyList<T> items)
        {
            return new ReadOnlyCollection<T>(
                new List<T>(
                    items ?? throw new ArgumentNullException(nameof(items))));
        }
    }
}
