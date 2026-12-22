using System.Runtime.CompilerServices;

namespace FullNumerics
{
    // Arithmetic on the compact magnitude: 96 bits as (hi, lo), hi < 2^32 (design §2.2). Wider
    // intermediates (128 bits) appear only where a caller says so.
    internal static class Compact96
    {
        internal const ulong U32 = uint.MaxValue;

        // 10^0 .. 10^19 (10^19 < 2^64)
        internal static readonly ulong[] Pow10 =
        {
            1UL, 10UL, 100UL, 1000UL, 10000UL, 100000UL, 1000000UL, 10000000UL, 100000000UL,
            1000000000UL, 10000000000UL, 100000000000UL, 1000000000000UL, 10000000000000UL,
            100000000000000UL, 1000000000000000UL, 10000000000000000UL, 100000000000000000UL,
            1000000000000000000UL, 10000000000000000000UL,
        };

        // 10^0 .. 10^38 as 128 bits (10^38 < 2^128); field initializers, no static constructor
        // (beforefieldinit: no initialization check left in the hot paths)
        internal static readonly ulong[] Pow10Hi = Pow10Table(high: true), Pow10Lo = Pow10Table(high: false);

        private static ulong[] Pow10Table(bool high)
        {
            var t = new ulong[39];
            ulong hi = 0, lo = 1;
            for (int i = 0; i < 39; i++)
            {
                t[i] = high ? hi : lo;
                if (i == 38) break;
                ulong h1 = FullHelper.BigMul(lo, 10, out lo);
                hi = hi * 10 + h1;
            }
            return t;
        }

        // decimal digits of x (1 for 0)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int Digits(ulong x)
        {
            int bits = 64 - FullHelper.LeadingZeroCount(x | 1);
            int t = (bits * 1233) >> 12;   // floor(bits·log10 2), at most one too small
            return t + ((x | 1) >= Pow10[t] ? 1 : 0);   // (| 1: 0 counts as 1 digit; 10^t is even for t ≥ 1)
        }

        // decimal digits of the 128-bit (hi, lo) (1 for 0)
        internal static int Digits(ulong hi, ulong lo)
        {
            if (hi == 0) return Digits(lo);
            int bits = 128 - FullHelper.LeadingZeroCount(hi);
            int t = (bits * 1233) >> 12;
            bool ge = hi > Pow10Hi[t] || (hi == Pow10Hi[t] && lo >= Pow10Lo[t]);
            return ge ? t + 1 : t;
        }

        // (hi, lo) *= m; false (unchanged) when the product needs more than 96 bits
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool Mul96By64(ref ulong hi, ref ulong lo, ulong m)
        {
            ulong h1 = FullHelper.BigMul(lo, m, out ulong l1);
            ulong h2 = FullHelper.BigMul(hi, m, out ulong l2);
            ulong t = h1 + l2;
            if (h2 != 0 || t < h1 || t > U32) return false;
            hi = t;
            lo = l1;
            return true;
        }

        // (hi, lo) *= 10^k for any k ≥ 0; false when the product needs more than 96 bits
        internal static bool MulPow10(ref ulong hi, ref ulong lo, long k)
        {
            ulong h = hi, l = lo;
            while (k > 0)
            {
                int step = k > 19 ? 19 : (int)k;
                if (!Mul96By64(ref h, ref l, Pow10[step])) return false;
                k -= step;
            }
            hi = h;
            lo = l;
            return true;
        }

        // (hi, lo) *= m in 128 bits; false when the product needs more than 128 bits
        internal static bool Mul128By64(ref ulong hi, ref ulong lo, ulong m)
        {
            ulong h1 = FullHelper.BigMul(lo, m, out ulong l1);
            ulong h2 = FullHelper.BigMul(hi, m, out ulong l2);
            ulong t = h1 + l2;
            if (h2 != 0 || t < h1) return false;
            hi = t;
            lo = l1;
            return true;
        }

        // (hi, lo) /= d, the remainder returned (any 128-bit dividend)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong DivBy64(ref ulong hi, ref ulong lo, ulong d)
        {
            ulong q1 = hi / d, r1 = hi - q1 * d;
            ulong q0 = FullHelper.Div128(r1, lo, d, out ulong r);
            hi = q1;
            lo = q0;
            return r;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int CompareMagnitude(ulong ah, ulong al, ulong bh, ulong bl) =>
            ah != bh ? (ah < bh ? -1 : 1) : al != bl ? (al < bl ? -1 : 1) : 0;
    }
}
