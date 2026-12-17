using System;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

namespace FullNumerics
{
    /// <summary>
    /// Burnikel–Ziegler recursive division (Burnikel, Ziegler: "Fast Recursive Division", 1998)
    /// on top of the core: the leaves are the core's Div (the asm Knuth division), the products
    /// go through <see cref="Karatsuba"/>. The cost follows the multiplication: about 2·M(n)·log n
    /// instead of the basecase's n².
    ///
    /// Limbs are big-endian (index 0 = most significant word): a number's top half is its first
    /// words, so halves and blocks are plain slices.
    ///
    ///   Div2n1n(A, B):  A (2n words) &lt; B·β^n, B (n words) with its top bit set
    ///     A = [A1 A2 A3 A4] (n/2 words each)
    ///     Q1, R = Div3n2n([A1 A2 A3], B);  Q2, S = Div3n2n([R A4], B);  Q = [Q1 Q2], remainder S
    ///   Div3n2n(A, B):  A (3k words) &lt; B·β^k, B = [B1 B2] (k words each)
    ///     A1 &lt; B1:  Q̂, R1 = Div2n1n([A1 A2], B1)      otherwise  Q̂ = β^k - 1, R1 = A2 + B1
    ///     R̂ = [R1 A3] - Q̂·B2;  while R̂ &lt; 0: R̂ += B, Q̂ -= 1   (at most twice)
    ///
    /// The divisor is shifted left so that its length is n = j·2^k (j &lt; Threshold, so the
    /// recursion halves down to the basecase) and its top bit is set; the dividend is shifted by
    /// the same and cut into blocks of n words, divided from the top, schoolbook-style.
    /// </summary>
    internal static class BurnikelZiegler
    {
        /// <summary>
        /// Inside the recursion, blocks below this many words (or odd) go to the core's Div.
        /// The engine uses Burnikel–Ziegler from 2·Threshold words of divisor and of quotient:
        /// below that the shifts and work buffers cost more than the recursion saves.
        /// 48 as in C++ (x64, Zen 3, 2N / N, warmed: 128 words 9.7 us against the core's Div 12.9,
        /// 256 words 27.7 against 29.0 at 96, equal above). It was 96 while every core call paid
        /// the full P/Invoke transition (128-word divisions were then 10-20% slower through it).
        /// x64 with the native core's mulx division kernel (BMI2 + ADX, its additive pass): 64
        /// (Zen 3, 2N / N, 5 rounds, of 48: a % b 96 words 0.72, 192 0.95, 384 0.96, the rest
        /// 0.95-1.01); higher speeds a % b to 192 words up but costs a / b at 512 1.13 (as in C++).
        /// </summary>
        public static int Threshold { get => SettingsSnapshot.Current.Bz; set => SettingsSnapshot.Set(s => s.Bz = value); }
        internal static readonly int DefaultThreshold = AdxDivision() ? 64 : 48;

        // the native x64 core with BMI2 + ADX and the reciprocal kernels (not under FULLINT_CPU=baseline)
        private static bool AdxDivision()
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return false;
            try { return NativeFeatures() == 11; }
            catch (Exception) { return false; }   // no native library: the managed core
        }

        // apart: Mono (iOS, Android) runs FullIntCoreNative64's type initializer when it compiles a
        // method that names the class - before the try above, out of its reach
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int NativeFeatures() => FullIntCoreNative64.CpuFeatures & 11;

        /// <summary>
        /// The core.Div contract: a and b without leading zero words, a.Length &gt;= b.Length;
        /// q: a.Length - b.Length + 1 words, r: b.Length + 2 words (the value right-aligned).
        /// </summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r) =>
            DivRem(core, a, b, q, r, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot (the operation's, taken once at its start).</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, SettingsSnapshot cfg) =>
            DivRem(core, a, b, q, r, cfg.Bz, cfg);

        /// <summary>Same, with an explicit threshold (tests and tuning; at least 2).</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int threshold) =>
            DivRem(core, a, b, q, r, threshold, SettingsSnapshot.Current);

        private static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int threshold, SettingsSnapshot cfg)
        {
            if (threshold < 2) throw new ArgumentOutOfRangeException(nameof(threshold));
            int la = a.Length, lb = b.Length;

            // n = j·m >= lb, m = 2^k the smallest with m·threshold > lb, so j < threshold
            int m = 1;
            while ((long)m * threshold <= lb) m *= 2;
            int n = (lb + m - 1) / m * m;
            int sigma = (n - lb) * 64 + FullHelper.LeadingZeroCount(b[0]);

            // B' = B << sigma: exactly n words, top bit set
            var bShifted = new ulong[lb + sigma / 64 + 1];
            core.ShiftLeft(b, sigma, bShifted);
            Span<ulong> bn = bShifted.AsSpan(bShifted.Length - n);

            // A' = A << sigma: [top: n + h words][c blocks of n words], 0 <= h < n
            var aShifted = new ulong[la + sigma / 64 + 1];
            core.ShiftLeft(a, sigma, aShifted);
            Span<ulong> at = FullHelper.DeleteZeros(aShifted);
            int c = (at.Length - n) / n, h = at.Length - n - c * n;
            var quotient = new ulong[1 + h + c * n];   // [0 or 1][h words][c blocks]

            // The top part. Its top n words are below β^n <= 2·B' (B' has its top bit set): if not
            // below B', that quotient word is 1 and B' is subtracted once. Then its h quotient
            // words by one unbalanced step (Div3n2n with a k = h split of B'). The textbook pads
            // A' to whole blocks with its top bit clear instead: an extra, nearly empty block that
            // costs a whole Div2n1n (half of all numbers; 4096 / 2048 words ~2x, 8192 / 4096 more).
            var ri = new ulong[n];
            // one work buffer for the whole recursion (was a few arrays per node): Div2n1n(n) takes
            // n + n/2 + Div3n2n, which takes 2n + 1 + Div2n1n(ceil(n/2)): <= 7n + O(log n) + a leaf
            // (2·threshold + 3); the top part Div3n2n(k = h < n) 2n + 1 more
            ulong[] scratch = System.Buffers.ArrayPool<ulong>.Shared.Rent(10 * n + 2 * threshold + 128);
            var tt = at.Slice(0, n + h).ToArray();
            Span<ulong> topN = tt.AsSpan(0, n);
            if (CompareEqualLength(topN, bn) >= 0)
            {
                core.Sub(topN, bn, topN);
                quotient[0] = 1;
            }
            if (h == 0) topN.CopyTo(ri);
            else Div3n2n(core, tt, bn, quotient.AsSpan(1, h), ri, threshold, cfg, scratch);

            // then from the top: Z = [R, next block], one n-word quotient block per step
            var zz = new ulong[2 * n];
            for (int p = 0; p < c; p++)
            {
                ri.AsSpan().CopyTo(zz);   // (an array to an array: explicit, older compilers find CopyTo ambiguous)
                at.Slice(n + h + p * n, n).CopyTo(zz.AsSpan(n));
                Div2n1n(core, zz, bn, quotient.AsSpan(1 + h + p * n, n), ri, threshold, cfg, scratch);
            }

            // q: the low q.Length words (the quotient fits; any words above are zero)
            q.Clear();
            if (q.Length >= quotient.Length) quotient.CopyTo(q.Slice(q.Length - quotient.Length));
            else quotient.AsSpan(quotient.Length - q.Length).CopyTo(q);

            // r = R' >> sigma: lb words, right-aligned in r
            r.Clear();
            core.ShiftRight(ri, sigma, r.Slice(r.Length - lb));
            System.Buffers.ArrayPool<ulong>.Shared.Return(scratch);
        }

        // A (2n) < B·β^n, B (n) with its top bit set -> Q (n), R (n)
        // scratch: Div2n1n(n) takes 3n/2 + Div3n2n, which takes 2n + 1 + Div2n1n(n/2); a leaf 2n + 3
        private static void Div2n1n(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int threshold, SettingsSnapshot cfg, Span<ulong> scratch)
        {
            int n = b.Length;
            if (n < threshold)
            {
                Basecase(core, a, b, q, r, scratch);
                return;
            }

            // an odd n splits into k1 = ceil(n/2) and k2 = floor(n/2) quotient words (was: the
            // kernel on the whole block, quadratic: a top part of 513 words took 1.2x the time of
            // the whole 2048 / 1024 division)
            int k1 = (n + 1) / 2, k2 = n / 2;
            Span<ulong> r1 = scratch.Slice(0, n + k2);   // [R, A4] for the second step (fully written)
            Span<ulong> rest = scratch.Slice(n + k2);
            Div3n2n(core, a.Slice(0, n + k1), b, q.Slice(0, k1), r1.Slice(0, n), threshold, cfg, rest);
            a.Slice(n + k1, k2).CopyTo(r1.Slice(n));
            Div3n2n(core, r1, b, q.Slice(k1, k2), r, threshold, cfg, rest);
        }

        // A (n + k) < B·β^k, B = [B1 B2] (n, top bit set; B1 k words) -> Q (k), R (n)
        private static void Div3n2n(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int threshold, SettingsSnapshot cfg, Span<ulong> scratch)
        {
            // k = q.Length: n / 2 inside the recursion; any 1 <= k < n for the top part of DivRem
            // (A: n + k words, B1: the top k words of B, B2: the other n - k)
            int n = b.Length, k = q.Length;
            Span<ulong> a1 = a.Slice(0, k), a2 = a.Slice(k, k), a3 = a.Slice(2 * k, n - k);
            Span<ulong> b1 = b.Slice(0, k), b2 = b.Slice(k, n - k);

            // X = [R1, A3] in n + 1 words (R1 can take k + 1 words)
            Span<ulong> x = scratch.Slice(0, n + 1), d = scratch.Slice(n + 1, n), rest = scratch.Slice(2 * n + 1);
            Span<ulong> r1 = x.Slice(0, k + 1);
            if (CompareEqualLength(a1, b1) < 0)
            {
                x[0] = 0;
                Div2n1n(core, a.Slice(0, 2 * k), b1, q, r1.Slice(1), threshold, cfg, rest);
            }
            else
            {
                // A1 = B1 here (A < B·β^k): Q̂ = β^k - 1, R1 = [A1 A2] - Q̂·B1 = A2 + B1
                q.Fill(ulong.MaxValue);
                core.Add(a2, b1, r1);
            }
            a3.CopyTo(x.Slice(k + 1));

            // R̂ = X - Q̂·B2, sign-magnitude in x
            Karatsuba.Multiply(core, q, b2, d, cfg);   // writes all of d
            bool negative = core.Sub(x, d, x) < 0;

            // R̂ < 0: R̂ += B, Q̂ -= 1. With |R̂| in x: |R̂| > B stays negative (|R̂| - B),
            // otherwise R̂ = B - |R̂| >= 0. Sub gives |x - B| either way.
            Span<ulong> one = stackalloc ulong[] { 1UL };
            while (negative)
            {
                core.Sub(q, one, q);
                negative = core.Sub(x, b, x) > 0;
            }

            x.Slice(1).CopyTo(r);   // R < B: the top word is zero
        }

        // the core's division on one block: A (2n) < B·β^n -> Q (n), R (n)
        private static void Basecase(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, Span<ulong> scratch)
        {
            int n = b.Length;
            Span<ulong> dividend = FullHelper.DeleteZeros(a);   // the kernels expect no leading zeros
            q.Clear();
            if (dividend.Length < n)   // A < β^(n-1) <= B
            {
                r.Clear();
                dividend.CopyTo(r.Slice(n - dividend.Length));
                return;
            }

            Span<ulong> qb = scratch.Slice(0, dividend.Length - n + 1), rb = scratch.Slice(qb.Length, n + 2);
            qb.Clear();
            rb.Clear();
            core.Div(dividend, b, qb, rb);

            // the quotient fits n words (A < B·β^n): any word above is zero
            if (qb.Length <= n) qb.CopyTo(q.Slice(n - qb.Length));
            else qb.Slice(qb.Length - n).CopyTo(q);
            rb.Slice(2).CopyTo(r);
        }

        /// <summary>
        /// The quotient alone (a / b without the remainder), about a fifth cheaper than
        /// <see cref="DivRem(IFullIntCore, Span{ulong}, Span{ulong}, Span{ulong}, Span{ulong})"/>
        /// (an approximate quotient with a guard word):
        ///   Q̃ ≈ floor(A·β / B) within a known error E (see Approx), one guard word below the
        ///   quotient; when that word is in [E, β - 1 - E], floor(A / B) = Q̃ / β exactly,
        ///   otherwise (a chance of about 2E / 2^64) the full division.
        /// a and b without leading zero words, a.Length &gt;= b.Length; q: a.Length - b.Length + 1 words.
        /// </summary>
        public static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q) =>
            Quotient(core, a, b, q, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot.</summary>
        public static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, SettingsSnapshot cfg) =>
            Quotient(core, a, b, q, cfg.Bz, cfg);

        /// <summary>
        /// <see cref="Quotient(IFullIntCore, Span{ulong}, Span{ulong}, Span{ulong})"/> splits (the top
        /// half exact, the low half approximately) from this many quotient words (at least 4: below,
        /// the low half would not get shorter). Tuned with `FullInt.Benchmarks quotsmall` (x64,
        /// Zen 3, 2N / N, of the core's Div): 0.87 at 64 words, 0.81 at 96, 0.79 at 128, 0.75 at
        /// 192 (16..48 within noise; 96 or more: 1.0 up to that size).
        /// </summary>
        public static int QuotientSplitFrom { get => SettingsSnapshot.Current.BzSplit; set => SettingsSnapshot.Set(s => s.BzSplit = value); }
        internal static readonly int DefaultQuotientSplitFrom = 32;

        /// <summary>
        /// The engine sends a / b here from this many divisor words with a quotient up to about as
        /// long, from QuotientFrom / 2 with one up to twice as long, from QuotientFrom / 4 with a
        /// longer one; shorter: the core's approximate quotient (<see cref="IFullIntCore.Quotient"/> -
        /// it keeps up longer, its passes cut short: x64, Zen 3, C++ against this, 2N / N: 0.67 at
        /// 48 words, 0.73 at 160, 0.95 at 192, 1.02 at 256; 3N / N: 0.87 at 48, 0.95 at 96-128,
        /// 1.30 at 192; 5N / N: 0.90 at 48-64, 1.07 at 96).
        /// </summary>
        // ARM64 wide cores (.NET): 636 - TryTune on Neoverse-N2, 3 runs, 0.96 of 224 (N1 kept 224)
        public static int QuotientFrom { get => SettingsSnapshot.Current.BzQuotient; set => SettingsSnapshot.Set(s => s.BzQuotient = value); }
        internal static readonly int DefaultQuotientFrom = ArmCpu.Wide ? 636 : 224;

        public static bool QuotientByKernel(int la, int lb) => QuotientByKernel(la, lb, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot.</summary>
        public static bool QuotientByKernel(int la, int lb, SettingsSnapshot cfg)
        {
            int qn = la - lb + 1, from = cfg.BzQuotient;
            return qn <= lb + 2 ? lb < from : qn <= 2 * lb + 2 ? lb < from * 5 / 8 : lb < from * 5 / 16;
        }

        /// <summary>Same, with an explicit threshold (tests and tuning; at least 2).</summary>
        public static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, int threshold) =>
            Quotient(core, a, b, q, threshold, SettingsSnapshot.Current);

        private static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, int threshold, SettingsSnapshot cfg)
        {
            if (threshold < 2) throw new ArgumentOutOfRangeException(nameof(threshold));
            int la = a.Length, n = b.Length;
            // work words on the stack up to Local words (an allocation each cost more than the
            // split saved on the small divisions), the heap above
            Span<ulong> rTmp = n + 2 <= Local ? stackalloc ulong[n + 2] : new ulong[n + 2];
            if (la - n + 2 < cfg.BzSplit && n <= la - n + 4)
            {
                // neither split nor cut below (see Approx): the exact division directly
                ExactQuotient(core, a, b, q, threshold, cfg);
                return;
            }
            Span<ulong> ae = la + 1 <= Local ? stackalloc ulong[la + 1] : new ulong[la + 1];   // A·β
            a.CopyTo(ae);
            ae[la] = 0;
            Span<ulong> qa = la - n + 2 <= Local ? stackalloc ulong[la - n + 2] : new ulong[la - n + 2];
            int err = Approx(core, ae, b, qa, threshold, cfg);
            ulong low = qa[qa.Length - 1];
            if (low >= (ulong)err && low <= ulong.MaxValue - (ulong)err)
            {
                qa.Slice(0, qa.Length - 1).CopyTo(q);
                return;
            }
            q.Clear();
            Exact(core, a, b, q, rTmp, threshold, cfg);
        }

        // Q̃ ≈ floor(A / B), returns E with |Q̃ - floor(A / B)| <= E, Q̃ >= 0. A may have leading
        // zero words, B not; q: at least the quotient's length, right-aligned, fully written.
        //   B longer than the quotient + 2 words: both cut down to that (the dropped words change
        //   the quotient by at most 1: B_t >= β^(qn+1), A/B >= A_t/(B_t + 1) >= A_t/B_t - 1/β).
        //   Otherwise the top half of the quotient exactly (with its remainder R), the low half
        //   approximately from [R, the low words of A] (which is then cut down again).
        private static int Approx(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, int threshold, SettingsSnapshot cfg)
        {
            q.Clear();
            a = FullHelper.DeleteZeros(a);
            int la = a.Length, n = b.Length;
            if (la < n || la == n && CompareEqualLength(a, b) < 0) return 0;
            int qn = la - n + 1;

            if (n > qn + 2)
            {
                int d = n - (qn + 2);
                return Approx(core, a.Slice(0, la - d), b.Slice(0, n - d), q, threshold, cfg) + 1;
            }
            // below: the split costs more than it saves (and from 4 on only does the low half get
            // shorter: qn = 2 would split into a low half of 2 again, for ever)
            if (qn < Math.Max(4, cfg.BzSplit))
            {
                ExactQuotient(core, a, b, q, threshold, cfg);
                return 0;
            }
            // (cut down above) a size the core's quotient does faster than a split: the low half of
            // a longer quotient comes here (C++ on Zen 3, 259 / 131 words: 6.3 us against 9.1 split)
            if (QuotientByKernel(la, n, cfg))
            {
                core.Quotient(a, b, q.Slice(q.Length - qn));
                return 0;
            }

            int k = qn / 2;
            Span<ulong> qq = q.Slice(q.Length - qn);
            Span<ulong> rem = n + 2 <= Local ? stackalloc ulong[n + 2] : new ulong[n + 2];
            Exact(core, a.Slice(0, la - k), b, qq.Slice(0, qn - k), rem, threshold, cfg);
            Span<ulong> x = n + k <= Local ? stackalloc ulong[n + k] : new ulong[n + k];   // [R, the low k words of A]
            rem.Slice(2).CopyTo(x);
            a.Slice(la - k).CopyTo(x.Slice(n));
            Span<ulong> ql = k + 1 <= Local ? stackalloc ulong[k + 1] : new ulong[k + 1];
            int e = Approx(core, x, b, ql, threshold, cfg);
            core.Add(qq, ql, qq);                                          // the low k words are zero; a carry goes up
            return e;
        }

        // exact: q (right-aligned, at least the quotient's length) = A / B, r (n + 2 words) the
        // remainder right-aligned; A may have leading zero words, B not
        private static void Exact(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int threshold, SettingsSnapshot cfg)
        {
            q.Clear();
            r.Clear();
            a = FullHelper.DeleteZeros(a);
            int la = a.Length, n = b.Length;
            if (la < n || la == n && CompareEqualLength(a, b) < 0)
            {
                a.CopyTo(r.Slice(r.Length - la));
                return;
            }
            Span<ulong> qb = q.Slice(q.Length - (la - n + 1));
            if (n >= 2 * threshold && la - n >= 2 * threshold) DivRem(core, a, b, qb, r, threshold, cfg);
            else core.Div(a, b, qb, r);
        }

        // exact, the quotient alone (q as Exact): a kernel-sized block by the core's approximate
        // quotient (it settles a doubtful guard word itself)
        private static void ExactQuotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, int threshold, SettingsSnapshot cfg)
        {
            a = FullHelper.DeleteZeros(a);
            int la = a.Length, n = b.Length;
            if ((n >= 2 * threshold && la - n >= 2 * threshold) || la <= n)
            {
                Span<ulong> rTmp = n + 2 <= Local ? stackalloc ulong[n + 2] : new ulong[n + 2];
                Exact(core, a, b, q, rTmp, threshold, cfg);
                return;
            }
            q.Clear();
            core.Quotient(a, b, q.Slice(q.Length - (la - n + 1)));
        }

        private const int Local = 160;   // stack words per work buffer of the quotient path

        private static int CompareEqualLength(Span<ulong> x, Span<ulong> y)
        {
            for (int i = 0; i < x.Length; i++)
            {
                if (x[i] != y[i]) return x[i] > y[i] ? 1 : -1;
            }
            return 0;
        }
    }
}
