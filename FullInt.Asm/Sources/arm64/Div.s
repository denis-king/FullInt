    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  Division (AArch64), the contracts of x64 Div.asm, Div2Long.asm and DivRecip.asm. AArch64 has
//  no 128 / 64 division (udiv is 64 / 64), so every kernel here divides by a precomputed
//  reciprocal of the normalized divisor (Moller, Granlund: "Improved division by invariant
//  integers", IEEE Trans. Computers 2011): the reciprocal once a division (DIVLU, arith.inc:
//  32-bit digits by udiv), then a multiplication or two per quotient word. The baseline entries
//  (Div2longWin, DivWin) and the _recip ones the engine picks with Cpu::Recip run the same
//  arithmetic; they differ by their contracts (the window in R / a work buffer).
//
//  Limbs big-endian (index 0 = most significant word).
// =============================================================================

// =============================================================================
//  void Fullint64Div2longWin(A, d, Q, u64* r, int lenA)        (and Fullint64Div2longWIN_recip)
//  d != 0, lenA >= 1; Q = A / d (lenA words), *r = A mod d; Q may be A. Returns 0 in x0.
//  d normalized (shifted left by sh until its top bit is set), A shifted by the same sh on the
//  fly, the remainder shifted back at the end; per word STEP_2BY1.
//
//  Registers: x0 A (moving up), x1 d, x2 Q, x3 r, x4 words left, x5 sh, x6 = -sh, x7 the mask,
//  x8 v, x9 the remainder (u1), x10 u0, x11 the next word, x12 the quotient word, x13-x15 and
//  x9-x12 scratch for the reciprocal.
// =============================================================================
ENTRY Fullint64Div2longWin
fullint_arm64_div2long:
    sxtw x4, w4
    clz x5, x1                          // sh
    lsl x1, x1, x5                      // d normalized
    neg x6, x5
    cmp x5, #0
    csetm x7, ne
    RECIP x8, x1, x9, x10, x11, x12, x13, x14, x15, x16, x17
    ldr x11, [x0], #8                   // A[0]
    lsr x9, x11, x6                     // the bits shifted out of A[0] start the remainder (< d)
    and x9, x9, x7
    subs x4, x4, #1
    b.eq 2f
1:  ldr x13, [x0], #8                   // A[i+1]
    lsl x10, x11, x5                    // A[i] with the top bits of A[i+1]
    lsr x14, x13, x6
    and x14, x14, x7
    orr x10, x10, x14
    mov x11, x13
    STEP_2BY1 x12, x9, x10, x1, x8, x14, x15
    str x12, [x2], #8
    subs x4, x4, #1
    b.ne 1b
2:  lsl x10, x11, x5                    // the last word
    STEP_2BY1 x12, x9, x10, x1, x8, x14, x15
    str x12, [x2]
    lsr x9, x9, x5                      // the remainder, not normalized
    str x9, [x3]
    mov x0, xzr
    ret
END Fullint64Div2longWin

ENTRY Fullint64Div2longWIN_recip
    b fullint_arm64_div2long
END Fullint64Div2longWIN_recip

// =============================================================================
//  The long division (Knuth D) with the 3-by-2 estimate (the paper's Algorithm 5): one quotient
//  word per step on a window W of lenB + 1 words (W < B·β):
//    q^ from the top three words of W and the top two of B, both normalized by sh (SHLD on
//    the fly: B and W stay as they are); q^ is the exact quotient of those words, the true
//    word q^ or (rarely) q^ - 1. (n2, n1) == (d1, d0) - the only case the 3-by-2 cannot take -
//    gives q^ = β - 1.
//    W -= q^·B (one word a pass, the carry in a register; q^ = 0 skips it); negative: q^ - 1,
//    W += B (until the carry comes out of the top).
//  v = floor((β^3 - 1) / (d1·β + d0)) - β: RECIP of d1, then RECIP_3BY2 for d0.
//
//  Registers (all the long divisions): x1 B, x2 Q (moving up), x4 steps left, x5 n = lenB,
//  x6 W (its top word), x7 d1, x8 d0, x9 v, x10 sh, x11 = -sh, x12 the mask, x13-x17 and
//  x19-x28 scratch (saved at the entry; x25-x28 the four-word pass). x0 / x3 the kernel's own (A, R).
// =============================================================================

// d1, d0, v, sh / -sh / mask from B (x1, n = x5 >= 2)
.macro DIV_SETUP
    ldp x13, x14, [x1]
    mov x15, xzr
    cmp x5, #2
    b.eq 1f
    ldr x15, [x1, #16]
1:  clz x10, x13                        // sh
    neg x11, x10
    cmp x10, #0
    csetm x12, ne
    SHLD x7, x13, x14, x10, x11, x12, x19    // d1
    SHLD x8, x14, x15, x10, x11, x12, x19    // d0
    RECIP x9, x7, x13, x14, x15, x19, x20, x21, x22, x23, x24
    RECIP_3BY2 x9, x7, x8, x13, x14, x15
.endm

// one step on the window at x6: the quotient word to [x2], x2 advanced. appr = 1: DivQ's
// approximate quotient (the pass on the top min(lenB, steps left + 2) words of B only; a
// window above B's top words, or a nonzero top word after the pass, jumps to sat).
.macro DIV_STEP appr, sat
    ldp x13, x14, [x6]                  // n2, n1, n0: the top three words of W normalized
    ldr x15, [x6, #16]
    mov x19, xzr
    cmp x5, #2
    b.eq 11f                            // W has three words: nothing below them
    ldr x19, [x6, #24]
11: SHLD x20, x13, x14, x10, x11, x12, x23
    SHLD x21, x14, x15, x10, x11, x12, x23
    SHLD x22, x15, x19, x10, x11, x12, x23
.if \appr
    cmp x20, x7
    b.lo 13f
    b.hi \sat                           // (n2, n1) > (d1, d0): the left-out error only
    cmp x21, x8
    b.eq 12f                            // (n2, n1) == (d1, d0)
    b.hi \sat
    b 13f
.else
    cmp x20, x7
    b.ne 13f
    cmp x21, x8
    b.ne 13f
.endif
12: mov x14, #-1                        // q^ = β - 1
    b 15f
13: mul x13, x9, x20                    // 3-by-2: (n2 n1 n0) / (d1 d0)
    umulh x14, x9, x20
    adds x13, x13, x21
    adc x14, x14, x20                   // (q : q0) = v·n2 + (n2 : n1)
    msub x21, x7, x14, x21              // r1 = n1 - d1·q
    subs x22, x22, x8
    sbc x21, x21, x7                    // (r1 : r0) = (r1 : n0) - (d1 : d0)
    mul x15, x8, x14
    umulh x19, x8, x14                  // d0·q
    subs x22, x22, x15
    sbc x21, x21, x19
    add x14, x14, #1
    cmp x21, x13
    csetm x23, hs                       // r1 >= q0: q - 1, (r1 : r0) + (d1 : d0)
    add x14, x14, x23
    and x15, x23, x8
    and x19, x23, x7
    adds x22, x22, x15
    adc x21, x21, x19
    cmp x21, x7                         // (r1 : r0) >= (d1 : d0) (rare): q + 1
    b.lo 15f
    b.hi 14f
    cmp x22, x8
    b.lo 15f
14: add x14, x14, #1
15: cbz x14, 19f                        // q^ = 0: W stays
.if \appr
    add x15, x4, #2                     // the words of B kept: min(lenB, steps left + 2)
    cmp x15, x5
    csel x15, x15, x5, lo
.else
    mov x15, x5
.endif
    mov x24, x15
    add x19, x1, x15, lsl #3            // past B's kept words
    add x20, x6, x15, lsl #3
    add x20, x20, #8                    // past W's word against B's lowest one
    mov x21, xzr                        // the carry (the amount owed to the next word up)
    tbz x24, #0, 37f                    // W -= q^·B from the low end: an odd word first,
    ldr x13, [x19, #-8]!                // then two, then four a step
    ldr x15, [x20, #-8]!
    mul x16, x13, x14
    umulh x21, x13, x14
    subs x15, x15, x16
    cinc x21, x21, lo                   // + the borrow
    str x15, [x20]
37: tbz x24, #1, 40f
    ldp x15, x13, [x19, #-16]!          // b1, b0 (b0 the lower)
    mul x16, x13, x14
    umulh x22, x13, x14
    mul x17, x15, x14
    umulh x23, x15, x14
    ldp x15, x13, [x20, #-16]!          // w1, w0
    subs x13, x13, x16                  // the low halves first (not on the carry)
    sbcs x15, x15, x17
    cinc x23, x23, lo
    subs x13, x13, x21                  // then the carry and b0's high half: the only chain
    sbcs x15, x15, x22                  // from step to step (h1 + both borrows < β: the
    cinc x21, x23, lo                   // step's q^·b + carry < β^3)
    stp x15, x13, [x20]
40: lsr x24, x24, #2
    cbz x24, 39f
    // four words a step (as the product rows: the slow multiplier's throughput, not the loop,
    // the limit): b3..b0 in x17 x16 x15 x13 (b0 the lowest), their high halves in place;
    // the low halves x22 x23 x25 x26; W's words come in pairs (x27 x28) and leave subtracted
    // in the low halves' registers. Chains as the pair's: the low halves first, then the carry
    // and the high halves (h3 + both borrows < β: q^·b + carry < β^5).
38: ldp x15, x13, [x19, #-16]!          // b1, b0
    ldp x17, x16, [x19, #-16]!          // b3, b2
    mul x22, x13, x14
    mul x23, x15, x14
    mul x25, x16, x14
    mul x26, x17, x14
    umulh x13, x13, x14                 // h0
    umulh x15, x15, x14                 // h1
    umulh x16, x16, x14                 // h2
    umulh x17, x17, x14                 // h3
    ldp x27, x28, [x20, #-16]!          // w1, w0
    subs x22, x28, x22
    sbcs x23, x27, x23
    ldp x27, x28, [x20, #-16]!          // w3, w2
    sbcs x25, x28, x25
    sbcs x26, x27, x26
    cinc x17, x17, lo
    subs x22, x22, x21
    sbcs x23, x23, x13
    sbcs x25, x25, x15
    sbcs x26, x26, x16
    cinc x21, x17, lo
    stp x26, x25, [x20]                 // w3, w2
    stp x23, x22, [x20, #16]            // w1, w0
    sub x24, x24, #1
    cbnz x24, 38b
39: ldr x23, [x6]
    subs x23, x23, x21
    str x23, [x6]
    b.lo 17f                            // a borrow out of the top: W < 0
.if \appr
    cbnz x23, \sat                      // the window reached B (the left-out error)
.endif
    b 19f
17: sub x14, x14, #1                    // W < 0: q^ - 1, W += B
.if \appr
    add x15, x4, #2                     // the same words of B as the pass
    cmp x15, x5
    csel x15, x15, x5, lo
.else
    mov x15, x5
.endif
    add x19, x1, x15, lsl #3
    add x20, x6, x15, lsl #3
    add x20, x20, #8
    cmn xzr, xzr                        // C = 0
18: ldr x22, [x19, #-8]!
    ldr x23, [x20, #-8]!
    adcs x23, x23, x22
    str x23, [x20]
    sub x15, x15, #1
    cbnz x15, 18b
    ldr x23, [x6]
    adcs x23, x23, xzr
    str x23, [x6]
    b.cc 17b                            // no carry out of the top: still negative
19: str x14, [x2], #8
.endm

// =============================================================================
//  uint64 Fullint64DivWin(A, B, Q, R, int lenA, int lenB)
//  B without leading zero words. R: lenB + 2 words - R[0] = R[1] = 0, the remainder right-
//  aligned in R[2 ..]; Q: max(lenA - lenB + 1, 1) words (lenA < lenB: Q[0] = 0, R = A). R is
//  cleared here. Q may be A. Returns 0.
//  lenB = 1: Div2long into R[2]. Otherwise the long division on the window W = R[1 .. lenB + 1]
//  (W = [0, A's top lenB words] first): after a step W[0] = 0, the window moves one word up and
//  the next word of A comes in at its bottom.
//
//  Registers: as the long division; x0 A's next word, x3 R.
// =============================================================================
ENTRY Fullint64DivWin
    sxtw x4, w4
    sxtw x5, w5
    add x6, x5, #2                      // R = 0
    mov x7, x3
20: str xzr, [x7], #8
    subs x6, x6, #1
    b.ne 20b
    cmp x4, x5
    b.hs 22f
    add x7, x3, x5, lsl #3              // lenA < lenB: A right-aligned in R, Q[0] = 0
    add x7, x7, #16                     // (A copied first: Q may be A)
    add x8, x0, x4, lsl #3
21: ldr x9, [x8, #-8]!
    str x9, [x7, #-8]!
    subs x4, x4, #1
    b.ne 21b
    str xzr, [x2]
    mov x0, xzr
    ret
22: cmp x5, #1
    b.ne 23f
    ldr x1, [x1]                        // one word: Div2long, the remainder to R[2]
    add x3, x3, #16
    b fullint_arm64_div2long
23: SAVE_X19_X24
    SAVE_X25_X28
    DIV_SETUP
    add x6, x3, #8                      // W = R[1 .. n + 1] = [0, A[0 .. n-1]]
    add x13, x3, #16
    mov x14, x5
24: ldr x15, [x0], #8
    str x15, [x13], #8
    subs x14, x14, #1
    b.ne 24b
    sub x4, x4, x5
    add x4, x4, #1                      // steps = lenA - lenB + 1
25: DIV_STEP 0, 0
    subs x4, x4, #1
    b.eq 27f
    mov x13, x6                         // the window one word up (W[0] = 0 after a step),
    mov x14, x5                         // the next word of A in at its bottom
26: ldr x15, [x13, #8]
    str x15, [x13], #8
    subs x14, x14, #1
    b.ne 26b
    ldr x15, [x0], #8
    str x15, [x13]
    b 25b
27: RESTORE_X25_X28
    RESTORE_X19_X24
    mov x0, xzr
    ret
END Fullint64DivWin

// =============================================================================
//  void Fullint64DivWIN_recip(A, B, Q, R, int lenA, int lenB, u64* work)
//  lenA >= lenB >= 2, B without leading zero words. Q: lenA - lenB + 1 words; R: lenB + 2 words
//  as DivWin leaves it (R[0] = R[1] = 0, the remainder in R[2 ..]); work: lenA + 1 words.
//  U = [0, A] in work, the window W = U[j .. j + lenB] moving down by a pointer (no copying).
//
//  u64 Fullint64DivQWIN_recip(A, B, Q, R, int lenA, int lenB, u64* work)
//  The quotient alone, approximately (x64 DivRecip.asm has the analysis): Q' ~ floor(A·β / B)
//  within 1, lenA - lenB + 2 words (the quotient and a guard word below it), R unused, work:
//  lenA + 2 words, U = [0, A, 0], lenB >= 3; the pass of a step on the top min(lenB, steps
//  left + 1) words of B only (a divisor above DIVN_STACK words to shift: + 2, DIV_STEP; the
//  bound at DIVN_STEP). Returns 0; or 1 - saturated (the rest of Q' β - 1): the caller
//  divides exactly.
// =============================================================================
//  The kernels below take B and U normalized (B copied shifted on the stack, U shifted as it is
//  copied; B with its top bit set: B itself), so a step works on whole words: the top two words
//  of the window stay in registers (x11, x12), the 3-by-2 estimate gives them as its remainder
//  (r1 : r0), and the pass W -= q^·B covers B's words below its top two only (B[2 ..] against
//  W[3 ..]), its carry taken from (r2 : r1 : r0). Two words of the pass a step fewer (a mul and
//  a umulh each: 7 cycles a word on Neoverse N1) and no shifts in the step. A divisor of more
//  than DIVN_STACK words to shift stays with the step above (W in memory, shifted on the fly).
//  r2: the remainder's word above (r1 : r0): 0, 1 (q^ = β - 1 the estimate) or -1 (W < 0).
.equ DIVN_STACK, 256

// one step, the window at x6: W[0], W[1] in x11, x12, W[2 ..] in memory; the quotient word to
// [x2], x2 advanced; after it x11, x12 hold W[1], W[2] (the next window's top two). appr: as
// DIV_STEP, the pass on the top min(lenB, steps left + 1) words of B ((n2, n1) above (d1, d0) or
// a remainder from β^n up (r2 = 1) jump to sat). Left out: q^·B[k ..] at the step with s steps
// left, k = s + 1 - below 2/β of B at the last window's scale, below 2·steps/β of B all of them
// (the bound the result's ±1 needs: below B).
//
// The pass does not wait for the estimate's corrections: it multiplies by q (the 3-by-2's first
// quotient, two multiplications after the window), q^ = q + 1 (x30 = -1: one more B, added to
// each product's low word - and / adds / cinc on the ALUs, not the multiplier) or q (x30 = 0);
// the rare q + 2 (r >= d after the correction) multiplies by q + 1 with x30 = -1. The quotient
// word in x29. (Neoverse N1: the multiplier stood idle while q^ went through the corrections.)
// lean = 1 (the _recipl entries, the wide cores): the pass waits for q^ and multiplies by it, no
// B added back - three ALU operations a word fewer (and / adds / cinc), where the ALUs, not the
// multiplier, are the limit (Cortex-X1: 2N / N Div 0.76-0.82 of the time at 24-192 words,
// Quotient 0.79-0.88; Neoverse N1 1.05-1.10 at 4-12 words, about even from 16, Quotient from 48:
// it keeps the other).
// x3, x10: scratch (saved around the steps).
.macro DIVN_STEP appr, sat, lean=0
    ldr x22, [x6, #16]                  // n0 = W[2]
    mov x0, xzr                         // r2
.if \appr
    cmp x11, x7
    b.lo 43f
    b.hi \sat                           // (n2, n1) > (d1, d0): the left-out error only
    cmp x12, x8
    b.eq 42f                            // (n2, n1) == (d1, d0)
    b.hi \sat
    b 43f
.else
    cmp x11, x7
    b.ne 43f
    cmp x12, x8
    b.ne 43f
.endif
42: mov x14, #-1                        // q^ = β - 1: (r2 r1 r0) = (n2 n1 n0) - (β - 1)·(d1 d0)
    mov x29, x14
    mov x30, xzr
    adds x12, x8, x22                   //   = (d1 d0) + n0
    adcs x11, x7, xzr
    cset x0, hs
    b 45f
43: mul x13, x9, x11                    // 3-by-2: (n2 n1 n0) / (d1 d0)
    umulh x14, x9, x11
    adds x13, x13, x12
    adc x14, x14, x11                   // (q : q0) = v·n2 + (n2 : n1); the pass multiplies by q
    msub x11, x7, x14, x12              // r1 = n1 - d1·q
    subs x12, x22, x8
    sbc x11, x11, x7                    // (r1 : r0) = (r1 : n0) - (d1 : d0)
    mul x15, x8, x14
    umulh x19, x8, x14                  // d0·q
    subs x12, x12, x15
    sbc x11, x11, x19
    cmp x11, x13
    csetm x23, hs                       // r1 >= q0: q^ = q, (r1 : r0) + (d1 : d0); else q + 1
    mvn x30, x23                        // -1: q^ = q + 1 (the pass adds B once more)
    sub x29, x14, x30                   // q^
    and x15, x23, x8
    and x19, x23, x7
    adds x12, x12, x15
    adc x11, x11, x19
    cmp x11, x7                         // (r1 : r0) >= (d1 : d0) (rare): q^ + 1, (r1 : r0) - (d1 : d0)
    b.lo 45f
    b.hi 44f
    cmp x12, x8
    b.lo 45f
44: subs x12, x12, x8
    sbc x11, x11, x7
    sub x14, x14, x30                   // the pass by q^ (q or q + 1) and B once more
    mov x30, #-1
    add x29, x29, #1
45:
.if \lean
    mov x14, x29                        // lean: the pass by q^ itself, no B added back
.endif
    cbz x29, 56f                        // q^ = 0: the window below stays
.if \appr
    add x15, x4, #1                     // the words of B kept: min(lenB, steps left + 1)
    cmp x15, x5
    csel x15, x15, x5, lo
.else
    mov x15, x5
.endif
    sub x24, x15, #2                    // the pass: B[2 .. k-1] against W[3 .. k]
    add x19, x1, x15, lsl #3            // past B's kept words
    add x20, x6, x15, lsl #3
    add x20, x20, #8                    // past W's word against B's lowest one
    mov x21, xzr                        // the carry (the amount owed to the next word up)
    tbz x24, #0, 46f                    // W -= q^·B from the low end: an odd word first,
    ldr x13, [x19, #-8]!                // then two, then four a step (as DIV_STEP's); each
    ldr x15, [x20, #-8]!                // product q·b + (b & x30) (< β^2 - β: its high word
    mul x16, x13, x14                   // + 1 fits)
.if !\lean
    and x3, x13, x30
.endif
    umulh x21, x13, x14
.if !\lean
    adds x16, x16, x3
    cinc x21, x21, hs
.endif
    subs x15, x15, x16
    cinc x21, x21, lo
    str x15, [x20]
46: tbz x24, #1, 47f
    ldp x15, x13, [x19, #-16]!
    mul x16, x13, x14
    umulh x22, x13, x14
    mul x17, x15, x14
    umulh x23, x15, x14
.if !\lean
    and x3, x13, x30
    and x10, x15, x30
    adds x16, x16, x3
    cinc x22, x22, hs
    adds x17, x17, x10
    cinc x23, x23, hs
.endif
    ldp x15, x13, [x20, #-16]!
    subs x13, x13, x16
    sbcs x15, x15, x17
    cinc x23, x23, lo
    subs x13, x13, x21
    sbcs x15, x15, x22
    cinc x21, x23, lo
    stp x15, x13, [x20]
47: lsr x24, x24, #2
    cbz x24, 49f
48: ldp x15, x13, [x19, #-16]!          // b1, b0
    ldp x17, x16, [x19, #-16]!          // b3, b2
    mul x22, x13, x14
    mul x23, x15, x14
    mul x25, x16, x14
    mul x26, x17, x14
.if \lean
    umulh x13, x13, x14
    umulh x15, x15, x14
    umulh x16, x16, x14
    umulh x17, x17, x14
.else
    and x3, x13, x30
    and x10, x15, x30
    umulh x13, x13, x14
    umulh x15, x15, x14
    adds x22, x22, x3
    cinc x13, x13, hs
    adds x23, x23, x10
    cinc x15, x15, hs
    and x3, x16, x30
    and x10, x17, x30
    umulh x16, x16, x14
    umulh x17, x17, x14
    adds x25, x25, x3
    cinc x16, x16, hs
    adds x26, x26, x10
    cinc x17, x17, hs
.endif
    ldp x27, x28, [x20, #-16]!
    subs x22, x28, x22
    sbcs x23, x27, x23
    ldp x27, x28, [x20, #-16]!
    sbcs x25, x28, x25
    sbcs x26, x27, x26
    cinc x17, x17, lo
    subs x22, x22, x21
    sbcs x23, x23, x13
    sbcs x25, x25, x15
    sbcs x26, x26, x16
    cinc x21, x17, lo
    stp x26, x25, [x20]
    stp x23, x22, [x20, #16]
    sub x24, x24, #1
    cbnz x24, 48b
49: subs x12, x12, x21                  // (r2 r1 r0) -= the carry
    sbcs x11, x11, xzr
    sbc x0, x0, xzr
    tbz x0, #63, 52f
50: sub x29, x29, #1                    // W < 0: q^ - 1, W += B
.if \appr
    add x15, x4, #1                     // the same words of B as the pass
    cmp x15, x5
    csel x15, x15, x5, lo
.else
    mov x15, x5
.endif
    sub x24, x15, #2
    add x19, x1, x15, lsl #3
    add x20, x6, x15, lsl #3
    add x20, x20, #8
    cmn xzr, xzr                        // C = 0
    cbz x24, 51f
53: ldr x22, [x19, #-8]!
    ldr x23, [x20, #-8]!
    adcs x23, x23, x22
    str x23, [x20]
    sub x24, x24, #1
    cbnz x24, 53b
51: adcs x12, x12, x8
    adcs x11, x11, x7
    adc x0, x0, xzr
    tbnz x0, #63, 50b                   // still negative
52:
.if \appr
    cbnz x0, \sat                       // the window reached β^n (the left-out error)
.endif
56: str x29, [x2], #8
.endm

.macro DIV_LONG appr, lean=0
    sxtw x4, w4
    sxtw x5, w5
    SAVE_X19_X24
    SAVE_X25_X28
    ldr x13, [x1]
    clz x10, x13                        // sh
    cbz x10, 59f                        // B normalized: B itself
    cmp x5, #DIVN_STACK
    b.ls 58f
    mov x13, x6                         // U = [0, A (, 0)]
    str xzr, [x13], #8
    mov x14, x4
30: ldr x15, [x0], #8
    str x15, [x13], #8
    subs x14, x14, #1
    b.ne 30b
    sub x4, x4, x5
    add x4, x4, #1                      // steps = lenA - lenB + 1
.if \appr
    str xzr, [x13]
    add x4, x4, #1                      // one more: the guard word
.endif
    DIV_SETUP
31: DIV_STEP \appr, 35f
    add x6, x6, #8                      // the next window: one word down
    subs x4, x4, #1
    b.ne 31b
.if \appr
    mov x0, xzr                         // 0: Q' within 1
34: RESTORE_X25_X28
    RESTORE_X19_X24
    ret
35: mov x13, #-1                        // saturated: the rest of Q' (this word on) β - 1
36: str x13, [x2], #8
    subs x4, x4, #1
    b.ne 36b
    mov x0, #1
    b 34b
.else
    stp xzr, xzr, [x3], #16             // the remainder: the last window's low lenB words
32: ldr x15, [x6], #8                   // (x6 = its W[1]; its top word is 0) -> R[2 ..]
    str x15, [x3], #8
    subs x5, x5, #1
    b.ne 32b
    RESTORE_X25_X28
    RESTORE_X19_X24
    mov x0, xzr
    ret
.endif

58: add x15, x5, #1                     // B shifted by sh onto the stack (n rounded up to even)
    and x15, x15, #-2
    sub sp, sp, x15, lsl #3
    neg x11, x10
    mov x13, x1
    mov x14, sp
    sub x16, x5, #1
    ldr x15, [x13], #8
57: ldr x17, [x13], #8
    lsl x15, x15, x10
    lsr x19, x17, x11
    orr x15, x15, x19
    str x15, [x14], #8
    mov x15, x17
    subs x16, x16, #1
    b.ne 57b
    lsl x15, x15, x10
    str x15, [x14]
    mov x1, sp
59: neg x11, x10                        // U = [0, A (, 0)] shifted by sh (0: copied)
    cmp x10, #0
    csetm x12, ne
    mov x13, x6
    mov x14, x4
    mov x15, xzr                        // the word above A
60: ldr x16, [x0], #8
    SHLD x17, x15, x16, x10, x11, x12, x19
    str x17, [x13], #8
    mov x15, x16
    subs x14, x14, #1
    b.ne 60b
    lsl x17, x15, x10
    str x17, [x13], #8
    sub x4, x4, x5
    add x4, x4, #1                      // steps = lenA - lenB + 1
.if \appr
    str xzr, [x13]
    add x4, x4, #1                      // one more: the guard word
.endif
    ldp x7, x8, [x1]                    // d1, d0
    RECIP x9, x7, x13, x14, x15, x19, x20, x21, x22, x23, x24
    RECIP_3BY2 x9, x7, x8, x13, x14, x15
    stp x3, x10, [sp, #-16]!            // (the steps' scratch; R and sh back after them)
    stp x29, x30, [sp, #-16]!
    // U[0] = 0 (sh = 0 always; sh > 0 when A's top sh bits are 0): the first window [0, U[1 .. n]]
    // is below 2B, its quotient word 0 or 1 - by a comparison and a subtraction (a word a cycle
    // or two), not a step (the 3-by-2 estimate and a pass of the slow multiplier)
    ldr x13, [x6]
    cbnz x13, 74f
    add x19, x6, #8
    mov x20, x1
    mov x21, x5
70: ldr x16, [x19], #8                  // U[1 ..] against B from the top
    ldr x17, [x20], #8
    cmp x16, x17
    b.ne 71f
    subs x21, x21, #1
    b.ne 70b                            // all equal: C set (>=)
71: mov x14, xzr
    b.lo 73f                            // U[1 .. n] < B: 0
    mov x14, #1                         // U[1 .. n] -= B from the low end
    add x19, x6, x5, lsl #3
    add x19, x19, #8
    add x20, x1, x5, lsl #3
    mov x21, x5
    cmp xzr, xzr                        // C set: no borrow
72: ldr x16, [x19, #-8]!
    ldr x17, [x20, #-8]!
    sbcs x16, x16, x17
    str x16, [x19]
    sub x21, x21, #1
    cbnz x21, 72b
73: str x14, [x2], #8
    add x6, x6, #8                      // the next window: one word down
    sub x4, x4, #1
74: ldp x11, x12, [x6]                  // the window's top two words
    cbz x4, 64f                         // (Div with lenA = lenB: that word was the quotient)
61: DIVN_STEP \appr, 66f, \lean
    add x6, x6, #8                      // the next window: one word down
    subs x4, x4, #1
    b.ne 61b
64: ldp x29, x30, [sp], #16
    ldp x3, x10, [sp], #16
.if \appr
    mov x0, xzr                         // 0: Q' within 1
    b 67f
66: ldp x29, x30, [sp], #16
    ldp x3, x10, [sp], #16
    mov x13, #-1                        // saturated: the rest of Q' (this word on) β - 1
65: str x13, [x2], #8
    subs x4, x4, #1
    b.ne 65b
    mov x0, #1
.else
    // the remainder: the last window's low n words (x11, x12, then W[3 ..] = x6 + 16 ..)
    // shifted back by sh -> R[2 ..]; R[0] = R[1] = 0
    neg x13, x10
    cmp x10, #0
    csetm x14, ne
    stp xzr, xzr, [x3], #16
    lsr x15, x11, x10
    str x15, [x3], #8
    mov x17, x11
    mov x21, x12
    add x20, x6, #16
    sub x19, x5, #1
62: lsl x16, x17, x13
    and x16, x16, x14
    lsr x15, x21, x10
    orr x15, x15, x16
    str x15, [x3], #8
    mov x17, x21
    subs x19, x19, #1
    b.eq 63f
    ldr x21, [x20], #8
    b 62b
63: mov x0, xzr
.endif
67: cbz x10, 68f                        // the stack copy of B (sh != 0) away
    add x15, x5, #1
    and x15, x15, #-2
    add sp, sp, x15, lsl #3
68: RESTORE_X25_X28
    RESTORE_X19_X24
    ret
.endm

ENTRY Fullint64DivWIN_recip
    DIV_LONG 0
END Fullint64DivWIN_recip

ENTRY Fullint64DivQWIN_recip
    DIV_LONG 1
END Fullint64DivQWIN_recip

ENTRY Fullint64DivWIN_recipl
    DIV_LONG 0, 1
END Fullint64DivWIN_recipl

ENTRY Fullint64DivQWIN_recipl
    DIV_LONG 1, 1
END Fullint64DivQWIN_recipl
