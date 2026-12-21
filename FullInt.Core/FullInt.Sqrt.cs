using System;

namespace FullNumerics
{
    // The integer square root with the remainder: Zimmermann's recursive square root ("Karatsuba
    // square root"; Brent and Zimmermann, Modern Computer Arithmetic, Algorithm 1.12), split by
    // words. The value is shifted left by an even number of bits to 2k words with the top word at
    // least β/4 (his condition); then for l = floor(k / 2) and h = k - l: n = top·β^(2l) + a1·β^l
    // + a0; (s', r') = SqrtRem(top); (q, u) = DivRem(r'·β^l + a1, 2s'); s = s'·β^l + q,
    // r = u·β^l + a0 - q², and s is at most one too big (one correction). The parts and the sums
    // r'·β^l + a1, u·β^l + a0 are copies of words, no shifts or additions. Each level costs one
    // division of half the size by a quarter and one square of a quarter.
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

        // the words of a non-negative value, most significant first, without leading zeros
        private static ReadOnlySpan<ulong> Words(FullInt v) => FullHelper.DeleteZeros(v.value);

        // hi·β^k + lo for lo < β^k (lo's words placed below hi's): a copy, no shift or addition
        private static FullInt Concat(FullInt hi, FullInt lo, int k)
        {
            if (hi.IsZero) return lo;
            var h = Words(hi);
            var l = lo.IsZero ? ReadOnlySpan<ulong>.Empty : Words(lo);
            var w = new ulong[h.Length + k];
            h.CopyTo(w);
            l.CopyTo(w.AsSpan(w.Length - l.Length));
            return new FullInt(false, w);
        }

        private static FullInt Part(ReadOnlySpan<ulong> w, int from, int count) => new FullInt(false, w.Slice(from, count).ToArray());

        // n = 2·k words exactly, the top word at least 2^62 (β/4): Zimmermann's condition
        private static FullInt Rec(FullInt n, int k, out FullInt r)
        {
            if (k == 1) return Base128(n, out r);
            var w = Words(n);
            int l = k / 2, h = k - l;
            var s1 = Rec(Part(w, 0, 2 * h), h, out var r1);
            var q = FullInt.DivRem(Concat(r1, Part(w, 2 * h, l), l), s1 << 1, out var u);
            FullInt s = q.IsZero || Words(q).Length <= l ? Concat(s1, q, l) : (s1 << (64 * l)) + q;
            r = Concat(u, Part(w, 2 * h + l, l), l) - q * q;
            if (r.IsNegative)   // at most one too big: (s - 1)² = s² - 2s + 1
            {
                r += (s << 1) - 1;
                s -= 1;
            }
            return s;
        }

        // value >= 0, shifted left by an even 2c so that it fills 2k words with the top word at
        // least 2^62; the root of that, shifted right by c, is the root; the remainder again from it
        internal static FullInt Root(FullInt value, out FullInt? remainder, bool wantRemainder)
        {
            if (value.IsZero || Words(value).Length <= 2)
            {
                var s0 = Base128(value, out var r0);
                remainder = wantRemainder ? r0 : null;
                return s0;
            }
            long b = value.MagnitudeBitLength();
            long t = (b + 127) / 128 * 128;   // 2k words
            int shift = (int)((t - b) & ~1L);   // even; the top word keeps one of its top two bits
            var s = Rec(shift != 0 ? value << shift : value, (int)(t / 128), out var r);
            if (shift == 0)
            {
                remainder = wantRemainder ? r : null;
                return s;
            }
            s >>= shift / 2;
            remainder = wantRemainder ? value - s * s : null;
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
