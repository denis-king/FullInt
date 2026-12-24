using System;
using System.Threading;

namespace FullNumerics
{
    // Rounded division and the powers of 10 (FullInt.Rounding.cs has the API). A rounded quotient is
    // the truncated one, moved one step away from zero when the mode asks for it; the halves are
    // decided by comparing 2·|remainder| with |divisor|, word by word, without a doubled copy.
    internal sealed partial class FullIntEngine
    {
        private const int Pow10Cached = 1024;
        private static readonly FullInt?[] _pow10 = new FullInt?[Pow10Cached];
        private static readonly FullInt One = new FullInt(1), MinusOne = new FullInt(-1), Zero0 = new FullInt(0);

        [ThreadStatic] private static FullInt? _remainderScratch;   // a remainder or a shifted operand, briefly

        internal static void CheckMode(RoundingMode mode)
        {
            if ((uint)mode > (uint)RoundingMode.Ceiling) throw new ArgumentOutOfRangeException(nameof(mode));
        }

        private static void CheckExponent(int exponent)
        {
            if (exponent < 0) throw new ArgumentOutOfRangeException(nameof(exponent), "exponent must be non-negative.");
        }

        // 10^k for k > 19 (never handed out: FullInt is mutable)
        private static FullInt Pow10(int k)
        {
            if (k < Pow10Cached)
            {
                var p = Volatile.Read(ref _pow10[k]);
                if (p == null)
                {
                    p = FullInt.Pow5(k) << k;
                    Volatile.Write(ref _pow10[k], p);   // a race makes the same value twice
                }
                return p;
            }
            var last = Volatile.Read(ref _lastPow10);
            if (last != null && last.Exponent == k) return last.Value;
            var v = FullInt.Pow5(k) << k;
            Volatile.Write(ref _lastPow10, new FullInt.CachedPower(k, v));   // FullDecimal repeats its scales
            return v;
        }
        private static FullInt.CachedPower? _lastPow10;

        // whether the truncated quotient moves one step away from zero; half: 2·|r| against |d|
        private static bool RoundAway(RoundingMode mode, bool negative, int half, bool odd)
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

        private void StepAway(FullInt q, bool negative) => addInto(q, q, negative ? MinusOne : One, negate2: false);

        // 2·r against d, magnitudes most significant first (leading zeros allowed)
        private static int CompareTwice(ulong[] r, ulong[] d)
        {
            int rt = 0, dt = 0;
            while (rt < r.Length && r[rt] == 0) rt++;
            while (dt < d.Length && d[dt] == 0) dt++;
            int rn = r.Length - rt, dn = d.Length - dt;
            for (int j = Math.Max(rn + 1, dn) - 1; j >= 0; j--)
            {
                // word j (little-endian) of 2·r
                ulong a = j < rn ? r[r.Length - 1 - j] << 1 : 0;
                if (j > 0 && j - 1 < rn) a |= r[r.Length - j] >> 63;
                ulong b = j < dn ? d[d.Length - 1 - j] : 0;
                if (a != b) return a > b ? 1 : -1;
            }
            return 0;
        }

        internal void divideRoundedInto(FullInt result, FullInt dividend, FullInt divisor, RoundingMode mode)
        {
            CheckMode(mode);
            if (divisor.IsZero) throw new DivideByZeroException();
            bool negative = dividend.IsNegative != divisor.IsNegative;
            // |divisor| is needed after the division, which may write over it
            ulong[] d = ReferenceEquals(result, divisor) ? (ulong[])divisor.value.Clone() : divisor.value;
            var r = _remainderScratch ??= new FullInt(0);
            divRemInto(result, r, dividend, divisor);
            if (!r.IsZero)
            {
                int half = CompareTwice(r.value, d);
                if (RoundAway(mode, negative, half, !result.IsEven)) StepAway(result, negative);
            }
            if (r.value.Length > 64) _remainderScratch = null;   // keep no long buffer per thread
        }

        internal void multiplyByPow10Into(FullInt result, FullInt value, int exponent)
        {
            CheckExponent(exponent);
            if (exponent <= 19) { multWordInto(result, value, FullInt.SmallPow10[exponent]); return; }
            // (value·5^k)·2^k: the multiplier a third shorter than 10^k, the shift last (linear) -
            // shifted first, value took k/64 zero low words into the product (2 words · 10^2000:
            // 1.34 µs -> 0.13); the product into the scratch, the shift into result (it may be value)
            var s = _remainderScratch ??= new FullInt(0);
            multInto(s, value, FullInt.Pow5(exponent));
            shiftLeftInto(result, s, exponent);
            if (s.value.Length > 64) _remainderScratch = null;
        }

        internal void divideByPow10Into(FullInt result, FullInt value, int exponent, RoundingMode mode)
        {
            CheckMode(mode);
            CheckExponent(exponent);
            bool negative = value.IsNegative;
            if (exponent > 19 && FullInt.BelowHalfPow10(value, exponent))
            {
                // the quotient is 0 and |value| is below half of 10^k: no power, no division
                bool nonzero = !value.IsZero;
                WriteWord(result, 0, false);
                if (nonzero && RoundAway(mode, negative, -1, false)) StepAway(result, negative);
                return;
            }
            if (exponent > 19) { divideRoundedInto(result, value, Pow10(exponent), mode); return; }
            ulong p = FullInt.SmallPow10[exponent];
            ulong rem = divRemWordInto(result, value, p);
            if (rem == 0) return;
            ulong rest = p - rem;   // 2·rem may not fit a word
            int half = rem > rest ? 1 : rem == rest ? 0 : -1;
            if (RoundAway(mode, negative, half, !result.IsEven)) StepAway(result, negative);
        }

        // value / 2^exponent rounded by mode: |value| >> exponent with value's sign; the round decided
        // by bit exponent - 1 (the half) and any bit below it (more than half), without a division
        internal void divideByPow2Into(FullInt result, FullInt value, int exponent, RoundingMode mode)
        {
            CheckMode(mode);
            CheckExponent(exponent);
            bool negative = value.IsNegative;
            ulong[] w = value.value;   // the magnitude, most significant first (leading zeros allowed)
            bool Bit(long j)
            {
                long wi = w.Length - 1 - (j >> 6);
                return wi >= 0 && ((w[wi] >> (int)(j & 63)) & 1) != 0;
            }
            bool Below(long j)   // any bit in [0, j)
            {
                long full = j >> 6;
                for (long i = 0; i < full && i < w.Length; i++) if (w[w.Length - 1 - i] != 0) return true;
                int part = (int)(j & 63);
                return full < w.Length && part != 0 && (w[w.Length - 1 - full] & ((1UL << part) - 1)) != 0;
            }
            bool inexact = exponent > 0 && Below(exponent);
            int half = !inexact ? 0 : Bit(exponent - 1) ? (Below(exponent - 1) ? 1 : 0) : -1;
            bool odd = Bit(exponent);
            if (negative)
            {
                shiftRightInto(result, FullInt.Abs(value), exponent);
                addInto(result, Zero0, result, negate2: true);   // 0 - |value| >> exponent
            }
            else shiftRightInto(result, value, exponent);
            if (inexact && RoundAway(mode, negative, half, odd)) StepAway(result, negative);
        }

        internal void divRemByPow10Into(FullInt quotient, FullInt remainder, FullInt value, int exponent)
        {
            if (ReferenceEquals(quotient, remainder)) throw new ArgumentException("quotient and remainder must be different numbers.");
            CheckExponent(exponent);
            if (exponent > 19 && FullInt.BelowHalfPow10(value, exponent))
            {
                // the quotient is 0, the remainder the value itself (read before quotient is written)
                if (!ReferenceEquals(remainder, value)) WriteWords(remainder, value.value, value.IsNegative);
                WriteWord(quotient, 0, false);
                return;
            }
            if (exponent > 19) { divRemInto(quotient, remainder, value, Pow10(exponent)); return; }
            bool negative = value.IsNegative;
            ulong rem = divRemWordInto(quotient, value, FullInt.SmallPow10[exponent]);   // quotient may be value
            WriteWord(remainder, rem, negative);
        }
    }
}
