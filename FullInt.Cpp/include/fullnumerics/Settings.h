// The tuning settings as one immutable snapshot (C#: SettingsSnapshot.cs). An operation takes the
// current snapshot once at its start and runs on it to the end; a change (Tuning::Set, a profile,
// the tuner) publishes a modified copy at once, so a reader sees one snapshot whole, never half of
// a change - and the tuner can time its operations on its own snapshot while other threads compute
// on the published one (tuning in the background). A published snapshot is never changed or freed.
#pragma once

#include <fullnumerics/Cpu.h>

#include <atomic>

namespace fullnumerics {

// What the built-in defaults depend on: the core type (ARM64 narrow), NEON (ARMv7), AVX2 (the NTT
// kernels on x64 / x86). CpuKind{}: the conservative kind - wide cores, no NEON, no AVX2 - whose
// values are right on any CPU (slower at worst); the snapshot of the CPU replaces it at start-up.
struct CpuKind
{
    bool Narrow = false, Neon = false, Avx2 = false, Adx = false;   // Adx: x64 with BMI2 + ADX (the mulx division kernel)

    static CpuKind Detect() noexcept
    {
        CpuKind k;
#if FULLINT_ARM64
        k.Narrow = Cpu::ArmNarrow();
#endif
#if FULLINT_ARM32
        k.Neon = (Cpu::Detect() & Cpu::Neon) != 0;
#endif
#if FULLINT_X86_FAMILY
        k.Avx2 = (Cpu::Detect() & Cpu::Avx2) != 0;
#endif
#if FULLINT_X64
        k.Adx = (Cpu::Detect() & (Cpu::Bmi2 | Cpu::Adx)) == (Cpu::Bmi2 | Cpu::Adx);
#endif
        return k;
    }
};

struct SettingsSnapshot
{
    // named as the profile's settings (kara, toom3, ...; Tuning.cpp)
    int Kara, Toom3, Toom4, Toom6, Toom8, Ntt, NttBalanced, NttTftWorth, SqrNtt, SqrNttTft, SqrNttBalanced,
        NttWrap, NttTft, NttTftBlocks, Fft, Sqr, MulLo, SqrToom3, SqrToom4, SqrToom6, MulLoFull, MulHiFull;
    int Bz, BzQuotient, BzSplit;
    int Newton, NewtonLong, Cyclic, CyclicFull, HighHalvesBelow, WrapLow, Share, LongSplit, InverseBase,
        Split, Split3Below, Split3Above, SplitFrom;
    int ToStr, Parse, Prepared, Fraction;

    // the snapshot the library runs on
    static const SettingsSnapshot& Current() noexcept { return *current.load(std::memory_order_acquire); }

    // the built-in defaults of a kind of CPU (Tuning.cpp: from Karatsuba::DefaultThreshold(k), ...)
    static SettingsSnapshot Defaults(CpuKind k) noexcept;

    // publishes a copy of s as the current snapshot (the old one stays valid for its readers)
    static void Publish(const SettingsSnapshot& s);

    // publishes a copy of the current snapshot with change(copy) applied
    template <class F>
    static void Set(F change)
    {
        Lock();
        SettingsSnapshot next = Current();
        change(next);
        PublishLocked(next);
        Unlock();
    }

    // the conservative defaults (CpuKind{}), constant-initialized: in force before the start-up
    // publishes this CPU's, so an operation in any static initializer has valid settings
    static const SettingsSnapshot Fallback;

private:
    static inline constinit std::atomic<const SettingsSnapshot*> current{ &Fallback };
    static void Lock() noexcept;
    static void Unlock() noexcept;
    static void PublishLocked(const SettingsSnapshot& s);
};

// A setting under its old name (Karatsuba::Threshold, ...): reads the current snapshot's field,
// an assignment publishes a copy with it changed. For the tests, the tools and Tuning; the
// library's operations read the snapshot they took at their start.
template <int SettingsSnapshot::*Field>
struct SnapshotField
{
    operator int() const noexcept { return SettingsSnapshot::Current().*Field; }
    const SnapshotField& operator=(int v) const
    {
        SettingsSnapshot::Set([v](SettingsSnapshot& s) { s.*Field = v; });
        return *this;
    }
};

}  // namespace fullnumerics
