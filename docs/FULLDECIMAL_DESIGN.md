# FullDecimal: design

Status: **stages 1a, 1b, 2, 4-10 and 10.1 (the audit fixes of 2026-12-23, §29) done; stage 3 on
FullInt's master (version preview.3, release pending). A dry-run release is green on GitHub. Next is
7.1 (0.1-preview) once FullInt 1.0.0-preview.3 is on nuget.org and the owner has set up Trusted
Publishing; stage 11 after.** Generic math and JSON exist too. The arithmetic, the text (formats, NumberStyles, cultures), roots,
powers, Exp, the logarithms, trigonometry and the constants, the reference ([FULLDECIMAL_OPERATIONS.md](FULLDECIMAL_OPERATIONS.md)) and
the release tooling exist.
General rule: the architecture is agreed; details not frozen by golden files may change during the
work.

History:
- 2026-12-20: first draft; first review by a second model ([§12](#12-first-review-notes-2026-12-20)).
- 2026-12-21: the owner's notes via the FullInt session ([§13](#13-notes-from-the-fullint-session-2026-12-21));
  a second review ([§14](#14-second-review-notes-2026-12-21)) and the owner's decisions on it
  ([§15](#15-decisions-after-the-second-review-2026-12-21)).
- 2026-12-21: a third review, readiness ([§16](#16-third-review-notes-2026-12-21)), and the owner's
  final decisions ([§17](#17-final-decisions-after-the-third-review-2026-12-21)).
- 2026-12-21: stage 1a, the layout spike: variant B (a 96-bit compact mantissa) chosen by
  measurement; Q1, Q3, Q11 closed ([§18](#18-stage-1a-results-2026-12-21)).
- 2026-12-21: stages 1b (C++ against libmpdec) and 2 (the golden vectors and both harnesses);
  Q2 closed ([§19](#19-stages-1b-and-2-results-2026-12-21)).
- 2026-12-22: stage 4, the skeleton core in C# and C++; Q4, Q5 (margin), Q15 closed; the text form
  bounded ([§20](#20-stage-4-results-2026-12-22)).
- 2026-12-22: stage 6, rounding, the integer division, the conversions
  ([§21](#21-stage-6-results-2026-12-22)).
- 2026-12-22: stage 7, the rounded division, the rounded arithmetic, the resource rule
  ([§22](#22-stage-7-results-2026-12-22)).
- 2026-12-22: stage 5, the release tooling of the second package; Q6 (binary part) closed
  ([§23](#23-stage-5-results-2026-12-22)).
- 2026-12-22: stage 8, `decimal`'s formats, number styles and cultures; the operations reference
  with "Coming from decimal" ([§24](#24-stage-8-results-2026-12-22)).
- 2026-12-22: stage 9a, roots and the integer power; Q5 and Q8 (roots, negative-n `Pow`) closed
  ([§25](#25-stage-9a-results-2026-12-22)).
- 2026-12-22: stage 9b, Exp, the logarithms and the fractional power, correctly rounded in every
  mode; Q8b closed ([§26](#26-stage-9b-results-2026-12-22)).
- 2026-12-23: stages 9c and 9d, trigonometry, the inverse and hyperbolic functions, π and e; Q7
  closed ([§27](#27-stages-9c-and-9d-results-2026-12-23)).
- 2026-12-23: stage 10, generic math and JSON; Q6 and Q13 (first part) closed
  ([§28](#28-stage-10-results-2026-12-23)).
- 2026-12-23: the audit of FullInt preview.3 and FullDecimal 0.1-preview: no wrongly rounded
  result; hangs and resource-rule gaps at exact cases and scale limits, a broken release pack;
  stage 10.1 added before 7.1; Q16-Q20 opened ([§29](#29-audit-of-2026-12-23-and-the-revised-plan)).
- 2026-12-23 / 24: stage 10.1, steps A-E: the hangs and resource gaps closed, one `double` rule,
  the API before the preview, the release path (a green dry run), the docs; Q16, Q18 closed
  ([§29.5-§29.9](#295-step-a-results-2026-12-23)).

How to read this document:
- §1-§8 describe the design as it stands, everything folded in.
- [§9](#9-decisions) lists all decisions in one place.
- [§10](#10-open-questions) lists what is still open, each with the stage that closes it.
- [§11](#11-plan) is the plan, stage by stage, with entry and exit criteria.
- §12-§17 are the notes and decisions as received; §18-§28 the results of stages 1a-10; §29 the
  audit and stage 10.1.

FullDecimal is the second member of the FullNumerics family: arbitrary-precision decimal numbers on
top of FullInt. The goal is FullInt's: a fast library with a familiar .NET API, plus a C++ version
that competes with the best native library in its class.

---

## 1. Principles

1. **Exact wherever mathematics allows it.** `+ − ×`, `%`, comparisons, Parse / ToString, Round,
   Truncate, Floor and Ceiling never lose a digit (bounded only by the resource rule, §3.4).
   Inexact results appear only where the true result is infinite or does not fit the precision:
   division, roots, Exp, Log, trigonometry, and the explicit rounded overloads. There the precision
   and the rounding are always known: the default or explicit arguments. This is **Java BigDecimal's
   model, deliberately** (D1): in the General Decimal Arithmetic specification and in Python
   `decimal`, `+ − ×` are rounded to the context precision too.
2. **Deterministic.** The same input and precision give the same bits on every CPU, on every kernel
   variant (adx / baseline, ARM), in C# and C++, single- or multi-threaded. No `double` inside, no
   precision that depends on the hardware, no per-thread or per-async-flow state, no global setting
   (O4), no limit that depends on memory or time (§3.4).
3. **Correct rounding.** A result is the nearest representable value at the requested precision and
   rounding mode. Easy for division and Sqrt (the remainder is exact); for Exp / Log / trig guard
   digits and a check for the rounding boundary (Ziv's strategy; the loop ends for rational
   arguments). A side effect: C# and C++ may use different guard digits and still agree bit for bit.
4. **Speed comes from FullInt.** The mantissa is a binary FullInt (O1); FullDecimal is a thin layer.
   When an operation is slow, the fix goes into FullInt (×10^k, ÷10^k, digit count, radix
   conversion), not into separate arithmetic.
5. **Behaves like .NET `decimal` where they overlap:** ToString formats and NumberStyles, conversion
   rules, scale preservation (`1.50m + 1 = 2.50m`), the scale of a quotient. The 28-digit limit is
   gone. Deliberate differences (the default precision of division 19 digits, not 28-29; exact
   `+ − ×`; no negative zero; no NaN) are listed on the "Coming from decimal" page.
6. **Beyond `decimal`, borrow from the standards** (General Decimal Arithmetic / IEEE 754-2008
   decimal, Python `decimal`, Java BigDecimal) where they fit principle 1: the ideal exponents of
   results, the rounding-mode names, strict precision in explicit overloads.
7. **FullDecimal values are immutable**; the API is extend-only (the FullInt 1.0 rule). FullInt
   itself is mutable through its in-place API: FullDecimal takes from it only the extend-only rule,
   and guards its own immutability (§2.3).
8. **C# leads, C++ follows** (the FullInt rule): one semantics, bit-identical results. The C++ mirror
   follows each plan stage at once, not in bulk. It mirrors semantics, not layout (§2.4).

## 2. Representation

### 2.1 The model

```
value = mantissa × 10^(−scale)          scale : int (signed, checked)
mantissa: a binary integer               (O1: no decimal-radix words)
```

- Same model as Java BigDecimal, Python decimal and .NET `decimal` (96-bit mantissa, scale 0..28).
- **The mantissa is binary** (O1): every FullInt kernel, algorithm and asm routine applies. The
  project started as byte-column decimal arithmetic and left it; a base-10^19 engine would be a step
  back and a second FullInt.
- Rejected: base-10^19 words (libmpdec's way: linear alignment / rounding / printing at any size,
  bought by losing every FullInt kernel); integer part + fraction part as two numbers; a fixed scale
  per type (`FullDecimal<20>`).
- Binary scale (× 2^k) is **FullFloat**, a separate type later ([§8](#8-fullfloat)).

### 2.2 The C# struct

```csharp
public readonly struct FullDecimal        // 24 bytes on 64-bit (variant B, chosen in 1a, §18)
{
    private readonly FullInt? _big;       // null = compact form
    private readonly ulong    _lo;        // compact magnitude, low 64 bits
    private readonly uint     _hi;        // compact magnitude, high 32 bits (96 bits, as decimal's)
    private readonly int      _ss;        // scale << 1 | sign (sign of the compact form)
}
```

**Invariants:**
1. **The discriminator is `_big != null`**, no separate flag: a torn read of the struct (a race in
   user code) gives a wrong but valid value, never a crash.
2. **Canonical form: magnitude < 2^96 ⇒ always compact.** Every operation normalizes its result.
   96 bits hold every 28-digit value (some 29-digit ones); the rule is by bits, not by digits. A
   default-precision quotient (19 digits, a rounding carry included) stays compact, and so does its
   product with a money-like value.
3. **`_big` is never shared with a caller and never written after construction** (§2.3).
4. **Zero has no sign**; its scale is kept (`0.00`); equality and the hash ignore the scale.
5. **Trailing zeros are never stripped implicitly.**
6. **The scale is checked on every operation**; the allowed range is ±(2^30 − 64) (the sign takes a
   bit of the scale word), so the adjusted exponent (digit count − scale) always fits a `long`.
   Overflow throws `OverflowException` (also `Parse("1E+2147483648")`). The margin itself is Q5.
7. `default(FullDecimal)` is an ordinary zero (unlike FullInt, a class, whose `default` is `null`).

A default-precision quotient (19 digits) is compact and allocates nothing, and so is a chain
`a / b * c` with money-like values (19 + 9 digits): 1a measured it about twice as fast as `decimal`
(§18). This is why the compact form is 96 bits, not 64 (Q11 closed).

**The hot path rules** (from 1a, §18; they decide whether the compact form keeps up with `decimal`):
- each compact operator has **one return point**: the slow path's result is deconstructed into the
  same fields. With several struct returns, the .NET 8 JIT merges them through a temporary in
  memory, and the reload of fields just stored apart stalls (store forwarding): twice the cost;
- the field constructor is straight-line (no branch);
- the slow paths (the big form, alignment by more than 19 digits) are not inlined and take the
  operands `in`;
- no non-inlined helper takes hot locals by `ref` (it keeps them in memory).

### 2.3 Immutability over a mutable FullInt

FullInt is a `sealed class` with an in-place API. The struct **copies at the boundary**: the public
constructor taking a FullInt and the `Mantissa` accessor make a copy (`new FullInt(x)`: cheap, it
shares the array and clears the source's owned flag). Results of FullInt operators are fresh
objects, so internal code needs no copies. The copy writes a flag into the caller's object: a
benign race under concurrent readers, to document.

### 2.4 The C++ class

```cpp
class FullDecimal { FullInt mantissa_; int32_t scale_; };   // sign inside FullInt
```

No compact / big split: C++ `FullInt` already keeps 8 words inline (small-buffer optimization). The
mirror is **semantic, not layout**: same values, same results, same rules (plain value semantics, no
expression templates, in-place `Add(r, a, b)` / `Subtract` / `Multiply` and the compound operators
for hot loops; an in-place rounded `Divide` is not there yet).
`Words()` is public in C++, so "FullDecimal uses only FullInt's public API" is a weaker check there.

### 2.5 Result scales

Ideal exponents from the specification, then rounding if the precision requires it.

| Operation | Scale of the result |
|---|---|
| `+`, `−` | the larger of the two |
| `×` | the sum |
| `/` | `scale(a) − scale(b)`, raised as far as needed, within the working precision (§3.2) |
| `%` | the larger of the two |
| quotient of DivRem | 0 |
| `Sqrt`, `Cbrt`, `RootN(x, n)` | ceil(scale / n) (the specification's ideal exponent floor(exponent / 2) for Sqrt; Q5, §25), raised as needed |
| `Pow(x, n)`, integer n ≥ 0 | `n · scale` |
| `Pow(x, n)`, integer n < 0 | 1 / x^|n| by the division rule: ideal scale −n·scale, max(19, integer digits) (§25) |
| `Round(x, decimals)` | `decimals` |
| explicit `digits` overloads | the ideal scale, reduced by rounding to `digits` |
| from integers and FullInt | 0 |
| from `decimal` | its scale |
| Parse | as written (`"1.50"` → 2) |

### 2.6 Cost of operations with the binary mantissa

| Operation | How (FullInt methods, §5.4) | Exact |
|---|---|---|
| `+ −` | align scales: `MultiplyByPow10` (one-word pass for k ≤ 19), add | yes |
| `×` | multiply mantissas, add scales | yes |
| `÷` | `MultiplyByPow10` + `Divide(a, b, RoundingMode)` | rounded (§3.2) |
| `%`, DivRem | exact integer quotient, independent of the precision | yes |
| compare | by sign, then adjusted exponent (`GetDecimalDigitCount` − scale), only then align (D5) | yes |
| Round / cut k digits | `DivideByPow10(result, a, k, RoundingMode)` | as asked |
| ToString / Parse | radix conversion: sub-quadratic (FullInt's divide and conquer) | yes |
| Sqrt | `IntegerSqrt(mantissa × 10^(2p))` | yes when the root fits |
| Exp / Log / trig | Newton and binary splitting on FullInt mul / div | rounded |
| hash | `DivRem(null, m, p)`: a one-word fold, no allocation (§3.5) | — |

## 3. Precision, rounding, limits

### 3.1 Precision

- **The default precision is a constant: one word = 19 significant decimal digits** (O2). n words =
  floor(64·n·log10 2) digits: 19, 38, 57, 77. Rounding is always at a **decimal digit**, never at a
  word or bit boundary.
- **No global setting in 0.1-preview** (O4); it may come later (extend-only) under the rules
  recorded in §14 C3: an invalid value throws, C++ reads only an environment variable, libraries
  call the explicit overloads.
- **The API counts precision in significant decimal digits** (O3). Parameter names in every
  signature: **`digits`** = significant digits, **`decimals`** = digits after the point (as
  `Math.Round(decimal, int decimals)`).
- **No "max(default, input length)" rule** (O5): trailing zeros are kept, so equal values have
  different lengths.

### 3.2 Division: the default path and the explicit path

- **The default path** (operator `/`, overloads without `digits`): working precision =
  max(19, integer digits of the quotient). **Never round left of the point** (A1), decided by the
  value only. So `x / 1 == x` and `x / 1.0 == x` for integers of any length.
- **The explicit path** (`Divide(a, b, digits, mode)`): rounds to **exactly `digits`**, also left of
  the point (strict, as libmpdec and Python). This is the bounded-cost form and the one the
  references check.
- **A quotient is exact when it fits the working precision** (D3); otherwise rounded.
- `%` and DivRem always use the exact integer quotient.
- The magnitude blow-up (e.g. `1E+1000000 / 3` on the default path) is caught by the resource rule
  (§3.4), not by changing the precision rule. (A rule both value-only and bounded by the input
  length is impossible: the value 10^1000000 has a one-digit representation.)

### 3.3 Rounding

- **The default rounding mode is `HalfEven`, fixed.**
- **`RoundingMode`, an enum in the FullInt assembly** (O9, §17): `HalfEven = 0` (so
  `default(RoundingMode)` is the default), `HalfUp`, `HalfDown`, `Down` (toward zero), `Up` (away
  from zero, as Java; **not** toward +∞ as MPFR's "U"), `Floor`, `Ceiling`. C++: its own small
  header in the fullint port. FullInt uses it itself (`Divide(a, b, RoundingMode)`,
  `DivideByPow10(a, k, RoundingMode)`), so rounding lives in one place.
- Overloads taking `MidpointRounding`; they handle the directed values numerically (a netstandard2.0
  build running on .NET 8 can receive `ToZero` etc.).
- **Rounded arithmetic in 0.1-preview:** `Add`, `Subtract`, `Multiply(a, b, digits, mode)` and a
  round-to-significant-digits method, besides `Round(x, decimals, mode)`. They keep repeated
  multiplication bounded (exact `x *= 1.05` n times grows to about 2n digits) and match Python's
  context semantics, so low-precision reference vectors apply directly.
- No NaN / ±Infinity: division by zero throws.

### 3.4 The resource rule

- The length of a result is **estimated from the exponents and the input lengths before any memory
  is allocated**; if the estimate exceeds a **constant limit**, the operation throws.
- Applies to arithmetic (`+ − × / %`, alignment, Parse) and to functions (e.g. `Sin(1E+1000000)`
  needs a million digits of π).
- The limit is a constant: not a setting, not dependent on memory or time, so C# and C++ throw in
  exactly the same places (principle 2).
- The value of the constant is chosen at stage 9; stage 7 implements the mechanism with a
  provisional value.

### 3.5 Equality and the hash

- Trailing zeros kept; `Equals`, `CompareTo` and the hash by value (D6).
- **hash = (m mod p) · (10⁻¹)^scale mod p, p = 2^61 − 1**:
  - by itself independent of the scale (1.5 and 1.50 give the same value) and the same for the
    compact and the big form;
  - `m mod p` through `FullInt.DivRem(null, m, p)`: a one-word fold, no division of a big number, no
    allocation;
  - powers of 10⁻¹ mod p from a table, by exponentiation for large scales.
- `Equals(object)` is true only for a FullDecimal; `==`, `<` etc. with `decimal`, FullInt and
  integers work through the implicit conversions; the hash is consistent within FullDecimal.
- The hash is not promised stable across versions; the text format is.

## 4. Function scope

The rule (agreed 2026-12-19): **the type of the result decides the place.**

- **FullDecimal**: the FullInt arithmetic set (incl. `%`, DivRem, integer Pow, mixed operators with
  integers, FullInt and `decimal`), division with precision and rounding, the rounded arithmetic
  overloads, scale / precision control, Floor / Ceiling / Truncate / Round, and elementary functions
  **as static members of the type**: Sqrt, Cbrt, RootN, Pow (fractional exponent), Exp, Log,
  Log(base), Log2, Log10, Sin / Cos / Tan and the inverse and hyperbolic ones, constants Pi / E / Ln2
  (cached). C++: free functions in `fullnumerics` (ADL).
- **Precision of roots and functions** (decided at stage 9a, Q8, §25): roots on the default path
  with max(19, integer digits of the root) (the A1 analogue) and an exact root always exact, so
  `Sqrt(x²) == x` for every x; Exp / Log / trig exactly to `digits` (the default 19, strict).
- **FullInt only**: number theory (Gcd, ModPow, primes, Factorial, Binomial). Convert explicitly.
- **The same math, two flavours:** FullInt gives exact integer results (`IntegerSqrt(10) = 3`);
  FullDecimal gives FullDecimal, exact when the result fits, otherwise rounded. Shared code, not
  shared API.
- **Generic math** (A13, §17): first `INumber<T>` + `ISignedNumber<T>` (net8 only).
  `IFloatingPoint<T>` inherits `IFloatingPointConstants<T>` (Pi, E, Tau), so it is decided at stage
  10 together with the constants. The function interfaces are deferred (adding is extend-only,
  removing is not). `IFloatingPointIeee754` is impossible (no NaN).
- C# 14 extension blocks in the FullDecimal package may add fractional helpers to FullInt (e.g.
  `x.Sqrt(digits)` returning FullDecimal), never reusing an integer method's name.
- A separate math library (later, if ever) holds only non-elementary functions.

## 5. Architecture

### 5.1 Layers

```
┌─────────────────────────────────────────────────────────┐
│ Functions       Sqrt, Cbrt, RootN, Pow, Exp, Log*, trig, │
│                 constants (cached); Series/ (binary      │
│                 splitting, radix-neutral)                │
├─────────────────────────────────────────────────────────┤
│ Public API      operators, statics, INumber (net8),      │
│                 conversions, Parse / ToString, Round*    │
├─────────────────────────────────────────────────────────┤
│ Precision       constant default, A1 on the default      │
│                 path, strict digits, resource rule       │
├─────────────────────────────────────────────────────────┤
│ Core (internal) compact path / big path, normalization,  │
│                 Align, RoundMantissa (DivideByPow10)     │
├─────────────────────────────────────────────────────────┤
│ FullInt 1.0     public API: RoundingMode, Divide(mode),  │
│                 MultiplyByPow10, DivideByPow10,          │
│                 DivRemByPow10, GetDecimalDigitCount,     │
│                 one-word ops, IntegerSqrt / Root;        │
│                 powers-of-10 cache + reciprocals inside  │
├─────────────────────────────────────────────────────────┤
│ FullInt.Asm     the native kernels (shared, unchanged)   │
└─────────────────────────────────────────────────────────┘
```

### 5.2 What lives where

| Code | Place | Notes |
|---|---|---|
| native kernels | `FullInt.Asm` | FullDecimal has **no native library of its own**; its NuGet is pure managed and gets the asm through FullInt |
| `RoundingMode`, `Divide(a, b, RoundingMode)`, `MultiplyByPow10`, `DivideByPow10`, `DivRemByPow10`, `GetDecimalDigitCount`, `IntegerSqrt(Rem)` / `IntegerRoot` | FullInt 1.0 public API (preview.3), by the FullInt session | stable, no `[Experimental]` (§17) |
| one-word ops: `Multiply(result, a, ulong)`, `ulong DivRem(q or null, a, ulong)`, `DivRem(q, r, a, b)` | FullInt public API | done (bc90afa) |
| powers-of-10 cache, prepared reciprocals | inside FullInt, behind these methods | extends the existing private cache (`_decimalPowers`, `ShiftedPower`, `Pow10_19`; C++ `FullIntEngine.Decimal.cpp`): an arbitrary k, a memory bound |
| netstandard2.0 helpers (`BigMul` with its fallback, `Div128` ≈ 7 ns) | `FullInt.Core/FullHelper.cs`, compiled into FullDecimal as a linked source file | internal types in both assemblies are fine; never `InternalsVisibleTo` between packages (CS0433) |
| binary splitting | `FullDecimal.Core/Series/`, no FullDecimal types in it | moved to shared sources only when FullFloat starts |
| constants cache | FullDecimal | radix-specific |
| representation, alignment, rounding, text, conversions, the hash | FullDecimal.Core | |

- **No `FullNumerics.Shared` project.**
- **FullDecimal.Core uses only FullInt's public API.** The prototype works through the same public
  methods; it gets `InternalsVisibleTo` only for measuring what is not in the public API. If a
  signature proves inconvenient, the FullInt session hears about it before stable 1.0.

### 5.3 Repository layout

- One repository, a project per package; each type has its own Core, Tests, Benchmarks and Cpp.
  `.Core` suffix for symmetry with `FullInt.Core`; assembly `FullDecimal`, namespace `FullNumerics`.
- **The existing FullInt folders stay until after the 1.0 tag** (D14): the move touches about 300
  relative paths, breaks the `SOURCE_SUBDIR FullInt.Cpp` recipe and the vcpkg port's source path.

```
FullInt.Asm/  FullInt.AsmForNet/  FullInt.Core/  FullInt.Tests/  FullInt.Benchmarks/  FullInt.Cpp/
                                  (stay where they are until after 1.0)
FullDecimal/
  FullDecimal.Prototype/          stage 1a (thrown away)
  FullDecimal.Core/               (Series/ inside)
  FullDecimal.Tests/  FullDecimal.Benchmarks/  FullDecimal.Cpp/
  tools/                          the golden-vector generator (Python)
FullInt.sln                       solution folders per type
```

### 5.4 How FullDecimal reaches FullInt

- **Public API only, ordinary stable methods of FullInt 1.0** (§17, Q9 closed). The signatures,
  as delivered by the FullInt session (commits f20a9af, 95b9da4; `docs/OPERATIONS.md`):
  - `RoundingMode` (§3.3);
  - `Divide(a, b, RoundingMode)`, `Divide(result, a, b, RoundingMode)`: the quotient rounded by
    the mode;
  - `MultiplyByPow10(a, k)`, `MultiplyByPow10(result, a, k)`: a·10^k;
  - `DivideByPow10(a, k, RoundingMode)`, `DivideByPow10(result, a, k, RoundingMode)`: rounding;
  - `DivRemByPow10(a, k)` → `(Quotient, Remainder)`, `DivRemByPow10(q, r, a, k)`: truncating,
    the remainder with the sign of a (C++: `DivRemByPow10(a, k, remainder)` returns the quotient);
  - `x.GetDecimalDigitCount()` → `long`, 1 for 0, integer-only;
  - `Multiply(result, a, ulong)`, `ulong DivRem(q or null, a, ulong)` (remainder without
    allocation), `DivRem(q, r, a, b)`.
  - 1a used `MultiplyByPow10`, `DivRemByPow10` and `GetDecimalDigitCount`: no signature changes
    needed. Wanted for the functions (stage 9): `IntegerSqrtRem` / `IntegerRootRem` with the
    remainder (it decides exactness and the rounding direction), and a cheap "no" from
    `IsPerfectPower`.
- In-place style, no word order exposed.
- **The dependency is ordinary: FullDecimal → FullInt `>= 1.0`.** No minor pin, no lockstep releases.
  FullDecimal 0.1-preview may depend on FullInt 1.0.0-preview.3; stable FullDecimal ships after
  stable FullInt 1.0. C++: FullDecimal's header checks `FULLINT_VERSION` at compile time (vcpkg
  expresses only minimum versions).

## 6. The family: dependencies, packages, releases

### 6.1 Dependency rules (decided)

1. **Every family package depends on FullInt.** FullInt depends on nothing in the family.
2. **Family-wide public types live in the FullInt assembly** (`RoundingMode` first; later e.g. a
   neutral conversion interface).
3. **Conversions with FullInt** are defined by each type itself.
4. **Conversions between siblings are defined by the younger type**: FullFloat knows FullDecimal,
   not the reverse. So a younger sibling may reference an older one, never the reverse: the graph
   has no cycles. Binary → decimal is exact; decimal → binary takes a precision and a mode (the
   receiving type owns the conversion).
5. For generic math (`CreateChecked` / `TryConvertFrom` between siblings) a small neutral interface
   in FullInt (mantissa, exponent, radix) may come when FullFloat starts (extend-only).
6. Whether C# 14 extension blocks allow conversion operators: checked in the prototype.

### 6.2 Packages

| | NuGet | vcpkg | C++ target |
|---|---|---|---|
| integers | `FullInt` | port `fullint` | `FullInt::FullInt` |
| decimals | `FullDecimal`, depends on FullInt `>= 1.0` | port `fulldecimal`, depends on `fullint` | `FullDecimal::FullDecimal` |

- Each package has its own version and release tag with a prefix: `v1.0.0` (FullInt),
  `fulldecimal-v0.1.0` (FullDecimal).
- vcpkg: a separate port. `FullDecimal.Cpp/CMakeLists.txt` builds standalone against an installed
  FullInt (`if(NOT TARGET FullInt::FullInt) find_package(FullInt)`).
- **The release tooling is FullInt-only today** (stage 5): `update-registry.sh` hardcodes
  `ports/fullint` and a one-port baseline; the portfile's `REF "v${VERSION}"`; `publish.yml` and
  `pipeline.yml` read the version from `FullInt.Core.csproj`; `pack/pack-nuget.ps1` packs FullInt
  only.
- C++ release archives: one per package. The curated vcpkg catalog will probably apply its six-month
  rule to the new port; our own registry takes it at once.
- Reserve / check the NuGet id `FullDecimal` (free on 2026-12-19).
- **Stability promise:** the text format is stable (`Parse(ToString(x))` round-trips value and
  scale); the hash is not. The form (§20): plain when scale ≥ 0 and the adjusted exponent
  (digits − 1 − scale) ≥ −28 (`1.50`, `0.0001`: every `decimal` value prints as `decimal` prints
  it), scientific otherwise (`1E+3`, `1.20E+4`, `1E-29`, `0E-40`): the text is never longer than
  the mantissa plus 30 characters.

## 7. References: correctness first, then speed

GMP has no decimal type: `mpz` integers, `mpq` exact fractions, `mpf` an old binary float (no correct
rounding, no modes, only `sqrt`; GMP's manual points new code to MPFR). MPFR (binary, correctly
rounded functions) and MPC (complex) are separate libraries on top of GMP. None is decimal.

| What | Reference | Notes |
|---|---|---|
| exact results, text, Round within `decimal`'s range | **.NET `decimal`** | not for the precision of division (96 bits: `7/3` 29 digits, `2/3` 28) |
| `+ − ×`, compare, scale, `%` | **GMP `mpq`**, Python `decimal` with `prec` above the exact size | a FullDecimal is the fraction m/10^s |
| explicit-`digits` division, rounded arithmetic, Round, Sqrt | **libmpdec / Python `decimal`** with `prec = digits` | strict precision matches directly |
| default-path division | Python `decimal` with `prec = max(19, integer digits)` | A1 |
| Exp, Ln, Log10 | **libmpdec / Python `decimal`**, half-even only | correctly rounded only with half-even; libmpdec's `allcr` flag (from memory: to verify) |
| other modes for functions, Pow, trig, Cbrt, constants | **MPFR** (C++), **`gmpy2`** (Python) | `mpmath` is not MPFR. MPFR is binary: spare bits, `mpfr_get_str` with the wanted rounding; near-ties checked separately |

- **Tooling before the skeleton** (stage 2): the Python generator (`decimal`, `gmpy2`) in
  `FullDecimal/tools`, committed vector files, the `decimal` differential harness, the C++ harness
  against libmpdec / MPFR / `mpq`.
- **Tests:** vectors for both paths (default and explicit `digits`); C# vs C++ bit-identical
  cross-checks; fuzz and property tests (`a + b − b == a`, `x / 1 == x`, rounding identities). The
  default path needs no hook: the default is a constant.
- **Speed:** C++ against libmpdec (stage 1b measures alignment with a large k, Round, printing;
  expect to lose there at large sizes and win on `×` / `÷`) and against MPFR on functions; .NET
  against `decimal` on small numbers (the compact path) and against NuGet BigDecimal packages.
- **Licences, clean room:** MPFR LGPL, libmpdec BSD, tests and benchmarks only. Outputs only; never
  read or copy their code; comments name techniques, not libraries.

## 8. FullFloat

- Binary scale: `mantissa × 2^k`, MPFR-like. Later, only if needed.
- Same API and interfaces as FullDecimal; the same `RoundingMode` from FullInt; the same resource
  rule. Reason to exist: speed for heavy computation (shifts instead of 10^k), scientific use.
- Depends on FullInt; defines the conversions with FullDecimal (§6.1 rule 4).
- Same structure: `FullFloat/FullFloat.Core|Tests|Benchmarks|Cpp`, NuGet `FullFloat`, port
  `fullfloat`. Binary splitting moves from `FullDecimal.Core/Series/` to shared sources then.
- Precision in bits. Reference and rival: MPFR.
- FullRational (exact p/q): only on demand; FullInt's Lehmer GCD is ready for it.

---

## 9. Decisions

### 9.1 The owner's decisions

| # | Decision | Where |
|---|---|---|
| O1 | The mantissa is binary (FullInt + the compact one-word form) | §2.1 |
| O2 | The default precision: one word = 19 digits; rounding at a decimal digit | §3.1 |
| O3 | The API counts precision in decimal digits | §3.1 |
| O4 | No global precision setting in 0.1-preview; a constant default + explicit overloads | §3.1 |
| O5 | No "max(default, input length)" rule | §3.1 |
| O6 | The compact form: `ulong` magnitude + sign | §2.2 |
| O7 | The prototype starts now, in parallel with FullInt | §11 |
| O8 | One-word ops and in-place division in FullInt's public API (done: bc90afa) | §5.4 |
| O9 | `RoundingMode` in the FullInt assembly: `HalfEven = 0`, `HalfUp`, `HalfDown`, `Down`, `Up` (away from zero), `Floor`, `Ceiling`; FullInt's own consumers `Divide(a, b, mode)` / `DivRemPow10(…, mode)` (shipped as `DivideByPow10(a, k, mode)`); a separate C++ header | §3.3 |
| O10 | **Q9 closed:** `MultiplyByPow10`, `DivRemPow10` (both forms; shipped as `DivRemByPow10` truncating and `DivideByPow10` rounding), `Divide(a, b, mode)`, `RoundingMode`, `GetDecimalDigitCount` are stable FullInt 1.0 API (preview.3), no `[Experimental]`; the cache stays inside | §5.4 |
| O11 | Ordinary dependency FullDecimal → FullInt `>= 1.0`; no minor pin, no lockstep; 0.1-preview may depend on 1.0.0-preview.3; stable FullDecimal after stable FullInt 1.0; C++ checks `FULLINT_VERSION` | §5.4 |
| O12 | **D1, D3, D6, D7 confirmed** (wording below) | §1, §3 |
| O13 | **A1 on the default path only**; explicit `digits` strict; the "ideal exponent" variant of C1 withdrawn | §3.2 |
| O14 | **The resource rule**: estimate before allocating, a constant limit, the same in C# and C++; covers arithmetic and functions; the value chosen at stage 9 | §3.4 |
| O15 | Rounded `Add` / `Subtract` / `Multiply(a, b, digits, mode)` and round-to-significant-digits in 0.1-preview | §3.3 |
| O16 | Conversions between siblings are defined by the younger type (FullFloat knows FullDecimal) | §6.1 |

### 9.2 Accepted (from the reviews and the FullInt session)

| # | Decision | Where |
|---|---|---|
| A1 | Never round left of the point on the default path (working precision = max(19, integer digits of the quotient)); `%` / DivRem exact | §3.2 |
| A2 | Canonical form: magnitude < 2^96 ⇒ always compact (was 2^64; changed by 1a) | §2.2 |
| A3 | The 24-byte struct and its invariants; variant B (96-bit compact mantissa, sign in the scale word), measured in 1a | §2.2, §18 |
| A4 | C++: `{ FullInt mantissa; int32_t scale; }`, a semantic mirror | §2.4 |
| A5 | Result scales: §2.5; scale overflow throws `OverflowException` | §2.5 |
| A6 | Default rounding `HalfEven`, fixed | §3.3 |
| A7 | `digits` = significant, `decimals` = after the point, in every signature | §3.1 |
| A8 | Negative scale prints in scientific form, and so does an adjusted exponent below −28 (§20); `Parse(ToString(x))` keeps the scale (in the same culture: `ToString()` is `decimal`'s current-culture "G", §24) | §6.2 |
| A9 | Comparisons through implicit conversions; `Equals(object)` only for FullDecimal | §3.5 |
| A10 | From `decimal`: the scale kept; negative zero becomes zero with the same scale | §4 |
| A11 | Stable text format promised (the invariant culture's `ToString`, §24); stable hash not | §6.2 |
| A12 | Ziv ends for rational arguments; Pow / Log(base) exact cases via `IsPerfectPower` / `IntegerRoot` | §1, §4 |
| A13 | Generic math: first `INumber` + `ISignedNumber`; `IFloatingPoint` with constants at stage 10 | §4 |
| A14 | netstandard2.0 helpers: `FullHelper.cs` linked; compact division on net48 measured in 1a | §5.2 |
| A15 | `InternalsVisibleTo` for the prototype only for measuring what is not public | §5.2 |
| A16 | The powers-of-10 cache extended inside FullInt | §5.2 |
| A17 | `GetDecimalDigitCount` (FullInt session, integer-only) is a prerequisite of **stage 4** | §11 |
| A18 | No `FullNumerics.Shared`; binary splitting in `FullDecimal.Core/Series/` | §5.2 |
| A19 | The plan as in §11 | §11 |

### 9.3 Confirmed rules from the first rounds

| # | Rule |
|---|---|
| D1 | `+ − ×` exact (Java's model), bounded by the resource rule |
| D2 | Quotient scale = the ideal exponent, raised as needed (in A5) |
| D3 | A quotient is exact when it fits the **working** precision, otherwise rounded |
| D4 | Signed `int` scale, checked (in A3 / A5) |
| D5 | Compare by sign, then adjusted exponent, only then align |
| D6 | Trailing zeros kept; `Equals`, `CompareTo`, the hash by value; the hash of §3.5 |
| D7 | No −0, NaN or Infinity |

Working rules, not contradicted, changeable until golden files freeze them: D10 (correct rounding
everywhere from the first version), D11 (from `double`: explicit cast = shortest round-trip;
`FromDoubleExact`; no implicit conversion from `double` / `float`; implicit from integers, FullInt,
`decimal`), D12 (to `double` correctly rounded), D14 (folders stay until after FullInt 1.0), D15
(`FullDecimal::FullDecimal`, standalone CMake), D17 (`decimal` only for exact results, text and
Round; `gmpy2`; `allcr`).

## 10. Open questions

| # | Question | Close by |
|---|---|---|
| Q10 | A global precision setting (not in 0.1-preview): needed at all? | after 0.1-preview |
| Q12 | A convenience precision form in words | later |
| Q13b | The function interfaces of generic math (`IRootFunctions`, `IPowerFunctions`, `IExponentialFunctions`, `ILogarithmicFunctions`, `ITrigonometricFunctions`, `IHyperbolicFunctions`): they also need `Hypot`, `ExpM1`, `Exp2`, `Exp10`, `LogP1`, `SinPi`, `SinCos`, … | later (extend-only) |
| Q14 | The neutral sibling-conversion interface in FullInt | when FullFloat starts |

Closed by stage 11 (§30): **Q20** (the prototype removed; `FullDecimal.Benchmarks` took over).

Closed by the owner after 10.1 (§29.10): **Q17** (serialization on every target: the JSON converter
also on netstandard2.0 through the `System.Text.Json` package, and a stable binary form; FullInt is
asked for the same JSON), **Q19** (functions, formats and generic math ship in 0.1-preview).

Closed by 10.1 step C (§29.7): **Q18** (`DefaultDigits`, `MaxScale` are static properties in C#; C++
keeps `static constexpr`).

Closed by 10.1 step B (§29.6): **Q16** (`(FullDecimal)double`: the shortest round trip, the closest of
the shortest, with the scale of .NET's round-trip text, on every platform and in C++).

Closed by 10 (§28): **Q6** (JSON: a string of the invariant text, as FullInt; a string or a number
read), **Q13** first part (`IFloatingPoint` with the 19-digit constants as explicit members).

Closed by 9c / 9d (§27): **Q7** (the resource limit stays 10^9 digits; functions up to 5·10^8 digits).

Closed by 9b (§26): **Q8b** (exact cases and their scales, the exceptions of the logarithms and the
fractional power).

Closed by 9a (§25): **Q5** (the root's ideal scale ceil(scale / n), as the vectors), **Q8** roots
and negative-n `Pow` (the rest moved to Q8b).

Closed by 4 (§20): **Q4** (accessors), **Q5** margin part (±(2^30 − 64) stays), **Q15** (the
one-return form stays).

Closed by 1b (§19): **Q2** (where FullInt needs speed: the list in §19).

Closed by 1a (§18): **Q1** (layout: variant B), **Q3** (C# 14 extension blocks allow operators but
not conversion operators, CS9282: conversions stay on the type), **Q11** (the 96-bit compact form
covers the chain; no two-word form needed).

(Q9 closed by O10.)

## 11. Plan

Rules for every stage: C# first, the C++ mirror in the same or the next commit (principle 8); tests
against the references from stage 2 on; a stage is done only when its exit criterion is met.

| Stage | What | Needs | Done when | Parallel with |
|---|---|---|---|---|
| **1a** ✅ done (§18) | C# layout spike in `FullDecimal/FullDecimal.Prototype` (`FullHelper.cs` linked; FullInt's public methods of §5.4, local stand-ins with the same signatures where the FullInt session has not delivered yet): compact `+ × ÷` against `decimal` on net8 and net48, incl. compact division; the chain `a / b * c`; conversion operators in extension blocks | — | measured; the layout written into §2.2; Q1, Q3 closed; Q11 data; signature feedback sent to the FullInt session | 1b, 2, 3 |
| **1b** ✅ done (§19) | C++ cost of the binary mantissa against libmpdec, 1 to 10^4 words: alignment with a large k, Round, printing; the benchmark harness stage 11 reuses | libmpdec built | a table in docs; a list of FullInt hotspots; Q2 closed | 1a, 2 |
| **2** ✅ done (§19) | Reference tooling: the Python generator (`decimal`, `gmpy2`) in `FullDecimal/tools` with vectors for both division paths (default: prec = max(19, integer digits); explicit: prec = digits), vector files, the `decimal` differential harness (C#), the C++ harness (libmpdec, MPFR, `mpq`) | the rules of §3 (fixed) | generator committed; harnesses run a trivial suite in CI | 1a, 1b |
| **3** | FullInt prerequisites, by the FullInt session, in FullInt 1.0 preview.3: `RoundingMode`, `Divide(a, b, mode)`, `MultiplyByPow10`, `DivideByPow10`, `DivRemByPow10`, `GetDecimalDigitCount`, `IntegerSqrt(Rem)` / `IntegerRoot(Rem)` / `IsPerfectPower`; the cache with a memory bound; C# and C++ | 1a feedback on signatures | released in preview.3, tested against BigInteger / GMP | 1, 2 |
| | **Status 2026-12-24:** all on master and tested (f20a9af, 95b9da4, 41a6de6, 4dcaab1, 18a6c84); the audit's I20 too (75c849b: a surely-zero quotient from the bit length, the last long 10^k and 5^k kept, `Round(x, 2)` of 100,000 digits 20 µs instead of 570 µs). The version is 1.0.0-preview.3 in the tree (c629777, audit B4), not yet on nuget.org. Still open for FullInt: large ToString / Parse (§19). FullDecimal builds against the tree until then, the release against the tag (§29.8) | | | |
| **4** ✅ done (§20) | Skeleton core: the struct and invariants, `+ − ×`, compare / Equals / the hash, conversions from integers and FullInt, invariant Parse / ToString (scientific form for negative scale); the C++ mirror | 1a, 2, `GetDecimalDigitCount` | golden vectors and `decimal` differential tests pass in C# and C++; Q4, Q5 (margin) closed | — |
| **5** ✅ done (§23; the dry run green on GitHub, §29.8) | Release tooling for two packages: NuGet id, `pack`, `publish.yml` / `pipeline.yml` per package, vcpkg port `fulldecimal`, `update-registry.sh` for two ports, prefixed tags, the `FULLINT_VERSION` check; binary serialization decided (Q6) | 4 | a dry-run release of both packages from CI (artifacts, no upload) | 6 |
| **6** ✅ done (§21) | Skeleton rest: Round / Truncate / Floor / Ceiling with `RoundingMode`, round-to-significant-digits, `%`, DivRem, conversions with `decimal` and `double` (D11, D12), mixed operators | 4 | references pass, all modes | 5 |
| **7** ✅ done (§22) | Division and rounded arithmetic: the default path (A1), the explicit path (strict `digits`), D3, the ideal exponent; `Add` / `Subtract` / `Multiply(a, b, digits, mode)`; the resource rule's mechanism with a provisional limit | 6, FullInt preview.3 | references pass for both paths at precisions 1..10^4 in all modes; `x / 1 == x`, `x / 1.0 == x` properties | — |
| **10.1** ✅ done (§29.5-§29.9; Trusted Publishing waits for the owner) | **Audit fixes (§29.3)**: A termination and resources; B parity and platforms; C API before the preview; D the release path; E docs | the audit, 10 | every scenario of §29.2 answers in milliseconds or throws `OverflowException` before allocating, with tests and vectors for each class; a green dry-run release from GitHub CI | — |
| **7.1** | **0.1-preview** on FullInt 1.0.0-preview.3: NuGet + C++ archive + port in our registry; "Coming from decimal" page, OPERATIONS-style reference, CHANGELOG | 5, 7, **10.1**, FullInt preview.3 on nuget.org | published | 11 |
| **8** ✅ done (§24) | Formats: `decimal`'s format strings and NumberStyles, cultures | 6 | every format in every culture against `decimal` within its range (the FullInt text-test approach) | 7.1 |
| **9** | Functions, each sub-stage done when it matches the gmpy2 / libmpdec vectors in all modes: **9a** roots (Q8 decided first); **9b** Exp, Log family, Pow; **9c** trig, inverse, hyperbolic; **9d** constants. The resource limit's final value (Q7) | 7; `IntegerRoot`, `IsPerfectPower` | per sub-stage | 10 |
| | **Status 2026-12-23: done** (§25-§27): roots and powers, Exp / Log family / fractional Pow, trigonometry, inverse and hyperbolic functions, π and e, all correctly rounded in every mode, C# and C++ | | | |
| **10** | Generic math (net8): `INumber` + `ISignedNumber`; `IFloatingPoint` with constants decided (Q13); JSON (Q6) | 7 | the FullInt generic-math test approach passes | 9 |
| | **Status 2026-12-23: done** (§28) | | | |
| **11** 🔄 first part (§30) | Benchmarks and speed: .NET vs `decimal` and NuGet BigDecimal packages; C++ vs libmpdec and MPFR; speed work in FullInt first. From the audit: π by binary splitting (M6), the `"N2"` format cache (M7), `Acosh` / `RootN` of huge arguments (M8), the speed of the functions at 19 digits; `FullDecimal.Benchmarks` replaces the prototype (Q20) | 1b harness, 9, 10.1 | published tables in docs/benchmarks | 7.1 |
| | **Added 2026-12-24 (§30):** **11b** the functions at thousands of digits by binary splitting (`exp` by the bit-burst method, `ln` and `pow` from it, `sin` / `cos`, `atan`; `Series/`, shared with FullFloat later): against MPFR 0.23-0.42 at 10⁴ digits; **11c** `sqrt` and the division against MPFR (0.26-0.37, 0.33-0.6: the decimal scaling here, FullInt's division to the FullInt session); **11d** the small `decimal` gaps in .NET (the comparison of different scales, `Round`, the hash: 0.6-0.9); **11e** `mul` of short values in C++ (0.7 of libmpdec / MPFR, no compact form); for the FullInt session: long `ToString` / `Parse` (0.27-0.66 of libmpdec). From the first list: M8 done (`RootN(2, 50000000)` 36 ms and 27 MB since 10.1 step A; `Acosh(1E+100000000)` 3 ms instead of 4.6 s and 628 MB: x − 1 is built only below 10); the published tables still open. None of these is needed for 0.1-preview | | | |
| **12** | Stable FullDecimal after stable FullInt 1.0 | FullInt 1.0, 8-11 | released | — |
| **13** | Later: Q10-Q14, fused kernels (×10^k + add), multithreading per the FullInt 1.x plans, FullFloat | — | — | — |

Docs at the first preview (written: [FULLDECIMAL_OPERATIONS.md](FULLDECIMAL_OPERATIONS.md), `FullDecimal/CHANGELOG.md`, `FullDecimal/pack/README.md`): a **"Coming from decimal"** page (the default precision 19 instead of
28-29 and the explicit overloads; exact `+ − ×` and rounding in loops (`Multiply(a, b, digits,
mode)`); no negative zero; no NaN; no 28-digit limit; `default(FullDecimal)` is zero, unlike
FullInt's `null`), an OPERATIONS-style reference, README, CHANGELOG. CI matrix: 32-bit, ARM, net48,
as FullInt.

---

## 12. First review notes (2026-12-20)

An independent review of the first draft by a second model, read-only; `decimal` claims measured on
this machine, Python's context printed, the rest from the repository or memory. Condensed.

**Factual corrections**
1. The quotient scale was a false choice: `decimal` already follows the ideal exponent (`1.00/1 =
   1.00`, `6.0/2 = 3.0`, `2.0/1.0 = 2`, `1/4 = 0.25`). → §2.5.
2. `decimal` is no 28-digit reference for division (96 bits: `7/3` 29 digits, `2/3` 28). → §7.
3. `MidpointRounding` on netstandard2.0 / .NET Framework has only `ToEven` and `AwayFromZero`. → O9.
4. "ToString / Parse cheap" is wrong with a binary mantissa; alignment / rounding at large k are not
   linear; libmpdec uses base-10^19 words. (k ≤ 19 is a one-word pass.) → §2.6, O1.
5. Principle 6 contradicted principle 1: the specification and Python round `+ − ×` too; exact
   `+ − ×` is Java's model. → §1, D1.
6. Python: `exp`, `ln`, `log10` correctly rounded with half-even only; libmpdec needs `allcr`; power
   only "almost always". → §7.
7. `mpmath` is not MPFR; use `gmpy2`. → §7.
8. The `[Experimental]` polyfill works, reported by C# 12+ only. (Later moot: O10.)
9. Verified correct: `1.50m + 1 = 2.50`; `decimal` equality / hash by value; `-0.0m` keeps its sign;
   `(decimal)double` 15 digits; Python prec 28 half-even; Java `equals` vs `compareTo`,
   `intCompact`; GMP `mpq` / `mpf`; `mpfr_get_str` rounding; one version per vcpkg port.

**Design flaws and gaps**
1. Struct over a mutable class: copy at the boundary. → §2.3.
2. Two heap objects per value: the compact path. → §2.2, O6.
3. "Exact whenever it terminates" needs a GCD per division. → D3.
4. An ambient context breaks determinism. → O4.
5. max(default, input digits) proposed. → rejected, O5.
6. Signed scale as a DoS vector: compare by adjusted exponent, checked scale. → D5, §2.2, §3.4.
7. Value hash with kept zeros: modular hash. → §3.5.
8. A Span layer freezes the word order. → §5.4.
9. Pin one minor while experimental. → later moot: O10, O11.
10. `FullDecimal::FullDecimal`; `find_package` guard. → §6.2.
11. The restructure touches ~300 paths: move after 1.0. → §5.3.
12. Generic math limits. → A13.

## 13. Notes from the FullInt session (2026-12-21)

1. **Binary mantissa only** (owner): consistent with the project's history; a base-10^19 engine would
   be a second FullInt; the prototype measures the cost instead of choosing the radix. → O1.
2. **Default precision one word** (owner): rounding by decimal digit; floor(64·n·log10 2) digits; the
   compact field a `ulong` + sign; less than `decimal`'s 28: on the "Coming from decimal" page;
   digits in the API. → O2, O3, O6.
3. **Global + per-operation precision** (owner): per operation by overloads; globally first an
   application setting read once, later revised to none in 0.1-preview; no max-with-inputs rule.
   → O4, O5.
4. **Text corrections:** `GetDecimalDigitCount` is an instance method in the 1.0 API;
   `IntegerSqrt(Rem)` in preview.3; GCD / LCM done (Lehmer, a703ba8); principle 7 clarified.
5. **Work order:** the prototype now, in parallel. → O7.
6. **`default(FullDecimal)` is zero**, unlike FullInt's `null`.

## 14. Second review notes (2026-12-21)

A second review (architecture, reuse, representation, plan), read-only, checked against the code.
Condensed; outcomes named.

**Conflicts**
- **C1** At 19 digits `x / 1 != x` for long integers; `(a*b)/b != a`. Never round left of the point;
  `%` / DivRem exact. → A1 (default path only: O13).
- **C2** Result scale defined only for `/`. → §2.5.
- **C3** A read-once global vs determinism and tests: an invalid value must throw; environment before
  `AppContext`; C++ environment only (a build setting in a static library is an ODR trap); libraries
  use explicit overloads; the default rounding mode unstated. → O4 (no setting now; these rules if
  one comes), A6.
- **C4** The compact invariant must be by word, always normalized. → A2.
- **C5** The hash needs `FullInt mod ulong` without allocation. → O8 (done).
- **C6** Ziv ends for rational arguments; exact cases a finite list; a resource policy missing.
  → A12, O14.
- **C7** Function interfaces depend on the default; defer. → A13.
- **C8** netstandard2.0 lacks `BigMul(ulong)`, `UInt128`, `BitOperations`; no stable 128/64
  division; `MidpointRounding` directed values. → A14, §3.3.
- **C9** Copy at the boundary verified; a benign race on the owned flag. → §2.3.

**Architecture and reuse:** the powers cache exists privately (extend it); the prototype needs
`InternalsVisibleTo` to measure fairly (later: public methods first, O10); missing one-word
primitives (done); `GetDecimalDigitCount` on every rounding path; `FullNumerics.Shared` premature;
no compact split in C++; vcpkg / CI / pack are FullInt-only. → §5, §6.

**Representation:** the 24-byte struct and invariants. → A3.

**Plan:** split stages 1, 3 (skeleton), 7 (functions); reference tooling before the skeleton; C++
per stage; release tooling after the core skeleton; 0.1-preview after division. → §11.

## 15. Decisions after the second review (2026-12-21)

As received from the FullInt session with the owner's decisions; condensed.

1. No global precision setting in 0.1-preview. → O4.
2. One-word operations public in FullInt preview.3 (done since: bc90afa). → O8.
3. `RoundingMode` in the FullInt assembly with the specification's / Java's names. → O9.
4. Accepted: C1, C4, C6, C7, C8, `InternalsVisibleTo` for the prototype, extend the cache,
   `GetDecimalDigitCount` by the FullInt session, no compact form in C++, no `FullNumerics.Shared`,
   the 24-byte struct, the plan split. → A1-A19.
5. Answers: never round left of the point; the scale table of §2.5 with `OverflowException`;
   negative scale in scientific form with a round-trip; comparisons through implicit conversions,
   `Equals(object)` only for FullDecimal; from `decimal` keep the scale, −0 → 0; `digits` vs
   `decimals`; stable text, unstable hash.

## 16. Third review notes (2026-12-21)

A third review by a second model: readiness, the main session's three comments, remaining global
issues; read-only, the one-word FullInt methods verified in the code (bc90afa). Condensed.

**Verdict:** ready to start 1a / 1b / 2; before the division vectors: the A1 variant and whether it
applies to explicit `digits`; the owner's yes on D1, D3, D6, D7.

**The main session's comments**
1. *C1 via the ideal exponent* (working precision down to the ideal scale, to bound `1E+1000000 / 3`):
   the claims hold, but it makes results depend on the inputs' representation (`1E+25 / 3` 19
   digits vs `10000000000000000000000000 / 3` 25: O5's objection) and loses `x / 1.0 == x`. No rule
   is both value-only and bounded by input length; the blow-up exists in exact `+` too
   (`1E+1000000 + 1`). Recommended: A1 value-only on the default path, explicit `digits` strict, a
   resource rule for all arithmetic; D3 "working precision". → O13, O14, D3.
2. *Family dependency rule*: agreed, with amendments: generic-math conversions between siblings need
   one side to know the other (a neutral interface in FullInt later); decimal → binary needs a
   precision and a mode (the receiver owns it); conversion operators must live in one of the two
   types (extension blocks probably cannot declare them: unverified); a one-minor pin breaks at two
   siblings (later moot: O11); C++: vcpkg has only minimum versions, so check the version macro;
   `RoundingMode` in its own header. → §6.1, O11, O16.
3. *Exact `×` grows*: not a flaw in D1, but ship rounded `Multiply` / `Add` / `Subtract` overloads
   and round-to-digits in 0.1-preview (they also match Python's semantics); measure `a / b * c`
   (leaves the compact form). → O15, 1a.

**New global issues**
1. Explicit `digits` must be strict or stage 7 fails against libmpdec. → O13.
2. `IFloatingPoint<T>` inherits `IFloatingPointConstants<T>`: A13 contradicted itself. → A13 revised.
3. No A1 analogue for roots: `Sqrt(x²) != x`; roots by max(precision, integer digits of the root),
   functions strict; negative-n `Pow` missing from the table. → Q8, §2.5.
4. `GetDecimalDigitCount` is a stage 4 prerequisite (D5, scientific ToString). → A17.
5. `RoundingMode` details freeze at FullInt 1.0: `HalfEven = 0`; a FullInt consumer
   (`Divide(a, b, mode)`, rounding `DivRemPow10`); `Up` = away from zero. → O9.
6. 0.1-preview was gated by FullInt 1.0 + a later release (Q9). → O10, O11.
7. The resource rule must depend on the arguments only. → O14.
8. The default-path test hook is a leftover. → removed.

## 17. Final decisions after the third review (2026-12-21)

As received from the FullInt session with the owner's decisions; condensed. General rule: the
architecture is agreed; details not frozen by golden files may change during the work.

1. **Q9 closed: the primitives are stable FullInt 1.0 API** (preview.3), no `[Experimental]`:
   `RoundingMode` (`HalfEven = 0` default, `HalfUp`, `HalfDown`, `Down` toward zero, `Up` away from
   zero as Java, not toward +∞, `Floor`, `Ceiling`; a small separate C++ header);
   `Divide(a, b, RoundingMode)` (FullInt's own consumer of the enum); `MultiplyByPow10(result, a,
   int k)`; `DivRemPow10(q, r, a, int k)` truncating and `DivRemPow10(q, a, k, RoundingMode)`
   rounding; `GetDecimalDigitCount()` next, integer-only. One-word operations done:
   `Multiply(result, a, ulong)`, `ulong DivRem(q | null, a, ulong)`, `DivRem(q, r, a, b)`. The
   powers-of-10 cache and the reciprocals stay inside FullInt. The dependency is ordinary `>= 1.0`:
   no minor pin, no lockstep releases; 0.1-preview may depend on 1.0.0-preview.3; stable FullDecimal
   after stable FullInt 1.0; C++ checks `FULLINT_VERSION`. The prototype works through these
   methods; inconvenient signatures go back to the FullInt session before stable 1.0;
   `InternalsVisibleTo` only for measuring what is not public. → O10, O11, §5.
2. **D1, D3, D6, D7 confirmed**: D1 bounded by the resource rule; D3 "fits the working precision";
   D6 with the hash (m mod p) · (10⁻¹)^scale mod p, p = 2^61 − 1, `m mod p` through
   `FullInt.DivRem(null, m, p)`, powers of 10⁻¹ from a table, exponentiation for large scales; D7.
   → O12, §3.5.
3. **A1 by the third review's scheme**: the default path only; explicit `Divide(a, b, digits, mode)`
   rounds to exactly `digits`; the ideal-exponent variant withdrawn. → O13.
4. **The resource rule** (Q7 widened to arithmetic): estimate the result length from exponents and
   input lengths before allocating; a constant limit (not a setting, not memory- or time-based) so
   C# and C++ throw in the same places; the value chosen at stage 9. → O14.
5. **The rest accepted:** `GetDecimalDigitCount` at stage 4; rounded `Add` / `Subtract` /
   `Multiply(a, b, digits, mode)` and round-to-significant-digits in 0.1-preview; measure
   `a / b * c` in 1a; the test hook removed; A13 first `INumber` + `ISignedNumber`, `IFloatingPoint`
   at stage 10. Deferred: roots / functions precision and negative-n `Pow` (before 9a); the sibling
   conversion interface (when FullFloat starts). Conversion operators: check in the prototype whether
   C# 14 extension blocks allow them; the rule: conversions are defined by the younger family type
   (FullFloat knows FullDecimal, not the reverse). → O15, O16, A13, A17, Q3, Q8, Q14.
6. **Start 1a, 1b and 2 in parallel.**

## 18. Stage 1a results (2026-12-21)

The spike lives in `FullDecimal/FullDecimal.Prototype` (thrown away later; kept in the repo as the
record of the measurements). It uses only FullInt's public API, links `FullHelper.cs`, and the
competitors only in its checks and benchmarks: libmpdec 4.0.1 (BSD, built from source into
`out/thirdparty`, P/Invoke) and ExtendedNumerics.BigDecimal (NuGet). FullDecimal itself uses neither.

**What was built:**
- `ProtoDecimal`: the layout of the first drafts (compact = 64 bits, `_flags` for the sign);
- `Proto96`, **variant B**: the same 24 bytes, a 96-bit compact mantissa (`_lo` + `_hi`), the sign
  in the scale word; own arithmetic;
- `ProtoDec`, **variant A**: a `System.Decimal` inside the compact form (32 bytes), `+ ×` delegated
  to it with an exactness check;
- for each: `+ − ×` and the default-path division (19 digits, HalfEven, A1, the ideal scale), a
  compact fast path and the big path through FullInt; the strict `Divide(a, b, digits)`;
- `Reference`: a naive `BigInteger` implementation of the same rules, one digit at a time.

**Correctness:** 569,125 checks on net8 and 142,271 on net48 (against `decimal` in its range, against
the reference, compact against big path, the canonical form, no sign on zero), and 11,750 random
differential checks against libmpdec up to 2,000 digits (`+`, `×`, the default and the strict
division): no failures. Found on the way:
- a rounding carry to 10^19 dropped the scale to −1 against A1, in the prototype and in the rule
  itself: after a carry a digit is dropped only while the scale stays ≥ 0. A case for the golden
  vectors (stage 2): `9999999999999999999.5 / 1 = 10000000000000000000`;
- `decimal` drops the scale of a zero product (`0.0000000000m * x == 0m` with scale 0): a
  difference for the "Coming from decimal" page. *Corrected in §24:* `decimal` caps a product's
  scale at 28 (`0.0000000000m * 1e-19m` is zero with scale 28) and gives a plain `0` only when the
  scales add up far beyond (two scales of 28); the same on .NET 8 and .NET Framework.

**Small values, compact form against `decimal`** (ns per operation, money-like operands; in-run
comparison on a busy machine, so ±20%; no allocations anywhere):

| | .NET 8: decimal | .NET 8: B | .NET 10: decimal | .NET 10: B | net48: decimal | net48: B |
|---|---|---|---|---|---|---|
| `+` | 5.0 | 5.2 | 4.9 | 4.2 | 10.1 | 10.5 |
| `+`, other scales | 5.8 | 8.4 | 6.0 | 6.0 | 18.8 | 17.1 |
| `×` | 5.6 | 5.7 | 3.7 | 3.9 | 17.1 | 12.2 |
| `÷` (default path) | 45 | 32 | 29 | 30 | 117 | 91 |
| `a / b * c` | 81 | 39 | 64 | 38 | 257 | 98 |

- The 64-bit layout had the same `+ ×` but the chain leaves its compact form: 140 ns and 337 bytes
  on .NET 8. Variant B keeps it compact.
- Variant A (decimal inside) was slower than B everywhere and 55-67 ns for `+ ×` on net48 (the
  exactness checks around decimal's own work): rejected; FullDecimal needs no `System.Decimal`.
- Before the hot path rules of §2.2, `+ ×` of every variant took about twice `decimal`'s time on
  .NET 8 (9-13 ns), while the same IL ran at 3.3 ns on .NET 10. The cause was the .NET 8 JIT, not
  the layout: a 16-byte struct without a GC reference behaved the same, and the same code with
  one return point ran at 2.6 ns. The one-return form costs about 25% on .NET 10 (Q15).
- The big path entry (a 19-digit × 19-digit product) is slower in B (127 ns against 74) only
  because the prototype's B converts through `ProtoDecimal` there; the real code has one big path.

**Many words, net8** (`Proto` = the binary mantissa through FullInt; libmpdec in place through
P/Invoke; a quick look, stage 1b repeats it natively in C++):

| words (digits) | operation | Proto | libmpdec | ExtendedNumerics |
|---|---|---|---|---|
| 1 (19) | `+` | 10 ns | 25 ns | 175 ns |
| 64 (1216) | `×` | 1.7 µs | 18.7 µs | 90 µs |
| 64 | `÷` | 11.6 µs | 25.4 µs | 9.5 ms |
| 64 | ToString | 5.8 µs | 3.5 µs | 23 µs |
| 256 (4864) | `+` | 179 ns | 576 ns | 334 µs |
| 256 | `×` | 15.5 µs | 712 µs | 1.36 ms |
| 256 | `÷` | 54 µs | 649 µs | 464 ms |
| 256 | ToString | 35 µs | 13.8 µs | 319 µs |

- The binary mantissa (O1) pays off: `×` and `÷` 2-46× faster than libmpdec (FullInt's kernels).
- Printing is the expected weak spot (libmpdec's words are base 10^19): 1.6-2.5× slower from 64
  words; FullInt's decimal conversion is where to speed up (Q2, stage 1b).
- ExtendedNumerics, the managed rival, is 10-8,000× slower.

**Other findings:**
- C# 14 extension blocks allow operators but not conversion operators (CS9282): Q3 closed.
- `FullHelper.cs` branches on `NETSTANDARD2_0`: FullDecimal.Core targets netstandard2.0 + net8.0
  as FullInt.Core does (or defines the symbol).
- BenchmarkDotNet 0.14 needs the .NET 8 SDK for a net8 job; with only SDK 10 the exes run
  `--inProcess`, one per target.

## 19. Stages 1b and 2 results (2026-12-21)

### 19.1 Stage 1b: the binary mantissa against libmpdec (C++)

`FullDecimal/FullDecimal.Cpp/bench/mantissa_vs_mpdec.cpp` (target `fulldecimal_bench_mpdec`):
each FullDecimal operation built from FullInt's public methods against libmpdec's own, 1 to 10,000
words (19 to 192,659 digits), results compared with libmpdec's (0 mismatches). Full table:
`docs/benchmarks/2026-12-21-fulldecimal-1b-mantissa-vs-mpdec.md`. Ratio = libmpdec / FullInt
(> 1: FullInt faster):

| op | 1 word | 64 words | 1,024 words | 10,000 words |
|---|---|---|---|---|
| `+`, same scale | 3.8 | 4.7 | 5.3 | 4.2 |
| align by 7 digits, then `+` | 2.4 | 4.8 | 4.8 | 4.7 |
| align by D digits, then `+` | 2.3 | **0.14** | **0.03** | **0.02** |
| `×` exact | 3.2 | 14.7 | 23.3 | 15.1 |
| `÷` to D digits | 5.5 | 6.4 | 21.2 | 13.7 |
| cut 7 digits (Round) | 1.5 | 0.48 | 0.48 | 0.59 |
| cut D/2 digits | 1.5 | **0.14** | **0.01** | **0.01** |
| cut all but 7 digits | 1.3 | **0.03** | **0.0005** | **0.00002** |
| ToString | 1.2 | 0.63 | **0.19** | **0.07** |
| Parse | 1.4 | 1.6 | 0.54 | **0.23** |
| digit count | 0.38 (3.9 ns) | 0.06 (25 ns) | 0.05 (30 ns) | 0.38 (4 ns) |

**Where FullInt needs speed for FullDecimal (Q2 closed), by priority, for the FullInt session:**
1. **`DivideByPow10` / `DivRemByPow10` with a short quotient** (k close to the digit count:
   `Round(x, 2)` of a value with a long fraction): 1.05 ms at 10,000 words against 19 ns. The
   quotient comes from the top words; only the remainder's half test needs a pass over the value
   (O(n), no division, no 10^k beyond its top words). The largest gap and an ordinary operation.
2. **Decimal conversion at large sizes:** ToString 14× and Parse 4× slower than libmpdec at 10,000
   words (2.5× and 1.9× at 1,024). Base-10^19 words make it linear for libmpdec; FullInt's
   divide-and-conquer conversion is where a decimal type spends its printing time. Both FullInt and
   FullDecimal gain.
3. **`DivideByPow10` with a small k on mid sizes** (cut 7 digits: 2× libmpdec from 16 words; a
   jump from 16 ns at 4 words to 116 ns at 16 words): a one-word divisor pass; worth a look.
4. **`MultiplyByPow10` / `DivideByPow10` with a large k (≈ D):** the cost of one multiplication
   (by 5^k) or division, inherent to the binary mantissa. FullDecimal's answer is to align or
   divide only when the result needs it (compare by the adjusted exponent first, D5; Round with a
   short quotient through item 1).
5. **`GetDecimalDigitCount`:** 4-30 ns, against a field read. FullDecimal keeps the digit count of
   the big form in the struct: `_lo` / `_hi` are unused there (stage 4).

Everything else wins clearly: `+`, small alignments, `×` (up to 23×) and `÷` (up to 21×) - the
binary mantissa (O1) pays off where the arithmetic is.

### 19.2 Stage 2: the golden vectors and the harnesses

- **The generator** `FullDecimal/tools/gen_vectors.py` (README beside it): deterministic, one
  random stream per file; 13 files, about 47,000 cases, 3.9 MB in `FullDecimal/vectors/`: `add`,
  `sub`, `mul`, `cmp`, `div` (default path), `divd` (explicit `digits`, 7 modes), `round`,
  `roundsig`, `rem`, `divrem`, and `sqrt` / `exp` / `ln` for the later stages. Every case computed
  twice: Python `decimal` (libmpdec; exact gmpy2 integer roots for `sqrt` in directed modes; MPFR
  bounds for `exp` / `ln`) and an independent naive integer implementation of our rules; no
  disagreement. `--check` regenerates and compares: Python 3.12 / libmpdec 2.5.1 / gmpy2 2.1.5
  reproduce the files written with 3.14 / 4.0.0 / 2.3.2 exactly.
- **The C++ harness** `FullDecimal.Cpp/tests/vectors_mpdec.cpp` (CTest `vectors_mpdec`): every
  case recomputed with libmpdec 4.0.1 from C++, the rules written again: 44,313 checks, 0
  failures (MSVC and GCC); skipped only `sqrt` in directed modes (libmpdec's functions are
  half-even only). From stage 4 it checks C++ FullDecimal.
- **The C# harness**: `FullDecimal.Prototype` mode `vectors`: 34,599 checks on the operations the
  prototype has, 0 failures; moves to `FullDecimal.Tests` at stage 4.
- **CI:** `.github/workflows/fulldecimal.yml` (on changes under `FullDecimal/`): the generator's
  `--check` and the C++ harness, on Ubuntu 24.04 with libmpdec built from the release tarball
  (checked by SHA-256). Verified in a local Ubuntu 24.04 container; not run on GitHub yet.
- **Found by the vectors** (all fixed in the prototype; cases kept in the files):
  - `Divide(1000, 5, 2)` is `20e1`: an exact quotient takes the scale closest to the ideal one
    that fits `digits` (zeros padded back toward it), not only stripped;
  - the default-path carry handled by a "redo with prec + 1" against libmpdec was wrong when the
    redo is inexact too: an inexact result with a positive exponent is re-expressed at exponent 0;
  - libmpdec ORs its status flags into the caller's variable: pass it zeroed (a garbage Inexact
    flag had triggered that redo needlessly);
  - comparing by subtraction across extreme scales (`1e-1073741760` against `1e1073741760`) tries
    to build 2^31 digits: compare by sign and adjusted exponent first (D5) - a rule for stage 4.
- **Open for the rules, noted by the generator** (decide by the stages named): the scale of an
  exact `Sqrt` for an odd scale (Q5, before 9a; the vectors follow the specification's ideal
  exponent); the scales of exact `Exp` / `Ln` results (Q8); the exception for `Sqrt` of a negative
  value and `Ln` of x ≤ 0; `Round` to more decimals pads zeros (scale = decimals), unlike .NET's
  `Math.Round`: a line for the "Coming from decimal" page.

## 20. Stage 4 results (2026-12-22)

**What exists:**
- **C#** `FullDecimal/FullDecimal.Core` (assembly `FullDecimal`, namespace `FullNumerics`,
  netstandard2.0 + net8.0, `ProjectReference` to FullInt.Core, FullInt's public API only,
  `FullHelper.cs` linked): the struct of §2.2 (variant B, 24 bytes) with its invariants; `+ − ×`
  with the compact paths ported from the prototype under the hot path rules; unary −, `Abs`,
  `Negate`, `Add` / `Subtract` / `Multiply`; `Compare` (D5) / `Equals` / `==` / `<` …, `Min` / `Max`;
  the hash of §3.5; implicit conversions from every integer type, FullInt and `decimal` (A10);
  invariant `Parse` / `TryParse` / `ToString`; `StripTrailingZeros`.
- **C++** `FullDecimal.Cpp`: `include/fullnumerics/FullDecimal.h`, `src/FullDecimal.cpp`, target
  `FullDecimal::FullDecimal` (static), `{ FullInt mantissa; int32_t scale; }`, the same operations,
  the in-place `Add(r, a, b)` / `Subtract` / `Multiply`, `std::hash`, the `FULLINT_VERSION` check.
- **Tests:** `FullDecimal/FullDecimal.Tests` (MSTest, net8.0 + net48): the vectors `add`, `sub`,
  `mul`, `cmp` (each number token also through Parse, the constructor and the text round trip;
  equal pairs by the hash), 3 × 200,000 differential cases against `decimal` (conversion and text,
  exact `+ − ×`, compare / equality / hash), the invariants (canonical form, unsigned zero,
  `default`, the mantissa never shared), text, parse rejects, the scale range. 17 tests, 0
  failures on net8.0 and net48. C++ `fulldecimal_tests` (CTest, no libmpdec needed): the same
  vectors plus the in-place forms and the core cases: 102,477 checks, 0 failures on MSVC and GCC
  (Ubuntu 24.04).
- **CI** (`fulldecimal.yml`): the C++ tests join the vector job; a .NET job on Linux (net8.0) and
  Windows (net8.0 + net48). Not run on GitHub yet (not pushed).

**Decisions taken here (changeable until frozen by a release):**
- **Q4:** public `Mantissa` (a copy), `Scale`, `Sign`, `IsZero`, `IsNegative`, `Precision` (digits
  of the mantissa, 1 for zero, as Java's `precision()`), `StripTrailingZeros()` (100 → `1E+2`, zero →
  scale 0, as Java); `Zero`, `One`, `MinusOne`, `MaxScale`.
- **Q5 (margin):** ±(2^30 − 64) stays.
- **Q15:** the one-return form stays (it keeps .NET 8 on par with `decimal`; .NET 10 pays ~25% and
  stays on par).
- **The text form bounded** (amends A8): the plain form only while the adjusted exponent is ≥ −28;
  below it scientific (`1E-29`). Found by the vectors: the plain form of `1e-1073741760` is a
  billion zeros (the vector tests took 40 s each, 35 ms after). −28 keeps every `decimal` value in
  `decimal`'s own text.
- **Every small integer type has its own implicit conversion** (`sbyte`, `byte`, `short`, `ushort`,
  `char`): with `int` and `uint` alone, `byte` is ambiguous (CS0457).

**Found on the way:**
- `FullInt.GetBitLength()` counts a negative value in two's complement (BigInteger's rule):
  −2^96 reports 96 bits. The compact test goes by the magnitude's words instead; the vectors caught
  it (2^96 boundary cases).
- `Precision` of zero must be 1: the digit count of the compact form had returned 0.

**A quick timing** (not a benchmark: interleaved minimum of 40 rounds, 1024 money-like pairs, the
machine about 40% busy; ns per operation):

| | .NET 8 decimal | .NET 8 FullDecimal | net48 decimal | net48 FullDecimal |
|---|---|---|---|---|
| `+` | 7.8 | 5.7 | 8.0 | 11.0 |
| `+`, other scales | 8.5 | 7.6 | 14.6 | 14.1 |
| `−` | 7.9 | 6.3 | 8.1 | 11.2 |
| `×` | 7.5 | 6.2 | 13.2 | 8.3 |
| compare, other scales | 4.5 | 5.9 | 9.4 | 8.9 |

The production struct keeps the prototype's speed: on par with `decimal`, no allocation. The
compare of other scales has no compact shortcut yet (it computes both digit counts); to look at in
stage 11.

**Left for later stages:** the resource rule (stage 7: a far alignment of two non-zero values, e.g.
`1E+1073741760 + 1E-1073741760`, still tries to build the full mantissa); caching the digit count
of the big form in its unused `_lo` / `_hi` (§19); install rules and `find_package(FullDecimal)`
(stage 5).

## 21. Stage 6 results (2026-12-22)

**What exists (C# and C++ alike):**
- **Rounding:** `Round(x)`, `Round(x, decimals)`, `Round(x, decimals, RoundingMode)` (C# also
  `MidpointRounding`, mapped by value: `ToZero` / `ToNegativeInfinity` / `ToPositiveInfinity` work
  from a netstandard2.0 build on .NET Core); `Truncate`, `Floor`, `Ceiling` (scale 0, as `decimal`);
  `RoundToPrecision(x, digits, mode)` for significant digits (the name pairs with `Precision`).
  The result scale of `Round` is `decimals`: more decimals append zeros, negative decimals round
  left of the point (`Round(1234, -2)` is `1.2E+3`).
- **The integer division:** `DivRem` (C#: a `(Quotient, Remainder)` tuple; C++: the quotient
  returned, the remainder written, as FullInt), `Remainder`, `%`: the quotient truncated, scale 0;
  the remainder with the sign of the dividend and the larger scale.
- **Conversions:** to `double` / `float` correctly rounded (one rounding, subnormals and both range
  ends included), from them the shortest round-trip decimal (explicit; C++ `FromDouble` /
  `FromFloat` through `std::to_chars`) and `FromDoubleExact`; to the integer types and FullInt
  truncated toward zero (overflow throws); C# to `decimal`: exact when it fits, otherwise half to
  even at the largest scale ≤ 28 that fits, `OverflowException` above `decimal.MaxValue`.
- **Cheap far cases:** when the digits dropped by a rounding outnumber the mantissa (`Round(1E-
  1073741760, 0)`, `Ceiling` of it, `(int)` of it, the remainder of a value smaller than the
  divisor) no power of 10 is built.

**Checks:** the vectors `round` (5,565 cases, every mode, also through the `MidpointRounding`
overloads and `Truncate` / `Floor` / `Ceiling`), `roundsig` (4,928), `rem` (2,855), `divrem`
(2,856); the midpoint between every pair of neighbouring doubles (20,000 random pairs, subnormals
and the top of the range included) must tie to even, just off it to the nearer neighbour, and the
same for floats; 100,000 random values against the correctly rounded parsers of .NET Core and the
C++ standard library; 50,000 random doubles round-trip through the shortest form and the exact
form; 100,000 random decimals for Truncate / Floor / Ceiling / Round / `%` / DivRem / the integer
conversions; 100,000 random values to `decimal` checked as rounded at the largest scale that fits.
C#: 27 tests on net8.0, 26 on net48 (the parser oracle is .NET Core only), 0 failures. C++:
422,613 checks, 0 failures on MSVC and GCC.

**Found about .NET Framework (net48), recorded for the "Coming from decimal" page and the tests:**
- its `double.Parse` does not always round correctly, so a `"R"` string it accepts as a round trip
  can name another double: on .NET Framework the shortest form is checked by FullDecimal's own
  (correct) conversion and, when that fails, found from the exact value;
- its `decimal %` is wrong in the last digits at times (`-15.896300279140308679 %
  -7.6252208819143736996932658245` ends in …515, the exact remainder in …510); `decimal %` also
  rounds on every runtime when its intermediate overflows. FullDecimal's `%` is exact.

## 22. Stage 7 results (2026-12-22)

**What exists (C# and C++ alike):**
- **The default division** (operator `/`, `Divide(a, b)`): the working precision max(19, the
  integer digits of the quotient), half to even, never rounded left of the point (A1); an exact
  quotient that fits is exact at the scale closest to the ideal one. C#: the compact paths of the
  prototype (one word, 96 bits by one word) before the general one; C++: the general one.
- **The explicit division** `Divide(a, b, digits, mode)` (C# also `MidpointRounding`): exactly
  `digits` digits, also left of the point.
- **The general algorithm:** the quotient's adjusted exponent from the operands' (one comparison of
  their leading digits decides between ea − eb and ea − eb − 1); one integer division giving
  exactly w digits; the remainder decides the rounding (2r against the divisor); a carry to 10^w
  goes back to w digits (on the default path only right of the point); an exact quotient has its
  trailing zeros removed down to the ideal scale.
- **Rounded arithmetic** `Add`, `Subtract`, `Multiply(a, b, digits, mode)`: the exact result
  rounded; an addend whose leading digit lies below both the other's last digit and two places below
  the rounding position is replaced by ±10^x in that gap (it decides only the direction), so
  `1E+1000000 + 1E-1000000` to 10 digits never builds the exact sum.
- **The resource rule** (§3.4, mechanism): estimates before any allocation in the alignment of
  `+ −`, `×`, `Round` to more decimals, the integer part of a negative scale, `%` / DivRem, both
  divisions (the working precision and the scaled operands); provisional limit 10^9 digits
  (`ResourceDigits`, internal in C#, a constant in C++), `OverflowException` / `std::overflow_error`.
  Comparison, the hash, the text and the binary conversions are bounded by the operands already.

**Checks:** the vectors `div` (4,399 cases, each also through the general path in C#) and `divd`
(4,539, all modes, also through `MidpointRounding`); `x / 1 == x`, `x / 1.0 == x` and the scale kept
for 20,000 random integers up to 60 digits; the default path against the explicit one and its error
within half a unit (20,000 pairs); the rounded `Add` / `Subtract` / `Multiply` against the exact
result rounded, all modes, a third of them with the addend 200-400 places below (30,000); the
resource rule at every guarded place. C#: 34 tests on net8.0, 33 on net48, 0 failures; C++:
597,315 checks, 0 failures on MSVC and GCC.

**A quick timing** (not a benchmark, the machine busy; .NET 8 / net48, ns): `/` 69 against
decimal's 60 / 102 against 146; `a / b * c` 72 against 107 / 122 against 329; `Round(x, 2)` 16
against 11 / 46 against 47 (it was 29 on .NET 8: the compact cut now divides one word directly when
the mantissa fits one).

## 23. Stage 5 results (2026-12-22)

**What exists:** the second package released on its own, beside FullInt's tooling, without
touching FullInt's workflows (one shared script changed, see below).
- **NuGet** (`FullDecimal.Core.csproj`): id `FullDecimal`, version `0.1.0-preview.1`, MIT, README
  (`FullDecimal/pack/README.md`: the rules, "Coming from decimal" in short, speed), symbols, release
  notes from `FullDecimal/CHANGELOG.md`. The FullInt project reference becomes the package
  dependency `FullInt >=` the version in `FullInt.Core.csproj` (the package carries no FullInt.dll).
- **C++** (`FullDecimal.Cpp`): `FULLDECIMAL_FIND_FULLINT` (an installed FullInt through
  `find_package`), `FULLDECIMAL_INSTALL` (install rules, `FullDecimalConfig.cmake` finding FullInt
  1.0 as its dependency, `SameMinorVersion` while 0.x), `FULLDECIMAL_BUILD_TESTS`;
  `<fullnumerics/FullDecimalVersion.h>` (`FULLDECIMAL_VERSION`, checked against `project()`);
  `tests/package` (a consumer through `find_package`) and `tests/package/archive.sh` (the Unix
  archive: FullDecimal only, FullInt comes from its own archive).
- **vcpkg:** the port `vcpkg/port-fulldecimal` (from the tag `fulldecimal-v<version>`, depends on
  `fullint >=` the FullInt version at the tag), `vcpkg/test-fulldecimal`. `vcpkg/update-registry.sh`
  now takes either tag: `v<version>` → `fullint`, `fulldecimal-v<version>` → `fulldecimal`; the
  baseline is merged (it used to be rewritten with `fullint` alone, which would have dropped a second
  port), and a download that fails five times stops the script (it used to carry on with the hash
  of an empty archive) - both checked on a copy of the real registry branch in a scratch clone.
- **The workflow** `fulldecimal-release.yml` (by hand; `publish` off = a dry run): checks (the
  versions of the csproj, CMake and CHANGELOG agree; for publishing also new on nuget.org and as a
  tag, and the FullInt dependency on nuget.org and tagged), the tests (`fulldecimal.yml`, now also
  callable), pack with the contents and the dependency checked, the package installed with FullInt
  from nuget.org on Windows / Linux x64 / Linux ARM64 / macOS (net8.0, net48 on Windows) and run,
  the C++ archives (Linux x64 and ARM64 on GCC 11, macOS ARM64, Windows x64 and x86; each built
  against an installed FullInt, installed, a consumer built through `find_package` in Debug and
  Release and run), then when asked: nuget.org (Trusted Publishing, the environment `nuget`), the
  tag `fulldecimal-v<version>` and the Release with the archives and their SHA-256 sums (not marked
  latest), the registry update and `vcpkg install fulldecimal` on Windows, Linux, macOS.
- **Q6 (binary part) decided:** no binary serialization in 0.1 and no `[Serializable]` (the compact
  layout stays internal; BinaryFormatter is obsolete); the stable form is the text, and JSON comes
  with stage 10.

**Checked locally:** the package packed (contents, the FullInt dependency); the package test with a
locally packed FullInt of this master on net8.0 and net48 (with the FullInt of nuget.org it stops,
as it must: see below); the C++ install with MSVC (Debug and Release, `find_package` consumer) and
the Unix archive script on GCC 11 (Ubuntu 22.04); the registry script on a copy of the registry
branch; the workflow YAML parsed. Not run on GitHub yet (nothing pushed); the publishing path can
only run for real.

**What 7.1 (0.1-preview) still needs:**
1. **FullInt 1.0.0-preview.3 on nuget.org** (and its tag): FullDecimal calls `RoundingMode`,
   `MultiplyByPow10`, `DivideByPow10`, `DivRemByPow10`, `GetDecimalDigitCount`. nuget.org lists
   only 1.0.0-preview.1 today (2026-12-22); `FullInt.Core.csproj` still says preview.2. The release
   check and the package test stop a FullDecimal release until it is there.
2. **A Trusted Publishing policy on nuget.org** for this repository, the workflow
   `fulldecimal-release.yml` and the environment `nuget` (the existing policy names publish.yml),
   and the id `FullDecimal` checked free on nuget.org again.
3. ~~The "Coming from decimal" page and an OPERATIONS-style reference in docs~~: done with stage 8
   ([FULLDECIMAL_OPERATIONS.md](FULLDECIMAL_OPERATIONS.md)).

## 24. Stage 8 results (2026-12-22)

**What exists:** `decimal`'s text in C# (`FullDecimal.Text.cs`, `FullDecimal.Format.cs`), by the
rules of .NET 8 and 10 on every target framework, for every value (also outside `decimal`'s
range). C++ keeps the invariant form only (C++ FullInt has no cultures or format strings either).
- **`ToString()` is "G" with the current culture**, as `decimal` (and FullInt) - principle 5. The
  stable form of A8 / A11 is `ToString(CultureInfo.InvariantCulture)`; the bounded shape (plain
  down to 28 zeros after the point, scientific otherwise) is unchanged, now with the culture's
  signs and decimal separator. `IFormattable`, `ISpanFormattable` on .NET 8, `TryFormat`.
- **Standard formats:** "G" / "R" / null (every digit, trailing zeros kept), "Gn" (n significant
  digits, trailing zeros removed, scientific for an exponent ≥ n or < −4), "G0" (every significant
  digit: the precision is max(29, the mantissa's digits) - decimal's 29 for every decimal value,
  no lost digit beyond), "F", "N", "C", "P", "E"; rounding half away from zero on the digits and a
  value rounded to zero without a sign, as `decimal`'s formatting; "D", "X", "B" and other letters
  throw `FormatException`; a precision up to 999,999,999.
- **Custom formats:** an own engine, the rules of .NET's custom numeric formats (sections with the
  zero section chosen after rounding, '0' / '#', '.', ',' as groups or scaling, '%', '‰',
  E0 / E+0 / E-0, quotes, '\'), on the digit buffer of the value: no conversion to `decimal`, so
  every value formats.
- **Parse / TryParse:** `decimal`'s overloads (string or span, NumberStyles, IFormatProvider) and
  number styles, the state machine of FullInt's parser (signs, parentheses, currency symbol,
  group and decimal separators, a space for a no-break separator, minus-like characters for '-',
  trailing '\0'), keeping every digit: the scale is as written. The default style is
  NumberStyles.Number plus AllowExponent (decimal's default plus the exponent, so that every
  `ToString()` parses back). AllowHexSpecifier / AllowBinarySpecifier throw ArgumentException.
- **The resource rule** also guards the plain digits of "F", "N", "C", "P" and custom formats
  (`1E+1073741760` with "F0" throws instead of a billion digits).
- **The reference** `docs/FULLDECIMAL_OPERATIONS.md` with "Coming from decimal" first (the plan's
  7.1 docs item), in FullInt's OPERATIONS.md style.

**Checked (0 differences):** every standard format in every culture of .NET against `decimal`
(2.1 million texts: 54 formats, 45 values per culture, also the exceptions); the fixed custom
formats in every culture and 1,500 random custom formats in 13 cultures (1.1 million); parsing in
every culture with 11 styles on formatted texts and random junk (2.9 million: success, failure, and
value and scale where `decimal` holds the value exactly); the round trip of "G" / "R" / null for
random values up to 120 digits and scales up to ±`MaxScale` in every culture; and outside
`decimal`'s range, every rounding format against the rounding operations with `HalfUp` ("F" =
`Round`, "E" / "Gn" / "0.###E+0" = `RoundToPrecision`, "#,##0.00" = "N2"). On .NET 8 and on .NET
Framework 4.8; there three .NET Framework differences are skipped, where we follow .NET 8: its
`decimal` rejects "R", reads a precision above 99 as a custom format, and does not read a space
for a no-break group separator. A probe of `decimal` gave the same text on .NET 8 and .NET 10.

**Speed** (net8.0, `1234567.89`, a quick run on a lightly loaded machine): `ToString()` 61 ns
(`decimal` 68), `Parse` 77 ns (114), "N2" 185 ns (76), "#,##0.00" 311 ns (215). Later: "N" reads
`NumberFormatInfo.NumberGroupSizes`, which copies an array on every call (`decimal` reads the
field); a per-culture cache of the format data would close most of the gap.

**Found on the way:**
- The zero-product note of §18 was wrong (corrected there).
- Old tests assumed an invariant `ToString()`; they now pass the invariant culture explicitly.

## 25. Stage 9a results (2026-12-22)

**What exists (C# and C++):** `Sqrt`, `Cbrt`, `RootN(x, degree)`, each with the default path and
`(digits)`, `(digits, RoundingMode)`, in C# also `(digits, MidpointRounding)`; `Pow(x, int)` and
`Pow(x, int, digits, mode)`. The roots run on FullInt's `IntegerSqrtRem` / `IntegerRootRem`.

**Decided (Q5, Q8; the vectors `sqrt`, `root`, `pow` freeze them):**
- **The ideal scale of an n-th root is ceil(scale / n)** (the specification's floor(exponent / 2)
  for the square root, also for odd scales): `Sqrt(2.25) = 1.5`, `Sqrt(2.2500) = 1.50`,
  `Sqrt(100E+998) = 1.0E+500`, as Python's `decimal`.
- **The explicit path:** exactly `digits` significant digits by the mode, also left of the point;
  an exact root with no more digits takes the scale closest to the ideal one.
- **The default path:** max(19, the integer digits of the root) digits, half to even, never
  rounded left of the point (A1); **an exact root is always exact, whatever its length**, so
  `Sqrt(x * x) == x`, `Cbrt(x³) == x` and `RootN(x, 1) == x` for every x (by value). The cost is
  bounded: an exact root has about digits(x) / n digits. When the default precision grows only
  because of a huge integer part, the exact root is tried first (`Sqrt(9E+1073741758)` is
  `3E+536870879` at once; an inexact `Sqrt(2E+1073741758)` would need 536 million digits and the
  resource rule throws, as the default division does for such quotients).
- **Negative values:** `ArgumentOutOfRangeException` (C++ `std::out_of_range`) for an even root, as
  FullInt's `IntegerSqrt`; an odd root of a negative value is negative (the modes see the sign:
  `Floor` of a negative root moves away from zero).
- **`Pow(x, n)`:** exact for n ≥ 0 (scale n · scale, `x^0 = 1` also for 0); n < 0 is 1 / x^|n| by
  the default division (exact when it fits: `Pow(2, -2) = 0.25`); `0^n` for n < 0 throws
  `DivideByZeroException`. With digits: the exact power rounded as `RoundToPrecision`, or
  `Divide(1, x^|n|, digits, mode)` - the same semantics as the other explicit operations (exact
  results that fit are not padded, inexact ones have exactly `digits` digits). ±1 to any power
  costs nothing; the resource rule guards the rest. A zero base keeps the scale n · scale
  (`Pow(0.000, 2)` is `0.000000`, as `0.000 * 0.000` and Java's `BigDecimal.pow`); Python's
  `decimal` / libmpdec give a plain `0` (exponent 0, even for `0.000 ** 1`) - a deliberate
  difference, the libmpdec harness skips a zero base.

**How:** q = floor(root · 10^t) with one guard digit beyond the precision, from the integer root of
|x| · 10^(n·t) (cut to an integer when |x| has more digits: the floor of the root of floor(y) is the
floor of y's root, and the cut tail only marks the root inexact). The guard digit and the
remainder decide every mode with no tie ambiguity: the true root lies in [q, q + 1) guard units,
strictly above q when inexact, so a guard 5 with a nonzero remainder is above half and a guard 5
with none is an exact tie (`Sqrt(2.25)` to one digit).

**Checked (0 differences):** the `sqrt` vectors (2,443 cases, all modes), the new `root` vectors
(1,973 cases: degrees 1-23, the default and the explicit path, negative odd roots, exact powers up
to 60-digit roots, operands up to 600 digits) and `pow` vectors (1,047 cases: exponents -400..400,
both paths, `!DivideByZero`), generated by exact integer references (gmpy2 `iroot_rem`, Python
integers with the division references), with Python's `decimal` agreeing on `sqrt` and on `power`
(n ≥ 0 every mode exactly, n < 0 HalfEven by value) and every HalfEven root within half an ulp of
MPFR's `rootn`; 3,000 random values up to 120 digits for `Sqrt(x * x) == |x|`, `Cbrt(x³) == x`,
`RootN(x⁴, 4) == |x|`, `RootN(x, 1) == x`; `Pow` against repeated multiplication and its negative
against `Divide(1, ·)`; the errors and the extremes (±`MaxScale`). C#: 49 tests on net8.0, 48 on
net48; C++: 629,642 checks under MSVC and GCC 13.

**Later:** `Pow(x, n, digits)` builds the exact power first; for a huge n with few digits a rounded
power (binary powering with guard digits and a Ziv check) is cheaper - with stage 9b, which needs
that machinery anyway.

## 26. Stage 9b results (2026-12-22)

**What exists (C# and C++):** `Exp`, `Log` (natural), `Log(x, newBase)`, `Log10`, `Log2`, `Pow(x, y)`
with a FullDecimal exponent; each with the default 19 digits and `(digits, mode)` (C# also
`MidpointRounding`). **Correctly rounded in every mode**, to exactly `digits` significant digits
(strict, also left of the point: `Exp(100)` is `2.688117141816135448E+43`).

**Decided (Q8b; the vectors freeze them):**
- **Exact cases, all at scale 0 as Python's `decimal`:** `Exp(0) = 1`, `Log(1) = 0`,
  `Log10(10^k) = k`, `Log2(2^k) = k` (`Log2(0.125) = -3`); an exact integer longer than `digits` is
  rounded (`Log10(1E+300)` to one digit is `3E+2`, as `decimal`).
- **`Log(x, b)`** is exact when it is a finite decimal p/q (x^q = b^p, q = 2^i·5^j): `Log(8, 4) = 1.5`,
  integers at scale 0; found from the continued fraction of the approximation after two undecided
  rounds and checked exactly. Base 10 and base 2 go to `Log10` / `Log2`.
- **`Pow(x, y)`:** an integral y (also written `2.0`) is the integer power of stage 9a; a fractional y
  gives the exact result when x^y is a finite decimal (x = A/B in lowest terms with q-th powers A and
  B for y = a/q, and a denominator 2^u·5^v), at the scale closest to ceil(y · scale(x)) - so
  `Pow(4, 0.5) == Sqrt(4) == 2` and `Pow(4.00, 0.5) == Sqrt(4.00) == 2.0`; Python's `decimal` pads
  such results to the precision (`2.000000000000000000`): a deliberate difference. The default path
  keeps an exact result whole (as the integer power), the explicit path rounds it when longer.
  Otherwise 19 digits (or `digits`) correctly rounded.
- **Errors:** `ArgumentOutOfRangeException` (C++ `std::out_of_range`) for a logarithm of a value ≤ 0,
  a base ≤ 0 or of 1, a negative value to a fractional power; `DivideByZeroException` for 0 to a
  negative power; `OverflowException` when the result's scale leaves ±`MaxScale` (`Exp` of |x| ≥
  10^10 at once, about 2.47·10^9 by the scale check).
- **API:** no `Log(x, int digits)` overload: `Log(x, 10)` reads as the logarithm to base 10 and is.
  The natural logarithm with a precision takes the mode: `Log(x, digits, mode)`.

**How:** binary fixed point with a proven error bound and Ziv's loop (`TryRoundInterval`: the
interval [A − E, A + E]·2^(−W) is rounded when both ends fall in the same half unit at the target
digits; otherwise 1.5× the bits and again). `Exp`: reduction by K·ln10 (so the power of ten is the
result's scale, no huge numbers for huge x), halving j ≈ 0.6·√bits times, Taylor, j squarings.
`Log`: x = y·2^k·10^K with y in [0.5, 2) left alone (no cancellation near 1; the absolute precision
grows by the bits of 1/|x − 1|), else y in [0.75, 1.5); j square roots, then
2^(j+1)·atanh((y − 1)/(y + 1)). `Pow`: e^(y·ln x) with ln x to the absolute precision that the
size of y needs. `ln 2` and `ln 10` from three atanh series (14/10/6 and 46/34/20 times
atanh(1/31), atanh(1/49), atanh(1/161)), cached at the largest precision asked so far (an immutable
cache object replaced whole; any precision gives the same correctly rounded results). An `Exp`
argument below 10^(−digits−3) rounds as 1 ± 10^(−digits−5) at once.

**Checked (0 differences):** the vectors `exp` and `ln` (now 1,843 / 1,841 cases: HalfEven by
Python's `decimal` and MPFR as before, plus every mode by a new MPFR reference) and the new
`log10`, `log2` (1,944 each), `logb` (1,148, constructed exact cases x = c^i, b = c^j) and `powf`
(956, exact powers by construction, default and explicit paths). The new generator reference:
MPFR in a Python Ziv loop with exact rational bounds (the inputs' rounding to binary times the
function's condition, plus its ulps), independent of our code and of `decimal`; HalfEven of
`exp`, `ln`, `log10` also equals `decimal`. libmpdec (C++ harness) agrees on `log10` HalfEven too.
Unit tests: the exact cases and scales, the errors, extremes (`Exp(2·10^9)`, `Exp(±10^(−1000))` in
several modes, `Log(10^(−MaxScale))`, `Log(1 + 10^(−1000))` with the relative precision), the
same results before and after the cached constants grow and from 8 threads, and identities
(`Log(Exp(x))`, `Exp(Log(x))`). C#: 60 tests on net8.0, 59 on net48; C++: 662,899 checks under
MSVC and GCC 13.

**Found on the way:** the generator's first MPFR reference used `gmpy2.floor` on a rational, which
returns a 53-bit float: its results were wrong after 17 digits, and `decimal` caught it. Exact
floors via numerator and denominator now.

**Speed** (net8.0, x = 1.2345678, a quick run): 19 digits: `Exp` about 7 µs, `Log` 10 µs, `Log10`
7 µs, `Pow` 10 µs (`Sqrt` 0.5 µs); 100 digits 7-37 µs; 1000 digits 150-380 µs. Later (stage 11):
binary splitting for the series and the constants, AGM for very long logarithms, fewer allocations;
the rounded integer power for huge n with few digits (9a's note) can use `ExpFixed`.

## 27. Stages 9c and 9d results (2026-12-23)

**What exists (C# and C++):** `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan`, `Atan2(y, x)`, `Sinh`,
`Cosh`, `Tanh`, `Asinh`, `Acosh`, `Atanh` (radians), each with the default 19 digits and
`(digits)`, `(digits, RoundingMode)`, `(digits, MidpointRounding)` (C++: `(digits, mode = HalfEven)`);
the constants `Pi(digits[, mode])` and `E(digits[, mode])` (methods: the generic-math properties
`IFloatingPointConstants.Pi` / `E` can come as explicit interface members at stage 10). All
**correctly rounded in every mode**.

**Decided:**
- **Exact only at the trivial points**, at scale 0: `Sin(0) = Tan(0) = Asin(0) = Atan(0) = Sinh(0) =
  Tanh(0) = Asinh(0) = Atanh(0) = 0`, `Cos(0) = Cosh(0) = 1`, `Acos(1) = Acosh(1) = 0`,
  `Atan2(0, x ≥ 0) = 0` (also `Atan2(0, 0)`, as .NET's `Math.Atan2`). `Acos(0)`, `Asin(±1)`,
  `Acos(−1)`, `Atan2(0, x < 0)` and `Atan2(y, 0)` are ±π/2 or π, rounded.
- **Domains:** `ArgumentOutOfRangeException` (C++ `std::out_of_range`) for `Asin` / `Acos` with
  |x| > 1, `Acosh` with x < 1, `Atanh` with |x| ≥ 1; `OverflowException` for `Sinh` / `Cosh` of
  |x| ≥ 10^10 (the scale range, as `Exp`). A huge argument of `Sin` / `Cos` / `Tan` is reduced with π
  to as many digits as its integer part has (`Sin(1E+22)`, `Sin(3E+1000)`); the resource rule
  bounds π's length.
- **Q7:** the resource limit stays **10^9 digits** (about 415 MB of mantissa), a constant; the
  functions accept up to 5·10^8 digits (their bits stay within an int shift).

**How:** the machinery of §26. `Sin` / `Cos` / `Tan`: k = round(x / (π/2)) from π to x's integer
bits + 64, r = x − k·π/2 with enough bits that r keeps the relative ones however close x is to a
multiple of π/2, r halved j times, Taylor for sin and cos together, j doublings (the error grows
4× per step, in the bound), the quadrant from k mod 4; tan = sin / cos (or −cos / sin). The
inverse functions on one `AtanRatio(num, den)`: atan of the smaller over the larger (π/2 minus it
otherwise), halving t → t / (1 + √(1 + t²)) and Taylor; `Asin` / `Acos` with √(1 − x²) from the
exact (1 − x)(1 + x); `Atan2` from the exact ratio of the mantissas. Hyperbolic: `Sinh` / `Tanh`
below 0.5 by Taylor (no cancellation), otherwise from e^|x| and e^−|x| (one only when the other
is below the bits) or tanh = (e^2|x| − 1)/(e^2|x| + 1); the inverse ones by ln of a fixed-point
argument (`LnOfFixed`, the core `LnCore` shared with `Log`), huge arguments as ln(2|x|).
**π** = 4·(12·atan(1/49) + 32·atan(1/57) − 5·atan(1/239) + 12·atan(1/110443)) (Takano), cached as
ln 2 / ln 10 are. **Tiny arguments** whose cubic term lies below both x's last digit and the
rounding's half units round at once as x nudged a hair in the known direction (sin x below x, tan x
above, …), as do cos and cosh as 1 ∓ a hair, and tanh of a large |x| as ±(1 − a hair).

**Checked (0 differences):** the new `trig` vectors (6,216 cases: the 12 functions, `atan2`, π and e
up to 300 digits, every mode; hand-picked zeros, tiny arguments, near multiples of π/2, 10^20,
10^100, 3·10^1000, domain edges), by the MPFR reference with each function's condition number;
unit tests for the exact cases, the errors, tiny and huge arguments in several modes, identities
(sin² + cos² = 1, atan(tan x), asinh(sinh x)), results unchanged after the cached π grows and from 8
threads. C#: 66 tests on net8.0, 65 on net48; C++: 669,125 checks under MSVC and GCC 13.

**Found on the way:**
- The first argument reduction took k from π with 64 bits: a huge x got a wrong k, a huge r and a
  Taylor series that never ended (a test hung). k now comes from π to x's integer bits.
- The generator's reference had two holes for huge arguments, caught because our results
  disagreed: the condition number passed through `float` (capped at 1e300, about 2^997 for
  `sin(3E+1000)` whose condition is near 2^3326), and an error bound clamped to at least 2^(−1)
  accepted an undecided low-precision value. Both fixed: the condition stays in MPFR, and a
  condition that eats the bits means another doubling, never a decision.

## 28. Stage 10 results (2026-12-23)

**What exists:**
- **Generic math (net8.0 build; as FullInt's, nothing on netstandard2.0):** FullDecimal is an
  `INumber<FullDecimal>`, `ISignedNumber<FullDecimal>` and `IFloatingPoint<FullDecimal>`, as
  `decimal`, so code written for `T : INumber<T>` or `T : IFloatingPoint<T>` takes it. `Radix` is
  10; `IsInteger` / `IsEvenInteger` / `IsOddInteger` by value (`1.00` and `1E+3` are integers);
  `MaxMagnitude` / `MinMagnitude` with `decimal`'s tie rule; `IsCanonical` true (trailing zeros are
  part of the value's form, as `decimal`'s). `IFloatingPoint`'s parts: the exponent is −Scale (4
  bytes), the significand |Mantissa| (unsigned bytes). `CreateChecked` / `CreateSaturating` /
  `CreateTruncating` public (as FullInt's and BigInteger's): from every integer type, `Int128`,
  `UInt128`, FullInt, BigInteger and `decimal` exactly, from `double` / `float` / `Half` as the
  explicit conversions (the shortest decimal; NaN and infinities throw in every mode); to integers
  the fraction dropped, then FullInt's conversion by the mode (checked throws, saturating clamps,
  truncating wraps), to `decimal` checked as the explicit conversion, saturating and truncating
  clamped to ±`decimal.MaxValue`. New on every target: `++` / `--` (C++ too), conversions with
  `Int128` / `UInt128` / `Half` on net8.0.
- **Q13:** `IFloatingPointConstants` (`E`, `Pi`, `Tau`) are explicit interface members giving the
  19-digit values, so they do not clash with the methods `Pi(digits)` / `E(digits)`. The function
  interfaces wait (Q13b): adding interfaces later is extend-only.
- **JSON (Q6, net8.0):** `FullDecimalJsonConverter` on the type, as FullInt's: written as a JSON
  string of the stable invariant text (`"19.90"`, `"1E\u002B3"` with the default encoder) so that
  readers with double numbers keep every digit and the scale survives; a string or a number is read
  (sign, point, exponent; the scale as written: `1.50` gives scale 2); dictionary keys work.

**Checked (0 differences):** the same generic code on `decimal` and FullDecimal for 4,000 random
pairs (arithmetic, `%`, comparisons, `Abs`, `Max` / `Min`, magnitudes, `Clamp`, `CopySign`, `Sign`, the
integer tests, `Floor` / `Ceiling` / `Truncate`, `Round` in four forms, `CreateChecked` from int, long,
double, decimal, `Parse` with styles, conversions to long, int (saturating) and decimal, `++` / `--`);
generic code beyond `decimal` (a 160-digit product, exact); the floating-point parts; the
conversions by mode; JSON round trips of 2,000 random values with scales ±2000. C#: 72 tests on
net8.0, 65 on net48; C++: 669,127 checks under MSVC and GCC 13.

**Found on the way:** C# 14 binds `array.Reverse()` to `MemoryExtensions.Reverse(Span)` (void): a
test now calls `Enumerable.Reverse`.

---

## 29. Audit of 2026-12-23 and the revised plan

A second model audited FullInt 1.0.0-preview.3 and FullDecimal 0.1-preview (nine reviewers, the
report in the owner's hands). The key FullDecimal findings were re-read against the code here:
B1 (`PowCore` has no `x == 1` case), B2 (`Atan2Core` multiplies by 10^ds without `CheckDigits`) and
B3 (`-p:Version` in the release pack) hold.

### 29.1 What held

- **No wrongly rounded result:** about 200,000 own inputs of three reviewers against MPFR and Python
  `decimal`; every error bound E of §26-§27 was walked through by derivation (M11: the `Tanh` bound
  is low in the second order, covered by the margin; tighten it anyway).
- The vectors were confirmed by an independent procedure (~18,000 lines; `mpfr_correct` sound).
- All tests green; CI green on HEAD.

### 29.2 Findings for FullDecimal

**Blockers:**
- **B1** `Pow(1, One / 3)` never returns; `Pow(1, 0.333333333333333333)` throws `OverflowException`
  (should be 1). C# and C++.
- **B2** `Atan2` with a large scale difference: `Atan2(1E+1000000000, 1)` runs out of memory,
  `Atan2(1E-30000000, 1)` hangs, `Atan2(1, 1E+1000000)` takes 2.2 s. C# and C++.
- **B3** `fulldecimal-release.yml`: `-p:Version` leaks into FullInt.Core through the project
  reference, the nuspec gets `FullInt 0.1.0-preview.1`, the workflow always fails.

**Important:**
- **I1** `Pow(100, 500000.5, 19)` hangs: the length bound of `TryExactPow` is taken before the
  trailing zeros are stripped.
- **I2** `Log(1E+400000, 100)` hangs: `TryExactLog` skips candidates beyond 200,000 digits; there is
  no general guard in Ziv's loop.
- **I3** `Pow`: the length estimate overflows `long` (`Pow(10000, 1600000000000000000.5)`);
  `Pow(2, 1E+1000000, 5)` hangs; `Pow(2, 1E+700000000, 5)` throws an undocumented
  `DivideByZeroException`; `Pow(2, 1E-100000)` takes 13.5 s; `Pow(1, 1E+1000000000)` builds 10^scale
  for the parity of the exponent.
- **I4** trigonometry at the extremes: `Sin(123E-1073741760, 2)` (`TryTinyOdd` refuses near
  `MaxScale`), `Atan(1E+1000000000)`, `Sin(1E+650000000)` (`(int)` overflow in `PiFixed`): out of
  memory.
- **I5** `(FullDecimal)double` differs by platform (net48 17 digits for 1/3, net8 16; C++ exact 22
  digits for 2^70, C# 17) → Q16.
- **I6** the type initializer computes `E(19)` and `Pi(19)`: the first `GetHashCode()` on net8 costs
  77-198 ms. Write the constants as literals.
- **I7** `(int)Parse("1E+10000000")` builds the whole integer before `OverflowException`;
  `int.CreateSaturating(1E+1000000000)` throws instead of saturating.
- **I8** no JSON converter on the netstandard2.0 build → Q17.
- **I9** C++: `Inv10` is initialized dynamically; a global `unordered_set<FullDecimal>` in another
  translation unit misses its elements. Make it `constexpr`.
- **I10** `1E+1000000000 / 1`: a value in C#, `overflow_error` in C++ (breaks `x / 1 == x` there).
- **I11** C++: `Pow(FullDecimal(4), 0.5)` compiles and returns 1 (`double` → `int`).
- **I12** `StripZeros` removes 19 zeros per full division: `1E+1000000 / 1` 21.5 s in C++,
  `Pow(1E+1000000, 0.5)` 10.6 s in C#.
- **I13** OPERATIONS says the quotient's scale is "as `decimal`": wrong (`100 / 2.5` = `4E+1`,
  `decimal` `40`; `5 % 7.00` = `5.00`, `decimal` `5`). The code follows the decisions: fix the doc.
- **I14** CI: C++ only GCC 13 Release; .NET without 32-bit and ARM; the stage 5 exit criterion (a
  dry-run release from CI) not met; the release does not check FullInt in the tree against the
  released tag.
- **I15** the vectors do not reach the classes where B1-I4 live (base 1, powers of ten with large
  exponents, exact logarithms with q > 1000, `Atan2` with an exponent gap above ~35, the scale
  limits); the default root path and exact fractional powers / logarithms have no second reference.

**Minor:** M1 `(Half)x` rounds twice; M2 `Add(1E+600000000, 0E-600000000, 10)` throws; M3 → Q18;
M4 `x == null` compiles and throws; M5 the `double` prefilter of `TryLog2Exact` is wrong at
s = 51132157; M6 π is quadratic (`Pi(100000)` 6.9 s); M7 `"N2"` allocates ~7 times; M8
`Acosh(1E+100000000)` 19.8 s, `RootN(2, 50000000)` out of memory; M9 the limit message contradicts
itself, 5·10^8 undocumented; M10 `Sin(x, 5, 0)` is ambiguous (both enums take the literal 0); M11
above; M12 stale places in this document and `tools/README.md`; M13 → Q20; M14 `FULLINT_VERSION`
cannot tell previews apart (FullInt's `Version.h`); M15 the macOS archive has no deployment target.

### 29.3 Stage 10.1: the audit fixes

Order A → B → C → E; D runs alongside. C# first, the C++ mirror in the same commit.

- **A. Termination and resources (B1, B2, I1-I4, I7, I12, M2, M5, M8 memory part).** ✅ done (§29.5)
  - `Pow`: `x == 1` → 1 (exact, scale by the ideal-exponent rule) before `TryExactPow`; the length
    bound after stripping zeros; estimates in `long` with overflow checks; parity of a huge integral
    exponent from its last digit, not from 10^scale; tiny `y` through the `Exp` tiny path.
  - `Atan2`: a huge or tiny ratio decided as an interval from the adjusted exponents (as `Atan` of a
    huge / tiny argument) without materializing 10^ds; `CheckDigits` before the remaining multiply.
  - Trigonometry: `TryTinyOdd` valid up to `MaxScale`; `Atan` of a huge argument as π/2 − 1/x by
    interval; `PiFixed` precision in `long` with `CheckDigits`.
  - **Ziv's guard:** every loop throws `OverflowException` once the working precision passes a
    fixed bound derived from `MaxFunctionDigits` (constant, the same in C# and C++), instead of
    growing forever.
  - Conversions: `(int)` and the saturating / truncating creates decide out-of-range from the
    adjusted exponent before building the integer.
  - `StripZeros` by halving chunks of `DivRemByPow10` (or the trailing-zero count of the binary part
    first): `1E+1000000 / 1` in milliseconds.
  - `Add(…, digits, mode)` with a zero operand of an extreme scale.
  - `TryLog2Exact` prefilter in integers.
  - Tests: each scenario of §29.2 under a per-case timeout; new vector classes (I15): base 1, powers
    of ten with large exponents, exact logarithms with q > 1000, `Atan2` with exponent gaps up to
    10^9, operands near ±`MaxScale`.
- **B. Parity and platforms (I5, I6, I9, I10, I11, M1, M4).** ✅ done (§29.6) One `double` rule (Q16) with our own
  shortest round-trip search; the 19-digit constants as literals; `constexpr Inv10`; C++ `x / 1` as
  C#; `Pow(const FullDecimal&, double) = delete` in C++; `(Half)` through one rounding; `x == null`
  decided (an `[Obsolete(error)]` overload or documented).
- **C. API before the preview (Q18, M9, M10).** ✅ done (§29.7) `DefaultDigits` / `MaxScale` as properties; the
  limit message fixed and 5·10^8 documented; the `0` literal ambiguity documented.
- **D. The release path (B3, I14, M15).** ✅ my part done (§29.8); the dry run on GitHub and Trusted Publishing wait for the owner No `-p:Version` (the `check` job already compares the
  version); CI: C++ Debug, clang and MSVC, .NET in 32 bits; the release checks FullInt in the tree
  against its tag; macOS deployment target. Then a dry run (`publish: false`) on GitHub and Trusted
  Publishing on nuget.org: both need the owner.
- **E. Docs (I13, M9, M12, I15).** ✅ done (§29.9) The scale rules of the quotient and `%` stated as they are (not
  "as `decimal`"); "Coming from decimal" gains the netstandard2.0 JSON note (Q17) and the double
  rule (Q16); this document and `tools/README.md` refreshed; the second-reference gap of I15 noted.

Exit: every scenario of §29.2 answers in milliseconds or throws `OverflowException` before
allocating; tests and vectors cover each class; C# and C++ agree on all of them; a green dry run of
`fulldecimal-release.yml` on GitHub.

### 29.4 What FullDecimal needs from FullInt (for the FullInt session)

- **B4:** version 1.0.0-preview.3 in `FullInt.Core.csproj` and `CMakeLists.txt`, the CHANGELOG
  section named; otherwise FullDecimal's nuspec would depend on preview.2, which lacks the primitives.
- **I20 (recommended into preview.3):** `DivideByPow10` O(1) for zero and a surely-zero quotient
  (`DivideByPow10(1, 30_000_000)` costs 0.5 s and 537 MB today), a fast path for a short quotient
  (the top 128 bits), no recomputed 5^k; `GetDecimalDigitCount` near powers of ten (3.5-4 ms on
  500,000 digits). Without it `Round(x, 2)` of a long value stays thousands of times slower.
- **M14:** a way for C++ to tell previews apart in `Version.h`, or the FullDecimal check relaxed.
- **B5 (owner):** preview.3 visible on nuget.org; the cause of the last `Publish` failure.

Moved to stage 11: M6, M7, M8 (speed part). Later: Q10, Q12, Q13b, Q14.

### 29.5 Step A results (2026-12-23)

Every scenario of §29.2 for step A answers in milliseconds or throws `OverflowException` at once,
C# and C++ alike (`AuditScenarioTests`, `AuditScenarios()` in the C++ tests, each case under a time
limit).

- **Ziv's guard:** `NextBits(bits, digits)` throws once the precision passes 4·StartBits(digits) +
  8192 bits (never above `MaxWorkBits` = 1.9·10^9); `CheckBits` bounds `ToFixed`, `LnFixed` and
  `PiFixed` (whose cache doubling is capped) before any allocation.
- **`Pow`:** `x == 1` exact before anything else (B1); `TryExactPow` rewritten on the prime
  exponents x = P0·2^E2·5^E5 (no power of ten built; the factor 5 removed by doubling steps), the
  result M·10^m reduced first, so a power of ten has one significant digit (I1); a lower and an upper
  bound of its significant digits: the explicit path leaves a value with more than digits + 1 of them
  to Ziv's loop (it can be neither exact nor a midpoint there), products in checked `long` (I3); the
  parity of a huge integral exponent from its scale and last digit (I3); `PowZiv` first bounds
  |y·ln x| from a 64-bit ln x: beyond the range at once, or so small that x^y rounds as 1 moved a
  hair (`Pow(2, 1E-100000)` in microseconds instead of 13.5 s).
- **`Log(x, b)`:** `TryExactLog` compares the stripped mantissas' powers and the scales (no scale
  leaves its range), its work estimate counts a mantissa 1 as free (powers of ten), a negative p is
  checked as mx^q·mb^|p| = 10^e, the integer part of the logarithm may be large (I2).
- **Trigonometry:** `Atan` goes through `Atan2Core(x, 1)`; `Atan2Core` decides a tiny ratio with
  its power of ten kept apart (as a `tenPower` of the interval), a finite-decimal tiny ratio through
  `TryTinyOdd`, a huge ratio (or a tiny one with x < 0) as π/2 or π within a quarter unit, and only
  then builds the powers of ten, which are small by then (B2); `TryTinyOdd` near `MaxScale` works t
  places up and moves the result back (I4).
- **Roots of a large degree** (n·(w + 1) > 4(d + w) + 4096): exact ones by the stripped mantissa's
  integer root, inexact ones as e^(ln|x| / n) by Ziv's loop (M8: `RootN(2, 50000000)` in
  milliseconds).
- **`StripZeros`:** the zeros are at most the factors 2: one division takes them all when the value
  is k·10^z, otherwise galloping steps up and halving steps down (I12: `1E+1000000 / 1` in
  milliseconds); also `StripTrailingZeros` and the exact quotient in C++.
- **Conversions:** 40 or more integer digits are out of range for every built-in integer type,
  decided before the integer is built; `CreateSaturating` clamps, `CreateTruncating` gives 0 for a
  multiple of 2^128 (I7).
- **Rounded `Add` with a zero operand** rounds the other at the larger scale without building the
  zeros (M2); `TryLog2Exact`'s prefilter is a ±2 window, the exact comparison decides (M5).
- **I6 done here too:** the 19-digit constants of generic math are literals (a test checks them).
- **Vectors (I15):** new sections at the end of `logb` (powers of ten with exponents 4·10^4, exact
  logarithms with q = 1024, 625, 2048), `powf` (base 1 with q = 10^19, powers of ten, tiny
  exponents), `root` (degrees 4500-7000, exact and inexact) and `trig` (`Atan2` and `Atan` with
  exponent gaps 20 to 10^5, both signs of x); the earlier lines are unchanged. The references needed
  two fixes: `logb_ref` finds candidates with q up to 2^20 from a 400-bit logarithm and bounds the
  exact check by bits, `powf_ref` takes 1^y exactly (q = 10^19 is beyond `iroot`). A tiny ratio that
  is a short decimal at a gap of 10^5 lies 10^−200000 from it, beyond the reference's bits: covered
  by the scenario tests instead.
- **Found on the way:** `TryRoundInterval` cannot decide a value just below a power of ten (the two
  ends fall in neighbouring half units of different grids); an attempt to round both ends exactly
  was dropped because it also decided exact values, which must reach their own detection (the scale
  rules). The tiny `Atan2` ratio goes through `TryTinyOdd` instead.

Tests: C# 83 on net8, 76 on net48; C++ 671,112 checks under MSVC and GCC 13; the libmpdec harness
45,773 checks; all pass.

### 29.6 Step B results (2026-12-23)

- **I5, Q16 closed: one `double` rule.** The digits are the shortest round trip, the closest of the
  shortest; the scale is that of .NET's `"R"` text (the rule the .NET 8 operator already followed):
  for a leading digit at 10^e with 0 ≤ e < 17 (9 for `float`) an integer keeps its zeros, scale 0;
  otherwise the digits keep their own scale. .NET 8 keeps `"R"` (correct there, and a test checks it
  against our own search on 100,000 random doubles and floats, digits and scale); netstandard2.0
  (net48, .NET 6/7) always takes our own search, `ShortestRoundTrip` (the exact value rounded to n
  digits for n = 1.., a neighbour tried, the correctly rounded conversion back), so .NET Framework's
  17-digit `"R"` no longer leaks (`1.0 / 3` gives 16 digits there too); C++ takes `std::to_chars` in
  scientific form (the shortest, closest) and the same scale rule, so 2^70 is no longer 22 exact
  digits. A new vector file `double.txt` (2,834 doubles: bit patterns, rounded decimals, edges) from
  Python's `repr` with the scale rule checks all three.
- **I9:** C++ `Inv10` is a `constexpr` literal ((9p + 1) / 10), no dynamic initializer.
- **I10:** the default division whose precision is raised by the integer digits first tries the
  exact quotient of the mantissas, at the ideal scale (`1E+1000000000 / 1`, also a long mantissa,
  in C# and C++; C# had only the one-word case); an inexact one still meets the resource rule.
- **I11:** C++ `Pow(x, double)` (and with digits) is deleted by a floating-point template, so
  `Pow(x, 0.5)` no longer compiles to `Pow(x, 0)`; `Pow(x, int64_t)` still compiles (concepts in the
  tests check both).
- **M1:** `(Half)x` is correctly rounded once (`ToBinary` with 11 bits), not through `double`.
- **M4:** `==` / `!=` with a `FullInt` compare by value, and a `null` FullInt equals no FullDecimal:
  `x == null` is false instead of a conversion throwing.
- `(Int128)` / `(UInt128)` decide 40+ integer digits before building, as the other integer types.

Tests: C# 86 on net8, 78 on net48; C++ 673,959 checks under MSVC and GCC 13; all pass.

### 29.7 Step C results (2026-12-23)

- **Q18 / M3:** `DefaultDigits` and `MaxScale` are static properties over private constants (the JIT
  inlines them; no use needed a constant expression). C++ keeps `static constexpr`: a header's value
  comes with every build.
- **M9:** a function's `digits` above 500,000,000 throws `OverflowException` with its own message
  ("… digits asked of a function, above the functions' limit of 500000000"), C# and C++ alike, instead
  of the resource rule's message, which contradicted itself (6·10^8 digits "above the limit of
  10^9"); the limit is in FULLDECIMAL_OPERATIONS.md.
- **M10:** documented: a literal `0` fits both `RoundingMode` and `MidpointRounding`, so the mode is
  named (`RoundingMode.HalfEven`) or left out where it defaults. No API change.

### 29.8 Step D results (2026-12-23)

- **B3:** the release packs without `-p:Version` (the version comes from FullDecimal.Core.csproj, which
  the check job compares with the input): FullDecimal 0.1.0-preview.1 now depends on
  FullInt 1.0.0-preview.3, checked by a local pack.
- **I14, FullInt at its tag:** FullDecimal.Core.csproj takes the FullInt tree from `FullIntRoot`
  (this repository by default); `archive.sh` from `FULLINT_TREE`. The release's check job reports
  whether the tag `v<FullInt version>` exists; the pack and the C++ archive jobs then run
  `.github/scripts/fullint-at-tag.sh`, which makes a worktree of that tag and builds against it, so a
  FullDecimal that uses more than the FullInt it depends on fails in CI, not at a user's. Before the
  tag exists (a dry run now) they build against the tree with a warning; publishing already required
  the tag. Checked locally: against a worktree of `v1.0.0-preview.2` the build fails
  (`RoundingMode` missing), against one of HEAD it packs.
- **I14, the CI matrix:** a `cpp` job: GCC Debug, clang Debug and Release (Linux), MSVC x64 and x86
  Release (Windows); the Windows .NET job also runs net48 and net8.0 in a 32-bit process. All checked
  locally first (C++ 673,960 checks in each configuration; .NET x86: 79 on net48, 87 on net8).
- **M15:** the macOS archive is built with `-DCMAKE_OSX_DEPLOYMENT_TARGET=11.0`, as FullInt's.
- **Waiting for the owner:** the dry run of `fulldecimal-release.yml` (`publish: false`) on GitHub,
  and the Trusted Publishing policy for it on nuget.org (needed only to publish, which waits for
  FullInt 1.0.0-preview.3 on nuget.org anyway).
- **The first dry run** (run 51582461531): every test configuration, the package and the C++ archives
  for Linux x64 / arm64 and Windows x64 / x86 green; the macOS archive failed: libc++ offers
  `std::to_chars` for floating point from macOS 13.3 only, and the archive targets 11.0. C++
  `FromDouble` / `FromFloat` now use the same shortest search as C# on netstandard2.0
  (`ShortestRoundTrip`, checked by `double.txt`), so the library needs nothing newer than FullInt.
  The worktree variable is `FULLINT_TREE` (CMake reads `FULLINT_ROOT` for `find_package(FullInt)`,
  policy CMP0144); `archive.sh` prints a failing step's output instead of discarding it.
- **The second dry run** (run 51587013897, e3d1766): every job green: the checks, the package, all
  test configurations, the C++ archives for Linux x64 / arm64, macOS arm64 and Windows x64 / x86,
  each installed and consumed through `find_package` in Debug and Release. Skipped as designed: the
  package on the runners (FullInt preview.3 is not on nuget.org), vcpkg, publish. The artifacts of
  both dry runs were deleted afterwards (they never reach a GitHub release).

### 29.9 Step E results (2026-12-24)

- **I13:** OPERATIONS no longer says the quotient's scale is `decimal`'s. "Coming from decimal" says
  they agree in the common cases (`10 / 4`, `1.00 / 1`, `7.50 % 2`) and states where they differ:
  `100 / 2.5` is `4E+1` (`decimal` `40`), `5 % 7.00` is `5.00` (`decimal` `5`), checked against
  `decimal` on .NET 8.
- **Q17:** "Coming from decimal" notes that the JSON converter is in the net8.0 build only and what
  the serializer does on netstandard2.0. The `double` rule (Q16) was already there (step B); the
  5·10^8 limit and the mode literal (M9, M10) since step C.
- **M12:** `tools/README.md`: every vector file in the table (20 files, about 5 MB) with the stage
  that consumes it, the references named per file, the CI's gmpy2 2.1.5 and the 10-minute full run,
  the notes on roots, functions and what is not generated brought to the current rules. `sqrt.txt`'s
  header no longer says "not yet consumed" (regenerated, cases unchanged). This document: the stage 3
  status (I20 done, version preview.3 in the tree), Q17 and Q19, the plan's statuses.
- **I15:** the one-reference gap written down in `tools/README.md`: the scale rules are the design's
  own, so the default root path, the exact fractional powers and logarithms have no second source
  for the scale; `log2`, `logb`, the inexact `powf` and the trigonometry come from the MPFR Ziv loop
  alone. A second reference stays a task for stage 11 or later.

### 29.10 The owner's decisions after 10.1 (2026-12-24)

- **Q19:** functions, formats and generic math ship in 0.1-preview.
- **Q17, serialization on every target.** JSON for compatibility, a binary form for size; the text
  (`ToString`) is the readable form. Hexadecimal does not suit a fraction (no point in hex).
  - **JSON:** `FullDecimalJsonConverter` on every target framework; the netstandard2.0 build depends
    on the `System.Text.Json` package (8.0.5), so .NET Framework, .NET 6 and 7 read and write the
    same string of the invariant text as .NET 8.
  - **Binary** (revises the stage 5 decision of no binary form, §23): `ToByteArray`,
    `TryWriteBytes`, `GetByteCount` and a constructor from bytes (C++ `ToBytes`, `TryWriteBytes`,
    `GetByteCount`, `FromBytes`): the scale as a zigzag LEB128 varint, then the mantissa as
    `BigInteger.ToByteArray()` (two's complement, least significant first, the fewest bytes); `1.50`
    is `04 96 00`. A stable format, fixed by `vectors/bytes.txt` (2295 cases) in C# and C++. Still no
    `[Serializable]`.
  - **FullInt** has the binary form already (its bytes are the mantissa's part here) and the same
    JSON gap on netstandard2.0: the FullInt session is asked for the converter there too.

## 30. Stage 11, first part (2026-12-24)

**The harness.** `FullDecimal/FullDecimal.Benchmarks` (net8.0, net48) replaces the stage 1a prototype
(Q20: removed; it stays in git history). `quick [filter]` warms every case up (two passes with
pauses), calibrates a batch of about 1 ms, runs 15 interleaved rounds and prints the minimum per case
with the bytes allocated a call, one row per operation, one column per library: FullDecimal,
`decimal`, libmpdec 4.0.1 (P/Invoke, results into a reused number), ExtendedNumerics.BigDecimal.
`bdn` runs the same cases under BenchmarkDotNet. The machine was busy (about 56 % load from other
sessions): the times below are ratios within one run, the bytes are exact; published tables wait for
a quiet machine.

**Where FullDecimal stands** (net8.0, one run; ratio = the rival's time / FullDecimal's):

| | `decimal` | libmpdec | ExtendedNumerics |
|---|---|---|---|
| money `+ ×` (≤ 19 digits) | 0.9-1.0 | | |
| money `/` | 1.3 | | |
| money `ToString()`, `"F2"` | 1.6, 1.1-1.3 | | |
| money `a < c`, `Round(p, 2)`, the hash | 0.6-0.9 (2-4 ns behind) | | |
| `+` at 76 to 4864 digits | | 0.7-2.9 | 5-1100 |
| `×` at 76 to 4864 digits | | 1.4-49 | 11-84 |
| `Divide(a, b, n)` at 76 to 4864 digits | | 2.3-13 | 91-10000 |
| `Round(a, 2)` of a long value | | 0.05-0.22 (the binary mantissa divides by 10^k; libmpdec cuts digits) | |
| `ToString()` at 1216 / 4864 digits | | 0.76 / 0.42 (FullInt's conversion) | 4.8-9.3 |
| `Sqrt`, `Exp`, `Log`, `Log10`, `Pow` at 19 digits | | 7.4, 1.3, 5.8, 5.2, 5.8 | |
| the same at 100 digits | | 6.4, 2.9, 7.2, 9.0, 12 | |
| the same at 1000 digits | | 85, 98, 130, 136, 139 | |

**Done:**
- **M6, π by the Chudnovsky series with binary splitting** (`FullDecimal.Core/Series/Chudnovsky.cs`,
  C++ in `FullDecimal.cpp`): π·2^w within 2 units (the √10005 and the quotient floored, 32 guard
  bits). 10^5 digits 70 ms instead of 4.8 s, 10^6 digits 0.47 s (10^4: 24 ms against 211 ms). The
  former Machin-like series stays as a test: both agree within 4 units from 1 to 100,003 bits, in
  C# and C++.
- **M7, `"N2"` and the text:** the group sizes of a read-only `NumberFormatInfo` cached (the
  property copies its array each call), one repeated group size without a list of cuts, a thread's
  digit buffer for compact values and a thread's `StringBuilder` for short results. Allocations:
  `"N2"` 64 B (as `decimal`; about seven objects before), `ToString()` 64 B (272 B before, `decimal`
  64 B). `"N2"` went from 0.65 to about 0.95 of `decimal`'s speed.
- **The argument reduction of the functions measured** (the number of halvings j against the
  Taylor terms, interleaved in one process at 19, 100, 1000 and 5000 digits): `Exp` j = 1.2·√bits
  (was 0.6: 8-20 % faster at every size), `Atan` j = 0.3·√w (was 0.4: 7-10 % faster); `Log` and
  `Sin` / `Cos` were at their best (0.5). The error bounds take j as a parameter, so correctness does
  not depend on the choice; C# and C++ use the same values.

**What is FullInt's, not FullDecimal's:**
- At 19 digits a function spends its time in about 140 FullInt operations on 2-3 words (about
  50 ns each with an allocation): `Exp(x, 19)` 4-5 µs, 11 KB. Faster small values are item 2 of
  FullInt's plan (small values without the heap, `SuppressGCTransition`); a FullDecimal-only
  128-bit path would duplicate every function in two languages and is not planned.
- Long `ToString` / `Parse` (§19): 0.4-0.8 of libmpdec from 1000 digits.

**The C++ side** (`FullDecimal.Cpp/bench/fulldecimal_vs_rivals.cpp`, target
`fulldecimal_bench_rivals`): the library itself against libmpdec and, with `FULLDECIMAL_WITH_MPFR`,
MPFR 4.2.2 (vcpkg feature `mpfr`; results stay binary, the conversion to decimal is not timed).
Before timing every result is compared: with libmpdec digit for digit, with MPFR computed with 64
more bits and printed to the same D digits (a first check against MPFR's D + 2 digits cut at
D − 2 reported a carry of FullDecimal's rounding as a mismatch: the check was wrong, not the
value). One quick run, busy machine (ratio = the rival's time / FullDecimal's; above 1:
FullDecimal faster):

| op | libmpdec 19 / 100 / 1000 / 10⁴ digits | MPFR 19 / 100 / 1000 / 10⁴ digits |
|---|---|---|
| mul | 0.70 / 4.2 / 14 / 26 | 0.74 / 0.83 / 1.0 / 0.99 |
| div | 2.0 / 2.0 / 6.2 / 24 | 0.33 / 0.61 / 0.54 / 0.56 |
| sqrt | 10.5 / 10.7 / 101 / 364 | 0.26 / 0.30 / 0.30 / 0.37 |
| exp | 2.6 / 5.5 / 115 / 303 | 0.45 / 0.54 / 0.53 / 0.30 |
| ln | 9.5 / 11 / 166 / 881 | 0.65 / 0.73 / 0.44 / 0.23 |
| log10 | 9.3 / 12 / 163 / 1350 | 1.37 / 1.47 / 0.89 / 0.42 |
| pow(x, 2.5) | 9.7 / 19 / 166 / 610 | 0.48 / 0.62 / 0.50 / 0.27 |
| sin | | 0.45 / 0.55 / 0.33 / 0.32 |
| atan | | 1.26 / 2.14 / 0.78 / 0.35 |
| tostr | 1.03 / 0.92 / 0.66 / 0.27 | |
| parse | 1.54 / 1.42 / 1.52 / 0.70 | |

Fixed on the way (C++): `ToString` without a copy of the mantissa (one word straight into a
buffer), `Parse` of up to 19 digits without a text copy (0.57 → 1.03 and 0.62 → 1.54 of libmpdec
at 19 digits); `+ − ×` no longer count the exact digits for the resource rule unless an upper bound
from the words reaches the limit (`mul` at 19 digits 0.54 → 0.70; the same exceptions as before).

**What the tables say for the next work:**
- Against libmpdec FullDecimal is ahead except `mul` at 19 digits (C++ has no compact form) and long
  `tostr` (FullInt's conversion, §19).
- Against MPFR the gaps are `sqrt` (FullDecimal scales by 10^k around `IntegerSqrt`), the division
  (the same around FullInt's division) and the functions at 10⁴ digits (0.23-0.42): MPFR switches to
  asymptotically faster methods there; FullDecimal's Taylor series with halvings would need binary
  splitting (the bit-burst method for `exp` / `ln` and the trigonometry) to follow.

**11b, exp (2026-12-24):** `exp` by the bit-burst method (`FullDecimal.Core/Series/BitBurst.cs`,
C++ in `FullDecimal.cpp`): r divided by 2^16, cut into pieces of doubling length (16, 16, 32, … bits),
each piece's Taylor series of p/2^q by binary splitting with one long division, the pieces
multiplied and the product squared 16 times; the error counted in units (1.1 a piece, the products
and squarings by the values' size). From about 1800 digits (6000 bits, the measured crossover;
Taylor with halvings below). A first version took twice the terms (2^(−done) underflowed in
`double` past 1074 bits): the bound is now a logarithm. Both paths agree digit for digit in every
mode (tests in C# and C++, 30 to 4000 digits). Against the former path: 1.8× at 3000 digits, 3.6× at
10⁴, 4.9× at 3·10⁴; against MPFR (C++): 1.21 at 3000 digits, 1.29 at 10⁴, 0.94 at 3·10⁴ (was 0.30 at
10⁴). `pow` and `sinh` / `cosh` follow `exp`; `pow` (0.40-0.60) now waits for `ln`.

**11b, ln (2026-12-24):** `ln` by one Newton step on e^x = y on top of the bit-burst `exp`
(`LnNewton`, C# and C++): a₀ = ln y to W/2 + 32 bits (recursively, the series at the bottom),
u = y·e^(−a₀) − 1, ln y ≈ a₀ + u; the error is exp's error times y < 2, y's unit times e^(−a₀) < 2,
the floor, and |ln(1 + u) − u| ≤ u² with |u| within a₀'s error. From 6000 bits (the crossover in
.NET is about 1500-2000 digits). Both paths agree digit for digit in every mode (tests in C# and
C++). In .NET against the atanh series: 1.8-2× at 10⁴ digits, 4.7× at 10⁵. Against MPFR (C++,
a loaded machine): `ln` 0.55 at 10⁴ digits, 0.50 at 3·10⁴ (was 0.23); `log10` 1.09 at 10⁴ (was
0.42); `pow` 0.67-0.69 at 3000-10⁴ (was 0.40-0.60). Against libmpdec `ln` is 2000-2500× faster
from 10⁴ digits. MPFR's remaining lead in `ln` is its own method (an AGM); a later step if needed.

**11b, sin / cos and atan (2026-12-24):** `BitBurst.SinCos` (C# and C++): r halved 8 times, the same
pieces as `exp`; each piece's sin by binary splitting (one division), its cos = √(1 − sin²) (well
conditioned there: d cos / d sin = −tan of a tiny angle; cheaper than a second series); the pieces
joined by the addition formulas, the angle doubled back by sin 2a = 2 sin a cos a, cos 2a = 1 − 2 sin²a
(two products a step, the error at most 3.64× a step). `atan` by one Newton step on tan a = t:
atan t = a₀ + atan z, z = (t·cos a₀ − sin a₀) / (cos a₀ + t·sin a₀), a₀ to W/2 + 32 bits recursively;
`asin`, `acos`, `atan2` follow (they go through the same atan). From 6000 bits (`TrigBurstBits`).
The series and the bit-burst paths agree digit for digit in every mode (tests in C# and C++; a
per-thread test switch `t_trigPath` picks a path, as the function chain is long). In .NET against
the series: `sin` 2.7-3.2× at 10⁴ digits, 5× at 3·10⁴; `atan` 1.7× / 2.3×; the core of sin / cos costs
1.8× that of `exp`. Against MPFR (C++, a loaded machine): `sin` 0.60 at 3000 digits, 1.08 at 10⁴,
0.82 at 3·10⁴; `atan` 0.62-0.63 from 3000 digits (was about 0.35). At 1000 digits (the series path)
`sin` stays at 0.34 of MPFR: the small sizes are a later step. 11b is done.

**11c, sqrt and the division (2026-12-24), first part:** the time at 10⁴ digits (C++) went to the
power of ten (`MultiplyByPow10`, 27-35%), the remainder (`IntegerSqrtRem` 89 µs against `IntegerSqrt`
61 µs, `DivRem` 79 against a quotient alone 58) and the integer core itself. With digits given, the
quotient and the root now come without the remainder, with two guard digits (`TryGuardQuotient`,
`TryGuardSqrt`, C# and C++): the floor is exact, so the guard digits decide the rounding unless they
are 00 or 50 (about 2% of the values; then the remainder path as before; with a cut-off tail the
root's 50 means above half). From 2048 bits of the dividend and 600 digits of the root. Tests in C#
and C++ compare both paths on long operands, exact quotients and roots, and ties. At 10⁴ digits:
C++ sqrt 128 → 107 µs, division 114 → 102 µs; .NET 13-21% faster. Against MPFR (C++): division 0.65
at 10⁴ digits, 0.96 at 10⁵; sqrt 0.49 / 0.47 (were 0.56 / 0.37). **For the FullInt session:**
`MultiplyByPow10(value, k)` for k > 19 computes `(value << k)·5^k` (C# and C++): a short value becomes
long before the product (k = 20000: 40 µs against 0.84 µs for `(value·5^k) << k`; a long value 1.4×).
With that fixed, about 37 µs less at 10⁴ digits: the division about 1.1 of MPFR, sqrt about 0.8; what
remains of sqrt is FullInt's integer root (61 µs alone against MPFR's whole 55 µs).

**11c, after FullInt's fix (66827e8, `(value·5^k) << k`):** at 10⁴ digits C++ sqrt 107 → 58 µs,
the division 102 → 80 µs (the dividend here is long: its product by 10^k, 26 µs, stays a long
product). Against MPFR (C++, a loaded machine): sqrt 0.56 at 1000 digits, 0.75 at 10⁴, 0.88 at 10⁵
(were 0.39 / 0.49 / 0.47); the division 0.70 / 0.65 / 0.99. .NET at 10⁴ digits: sqrt 127 µs, the
division 180 µs. What remains is FullInt's: the integer root and the long division (preview.4 plan
of the FullInt session: `IntegerSqrt` against MPFR, the remainder from Newton's last step).

**11d, first part (2026-12-25, not measured yet: on battery):** `Compare` and `CompareMagnitudes` of
two compact values whose scales differ by at most 9 align them in 128 bits directly (2^96·10^9 <
2^126) instead of counting both values' digits first (2.50 against 2.5000; `Equals` of different
scales goes there too). Test: 20 000 random pairs near 2^96, equal values of different scales,
against the sign of the exact difference. Still open in 11d: `Round` and the hash need a profile on
a quiet machine (their compact paths are already a division a word and a product mod 2^61 − 1;
what costs there is not known without one), then the measured table.

**11e, code (2026-12-26, not measured yet: on battery):** in C++ `Multiply(result, a, b)` (and so
`*=`, `operator*`) writes the product into result's mantissa buffer by FullInt's `Multiply` into
(a short product takes no new number; aliasing is FullInt's), and `Add` / `Subtract` of equal scales
the same by FullInt's `Add` / `Subtract` into; the scale is checked before any write, so an aliased
result keeps its value when the scale overflows. Different scales still build the aligned operand.
Test: 3000 random pairs (up to 80 digits), a fresh result, one that held a 300-digit value, result
aliasing a, b or both, against the mantissas' arithmetic (48 002 checks). To measure on the laptop:
`mul` / `add` at 19-40 digits against the commit before (A/B, interleaved).

**Next in stage 11** (added to the plan, §11): ~~**11b** the functions at thousands of digits by
binary splitting~~ (done, above); **11c** `sqrt` and the division against MPFR; **11d** the small `decimal` gaps in
.NET; **11e** `mul` of short values in C++ (code done, above); the published tables on a quiet machine. For the
FullInt session: long `ToString` / `Parse`.
