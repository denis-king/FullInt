# FullInt

[![CI](https://github.com/denis-king/FullNumerics/actions/workflows/ci.yml/badge.svg)](https://github.com/denis-king/FullNumerics/actions/workflows/ci.yml)

Fast arbitrary-precision integers for .NET and C++. In .NET, `FullInt` is an alternative to `System.Numerics.BigInteger` with the same API and a faster engine: 64-bit limbs, hand-written assembly kernels for x64, x86, ARM64 and ARMv7, and sub-quadratic algorithms. In C++, `fullnumerics::FullInt` runs on the same kernels.

> **Status: preview before 1.0.** The current preview is `1.0.0-preview.3` ([what changed](CHANGELOG.md), [speed against preview.2 and GMP](docs/benchmarks/2026-12-26-preview3.md)): the [NuGet package](https://www.nuget.org/packages/FullInt) and the C++ library ([release archives](https://github.com/denis-king/FullNumerics/releases), a vcpkg registry). The API is settled for 1.0: this preview made the breaking changes planned before 1.0 (see the CHANGELOG's "Breaking changes"). It is tested against `BigInteger` and, in C++, against GMP. For C++ start at [FullInt.Cpp](FullInt.Cpp/README.md).

## Why not BigInteger

`BigInteger` is fine for small numbers and slow for big ones:
- it uses 32-bit words and plain C#;
- its multiplication and decimal conversion slow down much faster than the numbers grow: at 4096 words on .NET 10, a product takes 6.1 ms against FullInt's 0.32 ms, and `ToString` 63 ms against 1.7 ms.

.NET 10 made its division much faster than .NET 8's, but FullInt is still 8–27× faster on large numbers (1024–16384 words).

FullInt keeps the API and replaces the engine:

| | `FullInt` |
|---|---|
| Word | 64 bits; assembly kernels per CPU (BMI2 / ADX and AVX2 on x64, NEON on ARM64 and ARMv7), chosen at start-up |
| Multiplication | schoolbook, Karatsuba, Toom-3 / 4 / 6, NTT |
| Division | schoolbook, Burnikel–Ziegler, Newton |
| Decimal text | divide and conquer, both ways |
| Loops without allocation | `FullInt.Add(result, a, b)` and its siblings |

How many times faster than `BigInteger` on .NET 10 (Windows x64, Ryzen 7 7730U, measured on `1.0.0-preview.2`, preview.3 runs at the same speed with `Parse` 1.1-1.2x faster on 1-256 words; a word is 64 bits; above 1 means FullInt is faster):

| Operation | 1 word | 4 | 16 | 64 | 256 | 1024 | 4096 | 16384 |
|---|---|---|---|---|---|---|---|---|
| `a * b` | 1.8 | 2.9 | 4.6 | 5.0 | 5.1 | 9.6 | 19 | 37 |
| `c / b` | 2.0 | 1.9 | 6.3 | 10 | 7.0 | 7.7 | 14 | 27 |
| `ToString()` | 2.0 | 1.0 | 1.5 | 3.2 | 8.3 | 17 | 37 | 99 |
| `Parse` | 1.9 | 2.6 | 3.2 | 3.5 | 4.7 | 5.6 | 7.3 | 11 |
| `a + b` | 1.4 | 1.5 | 2.1 | 3.3 | 3.6 | 3.2 | 4.1 | 2.7 |

FullInt is faster in every measured cell but `ToString` of 2–4 words, which is level with `BigInteger` (0.9–1.1 between runs). The gain grows with the size, because the algorithms differ in complexity. Against .NET 8's `BigInteger` the division gains are far larger (219× at 4096 words), because .NET 10 sped its division up. On ARM64 (Neoverse-N1, .NET 10) the gains are smaller: multiplication 1.2–25×, division 1.1–15×, `ToString` up to 53×; a few operations on 2–4 words are on par (0.96–1.0). On 32-bit ARM (ARMv7) multiplication is 3–20× and division 3–11× faster than `BigInteger` from 8 words, but operations on 1–8 words that allocate their result are slower (0.34–0.8), because the runtime allocates 64-bit arrays slowly there. The full tables for preview.2 against preview.1: [docs/benchmarks/2026-12-18-preview2.md](docs/benchmarks/2026-12-18-preview2.md); the first preview's, with .NET 8 and the raw times: [docs/benchmarks/2026-11-26-net-vs-biginteger.md](docs/benchmarks/2026-11-26-net-vs-biginteger.md) (.NET 8 and .NET 10) and [docs/benchmarks/2026-11-27-all-platforms.md](docs/benchmarks/2026-11-27-all-platforms.md) (every platform, C++ and .NET).

For values that fit in 64 or 128 bits, `long` and `Int128` beat both.

The C++ library on the same kernels is compared with GMP 6.3, and the result depends on how GMP was built (`1.0.0-preview.2`, 1–16384 words, December 2026):
- **a generic build** (vcpkg's, compiled by MSVC; Ubuntu's `libgmp`): at or ahead of it in all but a few cells (Windows x64: 15 of 228, Linux x64: 9; AMD Zen 3), none by more than 8% (add / subtract into an existing result, `a % b` into one at 4 words);
- **a fat build** (MSYS2's: Zen 3 kernels picked at run time): at or ahead in every operation at every size but add / subtract into an existing result at 4096 words (1.02–1.06×);
- **GMP built for this CPU** (its Zen 3 assembly and thresholds, GCC): at or ahead in most cells up to 128 words and from 4096; behind in products at 256 words (1.08–1.09×), `a % b` at 256 (1.06×), division at 1024 (1.11–1.14×) and `a % b` into a result at 4 words (1.11×).

`1.0.0-preview.3` keeps these results (checked on four machines against preview.2: no row below 0.92, the lowest cells following the build's layout, `Parse` up to 1.4× faster: [docs/benchmarks/2026-12-26-preview3.md](docs/benchmarks/2026-12-26-preview3.md)); on an Intel Xeon 6975P runner (Ubuntu's `libgmp`) it is behind in 23 of 228 cells, up to 1.31× (mostly compare, AND and add into a result on 1–128 words, `a % b` at 4 words). It adds number theory: against GMP on x64, `IsPerfectPower` (up to 256 words), `NextProbablePrime` (up to 16 words), `ModPow` (up to 64 words) and `IsProbablePrime` on short numbers take 0.3–1.0× its time; GCD, the extended GCD, Jacobi and the integer roots 1.2–1.6× at 16–256 words (the next previews' work).

On ARM64 (Neoverse-N1, against Ubuntu's GMP) it is at or ahead in most cells, ahead from 1024 words in products, division and `ToString`; behind in the into-a-result shifts from 8 words (up to 1.2× at 16–32, 1.01–1.05× from 1024), AND into a result at 1–32 words (up to 1.18×) and subtraction into a result at 8–32 (up to 1.04×), products at 128–256 words (1.03–1.06×) and division at 4–256 (1.02–1.09×); 61 of 228 cells behind (preview.3). On ARMv7 it was ahead in most operations in November. Every table, preview.2 against preview.3 and the new functions against GMP: [docs/benchmarks/2026-12-26-preview3.md](docs/benchmarks/2026-12-26-preview3.md); preview.1 against preview.2: [docs/benchmarks/2026-12-18-preview2.md](docs/benchmarks/2026-12-18-preview2.md); the November tables (every platform): [docs/benchmarks/2026-11-27-all-platforms.md](docs/benchmarks/2026-11-27-all-platforms.md); the way there: [docs/HISTORY.md](docs/HISTORY.md).

## Quick start

```csharp
using FullNumerics;

FullInt a = FullInt.Parse("123456789012345678901234567890");
FullInt b = 42;                                     // from any integer type

var p = FullInt.Pow(a, 100) * b;
var q = p / a;                                      // truncates toward zero, like BigInteger
var x = a ^ b;                                      // XOR, as for int and BigInteger

Console.WriteLine(p);                               // decimal
Console.WriteLine(p.ToString("X"));                 // hexadecimal
byte[] bytes = p.ToByteArray();                     // the BigInteger format
var big = (System.Numerics.BigInteger)p;            // and back: (FullInt)big
```

```cpp
#include <fullnumerics/FullInt.h>
using fullnumerics::FullInt;

FullInt p = fullnumerics::Pow(FullInt::Parse("123456789012345678901234567890"), 100);
std::cout << p.ToString() << "\n";
```

The whole API, with the rules for division, signs and bit operations, is in [docs/OPERATIONS.md](docs/OPERATIONS.md). It covers:
- operators;
- `Parse` / `ToString` with formats;
- bytes and words in either order;
- conversions to and from every number type;
- System.Text.Json;
- generic math (`IBinaryInteger<FullInt>`, .NET 7+).

## Installing

**.NET.** One NuGet package, `FullInt`, with two builds:
- `net8.0`, for .NET 8 and later;
- `netstandard2.0`, for .NET Framework 4.6.1+, Mono and Unity.

The native libraries come inside the package (win-x64, win-x86, linux-x64, linux-arm64, linux-arm). The previews are pre-release versions on nuget.org:

```powershell
dotnet add package FullInt --prerelease
```

Every CI run packs the package from all five native libraries and installs it on every platform; the package of a run is its artifact `nuget-package`. Locally: `powershell -File pack/pack-nuget.ps1` (out/nuget; Docker for the Linux libraries).

**C++.** CMake; five ways, described in [docs/CPP_INSTALL.md](docs/CPP_INSTALL.md):
- vcpkg: the port `fullint` from this repository's vcpkg registry;
- a ready-built archive from a [GitHub Release](https://github.com/denis-king/FullNumerics/releases) (Windows x64 / x86, Linux x64 / ARM64 / ARMv7, macOS Apple Silicon) and `find_package(FullInt)`;
- `cmake --install` and then `find_package(FullInt)`;
- `add_subdirectory`;
- `FetchContent` from this repository at a release tag (`v1.0.0-preview.3`).

In every case the project links `FullInt::FullInt`.

## Platforms

| | Kernels | .NET | C++ |
|---|---|---|---|
| Windows x64 | x86-64 assembly | ✅ | ✅ MSVC |
| Windows x86 | x86 assembly | ✅ | ✅ MSVC |
| Linux x64 | x86-64 assembly | ✅ | ✅ GCC, Clang |
| Linux ARM64 | AArch64 assembly | ✅ | ✅ GCC, Clang |
| Linux ARMv7 (32-bit, armhf) | ARMv7 assembly | ✅ | ✅ GCC |
| macOS | .NET: managed C#; C++: AArch64 assembly on Apple Silicon | ✅ same results, slower (CI on Apple Silicon and Intel) | ✅ Apple Clang, Apple Silicon (CI) |
| iOS | managed C# (.NET only) | ✅ same results, slower (CI: the package in an app on the iOS simulator) | — |
| Windows ARM64, Android, others | managed C# (.NET only) | ✅ same results, slower | — |

If the native library cannot be loaded, the .NET library switches to its managed core without a word. `FULLINT_FORCE_MANAGED=1` forces it.

The .NET library works in applications published as NativeAOT and with trimming (no warnings; CI publishes a test application with the package as NativeAOT on Windows x64 and Linux x64). NativeAOT starts in about 2 ms; a long-running process is faster on the JIT for short operations (or with `ReadyToRun`). The details, including the ABIs and the ARM ports, are in [docs/PLATFORMS.md](docs/PLATFORMS.md).

## Correctness

Every operation is checked differentially, on random and edge-case numbers from 1 word to millions of bits:
- **.NET:** against `BigInteger`, on the native and the managed core, on .NET 8 and .NET Framework 4.8, x64 and x86;
- **C++:** against GMP, with every kernel variant: the CPU's own and `FULLINT_CPU=baseline`.

The suites run on Windows x64 and x86, Linux x64, Linux ARM64 and Linux ARMv7 on our machines; CI (GitHub Actions, on every push) runs the suites on Windows x64, x86 and ARM64, Linux x64, ARM64 and ARMv7, and macOS (Apple Silicon and Intel); the NuGet package itself is packed from the five native libraries and installed and checked on every one of them, and in an iOS app on the iOS simulator. The runs: https://github.com/denis-king/FullNumerics/actions

## Building from source

Requirements on Windows:
- .NET SDK 8 or later;
- Visual Studio 2022+ (or the Build Tools) with the **Desktop development with C++** workload, for `link.exe`;
- NASM, which is bundled in `Tools/nasm`.

```powershell
dotnet build FullInt.sln -c Release                 # builds the native library of this machine too
dotnet test  FullInt.Tests -c Release               # net8.0 and net48
powershell -File docker/test-linux-x64.ps1          # Linux x64 in Docker: C++ against GMP and .NET
```

How the native build works:
- `FullInt.AsmForNet` assembles the kernels for the build machine. On Windows x64 it builds the x86 library as well.
- The result is copied next to every project that references `FullInt.Core`.

| Option | Effect |
|---|---|
| `FULLINT_LINK=<path>`, `FULLINT_NASM=<path>` (environment) | The linker and assembler to use |
| `-p:FullIntNativeRid=<rid>` | Build the native library for another RID |
| `-p:FullIntSkipNative=true` | No native build; the managed core is used |

The C++ library and its tests against GMP: [docs/CPP_INSTALL.md](docs/CPP_INSTALL.md) and `FullInt.Cpp/CMakePresets.json` (`x64-bench`, `x86-bench`). The stronger references for the benchmark: `FullInt.Cpp/bench/gmp-fat-win.ps1` (Windows x64 against MSYS2's fat GMP) and `docker/test-linux-x64.ps1 -NoCSharp -NoCpp -Bench -GmpNative` (Linux x64 against GMP built for the machine's CPU).

## Repository

```
FullInt.Core/        the .NET library (assembly and package FullInt, namespace FullNumerics)
FullInt.Asm/         assembly kernels: Sources/x64, Sources/x86 (NASM), Sources/arm64, Sources/arm32 (GNU as); build scripts
FullInt.AsmForNet/   MSBuild glue: builds the native library and copies it next to the outputs
FullInt.Cpp/         the C++ library (CMake), its tests and benchmarks against GMP
FullInt.Tests/       MSTest: differential tests against BigInteger
FullInt.Benchmarks/  benchmarks: against BigInteger (cross), asm A/B (ab.ps1), BenchmarkDotNet suites
pack/                the NuGet package: build script, .targets, package README, consumer test
docker/              Linux x64 / ARM64 / ARMv7 test images
docs/                documentation
```

## Documentation

| Document | Contents |
|---|---|
| [OPERATIONS.md](docs/OPERATIONS.md) | The public API and its semantics |
| [CPP_INSTALL.md](docs/CPP_INSTALL.md) | Using the C++ library |
| [USE_CASES.md](docs/USE_CASES.md) | Where big integers are used and where FullInt fits (not for production cryptography) |
| [ARCHITECTURE.md](docs/ARCHITECTURE.md) | Layers, data representation, native interop, build pipeline |
| [ALGORITHMS.md](docs/ALGORITHMS.md) | Algorithms, complexity, thresholds |
| [TUNING.md](docs/TUNING.md) | Tuning the thresholds to the CPU: the tuner, the profile |
| [PLATFORMS.md](docs/PLATFORMS.md) | ABIs, toolchains, ARM64, ARMv7, NuGet packaging |
| [HISTORY.md](docs/HISTORY.md) | From byte arithmetic to the race with GMP |
| [benchmarks/](docs/benchmarks/) | Measurements |

## Roadmap

- **Done:** `1.0.0-preview.1` on NuGet, the C++ release archives, a vcpkg registry in this repository; `1.0.0-preview.2`: per-CPU tuning of the thresholds and kernel versions (in the background too), and the speed work of December (division, `Parse`, `ToString`, products; [docs/benchmarks/2026-12-18-preview2.md](docs/benchmarks/2026-12-18-preview2.md)).
- **`1.0.0-preview.3`:** the API settled for 1.0 - number theory (`GreatestCommonDivisor`, `ExtendedGcd`, `ModInverse`, `ModPow` with an assembly Montgomery kernel, integer roots, Baillie-PSW primality, Jacobi, the half gcd), GMP's other integer functions, the bit operations, the decimal-scaling primitives for FullDecimal, the fixes of the December audit; NativeAOT checked in CI; the repository renamed FullNumerics ([docs/benchmarks/2026-12-26-preview3.md](docs/benchmarks/2026-12-26-preview3.md)).
- **Next previews:**
  - the new functions at GMP's speed: GCD, the extended GCD, Jacobi and the roots at 16-256 words, the remainder by a word on long numbers, `IsPerfectPower` on long numbers, `ModPow` at 32-64 words, `Factorial`; and on ARM64;
  - opt-in multithreading of long numbers - the NTT product, `ToString` / `Parse`, product trees, the prime search (an experiment: it pays from about 4096 words; the race against GMP stays single-threaded);
  - primitives for a big float (designed first, with FullFloat);
  - kernels in several loop shapes per hot path, the tuner choosing among them on each CPU (what GMP built for one CPU still has over us);
  - closing the ARM64 gaps to GMP;
  - .NET native kernels on macOS (Apple Silicon) and Windows ARM64.
- **1.0:** the stable release; the port in vcpkg's own catalog after that.
- **FullDecimal** (in this repository): its first preview right after FullInt's `1.0.0-preview.3`.
- **Later:** FullFloat, the big float on those primitives.

## License

[MIT](LICENSE), Copyright (c) 2026 Denys Omelianenko. Free to use, change and distribute, in open and closed products alike; keep the copyright notice and the license text with the code.

The bundled tools keep their own licenses:
- `Tools/nasm`: NASM, BSD 2-clause;
- `Tools/llvm`: `llvm-mc`, Apache-2.0 with the LLVM exception (`Tools/llvm/LICENSE.TXT`).

They are used only to build the library and are not part of the package. GMP is used only by the C++ tests and benchmarks, as the reference; it is not linked into the library.
