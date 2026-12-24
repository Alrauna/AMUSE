using System;
using Alrauna.Amuse.Editor.Core.Evidence;
using Alrauna.Amuse.Editor.Semantics.LilToon;
using Alrauna.Amuse.Editor.Semantics.Poiyomi;
using Alrauna.Amuse.Editor.Semantics.Poiyomi.V100;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Host
{
    internal static class UnityAlphaMaterialCapture
    {
        // Single-material trials for Census need the full base schema, not
        // just the alpha evidence selected for a renderer's shared capture.
        internal static LilToonSemanticResult AnalyzeLilToon(Material material)
        {
            var captured = Capture(material, LilToonMaterialSemantics.AlphaEvidenceRequest);
            var source = LilToonSourceAttestation.GatherSourceEvidence(material.shader, captured);
            return LilToonMaterialSemantics.AnalyzeBaseMaterial(captured, source);
        }

        internal static PoiyomiSemanticResult AnalyzePoiyomi(Material material)
        {
            RequireAnalyzableMaterial(material);
            PoiyomiSourceAttestation.TryClassifyShaderName(material.shader.name, out var twoPass);
            var request = twoPass
                ? PoiyomiMaterialSemantics.FullTwoPassMaterialEvidenceRequest
                : PoiyomiMaterialSemantics.FullMaterialEvidenceRequest;
            var captured = UnityMaterialEvidenceCapture.CaptureOne(
                material, request, PoiyomiPredicate(material, twoPass));
            var source = PoiyomiSourceAttestation.GatherSourceEvidence(
                material.shader, captured, PoiyomiMaterialSemantics.RequiredSchemaProperties);
            return PoiyomiMaterialSemantics.AnalyzeBaseMaterial(captured, source, twoPass);
        }

        internal static bool UsesTenZeroRequests(Shader shader) =>
            shader != null &&
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(shader, out var guid, out long _) &&
            Poiyomi100MaterialSemantics.UsesTenZeroRequests(guid);

        // Either pass can require cutoff binarization. Check the second
        // selector even on a main request, as the shared capture does.
        internal static MaterialEvidenceRequest PoiyomiPredicate(Material material, bool twoPass) =>
            PoiyomiMaterialSemantics.AlphaPredicateRequestFor(
                PoiyomiMaterialSemantics.IsCutoutPreset(ReadMode(material, PoiyomiProperties.Mode)) ||
                PoiyomiMaterialSemantics.IsCutoutPreset(ReadMode(material, PoiyomiProperties.TwoPassMode)),
                twoPass);

        internal static MaterialEvidenceRequest Poiyomi100Predicate(Material material, bool twoPass) =>
            Poiyomi100MaterialSemantics.AlphaPredicateRequestFor(
                Poiyomi100MaterialSemantics.IsCutoutPreset(ReadMode(material, Poiyomi100Properties.Mode)) ||
                Poiyomi100MaterialSemantics.IsCutoutPreset(ReadMode(material, Poiyomi100Properties.TwoPassMode)),
                twoPass);

        private static float? ReadMode(Material material, string property) =>
            material != null && material.HasProperty(property) ? material.GetFloat(property) : (float?)null;

        internal static CapturedMaterialEvidence Capture(
            Material material,
            MaterialEvidenceRequest request,
            MaterialEvidenceRequest predicate = null)
        {
            RequireAnalyzableMaterial(material);
            return UnityMaterialEvidenceCapture.CaptureOne(material, request, predicate);
        }

        private static void RequireAnalyzableMaterial(Material material)
        {
            if (ReferenceEquals(material, null))
            {
                throw new ArgumentNullException(nameof(material));
            }

            // Unity's overloaded equality reports a destroyed object as null.
            if (material == null)
            {
                throw new ArgumentException(
                    "The material has been destroyed and cannot be analyzed.",
                    nameof(material));
            }

            if (material.shader == null)
            {
                throw new ArgumentException(
                    "The material has no shader and cannot be analyzed.",
                    nameof(material));
            }
        }
    }
}
