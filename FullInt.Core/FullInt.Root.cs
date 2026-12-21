using System;

namespace FullNumerics
{
    // The n-th root truncated toward zero and the perfect-power test. The root: Newton's iteration
    // r' = ((n - 1)·r + x / r^(n-1)) / n from above - from a double's estimate of the root made an
    // overestimate (checked) or from the root of the top part shifted up (precision doubling) -
    // falls to the floor of the root and stops there. A perfect power a^k is a p-th power for each prime p dividing k, so
    // only prime exponents are tried: p divides the multiplicity of every prime factor (2 and the
    // odd primes below 1000 found by trial division - a factor once means no); without small
    // factors the root is above 1000, so p < bits / 9.96. For each p the one candidate is the p-th
    // root of the odd part modulo 2^k (2-adic Newton, k = bits / p), checked modulo 2^61 - 1 first.
    internal static class Roots
    {
        // |x| > 0, n >= 3. Precision doubling: the root of x's top part (half the root's bits),
        // shifted up and raised by one, is an overestimate good to about half the bits; Newton
        // from above then needs a step or two at full size.
        internal static FullInt Magnitude(FullInt x, int n)
        {
            long bits = x.MagnitudeBitLength();
            if (n >= bits) return new FullInt(1);   // 2^n > x
            long rootBits = bits / n + 1;
            FullInt r;
            if (rootBits <= 52)
            {
                r = Estimate(x, bits, n);
                while (FullInt.Pow(r, n) <= x) r <<= 1;   // an overestimate for sure (small: cheap)
            }
            else
            {
                int k = (int)(rootBits / 2);
                var top = x >> (int)Math.Min(int.MaxValue, (long)n * k);
                r = (Magnitude(top, n) + 1) << k;   // top·2^(nk) <= x < (top + 1)·2^(nk) <= ((rt + 1)·2^k)^n
            }
            var n1 = new FullInt(n - 1);
            // from above the iteration falls to floor(x^(1/n)) and stops there (t >= r only at it)
            while (true)
            {
                var t = (n1 * r + x / FullInt.Pow(r, n - 1)) / n;
                if (t >= r) return r;
                r = t;
            }
        }

        // an overestimate of x^(1/n) below 2^53: 2^(log2(x) / n) from x's top 64 bits, raised by 2^-40 and one
        private static FullInt Estimate(FullInt x, long bits, int n)
        {
            var w = x.value;
            int top = 0;
            while (w[top] == 0) top++;
            int lz = FullHelper.LeadingZeroCount(w[top]);
            ulong m = top + 1 < w.Length && lz != 0 ? (w[top] << lz) | (w[top + 1] >> (64 - lz)) : w[top] << lz;
            double log2 = (bits - 64) + Math.Log(m, 2) + 1e-12;   // x < 2^log2
            double l = log2 / n;
            return new FullInt((ulong)Math.Ceiling(Math.Pow(2, l) * (1 + 1.0 / (1L << 40)))) + 1;
        }

        internal static FullInt Root(FullInt x, int n, out FullInt? remainder, bool wantRemainder)
        {
            if (n == 1 || x.IsZero || FullInt.Abs(x).IsOne)
            {
                remainder = wantRemainder ? new FullInt(0) : null;
                return new FullInt(x);
            }
            var ax = FullInt.Abs(x);
            FullInt r = n == 2 ? SquareRoot.Root(ax, out _, false) : Magnitude(ax, n);
            if (x.IsNegative) r = -r;
            remainder = wantRemainder ? x - FullInt.Pow(r, n) : null;
            return r;
        }

        // ---- perfect powers ----

        private static volatile bool[] _composite = new bool[2];   // a sieve, grown on demand

        private static bool[] Sieve(long upTo)
        {
            var s = _composite;
            if (s.Length > upTo) return s;
            int n = (int)Math.Min(int.MaxValue - 1, Math.Max(upTo + 1, 2L * s.Length));
            var c = new bool[n];
            c[0] = c[1] = true;
            for (long i = 2; i * i < n; i++)
                if (!c[i]) for (long j = i * i; j < n; j += i) c[j] = true;
            _composite = c;   // a race builds the same sieve twice
            return c;
        }

        private const ulong M61 = (1UL << 61) - 1;   // a prime: the candidates' check

        private static ulong MulMod61(ulong a, ulong b)
        {
            ulong hi = FullHelper.BigMul(a, b, out ulong lo);
            ulong r = (lo & M61) + ((lo >> 61) | (hi << 3));   // 2^61 ≡ 1
            r = (r & M61) + (r >> 61);
            return r >= M61 ? r - M61 : r;
        }

        private static ulong PowMod61(ulong b, long e)
        {
            ulong r = 1;
            while (e != 0)
            {
                if ((e & 1) != 0) r = MulMod61(r, b);
                b = MulMod61(b, b);
                e >>= 1;
            }
            return r;
        }

        private static FullInt Low(FullInt v, int m) => v & ((new FullInt(1) << m) - 1);

        // y^p mod 2^m
        private static FullInt PowLow(FullInt y, int p, int m)
        {
            var r = new FullInt(1);
            for (int i = 31 - FullHelper.LeadingZeroCount((ulong)p) + 32; i >= 0; i--)
            {
                r = Low(r * r, m);
                if (((p >> i) & 1) != 0) r = Low(r * y, m);
            }
            return r;
        }

        // the p-th root of an odd x modulo 2^k (odd p: unique): y ≡ x^(-1/p) by Newton,
        // y' = y·(1 + (1 - x·y^p) / p), doubling the bits; then x·y^(p-1)
        private static FullInt RootLow(FullInt x, int p, int k)
        {
            var y = new FullInt(1);
            var pInv = FullInt.ModInverse(p, new FullInt(1) << k);
            for (int m = 1; m < k;)
            {
                int m2 = Math.Min(2 * m, k);
                var e = Low((new FullInt(1) << m2) + 1 - Low(Low(x, m2) * PowLow(y, p, m2), m2), m2);
                y = Low(y + Low(y * Low(e * pInv, m2), m2), m2);
                m = m2;
            }
            return Low(Low(x, k) * PowLow(y, p - 1, k), k);
        }

        // whether an odd x > 1 of the given bits is a p-th power, p an odd prime
        private static bool IsPower(FullInt x, long bits, int p, ulong xMod)
        {
            int rootBits = (int)((bits + p - 1) / p);   // a root is below 2^rootBits
            var r = RootLow(x, p, rootBits + 1);
            if (r.MagnitudeBitLength() > rootBits || r.IsOne) return false;
            if (PowMod61(FullInt.DivRem(null, r, M61), p) != xMod) return false;
            return FullInt.Pow(r, p) == x;
        }

        // the odd primes below 1000 grouped into products below 2^61 (one pass over x a group)
        private static readonly ulong[][] SmallPrimeGroups = MakeGroups();

        private static ulong[][] MakeGroups()
        {
            var groups = new System.Collections.Generic.List<ulong[]>();
            var cur = new System.Collections.Generic.List<ulong>();
            ulong prod = 1;
            for (ulong q = 3; q < 1000; q += 2)
            {
                bool prime = true;
                for (ulong f = 3; f * f <= q; f += 2) if (q % f == 0) { prime = false; break; }
                if (!prime) continue;
                if (prod > ((1UL << 61) - 1) / q) { groups.Add(cur.ToArray()); cur.Clear(); prod = 1; }
                cur.Add(q); prod *= q;
            }
            if (cur.Count > 0) groups.Add(cur.ToArray());
            return groups.ToArray();
        }

        private static ulong Gcd64(ulong a, ulong b) { while (b != 0) { ulong t = a % b; a = b; b = t; } return a; }

        // g = gcd(g, the multiplicity of each prime below 1000 dividing x); stops at g = 1. Returns
        // x without those factors (only what was divided out so far when it stops early).
        private static FullInt SmallFactors(FullInt x, ref long g)
        {
            var rest = new FullInt(x);
            foreach (var group in SmallPrimeGroups)
            {
                ulong prod = 1;
                foreach (var q in group) prod *= q;
                ulong m = FullInt.DivRem(null, rest, prod);
                foreach (var q in group)
                {
                    if (m % q != 0) continue;
                    long e = 0;
                    while (FullInt.DivRem(null, rest, q) == 0) { FullInt.DivRem(rest, rest, q); e++; }
                    g = (long)Gcd64((ulong)g, (ulong)e);
                    if (g == 1) return rest;
                }
            }
            return rest;
        }

        internal static bool IsPerfectPower(FullInt x)
        {
            if (x.IsZero || FullInt.Abs(x).IsOne) return true;
            bool negative = x.IsNegative;
            long tz = (long)FullInt.TrailingZeroCount(x);
            if (tz == 1) return false;   // 2 divides it once
            var ax = FullInt.Abs(x);
            var odd = ax >> (int)tz;
            if (odd.IsOne)   // 2^tz: a power when tz has a prime factor p >= 2 (odd for a negative x)
            {
                if (!negative) return tz >= 2;
                while ((tz & 1) == 0) tz >>= 1;
                return tz >= 3;
            }
            long bits = odd.MagnitudeBitLength();
            // the multiplicities of the primes below 1000: a power's exponent divides each
            long g = tz;   // 0: no restriction yet
            SmallFactors(odd, ref g);
            if (g == 1) return false;
            if (!negative && (g == 0 || (g & 1) == 0) && SquareRoot.IsSquare(ax)) return true;
            // no small factor: a root is above 1000 > 2^9.96, so p < bits / 9.96
            long maxP = g != 0 ? Math.Min(g, bits) : bits / 9;
            var composite = Sieve(maxP);
            ulong xMod = FullInt.DivRem(null, odd, M61);
            for (int p = 3; p <= maxP; p += 2)
            {
                if (composite[p]) continue;
                if (g != 0 && g % p != 0) continue;
                if (IsPower(odd, bits, p, xMod)) return true;
            }
            return false;
        }
    }
}
