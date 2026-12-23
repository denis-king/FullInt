using System;

namespace FullNumerics
{
    // Conversions (design D11, D12): implicit and exact from the integers, FullInt and decimal;
    // explicit to them (the integers and FullInt truncated toward zero, decimal rounded to what it
    // holds). double and float: FullDecimal.Binary.cs.
    public readonly partial struct FullDecimal
    {
        // every integer type of its own (as decimal and BigInteger): byte alone would be ambiguous
        // between int and uint
        public static implicit operator FullDecimal(sbyte value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(byte value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(short value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(ushort value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(char value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(int value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(uint value) => new FullDecimal(0, value, false, 0);
        public static implicit operator FullDecimal(long value) => new FullDecimal(value, 0);
        public static implicit operator FullDecimal(ulong value) => new FullDecimal(0, value, false, 0);

        /// <summary>The integer, scale 0 (copied). ArgumentNullException for null.</summary>
        public static implicit operator FullDecimal(FullInt value)
        {
            if (value is null) throw new ArgumentNullException(nameof(value));
            return FromMantissa(value, 0, copy: true);
        }

        /// <summary>
        /// The same value and scale (1.50m gives 1.50); decimal's negative zero becomes zero with the
        /// same scale (design A10).
        /// </summary>
        public static implicit operator FullDecimal(decimal value)
        {
#if NET5_0_OR_GREATER
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);
#else
            int[] bits = decimal.GetBits(value);
#endif
            ulong lo = (uint)bits[0] | ((ulong)(uint)bits[1] << 32);
            return new FullDecimal((uint)bits[2], lo, bits[3] < 0, (bits[3] >> 16) & 0xFF);
        }

        // ---------------------------------------------------------------- out

        /// <summary>The integer part (truncated toward zero), as a new FullInt.</summary>
        public static explicit operator FullInt(FullDecimal value) => value.TruncatedInteger();

        public static explicit operator long(FullDecimal value) => (long)value.TruncatedSmall();
        public static explicit operator ulong(FullDecimal value) => (ulong)value.TruncatedSmall();
        public static explicit operator int(FullDecimal value) => (int)value.TruncatedSmall();
        public static explicit operator uint(FullDecimal value) => (uint)value.TruncatedSmall();
        public static explicit operator short(FullDecimal value) => (short)value.TruncatedSmall();
        public static explicit operator ushort(FullDecimal value) => (ushort)value.TruncatedSmall();
        public static explicit operator sbyte(FullDecimal value) => (sbyte)value.TruncatedSmall();
        public static explicit operator byte(FullDecimal value) => (byte)value.TruncatedSmall();
        public static explicit operator char(FullDecimal value) => (char)value.TruncatedSmall();

        // the integer part for a conversion to a type of at most 128 bits: 40 or more integer digits
        // are out of range whatever the type, decided before 10^k is built
        private FullInt TruncatedSmall()
        {
            if (IsAtLeast40IntegerDigits()) throw new OverflowException("FullDecimal: the value is out of the target type's range.");
            return TruncatedInteger();
        }

        private bool IsAtLeast40IntegerDigits() => !IsZero && (long)Precision - 1 - Scale >= 39;

        // the integer part (toward zero) as a FullInt (OverflowException from FullInt's narrowing
        // conversions when out of the target's range)
        private FullInt TruncatedInteger()
        {
            int s = Scale;
            if (s == 0) return Mantissa;
            if (s < 0)
            {
                if (IsZero) return FullInt.Zero;
                CheckDigits(Precision - (long)s);
                return FullInt.MultiplyByPow10(MantissaRef(), -s);
            }
            if (Precision <= s) return FullInt.Zero;                // |value| < 1, no power of 10 built
            return FullInt.DivRemByPow10(MantissaRef(), s).Quotient;
        }

        /// <summary>
        /// The decimal of the same value when it has one (scale 0..28, mantissa below 2^96);
        /// otherwise rounded half to even to the most digits decimal holds (the largest scale ≤ 28
        /// that fits, the rule of decimal's own conversions). OverflowException when the magnitude
        /// is above decimal.MaxValue.
        /// </summary>
        public static explicit operator decimal(FullDecimal value)
        {
            int s = value.Scale;
            bool negative = value.IsNegative;
            ulong hi, lo;
            if (value._big is null && s >= 0 && s <= 28)
            {
                hi = value._hi;
                lo = value._lo;
            }
            else if (s < 0)
            {
                // an integer: exact or out of range
                if (value.IsZero) return 0m;
                if (value.Precision - s > 29) throw DecimalOverflow();
                hi = value._hi;
                lo = value._lo;
                if (value._big is not null || !Compact96.MulPow10(ref hi, ref lo, -s)) throw DecimalOverflow();
                s = 0;
            }
            else
            {
                // fewer digits: at most 28 decimals and at most 29 digits, then down while ≥ 2^96
                long p = value.Precision;
                long target = Math.Min(28, s);
                if (p - (s - target) > 29) target = Math.Max(0, s - (p - 29));
                Span<ulong> w = stackalloc ulong[2];
                while (true)
                {
                    long k = s - target;
                    FullInt q = k > p ? FullInt.Zero : FullInt.DivideByPow10(FullInt.Abs(value.MantissaRef()), (int)k, RoundingMode.HalfEven);
                    w.Clear();
                    if (q.TryWriteWords(w, out _, WordOrder.LeastSignificantFirst) && w[1] <= Compact96.U32)
                    {
                        hi = w[1];
                        lo = w[0];
                        s = (int)target;
                        break;
                    }
                    if (target == 0) throw DecimalOverflow();
                    target--;
                }
            }
            return new decimal((int)lo, (int)(lo >> 32), (int)hi, negative && (hi | lo) != 0, (byte)s);
        }

        private static OverflowException DecimalOverflow() => new OverflowException("FullDecimal: the value is outside the range of decimal.");
    }
}
