using System;
using System.Runtime.CompilerServices;

namespace FullNumerics
{
    // The rounded division (design §3.2):
    // - the default path (operator /, Divide(a, b)): the working precision is max(19, the integer
    //   digits of the quotient), half to even; never rounded left of the point (A1, by the value
    //   only: x / 1 == x and x / 1.0 == x for integers of any length);
    // - the explicit path (Divide(a, b, digits, mode)): exactly `digits` significant digits, also
    //   left of the point (strict, as Python's decimal and libmpdec);
    // - a quotient that fits the working precision is exact, at the scale closest to the ideal one
    //   (scale(a) − scale(b)) that the precision allows (D2, D3).
    public readonly partial struct FullDecimal
    {
        /// <summary>The default precision of the division and the functions: one word, 19 significant digits (design O2).</summary>
        /// <remarks>A property, not a constant: a caller does not keep the value (audit M3, Q10 stays open).</remarks>
        public static int DefaultDigits => DefaultDigitsValue;

        private const int DefaultDigitsValue = 19;

        /// <inheritdoc cref="Divide(FullDecimal, FullDecimal)"/>
        public static FullDecimal operator /(FullDecimal left, FullDecimal right) => Divide(left, right);

        /// <summary>
        /// left / right with the default precision: max(19, the integer digits of the quotient)
        /// significant digits, half to even, never rounded left of the point; an exact quotient that
        /// fits is exact at the ideal scale scale(left) − scale(right) when the precision allows.
        /// DivideByZeroException for a zero divisor.
        /// </summary>
        public static FullDecimal Divide(FullDecimal left, FullDecimal right)
        {
            if (right.IsZero) throw new DivideByZeroException();
            if (left._big is null && right._big is null && right._hi == 0 && !left.IsZero)
            {
                long ideal = (long)left.Scale - right.Scale;
                bool negative = ((left._ss ^ right._ss) & 1) != 0;
                // one word each (the common case): all in 64 bits; the 96-bit path when it overflows
                if (left._hi == 0 && TryDivCompact64(left._lo, right._lo, ideal, negative, out FullDecimal r)) return r;
                if (TryDivCompact(in left, right._lo, ideal, negative, out r)) return r;
            }
            return DivideCore(in left, in right, 0, RoundingMode.HalfEven);
        }

        /// <summary>left / right rounded half to even to exactly <paramref name="digits"/> significant digits.</summary>
        public static FullDecimal Divide(FullDecimal left, FullDecimal right, int digits) => Divide(left, right, digits, RoundingMode.HalfEven);

        /// <inheritdoc cref="Divide(FullDecimal, FullDecimal, int, RoundingMode)"/>
        public static FullDecimal Divide(FullDecimal left, FullDecimal right, int digits, MidpointRounding mode) =>
            Divide(left, right, digits, ToRoundingMode(mode));

        /// <summary>
        /// left / right rounded by the mode to exactly <paramref name="digits"/> significant digits,
        /// also left of the point (1000 / 3 to 2 digits is 3.3E+2); an exact quotient with no more
        /// digits keeps the scale closest to scale(left) − scale(right) that fits.
        /// DivideByZeroException for a zero divisor, ArgumentOutOfRangeException for digits &lt; 1.
        /// </summary>
        public static FullDecimal Divide(FullDecimal left, FullDecimal right, int digits, RoundingMode mode)
        {
            CheckMode(mode);
            if (digits < 1) throw new ArgumentOutOfRangeException(nameof(digits), "digits must be at least 1.");
            return DivideCore(in left, in right, digits, mode);
        }

        // the general division; digits 0: the default path
        internal static FullDecimal DivideCore(in FullDecimal a, in FullDecimal b, int digits, RoundingMode mode)
        {
            if (b.IsZero) throw new DivideByZeroException();
            long ideal = (long)a.Scale - b.Scale;
            if (a.IsZero) return new FullDecimal(0, 0, false, CheckScale(ideal));
            bool negative = a.IsNegative != b.IsNegative;
            FullInt ma = FullInt.Abs(a.MantissaRef()), mb = FullInt.Abs(b.MantissaRef());
            long pa = a.Precision, pb = b.Precision;
            // the quotient's adjusted exponent: ea − eb, one less when a's leading digits are below b's
            long ea = pa - 1 - a.Scale, eb = pb - 1 - b.Scale;
            long eq = ea - eb - (CompareLeading(ma, pa, mb, pb) < 0 ? 1 : 0);
            long w = digits > 0 ? digits : Math.Max(DefaultDigits, eq + 1);
            if (digits == 0 && w > pa + pb + 64)
            {
                // the default precision raised by the integer digits: an exact quotient of the mantissas
                // is the answer at the ideal scale, unbuilt powers of ten (1E+1000000000 / 1, as C++)
                var (q0, r0) = FullInt.DivRem(ma, mb);
                if (r0.IsZero && q0.GetDecimalDigitCount() <= w) return FromMantissa(negative ? -q0 : q0, CheckScale(ideal), copy: false);
            }
            CheckDigits(w);
            // q = |a| / |b| · 10^k with exactly w digits: the result scale w − 1 − eq
            long scale = w - 1 - eq;
            long k = scale - ideal;
            CheckDigits(Math.Max(pa + Math.Max(k, 0), pb + Math.Max(-k, 0)));
            FullInt n = k > 0 ? FullInt.MultiplyByPow10(ma, (int)k) : ma;
            FullInt d = k < 0 ? FullInt.MultiplyByPow10(mb, (int)-k) : mb;
            FullInt q;
            int half = 0;
            bool exact;
            if (digits > 0 && !t_guardOff && n.GetBitLength() >= GuardQuotientBits && TryGuardQuotient(n, d, out q, out half))
                exact = false;
            else
            {
                FullInt r;
                (q, r) = FullInt.DivRem(n, d);
                exact = r.IsZero;
                if (!exact) half = FullInt.Compare(r << 1, d);
            }
            if (!exact)
            {
                if (RoundAway(mode, negative, half, !q.IsEven))
                {
                    q += FullInt.One;
                    // a carry to 10^w: back to w digits, unless that would round left of the point
                    // on the default path (A1)
                    if ((digits > 0 || scale > 0) && q.GetDecimalDigitCount() > w)
                    {
                        q = FullInt.DivRemByPow10(q, 1).Quotient;
                        scale--;
                    }
                }
            }
            else if (scale > ideal)
            {
                StripZeros(ref q, ref scale, ideal);   // exact: toward the ideal scale
            }
            return FromMantissa(negative ? -q : q, CheckScale(scale), copy: false);
        }

        // from this length of the dividend the quotient comes without the remainder (stage 11c)
        private const long GuardQuotientBits = 2048;

        // for the tests: true turns the guard-digit paths of the division and the square root off
        // (per thread)
        [ThreadStatic] internal static bool t_guardOff;

        // q = floor(n / d) and the remainder against half of d, from two more quotient digits instead
        // of the remainder (a quotient alone is cheaper): they decide unless they are 00 or 50
        private static bool TryGuardQuotient(FullInt n, FullInt d, out FullInt q, out int half)
        {
            FullInt g;
            (q, g) = FullInt.DivRemByPow10(FullInt.MultiplyByPow10(n, 2) / d, 2);
            int gv = (int)g;
            half = gv > 50 ? 1 : -1;
            return gv != 0 && gv != 50;
        }

        // |a| against |b| by their leading digits (as 0.ddd…): a·10^(pb − pa) against b
        private static int CompareLeading(FullInt a, long pa, FullInt b, long pb)
        {
            if (pa == pb) return FullInt.Compare(a, b);
            return pa > pb ? FullInt.Compare(a, FullInt.MultiplyByPow10(b, (int)(pa - pb)))
                           : FullInt.Compare(FullInt.MultiplyByPow10(a, (int)(pb - pa)), b);
        }

        // the trailing zeros of q removed while scale > minScale
        private static void StripZeros(ref FullInt q, ref long scale, long minScale)
        {
            if (scale <= minScale || q.IsZero || FullInt.DivRem(null, q, 10UL) != 0) return;
            // the zeros are at most the factors 2: one division takes them all when q is k·10^z with
            // z that large (10^1000000 at once); otherwise galloping steps up, then halving steps down
            long room = scale - minScale;
            long z = Math.Min((long)FullInt.TrailingZeroCount(FullInt.Abs(q)), room);
            if (z > 19)
            {
                var (qz, rz) = FullInt.DivRemByPow10(q, (int)z);
                if (rz.IsZero)
                {
                    q = qz;
                    scale -= z;
                    return;
                }
            }
            long step = 19, left = z;
            while (left > 0)
            {
                long k = Math.Min(step, left);
                FullInt rk;
                FullInt qk;
                if (k <= 19)
                {
                    if (FullInt.DivRem(null, q, Compact96.Pow10[(int)k]) != 0)
                    {
                        if (k == 1) break;
                        step = k / 2;
                        left = k - 1;
                        continue;
                    }
                    qk = FullInt.DivRemByPow10(q, (int)k).Quotient;
                }
                else
                {
                    (qk, rk) = FullInt.DivRemByPow10(q, (int)k);
                    if (!rk.IsZero)
                    {
                        step = k / 2;
                        left = k - 1;
                        continue;
                    }
                }
                q = qk;
                scale -= k;
                left -= k;
                step = k * 2;
            }
        }

        // ---------------------------------------------------------------- the compact default path

        // one word each: the quotient c grows to at most 19 digits (< 2^64) on the default path unless
        // it has more integer digits, which then come from a 64-bit dividend anyway
        private static bool TryDivCompact64(ulong n, ulong d, long ideal, bool negative, out FullDecimal result)
        {
            result = default;
            ulong c = n / d, r = n - c * d;
            long s = ideal;

            while (r != 0)
            {
                long need = Math.Max(DefaultDigits - Compact96.Digits(c), -s);
                if (need <= 0) break;
                int k = (int)Math.Min(need, 19);
                ulong hi = FullHelper.BigMul(r, Compact96.Pow10[k], out ulong lo);   // r < d: hi < d
                ulong qk = FullHelper.Div128(hi, lo, d, out r);
                if (FullHelper.BigMul(c, Compact96.Pow10[k], out ulong clo) != 0) return false;
                ulong nc = clo + qk;
                if (nc < clo) return false;
                c = nc;
                s += k;
            }

            int dc = Compact96.Digits(c);
            long target = Math.Max(DefaultDigits, Math.Max(0, dc - s));
            long cut = dc - target;

            if (cut > 0)
            {
                ulong p = Compact96.Pow10[cut];
                ulong q = c / p, rem = c - q * p, half = p / 2;
                bool up = rem > half || (rem == half && (r != 0 || (q & 1) != 0));
                c = up ? q + 1 : q;
                s -= cut;
                if (Compact96.Digits(c) > target && s > 0) { c /= 10; s--; }
            }
            else if (r != 0)
            {
                ulong other = d - r;
                bool up = r > other || (r == other && (c & 1) != 0);
                if (up)
                {
                    c++;
                    if (c == 0) return false;                                   // 2^64: the 96-bit path
                    if (Compact96.Digits(c) > target && s > 0) { c /= 10; s--; }
                }
            }
            else
            {
                while (s > ideal && c % 10 == 0) { c /= 10; s--; }
            }

            if (s > MaxScale || s < -MaxScale) return false;                    // the general path throws
            result = new FullDecimal(0, c, negative, (int)s);
            return true;
        }

        // a 96-bit dividend, a one-word divisor
        private static bool TryDivCompact(in FullDecimal a, ulong d, long ideal, bool negative, out FullDecimal result)
        {
            result = default;
            ulong ch = a._hi, cl = a._lo;
            ulong r = Compact96.DivBy64(ref ch, ref cl, d);
            long s = ideal;

            while (r != 0)
            {
                long need = Math.Max(DefaultDigits - Compact96.Digits(ch, cl), -s);
                if (need <= 0) break;
                int k = (int)Math.Min(need, 19);
                ulong h2 = FullHelper.BigMul(r, Compact96.Pow10[k], out ulong l2);   // r < d: h2 < d
                ulong qk = FullHelper.Div128(h2, l2, d, out r);
                if (!Compact96.Mul96By64(ref ch, ref cl, Compact96.Pow10[k])) return false;
                ulong nl = cl + qk;
                ulong nh = ch + (nl < cl ? 1UL : 0UL);
                if (nh > Compact96.U32) return false;
                ch = nh;
                cl = nl;
                s += k;
            }

            int dc = Compact96.Digits(ch, cl);
            long target = Math.Max(DefaultDigits, Math.Max(0, dc - s));
            long cut = dc - target;

            if (cut > 0)
            {
                if (cut > 19) return false;
                ulong p = Compact96.Pow10[cut], half = p / 2;
                ulong rem = Compact96.DivBy64(ref ch, ref cl, p);
                bool up = rem > half || (rem == half && (r != 0 || (cl & 1) != 0));
                s -= cut;
                if (up && !Inc(ref ch, ref cl, ref s, target)) return false;
            }
            else if (r != 0)
            {
                ulong other = d - r;
                bool up = r > other || (r == other && (cl & 1) != 0);
                if (up && !Inc(ref ch, ref cl, ref s, target)) return false;
            }
            else
            {
                while (s > ideal)
                {
                    ulong th = ch, tl = cl;
                    if (Compact96.DivBy64(ref th, ref tl, 10) != 0) break;
                    ch = th; cl = tl; s--;
                }
            }

            if (s > MaxScale || s < -MaxScale) return false;
            result = new FullDecimal(ch, cl, negative, (int)s);
            return true;
        }

        // c + 1, then a carry to 10^target dropped back to target digits (never left of the point)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool Inc(ref ulong ch, ref ulong cl, ref long s, long target)
        {
            cl++;
            if (cl == 0) ch++;
            if (ch > Compact96.U32) return false;
            if (Compact96.Digits(ch, cl) > target && s > 0) { Compact96.DivBy64(ref ch, ref cl, 10); s--; }
            return true;
        }
    }
}
