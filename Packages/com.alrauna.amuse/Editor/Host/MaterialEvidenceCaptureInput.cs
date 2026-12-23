using UnityEngine;
using Alrauna.Amuse.Editor.Core.Evidence;

namespace Alrauna.Amuse.Editor.Host
{
    internal readonly struct MaterialEvidenceCaptureInput
    {
        internal Material SourceMaterial { get; }

        /// <summary>The schema this capture gathers: in the closed batch
        /// path, the union of every admitted family's request, so one
        /// capture serves all readers.</summary>
        internal MaterialEvidenceRequest Request { get; }

        /// <summary>
        /// The source material's own family alpha request, or null when the
        /// caller captured outside the closed batch. Texture cutoff
        /// declarations are per-family predicates, so the batch union's
        /// declaration for a texture property binarizes a field only for a
        /// material whose own family declared it. Without this gate, one
        /// cutout material in a merged renderer would binarize every
        /// sibling's field for the same texture property, and the sibling's
        /// exact-alpha interpretation would read those verdict bytes as
        /// "alpha exactly one".
        /// </summary>
        internal MaterialEvidenceRequest PredicateRequest { get; }

        internal MaterialEvidenceCaptureInput(
            Material sourceMaterial,
            MaterialEvidenceRequest request)
        {
            SourceMaterial = sourceMaterial;
            Request = request;
            PredicateRequest = null;
        }

        internal MaterialEvidenceCaptureInput(
            Material sourceMaterial,
            MaterialEvidenceRequest request,
            MaterialEvidenceRequest predicateRequest)
        {
            SourceMaterial = sourceMaterial;
            Request = request;
            PredicateRequest = predicateRequest;
        }
    }
}
