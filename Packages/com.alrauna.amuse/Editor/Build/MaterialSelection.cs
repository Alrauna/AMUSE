using System;
using System.Collections.Generic;
using System.Linq;
using Alrauna.Amuse.Editor.Core;
using Alrauna.Amuse.Editor.Core.Merge;
using Alrauna.Amuse.Editor.Host;
using Alrauna.Amuse.Runtime;
using nadena.dev.ndmf.animator;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    internal static class MaterialSelection
    {
        internal static bool Valid(AmuseAvatarOptimizer optimizer) =>
            optimizer.ExtraMemoryMegabytes >= 0 && optimizer.ExtraMemoryMegabytes <= AmuseAvatarOptimizer.MaximumExtraMemoryMegabytes &&
            optimizer._parameterMemoryMegabytes >= 0 && optimizer._parameterMemoryMegabytes <= AmuseAvatarOptimizer.MaximumExtraMemoryMegabytes &&
            optimizer._selectionObjective >= 0 && optimizer._selectionObjective <= 2 &&
            optimizer._searchEffort >= 0 && optimizer._searchEffort <= 1;

        internal static string Inputs(AmuseAvatarOptimizer optimizer) => optimizer == null ? string.Empty :
            string.Join(":", optimizer.AmuseDisabled, optimizer.AtlasingEnabled, optimizer.MaximumAtlasPageSize,
                optimizer.ProtectedMipLevelCount, optimizer.MaterialMergingEnabled, optimizer.AllowDrawOrderChange,
                optimizer.NormalizeExact, optimizer.BakeNativeTextures, optimizer.ApproximateLighting,
                optimizer._generateParameterMaps, optimizer._allowNativeShaderWork, optimizer._packNativeChannels,
                optimizer._generateMergeShaders, optimizer._baseFallbackRgbSteps,
                optimizer._mapShaderSettings, optimizer._allowSimplerFallback,
            optimizer._mergeAnimatedInputs,
            optimizer._joinCompatibleRenderers,
            optimizer._mergePoiyomiOutlines,
            optimizer._consolidateTextureInputs, optimizer._allowSimplerFallbackImages,
                optimizer._foldStaticLayers, optimizer._simplifyStaticEffects, optimizer._allowApproximateRemoval,
                optimizer._allowResampling, optimizer._allowDownscaling, optimizer._allowRecompression, optimizer._allowStreamingLoss,
                optimizer.NormalizationQuality, optimizer.LightingToleranceSteps, optimizer.ExtraMemoryMegabytes,
                optimizer._maskToleranceSteps, optimizer._roughnessToleranceSteps, optimizer._displayToleranceSteps,
                optimizer._hdrIntensitySteps, optimizer._hdrChromaSteps, optimizer._normalToleranceDegrees,
                optimizer._selectionObjective, optimizer._searchEffort, optimizer._rankAware, optimizer._parameterMemoryMegabytes);

        internal static SelectionBudget Budget(AmuseAvatarOptimizer optimizer, CommittedControllerGraphResult graph,
            long remaining, long pageLimit = long.MaxValue, long parameterSpent = 0)
        {
            if (optimizer == null) return new SelectionBudget(remaining, pageLimit: pageLimit);
            var baseline = optimizer._rankAware && graph != null ? AvatarFootprint.Capture(optimizer.gameObject, graph) : null;
            return new SelectionBudget(remaining, checked(optimizer._parameterMemoryMegabytes * 1_048_576L - parameterSpent),
                optimizer.NormalizationQuality != 1 && optimizer.NormalizationQuality != 2,
                optimizer._selectionObjective, optimizer._searchEffort == 1, optimizer._rankAware,
                baseline?.MaterialSlotCount ?? 0, baseline != null && baseline.SwapCoverageKnown &&
                    baseline.UnknownTextureCount == 0 ? baseline.TextureBytes : (long?)null, pageLimit);
        }

        // One immutable avatar observation per beam search. A projection can
        // change page copies and remaining budget, never authorize a write.
        internal sealed class Projection
        {
            internal readonly Renderer[] Renderers;
            internal readonly MaterialPolicies Policies;
            internal readonly SelectionBudget Budget;
            internal MeshStorage Storage;

            internal Projection(GameObject root, MaterialPolicies policies, SelectionBudget budget)
            {
                Renderers = root.GetComponentsInChildren<Renderer>(true);
                Policies = policies;
                Budget = budget;
            }
        }

        // Representation routes (native, rectangular atlas or island) supply
        // capture-order slots and one projected key per slot. Reevaluate the
        // complete writable stock layout, including unchanged groups, at the
        // remaining allowance. Projections never acquire authority to write.
        internal static RetainedSelection Choose(AmuseAvatarOptimizer optimizer, CommittedControllerGraphResult graph,
            IPlatformAnimatorBindings bindings, ArtistPolicyCapture artist, SelectionBudget budget,
            IReadOnlyList<MergeUseOutcome> slots, IReadOnlyList<SelectionCandidate> offers, MaterialPolicies policies,
            IReadOnlyDictionary<int, string> existingPages = null, IReadOnlyDictionary<int, RendererBatch> batches = null,
            ISet<int> batchOrders = null)
        {
            if (optimizer == null || !optimizer.MaterialMergingEnabled || offers.Count == 0)
                return RetainedSelection.Choose(budget, offers, policies);
            slots = MergeAnalysis.WithOutlineRows(optimizer, graph, bindings, policies, slots);
            var projected = slots.ToArray();
            var projection = new Projection(optimizer.gameObject, policies, budget);
            HashSet<Renderer> pageCopies = null;
            return RetainedSelection.Choose(budget, offers, policies, Stock);

            (int Direct, long MeshBytes) Stock(IReadOnlyList<int> chosen, long remaining)
            {
                for (var i = 0; i < slots.Count; i++) projected[i] = slots[i];
                HashSet<int> reserved = batchOrders == null ? null : new HashSet<int>(batchOrders);
                int joined = 0;
                pageCopies?.Clear();
                if (existingPages != null)
                    foreach (var pair in existingPages)
                    {
                        (pageCopies ??= new HashSet<Renderer>()).Add(slots[pair.Key].Renderer);
                        Project(pair.Key, pair.Value);
                    }
                foreach (var index in chosen)
                {
                    var offer = offers[index];
                    if (offer.RendererBatch >= 0)
                    {
                        var batch = batches[offer.RendererBatch];
                        (reserved ??= new HashSet<int>()).UnionWith(batch.Plan.Orders);
                        joined += batch.Direct;
                        continue;
                    }
                    foreach (var cost in offer.Costs)
                        if (cost.Kind == ResourceKind.Page || cost.Kind == ResourceKind.VertexRows)
                        {
                            pageCopies ??= new HashSet<Renderer>();
                            foreach (int order in offer.Uses) pageCopies.Add(slots[order].Renderer);
                            break;
                        }
                    for (var i = 0; i < offer.Uses.Count; i++) Project(offer.Uses[i], offer.StockKeys[i]);
                }
                var analysis = MergeAnalysis.Analyze(optimizer.gameObject, graph, bindings,
                    new MergePlanSettings(remaining, optimizer.AllowDrawOrderChange), D4rkCapture.Absent,
                    projected, artist, pageCopies, projection, reservedOrders: reserved);
                var counted = new HashSet<int>();
                var direct = joined;
                long charged = 0;
                foreach (var group in analysis.Plan.Groups)
                {
                    direct += group.UseIndices.Count - group.MeshParts.Count;
                    charged = checked(charged + analysis.Selection.AddedBytes(group, counted));
                }
                return (direct, charged);
            }

            void Project(int index, string key)
            {
                var slot = slots[index];
                // A native projection changes the default only. Swap tuples
                // retain every original keyed material and still need proof.
                if (slot.Use == null) return;
                projected[index] = new MergeUseOutcome(slot.Renderer, slot.SlotIndex,
                    slot.Use.WithLiveValueKey(key), slot.Refusal, slot.Material, slot.Detail);
            }
        }
    }
}
