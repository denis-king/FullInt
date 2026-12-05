    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  Decimal to binary (AArch64), the contract of x64 FromDecString.asm:
//    void Fullint64FromDecStringWin(value, valueBuf, resultBuf, int lenValue, int* lenResult)
//  The digits (lenValue >= 1 ASCII bytes) in base-10^19 chunks (the first one lenValue mod 19
//  digits; when 0 the value starts at 0 and every chunk is full), Horner's rule in base 2^64 at resultBuf's end: value = value · 10^19 + chunk,
//  the value growing down by a word when the carry out is not zero; *lenResult in: the buffer's
//  length, out: the first word's index (0 when the buffer ran out). valueBuf is not used.
//  The pass runs from the lowest word up, four words a step: the products are independent, the
//  chain is the carry alone (adds / adcs: a cycle a word), where the division of the chunks by
//  2^64 (the old scheme) chained the multiplications - the wide cores (Cortex-X1) waited on it.
//  A full chunk, 19 digits = 8 + 8 + 3: eight at once (SWAR - the bytes to digits, then pairs,
//  fours, eights by multiply and shift); a shorter first chunk digit by digit.
//
//  Registers: x0 the digits, x1 the pass's pointer, x2 resultBuf, x3 the digits left, x4
//  lenResult, x5 the first word's index, x6 = 10^19, x7 '0' in every byte, x8 = 100, x9 = 10000,
//  x10 = 10^11, x11 = 1000, x12 the value's end, x13 the chunk / the carry, x14 the steps, x15-x17
//  and x19-x24 (saved) the words and the products.
// =============================================================================

// r = the value of the 8 decimal digits at [p] (the first one the most significant), p += 8
.macro EIGHT_DIGITS r, p, t
    ldr \r, [\p], #8
    sub \r, \r, x7                      // byte i: digit i
    lsr \t, \r, #8
    add \r, \r, \r, lsl #2
    add \r, \t, \r, lsl #1              // 10 · d_i + d_(i+1)
    and \r, \r, #0x00FF00FF00FF00FF     // the even bytes: pairs
    lsr \t, \r, #16
    madd \r, \r, x8, \t
    and \r, \r, #0x0000FFFF0000FFFF     // the even 16-bit lanes: fours
    lsr \t, \r, #32
    madd \r, \r, x9, \t
    and \r, \r, #0xFFFFFFFF             // eight
.endm

ENTRY Fullint64FromDecStringWin
    stp x19, x20, [sp, #-48]!
    stp x21, x22, [sp, #16]
    stp x23, x24, [sp, #32]
    sxtw x3, w3
    movz x6, #0x0000                    // 10^19
    movk x6, #0x89E8, lsl #16
    movk x6, #0x2304, lsl #32
    movk x6, #0x8AC7, lsl #48
    mov x7, #0x3030303030303030
    mov x8, #100
    mov x9, #10000
    movz x10, #0xE800                   // 10^11
    movk x10, #0x4876, lsl #16
    movk x10, #0x17, lsl #32
    mov x11, #1000
    ldrsw x5, [x4]                      // the buffer's length
    add x12, x2, x5, lsl #3             // the value's end (its lowest word below it)
    mov x13, #19
    udiv x14, x3, x13
    msub x14, x14, x13, x3              // the first chunk: lenValue mod 19 digits
    mov x13, xzr                        // (none: the value 0, every chunk full)
    cbz x14, 2f
    sub x3, x3, x14
1:  ldrb w15, [x0], #1                  // the first chunk digit by digit: the value's one word
    sub w15, w15, #0x30
    add x13, x13, x13, lsl #2
    add x13, x15, x13, lsl #1           // x · 10 + d
    subs x14, x14, #1
    b.ne 1b
2:  str x13, [x12, #-8]
    sub x5, x5, #1                      // the first word's index
3:  cbz x3, 9f
    sub x3, x3, #19
    EIGHT_DIGITS x13, x0, x14           // the next chunk: 19 digits = 8 + 8 + 3
    EIGHT_DIGITS x15, x0, x14
    mul x13, x13, x10
    madd x13, x15, x11, x13
    ldrb w14, [x0]
    ldrb w15, [x0, #1]
    ldrb w16, [x0, #2]
    add x0, x0, #3
    sub w14, w14, #0x30
    sub w15, w15, #0x30
    sub w16, w16, #0x30
    mov w17, #10
    madd w14, w14, w17, w15
    madd w14, w14, w17, w16
    add x13, x13, x14                   // the carry in: the chunk
    // value = value · 10^19 + chunk, from the lowest word up: the chain through the carry
    // alone (adcs), the products independent
    mov x1, x12
    sub x14, x12, x2
    lsr x14, x14, #3
    sub x14, x14, x5                    // the value's words
    ands x17, x14, #3
    b.eq 5f
4:  ldr x15, [x1, #-8]!                 // the odd words one at a time
    umulh x16, x15, x6
    mul x15, x15, x6
    adds x15, x15, x13
    adc x13, x16, xzr
    str x15, [x1]
    subs x17, x17, #1
    b.ne 4b
5:  lsr x14, x14, #2
    cbz x14, 7f
6:  ldp x16, x15, [x1, #-16]            // four words: x15 the lowest
    ldp x20, x19, [x1, #-32]
    umulh x21, x15, x6
    mul x15, x15, x6
    umulh x22, x16, x6
    mul x16, x16, x6
    umulh x23, x19, x6
    mul x19, x19, x6
    umulh x24, x20, x6
    mul x20, x20, x6
    adds x15, x15, x13
    adcs x16, x16, x21
    adcs x19, x19, x22
    adcs x20, x20, x23
    adc x13, x24, xzr
    stp x16, x15, [x1, #-16]
    stp x20, x19, [x1, #-32]!
    subs x14, x14, #1
    b.ne 6b
7:  cbz x13, 3b                         // the carry out: a new top word
    cbz x5, 10f
    sub x5, x5, #1
    str x13, [x1, #-8]
    b 3b
9:  str w5, [x4]                        // the first word's index
    ldp x23, x24, [sp, #32]
    ldp x21, x22, [sp, #16]
    ldp x19, x20, [sp], #48
    ret
10: mov x5, xzr                         // the buffer ran out
    b 9b
END Fullint64FromDecStringWin
