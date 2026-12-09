    .include "abi.inc"

// =============================================================================
//  Number-theoretic transform kernels (AArch64): the contracts of x64 NttAvx2.asm. On NEON,
//  4 lanes of 32 bits: the radix-2 and radix-3 levels, the pointwise product, the scaling;
//  scalar: the load and the CRT (the reference: FullInt.Cpp/src/ntt_portable.cpp).
//
//  The radix-3 level of a length 3·2^a: R3PfaDif / R3PfaDit (the prime-factor map, below).
//
//  Three primes p < 2^30 (4p < 2^32); the values lazy in [0, 2p), the inverse transform's
//  (Dit*) in [0, 4p) - its butterflies reduce u on the way in, the consumers (Scale: a < 4p,
//  R3PfaDit, Ntt.cpp's truncated transform) take them so. The radix-2 levels' twiddles
//  in Shoup's form (Ntt.cpp's AArch64 tables: w itself, wq = floor(w·2^32 / p); MULS, five
//  instructions): q = hi(a·wq), r = a·w - q·p (mod 2^32) in [0, 2p) for any a < 2^32. The
//  pointwise product (two transforms, no precomputed factor) and the scaling in Montgomery's
//  form, wq = w·p^-1 mod 2^32 (MULW, nine):
//    m = a·wq mod 2^32;  r = hi(a·w) - hi(m·p) in (-p, p);  r + p in [0, 2p)
//  hi(a·w) of four lanes: umull / umull2 (two 64-bit products each), uzp2 takes the high halves.
//  [0, 4p) -> [0, 2p): min(v, v - 2p) (unsigned: v - 2p wraps when v < 2p).
//
//  The levels h >= 8 one at a time over the whole array (L a multiple of 16), one vector of j a
//  step. Dif3 / Dit3: the levels 4, 2, 1 (1, 2, 4) inside the registers on 16 values a step
//  (LAST3), the values shuffled between the levels by zip / uzp; the order the forward
//  transform leaves is undone by the inverse (the pointwise product does not care).
//
//    void Fullint64NttDif1WIN_neon(uint32* x, int64 L, int64 h, const uint32* W, const uint32* Wq, uint32 p)
//    void Fullint64NttDif2WIN_neon(... same ...)       levels h, h/2
//    void Fullint64NttDif3WIN_neon(uint32* x, int64 L, const uint32* W, const uint32* Wq, uint32 p)
//    void Fullint64NttDit1WIN_neon / Dit2 (levels h/2, h) / Dit3: the same, the inverse tables
//    void Fullint64NttPointWIN_neon(uint32* x, const uint32* y, int64 n, uint32 p, uint32 pinv)
//    void Fullint64NttScaleWIN_neon(uint32* x, int64 n, uint32 p, uint32 c, uint32 cq)
//
//  v31 = p, v30 = 2p; v0-v7, v16-v29 scratch (v8-v15 untouched: callee-saved).
// =============================================================================

// r = a·w·2^-32 mod p in [0, 2p); a < 4p. r distinct from t0-t2; a / w / wq may be reused after.
.macro MULW r, a, w, wq, t0, t1, t2
    umull \t0\().2d, \a\().2s, \w\().2s
    umull2 \t1\().2d, \a\().4s, \w\().4s
    uzp2 \t2\().4s, \t0\().4s, \t1\().4s        // hi(a·w)
    mul \t0\().4s, \a\().4s, \wq\().4s          // m
    umull \t1\().2d, \t0\().2s, v31.2s
    umull2 \t0\().2d, \t0\().4s, v31.4s
    uzp2 \t1\().4s, \t1\().4s, \t0\().4s        // hi(m·p)
    sub \r\().4s, \t2\().4s, \t1\().4s
    add \r\().4s, \r\().4s, v31.4s
.endm

// r = a·w mod p in [0, 2p), the twiddle in Shoup's form; r distinct from a, t0, t1
.macro MULS r, a, w, wq, t0, t1
    umull \t0\().2d, \a\().2s, \wq\().2s
    umull2 \t1\().2d, \a\().4s, \wq\().4s
    uzp2 \t0\().4s, \t0\().4s, \t1\().4s        // q = hi(a·wq)
    mul \r\().4s, \a\().4s, \w\().4s
    mls \r\().4s, \t0\().4s, v31.4s             // a·w - q·p
.endm

// v = min(v, v - 2p)
.macro RED v, t
    sub \t\().4s, \v\().4s, v30.4s
    umin \v\().4s, \v\().4s, \t\().4s
.endm

// DIF: (u, v) -> (u + v, (u - v)·w); results in u (sum) and v (product); d, t, m0, m1 scratch
// (s unused). Inputs and outputs in [0, 2p).
.macro DIF_BFLY u, v, w, wq, s=v4, d=v5, t=v6, m0=v16, m1=v17
    sub \d\().4s, \u\().4s, \v\().4s
    add \u\().4s, \u\().4s, \v\().4s
    add \d\().4s, \d\().4s, v30.4s              // u - v + 2p in (0, 4p)
    RED \u, \t
    MULS \v, \d, \w, \wq, \m0, \m1
.endm

// DIT: (u, v) -> (u + v·w, u - v·w); inputs in [0, 4p), outputs in [0, 4p): u reduced first,
// v·w in [0, 2p), so u + v·w and u - v·w + 2p stay below 4p - one reduction a butterfly (two,
// both on the outputs, made the pass 1.4 times as long: Neoverse-N1 1.02 -> 0.73 ns a value
// for two levels)
.macro DIT_BFLY u, v, w, wq, s=v4, d=v5, t=v6, m0=v16, m1=v17
    MULS \s, \v, \w, \wq, \m0, \m1              // v·w in [0, 2p)
    RED \u, \t
    sub \v\().4s, \u\().4s, \s\().4s
    add \u\().4s, \u\().4s, \s\().4s
    add \v\().4s, \v\().4s, v30.4s
.endm

// the twiddle 1 (the level h = 1: W[1] = w_2^0, Shoup's form keeps it 1): (u, v) -> (u + v,
// u - v), no product. DIF: outputs in [0, 2p); the inverse's first level (BFLY1_DIT): inputs
// in [0, 2p) (the pointwise products), outputs in [0, 4p), no reduction.
.macro BFLY1 u, v, s=v4, t=v6
    sub \s\().4s, \u\().4s, \v\().4s
    add \u\().4s, \u\().4s, \v\().4s
    add \v\().4s, \s\().4s, v30.4s
    RED \u, \t
    RED \v, \t
.endm
.macro BFLY1_DIT u, v, s=v4
    sub \s\().4s, \u\().4s, \v\().4s
    add \u\().4s, \u\().4s, \v\().4s
    add \v\().4s, \s\().4s, v30.4s
.endm

.macro SETUP_P p
    dup v31.4s, \p
    add v30.4s, v31.4s, v31.4s
.endm

// one level h >= 8 over x[0 .. L): x0 x, x1 L, x2 h, x3 W, x4 Wq; dif = 1 / 0. Two vectors of j
// a step: two butterflies on their own registers, side by side.
.macro LEVEL dif
    add x9, x3, x2, lsl #2              // &W[h]
    add x10, x4, x2, lsl #2             // &Wq[h]
    mov x5, x0                          // the block
    add x6, x0, x1, lsl #2              // the end
1:  mov x7, x5                          // x[b + j]
    add x8, x5, x2, lsl #2              // x[b + j + h]
    mov x11, x9
    mov x12, x10
    mov x13, x2
2:  ld1 {v0.4s, v1.4s}, [x7]           // u: j .. j + 7
    ld1 {v2.4s, v3.4s}, [x8]            // v
    ld1 {v18.4s, v19.4s}, [x11], #32    // W
    ld1 {v20.4s, v21.4s}, [x12], #32    // Wq
.if \dif
    DIF_BFLY v0, v2, v18, v20
    DIF_BFLY v1, v3, v19, v21, v22, v23, v24, v25, v26
.else
    DIT_BFLY v0, v2, v18, v20
    DIT_BFLY v1, v3, v19, v21, v22, v23, v24, v25, v26
.endif
    st1 {v0.4s, v1.4s}, [x7], #32
    st1 {v2.4s, v3.4s}, [x8], #32
    subs x13, x13, #8
    b.ne 2b
    add x5, x5, x2, lsl #3              // the next block: 2h values on
    cmp x5, x6
    b.lo 1b
.endm

// the levels 4, 2, 1 inside the registers, two blocks of 8 a step (x0 x, x1 L, x2 W, x3 Wq):
//   A, B = a0..a3, a4..a7       level 4: (A, B) with W[4..7]
//   U = a0 a1 a4 a5, V = a2 a3 a6 a7 (zip of 64-bit halves)    level 2: W[2], W[3] twice
//   P = a0 a4 a2 a6, Q = a1 a5 a3 a7 (uzp of 32-bit lanes)     level 1: W[1] = 1, no product
// stored as P, Q: the inverse (dif = 0) loads them so, runs the levels 1, 2, 4 and undoes the
// shuffles on the way (zip of lanes, zip of halves), storing in natural order.
.macro TWIDDLES_LAST3
    ldr q20, [x2, #16]                  // W[4..7]
    ldr q21, [x3, #16]
    ldr d22, [x2, #8]                   // W[2], W[3], twice
    mov v22.d[1], v22.d[0]
    ldr d23, [x3, #8]
    mov v23.d[1], v23.d[0]
.endm

.macro LAST3 dif
    TWIDDLES_LAST3
3:  ld1 {v0.4s, v1.4s, v2.4s, v3.4s}, [x0]
.if \dif
    DIF_BFLY v0, v1, v20, v21           // level 4
    DIF_BFLY v2, v3, v20, v21
    zip1 v24.2d, v0.2d, v1.2d           // U, V (into v24-v27: no moves back)
    zip2 v25.2d, v0.2d, v1.2d
    zip1 v26.2d, v2.2d, v3.2d
    zip2 v27.2d, v2.2d, v3.2d
    DIF_BFLY v24, v25, v22, v23         // level 2
    DIF_BFLY v26, v27, v22, v23
    uzp1 v0.4s, v24.4s, v25.4s          // P, Q
    uzp2 v1.4s, v24.4s, v25.4s
    uzp1 v2.4s, v26.4s, v27.4s
    uzp2 v3.4s, v26.4s, v27.4s
    BFLY1 v0, v1                        // level 1 (w = 1)
    BFLY1 v2, v3
.else
    BFLY1_DIT v0, v1                    // level 1 on P, Q (w = 1)
    BFLY1_DIT v2, v3
    zip1 v24.4s, v0.4s, v1.4s           // U, V
    zip2 v25.4s, v0.4s, v1.4s
    zip1 v26.4s, v2.4s, v3.4s
    zip2 v27.4s, v2.4s, v3.4s
    DIT_BFLY v24, v25, v22, v23         // level 2
    DIT_BFLY v26, v27, v22, v23
    zip1 v0.2d, v24.2d, v25.2d          // A, B
    zip2 v1.2d, v24.2d, v25.2d
    zip1 v2.2d, v26.2d, v27.2d
    zip2 v3.2d, v26.2d, v27.2d
    DIT_BFLY v0, v1, v20, v21           // level 4
    DIT_BFLY v2, v3, v20, v21
.endif
    st1 {v0.4s, v1.4s, v2.4s, v3.4s}, [x0], #64
    subs x1, x1, #16
    b.ne 3b
.endm

ENTRY Fullint64NttDif1WIN_neon
    SETUP_P w5
    LEVEL 1
    ret
END Fullint64NttDif1WIN_neon

ENTRY Fullint64NttDif2WIN_neon
    SETUP_P w5
    LEVEL 1
    lsr x2, x2, #1
    LEVEL 1
    ret
END Fullint64NttDif2WIN_neon

ENTRY Fullint64NttDif3WIN_neon
    SETUP_P w4
    LAST3 1
    ret
END Fullint64NttDif3WIN_neon

ENTRY Fullint64NttDit1WIN_neon
    SETUP_P w5
    LEVEL 0
    ret
END Fullint64NttDit1WIN_neon

ENTRY Fullint64NttDit2WIN_neon
    SETUP_P w5
    lsr x2, x2, #1
    LEVEL 0
    lsl x2, x2, #1
    LEVEL 0
    ret
END Fullint64NttDit2WIN_neon

ENTRY Fullint64NttDit3WIN_neon
    SETUP_P w4
    LAST3 0
    ret
END Fullint64NttDit3WIN_neon

// x = x·y·2^-32 in [0, 2p): x0 x, x1 y, x2 n, w3 p, w4 pinv
ENTRY Fullint64NttPointWIN_neon
    SETUP_P w3
    dup v7.4s, w4
5:  ld1 {v0.4s}, [x0]
    ld1 {v1.4s}, [x1], #16
    mul v3.4s, v1.4s, v7.4s             // y·p^-1
    MULW v2, v0, v1, v3, v16, v17, v18
    st1 {v2.4s}, [x0], #16
    subs x2, x2, #4
    b.ne 5b
    ret
END Fullint64NttPointWIN_neon

// x = x·c·2^-32 in [0, p): x0 x, x1 n, w2 p, w3 c, w4 cq
ENTRY Fullint64NttScaleWIN_neon
    SETUP_P w2
    dup v1.4s, w3
    dup v3.4s, w4
6:  ld1 {v0.4s}, [x0]
    MULW v2, v0, v1, v3, v16, v17, v18
    sub v4.4s, v2.4s, v31.4s
    umin v2.4s, v2.4s, v4.4s            // [0, 2p) -> [0, p)
    st1 {v2.4s}, [x0], #16
    subs x1, x1, #4
    b.ne 6b
    ret
END Fullint64NttScaleWIN_neon

// -----------------------------------------------------------------------------
// The radix-3 level as the prime-factor map (Good–Thomas): N = 3M with M = 2^a coprime to 3, so
// Z_N = Z_3 x Z_M (n -> (n mod 3, n mod M)) and the cyclic convolution of length N is the 2-D
// one of 3 x M - no twiddles between the levels. The triple x[c], x[M + c], x[2M + c] (the
// same as above) has the rows (kM + c) mod 3, so with ω a primitive cube root of unity
//   Y_s[c] = ω^(s·c) · (DFT3 by ρ = ω^M of the triple)_s,
// the factor ω^(s·c) of period 3 in c: three vectors each (c = 4i .. 4i + 3, i mod 3), kept in
// registers in Shoup's form, no table and no chain from step to step - three MULS a vector of
// columns (one product a value; the twiddled level, w^j and w^2j made as the loop went, had five
// MULW and two products more: 1.55 / 1.88 ns a value on Neoverse-N1, these 0.75 / 0.91).
// The inverse: Y_s·ω^-sc, then the inverse DFT3 (ω^-1: the inverse constants).
// k: 14 vectors of 4 - [0..2] ω^(c mod 3) for the phases 0, 1, 2, [3..5] their q, [6..8]
// ω^(2c mod 3), [9..11] their q, [12] ρ, [13] its q (Shoup: values below p, q = v·2^32 / p).
// x0 x, x1 M (a multiple of 16), x2 k, w3 p. Registers: v16-v18 / v19-v21 the first factor and
// its q, v22-v24 / v25-v27 the second, v28 / v29 ρ and its q; v0-v7 scratch.
.macro R3P_SETUP
    SETUP_P w3
    ld1 {v16.4s, v17.4s, v18.4s, v19.4s}, [x2], #64
    ld1 {v20.4s, v21.4s, v22.4s, v23.4s}, [x2], #64
    ld1 {v24.4s, v25.4s, v26.4s, v27.4s}, [x2], #64
    ld1 {v28.4s, v29.4s}, [x2]
    add x4, x0, x1, lsl #2              // x + M
    add x5, x4, x1, lsl #2              // x + 2M
    lsr x1, x1, #2                      // vectors
    mov x6, #3
    udiv x7, x1, x6                     // groups of three (the phases 0, 1, 2)
    msub x8, x7, x6, x1                 // then 1 or 2 vectors (phases 0, 1)
.endm

// one vector of columns, the phase's factors t1 / t1q, t2 / t2q:
// y0 = x0 + x1 + x2, y1 = (x0 - x2 + u)·t1, y2 = (x0 - x1 - u)·t2, u = ρ·(x1 - x2)
.macro R3P_DIF t1, t1q, t2, t2q
    ldr q0, [x0]
    ldr q1, [x4]
    ldr q2, [x5]
    sub v3.4s, v1.4s, v2.4s
    add v3.4s, v3.4s, v30.4s
    MULS v4, v3, v28, v29, v5, v6           // u, [0, 2p)
    add v5.4s, v0.4s, v1.4s                 // y0
    RED v5, v6
    add v5.4s, v5.4s, v2.4s
    RED v5, v6
    str q5, [x0], #16
    sub v3.4s, v0.4s, v1.4s                 // x0 - x1 - u
    add v3.4s, v3.4s, v30.4s
    RED v3, v6
    sub v3.4s, v3.4s, v4.4s
    add v3.4s, v3.4s, v30.4s                // (0, 4p)
    sub v2.4s, v0.4s, v2.4s                 // x0 - x2 + u
    add v2.4s, v2.4s, v30.4s
    RED v2, v6
    add v2.4s, v2.4s, v4.4s                 // [0, 4p)
    MULS v5, v2, \t1, \t1q, v6, v7
    MULS v1, v3, \t2, \t2q, v6, v7
    str q5, [x4], #16
    str q1, [x5], #16
.endm

ENTRY Fullint64NttR3PfaDifWIN_neon
    R3P_SETUP
    cbz x7, 2f
1:  R3P_DIF v16, v19, v22, v25
    R3P_DIF v17, v20, v23, v26
    R3P_DIF v18, v21, v24, v27
    subs x7, x7, #1
    b.ne 1b
2:  cbz x8, 3f
    R3P_DIF v16, v19, v22, v25
    cmp x8, #1
    b.eq 3f
    R3P_DIF v17, v20, v23, v26
3:  ret
END Fullint64NttR3PfaDifWIN_neon

// y1' = Y1·t1, y2' = Y2·t2 (the inverse factors), u = ρ·(y1' - y2');
// x0 = y0 + y1' + y2', x1 = y0 - y2' + u, x2 = y0 - y1' - u
.macro R3P_DIT t1, t1q, t2, t2q
    ldr q0, [x0]
    ldr q1, [x4]
    ldr q2, [x5]
    RED v0, v4                              // y0 from the inverse transforms: [0, 4p)
    MULS v3, v1, \t1, \t1q, v4, v5          // y1'
    MULS v6, v2, \t2, \t2q, v4, v5          // y2'
    sub v4.4s, v3.4s, v6.4s
    add v4.4s, v4.4s, v30.4s
    MULS v7, v4, v28, v29, v1, v2           // u
    add v5.4s, v0.4s, v3.4s                 // x0
    RED v5, v1
    add v5.4s, v5.4s, v6.4s
    RED v5, v1
    sub v4.4s, v0.4s, v6.4s                 // x1
    add v4.4s, v4.4s, v30.4s
    RED v4, v1
    add v4.4s, v4.4s, v7.4s
    RED v4, v1
    sub v6.4s, v0.4s, v3.4s                 // x2
    add v6.4s, v6.4s, v30.4s
    RED v6, v1
    sub v6.4s, v6.4s, v7.4s
    add v6.4s, v6.4s, v30.4s
    RED v6, v1
    str q5, [x0], #16
    str q4, [x4], #16
    str q6, [x5], #16
.endm

ENTRY Fullint64NttR3PfaDitWIN_neon
    R3P_SETUP
    cbz x7, 2f
1:  R3P_DIT v16, v19, v22, v25
    R3P_DIT v17, v20, v23, v26
    R3P_DIT v18, v21, v24, v27
    subs x7, x7, #1
    b.ne 1b
2:  cbz x8, 3f
    R3P_DIT v16, v19, v22, v25
    cmp x8, #1
    b.eq 3f
    R3P_DIT v17, v20, v23, v26
3:  ret
END Fullint64NttR3PfaDitWIN_neon

// -----------------------------------------------------------------------------
// void Fullint64NttLoadWIN_neon(const uint64* a, int64 la, uint32* x, int64 L, uint32 p)
// big-endian words -> little-endian 32-bit digits in [0, 2p) (a digit < 2^32 < 5p: minus 2p
// twice at most), then zeros up to L. x0 a, x1 la, x2 x, x3 L, w4 p.
ENTRY Fullint64NttLoadWIN_neon
    lsl w5, w4, #1                      // 2p
    add x6, x0, x1, lsl #3              // past a's lowest word
    mov x7, x1
    cbz x7, 2f
1:  ldr x8, [x6, #-8]!
    lsr x9, x8, #32
    mov w8, w8
    subs w10, w8, w5
    csel w8, w10, w8, hs
    subs w10, w8, w5
    csel w8, w10, w8, hs
    subs w10, w9, w5
    csel w9, w10, w9, hs
    subs w10, w9, w5
    csel w9, w10, w9, hs
    stp w8, w9, [x2], #8
    subs x7, x7, #1
    b.ne 1b
2:  sub x3, x3, x1, lsl #1              // the zeros
    cbz x3, 4f
3:  str wzr, [x2], #4
    subs x3, x3, #1
    b.ne 3b
4:  ret
END Fullint64NttLoadWIN_neon

// -----------------------------------------------------------------------------
// uint64 Fullint64NttCrtWIN_neon(const uint32* x0, const uint32* x1, const uint32* x2, int64 nd,
//                                uint64* r, int64 len, const uint64* k)
// Garner over the three residues (each in [0, p)) of nd = 2·len digits: v1 = x0,
// v2 = (x1 - v1)·p1^-1 mod p2, v3 = (x2 - v1 - v2·p1)·(p1p2)^-1 mod p3; the products by the
// constants by Shoup's method (k: p1, p2, p3, inv12, inv12s, p1m3, p1m3s, inv123, inv123s, p1p2;
// s = floor(c·2^32 / p): q = hi32(a·s), a·c - q·p in [0, 2p)), the reductions by subtraction
// (p1 < 2·p2, p1 < 2·p3). Two digits a step: acc += value(2w) + value(2w + 1)·2^32 (each value
// v1 + p1·v2 + p1p2·v3 < 2^90; acc < 2^123), the low word out to r from its low end up, acc >>= 64.
// Returns the carry out of the top word.
// Registers: x9-x17, x19 the constants (p1 p2 p3 inv12 inv12s p1m3 p1m3s inv123 inv123s, p1p2),
// x20 / x21 acc, x22-x26 scratch, x27 / x28 a value; x19-x28 saved.
.macro CRT_VALUE lo, hi
    ldr w22, [x0], #4                   // v1
    ldr w23, [x1], #4
    ldr w24, [x2], #4
    subs x25, x22, x10
    csel x25, x25, x22, hs              // v1 mod p2
    add x23, x23, x10
    sub x23, x23, x25                   // d = x1 - v1 + p2 in (0, 2·p2)
    subs x25, x23, x10
    csel x23, x25, x23, hs
    mul x25, x23, x13                   // v2 = d·inv12 mod p2
    lsr x25, x25, #32
    mul x23, x23, x12
    msub x23, x25, x10, x23
    subs x25, x23, x10
    csel x23, x25, x23, hs
    mul x25, x23, x15                   // v2·p1 mod p3
    lsr x25, x25, #32
    mul x26, x23, x14
    msub x26, x25, x11, x26
    subs x25, x26, x11
    csel x26, x25, x26, hs
    subs x25, x22, x11
    csel x25, x25, x22, hs              // v1 mod p3
    add x24, x24, x11, lsl #1
    sub x24, x24, x25
    sub x24, x24, x26                   // t = x2 - v1 - v2·p1 + 2·p3 in (0, 3·p3)
    subs x25, x24, x11
    csel x24, x25, x24, hs
    subs x25, x24, x11
    csel x24, x25, x24, hs
    mul x25, x24, x17                   // v3 = t·inv123 mod p3
    lsr x25, x25, #32
    mul x24, x24, x16
    msub x24, x25, x11, x24
    subs x25, x24, x11
    csel x24, x25, x24, hs
    mul \lo, x9, x23                    // p1·v2 (< 2^60) + v1
    add \lo, \lo, x22
    mul x25, x19, x24                   // + p1p2·v3 (< 2^90)
    umulh \hi, x19, x24
    adds \lo, \lo, x25
    adc \hi, \hi, xzr
.endm

ENTRY Fullint64NttCrtWIN_neon
    stp x19, x20, [sp, #-80]!
    stp x21, x22, [sp, #16]
    stp x23, x24, [sp, #32]
    stp x25, x26, [sp, #48]
    stp x27, x28, [sp, #64]
    ldp x9, x10, [x6]
    ldp x11, x12, [x6, #16]
    ldp x13, x14, [x6, #32]
    ldp x15, x16, [x6, #48]
    ldp x17, x19, [x6, #64]
    mov x20, xzr
    mov x21, xzr
    add x4, x4, x5, lsl #3              // past r's end (its low word)
    cbz x5, 2f
1:  CRT_VALUE x27, x28                  // digit 2w
    adds x20, x20, x27
    adc x21, x21, x28
    CRT_VALUE x27, x28                  // digit 2w + 1, times 2^32
    lsl x26, x27, #32
    extr x28, x28, x27, #32
    adds x20, x20, x26
    adc x21, x21, x28
    str x20, [x4, #-8]!
    mov x20, x21
    mov x21, xzr
    subs x5, x5, #1
    b.ne 1b
2:  mov x0, x20
    ldp x21, x22, [sp, #16]
    ldp x23, x24, [sp, #32]
    ldp x25, x26, [sp, #48]
    ldp x27, x28, [sp, #64]
    ldp x19, x20, [sp], #80
    ret
END Fullint64NttCrtWIN_neon
