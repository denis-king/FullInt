# FullInt

Fast arbitrary-precision integers for .NET: the API of `System.Numerics.BigInteger`, the integer functions of GMP (its own implementation, no GMP inside), and an engine of hand-written assembly kernels.

**Status: preview before 1.0.** The API is settled: this preview made the breaking changes planned before 1.0 (see the release notes). Tested against `BigInteger`; the C++ version, on the same algorithms, against GMP.

## Why FullInt

- **`BigInteger`'s API.** The same operators, `Parse` / `ToString` with every `NumberStyles` and format, bytes, conversions and generic math: code written for `BigInteger` moves over by changing the type.
- **GMP's functions.** What GMP's `mpz` layer has and `BigInteger` does not: number theory (`ModInverse`, `ExtendedGcd`, integer roots, Baillie–PSW primality, `JacobiSymbol`, factorials and binomials), exact division, Fibonacci and Lucas numbers, primorials, the bit operations, divisions with floor and ceiling rounding.
- **The engine.**
  - 64-bit limbs; hand-written assembly kernels for x64 (BMI2 / ADX and AVX2 versions chosen at start-up), x86, ARM64 and ARMv7 (NEON).
  - Multiplication by Karatsuba, Toom-Cook and NTT; division by Newton and Burnikel–Ziegler; decimal conversion by divide and conquer, both ways.
  - Thresholds and kernel versions can be tuned to the machine (opt-in): by hand, on the first run, or in the background (`FULLINT_PROFILE=auto` / `background`; https://github.com/denis-king/FullNumerics/blob/master/docs/TUNING.md).
  - An in-place API: `FullInt.Add(result, a, b)` and its siblings do not allocate in loops.
- **The C++ version** runs on the same kernels and is compared with GMP 6.3: at or ahead in almost every cell on AMD Zen 3, behind in 23 of 228 cells (up to 1.3×) on an Intel Xeon runner; the new number-theory functions take 0.3× to 1.6× GMP's time on AMD x64 at most sizes (up to 1.8× on the Intel Xeon runner; `IsPerfectPower` at 16384 words 4–6×). Details: https://github.com/denis-king/FullNumerics/blob/master/FullInt.Cpp/README.md

How many times faster than `BigInteger` on .NET 10 (Windows x64, Ryzen 7 7730U, measured on preview.2, <https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-18-preview2.md>; preview.3 against preview.2 on the same machine: level, `Parse` 1.1–1.2× faster on 1–256 words; a word is 64 bits):

| Operation | 1 word | 4 | 16 | 64 | 256 | 1024 | 4096 | 16384 |
|---|---|---|---|---|---|---|---|---|
| `a * b` | 1.8 | 2.9 | 4.6 | 5.0 | 5.1 | 9.6 | 19 | 37 |
| `c / b` | 2.0 | 1.9 | 6.3 | 10 | 7.0 | 7.7 | 14 | 27 |
| `ToString()` | 2.0 | 1.0 | 1.5 | 3.2 | 8.3 | 17 | 37 | 99 |
| `Parse` | 1.9 | 2.6 | 3.2 | 3.5 | 4.7 | 5.6 | 7.3 | 11 |
| `a + b` | 1.4 | 1.5 | 2.1 | 3.3 | 3.6 | 3.2 | 4.1 | 2.7 |

FullInt is faster in every measured cell but `ToString` of 2–4 words (level), and the gain grows with the size; `ModPow` with an odd modulus is 9–20× faster than .NET 8's `BigInteger` at 2–8 words; `GreatestCommonDivisor` takes 1.1–1.2× its time on 4–64 words and is faster from 512. On ARM64 the gains are smaller; on 32-bit ARM operations on 1–8 words are slower (the runtime allocates 64-bit arrays slowly there). For values that fit in 64 or 128 bits, `long` and `Int128` beat both. The tables: https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md (this version: against preview.2, the new functions against GMP), https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-11-27-all-platforms.md (ARM64 and ARMv7).

Typical uses:
- cryptography experiments and number theory;
- exact computation;
- big factorials and constants.

Not for production cryptography: the operations do not run in constant time.

```csharp
using FullNumerics;

FullInt a = FullInt.Parse("123456789012345678901234567890");
FullInt b = 42;                              // from any integer type

var p = FullInt.Pow(a, 100) * b;
var (q, r) = FullInt.DivRem(p, a);           // quotient and remainder (truncated)
Console.WriteLine(p.ToString("X"));          // BigInteger's formats: D, X, B, N, E, ...

FullInt m = FullInt.NextProbablePrime(FullInt.Pow(2, 255));   // Baillie–PSW
FullInt inv = FullInt.ModInverse(b, m);                        // b * inv = 1 (mod m)
var (g, x, y) = FullInt.ExtendedGcd(a, b);                     // a*x + b*y = g
FullInt s = FullInt.IntegerSqrt(p);                            // floor of the square root
```

Coming from `BigInteger`: `FullInt` is a class, not a struct - `default(FullInt)` and new array elements are `null`; a `null` argument throws `ArgumentNullException` everywhere except in the comparisons (`==`, `Equals`, `CompareTo`), which take it as before; the rest of the differences: https://github.com/denis-king/FullNumerics/blob/master/docs/OPERATIONS.md#coming-from-biginteger

## What is in it

- **Operators.** `+ - * / % & | ^ ~ << >>` and the comparisons. `/` truncates toward zero and `^` is XOR, as for `int` and `BigInteger`. The power is `FullInt.Pow`.
- **Text.** `Parse` / `TryParse` with `NumberStyles` (decimal, `AllowHexSpecifier`, `AllowBinarySpecifier`), as `BigInteger`. `ToString` with the `D`, `X`, `B`, `N`, `E` ... formats (hexadecimal in two's complement, as `BigInteger`).
- **Conversions.**
  - Bytes, as `BigInteger`: `ToByteArray`, `TryWriteBytes`, the span constructor.
  - 64-bit words in either order: `FromWords`, `ToWords`.
  - `BigInteger`, every integer type, `Int128`.
  - `double` and `float`, correctly rounded; `decimal`.
  - System.Text.Json.
- **Generic math (`net8.0` build).** `IBinaryInteger<FullInt>` and `ISignedNumber<FullInt>`.
- **Bits and the rest of `BigInteger`'s math.** `TestBit`, `SetBit`, `ClearBit`, `FlipBit` (two's complement, as the bitwise operators), `PopCount`, `TrailingZeroCount`, `LeadingZeroCount`, the rotations, `IsPowerOfTwo`; `Log`, `Log10`, `Log2`, `Clamp`, `CopySign`, `MaxMagnitude`, `MinMagnitude`, `Min`, `Max`, `Abs`, `Pow`.
- **Number theory.** `GreatestCommonDivisor`, `LeastCommonMultiple`, `ExtendedGcd`, `ModPow`, `ModInverse` / `TryModInverse`, `IntegerSqrt` / `IntegerSqrtRem`, `IntegerRoot` / `IntegerRootRem`, `IsPerfectSquare`, `IsPerfectPower`, `JacobiSymbol`, `IsProbablePrime` (Baillie–PSW), `NextProbablePrime`, `Factorial`, `Binomial`.
- **GMP's other integer functions.** `DivExact`, `KroneckerSymbol`, `PrevProbablePrime`, `Fibonacci`, `Lucas`, `Primorial`, `RemoveFactor`, `IsDivisible`, `HammingDistance`, `Remainder` / `DivRem` with floor and ceiling rounding.
- **Decimal scaling.** `RoundingMode`, `Divide(a, b, mode)`, `MultiplyByPow10`, `DivideByPow10`, `DivRemByPow10`, `DivideByPow2`, `GetDecimalDigitCount`, and the one-word `Multiply` / `DivRem` (the primitives of FullDecimal).
- **In-place arithmetic.** `FullInt.Add(result, a, b)` and its siblings reuse the result's storage, so a loop does not allocate.

## Platforms

| Runtime identifier | Core |
|---|---|
| `win-x64`, `linux-x64` | x86-64 assembly |
| `win-x86` | x86 assembly |
| `linux-arm64` | AArch64 assembly |
| `linux-arm` (ARMv7, 32-bit) | ARMv7 assembly |
| anything else | managed C#: the same results, slower |

The package has two builds:
- `net8.0`, for .NET 8 and later;
- `netstandard2.0`, for .NET Framework 4.6.1+, Mono and Unity.

If the native library cannot be loaded, the managed core takes over silently. `FULLINT_FORCE_MANAGED=1` forces it.

**NativeAOT and trimming.** The `net8.0` build is trim-safe and AOT-compatible (no trimming or AOT warnings). An application published with `PublishAot=true` takes the native library of its runtime identifier from the package, as any other build does; CI publishes a test application that way on `win-x64` and `linux-x64` and runs it. What to expect: NativeAOT starts in about 2 ms and is at full speed from the first call; in a long-running process the JIT is faster on short operations (it compiles for the CPU at hand and folds the settings picked at start-up into the code), so there `ReadyToRun` (fast start, the JIT later) is the better choice.

Source, documentation and benchmarks: <https://github.com/denis-king/FullNumerics>. The operations: <https://github.com/denis-king/FullNumerics/blob/master/docs/OPERATIONS.md>; tuning: <https://github.com/denis-king/FullNumerics/blob/master/docs/TUNING.md>; every change: <https://github.com/denis-king/FullNumerics/blob/master/CHANGELOG.md>

License: MIT, Copyright (c) 2026 Denys Omelianenko.
