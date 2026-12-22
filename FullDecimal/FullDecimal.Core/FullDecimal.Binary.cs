using System;
using System.Globalization;

namespace FullNumerics
{
    // Conversions with the binary floating-point types (design D11, D12):
    // - to double / float: correctly rounded (half to even), beyond the range an infinity, below it
    //   zero (the sign kept, as the IEEE conversions);
    // - from double / float, explicit: the shortest decimal that round-trips (0.1 → 0.1; "R");
    //   FromDoubleExact: the exact binary value (0.1 → 0.1000000000000000055511151231257827…).
    // No implicit conversion from double / float: they are not exact decimals.
    public readonly partial struct FullDecimal
    {
        private static readonly double[] ExactPow10 =
        {
            1e0, 1e1, 1e2, 1e3, 1e4, 1e5, 1e6, 1e7, 1e8, 1e9, 1e10, 1e11, 1e12, 1e13, 1e14, 1e15, 1e16,
            1e17, 1e18, 1e19, 1e20, 1e21, 1e22,
        };

        /// <summary>The nearest double (ties to even); beyond its range ±infinity, below it ±0.</summary>
        public static explicit operator double(FullDecimal value)
        {
            int s = value.Scale;
            if (value._big is null && value._hi == 0 && value._lo <= 1UL << 53 && s >= -22 && s <= 22)
            {
                // both exact as doubles: one IEEE operation rounds once
                double m = value._lo;
                double r = s >= 0 ? m / ExactPow10[s] : m * ExactPow10[-s];
                return (value._ss & 1) != 0 ? -r : r;
            }
            if (value.IsZero) return 0.0;
            ToBinary(in value, 53, -1022, out ulong mantissa, out int exponent, out bool infinite);
            ulong bits = infinite ? 0x7FF0000000000000UL : ComposeDouble(mantissa, exponent);
            if (value.IsNegative) bits |= 1UL << 63;
            return BitConverter.Int64BitsToDouble((long)bits);
        }

        /// <summary>The nearest float (ties to even, rounded once); beyond its range ±infinity, below it ±0.</summary>
        public static explicit operator float(FullDecimal value)
        {
            if (value.IsZero) return 0f;
            ToBinary(in value, 24, -126, out ulong mantissa, out int exponent, out bool infinite);
            uint bits;
            if (infinite) bits = 0x7F800000u;
            else if (mantissa == 0) bits = 0;
            else
            {
                int len = 64 - FullHelper.LeadingZeroCount(mantissa);
                int lead = len - 1 + exponent;
                if (lead >= -126) bits = ((uint)(lead + 127) << 23) | ((uint)(mantissa << (24 - len)) & 0x7FFFFFu);
                else bits = (uint)(mantissa << (exponent + 149));   // subnormal: exponent ≥ −149
            }
            if (value.IsNegative) bits |= 1u << 31;
#if NET5_0_OR_GREATER
            return BitConverter.UInt32BitsToSingle(bits);
#else
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
#endif
        }

        // |value| rounded to `precision` bits (the smallest normal exponent minNormal; subnormals
        // below it): mantissa · 2^exponent, mantissa ≤ 2^precision; `infinite` beyond the range
        private static void ToBinary(in FullDecimal value, int precision, int minNormal, out ulong mantissa, out int exponent, out bool infinite)
        {
            mantissa = 0;
            exponent = 0;
            infinite = false;
            int maxExponent = -minNormal + 1;                       // 1023 / 127
            int minSubnormal = minNormal - (precision - 1);         // −1074 / −149
            int s = value.Scale;
            long adjusted = value.Precision - 1 - s;                // 10^adjusted ≤ |v| < 10^(adjusted+1)
            // 2^(e) with e ≥ adjusted·log2(10): far beyond either end, no big power of 10 built
            if (adjusted > (maxExponent + 1) * 0.30103 + 1) { infinite = true; return; }
            if (adjusted < (minSubnormal - 2) * 0.30103 - 1) return;   // below half the smallest subnormal

            FullInt m = FullInt.Abs(value.MantissaRef());
            FullInt q;
            int t = 0;                                              // |v| ≈ q · 2^−t
            bool sticky = false;
            if (s <= 0)
            {
                q = s == 0 ? m : FullInt.MultiplyByPow10(m, -s);
            }
            else
            {
                FullInt p = FullInt.MultiplyByPow10(FullInt.One, s);
                // enough quotient bits: at least precision + 2 above the binary point of the result
                long tl = p.GetBitLength() - m.GetBitLength() + precision + 66;
                t = (int)Math.Max(0, tl);
                (q, FullInt r) = FullInt.DivRem(m << t, p);
                sticky = !r.IsZero;
            }
            long len = q.GetBitLength();
            long lead = len - 1 - t;                                // the exponent of the leading bit
            if (lead > maxExponent) { infinite = true; return; }
            long drop = lead >= minNormal ? len - precision : (long)t + minSubnormal;   // bits below the last kept one
            if (drop <= 0)
            {
                // exact (only for s ≤ 0: a quotient has at least precision + 2 bits)
                mantissa = (ulong)q;
                exponent = -t;
                return;
            }
            bool half, below;
            ulong kept;
            if (drop > len)
            {
                kept = 0; half = false; below = true;               // below half the smallest step: 0
            }
            else
            {
                kept = drop == len ? 0 : (ulong)(q >> (int)drop);
                FullInt upper = q >> (int)(drop - 1);
                half = !upper.IsEven;
                below = sticky || !(upper << (int)(drop - 1)).Equals(q);
            }
            bool up = half && (below || (kept & 1) != 0);
            mantissa = kept + (up ? 1UL : 0UL);
            exponent = (int)(drop - t);
            if (mantissa == 1UL << precision) { mantissa >>= 1; exponent++; }
            if (mantissa != 0 && 64 - FullHelper.LeadingZeroCount(mantissa) - 1 + exponent > maxExponent) infinite = true;
        }

        // mantissa · 2^exponent as double bits: the value is a double (rounded by ToBinary)
        private static ulong ComposeDouble(ulong mantissa, int exponent)
        {
            if (mantissa == 0) return 0;
            int len = 64 - FullHelper.LeadingZeroCount(mantissa);
            int lead = len - 1 + exponent;
            if (lead >= -1022) return ((ulong)(lead + 1023) << 52) | ((mantissa << (53 - len)) & 0xFFFFFFFFFFFFFUL);
            return mantissa << (exponent + 1074);                  // subnormal: exponent ≥ −1074
        }

        /// <summary>
        /// The shortest decimal that converts back to the same double (0.1 gives 0.1, 1E+20 gives
        /// 1E+20 with scale −20); −0 gives 0. OverflowException for NaN and the infinities.
        /// </summary>
        public static explicit operator FullDecimal(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new OverflowException("FullDecimal: NaN and the infinities have no decimal value.");
            FullDecimal r = Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
#if !NETCOREAPP3_0_OR_GREATER
            // .NET Framework: "R" is checked by its own parser, which does not always round
            // correctly; checked here by the correctly rounded conversion instead
            if ((double)r != value) r = ShortestFromExact(FromDoubleExact(value), value);
#endif
            return r;
        }

        /// <summary>The shortest decimal that converts back to the same float; OverflowException for NaN and the infinities.</summary>
        public static explicit operator FullDecimal(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new OverflowException("FullDecimal: NaN and the infinities have no decimal value.");
            FullDecimal r = Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);
#if !NETCOREAPP3_0_OR_GREATER
            if ((float)r != value) r = ShortestFromExact(FromDoubleExact(value), value, single: true);
#endif
            return r;
        }

#if !NETCOREAPP3_0_OR_GREATER
        // the fewest significant digits that convert back (17 always do for a double, 9 for a float):
        // the exact value rounded to n digits, both neighbours of that tried
        private static FullDecimal ShortestFromExact(FullDecimal exact, double value, bool single = false)
        {
            for (int n = 1; n <= 17; n++)
            {
                FullDecimal c = RoundToPrecision(exact, n, RoundingMode.HalfEven);
                if (Back(c)) return c;
                FullDecimal step = new FullDecimal(1, c.Scale);
                if (Back(c + step)) return (c + step);
                if (Back(c - step)) return (c - step);
            }
            return exact;

            bool Back(FullDecimal x) => single ? (float)x == (float)value : (double)x == value;
        }
#endif

        /// <summary>
        /// The exact value of the double (every double is a finite decimal): 0.1 gives
        /// 0.1000000000000000055511151231257827021181583404541015625. OverflowException for NaN and
        /// the infinities.
        /// </summary>
        public static FullDecimal FromDoubleExact(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new OverflowException("FullDecimal: NaN and the infinities have no decimal value.");
            long bits = BitConverter.DoubleToInt64Bits(value);
            bool negative = bits < 0;
            int e = (int)((bits >> 52) & 0x7FF);
            ulong m = (ulong)bits & 0xFFFFFFFFFFFFFUL;
            if (e == 0) e = 1; else m |= 1UL << 52;
            if (m == 0) return default;
            e -= 1075;                                              // value = m · 2^e
            int tz = FullHelper.TrailingZeroCount(m);
            m >>= tz;
            e += tz;
            if (e >= 0)
            {
                FullInt i = new FullInt(m) << e;
                return FromMantissa(negative ? -i : i, 0, copy: false);
            }
            // m · 2^e = m · 5^−e · 10^e
            FullInt f = new FullInt(m) * FullInt.Pow(5, -e);
            return FromMantissa(negative ? -f : f, -e, copy: false);
        }
    }
}
