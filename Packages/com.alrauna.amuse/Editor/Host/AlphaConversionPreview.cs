using System.Collections.Generic;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using Alrauna.Amuse.Editor.ShaderSupport;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class AlphaConversionPreview
    {
        internal static bool RequiresSlotMapping(
            CapturedMaterialSlotEvidence slot, CapturedAnimationEvidence evidence)
        {
            foreach (var index in slot.AdmittedMaterialIndices)
            {
                if (UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(
                        evidence.AdmittedMaterials[index]))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The per-slot already-opaque flags, read only, through the same
        /// per-family eligibility entries the conversion path consults:
        /// the opaque lilToon frontend maps to itself, and a Poiyomi
        /// material classifies AlreadyOpaque when its effective render
        /// state carries every canonical opacity fact. Every other family
        /// keeps the verdict ladder's own answer.
        /// </summary>
        internal static bool[] DeriveAlreadyOpaqueBySlot(
            RuntimeStateResolution.ResolvedRuntimeStates resolved,
            CapturedAnimationEvidence evidence,
            IReadOnlyList<Material> admittedLive,
            IReadOnlyList<BlockStateEntry> blockState,
            string rendererPath,
            string rendererTypeName,
            bool allowDepthTestChange)
        {
            var flags = new bool[resolved.CurrentMaterials.Count];
            IReadOnlyList<(CapturedFloatBinding, AnimatedPropertyRef)> nineThreeBindings = null;
            IReadOnlyList<(CapturedFloatBinding, AnimatedPropertyRef)> tenZeroBindings = null;
            for (var slot = 0; slot < flags.Length; slot++)
            {
                var captured = resolved.CurrentMaterials[slot];
                if (captured == null)
                {
                    continue;
                }

                if (captured.Family == CapturedAlphaMaterialFamily.LilToon)
                {
                    flags[slot] = true;
                    continue;
                }

                // The 9.3 opaque rule reads only a record that passed the
                // 9.3 gate. A measured 10.0 record keeps the family but
                // never takes the 9.3 verdict: an admitted 10.0 record
                // takes the 10.0 verdict, and any other one takes none
                // (2026-12-18 Poiyomi 10.0 alpha review).
                if (captured.Family != CapturedAlphaMaterialFamily.Poiyomi)
                {
                    continue;
                }

                var tenZero =
                    UnityMaterialSemantics.IsPoiyomiTenZeroAlphaRecord(captured);
                if (!tenZero &&
                    UnityMaterialSemantics.IsPoiyomiOutsideNineThreeRules(
                        captured))
                {
                    continue;
                }

                var liveIndex = slot < evidence.CurrentMaterialIndices.Count
                    ? evidence.CurrentMaterialIndices[slot]
                    : -1;
                var live = liveIndex >= 0 && liveIndex < admittedLive.Count
                    ? admittedLive[liveIndex]
                    : null;
                if (live == null)
                {
                    continue;
                }

                var conversionBindings = tenZero
                    ? (tenZeroBindings ??= ConversionBindingsFor(
                        evidence, rendererPath, captured, rendererTypeName))
                    : (nineThreeBindings ??= ConversionBindingsFor(
                        evidence, rendererPath, captured, rendererTypeName));
                if (!AnimatedPropertyAdmission.TryAdmitDerivedEvidence(
                        captured,
                        conversionBindings,
                        tenZero
                            ? Poiyomi100OpaqueConversion.ConversionEvidenceRequest
                            : PoiyomiOpaqueConversion.ConversionEvidenceRequest,
                        out var derived,
                        out _,
                        UnityAnimationEvidenceCapture.TextureScaleOffsetSuffix,
                        RuntimeStateResolution.FilterBlockEntriesForSlot(
                            blockState, slot),
                        evidence.AdmittedMaterials))
                {
                    continue;
                }

                EffectiveRenderState.ReadEffectiveRenderState(
                    live, out var queue, out var renderType);
                var eligibility = tenZero
                    ? Poiyomi100OpaqueConversion.EvaluateVerifiedEligibility(
                        derived, queue, renderType, allowDepthTestChange)
                    : PoiyomiOpaqueConversion.EvaluateVerifiedEligibility(
                        derived, queue, renderType, allowDepthTestChange);
                flags[slot] = eligibility.Outcome ==
                    PoiyomiOpaqueConversionOutcome.AlreadyOpaque;
            }

            return flags;
        }

        private static IReadOnlyList<(CapturedFloatBinding Binding,
            AnimatedPropertyRef Reference)> ConversionBindingsFor(
            CapturedAnimationEvidence evidence,
            string rendererPath,
            CapturedAlphaMaterial captured,
            string rendererTypeName)
        {
            var relevance = AlphaSeparationMaterialConverter.ConversionBindingRequestFor(captured);
            var bindings =
                new List<(CapturedFloatBinding, AnimatedPropertyRef)>();
            foreach (var clip in evidence.Clips)
            {
                foreach (var binding in clip.FloatBindings)
                {
                    if (UnityAnimationEvidenceCapture.ResolveProofRelevant(
                            binding,
                            rendererPath,
                            relevance,
                            out var reference,
                            rendererTypeName) ==
                        ProofRelevantBindingResolution.RendererWide)
                    {
                        bindings.Add((binding, reference));
                    }
                }
            }

            return bindings;
        }
    }
}
