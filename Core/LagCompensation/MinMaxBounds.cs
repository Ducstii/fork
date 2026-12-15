using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Mirror
{
    public struct MinMaxBounds: IEquatable<Bounds>
    {
        public Vector3 min;
        public Vector3 max;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Encapsulate(Vector3 point)
        {
            min = Vector3.Min(this.min, point);
            max = Vector3.Max(this.max, point);
        }

        public void Encapsulate(MinMaxBounds bounds)
        {
            Encapsulate(bounds.min);
            Encapsulate(bounds.max);
        }

        public static bool operator ==(MinMaxBounds lhs, Bounds rhs) =>
            lhs.min == rhs.min &&
            lhs.max == rhs.max;

        public static bool operator !=(MinMaxBounds lhs, Bounds rhs) =>
            !(lhs == rhs);

        public override bool Equals(object obj) =>
            obj is MinMaxBounds other &&
            min == other.min &&
            max == other.max;

        public bool Equals(MinMaxBounds other) =>
            min.Equals(other.min) && max.Equals(other.max);

        public bool Equals(Bounds other) =>
            min.Equals(other.min) && max.Equals(other.max);

#if UNITY_2021_3_OR_NEWER
        public override int GetHashCode() => HashCode.Combine(min, max);
#else
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 23 + min.GetHashCode();
                hash = hash * 23 + max.GetHashCode();
                return hash;
            }
        }
#endif

        public override string ToString() => $"({min}, {max})";
    }
}
