// Port of FullInt.Core/NewtonDivision.cs: division through a Newton reciprocal for long divisors.
#pragma once

#include <fullnumerics/FullIntCore.h>
#include <fullnumerics/Settings.h>
#include <fullnumerics/Karatsuba.h>

#include <bit>
#include <vector>

namespace fullnumerics {

struct NewtonDivision
{
    // The engine divides through the Newton reciprocal from this many words of divisor and of
    // quotient, or from LongQuotientThreshold words of divisor when the quotient is at least
    // twice the divisor (the reciprocal then serves several blocks). The products whose low
    // part alone is needed (q̂·B', D·Ih) go modulo β^m - 1 (the cyclic NTT / FFT) from
    // CyclicFrom words. x64 with the NTT (Zen 3), 2N / N of GMP, Newton from 2048 against
    // Burnikel–Ziegler: a % b (2 blocks) 2048 0.94 / 1.03, 4096 0.87 / 1.08, 8192 0.81 / 0.97;
    // a / b (Quotient: 1 block, no remainder) 2048 1.05 / 1.20, 4096 0.90 / 1.23, 8192 0.82 /
    // 1.27 (at 1024 Burnikel–Ziegler stays ahead: % 1.09 / 1.35, / 1.16 / 1.22).
    // From 1408 since 2026-12-17 (Zen 3, core cycles, Newton / Burnikel–Ziegler at 2N / N, median of
    // 41 interleaved, two runs): a / b 1408 0.97, 1536 0.85-0.86, 1792 0.84-0.85; a % b 1408 0.87-0.88,
    // 1536 0.79-0.80, 1792 0.77; below it Burnikel–Ziegler: 1344 1.01-1.03 / 0.92-0.93, 1280 1.06-1.07
    // / 0.96-0.97, 1152 1.18-1.30 / 1.03-1.05, 1024 1.37-1.39 / 1.18-1.22 (warm, one setting a run,
    // 1024 0.97 / 0.89 but 1152 1.12 / 1.04).
#if FULLINT_X64
    static constexpr int DefaultThreshold([[maybe_unused]] CpuKind k) noexcept { return 1408; }
    static constexpr SnapshotField<&SettingsSnapshot::Newton> Threshold{};
    static constexpr int DefaultLongQuotientThreshold([[maybe_unused]] CpuKind k) noexcept { return 2048; }
    static constexpr SnapshotField<&SettingsSnapshot::NewtonLong> LongQuotientThreshold{};
    // fullint_tune: 724 (Zen 3 512-724 in 4 runs, 0.96-0.98 of 2048; EPYC 7763, Xeon 8573C 724)
    static constexpr int DefaultCyclicFrom([[maybe_unused]] CpuKind k) noexcept { return 724; }
    static constexpr SnapshotField<&SettingsSnapshot::Cyclic> CyclicFrom{};
#elif FULLINT_ARM64
    // AArch64: a narrow-multiplier core (Cpu::ArmNarrow, the NTT from 1024 there): from 2048, as
    // on x64 (Neoverse-N1, of Burnikel–Ziegler: a / b 0.79 at 4096 words, a % b 0.82; from 1024
    // 1.12 / 1.17 at 1024). A wide one (the NTT from 4096): from 5800, a long quotient from 2900 -
    // fullint_tune, twice each, on Cortex-X1 (0.87-0.91 of 16384), Neoverse-N2 and Apple M1 (GitHub's
    // runners); the .NET tuner moved its 2048 up to the same 5796 on N2.
    // Narrow, the cyclic products of the value's own length (CrtResidue): from 1024 (N1, 2N / N,
    // of GMP's time, from 2048 -> 1024: 1024 words a / b 1.21 -> 1.12, a % b 1.16 -> 1.08; 1536
    // 1.26 -> 1.12, 1.30 -> 1.13; 768 worse).
    // Wide again with the truncated transform and the Chinese remainder in passes (Cortex-X1,
    // 2026-12-09, 2N / N a / b against GMP, from 5800 -> 1216 with the narrow cores' cyclic
    // products, high halves and wrap): 1456 words 1.22 -> 1.15, 2048 1.17 -> 1.02, 2896 1.34 ->
    // 1.13, 4096 1.28 -> 1.05, 5792 1.49 -> 1.12; 1024 1.07 -> 1.14 (so not from 1024).
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Narrow ? 1024 : 1216; }
    static constexpr SnapshotField<&SettingsSnapshot::Newton> Threshold{};
    // Narrow, a long quotient from 512 (N1, 2026-12-08, with LongSplit 2; of the time from 1024:
    // 3N / N 768-896 words a / b 0.90-0.95, a % b 0.92-0.96, 4N / N 0.76-0.82 / 0.81-0.86; of
    // from 768: 3N / N 512-736 a / b 0.90-0.98, 4N / N 512-736 0.84-0.97, 3N / N a % b at 640
    // 1.03; from 448 3N / N a % b 1.025 at 448; 2N / N from 768 1.05-1.08)
    static constexpr int DefaultLongQuotientThreshold(CpuKind k) noexcept { return k.Narrow ? 512 : 2900; }
    static constexpr SnapshotField<&SettingsSnapshot::NewtonLong> LongQuotientThreshold{};
    // narrow: fullint_tune on N1, twice, 0.98 of 2048; wide: X1 1452 twice (0.97-0.98 of 4096), M1 1024-1452
    // (wide with Threshold 1216: 724 as well)
    static constexpr int DefaultCyclicFrom([[maybe_unused]] CpuKind k) noexcept { return 724; }
    static constexpr SnapshotField<&SettingsSnapshot::Cyclic> CyclicFrom{};
#elif FULLINT_ARM32
    // ARMv7 with NEON (the NTT from 1024): from 2048 (Neoverse-N1 in AArch32, of GMP's time at
    // 4096 words: a / b 0.77, Burnikel–Ziegler 1.06; a % b 0.77 / 0.95; from 1024: 1024 words
    // a % b 0.93 / 0.81); without NEON as x86 without AVX2
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Neon ? 2048 : 16384; }
    static constexpr SnapshotField<&SettingsSnapshot::Newton> Threshold{};
    static constexpr int DefaultLongQuotientThreshold(CpuKind k) noexcept { return k.Neon ? 2048 : 8192; }
    static constexpr SnapshotField<&SettingsSnapshot::NewtonLong> LongQuotientThreshold{};
    static constexpr int DefaultCyclicFrom(CpuKind k) noexcept { return k.Neon ? 2048 : 4096; }
    static constexpr SnapshotField<&SettingsSnapshot::Cyclic> CyclicFrom{};
#else
    // x86: with the NTT (AVX2) Newton pays off from 1024 words (C#, x86: a % b 0.78 of
    // Burnikel–Ziegler, a / b 0.70); without it from 16384
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Avx2 ? 1024 : 16384; }
    static constexpr SnapshotField<&SettingsSnapshot::Newton> Threshold{};
    // (with AVX2 a long quotient from 364 divisor words: fullint_tune on Zen 3, twice, 0.92 of 1024;
    // Xeon 8573C 256-364)
    static constexpr int DefaultLongQuotientThreshold(CpuKind k) noexcept { return k.Avx2 ? 364 : 8192; }
    static constexpr SnapshotField<&SettingsSnapshot::NewtonLong> LongQuotientThreshold{};
    static constexpr int DefaultCyclicFrom(CpuKind k) noexcept { return k.Avx2 ? 1024 : 4096; }
    static constexpr SnapshotField<&SettingsSnapshot::Cyclic> CyclicFrom{};
#endif

    // The reciprocal's D·Ih also cyclic below CyclicFrom, from this many words, where s fills the
    // transform to 7/8 at least (0: never). Neoverse-N1, Inverse of the top level cyclic, of the
    // time: 480-512 words 0.90-0.94, 704-768 0.94-0.97; filled to 0.83 (640 of 768) 1.06, 0.71 1.15.
#if FULLINT_ARM64
    static constexpr int DefaultCyclicFullFrom([[maybe_unused]] CpuKind k) noexcept { return 448; }
    static constexpr SnapshotField<&SettingsSnapshot::CyclicFull> CyclicFullFrom{};
#else
    static constexpr int DefaultCyclicFullFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::CyclicFull> CyclicFullFrom{};
#endif

    // q̂ of a block and the reciprocal's Ih·e by the high half alone (Karatsuba::MultiplyHigh,
    // from MulHiThreshold words). Neoverse-N1 (the blocks below its NTT): a / b at 1024 words
    // with CyclicFullFrom 1.10 -> 1.00 of GMP's time, 1536 1.10 -> 1.06. Off elsewhere: where
    // the blocks go through the NTT (x64 from 1024 words) the top part costs the same transform.
#if FULLINT_ARM64
    static inline bool HighHalves = true;
#else
    static inline bool HighHalves = false;
#endif
    // ... below this many words (the block's t, the reciprocal's h): above it the full product's
    // NTT costs less (with the Chinese remainder in passes). N1, 2N / N a / b of GMP's time, all
    // high halves / below 3072: 10624 words 1.10 / 1.02, 11584 1.07 / 1.01 (1024-9744, 13776-16384
    // within 1-2%).
    static constexpr int DefaultHighHalvesBelow([[maybe_unused]] CpuKind k) noexcept { return 3072; }
    static constexpr SnapshotField<&SettingsSnapshot::HighHalvesBelow> HighHalvesBelow{};

    // A block's q̂·B' modulo β^m - 1 on a cyclic length m below n (a power of two or 3·2^a, the
    // largest), its low n - m + 3 words apart (the short product), when those are at most this
    // percent of n (0: m >= n always). Neoverse-N1, a / b against GMP, 0 / 30: 1088-1280 words
    // 1.08-1.20 / 0.99-1.06, 1344-1408 1.06-1.10 / 1.02-1.03, 2176-2560 1.08-1.22 / 1.03-1.08,
    // 4352-4608 1.17-1.21 / 1.07-1.09; 40 and 50 no better. Only where the plain cyclic length is
    // filled below 7/8 (Cortex-X1, n = 1.41·2^a on 3·2^a filled to 0.94: 11584 words 1.21 / 1.14
    // without, 23168 1.20 / 1.14, 46336 1.19 / 1.15; 2432, 4864, 9744 with it 0.90-0.93 of without).
#if FULLINT_ARM64
    static constexpr int DefaultWrapLowPercent([[maybe_unused]] CpuKind k) noexcept { return 30; }
    static constexpr SnapshotField<&SettingsSnapshot::WrapLow> WrapLowPercent{};
#else
    static constexpr int DefaultWrapLowPercent([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::WrapLow> WrapLowPercent{};
#endif

    // From this many full quotient blocks the transforms of the factors they share (B' for the
    // cyclic q̂·B', I's top words for q̂ = X·I) are made once (0: never).
    static constexpr int DefaultShareFrom([[maybe_unused]] CpuKind k) noexcept { return 2; }
    static constexpr SnapshotField<&SettingsSnapshot::Share> ShareFrom{};

    // Reciprocals of at most this many words are one division (at least 2).
    static constexpr int DefaultInverseBase([[maybe_unused]] CpuKind k) noexcept { return 64; }
    static constexpr SnapshotField<&SettingsSnapshot::InverseBase> InverseBase{};

    // Quotient blocks per divisor length; 0: 1 for a quotient of at least two divisor lengths
    // or a divisor below SplitFrom words, otherwise 2 (Quotient too: a reciprocal of half the
    // length outweighs the remainder of the first block).
    static constexpr int DefaultSplit([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::Split> Split{};
    // The automatic split of a long quotient (at least twice the divisor): blocks of n / LongSplit
    // words. Narrow ARM64 2 (Neoverse-N1, of the time with 1: 3N / N a / b and a % b 768-2896
    // words 0.79-0.96; 4N / N 1024-2048 0.85-0.97, 768-896 and 2896 1.01-1.05; 3 and 4 slower).
#if FULLINT_ARM64
    static constexpr int DefaultLongSplit(CpuKind k) noexcept { return k.Narrow ? 2 : 1; }
    static constexpr SnapshotField<&SettingsSnapshot::LongSplit> LongSplit{};
#else
    static constexpr int DefaultLongSplit([[maybe_unused]] CpuKind k) noexcept { return 1; }
    static constexpr SnapshotField<&SettingsSnapshot::LongSplit> LongSplit{};
#endif

    // The automatic split halves the blocks from this many divisor words: with the NTT a
    // reciprocal of half the length and two blocks win from the first Newton sizes (a % b,
    // 2N / N of GMP at 4096 / 8192: split 2 0.87 / 0.81, split 1 1.07 / 0.93).
    static constexpr int DefaultSplitFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SplitFrom> SplitFrom{};

    // The automatic split: three blocks (a reciprocal of a third) below this many divisor words,
    // where n / 3's products sit better on the transforms; a power of two keeps two (n / 2 fills
    // its transforms: Cortex-X1 2048 0.94, three 1.00). Wide ARM64 cores 3072 (Cortex-X1, 2N / N
    // a / b against GMP, best of two: 1440-1872 words 4-11% less (1712 1.11 -> 0.99), 2224-2656
    // 5-6% less (2432 1.03 -> 0.98), 1216-1328 within noise; above, Split3Above's rule). Elsewhere
    // 0 (not measured).
#if FULLINT_ARM64
    static constexpr int DefaultSplit3Below(CpuKind k) noexcept { return k.Narrow ? 0 : 3072; }
    static constexpr SnapshotField<&SettingsSnapshot::Split3Below> Split3Below{};
#else
    static constexpr int DefaultSplit3Below([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::Split3Below> Split3Below{};
#endif
    // Three blocks also where n is above a power of two 2^a by at most this percent of it: n / 2
    // just over 2^(a-1) fills its transforms poorly, n / 3 below it well (0: never). ARM64 50.
    // Neoverse-N1, 2N / N a / b against GMP, two runs: 1.07-1.5·2^a 3-14% less - 1120 0.99-1.02
    // -> 0.88-0.90, 2240 0.955 -> 0.83-0.85, 4464 0.85 -> 0.75, 8928 0.83 -> 0.71-0.73, 17872
    // 0.81 -> 0.71, 35728 0.81 -> 0.68-0.72; some within noise or up to 1% more, 4864, 5312, 10624;
    // from 1.5·2^a two blocks win, 1728-2048, 3152-3760, 13776-15024 3-15%. Cortex-X1: 4352
    // 1.01 -> 0.95-0.96, 6144 0.87 -> 0.80-0.83, 8688 0.98-1.00 -> 0.88, 10336 0.94 -> 0.87-0.89,
    // 12288 0.78-0.80 -> 0.75-0.78, 17376 0.92-0.94 -> 0.84-0.87, 24576 0.79 -> 0.75-0.77, 5168 and
    // 20672 within noise; at 1.78·2^a two blocks win (3648, 7312, 14608: 4-12%). Elsewhere 0.
#if FULLINT_ARM64
    static constexpr int DefaultSplit3Above([[maybe_unused]] CpuKind k) noexcept { return 50; }
    static constexpr SnapshotField<&SettingsSnapshot::Split3Above> Split3Above{};
#else
    static constexpr int DefaultSplit3Above([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::Split3Above> Split3Above{};
#endif
    static bool Split3(size_t n) { return Split3(n, SettingsSnapshot::Current()); }
    static bool Split3(size_t n, const SettingsSnapshot& c)
    {
        size_t p = std::bit_floor(n);
        return n != p && (n < (size_t)c.Split3Below || 100 * (n - p) <= (size_t)c.Split3Above * p);
    }

    static bool Use(size_t dividendLength, size_t divisorLength, bool quotientOnly = false)
    {
        (void)quotientOnly;   // the same sizes: Quotient pays off where DivRem does
        return Use(dividendLength, divisorLength, SettingsSnapshot::Current());
    }
    static bool Use(size_t dividendLength, size_t divisorLength, const SettingsSnapshot& c)
    {
        size_t qn = dividendLength - divisorLength;
        return (divisorLength >= (size_t)c.Newton && qn >= (size_t)c.Newton)
            || (divisorLength >= (size_t)c.NewtonLong && qn >= 2 * divisorLength);
    }

    // The kernel Div contract: a and b without leading zero words, a.size() >= b.size();
    // q: a.size() - b.size() + 1 words, r: b.size() + 2 words (the value right-aligned).
    static void DivRem(CSpan a, CSpan b, Span q, Span r);
    // the same on a snapshot's settings (the operation's, taken once at its start)
    static void DivRem(CSpan a, CSpan b, Span q, Span r, const SettingsSnapshot& cfg);
    static void DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase);
    // same, with the products modulo β^m - 1 from cyclicFrom words (0: CyclicFrom; tests)
    static void DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase, size_t cyclicFrom);

    // I ~ β^(2s)/D for D of s words with its top bit set: s + 1 words, within a few units of
    // the floor (tests).
    static std::vector<uint64_t> Inverse(CSpan d, int inverseBase);

    // A divisor used many times (the powers of ToString): B << sigma and its whole reciprocal
    // computed once; DivRem then divides in blocks of n words with it, nothing recomputed.
    // With the NTT (n from half of NttThreshold) the two products of every block keep their
    // fixed factor transformed: I' (the reciprocal without its top word) for q̂, and B' for
    // q̂·B' modulo β^m - 1 (cyclic: m from n and the low words apart, below CyclicFrom too).
    struct Prepared
    {
        std::vector<uint64_t> shifted;   // n + 1 words: [0] = the word shifted out (0), then B'
        std::vector<uint64_t> inverse;   // n + 1 words: ~ β^(2n) / B'
        int sigma = 0;
        Karatsuba::NttImage inverseImage;   // I' for X·I' (2n-word products), or none
        Karatsuba::NttImage divisorImage;   // B' modulo β^m - 1, or none
    };
    static Prepared Prepare(CSpan b);
    static Prepared Prepare(CSpan b, const SettingsSnapshot& cfg);
    static void DivRem(CSpan a, const Prepared& p, Span q, Span r);
    static void DivRem(CSpan a, const Prepared& p, Span q, Span r, const SettingsSnapshot& cfg);
    static std::vector<uint64_t> Inverse(CSpan d, int inverseBase, size_t cyclicFrom);

    // The quotient alone (a / b; the DivRem contract without r): A·β / B with one guard word
    // below the quotient, and the last block's remainder not computed - the guard word away
    // from 0 and β - 1 (the block's error is a few units) says the truncation is exact;
    // otherwise (about 2^-59 of the time) the whole DivRem.
    static void Quotient(CSpan a, CSpan b, Span q);
    static void Quotient(CSpan a, CSpan b, Span q, const SettingsSnapshot& cfg);

private:
    // quotientOnly: the guard word scheme of Quotient; false when the guard word is too close
    // to a boundary (q then not written)
    static bool Run(CSpan a, CSpan bn, int sigma, const std::vector<uint64_t>* inverseN, int split, int inverseBase,
                    size_t cyclicFrom, Span q, Span r, const SettingsSnapshot& cfg, bool quotientOnly = false, const Prepared* prepared = nullptr);
    static void DivRem(CSpan a, CSpan b, Span q, Span r, int split, int inverseBase, size_t cyclicFrom, const SettingsSnapshot& cfg);
    static std::vector<uint64_t> Inverse(CSpan d, int inverseBase, size_t cyclicFrom, const SettingsSnapshot& cfg);
};

}  // namespace fullnumerics
