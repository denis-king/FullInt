# FullDecimal reference tooling

`gen_vectors.py` writes the golden vectors in `../vectors/`. The C# and C++ harnesses read them; the
files are committed, so the harnesses need no Python:
- C++: `FullDecimal.Cpp/tests/vectors_mpdec.cpp` (target `fulldecimal_vectors_mpdec`, CTest
  `vectors_mpdec`) recomputes every case with libmpdec from C++; `FullDecimal.Cpp/tests/
  fulldecimal_tests.cpp` (CTest `fulldecimal_tests`) checks C++ FullDecimal on the operations it has;
- C#: `FullDecimal.Tests` (`VectorTests`) checks FullDecimal on every file.

## Running

```
python FullDecimal/tools/gen_vectors.py            # regenerate all files in FullDecimal/vectors
python FullDecimal/tools/gen_vectors.py --check    # regenerate in memory, compare with the files on disk
python FullDecimal/tools/gen_vectors.py --only div divd
```

Needs Python 3.12+ (made with 3.14.2, whose `decimal` is libmpdec 4.0.0) and `gmpy2` (made with
2.3.2). CI runs `--check` on Ubuntu 24.04 with its `python3-gmpy2`, which is 2.1.5: write new code
for that version too (for one, its `gmpy2.context()` takes keyword arguments only), and check a new
generator in a `ubuntu:24.04` container before pushing. A full run takes about 10 minutes, mostly
the MPFR Ziv loops of the functions; `--only` regenerates single files in seconds. The output is deterministic: fixed seeds, one random stream per file
(`random.Random("20261221:<op>")`), so adding cases to one file does not change the others. Only
the third header line (the reference versions) depends on the installed Python and gmpy2.

Every case is computed twice: by the reference (Python `decimal`; exact integer arithmetic on gmpy2
for the roots and the integer power; Python `fractions` for exact powers and logarithms; MPFR in a
Ziv loop on exact rational bounds for the functions) and by a second, independent procedure where
one exists: a naive implementation of the design's rules on Python integers (`ref_*` in the script;
`ref_div` is a line-by-line port of the stage 1a prototype's `Reference.cs`, in git history), `decimal` for the
half-even functions it has (`exp`, `ln`, `log10`, `sqrt`, `power`), or MPFR within half an ulp for
the cases `decimal` decides. A disagreement is printed and the script exits with code 1; no case is
dropped. The `produced by` header line of each file names its references.

**Where there is one reference only** (audit 2026-12-23, I15): the scale rules are the design's
own, so the files of operations `decimal` does not define the same way have no second source for
the scale: the default path of the roots (A1 applied to roots), exact fractional powers (`powf`),
exact logarithms (`log10`, `log2`, `logb`) and the exact cases of the functions. The values of
`log2`, `logb`, the inexact `powf` and every trigonometric function come from the MPFR Ziv loop
alone (no `decimal` counterpart). The stage 10.1 audit rechecked about 18,000 lines by a procedure
of its own and found no error; a second reference in the repository is still missing.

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

| File | Line | Rule | Cases | Consumed from |
|---|---|---|---|---|
| `add.txt`, `sub.txt` | `add a b r` | exact; scale = max | 3539, 3538 | stage 4 |
| `mul.txt` | `mul a b r` | exact; scale = sum | 3546 | stage 4 |
| `cmp.txt` | `cmp a b r` | −1 / 0 / 1 by value (1.5 == 1.50) | 3904 | stage 4 |
| `div.txt` | `div a b r` | default path (operator `/`), see below | 4399 | stage 7 |
| `divd.txt` | `divd a b digits mode r` | `Divide(a, b, digits, mode)`: exactly `digits` significant digits | 4539 | stage 7 |
| `round.txt` | `round x decimals mode r` | `Round(x, decimals, mode)`: scale = `decimals`, may be negative; more decimals append zeros | 5565 | stage 6 |
| `roundsig.txt` | `roundsig x digits mode r` | round to `digits` significant digits | 4928 | stage 6 |
| `rem.txt`, `divrem.txt` | `rem a b r`, `divrem a b q r` | truncated integer quotient (scale 0); remainder with the sign of a, scale = max | 2855, 2856 | stage 6 |
| `sqrt.txt` | `sqrt x digits mode r` | exactly `digits` digits, all modes; exact roots at the scale closest to ceil(scale / 2) | 2443 | stage 9a |
| `root.txt` | `root x n digits mode r` | `RootN`, the same rule with ceil(scale / n); odd roots of negative values | 2012 | stage 9a |
| `pow.txt` | `pow x n digits mode r` | integer power: exact for n ≥ 0, `1 / x^|n|` for n < 0; with digits rounded | 1047 | stage 9a |
| `exp.txt`, `ln.txt` | `exp x digits mode r` | correctly rounded in every mode; exp(0) = 1, ln(1) = 0 | 1843, 1841 | stage 9b |
| `log10.txt`, `log2.txt` | `log10 x digits mode r` | correctly rounded; exact for powers of 10 / of 2 | 1944, 1944 | stage 9b |
| `logb.txt` | `logb x b digits mode r` | `Log(x, b)`: correctly rounded; exact when the value is a finite decimal | 1211 | stage 9b |
| `powf.txt` | `powf x y digits mode r` | `Pow(x, y)` with a fractional exponent: exact when the power is a finite decimal, else correctly rounded | 1020 | stage 9b |
| `trig.txt` | `<function> <arguments> digits mode r` | the trigonometric and hyperbolic functions, their inverses, `Atan2`, `Pi`, `E`: correctly rounded in every mode | 7385 | stage 9c |
| `double.txt` | `double <bits> r` | `(FullDecimal)double`: the shortest round trip, the scale of .NET's round-trip text | 2834 | stage 10.1 |
| `bytes.txt` | `bytes x <hex>` | the binary form: zigzag varint scale, then the mantissa's two's complement bytes | 2295 | Q17 |

The exact rule, the line shape and the references are in each file's header. Stage 10.1 added
sections for the classes the audit found unreached (`# section: audit 2026-12-23: ...`): base 1,
powers of ten with large exponents, tiny exponents, exact logarithms with q > 1000, `Atan2` with
exponent gaps up to 10^5.

About 5 MB in all. All contexts use `Emax = MAX_EMAX`, `Emin = MIN_EMIN`, traps off; flags are
checked after each operation. A `-0` from `decimal` is written as `0` with the same exponent.

### Operand distributions (sections)

Each binary file has: hand-picked cases; pairs from an edge pool (zeros, ±1, 2^32, 2^63, 2^64,
2^96, 10^19, 10^28, 2^128 and their neighbours at scales 0, 4, 19, 28, −2); compact boundaries
crossed by ±1 and a few; money-like values (≤ 28 digits, scales 0..8); boundary-sized operands;
general values (up to 40 digits, scales −5..30, trailing zeros, runs of nines); zeros with various
scales; negative scales; scale differences above 19 (up to 400); large values (40 to 2000 digits);
the extreme scales ±(2^30 − 64) where the operation stays bounded. Every scale, operand and
result, is within ±(2^30 − 64).

`div` adds: the samples of `Checks.Samples()` of the stage 1a prototype (asserted to reproduce exactly),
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
  that fits `digits` (the General Decimal Arithmetic rule; `root` uses ceil(scale / n)). `decimal`'s `sqrt`
  ignores the context's rounding (always half-even), so the directed modes come from exact integer
  roots: the root of m·10^j at the chosen scale, exactness from the remainder, the half-way
  comparison 4N against (2R + 1)², all in integers. Negative arguments throw and are not generated.
- The functions: `decimal` rounds `exp`, `ln`, `log10` correctly with half-even only, so the other
  modes come from MPFR in a Ziv loop on exact rational bounds (the inputs' rounding times each
  function's condition number). The exact cases follow the design (§25-§27): `exp(0) = 1`,
  `ln(1) = 0` at scale 0 as `decimal` gives them; an exact logarithm (10^k, 2^k, x^q = b^p) is the
  finite decimal, rounded only when longer than `digits`; an exact fractional power keeps all its
  digits. Arguments outside a domain throw and are not generated.
- Division by zero is `!DivideByZero` for `div`, `divd`, `rem`, `divrem`, also for `0 / 0` and
  `x % 0` (in `decimal` these are InvalidOperation; the design throws on any zero divisor).
- Not generated: overflow of the scale and the resource rule (`OverflowException`: covered by the
  tests, `AuditScenarioTests` in C# and `AuditScenarios()` in C++, each under a time limit), and the
  rounded `Add` / `Subtract` / `Multiply(a, b, digits, mode)` (O15; the tests check them against the
  exact result rounded by `RoundToPrecision`).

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

## MPFR for the C++ benchmark

MPFR (LGPL) is a benchmark dependency only, never linked into FullDecimal. `fulldecimal_bench_rivals`
takes it with `-DFULLDECIMAL_WITH_MPFR=ON`: on Windows through vcpkg's manifest feature `mpfr`
(`FullDecimal.Cpp/vcpkg.json`, the baseline in `vcpkg-configuration.json`), for example

```
cmake -S FullDecimal/FullDecimal.Cpp -B out/build/x64-mpfr -G Ninja -DCMAKE_BUILD_TYPE=Release \
  -DCMAKE_TOOLCHAIN_FILE=<vcpkg>/scripts/buildsystems/vcpkg.cmake -DVCPKG_MANIFEST_FEATURES=mpfr \
  -DVCPKG_TARGET_TRIPLET=x64-windows-static-md-rel -DVCPKG_OVERLAY_TRIPLETS=<dir> -DFULLDECIMAL_WITH_MPFR=ON
```

with a release-only triplet (`VCPKG_BUILD_TYPE release`): MPFR's debug configure probes open
"abort() has been called" dialogs that block the build. Linux: `libmpfr-dev`.
