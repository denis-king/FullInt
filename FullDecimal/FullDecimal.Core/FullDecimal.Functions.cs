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
            if (digits > MaxFunctionDigits)
                throw new OverflowException($"FullDecimal: {digits} digits asked of a function, above the functions' limit of {MaxFunctionDigits}.");
        }

        private static long StartBits(int digits) => 10L * digits / 3 + 24;

        // the working precision of any function stays below this (shifts take an int, and the
        // resource rule): beyond it OverflowException, before anything is allocated
        private const long MaxWorkBits = 1_900_000_000;

        private static void CheckBits(long bits)
        {
            if (bits > MaxWorkBits) ThrowWorkBits();
        }

        private static void ThrowWorkBits() =>
            throw new OverflowException("FullDecimal: the function would need a working precision above the resource limit.");

        // Ziv's next precision. A rounding that is not decided at 4× the start precision (plus 8192
        // bits) means an exact case that was not recognized: OverflowException instead of growing
        // forever (a true hard case needs that many extra digits with probability about 10^(−2500))
        private static long NextBits(long bits, int digits)
        {
            long next = bits + bits / 2 + 32;
            if (next > Math.Min(MaxWorkBits, 4 * StartBits(digits) + 8192))
                throw new OverflowException("FullDecimal: the rounding could not be decided within the working precision limit.");
            return next;
        }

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

        private static FullDecimal ExpCore(in FullDecimal x, int digits, RoundingMode mode) => ExpCore(in x, digits, mode, -1);

        // for the tests: Exp by one path (0 Taylor, 1 bit-burst)
        internal static FullDecimal ExpByPath(FullDecimal x, int digits, RoundingMode mode, int burst) => ExpCore(in x, digits, mode, burst);

        private static FullDecimal ExpCore(in FullDecimal x, int digits, RoundingMode mode, int burst)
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
                ExpFixed(z, FullInt.One, bz, bits, burst, out FullInt p, out FullInt e, out long w, out long k);
                if (TryRoundInterval(p, e, w, digits, mode, k, out FullDecimal r)) return r;
                bits = NextBits(bits, digits);
            }
        }

        // trunc(x · 2^b): error < 1
        private static FullInt ToFixed(in FullDecimal x, long b)
        {
            CheckBits(b);
            if (x.Scale < 0) CheckBits(b + (x.Precision - (long)x.Scale) * 10 / 3);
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
        // the bit-burst path (Series/BitBurst.cs) from this many bits; below it Taylor with halvings
        internal const long ExpBurstBits = 6000;   // about 1800 digits: measured crossover (stage 11b)

        private static void ExpFixed(FullInt z, FullInt ez, long bz, long bits, out FullInt p, out FullInt e, out long w, out long k) =>
            ExpFixed(z, ez, bz, bits, -1, out p, out e, out w, out k);

        // burst: −1 by the threshold, 0 Taylor, 1 bit-burst (the tests compare both)
        private static void ExpFixed(FullInt z, FullInt ez, long bz, long bits, int burst, out FullInt p, out FullInt e, out long w, out long k)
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

            bool useBurst = burst == 1 || (burst < 0 && bits >= ExpBurstBits);
            if (useBurst && 3 * b1 < int.MaxValue / 2)
            {
                // e^r·2^w within cerr units; the argument's error as below
                w = bits + 40;
                p = BitBurst.Exp(r, b1, w, out long cerr);
                if (er.GetBitLength() > b1 - 24)
                {
                    e = p;
                    return;
                }
                FullInt magB = (p >> (int)w) + 2;
                e = (FullInt)cerr + magB * RescaleUp(er * 2, b1, w) + 2;
                return;
            }

            // j halvings: a Taylor term costs a product and a division, a squaring a product only,
            // so more halvings than terms pay (1.2·√bits measured best from 19 to 5000 digits, stage 11)
            int j = Math.Max(4, (int)(Math.Sqrt(bits) * 1.2));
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

        // for the tests: Log by one path (0 the series, 1 Newton on the bit-burst exp)
        internal static FullDecimal LogByPath(FullDecimal x, int digits, RoundingMode mode, int newton) => LogCore(in x, digits, mode, newton);

        private static FullDecimal LogCore(in FullDecimal x, int digits, RoundingMode mode, int newton = -1)
        {
            CheckLogArgument(in x, "value");
            if (IsOne(in x)) return Zero;
            long bits = StartBits(digits), extra = LnExtraBits(in x);
            while (true)
            {
                LnFixed(in x, bits + extra, out FullInt a, out FullInt e, out long w, newton);
                if (TryRoundInterval(a, e, w, digits, mode, 0, out FullDecimal r)) return r;
                bits = NextBits(bits, digits);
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
                bits = NextBits(bits, digits);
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
                bits = NextBits(bits, digits);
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
            if (s > 0 && !m.IsEven && Math.Abs(m.GetDecimalDigitCount() - (s * 0.69897000433601880479 + 1)) < 2 && m == FullInt.Pow(5, s))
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
                bits = NextBits(bits, digits);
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
            FullInt mx = FullInt.Abs(xs.MantissaRef()), mb = FullInt.Abs(bs.MantissaRef());
            double lx = mx.IsOne ? 0 : Log10Upper(mx), lb = mb.IsOne ? 0 : Log10Upper(mb);
            long p0 = 0, q0 = 1, p1 = 1, q1 = 0;
            for (int i = 0; i < 64 && !den.IsZero; i++)
            {
                FullInt aq = num / den;
                if (aq.GetBitLength() > 40) break;
                long ai = (long)aq;
                FullInt rest = num - aq * den;
                num = den;
                den = rest;
                // the integer part (i = 0) may be large (Log(1E+1000000000, 100) = 5E+8); later partial
                // quotients only grow q
                if ((i > 0 && ai > (1L << 21)) || (ai != 0 && q1 > (1L << 21) / Math.Max(1, ai))) break;
                long p2 = ai * p1 + p0, q2 = ai * q1 + q0;
                p0 = p1; q0 = q1; p1 = p2; q1 = q2;
                if (q2 > (1L << 20)) break;
                long qq = q2;
                while (qq % 2 == 0) qq /= 2;
                while (qq % 5 == 0) qq /= 5;
                if (qq != 1 || p2 == 0) continue;
                // the work: the digits of the two mantissa powers (1 for a mantissa 1, as 10^k)
                if (q2 * lx + p2 * lb > 200_000) continue;
                long sp = negative ? -p2 : p2;
                // x^q = b^p (p ≥ 0) or x^q · b^(−p) = 1, on the mantissas without trailing zeros (their
                // powers have none either) and the scales, so no scale leaves its range
                if (!TryMulLong(p2, bs.Scale, out long pScale)) continue;
                long qScale = q2 * xs.Scale;                         // |q| ≤ 2^20
                bool equal;
                if (sp >= 0)
                    equal = qScale == pScale && (mx.IsOne ? mb.IsOne : !mb.IsOne && FullInt.Pow(mx, (int)q2) == FullInt.Pow(mb, (int)sp));
                else
                {
                    // x^q · b^|p| = 1: mx^q · mb^|p| = 10^(q·sx + |p|·sb) (the product may gain zeros)
                    long e10 = qScale + pScale;
                    equal = false;
                    if (e10 >= 0 && e10 <= 400_000)
                    {
                        FullInt prod = (mx.IsOne ? FullInt.One : FullInt.Pow(mx, (int)q2)) * (mb.IsOne ? FullInt.One : FullInt.Pow(mb, (int)p2));
                        equal = prod.GetDecimalDigitCount() == e10 + 1 && prod == FullInt.MultiplyByPow10(FullInt.One, (int)e10);
                    }
                }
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
        private static void LnFixed(in FullDecimal x, long babs, out FullInt a, out FullInt e, out long w, int newton = -1)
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
            CheckBits(w + (long)x.Precision * 10 / 3);
            int W = (int)w;
            FullInt y = FullInt.DivRemByPow10(m << (W - k), (int)pow10).Quotient;   // error < 1
            LnCore(y, W, jdef, newton, out a, out e);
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
        private static void LnCore(FullInt y, int W, int jdef, out FullInt a, out FullInt e) =>
            LnCore(y, W, jdef, -1, out a, out e);

        // the Newton path on the bit-burst exp from this many bits; below it the atanh series
        internal static long LnNewtonBits = 6000;

        // newton: −1 by the threshold, 0 the series, 1 Newton (the tests compare both)
        private static void LnCore(FullInt y, int W, int jdef, int newton, out FullInt a, out FullInt e)
        {
            if (newton == 1 || (newton < 0 && W >= LnNewtonBits))
            {
                LnNewton(y, W, newton, out a, out e);
                return;
            }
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

        // ln y for y = Y·2^(−W) in [0.5, 2), Y within 1 unit, by one Newton step on e^x = y:
        // a₀ = ln y to about W/2 + 32 bits (recursively), u = y·e^(−a₀) − 1, ln y = a₀ + ln(1 + u) ≈ a₀ + u.
        // The error: e^(−a₀)'s (bit-burst) times y < 2, Y's unit times e^(−a₀) < 2, the floor, and
        // |ln(1 + u) − u| ≤ u² (|u| tiny) with |u| ≤ a₀'s error (about E₀² · 2^(−W)).
        private static void LnNewton(FullInt y, int W, int newton, out FullInt a, out FullInt e)
        {
            int W0 = W / 2 + 32;
            if (W0 >= W - 16)
            {
                LnCore(y, W, Math.Max(0, (int)(Math.Sqrt(W) * 0.5)), 0, out a, out e);
                return;
            }
            int sh = W - W0;
            LnCore(y >> sh, W0, Math.Max(0, (int)(Math.Sqrt(W0) * 0.5)), newton == 1 ? 0 : -1, out FullInt a0, out FullInt e0);
            // y >> sh is within 2 units of y at W0: e0 + 2·2 (1/y ≤ 2) covers it
            FullInt e0w = (e0 + 4) << sh;                          // a₀'s error at W
            FullInt a0w = a0 << sh;
            FullInt t = BitBurst.Exp(-a0w, W, W, out long cerr);   // e^(−a₀)·2^W, |a₀| ≤ ln 2 + tiny
            FullInt u = ((y * t) >> W) - (FullInt.One << W);
            a = a0w + u;
            e = (FullInt)(2 * cerr + 2 + 1 + 1) + ((e0w * e0w) >> (W - 1)) + 1;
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
            if (IsOne(in x)) return FinishExactPow(FullInt.One, 0, in ys, x.Scale, digits, mode);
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
                bool odd = IsOddIntegral(in ys);
                return x.IsNegative && odd ? MinusOne : One;
            }
            // the default path computes the exact power (as Pow(x, int)): beyond the resource rule
            if (digits == 0) ThrowDigits(long.MaxValue);
            if (x.IsNegative)
            {
                bool odd = IsOddIntegral(in ys);
                FullDecimal r = PowZiv(Abs(x), in ys, digits, NegateMode(mode, odd));
                return odd ? -r : r;
            }
            return PowZiv(in x, in ys, digits, mode);
        }

        // an integral ys without trailing zeros (scale ≤ 0) is odd only at scale 0 with an odd mantissa:
        // a factor 10^k (k > 0) makes it even, and 10^k is never built
        private static bool IsOddIntegral(in FullDecimal ys) => ys.Scale == 0 && !ys.MantissaRef().IsEven;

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

        // x^(a/q) for x = P0 · 2^E2 · 5^E5 (P0 free of 2 and 5) is rational when P0 is a q-th power and q
        // divides E2 and E5; a finite decimal when the denominator of the result has only the factors 2
        // and 5. No power of ten is built (x = 1E+1000000 is 2^1000000 · 5^1000000).
        private static bool TryExactPow(in FullDecimal x, in FullDecimal ys, int digits, RoundingMode mode, out FullDecimal result)
        {
            result = default;
            // y = a / q in lowest terms, q = 2^i2 · 5^i5 (ys has no trailing zeros, scale > 0)
            FullInt my = ys.MantissaRef(), amy = FullInt.Abs(my);
            long sy = ys.Scale;
            long t2 = Math.Min(sy, (long)FullInt.TrailingZeroCount(amy));
            long t5 = Valuation5(amy, sy - 0, out _);
            long i2 = sy - t2, i5 = sy - Math.Min(sy, t5);
            if (i2 > 62 || i5 > 26) return false;
            long q = 1L << (int)i2;
            for (long t = 0; t < i5; t++) { if (q > long.MaxValue / 5) return false; q *= 5; }
            FullInt a = (my >> (int)t2) / FullInt.Pow(5, (int)Math.Min(sy, t5));   // a = my·q / 10^sy, exact
            if (a.GetBitLength() > 62) return false;
            long al = (long)a;
            // x = P0 · 2^E2 · 5^E5
            FullDecimal xs = x.StripTrailingZeros();
            FullInt m0 = FullInt.Abs(xs.MantissaRef());
            long s0 = xs.Scale;
            long v2 = m0.IsEven ? (long)FullInt.TrailingZeroCount(m0) : 0;
            FullInt p0 = m0 >> (int)v2;
            long v5 = v2 > 0 ? 0 : Valuation5(p0, long.MaxValue, out p0);  // m0 has no factor 10
            long bigE2 = v2 - s0, bigE5 = v5 - s0;
            if (bigE2 % q != 0 || bigE5 % q != 0) return false;
            if (!p0.IsOne && q > p0.GetBitLength()) return false;
            FullInt bigP = p0;
            if (q > 1 && !p0.IsOne)
            {
                var (root, rem) = FullInt.IntegerRootRem(p0, (int)q);   // q ≤ bit length < 2^31
                if (!rem.IsZero) return false;
                bigP = root;
            }
            if (al < 0 && !bigP.IsOne) return false;               // a denominator with other primes
            if (!TryMulLong(bigE2 / q, al, out long e2) || !TryMulLong(bigE5 / q, al, out long e5))
                throw new OverflowException("FullDecimal: the power leaves the scale range.");
            long absA = Math.Abs(al);
            // value = M · 10^m with M = P^|a| · 2^(e2 − m) · 5^(e5 − m) free of trailing zeros, m = min(e2, e5)
            long m = Math.Min(e2, e5);
            long d2 = e2 - m, d5 = e5 - m;                          // one of them is 0
            double logP = bigP.IsOne ? 0 : Log10Upper(bigP);
            // the significant digits of M: at least `lower`, at most `upper`
            double lower = Math.Floor(absA * (bigP.IsOne ? 0 : (bigP.GetBitLength() - 1) * 0.30102999) + d2 * 0.30102999 + d5 * 0.69897);
            double upper = absA * logP + d2 * 0.30103001 + d5 * 0.69897001 + 2;
            // the explicit path: a value with more than digits + 1 significant digits is neither exact nor
            // a midpoint at `digits`, so the interval loop decides it
            if (digits > 0 && lower > digits + 1) return false;
            if (upper > ResourceDigits) ThrowDigits(upper >= long.MaxValue ? long.MaxValue : (long)upper);
            if (-(double)m > MaxScale + upper || -(double)m < -(MaxScale + upper))
                throw new OverflowException("FullDecimal: the power leaves the scale range.");
            FullInt mant = bigP.IsOne ? FullInt.One : FullInt.Pow(bigP, (int)absA);
            CheckBits(d2);
            if (d2 > 0) mant <<= (int)d2;
            if (d5 > 0) mant *= FullInt.Pow(5, (int)d5);
            result = FinishExactPow(mant, -m, in ys, x.Scale, digits, mode);
            return true;
        }

        // an exact power M · 10^(−sc) (M without trailing zeros): rounded when longer than the precision,
        // otherwise moved toward the ideal scale ceil(y · s) with zeros while it has at most the
        // precision's digits (the default path: max(19, its own digits))
        private static FullDecimal FinishExactPow(FullInt mant, long sc, in FullDecimal ys, long xScale, int digits, RoundingMode mode)
        {
            long kd = mant.GetDecimalDigitCount();
            long limit = digits == 0 ? Math.Max(DefaultDigits, kd) : digits;
            if (kd > limit)
            {
                return RoundShifted(mant, sc, digits, mode);       // sc may lie outside the scale range
            }
            long ideal = IdealPowScale(in ys, xScale);
            long pad = Math.Min(ideal - sc, limit - kd);
            if (pad > 0)
            {
                mant = FullInt.MultiplyByPow10(mant, (int)pad);
                sc += pad;
            }
            return FromMantissa(mant, CheckScale(sc), copy: false);
        }

        // the exponent of 5 in v > 0, at most max, and v / 5^count: steps of 5^k with k doubling while
        // they divide, halving when not (no division per single factor)
        private static long Valuation5(FullInt v, long max, out FullInt rest)
        {
            rest = v;
            if (max <= 0 || FullInt.DivRem(null, v, 5UL) != 0) return 0;
            long count = 0, k = 1;
            while (count < max)
            {
                long kk = Math.Min(k, max - count);
                FullInt p5 = kk <= 27 ? new FullInt(Pow5[kk]) : FullInt.Pow(5, (int)kk);
                var (qq, rr) = FullInt.DivRem(rest, p5);
                if (rr.IsZero)
                {
                    rest = qq;
                    count += kk;
                    k = kk * 2;
                }
                else
                {
                    if (kk == 1) break;
                    k = kk / 2;
                }
            }
            return count;
        }

        private static readonly ulong[] Pow5 = MakePow5();

        private static ulong[] MakePow5()
        {
            var t = new ulong[28];
            t[0] = 1;
            for (int i = 1; i < 28; i++) t[i] = t[i - 1] * 5;
            return t;
        }

        private static bool TryMulLong(long a, long b, out long r)
        {
            r = 0;
            if (a == 0 || b == 0) return true;
            if (Math.Abs(a) > long.MaxValue / Math.Abs(b)) return false;
            r = a * b;
            return true;
        }

        // an upper bound of log10(v) for v ≥ 1 from the top 53 bits
        private static double Log10Upper(FullInt v)
        {
            long n = v.GetBitLength();
            if (n <= 53) return Math.Log10((double)(ulong)v) + 1e-12;
            double top = (double)(ulong)(v >> (int)(n - 53)) + 1;
            return Math.Log10(top) + (n - 53) * 0.30102999566398120 + 1e-12;
        }

        // x^y = e^(y · ln x) for x > 0, correctly rounded (the exact cases are excluded)
        private static FullDecimal PowZiv(in FullDecimal x, in FullDecimal y, int digits, RoundingMode mode)
        {
            long bits = StartBits(digits);
            long ay = y.Precision - 1 - y.Scale;                    // the adjusted exponent of y
            {
                // |z| = |y · ln x| from a 64-bit ln x: beyond the scale range, or so small that x^y rounds
                // as 1 moved a hair (no precision spent on 10^(−ay))
                LnFixed(in x, 64 + LnExtraBits(in x), out FullInt la, out FullInt le, out long lw);
                FullInt lo = FullInt.Abs(la) - le, hi = FullInt.Abs(la) + le;
                if (lo.Sign > 0)
                {
                    const double Log2Of10 = 3.3219280948873623;
                    double zLow = ay * Log2Of10 + (lo.GetBitLength() - 1 - lw);          // log2 |z| ≥ zLow
                    double zHigh = (ay + 1) * Log2Of10 + (hi.GetBitLength() - lw);      // log2 |z| < zHigh
                    if (zLow > 33.3) throw new OverflowException("FullDecimal: the power leaves the scale range.");
                    if (zHigh < -(digits + 3) * Log2Of10 - 1)
                        return NearOne(digits, mode, below: y.IsNegative != la.IsNegative);
                }
            }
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
                bits = NextBits(bits, digits);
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

        // m·10^(−scale) rounded to `digits` digits for a scale that may lie outside the range while the
        // rounded value does not: the work moves t places (rounding to significant digits does not
        // depend on it)
        private static FullDecimal RoundShifted(FullInt m, long scale, int digits, RoundingMode mode)
        {
            long t = scale > MaxScale ? scale - MaxScale : scale < -MaxScale ? scale + MaxScale : 0;
            FullDecimal r = RoundToPrecision(FromMantissa(m, (int)(scale - t), copy: false), digits, mode);
            return t == 0 ? r : FromMantissa(r.MantissaRef(), CheckScale(r.Scale + t), copy: true);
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
