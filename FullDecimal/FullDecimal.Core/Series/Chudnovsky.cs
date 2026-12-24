namespace FullNumerics
{
    // π by the Chudnovsky series and binary splitting (design A18: the series on FullInt, no
    // FullDecimal types here). About 14.18 digits a term; the partial products P, Q, T of a range
    // are built by halving, so the cost is that of a few long multiplications (FullInt's FFT / NTT)
    // instead of one long division a term (stage 11, audit M6).
    //   π = 426880·√10005 · Q(0, N) / T(0, N), with for k ≥ 1
    //   p(k) = −(6k − 5)(2k − 1)(6k − 1), q(k) = k³·640320³/24, a(k) = 13591409 + 545140134·k,
    //   P(k, k+1) = p(k), Q = q(k), T = p(k)·a(k); P(0, 1) = Q(0, 1) = 1, T(0, 1) = 13591409;
    //   merged: P = P₁P₂, Q = Q₁Q₂, T = T₁Q₂ + P₁T₂.
    internal static class Chudnovsky
    {
        private const long C3Over24 = 10939058860032000;     // 640320³ / 24

        // π·2^w within 2 units (below by at most 2)
        public static FullInt PiFixed(long w)
        {
            const int guard = 32;
            long g = w + guard;
            long terms = (long)(g * 0.30103 / 14.18) + 2;     // the tail below 10^-28 of 2^-g
            Split(0, terms, needP: false, out _, out FullInt q, out FullInt t);
            // √10005·2^g below by < 1, the quotient below by < 1: π·2^g − 1.1 < r ≤ π·2^g
            FullInt s = FullInt.IntegerSqrt((FullInt)10005 << (int)(2 * g));
            FullInt r = s * q * 426880 / t;
            return r >> guard;
        }

        private static void Split(long a, long b, bool needP, out FullInt p, out FullInt q, out FullInt t)
        {
            if (b - a == 1)
            {
                if (a == 0)
                {
                    p = FullInt.One;
                    q = FullInt.One;
                    t = (FullInt)13591409;
                    return;
                }
                p = -((FullInt)(6 * a - 5) * (2 * a - 1) * (6 * a - 1));
                q = (FullInt)a * a * a * C3Over24;
                t = p * (13591409 + 545140134 * a);
                return;
            }
            long m = (a + b) / 2;
            Split(a, m, true, out FullInt p1, out FullInt q1, out FullInt t1);
            Split(m, b, needP, out FullInt p2, out FullInt q2, out FullInt t2);
            p = needP ? p1 * p2 : FullInt.Zero;
            q = q1 * q2;
            t = t1 * q2 + p1 * t2;
        }
    }
}
