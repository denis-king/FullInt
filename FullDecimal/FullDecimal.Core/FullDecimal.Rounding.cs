using System;

namespace FullNumerics
{
    // Rounding (design §3.3): to decimals after the point (Round, Truncate, Floor, Ceiling) and to
    // significant digits (RoundToPrecision), with FullInt's RoundingMode; HalfEven by default.
    public readonly partial struct FullDecimal
    {
        /// <summary>Rounded to an integer, half to even (scale 0).</summary>
        public static FullDecimal Round(FullDecimal value) => Round(value, 0, RoundingMode.HalfEven);

        /// <summary>Rounded to an integer by the mode (scale 0).</summary>
        public static FullDecimal Round(FullDecimal value, RoundingMode mode) => Round(value, 0, mode);

        /// <summary>Rounded to an integer by the mode (scale 0).</summary>
        public static FullDecimal Round(FullDecimal value, MidpointRounding mode) => Round(value, 0, ToRoundingMode(mode));

        /// <summary>Rounded to <paramref name="decimals"/> digits after the point, half to even.</summary>
        public static FullDecimal Round(FullDecimal value, int decimals) => Round(value, decimals, RoundingMode.HalfEven);

        /// <inheritdoc cref="Round(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Round(FullDecimal value, int decimals, MidpointRounding mode) => Round(value, decimals, ToRoundingMode(mode));

        /// <summary>The integer part (toward zero), scale 0.</summary>
        public static FullDecimal Truncate(FullDecimal value) => Round(value, 0, RoundingMode.Down);

        /// <summary>The largest integer not above the value, scale 0.</summary>
        public static FullDecimal Floor(FullDecimal value) => Round(value, 0, RoundingMode.Floor);

        /// <summary>The smallest integer not below the value, scale 0.</summary>
        public static FullDecimal Ceiling(FullDecimal value) => Round(value, 0, RoundingMode.Ceiling);

        /// <summary>
        /// Rounded to <paramref name="decimals"/> digits after the point by the mode; the scale of the
        /// result is <paramref name="decimals"/>: fewer digits are rounded, more are zeros appended
        /// (unlike Math.Round on decimal). Negative decimals round left of the point (1234 to −2 is
        /// 12E+2). OverflowException when |decimals| &gt; <see cref="MaxScale"/>.
        /// </summary>
        public static FullDecimal Round(FullDecimal value, int decimals, RoundingMode mode)
        {
            CheckMode(mode);
            CheckScale(decimals);
            int s = value.Scale;
            if (decimals == s) return value;
            bool negative = value.IsNegative;
            if (value.IsZero) return new FullDecimal(0, 0, false, decimals);
            if (decimals > s)
            {
                // more digits: exact, zeros appended
                long up = (long)decimals - s;
                if (value._big is null)
                {
                    ulong hi = value._hi, lo = value._lo;
                    if (Compact96.MulPow10(ref hi, ref lo, up)) return new FullDecimal(hi, lo, negative, decimals);
                }
                CheckDigits(value.Precision + up);
                return FromMantissa(FullInt.MultiplyByPow10(value.MantissaRef(), (int)up), decimals, copy: false);
            }
            long k = (long)s - decimals;
            if (value._big is null && k <= 28)
            {
                ulong hi = value._hi, lo = value._lo;
                CutCompact(ref hi, ref lo, (int)k, negative, mode);
                return new FullDecimal(hi, lo, negative, decimals);
            }
            if (value.Precision < k)
            {
                // |m| < 10^(k−1): below half a unit of the result, no power of 10 built
                return new FullDecimal(0, AwayFromBelowHalf(mode, negative) ? 1UL : 0, negative, decimals);
            }
            return FromMantissa(FullInt.DivideByPow10(value.MantissaRef(), (int)k, mode), decimals, copy: false);
        }

        /// <summary>Rounded to at most <paramref name="digits"/> significant digits, half to even.</summary>
        public static FullDecimal RoundToPrecision(FullDecimal value, int digits) => RoundToPrecision(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="RoundToPrecision(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal RoundToPrecision(FullDecimal value, int digits, MidpointRounding mode) =>
            RoundToPrecision(value, digits, ToRoundingMode(mode));

        /// <summary>
        /// Rounded to at most <paramref name="digits"/> significant digits by the mode: a value with no
        /// more digits is returned unchanged (its scale and trailing zeros kept); otherwise the
        /// mantissa has exactly <paramref name="digits"/> digits and the scale is lowered by the
        /// digits removed, also below zero (123456 to 2 digits is 12E+4). ArgumentOutOfRangeException
        /// for digits &lt; 1.
        /// </summary>
        public static FullDecimal RoundToPrecision(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
            long p = value.Precision;
            if (p <= digits) return value;
            long k = p - digits;
            int scale = CheckScale(value.Scale - k);
            bool negative = value.IsNegative;
            if (value._big is null)
            {
                ulong hi = value._hi, lo = value._lo;
                CutCompact(ref hi, ref lo, (int)k, negative, mode);   // k ≤ 28: p ≤ 29
                if (Compact96.Digits(hi, lo) > digits)
                {
                    Compact96.DivBy64(ref hi, ref lo, 10);              // a carry to 10^digits: exact
                    scale = CheckScale(scale - 1L);
                }
                return new FullDecimal(hi, lo, negative, scale);
            }
            FullInt q = FullInt.DivideByPow10(value._big, (int)k, mode);
            if (q.GetDecimalDigitCount() > digits)
            {
                q = FullInt.DivRemByPow10(q, 1).Quotient;
                scale = CheckScale(scale - 1L);
            }
            return FromMantissa(q, scale, copy: false);
        }

        // (hi, lo) = |m| / 10^k rounded by the mode, k ≤ 28 (two steps above 19: the second
        // remainder decides with the first one as the sticky part)
        private static void CutCompact(ref ulong hi, ref ulong lo, int k, bool negative, RoundingMode mode)
        {
            bool sticky = false;
            if (k > 19)
            {
                sticky = Compact96.DivBy64(ref hi, ref lo, Compact96.Pow10[k - 19]) != 0;
                k = 19;
            }
            ulong p = Compact96.Pow10[k], rem;
            if (hi == 0)
            {
                // one word: a plain division
                ulong q = lo / p;
                rem = lo - q * p;
                lo = q;
            }
            else rem = Compact96.DivBy64(ref hi, ref lo, p);
            if (rem == 0 && !sticky) return;
            ulong rest = p - rem;   // 2·rem may not fit a word
            int half = rem > rest ? 1 : rem < rest ? -1 : sticky ? 1 : 0;
            if (RoundAway(mode, negative, half, (lo & 1) != 0))
            {
                lo++;
                if (lo == 0) hi++;
            }
        }

        // whether the truncated quotient moves one step away from zero (half: the dropped part
        // against half a unit), the rule of FullInt's rounded division
        internal static bool RoundAway(RoundingMode mode, bool negative, int half, bool odd)
        {
            switch (mode)
            {
                case RoundingMode.Down: return false;
                case RoundingMode.Up: return true;
                case RoundingMode.Floor: return negative;
                case RoundingMode.Ceiling: return !negative;
                case RoundingMode.HalfUp: return half >= 0;
                case RoundingMode.HalfDown: return half > 0;
                default: return half > 0 || (half == 0 && odd);   // HalfEven
            }
        }

        // a nonzero dropped part below half a unit, the quotient 0
        private static bool AwayFromBelowHalf(RoundingMode mode, bool negative) => RoundAway(mode, negative, -1, false);

        internal static void CheckMode(RoundingMode mode)
        {
            if ((uint)mode > (uint)RoundingMode.Ceiling) throw new ArgumentOutOfRangeException(nameof(mode));
        }

        // MidpointRounding by value: a netstandard2.0 build on .NET Core may receive ToZero (2),
        // ToNegativeInfinity (3), ToPositiveInfinity (4)
        internal static RoundingMode ToRoundingMode(MidpointRounding mode)
        {
            switch ((int)mode)
            {
                case 0: return RoundingMode.HalfEven;   // ToEven
                case 1: return RoundingMode.HalfUp;     // AwayFromZero
                case 2: return RoundingMode.Down;       // ToZero
                case 3: return RoundingMode.Floor;      // ToNegativeInfinity
                case 4: return RoundingMode.Ceiling;    // ToPositiveInfinity
                default: throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }
    }
}
