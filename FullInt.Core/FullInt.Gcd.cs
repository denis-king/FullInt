using System;

namespace FullNumerics
{
    // The greatest common divisor. One word: binary (shifts and subtractions). Longer: Lehmer's
    // algorithm - the Euclidean quotients are found from the top bits of both numbers (62 bits; 128
    // from DoubleFrom words), their product is gathered in four cofactors (up to 31 bits; 62), and
    // one pass over the whole numbers applies them (that many bits off each number a pass). Any matrix of
    // determinant ±1 keeps the gcd, so a quotient that the top bits got wrong costs only progress,
    // never the result: the new numbers are taken as absolute values. The numbers are worked in
    // place as little-endian words.
    internal static class Gcd
    {
        private const long Limit = 1L << 62;   // the cofactors stay below it

        public static FullInt Of(FullInt left, FullInt right)
        {
            if (left.IsZero) return FullInt.Abs(right);
            if (right.IsZero) return FullInt.Abs(left);
            var u = left.ToWords(WordOrder.LeastSignificantFirst);
            var v = right.ToWords(WordOrder.LeastSignificantFirst);
            int nu = Length(u, u.Length), nv = Length(v, v.Length);
            if (nu == 1 && nv == 1) return new FullInt(OfWords(u[0], v[0]));
            int n = Math.Max(u.Length, v.Length) + 1;   // u, v, t1, t2 trade places: one length (a word to spare)
            Array.Resize(ref u, n);
            Array.Resize(ref v, n);
            if (Compare(u, nu, v, nv) < 0)
            {
                Swap(ref u, ref v);
                Swap(ref nu, ref nv);
            }
            var t1 = new ulong[n];
            var t2 = new ulong[n];
            while (nv > 1)
            {
                if (nu - nv >= 2 || !LehmerStep(ref u, ref nu, ref v, ref nv, ref t1, ref t2))
                {
                    // a large quotient: one division (u, v) = (v, u mod v)
                    var r = FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst)
                        % FullInt.FromWords(v.AsSpan(0, nv), WordOrder.LeastSignificantFirst);
                    Swap(ref u, ref v);
                    nu = nv;
                    if (r.IsZero) return FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
                    var rw = r.ToWords(WordOrder.LeastSignificantFirst);
                    Array.Clear(v, 0, v.Length);
                    rw.AsSpan().CopyTo(v);
                    nv = Length(v, rw.Length);
                }
            }
            // v is one word: u mod v by words, then binary
            if (v[0] == 0) return FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
            ulong d = v[0], rem = 0;
            for (int i = nu - 1; i >= 0; i--) FullHelper.Div128(rem, u[i], d, out rem);
            return new FullInt(OfWords(d, rem));
        }

        public static ulong OfWords(ulong a, ulong b)
        {
            if (a == 0) return b;
            if (b == 0) return a;
            int k = FullHelper.TrailingZeroCount(a | b);
            a >>= FullHelper.TrailingZeroCount(a);
            do
            {
                b >>= FullHelper.TrailingZeroCount(b);
                if (a > b) { ulong t = a; a = b; b = t; }
                b -= a;
            } while (b != 0);
            return a << k;
        }

        // from this length a pass gathers its cofactors from 128 bits (62-bit cofactors: half the
        // passes over the numbers, dearer steps); below, from 62 bits (31-bit cofactors, steps of
        // one hardware division). x64 .NET 8: 64 words 0.79 / 0.72 of BigInteger's speed, 128 words 0.72 / 0.84
        internal static int DoubleFrom = 96;   // tests set it to run either way

        // One Lehmer pass (u >= v, v of two words or more); false when the top bits give no
        // quotient or the pass would not shrink u (then a division step).
        private static bool LehmerStep(ref ulong[] u, ref int nu, ref ulong[] v, ref int nv, ref ulong[] t1, ref ulong[] t2)
        {
            ulong a, b, c, d;
            if (nu >= DoubleFrom) Cofactors128(u, nu, v, nv, out a, out b, out c, out d);
            else Cofactors62(u, nu, v, nv, out a, out b, out c, out d);
            if (b == 0) return false;
            // (u, v) = ±(a·u - b·v), ±(d·v - c·u)
            // over u's current words (v is zero above its own: written so by the pass before)
            Combine(u, v, nu, a, b, c, d, t1, t2);
            int n1 = Length(t1, nu + 1), n2 = Length(t2, nu + 1);
            if (Compare(t1, n1, t2, n2) < 0)
            {
                Swap(ref t1, ref t2);
                Swap(ref n1, ref n2);
            }
            if (Compare(t1, n1, u, nu) >= 0) return false;   // no progress (top bits far off): divide
            Swap(ref u, ref t1);
            Swap(ref v, ref t2);
            nu = n1;
            nv = n2;
            return true;
        }

        // the cofactors from the top 128 bits (magnitudes: their signs alternate with the steps)
        private static void Cofactors128(ulong[] u, int nu, ulong[] v, int nv, out ulong a, out ulong b, out ulong c, out ulong d)
        {
            int bits = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1]));
            int shift = Math.Max(bits - 128, 0);
            bool exact = shift == 0;   // the top bits are the whole numbers
            Top128(u, nu, shift, out ulong ah, out ulong al);
            Top128(v, nv, shift, out ulong bh, out ulong bl);
            a = 1; b = 0; c = 0; d = 1;
            while (true)
            {
                // a remainder of at least 66 bits: its quotient is (nearly always) the whole numbers' one
                if (exact ? (bh | bl) == 0 : bh < 4) break;
                if (!Divide(ah, al, bh, bl, out ulong q, out ulong rh, out ulong rl) || q >= Limit) break;
                // |c'| = |a| + q·|c|, |d'| = |b| + q·|d|, both below 2^62
                ulong hc = FullHelper.BigMul(q, c, out ulong nc), hd = FullHelper.BigMul(q, d, out ulong nd);
                if ((hc | hd) != 0 || nc >= Limit || nd >= Limit) break;
                nc += a;
                nd += b;
                if (nc >= Limit || nd >= Limit) break;
                a = c; c = nc;
                b = d; d = nd;
                ah = bh; al = bl; bh = rh; bl = rl;
            }
        }

        // the cofactors from the top 62 bits: Knuth's algorithm L, the quotients that the top bits
        // and the whole numbers share
        private static void Cofactors62(ulong[] u, int nu, ulong[] v, int nv, out ulong a, out ulong b, out ulong c, out ulong d)
        {
            int shift = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1])) - 62;
            ulong uh = Bits62(u, nu, shift), vh = Bits62(v, nv, shift);
            long sa = 1, sb = 0, sc = 0, sd = 1;
            while (true)
            {
                long vc = (long)vh + sc, vd = (long)vh + sd;
                if (vc <= 0 || vd <= 0) break;
                long q = ((long)uh + sa) / vc;
                if (q != ((long)uh + sb) / vd) break;
                long t = sa - q * sc; sa = sc; sc = t;
                t = sb - q * sd; sb = sd; sd = t;
                ulong tu = uh - (ulong)q * vh; uh = vh; vh = tu;
            }
            a = (ulong)Math.Abs(sa); b = (ulong)Math.Abs(sb); c = (ulong)Math.Abs(sc); d = (ulong)Math.Abs(sd);
        }

        // bits [shift, shift + 62) of x (zeros above n words)
        private static ulong Bits62(ulong[] x, int n, int shift)
        {
            int w = shift >> 6, b = shift & 63;
            ulong lo = w < n ? x[w] >> b : 0;
            if (b > 2 && w + 1 < n) lo |= x[w + 1] << (64 - b);
            return lo & ((1UL << 62) - 1);
        }

        // r1 = |a·x - b·y|, r2 = |d·y - c·x| over n words and a top word; a, b, c, d < 2^62.
        // One loop for both: x[i], y[i] read once, four products a word.
        private static void Combine(ulong[] x, ulong[] y, int n, ulong a, ulong b, ulong c, ulong d, ulong[] r1, ulong[] r2)
        {
            // each word: a·x - b·y (both below 2^126: the difference fits a signed 128 bits) plus
            // the signed carry of the word below - one carry chain a row
            long k1 = 0, k2 = 0;
            for (int i = 0; i < n; i++)
            {
                ulong xi = x[i], yi = y[i];
                ulong ha = FullHelper.BigMul(xi, a, out ulong la);
                ulong hb = FullHelper.BigMul(yi, b, out ulong lb);
                ulong lo = la - lb;
                ulong hi = ha - hb - (la < lb ? 1UL : 0UL);
                ulong w = lo + (ulong)k1;
                hi += (ulong)(k1 >> 63) + (w < lo ? 1UL : 0UL);
                r1[i] = w;
                k1 = (long)hi;
                ulong hd = FullHelper.BigMul(yi, d, out ulong ld);
                ulong hc = FullHelper.BigMul(xi, c, out ulong lc);
                lo = ld - lc;
                hi = hd - hc - (ld < lc ? 1UL : 0UL);
                w = lo + (ulong)k2;
                hi += (ulong)(k2 >> 63) + (w < lo ? 1UL : 0UL);
                r2[i] = w;
                k2 = (long)hi;
            }
            Finish(r1, n, k1);
            Finish(r2, n, k2);
        }

        // the top word; a negative result (the signs of the step count, or a top quotient off) negated
        private static void Finish(ulong[] r, int n, long top)
        {
            r[n] = (ulong)top;
            if (top < 0)
            {
                ulong carry = 1;
                for (int i = 0; i <= n; i++)
                {
                    ulong w = ~r[i] + carry;
                    carry = carry == 1 && w == 0 ? 1UL : 0UL;
                    r[i] = w;
                }
            }
        }

        private const double Two64 = 18446744073709551616.0;

        // q = floor(a / b), r = a - q·b for 128-bit a >= b > 0; false when q would not fit in a word.
        // The quotient from doubles (53 bits: below 2^50 it is off by at most 1), then one
        // correction, nearly never taken: no branch on the quotient's value to mispredict.
        private static bool Divide(ulong ah, ulong al, ulong bh, ulong bl, out ulong q, out ulong rh, out ulong rl)
        {
            double fq = ((double)ah * Two64 + al) / ((double)bh * Two64 + bl);
            if (fq < 1L << 50)
            {
                q = (ulong)fq;
                ulong ph = FullHelper.BigMul(q, bl, out ulong pl);
                ulong hh = FullHelper.BigMul(q, bh, out ulong hl);
                ph += hl;
                if (hh == 0 && ph >= hl)   // q·b fits in 128 bits
                {
                    rl = al - pl;
                    rh = ah - ph - (al < pl ? 1UL : 0UL);
                    bool over = ah < ph || (ah == ph && al < pl);   // q·b > a: one too many
                    if (!over)
                    {
                        if (!Less(rh, rl, bh, bl)) { Sub(ref rh, ref rl, bh, bl); q++; }   // one too few
                        return true;
                    }
                    // add b back
                    ulong lo = rl + bl;
                    rh = rh + bh + (lo < bl ? 1UL : 0UL);
                    rl = lo;
                    q--;
                    return true;
                }
            }
            return DivideExact(ah, al, bh, bl, out q, out rh, out rl);
        }

        // the long way, for quotients of 2^50 and more (the caller stops at 2^62 anyway)
        private static bool DivideExact(ulong ah, ulong al, ulong bh, ulong bl, out ulong q, out ulong rh, out ulong rl)
        {
            q = 0;
            rh = ah;
            rl = al;
            if (bh == 0)
            {
                if (rh >= bl) return false;   // the quotient takes more than a word
                q = FullHelper.Div128(rh, rl, bl, out rl);
                rh = 0;
                return true;
            }
            // bh > 0: the quotient fits in a word. Estimate it from b's top word, normalized
            // (at most 2 too large), then correct
            int s = FullHelper.LeadingZeroCount(bh);
            ulong bn = s == 0 ? bh : (bh << s) | (bl >> (64 - s));
            ulong a2 = s == 0 ? 0 : rh >> (64 - s);
            ulong a1 = s == 0 ? rh : (rh << s) | (rl >> (64 - s));
            ulong qhat = a2 >= bn ? ulong.MaxValue : FullHelper.Div128(a2, a1, bn, out _);
            while (true)
            {
                ulong p1a = FullHelper.BigMul(qhat, bl, out ulong p0);
                ulong p2 = FullHelper.BigMul(qhat, bh, out ulong p1b);
                ulong p1 = p1a + p1b;
                if (p1 < p1a) p2++;
                if (p2 == 0 && !Less(rh, rl, p1, p0))
                {
                    Sub(ref rh, ref rl, p1, p0);
                    q = qhat;
                    return true;
                }
                qhat--;
            }
        }

        private static bool Less(ulong ah, ulong al, ulong bh, ulong bl) => ah < bh || (ah == bh && al < bl);

        private static void Sub(ref ulong ah, ref ulong al, ulong bh, ulong bl)
        {
            ulong lo = al - bl;
            ah = ah - bh - (al < bl ? 1UL : 0UL);
            al = lo;
        }

        // bits [shift, shift + 128) of x (zeros above n words)
        private static void Top128(ulong[] x, int n, int shift, out ulong hi, out ulong lo)
        {
            int w = shift >> 6, b = shift & 63;
            ulong w0 = w < n ? x[w] : 0, w1 = w + 1 < n ? x[w + 1] : 0, w2 = w + 2 < n ? x[w + 2] : 0;
            if (b == 0)
            {
                lo = w0;
                hi = w1;
            }
            else
            {
                lo = (w0 >> b) | (w1 << (64 - b));
                hi = (w1 >> b) | (w2 << (64 - b));
            }
        }

        private static int Length(ulong[] x, int n)
        {
            while (n > 1 && x[n - 1] == 0) n--;
            return n;
        }

        private static int Compare(ulong[] x, int nx, ulong[] y, int ny)
        {
            if (nx != ny) return nx < ny ? -1 : 1;
            for (int i = nx - 1; i >= 0; i--)
                if (x[i] != y[i]) return x[i] < y[i] ? -1 : 1;
            return 0;
        }

        private static void Swap<T>(ref T a, ref T b)
        {
            T t = a; a = b; b = t;
        }
    }
}
