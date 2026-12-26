# FullInt for C++

`fullnumerics::FullInt` is an arbitrary-precision integer for C++20: a value type with the usual
operators, on hand-written assembly kernels for x64, x86, ARM64 and ARMv7. MIT license.

```cpp
#include <fullnumerics/FullInt.h>
#include <iostream>
using fullnumerics::FullInt;

FullInt a = FullInt::Parse("123456789012345678901234567890");
FullInt p = fullnumerics::Pow(a, 100) * 42;
FullInt r;
FullInt q = fullnumerics::DivRem(p, a, r);           // truncates toward zero

std::cout << p << "\n" << p.ToString("X") << "\n";   // decimal; hexadecimal in two's complement
if (q > a && r == 0) { /* <=> and == as for int */ }
```

```cmake
find_package(FullInt CONFIG REQUIRED)
target_link_libraries(app PRIVATE FullInt::FullInt)
```

## Why use it next to GMP

- **MIT license.** Link it statically into anything, closed source and mobile included. GMP is
  LGPL: a static link into a closed product has to let users relink it against another GMP.
- **Windows and MSVC are first-class.** It builds with MSVC and CMake, NASM included in the
  repository; there are ready-built archives and a vcpkg port. GMP's own build is autotools.
- **A value type.** Copy, move, operators, `<=>`, `std::hash`, `std::ostream`; no `mpz_init` /
  `mpz_clear`. Numbers up to 8 words live inside the object, without a heap allocation. For hot
  loops, `Add(r, a, b)`, `Multiply(r, a, b)` and the like write into an existing result, the way
  `mpz_add(r, a, b)` does.
- **The same engine in .NET.** The NuGet package [FullInt](https://www.nuget.org/packages/FullInt)
  runs the same kernels from C#.

Not for production cryptography: the operations do not run in constant time.

**Upgrading from 1.0.0-preview.2:** `ToString("X")` / `"x"` / `"B"` write two's complement (255 →
`"0FF"`, −255 → `"F01"`); `Parse` is decimal only - hexadecimal through `Parse(text, 16)` /
`TryParse(text, 16, r)` (base 2, 8, 10 or 16), which reads what `ToString(16)` writes (no `0x`);
`FullIntEngine` moved to `fullnumerics::detail` (not API); `JacobiSymbol` throws
`std::out_of_range`. Details: [CHANGELOG.md](../CHANGELOG.md).

## Beyond arithmetic

GMP's `mpz` functions under C++ names, in `<fullnumerics/FullInt.h>`:
- number theory: `GreatestCommonDivisor`, `LeastCommonMultiple`, `ExtendedGcd(a, b, x, y)`,
  `ModPow`, `ModInverse` / `TryModInverse`, `JacobiSymbol`, `KroneckerSymbol`, `IsProbablePrime`
  (Baillie–PSW), `NextProbablePrime`, `PrevProbablePrime`;
- roots: `IntegerSqrt` / `IntegerSqrtRem`, `IntegerRoot` / `IntegerRootRem`, `IsPerfectSquare`,
  `IsPerfectPower`;
- `Factorial`, `Binomial`, `Fibonacci`, `Lucas`, `Primorial`, `DivExact`, `RemoveFactor`,
  `IsDivisible`, `HammingDistance`;
- bits in two's complement: `TestBit`, `SetBit`, `ClearBit`, `FlipBit`, `PopCount`,
  `TrailingZeroCount`;
- rounding (`RoundingMode`, `<fullnumerics/RoundingMode.h>`): `Divide(a, b, mode)`,
  `DivRem(a, b, mode, r)` (floor / ceiling as `mpz_fdiv_*` / `mpz_cdiv_*`), `MultiplyByPow10`,
  `DivideByPow10`, `DivRemByPow10`, `DivideByPow2`, `GetDecimalDigitCount()`.

Against GMP on x64 ([docs/benchmarks/2026-12-26-preview3.md](../docs/benchmarks/2026-12-26-preview3.md)):
`IsPerfectPower` up to 256 words (0.3–0.8×), `ModPow` up to 64 words (0.8–1.0×), `IsProbablePrime`
on primes of 1–8 words and `NextProbablePrime` up to 16 words (0.7–0.95×) at or ahead; GCD, the extended GCD, the inverse,
Jacobi and the roots 1.2–1.6× its time at 16–256 words, `IsPerfectPower` at 16384 words 4–6×. On
ARM64 most new functions take 1.1–1.8× GMP's time (their speed work so far is x64's). The next
previews' work.

## Speed against GMP

GMP 6.3, both libraries through their public API, a new result each time (memory included);
FullInt's time divided by GMP's, below 1 means FullInt is faster. Windows x64 (Ryzen 7 7730U, MSVC,
`1.0.0-preview.3`; the machine was not idle):

| Operation | 1 word | 4 | 16 | 64 | 256 | 1024 | 4096 | 16384 |
|---|---|---|---|---|---|---|---|---|
| `a * b` | 0.15 | 0.37 | 0.70 | 0.83 | 0.91 | 0.74 | 0.48 | 0.43 |
| `a / b` | 0.21 | 0.47 | 0.56 | 0.57 | 0.66 | 0.90 | 0.76 | 0.60 |
| `a + b` | 0.15 | 0.31 | 0.53 | 0.63 | 0.78 | 0.85 | 0.89 | 0.99 |
| `ToString` | 0.80 | 0.67 | 0.60 | 0.69 | 0.67 | 0.76 | 0.69 | 0.60 |
| `Parse` | 0.44 | 0.39 | 0.39 | 0.48 | 0.61 | 0.74 | 0.79 | 0.64 |

The large gains on 1-8 words come mostly from the inline storage (GMP allocates every new value);
from about 16 words on it is the kernels and the algorithms against GMP's.

The table is against vcpkg's GMP: built by MSVC, generic C. A stronger GMP narrows it:
- **a fat build** (MSYS2's, Zen 3 kernels at run time; `1.0.0-preview.2`): FullInt at or ahead in
  every operation at every size but add / subtract into an existing result at 4096 words
  (1.02–1.06×);
- **GMP built for the CPU** (Zen 3 assembly and thresholds, GCC on Linux; `1.0.0-preview.2`): at or
  ahead in most cells up to 128 words and from 4096; behind in products at 256 words (1.08–1.09×),
  `a % b` at 256 (1.06×), division at 1024 (1.11–1.14×) and `a % b` into an existing result at 4
  words (1.11×).

The scripts for both, from the repository root: `FullInt.Cpp/bench/gmp-fat-win.ps1` and
`docker/test-linux-x64.ps1 -Bench -GmpNative`.

Other platforms:
- **Linux x64, Intel Xeon 6975P** (GitHub runner, Ubuntu's GMP, `1.0.0-preview.3`): behind in 23 of
  228 cells, up to 1.31× (mostly compare, AND and add into a result on 1–128 words, `a % b` at 4 words).
- **ARM64 (Neoverse-N1, against Ubuntu's GMP, `1.0.0-preview.3`):** at or ahead in most cells, ahead
  from 1024 words in products, division and `ToString`; behind in the into-a-result shifts from 8
  words (up to 1.2× at 16–32, 1.01–1.05× from 1024), AND into a result at 1–32 words (up to 1.18×) and
  subtraction into a result at 8–32 (up to 1.04×), products at 128–256 words (1.03–1.06×) and division
  at 4–256 (1.02–1.09×); 61 of 228 cells behind.
- **x86:** at or ahead of vcpkg's GMP almost everywhere (November, preview.1).
- **ARMv7:** ahead in multiplication and most operations (November, preview.1).

This version against the previous one and the new functions against GMP:
[docs/benchmarks/2026-12-26-preview3.md](../docs/benchmarks/2026-12-26-preview3.md); every platform
and operation, with the raw times:
[docs/benchmarks/2026-11-27-all-platforms.md](../docs/benchmarks/2026-11-27-all-platforms.md).

## Installing

| Way | |
|---|---|
| **vcpkg** | the port `fullint` from this repository's registry: a `vcpkg-configuration.json` and `"fullint"` in `vcpkg.json` |
| **Ready-built archives** | [GitHub Releases](https://github.com/denis-king/FullNumerics/releases): Windows x64 / x86 (MSVC), Linux x64 / ARM64 / ARMv7, macOS Apple Silicon; unpack, `CMAKE_PREFIX_PATH`, `find_package` |
| **FetchContent** | this repository at a release tag, `SOURCE_SUBDIR FullInt.Cpp` |
| **`add_subdirectory`**, **`cmake --install`** | from the sources |

The details of each, with the exact snippets: [docs/CPP_INSTALL.md](../docs/CPP_INSTALL.md).
Building from source needs C++20, CMake 3.21+, and NASM on x64 / x86 (bundled for Windows).

## Platforms

| Platform | Kernels | Compilers |
|---|---|---|
| Windows x64, x86 | NASM | MSVC |
| Linux x64 | NASM | GCC, Clang |
| Linux ARM64 | AArch64 assembly | GCC, Clang |
| Linux ARMv7 (armhf) | ARMv7 assembly, NEON where present | GCC, Clang |
| macOS, Apple Silicon | AArch64 assembly | Apple Clang |

On x64 the kernels for the CPU (BMI2 / ADX, AVX2) are chosen at start-up; `FULLINT_CPU=baseline`
forces the plain ones.

## Correctness

Every operation is checked against GMP on random and edge-case numbers, from 1 word to millions
of bits, with every kernel variant, on all the platforms above in CI.

## More

- The API and its rules (division, signs, bit operations): [docs/OPERATIONS.md](../docs/OPERATIONS.md)
- The algorithms and thresholds: [docs/ALGORITHMS.md](../docs/ALGORITHMS.md)
- How it got here, from byte arithmetic to the race with GMP: [docs/HISTORY.md](../docs/HISTORY.md)
- The project, with the .NET side: [README.md](../README.md)
