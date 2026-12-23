# Algorithms

Notation: `n`, `m` are operand sizes in 64-bit limbs; `M(n)` is the cost of multiplying two n-limb numbers.

## Current implementation

The same algorithms run in the .NET library (C#, `FullInt.Core`) and the C++ one (`FullInt.Cpp/src`). The words inside are 64-bit, most significant first. The thresholds below are the x64 defaults in words; x86 and the narrower ARM64 cores (`ArmCpu.Narrow`, e.g. Neoverse-N1) have their own.

### Kernels (assembly, `FullInt.Asm/Sources`)

| Kernel | x64 baseline | x64 with BMI2 / ADX / AVX2 | x86 | ARM64 | ARMv7 (32-bit digits) |
|---|---|---|---|---|---|
| Add, subtract | `adc` / `sbb` loops | | 32-bit port | `adcs` / `sbcs`, `ldp` / `stp` | `adcs` / `sbcs`, `ldm` / `stm` |
| Compare, AND / OR / XOR, shifts | scalar | AVX2 (`CompareAvx2`, `LogicAvx2`, `ShiftAvx2`) | scalar | scalar | scalar |
| Multiply basecase | product scanning (`Mult`) | `mulx` + `adcx` / `adox` (`MultAdx`) | 32-bit port | `mul` / `umulh` | `umaal`, two rows a pass |
| Square, low half of a product | `Sqr` | `SqrAdx`, `MulLoAdx` | ✓ | ✓ | ✓ |
| Montgomery product (ModPow, the Lucas test; low word first) | `mul` / `adc`, one pass a word, two words in registers (`MontMul`) | `mulx` + `adcx` / `adox`, two rows a word (`MontMul`) | C# / C++ | C# / C++ | C# / C++ |
| Divide by one word | `div` | precomputed reciprocal (`DivRecip`, Möller–Granlund) | `div` | reciprocal (no 128/64 `udiv`) | reciprocal (its first guess on VFP: no `udiv` on every ARMv7) |
| Long division, approximate quotient | estimate + correction (`Div`) | reciprocal of the top words | ✓ | reciprocal | reciprocal; the multiply-subtract on the complement (one `umaal` a digit) |
| Decimal text, both ways | base 10¹⁹ (`ToDecString`, `FromDecString`), the fraction method for short numbers | | ✓ | ✓ | ✓ |
| NTT butterflies | — | AVX2 (`NttAvx2`) | AVX2 | NEON (`NttNeon`) | NEON when present (`NttNeon`, generated) |
| Schönhage–Strassen butterflies | — | `FftAdx` | C# / C++ | C# / C++ | C# / C++ |

The kernel set is picked at start-up with `cpuid`; `FULLINT_CPU=baseline` forces the baseline set. On .NET a call into a kernel costs about 12–16 ns, and the short calls skip the GC transition on .NET 8 (`SuppressGCTransition`). The shortest operations (one or two words, short compares) stay in C#.

### Multiplication

| Size (shorter operand) | Algorithm | Cost |
|---|---|---|
| 1 word | `Math.BigMul` in C# | O(1) |
| below 64 | schoolbook basecase in assembly; squaring has its own kernel up to 96 | O(n·m) |
| 64 – 255 | Karatsuba | O(n^1.585) |
| 256 – 511 | Toom-3 (points 0, 1, −1, −2, ∞; Bodrato's interpolation) | O(n^1.465) |
| 512 – 1023 | Toom-4 | O(n^1.404) |
| from 1024 | Toom-6 | O(n^1.338) |
| from 896 (when the AVX2 / NEON kernels exist) | **NTT**: 32-bit digits, three primes below 2³⁰, transform length 2^k or 3·2^k, Garner's CRT; products up to 2²¹ words | O(n log n) |
| from 8192 (no NTT kernels) | **Schönhage–Strassen**: convolution mod 2^N + 1, twiddles as shifts | O(n log n log log n) |
| unbalanced operands | the longer one is cut into pieces of the shorter one's length | |

Karatsuba and the Toom levels are written in the upper layer (C# / C++) over the assembly add, subtract, shift and exact-division kernels. Their scratch memory comes from `ArrayPool` (C#) or a thread-local buffer (C++).

### Division

| Case | Algorithm | Cost |
|---|---|---|
| divisor of one word | reciprocal per word (Möller–Granlund) | O(n) |
| short divisor or short quotient | long division in assembly: the digit estimated from the top words, at most a couple of corrections | O(n·m) |
| divisor and quotient both from 96 words | **Burnikel–Ziegler** (block size 48), over the fast multiplication | O(M(n)·log n) |
| divisor from 2048 words (C++ on x64 from 1408) | **Newton reciprocal**, then the quotient in blocks (Barrett style): about 2.5–4.5 products in all | O(M(n)) |
| quotient only (`/` without the remainder) | an approximate quotient from the top words, corrected by one multiplication | saves the remainder's product |

### Decimal text

| Direction | Algorithm | Cost |
|---|---|---|
| `ToString` | divide and conquer by cached powers 10^(19·2^k); leaves of 32–48 words in assembly (base 10¹⁹, or the fraction method) | O(M(n)·log n) |
| `Parse` | divide and conquer: halves multiplied by the cached powers; leaves of up to 912 digits in assembly | O(M(n)·log n) |

### Other operations

| Operation | How |
|---|---|
| Bit operations on negative numbers | the two's complement computed on the fly, as `BigInteger` |
| Shifts | word moves plus `shld` / `shrd` (x64), `extr` (ARM64), AVX2 for long numbers |
| `Pow` | binary exponentiation, squaring through the squaring path |
| Conversion to `double` / `float` | the top 63 bits plus a sticky bit, one rounding (correctly rounded) |

### Number theory

| Operation | Algorithm |
|---|---|
| GCD | **Lehmer's** passes with 62-bit cofactors gathered in two halves; from 384 words the **half gcd** (recursion on the top half of the bits, the matrices applied to the low parts only) |
| Extended GCD, modular inverse | the same passes with the cofactors followed; from 112 words the half gcd's matrices; the canonical pair (\|x\| <= \|b\| / 2g) |
| Jacobi symbol | along Euclid's remainder sequence with the sign from the residues mod 8 (a 1024-entry table), the gcd's passes with sure quotients; from 384 words through the half gcd |
| ModPow | Montgomery form + **sliding window**: up to 22 words (x64) one pass a word in assembly (`MontMul`), beyond from whole products (REDC); even moduli by the plain way |
| Integer square root | Zimmermann's recursive square root (*Modern Computer Arithmetic*, alg. 1.12) split by words |
| n-th root, perfect powers | Newton from above with precision doubling; `IsPerfectPower` tries prime exponents restricted by small-prime multiplicities |
| Primality | trial division, then **Baillie–PSW** (strong test to base 2, the strong Lucas test in Montgomery form), optionally more random bases |
| Rounded division, powers of 10 | the truncated quotient moved by the mode (2·\|r\| against \|d\|); 10^k = 2^k·5^k, cached below 1024, the last longer one kept; a quotient 0 seen from the bit length |

## Planned algorithms

| Operation | Algorithm |
|---|---|
| Parallel products (opt-in) | Above about 100k bits, the top-level Toom subproducts or the NTT transforms on several threads |
| Loop variants per CPU | two or three shapes of the basecase product and the division pass, the tuner choosing |

## Correctness strategy

- **Reference oracles.** The .NET suite checks every operation against `System.Numerics.BigInteger`; the C++ suite against GMP.
- **Both cores and every kernel set.** The .NET suite runs on the native and the managed core (`FULLINT_FORCE_MANAGED=1`); the C++ suite with the CPU's kernels and with `FULLINT_CPU=baseline`; on ARM64 and ARMv7 every assembly kernel is also checked word for word against its portable C++ version (`fullint_arm64_kernels`).
- **Edge cases, not only uniform random words.** The generators include:
  - all-ones words, single set bits, powers of two ± 1;
  - divisors whose top word is `0x8000…0000` or `0xFFFF…FFFF`;
  - quotient digits that hit `2⁶⁴ − 1`;
  - lengths around every threshold.
- **Identities**: `(a·b)/b == a`, `a == q·b + r` with `|r| < |b|`, `Parse(ToString(a)) == a`.
- **Platforms**: Windows x64 and x86, Linux x64 (Docker), Linux ARM64 (a phone and a cloud machine), Linux ARMv7 (the cloud machine running AArch32 code).
- **CI**: CI (GitHub Actions, on every push) runs the suites on Windows x64, x86 and ARM64, Linux x64, ARM64 and ARMv7, and macOS (Apple Silicon and Intel).
- **Planned**: a long randomized run on a schedule.

## References

- D. Knuth, *The Art of Computer Programming*, vol. 2, §4.3 "Multiple-Precision Arithmetic"
- R. Brent, P. Zimmermann, *Modern Computer Arithmetic* (free PDF), the most practical reference for every algorithm above
- N. Möller, T. Granlund, "Improved division by invariant integers", IEEE TC 2011
- C. Burnikel, J. Ziegler, "Fast Recursive Division", MPI-I-98-1-022
- M. Bodrato, "Towards Optimal Toom-Cook Multiplication for Univariate and Multivariate Polynomials"
- GMP manual, chapter "Algorithms" (the published descriptions only: the library is written clean-room, GMP serves as a timing reference)
