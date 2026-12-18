using System;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Semantics
{
    /// <summary>
    /// One captured property value of a merge use. A float and an int
    /// use <see cref="X"/> only, and the other components stay zero.
    /// Two values are equal when their kinds match and every component
    /// holds the same bits, so near-equal values, negative zero and
    /// NaN payloads stay distinct.
    /// </summary>
    internal readonly struct MergeValue : IEquatable<MergeValue>
    {
        internal MergeValueKind Kind { get; }
        internal float X { get; }
        internal float Y { get; }
        internal float Z { get; }
        internal float W { get; }

        internal MergeValue(
            MergeValueKind kind,
            float x,
            float y,
            float z,
            float w)
        {
            Kind = kind;
            X = x;
            Y = y;
            Z = z;
            W = w;
        }

        internal static MergeValue Float(float value)
        {
            return new MergeValue(MergeValueKind.Float, value, 0f, 0f, 0f);
        }

        internal static MergeValue Int(int value)
        {
            return new MergeValue(MergeValueKind.Int, value, 0f, 0f, 0f);
        }

        internal static MergeValue Vector(Vector4 value)
        {
            return new MergeValue(
                MergeValueKind.Vector, value.x, value.y, value.z, value.w);
        }

        public bool Equals(MergeValue other)
        {
            return Kind == other.Kind &&
                   Bits(X) == Bits(other.X) &&
                   Bits(Y) == Bits(other.Y) &&
                   Bits(Z) == Bits(other.Z) &&
                   Bits(W) == Bits(other.W);
        }

        public override bool Equals(object obj)
        {
            return obj is MergeValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Kind;
                hash = (hash * 397) ^ Bits(X);
                hash = (hash * 397) ^ Bits(Y);
                hash = (hash * 397) ^ Bits(Z);
                hash = (hash * 397) ^ Bits(W);
                return hash;
            }
        }

        public static bool operator ==(MergeValue left, MergeValue right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(MergeValue left, MergeValue right)
        {
            return !left.Equals(right);
        }

        private static int Bits(float value)
        {
            return BitConverter.SingleToInt32Bits(value);
        }
    }
}
