using System.Collections.Generic;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Core.Analysis
{
    internal enum TriangleAlphaOutcome
    {
        ProvenOpaque,
        MustRemainTransparent,
        Unknown
    }

    internal readonly struct TriangleAlphaInput
    {
        internal Vector3 Position0 { get; }
        internal Vector3 Position1 { get; }
        internal Vector3 Position2 { get; }
        internal bool HasUv0 { get; }
        internal Vector2 Uv0 { get; }
        internal Vector2 Uv1 { get; }
        internal Vector2 Uv2 { get; }

        private readonly IReadOnlyList<IReadOnlyList<Vector2>> _extraUvSets;
        private readonly int _indexA;
        private readonly int _indexB;
        private readonly int _indexC;

        private TriangleAlphaInput(
            Vector3 position0,
            Vector3 position1,
            Vector3 position2,
            bool hasUv0,
            Vector2 uv0,
            Vector2 uv1,
            Vector2 uv2,
            IReadOnlyList<IReadOnlyList<Vector2>> extraUvSets,
            int indexA,
            int indexB,
            int indexC)
        {
            Position0 = position0;
            Position1 = position1;
            Position2 = position2;
            HasUv0 = hasUv0;
            Uv0 = uv0;
            Uv1 = uv1;
            Uv2 = uv2;
            _extraUvSets = extraUvSets;
            _indexA = indexA;
            _indexB = indexB;
            _indexC = indexC;
        }

        /// <summary>
        /// Selects one UV channel's three vertex coordinates. Channel zero is
        /// the copied uv0 triplet; channels one to three read the extra sets
        /// at this triangle's vertex indices. A channel the mesh does not
        /// carry answers false, which the resolution classifies as Unknown.
        /// </summary>
        internal bool TryGetUvSet(
            int channel,
            out Vector2 a,
            out Vector2 b,
            out Vector2 c)
        {
            if (channel == 0)
            {
                if (!HasUv0)
                {
                    a = default;
                    b = default;
                    c = default;
                    return false;
                }

                a = Uv0;
                b = Uv1;
                c = Uv2;
                if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c))
                {
                    a = default;
                    b = default;
                    c = default;
                    return false;
                }

                return true;
            }

            var index = channel - 1;
            if (_extraUvSets == null ||
                index < 0 ||
                index >= _extraUvSets.Count ||
                _extraUvSets[index] == null)
            {
                a = default;
                b = default;
                c = default;
                return false;
            }

            var uvList = _extraUvSets[index];
            if ((uint)_indexA >= (uint)uvList.Count ||
                (uint)_indexB >= (uint)uvList.Count ||
                (uint)_indexC >= (uint)uvList.Count)
            {
                a = default;
                b = default;
                c = default;
                return false;
            }

            a = uvList[_indexA];
            b = uvList[_indexB];
            c = uvList[_indexC];
            if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c))
            {
                a = default;
                b = default;
                c = default;
                return false;
            }

            return true;
        }

        private static bool IsFinite(Vector2 value)
        {
            return !float.IsNaN(value.x) &&
                   !float.IsInfinity(value.x) &&
                   !float.IsNaN(value.y) &&
                   !float.IsInfinity(value.y);
        }

        /// <summary>
        /// Attaches the mesh's extra UV channel arrays and this triangle's
        /// vertex indices, so a layer mapping naming uv1 to uv3 selects its
        /// channel without copying. The arrays are the snapshot's own; the
        /// input never mutates them.
        /// </summary>
        internal TriangleAlphaInput WithChannels(
            IReadOnlyList<IReadOnlyList<Vector2>> extraUvSets,
            int indexA,
            int indexB,
            int indexC)
        {
            return new TriangleAlphaInput(
                Position0, Position1, Position2,
                HasUv0, Uv0, Uv1, Uv2,
                extraUvSets, indexA, indexB, indexC);
        }

        private TriangleAlphaInput(
            Vector3 position0,
            Vector3 position1,
            Vector3 position2,
            bool hasUv0,
            Vector2 uv0,
            Vector2 uv1,
            Vector2 uv2)
            : this(
                position0, position1, position2,
                hasUv0, uv0, uv1, uv2,
                null, 0, 0, 0)
        {
        }

        internal static TriangleAlphaInput WithUv0(
            Vector3 position0,
            Vector3 position1,
            Vector3 position2,
            Vector2 uv0,
            Vector2 uv1,
            Vector2 uv2)
        {
            return new TriangleAlphaInput(
                position0,
                position1,
                position2,
                true,
                uv0,
                uv1,
                uv2);
        }

        internal static TriangleAlphaInput MissingUv0(
            Vector3 position0,
            Vector3 position1,
            Vector3 position2)
        {
            return new TriangleAlphaInput(
                position0,
                position1,
                position2,
                false,
                default,
                default,
                default);
        }
    }
}
