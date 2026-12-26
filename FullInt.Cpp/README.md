# FullInt for C++

`fullnumerics::FullInt` is an arbitrary-precision integer for C++20: a value type with the usual
operators, on hand-written assembly kernels for x64, x86, ARM64 and ARMv7. MIT license.

```cpp
#include <fullnumerics/FullInt.h>
using fullnumerics::FullInt;

FullInt a = FullInt::Parse("123456789012345678901234567890");
FullInt p = fullnumerics::Pow(a, 100) * 42;
FullInt r;
FullInt q = fullnumerics::DivRem(p, a, r);           // truncates toward zero

std::cout << p << "\n" << p.ToString("X") << "\n";   // decimal, hexadecimal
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

Not for cryptography: the operations do not run in constant time.

## Speed against GMP

GMP 6.3, both libraries through their public API, a new result each time (memory included);
FullInt's time divided by GMP's, below 1 means FullInt is faster. Windows x64 (Ryzen 7 7730U, MSVC):

| Operation | 1 word | 4 | 16 | 64 | 256 | 1024 | 4096 | 16384 |
|---|---|---|---|---|---|---|---|---|
| `a * b` | 0.16 | 0.37 | 0.71 | 0.90 | 1.01 | 0.80 | 0.53 | 0.49 |
| `a / b` | 0.21 | 0.57 | 0.81 | 0.90 | 0.96 | 1.02 | 0.89 | 0.74 |
| `a + b` | 0.15 | 0.33 | 0.52 | 0.60 | 0.70 | 0.87 | 0.85 | 1.02 |
| `ToString` | 0.79 | 0.73 | 0.61 | 0.78 | 0.84 | 0.96 | 0.85 | 0.72 |
| `Parse` | 1.17 | 0.90 | 0.72 | 0.78 | 0.80 | 0.95 | 0.96 | 0.80 |

The large gains on 1-8 words come mostly from the inline storage (GMP allocates every new value);
from about 16 words on it is the kernels and the algorithms against GMP's.

The table is against vcpkg's GMP: built by MSVC, generic C. A stronger GMP narrows it:
- **a fat build** (MSYS2's, Zen 3 kernels at run time): FullInt at or ahead in every operation at
  every size measured (1-1024 words), division included (`a / b` 0.79-0.98× from 8 words, into an
  existing result 0.84-0.99× from 4); `Parse` of one word level (1.02-1.08×);
- **GMP built for the CPU** (Zen 3 assembly and thresholds, GCC on Linux): behind in division at
  256-1024 words (1.04-1.19×; ahead at 8-128), `a % b` into an existing result at 4 words
  (1.16-1.19×), shifts at 8-16 words (up to 1.1×), products at 64-256 words (up to 1.14×);
  ahead on 1-2 words, in bitwise operations and from 4096 words.

The scripts for both: `bench/gmp-fat-win.ps1` and `docker/test-linux-x64.ps1 -Bench -GmpNative`.
- **x86:** at or ahead of vcpkg's GMP almost everywhere.
- **ARMv7:** ahead in multiplication and most operations.
- **ARM64 (Neoverse-N1, Cortex-X1):** within a few percent of Ubuntu's GMP in most cells, short
  division up to 1.15×.

Every platform and operation, with the raw times:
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
