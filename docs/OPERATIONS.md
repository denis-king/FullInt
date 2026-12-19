# Operations

The public surface of `FullNumerics.FullInt` (C#). The engine, the cores and the algorithms are internal. The C++ `fullnumerics::FullInt` follows the same rules (see the notes at the end). The same members on every target framework (`netstandard2.0` and `net8.0`); only the generic-math interfaces and the .NET 7 types (`Int128`, `UInt128`, `Half`) need .NET 7+.

## Coming from `BigInteger`

`FullInt` has `BigInteger`'s members, names and results: replacing the type keeps code compiling. Where they differ:

- **`FullInt` is a class, `BigInteger` a struct.** `default(FullInt)`, an unassigned field and the elements of `new FullInt[n]` are `null`, not 0 - fill arrays and initialize fields (`FullInt.Zero`). `==` / `!=` take `null` (a `null` is equal only to `null`).
- **It is mutable through the in-place API** (`FullInt.Add(result, a, b)`). Methods and operators never hand back an argument object (`Max`, `Min`, `Abs`, `Clamp`, `+a` return copies, which share the storage until one is written), so writing into a result cannot change a value elsewhere.
- **`IsNegative` is also an instance property.** The static `FullInt.IsNegative(x)` comes from a C# 14 extension (`FullIntStatics`); with an older compiler use `x.IsNegative` (generic code goes through `INumberBase` anyway).
- **`ToString(null)` is ambiguous** between `ToString(string?)` and `ToString(IFormatProvider?)`, as with `BigInteger`: write `ToString()` or cast the `null`.
- **`Parse(string)` also reads `"0x1F"`** (hexadecimal); `BigInteger.Parse` rejects it. `Parse(string, NumberStyles)` follows `BigInteger` strictly.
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
| Text | `FullInt.Parse("-123")`, `FullInt.TryParse(s, out x)` | See [Parsing](#parsing) |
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

`FullInt.Parse(string)` throws `FormatException` for invalid text; `TryParse` returns false.

| Input | Read as |
|---|---|
| White space around | ignored |
| `-` or `+` in front | the sign |
| `0x…` / `0X…` | hexadecimal |
| leading zeros | decimal (`"017"` is 17), as `BigInteger.Parse` |
| digits `0-9` | decimal |

Anything else (empty text, a lone sign, other characters, fractions, exponents) is an error.

## Formatting

`FullInt` is `IFormattable`, so the formats work in `string.Format` and interpolation (`$"{x:X}"`).

| Call | Output |
|---|---|
| `x.ToString()`, `"D"`, `null` | Decimal |
| `"X"` / `"x"` | Hexadecimal, upper / lower case |
| `"B"` | Binary |
| A number after the letter (`"D20"`, `"X8"`) | The least number of digits, zeros in front |

A negative value is written as `-` and the digits of the magnitude (not two's complement, unlike `BigInteger`'s `"X"`).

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
| `x.GetBitLength()` | Bits of the shortest two's complement form without the sign bit, as `BigInteger.GetBitLength` |
| System.Text.Json | `FullIntJsonConverter` (applied to the type, .NET 5+): written as a string of decimal digits (`"123"`, safe for readers with double numbers); a string or a number is read |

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
| `Parse` / `TryParse` with `NumberStyles` and a provider | `Integer` (white space, the provider's sign, decimal digits; no octal) and `HexNumber` (two's complement, as `BigInteger`: `"FF"` is −1, `"0FF"` is 255); other styles: `ArgumentException` |
| `TryFormat(Span<char>, …)` | The formats of `ToString` |
| `ToString(IFormatProvider)`, `Parse(string, NumberStyles)`, `TryParse(ReadOnlySpan<char>, out x)` | `BigInteger`'s overloads |

## C++ (`fullnumerics::FullInt`)

The same semantics with C++ conventions: value type (copies are deep, moves are cheap), `^` is XOR, `ToString()` is decimal, `operator<<` on streams. Words: `FullInt::FromWords`, `ToWords` with `WordOrder`; bytes: `FromBytes`, `ToBytes`; `static_cast` to the integer types (`std::overflow_error` out of range), to `double` / `float` (correctly rounded), `FromDouble`, `GetBitLength`, `IsPowerOfTwo()`. Free functions: `Pow`, `Abs`, `DivRem`, `Max`, `Min`, `Clamp` (`std::invalid_argument` when `min > max`), `CopySign`, `MaxMagnitude`, `MinMagnitude`, `Log`, `Log10` (double), `Log2` (`int64_t`). Generic code is templates there: no interfaces needed.

## Planned

The API below is fixed for 1.0 and declared already (C# and C++: the arguments are checked; the bodies come in `1.0.0-preview.3`, until then `NotImplementedException` / `std::logic_error`). The results are integers; the fractional versions (`Sqrt`, `RootN`, `Exp`, ...) belong to the planned FullDecimal.

| Member | Semantics |
|---|---|
| `IntegerSqrt(x)`, `IntegerSqrtRem(x)` | ⌊√x⌋; with the remainder as a `(Root, Remainder)` tuple (C++: an out parameter). `ArgumentOutOfRangeException` for x < 0 |
| `IntegerRoot(x, n)`, `IntegerRootRem(x, n)` | The n-th root truncated toward zero (a negative x for an odd n) |
| `IsPerfectSquare(x)`, `IsPerfectPower(x)` | |
| `GreatestCommonDivisor(a, b)`, `LeastCommonMultiple(a, b)`, `ExtendedGcd(a, b)` | At least 0; `ExtendedGcd` gives `(Gcd, X, Y)` with a·X + b·Y = Gcd |
| `ModPow(value, exponent, modulus)` | As `BigInteger.ModPow`: the sign of `value`; a negative exponent throws |
| `ModInverse(value, modulus)`, `TryModInverse(value, modulus, out x)` | x in [0, \|modulus\|); no inverse: `ArithmeticException` / false |
| `JacobiSymbol(a, n)` | −1, 0 or 1; n odd and positive |
| `Factorial(n)`, `Binomial(n, k)` | |
| `IsProbablePrime(x)`, `IsProbablePrime(x, rounds)`, `NextProbablePrime(x)` | |
| `x.GetDecimalDigitCount()` | The digits of the magnitude (1 for 0) |

Later: `TryFormat` without the string in between; UTF-8 parsing / formatting of its own; `TestBit` / `SetBit` / `ClearBit` / `FlipBit`.
