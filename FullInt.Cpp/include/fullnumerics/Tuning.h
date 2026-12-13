// The tunable settings of the library (the kernel versions, the thresholds between algorithms) by
// name, and the tuning profile: a text file with the values measured on one CPU (fullint_tune writes it).
//
// The built-in defaults (Karatsuba.h, BurnikelZiegler.h, NewtonDivision.h, FullInt.h) are chosen
// by architecture and core type; a profile replaces them only when asked:
//   - fullnumerics::Tuning::Load(path), or
//   - FULLINT_PROFILE=<path> in the environment, applied at start-up, or
//   - FULLINT_PROFILE=auto (or auto:<path>): at start-up, before main, the profile of this CPU is
//     loaded from DefaultProfilePath() (or <path>); when there is none, this CPU is tuned then and
//     there (about 20 s, once per machine) and the profile saved (EnsureProfile).
// The library never reads a file on its own.
//
// The profile format (C# FullIntTuning reads and writes the same file; each library takes its own
// section, a save keeps the others):
//
//   # comments
//   cpu = AMD Ryzen 7 7730U with Radeon Graphics
//
//   [cpp-x64]
//   kmul = auto
//   kara = 24
//   toom3 = 192
//
//   [net-x64]
//   kara = 64
//
// The cpu line must match this CPU (Tuning::CpuId()): a profile from another CPU is refused, as
// a whole. Unknown names in the own section (a newer library's) are skipped; a value out of range
// (or a kernel version this CPU cannot run) refuses the profile, as a whole, before anything is
// changed.
// Changing settings is not thread-safe: do it before the threads that compute start.
#pragma once

#include <functional>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace fullnumerics {

struct Tuning
{
    struct Setting
    {
        const char* Name;      // as in the profile and fullint_bench_api --set
        int* Value;
        int Min, Max;          // the accepted range
        const char* About;
        const char* const* Names = nullptr;   // a kernel version's names by value (KernelChoice); nullptr: a threshold
    };

    // every setting of this build, in the profile's order (the kernel versions first)
    static std::span<const Setting> Settings();

    // false: no such name, the value is out of range, or a kernel version this CPU cannot run
    // (nothing changed)
    static bool Set(std::string_view name, int value);
    // the same from text: a number, or a kernel version's name ("baseline", "adx" ...)
    static bool SetText(std::string_view name, std::string_view value, std::string* error = nullptr);
    // false: no such name
    static bool Get(std::string_view name, int& value);
    // a value as the profile writes it: the number, or the kernel version's name
    static std::string Format(const Setting& s, int value);

    // the CPU's model as the profile names it: the brand string on x86 / x64 and macOS,
    // "ARM <implementer>:<part>[,...]" from /proc/cpuinfo on Linux ARM; "unknown" otherwise
    static const std::string& CpuId();

    // the CPU's family by cpuid (x86 / x64): "zen1", "zen2", "zen3", "zen4", "zen5" (AMD), "intel"
    // (Intel), "" otherwise. A family with values of its own in the built-in table (Tuning.cpp)
    // gets them at start-up, over the architecture's defaults and under FULLINT_PROFILE.
    static const char* Family();

    // The core to pin a measurement to: the strongest the OS reports among the cores this thread
    // may run on (Windows: the efficiency class - P-cores; Linux / Android: cpu_capacity, or else
    // cpuinfo_max_freq - the big core, the P-core, the preferred core); among equals core 2, if
    // allowed, otherwise the last of them. -1 where there is no affinity (macOS) or no answer.
    static int StrongCore();

    // this build's section name: cpp-x64, cpp-x86, cpp-arm64, cpp-arm32 (cpp-generic otherwise)
    static const char* Section();

    // Applies the profile's own section. False (and error, if given): no file, another CPU, a
    // value out of range, a broken line; nothing is changed then.
    static bool Load(const std::string& path, std::string* error = nullptr);
    static bool LoadText(std::string_view text, std::string* error = nullptr);

    // The current values as a profile: the cpu line and this build's section.
    static std::string ToText();
    // Writes the current values into the file's own section; the other sections are kept when
    // the file is a profile of this CPU. False (and error): unwritable, or a profile of another CPU.
    static bool Save(const std::string& path, std::string* error = nullptr);

    // FULLINT_PROFILE at start-up: the path, and the error if it was refused ("" when applied
    // or not set)
    static const std::string& EnvironmentError();
    // FULLINT_PROFILE=auto[:path]: true when this start-up tuned the CPU and saved the profile
    static bool EnvironmentTuned();
    // Where FULLINT_PROFILE=auto keeps the profile: Windows %LOCALAPPDATA%\FullInt\fullint.profile,
    // macOS ~/Library/Caches/FullInt/fullint.profile, else $XDG_CACHE_HOME/fullint/fullint.profile
    // or ~/.cache/fullint/fullint.profile; "" when the environment names no such place. The C#
    // library uses the same file (each library its own section).
    static std::string DefaultProfilePath();

    struct TuneOptions
    {
        bool Quick = false;                              // fewer candidates and rounds: a first look, noisier
        bool LargeCheck = true;                          // the large sizes before / after at the end (see Tune)
        std::vector<std::string> Only;                   // the settings to tune (empty: all the tunable ones)
        std::function<void(const std::string&)> Log;    // the progress and the measurements, line by line
    };

    // Measures this CPU and sets the kernel versions and the thresholds to the best values found,
    // one after another in the order they depend on each other (the kernels first, Karatsuba before
    // Toom-3 ...); a kernel group stays auto unless another version wins; a setting keeps its value
    // unless another one is clearly faster (by more than 1.5% over its sizes). Runs on the calling
    // thread for about a minute (Quick: about 15 s); pin it to one core and keep the machine quiet.
    // Each setting is measured at sizes up to a few times its candidates; at the end (LargeCheck)
    // products, divisions, ToString and Parse of 16384 and 65536 words (Quick: 16384) are timed with
    // the old and the new values, interleaved, and where the new ones lose by more than 3% the
    // changed settings are put back one by one, last first, each kept back if that wins 1.5% there.
    // Then Save writes the profile. Returns false (and the reason) only when the results with the
    // new values differ from the old ones (then the old values are restored).
    static bool Tune(const TuneOptions& options, std::string* error = nullptr);

    // First-run tuning, synchronous. A profile of this CPU with this build's section at path is
    // loaded. Otherwise (no file, a profile of another CPU, or one without this section) Tune runs
    // on the calling thread - pinned to StrongCore at high priority meanwhile, the thread's affinity
    // and priority restored after - and the values are saved there (a profile of another CPU is
    // replaced, another library's section of this CPU kept). About a minute (Quick: about 15 s).
    // Call it before the threads that compute start: the tuner changes the settings as it measures.
    // tuned (if given): whether it tuned. False (and error): a broken profile or a refused value
    // (nothing changed, nothing tuned), the tuner failing (the old values restored), or the file
    // unwritable (the tuned values stay applied).
    static bool EnsureProfile(const std::string& path, const TuneOptions& options, bool* tuned = nullptr,
                              std::string* error = nullptr);
    // the same with the tuner's defaults (a default argument {} is refused by GCC / Clang here:
    // TuneOptions is not complete inside Tuning)
    static bool EnsureProfile(const std::string& path, bool* tuned = nullptr, std::string* error = nullptr);
};

}  // namespace fullnumerics
