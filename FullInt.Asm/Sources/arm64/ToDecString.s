    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  Binary to decimal (AArch64), the contracts of x64 ToDecString.asm / ToDecStringRecip.asm /
//  ToDecStringFrac.asm.
//
//  void Fullint64ToDecStringWin(value, valueBuf, resultBuf, int lenValue, int* lenResult)
//  (and Fullint64ToDecStringWIN_recip: the same kernel - AArch64 divides by the reciprocal
//  anyway, it has no 128 / 64 division)
//    value copied to valueBuf (lenValue words), then divided by 10^19 again and again (one
//    STEP_2BY1 a word: 10^19 has its top bit set, no normalization, the reciprocal a constant),
//    each remainder 19 digits right-aligned in resultBuf; *lenResult in: the buffer's length,
//    out: the first digit's index. A chunk below the top one: H = r / 10^10 and L = r mod 10^10
//    as two chains of digits at once (9 and 10); the top chunk the same when it has more than
//    10 digits, its leading zeros trimmed after; up to 10 digits (and a buffer running out):
//    digit by digit.
//
//  Registers: x1 the value's words (moving up as its top words go), x2 resultBuf, x3 the
//  value's length, x4 lenResult, x5 the position, x6 = 10^19, x7 its reciprocal, x8 = the
//  reciprocal of 10 (x / 10 = umulh(x, x8) >> 3 for any 64-bit x), x9 the remainder, x10 the
//  words left in a pass, x11 the word pointer, x12 the quotient word, x13-x17 scratch.
// =============================================================================

// x = 10^19 / its 2-by-1 reciprocal floor((2^128 - 1) / 10^19) - 2^64 / ceil(2^67 / 10)
.macro CONST_1E19 x
    movz \x, #0x0000
    movk \x, #0x89E8, lsl #16
    movk \x, #0x2304, lsl #32
    movk \x, #0x8AC7, lsl #48
.endm
.macro CONST_V1E19 x
    movz \x, #0xC34A
    movk \x, #0x6D2A, lsl #16
    movk \x, #0x94FB, lsl #32
    movk \x, #0xD83C, lsl #48
.endm
.macro CONST_INV10 x
    mov \x, #0xCCCCCCCCCCCCCCCC
    add \x, \x, #1
.endm

// r (< 10^19) as 19 digits ending one byte before p (p moved down 19). Four independent chains
// of 4-5 digits, two digits a step from a table of the pairs "00".."99" (fullint_arm64_digits2):
//   H = r / 10^10 (9 digits), L = r mod 10^10; H and L each split by 10^5:
//   L mod 10^5 -> p-5 .. p-1, L / 10^5 -> p-10 .. p-6, H mod 10^5 -> p-15 .. p-11, H / 10^5 (4) -> p-19 .. p-16.
//   x / 10^10 = ((x >> 10) · ceil(2^78 / 5^10)) >> 78 (x < 10^19); x / 10^5 = umulh(x, ceil(2^80 / 10^5))
//   >> 16 (x < 10^10); x / 100 = (x · 167773) >> 24 (x < 10^5) - all checked exhaustively / by bound.
// Each chain: q = x / 100, the pair x - 100q from the table, x = q; the chains share the scratch
// registers q / pr (renamed by the core), so only a chain's own steps wait on each other.
// (Before: two chains of 9-10 dependent divisions by 10, ~80 cycles a chunk on Neoverse-N1.)
// Registers: r (clobbered: q), p; a b c d the chains, t u tab pr scratch; w-forms: prw.
.macro PAIR_STEP x, q, t, u, tab, pr, prw, p, off
    mul \q, \x, \t
    lsr \q, \q, #24
    msub \pr, \q, \u, \x
    ldrh \prw, [\tab, \pr, lsl #1]
    strh \prw, [\p, #\off]
    mov \x, \q
.endm
.macro DIGITS19 r, p, a, b, c, d, t, u, tab, pr, prw, xw
    lsr \a, \r, #10
    movz \t, #0xF6EB
    movk \t, #0x675E, lsl #16
    movk \t, #0xF37F, lsl #32
    movk \t, #0x6D, lsl #48
    umulh \a, \a, \t
    lsr \a, \a, #14                     // H
    movz \t, #0xE400
    movk \t, #0x540B, lsl #16
    movk \t, #0x2, lsl #32              // 10^10
    msub \b, \a, \t, \r                 // L
    movz \t, #0x8424
    movk \t, #0x1B47, lsl #16
    movk \t, #0xAC47, lsl #32
    movk \t, #0xA7C5, lsl #48           // ceil(2^80 / 10^5)
    umulh \c, \b, \t
    umulh \d, \a, \t
    lsr \c, \c, #16                     // L / 10^5
    lsr \d, \d, #16                     // H / 10^5
    movz \u, #0x86A0
    movk \u, #0x1, lsl #16              // 10^5
    msub \b, \c, \u, \b                 // L mod 10^5
    msub \a, \d, \u, \a                 // H mod 10^5
    adr \tab, fullint_arm64_digits2
    movz \t, #0x8F5D
    movk \t, #0x2, lsl #16              // 167773
    mov \u, #100
    PAIR_STEP \b, \r, \t, \u, \tab, \pr, \prw, \p, -2
    PAIR_STEP \c, \r, \t, \u, \tab, \pr, \prw, \p, -7
    PAIR_STEP \a, \r, \t, \u, \tab, \pr, \prw, \p, -12
    PAIR_STEP \d, \r, \t, \u, \tab, \pr, \prw, \p, -17
    PAIR_STEP \b, \r, \t, \u, \tab, \pr, \prw, \p, -4
    PAIR_STEP \c, \r, \t, \u, \tab, \pr, \prw, \p, -9
    PAIR_STEP \a, \r, \t, \u, \tab, \pr, \prw, \p, -14
    PAIR_STEP \d, \r, \t, \u, \tab, \pr, \prw, \p, -19
    add \b, \b, #0x30                   // the three 5-digit chains' top digits
    strb \xw, [\p, #-5]
    add \c, \c, #0x30
    mov \b, \c
    strb \xw, [\p, #-10]
    add \a, \a, #0x30
    mov \b, \a
    strb \xw, [\p, #-15]
    sub \p, \p, #19
.endm

// the top chunk? (the value zero after the pass: no words, or one zero word) -> top, else -> more
.macro IS_TOP top, more
    cmp x3, #1
    b.hi \more
    b.lo \top
    ldr x13, [x1]
    cbnz x13, \more
.endm

ENTRY Fullint64ToDecStringWin
fullint_arm64_todec:
    stp x19, x20, [sp, #-16]!           // (the paired passes' registers)
    sxtw x3, w3
    mov x10, x3                         // the value to valueBuf
    mov x11, x1
1:  ldr x13, [x0], #8
    str x13, [x11], #8
    subs x10, x10, #1
    b.ne 1b
    ldrsw x5, [x4]                      // the buffer's length
    CONST_1E19 x6
    CONST_V1E19 x7
    CONST_INV10 x8
// Two passes at once while the value has 3 words or more (>= β^2 > 10^38: both remainders are
// full 19-digit chunks below the top one) and the buffer has room for 38 digits. A step is a
// chain of dependent multiplies (umulh, msub: ~13 cycles a word on Neoverse-N1, the multiplier
// slow); pass B divides A's quotient word by word one word behind A, in the same loop, so the two
// chains overlap. A's quotient stays in a register (x17) for B; B's is stored. Registers: A x9
// (remainder), x12, x13, x14, x15; B x19 (remainder), x20, x16, x0, x17 (A's previous word).
2:  cbz x3, 40f                         // zero words on top (the input may have them) off first:
    ldr x13, [x1]                       // the paired passes count on a nonzero top word
    cbnz x13, 43f
    add x1, x1, #8
    sub x3, x3, #1
    b 2b
43: cmp x3, #3
    b.lt 40f
    cmp x5, #38
    b.lt 40f
    mov x9, xzr
    mov x19, xzr
    mov x11, x1
    ldr x13, [x11]
    STEP_2BY1 x12, x9, x13, x6, x7, x14, x15        // A: the top word
    mov x17, x12
    sub x10, x3, #1
41: ldr x13, [x11, #8]
    STEP_2BY1 x12, x9, x13, x6, x7, x14, x15        // A: the next word
    STEP_2BY1 x20, x19, x17, x6, x7, x16, x0        // B: A's previous quotient word
    str x20, [x11], #8
    mov x17, x12
    subs x10, x10, #1
    b.ne 41b
    STEP_2BY1 x20, x19, x17, x6, x7, x16, x0        // B: A's last word
    str x20, [x11]
    ldr x13, [x1]                       // the value lost one or two words on top
    cbnz x13, 42f
    add x1, x1, #8
    sub x3, x3, #1
    ldr x13, [x1]
    cbnz x13, 42f
    add x1, x1, #8
    sub x3, x3, #1
42: add x16, x2, x5
    DIGITS19 x9, x16, x12, x13, x14, x15, x17, x10, x11, x0, w0, w13    // A's remainder: the lower chunk
    sub x5, x5, #19
    add x16, x2, x5
    DIGITS19 x19, x16, x12, x13, x14, x15, x17, x10, x11, x0, w0, w13   // B's: the next one up
    sub x5, x5, #19
    b 2b

40: mov x9, xzr                         // a pass: the value / 10^19, the remainder in x9
    mov x10, x3
    mov x11, x1
    cbz x10, 5f
3:  ldr x13, [x11]
    STEP_2BY1 x12, x9, x13, x6, x7, x14, x15
    str x12, [x11], #8
    cbnz x12, 4f
    cmp x10, x3
    b.ne 4f
    sub x3, x3, #1                      // a zero top word: the value one word shorter
4:  subs x10, x10, #1
    b.ne 3b
5:  sub x1, x11, x3, lsl #3             // the value's first word
    cmp x5, #19
    b.lt 20f                            // the buffer running out: digit by digit
    IS_TOP 6f, 7f
6:  movz x13, #0xE400                   // the top chunk with up to 10 digits: digit by digit
    movk x13, #0x540B, lsl #16
    movk x13, #0x2, lsl #32
    cmp x9, x13
    b.lo 20f
7:  add x16, x2, x5                     // one past the chunk's lowest digit
    DIGITS19 x9, x16, x12, x13, x14, x15, x17, x10, x11, x0, w0, w13
    sub x5, x5, #19
    IS_TOP 8f, 2b
8:  ldrb w13, [x2, x5]                  // the top chunk: its leading zeros (at most 8)
    cmp w13, #0x30
    b.ne 30f
    add x5, x5, #1
    b 8b

20: mov x16, #19                        // digit by digit
    mov x17, #10
21: sub x16, x16, #1
    subs x5, x5, #1
    b.mi 30f
    umulh x13, x9, x8
    lsr x13, x13, #3                    // r / 10
    msub x14, x13, x17, x9
    add w14, w14, #0x30
    strb w14, [x2, x5]
    mov x9, x13
    cbnz x9, 21b
    IS_TOP 30f, 22f
22: mov w14, #0x30                      // a lower chunk: its leading zeros
23: cmp x16, #0
    b.le 2b
    subs x5, x5, #1
    b.mi 30f
    strb w14, [x2, x5]
    sub x16, x16, #1
    b 23b
30: str w5, [x4]                        // the first digit's index
    ldp x19, x20, [sp], #16
    ret
END Fullint64ToDecStringWin

ENTRY Fullint64ToDecStringWIN_recip
    b fullint_arm64_todec
END Fullint64ToDecStringWIN_recip

// =============================================================================
//  void Fullint64ToDecFracWIN(uint64_t* f, int64 L, int64 m, uint8_t* out)
//  Knuth's fraction method (TAOCP vol. 2, 4.4; x64 ToDecStringFrac.asm has the error bound):
//  f (L words, top first, overwritten) times 10^19 m times, each integer part 19 ASCII digits
//  at out (19·m bytes, leading zeros included). After a pass f loses its lowest word and the
//  new lowest is raised by one (f stays an upper bound within what the digits allow).
//
//  Registers: x0 f, x1 the active words, x2 chunks left, x3 out, x6 = 10^19, x8 the reciprocal
//  of 10, x9 the carry (then the digits), x10 the words left, x11 the word pointer, x12-x17
//  scratch.
// =============================================================================
ENTRY Fullint64ToDecFracWIN
    CONST_1E19 x6
    CONST_INV10 x8
1:  mov x9, xzr                         // f = f · 10^19 from the lowest word up
    mov x10, x1
    add x11, x0, x1, lsl #3
2:  ldr x12, [x11, #-8]!
    mul x13, x12, x6
    umulh x14, x12, x6
    adds x13, x13, x9
    adc x9, x14, xzr
    str x13, [x11]
    subs x10, x10, #1
    b.ne 2b
    cmp x1, #1                          // f loses its lowest word, the new lowest + 1
    b.eq 4f
    sub x1, x1, #1
    add x11, x0, x1, lsl #3
3:  ldr x12, [x11, #-8]!
    adds x12, x12, #1
    str x12, [x11]
    b.cc 4f
    cmp x11, x0
    b.ne 3b
4:  add x16, x3, #19                    // x9: the next 19 digits
    DIGITS19 x9, x16, x12, x13, x14, x15, x17, x10, x11, x4, w4, w13
    add x3, x3, #19
    subs x2, x2, #1
    b.ne 1b
    ret
END Fullint64ToDecFracWIN

// the pairs of digits "00" .. "99" (DIGITS19), in the text section: adr reaches it on ELF and Mach-O
    .p2align 3
fullint_arm64_digits2:
    .ascii "00010203040506070809101112131415161718192021222324252627282930313233343536373839"
    .ascii "40414243444546474849505152535455565758596061626364656667686970717273747576777879"
    .ascii "8081828384858687888990919293949596979899"
