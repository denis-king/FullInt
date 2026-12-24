using System;

namespace FullNumerics
{
    // The greatest common divisor. One word: binary (shifts and subtractions). Longer: Lehmer's
    // algorithm - the Euclidean quotients are found from the top bits of both numbers, their
    // product is gathered in four cofactors (up to 31 bits; 62 from DoubleFrom words, in two halves:
    // see Cofactors2x), and one pass over the whole numbers applies them (that many bits off each
    // number a pass). Any matrix of determinant ±1 keeps the gcd, so a quotient that the top bits
    // got wrong costs only progress, never the result: the new numbers are taken as absolute
    // values. The numbers are worked in place as little-endian words.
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
        private static int JacobiLinear(ulong[] xw, ulong[] yw, int s)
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

        // ---- the Jacobi symbol along Euclid's remainder sequence ----
        //
        // (u, v) -> (v, u - q·v) from (y, x mod y): the symbol follows from u, v and q mod 8 alone
        // (JacobiTrack.Step in FullInt.HalfGcd.cs has the rule), so the gcd's Lehmer passes carry it -
        // provided every quotient is the whole numbers' one. From JacobiEuclidFrom words; below, the
        // linear steps. The passes in two halves (as Cofactors2x) from JacobiDoubleFrom words.
        internal static int JacobiEuclidFrom = 2;   // tests set them to run every way
        internal static int JacobiDoubleFrom = 3;

        // the rule as a table: index state << 3 | q mod 8, state = D << 6 | U << 3 | V (U, V the
        // residues mod 8; D: which of the two is the odd one the symbol is taken over); the entry the
        // next state, bit 7 set when the sign turns
        private static readonly byte[] JacobiNext = MakeJacobiNext();

        private static byte[] MakeJacobiNext()
        {
            static int Two(int x) => (x & 7) == 3 || (x & 7) == 5 ? -1 : 1;
            var next = new byte[1024];
            for (int st = 0; st < 128; st++)
                for (int q = 0; q < 8; q++)
                {
                    int dd = st >> 6, u = (st >> 3) & 7, v = st & 7, s = 1;
                    int r = (u - q * v) & 7;
                    if (dd == 1) dd = 0;
                    else if ((v & 1) != 0)
                    {
                        if ((u & 3) == 3 && (v & 3) == 3) s = -s;
                    }
                    else
                    {
                        if ((v & 3) == 2)
                        {
                            int f = Two(u) * Two(r);
                            if (((v >> 1) & 3) == 3)
                            {
                                if ((u & 3) == 3) f = -f;
                                if ((r & 3) == 3) f = -f;
                            }
                            s *= f;
                        }
                        dd = 1;
                    }
                    next[st << 3 | q] = (byte)((dd << 6) | (v << 3) | r | (s < 0 ? 0x80 : 0));
                }
            return next;
        }

        // s·(x/y): x >= 0, y odd (little-endian words). From JacobiEuclidFrom words along Euclid's
        // remainder sequence (u, v) = (y, x mod y), the symbol followed by the state: the gcd's passes
        // with sure quotients; once v fits a word, (v/u) or (u/v) by words
        internal static int Jacobi(ulong[] xw, ulong[] yw, int s)
        {
            if (Math.Max(xw.Length, yw.Length) < JacobiEuclidFrom) return JacobiLinear(xw, yw, s);
            int ny = Length(yw, yw.Length), lx = Length(xw, xw.Length);
            int n = ny + 1;
            var u = new ulong[n];
            var v = new ulong[n];
            Array.Copy(yw, u, ny);
            int nu = ny, nv;
            if (Compare(xw, lx, yw, ny) >= 0)
            {
                var r = FullInt.FromWords(xw.AsSpan(0, lx), WordOrder.LeastSignificantFirst) % FullInt.FromWords(yw.AsSpan(0, ny), WordOrder.LeastSignificantFirst);
                var rw = r.ToWords(WordOrder.LeastSignificantFirst);
                rw.AsSpan().CopyTo(v);
                nv = Length(v, rw.Length);
            }
            else
            {
                nv = lx;
                Array.Copy(xw, v, lx);
            }
            if (nv == 1 && v[0] == 0) return nu == 1 && u[0] == 1 ? s : 0;
            var t1 = new ulong[n];
            var t2 = new ulong[n];
            uint state = (uint)((u[0] & 7) << 3 | (v[0] & 7)), flip = s < 0 ? 1u : 0u;   // D = 0: S·(v/u), u odd
            while (nv > 1)
            {
                if (nu - nv < 2 && JacobiEuclidPass(ref u, ref nu, ref v, ref nv, ref t1, ref t2, ref state, ref flip)) continue;
                // a large quotient, or none sure: the exact step
                var q = FullInt.DivRem(FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst),
                    FullInt.FromWords(v.AsSpan(0, nv), WordOrder.LeastSignificantFirst), out var rem);
                uint e = JacobiNext[state << 3 | (uint)(q.IsZero ? 0 : q.ToWords(WordOrder.LeastSignificantFirst)[0] & 7)];
                flip ^= e >> 7;
                state = e & 0x7F;
                Swap(ref u, ref v);
                nu = nv;
                var rw = rem.ToWords(WordOrder.LeastSignificantFirst);
                Array.Clear(v, 0, v.Length);
                rw.AsSpan().CopyTo(v);
                nv = Length(v, rw.Length);
            }
            int sg = flip != 0 ? -1 : 1;
            ulong w = v[0], rest = 0;
            if (w == 0) return nu == 1 && u[0] == 1 ? sg : 0;
            if ((state >> 6) == 0)
            {
                // D = 0: S·(v/u), u odd: v = 2^k·w', (2/u)^k, then the reciprocity law
                int k = FullHelper.TrailingZeroCount(w);
                w >>= k;
                if ((k & 1) != 0 && ((u[0] & 7) == 3 || (u[0] & 7) == 5)) sg = -sg;
                if ((w & 3) == 3 && (u[0] & 3) == 3) sg = -sg;
                if (w == 1) return sg;
            }
            // S·(u/w), w odd: u mod w by words
            for (int i = nu - 1; i >= 0; i--) FullHelper.Div128(rest, u[i], w, out rest);
            return sg * Primes.JacobiWords(rest, w);
        }

        // Euclid's steps on 62-bit tops whose error stays below the bound ex = |a| + |b| for
        // x = a·X + b·Y over the values X, Y they started from (likewise y; inflate: the tops carry an
        // error of their own, below 1/16 of their last bit - the second half of a pass - and the bound
        // is widened to e + e/8 + 1 > e·17/16): a step only when its quotient is sure for every value
        // in the intervals, so it is the whole numbers' one. The state and the sign follow each step.
        // The steps taken.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int SureSteps(long xh, long yh, bool inflate, out long ra, out long rb, out long rc, out long rd, ref uint rstate, ref uint rflip)
        {
            long a = 1, b = 0, c = 0, d = 1;
            uint state = rstate, flip = rflip;
            int steps = 0;
            var next = JacobiNext;
            while (true)
            {
                long ey = Math.Abs(c) + Math.Abs(d);
                if (inflate) ey += (ey >> 3) + 1;
                long ylo = yh - ey;
                if (ylo < 1) break;
                long ex = Math.Abs(a) + Math.Abs(b);
                if (inflate) ex += (ex >> 3) + 1;
                long xlo = xh - ex;
                if (xlo < ylo) break;   // (also a quotient that might be 0)
                long q = (xh + ex) / ylo;
                if (q != xlo / (yh + ey)) break;
                // |a| + q·|c| and |b| + q·|d| stay below 2^62
                long m = Math.Max(Math.Abs(c), Math.Abs(d));
                if (((ulong)q | (ulong)m) >= 1UL << 30 && q > (Limit >> 1) / Math.Max(m, 1)) break;
                long t = a - q * c; a = c; c = t;
                t = b - q * d; b = d; d = t;
                t = xh - q * yh; xh = yh; yh = t;
                uint e = next[state << 3 | (uint)(q & 7)];
                flip ^= e >> 7;
                state = e & 0x7F;
                steps++;
            }
            ra = a; rb = b; rc = c; rd = d;
            rstate = state;
            rflip = flip;
            return steps;
        }

        // p·q + r·s exactly; false unless its magnitude is below Limit
        private static bool MulAdd64(long p, long q, long r, long s, out long e)
        {
            ulong h1 = FullHelper.BigMul(Magnitude(p), Magnitude(q), out ulong l1);
            ulong h2 = FullHelper.BigMul(Magnitude(r), Magnitude(s), out ulong l2);
            if ((p < 0) != (q < 0)) { h1 = ~h1 + (l1 == 0 ? 1UL : 0UL); l1 = 0 - l1; }
            if ((r < 0) != (s < 0)) { h2 = ~h2 + (l2 == 0 ? 1UL : 0UL); l2 = 0 - l2; }
            ulong lo = l1 + l2, hi = h1 + h2 + (lo < l1 ? 1UL : 0UL);
            e = (long)lo;
            return hi == (e < 0 ? ulong.MaxValue : 0) && e < Limit && e > -Limit;
        }

        // One pass of sure Euclid steps over u >= v (v of two words or more, u at most a word
        // longer), the state followed; in two halves from JacobiDoubleFrom words, as Cofactors2x - the
        // second on the result's top bits with their own error under 1/16 of the last bit, the bound
        // widened for it. false when no step is sure (then the exact step).
        private static bool JacobiEuclidPass(ref ulong[] u, ref int nu, ref ulong[] v, ref int nv, ref ulong[] t1, ref ulong[] t2, ref uint state, ref uint flip)
        {
            int bits = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1]));
            uint st = state, fl = flip;
            if (SureSteps((long)Bits62(u, nu, bits - 62), (long)Bits62(v, nv, bits - 62), false, out long a, out long b, out long c, out long d, ref st, ref fl) == 0)
                return false;
            if (nu >= JacobiDoubleFrom && bits > 128)
            {
                Top128(u, nu, bits - 128, out ulong uh, out ulong ul);
                Top128(v, nv, bits - 128, out ulong vh, out ulong vl);
                Row128(a, b, uh, ul, vh, vl, out ulong ph, out ulong pl);
                Row128(c, d, uh, ul, vh, vl, out ulong qh, out ulong ql);
                // the error of (ph:pl) is below |a| + |b| of its last bit (likewise q): under 1/16 of
                // the last bit of its top 62 when 4 bits more lie below them
                ulong e = Math.Max(Magnitude(a) + Magnitude(b), Magnitude(c) + Magnitude(d));
                int s2 = (ph != 0 ? 128 - FullHelper.LeadingZeroCount(ph) : 64 - FullHelper.LeadingZeroCount(pl)) - 62;
                if ((long)ph >= 0 && (long)qh >= 0 && s2 >= (64 - FullHelper.LeadingZeroCount(e)) + 4)
                {
                    long x2 = (long)(s2 >= 64 ? ph >> (s2 - 64) : (ph << (64 - s2)) | (pl >> s2));
                    long y2 = (long)(s2 >= 64 ? qh >> (s2 - 64) : (qh << (64 - s2)) | (ql >> s2));
                    uint st2 = st, fl2 = fl;
                    if (SureSteps(x2, y2, true, out long a2, out long b2, out long c2, out long d2, ref st2, ref fl2) > 0
                        && MulAdd64(a2, a, b2, c, out long na) && MulAdd64(a2, b, b2, d, out long nb)
                        && MulAdd64(c2, a, d2, c, out long nc) && MulAdd64(c2, b, d2, d, out long nd))
                    {
                        a = na; b = nb; c = nc; d = nd;
                        st = st2;
                        fl = fl2;
                    }
                }
            }
            // Euclidean steps: the entries alternate in sign, u' = |a|·u - |b|·v and v' = |d|·v - |c|·u
            // in magnitude, both exact remainders (u' > v' >= 0)
            Combine(u, v, nu, Magnitude(a), Magnitude(b), Magnitude(c), Magnitude(d), t1, t2);
            Swap(ref u, ref t1);
            Swap(ref v, ref t2);
            int len = nu + 1;
            nu = Length(u, len);
            nv = Length(v, len);
            state = st;
            flip = fl;
            return true;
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

        // from this length a pass gathers 62-bit cofactors in two halves (half the passes over the
        // numbers); below, 31-bit ones from the top 62 bits
        internal static int DoubleFrom = 3;   // tests set it to run either way

        // One Lehmer pass (u >= v, v of two words or more); false when the top bits give no
        // quotient or the pass would not shrink u (then a division step).
        private static bool LehmerStep(ref ulong[] u, ref int nu, ref ulong[] v, ref int nv, ref ulong[] t1, ref ulong[] t2)
        {
            ulong a, b, c, d;
            if (nu >= DoubleFrom && nu >= 3) Cofactors2x(u, nu, v, nv, out a, out b, out c, out d);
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

        // r = a·x + b·y, or a·x - b·y (sub; negated when negative - the return), over n words of x
        // and y (zero above their lengths) and a top word r[n]; a, b < 2^62
        private static bool RowW(ulong[] x, ulong[] y, int n, ulong a, ulong b, bool sub, ulong[] r)
        {
            ulong ka = 0, kb = 0, c = 0;
            for (int i = 0; i < n; i++)
            {
                ulong ha = FullHelper.BigMul(x[i], a, out ulong la);
                ulong s = la + ka; ka = ha + (s < la ? 1UL : 0UL);
                ulong hb = FullHelper.BigMul(y[i], b, out ulong lb);
                ulong t = lb + kb; kb = hb + (t < lb ? 1UL : 0UL);
                if (sub)
                {
                    ulong w = s - t, nb = s < t ? 1UL : 0UL;
                    r[i] = w - c; c = nb | (w < c ? 1UL : 0UL);
                }
                else
                {
                    ulong w = s + t, nc = w < s ? 1UL : 0UL;
                    r[i] = w + c; c = nc | (r[i] < w ? 1UL : 0UL);
                }
            }
            r[n] = sub ? ka - kb - c : ka + kb + c;
            return sub && Finish(r, n);
        }

        // a signed cofactor on words: the magnitude low word first (zero above n), the sign
        private sealed class Cof
        {
            public ulong[] W;
            public int N = 1, Ext;
            public bool Neg;

            public Cof(FullInt v, int size)
            {
                W = new ulong[size];
                var m = FullInt.Abs(v).ToWords(WordOrder.LeastSignificantFirst);
                m.AsSpan().CopyTo(W);
                N = Length(W, m.Length);
                Ext = m.Length;
                Neg = v.IsNegative;
            }

            public FullInt Value()
            {
                var m = FullInt.FromWords(W.AsSpan(0, N), WordOrder.LeastSignificantFirst);
                return Neg ? -m : m;
            }

            // this = s·(p·x - q·y) for signed x, y (s = -1 when flip): opposite signs add the magnitudes
            public void Row(Cof x, Cof y, ulong p, ulong q, bool flip)
            {
                int n = Math.Max(x.N, y.N);
                if (Ext > n + 1) Array.Clear(W, n + 1, Ext - n - 1);
                bool turned = RowW(x.W, y.W, n, p, q, x.Neg == y.Neg, W);
                Ext = n + 1;
                N = Length(W, n + 1);
                Neg = (x.Neg != turned) != flip && !(N == 1 && W[0] == 0);
            }
        }

        // The extended gcd below the half gcd: the gcd's Lehmer passes (62-bit cofactors, two halves
        // from DoubleFrom words), each applied to the cofactors as well - xu·A ≡ u, xv·A ≡ v (mod B)
        // hold through any unimodular step, so a pass need not be an exact Euclidean one (as the half
        // gcd's leaf must): u' = ±(a·u - b·v) gives xu' = ±(a·xu - b·xv), the same sign - on words, a
        // pass over both cofactors (the signs usually opposite: the magnitudes add). A large quotient:
        // one division. v of one word: one division by it, then Euclid on words, its cofactors
        // combined into x. u >= v > 0; returns g, x its cofactor.
        internal static FullInt ExtendedLehmer(FullInt U, FullInt V, FullInt xu0, FullInt xv0, out FullInt x)
        {
            var u = U.ToWords(WordOrder.LeastSignificantFirst);
            var v = V.ToWords(WordOrder.LeastSignificantFirst);
            int nu = Length(u, u.Length), nv = Length(v, v.Length);
            int n = Math.Max(u.Length, v.Length) + 1;
            Array.Resize(ref u, n);
            Array.Resize(ref v, n);
            var t1 = new ulong[n];
            var t2 = new ulong[n];
            // the cofactors grow to at most |B| / g: their words now plus u's
            int m = Math.Max(xu0.GetWordCount(), xv0.GetWordCount()) + nu + 3;
            Cof xu = new Cof(xu0, m), xv = new Cof(xv0, m), c1 = new Cof(new FullInt(0), m), c2 = new Cof(new FullInt(0), m);
            while (nv > 1)
            {
                bool stepped = false;
                if (nu - nv < 2)
                {
                    ulong a, b, c, d;
                    if (nu >= DoubleFrom && nu >= 3) Cofactors2x(u, nu, v, nv, out a, out b, out c, out d);
                    else Cofactors62(u, nu, v, nv, out a, out b, out c, out d);
                    if (b != 0)
                    {
                        int neg = Combine(u, v, nu, a, b, c, d, t1, t2);
                        int n1 = Length(t1, nu + 1), n2 = Length(t2, nu + 1);
                        bool swap = Compare(t1, n1, t2, n2) < 0;
                        if (swap ? Compare(t2, n2, u, nu) < 0 : Compare(t1, n1, u, nu) < 0)   // progress
                        {
                            c1.Row(xu, xv, a, b, (neg & 1) != 0);   // ±(a·xu - b·xv)
                            c2.Row(xv, xu, d, c, (neg & 2) != 0);   // ±(d·xv - c·xu)
                            if (swap)
                            {
                                Swap(ref t1, ref t2);
                                Swap(ref n1, ref n2);
                                (c1, c2) = (c2, c1);
                            }
                            Swap(ref u, ref t1);
                            Swap(ref v, ref t2);
                            nu = n1;
                            nv = n2;
                            (xu, c1) = (c1, xu);
                            (xv, c2) = (c2, xv);
                            stepped = true;
                        }
                    }
                }
                if (!stepped)   // a large quotient: (u, v) = (v, u mod v), xu - q·xv
                {
                    var qq = FullInt.DivRem(FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst),
                        FullInt.FromWords(v.AsSpan(0, nv), WordOrder.LeastSignificantFirst), out var rr);
                    var nx = xu.Value() - qq * xv.Value();
                    Swap(ref u, ref v);
                    nu = nv;
                    (xu, xv) = (xv, new Cof(nx, m));
                    if (rr.IsZero)
                    {
                        x = xu.Value();
                        return FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
                    }
                    var rw = rr.ToWords(WordOrder.LeastSignificantFirst);
                    Array.Clear(v, 0, v.Length);
                    rw.AsSpan().CopyTo(v);
                    nv = Length(v, rw.Length);
                }
            }
            FullInt fxu = xu.Value(), fxv = xv.Value(), x1;
            if (v[0] == 0)
            {
                x = fxu;
                return FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
            }
            // v one word: r = u mod v, xr = xu - (u / v)·xv; then Euclid on the words (v, r)
            ulong dv = v[0], rem;
            if (nu > 1 || u[0] >= dv)
            {
                var q = new FullInt();
                rem = FullInt.DivRem(q, FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst), dv);
                x1 = fxu - q * fxv;   // the cofactor of rem
            }
            else
            {
                rem = u[0];   // u < v: one word too (no division)
                x1 = fxu;
            }
            // (dv, rem) with cofactors (xv, x1): Euclid's rows r_k = s_k·dv + t_k·rem; the signs
            // alternate (s_k: + for even k, t_k: + for odd k), so the magnitudes add:
            // |row_(k+1)| = |row_(k-1)| + q·|row_k|, below 2^64. g = r_K: x = s_K·xv + t_K·x1.
            ulong r0 = dv, r1w = rem, ms0 = 1, ms1 = 0, mt0 = 0, mt1 = 1;
            int k = 0;
            while (r1w != 0)
            {
                ulong qd = r0 / r1w, r2 = r0 - qd * r1w;
                ulong ms2 = ms0 + qd * ms1, mt2 = mt0 + qd * mt1;
                r0 = r1w; r1w = r2;
                ms0 = ms1; ms1 = ms2;
                mt0 = mt1; mt1 = mt2;
                k++;
            }
            var p = fxv * ms0;
            if ((k & 1) != 0) p = -p;
            var pq = x1 * mt0;
            if ((k & 1) == 0) pq = -pq;
            x = p + pq;
            return new FullInt(r0);
        }

        // Knuth's algorithm L on two 62-bit values: the quotients that every pair in [uh, uh + 1) x
        // [vh, vh + 1) shares, the cofactors signed (up to about 31 bits)
        private static void KnuthL(ulong uh, ulong vh, out long sa, out long sb, out long sc, out long sd)
        {
            sa = 1; sb = 0; sc = 0; sd = 1;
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
        }

        private static ulong Magnitude(long x) => x < 0 ? 0 - (ulong)x : (ulong)x;

        // the cofactors from the top 62 bits (magnitudes: their signs alternate with the steps)
        private static void Cofactors62(ulong[] u, int nu, ulong[] v, int nv, out ulong a, out ulong b, out ulong c, out ulong d)
        {
            int shift = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1])) - 62;
            KnuthL(Bits62(u, nu, shift), Bits62(v, nv, shift), out long sa, out long sb, out long sc, out long sd);
            a = Magnitude(sa); b = Magnitude(sb); c = Magnitude(sc); d = Magnitude(sd);
        }

        // s·X + t·Y mod 2^128, X and Y of 128 bits (h:l)
        private static void Row128(long s, long t, ulong xh, ulong xl, ulong yh, ulong yl, out ulong rh, out ulong rl)
        {
            ulong ph = FullHelper.BigMul(Magnitude(s), xl, out ulong pl) + Magnitude(s) * xh;
            ulong qh = FullHelper.BigMul(Magnitude(t), yl, out ulong ql) + Magnitude(t) * yh;
            if (s < 0) { ph = ~ph + (pl == 0 ? 1UL : 0UL); pl = 0 - pl; }
            if (t < 0) { qh = ~qh + (ql == 0 ? 1UL : 0UL); ql = 0 - ql; }
            rl = pl + ql;
            rh = ph + qh + (rl < pl ? 1UL : 0UL);
        }

        // 62-bit cofactors at the price of 31-bit ones: algorithm L on the top 62 of the top 128
        // bits, its matrix applied to those 128 bits (exact but for the cut-off low parts: an error
        // below 2^31 of the 128-bit unit, while the values keep about 97 bits), then algorithm L
        // again on the top 62 bits of the results - taken only when they have 35 bits or more below
        // them, so the error stays under their last bit - and the two matrices multiplied (Euclidean
        // steps both: the signs of the entries alternate, their magnitudes add). Hardly ever a
        // quotient of the second half is off (the error moves the bounds of algorithm L by a
        // fraction of the last bit); that costs progress only, as any wrong step here. u of more
        // than 128 bits.
        private static void Cofactors2x(ulong[] u, int nu, ulong[] v, int nv, out ulong a, out ulong b, out ulong c, out ulong d)
        {
            int shift = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1])) - 128;
            Top128(u, nu, shift, out ulong uh, out ulong ul);
            Top128(v, nv, shift, out ulong vh, out ulong vl);
            KnuthL(uh >> 2, vh >> 2, out long sa, out long sb, out long sc, out long sd);
            a = Magnitude(sa); b = Magnitude(sb); c = Magnitude(sc); d = Magnitude(sd);
            if (sb == 0) return;
            Row128(sa, sb, uh, ul, vh, vl, out ulong ph, out ulong pl);
            Row128(sc, sd, uh, ul, vh, vl, out ulong qh, out ulong ql);
            if (ph == 0 || (long)ph < 0 || (long)qh < 0) return;   // (not seen: the first half alone)
            int s2 = (128 - FullHelper.LeadingZeroCount(ph)) - 62;
            if (s2 < 35) return;
            ulong u2 = s2 >= 64 ? ph >> (s2 - 64) : (ph << (64 - s2)) | (pl >> s2);
            ulong v2 = s2 >= 64 ? qh >> (s2 - 64) : (qh << (64 - s2)) | (ql >> s2);
            KnuthL(u2, v2, out long ta, out long tb, out long tc, out long td);
            if (tb == 0) return;
            if (!Entry(ta, sa, tb, sc, out ulong na) || !Entry(ta, sb, tb, sd, out ulong nb)
                || !Entry(tc, sa, td, sc, out ulong nc) || !Entry(tc, sb, td, sd, out ulong nd))
                return;   // (not seen: the first half alone)
            a = na; b = nb; c = nc; d = nd;
        }

        // |p·q| + |r·s|, false unless below Limit
        private static bool Entry(long p, long q, long r, long s, out ulong e)
        {
            ulong h1 = FullHelper.BigMul(Magnitude(p), Magnitude(q), out ulong l1);
            ulong h2 = FullHelper.BigMul(Magnitude(r), Magnitude(s), out ulong l2);
            e = l1 + l2;
            return (h1 | h2) == 0 && e >= l1 && e < Limit;
        }

        // bits [shift, shift + 62) of x (zeros above n words)
        private static ulong Bits62(ulong[] x, int n, int shift)
        {
            int w = shift >> 6, b = shift & 63;
            ulong lo = w < n ? x[w] >> b : 0;
            if (b > 2 && w + 1 < n) lo |= x[w + 1] << (64 - b);
            return lo & ((1UL << 62) - 1);
        }

        // r1 = |a·x - b·y|, r2 = |d·y - c·x| over n words and a top word; a, b, c, d < 2^62. One
        // loop for both, unsigned: each product's low word plus the carry word of the one below (a
        // carry chain a product), the two rows' sums subtracted with a borrow chain; a negative
        // result (the signs of the step count, or a top quotient off) negated at the end
        private static int Combine(ulong[] x, ulong[] y, int n, ulong a, ulong b, ulong c, ulong d, ulong[] r1, ulong[] r2)
        {
            ulong ka = 0, kb = 0, kc = 0, kd = 0, b1 = 0, b2 = 0;
            for (int i = 0; i < n; i++)
            {
                ulong xi = x[i], yi = y[i];
                ulong ha = FullHelper.BigMul(xi, a, out ulong la);
                ulong s = la + ka; ka = ha + (s < la ? 1UL : 0UL);
                ulong hb = FullHelper.BigMul(yi, b, out ulong lb);
                ulong t = lb + kb; kb = hb + (t < lb ? 1UL : 0UL);
                ulong w = s - t, nb = s < t ? 1UL : 0UL;
                r1[i] = w - b1; b1 = nb | (w < b1 ? 1UL : 0UL);
                ulong hd = FullHelper.BigMul(yi, d, out ulong ld);
                s = ld + kd; kd = hd + (s < ld ? 1UL : 0UL);
                ulong hc = FullHelper.BigMul(xi, c, out ulong lc);
                t = lc + kc; kc = hc + (t < lc ? 1UL : 0UL);
                w = s - t; nb = s < t ? 1UL : 0UL;
                r2[i] = w - b2; b2 = nb | (w < b2 ? 1UL : 0UL);
            }
            r1[n] = ka - kb - b1;
            r2[n] = kd - kc - b2;
            return (Finish(r1, n) ? 1 : 0) | (Finish(r2, n) ? 2 : 0);   // which were negated
        }

        // a negative result (two's complement over n + 1 words) negated; whether it was
        private static bool Finish(ulong[] r, int n)
        {
            if ((long)r[n] >= 0) return false;
            ulong carry = 1;
            for (int i = 0; i <= n; i++)
            {
                ulong w = ~r[i] + carry;
                carry = carry == 1 && w == 0 ? 1UL : 0UL;
                r[i] = w;
            }
            return true;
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
