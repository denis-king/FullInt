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
    // division of half the size by a quarter and one square of a quarter. Roots of up to 64 words
    // run on word arrays (the square and the division by the kernels): FullInt in between cost
    // more than the arithmetic there.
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

        // ---- the same recursion on words for roots of up to WordsUpTo words (no FullInt in
        // between: at these lengths the operations' overhead was most of the time). Low word first
        // in this part; the square and the division by the kernels (most significant first: the
        // words turned around, k against the k² of the operation), short ones inline. ----

        private const int WordsUpTo = 64;

        private static ulong AddN(Span<ulong> r, ReadOnlySpan<ulong> a, ReadOnlySpan<ulong> b, int n)
        {
            ulong c = 0;
            for (int i = 0; i < n; i++)
            {
                ulong x = a[i], s = x + b[i], t = s + c;
                c = (s < x ? 1UL : 0) | (t < s ? 1UL : 0);
                r[i] = t;
            }
            return c;
        }

        private static ulong SubN(Span<ulong> r, ReadOnlySpan<ulong> a, ReadOnlySpan<ulong> b, int n)
        {
            ulong br = 0;
            for (int i = 0; i < n; i++)
            {
                ulong x = a[i], y = b[i], t = x - y, u = t - br;
                br = (x < y ? 1UL : 0) | (t < br ? 1UL : 0);
                r[i] = u;
            }
            return br;
        }

        private static ulong Add1(Span<ulong> r, int n, ulong v)
        {
            for (int i = 0; i < n && v != 0; i++)
            {
                r[i] += v;
                v = r[i] < v ? 1UL : 0;
            }
            return v;
        }

        private static ulong Sub1(Span<ulong> r, int n, ulong v)
        {
            for (int i = 0; i < n && v != 0; i++)
            {
                ulong x = r[i];
                r[i] = x - v;
                v = x < v ? 1UL : 0;
            }
            return v;
        }

        private static void MulW(Span<ulong> r, ReadOnlySpan<ulong> a, int an, ReadOnlySpan<ulong> b, int bn)
        {
            r.Slice(0, an + bn).Clear();
            for (int j = 0; j < bn; j++)
            {
                ulong c = 0;
                for (int i = 0; i < an; i++)
                {
                    ulong hi = FullHelper.BigMul(a[i], b[j], out ulong lo);
                    lo += c;
                    if (lo < c) hi++;
                    ulong t = r[i + j] + lo;
                    if (t < lo) hi++;
                    r[i + j] = t;
                    c = hi;
                }
                r[an + j] = c;
            }
        }

        // q = num / d, the remainder in num's low dn words (Knuth's algorithm D): nn >= dn words,
        // d's top word not 0; q gets nn - dn + 1 words
        private static void DivRemW(Span<ulong> q, Span<ulong> num, int nn, ReadOnlySpan<ulong> d, int dn)
        {
            if (dn == 1)
            {
                ulong rem = 0;
                for (int i = nn - 1; i >= 0; i--) q[i] = FullHelper.Div128(rem, num[i], d[0], out rem);
                num[0] = rem;
                return;
            }
            Span<ulong> dv = stackalloc ulong[dn];
            Span<ulong> un = stackalloc ulong[nn + 1];
            int s = FullHelper.LeadingZeroCount(d[dn - 1]);
            for (int i = dn - 1; i >= 0; i--) dv[i] = s != 0 ? (d[i] << s) | (i > 0 ? d[i - 1] >> (64 - s) : 0) : d[i];
            un[nn] = s != 0 ? num[nn - 1] >> (64 - s) : 0;
            for (int i = nn - 1; i >= 0; i--) un[i] = s != 0 ? (num[i] << s) | (i > 0 ? num[i - 1] >> (64 - s) : 0) : num[i];
            ulong dtop = dv[dn - 1], dnext = dv[dn - 2];
            for (int j = nn - dn; j >= 0; j--)
            {
                ulong top = un[j + dn], next = un[j + dn - 1], qhat, rhat;
                bool refine = true;
                if (top >= dtop)   // top == dtop: the estimate β - 1
                {
                    qhat = ulong.MaxValue;
                    rhat = next + dtop;
                    refine = rhat >= next;
                }
                else qhat = FullHelper.Div128(top, next, dtop, out rhat);
                while (refine)
                {
                    ulong hi = FullHelper.BigMul(qhat, dnext, out ulong lo);
                    if (hi < rhat || (hi == rhat && lo <= un[j + dn - 2])) break;
                    qhat--;
                    ulong old = rhat;
                    rhat += dtop;
                    refine = rhat >= old;
                }
                ulong carry = 0, borrow = 0;
                for (int i = 0; i < dn; i++)
                {
                    ulong hi = FullHelper.BigMul(qhat, dv[i], out ulong lo);
                    lo += carry;
                    if (lo < carry) hi++;
                    carry = hi;
                    ulong x = un[i + j], t = x - lo, u = t - borrow;
                    borrow = (x < lo ? 1UL : 0) | (t < borrow ? 1UL : 0);
                    un[i + j] = u;
                }
                ulong xt = un[j + dn], tt = xt - carry, ut = tt - borrow;
                un[j + dn] = ut;
                if (xt < carry || tt < borrow)   // qhat one too big (rare): d added back
                {
                    qhat--;
                    ulong c = 0;
                    for (int i = 0; i < dn; i++)
                    {
                        ulong x = un[i + j], sm = x + dv[i], tm = sm + c;
                        c = (sm < x ? 1UL : 0) | (tm < sm ? 1UL : 0);
                        un[i + j] = tm;
                    }
                    un[j + dn] += c;
                }
                q[j] = qhat;
            }
            for (int i = 0; i < dn; i++) num[i] = s != 0 ? (un[i] >> s) | (un[i + 1] << (64 - s)) : un[i];
        }

        private static void SqrK(Span<ulong> r, ReadOnlySpan<ulong> a, int n)   // r: 2n words
        {
            if (n <= 3)
            {
                MulW(r, a, n, a, n);
                return;
            }
            Span<ulong> x = stackalloc ulong[n];
            Span<ulong> y = stackalloc ulong[2 * n];
            for (int i = 0; i < n; i++) x[i] = a[n - 1 - i];
            FullIntEngine.Core.Sqr(x, y);
            for (int i = 0; i < 2 * n; i++) r[i] = y[2 * n - 1 - i];
        }

        private static void DivRemK(Span<ulong> q, Span<ulong> num, int nn, ReadOnlySpan<ulong> d, int dn)
        {
            int full = nn;   // the kernels take a dividend without zero words on top (the baseline's
            while (nn > dn && num[nn - 1] == 0) nn--;   // div would overflow): those quotient words are 0
            q.Slice(nn - dn + 1, full - nn).Clear();
            if (dn <= 4 || nn == dn)
            {
                DivRemW(q, num, nn, d, dn);
                return;
            }
            Span<ulong> a = stackalloc ulong[nn];
            Span<ulong> b = stackalloc ulong[dn];
            int qn = nn - dn + 1;
            Span<ulong> qq = stackalloc ulong[qn];
            Span<ulong> rr = stackalloc ulong[dn + 2];   // the remainder: right-aligned in dn + 2
            qq.Clear();
            rr.Clear();
            for (int i = 0; i < nn; i++) a[i] = num[nn - 1 - i];
            for (int i = 0; i < dn; i++) b[i] = d[dn - 1 - i];
            FullIntEngine.Core.Div(a, b, qq, rr);
            for (int i = 0; i < qn; i++) q[i] = qq[qn - 1 - i];
            for (int i = 0; i < dn; i++) num[i] = rr[dn + 1 - i];
        }

        // a: 2k words, the top word at least β/4. s: the root, k words; r: the remainder, k + 1 words
        private static void SqrtRemW(Span<ulong> s, Span<ulong> r, ReadOnlySpan<ulong> a, int k)
        {
            if (k == 1)
            {
                s[0] = Sqrt128(a[1], a[0], out ulong rh, out ulong rl);
                r[0] = rl;
                r[1] = rh;
                return;
            }
            int l = k / 2, h = k - l;
            Span<ulong> r1 = stackalloc ulong[h + 1];
            var s1 = s.Slice(l);
            SqrtRemW(s1, r1, a.Slice(2 * l), h);
            Span<ulong> num = stackalloc ulong[k + 1];   // r1·β^l + a1
            a.Slice(l, l).CopyTo(num);
            r1.CopyTo(num.Slice(l));
            Span<ulong> dd = stackalloc ulong[h + 1];   // 2·s1
            ulong c = 0;
            for (int i = 0; i < h; i++)
            {
                dd[i] = (s1[i] << 1) | c;
                c = s1[i] >> 63;
            }
            dd[h] = c;
            int dn = c != 0 ? h + 1 : h;
            int qn = k + 2 - dn;
            Span<ulong> q = stackalloc ulong[qn];
            DivRemK(q, num, k + 1, dd, dn);   // num: u, dn words
            while (qn > 1 && q[qn - 1] == 0) qn--;
            // s = s1·β^l + q (q at most β^l: a carry into s1 at most)
            int low = Math.Min(qn, l);
            q.Slice(0, low).CopyTo(s);
            if (qn < l) s.Slice(qn, l - qn).Clear();
            ulong sTop = 0;
            for (int i = l; i < qn; i++) sTop += Add1(s.Slice(i), k - i, q[i]);
            // r = u·β^l + a0 - q²: k + 2 words, negative when s is one too big
            Span<ulong> rr = stackalloc ulong[k + 2];
            rr.Clear();
            a.Slice(0, l).CopyTo(rr);
            num.Slice(0, dn).CopyTo(rr.Slice(l));
            Span<ulong> q2 = stackalloc ulong[2 * qn];
            SqrK(q2, q, qn);
            ulong br = SubN(rr, rr, q2, 2 * qn);
            br = Sub1(rr.Slice(2 * qn), k + 2 - 2 * qn, br);
            if (br != 0)   // r < 0: r += 2s - 1, s -= 1
            {
                Span<ulong> t = stackalloc ulong[k + 2];
                ulong cc = 0;
                for (int i = 0; i < k; i++)
                {
                    t[i] = (s[i] << 1) | cc;
                    cc = s[i] >> 63;
                }
                t[k] = (sTop << 1) | cc;
                t[k + 1] = 0;
                AddN(rr, rr, t, k + 2);
                Sub1(rr, k + 2, 1);
                sTop -= Sub1(s, k, 1);
            }
            rr.Slice(0, k + 1).CopyTo(r);
        }

        // a FullInt from low-word-first words
        private static FullInt FromLow(ReadOnlySpan<ulong> w)
        {
            int n = w.Length;
            while (n > 1 && w[n - 1] == 0) n--;
            var a = new ulong[n];
            for (int i = 0; i < n; i++) a[i] = w[n - 1 - i];
            return new FullInt(false, a);
        }

        // a root of 2k <= 2·WordsUpTo words of n (most significant first), the top word at least β/4
        private static FullInt RecWords(FullInt n, int k, out FullInt r)
        {
            var w = Words(n);
            Span<ulong> a = stackalloc ulong[2 * k];
            Span<ulong> s = stackalloc ulong[k];
            Span<ulong> rw = stackalloc ulong[k + 1];
            for (int i = 0; i < 2 * k; i++) a[i] = w[2 * k - 1 - i];
            SqrtRemW(s, rw, a, k);
            r = FromLow(rw);
            return FromLow(s);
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
            if (k <= WordsUpTo) return RecWords(n, k, out r);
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
            int k = (int)(t / 128);
            if (k <= WordsUpTo)   // on words throughout: the shifts too
            {
                var w = Words(value);
                int n = w.Length, ws = shift / 64, bs = shift % 64;
                Span<ulong> a = stackalloc ulong[2 * k];
                Span<ulong> sw = stackalloc ulong[k];
                Span<ulong> rw = stackalloc ulong[k + 1];
                a.Clear();
                for (int i = 0; i < n; i++)   // a = value << shift, low word first
                {
                    ulong x = w[n - 1 - i];
                    a[i + ws] |= x << bs;
                    if (bs != 0 && i + ws + 1 < 2 * k) a[i + ws + 1] |= x >> (64 - bs);
                }
                SqrtRemW(sw, rw, a, k);
                int c = shift / 2;   // the root >> c: c < 64
                if (c != 0)
                    for (int i = 0; i < k; i++) sw[i] = (sw[i] >> c) | (i + 1 < k ? sw[i + 1] << (64 - c) : 0);
                var root = FromLow(sw);
                remainder = !wantRemainder ? null : c != 0 ? value - root * root : FromLow(rw);
                return root;
            }
            var s = Rec(shift != 0 ? value << shift : value, k, out var r);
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
