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
    internal static partial class Gcd
    {
        private const long Limit = 1L << 62;   // the cofactors stay below it

        public static FullInt Of(FullInt left, FullInt right)
        {
            if (left.IsZero) return FullInt.Abs(right);
            if (right.IsZero) return FullInt.Abs(left);
            if (left.GetBitLength() > 64L * HalfFrom && right.GetBitLength() > 64L * HalfFrom)
            {
                // long: the half gcd brings them down, Lehmer's passes finish
                var x = FullInt.Abs(left);
                var y = FullInt.Abs(right);
                if (x < y) (x, y) = (y, x);
                HalfDown(ref x, ref y);
                if (y.IsZero) return x;
                left = x;
                right = y;
            }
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

        // ---- the Jacobi symbol, Lehmer's way ----
        //
        // s·(x/y) for y odd, x >= 0, by steps that are all linear in (x, y), so that they gather
        // into cofactors as the gcd's do:
        //   x >= y               x = x mod y
        //   x < y, x odd         the reciprocity law: (x/y) = ±(y/x) (- when both are 3 mod 4), swap
        //   x < y, x ≡ 0 mod 4   y = y mod x       ((x/y) has period x in y, and y stays odd)
        //   x < y, x ≡ 2 mod 4   y = y mod 4x      (period 4x), then once y < 4x:
        //                        x = y - x, odd   ((x/y) = (-1/y)·((y - x)/y): - when y ≡ 3 mod 4)
        // Each sign comes from the low bits, each quotient and comparison from the top ones: the
        // steps are taken from the top 62 bits - each kept only when the interval of the true value
        // (the top bits ± the cofactors' error) gives one answer - and applied to the whole numbers
        // by one pass (Combine), the low words followed exactly through the steps.
        internal static int Jacobi(ulong[] xw, ulong[] yw, int s)
        {
            int n = Math.Max(xw.Length, yw.Length) + 1;
            var x = new ulong[n];
            var y = new ulong[n];
            xw.AsSpan().CopyTo(x);
            yw.AsSpan().CopyTo(y);
            int nx = Length(x, xw.Length), ny = Length(y, yw.Length);
            var t1 = new ulong[n];
            var t2 = new ulong[n];
            while (ny > 1)
            {
                if (nx == 1 && x[0] == 0) return 0;   // y > 1
                if (JacobiPass(ref x, ref nx, ref y, ref ny, ref t1, ref t2, ref s)) continue;
                // the exact step: a large quotient, or the top bits too short to tell
                var xi = FullInt.FromWords(x.AsSpan(0, nx), WordOrder.LeastSignificantFirst);
                var yi = FullInt.FromWords(y.AsSpan(0, ny), WordOrder.LeastSignificantFirst);
                if (xi >= yi) xi %= yi;
                else if ((x[0] & 1) != 0)
                {
                    if ((x[0] & 3) == 3 && (y[0] & 3) == 3) s = -s;
                    var t = xi; xi = yi; yi = t;
                }
                else if ((x[0] & 3) == 0) yi %= xi;
                else if (yi > xi << 2) yi %= xi << 2;
                else
                {
                    xi = yi - xi;
                    if ((y[0] & 3) == 3) s = -s;
                }
                Load(x, xi, out nx);
                Load(y, yi, out ny);
            }
            if (nx == 1 && x[0] == 0) return y[0] == 1 ? s : 0;
            ulong d = y[0], rem = 0;   // x mod y by words
            for (int i = nx - 1; i >= 0; i--) FullHelper.Div128(rem, x[i], d, out rem);
            return s * Primes.JacobiWords(rem, d);
        }

        // c - q·a and d - q·b stay below 2^61 (|a|, |b|, |c|, |d| < 2^60): q·max(|a|, |b|) < 2^60
        private static bool Fits(long q, long a, long b)
        {
            long m = Math.Max(Math.Abs(a), Math.Abs(b));
            return ((ulong)q | (ulong)m) < 1UL << 30 || q <= (Limit >> 2) / Math.Max(m, 1);
        }

        private static void Load(ulong[] w, FullInt v, out int n)
        {
            var vw = v.ToWords(WordOrder.LeastSignificantFirst);
            Array.Clear(w, 0, w.Length);
            vw.AsSpan().CopyTo(w);
            n = Length(w, vw.Length);
        }

        // One pass of the steps from the top 62 bits; false when not one step could be told (then
        // the exact step). y odd, of two words or more.
        private static bool JacobiPass(ref ulong[] x, ref int nx, ref ulong[] y, ref int ny, ref ulong[] t1, ref ulong[] t2, ref int s)
        {
            int n = Math.Max(nx, ny);
            ulong[] top = nx > ny || (nx == ny && x[nx - 1] > y[ny - 1]) ? x : y;
            int shift = (n - 1) * 64 + (64 - FullHelper.LeadingZeroCount(top[n - 1])) - 62;
            // the top bits: x / 2^shift = xh + an error below ex = |ax| + |bx| (likewise y), with
            // x = ax·X + bx·Y, y = ay·X + by·Y over the numbers at the pass's start
            long xh = (long)Bits62(x, nx, shift), yh = (long)Bits62(y, ny, shift);
            if (xh < 1L << 31 || yh < 1L << 31) return false;   // lengths far apart: the exact step divides at once
            const long Cap = Limit >> 2;
            long ax = 1, bx = 0, ay = 0, by = 1;
            ulong lx = x[0], ly = y[0];
            int sign = s, steps = 0;
            while (true)
            {
                long ex = Math.Abs(ax) + Math.Abs(bx), ey = Math.Abs(ay) + Math.Abs(by);
                long xlo = xh - ex, ylo = yh - ey;
                if (xlo < 1 || ylo < 1) break;
                if (xh + ex < ylo)   // x < y for sure
                {
                    if ((lx & 1) != 0)   // reciprocity and swap
                    {
                        if ((lx & 3) == 3 && (ly & 3) == 3) sign = -sign;
                        long t = ax; ax = ay; ay = t;
                        t = bx; bx = by; by = t;
                        t = xh; xh = yh; yh = t;
                        ulong u = lx; lx = ly; ly = u;
                    }
                    else
                    {
                        long m = (lx & 3) == 0 ? 1 : 4;   // y mod x, or mod 4x
                        long q = (yh + ey) / xlo / m;     // floor(floor(a / b) / m) = floor(a / bm), and 4x might not fit
                        if (q != (yh - ey) / (xh + ex) / m) break;
                        if (q >= 1)
                        {
                            long mq = m * q;
                            if (!Fits(mq, ax, bx)) break;
                            ay -= mq * ax; by -= mq * bx; yh -= mq * xh; ly -= (ulong)mq * lx;
                        }
                        else   // x ≡ 2 mod 4, x < y < 4x: x = y - x
                        {
                            ax = ay - ax; bx = by - bx; xh = yh - xh; lx = ly - lx;
                            if ((ly & 3) == 3) sign = -sign;
                        }
                    }
                }
                else   // x = x mod y, when the quotient is sure
                {
                    if (xlo < yh + ey) break;
                    long q = (xh + ex) / ylo;
                    if (q != xlo / (yh + ey) || !Fits(q, ay, by)) break;
                    ax -= q * ay; bx -= q * by; xh -= q * yh; lx -= (ulong)q * ly;
                }
                if (Math.Abs(ax) >= Cap || Math.Abs(bx) >= Cap || Math.Abs(ay) >= Cap || Math.Abs(by) >= Cap)
                    return false;   // never at 62 bits (the error stops a pass first): kept for safety
                steps++;
            }
            if (steps == 0) return false;
            // x' = |ax|·X - |bx|·Y in magnitude, y' = |by|·Y - |ay|·X: every value stays at most
            // max(X, Y), so no row has two positive cofactors (but (1, 0) and (0, 1)) nor two negative
            Combine(x, y, n, (ulong)Math.Abs(ax), (ulong)Math.Abs(bx), (ulong)Math.Abs(ay), (ulong)Math.Abs(by), t1, t2);
            Swap(ref x, ref t1);
            Swap(ref y, ref t2);
            nx = Length(x, n + 1);
            ny = Length(y, n + 1);
            System.Diagnostics.Debug.Assert(x[0] == lx && y[0] == ly);
            s = sign;
            return true;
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
