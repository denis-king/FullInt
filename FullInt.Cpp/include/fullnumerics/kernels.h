// FullInt asm kernels (FullInt.Asm/Sources/x64, x86), linked statically.
//
// The same entry points the .NET core calls through DllImport (FullIntCoreNative64.cs),
// with the same contracts:
//   - limbs are 64-bit words, index 0 = most significant word;
//   - lengths are word counts;
//   - Div expects a divisor without leading zero words; quotient: lenA - lenB + 1 words,
//     remainder: lenB + 2 words, the value right-aligned;
//   - ToDecString / FromDecString: lenResult in = buffer length, out = start index.
//
// Windows x64 / x86 and Linux x64 in NASM; AArch64 (any OS) in GNU-syntax asm
// (FullInt.Asm/Sources/arm64) over the portable C++ kernels (src/kernels_generic.cpp, the same
// entries and contracts: the reference, and the build with FULLINT_ARM64_ASM=OFF). The ...WIN names are historical: on
// Linux the same entries take the System V arguments (abi.inc), the contracts are the same.
#pragma once

#include <cstdint>

// The target, for the code that differs by it:
//   FULLINT_X64 / FULLINT_X86 / FULLINT_ARM64 / FULLINT_ARM32  the CPU (ARM32: ARMv7-A, AArch32);
//   FULLINT_X86_FAMILY  the asm kernels with cpuid dispatch (their x86 vector / BMI2 versions);
//   FULLINT_WORD64      a 64-bit CPU: the engine's 64-bit paths and thresholds (x64 and ARM64);
//   FULLINT_GENERIC_KERNELS  the portable C++ kernels built (the reference; the kernels
//                       themselves with FULLINT_ARM64_ASM=0).
#if defined(_M_X64) || defined(__x86_64__)
#define FULLINT_X64 1
#define FULLINT_X86 0
#define FULLINT_ARM64 0
#define FULLINT_ARM32 0
#elif defined(_M_IX86) || defined(__i386__)
#define FULLINT_X64 0
#define FULLINT_X86 1
#define FULLINT_ARM64 0
#define FULLINT_ARM32 0
#elif defined(_M_ARM64) || defined(__aarch64__)
#define FULLINT_X64 0
#define FULLINT_X86 0
#define FULLINT_ARM64 1
#define FULLINT_ARM32 0
#elif defined(__arm__) && defined(__ARM_ARCH) && __ARM_ARCH >= 7
#define FULLINT_X64 0
#define FULLINT_X86 0
#define FULLINT_ARM64 0
#define FULLINT_ARM32 1
#else
#error "FullInt: x64, x86, ARM64 and ARMv7 so far"
#endif
#define FULLINT_X86_FAMILY (FULLINT_X64 || FULLINT_X86)
#define FULLINT_WORD64 (FULLINT_X64 || FULLINT_ARM64)
#define FULLINT_GENERIC_KERNELS (FULLINT_ARM64 || FULLINT_ARM32)
// the asm kernels built over the portable C++ ones (CMake: FULLINT_ARM64_ASM / FULLINT_ARM32_ASM)
#ifndef FULLINT_ARM64_ASM
#define FULLINT_ARM64_ASM 0
#endif
#ifndef FULLINT_ARM32_ASM
#define FULLINT_ARM32_ASM 0
#endif
#define FULLINT_ARM_ASM (FULLINT_ARM64_ASM || FULLINT_ARM32_ASM)

#if FULLINT_X86_FAMILY && !defined(_WIN32) && !(defined(__linux__) && FULLINT_X64)
#error "FullInt asm kernels: Windows (x64, x86) and Linux x64 so far"
#endif

extern "C" {

uint64_t Fullint64AddWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
// equal-length add / sub (AddSubN.asm, x64 and x86): r = a ± b on n words, the carry / borrow returned
uint64_t Fullint64AddNWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
uint64_t Fullint64SubNWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
// |a - b| from the first differing word, at its places in r; returns off (zero words above; n when a == b) | (b > a) << 63
uint64_t Fullint64SubCmpNWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
// the same with a number's header {uint32 off, size; uint8 neg} written by the kernel (in: size = n, neg = a's sign)
void Fullint64AddNHdrWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, uint32_t* hdr);
void Fullint64SubCmpNHdrWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, uint32_t* hdr);
int      Fullint64SubWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
// Knuth's fraction method (ToDecStringFrac.asm, x64): f (L words, top first, overwritten) times
// 10^19 m times, each integer part 19 ASCII digits at out (19·m bytes, leading zeros included)
void Fullint64ToDecFracWIN(uint64_t* f, int64_t L, int64_t m, uint8_t* out);
uint64_t Fullint64MultWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
uint64_t Fullint64DivWin(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB);
uint64_t Fullint64Div2longWin(const uint64_t* a, uint64_t b, uint64_t* q, uint64_t* r, int lenA);
int      Fullint64CompareWIN(const uint64_t* a, const uint64_t* b, int lenA, int lenB);
// x64 CompareN.asm: equal lengths n >= 1, SSE2 only (no CPU check, no lengths)
int      Fullint64CmpNWIN(const uint64_t* a, const uint64_t* b, int64_t n);
// x64 CompareN.asm: the whole signed compare on the FullInt objects
int      Fullint64CmpObjWIN(const void* a, const void* b);
void     Fullint64ToDecStringWin(const uint64_t* value, uint64_t* valueBuf, uint8_t* resultBuf, int lenValue, int* lenResult);
void     Fullint64FromDecStringWin(const uint8_t* value, uint64_t* valueBuf, uint64_t* resultBuf, int lenValue, int* lenResult);

int  Fullint64AndWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int  Fullint64OrWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int  Fullint64XorWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
void Fullint64ShlWIN(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);
void Fullint64ShrWIN(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);

// exact division for the Toom-Cook interpolation (ToomOps.asm, baseline instructions):
// q = a / d for a multiple of d, d = d'·2^t with d' odd and below 2^32; q may be a; returns 0
// when a is a multiple
uint64_t Fullint64DivExactWIN(const uint64_t* a, uint64_t* q, int len, uint64_t d);

// R = A² (SqrAdx.asm, BMI2 + ADX; x64 and x86): lenR >= 2·lenA, R != A, the words above
// 2·lenA zero
void Fullint64SqrWIN_adx(const uint64_t* a, uint64_t* r, int lenA, int lenR);

// the low half of a product (MulLoAdx.asm, BMI2 + ADX; x64 and x86): R = A·B mod β^n
// (n words, n <= lenA + lenB)
void Fullint64MulLoWIN_adx(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int n);

// number-theoretic transforms on 8 lanes of 32 bits (NttAvx2.asm, AVX2; x64 and x86; Ntt.cpp has the scheme)
void Fullint64NttDif1WIN_avx2(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif2WIN_avx2(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif3WIN_avx2(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit1WIN_avx2(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit2WIN_avx2(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit3WIN_avx2(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
// the radix-3 level of a transform of 3M values; k: nine vectors of constants (Ntt.cpp)
// the radix-3 level as the prime-factor map (no twiddles; k: x64/NttAvx2.asm, Montgomery form)
void Fullint64NttR3PfaDifWIN_avx2(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttR3PfaDitWIN_avx2(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttPointWIN_avx2(uint32_t* x, const uint32_t* y, int64_t n, uint32_t p, uint32_t pinv);
void Fullint64NttScaleWIN_avx2(uint32_t* x, int64_t n, uint32_t p, uint32_t c, uint32_t cq);
void Fullint64NttLoadWIN_avx2(const uint64_t* a, int64_t la, uint32_t* x, int64_t L, uint32_t p);
uint64_t Fullint64NttCrtWIN(const uint32_t* x0, const uint32_t* x1, const uint32_t* x2, int64_t nd, uint64_t* r, int64_t len, const uint64_t* k);

// R = A² without BMI2 / ADX (x64 Sqr.asm, mul / adc; AArch64 Sqr.s), the same contract as
// Fullint64SqrWIN_adx
#if FULLINT_X64 || FULLINT_ARM64 || FULLINT_ARM32
void Fullint64SqrWIN(const uint64_t* a, uint64_t* r, int lenA, int lenR);
#endif
#if FULLINT_ARM64 || FULLINT_ARM32
// the low half of a product (AArch64 Sqr.s; the contract of Fullint64MulLoWIN_adx)
void Fullint64MulLoWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int n);

// the number-theoretic transform kernels in portable C++ (ntt_portable.cpp; the contracts of
// x64 NttAvx2.asm): Ntt.cpp's kernels on AArch64
void Fullint64NttDif1WIN_portable(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif2WIN_portable(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif3WIN_portable(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit1WIN_portable(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit2WIN_portable(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit3WIN_portable(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttR3DifWIN_portable(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttR3DitWIN_portable(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttPointWIN_portable(uint32_t* x, const uint32_t* y, int64_t n, uint32_t p, uint32_t pinv);
void Fullint64NttScaleWIN_portable(uint32_t* x, int64_t n, uint32_t p, uint32_t c, uint32_t cq);
void Fullint64NttLoadWIN_portable(const uint64_t* a, int64_t la, uint32_t* x, int64_t L, uint32_t p);
uint64_t Fullint64NttCrtWIN_portable(const uint32_t* x0, const uint32_t* x1, const uint32_t* x2, int64_t nd,
                                     uint64_t* r, int64_t len, const uint64_t* k);
#if FULLINT_ARM_ASM
// every NTT kernel in ARM asm (arm64/NttNeon.s, arm32/NttNeon.s: the levels, Point, Scale on NEON;
// Load, the CRT scalar). ARMv7: only with NEON (Cpu::Neon)
void Fullint64NttDif1WIN_neon(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif2WIN_neon(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDif3WIN_neon(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit1WIN_neon(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit2WIN_neon(uint32_t* x, int64_t L, int64_t h, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttDit3WIN_neon(uint32_t* x, int64_t L, const uint32_t* w, const uint32_t* wq, uint32_t p);
void Fullint64NttPointWIN_neon(uint32_t* x, const uint32_t* y, int64_t n, uint32_t p, uint32_t pinv);
void Fullint64NttScaleWIN_neon(uint32_t* x, int64_t n, uint32_t p, uint32_t c, uint32_t cq);
#if FULLINT_ARM64
// the radix-3 level as the prime-factor map (no twiddles; k: NttNeon.s, Shoup's form)
void Fullint64NttR3PfaDifWIN_neon(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttR3PfaDitWIN_neon(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
#else
// ARMv7: the radix-3 level with its twiddles made on the way (arm32/NttNeon.s)
void Fullint64NttR3DifWIN_neon(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
void Fullint64NttR3DitWIN_neon(uint32_t* x, int64_t M, const uint32_t* k, uint32_t p);
#endif
void Fullint64NttLoadWIN_neon(const uint64_t* a, int64_t la, uint32_t* x, int64_t L, uint32_t p);
uint64_t Fullint64NttCrtWIN_neon(const uint32_t* x0, const uint32_t* x1, const uint32_t* x2, int64_t nd,
                                 uint64_t* r, int64_t len, const uint64_t* k);
#endif
#endif

#if FULLINT_ARM64 && FULLINT_ARM64_ASM
// fused shift-and-add passes for the Toom-Cook levels (arm64/ToomLsh.s; AArch64 only, the
// references in tests/arm64_kernels.cpp): r = a ± (b << s) (r max(la, lb) words, may be a
// when la >= lb or b when lb >= la; SubLsh: lb <= la; returns the carry word / what is still to
// subtract), r = (a ± b) >> s (n words, r may be a or b; SubRsh returns the borrow); s = 1..63
uint64_t Fullint64AddLshWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t la, int64_t lb, int s);
uint64_t Fullint64SubLshWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t la, int64_t lb, int s);
// r = (b << s) - a (n words each, b << s >= a; r may be a or b)
uint64_t Fullint64RSubLshWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n, int64_t n2, int s);
// r = x0 + (x1 << s1) + (x2 << s2) + (x3 << s3) (n words each, r n words; s23 = s2 | s3 << 8; the
// shifts 1..63 or all 0); returns the word above
uint64_t Fullint64Sum4LshWIN(const uint64_t* x0, const uint64_t* x1, const uint64_t* x2, const uint64_t* x3,
                             uint64_t* r, int64_t n, int64_t s1, int64_t s23);
// r = x0 + (x1 << s) + (x2 << 2s) (n words each, r n words; s = 0, 2 or 4); returns the word above
uint64_t Fullint64Sum3LshWIN(const uint64_t* x0, const uint64_t* x1, const uint64_t* x2, uint64_t* r, int64_t n, int64_t s);
// plus = a + (b << s) and minus = a - (b << s) (AddSub) or (b << s) - a (AddRSub) in one pass
// (n words each, b << s fitting n words; plus, minus not a or b; s = 1..63)
void Fullint64AddSubLshWIN(const uint64_t* a, const uint64_t* b, uint64_t* plus, uint64_t* minus, int64_t n, int s);
void Fullint64AddRSubLshWIN(const uint64_t* a, const uint64_t* b, uint64_t* plus, uint64_t* minus, int64_t n, int s);
void     Fullint64AddRshWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n, int s);
uint64_t Fullint64SubRshWIN(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n, int s);
// r = x·c (n words, r may be x; c < 2^32: two 32x32 products a word, no umulh); returns the carry word
uint64_t Fullint64MulSmallWIN(const uint64_t* x, uint64_t* r, int64_t n, uint64_t c);
// the middle of a Karatsuba level in one pass (p, zmEnd: past the lowest words of r and zm; hl:
// z2h's words): H = z0h + z2l, r[m..2m) = z0l + H ± zml, r[2m..3m) = H + z2h ± zmh; returns the
// carries still to add at 2m (bits 0-7) and 3m (bits 8-15), each + 1 (-1..3)
uint64_t Fullint64KaraMidAddWIN(uint64_t* p, const uint64_t* zmEnd, int64_t m, int64_t hl);
uint64_t Fullint64KaraMidSubWIN(uint64_t* p, const uint64_t* zmEnd, int64_t m, int64_t hl);
// the two differences of a Karatsuba level (arm64/ToomLsh.s): da = |a1 - a0|, db = |b1 - b0| for
// a, b of m + h words (a1 the top h, a0 the low m; m = h or h + 1; da, db: m words); returns the
// codes of a (bits 0-7) and b (bits 8-15): 0 equal, 1 a1 > a0, 2 a1 < a0
uint64_t Fullint64KaraDiffWIN(const uint64_t* a, const uint64_t* b, uint64_t* da, uint64_t* db, int64_t m, int64_t h);
// two exact divisions in one pass (arm64/ToomOps.s): q = a / da, r = b / db (len words each,
// both multiples; q may be a, r may be b; the odd parts of da, db below 2^32); returns 0 when
// both were multiples
uint64_t Fullint64DivExact2WIN(const uint64_t* a, uint64_t* q, const uint64_t* b, uint64_t* r, int64_t len, uint64_t da, uint64_t db);
// the long divisions (Div.s) with the step's pass by the corrected quotient word (no B added
// back through the ALUs): the wide cores, where the multiplier keeps up and the ALUs do not
void Fullint64DivWIN_recipl(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
uint64_t Fullint64DivQWIN_recipl(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
#endif

#if FULLINT_GENERIC_KERNELS && FULLINT_ARM_ASM
// the portable C++ versions of the entries with an ARM kernel (FullInt.Asm/Sources/arm64, arm32):
// the reference for the tests and the A/B timings (kernels_generic.cpp)
uint64_t Fullint64AddWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
uint64_t Fullint64AddNWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
uint64_t Fullint64SubNWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
uint64_t Fullint64SubCmpNWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int64_t n);
void     Fullint64AddNHdrWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, uint32_t* hdr);
void     Fullint64SubCmpNHdrWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, uint32_t* hdr);
int      Fullint64SubWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
void     Fullint64ToDecFracWIN_generic(uint64_t* f, int64_t L, int64_t m, uint8_t* out);
uint64_t Fullint64MultWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);
void     Fullint64SqrWIN_generic(const uint64_t* a, uint64_t* r, int lenA, int lenR);
void     Fullint64MulLoWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int n);
uint64_t Fullint64DivWin_generic(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB);
uint64_t Fullint64Div2longWin_generic(const uint64_t* a, uint64_t b, uint64_t* q, uint64_t* r, int lenA);
int      Fullint64CompareWIN_generic(const uint64_t* a, const uint64_t* b, int lenA, int lenB);
int      Fullint64CmpNWIN_generic(const uint64_t* a, const uint64_t* b, int64_t n);
void     Fullint64ToDecStringWin_generic(const uint64_t* value, uint64_t* valueBuf, uint8_t* resultBuf, int lenValue, int* lenResult);
void     Fullint64FromDecStringWin_generic(const uint8_t* value, uint64_t* valueBuf, uint64_t* resultBuf, int lenValue, int* lenResult);
int      Fullint64AndWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int      Fullint64OrWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int      Fullint64XorWIN_generic(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
void     Fullint64ShlWIN_generic(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);
void     Fullint64ShrWIN_generic(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);
uint64_t Fullint64DivExactWIN_generic(const uint64_t* a, uint64_t* q, int len, uint64_t d);
void     Fullint64Div2longWIN_recip_generic(const uint64_t* a, uint64_t b, uint64_t* q, uint64_t* r, int lenA);
void     Fullint64DivWIN_recip_generic(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
uint64_t Fullint64DivQWIN_recip_generic(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
void     Fullint64ToDecStringWIN_recip_generic(const uint64_t* value, uint64_t* valueBuf, uint8_t* resultBuf, int lenValue, int* lenResult);
#endif

// CPU features for picking kernel versions (Cpu.asm): bit 0 BMI2, bit 1 ADX, bit 2 AVX2
// (OS-enabled); x86 bit 4 SSE2
int Fullint64CpuFeatures(void);

// kernel versions for newer CPUs (same contracts as the baseline ones above)
#if FULLINT_X64

void Fullint64MultWIN_adx(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);   // BMI2 + ADX
// the middle of a Karatsuba level in one pass (x64/ToomLsh.asm, BMI2 + ADX; the AArch64 KaraMid's contract)
uint64_t Fullint64KaraMidAddWIN_adx(uint64_t* p, const uint64_t* zmEnd, int64_t m, int64_t hl);
uint64_t Fullint64KaraMidSubWIN_adx(uint64_t* p, const uint64_t* zmEnd, int64_t m, int64_t hl);
// q = a / d, d an odd divisor of 2^64 - 1, m = (2^64 - 1) / d (x64/ToomLsh.asm, BMI2 + ADX; a a multiple of d,
// q may be a); returns 0 when a was a multiple
uint64_t Fullint64DivExactMWIN_adx(const uint64_t* a, uint64_t* q, int64_t len, uint64_t m);
// the Montgomery product r = x·y·2^(-64n) mod m (x64/MontMul.asm): n words each, LOW word first (unlike
// the other kernels); x, y < m, m odd, inv = -m^-1 mod 2^64; r must not alias x or y
void Fullint64MontMulWIN(uint64_t* r, const uint64_t* x, const uint64_t* y, const uint64_t* m, int n, uint64_t inv);
void Fullint64MontMulWIN_adx(uint64_t* r, const uint64_t* x, const uint64_t* y, const uint64_t* m, int n, uint64_t inv);   // BMI2 + ADX
int  Fullint64AndWIN_avx2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);   // AVX2
int  Fullint64OrWIN_avx2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int  Fullint64XorWIN_avx2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
void Fullint64ShlWIN_avx2(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);   // AVX2
void Fullint64ShrWIN_avx2(const uint64_t* a, uint64_t* r, int lenA, int lenR, int shift);
int  Fullint64CompareWIN_avx2(const uint64_t* a, const uint64_t* b, int lenA, int lenB);    // AVX2
// the FFT butterfly halves mod 2^N + 1 (FftAdx.asm, BMI2 + ADX; n1 = N/64 + 1 words)
void Fullint64FftAddSubWIN_adx(uint64_t* u, uint64_t* v, int n1);
// DivRecip.asm's long division with the multiply-subtract pass on mulx / adcx / adox (BMI2 + ADX)
void Fullint64DivWIN_recipadx(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
uint64_t Fullint64DivQWIN_recipadx(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
void Fullint64FftShlModWIN_bmi2(const uint64_t* x, uint64_t* dst, int n1, int s);
// IntoObjAvx2.asm (AVX2): the shifts by bits on the FullInt objects, any length (0: done; 1: not
// this case, nothing written - in the C++ library on Windows a jump on to the general path)
int  Fullint64ShlObjWIN_avx2(void* r, const void* a, int shift);
int  Fullint64ShrObjWIN_avx2(void* r, const void* a, int shift);   // 0 < shift < 64, a not negative
// the C++ library's general ShiftRight into, for IntoObjAvx2.asm's jump (x64 Windows)
void Fullint64ShrIntoGeneral(void* r, const void* a, int shift);
#elif FULLINT_X86
void Fullint64MultWIN_adx(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR);   // x86 BMI2 + ADX
int  Fullint64AndWIN_sse2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);   // x86 SSE2
int  Fullint64OrWIN_sse2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int  Fullint64XorWIN_sse2(const uint64_t* a, const uint64_t* b, uint64_t* r, int lenA, int lenB, int lenR, int signs);
int  Fullint64CompareWIN_sse2(const uint64_t* a, const uint64_t* b, int lenA, int lenB);   // x86 SSE2 (CompareSse2.asm)
// x86 IntoObj.asm: the C++ into-operations' common short cases on the FullInt objects (0: done,
// 1: not this case, nothing written)
int  Fullint64AddObjWIN(void* r, const void* a, const void* b, int negate2);
#endif
// IntoObj.asm (x64 and x86): r = a & b on the FullInt objects when both are non-negative, r is
// neither and has room (0: done; 1: not this case, nothing written)
int  Fullint64AndObjWIN(void* r, const void* a, const void* b);
// IntoObj.asm (x64: up to 32 words; x86: any length): r = a << shift by bits (not whole words)
int  Fullint64ShlObjWIN(void* r, const void* a, int shift);
// the C++ library's general ShiftLeft into, for IntoObj.asm's jump (x64 Windows)
void Fullint64ShlIntoGeneral(void* r, const void* a, int shift);

// division by a precomputed reciprocal (DivRecip.asm, x64 and x86): any CPU. Div: lenA > lenB >= 2,
// work = lenA + lenB + 2 words of scratch; otherwise the contracts of the baseline Div / Div2long.
void Fullint64Div2longWIN_recip(const uint64_t* a, uint64_t b, uint64_t* q, uint64_t* r, int lenA);
void Fullint64DivWIN_recip(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
// the quotient alone, approximately (a guard word below it): q = lenA - lenB + 2 words ~ floor(A*beta / B)
// within 1 (the last word the guard; returns 0), or 1: saturated, divide exactly; r unused,
// work = lenA + 3 words, lenB >= 3; the rest as Div
uint64_t Fullint64DivQWIN_recip(const uint64_t* a, const uint64_t* b, uint64_t* q, uint64_t* r, int lenA, int lenB, uint64_t* work);
// ToDecString with the division by 10^19 through its reciprocal (ToDecStringRecip.asm, x64 and x86)
void Fullint64ToDecStringWIN_recip(const uint64_t* value, uint64_t* valueBuf, uint8_t* resultBuf, int lenValue, int* lenResult);

}
