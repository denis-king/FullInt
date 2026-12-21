using System;

namespace FullNumerics
{
    // The integer square root with the remainder: Zimmermann's recursive square root ("Karatsuba
    // square root"; Brent and Zimmermann, Modern Computer Arithmetic, Algorithm 1.12), split by bits.
    // For n bits and l = floor((n + 1) / 4): n = top·2^(2l) + a1·2^l + a0 (a1, a0 below 2^l);
    // (s', r') = SqrtRem(top); (q, u) = DivRem(r'·2^l + a1, 2s'); s = s'·2^l + q,
    // r = u·2^l + a0 - q². top >= 2^(2l-2) (Zimmermann's condition a3 >= b/4), so s is at most
    // one too big (one correction); this l is the largest with it, which leaves 256 bits one level. Each level costs one division of half the size by a quarter and one square
    // of a quarter; the root of the top half is the recursion. The corrections run in loops, so a
    // wrong estimate costs time, never the result.
    internal static class SquareRoot
    {
        // floor(sqrt(v)) of a word: the double's root, then exact steps (it is off by at most one)
        internal static ulong Sqrt64(ulong v)
        {
            ulong s = (ulong)Math.Sqrt(v);
            if (s > uint.MaxValue) s = uint.MaxValue;
            while (s * s > v) s--;
            while (s < uint.MaxValue && (s + 1) * (s + 1) <= v) s++;
            return s;
        }

        // floor(sqrt(hi·2^64 + lo)), hi != 0, and the remainder: the double's root (off by about
        // 2^11), one step from the exact difference (off by one or two), then exact steps
        internal static ulong Sqrt128(ulong hi, ulong lo, out ulong rh, out ulong rl)
        {
            double sd = Math.Sqrt(hi * 18446744073709551616.0 + lo);
            ulong s = sd >= 18446744073709551615.0 ? ulong.MaxValue : (ulong)sd;
            ulong qh = FullHelper.BigMul(s, s, out ulong ql);
            double diff = qh < hi || (qh == hi && ql <= lo)
                ? (hi - qh - (lo < ql ? 1UL : 0)) * 18446744073709551616.0 + (lo - ql)
                : -((qh - hi - (ql < lo ? 1UL : 0)) * 18446744073709551616.0 + (ql - lo));
            long step = (long)(diff / (2.0 * s));
            if (step > 0) s = s > ulong.MaxValue - (ulong)step ? ulong.MaxValue : s + (ulong)step;
            else if (step < 0) s -= (ulong)(-step);
            while (true)
            {
                qh = FullHelper.BigMul(s, s, out ql);
                if (qh > hi || (qh == hi && ql > lo)) s--;
                else break;
            }
            while (s != ulong.MaxValue)
            {
                ulong t = s + 1;
                ulong th = FullHelper.BigMul(t, t, out ulong tl);
                if (th > hi || (th == hi && tl > lo)) break;
                s = t; qh = th; ql = tl;
            }
            rl = lo - ql;
            rh = hi - qh - (lo < ql ? 1UL : 0);
            return s;
        }

        private static FullInt Base128(FullInt n, out FullInt r)
        {
            var w = n.value;
            ulong lo = w[w.Length - 1], hi = w.Length > 1 ? w[w.Length - 2] : 0;
            if (hi == 0)
            {
                ulong s1 = Sqrt64(lo);
                r = new FullInt(lo - s1 * s1);
                return new FullInt(s1);
            }
            ulong s = Sqrt128(hi, lo, out ulong rh, out ulong rl);
            r = new FullInt(false, new[] { rh, rl });
            return new FullInt(s);
        }

        // value >= 0; the remainder only when asked
        internal static FullInt Root(FullInt value, out FullInt? remainder, bool wantRemainder)
        {
            var root = Rec(value, out var r);
            remainder = wantRemainder ? r : null;
            return root;
        }

        private static FullInt Rec(FullInt n, out FullInt r)
        {
            long bits = n.MagnitudeBitLength();
            if (bits <= 128) return Base128(n, out r);
            int l = (int)((bits + 1) / 4);
            FullInt t = n >> l, top = t >> l;
            FullInt a1 = t - (top << l), a0 = n - (t << l);
            FullInt s1 = Rec(top, out var r1);
            var q = FullInt.DivRem((r1 << l) + a1, s1 << 1, out var u);
            FullInt s = (s1 << l) + q;
            r = (u << l) + a0 - q * q;
            while (r.IsNegative)   // (s - 1)² = s² - 2s + 1
            {
                r += (s << 1) - 1;
                s -= 1;
            }
            while (r > (s << 1))   // r >= 2s + 1: (s + 1)² still fits
            {
                s += 1;
                r -= (s << 1) - 1;
            }
            return s;
        }

        // the squares modulo 64, 9, 5, 7, 11, 13 (bit k: k is a square)
        private const ulong SquaresMod64 = 0x0202021202030213UL;
        private const ulong Mod45045Primes = 45045;   // 9·5·7·11·13

        private static bool IsSquareMod(ulong r, uint m)
        {
            ulong x = r % m;
            for (ulong i = 0; i < m; i++) if (i * i % m == x) return true;
            return false;
        }

        internal static bool IsSquare(FullInt value)
        {
            if (value.IsNegative) return false;
            if (value.IsZero) return true;
            var w = value.value;
            if (((SquaresMod64 >> (int)(w[w.Length - 1] & 63)) & 1) == 0) return false;
            ulong r = FullInt.DivRem(null, value, Mod45045Primes);
            if (!IsSquareMod(r, 9) || !IsSquareMod(r, 5) || !IsSquareMod(r, 7) || !IsSquareMod(r, 11) || !IsSquareMod(r, 13)) return false;
            Root(value, out var rem, wantRemainder: true);
            return rem!.IsZero;
        }
    }
}
