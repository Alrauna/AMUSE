using System;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Analysis
{
    internal static class TriangleAlphaBatch
    {
        internal static TriangleAlphaOutcome[] IntersectResolvedOutcomes(
            IReadOnlyList<int> indices,
            IReadOnlyList<Vector3> positions,
            IReadOnlyList<Vector2> uv,
            IReadOnlyList<AlphaResolution> resolutions,
            IReadOnlyList<IReadOnlyList<Vector2>> extraUvSets,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var perResolution = new List<TriangleAlphaOutcome[]>(resolutions.Count);
            foreach (var resolution in resolutions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                perResolution.Add(Classify(
                    indices, positions, uv, resolution, extraUvSets, cancellationToken));
            }

            return IntersectOutcomes(perResolution);
        }

        /// <summary>
        /// One outcome per triangle, in source order. A refused resolution
        /// yields Unknown without consulting geometry, because a refusal has no
        /// triangle outcome at all.
        /// <para>
        /// Unavailable UV0 — a mesh with no UV channel, or a triangle with a
        /// non-finite UV — is passed on as
        /// <see cref="TriangleAlphaInput.MissingUv0"/> rather than pre-empted as
        /// Unknown, so the resolution decides: a constant alpha of one is still
        /// proven, and only an equation that genuinely samples a texture becomes
        /// Unknown. Missing knowledge invalidates only what depends on it.
        /// </para>
        /// <para>
        /// A non-finite position is the one asymmetry: TriangleAlphaInput has no
        /// "positions unavailable" form and AlphaResolution does not expose
        /// whether it is uniform, so such a triangle is Unknown even under a
        /// resolution that would never have looked at geometry. That is a false
        /// negative on malformed data, which is the acceptable direction.
        /// </para>
        /// </summary>
        internal static TriangleAlphaOutcome[] Classify(
            IReadOnlyList<int> indices,
            IReadOnlyList<Vector3> positions,
            IReadOnlyList<Vector2> uv,
            AlphaResolution resolution,
            IReadOnlyList<IReadOnlyList<Vector2>> extraUvSets,
            CancellationToken cancellationToken = default)
        {
            var triangleCount = indices.Count / 3;
            if (!resolution.IsResolved)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return UnprovenOutcomes(triangleCount);
            }

            var outcomes = new TriangleAlphaOutcome[triangleCount];
            for (var triangle = 0; triangle < outcomes.Length; triangle++)
            {
                if ((triangle & 1023) == 0 && cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }
                var a = indices[triangle * 3];
                var b = indices[triangle * 3 + 1];
                var c = indices[triangle * 3 + 2];

                if (!IsFinite(positions[a]) ||
                    !IsFinite(positions[b]) ||
                    !IsFinite(positions[c]))
                {
                    outcomes[triangle] = TriangleAlphaOutcome.Unknown;
                    continue;
                }

                var uvAvailable = uv != null &&
                                  IsFinite(uv[a]) &&
                                  IsFinite(uv[b]) &&
                                  IsFinite(uv[c]);

                var input = uvAvailable
                    ? TriangleAlphaInput.WithUv0(
                        positions[a], positions[b], positions[c],
                        uv[a], uv[b], uv[c])
                    : TriangleAlphaInput.MissingUv0(
                        positions[a], positions[b], positions[c]);
                input = input.WithChannels(extraUvSets, a, b, c);

                outcomes[triangle] = resolution.Classify(input);
            }

            return outcomes;
        }

        /// <summary>
        /// The proof intersection across every distinct admitted material
        /// state, one input array per state, all classifying the same ordered
        /// triangle set. A triangle is <c>ProvenOpaque</c> only when every
        /// state proves it opaque and <c>MustRemainTransparent</c> only when
        /// every state agrees on that; any disagreement — including agreement
        /// on a definite outcome spoiled by a single Unknown — is Unknown.
        /// This is consensus, not a severity ranking: no outcome outranks
        /// another, and nothing survives that one admitted state contradicts.
        /// <para>
        /// An empty outer list is a programming defect, not an unsupported
        /// input, and throws. Universal quantification over no states is
        /// vacuously true, so returning here would prove every triangle opaque
        /// under no evidence at all — the false-positive direction. Task 20's
        /// <c>DistinctResolutions</c> deliberately preserves an empty set so
        /// that this layer, and only this layer, rejects it.
        /// </para>
        /// <para>
        /// Nonempty states classifying zero triangles is a different thing
        /// entirely and is not a defect: an empty submesh is accepted upstream,
        /// and intersecting over an empty triangle domain yields no outcomes.
        /// </para>
        /// <para>
        /// Arrays of differing length mean the states did not classify the same
        /// triangles, so nothing can be intersected index-wise. Truncating,
        /// padding, or filling the gap with Unknown would each answer a
        /// question about triangles no caller established, so it throws.
        /// </para>
        /// <para>
        /// Duplicate inputs are harmless — intersection is idempotent, so
        /// under-deduplication upstream costs a pass and never a proof — and
        /// this method deliberately contains no equivalence heuristic of its
        /// own. The result is always freshly allocated; a single state is
        /// intersection with nothing, so its outcomes pass through by value
        /// without the caller receiving an alias of its input.
        /// </para>
        /// </summary>
        internal static TriangleAlphaOutcome[] IntersectOutcomes(
            IReadOnlyList<TriangleAlphaOutcome[]> perResolutionOutcomes)
        {
            if (perResolutionOutcomes == null)
            {
                throw new ArgumentNullException(nameof(perResolutionOutcomes));
            }

            if (perResolutionOutcomes.Count == 0)
            {
                throw new ArgumentException(
                    "Intersecting no admitted states would prove every " +
                    "triangle opaque by vacuous truth.",
                    nameof(perResolutionOutcomes));
            }

            // A missing array and a differing length are distinct defects and
            // are reported as such: a state that classified zero triangles is
            // legal, so "no outcomes" must never be how a null array reads.
            const string missing = "An admitted state supplied no outcome array.";
            var first = perResolutionOutcomes[0];
            if (first == null)
            {
                throw new ArgumentException(
                    missing, nameof(perResolutionOutcomes));
            }

            var triangleCount = first.Length;
            for (var state = 1; state < perResolutionOutcomes.Count; state++)
            {
                var outcomes = perResolutionOutcomes[state];
                if (outcomes == null)
                {
                    throw new ArgumentException(
                        missing, nameof(perResolutionOutcomes));
                }

                if (outcomes.Length != triangleCount)
                {
                    throw new ArgumentException(
                        "Every admitted state must classify the same ordered " +
                        "triangle set.",
                        nameof(perResolutionOutcomes));
                }
            }

            var intersected = new TriangleAlphaOutcome[triangleCount];
            for (var triangle = 0; triangle < triangleCount; triangle++)
            {
                // Accumulating the two definite outcomes separately, rather
                // than carrying the first state's answer forward as a
                // candidate, keeps an unexpected enum value out of the proof:
                // it agrees with neither quantifier and falls through to
                // Unknown instead of being preserved as consensus.
                var allOpaque = true;
                var allTransparent = true;
                for (var state = 0; state < perResolutionOutcomes.Count; state++)
                {
                    var outcome = perResolutionOutcomes[state][triangle];
                    allOpaque &= outcome == TriangleAlphaOutcome.ProvenOpaque;
                    allTransparent &=
                        outcome == TriangleAlphaOutcome.MustRemainTransparent;
                }

                intersected[triangle] = allOpaque
                    ? TriangleAlphaOutcome.ProvenOpaque
                    : allTransparent
                        ? TriangleAlphaOutcome.MustRemainTransparent
                        : TriangleAlphaOutcome.Unknown;
            }

            return intersected;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Vector2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        // A refusal provides no evidence. The enum default is ProvenOpaque,
        // so every entry must be written even when no state was admitted.
        internal static TriangleAlphaOutcome[] UnprovenOutcomes(int triangleCount)
        {
            var outcomes = new TriangleAlphaOutcome[triangleCount];
            Array.Fill(outcomes, TriangleAlphaOutcome.Unknown);
            return outcomes;
        }
    }
}
