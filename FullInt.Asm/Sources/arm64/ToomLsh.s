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
//  carry chain in the flags (the counters by sub / cbnz, the shifts by register: none touches
//  them). Four words a step; the shifted word (b_i << s) | (b_i-1 >> (64 - s)) one extr for the
//  shifts the Toom levels use most (Lsh 1, 2, 4; Rsh 1, 2, 3), lsl / lsr / orr for the others
//  (Neoverse-N1, 88 words: 2.4-2.8 cycles a word with two words a step and no extr).
// =============================================================================

// t = the shifted word from hi (this one) and lo (the one below): left by s (Lsh, hi << s with
// lo's top bits) or right by s (Rsh, lo >> s with hi's low bits); imm = s, or 0: x5 = s, x6 = 64 - s
.macro SHL_PAIR t, hi, lo, imm, u
.if \imm
    extr \t, \hi, \lo, #(64 - \imm)
.else
    lsl \t, \hi, x5
    lsr \u, \lo, x6
    orr \t, \t, \u
.endif
.endm
.macro SHR_PAIR t, hi, lo, imm, u
.if \imm
    extr \t, \hi, \lo, #\imm
.else
    lsr \t, \lo, x5
    lsl \u, \hi, x6
    orr \t, \t, \u
.endif
.endm

// a ± (b << s); x7 the b word below, x16 b's words above a's (AddLsh), x3 a's words above b's,
// x4 the common words
.macro LSH_BODY op, flags, rest, out, blong, imm
    \flags                              // the carry in: none
    and x17, x4, #3                     // (and: no flags)
    cbz x17, 2f
1:  ldr x9, [x1, #-8]!                  // the words below a multiple of four one at a time
    ldr x12, [x0, #-8]!
    SHL_PAIR x10, x9, x7, \imm, x11
    \op x12, x12, x10
    str x12, [x2, #-8]!
    mov x7, x9
    sub x17, x17, #1
    cbnz x17, 1b
2:  lsr x4, x4, #2
    cbz x4, 4f
.if \imm
3:  ldp x8, x9, [x1, #-16]              // four words, every load first (as AddN): b x9 the
    ldp x15, x14, [x1, #-32]!           // lowest, then x8, x14, x15; a x12, x13, x10, x11
    ldp x13, x12, [x0, #-16]
    ldp x11, x10, [x0, #-32]!
    extr x17, x9, x7, #(64 - \imm)
    extr x9, x8, x9, #(64 - \imm)
    extr x8, x14, x8, #(64 - \imm)
    extr x14, x15, x14, #(64 - \imm)
    \op x12, x12, x17
    \op x13, x13, x9
    \op x10, x10, x8
    \op x11, x11, x14
    stp x13, x12, [x2, #-16]
    stp x11, x10, [x2, #-32]!
    mov x7, x15
    sub x4, x4, #1
    cbnz x4, 3b
.else
3:  ldp x8, x9, [x1, #-16]              // the same with the shifts by register: each word's
    ldp x15, x14, [x1, #-32]!           // bits for the next one taken before it is shifted
    ldp x13, x12, [x0, #-16]
    ldp x11, x10, [x0, #-32]!
    lsr x17, x7, x6
    lsr x7, x9, x6
    lsl x9, x9, x5
    orr x9, x9, x17                     // word 0
    lsr x17, x8, x6
    lsl x8, x8, x5
    orr x8, x8, x7                      // word 1
    lsr x7, x14, x6
    lsl x14, x14, x5
    orr x14, x14, x17                   // word 2
    lsl x17, x15, x5
    orr x17, x17, x7                    // word 3
    \op x12, x12, x9
    \op x13, x13, x8
    \op x10, x10, x14
    \op x11, x11, x17
    stp x13, x12, [x2, #-16]
    stp x11, x10, [x2, #-32]!
    mov x7, x15
    sub x4, x4, #1
    cbnz x4, 3b
.endif
4:
.if \blong
    cbz x16, 8f
9:  ldr x9, [x1, #-8]!                  // b's words above a's: (b << s) + the carry
    SHL_PAIR x10, x9, x7, \imm, x11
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

// the entry: pointers past the lowest words, the lengths; then one body for each extr shift
.macro LSH_ENTRY op, flags, rest, out, blong, name
    sxtw x5, w5
    mov x6, #64
    sub x6, x6, x5
    add x0, x0, x3, lsl #3
    add x1, x1, x4, lsl #3
.if \blong
    cmp x3, x4                          // r: max(la, lb) words
    csel x7, x3, x4, hi
    add x2, x2, x7, lsl #3
    mov x16, xzr
    b.hs 1f
    sub x16, x4, x3                     // b longer: its words above a's (x16), the common part
    mov x4, x3
1:
.else
    add x2, x2, x3, lsl #3
.endif
    sub x3, x3, x4                      // a's words above b's
    mov x7, xzr                         // the b word below
    cmp x5, #1
    b.eq \name\()_1
    cmp x5, #2
    b.eq \name\()_2
    cmp x5, #4
    b.eq \name\()_4
    LSH_BODY \op, \flags, \rest, \out, \blong, 0
\name\()_1:
    LSH_BODY \op, \flags, \rest, \out, \blong, 1
\name\()_2:
    LSH_BODY \op, \flags, \rest, \out, \blong, 2
\name\()_4:
    LSH_BODY \op, \flags, \rest, \out, \blong, 4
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
    LSH_ENTRY adcs, CARRY_CLEAR, adcs, OUT_ADD, 1, .Laddlsh
END Fullint64AddLshWIN

ENTRY Fullint64SubLshWIN
    LSH_ENTRY sbcs, CARRY_SET, sbcs, OUT_SUB, 0, .Lsublsh
END Fullint64SubLshWIN

// (a ± b) >> s: x7 the sum below (its word goes out when the next one is known), x9 the write
// pointer, x3 the words after the lowest
.macro RSH_BODY first, op, last, imm
    ldr x7, [x0, #-8]!                  // the lowest word: no output yet
    ldr x8, [x1, #-8]!
    \first x7, x7, x8
    and x17, x3, #3
    cbz x17, 2f
1:  ldr x12, [x0, #-8]!                 // the words below a multiple of four one at a time
    ldr x8, [x1, #-8]!
    \op x12, x12, x8
    SHR_PAIR x11, x12, x7, \imm, x10
    str x11, [x9, #-8]!
    mov x7, x12
    sub x17, x17, #1
    cbnz x17, 1b
2:  lsr x3, x3, #2
    cbz x3, 4f
3:  ldp x13, x12, [x0, #-16]            // four words, every load first: x12 the lowest, then
    ldp x15, x14, [x0, #-32]!           // x13, x14, x15
    ldp x8, x10, [x1, #-16]
    ldp x17, x11, [x1, #-32]!
    \op x12, x12, x10
    \op x13, x13, x8
    \op x14, x14, x11
    \op x15, x15, x17
    SHR_PAIR x8, x12, x7, \imm, x16
    SHR_PAIR x10, x13, x12, \imm, x16
    SHR_PAIR x11, x14, x13, \imm, x16
    SHR_PAIR x17, x15, x14, \imm, x16
    stp x10, x8, [x9, #-16]
    stp x17, x11, [x9, #-32]!
    mov x7, x15
    sub x3, x3, #1
    cbnz x3, 3b
4:  \last \imm
    ret
.endm

.macro RSH_LAST_ADD imm
    cset x8, cs                         // the carry: shifted in at the top
    SHR_PAIR x11, x8, x7, \imm, x10
    str x11, [x9, #-8]!
.endm
.macro RSH_LAST_SUB imm
    cset x0, cc                         // the borrow (0 when a >= b)
    lsr x11, x7, x5
    str x11, [x9, #-8]!
.endm

.macro RSH_ENTRY first, op, last, name
    sxtw x4, w4
    mov x5, x4
    mov x6, #64
    sub x6, x6, x5
    add x0, x0, x3, lsl #3
    add x1, x1, x3, lsl #3
    add x2, x2, x3, lsl #3
    mov x9, x2
    sub x3, x3, #1
    cmp x5, #1
    b.eq \name\()_1
    cmp x5, #2
    b.eq \name\()_2
    cmp x5, #3
    b.eq \name\()_3
    RSH_BODY \first, \op, \last, 0
\name\()_1:
    RSH_BODY \first, \op, \last, 1
\name\()_2:
    RSH_BODY \first, \op, \last, 2
\name\()_3:
    RSH_BODY \first, \op, \last, 3
.endm

ENTRY Fullint64AddRshWIN
    RSH_ENTRY adds, adcs, RSH_LAST_ADD, .Laddrsh
END Fullint64AddRshWIN

ENTRY Fullint64SubRshWIN
    RSH_ENTRY subs, sbcs, RSH_LAST_SUB, .Lsubrsh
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
