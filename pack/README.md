# FullInt

Fast arbitrary-precision integers for .NET. `FullInt` follows the API of `System.Numerics.BigInteger` and replaces its engine.

## Why FullInt

`BigInteger` is fine for small numbers and slow for big ones: it uses 32-bit words and plain C#, and its multiplication, division and decimal conversion slow down much faster than the numbers grow. FullInt keeps the API and changes what is underneath:

- **Limbs and kernels.**
  - 64-bit limbs.
  - Hand-written assembly kernels for x64 (BMI2 / ADX and AVX2 versions chosen at start-up), x86, ARM64 and ARMv7 (NEON).
- **Algorithms.**
  - Multiplication: Karatsuba, Toom-Cook and NTT.
  - Division: Newton and Burnikel–Ziegler.
  - Fast decimal conversion both ways.
- **Tuned to the CPU.** The thresholds and kernel versions can be tuned to the machine the code runs on: by hand, on the first run, or in the background (`FULLINT_PROFILE=auto` / `background`). Details: https://github.com/denis-king/FullNumerics/blob/master/docs/TUNING.md
- **In-place API.** `FullInt.Add(result, a, b)` and its siblings do not allocate in loops.
- **The C++ version** runs on the same kernels, ahead of GMP as Windows, Linux distributions and vcpkg ship it, on x64 and x86.

How many times faster than `BigInteger` on .NET 10 (Windows x64, Ryzen 7 7730U; a word is 64 bits):

| Operation | 1 word | 4 | 16 | 64 | 256 | 1024 | 4096 | 16384 |
|---|---|---|---|---|---|---|---|---|
| `a * b` | 1.8 | 2.9 | 4.6 | 5.0 | 5.1 | 9.6 | 19 | 37 |
| `c / b` | 2.0 | 1.9 | 6.3 | 10 | 7.0 | 7.7 | 14 | 27 |
| `ToString()` | 2.0 | 1.0 | 1.5 | 3.2 | 8.3 | 17 | 37 | 99 |
| `Parse` | 1.9 | 2.6 | 3.2 | 3.5 | 4.7 | 5.6 | 7.3 | 11 |
| `a + b` | 1.4 | 1.5 | 2.1 | 3.3 | 3.6 | 3.2 | 4.1 | 2.7 |

FullInt is faster in every measured cell but `ToString` of 2–4 words, which is level (0.9–1.1 between runs), and the gain grows with the size. On ARM64 the gains are smaller, and a few operations on 2–4 words are on par. On 32-bit ARM multiplication and division are 3–20× faster from 8 words, but operations on 1–8 words are slower there (the runtime allocates 64-bit arrays slowly on 32-bit ARM). For values that fit in 64 or 128 bits, `long` and `Int128` beat both. Details: https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-18-preview2.md (this version against preview.1 and GMP) and https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-11-27-all-platforms.md (ARM64 and ARMv7).

Typical uses:
- cryptography experiments and number theory;
- exact computation;
- big factorials and constants.

```csharp
using FullNumerics;

FullInt a = FullInt.Parse("123456789012345678901234567890");
FullInt b = 42;                              // from any integer type

var p = FullInt.Pow(a, 100) * b;
var (q, r) = FullInt.DivRem(p, a);           // .NET 7+; DivRem(p, a, out r) everywhere
Console.WriteLine(p.ToString("X"));          // BigInteger's formats: D, X, B, N, E, ...
```

## What is in it

- **Operators.** `+ - * / % & | ^ ~ << >>` and the comparisons. `/` truncates toward zero and `^` is XOR, as for `int` and `BigInteger`. The power is `FullInt.Pow`.
- **Text.** `Parse` / `TryParse` with `NumberStyles` (decimal, `AllowHexSpecifier`, `AllowBinarySpecifier`), as `BigInteger`. `ToString` with the `D`, `X`, `B`, `N`, `E` ... formats (hexadecimal in two's complement, as `BigInteger`).
- **Conversions.**
  - Bytes, as `BigInteger`: `ToByteArray`, `TryWriteBytes`, the span constructor.
  - 64-bit words in either order: `FromWords`, `ToWords`.
  - `BigInteger`, every integer type, `Int128`.
  - `double` and `float`, correctly rounded; `decimal`.
  - System.Text.Json.
- **Generic math (.NET 7+).** `IBinaryInteger<FullInt>` and `ISignedNumber<FullInt>`.
- **Number theory.** `GreatestCommonDivisor`, `LeastCommonMultiple`, `ExtendedGcd`, `ModPow`, `ModInverse` / `TryModInverse`, `IntegerSqrt` / `IntegerSqrtRem`, `IntegerRoot`, `IsPerfectSquare`, `IsPerfectPower`, `JacobiSymbol`, `IsProbablePrime` (Baillie–PSW), `NextProbablePrime`, `Factorial`, `Binomial`.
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

Source, documentation and benchmarks: https://github.com/denis-king/FullNumerics

License: MIT, Copyright (c) 2026 Denys Omelianenko.
