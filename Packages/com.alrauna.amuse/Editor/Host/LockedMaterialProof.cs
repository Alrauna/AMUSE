using System;
using System.Collections.Generic;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    /// <summary>
    /// Aligned facts for the holder-wide admission gate. Preview checks a
    /// read-only plan view; swap verification checks the actual restored clone.
    /// </summary>
    internal readonly struct LockedMaterialProof
    {
        private readonly AlignedLockedSource source;

        private LockedMaterialProof(AlignedLockedSource source)
        {
            this.source = source;
        }

        internal AlphaSeparationSlotRefusal DecideAdmission(
            bool anyRendererHasPropertyBlock,
            IEnumerable<string> materialBindingPropertyNames)
        {
            return LockedMaterialAdmission.Decide(
                source, anyRendererHasPropertyBlock, materialBindingPropertyNames);
        }

        // Without aligned facts, the restore path names the exact failure.
        internal static LockedMaterialProof? ForSwap(Material locked)
        {
            if (locked == null || locked.shader == null ||
                ShaderUtil.ShaderHasError(locked.shader))
            {
                return null;
            }

            var original = OriginalShaderOf(locked);
            if (original == null)
            {
                return null;
            }

            return Align(locked.shader, original, out _);
        }

        internal static LockedMaterialProof? ForPreview(Material material)
        {
            return AlignedFactsOf(material, out var aligned, out _) == LockedFactOutcome.Aligned
                ? new LockedMaterialProof(aligned)
                : (LockedMaterialProof?)null;
        }

        private static LockedMaterialProof? Align(
            Shader generated, Shader original,
            out IReadOnlyList<LockedSourceProperty> properties)
        {
            var originalText = LockedMaterialIdentity.ReadOriginalText(original);
            if (originalText == null)
            {
                properties = null;
                return null;
            }

            properties = LockedSourceAlignmentMemo.PropertiesOf(original, originalText);
            var result = LockedSourceAlignmentMemo.GetOrAlign(generated, original, properties);
            if (!result.Succeeded)
            {
                properties = null;
                return null;
            }

            return new LockedMaterialProof(result.Source);
        }

        private enum LockedFactOutcome
        {
            Unavailable,
            Refused,
            Aligned,
        }

        // An unavailable original keeps the display-only deferral. Once the
        // pair resolves, either unreadable source is a refusal (A8.5).
        private static LockedFactOutcome AlignedFactsOf(
            Material material,
            out AlignedLockedSource source,
            out IReadOnlyList<LockedSourceProperty> properties)
        {
            source = null;
            properties = null;
            if (material == null || material.shader == null)
            {
                return LockedFactOutcome.Unavailable;
            }

            var original = OriginalShaderOf(material);
            if (original == null)
            {
                return LockedFactOutcome.Unavailable;
            }

            if (ShaderUtil.ShaderHasError(material.shader) ||
                LockedMaterialIdentity.ReadOriginalText(material.shader) == null)
            {
                return LockedFactOutcome.Refused;
            }

            var proof = Align(material.shader, original, out properties);
            source = proof?.source;
            return proof.HasValue ? LockedFactOutcome.Aligned : LockedFactOutcome.Refused;
        }

        internal static bool PreviewRefuses(Material material)
        {
            var outcome = AlignedFactsOf(material, out var aligned, out var properties);
            if (outcome != LockedFactOutcome.Aligned)
            {
                return outcome == LockedFactOutcome.Refused;
            }

            var lockedView = new UnityLockedMaterialValues(material);
            var reproduction = LockedSourceReproduction.Build(aligned, properties, lockedView);
            return !reproduction.Succeeded || LockedSourceReproduction.CheckConsistency(
                aligned, properties, new LockedPlanView(lockedView, reproduction.Plan)) != null;
        }

        internal static Shader OriginalShaderOf(Material material)
        {
            var guid = material.GetTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName, true, null);
            if (string.IsNullOrEmpty(guid))
            {
                return null;
            }

            return OriginalShaderByGuid(guid);
        }

        private static Shader OriginalShaderByGuid(string guid)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            return string.IsNullOrEmpty(path) ? null : AssetDatabase.LoadAssetAtPath<Shader>(path);
        }

        // Display corroboration only. A name may be shared by two generations;
        // it cannot replace the swap's attestation of the resolved shader.
        internal static bool AdmittedPreviewTags(Material material)
        {
            return PoiyomiSourceAttestation.IsLockedOriginalAdmittedIdentity(
                material.GetTag(
                    LockedMaterialIdentity.OriginalShaderTagName, true, null),
                material.GetTag(
                    LockedMaterialIdentity.OriginalShaderGuidTagName, true, null));
        }

        /// <summary>
        /// The restore verification contract, all facts required before
        /// any swap: the clone shader name equals the recorded original
        /// shader name, the clone shader GUID equals the recorded GUID,
        /// the lock flag equals zero, the original shader asset still
        /// exists and passes its pins, and the generated locked shader
        /// asset still exists untouched, because L still needs it if the
        /// fallback fires. Returns null when every fact holds, else the
        /// first broken fact.
        /// </summary>
        internal static string RestoreMismatchReason(
            Material locked,
            Material clone,
            Func<Material, bool> attests)
        {
            if (clone == null || clone.shader == null)
            {
                return "the clone has no shader after restore";
            }

            var recordedName = locked.GetTag(
                LockedMaterialIdentity.OriginalShaderTagName, true, null);
            if (string.IsNullOrEmpty(recordedName) ||
                !string.Equals(
                    clone.shader.name,
                    recordedName,
                    StringComparison.Ordinal))
            {
                return "the clone shader name does not match the " +
                    "recorded original shader name";
            }

            var recordedGuid = locked.GetTag(
                LockedMaterialIdentity.OriginalShaderGuidTagName,
                true,
                null);
            if (string.IsNullOrEmpty(recordedGuid) ||
                !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(
                    clone.shader, out var cloneGuid, out long _) ||
                !string.Equals(
                    cloneGuid,
                    recordedGuid.ToLowerInvariant(),
                    StringComparison.Ordinal))
            {
                return "the clone shader GUID does not match the " +
                    "recorded original shader GUID";
            }

            var flagName =
                LockedMaterialIdentity.OptimizerEnabledPropertyName;
            if (!clone.HasProperty(flagName) ||
                clone.GetFloat(flagName) != 0f)
            {
                return "the clone lock flag is not zero after restore";
            }

            var original = OriginalShaderByGuid(recordedGuid);
            if (original == null || !attests(locked))
            {
                return "the recorded original shader asset is missing " +
                    "or does not pass its pins";
            }

            if (string.IsNullOrEmpty(
                    AssetDatabase.GetAssetPath(locked.shader)))
            {
                return "the generated locked shader asset is missing";
            }

            // The seventh fact re-runs the define split and the removed
            // block checks on the finished clone, from the memoized
            // aligned facts. It never rebuilds the plan (A8.3).
            var aligned = LockedSourceAlignmentMemo.Peek(locked.shader);
            if (aligned == null)
            {
                return "the aligned facts are not memoized for the " +
                    "generated shader";
            }

            var originalText = LockedMaterialIdentity.ReadOriginalText(
                original);
            if (originalText == null)
            {
                return "the recorded original shader file is not " +
                    "readable";
            }

            var properties = LockedSourceAlignmentMemo.PropertiesOf(
                original, originalText);
            return LockedSourceReproduction.CheckConsistency(
                aligned,
                properties,
                new UnityLockedMaterialValues(clone));
        }
    }
}
