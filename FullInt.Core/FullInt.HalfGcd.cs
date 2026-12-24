using System;

namespace FullNumerics
{
    // The half gcd: for long numbers the Euclidean steps are found from the top half of the bits,
    // recursively, and applied to the whole numbers by matrix products (Schönhage's idea, as in
    // Brent and Zimmermann's Modern Computer Arithmetic, 1.6.3): the gcd and the extended gcd in
    // O(M(n) log n) instead of the n² of Lehmer's passes.
    //
    // Reduce(a, b), a >= b >= 0 of n bits, returns a matrix M of determinant ±1 with
    // (a', b') = M·(a, b), a' >= b' >= 0 and b' of about n/2 bits:
    //   1. the top n - n/2 bits of both, reduced recursively to about half: their matrix applied
    //      to the whole numbers leaves about 3n/4 bits;
    //   2. one division step;
    //   3. the top part of the rest, sized so that its reduction leaves about n/2, recursively.
    // Below LeafBits Lehmer's passes (Knuth's algorithm L on the top 62 bits) with the matrix kept.
    // The steps from a top part can go wrong near its end (where the remainders come down to the
    // cofactors' size); the stop keeps a margin of a word, and any matrix of determinant ±1 still
    // keeps the gcd and the cofactors' relation: the values are made non-negative and ordered again
    // after every product (rows negated or swapped with them), so a wrong step costs progress only.
    internal static partial class Gcd
    {
        internal static int HalfFrom = 384;         // words: the gcd goes through the half gcd from here (tests move it)
        internal static int ExtendedHalfFrom = 192; // the extended gcd likewise (below, the Lehmer passes with the cofactors carried are faster)
        internal static int LeafBits = 64 * 64;  // the recursion's base: Lehmer's passes with the matrix

        private const int Margin = 64;          // bits kept above half by every reduction

        // (a', b') = (M00·a + M01·b, M10·a + M11·b)
        internal sealed class Matrix
        {
            internal FullInt M00, M01, M10, M11;

            internal static Matrix Identity() => new Matrix { M00 = new FullInt(1), M01 = new FullInt(0), M10 = new FullInt(0), M11 = new FullInt(1) };

            // this = s·this
            internal void LeftMultiply(Matrix s)
            {
                var n00 = s.M00 * M00 + s.M01 * M10;
                var n01 = s.M00 * M01 + s.M01 * M11;
                var n10 = s.M10 * M00 + s.M11 * M10;
                var n11 = s.M10 * M01 + s.M11 * M11;
                M00 = n00; M01 = n01; M10 = n10; M11 = n11;
            }

            internal void Apply(ref FullInt a, ref FullInt b)
            {
                var na = M00 * a + M01 * b;
                var nb = M10 * a + M11 * b;
                a = na; b = nb;
            }

            // (a, b) = M·(a, b) when the top parts (a >> k, b >> k) were reduced to (topA, topB) by
            // M already: M·(a1·2^k + a0, b1·2^k + b0) = (topA, topB)·2^k + M·(a0, b0), the
            // products on the low k bits only
            internal void ApplyLow(ref FullInt a, ref FullInt b, FullInt topA, FullInt topB, long k)
            {
                var a0 = LowBits(a, k);
                var b0 = LowBits(b, k);
                var na = (topA << (int)k) + M00 * a0 + M01 * b0;
                var nb = (topB << (int)k) + M10 * a0 + M11 * b0;
                a = na; b = nb;
            }

            private static FullInt LowBits(FullInt x, long k)   // x mod 2^k, x >= 0
            {
                if (x.GetBitLength() <= k) return x;
                var w = x.ToWords(WordOrder.LeastSignificantFirst);
                int n = (int)((k + 63) / 64);
                Array.Resize(ref w, n);
                if (k % 64 != 0) w[n - 1] &= (1UL << (int)(k % 64)) - 1;
                return FullInt.FromWords(w, WordOrder.LeastSignificantFirst);
            }

            // the values made non-negative and ordered (a >= b), the rows following them
            internal bool Normalize(ref FullInt a, ref FullInt b)
            {
                bool changed = false;
                if (a.IsNegative) { a = -a; M00 = -M00; M01 = -M01; changed = true; }
                if (b.IsNegative) { b = -b; M10 = -M10; M11 = -M11; changed = true; }
                if (a < b)
                {
                    (a, b) = (b, a);
                    (M00, M10) = (M10, M00);
                    (M01, M11) = (M11, M01);
                    changed = true;
                }
                return changed;
            }

            // one Euclidean step: (a, b) = (b, a - q·b)
            internal void Step(FullInt q)
            {
                var n10 = M00 - q * M10;
                var n11 = M01 - q * M11;
                M00 = M10; M01 = M11;
                M10 = n10; M11 = n11;
            }
        }

        // the reduction above; a >= b >= 0
        // (matrix false: the caller drops the matrix - its last product spared, the matrix returned
        // incomplete)
        internal static Matrix Reduce(ref FullInt a, ref FullInt b, JacobiTrack? track = null, bool matrix = true)
        {
            long n = a.GetBitLength(), half = n / 2;
            if (b.GetBitLength() <= half + Margin) return Matrix.Identity();
            if (n < LeafBits) return Leaf(ref a, ref b, half + Margin, 3, track);
            // 1. the top half
            var a1 = a >> (int)half;
            var b1 = b >> (int)half;
            var m = Reduce(ref a1, ref b1, track);
            m.ApplyLow(ref a, ref b, a1, b1, half);
            if (m.Normalize(ref a, ref b) && track != null) track.Broken = true;   // a step of the top part was off
            if (b.GetBitLength() <= half + Margin) return m;
            // 2. one division step
            var q = FullInt.DivRem(a, b, out var r);
            a = b; b = r;
            m.Step(q);
            track?.Step(Low3(q));
            if (b.GetBitLength() <= half + Margin) return m;
            // 3. the top part that reduces to about half: k + (n2 - k) / 2 = half
            long n2 = a.GetBitLength(), k = Math.Max(2 * half - n2, 0);
            var a2 = a >> (int)k;
            var b2 = b >> (int)k;
            var s = Reduce(ref a2, ref b2, track);
            if (k > 0) s.ApplyLow(ref a, ref b, a2, b2, k);
            else { a = a2; b = b2; }
            if (s.Normalize(ref a, ref b) && track != null) track.Broken = true;
            if (matrix) m.LeftMultiply(s);
            return m;
        }

        // Lehmer's passes until b has at most stop bits (stop 0: to the gcd, Euclid on words at the
        // end; the extended gcd's tail), the matrix kept - its columns by the mask columns (1: the
        // first, 2: the second; the others left 0) - a >= b. The matrix is a
        // product of Euclidean steps, so its entries alternate in sign by a fixed pattern - after k
        // steps the rows are ((-1)^k·m00, -(-1)^k·m01) and (-(-1)^k·m10, (-1)^k·m11) - and a step adds
        // magnitudes (|c - q·a| = |c| + q·|a|): the entries are kept as magnitudes in words, updated
        // in place, with the parity of k
        internal static Matrix Leaf(ref FullInt a, ref FullInt b, long stop, int columns = 3, JacobiTrack? track = null)
        {
            int n = a.ToWords(WordOrder.LeastSignificantFirst).Length + 1;
            var u = new ulong[n];
            var v = new ulong[n];
            var t1 = new ulong[n];
            var t2 = new ulong[n];
            a.ToWords(WordOrder.LeastSignificantFirst).AsSpan().CopyTo(u);
            b.ToWords(WordOrder.LeastSignificantFirst).AsSpan().CopyTo(v);
            int nu = Length(u, n), nv = Length(v, n);
            // the magnitudes (they stay below the numbers) and the words they use
            var m00 = new ulong[n + 1]; var m01 = new ulong[n + 1]; var m10 = new ulong[n + 1]; var m11 = new ulong[n + 1];
            var s0 = new ulong[n + 1]; var s1 = new ulong[n + 1];
            m00[0] = 1; m11[0] = 1;
            int lm = 1;
            bool odd = false;
            while (BitLength(v, nv) > stop)
            {
                if (nu == 1)
                {
                    // one word each: Euclid on words, exact, its steps gathered in word cofactors
                    // (magnitudes, below 2^62) and applied to the entries at once
                    ulong uu = u[0], vv = v[0], ca = 1, cb = 0, cc = 0, cd = 1;
                    int steps = 0;
                    while (vv != 0 && BitLength64(vv) > stop)
                    {
                        ulong wq = uu / vv;
                        if (cc != 0 && (wq >= (ulong)Limit / cc || wq >= (ulong)Limit / Math.Max(cd, 1))) break;
                        ulong nc = ca + wq * cc, nd = cb + wq * cd;
                        if (nc >= (ulong)Limit || nd >= (ulong)Limit) break;
                        ulong wr = uu - wq * vv;
                        ca = cc; cc = nc; cb = cd; cd = nd;
                        uu = vv; vv = wr;
                        steps++;
                        track?.Step(wq & 7);
                    }
                    if (steps == 0)   // a quotient too large for the word cofactors: the step alone
                    {
                        ulong wq = uu / vv;
                        track?.Step(wq & 7);
                        ca = 0; cb = 1; cc = 1; cd = wq;
                        ulong wr = uu - wq * vv;
                        uu = vv; vv = wr;
                        steps = 1;
                    }
                    u[0] = uu;
                    v[0] = vv;
                    if (lm + 1 >= m00.Length)
                    {
                        int size = lm + 2;
                        Array.Resize(ref m00, size); Array.Resize(ref m01, size); Array.Resize(ref m10, size); Array.Resize(ref m11, size);
                        Array.Resize(ref s0, size); Array.Resize(ref s1, size);
                    }
                    int w0 = 0, w1 = 0;
                    if ((columns & 1) != 0)
                    {
                        w0 = MulAdd2(m00, m10, ca, cb, cc, cd, lm, s0, s1);   // (a single step's q < 2^64: no carry lost, p = 0)
                        Swap(ref m00, ref s0); Swap(ref m10, ref s1);
                    }
                    if ((columns & 2) != 0)
                    {
                        w1 = MulAdd2(m01, m11, ca, cb, cc, cd, lm, s0, s1);
                        Swap(ref m01, ref s0); Swap(ref m11, ref s1);
                    }
                    lm = Math.Max(w0, w1);
                    if ((steps & 1) != 0) odd = !odd;
                    continue;
                }
                long sa = 0, sb = 0, sc = 0, sd = 0;
                if (nu - nv < 2) CofactorsSigned(u, nu, v, nv, out sa, out sb, out sc, out sd, track);
                if (sb == 0)
                {
                    // a large quotient: one division (u, v) = (v, u mod v)
                    var ui = FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
                    var vi = FullInt.FromWords(v.AsSpan(0, nv), WordOrder.LeastSignificantFirst);
                    var q = FullInt.DivRem(ui, vi, out var r);
                    track?.Step(Low3(q));
                    Swap(ref u, ref v);
                    nu = nv;
                    var rw = r.ToWords(WordOrder.LeastSignificantFirst);
                    Array.Clear(v, 0, v.Length);
                    rw.AsSpan().CopyTo(v);
                    nv = Length(v, rw.Length);
                    // rows (r0, r1) = (r1, r0 + q·r1) in magnitude, both columns
                    var fq = q;
                    FullInt C(ulong[] w) => FullInt.FromWords(w.AsSpan(0, lm), WordOrder.LeastSignificantFirst);
                    var c00 = C(m10);
                    var c01 = C(m11);
                    var n10 = C(m00) + fq * c00;
                    var n11 = C(m01) + fq * c01;
                    int ln = Math.Max(n10.ToWords(WordOrder.LeastSignificantFirst).Length, n11.ToWords(WordOrder.LeastSignificantFirst).Length);
                    Put(ref m00, c00);
                    Put(ref m01, c01);
                    Put(ref m10, n10);
                    Put(ref m11, n11);
                    int size = Math.Max(Math.Max(m00.Length, m01.Length), Math.Max(m10.Length, m11.Length));
                    Array.Resize(ref m00, size); Array.Resize(ref m01, size); Array.Resize(ref m10, size); Array.Resize(ref m11, size);
                    if (s0.Length < size) { s0 = new ulong[size]; s1 = new ulong[size]; }
                    lm = Math.Max(lm, ln);
                    odd = !odd;
                    continue;
                }
                // Knuth's algorithm L: the quotients are the whole numbers' ones, so u' = sa·u + sb·v and
                // v' = sc·u + sd·v exactly, both non-negative, the cofactors of each row of opposite signs
                Combine(u, v, nu, (ulong)Math.Abs(sa), (ulong)Math.Abs(sb), (ulong)Math.Abs(sc), (ulong)Math.Abs(sd), t1, t2);
                Swap(ref u, ref t1);
                Swap(ref v, ref t2);
                int len = nu + 1;
                nu = Length(u, len);
                nv = Length(v, len);
                // the entries: (m00, m10) = (|sa|·m00 + |sb|·m10, |sc|·m00 + |sd|·m10), likewise m01, m11
                ulong pa = (ulong)Math.Abs(sa), pb = (ulong)Math.Abs(sb), pc = (ulong)Math.Abs(sc), pd = (ulong)Math.Abs(sd);
                if (lm + 1 >= m00.Length)
                {
                    int size = lm + 2;
                    Array.Resize(ref m00, size); Array.Resize(ref m01, size); Array.Resize(ref m10, size); Array.Resize(ref m11, size);
                    Array.Resize(ref s0, size); Array.Resize(ref s1, size);
                }
                int l0 = 0, l1 = 0;
                if ((columns & 1) != 0)
                {
                    l0 = MulAdd2(m00, m10, pa, pb, pc, pd, lm, s0, s1);
                    Swap(ref m00, ref s0); Swap(ref m10, ref s1);
                }
                if ((columns & 2) != 0)
                {
                    l1 = MulAdd2(m01, m11, pa, pb, pc, pd, lm, s0, s1);
                    Swap(ref m01, ref s0); Swap(ref m11, ref s1);
                }
                lm = Math.Max(l0, l1);
                if (sb > 0) odd = !odd;   // an odd number of steps (the second cofactor of u's row is + then)
            }
            a = FullInt.FromWords(u.AsSpan(0, nu), WordOrder.LeastSignificantFirst);
            b = FullInt.FromWords(v.AsSpan(0, nv), WordOrder.LeastSignificantFirst);
            FullInt E(ulong[] w, bool negative)
            {
                var x = FullInt.FromWords(w.AsSpan(0, lm), WordOrder.LeastSignificantFirst);
                return negative ? -x : x;
            }
            var zero = new FullInt(0);
            bool c0 = (columns & 1) != 0, c1 = (columns & 2) != 0;
            return new Matrix { M00 = c0 ? E(m00, odd) : zero, M01 = c1 ? E(m01, !odd) : zero, M10 = c0 ? E(m10, !odd) : zero, M11 = c1 ? E(m11, odd) : zero };
        }

        // w = v (words, low first), the array grown when short, zeros above
        private static void Put(ref ulong[] w, FullInt v)
        {
            var vw = v.ToWords(WordOrder.LeastSignificantFirst);
            if (vw.Length + 1 > w.Length) w = new ulong[vw.Length + 2];
            else Array.Clear(w, 0, w.Length);
            vw.AsSpan().CopyTo(w);
        }

        // r0 = p·x + q·y, r1 = c·x + d·y over l words (unsigned; p, q, c, d below 2^62), r0[l], r1[l]
        // the carries; the length used returned
        private static int MulAdd2(ulong[] x, ulong[] y, ulong p, ulong q, ulong c, ulong d, int l, ulong[] r0, ulong[] r1)
        {
            ulong k0 = 0, k1 = 0;
            for (int i = 0; i < l; i++)
            {
                ulong xi = x[i], yi = y[i];
                ulong h = FullHelper.BigMul(xi, p, out ulong lo);
                ulong h2 = FullHelper.BigMul(yi, q, out ulong lo2);
                lo += lo2; h += h2 + (lo < lo2 ? 1UL : 0UL);
                lo += k0; h += lo < k0 ? 1UL : 0UL;
                r0[i] = lo; k0 = h;
                h = FullHelper.BigMul(xi, c, out lo);
                h2 = FullHelper.BigMul(yi, d, out lo2);
                lo += lo2; h += h2 + (lo < lo2 ? 1UL : 0UL);
                lo += k1; h += lo < k1 ? 1UL : 0UL;
                r1[i] = lo; k1 = h;
            }
            r0[l] = k0;
            r1[l] = k1;
            return k0 != 0 || k1 != 0 ? l + 1 : l;
        }

        private static long BitLength64(ulong x) => 64 - FullHelper.LeadingZeroCount(x);

        private static long BitLength(ulong[] x, int n) => (n - 1) * 64L + (64 - FullHelper.LeadingZeroCount(x[n - 1]));

        // Knuth's algorithm L on the top 62 bits, the cofactors signed: (sa, sb; sc, sd)
        private static void CofactorsSigned(ulong[] u, int nu, ulong[] v, int nv, out long sa, out long sb, out long sc, out long sd, JacobiTrack? track = null)
        {
            int shift = (nu - 1) * 64 + (64 - FullHelper.LeadingZeroCount(u[nu - 1])) - 62;
            ulong uh = Bits62(u, nu, shift), vh = Bits62(v, nv, shift);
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
                track?.Step((ulong)q & 7);   // the pass is always applied: its quotients are the steps
            }
        }

        private static ulong Low3(FullInt q) => q.ToWords(WordOrder.LeastSignificantFirst)[0] & 7;

        // ---- the Jacobi symbol through the half gcd ----
        //
        // Along Euclid's remainder sequence (u, v) -> (v, u - q·v) the symbol is followed with one of
        // the two odd: d = 0 means the answer is s·(v/u), u odd; d = 1 means s·(u/v), v odd (n odd,
        // so no two neighbours are both even). A step, r = u - q·v:
        //   d = 1: (u/v) = (r/v), so s·(r/v) with v first: d = 0
        //   d = 0, v odd: (v/u) = ±(u/v) = ±(r/v) (- when both are 3 mod 4): d = 0
        //   d = 0, v even (r odd): (v/u) = f·(v/r), f = (2/u)(2/r)·ε(w, u)ε(w, r) when v = 2w, w odd
        //     (ε(x, y) = - when both are 3 mod 4), f = 1 when 4 divides v (u ≡ r mod v): d = 1
        // Everything from u, v, q mod 8 - and the residues of the whole numbers mod 8 follow from the
        // steps alone, so the half gcd's recursion on top parts carries the state as it finds the
        // quotients (they are the whole numbers' while its margin holds; a normalization that had to
        // act marks the state broken, and the caller goes back to its copy).
        internal sealed class JacobiTrack
        {
            internal int U, V, D, S = 1;
            internal bool Broken;

            internal JacobiTrack(ulong u, ulong v) { U = (int)(u & 7); V = (int)(v & 7); }

            internal JacobiTrack Copy() => new JacobiTrack(0, 0) { U = U, V = V, D = D, S = S, Broken = Broken };

            internal void Step(ulong q)
            {
                int u = U, v = V, r = (u - (int)(q & 7) * v) & 7;
                if (D == 1) D = 0;
                else if ((v & 1) != 0)
                {
                    if ((u & 3) == 3 && (v & 3) == 3) S = -S;
                }
                else
                {
                    if ((v & 3) == 2)
                    {
                        int f = Two(u) * Two(r);
                        if (((v >> 1) & 3) == 3) { if ((u & 3) == 3) f = -f; if ((r & 3) == 3) f = -f; }
                        S *= f;
                    }
                    D = 1;
                }
                U = v; V = r;
            }

            private static int Two(int x) => (x & 7) == 3 || (x & 7) == 5 ? -1 : 1;
        }

        internal static int JacobiHalfFrom = 384;   // words: below, Lehmer's way alone (tests move it)

        // (x/y), y odd and long, 0 <= x < y: the half gcd brings them down, the symbol followed;
        // Lehmer's way (Jacobi above) finishes
        internal static int JacobiHalf(FullInt x, FullInt y)
        {
            FullInt u = y, v = x;
            var t = new JacobiTrack(Low(u), Low(v));
            while (!v.IsZero && v.GetBitLength() > 64L * JacobiHalfFrom)
            {
                long before = u.GetBitLength();
                if (before - v.GetBitLength() <= 128)
                {
                    FullInt su = u, sv = v;
                    var st = t.Copy();
                    Reduce(ref u, ref v, t, false);
                    // a normalization that acted, or residues that differ from the numbers': a step was off
                    if (t.Broken || t.U != (int)(Low(u) & 7) || t.V != (int)(Low(v) & 7))
                    {
                        u = su; v = sv; t = st;   // a step was off: Lehmer's way from the copy
                        break;
                    }
                    if (v.IsZero || u.GetBitLength() < before) continue;
                }
                var q = FullInt.DivRem(u, v, out var r);
                t.Step(Low3(q));
                (u, v) = (v, r);
            }
            if (v.IsZero) return u.IsOne ? t.S : 0;   // d is 0 here (v even)
            return t.D == 0
                ? Jacobi(v.ToWords(WordOrder.LeastSignificantFirst), u.ToWords(WordOrder.LeastSignificantFirst), t.S)
                : Jacobi(u.ToWords(WordOrder.LeastSignificantFirst), v.ToWords(WordOrder.LeastSignificantFirst), t.S);
        }

        private static ulong Low(FullInt x) => x.IsZero ? 0 : x.ToWords(WordOrder.LeastSignificantFirst)[0];

        // the gcd of long a >= b >= 0 brought down below HalfFrom words by the half gcd (the
        // matrices dropped); the caller finishes by Lehmer's passes
        internal static void HalfDown(ref FullInt a, ref FullInt b)
        {
            while (!b.IsZero && b.GetBitLength() > 64L * HalfFrom)
            {
                long before = a.GetBitLength();
                if (before - b.GetBitLength() <= 128)
                {
                    Reduce(ref a, ref b, null, false);
                    if (b.IsZero || a.GetBitLength() < before) continue;
                }
                // far apart, or no reduction (b already near half of a): one division
                var r = a % b;
                a = b; b = r;
            }
        }
    }
}
