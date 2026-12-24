# Operations

The public surface of `FullNumerics.FullInt` (C#). The engine, the cores and the algorithms are internal. The C++ `fullnumerics::FullInt` follows the same rules (see the notes at the end). The same members on every target framework (`netstandard2.0` and `net8.0`); only the generic-math interfaces and the .NET 7 types (`Int128`, `UInt128`, `Half`) need .NET 7+.

## Coming from `BigInteger`

`FullInt` has `BigInteger`'s members, names and results, text included (the formats, the number styles, the culture's signs: checked against `BigInteger` in every culture of .NET): replacing the type keeps code compiling and its results. Where they differ:

- **`FullInt` is a class, `BigInteger` a struct.** `default(FullInt)`, an unassigned field and the elements of `new FullInt[n]` are `null`, not 0 - fill arrays and initialize fields (`FullInt.Zero`). `==` / `!=` take `null` (a `null` is equal only to `null`).
- **It is mutable through the in-place API** (`FullInt.Add(result, a, b)`). Methods and operators never hand back an argument object (`Max`, `Min`, `Abs`, `Clamp`, `+a` return copies, which share the storage until one is written), so writing into a result cannot change a value elsewhere.
- **Methods and operators never hand back an argument object,** generic math included (`T.MaxNumber`, `T.CreateChecked` of a `FullInt`).
- **`null`.** Every member given a `null` `FullInt` throws `ArgumentNullException`; equality and order take it as other reference types do (`==`, `Equals`, `CompareTo`; `Compare(null, x)` is -1). `DivRem(null, a, w)`, the remainder by a word with no quotient, takes `null` on purpose.
- **`Equals(object)` is true only for a `FullInt`,** as `BigInteger.Equals(object)` is only for a `BigInteger`: `x.Equals((object)5)` is false. Compare numbers with `==`.
- **`IsNegative` is also an instance property.** The static `FullInt.IsNegative(x)` comes from a C# 14 extension (`FullIntStatics`); with an older compiler use `x.IsNegative` (generic code goes through `INumberBase` anyway).
- **`ToString(null)` is ambiguous** between `ToString(string?)` and `ToString(IFormatProvider?)`, as with `BigInteger`: write `ToString()` or cast the `null`.
- **Text follows .NET 10's `BigInteger` on every target framework** (.NET 8's and .NET Framework's differ in places): `"B"` is the fewest bits of two's complement (`"011"` is 3, `"1"` is −1; .NET 8 pads negative values to 32-bit words), `AllowBinarySpecifier` parses, and a space stands for a no-break group separator (fr-FR). One difference to .NET 10: `AllowBinarySpecifier` with a style other than white space throws `ArgumentException`, as `AllowHexSpecifier` does and as `int.Parse` (.NET 10's `BigInteger` ignores the other styles there).
- **A custom format** (`"#,##0"`, `"0000"`) is formatted by `BigInteger` itself (a conversion first): the result is the same, the speed `BigInteger`'s.
- **No size limit of its own.** `BigInteger` of .NET 9+ throws `OverflowException` past about 2³¹ bits; `FullInt` builds any value the memory holds (`1 << int.MaxValue`, `Pow(2, int.MaxValue)`: 256 MB). The limits are the array's (about 2³¹ words, 2³⁷ bits) and the memory (`OutOfMemoryException`); a caller's buffer that is too short (`TryFormat`, `TryWriteBytes`) gives `false`; a result whose length does not fit those counts gives `OverflowException`.
- **Bit counts of negative values** (`LeadingZeroCount`, `PopCount` of a negative value, `>>>`, the rotations) work on 64-bit words, `BigInteger`'s on 32-bit ones; every arithmetic result is the same.

## Construction

| Source | Example | Result |
|---|---|---|
| Any integer type (implicit) | `FullInt x = -5;`, `FullInt y = ulong.MaxValue;` | `byte`, `sbyte`, `short`, `ushort`, `char`, `int`, `uint`, `long`, `ulong`, `nint`, `nuint` (and `Int128`, `UInt128` on .NET 7+) |
| Floating point, `decimal` | `new FullInt(1.9)`, `new FullInt(2.5m)`, `(FullInt)x` | Truncated toward zero; NaN and the infinities throw `OverflowException` |
| `byte[]` | `new FullInt(bytes)` | As `BigInteger(byte[])`: two's complement, least significant byte first |
| `Complex` (explicit) | `(FullInt)c` | The real part truncated; a non-zero imaginary part throws `OverflowException` |
| Bytes | `new FullInt(bytes, isUnsigned: false, isBigEndian: false)` | As `BigInteger(ReadOnlySpan<byte>, bool, bool)`: two's complement unless `isUnsigned`, least significant byte first unless `isBigEndian`. No bytes: 0. |
| Words | `FullInt.FromWords(words, WordOrder.LeastSignificantFirst, negative)` | The magnitude's 64-bit words in the given order and a sign, like GMP `mpz_import`. The bytes inside a word are the machine's own. No words: 0. |
| `BigInteger` (explicit) | `(FullInt)big` | Exact |
| Text | `FullInt.Parse("-123")`, `FullInt.TryParse(s, out x)`, `FullInt.Parse(s, NumberStyles.HexNumber)` | See [Parsing](#parsing) |
| Copy | `new FullInt(other)` | Shares the storage until either is written by the in-place API (copy on write) |
| Constants | `FullInt.Zero`, `One`, `MinusOne` | A new object each time (a result object may be written in place) |

## Arithmetic

| Operator / method | Semantics |
|---|---|
| `a + b`, `a - b`, `a * b` | Exact |
| `a / b` | **Truncates toward zero**, like C# `/` and `BigInteger.Divide`. `DivideByZeroException` when `b == 0`. |
| `a % b` | The remainder takes **the sign of the dividend**, like C# `%`: `a == (a / b) * b + a % b`. |
| `FullInt.DivRem(a, b, out r)`, `FullInt.DivRem(a, b)` | Both at once (the second as a `(Quotient, Remainder)` tuple) |
| `FullInt.Add(a, b)`, `Subtract`, `Multiply`, `Divide`, `Remainder` | As the operators (`BigInteger`'s static forms) |
| `FullInt.Pow(a, n)` | `n ≥ 0` (`int`); `ArgumentOutOfRangeException` otherwise |
| `-a`, `+a`, `FullInt.Negate(a)`, `FullInt.Abs(a)`, `FullInt.CopySign(a, sign)` | A new value each time (a zero `sign` counts as positive) |
| `FullInt.Log(a)`, `Log(a, base)`, `Log10(a)` | A `double`, approximate, as `BigInteger`: NaN for a negative value, −∞ for 0 |
| `++a`, `--a` | A new value |

Every operator allocates a new result. Zero is never negative.

### In place (GMP style)

`FullInt.Add(result, a, b)`, `Subtract`, `Multiply`, `Divide`, `Remainder`, `ShiftLeft`, `ShiftRight`, `And`, `Or`, `Xor`: `result = a op b`, reusing `result`'s storage when it is long enough (no allocation in a loop). `result` may be `a` or `b`. Storage shared with another object (a copy, an operator's result) is never written.

| Member | Semantics |
|---|---|
| `DivRem(quotient, remainder, a, b)` | Both from one division (truncating, as `/` and `%`); `quotient` and `remainder` must be different objects (`ArgumentException`), either may be `a` or `b` |
| `Multiply(result, a, ulong w)` | `result = a · w`; `result` may be `a` |
| `ulong DivRem(quotient, a, ulong d)` | `quotient = a / d` truncated toward zero (the sign of `a`); returns the remainder's magnitude, \|a\| mod d (the remainder itself has the sign of `a`, as `%`). `quotient` may be `a`, or `null` for the remainder alone (no allocation). `DivideByZeroException` for d = 0 |

C++: the same, with `DivRem(&quotient, a, d)` / `DivRem(nullptr, a, d)`; a signed `w` or `d` (`Multiply(r, a, -5)`) is not turned into 2^64 − |w|: a negative factor takes the general product, a negative divisor throws `std::out_of_range`.

`Divide`, `Remainder` and `DivRem` work in stack or pooled buffers and write the results last: with results long enough from before they allocate nothing (.NET; C++ always wrote into the results).

## Bitwise operations

Semantics of `System.Numerics.BigInteger`: a negative number behaves as an infinitely sign-extended two's complement value.

| Operator | Semantics |
|---|---|
| `a & b`, `a \| b`, `a ^ b` | AND, OR, **XOR** (as for `int` and `BigInteger`; the power is `Pow`) |
| `~a` | `-a - 1` |
| `a << n` | `a · 2ⁿ`; a negative `n` shifts right |
| `a >> n` | Arithmetic shift, rounds toward negative infinity (`-1 >> 100 == -1`); a negative `n` shifts left |

## Comparison and properties

| Member | Semantics |
|---|---|
| `==`, `!=`, `<`, `<=`, `>`, `>=` | Numeric; also against `long` and `ulong` without making a `FullInt` of them |
| `CompareTo`, `Equals` with a `FullInt`, `long` or `ulong`; `FullInt.Compare` | `IComparable<FullInt>`, `IComparable` (sorting works) |
| `Min`, `Max`, `Clamp(value, min, max)`, `MaxMagnitude`, `MinMagnitude` | Copies, not the argument objects. `Clamp`: `ArgumentException` when `min > max`. Equal magnitudes: `MaxMagnitude` gives the positive one, `MinMagnitude` the negative one. |
| `Equals(object)` | `FullInt`, the boxed integer types and `BigInteger` by value |
| `GetHashCode()` | Equal values, equal hashes |
| `Sign`, `IsNegative`, `IsZero`, `IsOne`, `IsEven`, `IsPowerOfTwo` | Properties |
| `FullInt.IsEvenInteger`, `IsOddInteger`, `IsPositive` (true for 0), `IsNegative`, `IsPow2` | Static, as `BigInteger` |

## Parsing

As `BigInteger`: `Parse` throws `FormatException` for invalid text (`OverflowException` for an exponent beyond 999,999,999), `TryParse` returns false and 0. Without a provider the current culture's signs and separators; `Parse(string)` and `TryParse(string, out x)` are `NumberStyles.Integer`.

| Style | Reads |
|---|---|
| `Integer` (the default) | White space around, the culture's sign (`-` too when the culture's sign is a minus-like character, U+2212), decimal digits; leading zeros are decimal (`"017"` is 17) |
| `Number`, `Float`, `Currency`, `Any` and their parts | Group separators, a decimal point, an exponent, parentheses, a trailing sign, the currency symbol, as for `int`; the value must be an integer (`"1.0"` and `"12e3"` are; `"1.5"` is a `FormatException`) |
| `HexNumber` (`AllowHexSpecifier`) | Hexadecimal digits as two's complement: `"FF"` is −1, `"0FF"` 255. No `0x` |
| `AllowBinarySpecifier` (`(NumberStyles)0x400` before .NET 8) | Binary digits as two's complement: `"10"` is −2, `"010"` 2 |

Trailing `'\0'` characters are ignored. An undefined style, or `AllowHexSpecifier` / `AllowBinarySpecifier` with a style other than white space, throws `ArgumentException`.

## Formatting

`FullInt` is `IFormattable`, so the formats work in `string.Format` and interpolation (`$"{x:X}"`). Without a provider the current culture, as `BigInteger` (`ToString()` writes the culture's negative sign); `ToString(CultureInfo.InvariantCulture)` for a fixed form.

| Format | Output |
|---|---|
| `null`, `""`, `"D"`, `"G"`, `"R"` | Decimal; a number after the letter is the least count of digits (`"D20"`; `"G5"` as `"D5"`, as `BigInteger`) |
| `"X"` / `"x"` | Hexadecimal two's complement, the fewest digits that keep the sign: 255 is `"0FF"`, −255 `"F01"`; padded with `0` or `F` (`"X8"`) |
| `"B"` | Binary two's complement the same way: 3 is `"011"`, −1 `"1"` |
| `"N"`, `"F"`, `"C"`, `"P"`, `"E"` | As for `int`, with the culture's separators, groups and patterns (`"E"` rounds half away from zero) |
| Anything else (`"#,##0"`) | A custom format, by `BigInteger` |

## Conversion and serialization

| Call | Semantics |
|---|---|
| `ToByteArray()`, `ToByteArray(isUnsigned, isBigEndian)`, `GetByteCount`, `TryWriteBytes(span, out n, …)` | As `BigInteger`: the fewest bytes; `isUnsigned` on a negative value throws `OverflowException`. The binary format of the number. |
| `ToWords(order)`, `GetWordCount()`, `TryWriteWords(span, out n, order)` | The magnitude's words (the sign is `IsNegative`), like GMP `mpz_export`. Zero is one zero word. |
| `(BigInteger)x` | Exact |
| `(long)x`, `(ulong)x`, `(int)x`, `(uint)x`, `(short)x`, `(ushort)x`, `(sbyte)x`, `(byte)x`, `(char)x`, `(nint)x`, `(nuint)x`, `(Int128)x`, `(UInt128)x` | `OverflowException` when out of range |
| `(double)x`, `(float)x`, `(Half)x` | Rounded to nearest, ties to even (correctly rounded: `BigInteger`'s conversion truncates in places, e.g. 2⁶³ − 1 → 2⁶³ − 1024); beyond the range an infinity |
| `(decimal)x` | `OverflowException` beyond 96 bits |
| `(FullInt)double`, `float`, `Half`, `decimal` | Truncated toward zero; NaN and the infinities throw `OverflowException` |
| `TestBit(x, i)`, `SetBit(x, i)`, `ClearBit(x, i)`, `FlipBit(x, i)` | Bit i (a `long`) in two's complement, as the bitwise operators and GMP's `mpz_tstbit` / `setbit` / `clrbit` / `combit`: a negative value has ones above its highest bit. The three setters return a new value (a copy when the bit is already so; otherwise ±2^i added). A negative index `ArgumentOutOfRangeException`; a result of more than `int.MaxValue` bits `OverflowException`. C++: the same free functions, plus `PopCount` / `TrailingZeroCount` as C# |
| `x.GetBitLength()` | Bits of the shortest two's complement form without the sign bit, as `BigInteger.GetBitLength` |
| System.Text.Json | `FullIntJsonConverter` (applied to the type, .NET 5+): written as a string of decimal digits (`"123"`, safe for readers with double numbers, the invariant culture); a string or a number is read |

## Generic math (.NET 7+)

`FullInt` implements `IBinaryInteger<FullInt>` and `ISignedNumber<FullInt>` (as `BigInteger`), so generic code over `T : INumber<T>` / `IBinaryInteger<T>` takes it: `T.Zero`, `T.One`, `T.Abs`, `T.Clamp`, `T.CreateChecked(x)`, `T.IsEvenInteger`, `>>>`, and so on.

| Member | Semantics |
|---|---|
| `CreateChecked` / `CreateSaturating` / `CreateTruncating` | From every integer type, `Int128`, `UInt128`, `BigInteger`, `double`, `float`, `Half`, `decimal`; to them: checked throws when out of range, saturating clamps, truncating wraps (the low bits of two's complement) |

The members below are on every target framework; on .NET 7+ they also implement the interfaces.

| Member | Semantics |
|---|---|
| `IsPow2`, `Log2`, `PopCount`, `TrailingZeroCount`, `LeadingZeroCount`, `RotateLeft`, `RotateRight`, `>>>` | On the shortest two's complement form in **64-bit words**. `BigInteger` uses 32-bit words, so `LeadingZeroCount`, the bit counts of negative values, `>>>` and the rotations can differ from it; every arithmetic result is the same. |
| `DivRem(a, b)` | A `(Quotient, Remainder)` tuple |
| `Parse` / `TryParse` with `NumberStyles` and a provider, `TryFormat(Span<char>, …)`, `ToString(IFormatProvider)` | See [Parsing](#parsing) and [Formatting](#formatting) |

## C++ (`fullnumerics::FullInt`)

The same semantics with C++ conventions: value type (copies are deep, moves are cheap), `^` is XOR, `ToString()` is decimal, `operator<<` on streams. Words: `FullInt::FromWords`, `ToWords` with `WordOrder`; bytes: `FromBytes`, `ToBytes`; `static_cast` to the integer types (`std::overflow_error` out of range), to `double` / `float` (correctly rounded), `FromDouble`, `GetBitLength`, `IsPowerOfTwo()`. Free functions: `Pow`, `Abs`, `DivRem`, `Max`, `Min`, `Clamp` (`std::invalid_argument` when `min > max`), `CopySign`, `MaxMagnitude`, `MinMagnitude`, `Log`, `Log10` (double), `Log2` (`int64_t`). Generic code is templates there: no interfaces needed.

## Number theory

| Member | Semantics |
|---|---|
| `GreatestCommonDivisor(a, b)` | At least 0, as `BigInteger`; `GreatestCommonDivisor(0, 0)` is 0. Binary on one word, Lehmer's algorithm on longer numbers (cofactors from the top 62 bits; from three words 62-bit ones in two halves of algorithm L on the top 128 bits); from 384 words the half gcd first: the steps from the top half of the bits, recursively, applied by matrix products (to the low parts only: the top parts are reduced already) |
| `LeastCommonMultiple(a, b)` | At least 0; 0 when either is 0 |
| `ExtendedGcd(a, b)` | `(Gcd, X, Y)` with a·X + b·Y = Gcd, Gcd at least 0 (C++: x and y out parameters). Canonical: for b ≠ 0, X in (−m/2, m/2] with m = \|b\| / Gcd; for b = 0, X = sign(a), Y = 0. From 112 words the half gcd, its matrices applied to the cofactor as well; then the half gcd's leaf to the gcd (Lehmer's passes on words, Knuth's algorithm L; Euclid on words at the end, its steps gathered), the column x needs kept as magnitudes; Y from an exact division at the end; one word: Euclid on words |
| `ModInverse(value, modulus)`, `TryModInverse(value, modulus, out x)` | x in [0, \|modulus\|) with value·x ≡ 1; modulus ±1: 0. No inverse: `ArithmeticException` / false (C++: `std::domain_error` / false); modulus 0: `DivideByZeroException` |
| `JacobiSymbol(a, n)` | −1, 0 or 1; `ArgumentOutOfRangeException` unless n is odd and positive (C++: `std::out_of_range`). Along Euclid's remainder sequence (n, a mod n), the symbol followed by the residues mod 8 of each pair (they follow from the quotients alone); the gcd's Lehmer passes, every quotient made sure from the top bits by interval bounds (two halves a pass from three words); from 384 words the half gcd first, the symbol followed along its Euclidean steps by the residues mod 8; on words once n fits in one |
| `IsProbablePrime(x)`, `IsProbablePrime(x, rounds)` | False below 2. Baillie-PSW: trial division by the primes below 1000, a strong test to base 2, a strong Lucas test with Selfridge's parameters (in Montgomery form for moduli as short as ModPow's one-pass loop); no composite is known to pass. Below 2⁶⁴ exact: Miller-Rabin to the seven bases that decide every word. `rounds` adds strong tests to bases from a generator seeded by the value (deterministic, the same in C# and C++) |
| `NextProbablePrime(x)` | The smallest probable prime above x (2 for x < 2). The residues modulo the primes below 1000 moved along by the step: the test runs only on candidates without a small factor |
| `Factorial(n)`, `Binomial(n, k)` | n! (`ArgumentOutOfRangeException` for n < 0) and C(n, k) (0 for k < 0 or k > n; n ≥ 0, any size): balanced product trees over words packed while the product fits; n! with its factors 2 taken out and put back by one shift |
| `IntegerSqrt(x)`, `IntegerSqrtRem(x)` | ⌊√x⌋; with the remainder x − root² as a `(Root, Remainder)` tuple (C++: an out parameter). `ArgumentOutOfRangeException` for x < 0. Zimmermann's recursive square root split by words: the value shifted by an even number of bits to 2k words with the top word at least β/4, the parts and sums copies of words (one division of a half by a quarter and one square of a quarter a level); up to 128 bits the double's root with exact corrections |
| `IntegerRoot(x, n)`, `IntegerRootRem(x, n)` | The n-th root truncated toward zero (a negative x for an odd n), with the remainder x − rootⁿ (the sign of x). `ArgumentOutOfRangeException` for n ≤ 0 or an even root of a negative x. Newton from above with precision doubling (the root of the top part, shifted up) |
| `IsPerfectPower(x)` | x = aᵏ for integers a and k ≥ 2 (0, 1 and −1 too; a negative x needs an odd k). Only prime exponents p, each dividing the multiplicity of 2 and of every prime below 1000 (trial division: a factor once means no); the one candidate a p-th root of the odd part modulo 2ᵏ (2-adic Newton), checked modulo 2⁶¹ − 1 first |
| `IsPerfectSquare(x)` | False for a negative x. The residues modulo 64 and 45045 (9·5·7·11·13) reject all but about one in a hundred non-squares before the root |
| `RoundingMode` | `HalfEven` (= 0, the default), `HalfUp`, `HalfDown` (to the nearest, a tie to the even neighbour / away from zero / toward zero), `Down` (toward zero), `Up` (away from zero, as in Java and the decimal specification; not toward +∞ as in MPFR), `Floor`, `Ceiling`. C++: `enum class RoundingMode` in `<fullnumerics/RoundingMode.h>` |
| `Divide(a, b, mode)`, `Divide(result, a, b, mode)` | The quotient rounded by the mode (`/` and `Divide(a, b)` truncate, as `Down`): the truncated quotient moved one step away from zero when the mode asks; halves by 2·\|remainder\| against \|b\|, no doubled copy |
| `MultiplyByPow10(a, k)`, `MultiplyByPow10(result, a, k)` | a·10^k, k ≥ 0 (`ArgumentOutOfRangeException` otherwise): one word up to 10^19, beyond (a·2^k)·5^k |
| `DivideByPow10(a, k, mode)`, `DivideByPow10(result, a, k, mode)` | a / 10^k rounded by the mode; up to 10^19 by one word, beyond through 10^k (cached below 1024, the last longer one kept); at once when the bit length shows \|a\| < 10^k / 2 (quotient 0, any k up to `int.MaxValue`) |
| `DivideByPow2(a, k, mode)`, `DivideByPow2(result, a, k, mode)` | a / 2^k rounded by the mode (the binary scaling of a float's mantissa; `>>` floors): a shift of the magnitude, the rounding from bit k - 1 and the bits below it, no division |
| `DivRemByPow10(a, k)`, `DivRemByPow10(q, r, a, k)` | The truncated quotient and the remainder (the sign of a), as `DivRem`. C++: `DivRemByPow10(a, k, remainder)` returns the quotient |
| `x.GetDecimalDigitCount()` | The decimal digits of the magnitude, exact (1 for 0; the sign not counted). In integers only: an estimate from the bit length, then the bit length of 10^d, the top 64 bits of 5^d with an error bound, and an exact comparison only when \|x\| is that close to a power of 10. A few nanoseconds; about 25 ns where the top bits leave it open; at a power of 10 itself (or next to it) the exact comparison, linear in the length (about 0.1 ms at 500 000 digits, 5^d of the last long d kept) |
| `ModPow(value, exponent, modulus)` | As `BigInteger.ModPow`: the result has the sign of `value` (`ModPow(-2, 3, 5)` is −3), the sign of `modulus` does not matter, a negative exponent throws `ArgumentOutOfRangeException`, modulus 0 `DivideByZeroException`. A sliding window over the exponent; an odd modulus in Montgomery form (one word: on plain words; a one-pass loop up to 23 words (C++: 21) where the x64 kernel `MontMul.asm` runs, up to 7 (C++: 11) elsewhere; longer: from the multiplication kernels), an even one by multiplication and division |

### GMP's other integer functions

| Member | Meaning (the mpz function it answers) |
|---|---|
| `DivExact(a, b)` | The quotient of an exact division (`mpz_divexact`): b must divide a, else the result is unspecified. The common factors of 2 shifted out; a one-word odd divisor by Hensel's division (one product a word from the low end, no quotient estimate); longer divisors through the quotient-only division |
| `KroneckerSymbol(a, n)` | −1, 0 or 1 for every n (`mpz_kronecker`): the Jacobi symbol extended through (a/2) and (a/−1); (a/0) = 1 for a = ±1 |
| `PrevProbablePrime(x)` | The largest probable prime below x (`mpz_prevprime`), by `IsProbablePrime`'s test; `ArgumentOutOfRangeException` for x ≤ 2 |
| `Fibonacci(n)`, `Lucas(n)` | F(n), L(n) (`mpz_fib_ui`, `mpz_lucnum_ui`) by doubling |
| `Primorial(n)` | The product of the primes up to n (`mpz_primorial_ui`): a sieve, the primes packed into words, a product tree |
| `RemoveFactor(x, f)` | `(Value, Count)`: x / f^Count, Count the largest (`mpz_remove`); powers f^(2^i) up and down, a power of two by a shift. f = 0, ±1 throws. C++: `RemoveFactor(x, f, count)` returns the value |
| `Remainder(a, b, mode)`, `DivRem(a, b, mode)` | The remainder, and the quotient with it, of the division rounded by the mode: `Floor` is `mpz_fdiv_r` / `fdiv_qr`, `Ceiling` `cdiv`, `Down` `tdiv`. C++: `DivRem(a, b, mode, remainder)` returns the quotient |
| `IsDivisible(x, d)` | Whether d divides x (`mpz_divisible_p`); only 0 is divisible by 0. The factors of 2 first, a one-word odd part by the word remainder |
| `HammingDistance(a, b)` | The differing bits in two's complement (`mpz_hamdist`): `long.MaxValue` (C++ `INT64_MAX`) when the signs differ |

Not taken (later, if asked): `powm_sec` (constant time, a promise for cryptography), random numbers, `mfac`, `scan0` / `scan1` from a position.

## Planned

The number theory of 1.0 is complete (the table above). The fractional versions (`Sqrt`, `RootN`, `Exp`, ...) belong to the planned FullDecimal.

Later: `TryFormat` without the string in between; UTF-8 parsing / formatting of its own.
