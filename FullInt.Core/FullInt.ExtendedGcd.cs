using System;

namespace FullNumerics
{
    // The extended gcd: Lehmer's algorithm on whole numbers with one cofactor tracked. u and v
    // keep u = xu·|a| + (something)·|b| and v = xv·|a| + ...; a pass takes the top 62 bits of both
    // (aligned on u), runs Knuth's algorithm L on them (the quotients both ends of the top bits
    // agree on, as signed cofactors) and applies the 2x2 matrix to (u, v) and to (xu, xv) at once.
    // Any matrix of determinant ±1 keeps both the gcd and the relation, so a pass whose top bits
    // went wrong (a negative result, or no progress) is dropped for one division step. The other cofactor comes
    // at the end from an exact division: y = (g - a·x) / b. The result is made canonical so that
    // every implementation gives the same: x in (-m/2, m/2] for m = |b| / g (b != 0). Long numbers
    // first go through the half gcd (FullInt.HalfGcd.cs), its matrices applied to (xu, xv) too.
    internal static class ExtendedGcdImpl
    {
        // in-place temporaries (one set a call)
        private sealed class Work
        {
            internal FullInt U = new FullInt(0), V = new FullInt(0), Xu = new FullInt(0), Xv = new FullInt(0);
            internal FullInt NU = new FullInt(0), NV = new FullInt(0), NXu = new FullInt(0), NXv = new FullInt(0);
            internal FullInt T1 = new FullInt(0), T2 = new FullInt(0), Q = new FullInt(0), R = new FullInt(0);
        }

        // r = p·P + q·Q, P and Q of magnitude below 2^63 (t1, t2 scratch)
        private static void Combine(FullInt r, FullInt p, long P, FullInt q, long Q, FullInt t1, FullInt t2)
        {
            FullInt.Multiply(t1, p, (ulong)Math.Abs(P));
            FullInt.Multiply(t2, q, (ulong)Math.Abs(Q));
            if (P >= 0 && Q >= 0) FullInt.Add(r, t1, t2);
            else if (P >= 0) FullInt.Subtract(r, t1, t2);
            else if (Q >= 0) FullInt.Subtract(r, t2, t1);
            else { FullInt.Add(r, t1, t2); FullInt.Subtract(r, Zero, r); }
        }

        private static readonly FullInt Zero = new FullInt(0);

        // bits [s, s + 62) of |x| (most significant word first, leading zeros allowed)
        private static long Bits62(ulong[] w, long s)
        {
            int n = w.Length;
            int k = (int)(s >> 6), b = (int)(s & 63);
            ulong lo = k < n ? w[n - 1 - k] : 0, hi = k + 1 < n ? w[n - 2 - k] : 0;
            ulong v = b == 0 ? lo : (lo >> b) | (hi << (64 - b));
            return (long)(v & ((1UL << 62) - 1));
        }

        // gcd of words u, v (not both 0) and the cofactor of u: x·u ≡ g (mod v). The Euclidean
        // cofactors alternate in sign, so they are kept as magnitudes (at most v / g: a word) and a sign.
        internal static ulong Words(ulong u, ulong v, out ulong xMag, out bool xNeg)
        {
            ulong mu = 1, mv = 0;   // the cofactors of u and v (of the first number)
            bool nu = false, nv = false;
            while (v != 0)
            {
                ulong q = u / v, r = u - q * v;
                ulong m = mu + q * mv;   // |xu - q·xv|: opposite signs (or one zero)
                bool n = mu != 0 ? nu : !nv;
                u = v; v = r;
                mu = mv; nu = nv;
                mv = m; nv = n;
            }
            xMag = mu; xNeg = nu && mu != 0;
            return u;
        }

        // g = gcd(|a|, |b|) and x with x·|a| ≡ g (mod |b|), before the canonical form
        private static FullInt Core(FullInt a, FullInt b, out FullInt x)
        {
            if (a.MagnitudeBitLength() <= 64 && b.MagnitudeBitLength() <= 64)
            {
                ulong ua = (ulong)FullInt.Abs(a), ub = (ulong)FullInt.Abs(b);
                ulong g1 = Words(ua, ub, out ulong xm, out bool xn);
                x = xn ? -new FullInt(xm) : new FullInt(xm);
                return new FullInt(g1);
            }
            var w = new Work();
            FullInt.Add(w.U, FullInt.Abs(a), Zero);
            FullInt.Add(w.V, FullInt.Abs(b), Zero);
            FullInt.Add(w.Xu, Zero, 1);
            FullInt.Add(w.Xv, Zero, Zero);
            if (w.U < w.V)
            {
                // one plain step swaps them: (u, v) = (v, u), (xu, xv) = (0, 1)
                (w.U, w.V) = (w.V, w.U);
                (w.Xu, w.Xv) = (w.Xv, w.Xu);
            }
            if (w.V.GetBitLength() > 64L * Gcd.ExtendedHalfFrom)
            {
                // long: the half gcd brings them down, its matrices applied to the cofactors as well
                FullInt u = w.U, v = w.V, xu = w.Xu, xv = w.Xv;
                while (!v.IsZero && v.GetBitLength() > 64L * Gcd.ExtendedHalfFrom)
                {
                    long before = u.GetBitLength();
                    if (before - v.GetBitLength() <= 128)
                    {
                        var m = Gcd.Reduce(ref u, ref v);
                        m.Apply(ref xu, ref xv);
                        if (v.IsZero || u.GetBitLength() < before) continue;
                    }
                    // far apart, or no reduction (v already near half of u): one division
                    var q = FullInt.DivRem(u, v, out var r);
                    (u, v) = (v, r);
                    (xu, xv) = (xv, xu - q * xv);
                }
                w.U = u; w.V = v; w.Xu = xu; w.Xv = xv;
            }
            while (!w.V.IsZero)
            {
                long ub = w.U.GetBitLength(), vb = w.V.GetBitLength();
                bool lehmer = ub > 62 && ub - vb < 31;
                if (lehmer)
                {
                    long s = ub - 62;
                    long uh = Bits62(w.U.value, s), vh = Bits62(w.V.value, s);
                    long A = 1, B = 0, C = 0, D = 1;
                    while (vh + C != 0 && vh + D != 0)
                    {
                        long q1 = (uh + A) / (vh + C), q2 = (uh + B) / (vh + D);
                        if (q1 != q2) break;
                        long t = A - q1 * C; A = C; C = t;
                        t = B - q1 * D; B = D; D = t;
                        t = uh - q1 * vh; uh = vh; vh = t;
                    }
                    if (B != 0)
                    {
                        Combine(w.NU, w.U, A, w.V, B, w.T1, w.T2);
                        Combine(w.NV, w.U, C, w.V, D, w.T1, w.T2);
                        // a valid pass: both non-negative and u smaller (else the top bits went wrong)
                        if (!w.NU.IsNegative && !w.NV.IsNegative && w.NU < w.U)
                        {
                            Combine(w.NXu, w.Xu, A, w.Xv, B, w.T1, w.T2);
                            Combine(w.NXv, w.Xu, C, w.Xv, D, w.T1, w.T2);
                            (w.U, w.NU) = (w.NU, w.U);
                            (w.V, w.NV) = (w.NV, w.V);
                            (w.Xu, w.NXu) = (w.NXu, w.Xu);
                            (w.Xv, w.NXv) = (w.NXv, w.Xv);
                            if (w.U < w.V) { (w.U, w.V) = (w.V, w.U); (w.Xu, w.Xv) = (w.Xv, w.Xu); }
                            continue;
                        }
                    }
                }
                // one division step: (u, v) = (v, u mod v), (xu, xv) = (xv, xu - q·xv)
                FullInt.DivRem(w.Q, w.R, w.U, w.V);
                FullInt.Multiply(w.T1, w.Q, w.Xv);
                FullInt.Subtract(w.NXv, w.Xu, w.T1);
                (w.U, w.V, w.R) = (w.V, w.R, w.U);
                (w.Xu, w.Xv, w.NXv) = (w.Xv, w.NXv, w.Xu);
            }
            x = w.Xu;
            return w.U;
        }

        public static (FullInt Gcd, FullInt X, FullInt Y) Of(FullInt a, FullInt b)
        {
            if (b.IsZero)
                return (FullInt.Abs(a), new FullInt(a.IsZero ? 0 : a.IsNegative ? -1 : 1), new FullInt(0));
            var g = Core(a, b, out var x);
            if (a.IsNegative) x = -x;
            // canonical: x in (-m/2, m/2], m = |b| / g
            var m = FullInt.Abs(b) / g;
            x %= m;   // the sign of x, |x| < m
            if (x.IsNegative) x += m;          // [0, m)
            if (x << 1 > m) x -= m;            // (-m/2, m/2]
            var y = (g - a * x) / b;           // exact
            return (g, x, y);
        }

        // the inverse of value modulo |modulus| in [0, |modulus|), or null
        public static FullInt? Inverse(FullInt value, FullInt modulus)
        {
            var m = FullInt.Abs(modulus);
            if (m.IsOne) return new FullInt(0);
            var v = value % m;
            if (v.IsNegative) v += m;
            if (v.IsZero) return null;
            var g = Core(v, m, out var x);
            if (!g.IsOne) return null;
            x %= m;
            if (x.IsNegative) x += m;
            return x;
        }
    }
}
