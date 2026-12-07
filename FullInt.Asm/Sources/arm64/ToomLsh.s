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

// =============================================================================
//  The middle of a Karatsuba level in one pass (Karatsuba.cpp; AArch64):
//    uint64 Fullint64KaraMidAddWIN(uint64* p, const uint64* zmEnd, int64 m, int64 hl)
//    uint64 Fullint64KaraMidSubWIN(uint64* p, const uint64* zmEnd, int64 m, int64 hl)
//  p: past the lowest word of r (z0 in r's low 2m words, z2 above; position i at p[-1 - i]);
//  zmEnd: past the lowest word of zm (2m words); hl: z2h's words (<= m). Writes, for i < m,
//    H = z0h + z2l,  r[m + i] = z0l + H ± zml,  r[2m + i] = H + z2h ± zmh
//  (the five carry chains kept in registers between groups of four, each run in the flags)
//  and returns the two carries still to add, each in -1..3: at 2m (bits 0-7, +1) and at 3m
//  (bits 8-15, +1). Where a call took 4-5 passes of m to 2m words (Neoverse-N1: ~10 cycles a
//  call besides).
//  Registers: x5 z0l, x6 z0h / the low block, x7 z2l / the high block, x8 z2h, x9 zml, x10 zmh
//  (each past its next word); x11 cH, x12 c1 (the low block), x13 d1 (its zm), x14 c2, x15 d2
//  (the carries as 0 / 1, the C flag: for a sub chain 1 = no borrow); x16, x17, x19, x20 H;
//  x21-x24 the block's words, x25-x28 zm's.
// =============================================================================

// one position (or four): H, the low block, the high block (with z2h or without)
.macro KM_ONE zop, z2
    ldr x16, [x6, #-8]                  // z0h
    ldr x21, [x7, #-8]                  // z2l
    cmp x11, #1
    adcs x16, x16, x21                  // H
    cset x11, cs
    ldr x21, [x5, #-8]!                 // z0l
    cmp x12, #1
    adcs x21, x21, x16
    cset x12, cs
    ldr x25, [x9, #-8]!
    cmp x13, #1
    \zop x21, x21, x25
    cset x13, cs
    str x21, [x6, #-8]!
.if \z2
    ldr x21, [x8, #-8]!                 // z2h
    cmp x14, #1
    adcs x21, x16, x21
.else
    cmp x14, #1
    adcs x21, x16, xzr
.endif
    cset x14, cs
    ldr x25, [x10, #-8]!
    cmp x15, #1
    \zop x21, x21, x25
    cset x15, cs
    str x21, [x7, #-8]!
.endm

.macro KM_FOUR zop, z2
    ldp x17, x16, [x6, #-16]            // z0h: x16 the lowest, x17, x19, x20
    ldp x20, x19, [x6, #-32]
    ldp x22, x21, [x7, #-16]            // z2l
    ldp x24, x23, [x7, #-32]
    cmp x11, #1
    adcs x16, x16, x21                  // H
    adcs x17, x17, x22
    adcs x19, x19, x23
    adcs x20, x20, x24
    cset x11, cs
    ldp x22, x21, [x5, #-16]            // z0l
    ldp x24, x23, [x5, #-32]!
    ldp x26, x25, [x9, #-16]            // zml
    ldp x28, x27, [x9, #-32]!
    cmp x12, #1
    adcs x21, x21, x16
    adcs x22, x22, x17
    adcs x23, x23, x19
    adcs x24, x24, x20
    cset x12, cs
    cmp x13, #1
    \zop x21, x21, x25
    \zop x22, x22, x26
    \zop x23, x23, x27
    \zop x24, x24, x28
    cset x13, cs
    stp x22, x21, [x6, #-16]
    stp x24, x23, [x6, #-32]!
.if \z2
    ldp x22, x21, [x8, #-16]            // z2h
    ldp x24, x23, [x8, #-32]!
.endif
    ldp x26, x25, [x10, #-16]           // zmh
    ldp x28, x27, [x10, #-32]!
    cmp x14, #1
.if \z2
    adcs x21, x16, x21
    adcs x22, x17, x22
    adcs x23, x19, x23
    adcs x24, x20, x24
.else
    adcs x21, x16, xzr
    adcs x22, x17, xzr
    adcs x23, x19, xzr
    adcs x24, x20, xzr
.endif
    cset x14, cs
    cmp x15, #1
    \zop x21, x21, x25
    \zop x22, x22, x26
    \zop x23, x23, x27
    \zop x24, x24, x28
    cset x15, cs
    stp x22, x21, [x7, #-16]
    stp x24, x23, [x7, #-32]!
.endm

// n positions (x4, consumed): the singles to a multiple of four, then the groups
.macro KM_RUN zop, z2
    and x17, x4, #3
    cbz x17, 2f
1:  KM_ONE \zop, \z2
    sub x17, x17, #1                    // (x17 free again: KM_ONE does not use it)
    cbnz x17, 1b
2:  lsr x4, x4, #2
    cbz x4, 4f
3:  KM_FOUR \zop, \z2
    sub x4, x4, #1
    cbnz x4, 3b
4:
.endm

.macro KM_BODY zop, d0
    stp x19, x20, [sp, #-80]!
    stp x21, x22, [sp, #16]
    stp x23, x24, [sp, #32]
    stp x25, x26, [sp, #48]
    stp x27, x28, [sp, #64]
    lsl x4, x2, #3                      // 8m
    mov x5, x0
    sub x6, x0, x4
    sub x7, x6, x4
    sub x8, x7, x4
    mov x9, x1
    sub x10, x1, x4
    mov x11, xzr
    mov x12, xzr
    mov x13, #\d0
    mov x14, xzr
    mov x15, #\d0
    sub x2, x2, x3                      // the positions without z2h
    mov x4, x3
    KM_RUN \zop, 1
    mov x4, x2
    KM_RUN \zop, 0
.if \d0
    sub x13, x13, #1                    // the borrows as -1 / 0
    sub x15, x15, #1
.endif
    add x0, x11, x12
    add x0, x0, x13
    add x0, x0, #1                      // at 2m: cH + c1 ± d1, + 1
    add x1, x11, x14
    add x1, x1, x15
    add x1, x1, #1                      // at 3m: cH + c2 ± d2, + 1
    orr x0, x0, x1, lsl #8
    ldp x27, x28, [sp, #64]
    ldp x25, x26, [sp, #48]
    ldp x23, x24, [sp, #32]
    ldp x21, x22, [sp, #16]
    ldp x19, x20, [sp], #80
    ret
.endm

ENTRY Fullint64KaraMidAddWIN
    KM_BODY adcs, 0
END Fullint64KaraMidAddWIN

ENTRY Fullint64KaraMidSubWIN
    KM_BODY sbcs, 1
END Fullint64KaraMidSubWIN

// =============================================================================
//    uint64 Fullint64KaraDiffWIN(const uint64* a, const uint64* b, uint64* da, uint64* db, int64 m, int64 h)
//  The two differences of a Karatsuba level in one call: da = |a1 - a0|, db = |b1 - b0| for
//  a, b of m + h words (a1: the top h words, a0: the low m; m = h or h + 1, h >= 1; da, db: m
//  words). Each: the comparison from the top (m = h + 1: a0's top word nonzero says a0 > a1),
//  then the larger minus the smaller over h words, the top word apart (no zero-padded copy).
//  Returns the codes of a (bits 0-7) and b (bits 8-15): 0 equal (d not written beyond its
//  top word), 1 a1 > a0, 2 a1 < a0. Where two AbsDiff calls took ~14-22 ns at 14-20 words
//  (Neoverse-N1).
//  Registers: x4 m - h, x5 h, x6 the code, x7 the larger / y, x8 the smaller / x, x9 the count,
//  x20 y's top word; x10-x17 the loop's words.
// =============================================================================
.macro KARADIFF xp, dp
    add x7, \xp, x5, lsl #3             // y = the low part (m words)
    mov x8, \xp                         // x = the high part (h words)
    mov x20, xzr
    cbz x4, 81f
    ldr x20, [x7], #8                   // y's top word; y from its next (h words now)
    str x20, [\dp], #8                  // d's top word (the borrow taken off below)
81: mov x6, #2
    cbnz x20, 84f                       // y's top word: y > x
    mov x9, xzr
82: cmp x9, x5
    b.eq 86f                            // equal
    ldr x10, [x8, x9, lsl #3]
    ldr x11, [x7, x9, lsl #3]
    add x9, x9, #1
    cmp x10, x11
    b.eq 82b
    b.lo 84f
    mov x6, #1                          // x > y: x - y
    mov x9, x7
    mov x7, x8
    mov x8, x9
84: add x7, x7, x5, lsl #3
    add x8, x8, x5, lsl #3
    add \dp, \dp, x5, lsl #3
    mov x9, x5
    cmp xzr, xzr                        // C = 1: no borrow
    ADDSUB_LOOP sbcs, x7, x8, \dp, x9, x10, x11, x12, x13, x14, x15, x16, x17
    b.cs 87f
    ldr x10, [\dp, #-8]                 // a borrow (y's top word above): off the top word
    sub x10, x10, #1
    str x10, [\dp, #-8]
    b 87f
86: mov x6, xzr
87:
.endm

ENTRY Fullint64KaraDiffWIN
    stp x19, x20, [sp, #-16]!
    sub x4, x4, x5                      // m - h: 0 or 1
    KARADIFF x0, x2
    mov x19, x6
    KARADIFF x1, x3
    orr x0, x19, x6, lsl #8
    ldp x19, x20, [sp], #16
    ret
END Fullint64KaraDiffWIN

// =============================================================================
//    uint64 Fullint64RSubLshWIN(a, b, r, int64 n, int64 n, int s)   r = (b << s) - a
//  (n words each, b << s >= a and fitting n words; r may be a or b): the other half of |a - (b << s)|
//
//    uint64 Fullint64Sum4LshWIN(x0, x1, x2, x3, r, int64 n, int64 s1, int64 s23)
//      r = x0 + (x1 << s1) + (x2 << s2) + (x3 << s3)   (s23 = s2 | s3 << 8)
//  The Toom-8 evaluation's sums in one pass where three AddLsh took three (n words each, r: n
//  words; returns the word above). s1, s2, s3 = 1..63, or all 0 (a plain sum of four).
//  s, 2s, 3s for s = 2, 4, 6 (and the plain sum): four words a step, the three shifted operands
//  each a carry chain of its own through the flags (kept as 0 / 1 in a register between steps),
//  the shifts by extr. Other shifts: a word a step, the shifted words' low parts (x << s) added
//  in the flags, their high parts and the carries summed apart in a register.
//  Registers: x13-x16 the sum's words (x13 the lowest); x8-x11 an operand's, x12 a temporary;
//  x19-x21 each operand's word below, x22-x24 their carries. The other shifts: x6, x8, x9
//  s1..s3, x10-x12 64 - s, x7 what goes into the next word.
// =============================================================================

.macro rsbcs d, n, m
    sbcs \d, \m, \n
.endm

ENTRY Fullint64RSubLshWIN
    LSH_ENTRY rsbcs, CARRY_SET, sbcs, OUT_SUB, 0, .Lrsublsh
END Fullint64RSubLshWIN

// w (x13..x16) += (operand << imm) over four words; p the operand's pointer, prev its word
// below, c its carry
.macro S4_CHAIN p, prev, c, imm
    ldp x9, x8, [\p, #-16]
    ldp x11, x10, [\p, #-32]!
.if \imm
    extr x12, x11, x10, #(64 - \imm)
    extr x10, x10, x9, #(64 - \imm)
    extr x9, x9, x8, #(64 - \imm)
    extr x8, x8, \prev, #(64 - \imm)
    mov \prev, x11
.endif
    cmp \c, #1
    adcs x13, x13, x8
    adcs x14, x14, x9
    adcs x15, x15, x10
.if \imm
    adcs x16, x16, x12
.else
    adcs x16, x16, x11
.endif
    cset \c, cs
.endm
.macro S4_CHAIN1 p, prev, c, imm
    ldr x8, [\p, #-8]!
.if \imm
    extr x12, x8, \prev, #(64 - \imm)
    mov \prev, x8
    cmp \c, #1
    adcs x13, x13, x12
.else
    cmp \c, #1
    adcs x13, x13, x8
.endif
    cset \c, cs
.endm

.macro SUM4_EPILOGUE
    ldp x21, x22, [sp, #16]
    ldp x23, x24, [sp, #32]
    ldp x19, x20, [sp], #48
    ret
.endm

.macro SUM4C_BODY imm, ops=3
    mov x19, xzr
    mov x20, xzr
    mov x21, xzr
    mov x22, xzr
    mov x23, xzr
    mov x24, xzr
    and x17, x5, #3
    cbz x17, 2f
1:  ldr x13, [x0, #-8]!                 // the words below a multiple of four one at a time
    S4_CHAIN1 x1, x19, x22, \imm
    S4_CHAIN1 x2, x20, x23, (2*\imm)
.if \ops == 3
    S4_CHAIN1 x3, x21, x24, (3*\imm)
.endif
    str x13, [x4, #-8]!
    sub x17, x17, #1
    cbnz x17, 1b
2:  lsr x5, x5, #2
    cbz x5, 4f
3:  ldp x14, x13, [x0, #-16]
    ldp x16, x15, [x0, #-32]!
    S4_CHAIN x1, x19, x22, \imm
    S4_CHAIN x2, x20, x23, (2*\imm)
.if \ops == 3
    S4_CHAIN x3, x21, x24, (3*\imm)
.endif
    stp x14, x13, [x4, #-16]
    stp x16, x15, [x4, #-32]!
    sub x5, x5, #1
    cbnz x5, 3b
4:  add x0, x22, x23                    // the word above: the carries, the bits shifted out
    add x0, x0, x24
.if \imm
    add x0, x0, x19, lsr #(64 - \imm)
    add x0, x0, x20, lsr #(64 - 2 * \imm)
.if \ops == 3
    add x0, x0, x21, lsr #(64 - 3 * \imm)
.endif
.endif
    SUM4_EPILOGUE
.endm

// the other shifts: one word; w = x0's word (out: the sum's word), a, b, c x1..x3's; t a temporary
.macro SUM4_WORD w, a, b, c, t
    lsl \t, \a, x6
    lsr \a, \a, x10
    adds \w, \w, \t
    lsl \t, \b, x8
    lsr \b, \b, x11
    adc \a, \a, \b
    adds \w, \w, \t
    lsl \t, \c, x9
    lsr \c, \c, x12
    adc \a, \a, \c
    adds \w, \w, \t
    cinc \a, \a, cs
    adds \w, \w, x7
    cinc x7, \a, cs
.endm

ENTRY Fullint64Sum4LshWIN
    stp x19, x20, [sp, #-48]!
    stp x21, x22, [sp, #16]
    stp x23, x24, [sp, #32]
    ubfx x8, x7, #0, #8
    ubfx x9, x7, #8, #8
    add x0, x0, x5, lsl #3
    add x1, x1, x5, lsl #3
    add x2, x2, x5, lsl #3
    add x3, x3, x5, lsl #3
    add x4, x4, x5, lsl #3
    cbz x6, .Lsum4_0
    cmp x8, x6, lsl #1                  // s, 2s, 3s?
    b.ne .Lsum4_any
    add x10, x6, x6, lsl #1
    cmp x9, x10
    b.ne .Lsum4_any
    cmp x6, #2
    b.eq .Lsum4_2
    cmp x6, #4
    b.eq .Lsum4_4
    cmp x6, #6
    b.eq .Lsum4_6
.Lsum4_any:
    mov x10, #64
    sub x10, x10, x6
    mov x11, #64
    sub x11, x11, x8
    mov x12, #64
    sub x12, x12, x9
    mov x7, xzr
    cbz x5, 4f
3:  ldr x13, [x0, #-8]!
    ldr x14, [x1, #-8]!
    ldr x15, [x2, #-8]!
    ldr x16, [x3, #-8]!
    SUM4_WORD x13, x14, x15, x16, x17
    str x13, [x4, #-8]!
    sub x5, x5, #1
    cbnz x5, 3b
4:  mov x0, x7
    SUM4_EPILOGUE
.Lsum4_0:
    SUM4C_BODY 0
.Lsum4_2:
    SUM4C_BODY 2
.Lsum4_4:
    SUM4C_BODY 4
.Lsum4_6:
    SUM4C_BODY 6
END Fullint64Sum4LshWIN

//    uint64 Fullint64Sum3LshWIN(x0, x1, x2, r, int64 n, int64 s)   r = x0 + (x1 << s) + (x2 << 2s)
//  (n words each, r: n words; returns the word above; s = 0, 2 or 4): the Toom-6 evaluation's sums
ENTRY Fullint64Sum3LshWIN
    stp x19, x20, [sp, #-48]!
    stp x21, x22, [sp, #16]
    stp x23, x24, [sp, #32]
    mov x6, x5
    mov x5, x4
    add x0, x0, x5, lsl #3
    add x1, x1, x5, lsl #3
    add x2, x2, x5, lsl #3
    add x4, x3, x5, lsl #3
    cmp x6, #2
    b.eq .Lsum3_2
    cmp x6, #4
    b.eq .Lsum3_4
    SUM4C_BODY 0, 2
.Lsum3_2:
    SUM4C_BODY 2, 2
.Lsum3_4:
    SUM4C_BODY 4, 2
END Fullint64Sum3LshWIN

// =============================================================================
//    void Fullint64AddSubLshWIN(a, b, plus, minus, int64 n, int s)    minus = a - (b << s)
//    void Fullint64AddRSubLshWIN(a, b, plus, minus, int64 n, int s)   minus = (b << s) - a
//  plus = a + (b << s) with it, in one pass (n words each, b << s fitting n words, the caller
//  knowing which of a, b << s is larger; plus, minus not a or b; s = 1..63): the pair of a Toom
//  evaluation's points ±. Four words a step, the two carry chains kept as 0 / 1 between steps.
//  Registers: x8-x11 a's words, x12-x15 b's (shifted), x16 a temporary, x7 b's word below,
//  x17, x19-x21 the results, x22 / x23 the carries; x5 = s, x6 = 64 - s (the shifts by register).
// =============================================================================

.macro PAIR_BODY mop, imm
    mov x7, xzr
    mov x22, xzr                        // plus: no carry
    mov x23, #1                         // minus: no borrow
    and x16, x4, #3
    cbz x16, 2f
1:  ldr x8, [x0, #-8]!                  // the words below a multiple of four one at a time
    ldr x12, [x1, #-8]!
    SHL_PAIR x13, x12, x7, \imm, x14
    mov x7, x12
    cmp x22, #1
    adcs x17, x8, x13
    cset x22, cs
    cmp x23, #1
    \mop x19, x8, x13
    cset x23, cs
    str x17, [x2, #-8]!
    str x19, [x3, #-8]!
    sub x16, x16, #1
    cbnz x16, 1b
2:  lsr x4, x4, #2
    cbz x4, 4f
3:  ldp x9, x8, [x0, #-16]              // x8 the lowest word, then x9, x10, x11
    ldp x11, x10, [x0, #-32]!
    ldp x13, x12, [x1, #-16]
    ldp x15, x14, [x1, #-32]!
    SHL_PAIR x16, x15, x14, \imm, x17
    SHL_PAIR x14, x14, x13, \imm, x17
    SHL_PAIR x13, x13, x12, \imm, x17
    SHL_PAIR x12, x12, x7, \imm, x17
    mov x7, x15
    cmp x22, #1
    adcs x17, x8, x12
    adcs x19, x9, x13
    adcs x20, x10, x14
    adcs x21, x11, x16
    cset x22, cs
    stp x19, x17, [x2, #-16]
    stp x21, x20, [x2, #-32]!
    cmp x23, #1
    \mop x17, x8, x12
    \mop x19, x9, x13
    \mop x20, x10, x14
    \mop x21, x11, x16
    cset x23, cs
    stp x19, x17, [x3, #-16]
    stp x21, x20, [x3, #-32]!
    sub x4, x4, #1
    cbnz x4, 3b
4:  ldp x21, x22, [sp, #16]
    ldr x23, [sp, #32]
    ldp x19, x20, [sp], #48
    ret
.endm

.macro PAIR_ENTRY mop, name
    stp x19, x20, [sp, #-48]!
    stp x21, x22, [sp, #16]
    str x23, [sp, #32]
    sxtw x5, w5
    mov x6, #64
    sub x6, x6, x5
    add x0, x0, x4, lsl #3
    add x1, x1, x4, lsl #3
    add x2, x2, x4, lsl #3
    add x3, x3, x4, lsl #3
    cmp x5, #1
    b.eq \name\()_1
    cmp x5, #2
    b.eq \name\()_2
    cmp x5, #3
    b.eq \name\()_3
    PAIR_BODY \mop, 0
\name\()_1:
    PAIR_BODY \mop, 1
\name\()_2:
    PAIR_BODY \mop, 2
\name\()_3:
    PAIR_BODY \mop, 3
.endm

ENTRY Fullint64AddSubLshWIN
    PAIR_ENTRY sbcs, .Laddsublsh
END Fullint64AddSubLshWIN

ENTRY Fullint64AddRSubLshWIN
    PAIR_ENTRY rsbcs, .Laddrsublsh
END Fullint64AddRSubLshWIN
