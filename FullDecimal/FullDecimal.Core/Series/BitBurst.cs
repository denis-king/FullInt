using System;

namespace FullNumerics
{
    // e^r by the bit-burst method (stage 11b; design A18: the series on FullInt, no FullDecimal types).
    // r = R·2^(−b) is first divided by 2^h (only the scale moves: r' = R·2^(−b−h)), then cut into pieces
    // r' = r₀ + r₁ + …: r₀ the bits down to 2^(−h−16), then pieces of doubling length, so that
    // |rᵢ| < 2^(−sᵢ₋₁) and each numerator has about sᵢ₋₁ bits. e^(rᵢ) is Taylor's series of a rational
    // argument p/2^q, summed by binary splitting:
    //   tₙ/tₙ₋₁ = p / (n·2^q); a leaf n: P = p, Q = n, T = p (one factor 2^q);
    //   merged: P = P₁P₂, Q = Q₁Q₂, T = T₁·Q₂·2^(q·c₂) + P₁T₂ (c₂ the right part's terms);
    //   Σ_{n=1..N} tₙ = T / (Q·2^(q·N)),
    // one long division a piece; the pieces are multiplied and the product squared h times. The cost
    // is that of a few long products a piece (FullInt's FFT / NTT), about log₂ of the precision
    // pieces, instead of a product and a division a term.
    internal static class BitBurst
    {
        private const int FirstBits = 16;

        // the halvings before the pieces: the first piece then needs far fewer terms; each squaring
        // back costs one product (measured, stage 11b)
        internal const int Halvings = 16;

        // e^r · 2^w for r = R·2^(−b), |r| ≤ 1.2; error ≤ err units of 2^(−w)
        public static FullInt Exp(FullInt r, long b, long w, out long err) => Exp(r, b, w, Halvings, out err);

        internal static FullInt Exp(FullInt r, long b, long w, int halvings, out long err)
        {
            int W = checked((int)w);
            long bb = b + halvings;                        // r' = R·2^(−bb), |r'| ≤ 1.2·2^(−halvings)
            FullInt acc = FullInt.Zero;
            err = 0;
            bool first = true;
            long done = halvings;                          // the bits of r' taken so far, below the point
            long size = FirstBits;
            FullInt rest = r;
            while (true)
            {
                // the piece: the bits of r' from 2^(−done) to 2^(−cut), floored (the rest stays ≥ 0)
                long cut = Math.Min(done + size, bb);
                FullInt p, remainder;
                if (cut < bb)
                {
                    int sh = (int)(bb - cut);
                    p = rest >> sh;
                    remainder = rest - (p << sh);
                }
                else
                {
                    p = rest;
                    remainder = FullInt.Zero;
                }
                // log₂ of a bound of |p·2^(−cut)|: 1.2·2^(−halvings) for the first piece, 2^(−done) after
                double log2Bound = first ? Math.Log(1.2, 2) - halvings : -done;
                FullInt e = PieceExp(p, (int)cut, W, log2Bound);         // within 1.1 units
                if (first)
                {
                    acc = e;
                    err = 2;
                    first = false;
                }
                else
                {
                    // acc·e / 2^W, floor: acc's error times e/2^W (≤ 1 + 2^(−done+1)), e's 1.1 units
                    // times acc/2^W (< 3.4), the floor
                    acc = (acc * e) >> W;
                    err = err + (err >> 6) + 1 + 4 + 1;
                }
                if (remainder.IsZero || cut >= bb) break;
                rest = remainder;
                size = cut - halvings;                     // doubling: 16, 16, 32, 64, … bits a piece
                done = cut;
            }
            // squared back: v² / 2^W, floor; the error 2·v·err + err² + the floor, by v's size
            for (int i = 0; i < halvings; i++)
            {
                long m = (long)(acc >> (W - 8));           // v·2^(−W) ≤ m/256 + 1/256, v < 4·2^W
                acc = (acc * acc) >> W;
                err = ((2 * err * (m + 1)) >> 8) + 1 + 2;
            }
            return acc;
        }

        // e^(p·2^(−q))·2^W within 1.1 units, log₂|p·2^(−q)| ≤ log2Bound ≤ log₂ 1.2
        private static FullInt PieceExp(FullInt p, int q, int W, double log2Bound)
        {
            FullInt one = FullInt.One << W;
            if (p.IsZero) return one;
            // the terms tₙ = xⁿ/n!; the ratio tₙ₊₁/tₙ ≤ 1.2/3 from n = 2, so the tail after N is below
            // 2·t_{N+1}: N with log₂ t_{N+1} < −(W + 6)
            double lt = 0;
            long n = 0;
            while (true)
            {
                n++;
                lt += log2Bound - Math.Log(n, 2);
                if (lt < -(W + 6) && n >= 2) break;
            }
            long terms = Math.Max(1, n - 1);               // t₁ … t_N
            Split(1, terms + 1, p, q, needP: false, out _, out FullInt qq, out FullInt t, out long count);
            // Σ = T / (Q·2^(q·count)): the value 2^W + T·2^W / (Q·2^(q·count)), truncated (error < 1)
            FullInt den = qq << checked((int)((long)q * count));
            return one + (t << W) / den;
        }

        private static void Split(long a, long b, FullInt p, int q, bool needP, out FullInt pp, out FullInt qq, out FullInt t, out long count)
        {
            if (b - a == 1)
            {
                pp = p;
                qq = (FullInt)a;
                t = p;
                count = 1;
                return;
            }
            long m = (a + b) / 2;
            Split(a, m, p, q, true, out FullInt p1, out FullInt q1, out FullInt t1, out long c1);
            Split(m, b, p, q, needP, out FullInt p2, out FullInt q2, out FullInt t2, out long c2);
            pp = needP ? p1 * p2 : FullInt.Zero;
            qq = q1 * q2;
            t = ((t1 * q2) << checked((int)((long)q * c2))) + p1 * t2;
            count = c1 + c2;
        }
    }
}
