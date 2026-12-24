using System;

namespace FullNumerics
{
    // Roots and the integer power (design §2.5, §4, stage 9a; Q5 and Q8 decided 2026-12-22):
    // - the ideal scale of an n-th root is ceil(scale / n) (the specification's floor(exponent / 2)
    //   for the square root);
    // - the explicit path (digits): exactly `digits` significant digits by the mode; an exact root
    //   with no more digits takes the scale closest to the ideal one that fits;
    // - the default path: max(19, the integer digits of the root) digits, half to even, never
    //   rounded left of the point (A1); an exact root is always exact, whatever its length, so
    //   Sqrt(x * x) == x and RootN(x, 1) == x for every x;
    // - the root is the floor of an integer root with one guard digit: that digit and the remainder
    //   decide the rounding with no tie ambiguity (the true root lies in [q, q + 1) guard units);
    // - Pow(x, n): exact for n ≥ 0 (scale n · scale), 1 / x^|n| by the division rules for n < 0.
    public readonly partial struct FullDecimal
    {
        /// <summary>
        /// The square root with the default precision: max(19, the integer digits of the root)
        /// significant digits, half to even, never rounded left of the point; an exact root is exact
        /// (Sqrt(x * x) == x), at the scale closest to ceil(scale / 2) that the precision allows.
        /// ArgumentOutOfRangeException for a negative value.
        /// </summary>
        public static FullDecimal Sqrt(FullDecimal value) => RootCore(in value, 2, 0, RoundingMode.HalfEven);

        /// <summary>The square root rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Sqrt(FullDecimal value, int digits) => Sqrt(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Sqrt(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Sqrt(FullDecimal value, int digits, MidpointRounding mode) => Sqrt(value, digits, ToRoundingMode(mode));

        /// <summary>
        /// The square root rounded by the mode to exactly <paramref name="digits"/> significant digits;
        /// an exact root with no more digits keeps the scale closest to ceil(scale / 2) that fits.
        /// ArgumentOutOfRangeException for a negative value or digits &lt; 1.
        /// </summary>
        public static FullDecimal Sqrt(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckRootArguments(digits, mode);
            return RootCore(in value, 2, digits, mode);
        }

        /// <summary>The cube root with the default precision (as <see cref="Sqrt(FullDecimal)"/>); negative values too.</summary>
        public static FullDecimal Cbrt(FullDecimal value) => RootCore(in value, 3, 0, RoundingMode.HalfEven);

        /// <summary>The cube root rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cbrt(FullDecimal value, int digits) => Cbrt(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Cbrt(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Cbrt(FullDecimal value, int digits, MidpointRounding mode) => Cbrt(value, digits, ToRoundingMode(mode));

        /// <summary>The cube root rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cbrt(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckRootArguments(digits, mode);
            return RootCore(in value, 3, digits, mode);
        }

        /// <summary>
        /// The degree-th root with the default precision (as <see cref="Sqrt(FullDecimal)"/>; the ideal
        /// scale ceil(scale / degree)); a negative value only for an odd degree.
        /// ArgumentOutOfRangeException for degree &lt; 1 or a negative value with an even degree.
        /// </summary>
        public static FullDecimal RootN(FullDecimal value, int degree) => RootCore(in value, degree, 0, RoundingMode.HalfEven);

        /// <summary>The degree-th root rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal RootN(FullDecimal value, int degree, int digits) => RootN(value, degree, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="RootN(FullDecimal, int, int, RoundingMode)"/>
        public static FullDecimal RootN(FullDecimal value, int degree, int digits, MidpointRounding mode) =>
            RootN(value, degree, digits, ToRoundingMode(mode));

        /// <summary>
        /// The degree-th root rounded by the mode to exactly <paramref name="digits"/> significant
        /// digits; an exact root with no more digits keeps the scale closest to ceil(scale / degree).
        /// </summary>
        public static FullDecimal RootN(FullDecimal value, int degree, int digits, RoundingMode mode)
        {
            CheckRootArguments(digits, mode);
            return RootCore(in value, degree, digits, mode);
        }

        private static void CheckRootArguments(int digits, RoundingMode mode)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
        }

        // the n-th root; digits 0: the default path
        private static FullDecimal RootCore(in FullDecimal x, int n, int digits, RoundingMode mode)
        {
            if (n < 1) throw new ArgumentOutOfRangeException("degree", "The degree must be positive.");
            bool negative = x.IsNegative;
            if (negative && (n & 1) == 0) throw new ArgumentOutOfRangeException("value", "An even root of a negative value.");
            long s = x.Scale;
            long ideal = CeilDiv(s, n);
            if (x.IsZero) return new FullDecimal(0, 0, false, CheckScale(ideal));

            FullInt m = FullInt.Abs(x.MantissaRef());
            long d = x.Precision;
            long ar = FloorDiv(d - 1 - s, n);                       // the root's adjusted exponent
            long w = digits > 0 ? digits : Math.Max(DefaultDigits, ar + 1);
            // a huge value on the default path (many integer digits): an exact root first, which
            // needs only the value's own digits (9E+1000 gives 3E+500, not 501 computed digits)
            if (digits == 0 && n * (w + 1) > 2 * d + 64 && TryExactRoot(m, s, n, w, ideal, negative, out FullDecimal early)) return early;
            // a large degree: the integer root below would take n·w digits (RootN(2, 50000000)); an
            // inexact root comes from e^(ln|x| / n) instead, correctly rounded the same way
            if ((long)n * (w + 1) > 4 * (d + w) + 4096)
            {
                if (digits > 0 && TryExactRootExplicit(m, s, n, digits, mode, ideal, negative, out FullDecimal exactRoot)) return exactRoot;
                return RootByLog(Abs(x), n, (int)w, digits == 0 ? RoundingMode.HalfEven : mode, negative);
            }
            CheckDigits(w + 1);
            // q = floor(root · 10^t) with w + 1 digits: N = |x| · 10^(n·t), cut to an integer
            long t = w - ar;
            long e = n * t - s;
            if (n == 2 && digits > 0 && !t_guardOff && d + e >= 2 * GuardRootDigits &&
                TryGuardSqrt(m, e, t, digits, mode, negative, out FullDecimal guarded)) return guarded;
            FullInt N;
            bool sticky = false;
            if (e >= 0)
            {
                CheckDigits(d + e);
                N = FullInt.MultiplyByPow10(m, (int)e);
            }
            else
            {
                // more digits than needed: the cut-off tail only makes the root inexact (the floor of
                // an integer root of floor(y) is the floor of y's root); -e < d since N ≥ 10^(n·w)
                FullInt tail;
                (N, tail) = FullInt.DivRemByPow10(m, (int)-e);
                sticky = !tail.IsZero;
            }
            var (q, r) = n == 2 ? FullInt.IntegerSqrtRem(N) : FullInt.IntegerRootRem(N, n);
            bool inexact = sticky || !r.IsZero;
            var (q1, guard) = FullInt.DivRemByPow10(q, 1);
            int last = (int)guard;
            long scale = t - 1;

            if (!inexact && (last == 0 || digits == 0))
            {
                if (last != 0) return FromMantissa(negative ? -q : q, CheckScale(t), copy: false);   // w + 1 exact digits
                if (scale > ideal) StripZeros(ref q1, ref scale, ideal);
                return FromMantissa(negative ? -q1 : q1, CheckScale(scale), copy: false);
            }
            // the default path's exact root longer than w + 1 digits (only when the value was cut)
            if (digits == 0 && e < 0 && TryExactRoot(m, s, n, w, ideal, negative, out FullDecimal exact)) return exact;

            // the guard digit against half a unit; the true root is above q when inexact
            int half = last > 5 ? 1 : last < 5 ? -1 : inexact ? 1 : 0;
            if (RoundAway(mode, negative, half, !q1.IsEven))
            {
                q1 += FullInt.One;
                // a carry to 10^w: back to w digits, unless that would round left of the point on
                // the default path (A1)
                if ((digits > 0 || scale > 0) && q1.GetDecimalDigitCount() > w)
                {
                    q1 = FullInt.DivRemByPow10(q1, 1).Quotient;
                    scale--;
                }
            }
            return FromMantissa(negative ? -q1 : q1, CheckScale(scale), copy: false);
        }

        // from this many digits of the root the square root comes without the remainder (stage 11c)
        private const long GuardRootDigits = 600;

        // the explicit square root from floor(√(m·10^(e+2))): two guard digits instead of the remainder
        // (an integer root alone is cheaper); they decide unless they are 00 or 50 with nothing cut
        // off (the floor of the root of floor(y) is the floor of y's root, so a cut tail only adds
        // "above")
        private static bool TryGuardSqrt(FullInt m, long e, long t, int digits, RoundingMode mode, bool negative, out FullDecimal result)
        {
            result = default;
            long e2 = e + 2;
            FullInt N;
            bool sticky = false;
            if (e2 >= 0)
            {
                CheckDigits(m.GetDecimalDigitCount() + e2);
                N = FullInt.MultiplyByPow10(m, (int)e2);
            }
            else
            {
                FullInt tail;
                (N, tail) = FullInt.DivRemByPow10(m, (int)-e2);
                sticky = !tail.IsZero;
            }
            var (q1, g) = FullInt.DivRemByPow10(FullInt.IntegerSqrt(N), 2);
            int gv = (int)g;
            if (!sticky && (gv == 0 || gv == 50)) return false;
            int half = gv >= 50 ? 1 : -1;                          // 50 here only with a cut tail: above half
            long scale = t - 1;
            if (RoundAway(mode, negative, half, !q1.IsEven))
            {
                q1 += FullInt.One;
                if (q1.GetDecimalDigitCount() > digits)
                {
                    q1 = FullInt.DivRemByPow10(q1, 1).Quotient;
                    scale--;
                }
            }
            result = FromMantissa(negative ? -q1 : q1, CheckScale(scale), copy: false);
            return true;
        }

        // The default path's exact root, if any: the value without trailing zeros m0 · 10^(−s0) is
        // r0^n · 10^(−n·sr) with r0 free of trailing zeros too (r0 not divisible by 10, so neither is
        // r0^n), hence n divides s0. The root r0 · 10^(−s0/n) then moves toward the ideal scale with
        // zeros while it has at most max(w, its digits) digits.
        private static bool TryExactRoot(FullInt m, long s, int n, long w, long ideal, bool negative, out FullDecimal result)
        {
            result = default;
            FullInt m0 = m;
            long s0 = s;
            StripZeros(ref m0, ref s0, long.MinValue / 2);
            if (s0 % n != 0) return false;
            var (r0, rem) = n == 2 ? FullInt.IntegerSqrtRem(m0) : FullInt.IntegerRootRem(m0, n);
            if (!rem.IsZero) return false;
            long sr = s0 / n, k = r0.GetDecimalDigitCount();
            long pad = Math.Min(ideal - sr, Math.Max(w, k) - k);   // ideal − sr ≤ the zeros stripped
            if (pad > 0)
            {
                r0 = FullInt.MultiplyByPow10(r0, (int)pad);
                sr += pad;
            }
            result = FromMantissa(negative ? -r0 : r0, CheckScale(sr), copy: false);
            return true;
        }

        // the explicit path's exact root for a large degree: kept toward the ideal scale while it has at
        // most `digits` digits, rounded otherwise
        private static bool TryExactRootExplicit(FullInt m, long s, int n, int digits, RoundingMode mode, long ideal, bool negative, out FullDecimal result)
        {
            result = default;
            FullInt m0 = m;
            long s0 = s;
            StripZeros(ref m0, ref s0, long.MinValue / 2);
            if (s0 % n != 0) return false;
            var (r0, rem) = n == 2 ? FullInt.IntegerSqrtRem(m0) : FullInt.IntegerRootRem(m0, n);
            if (!rem.IsZero) return false;
            long sr = s0 / n, k = r0.GetDecimalDigitCount();
            if (k > digits)
            {
                result = RoundToPrecision(FromMantissa(negative ? -r0 : r0, CheckScale(sr), copy: false), digits, mode);
                return true;
            }
            long pad = Math.Min(ideal - sr, digits - k);
            if (pad > 0)
            {
                r0 = FullInt.MultiplyByPow10(r0, (int)pad);
                sr += pad;
            }
            result = FromMantissa(negative ? -r0 : r0, CheckScale(sr), copy: false);
            return true;
        }

        // |x|^(1/n) = e^(ln|x| / n) by Ziv's loop (the root is inexact here), with the sign
        private static FullDecimal RootByLog(in FullDecimal ax, int n, int digits, RoundingMode mode, bool negative)
        {
            CheckFunctionArguments(digits, mode);
            long bits = StartBits(digits);
            while (true)
            {
                LnFixed(in ax, bits + 12, out FullInt a, out FullInt e, out long w);
                FullInt z = a / n, ez = e / n + 2;
                ExpFixed(z, ez, w, bits, out FullInt p, out FullInt ep, out long wp, out long k);
                if (TryRoundInterval(negative ? -p : p, ep, wp, digits, mode, k, out FullDecimal r)) return r;
                bits = NextBits(bits, digits);
            }
        }

        private static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        private static long CeilDiv(long a, long b) => a >= 0 ? (a + b - 1) / b : -(-a / b);

        // ---------------------------------------------------------------- the integer power

        /// <summary>
        /// value^exponent: exact for exponent ≥ 0 (the scale exponent · scale; value^0 = 1), and
        /// 1 / value^|exponent| by the default division for exponent &lt; 0 (max(19, the integer
        /// digits) significant digits, half to even). DivideByZeroException for 0 to a negative
        /// power; OverflowException beyond the resource rule or the scale range.
        /// </summary>
        public static FullDecimal Pow(FullDecimal value, int exponent)
        {
            if (exponent >= 0) return PowExact(in value, exponent);
            if (value.IsZero) throw new DivideByZeroException();
            FullDecimal p = PowExact(in value, -(long)exponent);
            return DivideCore(One, in p, 0, RoundingMode.HalfEven);
        }

        /// <summary>value^exponent rounded half to even to <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Pow(FullDecimal value, int exponent, int digits) => Pow(value, exponent, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Pow(FullDecimal, int, int, RoundingMode)"/>
        public static FullDecimal Pow(FullDecimal value, int exponent, int digits, MidpointRounding mode) =>
            Pow(value, exponent, digits, ToRoundingMode(mode));

        /// <summary>
        /// value^exponent rounded by the mode to <paramref name="digits"/> significant digits: an exact
        /// power with no more digits keeps its scale (as <see cref="RoundToPrecision(FullDecimal, int, RoundingMode)"/>),
        /// a negative exponent divides 1 by the exact power once (as Divide with digits).
        /// </summary>
        public static FullDecimal Pow(FullDecimal value, int exponent, int digits, RoundingMode mode)
        {
            CheckRootArguments(digits, mode);
            if (exponent >= 0) return RoundToPrecision(PowExact(in value, exponent), digits, mode);
            if (value.IsZero) throw new DivideByZeroException();
            FullDecimal p = PowExact(in value, -(long)exponent);
            return DivideCore(One, in p, digits, mode);
        }

        // exact x^n, n ≥ 0 (up to 2^31)
        private static FullDecimal PowExact(in FullDecimal x, long n)
        {
            if (n == 0) return One;
            if (n == 1) return x;
            int scale = CheckScale(n * x.Scale);
            if (x.IsZero) return new FullDecimal(0, 0, false, scale);
            bool negative = x.IsNegative && (n & 1) != 0;
            if (x._big is null && x._hi == 0 && x._lo == 1) return new FullDecimal(0, 1, negative, scale);
            CheckDigits(x.Precision * n);
            FullInt p = FullInt.Pow(FullInt.Abs(x.MantissaRef()), (int)n);   // |m| ≥ 2: n < 2^31 here
            return FromMantissa(negative ? -p : p, scale, copy: false);
        }
    }
}
