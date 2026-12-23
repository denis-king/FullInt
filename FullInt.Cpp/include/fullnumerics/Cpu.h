// Which kernel versions this CPU can run (C#: CpuFeatures in FullIntCoreNative64.cs).
// Detected once at start-up by the Cpu.asm kernel (cpuid / xgetbv).
// FULLINT_CPU=baseline in the environment forces the baseline kernels (x86-64 as on a Core 2):
// tests run both, and a "how does an old CPU do" measurement on a new one.
#pragma once

// small hot helpers on the short-number paths (Prepare, Normalize, the Add / Sub wrappers):
// MSVC left them as calls inside the larger into-functions (a few ns each on 1-8 words)
#if defined(_MSC_VER)
#define FULLINT_FORCEINLINE __forceinline
#define FULLINT_NOINLINE __declspec(noinline)
#else
#define FULLINT_FORCEINLINE inline __attribute__((always_inline))
#define FULLINT_NOINLINE __attribute__((noinline))
#endif

#include <fullnumerics/kernels.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#if FULLINT_ARM32 && defined(__linux__)
#include <sys/auxv.h>
#endif

namespace fullnumerics {

struct Cpu
{
    // Recip is not a CPU feature: the division by reciprocal (DivRecip.asm, ToDecStringRecip.asm)
    // runs on any x86-64; set unless FULLINT_CPU=baseline (then the original kernels run)
    // Sse2: x86 only (x64 has it always; its kernels are the AVX2 ones)
    // Neon: ARMv7 only (optional there: HWCAP_NEON; AArch64 has it always)
    enum : int { Bmi2 = 1, Adx = 2, Avx2 = 4, Recip = 8, Sse2 = 16, Neon = 32 };

    static int Detect() noexcept
    {
#ifdef _MSC_VER
#pragma warning(suppress : 4996)   // getenv: read once at start-up
#endif
        const char* forced = std::getenv("FULLINT_CPU");
        if (forced != nullptr && std::strcmp(forced, "baseline") == 0) return 0;
#if FULLINT_X64
        return Fullint64CpuFeatures() | Recip;
#elif FULLINT_X86
        // x86: SSE2 (x86/Cpu.asm) and the reciprocal division - with SSE2 only (DivRecip.asm's shifted
        // copies use its 64-bit lane shifts; a CPU without it runs the baseline kernels)
        int features = Fullint64CpuFeatures();
        return (features & Sse2) != 0 ? features | Recip : features;
#elif FULLINT_ARM32 && defined(__linux__)
        return Recip | ((getauxval(AT_HWCAP) & (1ul << 12)) ? Neon : 0);   // HWCAP_NEON: arm32/NttNeon.s
#else
        return Recip;   // AArch64: the divisions by reciprocal (no 128 / 64 division instruction)
#endif
    }

    static inline const int Features = Detect();

    static bool Has(int features) noexcept { return (Features & features) == features; }

    // AArch64: whether the cores multiply narrowly, for the thresholds (Karatsuba.h). The scalar
    // multiplier of a narrow core takes several cycles a 64 x 64 -> 128 product - Neoverse-N1
    // (a Cortex-A76 relative): mul 3, umulh 4, 7 a word product (fullint_mul_probe) - so the
    // splitting algorithms pay off much earlier than on a wide one (Cortex-X1: about 2 cycles).
    // From MIDR (implementer and part) of every CPU in /proc/cpuinfo (Linux, Android): narrow
    // only when all of them are known narrow ones - a big.LITTLE phone takes its big cores'
    // class. Narrow: ARM's Cortex-A53 / A55 / A57 / A72 .. A77 and Neoverse-N1 (measured: N1;
    // the others by their multiplier generation); anything else, or no /proc/cpuinfo (macOS,
    // Windows): wide (measured: X1). FULLINT_ARM_CORE=narrow / wide overrides.
    static bool ArmNarrow() noexcept
    {
        static const bool narrow = DetectArmNarrow();
        return narrow;
    }

    static bool DetectArmNarrow() noexcept
    {
#ifdef _MSC_VER
#pragma warning(suppress : 4996)   // getenv: read once
#endif
        const char* forced = std::getenv("FULLINT_ARM_CORE");
        if (forced != nullptr) return std::strcmp(forced, "narrow") == 0;
#if FULLINT_ARM64
#pragma warning(suppress : 4996)
        std::FILE* f = std::fopen("/proc/cpuinfo", "r");
        if (f == nullptr) return false;
        char line[256];
        unsigned implementer = 0;
        int parts = 0, narrow = 0;
        while (std::fgets(line, sizeof line, f))
        {
            unsigned v;
            if (std::sscanf(line, "CPU implementer : %x", &v) == 1) implementer = v;
            else if (std::sscanf(line, "CPU part : %x", &v) == 1)
            {
                parts++;
                bool knownNarrow = implementer == 0x41 && (v == 0xd03 || v == 0xd04 || v == 0xd05 || v == 0xd07
                    || (v >= 0xd08 && v <= 0xd0e));   // A53, A35, A55, A57; A72, A73, A75, A76, N1, A77, A76AE
                if (knownNarrow) narrow++;
            }
        }
        std::fclose(f);
        return parts > 0 && narrow == parts;
#else
        return false;
#endif
    }

    // which kernel versions this CPU picks by itself (KernelChoice auto; the settings may differ)
    static const char* Describe() noexcept
    {
        bool adx = Has(Bmi2 | Adx), avx2 = Has(Avx2);
#if FULLINT_GENERIC_KERNELS && FULLINT_ARM64_ASM
        if (ArmNarrow())
            return Has(Recip) ? "all: AArch64 asm (Div, ToDecString: recip); thresholds: narrow multiplier"
                              : "all: AArch64 asm (baseline); thresholds: narrow multiplier";
        return Has(Recip) ? "all: AArch64 asm (Div, ToDecString: recip); thresholds: wide multiplier"
                          : "all: AArch64 asm (baseline); thresholds: wide multiplier";
#elif FULLINT_GENERIC_KERNELS && FULLINT_ARM32_ASM
        return Has(Neon) ? "all: ARMv7 asm (NTT: NEON)" : "all: ARMv7 asm (NTT: portable C++, no NEON)";
#elif FULLINT_GENERIC_KERNELS
        return "all: portable C++ (built without the ARM asm kernels)";
#endif
        if (!Has(Recip)) return "all: baseline";
        if (Has(Sse2)) return Has(Bmi2 | Adx) ? "Mult: adx; And/Or/Xor, Compare: sse2; Div, ToDecString: recip; other: baseline"   // x86
                                              : "And/Or/Xor, Compare: sse2; Div, ToDecString: recip; other: baseline";
        return adx && avx2 ? "Mult: adx; And/Or/Xor, Shl/Shr, Compare: avx2; Div, ToDecString: recip; other: baseline"
             : adx         ? "Mult: adx; Div, ToDecString: recip; other: baseline"
             : avx2        ? "And/Or/Xor, Shl/Shr, Compare: avx2; Div, ToDecString: recip; other: baseline"
                           : "Div, ToDecString: recip; other: baseline";
    }
};

// The kernel version at each dispatch point, as tuning settings (Tuning.cpp; C#: KernelChoice.cs):
// kmul (Mult, Sqr, MulLo), klogic (And / Or / Xor, Shl / Shr, Compare), kdiv (the long divisions,
// the quotient alone, two-word and one-word divisors), ktodec (ToString's kernel). Auto: the rule
// by cpuid as before. A version is used only where the CPU has it (the test below goes with each
// one): a value written directly into the setting cannot reach an illegal instruction; Tuning::Set
// and the profile refuse what the CPU cannot run.
struct KernelChoice
{
    enum : int { Auto = 0, Baseline = 1, Adx = 2, Avx2 = 3, Sse2 = 4, Recip = 5, Lean = 6 };
    static constexpr const char* Names[] = { "auto", "baseline", "adx", "avx2", "sse2", "recip", "lean", nullptr };

    static inline int Mul = Auto, Logic = Auto, Div = Auto, ToDec = Auto;

    static bool MulAdx() noexcept { return (Mul == Auto || Mul == Adx) && Cpu::Has(Cpu::Bmi2 | Cpu::Adx); }
    static bool LogicAvx2() noexcept { return (Logic == Auto || Logic == Avx2) && Cpu::Has(Cpu::Avx2); }
    static bool LogicSse2() noexcept { return (Logic == Auto || Logic == Sse2) && Cpu::Has(Cpu::Sse2); }
    static bool DivRecip() noexcept { return Div != Baseline && Cpu::Has(Cpu::Recip); }
    // x64: the multiply-subtract pass on mulx (recipadx) from 16 divisor words, the quotient alone always
    static bool DivAdx() noexcept { return (Div == Auto || Div == Adx) && Cpu::Has(Cpu::Bmi2 | Cpu::Adx); }
    // AArch64: the pass by the corrected quotient word (Div.s, lean): auto on the wide cores
    static inline const bool WideArm = !Cpu::ArmNarrow();
    static bool DivLean() noexcept { return Div == Lean || (Div == Auto && WideArm); }
    static bool ToDecRecip() noexcept { return ToDec != Baseline && Cpu::Has(Cpu::Recip); }

    // the versions this build and CPU can run in the group (auto aside), at most four; nothing
    // to choose with fewer than two
    static int Options(const int* group, int out[4]) noexcept
    {
        int n = 0;
        auto add = [&](int v) { out[n++] = v; };
        bool x86 = FULLINT_X64 || FULLINT_X86;
        if (group == &Mul)
        {
            if (x86) { add(Baseline); if (Cpu::Has(Cpu::Bmi2 | Cpu::Adx)) add(Adx); }
        }
        else if (group == &Logic)
        {
            if (x86) add(Baseline);
            if (FULLINT_X64 && Cpu::Has(Cpu::Avx2)) add(Avx2);
            if (FULLINT_X86 && Cpu::Has(Cpu::Sse2)) add(Sse2);
        }
        else if (group == &Div)
        {
            add(Baseline);
            if (Cpu::Has(Cpu::Recip))
            {
                add(Recip);
                if (FULLINT_X64 && Cpu::Has(Cpu::Bmi2 | Cpu::Adx)) add(Adx);
                if (FULLINT_ARM64 && FULLINT_ARM64_ASM) add(Lean);
            }
        }
        else if (group == &ToDec && x86)   // (ARM: the baseline entry is the recip kernel itself)
        {
            add(Baseline);
            if (Cpu::Has(Cpu::Recip)) add(Recip);
        }
        return n;
    }

    // what auto stands for here
    static int Resolved(const int* group) noexcept
    {
        if (*group != Auto) return *group;
        if (group == &Mul) return MulAdx() ? Adx : Baseline;
        if (group == &Logic) return LogicAvx2() ? Avx2 : LogicSse2() ? Sse2 : Baseline;
        if (group == &Div)
            return !DivRecip() ? Baseline : (FULLINT_X64 && DivAdx()) ? Adx : (FULLINT_ARM64 && FULLINT_ARM64_ASM && DivLean()) ? Lean : Recip;
        return ToDecRecip() ? Recip : Baseline;
    }
};

}  // namespace fullnumerics
