using System;
using System.Collections.Generic;

namespace FullNumerics
{
    // Factorial and binomial coefficients by balanced product trees: small factors packed into
    // words while the product fits (one leaf a word), the leaves multiplied pairwise up the tree
    // (equal sizes meet: the fast multiplications at their best). n! takes its factors 2 out
    // first - n - popcount(n) of them (Legendre) - and puts them back with one shift.
    // C(n, k) = n·(n-1)·...·(n-k+1) / k!, k = min(k, n - k), the quotient exact.
    internal static class Combinatorics
    {
        private static FullInt Product(List<FullInt> f, int lo, int hi)   // f[lo..hi)
        {
            if (hi - lo == 1) return f[lo];
            if (hi - lo == 2) return f[lo] * f[lo + 1];
            int mid = (lo + hi) / 2;
            return Product(f, lo, mid) * Product(f, mid, hi);
        }

        internal static FullInt Product(List<FullInt> f) => f.Count == 0 ? new FullInt(1) : Product(f, 0, f.Count);

        // the factors as words, packed while the product fits
        private static void Pack(List<FullInt> leaves, ref ulong acc, ulong factor)
        {
            if (FullHelper.BigMul(acc, factor, out ulong lo) != 0)
            {
                leaves.Add(new FullInt(acc));
                acc = factor;
            }
            else acc = lo;
        }

        internal static FullInt Factorial(int n)
        {
            if (n < 2) return new FullInt(1);
            var leaves = new List<FullInt>();
            ulong acc = 1;
            for (int i = 3; i <= n; i++)
            {
                ulong odd = (ulong)i >> FullHelper.TrailingZeroCount((ulong)i);
                if (odd > 1) Pack(leaves, ref acc, odd);
            }
            if (acc > 1 || leaves.Count == 0) leaves.Add(new FullInt(acc));
            long twos = n - PopCount((uint)n);
            return Product(leaves) << (int)twos;
        }

        // F(n) and F(n + 1) by doubling from the top bit of n: F(2k) = F(k)·(2F(k+1) - F(k)),
        // F(2k+1) = F(k)^2 + F(k+1)^2
        internal static FullInt Fibonacci(int n, out FullInt next)
        {
            FullInt f = new FullInt(0), g = new FullInt(1);   // F(k), F(k + 1), k = 0
            for (int bit = 30; bit >= 0; bit--)
            {
                var f2 = f * ((g << 1) - f);
                var g2 = f * f + g * g;
                if (((n >> bit) & 1) != 0) { f = g2; g = f2 + g2; }
                else { f = f2; g = g2; }
            }
            next = g;
            return f;
        }

        // the primes up to n by a sieve of odd numbers, packed into words, multiplied by the tree
        internal static FullInt Primorial(int n)
        {
            if (n < 2) return new FullInt(1);
            var leaves = new List<FullInt>();
            ulong acc = 2;
            int half = (n - 1) / 2;   // index i is 2i + 1, i >= 1
            var composite = new bool[half + 1];
            for (int i = 1; i <= half; i++)
            {
                if (composite[i]) continue;
                long p = 2L * i + 1;
                Pack(leaves, ref acc, (ulong)p);
                for (long j = p * p; j <= n; j += 2 * p) composite[(int)(j / 2)] = true;
            }
            leaves.Add(new FullInt(acc));
            return Product(leaves);
        }

        private static int PopCount(uint x)
        {
            int c = 0;
            while (x != 0) { x &= x - 1; c++; }
            return c;
        }

        internal static FullInt Binomial(FullInt n, int k)
        {
            if (k < 0 || n < k) return new FullInt(0);
            var nk = n - k;
            if (nk < k) k = (int)nk;   // C(n, k) = C(n, n - k)
            if (k == 0) return new FullInt(1);
            if (k == 1) return new FullInt(n);
            var leaves = new List<FullInt>();
            if (n.MagnitudeBitLength() <= 63)
            {
                ulong top = (ulong)n, acc = 1;
                for (int i = 0; i < k; i++) Pack(leaves, ref acc, top - (ulong)i);
                leaves.Add(new FullInt(acc));
            }
            else
                for (int i = 0; i < k; i++) leaves.Add(n - i);
            return Product(leaves) / Factorial(k);   // exact
        }
    }
}
