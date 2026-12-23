#if NET7_0_OR_GREATER
using System;
using System.Globalization;
using System.Numerics;

namespace FullNumerics
{
    // Generic math (.NET 7+; the members that need no .NET 7 type are in FullInt.Api.cs, on
    // every framework): FullInt is an IBinaryInteger and an ISignedNumber, as BigInteger, so
    // code written for T : INumber<T> / IBinaryInteger<T> takes it. The bit operations of an
    // unbounded integer work on the shortest two's complement form in 64-bit words (BigInteger:
    // 32-bit words, so LeadingZeroCount, PopCount of a negative value, >>> and the rotations can
    // differ from BigInteger's; the values of every arithmetic operation are the same).
    public sealed partial class FullInt : IBinaryInteger<FullInt>, ISignedNumber<FullInt>
    {
        // ---- identities, classification ----

        static FullInt ISignedNumber<FullInt>.NegativeOne => MinusOne;
        static int INumberBase<FullInt>.Radix => 2;
        static FullInt IAdditiveIdentity<FullInt, FullInt>.AdditiveIdentity => Zero;
        static FullInt IMultiplicativeIdentity<FullInt, FullInt>.MultiplicativeIdentity => One;
        static FullInt IBinaryNumber<FullInt>.AllBitsSet => MinusOne;

        static bool INumberBase<FullInt>.IsCanonical(FullInt value) => true;
        static bool INumberBase<FullInt>.IsComplexNumber(FullInt value) => false;
        static bool INumberBase<FullInt>.IsFinite(FullInt value) => true;
        static bool INumberBase<FullInt>.IsImaginaryNumber(FullInt value) => false;
        static bool INumberBase<FullInt>.IsInfinity(FullInt value) => false;
        static bool INumberBase<FullInt>.IsInteger(FullInt value) => true;
        static bool INumberBase<FullInt>.IsNaN(FullInt value) => false;
        static bool INumberBase<FullInt>.IsNegative(FullInt value) => value.IsNegative;
        static bool INumberBase<FullInt>.IsNegativeInfinity(FullInt value) => false;
        static bool INumberBase<FullInt>.IsNormal(FullInt value) => !value.IsZero;
        static bool INumberBase<FullInt>.IsPositiveInfinity(FullInt value) => false;
        static bool INumberBase<FullInt>.IsRealNumber(FullInt value) => true;
        static bool INumberBase<FullInt>.IsSubnormal(FullInt value) => false;
        static bool INumberBase<FullInt>.IsZero(FullInt value) => value.IsZero;
        static int INumber<FullInt>.Sign(FullInt value) => value.Sign;

        static FullInt INumberBase<FullInt>.MaxMagnitudeNumber(FullInt x, FullInt y) => MaxMagnitude(x, y);
        static FullInt INumberBase<FullInt>.MinMagnitudeNumber(FullInt x, FullInt y) => MinMagnitude(x, y);
        // the interface defaults hand back an argument object: copies, as Max and Min
        static FullInt INumber<FullInt>.MaxNumber(FullInt x, FullInt y) => Max(x, y);
        static FullInt INumber<FullInt>.MinNumber(FullInt x, FullInt y) => Min(x, y);

        // ---- bytes (IBinaryInteger) ----

        int IBinaryInteger<FullInt>.GetByteCount() => GetByteCount();
        int IBinaryInteger<FullInt>.GetShortestBitLength() => (int)Math.Min(int.MaxValue, GetBitLength() + (IsNegative ? 1 : 0));
        bool IBinaryInteger<FullInt>.TryWriteLittleEndian(Span<byte> destination, out int bytesWritten) => TryWriteBytes(destination, out bytesWritten);
        bool IBinaryInteger<FullInt>.TryWriteBigEndian(Span<byte> destination, out int bytesWritten) => TryWriteBytes(destination, out bytesWritten, isBigEndian: true);

        static bool IBinaryInteger<FullInt>.TryReadLittleEndian(ReadOnlySpan<byte> source, bool isUnsigned, out FullInt value)
        {
            value = new FullInt(source, isUnsigned);
            return true;
        }

        static bool IBinaryInteger<FullInt>.TryReadBigEndian(ReadOnlySpan<byte> source, bool isUnsigned, out FullInt value)
        {
            value = new FullInt(source, isUnsigned, isBigEndian: true);
            return true;
        }

        // ---- the 128-bit integers ----

        public static implicit operator FullInt(Int128 value)
        {
            bool negative = value < 0;
            UInt128 m = negative ? (UInt128)(-(value + 1)) + 1 : (UInt128)value;
            return new FullInt(negative, new[] { (ulong)(m >> 64), (ulong)m });
        }

        public static implicit operator FullInt(UInt128 value) => new FullInt(false, new[] { (ulong)(value >> 64), (ulong)value });

        // the low 128 bits of the two's complement form (a wrap, as a cast of a wider integer)
        private UInt128 Low128()
        {
            var w = _value;
            ulong lo = w[w.Length - 1];
            ulong hi = w.Length > 1 ? w[w.Length - 2] : 0;
            var m = new UInt128(hi, lo);
            return IsNegative ? 0 - m : m;
        }

        public static explicit operator Int128(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value < Int128.MinValue || value > Int128.MaxValue) throw new OverflowException("The value does not fit in an Int128.");
            return (Int128)value.Low128();
        }

        public static explicit operator UInt128(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            if (value.IsNegative || value > UInt128.MaxValue) throw new OverflowException("The value does not fit in a UInt128.");
            return value.Low128();
        }

        public static explicit operator Half(FullInt value)
        {
            ThrowIfNull(value, nameof(value));
            // Half ends below 2^16: a longer value is an infinity; a shorter one is exact in an
            // int and a float, so float -> Half is the one rounding
            if (value.MagnitudeBitLength() > 17) return value.IsNegative ? Half.NegativeInfinity : Half.PositiveInfinity;
            return (Half)(float)(long)value;
        }
        public static explicit operator FullInt(Half value) => (FullInt)(double)value;

        // ---- conversions of generic math (CreateChecked / CreateSaturating / CreateTruncating) ----

        private enum Mode { Checked, Saturating, Truncating }

        // public, as BigInteger's; they implement INumberBase's too: our conversions first, then
        // the other type's conversion to FullInt (a type of a library that knows FullInt)
        public static FullInt CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToChecked(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullInt.");
        }

        public static FullInt CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToSaturating(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullInt.");
        }

        public static FullInt CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToTruncating(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullInt.");
        }

        static bool INumberBase<FullInt>.TryConvertFromChecked<TOther>(TOther value, out FullInt result) => TryConvertFrom(value, out result);
        static bool INumberBase<FullInt>.TryConvertFromSaturating<TOther>(TOther value, out FullInt result) => TryConvertFrom(value, out result);
        static bool INumberBase<FullInt>.TryConvertFromTruncating<TOther>(TOther value, out FullInt result) => TryConvertFrom(value, out result);

        // every integer fits; a floating-point value is truncated toward zero (NaN and the
        // infinities throw OverflowException in each mode: an unbounded integer has no end to saturate to)
        private static bool TryConvertFrom<TOther>(TOther value, out FullInt result) where TOther : INumberBase<TOther>
        {
            if (typeof(TOther) == typeof(FullInt)) result = new FullInt((FullInt)(object)value);   // a copy: FullInt is mutable
            else if (typeof(TOther) == typeof(byte)) result = (byte)(object)value;
            else if (typeof(TOther) == typeof(sbyte)) result = (sbyte)(object)value;
            else if (typeof(TOther) == typeof(short)) result = (short)(object)value;
            else if (typeof(TOther) == typeof(ushort)) result = (ushort)(object)value;
            else if (typeof(TOther) == typeof(char)) result = (ushort)(char)(object)value;
            else if (typeof(TOther) == typeof(int)) result = (int)(object)value;
            else if (typeof(TOther) == typeof(uint)) result = (uint)(object)value;
            else if (typeof(TOther) == typeof(long)) result = (long)(object)value;
            else if (typeof(TOther) == typeof(ulong)) result = (ulong)(object)value;
            else if (typeof(TOther) == typeof(nint)) result = (long)(nint)(object)value;
            else if (typeof(TOther) == typeof(nuint)) result = (ulong)(nuint)(object)value;
            else if (typeof(TOther) == typeof(Int128)) result = (Int128)(object)value;
            else if (typeof(TOther) == typeof(UInt128)) result = (UInt128)(object)value;
            else if (typeof(TOther) == typeof(BigInteger)) result = (FullInt)(BigInteger)(object)value;
            else if (typeof(TOther) == typeof(double)) result = (FullInt)(double)(object)value;
            else if (typeof(TOther) == typeof(float)) result = (FullInt)(float)(object)value;
            else if (typeof(TOther) == typeof(Half)) result = (FullInt)(Half)(object)value;
            else if (typeof(TOther) == typeof(decimal)) result = (FullInt)(decimal)(object)value;
            else
            {
                result = null!;
                return false;
            }
            return true;
        }

        static bool INumberBase<FullInt>.TryConvertToChecked<TOther>(FullInt value, out TOther result) => TryConvertTo(value, Mode.Checked, out result);
        static bool INumberBase<FullInt>.TryConvertToSaturating<TOther>(FullInt value, out TOther result) => TryConvertTo(value, Mode.Saturating, out result);
        static bool INumberBase<FullInt>.TryConvertToTruncating<TOther>(FullInt value, out TOther result) => TryConvertTo(value, Mode.Truncating, out result);

        // value brought into [min, max] by the mode: checked throws, saturating clamps,
        // truncating keeps it (the cast of Low128 then wraps)
        private static FullInt Fit(FullInt value, FullInt min, FullInt max, Mode mode)
        {
            if (value >= min && value <= max) return value;
            if (mode == Mode.Checked) throw new OverflowException("The value is out of the range of the target type.");
            if (mode == Mode.Saturating) return value < min ? min : max;
            return value;
        }

        private static bool TryConvertTo<TOther>(FullInt value, Mode mode, out TOther result) where TOther : INumberBase<TOther>
        {
            object r;
            if (typeof(TOther) == typeof(FullInt)) r = new FullInt(value);
            else if (typeof(TOther) == typeof(byte)) r = (byte)Fit(value, byte.MinValue, byte.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(sbyte)) r = (sbyte)Fit(value, sbyte.MinValue, sbyte.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(short)) r = (short)Fit(value, short.MinValue, short.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(ushort)) r = (ushort)Fit(value, ushort.MinValue, ushort.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(char)) r = (char)(ushort)Fit(value, ushort.MinValue, ushort.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(int)) r = (int)Fit(value, int.MinValue, int.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(uint)) r = (uint)Fit(value, uint.MinValue, uint.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(long)) r = (long)Fit(value, long.MinValue, long.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(ulong)) r = (ulong)Fit(value, ulong.MinValue, ulong.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(nint)) r = (nint)Fit(value, (long)nint.MinValue, (long)nint.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(nuint)) r = (nuint)Fit(value, (ulong)nuint.MinValue, (ulong)nuint.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(Int128)) r = (Int128)Fit(value, Int128.MinValue, Int128.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(UInt128)) r = Fit(value, UInt128.MinValue, UInt128.MaxValue, mode).Low128();
            else if (typeof(TOther) == typeof(BigInteger)) r = (BigInteger)value;
            else if (typeof(TOther) == typeof(double)) r = (double)value;
            else if (typeof(TOther) == typeof(float)) r = (float)value;
            else if (typeof(TOther) == typeof(Half)) r = (Half)value;
            else if (typeof(TOther) == typeof(decimal))
            {
                var max = (FullInt)decimal.MaxValue;
                r = (decimal)(mode == Mode.Checked ? value : Fit(value, -max, max, Mode.Saturating));
            }
            else
            {
                result = default!;
                return false;
            }
            result = (TOther)r;
            return true;
        }
    }
}
#endif
