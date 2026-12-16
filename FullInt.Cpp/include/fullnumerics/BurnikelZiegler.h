// Port of FullInt.Core/BurnikelZiegler.cs: recursive division on top of the kernels.
// The leaves are the kernel Div (asm Knuth), the products go through Karatsuba.
#pragma once

#include <fullnumerics/FullIntCore.h>
#include <fullnumerics/Settings.h>

namespace fullnumerics {

struct BurnikelZiegler
{
    // Inside the recursion, blocks below this many words go to the kernel Div.
    // The engine uses Burnikel–Ziegler from 2·Threshold words of divisor and of quotient.
    // C# keeps 96 (each kernel call costs it more: Burnikel–Ziegler loses up to 128 words there);
    // here 40..48 are best (x64, Zen 3, a % b and a / b at 2N / N and 3N / N, of 96: 0.84-0.89
    // at 96 words, 0.78-0.83 at 128, 0.85-0.96 at 256-1024; mean 0.935).
    // AArch64 narrow-multiplier cores (Neoverse-N1): 32 (24-32 alike), of GMP's time a % b at
    // 64 words 1.19 -> 1.09, a / b at 256 1.17 -> 1.09.
    // x64 with the mulx kernel's additive pass (BMI2 + ADX; 0.64-0.84 of the old pass's time at
    // 16-256 words): 64 (Zen 3, 2N / N, 4 rounds, of 48: a % b 96 words 0.875, 192 0.93, 768
    // 0.95, the rest 0.97-1.02). Higher is better for a % b to 192 words but costs a / b at 512
    // 1.10-1.13 (the quotient's recursion leaves an unbalanced block of 130 / 259 to the kernel
    // with its remainder); fullint_tune proposed 96 with QuotientFrom 448, which is 1.63 at 384.
#if FULLINT_ARM64
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Narrow ? 32 : 48; }
    static constexpr SnapshotField<&SettingsSnapshot::Bz> Threshold{};
#elif FULLINT_X64
    static constexpr int DefaultThreshold(CpuKind k) noexcept { return k.Adx ? 64 : 48; }
    static constexpr SnapshotField<&SettingsSnapshot::Bz> Threshold{};
#else
    static constexpr int DefaultThreshold([[maybe_unused]] CpuKind k) noexcept { return 48; }
    static constexpr SnapshotField<&SettingsSnapshot::Bz> Threshold{};
#endif

    // The kernel Div contract: a and b without leading zero words, a.size() >= b.size();
    // q: a.size() - b.size() + 1 words, r: b.size() + 2 words (the value right-aligned).
    static void DivRem(CSpan a, CSpan b, Span q, Span r);
    // the same on a snapshot's settings (the operation's, taken once at its start)
    static void DivRem(CSpan a, CSpan b, Span q, Span r, const SettingsSnapshot& cfg);
    static void DivRem(CSpan a, CSpan b, Span q, Span r, int threshold);

    // The quotient alone (a / b without the remainder), about a fifth cheaper than DivRem
    // (an approximate quotient with a guard word): Q̃ ~ floor(A·β / B) within a known error E (Approx),
    // one guard word below the quotient; when that word is in [E, β - 1 - E], floor(A / B) =
    // Q̃ / β exactly, otherwise (a chance of about 2E / 2^64) the full division.
    // a and b without leading zero words, a.size() >= b.size(); q: a.size() - b.size() + 1 words.
    static void Quotient(CSpan a, CSpan b, Span q);
    static void Quotient(CSpan a, CSpan b, Span q, const SettingsSnapshot& cfg);

    // Quotient splits (the top half exact, the low half approximately) from this many quotient
    // words. Narrow ARM64 (Neoverse-N1) 64: 2N / N a / b at 160-384 words 0.976-0.99 of the time
    // with 32 (16 and 128 slower).
#if FULLINT_ARM64
    static constexpr int DefaultQuotientSplitFrom(CpuKind k) noexcept { return k.Narrow ? 64 : 32; }
    static constexpr SnapshotField<&SettingsSnapshot::BzSplit> QuotientSplitFrom{};
#else
    static constexpr int DefaultQuotientSplitFrom([[maybe_unused]] CpuKind k) noexcept { return 32; }
    static constexpr SnapshotField<&SettingsSnapshot::BzSplit> QuotientSplitFrom{};
#endif
    // The engine sends a / b here from QuotientFrom words of divisor with a quotient up to about
    // as long, from QuotientFrom / 2 with one up to twice as long, from QuotientFrom / 4 with a
    // longer one; shorter: the kernel's approximate quotient (FullIntCore::Quotient - it keeps up
    // longer, its passes cut short: x64, Zen 3, the kernel against this, 2N / N: 0.67 at 48
    // words, 0.73 at 160, 0.95 at 192, 1.02 at 256; 3N / N: 0.87 at 48, 0.95 at 96-128, 1.30
    // at 192; 5N / N: 0.90 at 48-64, 1.07 at 96).
    // Narrow ARM64 (Neoverse-N1) 160, against GMP, 224 / 160: 2N / N 184 words 1.155 / 1.11,
    // 216 1.245 / 1.13 (128: 1.03 / 1.03; from 128 there 1.09); 3N / N 112-128 1.02 / 0.84-0.96.
    // Wide ARM64 (Cortex-X1, with the lean pass) 368, 2N / N against GMP, two runs, of 224:
    // 224 1.035 -> 0.92, 256 1.06 -> 0.97, 272 1.06 -> 0.99, 304 1.10 -> 1.04, 352 1.10 -> 1.08-1.09;
    // from 384 Burnikel–Ziegler ahead (384 1.045, the kernel 1.12; 416 1.03 / 1.13).
#if FULLINT_ARM64
    static constexpr int DefaultQuotientFrom(CpuKind k) noexcept { return k.Narrow ? 160 : 368; }
    static constexpr SnapshotField<&SettingsSnapshot::BzQuotient> QuotientFrom{};
#else
    static constexpr int DefaultQuotientFrom([[maybe_unused]] CpuKind k) noexcept { return 224; }
    static constexpr SnapshotField<&SettingsSnapshot::BzQuotient> QuotientFrom{};
#endif
    static bool QuotientByKernel(size_t la, size_t lb) { return QuotientByKernel(la, lb, SettingsSnapshot::Current()); }
    static bool QuotientByKernel(size_t la, size_t lb, const SettingsSnapshot& cfg)
    {
        size_t qn = la - lb + 1, from = (size_t)cfg.BzQuotient;
        return qn <= lb + 2 ? lb < from : qn <= 2 * lb + 2 ? lb < from * 5 / 8 : lb < from * 5 / 16;
    }
    static void Quotient(CSpan a, CSpan b, Span q, int threshold);

private:
    static void DivRem(CSpan a, CSpan b, Span q, Span r, int threshold, const SettingsSnapshot& cfg);
    static void Quotient(CSpan a, CSpan b, Span q, int threshold, const SettingsSnapshot& cfg);
    static void Div2n1n(CSpan a, CSpan b, Span q, Span r, int threshold, const SettingsSnapshot& cfg, Span scratch);
    static void Div3n2n(CSpan a, CSpan b, Span q, Span r, int threshold, const SettingsSnapshot& cfg, Span scratch);
    static void Basecase(CSpan a, CSpan b, Span q, Span r, Span scratch);
    static int Approx(CSpan a, CSpan b, Span q, int threshold, const SettingsSnapshot& cfg);
    static void Exact(CSpan a, CSpan b, Span q, Span r, int threshold, const SettingsSnapshot& cfg);
    static void ExactQuotient(CSpan a, CSpan b, Span q, int threshold, const SettingsSnapshot& cfg);
    // the recursion's work words for a block of n: Div2n1n(n) takes 3n/2 + Div3n2n, which takes
    // 2n + 1 + Div2n1n(n/2); a leaf 2n + 3 (its quotient and remainder)
    // (an odd block splits into ceil/floor halves: <= 7n + O(log n) + a leaf of 2·threshold + 3;
    // the top part Div3n2n(k = h < n) 2n + 1 more)
    static size_t ScratchWords(size_t n, int threshold) { return 10 * n + 2 * (size_t)threshold + 128; }
};

}  // namespace fullnumerics
