using System;

namespace FullNumerics
{
    // The exponential, the logarithms and the fractional power (design §1 principle 3, stage 9b):
    // correctly rounded to exactly `digits` significant digits in every mode (the default 19, strict),
    // by Ziv's strategy: an approximation in binary fixed point with a proven error bound, rounded
    // when the whole interval rounds alike, else again with more bits. The results are transcendental
    // or irrational except for the exact cases handled first (Exp(0) = 1, Log(1) = 0, Log10(10^k),
    // Log2(2^k), exact powers, exact Log(x, base)), so a decimal or a midpoint never lies inside the
    // interval for long and the loop ends. C# and C++ may take different turns and still agree bit for
    // bit: the result is the correctly rounded value.
    //
    // Fixed point: an integer A at scale B stands for A·2^(−B); an error bound E (same units) says the
    // true value lies in [(A − E)·2^(−B), (A + E)·2^(−B)].
    public readonly partial struct FullDecimal
    {
        // the largest `digits` of a function: the bits stay within an int shift
        private const int MaxFunctionDigits = 500_000_000;

        private static void CheckFunctionArguments(int digits, RoundingMode mode)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
            if (digits > MaxFunctionDigits) ThrowDigits(digits);
        }

        private static long StartBits(int digits) => 10L * digits / 3 + 24;

        private static long NextBits(long bits) => bits + bits / 2 + 32;

        // ================================================================ public API

        /// <summary>e^value to 19 significant digits, correctly rounded half to even; Exp(0) = 1.</summary>
        public static FullDecimal Exp(FullDecimal value) => ExpCore(in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>e^value correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Exp(FullDecimal value, int digits) => Exp(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Exp(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Exp(FullDecimal value, int digits, MidpointRounding mode) => Exp(value, digits, ToRoundingMode(mode));

        /// <summary>
        /// e^value correctly rounded by the mode to exactly <paramref name="digits"/> significant digits
        /// (Exp(0) is 1). OverflowException when the result's scale leaves ±MaxScale (|value| beyond
        /// about 2.47·10^9).
        /// </summary>
        public static FullDecimal Exp(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return ExpCore(in value, digits, mode);
        }

        /// <summary>
        /// The natural logarithm to 19 significant digits, correctly rounded half to even; Log(1) = 0.
        /// ArgumentOutOfRangeException for a value ≤ 0. (The precision comes with a mode,
        /// Log(value, digits, mode): Log(value, 10) is the logarithm to base 10.)
        /// </summary>
        public static FullDecimal Log(FullDecimal value) => LogCore(in value, DefaultDigits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Log(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Log(FullDecimal value, int digits, MidpointRounding mode) => Log(value, digits, ToRoundingMode(mode));

        /// <summary>The natural logarithm correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return LogCore(in value, digits, mode);
        }

        /// <summary>
        /// The logarithm to <paramref name="newBase"/> to 19 significant digits, correctly rounded half
        /// to even; exact when it is a short decimal (Log(8, 4) = 1.5, Log(1000, 10) = 3).
        /// ArgumentOutOfRangeException for a value ≤ 0, a base ≤ 0 or a base of 1.
        /// </summary>
        public static FullDecimal Log(FullDecimal value, FullDecimal newBase) => LogBaseCore(in value, in newBase, DefaultDigits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Log(FullDecimal, FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Log(FullDecimal value, FullDecimal newBase, int digits, MidpointRounding mode) =>
            Log(value, newBase, digits, ToRoundingMode(mode));

        /// <summary>The logarithm to <paramref name="newBase"/> correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log(FullDecimal value, FullDecimal newBase, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return LogBaseCore(in value, in newBase, digits, mode);
        }

        /// <summary>The logarithm to base 10 to 19 significant digits (exact for powers of ten: Log10(1000) = 3).</summary>
        public static FullDecimal Log10(FullDecimal value) => Log10Core(in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>The logarithm to base 10 correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log10(FullDecimal value, int digits) => Log10(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Log10(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Log10(FullDecimal value, int digits, MidpointRounding mode) => Log10(value, digits, ToRoundingMode(mode));

        /// <summary>The logarithm to base 10 correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log10(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return Log10Core(in value, digits, mode);
        }

        /// <summary>The logarithm to base 2 to 19 significant digits (exact for powers of two: Log2(0.125) = -3).</summary>
        public static FullDecimal Log2(FullDecimal value) => Log2Core(in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>The logarithm to base 2 correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log2(FullDecimal value, int digits) => Log2(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Log2(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Log2(FullDecimal value, int digits, MidpointRounding mode) => Log2(value, digits, ToRoundingMode(mode));

        /// <summary>The logarithm to base 2 correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Log2(FullDecimal value, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return Log2Core(in value, digits, mode);
        }

        /// <summary>
        /// value^exponent. An integral exponent is the integer power (exact, or 1 / value^|n| by the
        /// division rules); a fractional one gives the exact result when there is one (Pow(4, 0.5) = 2,
        /// at the scale closest to ceil(exponent · scale)), otherwise 19 significant digits correctly
        /// rounded half to even. ArgumentOutOfRangeException for a negative value with a fractional
        /// exponent, DivideByZeroException for 0 to a negative power.
        /// </summary>
        public static FullDecimal Pow(FullDecimal value, FullDecimal exponent) => PowCore(in value, in exponent, 0, RoundingMode.HalfEven);

        /// <summary>value^exponent correctly rounded half to even to <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Pow(FullDecimal value, FullDecimal exponent, int digits) => Pow(value, exponent, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Pow(FullDecimal, FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Pow(FullDecimal value, FullDecimal exponent, int digits, MidpointRounding mode) =>
            Pow(value, exponent, digits, ToRoundingMode(mode));

        /// <summary>
        /// value^exponent correctly rounded by the mode: an exact result with no more digits keeps the
        /// scale closest to ceil(exponent · scale), an inexact one has exactly <paramref name="digits"/>
        /// digits (an integral exponent as <see cref="Pow(FullDecimal, int, int, RoundingMode)"/>).
        /// </summary>
        public static FullDecimal Pow(FullDecimal value, FullDecimal exponent, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return PowCore(in value, in exponent, digits, mode);
        }

        // ================================================================ Exp

        private static FullDecimal ExpCore(in FullDecimal x, int digits, RoundingMode mode)
        {
            if (x.IsZero) return One;
            long ax = x.Precision - 1 - x.Scale;
            if (ax < -(digits + 3L))
            {
                // |x| < 10^(−digits−3): e^x lies strictly between 1 and its neighbour 1 ± 10^(−digits−5)
                // on the same side, below half a unit of either rounding: they round alike
                FullInt p = FullInt.MultiplyByPow10(FullInt.One, digits + 5);
                p = x.IsNegative ? p - FullInt.One : p + FullInt.One;
                return RoundToPrecision(FromMantissa(p, digits + 5, copy: false), digits, mode);
            }
            if (ax >= 10) throw new OverflowException("FullDecimal: Exp of a value this far from zero leaves the scale range.");
            long bits = StartBits(digits);
            while (true)
            {
                long bz = bits + 40;
                FullInt z = ToFixed(in x, bz);
                ExpFixed(z, FullInt.One, bz, bits, out FullInt p, out FullInt e, out long w, out long k);
                if (TryRoundInterval(p, e, w, digits, mode, k, out FullDecimal r)) return r;
                bits = NextBits(bits);
            }
        }

        // trunc(x · 2^b): error < 1
        private static FullInt ToFixed(in FullDecimal x, long b)
        {
            FullInt m = FullInt.Abs(x.MantissaRef());
            long s = x.Scale;
            FullInt f = s >= 0
                ? FullInt.DivRemByPow10(m << (int)b, (int)s).Quotient
                : FullInt.MultiplyByPow10(m, (int)-s) << (int)b;
            return x.IsNegative ? -f : f;
        }

        // value · 2^(to − from), floor (exact when to ≥ from)
        private static FullInt Rescale(FullInt v, long from, long to) =>
            to >= from ? v << (int)(to - from) : v >> (int)(from - to);

        // ceil(e · 2^(to − from)) for e ≥ 0
        private static FullInt RescaleUp(FullInt e, long from, long to)
        {
            if (to >= from) return e << (int)(to - from);
            int sh = (int)(from - to);
            FullInt q = e >> sh;
            return (q << sh) == e ? q : q + FullInt.One;
        }

        // e^z for z = Z·2^(−bz) ± EZ·2^(−bz), with about `bits` bits of relative precision:
        // e^z ∈ [(P − E)·2^(−W), (P + E)·2^(−W)] · 10^K. The argument is reduced by K·ln10
        // (|r| ≤ 1.16), halved j times, summed by Taylor and squared back.
        private static void ExpFixed(FullInt z, FullInt ez, long bz, long bits, out FullInt p, out FullInt e, out long w, out long k)
        {
            LogConstants(64, out _, out FullInt l64);
            FullInt az64 = FullInt.Abs(Rescale(z, bz, 64));
            k = (long)((az64 + (l64 >> 1)) / l64);
            if (z.IsNegative) k = -k;
            long ak = Math.Abs(k);
            int kb = BitLength(ak);
            long b1 = bits + kb + 8;
            LogConstants(b1, out _, out FullInt l10);
            FullInt r = Rescale(z, bz, b1) - l10 * k;
            // |Δr| in units of 2^(−b1): the rescaled error, the floor, ln10's error 2 per unit of k
            FullInt er = RescaleUp(ez, bz, b1) + FullInt.One + 2 * ak;

            int j = Math.Max(4, (int)(Math.Sqrt(bits) * 0.6));
            w = bits + 2L * j + 40;
            int W = (int)w;
            FullInt one = FullInt.One << W;
            FullInt y = Rescale(r, b1 + j, w);        // r / 2^j at scale W
            FullInt s = new FullInt(one), t = new FullInt(one);
            int n = 0;
            while (true)
            {
                n++;
                FullInt.Multiply(t, t, y);
                FullInt.ShiftRight(t, t, W);
                FullInt.DivRem(t, t, (ulong)n);
                if (t.IsZero) break;
                FullInt.Add(s, s, t);
            }
            for (int i = 0; i < j; i++)
            {
                FullInt.Multiply(s, s, s);
                FullInt.ShiftRight(s, s, W);
            }
            p = s;
            if (er.GetBitLength() > b1 - 24)
            {
                e = p;                                   // the argument is too coarse: no decision
                return;
            }
            // the computation: relative 2^(j+1)·(4n + 12)·2^(−W) (Taylor with about 2 units per
            // term, squarings doubling the relative error, the quadratic terms within the factor 2);
            // the argument: e^Δr − 1 ≤ 1.02·|Δr|
            FullInt mag = (p >> W) + 2;
            FullInt comp = (FullInt.One << (j + 1)) * (4L * n + 12);
            FullInt arg = RescaleUp(er * 2, b1, w);
            e = mag * (comp + arg) + 2;
        }

        // ================================================================ logarithms

        private static FullDecimal LogCore(in FullDecimal x, int digits, RoundingMode mode)
        {
            CheckLogArgument(in x, "value");
            if (IsOne(in x)) return Zero;
            long bits = StartBits(digits), extra = LnExtraBits(in x);
            while (true)
            {
                LnFixed(in x, bits + extra, out FullInt a, out FullInt e, out long w);
                if (TryRoundInterval(a, e, w, digits, mode, 0, out FullDecimal r)) return r;
                bits = NextBits(bits);
            }
        }

        private static FullDecimal Log10Core(in FullDecimal x, int digits, RoundingMode mode)
        {
            CheckLogArgument(in x, "value");
            FullDecimal st = x.StripTrailingZeros();
            if (st._big is null && st._hi == 0 && st._lo == 1) return ExactInteger(-(long)st.Scale, digits, mode);   // 10^k
            long bits = StartBits(digits), extra = LnExtraBits(in x);
            while (true)
            {
                LnFixed(in x, bits + extra, out FullInt a, out FullInt e, out long w);
                LogConstants(w, out _, out FullInt l10);
                int W = (int)w;
                FullInt q = (a << W) / l10;
                // q = a / l with l ≥ 2: (E + |q|·El) / l + the truncation, El = 2
                FullInt eq = (e + ((FullInt.Abs(q) >> W) + 1) * 2) / 2 + 2;
                if (TryRoundInterval(q, eq, w, digits, mode, 0, out FullDecimal r)) return r;
                bits = NextBits(bits);
            }
        }

        private static FullDecimal Log2Core(in FullDecimal x, int digits, RoundingMode mode)
        {
            CheckLogArgument(in x, "value");
            if (TryLog2Exact(in x, out long k)) return ExactInteger(k, digits, mode);
            long bits = StartBits(digits), extra = LnExtraBits(in x);
            while (true)
            {
                LnFixed(in x, bits + extra, out FullInt a, out FullInt e, out long w);
                LogConstants(w, out FullInt l2, out _);
                int W = (int)w;
                FullInt q = (a << W) / l2;
                // l = ln2 > 2/3: (E + |q|·El) · 3/2 + the truncation
                FullInt eq = (e + ((FullInt.Abs(q) >> W) + 1) * 2) * 3 / 2 + 2;
                if (TryRoundInterval(q, eq, w, digits, mode, 0, out FullDecimal r)) return r;
                bits = NextBits(bits);
            }
        }

        // an exact integer result at scale 0, rounded only when longer than `digits` (Log10(1E+300) to
        // one digit is 3E+2)
        private static FullDecimal ExactInteger(long k, int digits, RoundingMode mode)
        {
            var v = new FullDecimal(k, 0);
            return v.Precision <= digits ? v : RoundToPrecision(v, digits, mode);
        }

        // x = 2^k: m·10^(−s) without trailing zeros is 2^k (s = 0) or 5^s · 10^(−s) (k = −s)
        private static bool TryLog2Exact(in FullDecimal x, out long k)
        {
            k = 0;
            FullDecimal st = x.StripTrailingZeros();
            FullInt m = st.MantissaRef();
            int s = st.Scale;
            if (s == 0 && m.IsPowerOfTwo)
            {
                k = m.GetBitLength() - 1;
                return true;
            }
            if (s > 0 && m.GetDecimalDigitCount() == (long)Math.Floor(s * 0.69897000433601880479) + 1 && m == FullInt.Pow(5, s))
            {
                k = -s;
                return true;
            }
            return false;
        }

        private static FullDecimal LogBaseCore(in FullDecimal x, in FullDecimal b, int digits, RoundingMode mode)
        {
            CheckLogArgument(in x, "value");
            CheckLogArgument(in b, "newBase");
            if (IsOne(in b)) throw new ArgumentOutOfRangeException("newBase", "The logarithm to base 1.");
            if (IsOne(in x)) return Zero;
            if (b == 10) return Log10Core(in x, digits, mode);
            if (b == 2) return Log2Core(in x, digits, mode);
            long bits = StartBits(digits), ex = LnExtraBits(in x), eb = LnExtraBits(in b);
            for (int round = 0; ; round++)
            {
                LnFixed(in x, bits + ex + 8, out FullInt a, out FullInt e, out long w);
                LnFixed(in b, bits + eb + 8, out FullInt ab, out FullInt ebb, out long wb);
                if (wb > w) { a <<= (int)(wb - w); e <<= (int)(wb - w); w = wb; }
                else if (w > wb) { ab <<= (int)(w - wb); ebb <<= (int)(w - wb); }
                int W = (int)w;
                FullInt den = FullInt.Abs(ab) - ebb;
                if (den.Sign > 0)
                {
                    FullInt q = (a << W) / ab;
                    FullInt eq = ((e + ((FullInt.Abs(q) >> W) + 1) * ebb) << W) / den + 3;
                    if (TryRoundInterval(q, eq, w, digits, mode, 0, out FullDecimal r)) return r;
                    if (round == 1 && TryExactLog(in x, in b, q, w, digits, mode, out r)) return r;
                }
                bits = NextBits(bits);
            }
        }

        // Log(x, b) = p/q exactly when x^q = b^p; a finite decimal only for q = 2^i·5^j. The candidates
        // are the convergents of the approximation q̂ = Q·2^(−W); checked exactly while short.
        private static bool TryExactLog(in FullDecimal x, in FullDecimal b, FullInt approx, long w, int digits, RoundingMode mode, out FullDecimal result)
        {
            result = default;
            bool negative = approx.IsNegative;
            FullInt num = FullInt.Abs(approx), den = FullInt.One << (int)w;
            FullDecimal xs = x.StripTrailingZeros(), bs = b.StripTrailingZeros();
            long px = xs.Precision, pb = bs.Precision;
            long p0 = 0, q0 = 1, p1 = 1, q1 = 0;
            for (int i = 0; i < 64 && !den.IsZero; i++)
            {
                FullInt aq = num / den;
                if (aq.GetBitLength() > 40) break;
                long ai = (long)aq;
                FullInt rest = num - aq * den;
                num = den;
                den = rest;
                if (ai > (1L << 21) || (ai != 0 && q1 > (1L << 21) / Math.Max(1, ai))) break;
                long p2 = ai * p1 + p0, q2 = ai * q1 + q0;
                p0 = p1; q0 = q1; p1 = p2; q1 = q2;
                if (q2 > (1L << 20)) break;
                long qq = q2;
                while (qq % 2 == 0) qq /= 2;
                while (qq % 5 == 0) qq /= 5;
                if (qq != 1 || p2 == 0) continue;
                if (q2 * px + p2 * pb > 200_000) continue;
                long sp = negative ? -p2 : p2;
                // x^q = b^p (p ≥ 0) or x^q · b^(−p) = 1
                FullDecimal lhs = PowExact(in xs, q2);
                bool equal = sp >= 0 ? lhs == PowExact(in bs, sp) : lhs * PowExact(in bs, -sp) == One;
                if (!equal) continue;
                // p/q as a decimal: q = 2^i·5^j, ×(10^n / q)
                int n2 = 0, n5 = 0;
                for (long t = q2; t % 2 == 0; t /= 2) n2++;
                for (long t = q2; t % 5 == 0; t /= 5) n5++;
                int nd = Math.Max(n2, n5);
                FullInt mant = (FullInt)sp * (FullInt.Pow(10, nd) / q2);
                long sc = nd;
                StripZeros(ref mant, ref sc, 0);                     // an integer keeps scale 0
                var v = FromMantissa(mant, (int)sc, copy: false);
                result = v.Precision <= digits ? v : RoundToPrecision(v, digits, mode);
                return true;
            }
            return false;
        }

        private static void CheckLogArgument(in FullDecimal x, string name)
        {
            if (x.Sign <= 0) throw new ArgumentOutOfRangeException(name, "The logarithm of a value that is not positive.");
        }

        // x == 1 by value (1, 1.0, 1.000, 10E-1)
        private static bool IsOne(in FullDecimal x) => x == One;

        // the absolute bits beyond the relative ones that ln x needs: |ln x| ≥ |x − 1| / 2 for
        // 0.5 ≤ x < 2, |ln x| ≥ ln 2 elsewhere
        private static long LnExtraBits(in FullDecimal x)
        {
            if (!InNearRange(in x)) return 2;
            FullDecimal d = x - One;
            long e1 = d.Precision - 1 - d.Scale;                   // the adjusted exponent of x − 1
            return e1 < 0 ? -e1 * 10 / 3 + 4 : 2;
        }

        // 0.5 ≤ x < 2
        private static bool InNearRange(in FullDecimal x) => Compare(x, s_half) >= 0 && Compare(x, s_two) < 0;

        private static readonly FullDecimal s_half = new FullDecimal(5, 1), s_two = new FullDecimal(2, 0);

        // ln x for x > 0 with about `babs` bits of absolute precision: |ln x − A·2^(−W)| ≤ E·2^(−W).
        // x = y · 2^k · 10^K with y in [0.5, 2) (k = K = 0 for x there, so no cancellation near 1),
        // otherwise y in [0.75, 1.5); y is taken to its 2^j-th root by square roots, then
        // ln y = 2^(j+1) · atanh((y − 1) / (y + 1)).
        private static void LnFixed(in FullDecimal x, long babs, out FullInt a, out FullInt e, out long w)
        {
            FullInt m = FullInt.Abs(x.MantissaRef());
            long s = x.Scale, d = x.Precision;
            long bigK = 0, pow10;
            int k = 0;
            if (InNearRange(in x))
            {
                pow10 = s;                                         // ≥ 0 here: y = m / 10^s
            }
            else
            {
                bigK = d - 1 - s;                                  // x = x' · 10^K, x' = m / 10^(d−1) in [1, 10)
                pow10 = d - 1;
                // the leading two digits choose 2^k: y = x' / 2^k in [0.75, 1.5)
                long lead = d >= 2 ? (long)FullInt.DivRemByPow10(m, (int)(d - 2)).Quotient : (long)m * 10;
                k = lead >= 60 ? 3 : lead >= 30 ? 2 : lead >= 15 ? 1 : 0;
            }
            int jdef = Math.Max(0, (int)(Math.Sqrt(babs) * 0.5));
            int kbits = BitLength(Math.Abs(bigK));
            w = babs + jdef + BitLength(babs) + kbits + 12;
            int W = (int)w;
            FullInt y = FullInt.DivRemByPow10(m << (W - k), (int)pow10).Quotient;   // error < 1
            LnCore(y, W, jdef, out a, out e);
            if (k != 0 || bigK != 0)
            {
                LogConstants(w, out FullInt l2, out FullInt l10);
                a = a + l2 * k + l10 * bigK;
                e = e + 2 * k + 2 * Math.Abs(bigK) + 1;
            }
        }

        // the bits of v ≥ 0 (0 for 0); netstandard2.0 has no BitOperations
        // ln y for y = Y·2^(−W) in [0.5, 2), Y within 1 unit of y (or exact): about 2^(−W)·2^(j+1)·(2n + 8)
        // absolute. Square roots j times (not near 1), then 2^(j+1)·atanh((y − 1)/(y + 1)); the series
        // on |z| so that no floor of a negative term sticks at −1.
        private static void LnCore(FullInt y, int W, int jdef, out FullInt a, out FullInt e)
        {
            FullInt one = FullInt.One << W;
            int j = (FullInt.Abs(y - one) >> (W - 8)).IsZero ? 0 : jdef;          // near 1: no roots
            for (int i = 0; i < j; i++) y = FullInt.IntegerSqrt(y << W);           // error stays ≤ 4
            FullInt num = y - one;
            bool negative = num.IsNegative;
            FullInt z = (FullInt.Abs(num) << W) / (y + one);                       // |z| ≤ 1/3, error ≤ 5
            FullInt z2 = (z * z) >> W;
            FullInt sum = new FullInt(z), term = new FullInt(z), part = new FullInt();
            long n = 1;
            for (ulong i = 3; ; i += 2)
            {
                FullInt.Multiply(term, term, z2);
                FullInt.ShiftRight(term, term, W);
                if (term.IsZero) break;
                FullInt.DivRem(part, term, i);
                FullInt.Add(sum, sum, part);
                n++;
            }
            if (negative) sum = -sum;
            // atanh's error: z's 5 units · 1/(1 − z²) ≤ 5.7, about 2 units per term
            a = sum << (j + 1);
            e = (FullInt)(2 * n + 8) << (j + 1);
        }

        // ln y for y = Y·2^(−W) > 0 known within EY units (Y > EY): normalized by 2^k into [1, 2) when
        // outside [0.5, 2) (no cancellation then), the input error added as EY / (Y − EY).
        private static void LnOfFixed(FullInt y, FullInt ey, long w, out FullInt a, out FullInt e)
        {
            int W = (int)w;
            FullInt one = FullInt.One << W;
            long k = 0;
            FullInt yp = y;
            if (y < (one >> 1) || y >= (one << 1))
            {
                k = y.GetBitLength() - 1 - w;                                         // y / 2^k in [1, 2)
                yp = k > 0 ? y >> (int)k : y << (int)-k;
            }
            LnCore(yp, W, Math.Max(0, (int)(Math.Sqrt(w) * 0.5)), out a, out e);
            e = e + ((ey << W) / (y - ey)) + 1;
            if (k != 0)
            {
                LogConstants(w, out FullInt l2, out _);
                a = a + l2 * k;
                e = e + 2 * Math.Abs(k);
            }
        }

        private static int BitLength(long v)
        {
            int n = 0;
            for (ulong u = (ulong)v; u != 0; u >>= 1) n++;
            return n;
        }

        // ================================================================ Pow with a FullDecimal exponent

        private static FullDecimal PowCore(in FullDecimal x, in FullDecimal y, int digits, RoundingMode mode)
        {
            if (y.IsZero) return One;
            FullDecimal ys = y.StripTrailingZeros();
            if (ys.Scale <= 0)
            {
                // an integral exponent: the integer power when it fits an int
                if (ys.Precision - ys.Scale <= 10)
                {
                    FullInt n = FullInt.MultiplyByPow10(ys.MantissaRef(), -ys.Scale);
                    if (n >= int.MinValue && n <= int.MaxValue)
                        return digits == 0 ? Pow(x, (int)n) : Pow(x, (int)n, digits, mode);
                }
                return PowLargeIntegral(in x, in ys, digits, mode);
            }
            if (x.IsZero)
            {
                if (y.IsNegative) throw new DivideByZeroException();
                return new FullDecimal(0, 0, false, CheckScale(IdealPowScale(in ys, x.Scale)));
            }
            if (x.IsNegative) throw new ArgumentOutOfRangeException("value", "A negative value to a fractional power.");
            if (TryExactPow(in x, in ys, digits, mode, out FullDecimal exact)) return exact;
            return PowZiv(in x, in ys, digits == 0 ? DefaultDigits : digits, digits == 0 ? RoundingMode.HalfEven : mode);
        }

        // an integral exponent beyond int: ±1 and powers of ten exactly; zero; otherwise the default
        // path's exact power is beyond the resource rule, a negative one or the explicit path rounds
        private static FullDecimal PowLargeIntegral(in FullDecimal x, in FullDecimal ys, int digits, RoundingMode mode)
        {
            bool negativeExponent = ys.IsNegative;
            if (x.IsZero)
            {
                if (negativeExponent) throw new DivideByZeroException();
                if (x.Scale == 0) return Zero;
                throw new OverflowException("FullDecimal: the scale of the power leaves the scale range.");
            }
            FullDecimal xs = x.StripTrailingZeros();
            if (xs._big is null && xs._hi == 0 && xs._lo == 1)
            {
                // ±10^(−s0) to the power n: the sign by n's parity, the scale n·s0
                if (xs.Scale != 0) throw new OverflowException("FullDecimal: the scale of the power leaves the scale range.");
                bool odd = !FullInt.MultiplyByPow10(ys.MantissaRef(), -ys.Scale).IsEven;
                return x.IsNegative && odd ? MinusOne : One;
            }
            // the default path computes the exact power (as Pow(x, int)): beyond the resource rule
            if (digits == 0) ThrowDigits(long.MaxValue);
            if (x.IsNegative)
            {
                bool odd = !FullInt.MultiplyByPow10(ys.MantissaRef(), -ys.Scale).IsEven;
                FullDecimal r = PowZiv(Abs(x), in ys, digits, NegateMode(mode, odd));
                return odd ? -r : r;
            }
            return PowZiv(in x, in ys, digits, mode);
        }

        // the mode on |r| for a result −|r|: Floor and Ceiling swap
        private static RoundingMode NegateMode(RoundingMode mode, bool negative) =>
            !negative ? mode : mode == RoundingMode.Floor ? RoundingMode.Ceiling : mode == RoundingMode.Ceiling ? RoundingMode.Floor : mode;

        // ceil(y · s): the ideal scale of an exact power
        private static long IdealPowScale(in FullDecimal ys, long s)
        {
            FullDecimal v = Ceiling(ys * s);
            FullInt i = v.MantissaRef();
            if (v.Scale < 0) i = FullInt.MultiplyByPow10(i, -v.Scale);
            if (i > MaxScale) return MaxScale + 1L;
            if (i < -MaxScale) return -MaxScale - 1L;
            return (long)i;
        }

        // x^(a/q) for x = A/B in lowest terms (B = 2^bi·5^bj) is rational when A and B are q-th
        // powers; a finite decimal when the denominator of the result has only the factors 2 and 5.
        private static bool TryExactPow(in FullDecimal x, in FullDecimal ys, int digits, RoundingMode mode, out FullDecimal result)
        {
            result = default;
            // y = a / q in lowest terms, q = 2^i·5^j
            FullInt my = ys.MantissaRef();
            long sy = ys.Scale;                                     // > 0
            long i2 = sy - Math.Min(sy, (long)FullInt.TrailingZeroCount(FullInt.Abs(my)));
            long v5 = 0;
            FullInt t5 = FullInt.Abs(my);
            while (v5 < sy && FullInt.DivRem(null, t5, 5UL) == 0) { t5 = t5 / 5; v5++; }
            long i5 = sy - v5;
            // x = A / B in lowest terms
            FullDecimal xs = x.StripTrailingZeros();
            FullInt m0 = xs.MantissaRef();
            long s0 = xs.Scale, bi = 0, bj = 0;
            FullInt bigA;
            if (s0 <= 0) bigA = FullInt.MultiplyByPow10(m0, (int)-s0);
            else
            {
                bi = s0; bj = s0;
                bigA = m0;
                if (m0.IsEven)
                {
                    long c = Math.Min(s0, (long)FullInt.TrailingZeroCount(m0));
                    bigA = m0 >> (int)c;
                    bi -= c;
                }
                else
                {
                    while (bj > 0 && FullInt.DivRem(null, bigA, 5UL) == 0) { bigA = bigA / 5; bj--; }
                }
            }
            // q divides bi and bj, and A is a q-th power
            if (i2 > 62 || i5 > 26) return false;
            long q = (1L << (int)i2);
            for (long t = 0; t < i5; t++) { if (q > long.MaxValue / 5) return false; q *= 5; }
            if (bi % q != 0 || bj % q != 0) return false;
            if (!bigA.IsOne && q > bigA.GetBitLength()) return false;
            FullInt ra = bigA;
            if (q > 1 && !bigA.IsOne)
            {
                var (root, rem) = FullInt.IntegerRootRem(bigA, (int)q);   // q ≤ bit length < 2^31
                if (!rem.IsZero) return false;
                ra = root;
            }
            long rbi = bi / q, rbj = bj / q;                        // RB = 2^rbi · 5^rbj
            FullInt a = my / FullInt.Pow(2, (int)(sy - i2)) / FullInt.Pow(5, (int)(sy - i5));   // the numerator a = my·q/10^sy
            if (a.GetBitLength() > 62) return false;
            long al = (long)a;
            // the value (RA / RB)^a: numerator and denominator 2^u·5^v
            FullInt numer;
            long u, v;
            if (al > 0)
            {
                numer = ra;
                u = rbi * al;
                v = rbj * al;
            }
            else
            {
                // (RB / RA)^|a|: RA must be 2^c·5^e
                FullInt r = ra;
                long c2 = (long)FullInt.TrailingZeroCount(r);
                r >>= (int)c2;
                long c5 = 0;
                while (FullInt.DivRem(null, r, 5UL) == 0) { r = r / 5; c5++; }
                if (!r.IsOne) return false;
                numer = FullInt.Pow(2, (int)rbi) * FullInt.Pow(5, (int)rbj);
                u = c2 * -al;
                v = c5 * -al;
            }
            long absA = Math.Abs(al);
            long nd = Math.Max(u, v);
            // the size: |a|·digits(numer) + the padding; a long exact value on the explicit path has more
            // than digits + 1 digits, so the interval loop decides it
            long estimate = absA * numer.GetDecimalDigitCount() + nd;
            if (digits > 0 && estimate > Math.Max(2_000_000L, 4L * digits)) return false;
            CheckDigits(estimate);
            CheckScale(nd);
            FullInt mant = FullInt.Pow(numer, (int)Math.Min(absA, int.MaxValue));
            if (nd > u) mant *= FullInt.Pow(2, (int)(nd - u));
            if (nd > v) mant *= FullInt.Pow(5, (int)(nd - v));
            long sc = nd;
            StripZeros(ref mant, ref sc, long.MinValue / 2);
            long kd = mant.GetDecimalDigitCount();
            long ideal = IdealPowScale(in ys, x.Scale);
            long limit = digits == 0 ? Math.Max(DefaultDigits, kd) : digits;
            if (kd > limit)
            {
                result = RoundToPrecision(FromMantissa(mant, CheckScale(sc), copy: false), digits, mode);
                return true;
            }
            long pad = Math.Min(ideal - sc, limit - kd);
            if (pad > 0)
            {
                mant = FullInt.MultiplyByPow10(mant, (int)pad);
                sc += pad;
            }
            result = FromMantissa(mant, CheckScale(sc), copy: false);
            return true;
        }

        // x^y = e^(y · ln x) for x > 0, correctly rounded (the exact cases are excluded)
        private static FullDecimal PowZiv(in FullDecimal x, in FullDecimal y, int digits, RoundingMode mode)
        {
            long bits = StartBits(digits);
            long ay = y.Precision - 1 - y.Scale;                    // the adjusted exponent of y
            long ybits = ay > 0 ? ay * 10 / 3 + 4 : 2;
            FullInt my = y.MantissaRef();
            long sy = y.Scale;
            while (true)
            {
                LnFixed(in x, bits + ybits + 12, out FullInt a, out FullInt e, out long w);
                FullInt z, ez;
                if (sy >= 0)
                {
                    z = FullInt.DivRemByPow10(a * my, (int)sy).Quotient;
                    ez = FullInt.DivRemByPow10(e * FullInt.Abs(my), (int)sy).Quotient + 2;
                }
                else
                {
                    z = FullInt.MultiplyByPow10(a * my, (int)-sy);
                    ez = FullInt.MultiplyByPow10(e * FullInt.Abs(my), (int)-sy) + 1;
                }
                if ((FullInt.Abs(z) >> (int)w) >= 10_000_000_000L)
                    throw new OverflowException("FullDecimal: the power leaves the scale range.");
                ExpFixed(z, ez, w, bits, out FullInt p, out FullInt ep, out long wp, out long k);
                if (TryRoundInterval(p, ep, wp, digits, mode, k, out FullDecimal r)) return r;
                bits = NextBits(bits);
            }
        }

        // ================================================================ rounding an interval

        // The true value lies in [(a − e)·2^(−b), (a + e)·2^(−b)] · 10^tenPower and is neither a
        // decimal nor a midpoint at the precision. Rounded to exactly `digits` digits when every point
        // of the interval lies in the same half unit (then they all round alike), else false.
        private static bool TryRoundInterval(FullInt a, FullInt e, long b, int digits, RoundingMode mode, long tenPower, out FullDecimal result)
        {
            result = default;
            FullInt lo = a - e, hi = a + e;
            if (lo.Sign <= 0 && hi.Sign >= 0) return false;
            bool negative = hi.Sign < 0;
            if (negative)
            {
                FullInt t = -hi;
                hi = -lo;
                lo = t;
            }
            long t10 = digits - 1 - AdjustedExponent(lo, b);
            FullInt hl = FloorScaled(lo << 1, b, t10), hh = FloorScaled(hi << 1, b, t10);
            if (hl != hh) return false;
            FullInt q = hl >> 1;
            int half = hl.IsEven ? -1 : 1;
            if (RoundAway(mode, negative, half, !q.IsEven))
            {
                q += FullInt.One;
                if (q.GetDecimalDigitCount() > digits)
                {
                    q = FullInt.DivRemByPow10(q, 1).Quotient;
                    t10--;
                }
            }
            result = FromMantissa(negative ? -q : q, CheckScale(t10 - tenPower), copy: false);
            return true;
        }

        // floor(a · 10^t / 2^b) for a ≥ 0
        private static FullInt FloorScaled(FullInt a, long b, long t)
        {
            FullInt n = a;
            if (t > 0) n = FullInt.MultiplyByPow10(n, (int)t);
            if (b > 0) n >>= (int)b;
            else if (b < 0) n <<= (int)-b;
            if (t < 0) n = FullInt.DivRemByPow10(n, (int)-t).Quotient;
            return n;
        }

        // floor(log10(a · 2^(−b))) for a > 0
        private static long AdjustedExponent(FullInt a, long b)
        {
            long bitsAbove = a.GetBitLength() - 1 - b;              // 2^bitsAbove ≤ value < 2^(bitsAbove+1)
            long est = FloorDiv(bitsAbove * 30103, 100000);
            while (true)
            {
                FullInt v = FloorScaled(a, b, -est);                // floor(value / 10^est)
                if (v.IsZero) { est--; continue; }
                if (v.GetDecimalDigitCount() > 1) { est++; continue; }
                return est;
            }
        }

        // ================================================================ ln 2 and ln 10

        private sealed class LogConstantsCache
        {
            public readonly long Bits;
            public readonly FullInt Ln2, Ln10;

            public LogConstantsCache(long bits, FullInt ln2, FullInt ln10)
            {
                Bits = bits;
                Ln2 = ln2;
                Ln10 = ln10;
            }
        }

        private static volatile LogConstantsCache? s_logConstants;

        // ln2·2^bits and ln10·2^bits, each within 2 units; computed once to the largest precision
        // asked so far (never changed in place: a cache object is replaced whole)
        private static void LogConstants(long bits, out FullInt ln2, out FullInt ln10)
        {
            LogConstantsCache? c = s_logConstants;
            if (c is null || c.Bits < bits)
            {
                c = ComputeLogConstants(Math.Max(bits, c is null ? 512 : c.Bits * 2));
                s_logConstants = c;
            }
            int shift = (int)(c.Bits - bits);
            ln2 = c.Ln2 >> shift;
            ln10 = c.Ln10 >> shift;
        }

        // ln 2 = 14·atanh(1/31) + 10·atanh(1/49) + 6·atanh(1/161),
        // ln 10 = 46·atanh(1/31) + 34·atanh(1/49) + 20·atanh(1/161)
        private static LogConstantsCache ComputeLogConstants(long bits)
        {
            long w = bits + 2L * BitLength(bits) + 16;
            FullInt a = AtanhInverse(31, w), b = AtanhInverse(49, w), c = AtanhInverse(161, w);
            int sh = (int)(w - bits);
            FullInt ln2 = (a * 14 + b * 10 + c * 6) >> sh;
            FullInt ln10 = (a * 46 + b * 34 + c * 20) >> sh;
            return new LogConstantsCache(bits, ln2, ln10);
        }

        // atanh(1/q)·2^w = Σ 2^w / ((2k+1)·q^(2k+1)), within 2.1 units per term
        private static FullInt AtanhInverse(ulong q, long w)
        {
            FullInt t = new FullInt();
            FullInt.DivRem(t, FullInt.One << (int)w, q);
            FullInt sum = new FullInt(t), part = new FullInt();
            ulong q2 = q * q;
            for (ulong k = 3; ; k += 2)
            {
                FullInt.DivRem(t, t, q2);
                if (t.IsZero) break;
                FullInt.DivRem(part, t, k);
                FullInt.Add(sum, sum, part);
            }
            return sum;
        }
    }
}
