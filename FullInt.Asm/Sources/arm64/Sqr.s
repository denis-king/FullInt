    .include "abi.inc"
    .include "arith.inc"

// =============================================================================
//  R = A² (AArch64), the contract of x64 Sqr.asm:
//    void Fullint64SqrWIN(A, R, int lenA, int lenR)     lenR >= 2·lenA, R != A;
//    the words of R above 2·lenA are zero.
//
//  A² = 2·T + D (indices from the low end):
//    T = sum over i < j of a_i·a_j·β^(i+j): rows, row 0 writes a_0·(a_1 .. a_(n-1)) at r_1
//        (MUL_1, arith.inc), row i >= 1 adds a_i·(a_(i+1) .. a_(n-1)) at r_(2i+1) (ADDMUL_1);
//        each row's top word r_(i+n) is new (a zero a_i: 0 there). Cleared first only what no
//        row writes: r_0, r_(2n-1) and the words above 2n.
//    2·T + D in one pass, two words a step: T's words doubled by extr (the top bit of the word
//    below shifted in, no flags), a_k² added through one carry chain (adcs, the flags kept
//    between the steps) - the multiplier's a_k² under the pass's adds (Neoverse-N1: the separate
//    doubling pass left it idle).
//
//  Registers: x0 A, x1 R, x2 n, x3 lenR, x4 a_i's address, x5 r_(2i)'s address, x6 the row's
//  length, x7 a_i, x8 / x9 / x10 the row's A / R pointers and count, x11 the carry, x12-x17
//  the pass's words; the rows' scratch x12-x17, x19-x24 (saved at the entry).
// =============================================================================

ENTRY Fullint64SqrWIN
    SAVE_X19_X24
    sxtw x2, w2
    sxtw x3, w3
    mov x8, x1                          // r_(lenR-1) .. r_(2n-1) cleared: no row writes them
    sub x9, x3, x2, lsl #1
    add x9, x9, #1
1:  str xzr, [x8], #8
    subs x9, x9, #1
    b.ne 1b
    add x1, x1, x3, lsl #3              // past r_0
    str xzr, [x1, #-8]                  // r_0 (T has no word 0)
    add x4, x0, x2, lsl #3
    sub x4, x4, #8                      // &a_0
    mov x5, x1                          // r_(2i+1) .. pre-decremented from r_(2i)
    sub x6, x2, #1                      // row 0: n - 1 words
    cbz x6, 4f
    ldr x7, [x4]                        // a_0 (zero too: MUL_1 writes the zeros)
    sub x5, x5, #8
    mov x8, x4
    mov x9, x5
    mov x10, x6
    MUL_1 x8, x9, x10, x7, x11, x12, x13, x14, x15, x16, x17, x19, x20, x21, x22, x23, x24
    str x11, [x9, #-8]                  // r_n
    b 3f
2:  cbz x6, 4f
    ldr x7, [x4]                        // a_i
    sub x5, x5, #8
    mov x8, x4
    mov x9, x5
    mov x10, x6
    cbz x7, 7f                          // a zero word adds nothing: its top word 0
    ADDMUL_1 x8, x9, x10, x7, x11, x12, x13, x14, x15, x16, x17, x19, x20, x21, x22, x23, x24
    str x11, [x9, #-8]                  // r_(i+n)
3:  sub x4, x4, #8
    sub x5, x5, #8
    sub x6, x6, #1
    b 2b
7:  sub x9, x5, x6, lsl #3
    str xzr, [x9, #-8]                  // r_(i+n) = 0
    b 3b
4:  mov x8, x1                          // R = 2·T + D, from the low end
    add x4, x0, x2, lsl #3
    mov x16, xzr                        // T's word below (its top bit goes into the next one)
    cmn xzr, xzr                        // C = 0
6:  ldr x7, [x4, #-8]!
    mul x14, x7, x7
    umulh x15, x7, x7
    ldp x12, x13, [x8, #-16]!           // t_(2k+1), t_(2k)
    extr x17, x13, x16, #63             // 2·T's word 2k
    extr x13, x12, x13, #63             // and 2k + 1
    mov x16, x12
    adcs x17, x17, x14
    adcs x13, x13, x15                  // (no carry out of the top: A² < β^(2n))
    stp x13, x17, [x8]
    sub x2, x2, #1
    cbnz x2, 6b
    RESTORE_X19_X24
    ret
END Fullint64SqrWIN

// =============================================================================
//  The low half of a product (AArch64), the contract of x64 MulLoAdx.asm:
//    void Fullint64MulLoWIN(A, B, R, int lenA, int lenB, int n)
//      R = A·B mod β^n, 1 <= n <= lenA + lenB; R: n words.
//  Rows (R cleared first): row j (b_j from the low end) adds A·b_j at r_j, only its words below
//  position n: min(lenA, n - j) of them; the row's top word r_(lenA+j) when it is below n,
//  otherwise its carry is dropped. Rows j < min(lenB, n).
//
//  Registers: x0 A's end, x1 b_j's end, x2 R's end (past r_0), x3 lenA, x4 rows left, x5 n - j,
//  x6 b_j, x7 / x8 / x9 the row's A / R pointers and count, x10 the carry; the rows' scratch
//  x11-x17, x19-x23 (x19-x24 saved at the entry).
// =============================================================================
ENTRY Fullint64MulLoWIN
    SAVE_X19_X24
    sxtw x3, w3
    sxtw x4, w4
    sxtw x5, w5
    mov x8, x2                          // R = 0
    mov x9, x5
1:  str xzr, [x8], #8
    subs x9, x9, #1
    b.ne 1b
    add x0, x0, x3, lsl #3
    add x1, x1, x4, lsl #3
    add x2, x2, x5, lsl #3
    cmp x4, x5
    csel x4, x4, x5, ls                 // rows: min(lenB, n)
2:  ldr x6, [x1, #-8]!                  // b_j
    cbz x6, 4f
    mov x7, x0
    mov x8, x2
    cmp x3, x5
    csel x9, x3, x5, ls                 // min(lenA, n - j)
    ADDMUL_1 x7, x8, x9, x6, x10, x11, x12, x13, x14, x15, x16, x17, x19, x20, x21, x22, x23
    cmp x3, x5
    b.hs 4f                             // lenA >= n - j: the top word is at n or above
    str x10, [x8, #-8]                  // r_(lenA+j)
4:  sub x2, x2, #8
    sub x5, x5, #1
    subs x4, x4, #1
    b.ne 2b
    RESTORE_X19_X24
    ret
END Fullint64MulLoWIN
