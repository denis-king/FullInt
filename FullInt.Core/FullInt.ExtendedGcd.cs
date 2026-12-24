using System;

namespace FullNumerics
{
    // The extended gcd. Long numbers go through the half gcd (FullInt.HalfGcd.cs), its matrices
    // applied to the cofactor pair (xu, xv) as well - u = xu·|a| + (something)·|b|, likewise v; the
    // tail is the half gcd's leaf run to the gcd (Lehmer's passes on words, Euclid on words at the
    // end, the column of the matrix x needs kept as magnitudes), x from it. Any matrix of determinant
    // ±1 keeps both the gcd and the relation. The other cofactor comes at the end from an exact
    // division: y = (g - a·x) / b. The result is made canonical so that every implementation gives
    // the same: x in (-m/2, m/2] for m = |b| / g (b != 0).
    internal static class ExtendedGcdImpl
    {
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
            FullInt u = FullInt.Abs(a), v = FullInt.Abs(b), xu = new FullInt(1), xv = new FullInt(0);
            if (u < v)
            {
                // one plain step swaps them: (u, v) = (v, u), (xu, xv) = (0, 1)
                (u, v) = (v, u);
                (xu, xv) = (xv, xu);
            }
            // long: the half gcd brings them down, its matrices applied to the cofactors as well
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
            if (!v.IsZero)   // the tail: the gcd's Lehmer passes with the cofactors carried
            {
                if (u < v)
                {
                    (u, v) = (v, u);
                    (xu, xv) = (xv, xu);
                }
                return Gcd.ExtendedLehmer(u, v, xu, xv, out x);
            }
            x = xu;
            return u;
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
