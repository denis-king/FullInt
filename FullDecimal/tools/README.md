# FullDecimal reference tooling

`gen_vectors.py` writes the golden vectors in `../vectors/`. The C# and C++ harnesses read them; the
files are committed, so the harnesses need no Python:
- C++: `FullDecimal.Cpp/tests/vectors_mpdec.cpp` (target `fulldecimal_vectors_mpdec`, CTest
  `vectors_mpdec`) recomputes every case with libmpdec from C++; `FullDecimal.Cpp/tests/
  fulldecimal_tests.cpp` (CTest `fulldecimal_tests`) checks C++ FullDecimal on the operations it has;
- C#: `FullDecimal.Tests` (`VectorTests`) checks FullDecimal on the operations it has; the
  prototype's mode `vectors` still runs its own.

## Running

```
python FullDecimal/tools/gen_vectors.py            # regenerate all files in FullDecimal/vectors
python FullDecimal/tools/gen_vectors.py --check    # regenerate in memory, compare with the files on disk
python FullDecimal/tools/gen_vectors.py --only div divd
```

Needs Python 3.12+ (made with 3.14.2, whose `decimal` is libmpdec 4.0.0) and `gmpy2` (2.3.2).
Takes a few seconds. The output is deterministic: fixed seeds, one random stream per file
(`random.Random("20261221:<op>")`), so adding cases to one file does not change the others. Only
the third header line (the reference versions) depends on the installed Python and gmpy2.

Every case is computed twice: by the reference (Python `decimal`; exact integer arithmetic on gmpy2
for the square roots in directed modes) and by an independent naive implementation of the design's
rules on Python integers (`ref_*` in the script; `ref_div` is a line-by-line port of
`FullDecimal.Prototype/Reference.cs`). A disagreement is printed and the script exits with code 1;
no case is dropped. `exp` and `ln` have no integer reference: each result is checked to lie within
half an ulp of MPFR (gmpy2) with spare bits, plus MPFR's error bound.

Clean room: libmpdec and MPFR are used through their outputs only.

## Format

- UTF-8, LF, one case per line, fields separated by one space.
- Lines starting with `#` are comments. Each file starts with a header: generator version, seed,
  reference versions, the reference settings (`produced by`), the rule, the line shape, the status
  and the case count. `# section: ...` lines name the operand distribution that follows.
- A number is `<signed integer mantissa>e<exponent>`, exponent = −scale: `-12345e-2` (−123.45,
  scale 2), `150e-2` (1.50: the trailing zero is part of the value's representation), `1e3`
  (scale −3), `0e-2` (zero with scale 2). Zero never has a sign (D7).
- Rounding modes by FullInt's `RoundingMode` names: `HalfEven`, `HalfUp`, `HalfDown`, `Down`
  (toward zero), `Up` (away from zero), `Floor`, `Ceiling`.
- An exception is a result token: `!DivideByZero`.
- A harness compares mantissa and scale exactly (not only the value), except `cmp`.

## Files

| File | Line | Rule | Reference settings | Cases | Status |
|---|---|---|---|---|---|
| `add.txt` | `add a b r` | exact; scale = max | `decimal`, prec `MAX_PREC`, Inexact/Rounded checked clear | 3539 | stage 4 |
| `sub.txt` | `sub a b r` | exact; scale = max | same | 3538 | stage 4 |
| `mul.txt` | `mul a b r` | exact; scale = sum | same | 3546 | stage 4 |
| `cmp.txt` | `cmp a b r` | −1 / 0 / 1 by value (1.5 == 1.50) | `compare` | 3904 | stage 4 |
| `div.txt` | `div a b r` | default path (operator `/`), see below | see below | 4399 | stage 7 |
| `divd.txt` | `divd a b digits mode r` | `Divide(a, b, digits, mode)`: exactly `digits` significant digits | `Context(prec=digits, rounding=mode).divide` | 4539 | stage 7 |
| `round.txt` | `round x decimals mode r` | `Round(x, decimals, mode)`: scale = `decimals`, may be negative; more decimals append zeros | `quantize(x, 1e-decimals)`, prec `MAX_PREC` | 5565 | stage 6 |
| `roundsig.txt` | `roundsig x digits mode r` | round to `digits` significant digits | `Context(prec=digits, rounding=mode).plus(x)` | 4928 | stage 6 |
| `rem.txt` | `rem a b r` | remainder of the truncated integer quotient; sign of a; scale = max | `divmod`, prec `MAX_PREC` | 2855 | stage 6 |
| `divrem.txt` | `divrem a b q r` | q: truncated integer quotient, scale 0; r as `rem` | same | 2856 | stage 6 |
| `sqrt.txt` | `sqrt x digits mode r` | exactly `digits` digits, all modes | exact integer roots (gmpy2 `isqrt_rem`); HalfEven also equal to `Context(prec=digits).sqrt` and checked against MPFR | 2443 | not yet consumed (9a) |
| `exp.txt` | `exp x digits HalfEven r` | correctly rounded, half-even only | `Context(prec=digits).exp` | 723 | not yet consumed (9b) |
| `ln.txt` | `ln x digits HalfEven r` | correctly rounded, half-even only | `Context(prec=digits).ln` | 721 | not yet consumed (9b) |

About 3.9 MB in all. All contexts use `Emax = MAX_EMAX`, `Emin = MIN_EMIN`, traps off; flags are
checked after each operation. A `-0` from `decimal` is written as `0` with the same exponent.

### Operand distributions (sections)

Each binary file has: hand-picked cases; pairs from an edge pool (zeros, ±1, 2^32, 2^63, 2^64,
2^96, 10^19, 10^28, 2^128 and their neighbours at scales 0, 4, 19, 28, −2); compact boundaries
crossed by ±1 and a few; money-like values (≤ 28 digits, scales 0..8); boundary-sized operands;
general values (up to 40 digits, scales −5..30, trailing zeros, runs of nines); zeros with various
scales; negative scales; scale differences above 19 (up to 400); large values (40 to 2000 digits);
the extreme scales ±(2^30 − 64) where the operation stays bounded. Every scale, operand and
result, is within ±(2^30 − 64).

`div` adds: the samples of `Checks.Samples()` in the prototype (asserted to reproduce exactly),
negated; A1 quotients with 19 to 200 integer digits; rounding carries (`999..9.5 / 1`, quotients
just below 10^k); ties at the 20th digit and `.5` past 19 integer digits; exact quotients at the
ideal scale; small money shapes; division by zero. `divd`, `round`, `roundsig` run every operand
set in all seven modes and add ties (an exact half at the rounding position, both signs, even and
odd kept digit), near ties and carries.

### The default-path division and Python

The rule (design §3.2, A1, D3): working precision = max(19, integer digits of the quotient),
HalfEven, never rounded left of the point; an exact quotient that fits takes the ideal scale
scale(a) − scale(b), raised only as needed.

In `decimal`: prec = max(19, digits of `divide_int(|a|, |b|)`), `ROUND_HALF_EVEN`. One case differs:
a rounding carry past the units digit (`9999999999999999999.5 / 1`), where `decimal` gives
`1.000000000000000000E+19` (prec digits, exponent 1). The rule keeps the units digit, so the
generator re-expresses such an Inexact result with a positive exponent at exponent 0 (an exact
`quantize`): `10000000000000000000`. Redoing the division with prec + 1 (as `MpdecChecks` in the
prototype did until this generator found it; fixed) is not equivalent: it gives
`9999999999999999999.5` there.

### Other notes on the rules

- `roundsig`: `plus` with prec = `digits` returns a value with at most `digits` digits unchanged
  (scale and trailing zeros kept, no padding); otherwise exactly `digits` digits, with a negative
  scale when the cut is left of the point; a carry keeps `digits` digits (`9995` to 3 → `100e1`).
- `divd`: an exact quotient takes the scale closest to the ideal one that fits `digits`
  (`1000 / 5` to 2 digits → `20e1`, not `2e2`).
- `sqrt`: an exact root takes the scale closest to ceil(scale/2) (the exponent floor(exponent/2))
  that fits `digits`; the odd-scale rule (Q5) is still open in the design. `decimal`'s `sqrt`
  ignores the context's rounding (always half-even), so the directed modes come from exact integer
  roots: the root of m·10^j at the chosen scale, exactness from the remainder, the half-way
  comparison 4N against (2R + 1)², all in integers. Negative arguments are not generated.
- `exp`, `ln`: `decimal` rounds them correctly with half-even only. Their exact cases (`exp(0) = 1`,
  `ln(1) = 0` at scale 0) follow `decimal`; the design has not fixed the scales of functions (Q8).
  Arguments of `ln` ≤ 0 are not generated.
- Division by zero is `!DivideByZero` for `div`, `divd`, `rem`, `divrem`, also for `0 / 0` and
  `x % 0` (in `decimal` these are InvalidOperation; the design throws on any zero divisor).
- Not generated: overflow of the scale (the exact margin, Q5, is open), the resource rule (Q7), the
  rounded `Add` / `Subtract` / `Multiply(a, b, digits, mode)` (O15; a later version of the script).

## libmpdec for the C++ harness and the benchmark

libmpdec (BSD) is a test and benchmark dependency only; FullDecimal never links it. The CMake of
`FullDecimal.Cpp` looks in `FULLDECIMAL_LIBMPDEC_DIR` (default
`out/thirdparty/mpdecimal-src/mpdecimal-4.0.1/libmpdec`, git-ignored), then, outside Windows, in
the system paths.

- Source: `https://www.bytereef.org/software/mpdecimal/releases/mpdecimal-4.0.1.tar.gz`,
  SHA-256 `96d33abb4bb0070c7be0fed4246cd38416188325f820468214471938545b1ac8`.
- Windows (x64): unpack into `out/thirdparty/mpdecimal-src`, then in a VS x64 developer prompt in
  `libmpdec`: `copy Makefile.vc Makefile` and `nmake MACHINE=x64 DEBUG=0`. The build uses the DLL
  (`libmpdec-4.0.1.dll` + its import library; copied next to the executables).
- Linux: `./configure --prefix=/usr/local --disable-cxx && make && sudo make install && sudo
  ldconfig` (Ubuntu 24.04 has no `libmpdec-dev`; `.github/workflows/fulldecimal.yml` does this).
