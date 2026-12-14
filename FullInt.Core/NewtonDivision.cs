using System;

namespace FullNumerics
{
    /// <summary>
    /// Division through a Newton reciprocal (Barrett-style blocks), for long divisors: the
    /// reciprocal costs about 1.5 products, each quotient block two, so the whole costs a fixed
    /// number of products where Burnikel–Ziegler grows with log n (measured: 2.6 products at
    /// 2048 words, 4.4 at 32768).
    ///
    /// Limbs are big-endian (index 0 = most significant word).
    ///
    ///   B' = B &lt;&lt; sigma (n words, top bit set), A' = A &lt;&lt; sigma.
    ///   Reciprocal of the top s words D of B': I ≈ β^(2s)/D, s + 1 words (in (β^s, 2β^s]):
    ///     s small: one division;  otherwise h = s/2 + 1 (a guard word, so the error stays a few
    ///     units), Ih ≈ β^(2h)/D_h (D_h: the top h words of D, recursively),
    ///     e = β^(s+h) - D·Ih (signed, small),  I = Ih·β^(s-h) + Ih·e/β^(2h).
    ///   Quotient blocks of t &lt;= s words from the top: X = [R, next t words of A'] &lt; B'·β^t,
    ///     q̂ = (top t words of X)·(top t + 1 words of I) / β^t  (a few units off the true q),
    ///     R = X - q̂·B', then q̂ -= 1 while that is negative, q̂ += 1 while R &gt;= B'.
    /// </summary>
    internal static class NewtonDivision
    {
        // x86 with the NTT kernels (AVX2): the products are 5-10 times faster there, and Newton
        // pays off as early as on x64 (read before the thresholds below are initialized)
        private static readonly bool X86Ntt = !Environment.Is64BitProcess && FullIntCoreNative32.NttAvailable();
        // ARMv7 with NEON (the NTT kernels): from 2048 (C++ there: 4096 words a / b 0.77 of GMP's
        // time against Burnikel–Ziegler's 1.06)
        private static readonly bool Arm32Ntt =
#if NET5_0_OR_GREATER
            FullIntCoreNativeArm32.NttAvailable();
#else
            false;
#endif

        /// <summary>
        /// The engine divides through the Newton reciprocal from this many words of divisor and
        /// of quotient. Before the NTT (`FullInt.Benchmarks newton`, Zen 3, Newton /
        /// Burnikel–Ziegler at 2N / N): x64 0.87 at 4096 words, 0.81 at 8192, 0.67 at 16384;
        /// x86 0.91 at 16384, 0.82 at 32768. With the NTT (C++ x64, 2N / N of GMP, Newton /
        /// Burnikel–Ziegler): a % b 2048 0.94 / 1.03, 4096 0.87 / 1.08, 8192 0.81 / 0.97; a / b
        /// (<see cref="Quotient"/>) 2048 1.05 / 1.20, 4096 0.90 / 1.23, 8192 0.82 / 1.27. C#
        /// (`newton`, Newton / Burnikel–Ziegler): x64 % 2048 0.94, 4096 0.84, 16384 0.55; / (the
        /// quotients alone) 1024 0.95, 2048 0.88, 4096 0.70, 16384 0.60; x86 with the NTT % 1024
        /// 0.78, 4096 0.59, 32768 0.47; / 1024 0.70, 4096 0.51, 32768 0.43.
        /// </summary>
        // ARM64 wide cores: 5800 (TryTune on Neoverse-N2 5796 twice; C++: X1, N2, M1 all at 5800)
        public static int Threshold { get => SettingsSnapshot.Current.Newton; set => SettingsSnapshot.Set(s => s.Newton = value); }
        internal static readonly int DefaultThreshold = !Environment.Is64BitProcess ? (X86Ntt ? 1024 : Arm32Ntt ? 2048 : 16384)
            : System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 && !ArmCpu.Narrow ? 5800 : 2048;

        /// <summary>
        /// Same, when the quotient is at least twice the divisor (the reciprocal serves several
        /// blocks): 4N / N x64 0.70 at 4096 words (2048: 0.93), 0.60 at 8192, 0.41 at 65536;
        /// x86 0.83 at 8192, 0.76 at 16384, 0.61 at 65536.
        /// </summary>
        // ARM64 narrow cores: 1024 (TryTune on N1, twice, 0.98 of 2048).
        public static int LongQuotientThreshold { get => SettingsSnapshot.Current.NewtonLong; set => SettingsSnapshot.Set(s => s.NewtonLong = value); }
        internal static readonly int DefaultLongQuotientThreshold = Environment.Is64BitProcess ? (ArmCpu.Narrow ? 1024 : 2048) : X86Ntt ? 1024 : Arm32Ntt ? 2048 : 8192;

        /// <summary>
        /// Whether the engine should divide a by b (lengths in words) through the Newton reciprocal
        /// (quotientOnly, a / b, through <see cref="Quotient"/>: the same sizes, no remainder in its
        /// last block).
        /// </summary>
        public static bool Use(int dividendLength, int divisorLength, bool quotientOnly = false) =>
            Use(dividendLength, divisorLength, SettingsSnapshot.Current);

        /// <summary>Same, on the thresholds of a snapshot.</summary>
        public static bool Use(int dividendLength, int divisorLength, SettingsSnapshot cfg)
        {
            int qn = dividendLength - divisorLength;
            return divisorLength >= cfg.Newton && qn >= cfg.Newton
                || divisorLength >= cfg.NewtonLong && qn >= 2 * divisorLength;
        }

        /// <summary>
        /// The products whose low part alone is needed (q̂·B', D·Ih) go modulo β^m - 1 through the
        /// cyclic FFT from this many words (below: the full product). x64 (Zen 3), Newton / Burnikel–Ziegler
        /// with it from 2048: 2N / N 0.87 at 4096 words (without: 1.14), 0.75-0.81 at 8192,
        /// 0.67 at 16384, 0.51 at 32768; 4N / N 0.70 at 4096 (0.97), 0.60 at 8192, 0.41 at 65536.
        /// x86 (managed butterflies): from 4096 (2N / N at 65536: 0.69, with the FFT threshold 0.93).
        /// </summary>
        // TryTune: x64 1024 (Zen 3 512-724 in 4 runs, 0.96-0.98 of 2048; GitHub's x64 runners 512-1448);
        // ARM64 narrow cores 724 (N1, twice, 0.98); the wide ones (N2) kept 2048.
        public static int CyclicFrom { get => SettingsSnapshot.Current.Cyclic; set => SettingsSnapshot.Set(s => s.Cyclic = value); }
        internal static readonly int DefaultCyclicFrom = !Environment.Is64BitProcess ? (X86Ntt ? 1024 : Arm32Ntt ? 2048 : 4096)
            : System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64 ? 1024
            : ArmCpu.Narrow ? 724 : 2048;

        /// <summary>Reciprocals of at most this many words are one division (at least 2).</summary>
        public static int InverseBase { get => SettingsSnapshot.Current.InverseBase; set => SettingsSnapshot.Set(s => s.InverseBase = value); }
        internal static readonly int DefaultInverseBase = 64;

        /// <summary>
        /// Quotient blocks per divisor length (1: blocks of n words; 2: n/2, a reciprocal of half
        /// the size); 0: 1 for a quotient of at least two divisor lengths or a divisor below
        /// <see cref="SplitFrom"/> words, otherwise 2 (measured best; <see cref="Quotient"/> too:
        /// a reciprocal of half the length outweighs the remainder of the first block).
        /// </summary>
        public static int Split { get => SettingsSnapshot.Current.Split; set => SettingsSnapshot.Set(s => s.Split = value); }
        internal static readonly int DefaultSplit = 0;

        /// <summary>
        /// The automatic split halves the blocks from this many divisor words (2N / N, x64, of
        /// Burnikel–Ziegler: split 2 0.87 / 0.81 / 0.67 / 0.51 at 4096 / 8192 / 16384 / 32768, split 1
        /// 1.12 / 0.75 / 0.82 / 0.66).
        /// </summary>
        public static int SplitFrom { get => SettingsSnapshot.Current.SplitFrom; set => SettingsSnapshot.Set(s => s.SplitFrom = value); }
        internal static readonly int DefaultSplitFrom = 0;

        /// <summary>
        /// The automatic split: three blocks (a reciprocal of a third) below this many divisor words
        /// (C++ on wide ARM64 cores 3072; here 0 - not measured).
        /// </summary>
        public static int Split3Below { get => SettingsSnapshot.Current.Split3Below; set => SettingsSnapshot.Set(s => s.Split3Below = value); }
        internal static readonly int DefaultSplit3Below = 0;

        /// <summary>
        /// Three blocks also where the divisor is above a power of two by at most this percent of
        /// it (a power of two itself: two blocks): n / 2 just over half of it fills its transforms
        /// poorly, n / 3 below that well (0: never; C++ on ARM64 50, Neoverse-N1 and Cortex-X1 2N / N
        /// 3-14% less; here 0 - not measured).
        /// </summary>
        public static int Split3Above { get => SettingsSnapshot.Current.Split3Above; set => SettingsSnapshot.Set(s => s.Split3Above = value); }
        internal static readonly int DefaultSplit3Above = 0;

        static bool Split3(int n, SettingsSnapshot cfg)
        {
            int p = 1;
            while (p <= n / 2) p *= 2;
            return n != p && (n < cfg.Split3Below || 100L * (n - p) <= (long)cfg.Split3Above * p);
        }

        /// <summary>
        /// From this many full quotient blocks the transforms of the factors they share (B' for the
        /// cyclic q̂·B', I's top words for q̂ = X·I where the plain transform is filled to 5/6)
        /// are made once, as a prepared divisor's (0: never). C++ Neoverse-N1 2N / N: a / b 4-7%
        /// less, a % b 7-10%.
        /// </summary>
        public static int ShareFrom { get => SettingsSnapshot.Current.Share; set => SettingsSnapshot.Set(s => s.Share = value); }
        internal static readonly int DefaultShareFrom = 2;

        /// <summary>
        /// The core.Div contract: a and b without leading zero words, a.Length &gt;= b.Length;
        /// q: a.Length - b.Length + 1 words, r: b.Length + 2 words (the value right-aligned).
        /// </summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r) =>
            DivRem(core, a, b, q, r, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot (the operation's, taken once at its start).</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, SettingsSnapshot cfg) =>
            DivRem(core, a, b, q, r, cfg.Split, cfg.InverseBase, cfg.Cyclic, cfg);

        /// <summary>Same, with explicit block split (0: automatic) and reciprocal base (at least 2): tests and tuning.</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int split, int inverseBase) =>
            DivRem(core, a, b, q, r, split, inverseBase, 0);

        /// <summary>
        /// Same, with the products modulo β^m - 1 (the cyclic FFT) from cyclicFrom words (0: from
        /// <see cref="CyclicFrom"/>; tests: small values put the wraparound on small numbers).
        /// </summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int split, int inverseBase, int cyclicFrom) =>
            DivRem(core, a, b, q, r, split, inverseBase, cyclicFrom, SettingsSnapshot.Current);

        private static void DivRem(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, Span<ulong> r, int split, int inverseBase, int cyclicFrom,
            SettingsSnapshot cfg)
        {
            if (cyclicFrom <= 0) cyclicFrom = cfg.Cyclic;
            if (split < 0) throw new ArgumentOutOfRangeException(nameof(split));
            if (inverseBase < 2) throw new ArgumentOutOfRangeException(nameof(inverseBase));
            int la = a.Length, n = b.Length;
            int sigma = FullHelper.LeadingZeroCount(b[0]);

            // B' = B << sigma: n words, top bit set
            var bShifted = new ulong[n + 1];
            core.ShiftLeft(b, sigma, bShifted);
            Run(core, a, bShifted.AsSpan(1), sigma, null, split, inverseBase, cyclicFrom, q, r, cfg);
        }

        /// <summary>
        /// The quotient alone (a / b; the <see cref="DivRem(IFullIntCore, Span{ulong}, Span{ulong}, Span{ulong}, Span{ulong})"/>
        /// contract without r): A·β / B with one guard word below the quotient, and the last
        /// block's remainder not computed - the guard word away from 0 and β - 1 (the block's
        /// error is a few units) says the truncation is exact; otherwise (about 2^-59 of the
        /// time) the whole division.
        /// </summary>
        public static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q) =>
            Quotient(core, a, b, q, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot.</summary>
        public static void Quotient(IFullIntCore core, Span<ulong> a, Span<ulong> b, Span<ulong> q, SettingsSnapshot cfg)
        {
            int n = b.Length;
            int sigma = FullHelper.LeadingZeroCount(b[0]);
            var bShifted = new ulong[n + 1];
            core.ShiftLeft(b, sigma, bShifted);
            var r = new ulong[n + 2];
            if (Run(core, a, bShifted.AsSpan(1), sigma, null, cfg.Split, cfg.InverseBase, cfg.Cyclic, q, r, cfg, true)) return;
            Run(core, a, bShifted.AsSpan(1), sigma, null, cfg.Split, cfg.InverseBase, cfg.Cyclic, q, r, cfg);
        }

        /// <summary>
        /// A divisor used many times (the powers of ToString): B &lt;&lt; sigma and its whole
        /// reciprocal computed once; <see cref="DivRem(IFullIntCore, Span{ulong}, Prepared, Span{ulong}, Span{ulong})"/>
        /// then divides in blocks of n words with it, nothing recomputed.
        /// </summary>
        public sealed class Prepared
        {
            internal readonly ulong[] Shifted;   // n + 1 words: [0] = the word shifted out (0), then B'
            internal readonly ulong[] Inverse;   // n + 1 words: ~ β^(2n) / B'
            internal readonly int Sigma;
            // with the NTT (n from half of NttThreshold) the two products of every block keep their
            // fixed factor transformed: I' (the reciprocal without its top word) for q̂, and B' for
            // q̂·B' modulo β^m - 1 (cyclic: m from n and the low words apart, below CyclicFrom too)
            internal NttOps.Image? InverseImage, DivisorImage;

            internal Prepared(ulong[] shifted, ulong[] inverse, int sigma)
            {
                Shifted = shifted; Inverse = inverse; Sigma = sigma;
            }
        }

        /// <summary>B prepared for <see cref="DivRem(IFullIntCore, Span{ulong}, Prepared, Span{ulong}, Span{ulong})"/> (B without leading zero words).</summary>
        public static Prepared Prepare(IFullIntCore core, Span<ulong> b) => Prepare(core, b, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot.</summary>
        public static Prepared Prepare(IFullIntCore core, Span<ulong> b, SettingsSnapshot cfg)
        {
            int n = b.Length;
            int sigma = FullHelper.LeadingZeroCount(b[0]);
            var shifted = new ulong[n + 1];
            core.ShiftLeft(b, sigma, shifted);
            var p = new Prepared(shifted, Inverse(core, shifted.AsSpan(1), cfg.InverseBase, cfg.Cyclic, cfg), sigma);
            p.InverseImage = Karatsuba.NttPrepare(core, p.Inverse.AsSpan(1), 2 * n, false, n, cfg);
            int m = p.InverseImage != null ? Karatsuba.NttCyclicLength(core, n) : 0;
            if (m != 0) p.DivisorImage = NttOps.Prepare(shifted.AsSpan(1), m, true);
            return p;
        }

        /// <summary>The core.Div contract (q: a.Length - b.Length + 1 words, r: b.Length + 2) with a prepared divisor.</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Prepared p, Span<ulong> q, Span<ulong> r) =>
            DivRem(core, a, p, q, r, SettingsSnapshot.Current);

        /// <summary>Same, on the settings of a snapshot.</summary>
        public static void DivRem(IFullIntCore core, Span<ulong> a, Prepared p, Span<ulong> q, Span<ulong> r, SettingsSnapshot cfg) =>
            Run(core, a, p.Shifted.AsSpan(1), p.Sigma, p.Inverse, 1, cfg.InverseBase, cfg.Cyclic, q, r, cfg, false, p);

        // the division by B' = B << sigma (n words, top bit set); inverseN: B''s whole reciprocal
        // (n + 1 words, the blocks then take n words, shorter ones truncate it), or null: one of
        // the length the split asks for, computed here. quotientOnly: the guard word scheme of
        // Quotient; false when the guard word is too close to a boundary (q then not written)
        private static bool Run(IFullIntCore core, Span<ulong> a, Span<ulong> bn, int sigma, ulong[]? inverseN, int split,
            int inverseBase, int cyclicFrom, Span<ulong> q, Span<ulong> r, SettingsSnapshot cfg, bool quotientOnly = false, Prepared? prepared = null)
        {
            int la = a.Length, n = bn.Length;
            // quotientOnly: A'·β, the quotient one guard word longer
            var aShifted = new ulong[la + 1 + (quotientOnly ? 1 : 0)];
            core.ShiftLeft(a, sigma, aShifted.AsSpan(0, la + 1));
            Span<ulong> at = FullHelper.DeleteZeros(aShifted);

            q.Clear();
            var rem = new ulong[n];
            if (at.Length < n || at.Length == n && CompareEqualLength(at, bn) < 0)
            {
                at.CopyTo(rem.AsSpan(n - at.Length));                    // A' < B': q = 0
                if (!quotientOnly) Finish(core, rem, sigma, n, r);
                return true;
            }

            int qn = at.Length - n;                                       // quotient words below the top one
            var quotient = new ulong[qn + 1];
            at.Slice(0, n).CopyTo(rem);
            if (CompareEqualLength(rem, bn) >= 0)
            {
                core.Sub(rem, bn, rem);
                quotient[0] = 1;
            }

            if (qn > 0)
            {
                int s;
                ulong[] inv;
                if (inverseN != null)
                {
                    s = n;
                    inv = inverseN;
                }
                else
                {
                    if (split == 0) split = qn >= 2 * n || n < cfg.SplitFrom ? 1 : Split3(n, cfg) ? 3 : 2;
                    // blocks of n / split words (k divisor lengths of quotient: of qn / (k·split)
                    // if shorter): a quotient a word or two over (the shift of A, the guard word)
                    // goes into a short first block, the others keep the even length
                    int k = Math.Max(1, qn / n);
                    s = Math.Max(1, Math.Min(n / split, qn / (k * split)));
                    inv = Inverse(core, bn.Slice(0, s), inverseBase, cyclicFrom, cfg);   // s + 1 words
                }

                int t = qn - (qn - 1) / s * s;                            // the first block: 1..s words
                var x = new ulong[n + s];
                var prod = new ulong[2 * s + 1];
                var tb = new ulong[n + s];
                // long: T = q̂·B' only modulo β^m - 1 (m >= n, the cyclic NTT / FFT, about half the
                // product) and its low CrtWords words: R = X - T is below 8·B' < β^(m+k) / 2 in
                // size, so the two residues give it back (CrtResidue)
                // (a prepared divisor with its transform: always the cyclic product, with that transform)
                NttOps.Image? bImage = prepared?.DivisorImage, iImage = prepared?.InverseImage;
                bool wrap = bImage != null || n >= cyclicFrom;
                int mw = bImage != null ? bImage.Words : wrap ? Karatsuba.MulModLength(core, n, cyclicFrom) : 0;
                var xm = new ulong[mw];
                var tm = new ulong[mw];
                var xv = new ulong[wrap ? mw + CrtWords : 0];
                var tl3 = new ulong[CrtWords];
                // two full blocks or more: the transforms of the factors every block shares made once
                int fullBlocks = (qn - t) / s + (t == s ? 1 : 0);
                if (prepared == null && cfg.Share > 0 && fullBlocks >= cfg.Share)
                {
                    if (wrap && 8 * s >= n && mw >= cyclicFrom && Karatsuba.NttCyclicLength(core, mw) == mw)
                        bImage = NttOps.Prepare(bn, mw, true);
                    int lw = Karatsuba.NttCyclicLength(core, 2 * s);   // the full product's transform: 2·(2s) digits
                    if (lw != 0 && s >= cfg.Ntt / 2 && 6 * (2 * s) >= 5 * lw)
                        iImage = NttOps.Prepare(inv.AsSpan(1, s), 2 * s, false);
                }
                for (int pos = n; pos < at.Length; pos += t, t = s)
                {
                    // X = [R, next t words]
                    Span<ulong> xs = x.AsSpan(0, n + t);
                    rem.CopyTo(xs);
                    at.Slice(pos, t).CopyTo(xs.Slice(n));
                    Span<ulong> qb = quotient.AsSpan(1 + pos - n, t);
                    bool last = pos + t == at.Length;

                    // q̂ = top t words of X · top t + 1 words of I, over β^t (kept below β^t). I's top
                    // word v is 1 (2 for a power of two): X·I = X·v·β^t + X·I', I' its next t words -
                    // a t by t product, whose length stays on the transform sizes (t + 1 would not)
                    Span<ulong> p = prod.AsSpan(0, 2 * t + 1);
                    if (iImage != null && t == s) NttOps.MultiplyImage(xs.Slice(0, t), iImage, p.Slice(1));
                    else Karatsuba.Multiply(core, xs.Slice(0, t), inv.AsSpan(1, t), p.Slice(1), cfg);
                    p[0] = 0;
                    for (ulong v = inv[0]; v > 0; v--)
                        p[0] += core.Add(p.Slice(1, t), xs.Slice(0, t), p.Slice(1, t));
                    if (p[0] != 0) qb.Fill(ulong.MaxValue);
                    else p.Slice(1, t).CopyTo(qb);
                    if (quotientOnly && last)
                    {
                        // q̂ is within a few units of the block's quotient: with the guard word (its
                        // lowest) away from the boundaries, dropping it leaves the exact quotient
                        ulong g = qb[t - 1];
                        if (g < 16 || g > ulong.MaxValue - 16) return false;
                        break;
                    }

                    // (a short block - the first one, a word or two - takes the direct n by t product:
                    // the cyclic one would cost the whole transform)
                    if (wrap && 8 * t >= n)
                    {
                        Karatsuba.FoldMod(core, xs, xm);
                        if (bImage != null) NttOps.MultiplyImage(qb, bImage, tm);
                        else Karatsuba.MultiplyMod(core, bn, qb, tm, cyclicFrom, cfg);
                        LowProduct(bn, qb, tl3);
                        bool negative = CrtResidue(core, xm, tm, xs.Slice(xs.Length - CrtWords), tl3, xv);   // R = X - T, |R| in xv
                        int lv = xv.Length;
                        // R < 0: R += B', q̂ -= 1 (|R| > B' stays negative: |R| - B'; else B' - |R|)
                        while (negative)
                        {
                            Decrement(qb);
                            negative = core.Sub(xv, bn, xv) > 0;
                        }
                        while (!IsZero(xv.AsSpan(0, lv - n)) || CompareEqualLength(xv.AsSpan(lv - n), bn) >= 0)
                        {
                            core.Sub(xv, bn, xv);
                            Increment(qb);
                        }
                        xv.AsSpan(lv - n).CopyTo(rem);
                        continue;
                    }

                    if (t >= 2)
                    {
                        // T = q̂·B' only modulo β^(n+2) (the low half of the product, Mulders): R =
                        // X - T is below 8·B' < β^(n+2) / 2 in size, its low n + 2 words give it back
                        int ml = n + 2;
                        Span<ulong> tl = tb.AsSpan(0, ml), xl = x.AsSpan(0, ml);
                        Karatsuba.MultiplyLow(core, bn, qb, tl, cfg);
                        xs.Slice(xs.Length - ml).CopyTo(xl);       // (xl starts where xs does: a forward copy)
                        bool negative = SignedLow(core, xl, tl);   // R = X - T, |R| in xl
                        while (negative)
                        {
                            Decrement(qb);
                            negative = core.Sub(xl, bn, xl) > 0;
                        }
                        while (!IsZero(xl.Slice(0, 2)) || CompareEqualLength(xl.Slice(2), bn) >= 0)
                        {
                            core.Sub(xl, bn, xl);
                            Increment(qb);
                        }
                        xl.Slice(2).CopyTo(rem);
                        continue;
                    }

                    // T = q̂·B';  q̂ -= 1 while T > X;  R = X - T;  q̂ += 1 while R >= B'
                    Span<ulong> tt = tb.AsSpan(0, n + t);
                    Karatsuba.Multiply(core, bn, qb, tt, cfg);
                    while (core.Compare(tt, xs) > 0)
                    {
                        core.Sub(tt, bn, tt);
                        Decrement(qb);
                    }
                    core.Sub(xs, tt, xs);
                    while (!IsZero(xs.Slice(0, t)) || CompareEqualLength(xs.Slice(t), bn) >= 0)
                    {
                        core.Sub(xs, bn, xs);
                        Increment(qb);
                    }
                    xs.Slice(t).CopyTo(rem);
                }
            }

            // q: the low q.Length words (the quotient fits; any words above are zero); quotientOnly:
            // without the guard word
            Span<ulong> qv = quotient.AsSpan(0, quotient.Length - (quotientOnly ? 1 : 0));
            if (q.Length >= qv.Length) qv.CopyTo(q.Slice(q.Length - qv.Length));
            else qv.Slice(qv.Length - q.Length).CopyTo(q);
            if (!quotientOnly) Finish(core, rem, sigma, n, r);
            return true;
        }

        /// <summary>
        /// I ≈ β^(2s)/D for D of s words with its top bit set: s + 1 words, within a few units
        /// of the floor (tests).
        /// </summary>
        public static ulong[] Inverse(IFullIntCore core, Span<ulong> d, int inverseBase) =>
            Inverse(core, d, inverseBase, SettingsSnapshot.Current.Cyclic);

        /// <summary>Same, with the products modulo β^m - 1 from cyclicFrom words (tests).</summary>
        public static ulong[] Inverse(IFullIntCore core, Span<ulong> d, int inverseBase, int cyclicFrom) =>
            Inverse(core, d, inverseBase, cyclicFrom, SettingsSnapshot.Current);

        private static ulong[] Inverse(IFullIntCore core, Span<ulong> d, int inverseBase, int cyclicFrom, SettingsSnapshot cfg)
        {
            int s = d.Length;
            if (s <= inverseBase || s < 4)
            {
                // floor(β^(2s) / D): the quotient has s + 2 words, the top one zero
                var num = new ulong[2 * s + 1];
                num[0] = 1;
                var qq = new ulong[s + 2];
                var rr = new ulong[s + 2];
                core.Div(num, d, qq, rr);
                return qq.AsSpan(1).ToArray();
            }

            int h = s / 2 + 1;
            ulong[] ih = Inverse(core, d.Slice(0, h), inverseBase, cyclicFrom, cfg);   // h + 1 words

            // e = β^(s+h) - D·Ih  (|e| < β^(s+2))
            bool eNegative;
            Span<ulong> et;
            if (s >= cyclicFrom)
            {
                // long: D·Ih only modulo β^m - 1 (m >= s) and its low CrtWords words: e = β^(s+h) - P
                // (β^((s+h) mod m) there, its low words 0), |e| < β^(s+2) < β^(m+k) / 2 (CrtResidue)
                int m = Karatsuba.MulModLength(core, s, cyclicFrom);
                var pm = new ulong[m];
                Karatsuba.MultiplyMod(core, d, ih, pm, cyclicFrom, cfg);
                var xm = new ulong[m];
                xm[m - 1 - (s + h) % m] = 1;
                var pl = new ulong[CrtWords];
                LowProduct(d, ih, pl);
                var em = new ulong[m + CrtWords];
                eNegative = CrtResidue(core, xm, pm, new ulong[CrtWords], pl, em);
                // Ih·e/β^(2h): e without its low h - 1 words (the error that drops is below 2/β)
                et = FullHelper.DeleteZeros(em.AsSpan(0, em.Length - (h - 1)));
            }
            else
            {
                var p = new ulong[s + h + 1];
                Karatsuba.Multiply(core, d, ih, p, cfg);
                eNegative = p[0] != 0;
                if (eNegative) p[0]--;                                    // |e| = P - β^(s+h)
                else NegateLow(p.AsSpan(1));                              // |e| = β^(s+h) - P
                // Ih·e/β^(2h): e without its low h - 1 words (the error that drops is below 2/β)
                et = FullHelper.DeleteZeros(p.AsSpan(0, s + 2));
            }

            var inv = new ulong[s + 1];
            ih.CopyTo(inv, 0);
            if (et.Length == 1 && et[0] == 0) return inv;
            // Ih·e with Ih's top word v (1, or 2 for a power of two) apart: e·v·β^h + Ih'·e
            int le = et.Length;
            var c = new ulong[ih.Length + le];
            Karatsuba.Multiply(core, ih.AsSpan(1), et, c.AsSpan(1), cfg);
            for (ulong v = ih[0]; v > 0; v--)
                c[0] += core.Add(c.AsSpan(1, le), et, c.AsSpan(1, le));
            Span<ulong> cs = FullHelper.DeleteZeros(c.AsSpan(0, c.Length - (h + 1)));   // / β^(h+1)
            if (cs.Length == 1 && cs[0] == 0) return inv;
            if (eNegative) core.Sub(inv, cs, inv);
            else core.Add(inv, cs, inv);
            return inv;
        }

        // The residue v = X - P taken modulo β^m - 1 and, apart, modulo β^k (k = CrtWords) -
        // coprime, so the two give X - P exactly when |X - P| < β^(m+k) / 2: the cyclic product
        // then needs m words for the value's own length, not two or three more (on the transform
        // sizes, 2^a and 3·2^a, a power-of-two length went to the next size: half as long again).
        private const int CrtWords = 3;

        // the low CrtWords words of a·b (big-endian; a shorter operand: zero words above it)
        private static void LowProduct(Span<ulong> a, Span<ulong> b, Span<ulong> r)
        {
            Span<ulong> acc = stackalloc ulong[CrtWords];   // little-endian
            acc.Clear();
            for (int i = 0; i < CrtWords; i++)
            {
                if (i >= a.Length) break;
                ulong ai = a[a.Length - 1 - i], carry = 0;
                for (int j = 0; i + j < CrtWords; j++)
                {
                    ulong bj = j < b.Length ? b[b.Length - 1 - j] : 0;
                    ulong hi = FullHelper.BigMul(ai, bj, out ulong lo);
                    ulong s1 = acc[i + j] + lo;
                    hi += s1 < lo ? 1UL : 0;
                    ulong s2 = s1 + carry;
                    hi += s2 < s1 ? 1UL : 0;
                    acc[i + j] = s2;
                    carry = hi;
                }
            }
            for (int i = 0; i < CrtWords; i++) r[CrtWords - 1 - i] = acc[i];
        }

        // x - y modulo β^len, in place (two's complement words)
        private static void SubLow(Span<ulong> x, Span<ulong> y)
        {
            ulong borrow = 0;
            for (int i = x.Length - 1; i >= 0; i--)
            {
                ulong a = x[i], b = y[i], d = a - b;
                ulong b1 = a < b ? 1UL : 0;
                x[i] = d - borrow;
                borrow = b1 | (d < borrow ? 1UL : 0);
            }
        }

        // v = X - P from xm, pm (X, P modulo β^m - 1, m words) and xl, pl (X, P modulo β^k, their
        // low k words), |X - P| < β^(m+k) / 2: |v| in v (m + k words); returns X - P < 0.
        // v1 = (X - P) mod β^m - 1, then X - P = v1 + j·(β^m - 1) with j = v1 - (X - P) modulo
        // β^k; j above β^k / 2: the value below zero (v1 + j·(β^m - 1) - β^k·(β^m - 1)).
        private static bool CrtResidue(IFullIntCore core, Span<ulong> xm, Span<ulong> pm, Span<ulong> xl, Span<ulong> pl, Span<ulong> v)
        {
            int m = xm.Length, k = CrtWords;
            Span<ulong> v1 = v.Slice(k, m);
            // |x - p| and its sign; below zero: + β^m - 1, the complement of the words (x - p is
            // never -(β^m - 1): both residues below β^m - 1)
            if (core.Sub(xm, pm, v1) < 0)
                for (int i = 0; i < m; i++) v1[i] = ~v1[i];
            Span<ulong> w = stackalloc ulong[CrtWords], j = stackalloc ulong[CrtWords];
            xl.CopyTo(w);
            SubLow(w, pl);                                                 // (X - P) mod β^k
            v1.Slice(m - k).CopyTo(j);
            SubLow(j, w);                                                  // j
            j.CopyTo(v);                                                   // v = j·β^m + v1 - j
            ulong c = 0;
            for (int i = 0; i < m + k; i++)
            {
                int at = m + k - 1 - i;
                ulong a = v[at], b = i < k ? j[k - 1 - i] : 0, d = a - b;
                ulong b1 = a < b ? 1UL : 0;
                v[at] = d - c;
                c = b1 | (d < c ? 1UL : 0);
                if (i >= k && c == 0) break;
            }
            if ((j[0] >> 63) == 0) return false;
            NegateLow(v);                                                  // β^(m+k) - v
            Decrement(v.Slice(0, m));                                      // - β^k
            return !IsZero(v);
        }

        // x = |x - y| for the value v = x - y mod β^m (x, y: m-word low parts) with |v| < β^m / 2;
        // returns v < 0. x - y is v or v ± β^m: above β^m / 2 in size it is the latter, and
        // β^m - |x - y| is its two's complement.
        private static bool SignedLow(IFullIntCore core, Span<ulong> x, Span<ulong> y)
        {
            bool negative = core.Sub(x, y, x) < 0;
            if ((x[0] >> 63) != 0)
            {
                for (int i = 0; i < x.Length; i++) x[i] = ~x[i];
                Increment(x);
                negative = !negative;
            }
            return negative && !IsZero(x);
        }

        // r = R >> sigma: n words, right-aligned in r
        private static void Finish(IFullIntCore core, ulong[] rem, int sigma, int n, Span<ulong> r)
        {
            r.Clear();
            core.ShiftRight(rem, sigma, r.Slice(r.Length - n));
        }

        private static int CompareEqualLength(Span<ulong> x, Span<ulong> y)
        {
            for (int i = 0; i < x.Length; i++)
                if (x[i] != y[i]) return x[i] > y[i] ? 1 : -1;
            return 0;
        }

        private static bool IsZero(Span<ulong> x)
        {
            foreach (ulong w in x) if (w != 0) return false;
            return true;
        }

        private static void Increment(Span<ulong> x)
        {
            for (int i = x.Length - 1; i >= 0; i--)
                if (++x[i] != 0) return;
        }

        private static void Decrement(Span<ulong> x)
        {
            for (int i = x.Length - 1; i >= 0; i--)
                if (x[i]-- != 0) return;
        }

        // x = β^len - x (two's complement in place)
        private static void NegateLow(Span<ulong> x)
        {
            for (int i = 0; i < x.Length; i++) x[i] = ~x[i];
            Increment(x);
        }
    }
}
