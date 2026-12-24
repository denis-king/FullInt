# FullDecimal operations

The public surface of `FullNumerics.FullDecimal` (C#, assembly and package `FullDecimal`, on top of FullInt). A value is an integer mantissa (a `FullInt`) and a decimal scale: value = mantissa × 10^(−scale), so `1.50` is 150 with scale 2. The same members on every target framework (`netstandard2.0` and `net8.0`). The C++ `fullnumerics::FullDecimal` follows the same rules (see the notes at the end). Design and decisions: [FULLDECIMAL_DESIGN.md](FULLDECIMAL_DESIGN.md).

## Coming from `decimal`

What stays the same: `FullDecimal` is an immutable struct with value semantics; `default(FullDecimal)` is 0; equality, ordering and the hash go by value (`1.5 == 1.50`, the same hash); trailing zeros are kept (`1.50 + 1` is `2.50`); in the common cases a quotient and a remainder have `decimal`'s scale (`10 / 4` is `2.5`, `1.00 / 1` is `1.00`, `7.50 % 2` is `1.50`); integers convert implicitly, `double` and `float` explicitly; the text follows `decimal`'s formats, `NumberStyles` and cultures. Where they differ:

- **`+ − ×` are exact.** `decimal` rounds every result to 28–29 digits; `FullDecimal` never does, so repeated multiplication grows the mantissa (`x *= 1.05` n times: about 2n digits). Round in loops: `Round`, `RoundToPrecision`, or the rounded `Multiply(a, b, digits, mode)`.
- **The default division gives 19 significant digits** (one word), not 28–29: `1 / 3` is `0.3333333333333333333`. It never rounds left of the point (more digits when the quotient has more integer digits). Pass `digits` for more: `FullDecimal.Divide(1, 3, 28)`.
- **No −0, NaN or Infinity.** Division by zero throws. `decimal`'s negative zero converts to 0 with the same scale.
- **No range limit.** No 7.9 × 10^28, no 28 decimals: the scale ranges over ±(2^30 − 64) (`FullDecimal.MaxScale`) and may be negative (`1E+3` is 1 with scale −3). Only the [resource rule](#resource-rule) bounds the length.
- **A product's scale is the sum of the scales, zero included.** `decimal` caps it at 28 (rounding the product) and loses it on a zero product in places (`0.0000000000000000000000000000m * 0.0000000000000000000000000001m` is `0`).
- **`Round(x, decimals)` gives exactly `decimals` digits after the point**, appending zeros: `Round(1.5, 2)` is `1.50` (`Math.Round(1.5m, 2)` is `1.5`). Negative `decimals` round left of the point (`decimal` throws for `decimals` outside 0..28).
- **The scale of a quotient and of `%` follows the General Decimal Arithmetic rules, not `decimal`'s.** A quotient takes the scale closest to scale(a) − scale(b) that holds it exactly, so a whole quotient may get a negative scale: `100 / 2.5` is `4E+1` (`decimal`: `40`). A remainder has the larger of the two scales even when the dividend is smaller than the divisor: `5 % 7.00` is `5.00` (`decimal`: `5`). The values are equal, only the scale (and so the text) differs; `Round(x, 0)` or `Round(x, decimals)` gives a fixed scale.
- **`%` is exact.** `decimal %` rounds when its intermediate overflows, and on .NET Framework is wrong in the last digits at times.
- **Conversion to `decimal` rounds** half to even to the largest scale ≤ 28 that fits; `OverflowException` above `decimal.MaxValue`.
- **Conversion from `double` gives the shortest decimal that converts back** (`(FullDecimal)(1.0 / 3)` is `0.3333333333333333`, 16 digits; `(decimal)` keeps 15). `FromDoubleExact` gives the exact binary value.
- **Text follows .NET 8/10's `decimal` on every target framework.** .NET Framework's `decimal` differs in places, `FullDecimal` does not: it rejects `"R"`, reads a precision above 99 (`"G100"`) as a custom format, and does not take a space for a no-break group separator (fr-FR) when parsing.
- **`Parse` accepts an exponent by default** (`NumberStyles.Number | NumberStyles.AllowExponent`; `decimal.Parse(string)` uses `NumberStyles.Number` and rejects `"1E+3"`). The scale is as written: `"1.50"` has scale 2, `"1E+3"` scale −3 (`decimal.Parse("1E+3", NumberStyles.Float)` is 1000 with scale 0).
- **Text with more than 28–29 digits is exact** (`decimal.Parse` rounds it).
- **Values outside `decimal`'s range print in scientific form:** a negative scale, or more than 28 zeros after the point (`"1E+3"`, `"1E-29"`). Every value `decimal` can hold prints as `decimal` prints it.
- **Serialization:** `System.Text.Json` writes a string of the invariant text (`"19.90"`, no digit lost in JavaScript) on every target framework; the netstandard2.0 build brings the `System.Text.Json` package. A compact [binary form](#binary-form) keeps value and scale. No `[Serializable]` (BinaryFormatter is obsolete).
- **`Equals(object)` is true only for a `FullDecimal`** (a boxed `decimal` is not equal); `x == 1.5m`, `x < 2` work through the implicit conversions.

## Construction

| Source | Example | Result |
|---|---|---|
| Any integer type (implicit) | `FullDecimal x = -5;` | `sbyte`, `byte`, `short`, `ushort`, `char`, `int`, `uint`, `long`, `ulong`; scale 0 |
| `FullInt` (implicit) | `FullDecimal x = big;` | Scale 0, the value copied; `ArgumentNullException` for `null` |
| `decimal` (implicit) | `FullDecimal x = 1.50m;` | The same value and scale (`1.50`); `-0.00m` gives `0.00` |
| Mantissa and scale | `new FullDecimal(150, 2)`, `new FullDecimal(fullInt, -3)` | mantissa × 10^(−scale) (`long` or `FullInt`, copied); `OverflowException` when \|scale\| > `MaxScale` |
| `double`, `float` (explicit) | `(FullDecimal)0.1` | The shortest decimal that converts back (the closest of the shortest): `0.1`, `1.0 / 3` gives `0.3333333333333333`. The scale is that of .NET's round-trip text: below 10^17 (10^9 for `float`) an integer keeps its zeros (`100.0` gives `100`, `1e16` gives `10000000000000000`), from there the digits keep their own scale (`1e20` gives `1E+20`, scale −20; 2^70 gives `1.1805916207174113E+21`). The same on .NET 8, .NET Framework and in C++. −0 gives 0. NaN and the infinities throw `OverflowException` |
| `FullDecimal.FromDoubleExact(d)` | `FromDoubleExact(0.1)` | The exact value: `0.1000000000000000055511151231257827021181583404541015625` |
| Text | `FullDecimal.Parse("19.99")`, `TryParse(s, out x)` | See [Text](#text) |
| Constants | `FullDecimal.Zero`, `One`, `MinusOne` | Scale 0 |
| `FullDecimal.MaxScale`, `FullDecimal.DefaultDigits` | | 2^30 − 64, the largest scale and the negated smallest; 19, the default precision. Static properties, not constants: a program built against this version does not keep the values |

## Properties

| Member | Semantics |
|---|---|
| `Scale` | value = `Mantissa` × 10^(−`Scale`); negative for `1E+3` |
| `Mantissa` | The integer mantissa with the sign, a new `FullInt` (writing to it does not change the value) |
| `Sign`, `IsZero`, `IsNegative` | −1 / 0 / 1; zero of any scale; below zero |
| `Precision` | The digits of the mantissa, trailing zeros included, 1 for zero (`long`): `1.50` has 3 |
| `StripTrailingZeros()` | The same value without the mantissa's trailing zeros: `1.50` → `1.5`, `100` → `1E+2` (the scale goes below zero), zero → `0` with scale 0 |

## Arithmetic

| Operator / method | Semantics |
|---|---|
| `a + b`, `a - b`, `FullDecimal.Add(a, b)`, `Subtract(a, b)` | Exact; the scale of the result is the larger of the two (`1.5 + 0.25` is `1.75`, `1.50 + 1` is `2.50`) |
| `a * b`, `FullDecimal.Multiply(a, b)` | Exact; the scale is the sum (`1.5 * 1.5` is `2.25`, `2.00 * 3.0` is `6.000`) |
| `-a`, `+a`, `Negate(a)`, `Abs(a)` | The scale kept; zero is never negative |
| `Add(a, b, digits, mode)`, `Subtract(a, b, digits, mode)`, `Multiply(a, b, digits, mode)` | The exact result rounded by the mode to at most `digits` significant digits, as `RoundToPrecision` of it (`Multiply(1.05, 1.05, 3)` is `1.10`). `mode` defaults to `HalfEven`. An addend far below the other's last kept digit costs nothing: `1E+600000000 + 1E-600000000` to 10 digits does not build the exact sum |
| `Max(a, b)`, `Min(a, b)` | By value; `a` when equal (its scale) |

## Division

| Operator / method | Semantics |
|---|---|
| `a / b`, `FullDecimal.Divide(a, b)` | The default precision: max(19, the integer digits of the quotient) significant digits (`FullDecimal.DefaultDigits` = 19), half to even. **Never rounds left of the point**, decided by the value only: `x / 1 == x` and `x / 1.0 == x` for integers of any length (`1E+1000000000 / 1` too: an exact quotient of the mantissas is not widened to its integer digits) |
| `Divide(a, b, digits)`, `Divide(a, b, digits, mode)` (`RoundingMode` or `MidpointRounding`) | Exactly `digits` significant digits by the mode, also left of the point: `Divide(1000, 3, 2)` is `3.3E+2` |
| `FullDecimal.DivRem(a, b)` | A `(Quotient, Remainder)` tuple: the quotient truncated toward zero with scale 0, the remainder a − b·q: `DivRem(7.5, 2)` is `(3, 1.5)` |
| `a % b`, `FullDecimal.Remainder(a, b)` | The remainder of `DivRem`: the sign of the dividend, the larger of the two scales (`-7.5 % 2` is `-1.5`, `7.50 % 2` is `1.50`). Exact, independent of any precision |

A zero divisor throws `DivideByZeroException`. **The scale of a quotient:** the ideal scale is scale(a) − scale(b). A quotient that fits the working precision is exact, at the scale closest to the ideal one that the precision allows: `10 / 4` is `2.5` (ideal 0, raised to 1), `1.00 / 1` is `1.00`, `1 / 8` is `0.125`, `6.0 / 2` is `3.0`. An inexact quotient has the working precision's digits: `2 / 3` is `0.6666666666666666667`. An exact quotient on the explicit path keeps the scale closest to the ideal one that fits `digits` (`Divide(1000, 5, 2)` is `2.0E+2`).

## Roots and the integer power

| Method | Semantics |
|---|---|
| `FullDecimal.Sqrt(x)`, `Cbrt(x)`, `RootN(x, degree)` | The default precision: max(19, the integer digits of the root) significant digits, half to even, never rounded left of the point. **An exact root is always exact**, whatever its length: `Sqrt(x * x) == x`, `Cbrt(x * x * x) == x`, `RootN(x, 1) == x` for every x |
| `Sqrt(x, digits)`, `Sqrt(x, digits, mode)`, the same for `Cbrt` and `RootN(x, degree, digits, mode)` | Exactly `digits` significant digits by the mode (`RoundingMode` or `MidpointRounding`), also left of the point: `Sqrt(99, 1)` is `1E+1` |
| `FullDecimal.Pow(x, n)` (int n) | Exact for n ≥ 0 with scale n · scale(x) (`Pow(1.50, 2)` is `2.2500`, `x^0` is 1, also `0^0`); for n < 0 it is 1 / x^\|n\| by the default division (`Pow(2, -2)` is `0.25`, `Pow(3, -1)` is `0.3333333333333333333`) |
| `Pow(x, n, digits)`, `Pow(x, n, digits, mode)` | The exact power rounded as `RoundToPrecision` for n ≥ 0; `Divide(1, x^\|n\|, digits, mode)` for n < 0 |

**The scale of a root:** the ideal scale is ceil(scale / degree), the General Decimal Arithmetic rule for the square root: `Sqrt(2.25)` is `1.5`, `Sqrt(2.2500)` is `1.50`, `Sqrt(0.09)` is `0.3`, `Sqrt(100E+998)` is `1.0E+500`. An exact root takes the scale closest to the ideal one that the precision allows; an inexact root has the precision's digits (`Sqrt(2)` is `1.414213562373095049`). An odd root of a negative value is negative (`Cbrt(-8)` is `-2`); an even root of a negative value throws. The square root of zero is zero at the ideal scale (`Sqrt(0.00000)` is `0.000`).

## Exponential, logarithms, fractional power

| Method | Semantics |
|---|---|
| `FullDecimal.Exp(x)`, `Log(x)` (natural), `Log10(x)`, `Log2(x)`, `Log(x, newBase)`, `Pow(x, y)` (FullDecimal y) | 19 significant digits, **correctly rounded** half to even, strict (also left of the point: `Exp(100)` is `2.688117141816135448E+43`) |
| `Exp(x, digits)`, `Exp(x, digits, mode)`, the same for `Log10`, `Log2`, `Pow(x, y, digits, mode)`, `Log(x, newBase, digits, mode)`; `Log(x, digits, mode)` | Exactly `digits` significant digits, correctly rounded in every mode (`RoundingMode` or `MidpointRounding`). The natural logarithm has no `(x, digits)` overload: `Log(x, 10)` is the logarithm to base 10 |

**Exact cases:** `Exp(0)` is `1`, `Log(1)` is `0`, `Log10(10^k)` is `k` (`Log10(0.001)` is `-3`), `Log2(2^k)` is `k` (`Log2(0.125)` is `-3`), all at scale 0 (rounded when longer than `digits`); `Log(x, b)` when it is a finite decimal (`Log(8, 4)` is `1.5`, `Log(1000, 100)` is `1.5`). **`Pow(x, y)`:** an integral `y` (also `2.0`) is the integer power; a fractional `y` gives the exact result when there is one, at the scale closest to ceil(y · scale(x)), as the roots: `Pow(4, 0.5)` is `2`, `Pow(4.00, 0.5)` is `2.0`, `Pow(4, 1.5)` is `8`, `Pow(100, -0.5)` is `0.1` (Python's `decimal` pads these to the precision). Otherwise 19 digits: `Pow(2, 0.5)` is `1.414213562373095049`. `0^y` is 0 for y > 0 (scale ceil(y · scale)) and throws for y < 0; `x^0` is 1.

## Trigonometry and constants

| Method | Semantics |
|---|---|
| `Sin`, `Cos`, `Tan` (radians), `Asin`, `Acos`, `Atan`, `Atan2(y, x)`, `Sinh`, `Cosh`, `Tanh`, `Asinh`, `Acosh`, `Atanh` | 19 significant digits, correctly rounded half to even; `(x, digits)`, `(x, digits, mode)` (`RoundingMode` or `MidpointRounding`): exactly `digits` digits, correctly rounded in every mode |
| `FullDecimal.Pi(digits)`, `Pi(digits, mode)`, `E(digits)`, `E(digits, mode)` | π and e to exactly `digits` digits, correctly rounded |

Exact only at the trivial points, at scale 0: `Sin(0)` is `0`, `Cos(0)` is `1`, `Acos(1)` and `Acosh(1)` are `0`, `Atan2(0, x)` is `0` for x ≥ 0 (also `Atan2(0, 0)`, as `Math.Atan2`) and π for x < 0; `Atan2(y, 0)` is ±π/2. Huge arguments of `Sin` / `Cos` / `Tan` are reduced exactly (`Sin(1E+22)` is `-0.8522008497671888018`); tiny ones cost nothing (`Sin(1E-1000, 5, RoundingMode.Down)` is `9.9999E-1001`). `Asin` / `Acos` need |x| ≤ 1, `Acosh` x ≥ 1, `Atanh` |x| < 1 (`ArgumentOutOfRangeException`); `Sinh` / `Cosh` of |x| ≥ 10^10 throw `OverflowException`.

## Rounding

| Method | Semantics |
|---|---|
| `Round(x)`, `Round(x, mode)` | To an integer (scale 0), half to even by default: `Round(2.5)` is `2`, `Round(2.5, MidpointRounding.AwayFromZero)` is `3` |
| `Round(x, decimals)`, `Round(x, decimals, mode)` | To `decimals` digits after the point; the scale of the result is `decimals`: fewer digits are rounded (`Round(2.345, 2)` is `2.34`), more are zeros appended (`Round(1.5, 2)` is `1.50`). Negative `decimals` round left of the point (`Round(1234, -2)` is `1.2E+3`). `OverflowException` when \|decimals\| > `MaxScale` |
| `Truncate(x)`, `Floor(x)`, `Ceiling(x)` | Toward zero, toward −∞, toward +∞; scale 0, as `decimal` (`Truncate(2.50)` is `2`, `Floor(-2.5)` is `-3`) |
| `RoundToPrecision(x, digits)`, `RoundToPrecision(x, digits, mode)` | To at most `digits` significant digits: a value with no more digits is returned unchanged (`1.50` to 5 digits stays `1.50`); otherwise the mantissa has exactly `digits` digits and the scale is lowered, also below zero (`123456` to 2 digits is `1.2E+5`) |

Every `mode` parameter takes a `RoundingMode` or a `MidpointRounding` (`ToEven` → `HalfEven`, `AwayFromZero` → `HalfUp`, `ToZero` → `Down`, `ToNegativeInfinity` → `Floor`, `ToPositiveInfinity` → `Ceiling`; the directed values work from a `netstandard2.0` build running on .NET Core too). Name the mode: a literal `0` fits both enums, so `Sin(x, 5, 0)` does not compile (write `RoundingMode.HalfEven`, or leave the mode out where it defaults).

`RoundingMode` lives in the FullInt assembly (namespace `FullNumerics`), shared with FullInt's rounded division:

| Value | Rounds |
|---|---|
| `HalfEven` (= 0, the default) | To the nearest, a tie to the even neighbour (banker's rounding) |
| `HalfUp` | To the nearest, a tie away from zero |
| `HalfDown` | To the nearest, a tie toward zero |
| `Down` | Toward zero |
| `Up` | Away from zero (Java's meaning; **not** toward +∞) |
| `Floor` | Toward −∞ |
| `Ceiling` | Toward +∞ |

## Comparison and hashing

| Member | Semantics |
|---|---|
| `==`, `!=`, `<`, `<=`, `>`, `>=`, `Compare(a, b)`, `CompareTo` | By value: `1.5 == 1.50`, zeros of any scale are equal. With integers, `FullInt` and `decimal` through the implicit conversions; `x == fullInt` compares by value, and a `null` FullInt equals no FullDecimal (`x == null` is false, `x != null` true). `IComparable<FullDecimal>`, `IComparable` (`null` is below every value; another type throws `ArgumentException`), `IEquatable<FullDecimal>` |
| `Equals(object)` | True only for a `FullDecimal` of the same value |
| `GetHashCode()` | Equal values, equal hashes (`1.5` and `1.50`), whatever the scale and the length; not stable across versions |

Comparison never aligns across a far scale difference: by the sign, then the position of the leading digit, only then digit by digit (`1E-1000000000 < 1E+1000000000` costs nothing).

## Conversions

| Call | Semantics |
|---|---|
| `(long)x`, `(ulong)x`, `(int)x`, `(uint)x`, `(short)x`, `(ushort)x`, `(sbyte)x`, `(byte)x`, `(char)x` | The integer part (truncated toward zero); `OverflowException` when out of range |
| `(FullInt)x` | The integer part, truncated toward zero, a new `FullInt` |
| `(decimal)x` | Exact when `decimal` holds the value (scale 0..28, the mantissa below 2^96); otherwise rounded half to even to the largest scale ≤ 28 that fits (a value too small becomes 0). A negative scale gives scale 0 (`1E+3` → `1000m`). `OverflowException` above `decimal.MaxValue` |
| `(double)x`, `(float)x` | Correctly rounded (to the nearest, ties to even, one rounding, subnormals included); beyond the range ±infinity, below it ±0 |
| `(FullDecimal)d`, `(FullDecimal)f`, `FromDoubleExact(d)` | See [Construction](#construction) |

## Text

`FullDecimal` is `IFormattable` (and `ISpanFormattable` on .NET 8), so the formats work in `string.Format` and interpolation (`$"{x:N2}"`). `ToString()` is `"G"` with the current culture, as `decimal`; `ToString(IFormatProvider)`, `ToString(string)`, `ToString(string, IFormatProvider)`, `TryFormat(Span<char>, out int, ReadOnlySpan<char> format, IFormatProvider)`.

**The stable text form**, promised across versions, is `ToString(CultureInfo.InvariantCulture)`: plain for scale ≥ 0 while the leading digit is at most 28 places after the point (`"1.50"`, `"0.0001"`, `"12"`, `"-0.003"`), scientific otherwise (`"1E+3"`, `"1.20E+4"`, `"1E-29"`, `"0E-40"`). `Parse(s, CultureInfo.InvariantCulture)` gives back the value and the scale. Every `decimal` value prints as `decimal` prints it.

| Format | Output (`decimal`'s rules, .NET 8/10) |
|---|---|
| `null`, `""`, `"G"`, `"R"` | Every digit, trailing zeros kept (`1.50` → `"1.50"`); the stable form's shape |
| `"Gn"` | n significant digits, trailing zeros removed; scientific when the exponent is ≥ n or < −4, the exponent at least two digits (`12345.678` with `"G3"` → `"1.23E+04"`, `0.00001234` with `"G2"` → `"1.2E-05"`) |
| `"G0"` | Every significant digit, trailing zeros removed (`1.50` → `"1.5"`); scientific when the exponent is < −4 or ≥ max(29, the mantissa's digits), so every `decimal` value prints as with `decimal` (`1E+40` → `"1E+40"`) |
| `"F"`, `"N"`, `"C"`, `"P"` | n decimals (`"F2"`, `"N0"`), by default the culture's `NumberFormatInfo`; the culture's separators, groups and patterns |
| `"E"` / `"e"` | Scientific, 6 decimals by default, the exponent at least three digits (`1.50` → `"1.500000E+000"`) |
| `"D"`, `"X"`, `"B"` | `FormatException`, as `decimal` |
| Anything else | A custom format (`"#,##0.00"`, `"0.###E+0"`, sections with `;`, `%`, `‰`, quotes, `\`, scaling by `,`): `decimal`'s rules for every value, inside or outside `decimal`'s range |

Rounding in formats is half away from zero, as `decimal`'s formatting (`0.25` with `"F1"` → `"0.3"`), not the `HalfEven` of the arithmetic. A value that rounds to zero prints without a sign (`-0.001` with `"F2"` → `"0.00"`).

**Parsing:** `Parse` and `TryParse` have `decimal`'s overloads: a `string` or a `ReadOnlySpan<char>`, with a `NumberStyles` and an `IFormatProvider`. Without them `NumberStyles.Number | NumberStyles.AllowExponent` and the current culture. `Parse` throws `FormatException` for invalid text, `OverflowException` when the scale is outside ±`MaxScale`, `ArgumentNullException` for a `null` string; `TryParse` returns false and 0. The scale is as written: `"1.50"` has scale 2, `"1E+3"` scale −3, `"150e-2"` is `1.50`; `"1,234.50"` is 123450 with scale 2 (invariant culture). `AllowHexSpecifier` and `AllowBinarySpecifier` throw `ArgumentException`.

## Resource rule

The length of a result is estimated from the exponents and the operands' lengths **before any memory is taken**; when the estimate is above a constant limit, the operation throws `OverflowException`. The limit is a constant, not a setting, and does not depend on memory or time, so C# and C++ throw at the same places. It is currently 10^9 digits (about 415 MB of mantissa), provisional: the value is fixed before 1.0.

| Example | Result |
|---|---|
| `1E+600000000 + 1E-600000000` | `OverflowException` (the exact sum has 1.2 × 10^9 digits) |
| `Add(1E+600000000, 1E-600000000, 10)`, `1E+600000000 > 1E-600000000` | Fine: the rounded sum and the comparison need no alignment |
| `(FullInt)FullDecimal.Parse("1E+1000000000")` | `OverflowException` |
| `FullDecimal.Divide(1, 3, 2_000_000_000)` | `OverflowException` |
| `Round(1E-1000000000, 0)`, `Ceiling` of it | Fine: no power of 10 is built when every digit is dropped |
| `Atan2(1E+1000000000, 1)`, `Atan(1E-30000000)`, `Pow(1, 1E+1000000000)`, `Log(1E+400000, 100)` | Fine: π/2, `1.000000000000000000E-30000000`, `1`, `200000` at once |
| `Pow(2, 1E+1000000, 5)`, `Sin(1E+650000000)` | `OverflowException` at once (the result's exponent, the length of π) |
| `(int)FullDecimal.Parse("1E+10000000")` | `OverflowException` at once (out of `int`'s range, decided before the integer is built); `int.CreateSaturating` of it is `int.MaxValue` |

The rule guards the alignment of `+ −`, `×`, `Round` to more decimals, the integer part of a negative scale, `%` / `DivRem`, both divisions, and the plain digits of the formats `"F"`, `"N"`, `"C"`, `"P"` and custom formats (`1E+1073741760` with `"F0"` throws instead of building a billion digits). Comparison, the hash, `ToString()`, `Parse` and the binary conversions are bounded by the operands already.

The functions (`Exp`, the logarithms, `Pow` with a `FullDecimal` exponent, trigonometry, `Pi`, `E`) take at most 500,000,000 `digits` (more throws `OverflowException` at once); the roots and the division are bounded by the resource rule itself. The functions work in binary fixed point at a precision that grows until the rounding is decided (design §26). That precision is bounded: at most 4× the start precision plus 8192 bits, and never above 1.9·10^9 bits. A rounding not decided within it means an exact case the library does not recognize; it throws `OverflowException` rather than running on (a true hard case needs that many extra digits with a probability of about 10^−2500). Huge and tiny arguments are decided from their exponents, not by building the powers of ten.

## Errors

| Exception | When |
|---|---|
| `DivideByZeroException` | `/`, `Divide`, `%`, `Remainder`, `DivRem` by zero; `Pow(0, y)` for y < 0 |
| `OverflowException` | A scale outside ±`MaxScale` (a product's scale, `Exp` of \|x\| beyond about 2.47·10^9, `new FullDecimal(m, scale)`, `Round` with such `decimals`, `Parse`); the resource rule; a function whose rounding is not decided within its working precision limit; a conversion out of range (the integer types, `decimal`); NaN or an infinity converted from `double` / `float` |
| `ArgumentOutOfRangeException` | `digits` < 1; an undefined `RoundingMode` or `MidpointRounding`; an even root of a negative value; a root degree < 1; a logarithm of a value ≤ 0, a base ≤ 0 or 1; a negative value to a fractional power; `Asin` / `Acos` / `Acosh` / `Atanh` outside their domains |
| `ArgumentNullException` | A `null` `FullInt` or string |
| `ArgumentException` | `CompareTo(object)` with another type; `AllowHexSpecifier` / `AllowBinarySpecifier` or an undefined `NumberStyles` |
| `FormatException` | Invalid text; the formats `"D"`, `"X"`, `"B"` or an invalid format string |

## C++ (`fullnumerics::FullDecimal`)

`<fullnumerics/FullDecimal.h>`, target `FullDecimal::FullDecimal`. The same values, results and rules with C++ conventions: a value type `{ FullInt mantissa; int32_t scale; }` (copies are deep, moves cheap), no expression templates.

- **Members:** `FullDecimal()` (0), from every integer type and `FullInt` (implicit, scale 0), `FullDecimal(FullInt mantissa, int32_t scale)`; `Mantissa()` (a `const FullInt&`), `Scale()`, `Sign()`, `IsZero()`, `IsNegative()`, `Precision()`, `StripTrailingZeros()`; `FullDecimal::Compare(a, b)`; `MaxScale`, `DefaultDigits` (19), `ResourceDigits` (the resource limit, public here): `static constexpr` (a header's value comes with every build, unlike C#'s constants, which are properties there).
- **Conversions:** `explicit operator double` / `float` (correctly rounded); `FromDouble`, `FromFloat` (the shortest form), `FromDoubleExact`; `explicit operator FullInt` and the integer types (truncated toward zero), `TruncatedInteger()`. No `decimal`.
- **Free functions:** `+ - *` (exact), `/` and `Divide(a, b)`, `Divide(a, b, digits, mode)`, the rounded `Add` / `Subtract` / `Multiply(a, b, digits, mode)`, `Round(value, decimals = 0, mode)`, `Round(value, mode)`, `Truncate`, `Floor`, `Ceiling`, `RoundToPrecision`, `DivRem(a, b, remainder)` (returns the quotient, writes the remainder, as FullInt), `Remainder`, `%`, `Sqrt`, `Cbrt`, `RootN`, `Pow(value, exponent)` (int or FullDecimal exponent), `Exp`, `Log`, `Log(value, newBase)`, `Log10`, `Log2`, `Sin` … `Atanh`, `Atan2`, `Pi(digits)`, `E(digits)` and their `(…, digits, mode)` forms, `Abs`, `Max`, `Min`, `==` and `<=>` by value, `std::hash`. `mode` is `RoundingMode` from `<fullnumerics/RoundingMode.h>` (no `MidpointRounding`).
- **In place for hot loops:** `Add(result, a, b)`, `Subtract`, `Multiply`; `+=`, `-=`, `*=`, `/=`, `++`, `--`. `result` may be an operand.
- **Text:** the invariant form only: `ToString()`, `operator<<`, `Parse(std::string_view)`, `TryParse(text, result)` (white space, a sign, digits with a point, an exponent). No cultures, format strings or `NumberStyles`.
- **Exceptions:** `std::domain_error` for a zero divisor and 0 to a negative power, `std::overflow_error` for the scale, the resource rule, NaN / infinity and integer conversions out of range, `std::out_of_range` for `digits` < 1, an undefined mode, a root degree < 1, an even root of a negative value, a logarithm of a value ≤ 0 or to a base ≤ 0 or 1 and a negative value to a fractional power, `std::invalid_argument` for invalid text.

## Binary form

| Member | Semantics |
|---|---|
| `x.ToByteArray()`, `x.TryWriteBytes(span, out written)`, `x.GetByteCount()` | The scale as a zigzag LEB128 varint ((scale << 1) ^ (scale >> 31), 7 bits a byte, least significant first; 1 to 5 bytes), then the mantissa as `FullInt.ToByteArray()` / `BigInteger.ToByteArray()` writes it (two's complement, least significant byte first, the fewest bytes). `1.50` is `04 96 00`, `-1E+3` is `05 FF`, `0.00` is `04 00`. `TryWriteBytes` writes nothing and returns false when the span is too short |
| `new FullDecimal(ReadOnlySpan<byte>)`, `new FullDecimal(byte[])` | Reads it back, value and scale; extra sign bytes are accepted. `ArgumentException` for an input that is not one (empty, a broken varint, no mantissa byte), `OverflowException` for a scale outside ±`MaxScale` |

The format is stable (fixed by `FullDecimal/vectors/bytes.txt`, the same in C++: `ToBytes`, `TryWriteBytes`, `GetByteCount`, `FromBytes`). The mantissa's length is what remains of the input: in a stream write the length first.

## Generic math (.NET 8 build) and JSON

- **Generic math:** `INumber<FullDecimal>`, `ISignedNumber<FullDecimal>`, `IFloatingPoint<FullDecimal>`, as `decimal`. `Radix` is 10; `IsInteger(1.00)` and `IsInteger(1E+3)` are true; the constants `E`, `Pi`, `Tau` of `IFloatingPointConstants` are the 19-digit values (other precisions: `FullDecimal.Pi(digits)`, `E(digits)`). `CreateChecked` / `CreateSaturating` / `CreateTruncating`: from integers, `Int128`, FullInt, BigInteger and `decimal` exactly, from `double` / `float` / `Half` the shortest decimal (NaN and infinities throw); to `Half` correctly rounded once (not through `double`); to integers the fraction is dropped first, then checked throws, saturating clamps, truncating wraps. The exponent of `IFloatingPoint` is −Scale, the significand \|Mantissa\|. The function interfaces (`IExponentialFunctions` and the like) are not implemented yet.
- **`++` / `--`** (every target, C++ too) add or subtract 1 keeping the scale: `1.50` becomes `2.50`.
- **JSON (`System.Text.Json`, every target framework; the netstandard2.0 build depends on the `System.Text.Json` package):** `FullDecimalJsonConverter` is on the type. A value is written as a JSON string of its invariant text (`"19.90"`, `"1E+3"`, the `+` escaped by the default encoder), as FullInt is, so JavaScript readers keep every digit; a string or a number is read with the scale as written. Dictionary keys work.

## Planned

The function interfaces of generic math, benchmarks and speed. See the plan in [FULLDECIMAL_DESIGN.md](FULLDECIMAL_DESIGN.md#11-plan).
