using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Alrauna.Amuse.Editor.Core.Analysis;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Analysis;
using Alrauna.Amuse.Editor.Core.Semantics;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    // 2026-12-19 Poiyomi 10.0 final proof review, P10-AS-035/-039.
    // The materialized alpha capture can include a different slot's block.
    // Start color evidence at the original material, never at that clone.
    internal sealed class Poiyomi100ColorEvidence
    {
        private const int Mode = 0, Operation = 1, Premultiply = 2, Boost = 3;
        private const int SecondPass = 4;
        private static readonly string[] Names =
        {
            Poiyomi100Properties.Mode, Poiyomi100OpaqueConversion.AddOperation,
            "_AlphaPremultiply", Poiyomi100OpaqueConversion.AlphaBoost,
            Poiyomi100Properties.TwoPassMode, "_AddBlendOp2", "_AlphaPremultiply2",
        };

        private static readonly MaterialEvidenceRequest[] Requests = Array.ConvertAll(Names,
            name => new MaterialEvidenceRequest(false, false, Array.Empty<string>(), new[] { name },
                Array.Empty<string>(), Array.Empty<string>(), Array.Empty<TexturePropertyEvidenceRequest>()));

        private readonly Dictionary<int, float[]> sources;
        private readonly IReadOnlyList<BlockStateEntry>[] blocks;
        private readonly bool[] indexed;
        private readonly IndexedSplitEvidence[] splitInputs;

        private Poiyomi100ColorEvidence(Renderer renderer, Dictionary<int, float[]> sources,
            IReadOnlyList<Material> admitted, CapturedAnimationEvidence animation, string path, string type,
            IReadOnlyList<CapturedMaterialSlotEvidence> slots)
        {
            this.sources = sources;
            var slotCount = animation.CurrentMaterialIndices.Count;
            blocks = new IReadOnlyList<BlockStateEntry>[slotCount];
            indexed = new bool[slotCount];
            for (var slot = 0; slot < slotCount; slot++)
            {
                blocks[slot] = EffectiveMaterialMaterialization.CaptureScalarOverrides(
                    renderer, slot, Names, out indexed[slot]);
                if (!indexed[slot]) continue;
                slots ??= RuntimeStateResolution.MaterialSlotsFor(animation, path,
                    UnityAnimationEvidenceCapture.MaterialSlotBindingParser, type);
                var indices = slots[slot].AdmittedMaterialIndices;
                if (!indices.Any(i => sources.ContainsKey(admitted[i].GetInstanceID()))) continue;
                splitInputs ??= new IndexedSplitEvidence[slotCount];
                splitInputs[slot] = IndexedSplitEvidence.Capture(renderer, slot, indices.Select(i => admitted[i]),
                    animation, path, type, SeparatelyProven);
            }
        }

        internal static Poiyomi100ColorEvidence Capture(
            Renderer renderer, IReadOnlyList<Material> admitted, CapturedAnimationEvidence animation,
            string path, string type, IReadOnlyList<CapturedMaterialSlotEvidence> slots = null)
        {
            Dictionary<int, float[]> sources = null;
            foreach (var material in admitted)
            {
                if (material == null || !UnityAlphaMaterialCapture.UsesTenZeroRequests(material.shader)) continue;
                var values = new float[material.HasProperty(Names[SecondPass]) ? Names.Length : SecondPass];
                for (var i = 0; i < values.Length; i++)
                    values[i] = material.HasProperty(Names[i]) ? material.GetFloat(Names[i]) : float.NaN;
                sources ??= new Dictionary<int, float[]>();
                sources.Add(material.GetInstanceID(), values);
            }
            return sources == null ? null : new Poiyomi100ColorEvidence(
                renderer, sources, admitted, animation, path, type, slots);
        }

        private bool SeparatelyProven(Material material, string name) =>
            Array.IndexOf(Names, name) >= 0 && sources.ContainsKey(material.GetInstanceID());

        internal bool CanAppend(int slot) => splitInputs?[slot]?.Equivalent != false;

        internal bool MasksRendererCurves(PreparedSlotSeparation candidate) =>
            candidate.Plan.Disposition == SubmeshSeparationDisposition.Split &&
            indexed[candidate.Plan.SourceMaterialBindingIndex];

        internal void AppendFingerprint(List<string> parts, CapturedAnimationEvidence animation,
            string path, string type)
        {
            // An in-memory clip can change without changing its instance ID.
            // Include all material bindings: a previously hidden curve may
            // be the only difference between two candidate destinations.
            parts.Add(animation.HasUnnormalizedDirectBlendTree ? "unnormalized" : "normalized");
            foreach (var clip in animation.Clips)
            {
                // Separate clips cannot supply each other's missing channels.
                parts.Add("clip");
                foreach (var binding in clip.FloatBindings)
                {
                    if (!AnimationBindingResolution.AddressesAnalyzedRenderer(binding.Path, binding.TypeName, path, type))
                        continue;
                    if (!AnimationBindingResolution.TryStripPrefix(binding.PropertyName,
                            AnimationBindingResolution.MaterialPrefix, out _) &&
                        !AnimationBindingResolution.TryStripIndexedMaterialPrefix(binding.PropertyName, out _)) continue;
                    parts.Add(binding.TypeName + ":" + binding.PropertyName + ":" + clip.IsFromAdditiveLayer +
                        ":" + binding.IsFiniteExact);
                    foreach (var value in binding.Values) parts.Add(value.ToString("R", CultureInfo.InvariantCulture));
                }
            }
            foreach (var source in sources)
            {
                parts.Add("V100:" + source.Key);
                foreach (var value in source.Value) parts.Add(value.ToString("R", CultureInfo.InvariantCulture));
            }
            for (var slot = 0; slot < blocks.Length; slot++)
            {
                parts.Add(indexed[slot] ? "indexed" : "wide");
                splitInputs?[slot]?.AppendFingerprint(parts);
                foreach (var entry in blocks[slot])
                    parts.Add(entry.SlotIndex + ":" + entry.Name + ":" +
                        entry.FloatValue.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        // Without a mask a removed binding leaves the static input. With a
        // mask, removing even one component can zero a channel. Each live
        // clip's complete material binding set must then have been proved
        // together on one captured clip.
        internal static bool CurvesStillCovered(PreparedRendererSeparation prepared,
            IReadOnlyList<nadena.dev.ndmf.animator.VirtualClip> clips, bool allMaterialCurves = false)
        {
            foreach (var clip in clips)
            {
                List<CapturedClipEvidence> candidates = null;
                var count = 0;
                foreach (var binding in clip.GetFloatCurveBindings())
                {
                    if (!AnimationBindingResolution.AddressesAnalyzedRenderer(binding.path, binding.type.FullName,
                            prepared.RendererPath, prepared.RendererTypeName)) continue;
                    if (!AnimationBindingResolution.TryStripPrefix(binding.propertyName,
                            AnimationBindingResolution.MaterialPrefix, out var property) &&
                        !AnimationBindingResolution.TryStripIndexedMaterialPrefix(binding.propertyName, out property))
                        continue;
                    if (!allMaterialCurves && !AnimationBindingResolution.CouldAddressAny(property, Names)) continue;
                    var keys = clip.GetFloatCurve(binding).keys;
                    var exact = LiveAnimationObservation.IsFiniteExact(keys);
                    if (allMaterialCurves)
                    {
                        candidates ??= new List<CapturedClipEvidence>(prepared.Evidence.Clips);
                        for (var i = candidates.Count - 1; i >= 0; i--)
                            if (!Covered(candidates[i], binding, keys, exact)) candidates.RemoveAt(i);
                        if (candidates.Count == 0) return false;
                        count++;
                    }
                    else if (!prepared.Evidence.Clips.Any(item => Covered(item, binding, keys, exact)))
                        return false;
                }
                if (candidates != null && !candidates.Any(item => item.FloatBindings.Count(Relevant) == count))
                    return false;
            }
            return true;

            bool Relevant(CapturedFloatBinding binding) =>
                AnimationBindingResolution.AddressesAnalyzedRenderer(binding.Path, binding.TypeName,
                    prepared.RendererPath, prepared.RendererTypeName) &&
                (AnimationBindingResolution.TryStripPrefix(binding.PropertyName,
                     AnimationBindingResolution.MaterialPrefix, out _) ||
                 AnimationBindingResolution.TryStripIndexedMaterialPrefix(binding.PropertyName, out _));

            static bool Covered(CapturedClipEvidence clip, UnityEditor.EditorCurveBinding binding,
                Keyframe[] keys, bool exact)
            {
                foreach (var captured in clip.FloatBindings)
                {
                    if (captured.Path != binding.path || captured.TypeName != binding.type.FullName ||
                        captured.PropertyName != binding.propertyName || captured.IsFiniteExact != exact ||
                        captured.Values.Count != keys.Length) continue;
                    var i = 0;
                    while (i < keys.Length && captured.Values[i].Equals(keys[i].value)) i++;
                    if (i == keys.Length) return true;
                }
                return false;
            }
        }

        internal bool Matches(PreparedRendererSeparation prepared, PreparedSlotSeparation candidate)
        {
            var renderer = prepared.Target.Renderer;
            var slot = candidate.Plan.SourceMaterialBindingIndex;
            var mapping = candidate.OpaqueOfAdmitted;
            var current = EffectiveMaterialMaterialization.CaptureScalarOverrides(renderer, slot, Names, out var masked);
            if (masked != indexed[slot] || !EffectiveMaterialMaterialization.BlockStateEquals(blocks[slot], current))
                return false;
            foreach (var material in mapping.Keys)
            {
                if (material == null) return false;
                if (!sources.TryGetValue(material.GetInstanceID(), out var values)) continue;
                for (var i = 0; i < values.Length; i++)
                    if (!material.HasProperty(Names[i]) || !material.GetFloat(Names[i]).Equals(values[i]))
                        return false;
            }
            return !MasksRendererCurves(candidate) || splitInputs[slot].Matches(
                IndexedSplitEvidence.Capture(renderer, slot, mapping.Keys, prepared.Evidence,
                    prepared.RendererPath, prepared.RendererTypeName, SeparatelyProven));
        }

        internal Use Resolve(Material source, int slot, bool split) =>
            new Use(sources[source.GetInstanceID()], blocks[slot], indexed[slot], split);

        internal readonly struct Use
        {
            private readonly float[] source;
            private readonly IReadOnlyList<BlockStateEntry> blocks;
            private readonly bool indexed;
            private readonly bool split;

            internal Use(float[] source, IReadOnlyList<BlockStateEntry> blocks, bool indexed, bool split)
            {
                this.source = source;
                this.blocks = blocks;
                this.indexed = indexed;
                this.split = split;
            }

            // A new index inherits only the wide store. Without an indexed
            // block both uses see that same store, even during animation.
            private float Value(int property, bool destination = false, bool convert = false)
            {
                var appended = destination && split && indexed;
                foreach (var block in blocks)
                    if ((block.SlotIndex < 0) == appended && block.Name == Names[property]) return block.FloatValue;
                return convert && property == Mode ? 0f : source[property];
            }

            internal float ConvertedMode => Value(Mode, true, true);

            internal CapturedMaterialEvidence Effective(CapturedMaterialEvidence evidence)
            {
                for (var i = 0; i < SecondPass; i++)
                {
                    var value = Value(i);
                    if (evidence.TryGetScalar(Names[i], out var captured) && captured != value)
                        evidence = evidence.WithScalar(Names[i], value);
                }
                return evidence;
            }

            internal AlphaSeparationSlotRefusal Check(bool convert, CapturedAnimationEvidence animation,
                string path, string type)
            {
                if (!convert && !(indexed && split)) return AlphaSeparationSlotRefusal.None;
                var refusal = CheckPass(0, convert, animation, path, type);
                if (refusal != AlphaSeparationSlotRefusal.None || source.Length == SecondPass) return refusal;
                return CheckPass(SecondPass, false, animation, path, type);
            }

            private AlphaSeparationSlotRefusal CheckPass(int pass, bool convert,
                CapturedAnimationEvidence animation, string path, string type)
            {
                const AlphaSeparationSlotRefusal refused = AlphaSeparationSlotRefusal.ConversionStateNotAdmitted;
                var masked = indexed && split;
                var hidden = indexed && !split;
                var mode = Value(pass + Mode);
                var targetMode = Value(pass + Mode, true, convert);
                var operation = Value(pass + Operation);
                var premultiply = Value(pass + Premultiply);
                var boost = Value(Boost);
                var targetBoost = Value(Boost, true);
                if (masked && (!SamePremultiply(premultiply, Value(pass + Premultiply, true)) ||
                    !Same(operation, Value(pass + Operation, true)) ||
                    // Only the opaque recipe can intentionally normalize mode.
                    // A lost store can change cutout alpha even without Max.
                    !Same(mode, Value(pass + Mode, true)))) return refused;

                var branchChanges = (mode == 3f) != (targetMode == 3f);
                if (!masked && !branchChanges) return AlphaSeparationSlotRefusal.None;
                var mayMax = operation == 4f;
                var boostRefusal = AlphaSeparationSlotRefusal.None;
                foreach (var clip in animation.Clips)
                {
                    foreach (var binding in clip.FloatBindings)
                    {
                        AlphaSeparationSlotRefusal CheckBinding(MaterialEvidenceRequest request, float baseline,
                            Func<float, float, bool> equivalent)
                        {
                            var resolution = UnityAnimationEvidenceCapture.ResolveProofRelevant(
                                binding, path, request, out _, type);
                            if (resolution == ProofRelevantBindingResolution.Irrelevant)
                                return AlphaSeparationSlotRefusal.None;
                            if (resolution != ProofRelevantBindingResolution.RendererWide)
                                return AlphaSeparationSlotRefusal.ConversionBindingUnrecognized;
                            if (hidden) return AlphaSeparationSlotRefusal.None;
                            if (clip.IsFromAdditiveLayer)
                                return AlphaSeparationSlotRefusal.ConversionStateUnderAdditiveLayer;
                            if (animation.HasUnnormalizedDirectBlendTree)
                                return AlphaSeparationSlotRefusal.ConversionStateUnderUnnormalizedDirectBlendTree;
                            if (!binding.IsFiniteExact) return refused;
                            foreach (var value in binding.Values)
                                if (!equivalent(baseline, value)) return refused;
                            return AlphaSeparationSlotRefusal.None;
                        }

                        if (masked && (CheckBinding(Requests[pass + Premultiply], premultiply, SamePremultiply) != 0 ||
                            CheckBinding(Requests[pass + Mode], mode, Same) != 0)) return refused;
                        if (CheckBinding(Requests[pass + Operation], operation, Same) != 0)
                        {
                            if (masked) return refused;
                            mayMax = true;
                        }
                        var check = CheckBinding(Requests[Boost], masked ? boost : 1f, SameBoost);
                        if (check != AlphaSeparationSlotRefusal.None) boostRefusal = check;
                    }
                }
                if (!mayMax || (mode == 3f && targetMode == 3f)) return AlphaSeparationSlotRefusal.None;
                if (masked && !SameBoost(boost, targetBoost)) return refused;
                // Static Max on conversion is checked by the eligibility rule.
                // A dynamic operation can select Max even when the preset did not.
                if (branchChanges && (operation != 4f || !convert || masked) &&
                    (!SameBoost(boost, 1f) || !SameBoost(targetBoost, 1f))) return refused;
                return boostRefusal;
            }

            private static bool Same(float a, float b) => EvidenceGates.IsFinite(a) && a == b;
            private static bool SamePremultiply(float a, float b) => EvidenceGates.IsFinite(a) &&
                EvidenceGates.IsFinite(b) && (a >= 0.5f) == (b >= 0.5f);
            private static bool SameBoost(float a, float b) => EvidenceGates.IsFinite(a) &&
                EvidenceGates.IsFinite(b) && (a == b || (a >= 1f && b >= 1f));
        }
    }
}
