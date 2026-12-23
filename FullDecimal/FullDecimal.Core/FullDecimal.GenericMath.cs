#if NET7_0_OR_GREATER
using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;

namespace FullNumerics
{
    // Generic math (.NET 7+; design A13, Q13 at stage 10): FullDecimal is an INumber, an ISignedNumber
    // and an IFloatingPoint (as decimal), so code written for T : INumber<T> / IFloatingPoint<T> takes
    // it. The constants of IFloatingPointConstants (E, Pi, Tau) are the 19-digit values; any other
    // precision is FullDecimal.Pi(digits) / E(digits). The function interfaces (IExponentialFunctions,
    // ITrigonometricFunctions, ...) come later: they also need ExpM1, Exp10, LogP1, SinPi, Hypot and
    // friends. No IFloatingPointIeee754: no NaN, infinities or negative zero.
    public readonly partial struct FullDecimal : IFloatingPoint<FullDecimal>, ISignedNumber<FullDecimal>
    {
        // ---- identities, constants, classification ----

        static FullDecimal ISignedNumber<FullDecimal>.NegativeOne => MinusOne;
        static int INumberBase<FullDecimal>.Radix => 10;
        static FullDecimal IAdditiveIdentity<FullDecimal, FullDecimal>.AdditiveIdentity => Zero;
        static FullDecimal IMultiplicativeIdentity<FullDecimal, FullDecimal>.MultiplicativeIdentity => One;

        // literals (computing them in the type initializer cost the first use of the type up to 0.2 s);
        // a test checks them against E(19), Pi(19) and 2π rounded
        private static readonly FullDecimal s_e19 = new FullDecimal(2718281828459045235L, 18), s_pi19 = new FullDecimal(3141592653589793238L, 18),
            s_tau19 = new FullDecimal(6283185307179586477L, 18);
        static FullDecimal IFloatingPointConstants<FullDecimal>.E => s_e19;
        static FullDecimal IFloatingPointConstants<FullDecimal>.Pi => s_pi19;
        static FullDecimal IFloatingPointConstants<FullDecimal>.Tau => s_tau19;

        static bool INumberBase<FullDecimal>.IsCanonical(FullDecimal value) => true;
        static bool INumberBase<FullDecimal>.IsComplexNumber(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsEvenInteger(FullDecimal value) => IsIntegerValue(in value, out bool even) && even;
        static bool INumberBase<FullDecimal>.IsFinite(FullDecimal value) => true;
        static bool INumberBase<FullDecimal>.IsImaginaryNumber(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsInfinity(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsInteger(FullDecimal value) => IsIntegerValue(in value, out _);
        static bool INumberBase<FullDecimal>.IsNaN(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsNegative(FullDecimal value) => value.IsNegative;
        static bool INumberBase<FullDecimal>.IsNegativeInfinity(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsNormal(FullDecimal value) => !value.IsZero;
        static bool INumberBase<FullDecimal>.IsOddInteger(FullDecimal value) => IsIntegerValue(in value, out bool even) && !even;
        static bool INumberBase<FullDecimal>.IsPositive(FullDecimal value) => !value.IsNegative;
        static bool INumberBase<FullDecimal>.IsPositiveInfinity(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsRealNumber(FullDecimal value) => true;
        static bool INumberBase<FullDecimal>.IsSubnormal(FullDecimal value) => false;
        static bool INumberBase<FullDecimal>.IsZero(FullDecimal value) => value.IsZero;
        static int INumber<FullDecimal>.Sign(FullDecimal value) => value.Sign;

        // whether the value is an integer (1.00 and 1E+3 are), and then whether it is even
        private static bool IsIntegerValue(in FullDecimal value, out bool even)
        {
            even = true;
            if (value.IsZero) return true;
            FullDecimal st = value.StripTrailingZeros();
            if (st.Scale > 0) return false;
            even = st.Scale < 0 || st.MantissaRef().IsEven;          // a multiple of 10 is even
            return true;
        }

        // the larger magnitude; for equal magnitudes the positive one (as decimal)
        static FullDecimal INumberBase<FullDecimal>.MaxMagnitude(FullDecimal x, FullDecimal y) => MaxMagnitudeOf(x, y);
        static FullDecimal INumberBase<FullDecimal>.MinMagnitude(FullDecimal x, FullDecimal y) => MinMagnitudeOf(x, y);

        static FullDecimal INumberBase<FullDecimal>.MaxMagnitudeNumber(FullDecimal x, FullDecimal y) => MaxMagnitudeOf(x, y);
        static FullDecimal INumberBase<FullDecimal>.MinMagnitudeNumber(FullDecimal x, FullDecimal y) => MinMagnitudeOf(x, y);

        private static FullDecimal MaxMagnitudeOf(FullDecimal x, FullDecimal y)
        {
            int c = CompareMagnitudes(in x, in y);
            return c > 0 ? x : c < 0 ? y : x.IsNegative ? y : x;
        }

        private static FullDecimal MinMagnitudeOf(FullDecimal x, FullDecimal y)
        {
            int c = CompareMagnitudes(in x, in y);
            return c < 0 ? x : c > 0 ? y : x.IsNegative ? x : y;
        }

        // ---- IFloatingPoint: the exponent is −Scale (an int), the significand |Mantissa| ----

        int IFloatingPoint<FullDecimal>.GetExponentByteCount() => sizeof(int);

        int IFloatingPoint<FullDecimal>.GetExponentShortestBitLength()
        {
            int e = -Scale;
            return e >= 0 ? 33 - BitOperations.LeadingZeroCount((uint)e) : 33 - BitOperations.LeadingZeroCount((uint)~e);
        }

        int IFloatingPoint<FullDecimal>.GetSignificandByteCount() => FullInt.Abs(MantissaRef()).GetByteCount(isUnsigned: true);

        int IFloatingPoint<FullDecimal>.GetSignificandBitLength() => (int)Math.Min(int.MaxValue, FullInt.Abs(MantissaRef()).GetBitLength());

        bool IFloatingPoint<FullDecimal>.TryWriteExponentBigEndian(Span<byte> destination, out int bytesWritten) =>
            TryWriteInt(destination, -Scale, bigEndian: true, out bytesWritten);

        bool IFloatingPoint<FullDecimal>.TryWriteExponentLittleEndian(Span<byte> destination, out int bytesWritten) =>
            TryWriteInt(destination, -Scale, bigEndian: false, out bytesWritten);

        bool IFloatingPoint<FullDecimal>.TryWriteSignificandBigEndian(Span<byte> destination, out int bytesWritten) =>
            FullInt.Abs(MantissaRef()).TryWriteBytes(destination, out bytesWritten, isUnsigned: true, isBigEndian: true);

        bool IFloatingPoint<FullDecimal>.TryWriteSignificandLittleEndian(Span<byte> destination, out int bytesWritten) =>
            FullInt.Abs(MantissaRef()).TryWriteBytes(destination, out bytesWritten, isUnsigned: true, isBigEndian: false);

        private static bool TryWriteInt(Span<byte> destination, int value, bool bigEndian, out int bytesWritten)
        {
            bytesWritten = 0;
            if (destination.Length < sizeof(int)) return false;
            if (bigEndian) BinaryPrimitives.WriteInt32BigEndian(destination, value);
            else BinaryPrimitives.WriteInt32LittleEndian(destination, value);
            bytesWritten = sizeof(int);
            return true;
        }

        // ---- the 128-bit integers and Half ----

        public static implicit operator FullDecimal(Int128 value) => new FullDecimal((FullInt)value, 0);
        public static implicit operator FullDecimal(UInt128 value) => new FullDecimal((FullInt)value, 0);
        public static explicit operator Int128(FullDecimal value) => (Int128)value.TruncatedSmall();
        public static explicit operator UInt128(FullDecimal value) => (UInt128)value.TruncatedSmall();

        /// <summary>Correctly rounded (half to even, once: not through double); ±infinity beyond ±65504.</summary>
        public static explicit operator Half(FullDecimal value)
        {
            if (value.IsZero) return (Half)0;
            ToBinary(in value, 11, -14, out ulong mantissa, out int exponent, out bool infinite);
            ushort bits;
            if (infinite) bits = 0x7C00;
            else if (mantissa == 0) bits = 0;
            else
            {
                int len = 64 - FullHelper.LeadingZeroCount(mantissa);
                int lead = len - 1 + exponent;
                if (lead >= -14) bits = (ushort)(((lead + 15) << 10) | (int)((mantissa << (11 - len)) & 0x3FF));
                else bits = (ushort)(mantissa << (exponent + 24));     // subnormal: exponent ≥ −24
            }
            if (value.IsNegative) bits |= 0x8000;
            return BitConverter.UInt16BitsToHalf(bits);
        }
        public static explicit operator FullDecimal(Half value) => (FullDecimal)(double)value;

        // ---- the conversions of generic math (CreateChecked / CreateSaturating / CreateTruncating) ----

        private enum Mode { Checked, Saturating, Truncating }

        /// <summary>A FullDecimal from another number: exact from integers, decimal and FullInt; the shortest decimal from double / float.</summary>
        public static FullDecimal CreateChecked<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToChecked(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullDecimal.");
        }

        /// <inheritdoc cref="CreateChecked{TOther}(TOther)"/>
        public static FullDecimal CreateSaturating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToSaturating(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullDecimal.");
        }

        /// <inheritdoc cref="CreateChecked{TOther}(TOther)"/>
        public static FullDecimal CreateTruncating<TOther>(TOther value) where TOther : INumberBase<TOther>
        {
            if (TryConvertFrom(value, out var result) || TOther.TryConvertToTruncating(value, out result)) return result;
            throw new NotSupportedException($"No conversion from {typeof(TOther)} to FullDecimal.");
        }

        static bool INumberBase<FullDecimal>.TryConvertFromChecked<TOther>(TOther value, out FullDecimal result) => TryConvertFrom(value, out result);
        static bool INumberBase<FullDecimal>.TryConvertFromSaturating<TOther>(TOther value, out FullDecimal result) => TryConvertFrom(value, out result);
        static bool INumberBase<FullDecimal>.TryConvertFromTruncating<TOther>(TOther value, out FullDecimal result) => TryConvertFrom(value, out result);

        // every integer and decimal exactly; double / float / Half as the explicit conversions (the
        // shortest round-trip decimal; NaN and the infinities throw OverflowException in every mode:
        // there is no end to saturate to)
        private static bool TryConvertFrom<TOther>(TOther value, out FullDecimal result) where TOther : INumberBase<TOther>
        {
            if (typeof(TOther) == typeof(FullDecimal)) result = (FullDecimal)(object)value;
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
            else if (typeof(TOther) == typeof(FullInt)) result = (FullInt)(object)value;
            else if (typeof(TOther) == typeof(BigInteger)) result = (FullInt)(BigInteger)(object)value;
            else if (typeof(TOther) == typeof(decimal)) result = (decimal)(object)value;
            else if (typeof(TOther) == typeof(double)) result = (FullDecimal)(double)(object)value;
            else if (typeof(TOther) == typeof(float)) result = (FullDecimal)(float)(object)value;
            else if (typeof(TOther) == typeof(Half)) result = (FullDecimal)(Half)(object)value;
            else
            {
                result = default;
                return false;
            }
            return true;
        }

        static bool INumberBase<FullDecimal>.TryConvertToChecked<TOther>(FullDecimal value, out TOther result) => TryConvertTo(value, Mode.Checked, out result);
        static bool INumberBase<FullDecimal>.TryConvertToSaturating<TOther>(FullDecimal value, out TOther result) => TryConvertTo(value, Mode.Saturating, out result);
        static bool INumberBase<FullDecimal>.TryConvertToTruncating<TOther>(FullDecimal value, out TOther result) => TryConvertTo(value, Mode.Truncating, out result);

        // integers: the fraction dropped toward zero, then FullInt's conversion by the mode (checked
        // throws, saturating clamps, truncating wraps); double / float / Half correctly rounded; decimal:
        // checked as the explicit conversion, otherwise clamped to ±decimal.MaxValue first
        private static bool TryConvertTo<TOther>(FullDecimal value, Mode mode, out TOther result) where TOther : INumberBase<TOther>
        {
            object r;
            if (typeof(TOther) == typeof(FullDecimal)) r = value;
            else if (typeof(TOther) == typeof(double)) r = (double)value;
            else if (typeof(TOther) == typeof(float)) r = (float)value;
            else if (typeof(TOther) == typeof(Half)) r = (Half)value;
            else if (typeof(TOther) == typeof(decimal))
            {
                if (mode != Mode.Checked)
                {
                    FullDecimal max = decimal.MaxValue;
                    if (value > max) value = max;
                    else if (value < -max) value = -max;
                }
                r = (decimal)value;
            }
            else if (typeof(TOther) == typeof(FullInt) || typeof(TOther) == typeof(BigInteger) || IsBuiltInInteger(typeof(TOther)))
            {
                if (typeof(TOther) == typeof(FullInt)) r = value.TruncatedInteger();
                else
                {
                    // 40 or more integer digits: out of range for every type here; saturating clamps on a
                    // stand-in of the sign, truncating keeps the low bits (zero when the value is a
                    // multiple of 2^128, as m·10^k with k ≥ 128), else the integer is as long as the value
                    FullInt i;
                    if (!value.IsAtLeast40IntegerDigits() || typeof(TOther) == typeof(BigInteger)) i = value.TruncatedInteger();
                    else if (mode == Mode.Checked) throw new OverflowException("FullDecimal: the value is out of the target type's range.");
                    else if (mode == Mode.Saturating) i = value.IsNegative ? -(FullInt.One << 200) : FullInt.One << 200;
                    else if (value.Scale <= -128) i = FullInt.Zero;
                    else i = value.TruncatedInteger();
                    result = mode == Mode.Checked ? TOther.CreateChecked(i) : mode == Mode.Saturating ? TOther.CreateSaturating(i) : TOther.CreateTruncating(i);
                    return true;
                }
            }
            else
            {
                result = default!;
                return false;
            }
            result = (TOther)r;
            return true;
        }

        private static bool IsBuiltInInteger(Type t) =>
            t == typeof(byte) || t == typeof(sbyte) || t == typeof(short) || t == typeof(ushort) || t == typeof(char) ||
            t == typeof(int) || t == typeof(uint) || t == typeof(long) || t == typeof(ulong) || t == typeof(nint) ||
            t == typeof(nuint) || t == typeof(Int128) || t == typeof(UInt128);
    }
}
#endif
