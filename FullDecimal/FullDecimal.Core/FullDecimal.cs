using System;
using System.Runtime.CompilerServices;

namespace FullNumerics
{
    /// <summary>
    /// An arbitrary-precision decimal number: an integer mantissa and a decimal scale, value =
    /// mantissa × 10^(−scale). Exact <c>+ − ×</c>; trailing zeros are kept (1.50 has scale 2) and
    /// compare equal to the shorter form (1.50 == 1.5). An immutable value; values whose mantissa
    /// fits 96 bits live inside the struct without allocation, longer ones in a FullInt.
    /// <c>default(FullDecimal)</c> is zero. Design: docs/FULLDECIMAL_DESIGN.md.
    /// </summary>
    public readonly partial struct FullDecimal
    {
        /// <summary>The largest scale (and the negated smallest): 2^30 − 64.</summary>
        /// <remarks>A property, not a constant, so that a caller compiled against this version does not
        /// keep the value if a later one changes it (audit M3).</remarks>
        public static int MaxScale => MaxScaleValue;

        private const int MaxScaleValue = (1 << 30) - 64;

        // Layout (design §2.2, variant B, 24 bytes on 64-bit):
        //   _big == null: the compact form, |mantissa| = _hi·2^64 + _lo < 2^96, the sign in _ss bit 0
        //   _big != null: the big form, mantissa = _big (|mantissa| ≥ 2^96, never shared, never
        //                 written), _ss bit 0 = 0, _lo = _hi = 0
        //   _ss = scale << 1 | sign
        // Canonical: a magnitude below 2^96 is always compact; zero has no sign. A torn read (a race
        // in user code) gives a wrong value of valid shape: the form is decided by _big alone.
        private readonly FullInt? _big;
        private readonly ulong _lo;
        private readonly uint _hi;
        private readonly int _ss;

        /// <summary>0 (scale 0).</summary>
        public static FullDecimal Zero => default;
        /// <summary>1 (scale 0).</summary>
        public static FullDecimal One => new FullDecimal(null, 1, 0, 0);
        /// <summary>−1 (scale 0).</summary>
        public static FullDecimal MinusOne => new FullDecimal(null, 1, 0, 1);

        // ---------------------------------------------------------------- construction

        // raw fields, straight-line (the single exit of the hot operators: §2.2 hot path rules)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private FullDecimal(FullInt? big, ulong lo, uint hi, int ss)
        {
            _big = big;
            _lo = lo;
            _hi = hi;
            _ss = ss;
        }

        // compact; the scale already checked; no sign on zero; straight-line
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private FullDecimal(ulong hi, ulong lo, bool negative, int scale)
        {
            _big = null;
            _lo = lo;
            _hi = (uint)hi;
            _ss = (scale << 1) | ((negative & ((hi | lo) != 0)) ? 1 : 0);
        }

        /// <summary>
        /// mantissa × 10^(−scale); the mantissa is copied (the FullDecimal never shares it).
        /// OverflowException when |scale| &gt; <see cref="MaxScale"/>.
        /// </summary>
        public FullDecimal(FullInt mantissa, int scale)
        {
            if (mantissa is null) throw new ArgumentNullException(nameof(mantissa));
            this = FromMantissa(mantissa, CheckScale(scale), copy: true);
        }

        /// <summary>mantissa × 10^(−scale). OverflowException when |scale| &gt; <see cref="MaxScale"/>.</summary>
        public FullDecimal(long mantissa, int scale)
        {
            CheckScale(scale);
            bool negative = mantissa < 0;
            this = new FullDecimal(0, negative ? (ulong)(-(mantissa + 1)) + 1 : (ulong)mantissa, negative, scale);
        }

        // From a mantissa and a checked scale, normalized: compact when the magnitude < 2^96.
        // copy: false only for a fresh FullInt nobody else holds (an operator's result).
        internal static FullDecimal FromMantissa(FullInt mantissa, int scale, bool copy)
        {
            // by the magnitude's words (GetBitLength counts a negative value as BigInteger does, in
            // two's complement: -2^96 would pass as 96 bits)
            Span<ulong> w = stackalloc ulong[2];
            w.Clear();
            if (mantissa.TryWriteWords(w, out _, WordOrder.LeastSignificantFirst) && w[1] <= Compact96.U32)
                return new FullDecimal(w[1], w[0], mantissa.IsNegative, scale);
            return new FullDecimal(copy ? new FullInt(mantissa) : mantissa, 0, 0, scale << 1);
        }

        // The resource rule (design §3.4): the digits of a result are estimated from the exponents
        // and the operands' lengths before any memory is taken; above this constant the operation
        // throws, in C# and C++ at the same places. Provisional (about 415 MB of mantissa); the value
        // is chosen at stage 9.
        internal const long ResourceDigits = 1_000_000_000;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CheckDigits(long estimate)
        {
            if (estimate > ResourceDigits) ThrowDigits(estimate);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowDigits(long estimate) =>
            throw new OverflowException($"FullDecimal: the result would have about {estimate} digits, above the limit of {ResourceDigits}.");

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CheckScale(long scale)
        {
            if (scale > MaxScale || scale < -MaxScale) ThrowScale(scale);
            return (int)scale;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowScale(long scale) =>
            throw new OverflowException($"FullDecimal: the scale {scale} is outside ±{MaxScale}.");

        // ---------------------------------------------------------------- accessors

        /// <summary>The scale: value = <see cref="Mantissa"/> × 10^(−Scale). Negative for 1E+3 written as such.</summary>
        public int Scale => _ss >> 1;

        /// <summary>The integer mantissa (a new FullInt; changing it does not change this value).</summary>
        public FullInt Mantissa => _big is null ? CompactMantissa() : new FullInt(_big);

        /// <summary>−1, 0 or 1.</summary>
        public int Sign => _big is not null ? _big.Sign : (_lo | _hi) == 0 ? 0 : 1 - ((_ss & 1) << 1);

        /// <summary>Whether the value is zero (of any scale).</summary>
        public bool IsZero => _big is null && (_lo | _hi) == 0;

        /// <summary>Whether the value is below zero.</summary>
        public bool IsNegative => _big is not null ? _big.IsNegative : (_ss & 1) != 0;

        /// <summary>The number of decimal digits of the mantissa, trailing zeros included (1 for zero).</summary>
        public long Precision => _big is not null ? _big.GetDecimalDigitCount() : Compact96.Digits(_hi, _lo);

        // the form, for the tests of the canonical-form invariant
        internal bool IsCompact => _big is null;

        // the mantissa as a FullInt for internal arithmetic: _big itself (read only!) or a new one
        internal FullInt MantissaRef() => _big ?? CompactMantissa();

        private FullInt CompactMantissa()
        {
            Span<ulong> w = stackalloc ulong[2];
            w[0] = _lo;
            w[1] = _hi;
            return FullInt.FromWords(_hi == 0 ? w.Slice(0, 1) : w, WordOrder.LeastSignificantFirst, (_ss & 1) != 0);
        }

        /// <summary>
        /// The same value with the trailing zeros of the mantissa removed (the scale lowered, also
        /// below zero: 100 becomes 1E+2); zero becomes 0 with scale 0.
        /// </summary>
        public FullDecimal StripTrailingZeros()
        {
            if (IsZero) return default;
            int scale = Scale;
            if (_big is null)
            {
                ulong hi = _hi, lo = _lo;
                while (scale > -MaxScale)
                {
                    ulong th = hi, tl = lo;
                    if (Compact96.DivBy64(ref th, ref tl, 10) != 0) break;
                    hi = th;
                    lo = tl;
                    scale--;
                }
                return new FullDecimal(hi, lo, (_ss & 1) != 0, scale);
            }
            FullInt m = _big;
            int zeros = 0;
            while (scale - zeros > -MaxScale && FullInt.DivRem(null, m, 10UL) == 0)
            {
                // by up to 19 digits at a time once the first zero is seen
                int step = 19;
                while (step > 1 && (scale - zeros - step < -MaxScale || FullInt.DivRem(null, m, Compact96.Pow10[step]) != 0)) step--;
                m = FullInt.DivRemByPow10(m, step).Quotient;
                zeros += step;
            }
            return zeros == 0 ? this : FromMantissa(m, scale - zeros, copy: false);
        }
    }
}
