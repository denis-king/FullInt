using System;

namespace FullNumerics
{
    // Trigonometry, the inverse and hyperbolic functions, and the constants π and e (stages 9c, 9d):
    // correctly rounded to exactly `digits` significant digits in every mode (the default 19, strict),
    // with the fixed-point machinery and Ziv's loop of FullDecimal.Functions.cs. Exact cases: the
    // functions at their trivial points (sin 0 = 0, cos 0 = 1, acos 1 = 0, cosh 0 = 1, acosh 1 = 0, …),
    // all at scale 0; every other value at a decimal argument is transcendental. Arguments so small
    // that the cubic term lies below the last digit round at once (sin x as x nudged toward zero, …).
    public readonly partial struct FullDecimal
    {
        // ================================================================ public API: constants

        /// <summary>π correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Pi(int digits) => Pi(digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Pi(int, RoundingMode)"/>
        public static FullDecimal Pi(int digits, MidpointRounding mode) => Pi(digits, ToRoundingMode(mode));

        /// <summary>π correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Pi(int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return PiCore(digits, mode, 0);
        }

        /// <summary>e correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal E(int digits) => E(digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="E(int, RoundingMode)"/>
        public static FullDecimal E(int digits, MidpointRounding mode) => E(digits, ToRoundingMode(mode));

        /// <summary>e correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal E(int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return ExpCore(One, digits, mode);
        }

        // ================================================================ public API: functions

        /// <summary>The sine (radians): 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Sin(FullDecimal value) => TrigCore(Fn.Sin, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Sin correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Sin(FullDecimal value, int digits) => Sin(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Sin(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Sin(FullDecimal value, int digits, MidpointRounding mode) => Sin(value, digits, ToRoundingMode(mode));

        /// <summary>Sin correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Sin(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Sin, in value, digits, mode);

        /// <summary>The cosine (radians): 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Cos(FullDecimal value) => TrigCore(Fn.Cos, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Cos correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cos(FullDecimal value, int digits) => Cos(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Cos(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Cos(FullDecimal value, int digits, MidpointRounding mode) => Cos(value, digits, ToRoundingMode(mode));

        /// <summary>Cos correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cos(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Cos, in value, digits, mode);

        /// <summary>The tangent (radians): 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Tan(FullDecimal value) => TrigCore(Fn.Tan, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Tan correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Tan(FullDecimal value, int digits) => Tan(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Tan(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Tan(FullDecimal value, int digits, MidpointRounding mode) => Tan(value, digits, ToRoundingMode(mode));

        /// <summary>Tan correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Tan(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Tan, in value, digits, mode);

        /// <summary>The arcsine, in [−π/2, π/2]; ArgumentOutOfRangeException for |value| &gt; 1: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Asin(FullDecimal value) => TrigCore(Fn.Asin, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Asin correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Asin(FullDecimal value, int digits) => Asin(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Asin(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Asin(FullDecimal value, int digits, MidpointRounding mode) => Asin(value, digits, ToRoundingMode(mode));

        /// <summary>Asin correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Asin(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Asin, in value, digits, mode);

        /// <summary>The arccosine, in [0, π]; ArgumentOutOfRangeException for |value| &gt; 1: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Acos(FullDecimal value) => TrigCore(Fn.Acos, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Acos correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Acos(FullDecimal value, int digits) => Acos(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Acos(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Acos(FullDecimal value, int digits, MidpointRounding mode) => Acos(value, digits, ToRoundingMode(mode));

        /// <summary>Acos correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Acos(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Acos, in value, digits, mode);

        /// <summary>The arctangent, in (−π/2, π/2): 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Atan(FullDecimal value) => TrigCore(Fn.Atan, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Atan correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atan(FullDecimal value, int digits) => Atan(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Atan(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Atan(FullDecimal value, int digits, MidpointRounding mode) => Atan(value, digits, ToRoundingMode(mode));

        /// <summary>Atan correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atan(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Atan, in value, digits, mode);

        /// <summary>The hyperbolic sine; OverflowException beyond the scale range: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Sinh(FullDecimal value) => TrigCore(Fn.Sinh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Sinh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Sinh(FullDecimal value, int digits) => Sinh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Sinh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Sinh(FullDecimal value, int digits, MidpointRounding mode) => Sinh(value, digits, ToRoundingMode(mode));

        /// <summary>Sinh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Sinh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Sinh, in value, digits, mode);

        /// <summary>The hyperbolic cosine; OverflowException beyond the scale range: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Cosh(FullDecimal value) => TrigCore(Fn.Cosh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Cosh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cosh(FullDecimal value, int digits) => Cosh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Cosh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Cosh(FullDecimal value, int digits, MidpointRounding mode) => Cosh(value, digits, ToRoundingMode(mode));

        /// <summary>Cosh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Cosh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Cosh, in value, digits, mode);

        /// <summary>The hyperbolic tangent: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Tanh(FullDecimal value) => TrigCore(Fn.Tanh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Tanh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Tanh(FullDecimal value, int digits) => Tanh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Tanh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Tanh(FullDecimal value, int digits, MidpointRounding mode) => Tanh(value, digits, ToRoundingMode(mode));

        /// <summary>Tanh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Tanh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Tanh, in value, digits, mode);

        /// <summary>The inverse hyperbolic sine: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Asinh(FullDecimal value) => TrigCore(Fn.Asinh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Asinh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Asinh(FullDecimal value, int digits) => Asinh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Asinh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Asinh(FullDecimal value, int digits, MidpointRounding mode) => Asinh(value, digits, ToRoundingMode(mode));

        /// <summary>Asinh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Asinh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Asinh, in value, digits, mode);

        /// <summary>The inverse hyperbolic cosine; ArgumentOutOfRangeException for value &lt; 1: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Acosh(FullDecimal value) => TrigCore(Fn.Acosh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Acosh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Acosh(FullDecimal value, int digits) => Acosh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Acosh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Acosh(FullDecimal value, int digits, MidpointRounding mode) => Acosh(value, digits, ToRoundingMode(mode));

        /// <summary>Acosh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Acosh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Acosh, in value, digits, mode);

        /// <summary>The inverse hyperbolic tangent; ArgumentOutOfRangeException for |value| ≥ 1: 19 significant digits, correctly rounded half to even.</summary>
        public static FullDecimal Atanh(FullDecimal value) => TrigCore(Fn.Atanh, in value, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>Atanh correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atanh(FullDecimal value, int digits) => Atanh(value, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Atanh(FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Atanh(FullDecimal value, int digits, MidpointRounding mode) => Atanh(value, digits, ToRoundingMode(mode));

        /// <summary>Atanh correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atanh(FullDecimal value, int digits, RoundingMode mode) => Checked(Fn.Atanh, in value, digits, mode);

        /// <summary>
        /// The angle of the point (x, y) in (−π, π], to 19 significant digits: Atan2(0, x) is 0 for x ≥ 0
        /// and π for x &lt; 0; Atan2(y, 0) is ±π/2.
        /// </summary>
        public static FullDecimal Atan2(FullDecimal y, FullDecimal x) => Atan2Core(in y, in x, DefaultDigits, RoundingMode.HalfEven);

        /// <summary>The angle of (x, y) correctly rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atan2(FullDecimal y, FullDecimal x, int digits) => Atan2(y, x, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Atan2(FullDecimal, FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Atan2(FullDecimal y, FullDecimal x, int digits, MidpointRounding mode) => Atan2(y, x, digits, ToRoundingMode(mode));

        /// <summary>The angle of (x, y) correctly rounded by the mode to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Atan2(FullDecimal y, FullDecimal x, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return Atan2Core(in y, in x, digits, mode);
        }

        private enum Fn { Sin, Cos, Tan, Asin, Acos, Atan, Sinh, Cosh, Tanh, Asinh, Acosh, Atanh }

        private static FullDecimal Checked(Fn f, in FullDecimal x, int digits, RoundingMode mode)
        {
            CheckFunctionArguments(digits, mode);
            return TrigCore(f, in x, digits, mode);
        }

        // ================================================================ dispatch: exact cases, tiny arguments, the loop

        private static FullDecimal TrigCore(Fn f, in FullDecimal x, int digits, RoundingMode mode)
        {
            // domains
            switch (f)
            {
                case Fn.Asin:
                case Fn.Acos:
                    if (CompareMagnitudeToOne(in x) > 0) throw new ArgumentOutOfRangeException("value", "The argument must be in [-1, 1].");
                    break;
                case Fn.Acosh:
                    if (Compare(x, One) < 0) throw new ArgumentOutOfRangeException("value", "The argument must be at least 1.");
                    break;
                case Fn.Atanh:
                    if (CompareMagnitudeToOne(in x) >= 0) throw new ArgumentOutOfRangeException("value", "The argument must be in (-1, 1).");
                    break;
            }
            // exact cases, at scale 0
            if (x.IsZero)
            {
                switch (f)
                {
                    case Fn.Cos: case Fn.Cosh: return One;
                    case Fn.Acos: return HalfPi(digits, mode, false);
                    default: return Zero;
                }
            }
            if (f == Fn.Acos && x == One) return Zero;
            if (f == Fn.Acosh && x == One) return Zero;
            if (f == Fn.Acos && x == MinusOne) return PiCore(digits, mode, 0);
            if ((f == Fn.Asin) && CompareMagnitudeToOne(in x) == 0) return HalfPi(digits, mode, x.IsNegative);
            // tiny arguments: x³ below the last digit
            switch (f)
            {
                case Fn.Sin: case Fn.Atan: case Fn.Tanh: case Fn.Asinh:
                    if (TryTinyOdd(in x, digits, mode, above: false, out FullDecimal r1)) return r1;
                    break;
                case Fn.Tan: case Fn.Asin: case Fn.Sinh: case Fn.Atanh:
                    if (TryTinyOdd(in x, digits, mode, above: true, out FullDecimal r2)) return r2;
                    break;
                case Fn.Cos: case Fn.Cosh:
                    {
                        long ax = x.Precision - 1 - x.Scale;
                        if (2 * ax + 2 < -(digits + 3L)) return NearOne(digits, mode, below: f == Fn.Cos);
                        break;
                    }
            }
            // magnitudes beyond the scale range
            if ((f == Fn.Sinh || f == Fn.Cosh) && x.Precision - 1 - x.Scale >= 10)
                throw new OverflowException("FullDecimal: the result leaves the scale range.");
            if (f == Fn.Tanh)
            {
                // |x| > (digits + 5)·1.1513 + 2: 1 − tanh|x| < 2·e^(−2|x|) is below 10^(−digits−5)
                if (CompareMagnitudes(in x, new FullDecimal((digits + 5L) * 1152 + 2000, 3)) > 0)
                {
                    FullDecimal near = NearOneValue(digits, below: true);
                    return x.IsNegative ? -RoundToPrecision(near, digits, NegateMode(mode, true)) : RoundToPrecision(near, digits, mode);
                }
            }
            if (f == Fn.Atan) return Atan2Core(in x, One, digits, mode);       // atan x = atan2(x, 1)
            long bits = StartBits(digits);
            while (true)
            {
                if (TrigFixed(f, in x, bits, out FullInt a, out FullInt e, out long w, out long k) &&
                    TryRoundInterval(a, e, w, digits, mode, k, out FullDecimal r)) return r;
                bits = NextBits(bits, digits);
            }
        }

        // |x| against 1
        private static int CompareMagnitudeToOne(in FullDecimal x) => CompareMagnitudes(in x, One);

        // 1 ± 10^(−digits−5): rounds as 1 ± a value far below the last digit
        private static FullDecimal NearOneValue(int digits, bool below)
        {
            FullInt p = FullInt.MultiplyByPow10(FullInt.One, digits + 5);
            return FromMantissa(below ? p - FullInt.One : p + FullInt.One, digits + 5, copy: false);
        }

        private static FullDecimal NearOne(int digits, RoundingMode mode, bool below) => RoundToPrecision(NearOneValue(digits, below), digits, mode);

        // f(x) = x·(1 + θ), 0 < |θ| ≤ x², θ's sign known: when |f(x) − x| < |x|³ lies below the grid of x's
        // last digit and of the rounding's half units, f(x) rounds as x moved a hair in the same direction
        // (above: away from zero)
        private static bool TryTinyOdd(in FullDecimal x, int digits, RoundingMode mode, bool above, out FullDecimal result)
        {
            result = default;
            long ax = x.Precision - 1 - x.Scale;
            long grid = Math.Max(x.Scale, digits - ax + 1);
            if (3 * ax + 3 > -grid - 2) return false;
            // near the scale limit the work moves t places up (rounding to significant digits does
            // not depend on it) and the result t places back
            long t = Math.Max(0, grid + 4 - MaxScale);
            FullDecimal xs = t == 0 ? x : FromMantissa(x.MantissaRef(), (int)(x.Scale - t), copy: true);
            var hair = new FullDecimal(0, 1, false, (int)(grid + 4 - t));
            bool up = above != x.IsNegative;                       // the value moves toward +∞
            FullDecimal r = RoundToPrecision(up ? xs + hair : xs - hair, digits, mode);
            result = t == 0 ? r : FromMantissa(r.MantissaRef(), CheckScale(r.Scale + t), copy: true);
            return true;
        }

        // ================================================================ π

        private sealed class PiCache
        {
            public readonly long Bits;
            public readonly FullInt Value;

            public PiCache(long bits, FullInt value)
            {
                Bits = bits;
                Value = value;
            }
        }

        private static volatile PiCache? s_pi;

        // π·2^bits within 2 units (the Chudnovsky series, Series/Chudnovsky.cs); cached, the cache at
        // least doubled when it grows
        private static FullInt PiFixed(long bits)
        {
            CheckBits(bits);
            PiCache? c = s_pi;
            if (c is null || c.Bits < bits)
            {
                long nb = Math.Max(bits, Math.Min(MaxWorkBits, c is null ? 512 : c.Bits * 2));
                c = new PiCache(nb, Chudnovsky.PiFixed(nb));
                s_pi = c;
            }
            return c.Value >> (int)(c.Bits - bits);
        }

        // The former π (Machin-like, quadratic), kept for the tests as a second computation:
        // π·2^bits within 2 units; π/4 = 12·atan(1/49) + 32·atan(1/57) − 5·atan(1/239) + 12·atan(1/110443)
        internal static FullInt MachinPiFixed(long bits)
        {
            long w = bits + 2L * BitLength(bits) + 16;
            FullInt a = AtanInverse(49, w), b = AtanInverse(57, w), cc = AtanInverse(239, w), d = AtanInverse(110443, w);
            return (a * 48 + b * 128 - cc * 20 + d * 48) >> (int)(w - bits);
        }

        internal static FullInt ChudnovskyPiFixed(long bits) => Chudnovsky.PiFixed(bits);

        // atan(1/q)·2^w = Σ (−1)^k 2^w / ((2k+1)·q^(2k+1)), within 2.1 units per term
        private static FullInt AtanInverse(ulong q, long w)
        {
            FullInt t = new FullInt();
            FullInt.DivRem(t, FullInt.One << (int)w, q);
            FullInt sum = new FullInt(t), part = new FullInt();
            ulong q2 = q * q;
            bool minus = true;
            for (ulong k = 3; ; k += 2)
            {
                FullInt.DivRem(t, t, q2);
                if (t.IsZero) break;
                FullInt.DivRem(part, t, k);
                if (minus) FullInt.Subtract(sum, sum, part); else FullInt.Add(sum, sum, part);
                minus = !minus;
            }
            return sum;
        }

        // π · 2^(−halve) with the sign, correctly rounded (π, π/2)
        private static FullDecimal PiCore(int digits, RoundingMode mode, int halve, bool negative = false)
        {
            long bits = StartBits(digits);
            while (true)
            {
                FullInt p = PiFixed(bits);
                if (TryRoundInterval(negative ? -p : p, (FullInt)2, bits + halve, digits, mode, 0, out FullDecimal r)) return r;
                bits = NextBits(bits, digits);
            }
        }

        private static FullDecimal HalfPi(int digits, RoundingMode mode, bool negative) => PiCore(digits, mode, 1, negative);

        // ================================================================ the fixed-point cores

        // f(x) in [(A − E)·2^(−W), (A + E)·2^(−W)]·10^K; false: no decision at these bits
        private static bool TrigFixed(Fn f, in FullDecimal x, long bits, out FullInt a, out FullInt e, out long w, out long k)
        {
            k = 0;
            switch (f)
            {
                case Fn.Sin:
                case Fn.Cos:
                case Fn.Tan:
                    return SinCosTan(f, in x, bits, out a, out e, out w);
                case Fn.Atan:
                    {
                        w = bits + TinyBits(in x) + 16;
                        FullInt t = ToFixed(Abs(x), w);
                        bool ok = AtanRatio(t, FullInt.One, FullInt.One << (int)w, FullInt.Zero, w, out a, out e);
                        if (x.IsNegative) a = -a;
                        return ok;
                    }
                case Fn.Asin:
                case Fn.Acos:
                    return AsinAcos(f, in x, bits, out a, out e, out w);
                case Fn.Sinh:
                case Fn.Cosh:
                case Fn.Tanh:
                    return Hyperbolic(f, in x, bits, out a, out e, out w, out k);
                default:
                    return InverseHyperbolic(f, in x, bits, out a, out e, out w);
            }
        }

        // the bits that a value of x's magnitude needs beyond the relative ones when it is tiny
        private static long TinyBits(in FullDecimal x)
        {
            long ax = x.Precision - 1 - x.Scale;
            return ax < 0 ? -ax * 10 / 3 + 4 : 0;
        }

        // sin, cos, tan: x = k·π/2 + r, |r| ≤ π/4 (with enough bits that r keeps `bits` significant
        // ones however close x is to a multiple of π/2), r halved j times, Taylor for sin and cos, then
        // j doublings (sin 2a = 2 sin a cos a, cos 2a = cos² a − sin² a: the error grows 4× per step)
        private static bool SinCosTan(Fn f, in FullDecimal x, long bits, out FullInt a, out FullInt e, out long w)
        {
            // k = round(x / (π/2)) exactly enough: π to the integer bits of x plus 64 (with 64 bits alone
            // a huge x would get a wrong k and a huge r)
            long axe = x.Precision - 1 - x.Scale;
            long pk = 64 + (axe > 0 ? axe * 10 / 3 + 8 : 0);
            FullInt hp64 = PiFixed(pk) >> 1;
            FullInt ax64 = ToFixed(Abs(x), pk);
            FullInt kq = (ax64 + (hp64 >> 1)) / hp64;
            if (x.IsNegative) kq = -kq;
            int kb = (int)kq.GetBitLength();
            long b1 = bits + kb + 16;
            FullInt r;
            while (true)
            {
                FullInt hp = PiFixed(b1) >> 1;                      // π/2 within 1.5 units
                r = ToFixed(in x, b1) - kq * hp;
                long rb = r.GetBitLength();
                if (rb >= bits + 16) break;
                b1 += r.IsZero ? b1 : bits + 24 - rb;
            }
            FullInt er = FullInt.Abs(kq) * 2 + 2;                    // the reduction's error, units 2^(−b1)
            long tiny = Math.Max(0, b1 - r.GetBitLength());          // −log2 |r|, about
            FullInt s, c, eSc;
            if (UseTrigBurst(bits))
            {
                // the bit-burst path (Series/BitBurst.cs): cos r, sin r within cerr units each
                w = bits + 48 + tiny;
                BitBurst.SinCos(r, b1, w, out c, out s, out long cerr);
                eSc = (FullInt)cerr + RescaleUp(er, b1, w) + 1;
            }
            else
            {
                SinCosSeries(r, b1, bits, tiny, out c, out s, out eSc, out w);
                eSc = eSc + RescaleUp(er, b1, w) + 1;               // the reduction's error
            }
            // the quadrant
            int q = (int)(kq & 3);
            FullInt sinX = q == 0 ? s : q == 1 ? c : q == 2 ? -s : -c;
            FullInt cosX = q == 0 ? c : q == 1 ? -s : q == 2 ? -c : s;
            if (f == Fn.Sin) { a = sinX; e = eSc; return true; }
            if (f == Fn.Cos) { a = cosX; e = eSc; return true; }
            // tan = sin / cos: (Es + |t|·Ec) / (|cos| − Ec) + the truncation
            FullInt den = FullInt.Abs(cosX) - eSc;
            if (den.Sign <= 0) { a = FullInt.Zero; e = FullInt.One; return false; }
            int Wt = (int)w;
            a = (sinX << Wt) / cosX;
            e = ((eSc + ((FullInt.Abs(a) >> Wt) + 1) * eSc) << Wt) / den + 2;
            return true;
        }

        // the bit-burst paths of sin / cos and atan from this many bits (about 1800 digits, measured,
        // stage 11b); below them the series with halvings
        internal const long TrigBurstBits = 6000;

        // for the tests: 0 by the threshold, 1 the series, 2 the bit-burst paths (per thread)
        [ThreadStatic] internal static int t_trigPath;

        private static bool UseTrigBurst(long bits) => t_trigPath == 2 || (t_trigPath == 0 && bits >= TrigBurstBits);

        // cos r, sin r by halvings, Taylor and doublings: r = R·2^(−b1), |r| ≤ π/4 + tiny
        private static void SinCosSeries(FullInt r, long b1, long bits, long tiny, out FullInt c, out FullInt s, out FullInt eSc, out long w)
        {
            int j = Math.Max(4, (int)(Math.Sqrt(bits) * 0.5));
            w = bits + 2L * j + 40 + tiny;
            int W = (int)w;
            FullInt one = FullInt.One << W;
            FullInt y = Rescale(r, b1 + j, w);
            // Taylor on |y|: sin y, cos y
            bool neg = y.IsNegative;
            FullInt ay = FullInt.Abs(y);
            FullInt y2 = (ay * ay) >> W;
            s = new FullInt(ay);
            c = new FullInt(one);
            FullInt ts = new FullInt(ay), tc = new FullInt(one);
            long n = 0;
            for (ulong i = 1; ; i++)
            {
                FullInt.Multiply(tc, tc, y2); FullInt.ShiftRight(tc, tc, W); FullInt.DivRem(tc, tc, (2 * i - 1) * (2 * i));
                FullInt.Multiply(ts, ts, y2); FullInt.ShiftRight(ts, ts, W); FullInt.DivRem(ts, ts, (2 * i) * (2 * i + 1));
                if (tc.IsZero && ts.IsZero) break;
                if ((i & 1) == 1) { FullInt.Subtract(c, c, tc); FullInt.Subtract(s, s, ts); }
                else { FullInt.Add(c, c, tc); FullInt.Add(s, s, ts); }
                n++;
            }
            if (neg) s = -s;
            for (int i = 0; i < j; i++)
            {
                FullInt s2 = (s * c) >> (W - 1);
                c = (c * c - s * s) >> W;
                s = s2;
            }
            // errors: 4^j·(the Taylor errors + 1) (both functions are 1-Lipschitz)
            eSc = (FullInt.One << (2 * j)) * (4L * n + 16);
        }

        // atan(t) for t = T·2^(−W) ≥ 0 given as a ratio num / den (both ≥ 0, errors en, ed): atan of the
        // smaller over the larger, π/2 minus it otherwise; the small atan by halving
        // (t → t / (1 + √(1 + t²))) j times and Taylor
        private static bool AtanRatio(FullInt num, FullInt en, FullInt den, FullInt ed, long w, out FullInt a, out FullInt e)
        {
            int W = (int)w;
            bool swap = num > den;
            FullInt p = swap ? den : num, q = swap ? num : den, ep = swap ? ed : en, eq = swap ? en : ed;
            FullInt qq = q - eq;
            if (qq.Sign <= 0) { a = FullInt.Zero; e = FullInt.One; return false; }
            FullInt t = (p << W) / q;                                // in [0, 1]
            FullInt et = ((ep + ((t >> W) + 1) * eq) << W) / qq + 1;
            if (UseTrigBurst(w)) AtanNewton(t, W, out a, out e);
            else AtanSeries(t, W, out a, out e);
            e = e + et;                                              // atan is 1-Lipschitz
            if (swap)
            {
                a = (PiFixed(w) >> 1) - a;
                e = e + 2;
            }
            return true;
        }

        // atan t for t = T·2^(−W) in [0, 1] (T exact): halvings and Taylor
        private static void AtanSeries(FullInt t, int W, out FullInt a, out FullInt e)
        {
            long w = W;
            FullInt one = FullInt.One << W;
            int j = (t >> (W - 6)).IsZero ? 0 : Math.Max(2, (int)(Math.Sqrt(w) * 0.3));   // 0.3·√w measured best (stage 11)
            for (int i = 0; i < j; i++)
            {
                FullInt root = FullInt.IntegerSqrt((one + ((t * t) >> W)) << W);
                t = (t << W) / (one + root);                         // the error halves, 2 units added
            }
            FullInt t2 = (t * t) >> W;
            FullInt sum = new FullInt(t), term = new FullInt(t), part = new FullInt();
            long n = 1;
            bool minus = true;
            for (ulong i = 3; ; i += 2)
            {
                FullInt.Multiply(term, term, t2);
                FullInt.ShiftRight(term, term, W);
                if (term.IsZero) break;
                FullInt.DivRem(part, term, i);
                if (minus) FullInt.Subtract(sum, sum, part); else FullInt.Add(sum, sum, part);
                minus = !minus;
                n++;
            }
            a = sum << j;
            e = (FullInt)(2 * n + 12) << j;
        }

        // atan t for t = T·2^(−W) in [0, 1] (T exact) by one Newton step on tan a = t:
        // a₀ = atan t to about W/2 + 32 bits (recursively), then
        // atan t = a₀ + atan z, z = (t·cos a₀ − sin a₀) / (cos a₀ + t·sin a₀) (exact), atan z ≈ z.
        // The error: cos / sin within cerr units (bit-burst) through the quotient (the denominator
        // ≥ cos a₀ > 0.7), the floors, and |atan z − z| ≤ |z|³/3 < z² with |z| about a₀'s error.
        private static void AtanNewton(FullInt t, int W, out FullInt a, out FullInt e)
        {
            int W0 = W / 2 + 32;
            if (W0 >= W - 16)
            {
                AtanSeries(t, W, out a, out e);
                return;
            }
            int sh = W - W0;
            FullInt a0, e0;
            // recursively while above the threshold (the tests' forced path: one step on the series)
            if (t_trigPath == 0 && W0 >= TrigBurstBits) AtanNewton(t >> sh, W0, out a0, out e0);
            else AtanSeries(t >> sh, W0, out a0, out e0);
            FullInt e0w = (e0 + 1) << sh;                           // t >> sh within 1 unit at W0
            FullInt a0w = a0 << sh;
            BitBurst.SinCos(a0w, W, W, out FullInt c, out FullInt sn, out long cerr);
            FullInt num = ((t * c) >> W) - sn;                      // within 2·cerr + 1
            FullInt den = c + ((t * sn) >> W);                      // within 2·cerr + 1, > 0.7
            FullInt z = (num << W) / den;
            a = a0w + z;
            // (2cerr + 1)/0.7 + |z|·(2cerr + 1)/0.7 + 1 + the cubic term
            e = (FullInt)(3 * cerr + 3) + ((e0w * e0w) >> (W - 1)) + 2;
        }

        private static FullDecimal Atan2Core(in FullDecimal y, in FullDecimal x, int digits, RoundingMode mode)
        {
            if (y.IsZero) return x.IsNegative ? PiCore(digits, mode, 0) : Zero;
            if (x.IsZero) return HalfPi(digits, mode, y.IsNegative);
            // r = |y| / |x| = my·10^ds / mx with 10^(ar − 1) < r < 10^(ar + 1)
            long ay = y.Precision - 1 - y.Scale, ax = x.Precision - 1 - x.Scale, ar = ay - ax;
            long ds = (long)x.Scale - y.Scale;
            FullInt my = FullInt.Abs(y.MantissaRef()), mx = FullInt.Abs(x.MantissaRef());
            const double Log2Of10 = 3.3219280948873623;
            long bits = StartBits(digits);
            if (!x.IsNegative && ar < 0)
            {
                // r a finite decimal (y = 1E-30000000, x = 1): atan r rounds as r moved a hair toward zero
                // (the interval below would straddle r itself when r is a short decimal)
                if (TryExactRatio(my, mx, ds, y.IsNegative, out FullDecimal exact) &&
                    TryTinyOdd(in exact, digits, mode, above: false, out FullDecimal tiny)) return tiny;
                // a tiny angle atan r = r·(1 − θ), 0 < θ < r²: while r² < 2^(−bits−10), the quotient my/mx
                // to bits + 8 bits stands for r with the power of ten kept apart (never built)
                while (-(ar + 1) * 2 * Log2Of10 >= bits + 10)
                {
                    long w = bits + 8 + mx.GetBitLength() - my.GetBitLength();
                    CheckBits(Math.Abs(w));
                    FullInt q = w >= 0 ? (my << (int)w) / mx : (my >> (int)-w) / mx;
                    // q·2^(−w) ≤ my/mx < (q + 1)·2^(−w); θ moves it below by under q·2^(−bits−10) < 1 unit
                    if (TryRoundInterval(y.IsNegative ? -q : q, (FullInt)2, w, digits, mode, ds, out FullDecimal r)) return r;
                    bits = NextBits(bits, digits);
                }
            }
            while (true)
            {
                long w = bits + 16;
                FullInt a, e;
                bool ok;
                if ((ar - 1) * Log2Of10 >= w + 2)
                {
                    // r > 2^(w+2): atan r = π/2 − θ, 0 < θ < 1/r below a quarter unit (π − atan r = π/2 + θ)
                    a = PiFixed(w) >> 1;
                    e = (FullInt)2;
                    ok = true;
                }
                else if (x.IsNegative && -(ar + 1) * Log2Of10 >= w + 2)
                {
                    // r < 2^(−w−2): π − atan r with atan r below a quarter unit
                    a = PiFixed(w);
                    e = (FullInt)3;
                    ok = true;
                }
                else
                {
                    // here |ds| ≤ |ar| + the precisions, |ar| bounded by the bits: the powers of ten are small
                    long extra = !x.IsNegative && ar < 0 ? -ar * 10 / 3 + 4 : 0;   // a tiny angle
                    w += extra;
                    CheckBits(w + Math.Abs(ds) * 10 / 3);
                    FullInt ny = my, nx = mx;
                    if (ds >= 0) ny = FullInt.MultiplyByPow10(ny, (int)ds); else nx = FullInt.MultiplyByPow10(nx, (int)-ds);
                    ok = AtanRatio(ny, FullInt.Zero, nx, FullInt.Zero, w, out a, out e);
                    if (ok && x.IsNegative)
                    {
                        a = PiFixed(w) - a;
                        e = e + 2;
                    }
                }
                if (ok)
                {
                    if (y.IsNegative) a = -a;
                    if (TryRoundInterval(a, e, w, digits, mode, 0, out FullDecimal r)) return r;
                }
                bits = NextBits(bits, digits);
            }
        }

        // my·10^ds / mx as an exact decimal when it is one (the reduced denominator has only the
        // factors 2 and 5); false otherwise or when it would be long
        private static bool TryExactRatio(FullInt my, FullInt mx, long ds, bool negative, out FullDecimal result)
        {
            result = default;
            FullInt g = FullInt.GreatestCommonDivisor(my, mx);
            FullInt num = my / g, den = mx / g;
            long i2 = (long)FullInt.TrailingZeroCount(den);
            den >>= (int)i2;
            long i5 = 0;
            while (!den.IsOne && FullInt.DivRem(null, den, 5UL) == 0) { den = den / 5; i5++; }
            if (!den.IsOne) return false;
            long k = Math.Max(i2, i5);
            if (k > 100_000) return false;
            if (k > i2) num <<= (int)(k - i2);
            if (k > i5) num *= FullInt.Pow(5, (int)(k - i5));
            long scale = k - ds;
            if (scale > MaxScale || scale < -MaxScale) return false;
            result = FromMantissa(negative ? -num : num, (int)scale, copy: false);
            return true;
        }

        // asin x = atan(x / √(1 − x²)), acos x = atan(√(1 − x²) / x) (π minus it for x < 0); 1 − x² is
        // exact as (1 − x)(1 + x), so nothing cancels near ±1
        private static bool AsinAcos(Fn f, in FullDecimal x, long bits, out FullInt a, out FullInt e, out long w)
        {
            FullDecimal ax = Abs(x);
            FullDecimal d = (One - ax) * (One + ax);
            long extra;
            if (f == Fn.Asin) extra = TinyBits(in x);
            else
            {
                // acos near 1 is about √(2(1 − x))
                FullDecimal om = One - x;
                long e1 = om.Precision - 1 - om.Scale;
                extra = e1 < 0 ? -e1 * 10 / 6 + 4 : 0;
            }
            w = bits + extra + 16;
            int W = (int)w;
            FullInt s = FullInt.IntegerSqrt(ToFixed(in d, 2 * w));  // √(1 − x²) at scale W, within 2
            FullInt xf = ToFixed(in ax, w);                         // within 1
            bool ok = f == Fn.Asin
                ? AtanRatio(xf, FullInt.One, s, (FullInt)2, w, out a, out e)
                : AtanRatio(s, (FullInt)2, xf, FullInt.One, w, out a, out e);
            if (!ok) return false;
            if (f == Fn.Asin) { if (x.IsNegative) a = -a; }
            else if (x.IsNegative) { a = PiFixed(w) - a; e = e + 2; }
            return true;
        }

        // sinh and cosh from e^|x| and e^−|x| (sinh by Taylor below 0.5, where e^x − e^−x cancels);
        // tanh = (e^2|x| − 1) / (e^2|x| + 1), or sinh / √(1 + sinh²) below 0.5
        private static bool Hyperbolic(Fn f, in FullDecimal x, long bits, out FullInt a, out FullInt e, out long w, out long k)
        {
            k = 0;
            FullDecimal ax = Abs(x);
            bool small = Compare(ax, s_half) < 0;
            if (small && f != Fn.Cosh)
            {
                w = bits + TinyBits(in x) + 24;
                int W = (int)w;
                FullInt xf = ToFixed(in ax, w);                     // within 1
                FullInt x2 = (xf * xf) >> W;
                FullInt s = new FullInt(xf), term = new FullInt(xf);
                long n = 0;
                for (ulong i = 1; ; i++)
                {
                    FullInt.Multiply(term, term, x2);
                    FullInt.ShiftRight(term, term, W);
                    FullInt.DivRem(term, term, (2 * i) * (2 * i + 1));
                    if (term.IsZero) break;
                    FullInt.Add(s, s, term);
                    n++;
                }
                FullInt es = (FullInt)(2 * n + 6);                  // + x's error · cosh ≤ 1.2
                if (f == Fn.Sinh) { a = x.IsNegative ? -s : s; e = es; return true; }
                FullInt one = FullInt.One << W;
                FullInt c = FullInt.IntegerSqrt((one + ((s * s) >> W)) << W);   // cosh = √(1 + sinh²)
                FullInt ec = es + 2;
                FullInt t = (s << W) / c;
                FullInt et = ((es + ((t >> W) + 1) * ec) << W) / (c - ec) + 1;
                a = x.IsNegative ? -t : t;
                e = et;
                return true;
            }
            if (f == Fn.Tanh)
            {
                // u = e^(2|x|) as plain fixed point (2|x| is moderate here)
                long bz = bits + 40;
                ExpFixed(ToFixed(ax * 2, bz), FullInt.One, bz, bits + 8, out FullInt p, out FullInt ep, out w, out long ku);
                FullInt pk = FullInt.Pow(10, (int)ku);
                FullInt u = p * pk, eu = ep * pk;
                int W = (int)w;
                FullInt one = FullInt.One << W;
                FullInt up1 = u + one;
                FullInt t = ((u - one) << W) / up1;
                // d/du (u − 1)/(u + 1) = 2 / (u + 1)²: ΔT = 2·EU·2^(2W) / (U + 2^W)²
                a = x.IsNegative ? -t : t;
                e = ((eu << (2 * W + 1)) / (up1 * up1)) + 2;
                return true;
            }
            // e^|x| and e^−|x| at the same bits share W; K1 ≥ 0 ≥ K2
            long b = bits + 8, bz2 = b + 40;
            FullInt z = ToFixed(in ax, bz2);
            ExpFixed(z, FullInt.One, bz2, b, out FullInt p1, out FullInt e1, out w, out long k1);
            if (Compare(ax, new FullDecimal((b + 24) * 347, 3)) > 0)
            {
                // e^−|x| < 2^(−b−24)·e^|x|: only an error term
                a = p1;
                e = e1 + (p1 >> (int)(b + 16)) + 1;
                w += 1;                                              // ÷ 2
                if (f == Fn.Sinh && x.IsNegative) a = -a;
                k = k1;
                return true;
            }
            ExpFixed(-z, FullInt.One, bz2, b, out FullInt p2, out FullInt e2, out long w2, out long k2);
            FullInt pk1 = FullInt.Pow(10, (int)(k1 - k2));
            a = f == Fn.Sinh ? p1 * pk1 - p2 : p1 * pk1 + p2;
            e = e1 * pk1 + e2;
            w += 1;
            k = k2;
            if (f == Fn.Sinh && x.IsNegative) a = -a;
            return true;
        }

        // asinh x = ln(|x| + √(x² + 1)), acosh x = ln(x + √(x² − 1)), atanh x = ½ ln((1 + x)/(1 − x)):
        // the argument of ln in fixed point near 1 keeps the relative precision through the extra bits
        private static bool InverseHyperbolic(Fn f, in FullDecimal x, long bits, out FullInt a, out FullInt e, out long w)
        {
            FullDecimal ax = Abs(x);
            long extra;
            if (f == Fn.Acosh)
            {
                // x below 10: x − 1 tells how near 1 it is; from 10 on the extra bits are 0 (and x − 1 of a
                // huge x would be built exactly: audit M8)
                extra = 0;
                if (x.Precision - 1 - x.Scale < 1)
                {
                    FullDecimal om = x - One;
                    long e1 = om.Precision - 1 - om.Scale;
                    extra = e1 < 0 ? -e1 * 10 / 6 + 4 : 0;
                }
            }
            else extra = TinyBits(in x);
            long axe = x.Precision - 1 - x.Scale;
            if (f != Fn.Atanh && axe > 0 && 2 * axe * 10 / 3 > bits + 40)
            {
                // |x| huge: ln(2|x|) ∓ 1/(4x²), the correction below 2^(−bits−40)
                LnFixed(ax * 2, bits + 16, out a, out e, out w);
                e = e + ((FullInt.One << (int)w) >> (int)Math.Min(int.MaxValue, 6 * axe)) + 1;   // 1/(4x²) < 10^(−2·axe) ≤ 2^(−6·axe)
                if (f == Fn.Asinh && x.IsNegative) a = -a;
                return true;
            }
            w = bits + extra + 24;
            int W = (int)w;
            FullInt y, ey;
            if (f == Fn.Atanh)
            {
                // (1 + |x|)/(1 − |x|) as an exact ratio
                FullDecimal np = One + ax, dm = One - ax;
                long sd = (long)dm.Scale - np.Scale;
                FullInt mn = np.MantissaRef(), md = dm.MantissaRef();
                if (sd >= 0) mn = FullInt.MultiplyByPow10(mn, (int)sd); else md = FullInt.MultiplyByPow10(md, (int)-sd);
                y = (mn << W) / md;
                ey = FullInt.One;
            }
            else
            {
                FullDecimal under = f == Fn.Asinh ? x * x + One : (x - One) * (x + One);
                y = ToFixed(in ax, w) + FullInt.IntegerSqrt(ToFixed(in under, 2 * w));
                ey = (FullInt)3;
            }
            LnOfFixed(y, ey, w, out a, out e);
            if (f == Fn.Atanh) w += 1;                               // ½ ln
            if (x.IsNegative && f != Fn.Acosh) a = -a;
            return true;
        }
    }
}
