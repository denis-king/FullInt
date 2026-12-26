# Changelog

One version for the NuGet package and the C++ library. The publish workflow requires a section
`## <version>` here and takes it for the package's release notes on nuget.org and for the GitHub
Release. Within a section: **Breaking changes** first (before 1.0.0 allowed in any preview; after
it only in a new major version, an API first marked `[Obsolete]` in a minor one), then Added,
Changed, Fixed, and a line for each of .NET and C++ ("no changes" when it has none).

## 1.0.0-preview.3

The third preview: the API settled for 1.0. Number theory in both languages (GCD and the extended
GCD with the half gcd, `ModPow` with an assembly Montgomery kernel, integer roots, Baillie-PSW
primality, the Jacobi symbol, factorials and binomials), the decimal-scaling primitives FullDecimal
is built on (`RoundingMode`, the powers of 10, the decimal digit count, the one-word operations),
and the changes of the December audit: the API decisions that could not be made after 1.0 (below,
"Breaking changes"), the fixes, the tests at the shipped thresholds and under threads.

Speed (four machines, preview.2 and preview.3 interleaved:
https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md):
- .NET: every operation of preview.2 at its speed; `Parse` 1.16-1.38x as fast on 1-2 words. Against
  `BigInteger` (x64, .NET 8): `ModPow` with an odd modulus 9-20x faster at 2-8 words;
  `GreatestCommonDivisor` 1.3-1.7x faster at 1024 words and 5x at 4096, but 1.1-1.2x `BigInteger`'s
  time on 4-64 words and level on 128-256 (a gap).
- C++: every operation of preview.2 at its speed (products of 1-2 words 0.92 on ARM64: the same code,
  another layout of the build). The new functions against GMP 6.3 (x64; GMP's time = 1):
  `IsPerfectPower` 0.3-0.8 up to 256 words, `ModPow` 0.8-1.0 up to 64 words, `IsProbablePrime`
  0.5-0.95 on primes of 1-8 words and on random values, `NextProbablePrime` 0.8-0.9 up to 16 words,
  the product by a word 0.4-0.8 from 16 words, the division by a word 0.6-0.8 up to 8 words.

Known gaps in C++ against GMP (the next previews' work): GCD, the extended GCD, `ModInverse`,
`JacobiSymbol` and the integer roots 1.2-1.6x GMP's time at 16-256 words (on the Intel Xeon runner
from 2 words, up to 2.5x in single cells); `IsProbablePrime` on primes of 16-64 words 1.1x; the
product by a word on 1-8 words 1.4-1.5x on average on AMD (cells up to 1.7x); the division by a word from 16 words 1.0-1.2x and the
remainder by a word on long numbers 1.5x (Zen 3) to 3x (Xeon); `IsPerfectPower` at 16384 words
4-6x; `GetDecimalDigitCount` 1.5-4x on average (GMP's `mpz_sizeinbase` is an estimate that may be
one too large, ours is exact); on ARM64 most new functions 1.1-1.8x (`IsPerfectPower` ahead up to
256 words, the product by a word level from 16; their speed work so far is x64's).

### Breaking changes

- .NET: `ToString(null)` no longer compiles - it is ambiguous between `ToString(string?)` and the new `ToString(IFormatProvider?)`, as with `BigInteger`. Write `ToString()` or cast the `null`.
- .NET: `Max`, `Min`, `Abs` and unary `+` return a copy instead of the argument object (see Fixed). Code comparing the result with `ReferenceEquals` sees a new object.
- .NET: text as `BigInteger`'s (the rules of .NET 10 on every target framework). `ToString("X")` and `"B"` write two's complement (255 is `"0FF"`, −255 `"F01"`; was `"FF"`, `"-FF"`), so hexadecimal text reads back with `NumberStyles.HexNumber`. `ToString()` and the provider overloads write the culture's negative sign (U+2212 in sv-SE, as `BigInteger`; `ToString(CultureInfo.InvariantCulture)` for a fixed form). `Parse(string)` / `TryParse(string, out)` are `NumberStyles.Integer` with the current culture: no `"0x1F"` any more (`Parse(s, NumberStyles.HexNumber)`), only ASCII white space around.
- .NET: the in-place methods name their parameters `(result, left, right)` (`ShiftLeft` / `ShiftRight`: `(result, value, shift)`); calls with named arguments `a:` / `b:` need the new names.
- .NET: `Equals(object)` is true only for a `FullInt`, as `BigInteger.Equals(object)`: a boxed `int`, `long` or a `BigInteger` of the same value is no longer equal (it was, while the hash codes differed and `5.Equals(x)` was false). Compare numbers with `==` or `Equals(FullInt)`.
- .NET: one rule for `null`: every member given a `null` `FullInt` throws `ArgumentNullException` (most threw `NullReferenceException`; `ModPow(null, 1, 1)` returned 0, `Divide(null, a, b)` did nothing). Equality and order take `null` as before (`==`, `Equals`, `CompareTo`); `Compare(null, x)` is -1 (it threw). `DivRem(null, a, w)` (the remainder by a word, no quotient) keeps its `null` on purpose.
- .NET: parameter names as `BigInteger`'s: `ToString(format, provider)` (was `formatProvider`), `Parse(ReadOnlySpan<char> s, provider)`, `TryParse(s, provider, out result)` (was `value`). A test compares every method's names with `BigInteger`'s.
- .NET: `JacobiSymbol` throws `ArgumentOutOfRangeException` for an even or non-positive n (was `ArgumentException`), as every other argument out of range; C++ `std::out_of_range` (was `std::invalid_argument`).
- .NET: the assembly has a strong name (`FullInt.snk`, public on purpose, as Microsoft's keys: an identity for signed .NET Framework apps, not security). A project that referenced the unsigned preview rebuilds once.
- C++: text as C# and `BigInteger`: `ToString("X")` / `"x"` / `"B"` in two's complement (255 `"0FF"`, -255 `"F01"`; was `"FF"`, `"-FF"`); `Parse` is decimal only (`"0x1F"` was hexadecimal); `ToString(16)` writes no `0x` prefix (a `-` and the magnitude's digits, as GMP's `mpz_get_str`), read back with the new `Parse(text, base)` / `TryParse(text, base, result)` (base 2, 8, 10 or 16).
- C++: the operations class `FullIntEngine` moved into `fullnumerics::detail`: an internal class, not part of the API. `Words()` and `Length()` stay, documented: a read-only view of the magnitude's words, most significant first (GMP's `mpz_limbs_read`).

### Added

- .NET: NativeAOT and trimming. The `net8.0` build is marked AOT-compatible (`IsAotCompatible`, no warnings); CI publishes `pack/test` with the package as NativeAOT on `win-x64` and `linux-x64` and runs it (the native core loaded, the results against `BigInteger`). Measured: about 2 ms to the first result (25-60 ms with the JIT); on short operations the JIT is faster in a long-running process (it folds the start-up choices into the code and compiles for the CPU at hand), so NativeAOT is for start-up, not throughput.
- .NET, `BigInteger` parity: comparisons, `CompareTo` and `Equals` with `long` and `ulong` (no `FullInt` made for them); the static `Add`, `Subtract`, `Multiply`, `Divide`, `Remainder`; `Clamp`, `CopySign`, `MaxMagnitude`, `MinMagnitude`; `Log`, `Log(x, base)`, `Log10` (double); `IsPowerOfTwo`; the static `IsEvenInteger`, `IsOddInteger`, `IsPositive` and - with C# 14 - `IsNegative` (an extension next to the instance property); constructors from `double`, `float`, `decimal`, `byte[]`; conversions from `char`, `nint`, `nuint`, `Complex` and to `byte`, `sbyte`, `short`, `ushort`, `char`, `nint`, `nuint`; `ToByteArray()`, `ToString(IFormatProvider)`, `Parse(string, NumberStyles)`, `TryParse(ReadOnlySpan<char>, out)`.
- .NET: every `NumberStyles` of `BigInteger` (`Number`, `Float`, `Currency`, `Any`, `AllowBinarySpecifier`: group separators, a decimal point with zeros after it, an exponent, parentheses, a trailing sign, the currency symbol) and every format (`"N"`, `"F"`, `"C"`, `"P"`, `"E"`, `"G"` / `"R"`, custom formats). Checked against `BigInteger` in every culture of .NET.
- .NET: the `netstandard2.0` build (.NET Framework) has the same members as `net8.0`: `IsPow2`, `Log2`, `PopCount`, `TrailingZeroCount`, `LeadingZeroCount`, the rotations, `>>>`, the `DivRem` tuple, `Parse` / `TryParse` with `NumberStyles` and a provider, `TryFormat` used to be .NET 7+ only.
- The API of number theory and exact integer roots, fixed for 1.0 (C# and C++), each implemented as described below: `IntegerSqrt`, `IntegerSqrtRem`, `IntegerRoot`, `IntegerRootRem`, `IsPerfectSquare`, `IsPerfectPower`, `GreatestCommonDivisor`, `LeastCommonMultiple`, `ExtendedGcd`, `ModPow`, `ModInverse`, `TryModInverse`, `JacobiSymbol`, `Factorial`, `Binomial`, `IsProbablePrime`, `NextProbablePrime`, `GetDecimalDigitCount`.
- `GreatestCommonDivisor` and `LeastCommonMultiple` (C# and C++): Lehmer's algorithm - the Euclidean steps found from the top bits, gathered in cofactors and applied in one pass over the numbers; from three words 62-bit cofactors at the price of 31-bit ones (Knuth's algorithm L on the top 62 of the top 128 bits, its matrix applied to those 128 bits, the algorithm again on the top 62 bits of the result, the two matrices multiplied: half the passes of 31-bit cofactors, steps of one hardware division instead of 128-bit ones). From 384 words the half gcd first (`FullInt.HalfGcd.cs`, in C++ `Gcd.cpp`): the steps found from the top half of the bits recursively and applied by matrix products, O(M(n) log n) - each matrix applied to the low parts only (the top parts it reduced already: half the products), its last product skipped where the matrix is dropped; the leaf Lehmer's passes with the matrix kept as magnitudes in words. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md). x64 .NET 8 against `BigInteger`: 1.1-1.2x its time on 4-64 words, even on 128-256, 0.8x at 512, 0.6-0.75x at 1024, 0.2x at 4096 words.
- `ModPow` (C# and C++): a sliding window; an odd modulus in Montgomery form (on plain words for one word; a one-pass loop for a few words - on x64 an asm kernel, `MontMul.asm`: `mul` / `adc` or `mulx` / `adcx` / `adox`, two words in registers, their square in three products - up to 23 words (C++: 21; 7 and 11 without the kernel); on x64 the whole window runs on raw words with the kernel called by pointer, in C# inside the native core with the arrays pinned once; longer, the multiplication kernels: x·y, the low half by −m⁻¹, the product by m), an even one by multiplication and division. x64 .NET 8 against `BigInteger`, an odd modulus and an exponent as long as it: 4.3x faster on one word, 10x on two, 9-10x on 4, 14-20x on 6-8 words, 7.8-11.6x up to 128; an even modulus 0.8x on two words, 2.6-10x from 4 to 64. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md).
- `JacobiSymbol`, `IsProbablePrime`, `NextProbablePrime`, `Factorial`, `Binomial` (C# and C++) - the number theory of 1.0 complete, no `NotImplementedException` left. Jacobi: along Euclid's remainder sequence (y, x mod y) - one of each pair odd, the symbol followed by the residues mod 8, which follow from the quotients alone (a table of the rule) - by the gcd's Lehmer passes, every quotient made sure from the top bits by interval bounds, in two halves from three words (62 bits a pass); on words once the smaller fits one; IsProbablePrime: Baillie-PSW (trial division below 1000, a strong test to base 2 through ModPow, a strong Lucas test with Selfridge's parameters), below 2^64 exact by Miller-Rabin to the seven bases that decide every word, `rounds` add strong tests to bases from a generator seeded by the value; NextProbablePrime: the small primes' residues moved along by the step; Factorial / Binomial: balanced product trees over packed words. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md). Jacobi in .NET: 5-20x faster than the binary algorithm it replaced, then twice as fast again by Euclid's sequence instead of steps linear in both numbers - the reciprocity law, the period of (x/y) in y - which took about twice the steps. Long numbers (from 384 words) go through the half gcd: the symbol is followed along Euclid's remainder sequence - one of each pair odd, the signs from the residues mod 8, which follow from the quotients alone and so pass through the recursion on top parts - Lehmer's way finishes; a step the top bits got wrong (a normalization that acted, residues unlike the numbers') sends it back to its copy. At 16384 words 10x Lehmer's speed in .NET.
- `IntegerRoot`, `IntegerRootRem`, `IsPerfectPower` (C# and C++): the root by Newton from above with precision doubling; `IsPerfectPower` tries prime exponents only, restricted by the multiplicities of 2 and the primes below 1000 (a factor once means no; none: the root is above 1000, so p < bits / 9.96), each by its one 2-adic candidate root, checked modulo 2^61 − 1 before the exact power. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md).
- `ExtendedGcd`, `ModInverse`, `TryModInverse` (C# and C++): long numbers through the half gcd (from 112 words), its matrices applied to the cofactor pair too; the tail the half gcd's leaf run to the gcd - Lehmer's passes on words (Knuth's algorithm L), then Euclid on words with its steps gathered in word cofactors, only the column of the matrix x needs kept, as magnitudes; one word: Euclid on words. The other cofactor from an exact division. The pair is canonical: X in (−m/2, m/2], m = |b| / Gcd. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md).
- `IntegerSqrt`, `IntegerSqrtRem`, `IsPerfectSquare` (C# and C++): Zimmermann's recursive square root split by words - the value shifted by an even number of bits to 2k words with the top word at least β/4 (his condition), the parts and the sums r'·β^l + a1, u·β^l + a0 copies of words; up to 128 bits the double's root with exact corrections; `IsPerfectSquare` rejects by the residues modulo 64 and 45045 first. Against GMP: [docs/benchmarks/2026-12-26-preview3.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-26-preview3.md).
- `RoundingMode` (`HalfEven` = 0, `HalfUp`, `HalfDown`, `Down`, `Up` away from zero, `Floor`, `Ceiling`) and its uses (C# and C++): `Divide(a, b, mode)`, `MultiplyByPow10`, `DivideByPow2` (a / 2^k rounded: the binary scaling a big float needs), `DivideByPow10` (rounded), `DivRemByPow10` (truncated with the remainder), each also into a result; stable 1.0 API for FullDecimal. The in-place forms allocate nothing (.NET; a thread's scratch number for the remainder). C++: `<fullnumerics/RoundingMode.h>` and `<fullnumerics/Version.h>` (`FULLINT_VERSION`, checked by CMake against `project()`).
- GMP's other integer functions (C# and C++, tested against GMP in C++): `DivExact` (`mpz_divexact`), `KroneckerSymbol`, `PrevProbablePrime`, `Fibonacci`, `Lucas`, `Primorial`, `RemoveFactor` (`mpz_remove`), `Remainder(a, b, mode)` and `DivRem(a, b, mode)` (the floor / ceiling divisions' remainders), `IsDivisible`, `HammingDistance`.
- `TestBit`, `SetBit`, `ClearBit`, `FlipBit` (C# and C++): bit i in two's complement, as the bitwise operators and GMP's `mpz_tstbit` / `setbit` / `clrbit` / `combit`; C++ also gets `PopCount` and `TrailingZeroCount` (C#'s from generic math).
- `GetDecimalDigitCount` (C# and C++): exact, in integers only (no `double`) - an estimate from the bit length, settled by the bit length of 10^d, then the top 64 bits of 5^d with a proven error bound, and only near a power of 10 by an exact comparison (5^d cached below 1024 digits). C++ (Ryzen 7730U): 3.5-9 ns up to 64 words, 27-32 ns at 128-1024 words where the top bits leave it open (up to 38 ns on the EPYC runner); GMP's `mpz_sizeinbase(x, 10)`, which may be one too many, 4 ns.
- One-word operations (C# and C++), in place: `Multiply(result, a, ulong)`, `ulong DivRem(quotient, a, ulong)` (the remainder's magnitude returned; `null` quotient: the remainder alone, no allocation), and `DivRem(quotient, remainder, a, b)` for both results of one division. The multiplication and division kernels from 12 / 4 words; the remainder alone by folding (four words a step through precomputed B^k mod d, no division in the loop) for divisors below 2^61. x64 .NET 8 against `BigInteger`'s `a * w`, `a / w`, `a % w`: 2.7-8.4x, 2.5-7.4x, 1.6-15.8x faster; C++ against GMP 6.3 (`mpz_mul_ui`, `mpz_tdiv_q_ui`, `mpz_tdiv_ui`, a 32-bit word): 0.56-0.88x its time from 32 words (1.4-1.6x on 1-8), 0.5-0.9x up to 8 words and 1.0-1.18x beyond, 0.46-0.77x up to 4 words and 1.1-1.6x beyond. `Divide` and `Remainder` into a result (.NET) no longer build a new value first: stack or pooled buffers, nothing allocated when the results are long enough.
- C++: `Max`, `Min`, `Clamp`, `CopySign`, `MaxMagnitude`, `MinMagnitude`, `Log`, `Log10`, `Log2`, `IsPowerOfTwo()`.
- docs/OPERATIONS.md: "Coming from `BigInteger`" - `FullInt` is a class (`default` and array elements are `null`), the in-place API, the other differences.
- CI: the C++ release archives are built on every push as a release builds them (GCC 11, MSVC, Debug and Release); a clang job.

### Changed

- The repository is https://github.com/denis-king/FullNumerics (was `FullInt`; it holds FullInt and FullDecimal): the old links and clones redirect; the package names, the namespace and the vcpkg port `fullint` stay. The vcpkg registry has `fullint 1.0.0-preview.2#1` with the hash of the renamed repository's source archive.

### Fixed

- .NET: a result object reused after a much longer result (more than 4x its length + 16 words) gets one array of the right length on the next write; before, every shorter result after it paid for the whole array (the kernels clear the words above the value: an add of 1024 words into r right after a product of 16K words into r was many times its time). Up to 4x the arrays stay as they are: a loop of in-place operations still allocates nothing.
- `MultiplyByPow10` with k > 19 shifted the value by k bits before the product by 5^k, so the product carried k/64 zero low words (C# and C++): now the product first, the shift last - a 2-word value times 10^2000 0.11 µs instead of 1.34, times 10^200000 7 µs instead of 927 (FullDecimal's division and square root scale by such powers).
- .NET `Parse` (the `NumberStyles` parser of this version had made it 15-50% slower than preview.2): the plain integer text goes straight to the digits' conversion, the digits are converted from the text without strings in between; 2 words now 0.8 of preview.2's time, half the allocation.
- .NET: `Max`, `Min`, `Abs`, unary `+`, the rotation by 0, the magnitudes and generic math's `MaxNumber` / `MinNumber` handed back an argument object; written later by the in-place API (`FullInt.Add(m, m, 1)`), it changed the argument too. They return copies now (the storage is shared until one is written).
- .NET: a shift by `int.MinValue` (`<<`, `>>`, `>>>`, the in-place `ShiftLeft` / `ShiftRight`) recursed until the stack overflowed; `RotateRight` by `int.MinValue` turned the wrong way. C++: a shift by `INT32_MIN` was one bit short. Now 2³¹ bits, as `BigInteger` reads the shift (where .NET 9+'s `BigInteger` reaches its size limit and throws, `FullInt`, which has no limit of its own, builds the value).
- .NET: `CreateChecked` / `CreateSaturating` / `CreateTruncating` from `FullInt` to `FullInt` threw `NotSupportedException`.
- .NET: the culture's negative sign: a minus-like one (U+2212, sv-SE / nb-NO / fi-FI on .NET 5+) did not take `-`, and `ToString(provider)` ignored the provider's sign, so `Parse(x.ToString(c), c)` failed.
- .NET: `FullIntJsonConverter` writes and reads the invariant form whatever the culture.
- C++: `ExtendedGcd(a, 0, x, y)` with `x` or `y` the same object as `a` returned 1 for a = -5 (the outputs were written before |a| was read). A test now runs every function with an output parameter on outputs that are its inputs.
- `Log(value, base)` goes through log2: powers of two in base 2 are exact (`Log(2^63, 2)` was 63.00000000000001), in C# and C++.
- `IsProbablePrime`'s random bases: a value whose low word made the xorshift seed 0 tested base 3 every round.
- `DivideByPow10` / `DivRemByPow10` with k far beyond the value's length built 10^k first (`DivideByPow10(1, 30_000_000)` took 0.5 s and 537 MB; `int.MaxValue` ran out of memory): now answered from the bit length at once. 10^k and 5^k from 1024 digits are recomputed only when k changes (the last one kept; C++ per thread), so `Round(x, 2)` of a 100 000-digit number takes about 20 µs instead of 570 µs, and the digit count of a long power of 10 0.1 ms instead of 4 ms.
- `Pow` of ±2^j is a shift: `Pow(2, int.MaxValue)` (2³¹ bits) takes a moment instead of not finishing; a power of more than `int.MaxValue` bits throws `OverflowException` (C++ `std::overflow_error`).
- Settings: `shortwords` (.NET) is at most 128 words (a larger value overflowed the stack in `ToString`); `prepared` takes effect from the next operation, not only for powers made after the change.

## 1.0.0-preview.2

The second preview (2026-12-18): faster than preview.1 in most operations on every platform, and
the library now tunes its thresholds and kernel versions to the CPU it runs on - by hand, on the
first run, or in the background. Both previews measured side by side on the same machines, every
table: [docs/benchmarks/2026-12-18-preview2.md](https://github.com/denis-king/FullNumerics/blob/master/docs/benchmarks/2026-12-18-preview2.md).

### In short

**Speed against preview.1** - how many times as fast (preview.1's time / preview.2's, the geometric
mean over the sizes):

| | Windows x64, C++ | Linux x64, C++ | ARM64 (Neoverse-N1), C++ | .NET 10, Windows x64 |
|---|---|---|---|---|
| `c / b`, 4-256 words | 1.43 | 1.49 | 1.20 | 1.39 |
| `c / b`, 1024-16384 words | 1.21 | 1.14 | 1.50 | 1.18 |
| `c % b`, 4-256 / 1024-16384 words | 1.34 / 1.30 | 1.24 / 1.17 | 1.11 / 1.67 | 1.32 / 1.29 |
| `Parse`, 1-2 / 4-256 / 1024+ words | 2.11 / 1.38 / 1.21 | 1.54 / 1.39 / 1.19 | 1.75 / 1.22 / 1.30 | 1.07 / 1.21 / 1.13 |
| `ToString()`, 4-256 / 1024+ words | 1.07 / 1.13 | 1.04 / 1.18 | 1.54 / 1.30 | 1.06 / 1.13 |
| `a * b`, 1024-16384 words | 1.05 | 1.07 | 1.30 | 1.09 |
| shifts into a result, 4-256 words | 1.36-1.56 | 1.14-1.24 | 1.0 | 1.07 |
| add, subtract, AND, compare, short products | 1.0 | 1.0 (compare 1.2-1.3) | 1.0 | 1.0 |

**The race with GMP 6.3** (C++, Zen 3 and Neoverse-N1, 1-16384 words; cells slower than GMP out of
228, preview.1 -> preview.2):
- GMP as Windows, Linux distributions and vcpkg ship it: vcpkg's (MSVC, generic) 22 -> 15, the fat
  build (MSYS2) about 41 -> 2, Ubuntu's 50 -> 9; none of preview.2's by more than 8% (add / subtract
  into a result, remainder into a result at 4 words).
- GMP built for this CPU (Zen 3): 99 -> 30 (by more than 5%: 73 -> 10) - behind in products at 256
  words (1.08-1.09), division and remainder at 1024 (1.11-1.14), remainder at 256 (1.06).
- ARM64 against Ubuntu's GMP: 96 -> 63 (by more than 5%: 74 -> 23) - the into-a-result shifts / AND /
  subtraction at 4-64 words (up to 1.18), products at 128-256 words (1.04-1.07), division at 8-256
  (1.02-1.07); ahead from 1024 words in products, division and `ToString`.

**.NET against BigInteger** (.NET 10, Windows x64): 1.3-99x faster in every cell but `ToString` of 2-4 words, division 6-10x
at 16-128 words (was 4.5-7x), 27x at 16384; `ToString` of 2-4 words is level (0.9-1.1).

**New:** tuning to the CPU (`fullint_tune`, `FullInt.Benchmarks tune`, a profile per CPU, kernel
versions as settings, the strong core, `EnsureProfile` / `FULLINT_PROFILE=auto` on the first run,
`TuneInBackground` / `FULLINT_PROFILE=background`; docs/TUNING.md), the library's version in the
profile. **Breaking (C++ only):** the threshold variables are proxies of the settings snapshot
(below). **Fixed:** the managed core on Mono (iOS, Android) without the native library, a C++
`FullInt` before `main`, `fullint_tune` taking hours on x64 / x86, the tuner on fast operations.

### Breaking changes

- **C++, the threshold variables are proxies now** (`Karatsuba::Threshold`, `FullIntEngine::ToStringThreshold`,
  `BurnikelZiegler::Threshold`, ...): they read and publish the settings snapshot. Reading one as an `int`
  and assigning to it work as before; taking its address, binding it to `int&` or passing it to
  `std::max` / `std::min` next to an `int` needs a cast, `(int)Karatsuba::Threshold`. .NET: no changes
  (nothing removed or changed in the public API since 1.0.0-preview.1, checked against the published
  package).

### Added and changed (in detail)

- **Changed - C++ x64, Newton division from 1408 words (was 2048):** of Burnikel–Ziegler's time at 2N / N (Zen 3,
  core cycles, median of 41 interleaved): a / b 1408 words 0.97, 1536 0.85, 1792 0.84; a % b 1408 0.87, 1536 0.79,
  1792 0.77. Below 1408 Burnikel–Ziegler stays faster (a / b at 1024-1344 1.01-1.39). .NET unchanged (2048).
- **Changed - Linux and macOS x64, the other short kernels without the stack frame too:** squaring (both kernels),
  division (the reciprocal kernels: 2-by-1, the long ones and the in-register-window ones), bitwise AND / OR / XOR
  (AVX2) and AND into a result, the decimal conversion kernels, the low half of a product and the AVX2 compare
  take their System V arguments in registers (arguments 5 and 6 from r8 / r9, the 7th read from the stack in
  place) and return by `ret` - no Win64 frame built on every call. Measured on Zen 3 (a loop of calls): the
  frame cost about 0.9 ns with the pushes of a long kernel - the return address copied and the arguments
  stored, then read back past the pushes; a plain `sub rsp` costs nothing, so the one kernel that spills to its
  home slots (the long reciprocal division) takes 48 bytes that way. Against the previous commit (Linux,
  Docker, median of 4-6 interleaved runs): AND into a result 1-64 words 0.82-0.95 of its time, division and
  remainder 4-16 words 0.95-0.98, the rest within noise. Windows unchanged (the same bytes, two loads of the
  low-half product reordered); the ELF files keep their size. The FFT / NTT / Toom kernels keep the frame
  (calls of hundreds of nanoseconds and more).
- **Changed - Linux and macOS x64, the add, subtract and shift kernels without a stack frame:** the equal-length
  add / subtract (and their into-a-result forms) and the AVX2 shifts (into a new number and into a result) take
  their System V arguments in registers and return by `ret` - they built a 64-byte Win64 frame on every call.
  Against GMP built for the CPU (Linux, Docker, median of 4 interleaved runs): add into a result 4-32 words
  1.06-1.09 -> 0.99-1.07, subtract into a result 4-16 words 0.96-1.00 -> 0.89-0.92, a shift into a result at 16
  words 6.4 -> 5.4 ns (left) and 5.6 -> 4.9 ns (right), `a << 13` / `a >> 13` 2-64 words 2-9% faster. Windows
  unchanged (the same bytes); the files keep their size on ELF, so the kernels after them stay in place.
- **Changed - C++ Parse, compare and the middle products on x64:** Parse checks the text in place
  (it copied it into a `std::string` first: past the short-string buffer at 20 digits, a heap
  allocation a call) - against GMP built for the CPU (Linux) 1 word 1.19 -> 0.72, 2 words 1.05 -> 0.77,
  4 words 0.86 -> 0.68; `"+-5"` and the like stay rejected. The compare kernels (CompareN.asm) on
  System V take their arguments in registers (the Win64 frame of the other kernels cost a 1-word
  compare ~1 ns on Linux): 1-8 words 1.08-1.21 -> 0.85-1.08 of GMP's time. A Karatsuba level of an
  odd length subtracts its halves on the equal-length path (the general kernel before: a level
  20-110 core cycles less at 32-87 words), and Toom-4 from 320 words with BMI2 + ADX (was 512;
  core cycles on Zen 3: 352 words 0.95, 384 0.97, 320 and 416-448 0.98-0.99, 480 1.01). Products
  against GMP built for the CPU (Linux, 3 interleaved runs): 43-86 words 1.075-1.083 -> 1.05,
  256 1.11 -> 1.09, 320-384 1.135-1.144 -> 1.10-1.11, 448 1.24 -> 1.19.
- **Changed - Toom-3 on x64 with BMI2 + ADX (C++):** Toom3X on the points 0, 1, -1, 2, inf (no
  sign at 2) on the kernels directly - equal-length AddN / SubN passes, the short operands'
  carries by hand - where Toom-3 took generic adds and subtractions with their checks, and the
  exact division by 3 by a new kernel (ToomLsh.asm DivExactM: q = a·m / (2^64 - 1) for a divisor
  d of 2^64 - 1, m = (2^64 - 1) / d - a subtraction chain on top of independent products,
  ~2.1 cycles a word on Zen 3 against the Hensel kernel's 7-9; FullIntCore::DivExact takes it
  for 3, 5, 15, 17, ... and their multiples by a power of two, so Toom-4's 12 and 15 too). Toom-3
  from 192 words (was 384). Core cycles on Zen 3, of the time before: 208 words 0.975, 224-240
  0.94-0.96, 256 0.97, 288 0.93, 383 0.96; the C++ API (busy machine, 6 interleaved runs)
  a * b 256 words 0.91-0.95, 1024 0.92-0.96.

- **Changed - products of 24-383 words on x64 (C++; .NET: the multiplication kernel):**
  MultAdx.asm enters each row's first block of eight in the middle (through a table of offsets)
  instead of taking lengthA mod 8 single words first - lengths not a multiple of 8 at the blocks'
  speed (Zen 3, the kernel alone: 12-20 words 0.84-0.85 of its time, 28-31 0.89-0.91, multiples of
  8 unchanged; the file keeps its size). The Karatsuba levels below Toom-3 run on the kernels
  directly (KaraDirectX, as on AArch64: no recursive dispatch), the middle of a level in one pass
  with BMI2 + ADX (ToomLsh.asm, x64's first fused Toom kernel: 0.83 of the five passes' time at a
  level of 32 words), and the Karatsuba threshold is 32 (was 48: with the two changes above a
  level pays off from 32 words). In core cycles (Zen 3), a product of n x n words of its time
  before: 32 words 0.96, 40-44 0.87, 64 0.96, 72-80 0.90-0.92, 128 0.97, 160 0.90, 256 0.97,
  320 0.90 (with the kernel change alone, sizes like 40 or 160 0.88-0.90 already). The C++ API on
  Windows, interleaved runs on a busy machine: a * b 0.94-0.96 at 64-256 words.

- **Changed - x64 shifts with AVX2 (C++ and .NET):** ShiftAvx2.asm's kernels in the shape of the
  shifts into a result - eight words a pass, going down from the low end (the left shift went up:
  its loads waited on the stores just made when both buffers share a page offset), no word-by-word
  tail (the right shift, which may run in place: two words and one); Shl after the kernels' block
  (CODE_SECTION_TAIL), the file's part of the block keeps its size. Zen 3, the kernels alone:
  0.61-0.80 of their time from 4 words (about 0.65 at 8-1024). C++ a << 13 / a >> 13 (a new
  result): 0.85-0.96 of the time before on Windows; on Linux against GMP built for the CPU 8-32
  words 1.04-1.23 -> 0.96-1.08, 128-256 words 0.59-1.02 -> 0.50-0.93. The Toom levels' exact
  halvings (in place) use the same kernel.

- **Changed - short division and shifts into a result on x64 (C++; .NET: the division kernels
  and QuotientWordsMin):** the long-division kernels make B's and U's normalized copies two words
  a pass with SSE2 lane shifts (they were shld / shrd by cl, ~2.5 cycles a word on Zen 3) and the
  ADX kernel complements B in the same copy: the kernel, 2N / N, 0.79-0.92 of its time at 3-64
  words; x86 the same in SSE2 (a reciprocal division now needs SSE2 there - without it the
  baseline kernels). C++: the quotient of a short divisor calls the Div kernel directly (no fills,
  no call; 45-50 cycles less at 4-8 words) and the quotient-only kernel runs from 7 divisor words
  (was 10; .NET too). New AVX2 kernels for shifts into an existing FullInt (IntoObjAvx2.asm, any
  length, eight words a pass downward - an upward pass 4K-aliases its loads against the stores
  when both buffers share a page offset); new kernel code goes after the kernels' block
  (CODE_SECTION_TAIL), so untouched kernels keep their places. Against a fat GMP (Zen 3, C++):
  a / b into a result 4-16 words 1.07-1.34 -> 0.86-0.99, a % b into a result 4-8 words 1.02-1.04
  -> 0.84-0.90, a / b 8 words 1.05 -> 0.79, shifts into a result 8-64 words 1.06-1.15 ->
  0.55-0.71; Parse 1.07-1.20 of its time before (code layout: its code is unchanged, still
  0.55-0.9 of GMP from 2 words).

- **Changed - x64 long division with BMI2 + ADX (C++ and .NET):** the mulx kernel's pass is an
  addition on the divisor's complement (W += q^·~B + q^ by mulx / adcx / adox, eight words a
  block, no index register in an operand): on Zen 3 a mulx or adox with an indexed memory
  operand runs one in two cycles, which held the subtracting pass at 2.45 cycles a word; now
  1.55-1.6. The kernel, 2N / N: 0.64-0.84 of its time at 16-256 words; it now runs from 7-word
  divisors (was 16). Burnikel–Ziegler from 64 words on these CPUs (was 48). Against a fat GMP
  (Zen 3, C++): a / b and a % b 0.82-0.98 at 16-1024 words (were 1.00-1.15); .NET, of the time
  before: a / b 0.76-0.94, a % b 0.66-0.97 at 64-1024 words. Without ADX or under
  FULLINT_CPU=baseline nothing changes.
- **Changed - the quotient alone of long numbers (a / b, C++ and .NET):** the approximate quotient's
  recursion gives a part the kernel does faster to the kernel (the low half of a long quotient: on
  Zen 3, 259 / 131 words 6.3 us against 9.1 split). 2N / N a / b, Zen 3: C++ 256 words 0.90 of the
  time before (against a fat GMP 1.18 -> 1.07), .NET 256 0.90, 384 0.94, 512 0.95; a % b and other
  sizes unchanged.
- **Added - tuning to the CPU** ([docs/TUNING.md](docs/TUNING.md)): every threshold by name with
  its range, a profile file (the CPU's model, a section per library), the tuner that measures them
  on the machine and writes it, applied only when asked (`Load` / `TryLoad`, `FULLINT_PROFILE`).
- **.NET:** `FullIntTuning` (`Settings`, `Find`, `CpuId`, `TryLoad`, `TrySave`, `TryTune`),
  `FullIntSetting`, `FullIntTuneOptions`; `FullInt.Benchmarks tune`.
- **C++:** `fullnumerics::Tuning` (`<fullnumerics/Tuning.h>`: `Settings`, `Get`, `Set`, `CpuId`,
  `Load`, `Save`, `Tune`); the tool `fullint_tune`.
- **Added - kernel versions as tuning settings:** `kmul`, `klogic`, `kdiv`, `ktodec` choose the
  kernel at each dispatch point (`auto` - the rule by cpuid as before, `baseline`, `adx`, `avx2`,
  `sse2`, `recip`, `lean`); the profile writes the name. A version this CPU cannot run is refused
  (`Value`, `Set` / `SetText`, the profile). The tuner times them first, before the thresholds, and
  keeps `auto` unless another version wins. C++: `Tuning::SetText`, `Tuning::Format`,
  `Setting::Names`; `fullint_bench_api --set kdiv=baseline`. .NET: `FullIntSetting.ValueNames`,
  `Format`, `TryParseValue`, `Check`.
- **Added - the library's version in the profile:** each section records the version that wrote
  it (`version = 1.0.0`); the first-run tuning (`EnsureProfile` / `TryEnsureProfile`, the background
  ones, `FULLINT_PROFILE=auto` / `background`) tunes again when it is another version's (or none),
  so an update re-tunes by itself; an explicit `Load` / `TryLoad` takes any version.
  `Tuning::LibraryVersion()` / `FullIntTuning.LibraryVersion`.
- **Added - tuning in the background:** the tuner times its operations on its own copy of the
  settings while the application computes, then the tuned thresholds replace the current ones at
  once (an operation already running finishes on the old ones); `FULLINT_PROFILE=background` (or
  `background:<path>`) at start-up. The kernel versions stay with the synchronous tuner.
  Underneath: the settings as one immutable snapshot an operation takes once at its start, a change
  or a loaded profile publishes a new one in one step.
- **.NET:** `FullIntTuning.TuneInBackground(options, savePath)`, `EnsureProfileInBackground(path,
  options)` (tasks), `EnvironmentTuning`.
- **C++:** `Tuning::TuneInBackground([options, savePath])`, `EnsureProfileInBackground(path[,
  options])` (futures), `EnvironmentTuning()`; at exit a running tuning stops and is waited for.
  `<fullnumerics/Settings.h>`: `SettingsSnapshot` (`Current`, `Set`, `Publish`, `Defaults(CpuKind)`);
  the old thresholds (`Karatsuba::Threshold`, ...) read and write it. **Changed:** `Tuning::Setting`
  - `Value` is a function now (`Value()`, `SetValue(v)`), `Group` the kernel group's variable,
  `Field` a threshold's snapshot field.
- **Added - first-run tuning:** `Tuning::EnsureProfile(path[, options], &tuned, &error)` /
  `FullIntTuning.TryEnsureProfile(path, options, out tuned, out error)` - loads the profile of this
  CPU at path, or (no file, another CPU's, no own section) tunes on the calling thread pinned to the
  strong core and saves it; synchronous, before the computing threads start (docs/TUNING.md).
  By configuration, without code: `FULLINT_PROFILE=auto` (or `auto:<path>`) does it at start-up,
  the profile in the user's cache (`DefaultProfilePath()`; `EnvironmentTuned`); .NET also
  `<FullIntProfile>auto</FullIntProfile>` in the app's project (runtimeconfig `FullInt.Profile`).
- **Added - the strong core:** `Tuning::StrongCore()` / `FullIntTuning.StrongCore()` - the core
  to pin a measurement to, the strongest the OS reports among those the process may run on
  (Windows: the efficiency class; Linux / Android: `cpu_capacity`, else `cpuinfo_max_freq`). The
  tuners and `fullint_bench_api` pin to it by default (was core 2): the big core on a phone, a
  P-core on a hybrid Intel, the allowed core in a container limited to one (where core 2 was
  refused and the run went unpinned). `--cpu K` still overrides.
- **Fixed - the tuner on fast operations:** a batch's length was estimated from one or two calls;
  below the clock's tick (100 ns on Windows) that read 0 and the batch came out infinite. Now the
  batch doubles until it lasts 20 us.
- **Fixed - C++, a FullInt before `main`:** the NTT's CRT constants were computed by a static
  initializer; a product on the NTT made before it ran (from another static initializer) used
  zeros - wrong results, and ToString's Newton loop never ended. They are compile-time constants
  now, and the library's other globals `constinit`.
- **Fixed - C++ `fullint_tune` on x64 / x86 took hours:** Toom-8, off there, was tuned around "never"
  - products of 4-134 million words. A setting that is off is skipped unless named in `--only`
  (Zen 3: 22 s again).
- **Changed - built-in thresholds from the tuner's profiles** (docs/TUNING.md): on ARM64
  (Neoverse-N1) .NET ToString 0.89-0.92 of the time, products 0.95; C++ ToString 0.93-0.96; the
  .NET managed core (macOS, Windows ARM64, iOS, Android) gets its own set: a / b 0.70-0.73, a % b
  0.65 at 4096 words. x64: Parse (C++) and the cyclic products inside Newton division.
- **Changed - ARM64 kernels:** ToString two passes at once (Neoverse-N1, against GMP: 2-8 words
  1.08-1.30 -> 0.78-0.83); the long division on normalized operands, the pass two words a step
  shorter, the quotient alone (a / b) from 8 divisor words: a / b 0.84-0.92 of the time at 4-32
  words, a % b 0.88-0.95 (N1 and Cortex-X1). .NET and C++ alike.
- **Added - stronger GMP references for the C++ benchmark:** `FullInt.Cpp/bench/gmp-fat-win.ps1`
  (Windows x64 against MSYS2's fat GMP) and `docker/test-linux-x64.ps1 -Bench -GmpNative` (Linux x64
  against GMP built for the CPU). The README and the C++ README now give the standing against these
  too: vcpkg's GMP and Ubuntu's are generic builds, about 1.5x slower in products and division.
- **Changed - x64 and x86 long division:** the ARM64 scheme - operands normalized once, the
  window's top two words from the estimate's remainder, the pass two words shorter, on x64 a new
  pass (four words a block, the row's carry and the borrow in two short chains). x64 against fat
  GMP (C++): a / b 1.05-1.17 at 16-256 words (was 1.16-1.31), a % b 0.99-1.14 (was 1.03-1.27);
  the kernel 0.85-0.94 of the time, the quotient alone 0.79-0.94; x86 0.86-0.97. .NET and C++
  alike.
- **Changed - C++ products:** the Karatsuba level adds its middle in place (5m words of passes,
  not 6m); on Neoverse-N1 Toom-4 from 128 words: products 0.96 of the time at 128 words, 0.98 at
  16-64 and 256, Toom-6 from 256 (320-384 words 0.93-0.96); x64 0.98.
- **Changed - unequal products and Parse:** Toom-(4,3) for a shorter operand of half to three
  quarters of the longer one (six products of a quarter, where Toom-3 took five of a third:
  Neoverse-N1 0.87-0.93 of the time at 128-1024 words); Parse multiplies by the decimal power
  without its zero low words. Parse from 128 words: N1 C++ 0.91-0.95, .NET 0.91-0.97; x64 C++
  0.92-0.95.
- **Changed - C++ ToString on narrow ARM64 cores** (Neoverse-N1): the kernel to 24 words, no
  fraction leaves (the paired-pass kernel wins there), the prepared divisions from 64 words: 16
  words 0.74 of the time, 32-64 0.91-0.92, 128-1024 0.95-0.97.
- **Changed - the FromDecString kernel (Parse below 912 digits) on Horner's rule** (x64, x86,
  ARM64): value = value · 10^19 + chunk from the lowest word up, the chain through the carry alone
  where the old passes (the chunks divided by 2^64) chained every multiplication. x64 (Zen 3) the
  kernel at 3-64 words 0.80 -> 1.1-1.3 of GMP's speed, Parse below 912 digits everywhere again (x64
  had 456): Parse 0.78-0.90 of the time to 1024 words; x86 0.90-0.98 to 64; Neoverse-N1 0.95-0.97
  at 4-64; Cortex-X1 0.69-0.94 at 8-4096 (against GMP 1.06-1.27 -> 0.81-1.05), C++ there with the
  kernel to 1824 digits (wide ARM64 cores). .NET and C++ alike.
- **Changed - products on Neoverse-N1 (C++):** the Toom-4 / (4,3) / 6 levels in fused passes
  (a shift with an add or a sub in one pass: AArch64 ToomLsh.s; the Toom-4 interpolation 27
  passes where there were 38, the evaluations by Horner's rule); the exact divisions by 3, 5, 7,
  9, 15 without multiplications in their chain (0.79 of the time, .NET too); balanced products
  take the NTT from 1024 words only when they fill its transform, from 2304 always (512 words
  1.27 -> 1.18 of GMP's time, 768 1.25 -> 1.10, 1152 1.44 -> 1.15, 1280 1.25 -> 1.11). Products
  128-256 words 0.975-0.98 of the time, a / b and a % b 0.96-0.98 at 1024-4096. Toom-3 from 80
  words, Toom-4 from 96 (both were 128): 108-120 words 1.16 -> 1.08 of GMP's time, 512 -> 1.14, 640
  1.24 -> 1.16; Parse 256-1024 words 0.97 of the time. Then the passes four words a step (1.8-2.0
  cycles a word, were 2.4-2.8), the small multiplications of Toom-6 without umulh (3.2, were 7.0),
  the middle of a Karatsuba level in one pass: products 32-128 words 0.985, 256 0.95 of the time;
  against GMP 16-64 words 0.98-1.03, 128 1.07, 256 1.10, 1024 1.03. Then Toom-6 from 144 words
  (was 256): 160-240 words 1.03-1.14 -> 0.98-1.09 of GMP's time, 960-1344 1.05-1.16 -> 1.04-1.10.
  A Karatsuba level over the basecase calls the kernels directly (no recursive dispatch, |a1 - a0|
  in one comparison and one pass; AArch64): its own cost 65-72 -> 51-55 ns at 14-22 words; mul 16-128
  0.97-0.98 of the time, div / mod / Parse / ToString 128-4096 0.985-0.99.
  The Toom-6 interpolation's exact divisions in pairs, two independent chains in one pass, the
  high word of q·d by two 32x32 products (x of the even part without u: 4097u + 272v = 272·A1 +
  85·45u): products 144-832 words 0.98-0.985 of the time, 896-1344 0.96-0.97.
  Balanced products below 2560 words take the NTT only on a power-of-two transform filled to 5/6
  (the 3·2^a ones lose to Toom-6 even filled): 1408 words 1.18 -> 1.09 of GMP's time, 1728-1792
  1.05 -> 0.98-1.01, 2304-2432 1.14-1.20 -> 1.09-1.11.
  Toom-8 from 768 words (15 products of an eighth, the interpolation's exact divisions in
  independent pairs): 768-896 words 0.96-0.99 of the time, 1152-1664 0.90-0.97, 2112-2496
  0.92-0.955; against GMP 1408-1472 1.09-1.15 -> 1.02-1.04, 2112-2496 1.06-1.11 -> 1.0-1.03.
  The Karatsuba levels below Toom-3 all call the kernels directly, |a1 - a0| of an odd length
  without the zero-padded copy: products of odd lengths 13-161 words 0.975-0.995 of the time. Toom-3
  from 68 words (was 80): 68-80 words 0.96-0.99 of the time. Both differences of a Karatsuba level in one
  kernel call (KaraDiff), the API's products below Toom-3 straight to the Karatsuba levels:
  12-24 words 0.95-0.98 of the time (against GMP 14-22 1.03-1.06 -> 1.00-1.02), 25-60 0.98-0.99.
  The Toom-8 evaluation: a sum of four shifted parts in one pass (Sum4Lsh: the three shifted
  operands three carry chains, were three passes), the odd part's factor and the pair ± in one
  (AddSubLsh): the evaluation 0.75 of the time, products 768-1664 and 2112-2496 words 0.99-0.995.
  The Toom-6 evaluation the same way (Sum3Lsh): 0.80-0.84 of the time, products 160-736 words
  0.99-0.995.
  Toom-8 then from 384 words (was 768): products 384-736 words 0.94-0.98 of the time, squares
  0.95-0.99 (against GMP 384-448 1.05-1.07 -> 0.99-1.01, 640 1.07 -> 1.03).
  Squares: the AArch64 square kernel at the multiplier's limit (6.9 cycles a word product, were
  7.3-7.6: the doubling and the diagonal in one pass, the first row written, not added - .NET
  too), against GMP's kernel 2-4 words 0.82-0.96, 6-16 1.00 (were 1.08-1.14); the Karatsuba
  square from 16 words (was 24), the NTT for squares on N1 only from 2048 words (filled) and from
  2816 always: squares against GMP 16-768 words 1.08-1.24 -> 0.97-1.07, 1024 1.24 -> 1.12, 1792
  1.13 -> 1.05, 2560 1.15 -> 1.02.
  The NTT wrap (C++, narrow ARM64 cores): a balanced product of N words at most a quarter above
  a power of two m (from 4096 words; 3/16 from 32768), whose plain transform would be 3·2^a, as
  the cyclic NTT on m words (a transform it fills) plus the low N - m words by the short product
  (Mulders' low half, a square's two cross terms now one): N1 against GMP, products 2112-2560
  words 0.99-1.06 -> 0.84-0.91, 4160-4608 1.53 / 1.36 -> 0.94 / 1.01, 8448 1.10 -> 0.71, 9216
  1.35 -> 1.04; squares 2112-2560 1.03-1.04 -> 0.94-0.99, 4160-4608 1.80 / 1.55 -> 1.18 / 1.17,
  8448 1.35 -> 0.91, 9216 1.50 -> 1.20. A Multiply from inside another (the wrap's low product)
  takes its own scratch, not the thread's. Squares on narrow ARM64 cores with their own Toom-3
  / Toom-4 thresholds (96 / 144, the products' 68 / 96): N1 squares of 72-88 words 0.93-0.97 of
  the time (against GMP 1.09-1.13 -> 1.01-1.10), 1024 1.115 -> 1.08-1.10. The Karatsuba square
  on AArch64 straight on the kernels below its Toom-3 (SqrDirect, as KaraDirect for products: no
  dispatch a level, |a1 - a0| by KaraDiff, the middle by KaraMidSub): N1 squares of 16-96 words
  0.91-0.98 of the time (against GMP 16 0.99 -> 0.91, 32 and 64 0.99 -> 0.93, 20-96 1.02-1.07 ->
  0.98-1.03), 768-1024 0.96-0.97 (1024 1.09 -> 1.06).
  Newton division (C++, narrow ARM64): a block's q̂·B' modulo β^m - 1 on the largest cyclic
  length below n when the rest, n - m + 3 words, is at most 30% of n (WrapLowPercent), those low
  words by the short product, B' folded once; the residues' CRT for any number of low words.
  Neoverse-N1 a / b against GMP: 1088-1216 words 1.15-1.22 -> 1.02-1.05, 1280 1.09 -> 0.99,
  1344 1.10 -> 1.02, 2176-2560 1.08-1.24 -> 1.00-1.08, 4352-4608 1.14-1.21 -> 1.07-1.10.
  The quotient alone (a / b) on narrow ARM64 cores: Burnikel–Ziegler's quotient from 160 words
  (QuotientFrom, was 224: the kernel's approximate quotient lost from 160 there), split from 64
  quotient words (QuotientSplitFrom, was 32): N1 against GMP, 2N / N 160-272 words 1.05-1.17 ->
  1.03-1.13 (192 1.17 -> 1.07), 3N / N 112-136 0.97-1.02 -> 0.83-0.93.
  Newton division for a long quotient (twice the divisor and more) from 768 divisor words on
  narrow ARM64 cores (LongQuotientThreshold, was 1024): N1 against GMP, 3N / N a / b 792-936
  words 1.24-1.36 -> 1.14-1.21; 4N / N 768-896 0.76-0.82 of the time. A long quotient in blocks of half the
  divisor there (LongSplit 2, was 1: a reciprocal of half the length): 3N / N a / b 792-2048
  words 1.11-1.30 -> 0.95-1.10 (1120 1.27 -> 1.01, 1216 1.30 -> 1.06). With that, a long quotient through
  Newton from 512 divisor words (was 768 here): 3N / N a / b 704-736 1.27 -> 1.15-1.18, 512-640
  0.96-0.98 of the time; 4N / N 576-736 1.24-1.37 -> 1.14-1.18.
  The high half (MultiplyHigh) by the full product from 2048 words on narrow ARM64 cores where
  that sits on a cheap NTT (the wrap, or a power-of-two transform filled to 4/5; MulHiFullFrom):
  the short product's pieces land on worse transforms there (N1: 1.09-1.49 of the full one).
  Newton's q̂ and reciprocal with it, N1 2N / N against GMP: 4096 words 1.02 -> 0.97, 6888 1.16
  -> 1.08, 8192 1.11 -> 0.98, 13776 1.15 -> 1.02, 16384 1.01 -> 0.83 (a % b alike).
  The truncated transform (C++, AArch64 narrow cores; NttTft, NttTftBlocks): a product on j
  eighths or sixteenths of a power-of-two transform where that is shorter than 2^a / 3·2^a (not
  15/16) - van der Hoeven's TFT over blocks: the top levels here, a level at a time over whole
  blocks, the blocks' transforms by the kernels; the inverse by the mixed butterflies. The NTT
  rules count its length (balanced products against Toom from 1664 words, squares not); the wrap
  for products from 8192 words only to 9/8 above a power of two. N1 against GMP: products 2656
  words 1.01 -> 0.91, 3152 0.99 -> 0.90, 5312 1.25 -> 1.13, 6320 1.02 -> 0.92, 10624 1.08 ->
  0.95, 12640 0.97 -> 0.87; squares 3152 1.32 -> 1.24, 5312 1.40 -> 1.33, 6320 1.21 -> 1.14,
  12640 1.21 -> 1.07. Its inverse unnormalized (the coefficients L times, scaled once at the
  end): a sub-tree with all its values goes to the kernels' inverse at once (it went down level
  by level here), a pair with both outputs wanted is one product (was three): the transform's
  time 4-6% less; N1 against GMP: products 2656 0.90 -> 0.86, 3152 0.90 -> 0.86, 5312 1.11 ->
  1.07, 6320 0.91 -> 0.87, 10624 0.95 -> 0.92, 12640 0.87 -> 0.82; squares 3152 1.24 -> 1.16,
  5312 1.33 -> 1.26, 6320 1.12 -> 1.06, 10624 1.17 -> 1.12, 13776 1.15 -> 1.09.
  The NTT's Chinese remainder in passes (AArch64, C++ and .NET 8+): Garner's v2, v3
  four digits a step in NEON (it was a digit at a time, a long chain of products: about a fifth
  of a square's time), then the value V1 + p1·(V2 + p2·V3) of the digit strings as numbers - two
  products by a word below 2^32 (MulSmall) and two additions. Every NTT product 8-13% less; N1
  against GMP: products 2048 words 0.84 -> 0.76, 5312 1.07 -> 0.97, 5792 1.09 -> 0.99, 11584 1.13
  -> 1.02, 16384 0.79 -> 0.71; squares 2048 1.00 -> 0.85, 2896 1.22 -> 1.07, 3152 1.16 -> 1.00,
  5312 1.25 -> 1.09, 11584 1.30 -> 1.16, 16384 0.97 -> 0.84; 2N / N a / b 4096 0.97 -> 0.88,
  10624 1.16 -> 1.09, 16384 0.83 -> 0.74; up to 262144 words products 5-9% less, squares 8-13%.
  .NET (AdvSimd; netstandard2.0 keeps the kernel), N1: products 896-2048 words 9-11% less,
  squares 11-14%, 4096-16384 5-9% / 7-11%, a / b 6-10%. Cortex-X1 (C++; a wide multiplier, the
  old chain cost less there): products and squares 1-5% less up to 46336 words, even above.
  With it the NTT earlier on narrow cores: the truncated
  transform for balanced products from 1280 words (NttTftWorthFrom, was 1664), for squares from
  1344 (SqrNttTftFrom; they had none), squares on a filled power-of-two transform from 1024
  (SqrNttFrom, was 2048); N1 against GMP: products 1328 0.93 -> 0.90, 1584 0.99 -> 0.88; squares
  1584 1.01 -> 0.95, 1728 1.00 -> 0.89, 1872 1.03 -> 0.92, 2656 1.05 -> 0.88.
  The NTT wrap with the truncated transform (squares too): below m = 8192 to 19/16 above the
  power of two, from it below 9/8 (was 5/4 for squares and below 8192); N1 against GMP, squares
  4864 x 2 = 1.19·m 1.12 -> 1.10, 5120 1.19 -> 1.01, 10240 1.17 -> 0.97, 9216 1.03 -> 1.01;
  products 2560 0.82 -> 0.73, 4608 0.92 -> 0.88, 9216 0.93 -> 0.89.
  Newton division's high halves (q̂, the reciprocal's Ih·e by MultiplyHigh) only below 3072 words
  (HighHalvesBelow; above, the full product's NTT costs less): N1, 2N / N a / b against GMP, 10624
  words 1.10 -> 1.02, 11584 1.07 -> 1.01.
  Wide ARM64 cores (Cortex-X1; C++): the truncated transform from 12288 digits (NttTft; below it
  the fill rule took the NTT where the Toom levels win), Newton division from 1216 words (was
  5800) with the narrow cores' cyclic products from 724, CyclicFullFrom, high halves and the
  wrap below n. The wrap below n (WrapLowPercent) everywhere only where the plain cyclic length
  is filled below 7/8 (n = 1.41·2^a on 3·2^a lost). X1 against GMP: products 3440 words 1.01 ->
  0.89, 4864 1.39 -> 1.13, 9744 1.17 -> 0.93, 19488 1.12 -> 0.85, 38960 1.12 -> 0.90; squares
  4864 1.57 -> 1.22, 9744 1.35 -> 1.05, 38960 1.28 -> 1.05; 2N / N a / b 2048 1.15 -> 1.01, 2896
  1.34 -> 1.16, 4096 1.28 -> 1.05, 5792 1.47 -> 1.16, 9744 1.27 -> 1.05, 19488 1.23 -> 1.04.
  N1 (the wrap's fill): a / b 5792 0.93 -> 0.89, 11584 1.03 -> 0.97, 23168 1.09 -> 1.02, 46336
  1.09 -> 1.04.
  The NTT's radix-3 level (3·2^a) as the prime-factor map (AArch64, C++ and .NET): 3 and 2^a
  coprime, so the cyclic convolution of 3·2^a is the 2-D one of 3 x 2^a - in place of the
  twiddles w^j, w^2j made as the loop went (a chain of Montgomery products), a cube root of unity
  ω^(s·c), period 3 in the column, kept in registers (Shoup's form): one product a value, the
  level 1.55 -> 0.75 ns a value forward, 1.88 -> 0.91 inverse (Neoverse-N1); a 3·2^a transform's
  product 7-11% less, now 1.03 of a 2^a one per L·log L (was 1.15). Against GMP, N1: products
  2896 words 0.81 -> 0.72, 5792 0.99 -> 0.88, 11584 1.04 -> 0.92, 23168 1.06 -> 0.96, 46336
  0.94 -> 0.86; squares 2896 1.07 -> 0.96, 5792 1.13 -> 1.03, 11584 1.16 -> 1.07, 23168 1.15
  -> 1.07, 46336 1.07 -> 0.99; a / b 11584 0.98 -> 0.90, 23168 1.05 -> 0.93, 46336 1.06 -> 0.96.
  Cortex-X1: products 2896 1.12 -> 1.00, 5792 1.19 -> 1.07, 11584 1.17 -> 1.05, 23168 1.08 ->
  1.00, 46336 0.99 -> 0.92; squares 2896 1.28 -> 1.13, 5792 1.32 -> 1.17, 11584 1.31 -> 1.18,
  23168 1.24 -> 1.08; a / b 11584 1.18 -> 1.05, 46336 1.19 -> 1.05.
  The same map in NttAvx2.asm (x64, x86; C++ and .NET): ω^c, ω^2c of the three phases (8
  columns a vector, 8 mod 3 = 2: the phases 0, 2, 1) read from twenty constant vectors in
  Montgomery form, three products a vector (were five and two for the twiddles' q, a chain from
  step to step). Zen 3, the NTT product of 3·2^a: 768-6144 words 4-7% less (squares 3-5%),
  12288-24576 2-5%; now as a 2^a one per L·log L (was 1.06 of it).
  The NTT's inverse levels lazy (AArch64, C++ and .NET): a DIT butterfly reduces u on the way
  in and leaves u ± v·w in [0, 4p) (two reductions on the outputs, on the chain after the
  product, made a level 1.4 times as long); the inverse's first level (w = 1) no reduction at
  all; the consumers take [0, 4p) (Scale, R3PfaDit reduces y0, the truncated transform's pairs
  reduce A). The forward and the last three levels without the register moves. Neoverse-N1,
  ns a value: two inverse levels 1.02 -> 0.73, the last three 1.40 -> 0.92 (forward 1.22 ->
  1.12, two levels 0.67 -> 0.61): every NTT product 10-15% less. Against GMP, N1: products 2048
  words 0.75 -> 0.66, 4096 0.82 -> 0.70, 8192 0.69 -> 0.59, 11584 0.95 -> 0.82, 23168 0.96 ->
  0.83; squares 2048 0.83 -> 0.72, 4096 0.95 -> 0.82, 4864 1.08 -> 0.95, 8192 0.82 -> 0.67,
  11584 1.06 -> 0.91, 23168 1.08 -> 0.91; a / b 4096 0.88 -> 0.78, 11584 0.90 -> 0.77.
  Cortex-X1: products 2048 0.99 -> 0.86, 4096 0.91 -> 0.79, 4864 1.09 -> 0.95, 11584 1.04 ->
  0.92, 23168 1.00 -> 0.86; squares 2048 1.05 -> 0.87, 2896 1.12 -> 0.98, 4864 1.23 -> 1.08,
  11584 1.18 -> 1.00, 23168 1.07 -> 0.97; a / b 6896 1.01 -> 0.90, 13776 1.02 -> 0.91.
  The same in NttAvx2.asm (x64, x86; C++ and .NET): Dit1 one reduction (was two), Dit2 four
  (eight), Dit3 two (six), R3PfaDit reduces y0. Zen 3, NTT products 768-2048 words 1-5% less,
  4096-32768 4-10% (squares 2-10%).
  ARM64 thresholds again with the NTT a third cheaper: a balanced product below NttBalancedFrom
  takes a 3·2^a transform filled to 5/6 too (was a power of two only); N1 the NTT and the
  squares' from 896 (were 1024), the TFT from 1024 (1280, 1344); wide cores (Cortex-X1) the
  narrow ones' rules - the NTT from 1536 (was 4096), always from 2560 / 2816, the TFT from 1792,
  the wrap from 4096. N1 against GMP: products 912 words 1.03 -> 0.93, 1072 1.01 -> 0.92, 1520
  1.01 -> 0.77; squares 912 1.07 -> 1.01, 1280 1.02 -> 0.87, 1520 1.03 -> 0.81. X1: products
  1824 1.09 -> 1.00, 2176 1.09 -> 0.86, 3648 1.07 -> 0.84, 4352 1.02 -> 0.87; squares 2176 1.11
  -> 0.83, 3648 1.22 -> 0.95, 4352 1.13 -> 0.95; ToString 4096 0.97 -> 0.91.
- **Added - the newer C++ thresholds in the tuning profile** (docs/TUNING.md): `ntttftworth`,
  `sqrntt`, `sqrntttft`, `sqrnttbalanced`, `nttwrap`, `ntttft`, `ntttftblocks`, `sqrtoom3`,
  `sqrtoom4`, `mulhifull`, `cyclicfull`, `highhalvesbelow`, `wraplow`, `longsplit`; `fullint_tune`
  measures the balanced products' and the squares' NTT rules and the wrap where they are on
  (ARM64) - the truncated transform's between the powers of two, the wrap at 1.125·2^a.
- **Changed - the short products on the NTT:** MultiplyLow and MultiplyHigh from where the NTT
  starts are the full product (MulLoFullFrom, MulHiFullFrom: narrow ARM64 and x64 with AVX2 1024
  words, wide ARM64 2048, x86 with AVX2 256; .NET MultiplyLow alike) - the short one's pieces
  (0.7n and two of 0.3n) cost 1.05-1.65 of the whole there on N1, X1 and Zen 3 (x86 1.0-2.3).
  The high half's old rule (only where the full product sat on a cheap NTT, N1 only) gone.
  Neoverse-N1 a / b 3072-6144 words 3-5% less; X1, x64 within noise.
- **Changed - Newton division's blocks share their factors' transforms** (C++ and .NET): from two
  full quotient blocks (ShareFrom; `share` in both tuners) B''s transform for the cyclic q̂·B' and
  I's for q̂ = X·I (where the plain transform is filled to 5/6) are made once, as a prepared
  divisor's - each later block's products a forward transform fewer. 2N / N against GMP:
  Neoverse-N1 a / b 1024-65536 words 0.91-0.59 -> 0.86-0.56 (4-7% less), a % b 7-10% less;
  Cortex-X1 a / b 1-3%, a % b 3-8%; Zen 3 a % b 2-4% from 16384, a / b within noise.
- **Changed - Toom-8 on wide ARM64 cores** (C++): from 768 words (was off; narrow cores keep 384).
  Cortex-X1 against GMP: products 816-1632 words 1.01-1.08 -> 0.93-1.02 (976 1.08 -> 1.00, 1056
  1.07 -> 0.97), squares 2-7% less; division within noise.
- **Changed - Newton division in three blocks below Split3Below** (C++ wide ARM64 cores 3072;
  `split3below` in both tuners, .NET 0): a reciprocal of a third, n / 3's products sitting
  better on the transforms. Cortex-X1 2N / N a / b against GMP: 1440-1872 words 4-11% less (1712
  1.11 -> 0.99), 2224-2656 5-6% less; 2048 6% more (its halves fill their transforms).
- **Changed - Newton division in three blocks just above a power of two** (C++ ARM64: a divisor
  above 2^a by at most Split3Above = 50% of it; `split3above` in both tuners, .NET 0): n / 2 just
  over 2^(a-1) fills its transforms poorly, n / 3 below it well; a power of two keeps two blocks
  (Split3Below's too: Cortex-X1 2048 back to 0.94). Neoverse-N1 2N / N a / b against GMP, two
  runs: 1120 0.99-1.02 -> 0.88-0.90, 2240 0.955 -> 0.83-0.85, 4464 0.85 -> 0.75, 8928 0.83 ->
  0.71-0.73, 17872 0.81 -> 0.71, 35728 0.81 -> 0.68-0.72; a few sizes within noise or up to 1%
  more (4864, 5312, 10624). Cortex-X1: 4352 1.01 -> 0.95-0.96, 8688 0.98-1.00 -> 0.88, 12288
  0.78-0.80 -> 0.75-0.78, 17376 0.92-0.94 -> 0.84-0.87, 24576 0.79 -> 0.75-0.77.
- **Changed - the long division's pass on wide ARM64 cores** (C++ and .NET; arm64/Div.s, the
  `_recipl` entries): a step multiplies the divisor by the corrected quotient word, no divisor
  added back through the ALUs - three ALU operations a word fewer where the ALUs, not the
  multiplier, are the limit (narrow cores keep the other: Neoverse-N1 1.05-1.10 of the time at
  4-12 words). Cortex-X1, of the time: 2N / N Div 0.76-0.82 at 24-192 words, Quotient 0.79-0.88,
  Burnikel–Ziegler 384-1024 0.95-0.96; against GMP a / b 16-48 words 1.04-1.11 -> 0.91-0.98,
  64-208 1.10-1.16 -> 0.85-0.93, 432-1216 1.07-1.15 -> 0.99-1.08.
  With it the kernel keeps a / b up to 368 divisor words there (BurnikelZiegler::QuotientFrom, was
  224): 224 1.035 -> 0.92, 256 1.06 -> 0.97, 304 1.10 -> 1.04, 352 1.10 -> 1.08.
- **Changed - products on wide ARM64 cores re-tuned** (C++; set on Cortex-X1 before the newer
  passes): Karatsuba from 20 words (was 24), Toom-6 from 288 (was 512), the square's Karatsuba
  level from 40 (was 48). Cortex-X1 against GMP, medians of three: products 304 words 1.03 ->
  0.96, 336-464 1.04-1.08 -> 0.97-1.02, 160 1.05 -> 1.00; squares 304-512 1.05-1.10 ->
  1.00-1.06; a / b 2N / N 656-944 1.03-1.09 -> 1.02-1.05.
  Squares there on their own Toom-3 / Toom-4 thresholds, 256 / 320 (were the products' 192 /
  256): 192-208 words 1.04-1.06 -> 0.99-1.01, 272 1.02 -> 0.99. A squares' own Toom-6 threshold
  too (`SqrToom6Threshold`, `sqrtoom6`; 0, as the products: from 384-640 it lost up to 8%).
- **Changed - division on ARM64 (C++; the kernels .NET too):** a step's multiply-subtract pass
  starts from the 3-by-2 estimate's first quotient (the correction by one added through the ALUs,
  the multiplier no longer idle while it goes through); the approximate quotient (a / b) keeps
  one word of the divisor fewer a step (the error still below the guard word's ±1); a first
  window below twice the divisor by a comparison. Burnikel–Ziegler from 64 words on narrow cores
  (were 96). Neoverse-N1 against GMP: a / b 8-32 words 1.14-1.19 -> 1.07-1.09, 256 1.17 -> 1.08;
  a % b 4-16 words 0.83-1.0, 64 1.19 -> 1.08.
  C++ a / b by the kernel (all platforms): the approximate quotient straight into the result's
  buffer (its guard word one word past it), no clearing first: Neoverse-N1 0.97 of the time at
  4-16 words, 0.98-0.99 at 24-64 (against GMP 8-16 words 1.08-1.09 -> 1.04-1.06).
- **Changed - Newton division (.NET and C++, all platforms):** the products taken modulo β^m - 1
  (q̂·B' of a block, D·Ih of the reciprocal) need m words for the value's own length, not two or
  three more: the low words apart (modulo β^3) give the value back with the residue. The cyclic
  transforms come in 2^a and 3·2^a words, so a power-of-two divisor no longer goes to a transform
  half as long again (4096 words: 6144, the full product's length). Neoverse-N1 against GMP: a / b
  at 4096 words 1.19 -> 0.97, a % b 1.26 -> 0.96; 16384: 1.07 -> 0.88, 1.13 -> 0.88. x64 (Zen 3):
  a / b and a % b 0.80-0.86 of the time at 4096-16384 words. On narrow ARM64 cores (C++) Newton
  from 1024 words (were 2048): N1 at 1024 a / b 1.16 -> 1.12 of GMP's time, a % b 1.16 -> 1.08.
  Then (C++, narrow ARM64 cores) q̂ of a block and the reciprocal's correction by the high half
  of the product alone (Mulders' short product mirrored: 0.87-0.93 of the full product's time at
  64-1024 words), the reciprocal's D·Ih cyclic below 724 words too where it fills the transform
  to 7/8: N1 a / b at 1024 words 1.10 -> 1.00 of GMP's time, 1536 1.10 -> 1.06.
- **Changed - short a / b (C++):** the quotient alone and the division with a remainder are
  built apart (`divRemT<false>` / `<true>`), the kernel's approximate quotient inline in the
  first (a call of its own cost about 5 ns); on ARM64 the quotient alone from 3 divisor words
  (was 8). a / b 2N / N against GMP, medians: Neoverse-N1 4 words 0.95 -> 0.89 (into a result
  1.12 -> 1.07), 8 1.06 -> 1.03 (1.12 -> 1.09), 16 1.08 -> 1.06 into a result, 5-7 words
  1.33-1.37 -> 1.15; Cortex-X1 4 0.61 -> 0.57 (1.03 -> 0.98), 8 1.04 -> 1.01 into a result,
  5-7 1.10-1.18 -> 1.03-1.04; x64 into a result 4 0.77 -> 0.69, 8 0.87 -> 0.82. a % b within
  noise but N1 at 4 words (0.84 -> 0.87).

## 1.0.0-preview.1

The first public version: the .NET package `FullInt` on nuget.org and the C++ library from this
repository (tag `v1.0.0-preview.1`).

- **.NET:** `FullNumerics.FullInt`, an alternative to `System.Numerics.BigInteger` with the same
  API (operators, `Parse` / `ToString` with the D / X / B formats, bytes, 64-bit words, conversions,
  System.Text.Json, generic math on .NET 7+) and in-place arithmetic (`FullInt.Add(result, a, b)`
  and its siblings). Builds: `net8.0` and `netstandard2.0` (.NET Framework 4.6.1+, Mono, Unity).
- **Native kernels in the package:** win-x64, win-x86, linux-x64, linux-arm64, linux-arm (ARMv7);
  every other platform (macOS, Windows ARM64, iOS, Android, WebAssembly) runs the managed core -
  the same results, slower. CI installs and checks the package on Windows x64 / x86 / ARM64, Linux
  x64 / ARM64 / ARMv7, macOS (Apple Silicon, Intel) and in an iOS app on the iOS simulator.
- **C++:** `fullnumerics::FullInt` on the same kernels (Windows x64 / x86, Linux x64, ARM64, ARMv7;
  macOS on Apple Silicon builds and passes its tests); `find_package`, `add_subdirectory`,
  `FetchContent`.
- **Algorithms:** Karatsuba, Toom-3 / 4 / 6, NTT (AVX2 on x86, NEON on ARM), Schönhage–Strassen;
  Burnikel–Ziegler and Newton division; divide-and-conquer decimal conversion.
- **Speed** (docs/benchmarks/2026-11-27-all-platforms.md): .NET 10 on x64 1.1-97x `BigInteger`;
  C++ at or ahead of GMP 6.3 on x64 and x86 in almost every cell.
- **Known gaps:** on ARM64 the C++ division and `ToString` take 1.1-1.5x GMP's time; on 32-bit ARM
  .NET operations on 1-8 words are slower than `BigInteger` (the runtime's 8-byte-aligned array
  allocation there).
