using System;
using System.Threading;

namespace FullNumerics
{
    // The number of decimal digits, in integers only (no double). From the bit length b the digits
    // are floor((b - 1)·log10 2) + 1 or one more. Whether |x| reaches the next power 10^d is decided
    // by the bit length of 10^d (floor(d·log2 10) + 1) where that is enough - about seven bit lengths
    // in ten hold no power of 10 - then by the top 64 bits of 5^d with a proven error bound, and only
    // when |x| is that close to 10^d exactly: |x| >= 10^d = 5^d·2^d exactly when
    // floor(|x| / 2^d) >= 5^d, compared word by word without a shifted copy. Both logarithms are
    // truncated 64-bit fractions, so an estimate can only fall short; the margins below allow for
    // that, and the exact comparison settles every case they leave open.
    public sealed partial class FullInt
    {
        private const ulong Log10Of2 = 0x4D104D427DE7FBCCUL;       // floor(log10(2)·2^64)
        private const ulong Log2Of10Frac = 0x5269E12F346E2BF9UL;   // floor((log2(10) - 3)·2^64)
        private const int Pow5Cached = 1024;

        internal static readonly ulong[] SmallPow10 =
        {
            1UL, 10UL, 100UL, 1_000UL, 10_000UL, 100_000UL, 1_000_000UL, 10_000_000UL,
            100_000_000UL, 1_000_000_000UL, 10_000_000_000UL, 100_000_000_000UL,
            1_000_000_000_000UL, 10_000_000_000_000UL, 100_000_000_000_000UL,
            1_000_000_000_000_000UL, 10_000_000_000_000_000UL, 100_000_000_000_000_000UL,
            1_000_000_000_000_000_000UL, 10_000_000_000_000_000_000UL,
        };

        // 5^d for d < Pow5Cached, made on first use; never handed out (FullInt is mutable)
        private static readonly FullInt?[] _pow5 = new FullInt?[Pow5Cached];

        /// <summary>The number of decimal digits of the magnitude (1 for 0; the sign not counted).</summary>
        public long GetDecimalDigitCount()
        {
            var w = _value;
            int top = 0;
            while (top < w.Length && w[top] == 0) top++;
            if (top == w.Length) return 1;
            if (top == w.Length - 1)
            {
                ulong v = w[top];
                int t = ((64 - FullHelper.LeadingZeroCount(v)) * 1233) >> 12;   // 1233 / 4096 ~ log10 2
                return t + 1 - (v < SmallPow10[t] ? 1 : 0);
            }
            long b = (long)(w.Length - top) * 64 - FullHelper.LeadingZeroCount(w[top]);
            // 10^k <= 2^(b-1) <= |x| for k = floor((b - 1)·log10 2): at least k + 1 digits
            long d = (long)FullHelper.BigMul((ulong)(b - 1), Log10Of2, out _) + 1;
            while (AtLeastPow10(w, top, b, d)) d++;   // at most twice
            return d;
        }

        // |x| >= 10^d, for the magnitude w[top..] (w[top] != 0) of b bits
        private static bool AtLeastPow10(ulong[] w, int top, long b, long d)
        {
            // floor(d·log2 10) is c or c + 1; 10^d has that plus one bits
            long c = 3 * d + (long)FullHelper.BigMul((ulong)d, Log2Of10Frac, out _);
            if (c + 2 <= b - 1) return true;   // 10^d < 2^(b-1) <= |x|
            if (c + 1 > b) return false;       // 10^d >= 2^b > |x|
            if (d >= Pow5Cached)   // below, the cached power decides at its top word but for a near tie
            {
                int pre = CompareTop(w, top, b, d);
                if (pre != 0) return pre > 0;
            }
            return CompareShifted(w, top, d, Pow5(d)._value) >= 0;
        }

        // |x| against 10^d by the top 64 bits: 1 or -1 when that decides, 0 when it does not. 5^d
        // ~ A·2^e by binary powering, every product truncated to its top 64 bits: the relative error
        // at most doubles with a squaring and grows by 2^-63 with a truncation, under 4d·2^-63 in
        // all, so A·2^e <= 5^d < (A + 16d + 64)·2^e.
        private static int CompareTop(ulong[] w, int top, long b, long d)
        {
            ulong a = 1UL << 63;
            long e = -63;
            for (int i = 63 - FullHelper.LeadingZeroCount((ulong)d); i >= 0; i--)
            {
                ulong hi = FullHelper.BigMul(a, a, out ulong lo);
                if ((long)hi < 0) { a = hi; e = 2 * e + 64; }
                else { a = (hi << 1) | (lo >> 63); e = 2 * e + 63; }
                if (((d >> i) & 1) != 0)
                {
                    hi = FullHelper.BigMul(a, 5, out lo);   // hi in 2..4
                    int s = 64 - FullHelper.LeadingZeroCount(hi);
                    a = (hi << (64 - s)) | (lo >> s);
                    e += s;
                }
            }
            ulong margin = 16 * (ulong)d + 64;
            long f = e + d;   // 10^d in [a·2^f, (a + margin)·2^f)
            int lz = FullHelper.LeadingZeroCount(w[top]);
            ulong x = lz == 0 ? w[top] : (w[top] << lz) | (w[top + 1] >> (64 - lz));
            long sx = b - 64;   // |x| in [x·2^sx, (x + 1)·2^sx)
            if (sx >= f + 2) return 1;    // |x| >= 2^(f+65) > (a + margin)·2^f
            if (sx <= f - 2) return -1;   // |x| < 2^(f+62) < a·2^f
            int kx = sx > f ? 1 : 0, kt = f > sx ? 1 : 0;   // in units of 2^min(sx, f)
            if (Ge128(x, 0, kx, a, margin, kt)) return 1;      // x·2^kx >= (a + margin)·2^kt
            if (Ge128(a, 0, kt, x, 1, kx)) return -1;          // a·2^kt >= (x + 1)·2^kx
            return 0;
        }

        // (u + du)·2^ku >= (v + dv)·2^kv, ku and kv 0 or 1
        private static bool Ge128(ulong u, ulong du, int ku, ulong v, ulong dv, int kv)
        {
            ulong ul = u + du, uh = ul < u ? 1UL : 0;
            ulong vl = v + dv, vh = vl < v ? 1UL : 0;
            if (ku != 0) { uh = (uh << 1) | (ul >> 63); ul <<= 1; }
            if (kv != 0) { vh = (vh << 1) | (vl >> 63); vl <<= 1; }
            return uh != vh ? uh > vh : ul >= vl;
        }

        internal static FullInt Pow5(long d)
        {
            if (d < Pow5Cached)
            {
                var p = Volatile.Read(ref _pow5[d]);
                if (p == null)
                {
                    p = Pow(new FullInt(5), (int)d);
                    Volatile.Write(ref _pow5[d], p);   // a race makes the same value twice
                }
                return p;
            }
            // the last long power is kept: FullDecimal asks for the same scale again and again
            var last = Volatile.Read(ref _lastPow5);
            if (last != null && last.Exponent == d) return last.Value;
            FullInt v;
            if (d <= int.MaxValue) v = Pow(new FullInt(5), (int)d);
            else
            {
                var h = Pow5(d >> 1);
                var r = h * h;
                v = (d & 1) != 0 ? r * 5 : r;
            }
            Volatile.Write(ref _lastPow5, new CachedPower(d, v));
            return v;
        }

        // a power kept with its exponent (never handed out: FullInt is mutable)
        internal sealed class CachedPower
        {
            public readonly long Exponent;
            public readonly FullInt Value;
            public CachedPower(long exponent, FullInt value) { Exponent = exponent; Value = value; }
        }
        private static CachedPower? _lastPow5;

        // whether 2·|x| < 10^k is certain from the bit length alone: 2·|x| < 2^(b+1) <= 2^c <= 10^k
        // with c a lower bound of k·log2 10 (then the quotient by 10^k is 0 and rounds as below a half)
        internal static bool BelowHalfPow10(FullInt x, int k)
        {
            long c = 3L * k + (long)FullHelper.BigMul((ulong)k, Log2Of10Frac, out _);
            return x.MagnitudeBitLength() + 1 <= c;
        }

        // floor(x / 2^shift) against p: x = w[top..], p most significant first (leading zeros allowed)
        private static int CompareShifted(ulong[] w, int top, long shift, ulong[] p)
        {
            int xLen = w.Length - top;
            int pTop = 0;
            while (pTop < p.Length && p[pTop] == 0) pTop++;
            int pLen = p.Length - pTop;
            long ws = shift >> 6;
            if (ws >= xLen) return pLen == 0 ? 0 : -1;
            int bs = (int)(shift & 63);
            int nX = xLen - (int)ws;   // the words of floor(x / 2^shift), the top one may be 0
            for (int j = Math.Max(nX, pLen) - 1; j >= 0; j--)
            {
                ulong a = 0;
                if (j < nX)
                {
                    int k = j + (int)ws;   // little-endian index into x
                    a = w[w.Length - 1 - k] >> bs;
                    if (bs != 0 && k + 1 < xLen) a |= w[w.Length - 2 - k] << (64 - bs);
                }
                ulong q = j < pLen ? p[p.Length - 1 - j] : 0;
                if (a != q) return a > q ? 1 : -1;
            }
            return 0;
        }
    }
}
