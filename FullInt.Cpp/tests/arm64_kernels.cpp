// The AArch64 kernels (FullInt.Asm/Sources/arm64) against the portable C++ ones
// (src/kernels_generic.cpp, the same contracts) word for word: every entry with an AArch64 kernel,
// short lengths one by one and some long ones, random words and the extremes (all ones, zeros,
// one-bit and carry / borrow runs), guard words around the outputs. No GMP: quick to build and
// to run under QEMU (docker/test-linux-arm64.ps1 -Kernels); fullint_tests then checks the whole
// library against GMP.
#include <fullnumerics/kernels.h>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <cstdlib>
#include <thread>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <random>
#include <string>
#include <utility>
#include <vector>

#if !(FULLINT_GENERIC_KERNELS && FULLINT_ARM_ASM)
#error "arm64_kernels.cpp: an ARM build with its asm kernels (FULLINT_ARM64_ASM / FULLINT_ARM32_ASM)"
#endif

namespace {

using V = std::vector<uint64_t>;

long checks = 0;
int failures = 0;

// where the test is (set before a kernel call): a watchdog prints it when nothing moves for a
// minute - under QEMU a kernel caught in a loop shows itself instead of running for hours
std::atomic<long> progress { 0 };
char where[128] = "start";
#define AT(...) (std::snprintf(where, sizeof where, __VA_ARGS__), progress++)

#define CHECK(cond, what)                                                       \
    do                                                                          \
    {                                                                           \
        checks++;                                                               \
        if (!(cond))                                                            \
        {                                                                       \
            if (++failures <= 30) std::printf("FAIL %s (line %d)\n", std::string(what).c_str(), __LINE__); \
        }                                                                       \
    } while (0)

std::mt19937_64 rng(20261119);
constexpr uint64_t Guard = 0x5A5A5A5A5A5A5A5Aull;
constexpr int Kinds = 6;

// kind 0 random, 1 all ones, 2 zeros, 3 ones / zeros words mixed, 4 one bit, 5 the top bit /
// small words (the normalization edges)
void Fill(uint64_t* w, size_t n, int kind)
{
    for (size_t i = 0; i < n; i++)
        w[i] = kind == 0 ? rng()
             : kind == 1 ? ~0ull
             : kind == 2 ? 0
             : kind == 3 ? (rng() & 1 ? ~0ull : 0)
             : kind == 4 ? (rng() % 4 == 0 ? 1ull << (rng() % 64) : 0)
             : (rng() & 1 ? 1ull << 63 : rng() % 3);
}

V Random(size_t n, int kind)
{
    V v(n);
    Fill(v.data(), n, kind);
    return v;
}

// a number without leading zero words (a divisor)
V Normalized(size_t n, int kind)
{
    V v = Random(n, kind);
    if (v[0] == 0) v[0] = kind == 5 ? 1 : (rng() | 1ull << 63) >> (rng() % 64);   // (never 0: any sh)
    return v;
}

// the words of v in hex (a failure's data, the first few failures)
void Dump(const char* name, const V& v)
{
    if (failures > 6) return;
    std::printf("  %s:", name);
    for (uint64_t w : v) std::printf(" %016llx", (unsigned long long)w);
    std::printf("\n");
}

std::string Str(const char* what, long a, long b = -1, long c = -1)
{
    std::string s = what;
    s += " " + std::to_string(a);
    if (b >= 0) s += " " + std::to_string(b);
    if (c >= 0) s += " " + std::to_string(c);
    return s;
}

std::vector<int> Lengths(int upTo, std::initializer_list<int> more)
{
    std::vector<int> v;
    for (int n = 1; n <= upTo; n++) v.push_back(n);
    for (int n : more) v.push_back(n);
    return v;
}

void AddSub()
{
    for (int n : Lengths(40, { 63, 64, 65, 100, 257 }))
        for (int ka = 0; ka < Kinds; ka++)
            for (int kb = 0; kb < Kinds; kb++)
            {
                V a = Random(n, ka), b = Random(n, kb);
                for (int sub = 0; sub < 2; sub++)
                {
                    auto asmK = sub ? Fullint64SubNWIN : Fullint64AddNWIN;
                    auto genK = sub ? Fullint64SubNWIN_generic : Fullint64AddNWIN_generic;
                    V r1(n + 2, Guard), r2(n + 2, Guard);
                    uint64_t c1 = asmK(a.data(), b.data(), r1.data() + 1, n);
                    uint64_t c2 = genK(a.data(), b.data(), r2.data() + 1, n);
                    CHECK(c1 == c2 && r1 == r2, Str(sub ? "SubN" : "AddN", n));
                    V x = a, y = b;   // in place: R = A, then R = B
                    uint64_t cx = asmK(x.data(), b.data(), x.data(), n);
                    uint64_t cy = asmK(a.data(), y.data(), y.data(), n);
                    CHECK(cx == c2 && cy == c2 && V(r2.begin() + 1, r2.end() - 1) == x && x == y, Str(sub ? "SubN in place" : "AddN in place", n));
                }

                // SubCmpN: equal, one word apart, random
                for (int shape = 0; shape < 3; shape++)
                {
                    V x = a, y = shape == 0 ? a : shape == 1 ? a : b;
                    if (shape == 1) y[rng() % n] ^= 1ull << (rng() % 64);
                    V r1(n + 1, Guard), r2(n + 1, Guard);
                    uint64_t g1 = Fullint64SubCmpNWIN(x.data(), y.data(), r1.data(), n);
                    uint64_t g2 = Fullint64SubCmpNWIN_generic(x.data(), y.data(), r2.data(), n);
                    bool ok = g1 == g2 && r1[n] == Guard;
                    for (int i = (int)(uint32_t)g2; ok && i < n; i++) ok = r1[i] == r2[i];
                    CHECK(ok, Str("SubCmpN", n, shape));
                    for (int neg = 0; neg < 2; neg++)
                    {
                        uint32_t h1[3] = { 0xDEAD, (uint32_t)n, (uint32_t)neg }, h2[3] = { 0xDEAD, (uint32_t)n, (uint32_t)neg };
                        V s1(n + 1, Guard), s2(n + 1, Guard);
                        Fullint64SubCmpNHdrWIN(x.data(), y.data(), s1.data(), h1);
                        Fullint64SubCmpNHdrWIN_generic(x.data(), y.data(), s2.data(), h2);
                        bool okh = h1[0] == h2[0] && h1[1] == h2[1] && (h1[2] & 0xFF) == (h2[2] & 0xFF) && s1[n] == Guard;
                        for (uint32_t i = h2[0]; okh && i < h2[0] + h2[1]; i++) okh = s1[i] == s2[i];
                        CHECK(okh, Str("SubCmpNHdr", n, shape));
                    }
                }
                uint32_t h1[3] = { 0xDEAD, (uint32_t)n, 1 }, h2[3] = { 0xDEAD, (uint32_t)n, 1 };
                V s1(n + 2, Guard), s2(n + 2, Guard);
                Fullint64AddNHdrWIN(a.data(), b.data(), s1.data(), h1);
                Fullint64AddNHdrWIN_generic(a.data(), b.data(), s2.data(), h2);
                CHECK(h1[0] == h2[0] && h1[1] == h2[1] && h1[2] == h2[2] && s1 == s2, Str("AddNHdr", n));
            }

    // the general Add / Sub: every length 1-12 of A, B and R (R shorter, equal, longer), leading
    // zero words, equal operands
    for (int la = 1; la <= 12; la++)
        for (int lb = 1; lb <= 12; lb++)
            for (int lr = 1; lr <= 15; lr++)
                for (int kind = 0; kind < Kinds; kind++)
                {
                    V a = Random(la, kind), b = Random(lb, kind == 3 ? 0 : kind);
                    if (kind == 4 && la == lb) b = a;   // equal (Sub: zero)
                    V r1(lr + 2, Guard), r2(lr + 2, Guard);
                    uint64_t c1 = Fullint64AddWIN(a.data(), b.data(), r1.data() + 1, la, lb, lr);
                    uint64_t c2 = Fullint64AddWIN_generic(a.data(), b.data(), r2.data() + 1, la, lb, lr);
                    CHECK(c1 == c2 && r1 == r2, Str("Add", la, lb, lr));
                    if (lr < std::max(la, lb)) continue;   // Sub: R holds the difference
                    V d1(lr + 2, Guard), d2(lr + 2, Guard);
                    int s1 = Fullint64SubWIN(a.data(), b.data(), d1.data() + 1, la, lb, lr);
                    int s2 = Fullint64SubWIN_generic(a.data(), b.data(), d2.data() + 1, la, lb, lr);
                    CHECK(s1 == s2 && d1 == d2, Str("Sub", la, lb, lr));
                }
    for (int la : { 33, 100, 257 })
        for (int lb : { 1, 32, 100, 257 })
        {
            V a = Random(la, 0), b = Random(lb, 0);
            int lr = std::max(la, lb) + 1;
            V r1(lr), r2(lr);
            CHECK(Fullint64AddWIN(a.data(), b.data(), r1.data(), la, lb, lr) == Fullint64AddWIN_generic(a.data(), b.data(), r2.data(), la, lb, lr) && r1 == r2, Str("Add long", la, lb));
            CHECK(Fullint64SubWIN(a.data(), b.data(), r1.data(), la, lb, lr) == Fullint64SubWIN_generic(a.data(), b.data(), r2.data(), la, lb, lr) && r1 == r2, Str("Sub long", la, lb));
        }
}

void Compares()
{
    for (int n = 1; n <= 70; n++)
        for (int pos = -1; pos < n; pos++)
            for (int dir = 0; dir < 2; dir++)
            {
                V a = Random(n, (int)(rng() % Kinds)), b = a;
                if (pos >= 0)
                {
                    uint64_t lo = rng() >> 1, hi = lo + 1 + (rng() & 0xFF);
                    a[pos] = dir ? hi : lo;
                    b[pos] = dir ? lo : hi;
                }
                CHECK(Fullint64CmpNWIN(a.data(), b.data(), n) == Fullint64CmpNWIN_generic(a.data(), b.data(), n), Str("CmpN", n, pos));
                CHECK(Fullint64CompareWIN(a.data(), b.data(), n, n) == Fullint64CompareWIN_generic(a.data(), b.data(), n, n), Str("Compare", n, pos));
            }
    for (int la = 1; la <= 10; la++)   // different lengths, leading zero words
        for (int lb = 1; lb <= 10; lb++)
            for (int kind = 0; kind < Kinds; kind++)
            {
                V a = Random(la, kind), b = Random(lb, (kind + 1) % Kinds);
                CHECK(Fullint64CompareWIN(a.data(), b.data(), la, lb) == Fullint64CompareWIN_generic(a.data(), b.data(), la, lb), Str("Compare", la, lb, kind));
            }
}

void Logic()
{
    auto asmK = [](int op) { return op == 0 ? Fullint64AndWIN : op == 1 ? Fullint64OrWIN : Fullint64XorWIN; };
    auto genK = [](int op) { return op == 0 ? Fullint64AndWIN_generic : op == 1 ? Fullint64OrWIN_generic : Fullint64XorWIN_generic; };
    for (int la = 1; la <= 12; la++)
        for (int lb = 1; lb <= 12; lb++)
            for (int extra = 1; extra <= 3; extra++)
                for (int signs = 0; signs < 4; signs++)
                    for (int kind = 0; kind < Kinds; kind++)
                    {
                        V a = Normalized(la, kind), b = Normalized(lb, (kind + 2) % Kinds);
                        int lr = std::max(la, lb) + extra;
                        for (int op = 0; op < 3; op++)
                        {
                            V r1(lr + 2, Guard), r2(lr + 2, Guard);
                            int s1 = asmK(op)(a.data(), b.data(), r1.data() + 1, la, lb, lr, signs);
                            int s2 = genK(op)(a.data(), b.data(), r2.data() + 1, la, lb, lr, signs);
                            CHECK(s1 == s2 && r1 == r2, Str("Logic", op * 4 + signs, la * 100 + lb, lr));
                        }
                    }
}

void Shifts()
{
    for (int la = 1; la <= 12; la++)
        for (int shift : { 0, 1, 7, 31, 32, 63, 64, 65, 100, 127, 128, 129, 191, 200, 300, 700, 770 })
            for (int extra = 0; extra <= 2; extra++)
                for (int kind = 0; kind < Kinds; kind++)
                {
                    V a = Random(la, kind);
                    int ws = shift / 64;
                    int lrl = la + ws + 1 + extra;
                    V r1(lrl + 2, Guard), r2(lrl + 2, Guard);
                    Fullint64ShlWIN(a.data(), r1.data() + 1, la, lrl, shift);
                    Fullint64ShlWIN_generic(a.data(), r2.data() + 1, la, lrl, shift);
                    CHECK(r1 == r2, Str("Shl", la, shift, extra));
                    int lrr = std::max(la - ws, 1) + extra;
                    V s1(lrr + 2, Guard), s2(lrr + 2, Guard);
                    Fullint64ShrWIN(a.data(), s1.data() + 1, la, lrr, shift);
                    Fullint64ShrWIN_generic(a.data(), s2.data() + 1, la, lrr, shift);
                    CHECK(s1 == s2, Str("Shr", la, shift, extra));
                    if (extra == 0 && ws < la)   // in place: R = A (lenR = lenA)
                    {
                        V x = a, e(la);
                        Fullint64ShrWIN_generic(a.data(), e.data(), la, la, shift);
                        Fullint64ShrWIN(x.data(), x.data(), la, la, shift);
                        CHECK(x == e, Str("Shr in place", la, shift));
                    }
                }
}

void Products()
{
    for (int la = 1; la <= 12; la++)
        for (int lb = 1; lb <= 12; lb++)
            for (int kind = 0; kind < Kinds; kind++)
                for (int extra = 0; extra < 3; extra++)
                {
                    V a = Random(la, kind), b = Random(lb, kind == 3 ? 0 : kind);
                    int lr = la + lb + (extra == 2 ? 2 : 0) - (extra == 1 ? 1 : 0);   // extra 1: shorter R
                    V r1(lr + 2, Guard), r2(lr + 2, Guard);
                    Fullint64MultWIN(a.data(), b.data(), r1.data() + 1, la, lb, lr);
                    Fullint64MultWIN_generic(a.data(), b.data(), r2.data() + 1, la, lb, lr);
                    CHECK(r1 == r2, Str("Mult", la, lb, lr));
                    for (int n = 1; n <= la + lb; n++)
                    {
                        V m1(n + 2, Guard), m2(n + 2, Guard);
                        Fullint64MulLoWIN(a.data(), b.data(), m1.data() + 1, la, lb, n);
                        Fullint64MulLoWIN_generic(a.data(), b.data(), m2.data() + 1, la, lb, n);
                        CHECK(m1 == m2, Str("MulLo", la, lb, n));
                    }
                }
    for (int la : { 33, 64, 100, 257 })
        for (int lb : { 1, 7, 33, 64 })
        {
            V a = Random(la, 0), b = Random(lb, 0), r1(la + lb), r2(la + lb);
            Fullint64MultWIN(a.data(), b.data(), r1.data(), la, lb, la + lb);
            Fullint64MultWIN_generic(a.data(), b.data(), r2.data(), la, lb, la + lb);
            CHECK(r1 == r2, Str("Mult long", la, lb));
            int n = (la + lb) / 2;
            V m1(n), m2(n);
            Fullint64MulLoWIN(a.data(), b.data(), m1.data(), la, lb, n);
            Fullint64MulLoWIN_generic(a.data(), b.data(), m2.data(), la, lb, n);
            CHECK(m1 == m2, Str("MulLo long", la, lb, n));
        }
    for (int n : Lengths(40, { 64, 100, 257 }))
        for (int kind = 0; kind < Kinds; kind++)
            for (int extra = 0; extra < 2; extra++)
            {
                V a = Random(n, kind);
                int lr = 2 * n + extra;
                V r1(lr + 2, Guard), r2(lr + 2, Guard);
                Fullint64SqrWIN(a.data(), r1.data() + 1, n, lr);
                Fullint64SqrWIN_generic(a.data(), r2.data() + 1, n, lr);
                CHECK(r1 == r2, Str("Sqr", n, kind, extra));
            }
}

// A = Q·B + R with chosen quotient and remainder shapes (the corrections' cases: R = B - 1,
// R = 0, quotient words all ones)
V Dividend(const V& b, int lq, int kind)
{
    V q = Random(lq, kind), rem = Random(b.size(), (kind + 3) % Kinds), a(lq + b.size());
    Fullint64MultWIN_generic(q.data(), b.data(), a.data(), lq, (int)b.size(), (int)a.size());
    if (kind == 1)   // R = B - 1
    {
        rem = b;
        for (size_t i = rem.size(); i-- > 0;)
            if (rem[i]-- != 0) break;
    }
    if (Fullint64CompareWIN_generic(rem.data(), b.data(), (int)rem.size(), (int)b.size()) >= 0) rem.assign(b.size(), 0);
    V s(a.size());
    Fullint64AddWIN_generic(a.data(), rem.data(), s.data(), (int)a.size(), (int)rem.size(), (int)s.size());
    return s;
}

void Divisions()
{
    // one word
    for (int la : Lengths(20, { 64, 100 }))
        for (int kind = 0; kind < Kinds; kind++)
            for (uint64_t d : std::initializer_list<uint64_t>{ 1, 3, 10, 0x8000000000000000ull, ~0ull, 0x8AC7230489E80000ull, rng(), rng() >> 33, rng() >> 60 | 1 })
            {
                V a = Random(la, kind), q1(la, Guard), q2(la, Guard);
                uint64_t r1 = Guard, r2 = Guard;
                AT("Div2long la=%d kind=%d d=%llx", la, kind, (unsigned long long)d);
                Fullint64Div2longWin(a.data(), d, q1.data(), &r1, la);
                Fullint64Div2longWin_generic(a.data(), d, q2.data(), &r2, la);
                CHECK(q1 == q2 && r1 == r2, Str("Div2long", la, kind));
                Fullint64Div2longWIN_recip(a.data(), d, q1.data(), &r1, la);
                CHECK(q1 == q2 && r1 == r2, Str("Div2long recip", la, kind));
                V x = a;   // Q = A
                Fullint64Div2longWin(x.data(), d, x.data(), &r1, la);
                CHECK(x == q2 && r1 == r2, Str("Div2long in place", la, kind));
            }

    // long: DivWin (all lengths), Div_recip (lenA > lenB >= 2), DivQ_recip (lenB >= 3)
    for (int lb = 1; lb <= 12; lb++)
        for (int la = 1; la <= 20; la++)
            for (int kind = 0; kind < Kinds; kind++)
                for (int shape = 0; shape < 2; shape++)
                {
                    V b = Normalized(lb, kind);
                    V a = shape == 0 || la <= lb ? Random(la, (kind + 1) % Kinds) : Dividend(b, la - lb, kind);
                    int lq = std::max(la - lb + 1, 1);
                    V q1(lq + 2, Guard), q2(lq + 2, Guard), r1(lb + 4, Guard), r2(lb + 4, Guard);
                    AT("DivWin la=%d lb=%d kind=%d shape=%d", la, lb, kind, shape);
                    Fullint64DivWin(a.data(), b.data(), q1.data() + 1, r1.data() + 1, la, lb);
                    Fullint64DivWin_generic(a.data(), b.data(), q2.data() + 1, r2.data() + 1, la, lb);
                    CHECK(q1 == q2 && r1 == r2, Str("Div", la, lb, kind * 2 + shape));
                    if (q1 != q2 || r1 != r2)
                    {
                        Dump("A", a); Dump("B", b); Dump("Q asm", q1); Dump("Q C++", q2); Dump("R asm", r1); Dump("R C++", r2);
                    }
                    if (la > lb && lb >= 2)
                    {
                        V q3(lq + 2, Guard), r3(lb + 4, Guard), work(la + 1 + 2, Guard);
                        AT("Div_recip la=%d lb=%d kind=%d shape=%d", la, lb, kind, shape);
                        Fullint64DivWIN_recip(a.data(), b.data(), q3.data() + 1, r3.data() + 1, la, lb, work.data() + 1);
                        CHECK(q3 == q2 && r3 == r2 && work[0] == Guard && work[la + 2] == Guard, Str("Div recip", la, lb, kind * 2 + shape));
#if FULLINT_ARM64
                        V q4(lq + 2, Guard), r4(lb + 4, Guard), work4(la + 1 + 2, Guard);
                        AT("Div_recipl la=%d lb=%d kind=%d shape=%d", la, lb, kind, shape);
                        Fullint64DivWIN_recipl(a.data(), b.data(), q4.data() + 1, r4.data() + 1, la, lb, work4.data() + 1);
                        CHECK(q4 == q2 && r4 == r2 && work4[0] == Guard && work4[la + 2] == Guard, Str("Div recipl", la, lb, kind * 2 + shape));
#endif
                    }
                    if (la > lb && lb >= 3)
                    {
                        // Q' ~ floor(A·β / B) within 1: against the exact quotient of [A, 0]
                        V a0 = a;
                        a0.push_back(0);
                        int le = la + 1 - lb + 1;
                        V qe(le), re(lb + 2), qa(le + 2, Guard), work(la + 2 + 2, Guard);
                        Fullint64DivWin_generic(a0.data(), b.data(), qe.data(), re.data(), la + 1, lb);
#if FULLINT_ARM64
                        for (int lean = 0; lean < 2; lean++)
#else
                        for (int lean = 0; lean < 1; lean++)
#endif
                        {
                        std::fill(qa.begin(), qa.end(), Guard);
                        std::fill(work.begin(), work.end(), Guard);
                        AT("DivQ_recip la=%d lb=%d kind=%d shape=%d lean=%d", la, lb, kind, shape, lean);
#if FULLINT_ARM64
                        uint64_t sat = lean ? Fullint64DivQWIN_recipl(a.data(), b.data(), qa.data() + 1, nullptr, la, lb, work.data() + 1)
                                            : Fullint64DivQWIN_recip(a.data(), b.data(), qa.data() + 1, nullptr, la, lb, work.data() + 1);
#else
                        uint64_t sat = Fullint64DivQWIN_recip(a.data(), b.data(), qa.data() + 1, nullptr, la, lb, work.data() + 1);
#endif
                        bool ok = qa[0] == Guard && qa[le + 1] == Guard && work[0] == Guard && work[la + 3] == Guard;
                        if (sat == 0)
                        {
                            V got(qa.begin() + 1, qa.end() - 1), diff(le);
                            int c = Fullint64CompareWIN_generic(got.data(), qe.data(), le, le);
                            if (c > 0) Fullint64SubNWIN_generic(got.data(), qe.data(), diff.data(), le);
                            else Fullint64SubNWIN_generic(qe.data(), got.data(), diff.data(), le);
                            for (int i = 0; ok && i < le - 1; i++) ok = diff[i] == 0;
                            ok = ok && diff[le - 1] <= 1;
                        }
                        else ok = ok && sat == 1;
                        CHECK(ok, Str(lean ? "DivQ recipl" : "DivQ recip", la, lb, kind * 2 + shape));
                        }
                    }
                }
    for (int lb : { 2, 3, 16, 33 })
        for (int la : { 100, 257 })
        {
            V b = Normalized(lb, 0), a = Random(la, 0);
            int lq = la - lb + 1;
            V q1(lq), q2(lq), r1(lb + 2), r2(lb + 2), work(la + 1);
            AT("Div long la=%d lb=%d", la, lb);
            Fullint64DivWin(a.data(), b.data(), q1.data(), r1.data(), la, lb);
            Fullint64DivWin_generic(a.data(), b.data(), q2.data(), r2.data(), la, lb);
            CHECK(q1 == q2 && r1 == r2, Str("Div long", la, lb));
            Fullint64DivWIN_recip(a.data(), b.data(), q1.data(), r1.data(), la, lb, work.data());
            CHECK(q1 == q2 && r1 == r2, Str("Div recip long", la, lb));
#if FULLINT_ARM64
            Fullint64DivWIN_recipl(a.data(), b.data(), q1.data(), r1.data(), la, lb, work.data());
            CHECK(q1 == q2 && r1 == r2, Str("Div recipl long", la, lb));
#endif
        }

    // exact division (Toom-Cook): multiples and not
    for (int len : Lengths(20, { 64, 100 }))
        for (uint64_t d : std::initializer_list<uint64_t>{ 1ull, 2ull, 3ull, 5ull, 6ull, 7ull, 9ull, 12ull, 15ull, 17ull, 20ull, 24ull, 36ull, 45ull, 56ull, 60ull, 255ull, 15ull << 40, 0xFFFFFFFFull, 0x80000000ull << 20, 0xFFFFFFFFull << 31 })
            for (int kind = 0; kind < Kinds; kind++)
            {
                V q = Random(len, kind), a(len + 1), x;   // a = q·d (len + 1 words): a multiple
                Fullint64MultWIN_generic(q.data(), &d, a.data(), len, 1, len + 1);
                if (kind == 3) a[len] ^= 1;                // not a multiple (for an even d)
                int la = len + 1;
                V q1(la + 2, Guard), q2(la + 2, Guard);
                AT("DivExact len=%d d=%llx kind=%d", len, (unsigned long long)d, kind);
                uint64_t c1 = Fullint64DivExactWIN(a.data(), q1.data() + 1, la, d);
                uint64_t c2 = Fullint64DivExactWIN_generic(a.data(), q2.data() + 1, la, d);
                CHECK(c1 == c2 && q1 == q2 && (kind == 3 || c1 == 0), Str("DivExact", len, (long)(d & 0x7FFFFFFF), kind));
                x = a;
                Fullint64DivExactWIN(x.data(), x.data(), la, d);
                CHECK(V(q2.begin() + 1, q2.end() - 1) == x, Str("DivExact in place", len));
            }
}

void Decimal()
{
    for (int n : Lengths(24, { 40, 64, 100, 200 }))
        for (int kind = 0; kind < Kinds; kind++)
        {
            V a = Random(n, kind);
            if (kind == 2 && n > 1) a[n - 1] = rng() % 1000;
            int size = n * 20 + 8;
            for (int recip = 0; recip < 2; recip++)
            {
                V buf1(n + 1, Guard), buf2(n + 1, Guard);
                std::vector<uint8_t> t1(size + 2, 0xA5), t2(size + 2, 0xA5);
                int l1 = size, l2 = size;
                (recip ? Fullint64ToDecStringWIN_recip : Fullint64ToDecStringWin)(a.data(), buf1.data(), t1.data() + 1, n, &l1);
                Fullint64ToDecStringWin_generic(a.data(), buf2.data(), t2.data() + 1, n, &l2);
                bool ok = l1 == l2 && t1[0] == 0xA5 && t1[size + 1] == 0xA5 && buf1[n] == Guard;
                for (int i = l2; ok && i < size; i++) ok = t1[1 + i] == t2[1 + i];
                CHECK(ok, Str("ToDecString", n, kind, recip));
            }
        }
    // every digit count 1-400 (the chunk boundaries), back and forth
    for (int digits = 1; digits <= 400; digits++)
        for (int kind = 0; kind < 3; kind++)
        {
            std::string text(digits, '0');
            for (int i = 0; i < digits; i++) text[i] = (char)('0' + (kind == 0 ? rng() % 10 : kind == 1 ? 9 : 0));
            if (text[0] == '0') text[0] = '1';
            int words = digits / 19 + 1;
            V vb1(words + 1, 0), vb2(words + 1, 0), rb1(words + 1, Guard), rb2(words + 1, Guard);
            int l1 = words, l2 = words;
            Fullint64FromDecStringWin((const uint8_t*)text.data(), vb1.data(), rb1.data(), digits, &l1);
            Fullint64FromDecStringWin_generic((const uint8_t*)text.data(), vb2.data(), rb2.data(), digits, &l2);
            bool ok = l1 == l2 && rb1[words] == Guard;
            for (int i = l2; ok && i < words; i++) ok = rb1[i] == rb2[i];
            CHECK(ok, Str("FromDecString", digits, kind));
            if (!ok) continue;
            int n = words - l1, size = digits + 20;   // and back
            V buf(n);
            std::vector<uint8_t> t(size);
            int l = size;
            Fullint64ToDecStringWIN_recip(rb1.data() + l1, buf.data(), t.data(), n, &l);
            CHECK(std::string((const char*)t.data() + l, size - l) == text, Str("ToDecString back", digits, kind));
        }
    // the fraction digits: f = x / 10^(19m) rounded up for a random x
    for (int m = 1; m <= 12; m++)
        for (int kind = 0; kind < Kinds; kind++)
        {
            int L = m + 1;
            V f = Random(L, kind), g = f;
            std::vector<uint8_t> o1(19 * m + 2, 0xA5), o2(19 * m + 2, 0xA5);
            Fullint64ToDecFracWIN(f.data(), L, m, o1.data() + 1);
            Fullint64ToDecFracWIN_generic(g.data(), L, m, o2.data() + 1);
            CHECK(o1 == o2, Str("ToDecFrac", m, kind));
        }
}

#if FULLINT_ARM64 && FULLINT_ARM64_ASM
// the fused Toom passes (ToomLsh.s, AArch64 only) against a shift and an add / sub of the
// portable kernels
void ToomLsh()
{
    for (int la : Lengths(12, { 33, 64, 66, 101 }))
        for (int lb = std::max(1, la - 3); lb <= la + 2; lb++)
            for (int s : { 1, 2, 4, 6, 31, 63 })
                for (int kind = 0; kind < Kinds; kind++)
                {
                    int L = std::max(la, lb);
                    V a = Random(la, kind), b = Random(lb, (kind + 1) % Kinds);
                    V bs(lb + 1), sum(L + 2), r1(L + 2, Guard);
                    Fullint64ShlWIN_generic(b.data(), bs.data(), lb, lb + 1, s);   // b << s, lb + 1 words
                    // add: a + (b << s) in L + 2 words
                    Fullint64AddWIN_generic(a.data(), bs.data(), sum.data(), la, lb + 1, L + 2);
                    AT("AddLsh la=%d lb=%d s=%d", la, lb, s);
                    uint64_t c = Fullint64AddLshWIN(a.data(), b.data(), r1.data() + 1, la, lb, s);
                    bool ok = r1[0] == Guard && r1[L + 1] == Guard && sum[0] == 0 && c == sum[1];
                    for (int i = 0; ok && i < L; i++) ok = r1[1 + i] == sum[2 + i];
                    V x = la >= lb ? a : b;   // in place: on the longer one
                    if (la >= lb) Fullint64AddLshWIN(x.data(), b.data(), x.data(), la, lb, s);
                    else Fullint64AddLshWIN(a.data(), x.data(), x.data(), la, lb, s);
                    for (int i = 0; ok && i < L; i++) ok = x[i] == sum[2 + i];
                    CHECK(ok, Str("AddLsh", la, lb, s * 10 + kind));
                    if (lb > la) continue;
                    // sub: a' - (b << s) for a' = a + (b << s) (no borrow), then a - (b << s) (any)
                    V ap(sum.begin() + 2, sum.end());   // a + (b << s) mod B^la
                    uint64_t d = Fullint64SubLshWIN(ap.data(), b.data(), r1.data() + 1, la, lb, s);
                    ok = r1[0] == Guard && r1[la + 1] == Guard && d == c && V(r1.begin() + 1, r1.end() - 1) == a;
                    CHECK(ok, Str("SubLsh", la, lb, s * 10 + kind));
                }
    // the Karatsuba middle: against the passes of the portable kernels
    for (int m : Lengths(13, { 16, 17, 33, 64 }))
        for (int hl = std::max(0, m - 2); hl <= m; hl++)
            for (int sub = 0; sub < 2; sub++)
                for (int kind = 0; kind < Kinds; kind++)
                {
                    int len = 3 * m + hl;
                    V r = Random(len, kind), zm = Random(2 * m, (kind + 1) % Kinds), ref = r;
                    // the reference: H, the blocks, ∓ zm over [m, 3m), as 128-bit sums
                    auto P = [&](V& v, int pos) -> uint64_t& { return v[len - 1 - pos]; };
                    V H(m);
                    unsigned __int128 cH = 0, c1 = 0, c2 = 0;
                    __int128 d1 = 0, d2 = 0;
                    for (int i = 0; i < m; i++)
                    {
                        unsigned __int128 t = (unsigned __int128)P(r, m + i) + P(r, 2 * m + i) + cH;
                        H[i] = (uint64_t)t; cH = t >> 64;
                    }
                    for (int i = 0; i < m; i++)
                    {
                        unsigned __int128 t = (unsigned __int128)P(r, i) + H[i] + c1;
                        P(ref, m + i) = (uint64_t)t; c1 = t >> 64;
                        t = (unsigned __int128)H[i] + (i < hl ? P(r, 3 * m + i) : 0) + c2;
                        P(ref, 2 * m + i) = (uint64_t)t; c2 = t >> 64;
                    }
                    for (int i = 0; i < m; i++)
                    {
                        __int128 t = (__int128)P(ref, m + i) + (sub ? -(__int128)zm[2 * m - 1 - i] : (__int128)zm[2 * m - 1 - i]) + d1;
                        P(ref, m + i) = (uint64_t)t; d1 = t >> 64;
                        t = (__int128)P(ref, 2 * m + i) + (sub ? -(__int128)zm[m - 1 - i] : (__int128)zm[m - 1 - i]) + d2;
                        P(ref, 2 * m + i) = (uint64_t)t; d2 = t >> 64;
                    }
                    int v1 = (int)cH + (int)c1 + (int)d1, v2 = (int)cH + (int)c2 + (int)d2;
                    V x = r;
                    AT("KaraMid m=%d hl=%d sub=%d", m, hl, sub);
                    uint64_t c = (sub ? Fullint64KaraMidSubWIN : Fullint64KaraMidAddWIN)(x.data() + len, zm.data() + 2 * m, m, hl);
                    CHECK(x == ref && (int)(c & 0xFF) - 1 == v1 && (int)((c >> 8) & 0xFF) - 1 == v2, Str("KaraMid", m, hl, sub * 10 + kind));
                }
    for (int n : Lengths(12, { 33, 64, 66, 101 }))
        for (uint64_t c : std::initializer_list<uint64_t>{ 0, 1, 3, 20, 4097, 48195, 0xFFFFFFFFull })
            for (int kind = 0; kind < Kinds; kind++)
            {
                V x = Random(n, kind), ref(n + 1), r1(n + 2, Guard);
                Fullint64MultWIN_generic(x.data(), &c, ref.data(), n, 1, n + 1);
                AT("MulSmall n=%d c=%llu", n, (unsigned long long)c);
                uint64_t top = Fullint64MulSmallWIN(x.data(), r1.data() + 1, n, c);
                bool ok = top == ref[0] && r1[0] == Guard && r1[n + 1] == Guard && V(r1.begin() + 1, r1.end() - 1) == V(ref.begin() + 1, ref.end());
                V y = x;
                Fullint64MulSmallWIN(y.data(), y.data(), n, c);
                ok = ok && y == V(ref.begin() + 1, ref.end());
                CHECK(ok, Str("MulSmall", n, (long)(c & 0x7FFFFFFF), kind));
            }
    for (int n : Lengths(12, { 33, 64, 66, 101 }))
        for (int s : { 1, 2, 3, 31, 63 })
            for (int kind = 0; kind < Kinds; kind++)
            {
                V a = Random(n, kind), b = Random(n, (kind + 2) % Kinds);
                if (Fullint64CompareWIN_generic(a.data(), b.data(), n, n) < 0) std::swap(a, b);
                V sum(n + 1), ref(n + 1), diff(n), refd(n), r1(n + 2, Guard);
                sum[0] = Fullint64AddNWIN_generic(a.data(), b.data(), sum.data() + 1, n);
                Fullint64ShrWIN_generic(sum.data(), ref.data(), n + 1, n + 1, s);
                AT("AddRsh n=%d s=%d", n, s);
                Fullint64AddRshWIN(a.data(), b.data(), r1.data() + 1, n, s);
                bool ok = r1[0] == Guard && r1[n + 1] == Guard && ref[0] == 0;
                for (int i = 0; ok && i < n; i++) ok = r1[1 + i] == ref[1 + i];
                V x = a, y = b;
                Fullint64AddRshWIN(x.data(), b.data(), x.data(), n, s);
                Fullint64AddRshWIN(a.data(), y.data(), y.data(), n, s);
                for (int i = 0; ok && i < n; i++) ok = x[i] == ref[1 + i] && y[i] == ref[1 + i];
                CHECK(ok, Str("AddRsh", n, s, kind));
                Fullint64SubNWIN_generic(a.data(), b.data(), diff.data(), n);
                Fullint64ShrWIN_generic(diff.data(), refd.data(), n, n, s);
                uint64_t bw = Fullint64SubRshWIN(a.data(), b.data(), r1.data() + 1, n, s);
                ok = bw == 0 && r1[0] == Guard && r1[n + 1] == Guard && V(r1.begin() + 1, r1.end() - 1) == refd;
                x = a; y = b;
                Fullint64SubRshWIN(x.data(), b.data(), x.data(), n, s);
                Fullint64SubRshWIN(a.data(), y.data(), y.data(), n, s);
                ok = ok && x == refd && y == refd;
                CHECK(ok, Str("SubRsh", n, s, kind));
            }

    // two exact divisions in one pass (Toom-6) against one at a time
    const uint64_t ds[] = { 3, 5, 9, 12, 15, 36, 45, 60, 2835, 42525, 48195, 17ull << 5, 0xFFFFFFFFull, 0x7FFFFFFFull << 33 };
    for (int len : Lengths(10, { 33, 84 }))
        for (size_t i = 0; i < std::size(ds); i++)
            for (int kind = 0; kind < Kinds; kind++)
            {
                uint64_t d1 = ds[i], d2 = ds[(i * 5 + kind + 3) % std::size(ds)];
                V q = Random(len, kind), p = Random(len, (kind + 1) % Kinds), a(len + 1), b(len + 1);
                Fullint64MultWIN_generic(q.data(), &d1, a.data(), len, 1, len + 1);
                Fullint64MultWIN_generic(p.data(), &d2, b.data(), len, 1, len + 1);
                int la = len + 1;
                V ra(la), rb(la), q1(la + 2, Guard), r1(la + 2, Guard);
                Fullint64DivExactWIN_generic(a.data(), ra.data(), la, d1);
                Fullint64DivExactWIN_generic(b.data(), rb.data(), la, d2);
                AT("DivExact2 len=%d d1=%llx d2=%llx kind=%d", len, (unsigned long long)d1, (unsigned long long)d2, kind);
                uint64_t c = Fullint64DivExact2WIN(a.data(), q1.data() + 1, b.data(), r1.data() + 1, la, d1, d2);
                bool ok = c == 0 && q1[0] == Guard && q1[la + 1] == Guard && r1[0] == Guard && r1[la + 1] == Guard
                    && V(q1.begin() + 1, q1.end() - 1) == ra && V(r1.begin() + 1, r1.end() - 1) == rb;
                V x = a, y = b;
                c = Fullint64DivExact2WIN(x.data(), x.data(), y.data(), y.data(), la, d1, d2);
                ok = ok && c == 0 && x == ra && y == rb;
                int t2 = 0;
                while (((d2 >> t2) & 1) == 0) t2++;
                b[la - 1] ^= 1ull << t2;                          // b not a multiple (d2's odd part > 1): c != 0
                c = Fullint64DivExact2WIN(a.data(), q1.data() + 1, b.data(), r1.data() + 1, la, d1, d2);
                ok = ok && c != 0;
                CHECK(ok, Str("DivExact2", len, (long)(d1 & 0x7FFFFFFF), kind));
            }

    // the two differences of a Karatsuba level against a big-integer reference: equal halves,
    // a top word deciding, the borrow into the top word (m = h + 1)
    for (int n = 2; n <= 90; n++)
        for (int kind = 0; kind < Kinds; kind++)
            for (int shape = 0; shape < 6; shape++)
            {
                size_t m = (n + 1) / 2, h = n - m;
                V a = Random(n, kind), b = Random(n, (kind + shape) % Kinds);
                if (shape == 1) for (size_t i = 0; i < h; i++) a[i] = a[i + n - h], (m > h ? a[h] = 0 : 0);   // a1 = a0
                if (shape == 2 && m > h) b[h] = 1;                                        // b0's top word small
                if (shape == 3) for (size_t i = 0; i < h; i++) b[i] = b[n - h + i] + (i + 1 == h);   // b1 just above b0's low h
                if (shape == 4 && m > h) { a[h] = 0; a[0] = 0; }
                if (shape == 5) { for (size_t i = 0; i < h; i++) a[i] = a[n - h + i]; if (m > h) a[h] = 0; a[h - 1] ^= 1; }
                auto ref = [&](const V& x, V& d) {
                    V hi(m, 0), lo(x.begin() + h, x.end());
                    std::copy(x.begin(), x.begin() + h, hi.begin() + (m - h));
                    if (hi == lo) return 0;
                    bool gt = hi > lo;   // big-endian, equal lengths: lexicographic
                    const V& p = gt ? hi : lo; const V& q = gt ? lo : hi;
                    d.assign(m, 0);
                    Fullint64SubNWIN_generic(p.data(), q.data(), d.data(), (int64_t)m);
                    return gt ? 1 : 2;
                };
                V ea, eb, da(m + 2, Guard), db(m + 2, Guard);
                int ca = ref(a, ea), cb = ref(b, eb);
                AT("KaraDiff n=%d kind=%d shape=%d", n, kind, shape);
                uint64_t c = Fullint64KaraDiffWIN(a.data(), b.data(), da.data() + 1, db.data() + 1, (int64_t)m, (int64_t)h);
                bool ok = (int)(c & 0xFF) == ca && (int)((c >> 8) & 0xFF) == cb && da[0] == Guard && db[0] == Guard
                    && da[m + 1] == Guard && db[m + 1] == Guard;
                if (ca) ok = ok && V(da.begin() + 1, da.end() - 1) == ea;
                if (cb) ok = ok && V(db.begin() + 1, db.end() - 1) == eb;
                CHECK(ok, Str("KaraDiff", n, shape, kind));
            }

    // the Toom-8 evaluation's sums of four (Sum4Lsh) and (b << s) - a (RSubLsh): against shifts
    // and adds of the portable kernels
    for (int n : Lengths(12, { 33, 64, 101 }))
        for (int s : { 0, 1, 2, 4, 6, 7, 21 })
            for (int kind = 0; kind < Kinds; kind++)
            {
                V x[4], sum(n + 2, 0), r1(n + 2, Guard);
                for (int j = 0; j < 4; j++) x[j] = Random(n, (kind + j) % Kinds);
                std::copy(x[0].begin(), x[0].end(), sum.begin() + 2);
                for (int j = 1; j < 4; j++)
                {
                    V xs(n + 1, 0);
                    if (s) Fullint64ShlWIN_generic(x[j].data(), xs.data(), n, n + 1, j * s);
                    else std::copy(x[j].begin(), x[j].end(), xs.begin() + 1);
                    Fullint64AddWIN_generic(sum.data(), xs.data(), sum.data(), n + 2, n + 1, n + 2);
                }
                AT("Sum4Lsh n=%d s=%d", n, s);
                uint64_t c = Fullint64Sum4LshWIN(x[0].data(), x[1].data(), x[2].data(), x[3].data(), r1.data() + 1, n, s,
                                                 (2 * s) | (3 * s) << 8);
                bool ok = r1[0] == Guard && r1[n + 1] == Guard && sum[0] == 0 && c == sum[1];
                for (int i = 0; ok && i < n; i++) ok = r1[1 + i] == sum[2 + i];
                CHECK(ok, Str("Sum4Lsh", n, s, kind));
                if (s == 0 || s == 2 || s == 4)
                {
                    V sum3(n + 2, 0), r3(n + 2, Guard);
                    std::copy(x[0].begin(), x[0].end(), sum3.begin() + 2);
                    for (int j = 1; j < 3; j++)
                    {
                        V xs(n + 1, 0);
                        if (s) Fullint64ShlWIN_generic(x[j].data(), xs.data(), n, n + 1, j * s);
                        else std::copy(x[j].begin(), x[j].end(), xs.begin() + 1);
                        Fullint64AddWIN_generic(sum3.data(), xs.data(), sum3.data(), n + 2, n + 1, n + 2);
                    }
                    AT("Sum3Lsh n=%d s=%d", n, s);
                    uint64_t c3 = Fullint64Sum3LshWIN(x[0].data(), x[1].data(), x[2].data(), r3.data() + 1, n, s);
                    ok = r3[0] == Guard && r3[n + 1] == Guard && sum3[0] == 0 && c3 == sum3[1];
                    for (int i = 0; ok && i < n; i++) ok = r3[1 + i] == sum3[2 + i];
                    CHECK(ok, Str("Sum3Lsh", n, s, kind));
                }
                if (s == 0) continue;
                // (b << s) - a for b = x1 >> s (fits), a <= b << s
                V b(n), bs(n + 1), a(n), d(n + 2, Guard), e(n);
                Fullint64ShrWIN_generic(x[1].data(), b.data(), n, n, s);
                Fullint64ShlWIN_generic(b.data(), bs.data(), n, n + 1, s);
                a = x[2];
                if (V(bs.begin() + 1, bs.end()) < a) { a.assign(n, 0); a[n - 1] = bs[n] & kind; }
                Fullint64SubNWIN_generic(bs.data() + 1, a.data(), e.data(), n);
                // plus = a + (b << s) with minus = (b << s) - a, then with b' = a >> s: a - (b' << s)
                {
                    V p(n + 2, Guard), m(n + 2, Guard), ep(n + 1);
                    V bt(n, 0);   // b >> 1: a + (bt << s) fits n words
                    Fullint64ShrWIN_generic(b.data(), bt.data(), n, n, 1);
                    V bts(n + 1), at(n + 1, 0);
                    Fullint64ShlWIN_generic(bt.data(), bts.data(), n, n + 1, s);
                    V ah(n, 0);
                    Fullint64ShrWIN_generic(a.data(), ah.data(), n, n, 1);
                    Fullint64AddWIN_generic(ah.data(), bts.data() + 1, ep.data(), n, n, n + 1);
                    bool big = V(bts.begin() + 1, bts.end()) >= ah;
                    V em(n);
                    if (big) Fullint64SubNWIN_generic(bts.data() + 1, ah.data(), em.data(), n);
                    else Fullint64SubNWIN_generic(ah.data(), bts.data() + 1, em.data(), n);
                    AT("AddSubLsh n=%d s=%d", n, s);
                    (big ? Fullint64AddRSubLshWIN : Fullint64AddSubLshWIN)(ah.data(), bt.data(), p.data() + 1, m.data() + 1, n, s);
                    ok = ep[0] == 0 && p[0] == Guard && p[n + 1] == Guard && m[0] == Guard && m[n + 1] == Guard
                        && std::equal(p.begin() + 1, p.end() - 1, ep.begin() + 1) && V(m.begin() + 1, m.end() - 1) == em;
                    CHECK(ok, Str("AddSubLsh", n, s, kind));
                }
                AT("RSubLsh n=%d s=%d", n, s);
                Fullint64RSubLshWIN(a.data(), b.data(), d.data() + 1, n, n, s);
                ok = d[0] == Guard && d[n + 1] == Guard && V(d.begin() + 1, d.end() - 1) == e;
                Fullint64RSubLshWIN(a.data(), b.data(), a.data(), n, n, s);   // in place
                ok = ok && a == e;
                CHECK(ok, Str("RSubLsh", n, s, kind));
            }
}
#endif

}  // namespace

int main()
{
    // (a section's name before it runs: under QEMU a kernel caught in a loop shows where)
    const std::pair<const char*, void (*)()> sections[] = { { "AddSub", AddSub }, { "Compares", Compares },
        { "Logic", Logic }, { "Shifts", Shifts }, { "Products", Products }, { "Divisions", Divisions }, { "Decimal", Decimal },
#if FULLINT_ARM64 && FULLINT_ARM64_ASM
        { "ToomLsh", ToomLsh },
#endif
    };
    std::thread([] {
        for (long last = -1;;)
        {
            std::this_thread::sleep_for(std::chrono::seconds(60));
            long now = progress.load() + checks;
            if (now == last)
            {
                std::printf("STUCK at %s\n", where);
                std::fflush(stdout);
                std::_Exit(2);
            }
            last = now;
        }
    }).detach();
    for (auto& [name, run] : sections)
    {
        std::snprintf(where, sizeof where, "%s", name);
        std::printf("-- %s\n", name);
        std::fflush(stdout);
        run();
    }
    std::printf("%s: %ld checks, %d failed (the AArch64 kernels against the portable C++ ones)\n", failures ? "FAILED" : "OK", checks, failures);
    return failures ? 1 : 0;
}
