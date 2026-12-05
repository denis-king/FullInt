    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  Fused shift-and-add passes for the Toom-Cook evaluation and interpolation (AArch64): one
//  pass where a shift and an add / sub took two (Neoverse-N1: a pass over 66 words ~35 ns,
//  the shift ~39; the Toom-4 interpolation ran ~35 of them).
//
//    uint64 Fullint64AddLshWIN(a, b, r, int64 la, int64 lb, int s)   r = a + (b << s)
//    uint64 Fullint64SubLshWIN(a, b, r, int64 la, int64 lb, int s)   r = a - (b << s)
//      r: max(la, lb) words, aligned at the low end: r may be a (la >= lb) or b (lb >= la);
//      SubLsh: lb <= la; s = 1..63. Returns what does not fit r: the carry word (AddLsh), the
//      amount still to subtract (SubLsh: 0 when a >= b << s).
//    void   Fullint64AddRshWIN(a, b, r, int64 n, int s)              r = (a + b) >> s
//    uint64 Fullint64SubRshWIN(a, b, r, int64 n, int s)              r = (a - b) >> s
//      n >= 1 words each, r may be a or b; s = 1..63. AddRsh keeps the carry (it is shifted in
//      at the top); SubRsh returns the borrow (0 when a >= b).
//  Limbs big-endian (index 0 = the most significant word): every pass from the low end up, the
//  carry chain in the flags (the loop's counters by sub / cbnz, the shifts by register: none
//  touches them).
// =============================================================================

// one word of a + (b << s) / a - (b << s): x9 the b word, x7 the b word below (out: x9), x12 a
// word to x12; x5 = s, x6 = 64 - s
.macro LSH_WORD op, bw, prev, aw, t, u
    lsl \t, \bw, x5
    lsr \u, \prev, x6
    orr \t, \t, \u
    \op \aw, \aw, \t
.endm

.macro LSH_BODY op, flags, rest, out, blong
    sxtw x5, w5
    mov x6, #64
    sub x6, x6, x5
    add x0, x0, x3, lsl #3              // past the lowest words
    add x1, x1, x4, lsl #3
.if \blong
    cmp x3, x4                          // r: max(la, lb) words
    csel x7, x3, x4, hi
    add x2, x2, x7, lsl #3
    b.hs 1f
    sub x16, x4, x3                     // b longer: its words above a's (x16), the common part
    mov x4, x3
    b 7f
1:  mov x16, xzr
7:
.else
    add x2, x2, x3, lsl #3
.endif
    sub x3, x3, x4                      // a's words above b's
    mov x7, xzr                         // the b word below
    \flags                              // the carry in: none
    tbz x4, #0, 2f
    ldr x9, [x1, #-8]!                  // an odd word alone
    ldr x12, [x0, #-8]!
    LSH_WORD \op, x9, x7, x12, x10, x11
    str x12, [x2, #-8]!
    mov x7, x9
2:  lsr x4, x4, #1
    cbz x4, 4f
3:  ldp x8, x9, [x1, #-16]!             // two words: x9 the lower
    ldp x13, x12, [x0, #-16]!
    LSH_WORD \op, x9, x7, x12, x10, x11
    LSH_WORD \op, x8, x9, x13, x10, x11
    stp x13, x12, [x2, #-16]!
    mov x7, x8
    sub x4, x4, #1
    cbnz x4, 3b
4:
.if \blong
    cbz x16, 8f
9:  ldr x9, [x1, #-8]!                  // b's words above a's: (b << s) + the carry
    lsl x10, x9, x5
    lsr x11, x7, x6
    orr x10, x10, x11
    adcs x12, xzr, x10
    str x12, [x2, #-8]!
    mov x7, x9
    sub x16, x16, #1
    cbnz x16, 9b
8:
.endif
    lsr x7, x7, x6                      // b's bits shifted out at the top
    cbz x3, 6f
    ldr x12, [x0, #-8]!                 // a's words above: those bits, then the carry
    \rest x12, x12, x7
    str x12, [x2, #-8]!
    mov x7, xzr
    sub x3, x3, #1
    cbz x3, 6f
5:  ldr x12, [x0, #-8]!
    \rest x12, x12, xzr
    str x12, [x2, #-8]!
    sub x3, x3, #1
    cbnz x3, 5b
6:  \out
    ret
.endm

.macro CARRY_CLEAR
    cmn xzr, xzr                        // C = 0
.endm
.macro CARRY_SET
    cmp xzr, xzr                        // C = 1: no borrow
.endm
.macro OUT_ADD
    adc x0, x7, xzr                     // the bits left (0 when a's words above took them) + the carry
.endm
.macro OUT_SUB
    cset x0, cc                         // the borrow
    add x0, x0, x7                      // + the bits left
.endm

ENTRY Fullint64AddLshWIN
    LSH_BODY adcs, CARRY_CLEAR, adcs, OUT_ADD, 1
END Fullint64AddLshWIN

ENTRY Fullint64SubLshWIN
    LSH_BODY sbcs, CARRY_SET, sbcs, OUT_SUB, 0
END Fullint64SubLshWIN

// (a ± b) >> s: x7 the sum below (its word goes out when the next one is known); x9 the write
// pointer; x5 = s, x6 = 64 - s
.macro RSH_OUT lo, hi, t
    lsr \t, \lo, x5
    lsl x10, \hi, x6
    orr \t, \t, x10
    str \t, [x9, #-8]!
.endm

.macro RSH_BODY first, op, last
    sxtw x4, w4
    mov x5, x4
    mov x6, #64
    sub x6, x6, x5
    add x0, x0, x3, lsl #3
    add x1, x1, x3, lsl #3
    add x2, x2, x3, lsl #3
    mov x9, x2
    ldr x7, [x0, #-8]!                  // the lowest word: no output yet
    ldr x8, [x1, #-8]!
    \first x7, x7, x8
    sub x3, x3, #1
    tbz x3, #0, 2f
    ldr x12, [x0, #-8]!                 // an odd word alone
    ldr x8, [x1, #-8]!
    \op x12, x12, x8
    RSH_OUT x7, x12, x11
    mov x7, x12
2:  lsr x3, x3, #1
    cbz x3, 4f
3:  ldp x13, x12, [x0, #-16]!           // two words: x12 the lower
    ldp x15, x14, [x1, #-16]!
    \op x12, x12, x14
    \op x13, x13, x15
    RSH_OUT x7, x12, x11
    RSH_OUT x12, x13, x11
    mov x7, x13
    sub x3, x3, #1
    cbnz x3, 3b
4:  \last
    ret
.endm

.macro RSH_LAST_ADD
    cset x8, cs                         // the carry: shifted in at the top
    RSH_OUT x7, x8, x11
.endm
.macro RSH_LAST_SUB
    cset x0, cc                         // the borrow (0 when a >= b)
    lsr x11, x7, x5
    str x11, [x9, #-8]!
.endm

ENTRY Fullint64AddRshWIN
    RSH_BODY adds, adcs, RSH_LAST_ADD
END Fullint64AddRshWIN

ENTRY Fullint64SubRshWIN
    RSH_BODY subs, sbcs, RSH_LAST_SUB
END Fullint64SubRshWIN

// uint64 Fullint64MulSmallWIN(x, r, int64 n, uint64 c): r = x·c (n words, r may be x), c < 2^32;
// returns the carry word. Without umulh (4 cycles of Neoverse-N1's multiplier, mul 3: a word
// product 7 cycles): x = xh·2^32 + xl, two 32x32 products p0 = xl·c, p1 = xh·c; the word is
// p0 + (p1 << 32) + (the previous p1 >> 32) + the carry - p0 plus the previous p1's high half
// cannot overflow ((2^32 - 1)^2 + 2^32 - 1 < 2^64), so one carry chain (adcs) runs through. x7
// the previous p1.

ENTRY Fullint64MulSmallWIN
    add x0, x0, x2, lsl #3
    add x1, x1, x2, lsl #3
    mov x7, xzr
    cmn xzr, xzr                        // C = 0
    tbz x2, #0, 2f
    ldr x9, [x0, #-8]!                  // an odd word alone
    lsr x10, x9, #32
    umull x11, w9, w3
    umull x12, w10, w3
    add x11, x11, x7, lsr #32
    lsl x13, x12, #32
    adcs x11, x11, x13
    mov x7, x12
    str x11, [x1, #-8]!
2:  lsr x2, x2, #1
    cbz x2, 4f
3:  ldp x8, x9, [x0, #-16]!             // two words: x9 the lower
    lsr x10, x9, #32
    umull x11, w9, w3
    umull x12, w10, w3
    add x11, x11, x7, lsr #32
    lsl x13, x12, #32
    adcs x11, x11, x13
    lsr x10, x8, #32
    umull x14, w8, w3
    umull x15, w10, w3
    add x14, x14, x12, lsr #32
    lsl x13, x15, #32
    adcs x14, x14, x13
    mov x7, x15
    stp x14, x11, [x1, #-16]!
    sub x2, x2, #1
    cbnz x2, 3b
4:  lsr x0, x7, #32
    adc x0, x0, xzr                     // the carry word
    ret
END Fullint64MulSmallWIN
