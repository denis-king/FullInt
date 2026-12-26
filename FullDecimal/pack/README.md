# FullDecimal

Arbitrary-precision decimal numbers for .NET, on top of [FullInt](https://www.nuget.org/packages/FullInt).
A `FullDecimal` is an integer mantissa and a decimal scale: `1.50` is 150 with scale 2. There is no
28-digit limit, and `0.1 + 0.2 == 0.3` exactly.

```csharp
using FullNumerics;

FullDecimal price = FullDecimal.Parse("19.99");
FullDecimal total = price * 3;                              // 59.97, exact
FullDecimal share = total / 7;                              // 8.567142857142857143 (19 digits by default)
FullDecimal cents = FullDecimal.Round(share, 2);            // 8.57, half to even
FullDecimal third = FullDecimal.Divide(1, 3, 50, RoundingMode.Down);   // 50 digits
```

## The rules

- **Exact `+ − ×`.** No silent rounding; `Add`, `Subtract` and `Multiply(a, b, digits, mode)` round
  when you ask them to.
- **Division** to 19 significant digits by default (more when the quotient has more integer digits:
  it never rounds left of the point), or to the digits you give, with any `RoundingMode`: `HalfEven`
  (the default), `HalfUp`, `HalfDown`, `Down`, `Up`, `Floor`, `Ceiling`.
- **Roots** `Sqrt`, `Cbrt`, `RootN` the same way (an exact root is always exact: `Sqrt(x * x) == x`)
  and the integer power `Pow(x, n)` (exact for n ≥ 0).
- **`Exp`, `Log`, `Log10`, `Log2`, `Log(x, base)`, `Pow(x, y)`** correctly rounded in every mode, exact
  where the result is exact (`Pow(4, 0.5)` is `2`); trigonometry, the inverse and hyperbolic
  functions, `Pi(digits)` and `E(digits)` the same way.
- **Generic math** on .NET 8 (`INumber<T>`, `IFloatingPoint<T>`); **System.Text.Json** on every target (a
  string of the invariant text: no digit lost in JavaScript) and a compact **binary form** (`ToByteArray`).
- **Trailing zeros are kept** (`1.50` stays `1.50`) and compare equal to the shorter form
  (`1.50 == 1.5`, the same hash).
- **No NaN, no infinities, no negative zero.** Division by zero throws.
- `Round`, `Truncate`, `Floor`, `Ceiling`, `RoundToPrecision` (significant digits), `%` and `DivRem`
  (the integer quotient), conversions from and to every integer type, FullInt, `decimal`, `double`
  and `float` (correctly rounded; from `double` the shortest decimal that converts back).
- Text as `decimal`'s: every standard and custom format, `NumberStyles`, cultures, for every value.
  The stable form is `x.ToString(CultureInfo.InvariantCulture)`: `Parse` with the same culture gives
  back the value and the scale. Reference: [docs/FULLDECIMAL_OPERATIONS.md](https://github.com/denis-king/FullNumerics/blob/master/docs/FULLDECIMAL_OPERATIONS.md).

## Coming from `decimal`

- The default division precision is 19 digits, not 28–29: pass `digits` for more.
- `+ − ×` never round, so a long chain of multiplications grows: round in loops (`Multiply(a, b, digits, mode)`).
- `Round(x, decimals)` gives exactly `decimals` digits after the point, appending zeros
  (`Round(1.5, 2)` is `1.50`).
- `default(FullDecimal)` is zero.

## Speed

Values whose mantissa fits 96 bits live inside the struct, without allocation: `+ − ×` run on par
with `decimal`, division and chains like `a / b * c` faster. Longer values use FullInt's assembly
kernels and sub-quadratic algorithms.

In C++ against libmpdec (the engine of Python's `decimal`): division 2-24×, roots 10-360×, `Exp`,
`Log` and `Pow` 2.6-1350× faster from 19 to 10,000 digits; results equal digit for digit.

## Compared with ExtendedNumerics.BigDecimal

Checked against ExtendedNumerics.BigDecimal 3004.0.1.330 on .NET 8:

- **Speed:** at 76 to 4864 digits FullDecimal's `+` is 5-1100×, `×` 11-84× and the division
  90-10,000× faster (FullInt's kernels; BigDecimal computes on `BigInteger`).
- **Precision per call, not per process:** `Divide(a, b, digits)` instead of the static
  `BigDecimal.Precision`, so two libraries in one process do not change each other's results.
- **Correctly rounded functions, exactly the digits asked for:** with `BigDecimal.Precision = 40`,
  its `Arctan(0.7)` is right to 27 digits, and `Exp` / `Ln` return far more digits than asked;
  FullDecimal's `Atan(x, 40)` gives 40 digits, every one correct, in the mode you choose.
- **The scale is kept:** `1.50` stays `1.50` (BigDecimal normalizes it to `1.5`); seven rounding
  modes; `decimal`'s formats and cultures; generic math, JSON and a binary form.

A preview: the API may still change before 1.0. Design and changes:
https://github.com/denis-king/FullNumerics/blob/master/docs/FULLDECIMAL_DESIGN.md,
https://github.com/denis-king/FullNumerics/blob/master/FullDecimal/CHANGELOG.md
