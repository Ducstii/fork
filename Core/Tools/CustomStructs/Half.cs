// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;

namespace System
{
    [StructLayout(LayoutKind.Sequential)]
    public readonly struct Half
        : IComparable,
          IComparable<Half>,
          IEquatable<Half>
    {
        private const NumberStyles DefaultParseStyle = NumberStyles.Float | NumberStyles.AllowThousands;

        internal const ushort SignMask = 0x8000;
        internal const int SignShift = 15;
        internal const byte ShiftedSignMask = SignMask >> SignShift;

        internal const ushort BiasedExponentMask = 0x7C00;
        internal const int BiasedExponentShift = 10;
        internal const int BiasedExponentLength = 5;
        internal const byte ShiftedBiasedExponentMask = BiasedExponentMask >> BiasedExponentShift;

        internal const ushort TrailingSignificandMask = 0x03FF;

        internal const byte MinSign = 0;
        internal const byte MaxSign = 1;

        internal const byte MinBiasedExponent = 0x00;
        internal const byte MaxBiasedExponent = 0x1F;

        internal const byte ExponentBias = 15;

        internal const sbyte MinExponent = -14;
        internal const sbyte MaxExponent = +15;

        internal const ushort MinTrailingSignificand = 0x0000;
        internal const ushort MaxTrailingSignificand = 0x03FF;

        internal const int TrailingSignificandLength = 10;
        internal const int SignificandLength = TrailingSignificandLength + 1;

        private const ushort PositiveZeroBits = 0x0000;
        private const ushort NegativeZeroBits = 0x8000;

        private const ushort EpsilonBits = 0x0001;

        private const ushort PositiveInfinityBits = 0x7C00;
        private const ushort NegativeInfinityBits = 0xFC00;

        private const ushort PositiveQNaNBits = 0x7E00;
        private const ushort NegativeQNaNBits = 0xFE00;

        private const ushort MinValueBits = 0xFBFF;
        private const ushort MaxValueBits = 0x7BFF;

        private const ushort PositiveOneBits = 0x3C00;
        private const ushort NegativeOneBits = 0xBC00;

        private const ushort SmallestNormalBits = 0x0400;

        private const ushort EBits = 0x4170;
        private const ushort PiBits = 0x4248;
        private const ushort TauBits = 0x4648;

        public static Half Epsilon => new Half(EpsilonBits);

        public static Half PositiveInfinity => new Half(PositiveInfinityBits);

        public static Half NegativeInfinity => new Half(NegativeInfinityBits);

        public static Half NaN => new Half(NegativeQNaNBits);

        public static Half MinValue => new Half(MinValueBits);

        public static Half MaxValue => new Half(MaxValueBits);

        internal readonly ushort _value;

        internal Half(ushort value)
        {
            _value = value;
        }

        private Half(bool sign, ushort exp, ushort sig) => _value = (ushort)(((sign ? 1 : 0) << SignShift) + (exp << BiasedExponentShift) + sig);

        internal byte BiasedExponent
        {
            get
            {
                ushort bits = _value;
                return ExtractBiasedExponentFromBits(bits);
            }
        }

        internal sbyte Exponent
        {
            get
            {
                return (sbyte)(BiasedExponent - ExponentBias);
            }
        }

        internal ushort Significand
        {
            get
            {
                return (ushort)(TrailingSignificand | ((BiasedExponent != 0) ? (1U << BiasedExponentShift) : 0U));
            }
        }

        internal ushort TrailingSignificand
        {
            get
            {
                ushort bits = _value;
                return ExtractTrailingSignificandFromBits(bits);
            }
        }

        internal static byte ExtractBiasedExponentFromBits(ushort bits)
        {
            return (byte)((bits >> BiasedExponentShift) & ShiftedBiasedExponentMask);
        }

        internal static ushort ExtractTrailingSignificandFromBits(ushort bits)
        {
            return (ushort)(bits & TrailingSignificandMask);
        }

        public static bool operator <(Half left, Half right)
        {
            if (IsNaN(left) || IsNaN(right))
            {
                return false;
            }

            bool leftIsNegative = IsNegative(left);

            if (leftIsNegative != IsNegative(right))
            {
                return leftIsNegative && !AreZero(left, right);
            }

            return (left._value != right._value) && ((left._value < right._value) ^ leftIsNegative);
        }

        public static bool operator >(Half left, Half right)
        {
            return right < left;
        }

        public static bool operator <=(Half left, Half right)
        {
            if (IsNaN(left) || IsNaN(right))
            {
                return false;
            }

            bool leftIsNegative = IsNegative(left);

            if (leftIsNegative != IsNegative(right))
            {
                return leftIsNegative || AreZero(left, right);
            }

            return (left._value == right._value) || ((left._value < right._value) ^ leftIsNegative);
        }

        public static bool operator >=(Half left, Half right)
        {
            return right <= left;
        }

        public static bool operator ==(Half left, Half right)
        {
            if (IsNaN(left) || IsNaN(right))
            {
                return false;
            }

            return (left._value == right._value) || AreZero(left, right);
        }

        public static bool operator !=(Half left, Half right)
        {
            return !(left == right);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsFinite(Half value)
        {
            uint bits = value._value;
            return (~bits & PositiveInfinityBits) != 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsInfinity(Half value)
        {
            uint bits = value._value;
            return (bits & ~SignMask) == PositiveInfinityBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNaN(Half value)
        {
            uint bits = value._value;
            return (bits & ~SignMask) > PositiveInfinityBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsNaNOrZero(Half value)
        {
            uint bits = value._value;
            return ((bits - 1) & ~SignMask) >= PositiveInfinityBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNegative(Half value)
        {
            return (short)(value._value) < 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNegativeInfinity(Half value)
        {
            return value._value == NegativeInfinityBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsNormal(Half value)
        {
            uint bits = value._value;
            return (ushort)((bits & ~SignMask) - SmallestNormalBits) < (PositiveInfinityBits - SmallestNormalBits);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsPositiveInfinity(Half value)
        {
            return value._value == PositiveInfinityBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsSubnormal(Half value)
        {
            uint bits = value._value;
            return (ushort)((bits & ~SignMask) - 1) < MaxTrailingSignificand;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsZero(Half value)
        {
            uint bits = value._value;
            return (bits & ~SignMask) == 0;
        }

        private static bool AreZero(Half left, Half right)
        {
            return ((left._value | right._value) & ~SignMask) == 0;
        }

        public int CompareTo(object obj)
        {
            if (obj is Half other)
            {
                return CompareTo(other);
            }
            return (obj is null) ? 1 : throw new ArgumentException("SR.Arg_MustBeHalf");
        }

        public int CompareTo(Half other)
        {
            if (this < other)
            {
                return -1;
            }

            if (this > other)
            {
                return 1;
            }

            if (this == other)
            {
                return 0;
            }

            if (IsNaN(this))
            {
                return IsNaN(other) ? 0 : -1;
            }

            return 1;
        }

        public override bool Equals(object obj)
        {
            return (obj is Half other) && Equals(other);
        }

        public bool Equals(Half other)
        {
            return _value == other._value
                || AreZero(this, other)
                || (IsNaN(this) && IsNaN(other));
        }

        public override int GetHashCode()
        {
            uint bits = _value;

            if (IsNaNOrZero(this))
            {
                bits &= PositiveInfinityBits;
            }

            return (int)bits;
        }

        public override string ToString()
        {
            return ((float)this).ToString();
        }

        public static explicit operator Half(char value) => (Half)(float)value;

        public static explicit operator Half(decimal value) => (Half)(float)value;

        public static explicit operator Half(short value) => (Half)(float)value;

        public static explicit operator Half(int value) => (Half)(float)value;

        public static explicit operator Half(long value) => (Half)(float)value;

        public static explicit operator Half(float value)
        {
            return new Half(Mathf.FloatToHalf(value));
        }

        public static explicit operator Half(ushort value) => (Half)(float)value;

        public static explicit operator Half(uint value) => (Half)(float)value;

        public static explicit operator Half(ulong value) => (Half)(float)value;

        public static explicit operator byte(Half value) => (byte)(float)value;

        public static explicit operator char(Half value) => (char)(float)value;

        public static explicit operator decimal(Half value) => (decimal)(float)value;

        public static explicit operator short(Half value) => (short)(float)value;

        public static explicit operator int(Half value) => (int)(float)value;

        public static explicit operator long(Half value) => (long)(float)value;

        public static explicit operator sbyte(Half value) => (sbyte)(float)value;

        public static explicit operator ushort(Half value) => (ushort)(float)value;

        public static explicit operator uint(Half value) => (uint)(float)value;

        public static explicit operator ulong(Half value) => (ulong)(float)value;

        public static implicit operator Half(byte value) => (Half)(float)value;

        public static implicit operator Half(sbyte value) => (Half)(float)value;

        public static explicit operator float(Half value)
        {
            return Mathf.HalfToFloat(value._value);
        }

        internal static Half Negate(Half value)
        {
            return IsNaN(value) ? value : new Half((ushort)(value._value ^ SignMask));
        }

        public static Half operator +(Half left, Half right) => (Half)((float)left + (float)right);

        public static Half operator --(Half value)
        {
            var tmp = (float)value;
            --tmp;
            return (Half)tmp;
        }

        public static Half operator /(Half left, Half right) => (Half)((float)left / (float)right);

        public static Half Exp(Half x) => (Half)Math.Exp((float)x);

        public static Half Ceiling(Half x) => (Half)Math.Ceiling((float)x);

        public static Half Floor(Half x) => (Half)Math.Floor((float)x);

        public static Half Round(Half x) => (Half)Math.Round((float)x);

        public static Half Round(Half x, int digits) => (Half)Math.Round((float)x, digits);

        public static Half Round(Half x, MidpointRounding mode) => (Half)Math.Round((float)x, mode);

        public static Half Round(Half x, int digits, MidpointRounding mode) => (Half)Math.Round((float)x, digits, mode);

        public static Half Truncate(Half x) => (Half)Math.Truncate((float)x);

        public static Half E => new Half(EBits);

        public static Half Pi => new Half(PiBits);

        public static Half Tau => new Half(TauBits);

        public static Half NegativeZero => new Half(NegativeZeroBits);

        public static Half Atan2(Half y, Half x) => (Half)Math.Atan2((float)y, (float)x);

        public static Half Lerp(Half value1, Half value2, Half amount) => (Half)Mathf.Lerp((float)value1, (float)value2, (float)amount);

        public static Half Cosh(Half x) => (Half)Math.Cosh((float)x);

        public static Half Sinh(Half x) => (Half)Math.Sinh((float)x);

        public static Half Tanh(Half x) => (Half)Math.Tanh((float)x);

        public static Half operator ++(Half value)
        {
            var tmp = (float)value;
            ++tmp;
            return (Half)tmp;
        }

        public static Half Log(Half x) => (Half)Math.Log((float)x);

        public static Half Log(Half x, Half newBase) => (Half)Math.Log((float)x, (float)newBase);

        public static Half operator %(Half left, Half right) => (Half)((float)left % (float)right);

        public static Half MultiplicativeIdentity => new Half(PositiveOneBits);

        public static Half operator *(Half left, Half right) => (Half)((float)left * (float)right);

        public static Half Clamp(Half value, Half min, Half max) => (Half)Mathf.Clamp((float)value, (float)min, (float)max);

        public static Half CopySign(Half value, Half sign)
        {
            uint xbits = value._value;
            uint ybits = sign._value;

            return new Half((ushort)((xbits & ~SignMask) | (ybits & SignMask)));
        }

        public static Half Max(Half x, Half y) => (Half)Math.Max((float)x, (float)y);

        public static Half MaxNumber(Half x, Half y)
        {
            if (x != y)
            {
                if (!IsNaN(y))
                {
                    return y < x ? x : y;
                }

                return x;
            }

            return IsNegative(y) ? x : y;
        }

        public static Half Min(Half x, Half y) => (Half)Math.Min((float)x, (float)y);

        public static Half MinNumber(Half x, Half y)
        {
            if (x != y)
            {
                if (!IsNaN(y))
                {
                    return x < y ? x : y;
                }

                return x;
            }

            return IsNegative(x) ? x : y;
        }

        public static int Sign(Half value)
        {
            if (IsNaN(value))
            {
                throw new ArithmeticException("SR.Arithmetic_NaN");
            }

            if (IsZero(value))
            {
                return 0;
            }
            else if (IsNegative(value))
            {
                return -1;
            }

            return +1;
        }

        public static Half One => new Half(PositiveOneBits);

        public static Half Zero => new Half(PositiveZeroBits);

        public static Half Abs(Half value) => new Half((ushort)(value._value & ~SignMask));

        public static bool IsPositive(Half value) => (short)(value._value) >= 0;

        public static bool IsRealNumber(Half value)
        {
#pragma warning disable CS1718
            return value == value;
#pragma warning restore CS1718
        }

        public static Half Pow(Half x, Half y) => (Half)Math.Pow((float)x, (float)y);

        public static Half Sqrt(Half x) => (Half)Math.Sqrt((float)x);

        public static Half NegativeOne => new Half(NegativeOneBits);

        public static Half operator -(Half left, Half right) => (Half)((float)left - (float)right);

        public static Half Acos(Half x) => (Half)Math.Acos((float)x);

        public static Half Asin(Half x) => (Half)Math.Asin((float)x);

        public static Half Atan(Half x) => (Half)Math.Atan((float)x);

        public static Half Cos(Half x) => (Half)Math.Cos((float)x);

        public static Half Sin(Half x) => (Half)Math.Sin((float)x);

        public static Half Tan(Half x) => (Half)Math.Tan((float)x);

        public static Half operator -(Half value) => (Half)(-(float)value);

        public static Half operator +(Half value) => value;
    }
}
