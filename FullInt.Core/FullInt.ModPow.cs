using System;

namespace FullNumerics
{
    // value^exponent mod modulus. Left-to-right sliding window over the exponent's bits (a table of
    // the odd powers, one multiplication a window, a squaring a bit). An odd modulus works in
    // Montgomery form (no division in the loop: each product is reduced by the modulus's word
    // inverse); an even one multiplies and divides.
    internal static class ModPower
    {
        // an odd modulus works in Montgomery form at any length (tests move this to take the plain way);
        // x64 .NET 8, a short exponent, plain / Montgomery: 128 words 0.89, 256 0.96, 512-2048 1.19-1.27
        internal static int MontgomeryUpTo = int.MaxValue;

        // from this many words the Montgomery product is built from whole products (the native
        // multiplication: x·y, the low half by -m^-1, the product by m) instead of the one-pass loop;
        // x64 .NET 8 against BigInteger, loop / products: 4 words 4.1x / 2.3x, 8 7.0x / 7.8x, 16 4.7x / 8.6x;
        // the x64 native core with the loop in asm (MontMul.asm), its time / the products': 8 words 0.44,
        // 12 0.65, 16 0.84, 20 0.87, 24 0.96, 32 1.11
        internal static int RedcFrom = HasNativeMontMul() ? 24 : 8;   // tests set it to run either way

        public static FullInt Of(FullInt value, FullInt exponent, FullInt modulus)
        {
            var m = FullInt.Abs(modulus);
            if (m.IsOne) return new FullInt();
            bool negate = value.IsNegative && !exponent.IsEven;
            if (exponent.IsZero) return new FullInt(1);
            var b = FullInt.Abs(value) % m;
            if (b.IsZero) return new FullInt();
            var e = exponent.ToWords(WordOrder.LeastSignificantFirst);
            long bits = exponent.GetBitLength();

            var mw = m.ToWords(WordOrder.LeastSignificantFirst);
            FullInt r = mw.Length == 1 ? new FullInt(OneWord(b.ToWords(WordOrder.LeastSignificantFirst)[0], e, bits, mw[0]))
                : m.IsEven || mw.Length > MontgomeryUpTo ? Plain(b, e, bits, m)
                : mw.Length >= RedcFrom ? MontgomeryRedc(b, e, bits, m, mw.Length)
                : Montgomery(b, e, bits, mw);
            return negate && !r.IsZero ? -r : r;
        }

        // window width by the exponent's length (the table costs 2^(k-1) products)
        private static int Window(long bits) =>
            bits > 671 ? 6 : bits > 239 ? 5 : bits > 79 ? 4 : bits > 23 ? 3 : bits > 7 ? 2 : 1;

        private static bool Bit(ulong[] e, long i) => ((e[i >> 6] >> (int)(i & 63)) & 1) != 0;

        // The sliding window over the bits of e (top bit bits-1), on any representation: odd[j]
        // holds x^(2j+1); mul(r, a, b) and sqr(r, a) write r, which never aliases a or b.
        private static T Slide<T>(T[] odd, ulong[] e, long bits, Func<T> alloc, Action<T, T, T> mul, Action<T, T> sqr, T one)
        {
            T acc = alloc(), tmp = alloc();
            bool started = false;
            long i = bits - 1;
            while (i >= 0)
            {
                if (!Bit(e, i))
                {
                    if (started) { sqr(tmp, acc); Swap(ref acc, ref tmp); }
                    i--;
                    continue;
                }
                // the longest window [i .. low] of at most k bits ending in a 1
                int k = odd.Length switch { 1 => 1, 2 => 2, 4 => 3, 8 => 4, 16 => 5, _ => 6 };
                long low = Math.Max(i - k + 1, 0);
                while (!Bit(e, low)) low++;
                int w = 0;
                for (long j = i; j >= low; j--) w = (w << 1) | (Bit(e, j) ? 1 : 0);
                if (started)
                {
                    for (long j = i; j >= low; j--) { sqr(tmp, acc); Swap(ref acc, ref tmp); }
                    mul(tmp, acc, odd[w >> 1]);
                    Swap(ref acc, ref tmp);
                }
                else
                {
                    mul(acc, odd[w >> 1], one);
                    started = true;
                }
                i = low - 1;
            }
            return acc;
        }

        private static T[] OddPowers<T>(T x, int k, Func<T> alloc, Action<T, T, T> mul, Action<T, T> sqr)
        {
            var odd = new T[1 << (k - 1)];
            odd[0] = x;
            if (odd.Length > 1)
            {
                T x2 = alloc();
                sqr(x2, x);
                for (int j = 1; j < odd.Length; j++)
                {
                    odd[j] = alloc();
                    mul(odd[j], odd[j - 1], x2);
                }
            }
            return odd;
        }

        // ---- even modulus or long: the native multiplication and division ----

        private static FullInt Plain(FullInt b, ulong[] e, long bits, FullInt m)
        {
            var t = new FullInt();
            void Mul(FullInt r, FullInt x, FullInt y)
            {
                FullInt.Multiply(t, x, y);
                FullInt.Remainder(r, t, m);
            }
            void Sqr(FullInt r, FullInt x) => Mul(r, x, x);
            FullInt Alloc() => new FullInt();
            var odd = OddPowers(b, Window(bits), Alloc, Mul, Sqr);
            return Slide(odd, e, bits, Alloc, Mul, Sqr, new FullInt(1));
        }

        // ---- odd modulus: Montgomery form, x·R mod m with R = 2^(64n) ----

        private static FullInt Montgomery(FullInt b, ulong[] e, long bits, ulong[] mw)
        {
            int n = mw.Length;
            ulong inv = NegInverse(mw[0]);
            if (NativeMontMul)   // x64: the whole window in the native core (pinned once, the kernel by pointer)
            {
                var res = new ulong[n];
                NativeMontPow(res, Words((b << (64 * n)) % FullInt.FromWords(mw, WordOrder.LeastSignificantFirst), n),
                    e, bits, Window(bits), mw, inv);
                return FullInt.FromWords(res, WordOrder.LeastSignificantFirst);
            }
            var t = new ulong[n + 2];
            void Mul(ulong[] r, ulong[] x, ulong[] y) => MontMul(r, x, y, mw, inv, t);
            void Sqr(ulong[] r, ulong[] x) => MontMul(r, x, x, mw, inv, t);
            ulong[] Alloc() => new ulong[n];

            var m = FullInt.FromWords(mw, WordOrder.LeastSignificantFirst);
            var x = Words((b << (64 * n)) % m, n);   // b·R mod m
            var one = Alloc();
            one[0] = 1;                                 // MontMul(a, 1) = a·R^-1: out of the form
            var rR = Words((new FullInt(1) << (64 * n)) % m, n);   // 1·R: the form's one

            var odd = OddPowers(x, Window(bits), Alloc, Mul, Sqr);
            var acc = Slide(odd, e, bits, Alloc, Mul, Sqr, rR);
            var r = Alloc();
            MontMul(r, acc, one, mw, inv, t);
            return FullInt.FromWords(r, WordOrder.LeastSignificantFirst);
        }

        // ---- one word: the same window on plain words - Montgomery with R = 2^64 for an odd
        // modulus, the 128/64 division for an even one ----

        private static ulong OneWord(ulong b, ulong[] e, long bits, ulong m)
        {
            int k = Window(bits);
            ulong[] Alloc() => new ulong[1];
            if ((m & 1) != 0)
            {
                ulong inv = NegInverse(m);
                void Mul(ulong[] r, ulong[] x, ulong[] y)
                {
                    ulong hi = FullHelper.BigMul(x[0], y[0], out ulong lo);
                    ulong qh = FullHelper.BigMul(lo * inv, m, out _);
                    ulong s = hi + qh, t = s + (lo != 0 ? 1UL : 0);   // lo + q·m's low word is 0 or 2^64
                    if (s < hi || t < s || t >= m) t -= m;
                    r[0] = t;
                }
                void Sqr(ulong[] r, ulong[] x) => Mul(r, x, x);
                FullHelper.Div128(b, 0, m, out ulong x0);    // b·R mod m
                FullHelper.Div128(1, 0, m, out ulong rR);    // R mod m
                var odd = OddPowers(new[] { x0 }, k, Alloc, Mul, Sqr);
                var acc = Slide(odd, e, bits, Alloc, Mul, Sqr, new[] { rR });
                var r = Alloc();
                Mul(r, acc, new ulong[] { 1 });
                return r[0];
            }
            else
            {
                void Mul(ulong[] r, ulong[] x, ulong[] y)
                {
                    ulong hi = FullHelper.BigMul(x[0], y[0], out ulong lo);
                    FullHelper.Div128(hi, lo, m, out r[0]);
                }
                void Sqr(ulong[] r, ulong[] x) => Mul(r, x, x);
                var odd = OddPowers(new[] { b }, k, Alloc, Mul, Sqr);
                return Slide(odd, e, bits, Alloc, Mul, Sqr, new ulong[] { 1 })[0];
            }
        }

        // ---- Montgomery with whole products, most significant word first, n words each: T = x·y (a
        // square when x is y), q = (T mod R)·m' mod R with m' = -m^-1 mod R, then (T + q·m) / R: the
        // low halves sum to 0 or exactly R, so only the carry of the low half is needed ----

        private sealed class Redc
        {
            private readonly int n;
            private readonly ulong[] m, mp, t, u, q;
            private readonly IFullIntCore core = FullIntEngine.Core;

            public Redc(FullInt mod, int words)
            {
                n = words;
                t = new ulong[2 * n];
                u = new ulong[2 * n];
                q = new ulong[n];
                int bits = 64 * n;
                var mask = (new FullInt(1) << bits) - 1;
                var x = new FullInt(0 - NegInverse(mod.ToWords(WordOrder.LeastSignificantFirst)[0]));   // m^-1 mod 2^64
                for (int b = 64; b < bits; b *= 2) x = (x * (2 - mod * x)) & mask;   // Newton: doubles the bits
                m = High(mod);
                mp = High(-x & mask);
            }

            public ulong[] High(FullInt v)
            {
                var w = v.ToWords(WordOrder.MostSignificantFirst);
                if (w.Length == n) return w;
                var r = new ulong[n];
                w.AsSpan().CopyTo(r.AsSpan(n - w.Length));
                return r;
            }

            public void Mul(ulong[] r, ulong[] x, ulong[] y)
            {
                Karatsuba.Multiply(core, x, y, t);
                Karatsuba.MultiplyLow(core, t.AsSpan(n), mp, q);
                Karatsuba.Multiply(core, q, m, u);
                ulong c = 0;
                for (int j = n; j < 2 * n; j++) c |= t[j];
                c = c != 0 ? 1UL : 0;
                for (int j = n - 1; j >= 0; j--)
                {
                    ulong s = t[j] + c;
                    c = s < c ? 1UL : 0;
                    s += u[j];
                    c += s < u[j] ? 1UL : 0;
                    r[j] = s;
                }
                bool ge = c != 0;
                if (!ge)
                {
                    ge = true;
                    for (int j = 0; j < n; j++)
                        if (r[j] != m[j]) { ge = r[j] > m[j]; break; }
                }
                if (ge)
                {
                    ulong borrow = 0;
                    for (int j = n - 1; j >= 0; j--)
                    {
                        ulong a = r[j], s = a - m[j] - borrow;
                        borrow = (a < m[j] || (a == m[j] && borrow != 0)) ? 1UL : 0;
                        r[j] = s;
                    }
                }
            }
        }

        private static FullInt MontgomeryRedc(FullInt b, ulong[] e, long bits, FullInt m, int n)
        {
            var z = new Redc(m, n);
            void Mul(ulong[] r, ulong[] x, ulong[] y) => z.Mul(r, x, y);
            void Sqr(ulong[] r, ulong[] x) => z.Mul(r, x, x);
            ulong[] Alloc() => new ulong[n];
            var x = z.High((b << (64 * n)) % m);
            var rR = z.High((new FullInt(1) << (64 * n)) % m);
            var one = Alloc();
            one[n - 1] = 1;
            var odd = OddPowers(x, Window(bits), Alloc, Mul, Sqr);
            var acc = Slide(odd, e, bits, Alloc, Mul, Sqr, rR);
            var r = Alloc();
            z.Mul(r, acc, one);
            return FullInt.FromWords(r, WordOrder.MostSignificantFirst);
        }

        private static ulong[] Words(FullInt v, int n)
        {
            var w = v.ToWords(WordOrder.LeastSignificantFirst);
            if (w.Length != n) Array.Resize(ref w, n);
            return w;
        }

        // the x64 native core: the Montgomery product is MontMul.asm (the running sum in r, no scratch)
        private static readonly bool NativeMontMul = HasNativeMontMul();

        // x64 only: on AArch64 the native core is FullIntCoreNative64 too, without this kernel
        private static bool HasNativeMontMul() =>
            System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64
            && FullIntEngine.Core is FullIntCoreNative64;

        // apart: Mono (iOS, Android) runs FullIntCoreNative64's type initializer when it compiles a
        // method that names the class
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void NativeMontPow(ulong[] r, ulong[] x, ulong[] e, long bits, int k, ulong[] m, ulong inv) =>
            FullIntCoreNative64.MontPow(r, x, e, bits, k, m, inv);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void NativeMontMulCall(ulong[] r, ulong[] x, ulong[] y, ulong[] m, ulong inv) =>
            FullIntCoreNative64.MontMul(r, x, y, m, inv);

        // -m^-1 mod 2^64 for odd m: Newton's iteration doubles the correct bits (3, 6, ... 96)
        internal static ulong NegInverse(ulong m)
        {
            ulong x = m;                      // m·m ≡ 1 mod 8: 3 bits
            for (int i = 0; i < 5; i++) x *= 2 - m * x;
            return 0 - x;
        }

        // r = x·y·R^-1 mod m (x, y < m; r must not alias x or y), operand by operand (CIOS): each
        // word of y is multiplied in, then one multiple of m clears the lowest word and the sum
        // moves down a word. t: n + 2 words of scratch.
        internal static void MontMul(ulong[] r, ulong[] x, ulong[] y, ulong[] m, ulong inv, ulong[] t)
        {
            if (NativeMontMul) { NativeMontMulCall(r, x, y, m, inv); return; }   // x64/MontMul.asm
            int n = m.Length;
            Array.Clear(t, 0, n + 2);
            for (int i = 0; i < n; i++)
            {
                ulong yi = y[i], c = 0, hi, lo;
                for (int j = 0; j < n; j++)
                {
                    hi = FullHelper.BigMul(x[j], yi, out lo);
                    lo += t[j];
                    hi += lo < t[j] ? 1UL : 0;
                    lo += c;
                    hi += lo < c ? 1UL : 0;
                    t[j] = lo;
                    c = hi;
                }
                ulong s = t[n] + c;
                t[n + 1] += s < c ? 1UL : 0;
                t[n] = s;

                ulong q = t[0] * inv;
                hi = FullHelper.BigMul(q, m[0], out lo);
                lo += t[0];
                c = hi + (lo < t[0] ? 1UL : 0);   // lo is 0
                for (int j = 1; j < n; j++)
                {
                    hi = FullHelper.BigMul(q, m[j], out lo);
                    lo += t[j];
                    hi += lo < t[j] ? 1UL : 0;
                    lo += c;
                    hi += lo < c ? 1UL : 0;
                    t[j - 1] = lo;
                    c = hi;
                }
                s = t[n] + c;
                t[n - 1] = s;
                t[n] = t[n + 1] + (s < c ? 1UL : 0);
                t[n + 1] = 0;
            }
            // t < 2m: subtract m once if t >= m
            bool ge = t[n] != 0;
            if (!ge)
            {
                ge = true;
                for (int j = n - 1; j >= 0; j--)
                {
                    if (t[j] != m[j]) { ge = t[j] > m[j]; break; }
                }
            }
            if (ge)
            {
                ulong borrow = 0;
                for (int j = 0; j < n; j++)
                {
                    ulong a = t[j], d = a - m[j] - borrow;
                    borrow = (a < m[j] || (a == m[j] && borrow != 0)) ? 1UL : 0;
                    r[j] = d;
                }
            }
            else
            {
                Array.Copy(t, r, n);
            }
        }

        private static void Swap<T>(ref T a, ref T b)
        {
            T t = a;
            a = b;
            b = t;
        }
    }
}
