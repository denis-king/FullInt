// fullint_tune: measures the thresholds on this CPU (fullnumerics::Tuning::Tune) and writes the
// profile; the library takes it through Tuning::Load or FULLINT_PROFILE.
//
// usage: fullint_tune [--quick] [--only kara,toom3,...] [--cpu K] [--out file] [--no-save]
//   --quick:  fewer candidates and rounds (about 15 s, noisier)
//   --only:   these settings only (the others keep their values; fft: only when named)
//   --cpu K:  the core to pin to (default: Tuning::StrongCore - the big core, the P-core;
//             Linux / Windows)
//   --out:    the profile (default fullint.profile); its other sections (C#'s) are kept
// Keep the machine quiet meanwhile: the measurements are minimums over rounds, but a busy core
// still moves them.
#include <fullnumerics/Tuning.h>

#include <chrono>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>

#if defined(_WIN32)
#define NOMINMAX
#include <windows.h>
#elif defined(__linux__)
#include <sched.h>
#endif

using fullnumerics::Tuning;

int main(int argc, char** argv)
{
    Tuning::TuneOptions options;
    std::string out = "fullint.profile";
    bool save = true;
    int cpu = -1;
    for (int i = 1; i < argc; i++)
    {
        std::string a = argv[i];
        if (a == "--quick") options.Quick = true;
        else if (a == "--no-save") save = false;
        else if (a == "--out" && i + 1 < argc) out = argv[++i];
        else if (a == "--cpu" && i + 1 < argc) cpu = std::atoi(argv[++i]);
        else if (a == "--only" && i + 1 < argc)
        {
            std::string list = argv[++i];
            for (size_t p = 0; p <= list.size();)
            {
                size_t comma = list.find(',', p);
                if (comma == std::string::npos) comma = list.size();
                if (comma > p) options.Only.push_back(list.substr(p, comma - p));
                p = comma + 1;
            }
        }
        else
        {
            std::printf("usage: %s [--quick] [--only kara,toom3,...] [--cpu K] [--out file] [--no-save]\n", argv[0]);
            return 2;
        }
    }
    for (const auto& name : options.Only)
    {
        int v;
        if (!Tuning::Get(name, v))
        {
            std::printf("--only: unknown setting '%s'\n", name.c_str());
            return 2;
        }
    }

    if (cpu < 0) cpu = Tuning::StrongCore();
#if defined(_WIN32)
    SetPriorityClass(GetCurrentProcess(), HIGH_PRIORITY_CLASS);
    if (cpu >= 0) SetThreadAffinityMask(GetCurrentThread(), 1ull << cpu);
#elif defined(__linux__)
    cpu_set_t cpus;
    CPU_ZERO(&cpus);
    if (cpu >= 0) CPU_SET(cpu, &cpus);
    if (cpu >= 0) sched_setaffinity(0, sizeof cpus, &cpus);
#endif
    if (cpu >= 0) std::printf("pinned to core %d\n", cpu);

    options.Log = [](const std::string& line) {
        std::printf("%s\n", line.c_str());
        std::fflush(stdout);
    };
    auto t0 = std::chrono::steady_clock::now();
    std::string error;
    if (!Tuning::Tune(options, &error))
    {
        std::printf("FAILED: %s\n", error.c_str());
        return 1;
    }
    double seconds = std::chrono::duration<double>(std::chrono::steady_clock::now() - t0).count();
    std::printf("\n%.0f s\n%s", seconds, Tuning::ToText().c_str());
    if (save)
    {
        if (!Tuning::Save(out, &error))
        {
            std::printf("not saved: %s\n", error.c_str());
            return 1;
        }
        std::printf("saved: %s (use: FULLINT_PROFILE=%s, or Tuning::Load)\n", out.c_str(), out.c_str());
    }
    return 0;
}
