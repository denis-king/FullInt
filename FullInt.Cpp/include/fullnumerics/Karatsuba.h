// Port of FullInt.Core/Karatsuba.cs + Toom3.cs: the multiplication dispatcher.
// Below Threshold the basecase kernel, from Toom3Threshold a Toom-3 level, from Toom4Threshold
// Toom-4, from Toom6Threshold Toom-6, from FftThreshold the FFT, in between a Karatsuba level;
// every subproduct chooses again by its own size.
#pragma once

#include <fullnumerics/FullIntCore.h>
#include <fullnumerics/Settings.h>

#include <vector>

namespace fullnumerics {

struct Karatsuba
{
    // From this many words in the shorter operand: the Schönhage–Strassen FFT (Fft.cpp).
    // fullint_kara_tune fft (Zen 3), the FFT / the Toom levels (with Toom-6): x64 (the FftAdx.asm
    // butterflies) 0.93 at 8192 words, 0.79 at 16384, 0.69 at 32768, 0.61 at 65536, 0.55 at
    // 131072, 1.14 at 4096; x86 (the portable butterflies) 1.2 at 65536, 0.95 at 131072.
    // AArch64 (Cortex-X1, the portable butterflies, Toom at the ARM thresholds): 1.34 at 8192
    // words, 1.07 at 16384, 0.88 at 32768, 0.84 at 65536, 0.71 at 131072.
#if FULLINT_ARM64
    static constexpr int DefaultFftThreshold([[maybe_unused]] CpuKind k) noexcept { return 32768; }
    static constexpr SnapshotField<&SettingsSnapshot::Fft> FftThreshold{};
#elif FULLINT_WORD64
    static constexpr int DefaultFftThreshold([[maybe_unused]] CpuKind k) noexcept { return 8192; }
    static constexpr SnapshotField<&SettingsSnapshot::Fft> FftThreshold{};
#else
    static constexpr int DefaultFftThreshold([[maybe_unused]] CpuKind k) noexcept { return 131072; }
    static constexpr SnapshotField<&SettingsSnapshot::Fft> FftThreshold{};
#endif

    // the FFT parameter choice: a butterfly with the native kernels ~[0] + [1]·n ns (n words).
    // Calibrated on the whole product (x64, Zen 3, the unrolled FftAdx.asm kernels): {10, 0.8}
    // 0.97 of {30, 1.0} over 8192..131072 words (8192: 0.86) - the larger K it picks shortens
    // the pointwise products, which are 60-66% of the time
    static inline double FftNativeButterfly[2] = { 10, 0.8 };

    // From this many words in the shorter operand (and not too unbalanced): the AVX2
    // number-theoretic transforms (Ntt.cpp, NttAvx2.asm; AVX2, x64 and x86), up to products of 2^21
    // words (the transform lengths 2^k and 3·2^k: at most 1.5 times the product).
    // x64 (Zen 3), of the Toom / FFT levels: 896 words 0.82, 1024 0.73, 1536 0.76-0.81, 2048
    // 0.59, 4096-8192 0.46-0.50, 16384-131072 0.40-0.50; of GMP 0.42-0.63 from 4096. x86: from
    // 256 words, from 128 when filled (128, 192: of GMP 0.47-0.87; 96 of GMP: products from 48
    // words through the NTT 1.0-3.6, the Toom levels 0.87-1.03 there).
    // AArch64 (Cortex-X1; NttNeon.s, Shoup's twiddles, 4 lanes): 4096 x 4096 words 0.98 of the
    // Toom levels (1.09 of GMP); 1024 still 1.16-1.22 of them, and the divisions / Parse with
    // the NTT on their products from 448 words 1.15-1.25 of without: from 4096.
    // A narrow-multiplier core (Cpu::ArmNarrow; Neoverse-N1, the Toom levels there cost more):
    // from 1024 - of from 4096: mul 1024 0.83, todec 4096 0.87, parse 4096 0.90 (768..2048 equal).
    // NttBalancedFrom (0: off): balanced products (a <= 1.25·b) below it take the NTT from
    // NttThreshold only when they fill 0.9 of the transform (not from half of it); from it always.
    // Neoverse-N1 again (2026-12-05, the fused Toom passes), balanced, of GMP's time - the NTT /
    // Toom-6: filled 1024 1.03 / 1.16, 1536 1.05 / 1.17, 2048 0.85 / 1.20; from half of the
    // threshold (filled) 512 1.27 / 1.18, 768 1.25 / 1.11; not filled 1152 1.44 / 1.15, 1280
    // 1.25 / 1.11, 1408-2304 equal, 2560 1.04 / 1.18: 2304. The unbalanced ones (Parse: 2100 x
    // 1412 words at 4096) and the prepared divisions (their transforms kept) keep the NTT from
    // 512 / 1024 (with this rule there too: parse 4096 1.06, todec 4096-16384 1.02-1.04 of the time).
    // Then (2026-12-06, Toom-6 with paired divisions), N1, microseconds, Toom-6 / NTT: the 3·2^a
    // transforms lose even filled (1408 418 / 452, 1472 450 / 456, 1536 467 / 460; 2304-2432
    // 829-894 / 912-921, 2496 919 / 924, 2560 962 / 929), the 2^a ones win from 5/6 (1664 498 /
    // 534, 1728 559 / 526, 1792-2048 572-698 / 530-547): below NttBalancedFrom the NTT only on a
    // power-of-two transform filled to 5/6 (NttWorthBalanced), from 2560 always.
    // Squares (one transform fewer, but the Toom levels' squares cheaper still): with
    // SqrNttFrom > 0 a square takes the NTT from SqrNttFrom words only on a power-of-two
    // transform filled to 5/6, from SqrNttBalancedFrom always (0: as the products). N1
    // (2026-12-08, the square kernel at the multiplier's limit), Toom / NTT of the time: 1024
    // 0.91, 1792 0.92, 2560 0.89, 2048 1.05, 2304-2816 equal, 3072-4096 1.08-1.33. Again with the
    // Chinese remainder in passes (2026-12-08), NTT / Toom: 1024 0.97, 1920 0.87, 2048 0.80.
    // NttWrapFrom > 0 (0: off): a balanced product of N words above a power of two m >= it by
    // at most a quarter (3/16 from m = 32768), whose plain transform is 3·2^a (1.5 times the
    // cyclic one), as the cyclic product on m plus the low N - m words (Karatsuba.cpp, NttWrap).
    // N1 (2026-12-08), of the time without it: N = 1.06·2^a 0.68-0.70, 1.125 0.76-0.81, 1.19
    // 0.82-0.90, 1.25 0.87-1.0 (m 32768: 1.01-1.05); squares and products alike.
    // Again with the NTT a third cheaper (2026-12-09: the Chinese remainder in passes, the
    // prime-factor radix-3 level, the lazy inverse), against GMP. N1, from 1024 -> 896 (the TFT
    // from 1024): products 912 words 1.03 -> 0.93, 1072 1.01 -> 0.92; squares 912 1.07 -> 1.01,
    // 1280 1.02 -> 0.87. Wide cores (Cortex-X1) the narrow ones' rules, the NTT from 1536 (was
    // 4096 and the fill rule), the TFT from 1792, the wrap: products 1824 1.09 -> 1.00, 2176 1.09
    // -> 0.86, 3648 1.07 -> 0.84, 4352 1.02 -> 0.87; squares 2176 1.11 -> 0.83, 3648 1.22 ->
    // 0.95, 4352 1.13 -> 0.95.
#if FULLINT_ARM64
    static constexpr int DefaultNttThreshold(CpuKind k) noexcept { return k.Narrow ? 896 : 1536; }
    static constexpr SnapshotField<&SettingsSnapshot::Ntt> NttThreshold{};
    static constexpr int DefaultNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 2560; }
    static constexpr SnapshotField<&SettingsSnapshot::NttBalanced> NttBalancedFrom{};
    static constexpr int DefaultSqrNttFrom(CpuKind k) noexcept { return k.Narrow ? 896 : 1536; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNtt> SqrNttFrom{};
    static constexpr int DefaultSqrNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 2816; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNttBalanced> SqrNttBalancedFrom{};
    static constexpr int DefaultNttWrapFrom([[maybe_unused]] CpuKind k) noexcept { return 4096; }
    static constexpr SnapshotField<&SettingsSnapshot::NttWrap> NttWrapFrom{};
#elif FULLINT_WORD64
    static constexpr int DefaultNttThreshold([[maybe_unused]] CpuKind k) noexcept { return 896; }   // (and from 448 when filled: 512, 768 words)
    static constexpr SnapshotField<&SettingsSnapshot::Ntt> NttThreshold{};
    static constexpr int DefaultNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::NttBalanced> NttBalancedFrom{};
#elif FULLINT_ARM32
    // ARMv7 (Neoverse-N1 in AArch32). NEON (arm32/NttNeon.s): from 1024 words - 1024 0.55 of GMP's
    // time (Toom-6: 0.88), 4096 0.51 (the portable NTT: 1.52); from 512 256 words lost (0.98 /
    // 0.84). Without NEON (the portable C++ NTT): from 4096 - 128 words 22.4 us without it, 90 us
    // with it from 128; 1024 words 524 / 818 us (from 2048); 4096 3.74 / 3.69 ms
    static constexpr int DefaultNttThreshold(CpuKind k) noexcept { return k.Neon ? 1024 : 4096; }
    static constexpr SnapshotField<&SettingsSnapshot::Ntt> NttThreshold{};
    static constexpr int DefaultNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::NttBalanced> NttBalancedFrom{};
#else
    static constexpr int DefaultNttThreshold([[maybe_unused]] CpuKind k) noexcept { return 256; }
    static constexpr SnapshotField<&SettingsSnapshot::Ntt> NttThreshold{};
    static constexpr int DefaultNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::NttBalanced> NttBalancedFrom{};
#endif
#if !FULLINT_ARM64
    static constexpr int DefaultSqrNttFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNtt> SqrNttFrom{};
    static constexpr int DefaultSqrNttBalancedFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNttBalanced> SqrNttBalancedFrom{};
    static constexpr int DefaultNttWrapFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::NttWrap> NttWrapFrom{};
#endif
    // The truncated transform (NttMultiply; ARM): from this many digits of product (0: off), the
    // product on j eighths (NttTftBlocks 16: sixteenths) of a power-of-two transform where that
    // is shorter than 2^a / 3·2^a (not 15/16: it loses to 2^a). NttTftForce (tests, probes): only
    // that j. Neoverse-N1, of the plain NTT's time (products / squares): N = 1.125·2^a words 0.75-0.78
    // / 0.80-0.81, 1.19-1.25 0.80-0.82 / 0.83-0.86, 1.3-1.375 0.89-0.90 / 0.91-0.93, 1.625
    // 0.90-0.91 / 0.90-0.93, 1.75 0.94-0.95 / 0.96; with it the NTT wrap only to 1.125·2^a.
    // Cortex-X1 (the NTT from 4096 words), against GMP, without / with: products 4864 words 1.38
    // -> 1.07, 6896 1.08 -> 0.95, 9744 1.16 -> 0.93, 19488 1.09 -> 0.87, 38960 1.11 -> 0.90;
    // squares 4864 1.52 -> 1.23, 9744 1.33 -> 1.08, 19488 1.24 -> 1.00, 38960 1.27 -> 1.06.
    // From 12288 digits there (6144 words of product): below it the TFT's fill takes the NTT from
    // half its threshold where the Toom levels win (2432 x 2432 words 1.08 -> 1.11); 3440 x 3440
    // (13760 digits on 14/16 of 2^14) 1.01 -> 0.92. With the balanced rule there too (below):
    // from the start, NttTftWorthFrom decides.
#if FULLINT_ARM64
    static constexpr int DefaultNttTft([[maybe_unused]] CpuKind k) noexcept { return 1; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTft> NttTft{};
    static constexpr int DefaultNttTftBlocks([[maybe_unused]] CpuKind k) noexcept { return 16; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTftBlocks> NttTftBlocks{};
#else
    static constexpr int DefaultNttTft([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTft> NttTft{};
    static constexpr int DefaultNttTftBlocks([[maybe_unused]] CpuKind k) noexcept { return 8; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTftBlocks> NttTftBlocks{};
#endif
    static inline int NttTftForce = 0;
    // A balanced product below NttBalancedFrom takes the truncated transform against the Toom
    // levels from this many words, a square from SqrNttTftFrom (0: never). N1 with the Chinese
    // remainder in passes (2026-12-08), of Toom's time - products: 1216 1.00, 1280 0.96, 1344-1408
    // 0.92-0.93, 1664 0.85; squares: 1216 1.01, 1280 1.00, 1344 0.95, 1408 0.90, 1664 0.91, 1792
    // 0.87, 2688 0.82. Then (2026-12-09, the NTT a third cheaper) N1 from 1024 both; wide cores
    // (Cortex-X1) from 1792 (1088-1296 words 1.2-1.4 of GMP with it; 1824 1.09 -> 1.00).
#if FULLINT_ARM64
    static constexpr int DefaultNttTftWorthFrom(CpuKind k) noexcept { return k.Narrow ? 1024 : 1792; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTftWorth> NttTftWorthFrom{};
    static constexpr int DefaultSqrNttTftFrom(CpuKind k) noexcept { return k.Narrow ? 1024 : 1792; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNttTft> SqrNttTftFrom{};
#else
    static constexpr int DefaultNttTftWorthFrom([[maybe_unused]] CpuKind k) noexcept { return 1280; }
    static constexpr SnapshotField<&SettingsSnapshot::NttTftWorth> NttTftWorthFrom{};
    static constexpr int DefaultSqrNttTftFrom([[maybe_unused]] CpuKind k) noexcept { return 1344; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrNttTft> SqrNttTftFrom{};
#endif
    // the NTT product alone (tests): false, r untouched, without the kernels or too long
    static bool NttMultiply(CSpan a, CSpan b, Span r);
    // whether the NTT kernels are there and a product of len words fits them
    static bool NttFits(size_t len);
    // whether the NTT pays off for a product of len words (C#: NttOps.Worth): from NttThreshold
    // (full) whenever it fits, from half of it only when the product fills 0.9 of the transform
    // (512, 768 words on 2048, 3072 digits: x64 of GMP 1.00-1.03 / 0.98-1.00 against the Toom
    // levels' 1.12 / 1.13; not filled, 384 / 640 words: 1.25 / 1.16 against 1.11 / 1.12)
    static bool NttWorth(size_t len, bool full);
    // a balanced product below NttBalancedFrom: the transform (2^a, 3·2^a; tftToo: the
    // truncated transform's too) filled to 5/6. 3·2^a counts since its prime-factor level and the
    // lazy inverse (N1 1520 x 1520 words against GMP 1.01 -> 0.77, squares 1.03 -> 0.81)
    static bool NttWorthBalanced(size_t len, bool tftToo = false);
    // the cyclic NTT (C#: NttOps.CyclicLength / MultiplyCyclic): the shortest m = 2^a or 3·2^a >= minWords
    // (0: no kernels or too long); r = a·b mod β^m - 1 through the cyclic convolution of 2m
    // digits, the carry out of the top brought in at the bottom, β^m - 1 written as 0
    static size_t NttCyclicLength(size_t minWords);
    static void NttMultiplyCyclic(CSpan a, CSpan b, Span r);

    // A factor used many times (the prepared divisors of ToString): its forward transforms for
    // the three primes, computed once; a product with it then transforms only the other factor
    // (two transforms instead of three). Full: products of productWords words (the length the
    // full product would take); cyclic: products modulo β^m - 1 (m from NttCyclicLength).
    struct NttImage
    {
        size_t L = 0;                  // the transform length (0: none)
        size_t words = 0;              // full: the product's words; cyclic: m
        bool cyclic = false;
        std::vector<uint32_t> data;    // 3·L values
    };
    static NttImage NttPrepare(CSpan b, size_t words, bool cyclic);
    // r = a·b (full: r.size() = image.words) or a·b mod β^m - 1 (cyclic: r.size() = m)
    static void NttMultiplyImage(CSpan a, const NttImage& b, Span r);

#if FULLINT_ARM64
    // AArch64, fullint_kara_tune on a Cortex-X1 (Galaxy S21+, 2026-11-21; the 4-way rows of
    // arith.inc): the basecase ~1.9 cycles a word product, a Karatsuba level pays off from 24
    // words (32: 0.89 of the basecase, 48: 0.80, 64: 0.72, 128: 0.57; 48 was 0.08-0.10 worse
    // from 64 words). Toom-3 from 192 (of Karatsuba alone: 192 0.96, 768 0.90, 2048 0.83, 4096
    // 0.78; from 128 it loses 5% at 128). Toom-4 from 256 (512 0.94, 1024-4096 0.90, 8192 0.83).
    // Toom-6 from 512, as on x64 (768 0.92, 1024-1536 0.95, 3072-8192 0.86-0.91).
    // A narrow-multiplier core (Cpu::ArmNarrow; fullint_kara_tune on a Neoverse-N1, Oracle
    // Ampere A1, 2026-11-24: 7 cycles a word product): Karatsuba from 12 words (of the basecase:
    // 16 0.87, 32 0.68, 64 0.53, 128 0.40, 1024 0.17; 24 was 0.12-0.14 worse from 32), Toom-3 from
    // 96 (of Karatsuba alone: 192 0.96, 512 0.89, 1024 0.82, 4096 0.71; from 64 it loses 7% at
    // 64); Toom-4 / Toom-6 the same as on the wide cores (N1: 192-256 / 384-512 equal).
    // N1 again (2026-12-04, the Karatsuba middle in place): Toom-4 from 128 (of Karatsuba alone:
    // 128 0.98, 192 0.93, 256 0.90; Toom-3 from 96 lost 2% at 96 and is behind Toom-4 from 128),
    // Toom-6 from 256 (of Toom-4 from 128: 256 1.0, 320 0.93, 384 0.96, 512-768 equal).
    // N1 again (2026-12-05, the fused Toom passes), of GMP's time: Toom-3 from 80 (80 1.11 ->
    // 1.08, 87 1.06 -> 1.02; 64-72 Karatsuba), Toom-4 from 96 (100 1.06 -> 1.01, 108-127 1.15-1.17
    // -> 1.08-1.10; Toom-3 there 1.12-1.15).
    // N1 again (2026-12-06, the passes four words a step, MulSmall, the Karatsuba middle in one
    // pass): Toom-6 from 144 (of GMP's time, Toom-4 -> Toom-6: 160-168 1.04 -> 0.98, 176-240
    // 1.07-1.15 -> 1.03-1.09, 960-1344 2-7% faster; from 128 it loses, 128 1.07 -> 1.11; from
    // 136 it wins at 136 but loses at 140 and 832 - pieces of 139 - 3%).
    // N1 again (2026-12-07, every Karatsuba level below Toom-3 on the kernels directly): Toom-3
    // from 68 (of GMP's time, from 80 -> 68: 68 1.01 -> 0.98, 74-78 1.01-1.06 -> 0.97-1.00, 80
    // 1.05 -> 1.04; from 64: 64 0.97 -> 1.04, Karatsuba's halves of 32 there).
    // Wide cores again (Cortex-X1, 2026-12-10, with all of the above; medians of three, of GMP's
    // time): Karatsuba from 20 and Toom-6 from 288 (with the squares' level from 40, below):
    // products 304 words 1.03 -> 0.96, 336-464 1.04-1.08 -> 0.97-1.02, 160 1.05 -> 1.00, 176
    // 0.96 -> 0.92; squares 304-512 1.05-1.10 -> 1.00-1.06; a / b 2N / N 656-944 1.03-1.09 ->
    // 1.02-1.05; elsewhere within noise. Toom-6 from 384 / 416 left 304-368 at 1.03-1.08; Toom-3
    // from 128 lost 8% at 128, Toom-4 from 192 within noise, Karatsuba from 16 / 28 / 32 lost.
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Narrow ? 12 : 20; }
    static constexpr SnapshotField<&SettingsSnapshot::Kara> Threshold{};
    static constexpr int DefaultToom3Threshold(CpuKind k) noexcept { return k.Narrow ? 68 : 192; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom3> Toom3Threshold{};
    static constexpr int DefaultToom4Threshold(CpuKind k) noexcept { return k.Narrow ? 96 : 256; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom4> Toom4Threshold{};
    static constexpr int DefaultToom6Threshold(CpuKind k) noexcept { return k.Narrow ? 144 : 288; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom6> Toom6Threshold{};
    // Toom-8 (Toom8.cpp): 15 products of an eighth against Toom-6's 11 of a sixth, a longer
    // interpolation (N1 at 1408 words: 60 us of 400, Toom-6's 36 of 416). N1 (2026-12-06), of
    // Toom-6's time (NTT as by default): from 768 768-896 words 0.96-0.98, 1152-1664 0.90-0.97,
    // 2112-2496 0.92-0.95, 960-1088 and the NTT sizes equal; from 512 also 512-704 0.96-0.99 but
    // 960-1088 1.00-1.02 (pieces of 121-137 words, Toom-4, against Toom-6's of 161-182).
    // With the evaluation in fused passes (Sum4Lsh, 2026-12-07) from 384: of the time from 768,
    // products 384-736 words 0.94-0.98 (against GMP 384-448 1.05-1.07 -> 0.99-1.01, 640 1.07 ->
    // 1.03), squares 0.95-0.99, 768-1600 equal; from 352 the square of 352 words 1.06
    // Wide cores (Cortex-X1, 2026-12-10, of GMP's time, medians of three; it was off): from 768
    // products 816-1632 words 1.01-1.08 -> 0.93-1.02 (976 1.08 -> 1.00, 1056 1.07 -> 0.97),
    // squares 2-7% less (976 1.08 -> 1.01); from 640 the square of 688 words 1.07 -> 1.12, from
    // 896 816 not won
    static constexpr int DefaultToom8Threshold(CpuKind k) noexcept { return k.Narrow ? 384 : 768; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom8> Toom8Threshold{};
#elif FULLINT_WORD64
    // Shorter operand below this many words: the basecase (column) multiply.
    // C# uses 64: there each core call costs ~10-15 ns more (interop). Here a kernel call is
    // a direct call; tuned with fullint_kara_tune (Zen 3): 28..48 are equal within noise and
    // 7-22% faster than 64 at 48..96 words, below 24 it loses. 32 was the middle; with the
    // 8-way MultAdx.asm the kernel alone wins up to ~44 words (40: 603 ns against a Karatsuba
    // level's 786; 48: 856 against 778): 48.
    // Again (2026-12-16, core cycles on Zen 3) with the Karatsuba levels on the kernels directly
    // (KaraDirectX) and MultAdx.asm entering its blocks in the middle (lengths not a multiple of
    // 8 at the blocks' speed): 32, of the time at 48 - 32 words 0.96, 40-44 0.87-0.88, 64 0.96,
    // 72-80 0.90-0.92, 128 0.97, 160 0.90, 256 0.97, 320 0.90; 48 / 96 / 192 / 383 equal (28-32
    // equal; 24: 48, 96, 192 1.08).
    static constexpr int DefaultThreshold([[maybe_unused]] CpuKind k) noexcept { return 32; }
    static constexpr SnapshotField<&SettingsSnapshot::Kara> Threshold{};

    // From this many words in the shorter operand (operands not too unbalanced): Toom-3.
    // fullint_kara_tune toom (Zen 3, 2026-11-18, the 8-way MultAdx and the Karatsuba at 48): from
    // 256 Toom-3 is 1.10 of Karatsuba alone at 256 words, from 384 1.00 there; 384 also 0.92 at
    // 768, 0.99 at 1024 (from 256: 1.00, 1.06). C# keeps 256 (its interop per kernel call).
    // With BMI2 + ADX (2026-12-16) Toom3X (Toom3.cpp: the points 0, 1, -1, 2, inf on the kernels
    // directly, the division by 3 by DivExactM) from 192: core cycles on Zen 3, of the time from 384
    // (Karatsuba 32) - 208 words 0.975, 224-240 0.94-0.96, 256 0.97, 288 0.93, 383 0.96, 128-192
    // within 0.5%; from 160 it loses 8% at 160.
    static constexpr int DefaultToom3Threshold(CpuKind k) noexcept { return k.Adx ? 192 : 384; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom3> Toom3Threshold{};

    // From this many words in the shorter operand (operands not too unbalanced): Toom-4
    // (C#: Toom4Threshold, 512). With BMI2 + ADX (Toom-3 from 192, 2026-12-17) from 320: core
    // cycles on Zen 3, of the time from 512 - 320 words 0.985, 352 0.95, 384 0.97, 416-448 0.98-0.99,
    // 480 1.01; from 256 equal at 256-288 (from 192-224: 192-240 1.05).
    static constexpr int DefaultToom4Threshold(CpuKind k) noexcept { return k.Adx ? 320 : 512; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom4> Toom4Threshold{};

    // From this many words in the shorter operand (operands not too unbalanced): Toom-6 (Toom6.cpp).
    // fullint_kara_tune toom6 (Zen 3), with Toom-6 / without: 512..768 best, 0.92-0.93 at
    // 1024-2048 words, 0.86 at 4096, 0.85 at 6144-8192 (C# 1024: its interop per core call).
    static constexpr int DefaultToom6Threshold([[maybe_unused]] CpuKind k) noexcept { return 512; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom6> Toom6Threshold{};
    static constexpr int DefaultToom8Threshold([[maybe_unused]] CpuKind k) noexcept { return 1 << 24; }   // Toom-8: off (the NTT from 896 words)
    static constexpr SnapshotField<&SettingsSnapshot::Toom8> Toom8Threshold{};
#else
    // x86: a word product is four 32x32 multiplies, the basecase ~4x dearer than on x64, so
    // every level pays off earlier. fullint_kara_tune on the x86 build (Zen 3): Karatsuba
    // 16..24 best (48 words 0.77 of the basecase, 32: 0.83); Toom-3 from 96 (4096 words 0.71
    // of Karatsuba alone, 256: 0.76); Toom-4 from 256 (0.86-0.94, 512: 0.88-0.95); Toom-6 from
    // 512 (0.94 at 768, 0.92-0.93 at 1024-2048, 0.85 at 6144-8192).
    static constexpr int DefaultThreshold([[maybe_unused]] CpuKind k) noexcept { return 20; }
    static constexpr SnapshotField<&SettingsSnapshot::Kara> Threshold{};
    static constexpr int DefaultToom3Threshold([[maybe_unused]] CpuKind k) noexcept { return 96; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom3> Toom3Threshold{};
    static constexpr int DefaultToom4Threshold([[maybe_unused]] CpuKind k) noexcept { return 256; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom4> Toom4Threshold{};
    static constexpr int DefaultToom6Threshold([[maybe_unused]] CpuKind k) noexcept { return 512; }
    static constexpr SnapshotField<&SettingsSnapshot::Toom6> Toom6Threshold{};
    static constexpr int DefaultToom8Threshold([[maybe_unused]] CpuKind k) noexcept { return 1 << 24; }   // Toom-8: off
    static constexpr SnapshotField<&SettingsSnapshot::Toom8> Toom8Threshold{};
#endif

    // Squares (a·a, the same words twice) below this many words go to FullIntCore::Sqr (SqrAdx.asm),
    // from it a Karatsuba square level (C#: Karatsuba.SqrThreshold). A Multiply with an explicit
    // Karatsuba threshold other than Threshold (tests, tuning) uses that one for squares too.
#if FULLINT_ARM64
    // a narrow-multiplier core (Cpu::ArmNarrow): 16 - Neoverse-N1 with the square kernel at the
    // multiplier's 6.9 cycles a word product (Sqr.s, 2026-12-08), of the time of 24: squares of
    // 16-22, 32-44 and 256 words 0.88-0.93, 64-512 0.96-0.98, none slower (14: 30 words 1.03;
    // 24 was fullint_tune's, 0.82 of 96); a wide one 40 (Cortex-X1 48-68, 0.96-0.98; Neoverse-N2
    // 48 twice; X1 again 2026-12-10 with Karatsuba from 20: 40, squares of 320-544 words 3-5%
    // less than with 48, 32 / 64 not better)
    static constexpr int DefaultSqrThreshold(CpuKind k) noexcept { return k.Narrow ? 16 : 40; }
    static constexpr SnapshotField<&SettingsSnapshot::Sqr> SqrThreshold{};
#elif FULLINT_WORD64
    // 96 with the 8-way SqrAdx.asm (64..832 words of GMP's squares: mean 1.075, with 64 1.12)
    static constexpr int DefaultSqrThreshold([[maybe_unused]] CpuKind k) noexcept { return 96; }
    static constexpr SnapshotField<&SettingsSnapshot::Sqr> SqrThreshold{};
#else
    static constexpr int DefaultSqrThreshold([[maybe_unused]] CpuKind k) noexcept { return 32; }   // x86/SqrAdx.asm: 32..48 equal, a square 0.64-0.75 of a product
    static constexpr SnapshotField<&SettingsSnapshot::Sqr> SqrThreshold{};
#endif
    // Squares' own Toom-3 / Toom-4 thresholds (0: the products'; only with the default
    // thresholds). Narrow ARM64 (N1, 2026-12-08, of the time with the products' 68 / 96): Toom-3
    // from 96 squares of 72-80 words 0.93; Toom-4 from 144 96-128 0.985, 1024 0.97.
    // Wide ARM64 (Cortex-X1, 2026-12-10, against GMP, the products' 192 / 256 -> 256 / 320):
    // squares of 192-208 words 1.04-1.06 -> 0.99-1.01, 272 1.02 -> 0.99 (a Toom level costs a
    // square as much interpolation as a product, a smaller share of it saved); from 288 Toom-6
    // as the products (its own threshold 384-640 lost: 400-656 words up to 8% slower).
#if FULLINT_ARM64
    static constexpr int DefaultSqrToom3Threshold(CpuKind k) noexcept { return k.Narrow ? 96 : 256; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrToom3> SqrToom3Threshold{};
    static constexpr int DefaultSqrToom4Threshold(CpuKind k) noexcept { return k.Narrow ? 144 : 320; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrToom4> SqrToom4Threshold{};
#else
    static constexpr int DefaultSqrToom3Threshold([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrToom3> SqrToom3Threshold{};
    static constexpr int DefaultSqrToom4Threshold([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrToom4> SqrToom4Threshold{};
#endif
    // and Toom-6 (0: the products'; only with the default thresholds)
    static constexpr int DefaultSqrToom6Threshold([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::SqrToom6> SqrToom6Threshold{};

    // a and b the same words: a square (one evaluation / transform, the square kernel below)
    static bool Same(CSpan a, CSpan b) { return a.data() == b.data() && a.size() == b.size(); }

    // Scratch words needed by Multiply.
    static size_t ScratchLength(size_t lenA, size_t lenB) { return 16 * (lenA > lenB ? lenA : lenB) + 1024; }

    // r = a * b with r.size() == a.size() + b.size().
    static void Multiply(CSpan a, CSpan b, Span r);
    // the same on a snapshot's thresholds (the operation's, taken once at its start)
    static void Multiply(CSpan a, CSpan b, Span r, const SettingsSnapshot& s);
    static void Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold);
    static void Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold);
    static void Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int fftThreshold);
    static void Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int toom6Threshold, int fftThreshold);
    static void Multiply(CSpan a, CSpan b, Span r, int threshold, int toom3Threshold, int toom4Threshold, int toom6Threshold,
                         int toom8Threshold, int fftThreshold);
    // the FFT product alone with K = 2^k pieces (tests: the FFT on small numbers)
    static void FftMultiply(CSpan a, CSpan b, Span r, int k);

    // Products modulo β^m - 1 (C#: Karatsuba.MultiplyMod): through the cyclic NTT (a power of
    // two m; AVX2) or the cyclic FFT from cyclicFrom
    // words (the convolution without zero padding wraps: about half the transform of the full
    // product), otherwise the full product folded. MulModLength: the m that MultiplyMod takes
    // for at least minWords words. r in [0, β^m - 1) (β^m - 1, the other zero, written as 0);
    // a and b at most m words.
    static size_t MulModLength(size_t minWords, size_t cyclicFrom);
    static void MultiplyMod(CSpan a, CSpan b, Span r, size_t cyclicFrom);
    static void MultiplyMod(CSpan a, CSpan b, Span r, size_t cyclicFrom, const SettingsSnapshot& s);
    // r = x mod (β^m - 1), m = r.size(), in [0, β^m - 1)
    static void FoldMod(CSpan x, Span r);

    // r = a·b mod β^n, n = r.size() (the low half; Mulders: the low k = 0.7n words multiplied in
    // full, the two cross terms of the rest short again; the MulLoAdx.asm kernel below
    // MulLoThreshold words, the full product without BMI2 + ADX)
    static void MultiplyLow(CSpan a, CSpan b, Span r);
    static void MultiplyLow(CSpan a, CSpan b, Span r, const SettingsSnapshot& s);
#if FULLINT_ARM64
    static constexpr int DefaultMulLoThreshold(CpuKind k) noexcept { return k.Narrow ? 36 : 96; }   // narrow: fullint_tune on N1, twice, 0.95 of 96
    static constexpr SnapshotField<&SettingsSnapshot::MulLo> MulLoThreshold{};
#else
    static constexpr int DefaultMulLoThreshold([[maybe_unused]] CpuKind k) noexcept { return 96; }
    static constexpr SnapshotField<&SettingsSnapshot::MulLo> MulLoThreshold{};
#endif
    // From this many words the short products (low and high halves) are the full product (0:
    // never): on the NTT the short one's pieces (0.7n and two of 0.3n) cost more than the whole.
    // Of the full product's time, low / high: Neoverse-N1 864 words 0.94 / 0.94, 1024-16384
    // 1.07-1.56 / 1.04-1.36; Cortex-X1 1728 0.95 / -, 2048-16384 1.08-1.52 / 1.04-1.37; Zen 3
    // 864 0.87 / 0.90, 1024-16384 1.11-1.65 / 1.0-1.9; x86 (Zen 3) 256-16384 1.0-2.3.
#if FULLINT_ARM64
    static constexpr int DefaultMulLoFullFrom(CpuKind k) noexcept { return k.Narrow ? 1024 : 2048; }
    static constexpr SnapshotField<&SettingsSnapshot::MulLoFull> MulLoFullFrom{};
#elif FULLINT_X64
    static constexpr int DefaultMulLoFullFrom(CpuKind k) noexcept { return k.Avx2 ? 1024 : 0; }   // (without AVX2 no NTT)
    static constexpr SnapshotField<&SettingsSnapshot::MulLoFull> MulLoFullFrom{};
#elif FULLINT_X86
    static constexpr int DefaultMulLoFullFrom(CpuKind k) noexcept { return k.Avx2 ? 256 : 0; }   // (the NTT from 256)
    static constexpr SnapshotField<&SettingsSnapshot::MulLoFull> MulLoFullFrom{};
#else
    static constexpr int DefaultMulLoFullFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::MulLoFull> MulLoFullFrom{};
#endif

    // r ≈ ⌊a·b / β^n⌋ for a and b of n = r.size() words (the high half; Mulders again: the top
    // k words multiplied in full, the cross terms high and short): below the true value by at
    // most MulHiError(n) units; the full product below MulHiThreshold words
    static void MultiplyHigh(CSpan a, CSpan b, Span r);
    static uint64_t MulHiError(size_t n);
    // Neoverse-N1: 0.87-0.93 of the full product's time at 64-1024 words (thresholds 32-64,
    // l 20-30% about the same; 40-50% slower than the full product)
    static inline int MulHiThreshold = 32;
    static inline int MulHiPercent = 25;   // l = n - k, in percent of n (at most half)
    // From this many words the full product (MulHiFull; 0: never). Neoverse-N1 (2026-12-04), the
    // short product of the full one's time: 2049, 4097, 4873, 8193 words (the wrap) 1.09-1.49,
    // 3445 / 6889 (a power of two filled to 0.84) 1.18 / 1.28, elsewhere 0.87-0.96 - so only on
    // those; with the NTT a third cheaper everywhere from where the NTT starts (MulLoFullFrom).
#if FULLINT_ARM64
    static constexpr int DefaultMulHiFullFrom(CpuKind k) noexcept { return k.Narrow ? 1024 : 2048; }
    static constexpr SnapshotField<&SettingsSnapshot::MulHiFull> MulHiFullFrom{};
#elif FULLINT_X64
    static constexpr int DefaultMulHiFullFrom(CpuKind k) noexcept { return k.Avx2 ? 1024 : 0; }
    static constexpr SnapshotField<&SettingsSnapshot::MulHiFull> MulHiFullFrom{};
#elif FULLINT_X86
    static constexpr int DefaultMulHiFullFrom(CpuKind k) noexcept { return k.Avx2 ? 256 : 0; }
    static constexpr SnapshotField<&SettingsSnapshot::MulHiFull> MulHiFullFrom{};
#else
    static constexpr int DefaultMulHiFullFrom([[maybe_unused]] CpuKind k) noexcept { return 0; }
    static constexpr SnapshotField<&SettingsSnapshot::MulHiFull> MulHiFullFrom{};
#endif
    static bool MulHiFull(size_t n);

private:
    // the thresholds of one Multiply call, passed down the recursion
    struct Limits
    {
        int Kara, Toom3, Toom4, Toom6, Fft, SqrKara, Ntt, NttBalanced, Toom8;
        int SqrToom3 = 0, SqrToom4 = 0, SqrToom6 = 0;   // 0: Toom3, Toom4, Toom6
        const SettingsSnapshot* Cfg = nullptr;           // the operation's snapshot (the NTT's rules); nullptr: the current one
        const SettingsSnapshot& Settings() const noexcept { return Cfg ? *Cfg : SettingsSnapshot::Current(); }
    };


    static void Toom6(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static void Toom8(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static int Evaluate8(const CSpan* x, Span v, size_t e, Span tmp);
    static int Evaluate6(CSpan x0, CSpan x1, CSpan x2, CSpan x3, CSpan x4, CSpan x5, Span v, size_t e, Span tmp);
    static void Mul(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static void MulTop(CSpan a, CSpan b, Span r, const Limits& lim);
    static void AddAt(Span r, CSpan c, size_t upTo);
    static void MulUnbalanced(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static void Toom3(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
#if FULLINT_X64
    static void Toom3X(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
#endif
    static void Toom4(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static void Toom43(CSpan a, CSpan b, Span r, Span scratch, const Limits& lim);
    static void FftMul(CSpan a, CSpan b, Span r, const Limits& lim, int forceK);
    static void ChooseFft(size_t la, size_t lb, int forceK, int& k, size_t& m, int& nBits);
    static void ChooseFftCyclic(size_t mMin, bool exact, int& k, size_t& m, int& nBits);
    static void Convolve(CSpan a, CSpan b, Span r, int k, size_t m, int nBits, const Limits& lim);
    static void Evaluate4(CSpan x0, CSpan x1, CSpan x2, CSpan x3, Span p1, Span pm1, Span p2, Span pm2, Span ph,
                          Span t, Span u, bool& negPm1, bool& negPm2);
    static void Evaluate(CSpan x0, CSpan x1, CSpan x2, Span p1, Span pm1, Span pm2, bool& negPm1, bool& negPm2);
    static bool SignedAdd(CSpan x, bool xNegative, CSpan y, bool yNegative, Span r);
};

#if FULLINT_ARM64 && FULLINT_ARM64_ASM
// AArch64: the Toom levels in fused passes (ToomLsh.s) - a shift and an add / sub in one pass,
// where they took two (Neoverse-N1: a pass over 66 words ~35 ns)
#define FULLINT_TOOM_FUSED 1

// r = a + (b << s) (r: max(a, b) words, may be the longer one; a empty: a shift); returns the
// carry word
inline uint64_t ToomAddLsh(CSpan a, CSpan b, Span r, int s)
{
    return Fullint64AddLshWIN(a.data(), b.data(), r.data(), (int64_t)a.size(), (int64_t)b.size(), s);
}

// a -= b << s (b not longer than a); true when it went negative
inline bool ToomSubLsh(Span a, CSpan b, int s)
{
    return Fullint64SubLshWIN(a.data(), b.data(), a.data(), (int64_t)a.size(), (int64_t)b.size(), s) != 0;
}

// minus = (w - m) >> sm, plus = (w + m) >> sp for m given as |m| and its sign (both results
// >= 0 in the Toom levels: sums of non-negative coefficients); minus must not be w or m, plus
// may be either. True when a difference went negative (an internal error).
inline bool ToomHalves(CSpan w, CSpan m, bool mNegative, Span minus, int sm, Span plus, int sp)
{
    int64_t n = (int64_t)w.size();
    if (mNegative)
    {
        Fullint64AddRshWIN(w.data(), m.data(), minus.data(), n, sm);
        return Fullint64SubRshWIN(w.data(), m.data(), plus.data(), n, sp) != 0;
    }
    bool neg = Fullint64SubRshWIN(w.data(), m.data(), minus.data(), n, sm) != 0;
    Fullint64AddRshWIN(w.data(), m.data(), plus.data(), n, sp);
    return neg;
}

// a Toom evaluation's pair: plus = a + (b << s), minus = |a - (b << s)| (n words each, b << s
// fitting; one pass: AddSubLsh); returns the sign of a - (b << s): -1, 0, 1. s = 0: a plain pair.
inline int ToomPairLsh(CSpan a, CSpan b, int s, Span plus, Span minus)
{
    size_t n = a.size();
    if (s == 0)
    {
        FullIntCore::Add(a, b, plus);
        int c = FullIntCore::Sub(a, b, minus);
        return c;
    }
    // compare from the top: word j of b << s is b[j] << s | b[j + 1] >> (64 - s)
    int c = 0;
    for (size_t j = 0; j < n; j++)
    {
        uint64_t w = (b[j] << s) | (j + 1 < n ? b[j + 1] >> (64 - s) : 0);
        if (a[j] != w) { c = a[j] > w ? 1 : -1; break; }
    }
    (c >= 0 ? Fullint64AddSubLshWIN : Fullint64AddRSubLshWIN)(a.data(), b.data(), plus.data(), minus.data(), (int64_t)n, s);
    return c;
}
#endif

}  // namespace fullnumerics
