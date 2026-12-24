using System;

namespace FullNumerics
{
    // The n-th root truncated toward zero and the perfect-power test. The root: precision doubling
    // with one Newton step r' = ((n - 1)·r + x / r^(n-1)) / n per level, which lands on the floor
    // or one above it (proved at Approx); long roots are taken of x·2^(32n), so the 32 extra bits
    // decide without a power to check (Magnitude). A perfect power a^k is a p-th power for each
    // prime p dividing k, so only prime exponents are tried: p divides the multiplicity of every
    // prime factor (2 and the odd primes below 1000 found by trial division - a factor once means
    // no); without small factors the root is above 1000, so p < bits / 9.96. A power-residue sieve
    // drops almost every p (ResidueSieve); for the rest the one candidate is the p-th root of the
    // odd part modulo 2^k (2-adic Newton, k = bits / p), checked modulo 2^61 - 1 first.
    internal static class Roots
    {
        // x > 0, n >= 3: floor(x^(1/n)) and, when asked, the rest x - floor^n. Short roots: the
        // double's estimate, fixed by powers. Longer: Approx of x·2^(32n) gives T, the floor of
        // root·2^32 or one above it (proved at Approx), so T's low 32 bits not all zero means
        // T >> 32 is the floor - one less in T cannot reach the bits above them: no power to check
        // it (one, with chance 2^-32, when they are zero; the rest needs one anyway).
        internal static FullInt Magnitude(FullInt x, int n, bool wantRest, out FullInt? rest)
        {
            long bits = x.MagnitudeBitLength();
            if (n >= bits)   // 2^n > x
            {
                rest = wantRest ? x - 1 : null;
                return new FullInt(1);
            }
            FullInt t;
            if (bits / n + 1 <= EstimateBits)   // the estimate: a few units off, maybe below
            {
                t = Estimate(x, bits, n);
                var power = FullInt.Pow(t, n);
                while (power > x) power = FullInt.Pow(t -= 1, n);
                for (FullInt p; (p = FullInt.Pow(t + 1, n)) <= x; power = p) t += 1;
                rest = wantRest ? x - power : null;
                return t;
            }
            if (bits / n + 1 <= 128)   // short: 32 more bits would cost a level; one power checks
            {
                t = Approx(x, bits, n);
                var power = FullInt.Pow(t, n);
                if (power > x) power = FullInt.Pow(t -= 1, n);   // the floor or one above
                rest = wantRest ? x - power : null;
                return t;
            }
            const int h = 32;
            var big = Approx(x << n * h, bits + (long)n * h, n);
            t = big >> h;
            FullInt? pw = null;
            if ((uint)big.value[big.value.Length - 1] == 0 && (pw = FullInt.Pow(t, n)) > x)
            {
                t -= 1;   // the floor of root·2^32 was T - 1
                pw = null;
            }
            rest = wantRest ? x - (pw ?? FullInt.Pow(t, n)) : null;
            return t;
        }

        private const int EstimateBits = 32;   // roots this short: the double's estimate, a few units off

        // The floor of x^(1/n) or one above it. Short roots: the estimate, above the root by at
        // most 3. Else a = Approx(top) + 1 for top = x >> nk, r = a·2^k, and one Newton step
        // t = floor(((n - 1)·r + x / r^(n-1)) / n). r >= root (top's root < a) and e = r - root
        // <= 4·2^k; from above the step lands at most (n - 1)/2 · e²/r above the root (AM-GM:
        // never below it), and with k = rootBits/2 - g, root >= 2^(rootBits-2), 2^(2g) >= 64·(n - 1)
        // that is below 1: t is the floor or one above.
        private static FullInt Approx(FullInt x, long bits, int n)
        {
            if (n >= bits) return new FullInt(1);
            long rootBits = bits / n + 1;
            if (rootBits <= EstimateBits) return Estimate(x, bits, n);
            int g = (65 - FullHelper.LeadingZeroCount(64UL * (ulong)(n - 1))) / 2;   // 2^(2g) >= 64·(n - 1)
            int k = (int)Math.Max(1, rootBits / 2 - g);
            var top = x >> (int)Math.Min(int.MaxValue, (long)n * k);
            // r = a·2^k: r^(n-1) = a^(n-1)·2^((n-1)k), and floor(x / r^(n-1)) is exactly
            // floor((x >> (n-1)k) / a^(n-1)) - half the words in the power and the division
            var a = Approx(top, top.MagnitudeBitLength(), n) + 1;
            var q = (x >> (int)Math.Min(int.MaxValue, (long)(n - 1) * k)) / FullInt.Pow(a, n - 1);
            return ((new FullInt(n - 1) * a << k) + q) / n;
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
            FullInt r;
            if (n == 2)
            {
                r = SquareRoot.Root(ax, out remainder, wantRemainder);   // x >= 0 for an even n
                return r;
            }
            r = Magnitude(ax, n, wantRemainder, out remainder);
            if (x.IsNegative)   // n odd here
            {
                r = -r;
                if (remainder is not null) remainder = -remainder;
            }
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

        // g = gcd(g, the multiplicity of each prime below 1000 dividing x); stops at g = 1. A prime
        // that divides x once (x mod q² != 0, one pass) ends it without a copy of x; the copy is
        // made only to divide out a repeated factor.
        private static void SmallFactors(FullInt x, ref long g)
        {
            FullInt? rest = null;
            foreach (var group in SmallPrimeGroups)
            {
                ulong prod = 1;
                foreach (var q in group) prod *= q;
                ulong m = FullInt.DivRem(null, rest ?? x, prod);
                foreach (var q in group)
                {
                    if (m % q != 0) continue;
                    if (FullInt.DivRem(null, rest ?? x, q * q) != 0)   // once
                    {
                        g = 1;
                        return;
                    }
                    rest ??= new FullInt(x);
                    long e = 0;
                    while (FullInt.DivRem(null, rest, q) == 0) { FullInt.DivRem(rest, rest, q); e++; }
                    g = (long)Gcd64((ulong)g, (ulong)e);
                    if (g == 1) return;
                }
            }
        }

        internal static bool IsPerfectPower(FullInt x)
        {
            if (x.IsZero || x.MagnitudeBitLength() == 1) return true;   // 0, 1, -1
            bool negative = x.IsNegative;
            var w = x.value;
            long tz = 0;
            int i = w.Length - 1;
            for (; w[i] == 0; i--) tz += 64;
            tz += FullHelper.TrailingZeroCount(w[i]);
            if (tz == 1) return false;   // 2 divides it once
            var odd = negative || tz != 0 ? FullInt.Abs(x) >> (int)tz : x;   // no copy for the common odd x > 0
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
            if (!negative && (g == 0 || (g & 1) == 0) && SquareRoot.IsSquare(x)) return true;
            // no small factor: a root is above 1000 > 2^9.96, so p < bits / 9.96
            long maxP = g != 0 ? Math.Min(g, bits) : bits / 9;
            var candidates = new System.Collections.Generic.List<int>();
            var composite = Sieve(maxP);
            for (int p = 3; p <= maxP; p += 2)
                if (!composite[p] && (g == 0 || g % p == 0)) candidates.Add(p);
            if (candidates.Count == 0) return false;
            var passing = ResidueSieve(odd, candidates);
            ulong xMod = FullInt.DivRem(null, odd, M61);
            foreach (int p in passing)
                if (IsPower(odd, bits, p, xMod)) return true;
            return false;
        }

        private const int MaxResidueQ = 1 << 24;   // the sieve for the q's goes no further

        // The p-th power residue sieve: for a prime q ≡ 1 (mod p) a p-th power is 0 modulo q or
        // has (x mod q)^((q-1)/p) ≡ 1, which a random x meets with chance about 1/p. Each
        // candidate p gets the first such q's until the chance is below 2^-12 (8 for p = 3, one
        // from p = 4099); the residues come from one pass over x for each product of q's below
        // 2^64. Returns the p that pass every q (a p with no q below the limit passes).
        private static System.Collections.Generic.List<int> ResidueSieve(FullInt x, System.Collections.Generic.List<int> candidates)
        {
            int maxP = candidates[candidates.Count - 1];
            var composite = Sieve((int)Math.Min(MaxResidueQ, 64L * maxP + 1024));
            var qs = new System.Collections.Generic.List<uint>();
            var first = new int[candidates.Count + 1];
            for (int i = 0; i < candidates.Count; i++)
            {
                int p = candidates[i];
                first[i] = qs.Count;
                double need = 12 / Math.Log(p, 2);
                for (long q = 2L * p + 1, found = 0; found < need && q < composite.Length; q += 2L * p)
                    if (!composite[q]) { qs.Add((uint)q); found++; }
            }
            first[candidates.Count] = qs.Count;
            var residue = new uint[qs.Count];
            for (int i = 0; i < qs.Count;)
            {
                int j = i;
                ulong prod = 1;
                while (j < qs.Count && prod <= ulong.MaxValue / qs[j]) prod *= qs[j++];
                ulong m = FullInt.DivRem(null, x, prod);
                for (; i < j; i++) residue[i] = (uint)(m % qs[i]);
            }
            var passing = new System.Collections.Generic.List<int>();
            for (int i = 0; i < candidates.Count; i++)
            {
                bool pass = true;
                for (int t = first[i]; t < first[i + 1] && pass; t++)
                {
                    uint q = qs[t];
                    pass = residue[t] == 0 || PowMod32(residue[t], (q - 1) / (uint)candidates[i], q) == 1;
                }
                if (pass) passing.Add(candidates[i]);
            }
            return passing;
        }

        private static uint PowMod32(ulong b, uint e, uint m)
        {
            ulong r = 1;
            for (; e != 0; e >>= 1, b = b * b % m)
                if ((e & 1) != 0) r = r * b % m;
            return (uint)r;
        }
    }
}
