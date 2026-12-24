# FullDecimal changes

The FullDecimal package (NuGet `FullDecimal`, C++ `FullDecimal::FullDecimal`, vcpkg port
`fulldecimal`); its own versions, tags `fulldecimal-v<version>`. FullInt's changes: ../CHANGELOG.md.

## 0.1.0-preview.1

The first preview, C# and C++: the arithmetic, rounding, the text of `decimal`, roots, powers, the
exponential, logarithms and trigonometry correctly rounded, generic math on .NET 8, JSON and a binary form.

- The type: an integer mantissa and a decimal scale (±(2^30 − 64)); values up to 96 bits inside the
  struct, longer ones in FullInt; trailing zeros kept, equality and the hash by value; no NaN,
  infinities or negative zero.
- Exact `+ − ×`; rounded `Add` / `Subtract` / `Multiply(a, b, digits, mode)`.
- Division: the default path (19 significant digits, more for more integer digits, never rounded
  left of the point) and `Divide(a, b, digits, mode)`; exact quotients at the ideal scale.
- `RoundingMode` (from FullInt): `HalfEven`, `HalfUp`, `HalfDown`, `Down`, `Up`, `Floor`, `Ceiling`;
  C# also `MidpointRounding`.
- `Round`, `Truncate`, `Floor`, `Ceiling`, `RoundToPrecision`; `%`, `Remainder`, `DivRem`.
- Roots: `Sqrt`, `Cbrt`, `RootN` (19 digits by default, more for more integer digits; an exact root
  always exact, so `Sqrt(x * x) == x`; exactly `digits` digits by the mode on request); the
  integer power `Pow(x, n)` (exact for n >= 0, by the division rules for n < 0).
- `Exp`, `Log`, `Log(x, newBase)`, `Log10`, `Log2` and `Pow(x, y)` with a fractional exponent:
  correctly rounded in every mode (19 digits by default); exact cases exact (`Log10(1000) = 3`,
  `Log(8, 4) = 1.5`, `Pow(4, 0.5) = 2`).
- `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan`, `Atan2`, `Sinh`, `Cosh`, `Tanh`, `Asinh`, `Acosh`,
  `Atanh`, and the constants `Pi(digits)`, `E(digits)`: correctly rounded in every mode.
  π by the Chudnovsky series with binary splitting (10^5 digits in about 70 ms, 10^6 in 0.5 s).
- Extreme arguments answer at once or throw `OverflowException` before taking memory: exponents far
  apart (`Atan2(1E+1000000000, 1)`), exact powers and logarithms of powers of ten, operands at the
  scale limits, conversions far out of an integer type's range; a function's working precision is
  bounded (an unrecognized exact case throws instead of running on).
- `(FullDecimal)double` / `float`: the same digits and scale on .NET 8, .NET Framework and in C++;
  `(Half)x` rounded once; `x == fullInt` by value (`x == null` false); C++ `Pow(x, double)` does not
  compile (it used to truncate the exponent to an int).
- Generic math on .NET 8: `INumber`, `ISignedNumber`, `IFloatingPoint` (constants at 19 digits),
  `CreateChecked` / `CreateSaturating` / `CreateTruncating`; `++` / `--`.
- System.Text.Json: written as a string of the invariant text, read from a string or a
  number, the scale kept; on every target framework (the netstandard2.0 build depends on the
  System.Text.Json package).
- A stable binary form: `ToByteArray` / `TryWriteBytes` / `GetByteCount` and a constructor from bytes
  (C++ `ToBytes` / `FromBytes`): the scale as a zigzag varint, then the mantissa's two's complement
  bytes as `BigInteger.ToByteArray()`.
- Conversions: implicit from the integer types, FullInt and `decimal`; explicit to them; to
  `double` / `float` correctly rounded; from them the shortest round-trip decimal, and
  `FromDoubleExact`.
- Text as `decimal`'s (the rules of .NET 8 and 10 on every target framework): `ToString()` with the
  current culture, the standard formats ("G", "R", "F", "N", "C", "P", "E") and custom formats for
  every value, `Parse` / `TryParse` with `NumberStyles` and cultures (the default style also takes an
  exponent). The stable form is the invariant culture's: plain down to 28 zeros after the point,
  scientific otherwise; `Parse` gives back value and scale. C++: the invariant form.
- A resource limit: a result estimated above 10^9 digits throws before any memory is taken.
- Checked against golden vectors computed with Python's `decimal` (libmpdec), MPFR (gmpy2) and an
  independent integer reference, against `System.Decimal`, and against the correctly rounded parsers
  of .NET and C++; C++ under MSVC (x64, x86), GCC and clang, .NET in 64 and 32 bits.
