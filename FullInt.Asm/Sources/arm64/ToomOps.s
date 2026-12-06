    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  Exact division by a small constant for the Toom-Cook interpolation (AArch64), the contract
//  of x64 ToomOps.asm:
//    uint64 Fullint64DivExactWIN(a, q, int len, uint64 d)
//      q = a / d for an a known to be a multiple of d; d = d'·2^t with d' odd, below 2^32;
//      q may be a. Hensel division from the low end on x = a >> t (each word with the low
//      bits of the next one up): inv = d'^-1 mod 2^64, per word
//        q_i = (x_i - c)·inv,  c' = hi(q_i·d') + (x_i < c)
//      Returns the last c: 0 when a was a multiple.
//  inv: (3d') xor 2 is right in 5 bits, each x·(2 - d'·x) doubles them (four steps: 80 bits).
//
//  Registers: x0 a, x1 q, x2 the word index (from the low end), x3 d', x4 t, x5 = -t,
//  x6 the mask (0 when t = 0), x7 inv, x8 c, x9-x11 words.
//
//  d' = 2^s ± 1 (3, 5, 7, 9, 15: the Toom-3 / 4 divisors) without the multiplications in the
//  chain: the chain above runs c -> mul -> umulh -> c (~11 cycles a word on Neoverse-N1). Here
//  y_i = x_i·inv off the chain, q_i = y_i - c·inv with c·inv from a table of d' words on the
//  stack, and hi(q_i·d') by shift and add: q·(2^s + 1) = q + (q << s), its high word
//  (q >> (64 - s)) + the carry; q·(2^s - 1) = (q << s) - q, (q >> (64 - s)) - the borrow.
//  The chain: a load, a subtraction, three single-cycle steps.
// =============================================================================

// one word of the fast path: x9 = x_i (in), q_i to [x1, x2·8]; x12 the table, x13-x15 scratch.
// plus = 1: d' = 2^s + 1, plus = 0: d' = 2^s - 1
.macro DIVEX_FAST_WORD plus, s
    mul x13, x9, x7                     // y_i = x_i·inv (off the chain)
    cmp x9, x8
    cset x14, lo                        // the borrow of x_i - c
    ldr x15, [x12, x8, lsl #3]          // c·inv
    sub x9, x13, x15                    // q_i = (x_i - c)·inv
    str x9, [x1, x2, lsl #3]
    add x14, x14, x9, lsr #(64 - \s)
.if \plus
    adds xzr, x9, x9, lsl #\s           // q + (q << s): the carry
    adc x8, x14, xzr
.else
    lsl x15, x9, #\s
    subs xzr, x15, x9                   // (q << s) - q: the borrow
    sbc x8, x14, xzr
.endif
.endm

// the fast loop for d' = 2^s ± 1: the words below the top one, then the top one; returns c
.macro DIVEX_FAST plus, s
    subs x2, x2, #1                     // the low word
    b.lt 79f
    b.eq 78f
77: add x10, x0, x2, lsl #3
    ldp x11, x9, [x10, #-8]             // the next word up, the word
    lsr x9, x9, x4
    lsl x11, x11, x5
    and x11, x11, x6
    orr x9, x9, x11                     // x_i
    DIVEX_FAST_WORD \plus, \s
    subs x2, x2, #1
    b.ne 77b
78: ldr x9, [x0]                        // the top word: nothing above it
    lsr x9, x9, x4
    DIVEX_FAST_WORD \plus, \s
79: mov x0, x8
    add sp, sp, #128
    ret
.endm

ENTRY Fullint64DivExactWIN
    sxtw x2, w2
    rbit x4, x3
    clz x4, x4                          // t (d != 0)
    lsr x3, x3, x4                      // d'
    neg x5, x4
    cmp x4, #0
    csetm x6, ne
    add x7, x3, x3, lsl #1
    eor x7, x7, #2                      // 5 bits of the inverse
    .rept 4
    mul x9, x3, x7
    neg x9, x9
    add x9, x9, #2                      // 2 - d'·x
    mul x7, x7, x9
    .endr
    mov x8, xzr                         // c
    cmp x3, #15                         // d' <= 15 and of the form 2^s ± 1: the fast path
    b.hi 4f
    cmp x3, #3
    b.eq 10f
    cmp x3, #5
    b.eq 11f
    cmp x3, #7
    b.eq 12f
    cmp x3, #9
    b.eq 13f
    cmp x3, #15
    b.eq 14f
4:
    subs x2, x2, #1                     // the low word
    b.lt 3f
    b.eq 2f
1:  add x10, x0, x2, lsl #3
    ldp x11, x9, [x10, #-8]             // the next word up, the word
    lsr x9, x9, x4
    lsl x11, x11, x5
    and x11, x11, x6
    orr x9, x9, x11                     // x_i
    subs x9, x9, x8                     // x_i - c
    cset x10, lo                        // the borrow
    mul x9, x9, x7                      // q_i
    str x9, [x1, x2, lsl #3]
    umulh x8, x9, x3
    add x8, x8, x10
    subs x2, x2, #1
    b.ne 1b
2:  ldr x9, [x0]                        // the top word: nothing above it
    lsr x9, x9, x4
    subs x9, x9, x8
    cset x10, lo
    mul x9, x9, x7
    str x9, [x1]
    umulh x8, x9, x3
    add x8, x8, x10
3:  mov x0, x8
    ret

    // the fast path: the table c·inv, c = 0 .. d' - 1 (16 words on the stack)
5:  sub sp, sp, #128
    mov x12, sp
    mov x13, xzr
    mov x14, xzr
6:  str x13, [x12, x14, lsl #3]
    add x13, x13, x7
    add x14, x14, #1
    cmp x14, x3
    b.lo 6b
    br x15                              // back to the chosen loop (x30 stays the return address)
10: adr x15, 20f
    b 5b
20: DIVEX_FAST 1, 1                     // 3 = 2 + 1
11: adr x15, 21f
    b 5b
21: DIVEX_FAST 1, 2                     // 5 = 4 + 1
12: adr x15, 22f
    b 5b
22: DIVEX_FAST 0, 3                     // 7 = 8 - 1
13: adr x15, 23f
    b 5b
23: DIVEX_FAST 1, 3                     // 9 = 8 + 1
14: adr x15, 24f
    b 5b
24: DIVEX_FAST 0, 4                     // 15 = 16 - 1
END Fullint64DivExactWIN

// =============================================================================
//  Two exact divisions in one pass (Toom6.cpp; AArch64):
//    uint64 Fullint64DivExact2WIN(a, q, b, r, int64 len, uint64 da, uint64 db)
//  q = a / da and r = b / db (len words each, both multiples; q may be a, r may be b);
//  da = da'·2^ta, db = db'·2^tb with da', db' odd and below 2^32. The two Hensel chains of
//  Fullint64DivExactWIN interleaved: one chain is latency-bound (x_i - c, mul, the high word,
//  c' - ~11 cycles a word on Neoverse-N1), two of them overlap. The high word of q_i·d' (d' <
//  2^32) of two 32x32 products, no umulh (4 cycles of the multiplier, umull 1):
//    hi = (qh·d' + (ql·d' >> 32)) >> 32  (the sum below 2^64)
//  Returns ca | cb: 0 when both were multiples.
//
//  Registers: x0 a, x1 q, x2 b, x3 r, x4 the word index (from the low end), x5 da', x6 db';
//  a: x7 ta, x8 -ta, x9 its mask (0 when ta = 0), x10 inv, x11 c; b: x12-x16 the same;
//  x17, x19-x22 scratch.
// =============================================================================

// t (the power of two), d' >>= t, -t, mask, inv = d'^-1 mod 2^64, c = 0 (registers by number)
.macro DIVEX2_SETUP d, t, nt, mask, inv, c, s
    rbit x\t, x\d
    clz x\t, x\t
    lsr x\d, x\d, x\t
    neg x\nt, x\t
    cmp x\t, #0
    csetm x\mask, ne
    add x\inv, x\d, x\d, lsl #1
    eor x\inv, x\inv, #2                // 5 bits of the inverse
    .rept 4
    mul x\s, x\d, x\inv
    neg x\s, x\s
    add x\s, x\s, #2                    // 2 - d'·x
    mul x\inv, x\inv, x\s
    .endr
    mov x\c, xzr
.endm

// one word of one chain: x_i (top = 1: the top word, nothing above it) - c, times inv -> q_i
// to [dst + 8·x4]; c' = hi(q_i·d') + the borrow
.macro DIVEX2_WORD top, src, dst, d, t, nt, mask, inv, c, s0, s1, s2
.if \top
    ldr x\s0, [x\src]
    lsr x\s0, x\s0, x\t
.else
    add x\s2, x\src, x4, lsl #3
    ldp x\s1, x\s0, [x\s2, #-8]         // the next word up, the word
    lsr x\s0, x\s0, x\t
    lsl x\s1, x\s1, x\nt
    and x\s1, x\s1, x\mask
    orr x\s0, x\s0, x\s1                // x_i
.endif
    subs x\s0, x\s0, x\c
    cset x\s1, lo                       // the borrow
    mul x\s0, x\s0, x\inv               // q_i
    str x\s0, [x\dst, x4, lsl #3]
    umull x\s2, w\s0, w\d               // ql·d'
    lsr x\c, x\s0, #32
    umull x\c, w\c, w\d                 // qh·d'
    add x\c, x\c, x\s2, lsr #32
    add x\c, x\s1, x\c, lsr #32
.endm

ENTRY Fullint64DivExact2WIN
    SAVE_X19_X24
    DIVEX2_SETUP 5, 7, 8, 9, 10, 11, 17
    DIVEX2_SETUP 6, 12, 13, 14, 15, 16, 17
    subs x4, x4, #1                     // the low word
    b.lt 3f
    b.eq 2f
1:  DIVEX2_WORD 0, 0, 1, 5, 7, 8, 9, 10, 11, 17, 19, 20
    DIVEX2_WORD 0, 2, 3, 6, 12, 13, 14, 15, 16, 21, 22, 23
    subs x4, x4, #1
    b.ne 1b
2:  DIVEX2_WORD 1, 0, 1, 5, 7, 8, 9, 10, 11, 17, 19, 20
    DIVEX2_WORD 1, 2, 3, 6, 12, 13, 14, 15, 16, 21, 22, 23
3:  orr x0, x11, x16
    RESTORE_X19_X24
    ret
END Fullint64DivExact2WIN
