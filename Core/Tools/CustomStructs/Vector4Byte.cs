#pragma warning disable CS0659
#pragma warning disable CS0661

using System;
using System.Runtime.CompilerServices;

namespace Mirror
{
    public struct Vector4Byte
    {
        public byte x;
        public byte y;
        public byte z;
        public byte w;

        public static readonly Vector4Byte zero = new Vector4Byte(0, 0, 0, 0);
        public static readonly Vector4Byte one = new Vector4Byte(1, 1, 1, 1);

        public Vector4Byte(byte x, byte y, byte z, byte w)
        {
            this.x = x;
            this.y = y;
            this.z = z;
            this.w = w;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4Byte operator +(Vector4Byte a, Vector4Byte b) =>
            new Vector4Byte((byte)(a.x + b.x), (byte)(a.y + b.y), (byte)(a.z + b.z), (byte)(a.w + b.w));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4Byte operator -(Vector4Byte a, Vector4Byte b) =>
            new Vector4Byte((byte)(a.x - b.x), (byte)(a.y - b.y), (byte)(a.z - b.z), (byte)(a.w - b.w));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4Byte operator *(Vector4Byte a, byte n) =>
            new Vector4Byte((byte)(a.x * n), (byte)(a.y * n), (byte)(a.z * n), (byte)(a.w * n));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static Vector4Byte operator *(byte n, Vector4Byte a) =>
            new Vector4Byte((byte)(a.x * n), (byte)(a.y * n), (byte)(a.z * n), (byte)(a.w * n));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(Vector4Byte a, Vector4Byte b) =>
            a.x == b.x &&
            a.y == b.y &&
            a.z == b.z &&
            a.w == b.w;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(Vector4Byte a, Vector4Byte b) => !(a == b);

        public byte this[int index]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                switch (index)
                {
                    case 0: return x;
                    case 1: return y;
                    case 2: return z;
                    case 3: return w;
                    default: throw new IndexOutOfRangeException($"Vector4Byte[{index}] out of range.");
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                switch (index)
                {
                    case 0:
                        x = value;
                        break;
                    case 1:
                        y = value;
                        break;
                    case 2:
                        z = value;
                        break;
                    case 3:
                        w = value;
                        break;
                    default: throw new IndexOutOfRangeException($"Vector4Byte[{index}] out of range.");
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override string ToString() => $"({x} {y} {z} {w})";

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(Vector4Byte other) =>
            x == other.x && y == other.y && z == other.z && w == other.w;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override bool Equals(object other) =>
            other is Vector4Byte vector4 && Equals(vector4);

#if UNITY_2021_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode() => HashCode.Combine(x, y, z, w);
#endif
    }
}