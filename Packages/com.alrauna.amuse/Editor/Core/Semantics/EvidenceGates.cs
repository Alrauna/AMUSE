using System.Collections.Generic;
using Alrauna.Amuse.Editor.Core.Evidence;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Semantics
{
    /// <summary>
    /// Shared gates for captured material evidence, scalar and vector values,
    /// and conversion eligibility schemas.
    /// </summary>
    internal static class EvidenceGates
    {
        /// <summary>
        /// Returns the first property that fails the exact-off gate — absent
        /// from the capture, non-finite, or not exactly zero — or null when
        /// every property proves off.
        /// </summary>
        internal static string FirstFailedZeroGate(
            CapturedMaterialEvidence evidence,
            params string[] properties)
        {
            foreach (var property in properties)
            {
                if (!evidence.TryGetScalar(property, out var value) ||
                    !IsFinite(value) || value != 0f)
                {
                    return property;
                }
            }

            return null;
        }

        /// <summary>
        /// Reads a strictly binary (0 or 1) float flag off a captured
        /// evidence snapshot. An absent, non-finite, or non-binary capture
        /// cannot be read as a proven on/off state.
        /// </summary>
        internal static bool TryReadBinary(
            CapturedMaterialEvidence evidence,
            string property,
            out bool isSet)
        {
            isSet = false;
            if (!evidence.TryGetScalar(property, out var value) ||
                !IsFinite(value) || (value != 0f && value != 1f))
            {
                return false;
            }

            isSet = value == 1f;
            return true;
        }

        internal static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        internal static bool IsFinite(Vector2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        internal static bool IsFinite(Vector4 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) &&
                   IsFinite(value.z) && IsFinite(value.w);
        }

        /// <summary>
        /// Concatenates a target recipe schema and a family's source schema
        /// into the one fixed property order the finiteness sweep and the
        /// conversion reads index by. One definition, so the properties
        /// captured for a family and the properties its conversion decision
        /// reads cannot drift apart.
        /// </summary>
        internal static string[] BuildEligibilitySchema(
            IReadOnlyCollection<string> recipeSchema,
            string[] sourceSchema)
        {
            var schema = new string[recipeSchema.Count + sourceSchema.Length];
            var index = 0;
            foreach (var property in recipeSchema)
            {
                schema[index++] = property;
            }

            foreach (var property in sourceSchema)
            {
                schema[index++] = property;
            }

            return schema;
        }
    }
}
