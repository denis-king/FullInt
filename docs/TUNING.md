# Tuning to the CPU

Where one algorithm hands over to the next (schoolbook to Karatsuba, Burnikel–Ziegler to Newton,
the decimal kernel to divide and conquer) is a threshold in words. The best value depends on the
CPU: how fast it multiplies, how big its caches are, and in .NET what a call into the native
kernels costs. The built-in values were measured on a few machines (Zen 3 for x64 and x86,
Neoverse-N1 and Cortex-X1 for ARM) and are chosen by architecture and core type at start-up.

Which kernel version runs at each dispatch point (the products on mulx / adcx / adox or plain
mul / adc, the logic on AVX2 or not, the division's pass) is a setting too: `auto` keeps the rule
by cpuid, a profile may name another version.

A **profile** replaces them with values measured on the machine itself. The library never measures
or reads a file on its own: a profile is made by the tuner and applied only when asked.

## Making a profile

| | C++ | .NET |
|---|---|---|
| Tool | `fullint_tune` (`cmake --build <dir> --target fullint_tune`) | `FullInt.Benchmarks tune` |
| API | `fullnumerics::Tuning::Tune(options)` | `FullIntTuning.TryTune(options, out error)` |

```sh
fullint_tune --out fullint.profile                 # about 20 s; --quick: about 5 s, noisier
dotnet run -c Release --project FullInt.Benchmarks -- tune --out fullint.profile
```

On GitHub's runners: the workflow **Tune** (`.github/workflows/tune.yml`, by hand) runs both on
Windows x64 / x86 / ARM64, Linux x64 / ARM64 and macOS (Apple Silicon, Intel), uploads each profile
and puts them side by side in the run's summary. Shared virtual machines: their values show the
direction; the built-in defaults come from quiet machines.

Both write into one file, each its own section; a save keeps the other library's section. The tools
pin themselves to one core at high priority; keep the machine quiet meanwhile. The core by default
is the strongest one the OS reports among those the process may run on (`Tuning::StrongCore()`,
`FullIntTuning.StrongCore()`): Windows' efficiency class (a P-core on a hybrid Intel), Linux and
Android's `cpu_capacity` (the big core of big.LITTLE), else the highest `cpuinfo_max_freq`; among
equals core 2, if allowed, else the last of them. `--cpu K` picks another; macOS has no affinity
(the scheduler puts a busy thread on a performance core).
`--only kara,toom3` tunes those settings alone.

## Using it

- C++: `fullnumerics::Tuning::Load(path, &error)`, or `FULLINT_PROFILE=<path>` in the environment
  (applied at start-up; `Tuning::EnvironmentError()` says why it was refused, if it was).
- .NET: `FullIntTuning.TryLoad(path, out error)`, or `FULLINT_PROFILE` (applied before the first
  operation; `FullIntTuning.EnvironmentError`).

A profile of another CPU, a value out of range or a broken line refuses the profile as a whole;
nothing changes then. Every setting can also be read and set by name (`Tuning::Get / Set`,
`FullIntTuning.Find(name).Value`), within its range. Thresholds decide speed only: every value in
range gives the same results.

### Tuning on the first run

An application can tune itself where it runs, once, at start-up:

```cpp
bool tuned;
std::string error;
if (!fullnumerics::Tuning::EnsureProfile("fullint.profile", &tuned, &error))
    std::fprintf(stderr, "FullInt profile: %s\n", error.c_str());   // the defaults stay
```

```csharp
if (!FullIntTuning.TryEnsureProfile("fullint.profile", null, out bool tuned, out string? error))
    Console.Error.WriteLine("FullInt profile: " + error);
```

A profile of this CPU with this library's section of this version is loaded. Otherwise (no file,
a profile of another CPU, one without this section, or a section an older or newer version wrote -
the thresholds move with the algorithms) the tuner runs on the calling thread - pinned to the
strong core at high priority meanwhile, then put back - and saves the values there: about a minute
on the first run (`Quick`: about 15 s), nothing after. A profile of another CPU is replaced (a
machine changed under the same file); another library's section of this CPU is kept; a broken file
is refused and left as it is. It is synchronous: call it before the threads that compute start,
since the tuner changes the kernel versions as it measures. To tune while the application
computes, see [in the background](#tuning-in-the-background) below.

Without a line of code, by configuration: `FULLINT_PROFILE=auto` does the same when the library
starts, the profile in the user's cache.

| `FULLINT_PROFILE` | At start-up |
|---|---|
| `<path>` | loads that profile (as before) |
| `auto` | loads the profile of this CPU from the default path; none there: tunes and saves it |
| `auto:<path>` | the same with that path |
| `background` | loads the profile of this CPU from the default path; none there: the defaults stay while the tuner runs in the background, then the tuned values replace them and are saved |
| `background:<path>` | the same with that path |

The default path (`Tuning::DefaultProfilePath()` / `FullIntTuning.DefaultProfilePath()`, one file
for both libraries, each its own section):

| OS | Path |
|---|---|
| Windows | `%LOCALAPPDATA%\FullInt\fullint.profile` |
| macOS | `~/Library/Caches/FullInt/fullint.profile` |
| Linux | `$XDG_CACHE_HOME/fullint/fullint.profile`, else `~/.cache/fullint/fullint.profile` |
| iOS, Android (.NET) | the app's local data folder, `FullInt/fullint.profile` |

The folder is made if missing. The first start on a machine takes the tuner's time (Zen 3: C++
about 20 s, .NET about 30 s); later starts load the file. `EnvironmentTuned` says the start-up
tuned, `EnvironmentError` why it failed (the defaults stay then).

- **C++:** the tuner runs during static initialization, before `main` - no thread of the
  application computes yet. The library's own globals are constant-initialized (`constinit`), so a
  FullInt may be used before `main`, from any static initializer.
- **.NET:** the tuner runs in the assembly's initializer, at the first use of anything of FullInt;
  threads that touch the library meanwhile wait for it. Instead of the environment the app's
  project can set it, `<FullIntProfile>auto</FullIntProfile>` (the package writes it to the app's
  `runtimeconfig.json` as `FullInt.Profile`, where it can also be changed after deployment); the
  environment wins. .NET Framework has no runtimeconfig: the environment only.

A NuGet package or a vcpkg port cannot do this at install time: they install on the machine that
builds the application, not on the one it runs on.

### Tuning in the background

The settings are one immutable snapshot: an operation takes it once at its
start and runs on it to the end, a change publishes a new one at once. So the tuner can time its
operations on its own copy - the application's threads never see a value being tried - and when it
is done the tuned values replace the current ones in one step: an operation already running
finishes on the old settings, the next one starts on the new.

```cpp
std::future<bool> tuning = fullnumerics::Tuning::EnsureProfileInBackground("fullint.profile");   // returns at once
// ... the application computes on the defaults meanwhile ...
```

```csharp
Task<bool> tuning = FullIntTuning.EnsureProfileInBackground("fullint.profile");   // returns at once
```

`EnsureProfileInBackground(path[, options])` loads a profile of this CPU with this library's section
at once (the result: false, nothing tuned); otherwise `TuneInBackground(options, path)` tunes on its
own thread, applies and saves (the result: whether it did). `FULLINT_PROFILE=background` (or
`background:<path>`; .NET also `<FullIntProfile>background</FullIntProfile>`) does it at start-up;
`EnvironmentTuning()` / `EnvironmentTuning` is its future / task. Zen 3: four threads computing from
the first moment, the tuning done in the background after 17 s (C++) / 26 s (.NET), the next start
loading the profile at once.

- The thresholds only: the kernel versions switch the core's dispatch for every thread, so only the
  synchronous tuner tries them (they stayed `auto` on every machine measured).
- The tuner's thread is pinned to the strong core at normal priority: the application's work on that
  core makes the timings noisier than those of the synchronous tuner, on a quiet machine they agree.
- C++: at exit a running tuning stops at its next batch and is waited for (the library's statics
  are destroyed after it). The defaults are compile-time functions of the kind of CPU (ARM64 core
  type, NEON, AVX2): the conservative kind's snapshot is constant-initialized, so a FullInt in any
  static initializer has valid settings, and the start-up replaces it with this CPU's.
- The cost: none measured - an operation reads one pointer where it read the static thresholds
  (net8 x64, 1-1024 words: 0.98 of before; C++ x64: 0.999, the products checked in two code
  layouts, within the noise).

## The file

```
# FullInt tuning profile
cpu = AMD Ryzen 7 7730U with Radeon Graphics

[cpp-x64]
version = 1.0.0
kmul = auto
kdiv = recip
kara = 48
toom3 = 384
...

[net-x64]
kara = 64
...
```

- `cpu`: the CPU's model - the brand string on x86 / x64 (cpuid; .NET Framework: the same string
  from the registry) and on macOS (sysctl), `ARM <implementer>:<part>,...` from `/proc/cpuinfo` on
  Linux ARM (Neoverse-N1: `ARM 41:d0c`). It must match the machine's.
- Sections: `cpp-x64`, `cpp-x86`, `cpp-arm64`, `cpp-arm32`, `net-x64`, `net-x86`, `net-arm64`,
  `net-arm32`. Unknown names in a section are skipped (a newer library's).
- The kernel versions (`k...`) by name (a number loads too). A version the CPU cannot run refuses
  the profile, as `Set` / `Value` refuse it: with `FULLINT_CPU=baseline` only `auto` and
  `baseline` load. Where a library has no versions to choose (the .NET managed core, ARMv7, `kmul`
  on ARM64) the setting is accepted and changes nothing.
- Each value is checked against its own range only. Extreme combinations inside the ranges are
  legal and give right answers but can be very slow (`fft 8` with `kara 2`: a long division takes
  seconds); the tuner never picks them. Every setting takes effect from the next operation,
  `prepared` too (the cached powers get their reciprocal when an operation first wants it).

| Setting | Decides |
|---|---|
| `kmul` | the Mult, Sqr, MulLo kernels: `auto`, `baseline` (mul / adc), `adx` (mulx / adcx / adox; BMI2 + ADX). x64, x86 |
| `klogic` | And / Or / Xor, Shl / Shr, Compare: `auto`, `baseline`, `avx2` (x64), `sse2` (x86) |
| `kdiv` | the long divisions (a % b, a / b's quotient alone, two-word and one-word divisors): `auto`, `baseline` (the original kernels), `recip` (by the divisor's reciprocal), `adx` (x64: recip with the pass on mulx from 16 divisor words), `lean` (ARM64: the pass by the corrected quotient word; auto on the wide cores) |
| `ktodec` | ToString's kernel: `auto`, `baseline`, `recip` (10^19 by its reciprocal). x64, x86 |
| `kara`, `toom3`, `toom4`, `toom6` | the multiplication algorithm from this many words of the shorter operand |
| `toom8` | (C++) Toom-8 from this many words (ARM64: narrow cores 384, wide 768; elsewhere off) |
| `ntt`, `fft` | the number-theoretic transform / Schönhage–Strassen from this many words |
| `nttbalanced` | (C++) balanced products: the transform from `ntt` only when the product fills it to 5/6 (2^a, 3·2^a, the truncated one from `ntttftworth`), from this many words always (0: the rule of the others, from half of `ntt` when filled to 0.9) |
| `ntttftworth` | (C++, with `nttbalanced`) a balanced product below `nttbalanced`: the truncated transform's length counts from this many words |
| `sqrntt`, `sqrntttft`, `sqrnttbalanced` | (C++, with `nttbalanced`) squares' own rule: the NTT on a transform filled to 5/6 from `sqrntt` (0: as the products), the truncated transform counting from `sqrntttft` (0: never), always from `sqrnttbalanced` |
| `nttwrap` | (C++, ARM64) a balanced product just above a power of two m words (from this many): the cyclic product on m and the low part (0: off) |
| `ntttft`, `ntttftblocks` | (C++, ARM64) the truncated transform from this many digits of product (0: off); its blocks, 8 or 16 (not tuned) |
| `sqr` | a Karatsuba square level from this many words (below: the square kernel) |
| `sqrtoom3`, `sqrtoom4`, `sqrtoom6` | (C++) squares' own Toom-3 / Toom-4 / Toom-6 from this many words (0: the products'; not tuned) |
| `mullo` | the short (low half) product splits from this many words |
| `mullofull`, `mulhifull` | MultiplyLow / MultiplyHigh (C++ only) by the full product from this many words (0: never; not tuned) |
| `bz`, `bzquotient`, `bzsplit` | Burnikel–Ziegler: the leaf size; `a / b` by its quotient; the quotient's split |
| `newton`, `newtonlong`, `cyclic` | Newton division; the same for a long quotient; the products modulo β^m - 1 |
| `inversebase`, `split`, `splitfrom`, `split3below`, `split3above` | inside Newton (not tuned: kept at their defaults; `split3below`: three blocks below this many divisor words, C++ wide ARM64 3072; `split3above`: three blocks where the divisor is above a power of two by at most this percent of it, C++ ARM64 50; a power of two: two blocks) |
| `cyclicfull`, `highhalvesbelow`, `wraplow`, `longsplit`, `share` | (C++; `share` .NET too) inside Newton: the reciprocal's D·Ih cyclic from this many words; the high halves by MultiplyHigh below this many; a block's product on a cyclic length below n when the low part is at most this percent; a long quotient's blocks of n / `longsplit` words; from this many full blocks the shared factors' transforms made once (not tuned) |
| `tostring`, `prepared`, `fraction` | ToString: the kernel below; division by prepared powers; the fraction-method leaves |
| `parse` | Parse: the kernel below this many digits |
| `shortwords` | .NET only: ToString in C# up to this many words, no native call (0 on x64 / x86 / ARMv7; at most 128, it works on the stack) |

## How the tuner measures

First the kernel versions - every threshold is measured on them: each group with two or more
versions this CPU runs (`kmul`: products, squares and short products at 2-256 words; `klogic`:
And, Xor, a shift and Compare at 4-1024; `kdiv`: a % b, a / b and the division by a word at 2-64;
`ktodec`: ToString at 2-64), the versions as the candidates, scored and confirmed as below. A group
stays `auto` when auto's version wins (or no other wins by 1.5%).

Then each threshold, in the order they depend on each other (Karatsuba before Toom-3,
Burnikel–Ziegler before Newton, the divisions before ToString):

1. Candidates around the current value: ×1/4 to ×4 in steps of √2 (`--quick`: ×2).
2. The operation it decides (products, squares, `a % b` with 2n / n and 4n / n words, `a / b`,
   ToString, Parse), at sizes around the candidates. Every candidate at every size, interleaved in
   a different order each round, each a batch of at least 2 ms, the minimum over 5 rounds.
3. A candidate's score: the geometric mean over the sizes of its time / the best time at that size.
4. The best score must beat the current value's by 1.5%. Then the two are timed again, alone, with
   11 rounds, and the change stays only if it still wins by 1.5%. With nine candidates the best
   at each size is the luckiest of nine; on a flat stretch the luck decided (bzsplit moved on noise
   before this step).
5. After all settings: products, divisions and ToString / Parse up to 20000 words are compared with
   the results from before; a difference restores the old values and reports an error.

**.NET: the JIT.** A method is compiled for good (tier 1, laid out by Dynamic PGO) once, after 30
calls and a pause, by the paths it has run until then. Warmed up at the default thresholds only, the
other candidates' paths (a deeper Karatsuba recursion) ran cold, up to 3x slower at 16-64 words,
and the tuner moved `kara`, `bz` and `sqr` the wrong way. So before anything is timed, every task
runs at every candidate and size, twice, with pauses.

A batch is sized from a first measurement that doubles until it lasts 20 us: from one or two
calls a 16-word And (~10 ns, below the 100 ns tick of Windows' clock) read 0, and the batch came
out infinite.

## Results so far

The kernel versions, Zen 3 (2026-12-13, C++): `auto` kept in every group. `kmul` baseline 1.6-2.7x
the adx kernels' time; `klogic` baseline 1.27-1.44 from 64 words (even below); `kdiv` baseline
1.3-2.0, recip and adx within 1% (since the long division's new pass, the mulx one gains nothing on
Zen 3); `ktodec` baseline 1.03-1.13 at 2-8 words, even above.
ARM64 (C++, twice each): Neoverse-N1 keeps `kdiv` recip (lean 1.01-1.02 of its time, baseline
1.1-1.3); Cortex-X1 keeps lean (recip 1.02-1.14, more with the size; baseline 1.07-1.53) - the
cpuid rule's narrow / wide split, confirmed. `ktodec` is x86 / x64 only (on ARM the baseline
entry is the recip kernel itself).

Zen 3 (Ryzen 7 7730U), 2026-12-03. The built-in values were measured on this machine, so the tuner
kept most of them:
- **C++:** `parse` 912 → 456 digits, `newtonlong` 2048 → 724-1024, `bzsplit` 32 → 92 (both runs),
  `cyclic` 2048 → 724-1024 (at the margin). Against the built-in values in `fullint_bench_api`:
  Parse 0.95-0.98 of the time from 16 words, `a / b` 0.93 at 4096 words and 0.97 at 256.
- **.NET 8:** `bzquotient` 224 → 448, `cyclic` 2048 → 512, `parse` 912 → 324; in `cross` Parse at
  64-128 words 0.92-0.94, `a % b` at 256 words 0.82, the rest within that benchmark's noise (±5%).

## The built-in values from the profiles (2026-12-04)

Taken into the built-in defaults only what repeated: twice on a quiet machine (Zen 3; Neoverse-N1
in the cloud, one core) or across machines (GitHub's runners: Xeon 6975P, Xeon 8573C, EPYC 7763,
Neoverse-N2, Apple M1, Intel Mac). The machine running the tuner was not always idle, so a change of
1-2% seen on one machine stayed out.

| | Changed |
|---|---|
| C++ x64 | `parse` 912 → 456 (back to 912 on 2026-12-05: the FromDecString kernel on Horner's rule), `cyclic` 2048 → 724 |
| C++ x86 (AVX2) | `newtonlong` 1024 → 364 |
| C++ ARM64 narrow (N1) | `sqr` 96 → 24, `mullo` 96 → 36, `tostring` 24 → 12, `cyclic` 2048 → 724 |
| .NET x64 | `cyclic` 2048 → 1024 |
| .NET ARM64 | `mullo` 96 → 24; narrow cores also `kara` 32 → 16, `sqr` 96 → 36, `tostring` 32 → 11, `newtonlong` 2048 → 1024, `cyclic` 2048 → 724 |
| .NET managed core (its own set, new) | `kara` 32 (ARM64 wide 16), `sqr` 24, `mullo` 24, `bzquotient` 64, `newton` 5796, `fraction` 32, `tostring` 16 on ARM64 |

Checked on Neoverse-N1 (one core of the cloud machine): the old defaults given as a profile against
the new built-in ones, two interleaved runs each, the minimum; time new / old:
- **C++** (`fullint_bench_api`): ToString 0.93-0.96 at 32-1024 words; the rest 0.99-1.02 (noise).
- **.NET, native core** (`cross`): ToString 0.89-0.92 at 64-1024 words, products 0.95-0.96 at
  32-256, Parse 0.94-0.97 at 128-4096, a / b and a % b 0.96-0.98 from 256.
- **.NET, managed core** (`FULLINT_FORCE_MANAGED=1`): a / b 0.70 at 64-128 words and 0.73 at 4096,
  a % b 0.65 at 4096, ToString 0.87-0.94 at 64-1024; products unchanged.

**The wide ARM64 cores** (fullint_tune twice each on Cortex-X1 - the phone's cpu7 - and on
GitHub's Neoverse-N2 and Apple M1): C++ Newton from 5800 words (16384), a long quotient from 2900
(8192), the cyclic products from 1452 (4096), squares' Karatsuba from 48 (96); .NET Newton from
5800 (2048: the .NET tuner moved it up to 5796 on N2 while the C++ one moved 16384 down to 5800 on
all three). Checked on X1, the old values as a profile, `fullint_bench_api` (FullInt / GMP in the
same run, new / old): ToString 0.96-0.97 at 4096-16384 words, the rest within ±2%.

**A phone throttles in steps.** On X1 the same 65536-word division took GMP ~100 ms or ~330 ms,
depending on the state; the minimum over runs then compared a cool old run with a hot new one and
showed the new values 6x slower. Compared within one state (old / new interleaved, a minute of
cooling before each): 1.07 / 1.09 cool, 1.45 / 1.38 hot - no change. On a phone: interleave, cool
down, and look at the reference's (GMP's) time too.

**The tuner's window, and the large sizes.** Each setting is measured up to 4x its candidates; sizes
beyond that (65536-word divisions with Newton from 5800) were not. So at the end of a run (on by
default, `LargeCheck`) products, a % b, a / b, ToString and Parse of 16384 and 65536 words (`--quick`:
16384) are timed with the old values and the new, interleaved; where the new lose by more than 3%,
the changed settings are put back one by one, the last tuned first, each kept back if that wins 1.5%
on the cells that lost. The line `large sizes, new / old: ...` in the log shows the ratios.

**Later additions** (repeated three times, checked on N1): .NET ARM64 wide cores - ToString in C#
up to 8 words, Burnikel-Ziegler's quotient from 636, the NTT from 3584; the managed core -
Burnikel-Ziegler's leaves from 24 words, Toom-6 from 364 (N1, the managed core, new / old: a / b 0.62
at 128 words and 0.78 at 256, a % b 0.77 at 64, ToString 0.85-0.89 at 256-1024).

## CPU families

`Tuning::Family()` / `FullIntTuning.CpuFamily`: the family by cpuid - `zen1` .. `zen5` from AMD's
family and model numbers (the brand string misleads: a Ryzen 7 7730U is a Zen 3), `intel`, or empty
(ARM: the narrow / wide split above; .NET Framework: no cpuid). A built-in table can give a family
values of its own over the architecture's defaults (`familyValues` in Tuning.cpp, `_familyValues`
in FullIntTuning.cs; the native core only), applied at start-up before `FULLINT_PROFILE`. The table
is empty for now: the first candidate is Zen 4 - GitHub's EPYC 9V74 runners, one run each on two of
them: Newton from 1448 words, a long quotient from 724, Toom-6 from 364 - waiting for more runs.
A profile names the family too (`family = zen3`, for the reader; loading skips it), and the Tune
workflow's table shows it.
